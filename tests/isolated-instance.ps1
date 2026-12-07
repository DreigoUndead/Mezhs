# Windows integration smoke test for the Gotham isolated-instance lifecycle.
[CmdletBinding()]
param([Parameter(Mandatory = $true)][string]$Branch)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path -Parent $PSScriptRoot
$scripts = Join-Path $root '.gotham/scripts'
$start = Join-Path $scripts 'instance-start.ps1'
$cleanup = Join-Path $scripts 'instance-cleanup.ps1'

foreach ($name in @('instance-common.ps1', 'instance-start.ps1', 'instance-cleanup.ps1')) {
    $tokens = $null
    $errors = $null
    $null = [System.Management.Automation.Language.Parser]::ParseFile(
        (Join-Path $scripts $name), [ref]$tokens, [ref]$errors)
    if (@($errors).Count -ne 0) { throw "Invalid PowerShell syntax in $name : $errors" }
}
$expected = & git -C $root rev-parse --verify "refs/heads/$Branch^{commit}"
if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve test branch.' }
$instance = $null
$sentinel = $null
$outside = Join-Path ([IO.Path]::GetTempPath()) ('Mezhs-IsolationSmoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $outside | Out-Null
$marker = Join-Path $outside 'keep.txt'
[IO.File]::WriteAllText($marker, 'must survive isolated cleanup')
try {
    $shell = (Get-Process -Id $PID).Path
    $sentinel = Start-Process -FilePath $shell -ArgumentList @('-NoProfile', '-NonInteractive', '-Command', '"Start-Sleep -Seconds 3600"') -WindowStyle Hidden -PassThru
    $instance = & $start $Branch -WaitSeconds 0 | ConvertFrom-Json
    while ($instance.state -eq 'Starting') {
        $instance = & $start -InstanceId $instance.instanceId | ConvertFrom-Json
    }
    if ($instance.state -ne 'Ready') { throw "Startup failed: $($instance.detail). Logs: $($instance.logDirectory)" }
    if ($instance.revision -cne $expected) { throw 'Instance tested the wrong revision.' }
    $actual = & git -C $instance.worktree rev-parse HEAD
    if ($LASTEXITCODE -ne 0 -or $actual -cne $expected) { throw 'Wrong detached worktree revision.' }
    if ($instance.apiUrl -eq $instance.webUrl) { throw 'API and Web ports must differ.' }
    foreach ($url in @($instance.apiUrl, $instance.webUrl)) {
        if ((Invoke-RestMethod "$url/health" -TimeoutSec 5).status -ne 'ok') { throw "Unhealthy host: $url" }
    }
    if (-not (Test-Path -LiteralPath $instance.storage -PathType Container)) { throw 'Isolated storage was not created.' }
    New-Item -ItemType Junction -Path (Join-Path $instance.storage 'test-junction') -Target $outside | Out-Null
    $removed = & $cleanup $instance.instanceId | ConvertFrom-Json
    if ($removed.state -ne 'Removed' -or (Test-Path -LiteralPath $instance.logDirectory)) {
        throw 'Instance directory was not removed.'
    }
    if (-not (Test-Path -LiteralPath $marker) -or $sentinel.HasExited) { throw 'Cleanup affected unrelated resources.' }
    $worktrees = & git -C $root worktree list --porcelain
    if ($LASTEXITCODE -ne 0 -or @($worktrees | Where-Object { $_ -like "worktree *" -and [IO.Path]::GetFullPath($_.Substring(9)) -eq $instance.worktree }).Count -ne 0) {
        throw 'Isolated worktree remains registered.'
    }
    foreach ($url in @($instance.apiUrl, $instance.webUrl)) {
        $port = ([uri]$url).Port
        if (@(Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue).Count -ne 0) {
            throw "Isolated listener remains on port $port."
        }
    }
    if ((& $cleanup $instance.instanceId | ConvertFrom-Json).state -ne 'Removed') { throw 'Repeated cleanup failed.' }
    Write-Output 'PASS: isolated instance startup and cleanup'
} finally {
    try {
        if ($null -ne $instance -and (Test-Path -LiteralPath $instance.logDirectory)) {
            & $cleanup $instance.instanceId | Out-Null
        }
    } finally {
        if ($null -ne $sentinel) {
            try { if (-not $sentinel.HasExited) { $sentinel.Kill(); $sentinel.WaitForExit() } }
            finally { $sentinel.Dispose() }
        }
        Remove-Item -LiteralPath $outside -Recurse -Force
    }
}
