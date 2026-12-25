<#
.SYNOPSIS
    Builds the WinUI app (src/ui). With -Screenshots, also renders every page with demo data.
.DESCRIPTION
    A quick development build; scripts/publish.ps1 makes the build that is shipped. Set SOMIKE_DOTNET to use a
    dotnet.exe that is not on PATH.
.EXAMPLE
    ./scripts/build-ui.ps1
    ./scripts/build-ui.ps1 -Screenshots build/shots
    ./scripts/build-ui.ps1 -Jobs 4
#>
[CmdletBinding()]
param([string]$Configuration = 'Release', [string]$Screenshots, [string[]]$Pages = @('home','mic','soundboard','settings'),
      [string[]]$Themes = @('dark','light'), [string]$Scenario = 'main', [int]$Width = 0, [int]$Height = 0, [switch]$NoBuild,
      [ValidateRange(0, 256)][int]$Jobs = 0)   # parallel build processes; 0 = one per processor
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dotnet = if ($env:SOMIKE_DOTNET) { $env:SOMIKE_DOTNET } else { 'dotnet' }
$out = Join-Path $root 'build\ui'
if (-not $NoBuild) {
    $parallel = @(if ($Jobs) { "-m:$Jobs" })
    & $dotnet build "$root\src\ui\Somike.csproj" -c $Configuration -o $out -v minimal --nologo @parallel
    if ($LASTEXITCODE) { throw "UI build failed ($LASTEXITCODE)" }
}
if ($Screenshots) {
    $dir = [IO.Path]::GetFullPath($Screenshots, $root)
    $jobs = foreach ($page in $Pages) { foreach ($theme in $Themes) {
        $file = Join-Path $dir "$page-$Scenario-$theme$(if ($Width) { "-$Width" }).png"
        $arguments = "--demo $Scenario --screenshot `"$file`" --page $page --theme $theme"
        if ($Width) { $arguments += " --width $Width" }; if ($Height) { $arguments += " --height $Height" }
        @{ File = $file; Process = Start-Process "$out\Somike.exe" $arguments -PassThru }
    } }
    foreach ($job in $jobs) {
        if (-not $job.Process.WaitForExit(30000)) { $job.Process.Kill(); throw "Timed out: $($job.File)" }
        if (-not (Test-Path $job.File)) { throw "No screenshot: $($job.File) (exit $($job.Process.ExitCode))" }
        $job.File
    }
}
