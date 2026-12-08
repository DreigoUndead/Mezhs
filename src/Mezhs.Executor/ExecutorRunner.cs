using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Mezhs.Executor;

internal sealed class ExecutorRunner(ExecutorStore store)
{
    public void Run(int id)
    {
        var claimed = store.Claim(id, Environment.ProcessId);
        if (claimed is null)
            return;

        var execution = claimed.Execution;
        var replacementAllowed = true;
        try
        {
            replacementAllowed = RunOwnedProcess(execution, claimed.EnvironmentJson);
        }
        catch (Exception ex)
        {
            store.Finish(id, ExecutionStatus.Failed, null, null, $"Executor runtime failed: {ex.Message}");
            replacementAllowed = false;
        }
        finally
        {
            LaunchReplacement(id, replacementAllowed);
        }
    }

    private bool RunOwnedProcess(Execution execution, string environmentJson)
    {
        var platform = ExecutorPlatform.Current;
        var shell = platform.PrepareShell(execution.Command);
        try
        {
            using var process = new Process
            {
                StartInfo = CreateShellStartInfo(execution, environmentJson, platform, shell)
            };
            var output = new ProcessOutputCapture(process);

            try
            {
                if (!process.Start())
                    throw new InvalidOperationException("Host shell process could not be started.");
                store.SetProcessId(execution.Id, process.Id);
                output.Start();
                if (shell.StandardInput is { } standardInput)
                {
                    process.StandardInput.Write(standardInput);
                    process.StandardInput.Flush();
                    process.StandardInput.Close();
                }

                var started = Stopwatch.StartNew();
                var nextHeartbeat = TimeSpan.Zero;
                var killed = false;
                var timedOut = false;
                string? terminationError = null;

                while (!process.WaitForExit(200))
                {
                    if (execution.TimeoutSeconds > 0 && started.Elapsed >= TimeSpan.FromSeconds(execution.TimeoutSeconds))
                    {
                        timedOut = true;
                        terminationError = Terminate(process);
                        break;
                    }

                    if (started.Elapsed < nextHeartbeat)
                        continue;
                    nextHeartbeat = started.Elapsed + TimeSpan.FromSeconds(1);
                    var current = store.HeartbeatAndGet(execution.Id);
                    if (current?.Status == ExecutionStatus.KillRequested)
                    {
                        killed = true;
                        terminationError = Terminate(process);
                        break;
                    }
                }

                if (!process.HasExited)
                    process.WaitForExit();

                // The direct shell owns this execution. A command such as Windows
                // 'start /b' may intentionally leave a descendant alive with inherited
                // stdout/stderr handles. Do not wait for those descendant handles to
                // close after the shell itself has exited.
                var streams = output.Complete(TimeSpan.FromMilliseconds(500));
                var result = FormatResult(streams.Stdout, streams.Stderr);

                if (terminationError is not null)
                {
                    store.Finish(
                        execution.Id,
                        ExecutionStatus.Failed,
                        null,
                        EmptyToNull(result),
                        terminationError);
                    return false;
                }

                if (timedOut)
                {
                    store.Finish(
                        execution.Id,
                        ExecutionStatus.TimedOut,
                        null,
                        EmptyToNull(result),
                        $"Shell command timed out after {execution.TimeoutSeconds} seconds.");
                    return true;
                }

                if (killed)
                {
                    store.Finish(
                        execution.Id,
                        ExecutionStatus.Killed,
                        null,
                        EmptyToNull(result),
                        "Killed by request.");
                    return true;
                }

                var exitCode = process.ExitCode;
                store.Finish(
                    execution.Id,
                    exitCode == 0 ? ExecutionStatus.Completed : ExecutionStatus.Failed,
                    exitCode,
                    EmptyToNull(result),
                    exitCode == 0 ? null : $"Shell exited with code {exitCode}.");
                return true;
            }
            finally
            {
                if (shell.StandardInput is not null)
                {
                    try { process.StandardInput.Close(); } catch (InvalidOperationException) { }
                }
            }
        }
        finally
        {
            DeleteTemporaryFile(shell.TemporaryFile);
        }
    }

