<#
.SYNOPSIS
    Makes the folder that gets installed: engine (built and tested), app (published) and documents.

.DESCRIPTION
    1. scripts/build.ps1 builds the engine and runs the unit tests.
    2. dotnet publish builds the app (src/ui) self-contained, trimmed and precompiled.
    3. Both go into build/payload, which scripts/build-installer.ps1 packs. The debug symbols go into
       build/symbols.
    Fails when a file is missing or when CMakeLists.txt and src/ui/Somike.csproj name different versions.
    CI runs the same script. Set SOMIKE_DOTNET to use a dotnet.exe that is not on PATH.

.EXAMPLE
    ./scripts/publish.ps1 -Installer      # everything, up to build/installer/Somike-Setup-<version>.exe
    ./scripts/publish.ps1 -Jobs 4
    ./scripts/publish.ps1 -SkipEngine     # reuse the engine from the last run
#>
[CmdletBinding()]
param(
    [ValidateSet('release', 'ci')][string]$Preset = 'ci',
    # Parallel jobs; 0 = one per processor.
    [ValidateRange(0, 256)][int]$Jobs = 0,
    # Also build the setup program.
    [switch]$Installer,
    [switch]$SkipEngine,
    [switch]$NoTests,
    # For work on the packaging only: missing files and different versions are warnings. Never ship the result.
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$engine = Join-Path $root "build\$Preset"
$payload = Join-Path $root 'build\payload'
$symbols = Join-Path $root 'build\symbols'
$project = Join-Path $root 'src\ui\Somike.csproj'
$dotnet = if ($env:SOMIKE_DOTNET) { $env:SOMIKE_DOTNET } else { 'dotnet' }

function Stop-Unless([bool]$Ok, [string]$Message) {
    if ($Ok) { return }
    if ($DryRun) { Write-Warning "$Message (dry run, continuing)" } else { throw $Message }
}

# ---------------------------------------------------------------- engine
if (-not $SkipEngine) {
    & (Join-Path $PSScriptRoot 'build.ps1') -Preset $Preset -NoTests:$NoTests -Jobs $Jobs
}
$engineFiles = 'somike_engine.dll', 'somike-apoctl.exe', 'somike_apo.dll', 'somike-selftest.exe'
$missing = @($engineFiles | Where-Object { -not (Test-Path "$engine\bin\$_") })
Stop-Unless ($missing.Count -eq 0) "Not in $engine\bin: $($missing -join ', ')"

# ---------------------------------------------------------------- version (must be the same in both projects)
$version = ([xml](Get-Content $project -Raw)).SelectSingleNode('/Project/PropertyGroup/Version').InnerText
$header = "$engine\generated\somike\version.h"
$engineVersion = if ((Test-Path $header) -and (Get-Content $header -Raw) -match '#define SOMIKE_VERSION_STRING "([^"]+)"') { $Matches[1] }
Stop-Unless ($engineVersion -eq $version) "CMakeLists.txt says version '$engineVersion', src/ui/Somike.csproj says '$version'"

# ---------------------------------------------------------------- app
foreach ($folder in $payload, $symbols) {
    if (Test-Path $folder) { Remove-Item -Recurse -Force $folder }
    New-Item -ItemType Directory $folder | Out-Null
}
$parallel = @(if ($Jobs) { "-m:$Jobs" })
& $dotnet publish $project -c Release -o $payload -v minimal --nologo @parallel "-p:EngineDir=$($engine.Replace('\', '/'))/bin/"
if ($LASTEXITCODE) { throw "Publishing the app failed ($LASTEXITCODE)" }

# ---------------------------------------------------------------- the rest of the payload
foreach ($file in $engineFiles | Where-Object { $_ -notin $missing }) {
    Copy-Item "$engine\bin\$file" $payload -Force
    $pdb = "$engine\bin\$([IO.Path]::GetFileNameWithoutExtension($file)).pdb"
    if (Test-Path $pdb) { Copy-Item $pdb $symbols }
}
Get-ChildItem $payload -Filter *.pdb -Recurse | Move-Item -Destination $symbols -Force
Copy-Item "$root\README.md", "$root\CHANGELOG.md", "$root\THIRD-PARTY-NOTICES.md" $payload
Copy-Item "$root\LICENSE" "$payload\LICENSE.txt"

# ---------------------------------------------------------------- check
# Somike.pri holds the compiled pages: without it the app closes at once.
$required = $engineFiles + @('Somike.exe', 'Somike.dll', 'Somike.pri', 'coreclr.dll', 'hostfxr.dll', 'Microsoft.ui.xaml.dll',
    'Microsoft.UI.Xaml.Controls.dll', 'Microsoft.WindowsAppRuntime.dll', 'en-us\Microsoft.ui.xaml.dll.mui',
    'licenses\dotnet-license.txt', 'licenses\dotnet-notices.txt', 'licenses\windows-app-sdk-license.txt', 'licenses\windows-app-sdk-notices.txt',
    'README.md', 'CHANGELOG.md', 'LICENSE.txt', 'THIRD-PARTY-NOTICES.md')
$missing = @($required | Where-Object { -not (Test-Path "$payload\$_") })
Stop-Unless ($missing.Count -eq 0) "Not in the payload: $($missing -join ', ')"
$unwanted = @(Get-ChildItem $payload -Recurse -File | Where-Object Name -Match 'WebView2|onnxruntime|DirectML|\.pdb$')
if ($unwanted) { throw "Must not be shipped: $($unwanted.Name -join ', ')" }

$size = Get-ChildItem $payload -Recurse -File | Measure-Object Length -Sum
Write-Host ("Payload: {0} ({1} files, {2:N1} MB, version {3})" -f $payload, $size.Count, ($size.Sum / 1MB), $version)

if ($Installer) { & (Join-Path $PSScriptRoot 'build-installer.ps1') -DryRun:$DryRun }
