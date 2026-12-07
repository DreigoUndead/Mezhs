# Stop and remove one registered isolated instance. Never target owner processes.
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [string]$InstanceId
)

. (Join-Path $PSScriptRoot 'instance-common.ps1')
Assert-Windows

$directory = Get-InstanceDirectory $InstanceId
if (-not (Test-Path -LiteralPath $directory)) {
    @{ instanceId = $InstanceId; state = 'Removed' } | ConvertTo-Json
    return
}
$manifest = Get-InstanceManifest $directory

# The supervisor owns a Windows Job Object with kill-on-close. Stopping only
# this verified process closes the job and terminates its descendants.
$identity = Get-WorkerIdentity $directory
if ($null -eq $identity) {
    throw "No supervisor identity registered for $InstanceId. Refusing unsafe cleanup; inspect the supervisor logs."
}
$process = Get-VerifiedWorker $directory
if ($null -ne $process) {
    try {
        if (-not $process.HasExited) { $process.Kill() }
        if (-not $process.WaitForExit(15000)) { throw 'Instance supervisor did not stop.' }
    } finally { $process.Dispose() }
}

# Git removes only the registered, detached worktree. Remove any directory
# links themselves first, including links to authorized inactive test profiles.
$repository = Get-RepositoryRoot
$worktree = $manifest.worktree
$registered = @(Invoke-Git $repository @('worktree', 'list', '--porcelain') |
    Where-Object { $_ -like 'worktree *' } |
    ForEach-Object { [IO.Path]::GetFullPath($_.Substring(9)) }) -contains $worktree
if (Test-Path -LiteralPath $worktree) { Remove-IsolatedLinks $worktree }
if ($registered) {
    for ($i = 0; $i -lt 10; $i++) {
        try {
            Invoke-Git $repository @('worktree', 'remove', '--force', $worktree) | Out-Null
            break
        } catch {
            if ($i -eq 9) { throw }
            Start-Sleep -Seconds 1
        }
    }
}

# A failed worktree creation may leave unregistered files. Delete only the
# unique instance directory after removing its reparse points.
Remove-IsolatedLinks $directory
Remove-Item -LiteralPath $directory -Recurse -Force
if (Test-Path -LiteralPath $directory) { throw 'Instance directory still exists after cleanup.' }
@{ instanceId = $InstanceId; state = 'Removed' } | ConvertTo-Json