    private ProcessStartInfo CreateShellStartInfo(
        Execution execution,
        string environmentJson,
        IExecutorPlatform platform,
        ExecutorShellInvocation shell)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = platform.ShellFileName,
            UseShellExecute = false,
            RedirectStandardInput = shell.StandardInput is not null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = execution.Directory
        };
        foreach (var argument in shell.Arguments)
            startInfo.ArgumentList.Add(argument);
        if (shell.StandardInput is not null)
            startInfo.StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        if (platform.ShellEncoding is { } encoding)
        {
            startInfo.StandardOutputEncoding = encoding;
            startInfo.StandardErrorEncoding = encoding;
        }

        startInfo.Environment.Clear();
        foreach (var (name, value) in store.DeserializeEnvironment(environmentJson))
            startInfo.Environment[name] = value;
        startInfo.Environment.TryGetValue("PATH", out var path);
        startInfo.Environment["PATH"] = string.IsNullOrEmpty(path)
            ? AppContext.BaseDirectory
            : AppContext.BaseDirectory + Path.PathSeparator + path;
        if (!string.IsNullOrWhiteSpace(execution.ParentExecutionId))
            startInfo.Environment[ExecutorEnvironment.ParentExecutionIdVariable] = execution.ParentExecutionId;
        startInfo.Environment[ExecutorEnvironment.ExecutionIdVariable] = execution.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        startInfo.Environment[ExecutorEnvironment.StorageVariable] = store.Path;
        return startInfo;
    }

    private static string? Terminate(Process process)
    {
        if (HasExitedOrNotStarted(process))
            return null;
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            if (HasExitedOrNotStarted(process))
                return null;
            return $"Shell process-tree termination failed: {ex.Message}";
        }

        try
        {
            if (!process.WaitForExit(5000) && !HasExitedOrNotStarted(process))
                return "Shell process-tree termination was not confirmed within 5 seconds.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            if (HasExitedOrNotStarted(process))
                return null;
            return $"Shell process-tree termination could not be confirmed: {ex.Message}";
        }
        return null;
    }

    private void LaunchReplacement(int oldId, bool allowed)
    {
        var current = store.Get(oldId)?.Execution;
        if (current?.RestartedAsId is not > 0)
            return;

        if (!allowed)
        {
            store.FailCreated(
                current.RestartedAsId.Value,
                "Restart handoff was not started because old process termination could not be confirmed.");
            return;
        }

        try
        {
            ExecutorRuntimeLauncher.Launch(current.RestartedAsId.Value, store.Path);
        }
        catch (Exception ex)
        {
            store.FailCreated(current.RestartedAsId.Value, $"Restart runtime could not be started: {ex.Message}");
        }
    }

    private static bool HasExitedOrNotStarted(Process process)
    {
        try { return process.HasExited; }
        catch (InvalidOperationException) { return true; }
    }

    private static void DeleteTemporaryFile(string? path)
    {
        if (path is null)
            return;
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class ProcessOutputCapture
    {
        private readonly Process _process;
        private readonly object _stdoutLock = new();
        private readonly object _stderrLock = new();
        private readonly StringBuilder _stdout = new();
        private readonly StringBuilder _stderr = new();
        private readonly TaskCompletionSource _stdoutClosed =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _stderrClosed =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _started;

        public ProcessOutputCapture(Process process)
        {
            _process = process;
            _process.OutputDataReceived += (_, args) => Capture(args.Data, _stdout, _stdoutLock, _stdoutClosed);
            _process.ErrorDataReceived += (_, args) => Capture(args.Data, _stderr, _stderrLock, _stderrClosed);
        }

        public void Start()
        {
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
            _started = true;
        }

        public (string Stdout, string Stderr) Complete(TimeSpan grace)
        {
            if (!_started)
                return (string.Empty, string.Empty);

            var elapsed = Stopwatch.StartNew();
            WaitForClose(_stdoutClosed.Task, grace, elapsed);
            WaitForClose(_stderrClosed.Task, grace, elapsed);

            if (!_stdoutClosed.Task.IsCompleted)
                TryCancel(_process.CancelOutputRead);
            if (!_stderrClosed.Task.IsCompleted)
                TryCancel(_process.CancelErrorRead);

            lock (_stdoutLock)
            lock (_stderrLock)
                return (_stdout.ToString(), _stderr.ToString());
        }

        private static void Capture(
            string? value,
            StringBuilder target,
            object gate,
            TaskCompletionSource closed)
        {
            if (value is null)
            {
                closed.TrySetResult();
                return;
            }

            lock (gate)
                target.AppendLine(value);
        }

        private static void WaitForClose(Task closed, TimeSpan grace, Stopwatch elapsed)
        {
            var remaining = grace - elapsed.Elapsed;
            if (remaining > TimeSpan.Zero)
                closed.Wait(remaining);
        }

        private static void TryCancel(Action cancel)
        {
            try { cancel(); }
            catch (InvalidOperationException) { }
        }
    }

    private static string FormatResult(string stdout, string stderr)
    {
        var result = new StringBuilder();
        AppendStream(result, "stdout", stdout);
        AppendStream(result, "stderr", stderr);
        return result.ToString();
    }

    private static void AppendStream(StringBuilder result, string name, string value)
    {
        if (string.IsNullOrEmpty(value))
            return;
        if (result.Length > 0)
            result.AppendLine();

        var normalized = value.TrimEnd('\r', '\n');
        var firstBreak = normalized.IndexOfAny(['\r', '\n']);
        if (firstBreak < 0)
        {
            result.Append(name).Append(": ").Append(normalized);
            return;
        }

        result.Append(name).Append(": ").Append(normalized[..firstBreak]);
        var remainderStart = firstBreak;
        while (remainderStart < normalized.Length && normalized[remainderStart] is '\r' or '\n')
            remainderStart++;
        if (remainderStart < normalized.Length)
            result.AppendLine().Append(normalized[remainderStart..]);
    }

    private static string? EmptyToNull(string value) => string.IsNullOrEmpty(value) ? null : value;
}