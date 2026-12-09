set -euo pipefail

project=$(cd "$1" && pwd -P)
export GOTHAM_PROJECT="$(cygpath -aw "$project")"
export GOTHAM_INSTANCE="$2"
export MSYS2_ARG_CONV_EXCL='*'

powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -Command '
    $ErrorActionPreference = "Stop"
    [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
    try {
        & (Join-Path $env:GOTHAM_PROJECT ".gotham/scripts/instance-cleanup.ps1") -InstanceId $env:GOTHAM_INSTANCE
    } catch {
        [Console]::Error.WriteLine($_.Exception.Message)
        exit 1
    }
'
