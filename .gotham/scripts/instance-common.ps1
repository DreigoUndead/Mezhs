# Shared Windows isolation and instance registry functions.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Assert-Windows {
    if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) {
        throw 'MEZS isolated instance scripts require Windows.'
    }
}

function Assert-PlainDirectory([string]$Path) {
    $item = Get-Item -LiteralPath $Path -Force
    if (-not $item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Expected an ordinary directory: $Path"
    }
}

function Get-InstanceRoot {
    $root = Join-Path ([IO.Path]::GetTempPath()) 'Mezhs-IsolatedInstances'
    if (-not (Test-Path -LiteralPath $root)) {
        New-Item -ItemType Directory -Path $root -Force | Out-Null
    }
    Assert-PlainDirectory $root
    return $root
}

function Get-InstanceDirectory([string]$Id) {
    if ($Id -cnotmatch '^[0-9a-f]{32}$') { throw 'Invalid instance identifier.' }
    return (Join-Path (Get-InstanceRoot) $Id)
}

function Write-InstanceJson([string]$Path, $Value) {
    $temp = "$Path.$([Guid]::NewGuid().ToString('N')).tmp"
    [IO.File]::WriteAllText($temp, ($Value | ConvertTo-Json -Depth 8), [Text.UTF8Encoding]::new($false))
    try {
        for ($i = 0; $i -lt 10; $i++) {
            try {
                if ([IO.File]::Exists($Path)) { [IO.File]::Replace($temp, $Path, [NullString]::Value) }
                else { [IO.File]::Move($temp, $Path) }
                return
            } catch [IO.IOException] {
                if ($i -eq 9) { throw }
                Start-Sleep -Milliseconds 100
            }
        }
    } finally {
        if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) }
    }
}

function Read-InstanceJson([string]$Path) {
    for ($i = 0; $i -lt 10; $i++) {
        try {
            return ([IO.File]::ReadAllText($Path) | ConvertFrom-Json)
        } catch [IO.IOException] {
            if ($i -eq 9) { throw }
            Start-Sleep -Milliseconds 100
        }
    }
}

function Invoke-Git([string]$Repository, [string[]]$Arguments) {
    $output = & git -C $Repository @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Git failed: $($Arguments -join ' ')" }
    return $output
}

function Get-RepositoryRoot {
    return [IO.Path]::GetFullPath([string](Invoke-Git $PSScriptRoot @('rev-parse', '--show-toplevel')))
}

function Get-CommonGitDirectory([string]$Repository) {
    return [IO.Path]::GetFullPath([string](Invoke-Git $Repository @('rev-parse', '--path-format=absolute', '--git-common-dir')))
}

function Get-InstanceManifest([string]$Directory) {
    Assert-PlainDirectory $Directory
    $manifest = Read-InstanceJson (Join-Path $Directory 'manifest.json')
    if ($manifest.instanceId -cne (Split-Path -Leaf $Directory) -or
        $manifest.worktree -ne (Join-Path $Directory 'worktree') -or
        $manifest.gitCommonDirectory -ne (Get-CommonGitDirectory (Get-RepositoryRoot))) {
        throw 'Instance manifest does not belong to this repository and directory.'
    }
    return $manifest
}

function Get-WorkerIdentity([string]$Directory) {
    foreach ($name in @('worker.json', 'launcher.json')) {
        $path = Join-Path $Directory $name
        if ([IO.File]::Exists($path)) { return (Read-InstanceJson $path) }
    }
    return $null
}

function Get-VerifiedWorker([string]$Directory) {
    $identity = Get-WorkerIdentity $Directory
    if ($null -eq $identity) { return $null }
    $process = Get-Process -Id ([int]$identity.processId) -ErrorAction SilentlyContinue
    if ($null -eq $process) { return $null }
    try {
        # Pin the process handle before checking its identity. Do not kill by a reused PID.
        $null = $process.Handle
        if ($process.HasExited -or
            $process.StartTime.ToUniversalTime().Ticks.ToString() -cne [string]$identity.startedTicks -or
            $process.Path -ne $identity.executable) {
            $process.Dispose()
            return $null
        }
        return $process
    } catch {
        $process.Dispose()
        throw
    }
}

function Get-InstanceStatus([string]$Directory) {
    $manifest = Get-InstanceManifest $Directory
    $state = Read-InstanceJson (Join-Path $Directory 'state.json')
    $worker = Get-VerifiedWorker $Directory
    try {
        if ($state.state -ne 'Failed' -and $null -eq $worker) {
            if ($null -ne (Get-WorkerIdentity $Directory) -or
                ([TimeSpan]::FromTicks([DateTime]::UtcNow.Ticks - [long]$manifest.createdTicks)).TotalSeconds -gt 30) {
                $state.state = 'Failed'
                $state.detail = 'The instance supervisor is not running.'
            }
        }
        if ($state.state -eq 'Starting' -and
            ([TimeSpan]::FromTicks([DateTime]::UtcNow.Ticks - [long]$manifest.createdTicks)).TotalMinutes -ge 30) {
            $state.state = 'Failed'
            $state.detail = 'Startup exceeded 30 minutes. Clean up this instance.'
        }
        return [pscustomobject]@{
            instanceId = $manifest.instanceId
            state = $state.state
            detail = $state.detail
            branch = $manifest.branch
            revision = $manifest.revision
            worktree = $manifest.worktree
            storage = (Join-Path $manifest.worktree 'data')
            apiUrl = $state.apiUrl
            webUrl = $state.webUrl
            logDirectory = $Directory
        }
    } finally {
        if ($null -ne $worker) { $worker.Dispose() }
    }
}

function Remove-IsolatedLinks([string]$Directory) {
    # Never traverse or recursively delete a junction or symbolic link.
    Assert-PlainDirectory $Directory
    foreach ($item in (Get-ChildItem -LiteralPath $Directory -Force)) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            if ($item.PSIsContainer) { [IO.Directory]::Delete($item.FullName, $false) }
            else { [IO.File]::Delete($item.FullName) }
        } elseif ($item.PSIsContainer) {
            Remove-IsolatedLinks $item.FullName
        }
    }
}
