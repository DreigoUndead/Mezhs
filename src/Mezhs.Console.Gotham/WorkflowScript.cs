using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Mezhs.Console.Gotham;

internal sealed record ScriptResult(int? ExitCode, string Output, string Error)
{
    public bool Success => ExitCode == 0;
    public string Evidence => $"Exit code: {ExitCode?.ToString() ?? "Not started"}\n{Output}\n{Error}".TrimEnd();
}

internal static class WorkflowScript
{
    internal static ScriptResult Run(string content, string[] arguments)
    {
        try
        {
            var start = new ProcessStartInfo(GetBashPath())
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                CreateNoWindow = true
            };
            start.ArgumentList.Add("-s");
            start.ArgumentList.Add("--");
            foreach (var argument in arguments)
                start.ArgumentList.Add(argument);

            using var process = Process.Start(start)
                ?? throw new InvalidOperationException("Cannot start Bash.");
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            string? inputError = null;
            try
            {
                process.StandardInput.Write(content.Replace("\r\n", "\n"));
                process.StandardInput.Close();
            }
            catch (IOException ex)
            {
                inputError = ex.Message;
                try { process.StandardInput.Close(); } catch (IOException) { }
            }

            process.WaitForExit();
            var stderr = error.GetAwaiter().GetResult();
            if (inputError is not null)
                stderr += "\n" + inputError;
            var exitCode = inputError is not null && process.ExitCode == 0 ? (int?)null : process.ExitCode;
            return new ScriptResult(exitCode, output.GetAwaiter().GetResult(), stderr);
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException
            or UnauthorizedAccessException)
        {
            return new ScriptResult(null, "", ex.Message);
        }
    }

    private static string GetBashPath()
    {
        if (!OperatingSystem.IsWindows())
            return "bash";

        using var git = Process.Start(new ProcessStartInfo("git", "--exec-path")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        }) ?? throw new InvalidOperationException("Cannot locate Git.");

        var path = git.StandardOutput.ReadToEnd().Trim();
        git.WaitForExit();
        if (git.ExitCode != 0 || path.Length == 0)
            throw new InvalidOperationException("Cannot locate Git installation.");

        for (DirectoryInfo? directory = new(path); directory is not null; directory = directory.Parent)
        {
            var bash = Path.Combine(directory.FullName, "bin", "bash.exe");
            if (File.Exists(bash))
                return bash;
        }
        throw new FileNotFoundException("Git Bash is unavailable.");
    }
}
