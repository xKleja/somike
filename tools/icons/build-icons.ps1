<#
.SYNOPSIS
    Rebuilds the app icon from tools/icons/app and draws the comparison sheets in build/icons. The tray icon has no files:
    Somike draws it from the icon font of Windows.
#>
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath("$PSScriptRoot\..\..")
$dotnet = if ($env:SOMIKE_DOTNET) { $env:SOMIKE_DOTNET } else { 'dotnet' }
& $dotnet build "$PSScriptRoot\icons.csproj" -o "$root\build\icons\tool" -v quiet --nologo
if ($LASTEXITCODE) { throw "Icon tool build failed ($LASTEXITCODE)" }
& $dotnet "$root\build\icons\tool\somike-icons.dll" $root
if ($LASTEXITCODE) { throw "Icon tool failed ($LASTEXITCODE)" }
