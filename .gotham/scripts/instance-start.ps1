# Start an isolated instance, or poll an instance already started by this script.
[CmdletBinding(DefaultParameterSetName = 'Start')]
param(
    [Parameter(Mandatory = $true, Position = 0, ParameterSetName = 'Start')]
    [string]$Branch,
    [Parameter(Mandatory = $true, ParameterSetName = 'Status')]
    [Parameter(Mandatory = $true, ParameterSetName = 'Worker')]
    [string]$InstanceId,
    [Parameter(ParameterSetName = 'Start')]
    [Parameter(ParameterSetName = 'Status')]
    [ValidateRange(0, 90)]
    [int]$WaitSeconds = 60,
    [Parameter(Mandatory = $true, ParameterSetName = 'Worker')]
    [switch]$Worker
)

. (Join-Path $PSScriptRoot 'instance-common.ps1')
Assert-Windows

function Set-State([string]$Directory, [string]$State, [string]$Detail,
                   [string]$ApiUrl = '', [string]$WebUrl = '') {
    Write-InstanceJson (Join-Path $Directory 'state.json') @{
        state = $State; detail = $Detail; apiUrl = $ApiUrl; webUrl = $WebUrl
    }
}

function Enter-InstanceJob {
    # The supervisor keeps this non-inheritable handle open until it exits.
    # All descendants, including Electron and detached Executor processes,
    # belong to this job before they can execute. No breakaway is enabled.
    Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

public static class MezhsInstanceJob {
    [StructLayout(LayoutKind.Sequential)]
    struct BasicLimits {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct IoCounters {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
        public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct ExtendedLimits {
        public BasicLimits BasicLimitInformation;
        public IoCounters IoInfo;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr CreateJobObject(IntPtr attributes, string name);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetInformationJobObject(IntPtr job, int kind, ref ExtendedLimits data, uint length);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")]
    static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);

    static IntPtr job;
    public static void Enter() {
        job = CreateJobObject(IntPtr.Zero, null);
        if (job == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        var limits = new ExtendedLimits();
        limits.BasicLimitInformation.LimitFlags = 0x00002000; // KILL_ON_JOB_CLOSE
        if (!SetInformationJobObject(job, 9, ref limits, (uint)Marshal.SizeOf(typeof(ExtendedLimits))) ||
            !AssignProcessToJobObject(job, GetCurrentProcess())) {
            int error = Marshal.GetLastWin32Error();
            CloseHandle(job);
            job = IntPtr.Zero;
            throw new Win32Exception(error, "Cannot establish isolated process ownership");
        }
    }
}
'@
    [MezhsInstanceJob]::Enter()
}

function Invoke-BuildCommand([string]$File, [string[]]$Arguments, [string]$Log) {
    # Native stderr is evidence, not a PowerShell terminating error.
    $previous = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        & $File @Arguments *> $Log
        if ($LASTEXITCODE -ne 0) { throw "Build command failed ($LASTEXITCODE). See $Log" }
    } finally {
        $ErrorActionPreference = $previous
    }
}

function Set-YamlValue([string]$Text, [string]$Pattern, [string]$Replacement) {
    $regex = [regex]::new($Pattern, [Text.RegularExpressions.RegexOptions]::Multiline)
    if ($regex.Matches($Text).Count -ne 1) {
        throw "Candidate configuration no longer has the expected single setting: $Pattern"
    }
    return $regex.Replace($Text, $Replacement, 1)
}

function Get-LoopbackPorts {
    $listeners = @()
    try {
        for ($i = 0; $i -lt 2; $i++) {
            $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
            $listener.Start()
            $listeners += $listener
        }
        return @($listeners | ForEach-Object { $_.LocalEndpoint.Port })
    } finally {
        foreach ($listener in $listeners) { $listener.Stop() }
    }
}

function Wait-Health([Diagnostics.Process]$Process, [int]$Port) {
    $url = "http://127.0.0.1:$Port/health"
    $deadline = [DateTime]::UtcNow.AddSeconds(60)
    do {
        if ($Process.HasExited) { throw "Host exited before becoming ready: $url" }
        $listeners = @(Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue)
        if ($listeners.Count -gt 0) {
            if (@($listeners | Where-Object OwningProcess -ne $Process.Id).Count -gt 0) {
                throw "Port $Port is owned by a different process."
            }
            try {
                $health = Invoke-RestMethod -Uri $url -TimeoutSec 3
                if ($health.status -eq 'ok') { return }
            } catch {
                # The owned listener may still be initializing.
            }
        }
        Start-Sleep -Milliseconds 300
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "Host did not become ready: $url"
}

function Start-IsolatedWorker([string]$Directory) {
    $manifest = Get-InstanceManifest $Directory
    $self = Get-Process -Id $PID
    # Exclusive registration prevents a second supervisor for this identifier.
    $identityPath = Join-Path $Directory 'worker.json'
    $identity = @{
        processId = $PID
        startedTicks = $self.StartTime.ToUniversalTime().Ticks.ToString()
        executable = $self.Path
    } | ConvertTo-Json
    $stream = [IO.File]::Open($identityPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try {
        $bytes = [Text.UTF8Encoding]::new($false).GetBytes($identity)
        $stream.Write($bytes, 0, $bytes.Length)
    } finally { $stream.Dispose(); $self.Dispose() }

    try {
        Enter-InstanceJob
        # Do not propagate the calling Agent execution's identity into the test host.
        Get-ChildItem Env: | Where-Object Name -like 'MEZHS_*' | ForEach-Object {
            Remove-Item -LiteralPath ("Env:" + $_.Name)
        }
        $env:MSBUILDDISABLENODEREUSE = '1'
        Set-State $Directory 'Starting' 'Creating detached candidate worktree.'
        Invoke-Git $manifest.repository @('worktree', 'add', '--detach', $manifest.worktree, $manifest.revision) | Out-Null
        $actual = Invoke-Git $manifest.worktree @('rev-parse', 'HEAD')
        if ($actual -cne $manifest.revision) { throw 'Worktree revision differs from the requested revision.' }
        Set-Location -LiteralPath $manifest.worktree

        Set-State $Directory 'Starting' 'Installing Electron dependencies and building Agent API and Web.'
        $npm = (Get-Command npm.cmd -ErrorAction Stop).Source
        $dotnet = (Get-Command dotnet.exe -ErrorAction Stop).Source
        Invoke-BuildCommand $npm @('ci', '--prefix', 'electron', '--no-audit', '--no-fund') (Join-Path $Directory 'electron-build.log')
        foreach ($project in @('Mezhs.Agent.Api', 'Mezhs.Agent.Web')) {
            Invoke-BuildCommand $dotnet @('build', "src/$project/$project.csproj", '-c', 'Release', '--nologo', '--disable-build-servers', '-p:UseSharedCompilation=false') (Join-Path $Directory "$project-build.log")
        }

        $ports = @(Get-LoopbackPorts)
        $apiUrl = "http://127.0.0.1:$($ports[0])"
        $webUrl = "http://127.0.0.1:$($ports[1])"
        $core = [IO.File]::ReadAllText((Join-Path $manifest.worktree 'mezhs.yaml'))
        $agent = [IO.File]::ReadAllText((Join-Path $manifest.worktree 'agent.yaml'))
        $core = Set-YamlValue $core '^  listen:[^\r\n]*' "  listen: $apiUrl"
        $core = Set-YamlValue $core '^  root:[^\r\n]*' '  root: data'
        $core = Set-YamlValue $core '^  electronDirectory:[^\r\n]*' '  electronDirectory: electron'
        $agent = Set-YamlValue $agent '^  listen:[^\r\n]*' "  listen: $apiUrl"
        $agent = Set-YamlValue $agent '^agentStorage:[^\r\n]*' 'agentStorage: data/agent.sqlite'
        $agent = Set-YamlValue $agent '^workspace:[^\r\n]*' 'workspace: .'
        $corePath = Join-Path $manifest.worktree 'mezhs.isolated.override.yaml'
        $agentPath = Join-Path $manifest.worktree 'agent.isolated.override.yaml'
        [IO.File]::WriteAllText($corePath, $core, [Text.UTF8Encoding]::new($false))
        [IO.File]::WriteAllText($agentPath, $agent, [Text.UTF8Encoding]::new($false))
        # Explicit configuration paths disable personal overrides. No credential
        # files or browser profiles are copied or linked by this script.
        . (Join-Path $PSScriptRoot '../../scripts/build-output.ps1')
        $apiExe = [IO.Path]::ChangeExtension((Get-MezhsTargetPath (Join-Path $manifest.worktree 'src/Mezhs.Agent.Api/Mezhs.Agent.Api.csproj')), '.exe')
        $webExe = [IO.Path]::ChangeExtension((Get-MezhsTargetPath (Join-Path $manifest.worktree 'src/Mezhs.Agent.Web/Mezhs.Agent.Web.csproj')), '.exe')
        Set-State $Directory 'Starting' 'Starting isolated Agent API and Web.' $apiUrl $webUrl
        $api = Start-Process -FilePath $apiExe -ArgumentList @('--config', ('"' + $agentPath + '"'), '--mezhs-config', ('"' + $corePath + '"')) -WorkingDirectory $manifest.worktree -RedirectStandardOutput (Join-Path $Directory 'api.out.log') -RedirectStandardError (Join-Path $Directory 'api.err.log') -WindowStyle Hidden -PassThru
        Wait-Health $api $ports[0]
        $web = Start-Process -FilePath $webExe -ArgumentList @('--urls', $webUrl, '--Agent:BaseUrl', $apiUrl) -WorkingDirectory $manifest.worktree -RedirectStandardOutput (Join-Path $Directory 'web.out.log') -RedirectStandardError (Join-Path $Directory 'web.err.log') -WindowStyle Hidden -PassThru
        Wait-Health $web $ports[1]
        Set-State $Directory 'Ready' 'Both hosts and the Web API proxy are healthy. Provider authentication is not verified.' $apiUrl $webUrl
        while (-not $api.HasExited -and -not $web.HasExited) { Start-Sleep -Seconds 1 }
        throw 'An isolated application host exited unexpectedly.'
    } catch {
        Set-State $Directory 'Failed' $_.Exception.Message
        throw
    }
    # Exiting the supervisor closes its job handle and terminates any remaining children.
}

if ($PSCmdlet.ParameterSetName -eq 'Worker') {
    Start-IsolatedWorker (Get-InstanceDirectory $InstanceId)
    return
}

if ($PSCmdlet.ParameterSetName -eq 'Start') {
    $repository = Get-RepositoryRoot
    Invoke-Git $repository @('check-ref-format', '--branch', $Branch) | Out-Null
    $revision = [string](Invoke-Git $repository @('rev-parse', '--verify', "refs/heads/$Branch^{commit}"))
    if ($revision -cnotmatch '^[0-9a-f]{40,64}$') { throw 'Cannot resolve the committed local branch revision.' }
    $InstanceId = [Guid]::NewGuid().ToString('N')
    $directory = Get-InstanceDirectory $InstanceId
    New-Item -ItemType Directory -Path $directory | Out-Null
    Write-InstanceJson (Join-Path $directory 'manifest.json') @{
        instanceId = $InstanceId
        repository = $repository
        gitCommonDirectory = Get-CommonGitDirectory $repository
        branch = $Branch
        revision = $revision
        worktree = Join-Path $directory 'worktree'
        createdTicks = [DateTime]::UtcNow.Ticks.ToString()
    }
    Set-State $directory 'Starting' 'Launching instance supervisor.'
    try {
        $shell = (Get-Process -Id $PID).Path
        $process = Start-Process -FilePath $shell -ArgumentList @('-NoProfile', '-NonInteractive', '-File', ('"' + $PSCommandPath + '"'), '-InstanceId', $InstanceId, '-Worker') -WorkingDirectory $directory -RedirectStandardOutput (Join-Path $directory 'supervisor.out.log') -RedirectStandardError (Join-Path $directory 'supervisor.err.log') -WindowStyle Hidden -PassThru
        try {
            Write-InstanceJson (Join-Path $directory 'launcher.json') @{
                processId = $process.Id
                startedTicks = $process.StartTime.ToUniversalTime().Ticks.ToString()
                executable = $shell
            }
        } finally { $process.Dispose() }
    } catch {
        # The identifier and logs remain available for diagnosis and cleanup.
        Write-Error -ErrorAction Continue "Could not launch or register supervisor for instance $InstanceId."
        throw
    }
} else {
    $directory = Get-InstanceDirectory $InstanceId
}

$deadline = [DateTime]::UtcNow.AddSeconds($WaitSeconds)
do {
    $status = Get-InstanceStatus $directory
    if ($status.state -ne 'Starting' -or [DateTime]::UtcNow -ge $deadline) { break }
    Start-Sleep -Milliseconds 500
} while ($true)
$status | ConvertTo-Json -Depth 5
