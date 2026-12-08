set -euo pipefail

project=$(cd "$1" && pwd -P)
branch=$2
git -C "$project" check-ref-format "refs/heads/$branch"
worktree="$project/.gotham/worktrees/$branch"
[[ "$(git -C "$worktree" symbolic-ref --short HEAD)" == "$branch" ]]
[[ -z "$(git -C "$worktree" status --porcelain --untracked-files=no)" ]]
git -C "$worktree" pull --ff-only origin "$branch" >&2

export GOTHAM_PROJECT="$(cygpath -aw "$project")"
export GOTHAM_BRANCH="$branch"
export MSYS2_ARG_CONV_EXCL='*'

powershell.exe -NoProfile -NonInteractive -Command '
    $ErrorActionPreference = "Stop"
    [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
    $start = Join-Path $env:GOTHAM_PROJECT ".gotham/scripts/instance-start.ps1"
    $cleanup = Join-Path $env:GOTHAM_PROJECT ".gotham/scripts/instance-cleanup.ps1"
    $id = $null
    try {
        $status = & $start -Branch $env:GOTHAM_BRANCH | Out-String | ConvertFrom-Json
        $id = $status.instanceId
        $deadline = [DateTime]::UtcNow.AddMinutes(20)
        while ($status.state -eq "Starting" -and [DateTime]::UtcNow -lt $deadline) {
            $status = & $start -InstanceId $id | Out-String | ConvertFrom-Json
        }
        [Console]::Error.WriteLine(($status | ConvertTo-Json -Depth 5 -Compress))
        if ($status.state -ne "Ready" -or $id -cnotmatch "^[0-9a-f]{32}$") {
            throw "Isolated instance did not become ready."
        }
        Write-Output $id
    } catch {
        [Console]::Error.WriteLine($_.Exception.Message)
        if ($id -cmatch "^[0-9a-f]{32}$") {
            try {
                [Console]::Error.WriteLine((& $cleanup -InstanceId $id | Out-String))
            } catch {
                [Console]::Error.WriteLine("Instance cleanup failed: " + $_.Exception.Message)
            }
        }
        exit 1
    }
'
