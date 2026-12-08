# Resolve the actual build output without assuming its directory layout.
function Get-MezhsTargetPath([string]$Project, [string]$Configuration = 'Release') {
    $result = @(& dotnet msbuild $Project -nologo -getProperty:TargetPath "-p:Configuration=$Configuration")
    if ($LASTEXITCODE -ne 0 -or $result.Count -ne 1 -or
        -not [IO.Path]::IsPathRooted($result[0])) {
        throw "Cannot resolve build target for '$Project' ($Configuration)."
    }
    return $result[0]
}
