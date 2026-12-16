using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Mezhs.Http.Direct;

namespace Mezhs.Http.Electron;

public sealed class ElectronServiceManager : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> ProcessGates = new(StringComparer.OrdinalIgnoreCase);

    private readonly HttpClientConfig _config;
    private readonly string _discoveryDirectory;
    private readonly string _discoveryFile;
    private readonly string _startupLockFile;
    private readonly SemaphoreSlim _inProcessGate;
    private readonly HttpClient _probeClient;
    private bool _disposed;

    public ElectronServiceManager(HttpClientConfig config)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _discoveryDirectory = config.ResolveDiscoveryDirectory();
        _discoveryFile = Path.Combine(_discoveryDirectory, "service.json");
        _startupLockFile = Path.Combine(_discoveryDirectory, "startup.lock");
        _inProcessGate = ProcessGates.GetOrAdd(_discoveryDirectory, _ => new SemaphoreSlim(1, 1));
        _probeClient = new HttpClient(new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false
        })
        {
            Timeout = TimeSpan.FromSeconds(5)
        };
    }

    public string DiscoveryFilePath => _discoveryFile;
    public IReadOnlyDictionary<string, string>? AdditionalEnvironment { get; set; }

    internal async Task<ServiceEndpoint> GetRunningEndpointAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var existing = await TryProbeExistingAsync(ct).ConfigureAwait(false);
        return existing ?? throw new InvalidOperationException("ElectronHttp service is not running.");
    }

    internal async Task<ServiceEndpoint> EnsureStartedAsync(bool forceRestartIfUnhealthy = false, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!forceRestartIfUnhealthy)
        {
            var fast = await TryProbeExistingAsync(ct).ConfigureAwait(false);
            if (fast is not null)
                return fast;
        }

        await _inProcessGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var fileLock = await AcquireFileLockAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);

            var existing = await TryProbeExistingAsync(ct).ConfigureAwait(false);
            if (existing is not null)
                return existing;

            // If an old discovery record points to a dying process, wait briefly for it to exit.
            var stale = TryReadDiscovery();
            if (stale is not null && IsProcessAlive(stale.Pid))
            {
                var deadline = Environment.TickCount64 + 3000;
                while (Environment.TickCount64 < deadline && IsProcessAlive(stale.Pid))
                {
                    await Task.Delay(50, ct).ConfigureAwait(false);
                }
            }

            TryDeleteFile(_discoveryFile);
            return await StartServiceProcessAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _inProcessGate.Release();
        }
    }

    private async Task<FileStream> AcquireFileLockAsync(TimeSpan timeout, CancellationToken ct)
    {
        Directory.CreateDirectory(_discoveryDirectory);
        var deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(_startupLockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException)
            {
                if (Environment.TickCount64 >= deadline)
                    throw new TimeoutException("Timed out waiting for ElectronHttp service startup lock.");
                await Task.Delay(25, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task<ServiceEndpoint?> TryProbeExistingAsync(CancellationToken ct)
    {
        var discovery = TryReadDiscovery();
        if (discovery is null)
            return null;

        if (!Uri.TryCreate(discovery.BaseUrl, UriKind.Absolute, out var baseUri) ||
            !baseUri.IsLoopback ||
            string.IsNullOrWhiteSpace(discovery.Token))
        {
            return null;
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUri, "/health"));
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", discovery.Token);
            using var res = await _probeClient.SendAsync(req, ct).ConfigureAwait(false);
            if (res.StatusCode == HttpStatusCode.OK)
                return new ServiceEndpoint(baseUri, discovery.Token, discovery.Pid);
        }
        catch
        {
            // Unreachable or shutting down.
        }
        return null;
    }

    private ServiceDiscoveryRecord? TryReadDiscovery()
    {
        try
        {
            if (!File.Exists(_discoveryFile))
                return null;
            var json = File.ReadAllText(_discoveryFile, Encoding.UTF8);
            return JsonSerializer.Deserialize<ServiceDiscoveryRecord>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private async Task<ServiceEndpoint> StartServiceProcessAsync(CancellationToken ct)
    {
        var serviceDir = ResolveServiceDirectory();
        var electronExe = ResolveElectronExecutable(serviceDir);
        Directory.CreateDirectory(_discoveryDirectory);

        var configFile = _config.ConfigFilePath;
        if (string.IsNullOrWhiteSpace(configFile) || !File.Exists(configFile))
        {
            var resolved = new HttpClientConfig
            {
                NetworkLogDatabasePath = _config.ResolveNetworkLogDatabasePath(),
                EnableNetworkLogging = _config.EnableNetworkLogging,
                MaxCapturedRequestBodyBytes = _config.MaxCapturedRequestBodyBytes,
                MaxCapturedResponseBodyBytes = _config.MaxCapturedResponseBodyBytes,
                DefaultInactivityTimeoutSeconds = _config.DefaultInactivityTimeoutSeconds,
                DefaultOperationTimeoutSeconds = _config.DefaultOperationTimeoutSeconds,
                DefaultRequestTimeoutSeconds = _config.DefaultRequestTimeoutSeconds,
                MaxHeaderMetadataBytes = _config.MaxHeaderMetadataBytes,
                MaxExecuteResultBytes = _config.MaxExecuteResultBytes,
                ElectronServiceDirectory = _config.ElectronServiceDirectory,
                ElectronExecutablePath = _config.ElectronExecutablePath,
                DiscoveryDirectory = _discoveryDirectory,
                RedactHeaders = _config.RedactHeaders,
                RedactQueryParameters = _config.RedactQueryParameters,
                SensitiveBodyFields = _config.SensitiveBodyFields
            };
            configFile = Path.Combine(_discoveryDirectory, "runtime-http.config.json");
            File.WriteAllText(configFile, JsonSerializer.Serialize(resolved, JsonOptions), Encoding.UTF8);
        }

        var pid = LaunchDetachedElectron(electronExe, serviceDir, configFile);
        using var process = Process.GetProcessById(pid);

        var deadline = Environment.TickCount64 + 15_000;
        while (Environment.TickCount64 < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (process.HasExited)
                throw new InvalidOperationException($"ElectronHttp service exited during startup with exit code {process.ExitCode}.");

            var endpoint = await TryProbeExistingAsync(ct).ConfigureAwait(false);
            if (endpoint is not null && endpoint.Pid == pid)
                return endpoint;

            await Task.Delay(50, ct).ConfigureAwait(false);
        }

        try { process.Kill(entireProcessTree: true); } catch { }
        throw new TimeoutException("Timed out waiting for ElectronHttp service to become ready.");
    }

    private int LaunchDetachedElectron(string electronExe, string serviceDir, string configFile)
    {
        var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string k && entry.Value is string v)
                env[k] = v;
        }
        env["ELECTRONHTTP_CONFIG"] = configFile;
        env["ELECTRONHTTP_DISCOVERY_DIR"] = _discoveryDirectory;
        env["ELECTRONHTTP_DEFAULT_INACTIVITY_SECONDS"] = _config.DefaultInactivityTimeoutSeconds.ToString();
        env["ELECTRONHTTP_OPERATION_TIMEOUT_SECONDS"] = _config.DefaultOperationTimeoutSeconds.ToString();

        var logHost = ResolveLogHostPath(serviceDir);
        if (logHost is not null)
            env["ELECTRONHTTP_LOG_HOST"] = logHost;

        if (AdditionalEnvironment is not null)
        {
            foreach (var pair in AdditionalEnvironment)
                env[pair.Key] = pair.Value;
        }

        if (OperatingSystem.IsWindows())
            return StartWindowsDetached(electronExe, serviceDir, configFile, env);

        var startInfo = new ProcessStartInfo
        {
            FileName = electronExe,
            WorkingDirectory = serviceDir,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(".");
        startInfo.ArgumentList.Add("--config");
        startInfo.ArgumentList.Add(configFile);
        foreach (var pair in env)
            startInfo.Environment[pair.Key] = pair.Value;
        using var proc = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to start ElectronHttp service process.");
        return proc.Id;
    }

    private static int StartWindowsDetached(
        string executable,
        string workingDirectory,
        string configFile,
        IReadOnlyDictionary<string, string> environment)
    {
        var commandLine = $"\"{executable}\" . --config \"{configFile}\"";
        var envBlock = new StringBuilder();
        foreach (var pair in environment.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
        {
            envBlock.Append(pair.Key).Append('=').Append(pair.Value).Append('\0');
        }
        envBlock.Append('\0');

        var si = new STARTUPINFOW
        {
            cb = Marshal.SizeOf<STARTUPINFOW>()
        };

        const uint CREATE_NO_WINDOW = 0x08000000;
        const uint CREATE_NEW_PROCESS_GROUP = 0x00000200;
        const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;
        const uint DETACHED_PROCESS = 0x00000008;

        var envPtr = Marshal.StringToHGlobalUni(envBlock.ToString());
        try
        {
            var ok = CreateProcessW(
                lpApplicationName: executable,
                lpCommandLine: new StringBuilder(commandLine),
                lpProcessAttributes: nint.Zero,
                lpThreadAttributes: nint.Zero,
                bInheritHandles: false,
                dwCreationFlags: DETACHED_PROCESS | CREATE_NEW_PROCESS_GROUP | CREATE_NO_WINDOW | CREATE_UNICODE_ENVIRONMENT,
                lpEnvironment: envPtr,
                lpCurrentDirectory: workingDirectory,
                lpStartupInfo: ref si,
                lpProcessInformation: out var pi);

            if (!ok)
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"Failed to start ElectronHttp service '{executable}'.");

            try
            {
                return pi.dwProcessId;
            }
            finally
            {
                if (pi.hThread != nint.Zero) CloseHandle(pi.hThread);
                if (pi.hProcess != nint.Zero) CloseHandle(pi.hProcess);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(envPtr);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFOW
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public int dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public nint lpReserved2;
        public nint hStdInput;
        public nint hStdOutput;
        public nint hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public nint hProcess;
        public nint hThread;
        public int dwProcessId;
        public int dwThreadId;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessW(
        string? lpApplicationName,
        StringBuilder lpCommandLine,
        nint lpProcessAttributes,
        nint lpThreadAttributes,
        bool bInheritHandles,
        uint dwCreationFlags,
        nint lpEnvironment,
        string? lpCurrentDirectory,
        ref STARTUPINFOW lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(nint hObject);

    private string ResolveServiceDirectory()
    {
        if (!string.IsNullOrWhiteSpace(_config.ElectronServiceDirectory))
        {
            var resolved = _config.ResolvePath(_config.ElectronServiceDirectory, "");
            if (File.Exists(Path.Combine(resolved, "main.js")))
                return resolved;
        }

        var envDir = Environment.GetEnvironmentVariable("ELECTRONHTTP_SERVICE_DIR");
        if (!string.IsNullOrWhiteSpace(envDir))
        {
            var resolved = Path.GetFullPath(envDir);
            if (File.Exists(Path.Combine(resolved, "main.js")))
                return resolved;
        }

        var roots = new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(ElectronServiceManager).Assembly.Location) ?? AppContext.BaseDirectory,
            Environment.CurrentDirectory
        };

        foreach (var start in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var direct = Path.Combine(start, "Mezhs.Http.Electron.Service");
            if (File.Exists(Path.Combine(direct, "main.js")))
                return direct;

            var dir = new DirectoryInfo(start);
            while (dir is not null)
            {
                var candidate = Path.Combine(dir.FullName, "src", "Mezhs.Http.Electron.Service");
                if (File.Exists(Path.Combine(candidate, "main.js")))
                    return candidate;
                dir = dir.Parent;
            }
        }

        throw new DirectoryNotFoundException("Could not locate Mezhs.Http.Electron.Service directory.");
    }

    private string ResolveElectronExecutable(string serviceDir)
    {
        if (!string.IsNullOrWhiteSpace(_config.ElectronExecutablePath))
        {
            var explicitPath = _config.ResolvePath(_config.ElectronExecutablePath, "");
            if (File.Exists(explicitPath))
                return explicitPath;
            throw new FileNotFoundException("Configured Electron executable was not found.", explicitPath);
        }

        var candidates = new List<string> { serviceDir };
        var parentSrc = Directory.GetParent(serviceDir)?.FullName;
        var repoRoot = parentSrc is not null ? Directory.GetParent(parentSrc)?.FullName : null;
        if (repoRoot is not null)
            candidates.Add(Path.Combine(repoRoot, "electron"));

        foreach (var root in candidates)
        {
            var pkgDir = Path.Combine(root, "node_modules", "electron");
            var pathTxt = Path.Combine(pkgDir, "path.txt");
            if (!File.Exists(pathTxt))
                continue;
            var exe = Path.Combine(pkgDir, "dist", File.ReadAllText(pathTxt).Trim());
            if (File.Exists(exe))
                return exe;
        }

        throw new FileNotFoundException(
            $"Electron is not installed under '{serviceDir}'. Run 'npm install' in '{serviceDir}'.");
    }

    private static string? ResolveLogHostPath(string serviceDir)
    {
        var env = Environment.GetEnvironmentVariable("ELECTRONHTTP_LOG_HOST");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env))
            return Path.GetFullPath(env);

        var candidates = new[]
        {
            Path.Combine(serviceDir, "LogHost", "bin", "Release", "net10.0", "Mezhs.Http.Electron.LogHost.exe"),
            Path.Combine(serviceDir, "LogHost", "bin", "Debug", "net10.0", "Mezhs.Http.Electron.LogHost.exe"),
            Path.Combine(AppContext.BaseDirectory, "Mezhs.Http.Electron.LogHost.exe")
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    private static bool IsProcessAlive(int pid)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            return !proc.HasExited;
        }
        catch
        {
            return false;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _probeClient.Dispose();
    }

    internal sealed record ServiceEndpoint(Uri BaseUri, string Token, int Pid);
}
