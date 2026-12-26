<#
.SYNOPSIS
    Packs build/payload into the setup program Somike-Setup-<version>.exe (Inno Setup 6.7).

.DESCRIPTION
    Run scripts/publish.ps1 first, or let it do both with -Installer. The version is the one of Somike.exe.

.EXAMPLE
    ./scripts/publish.ps1
    ./scripts/build-installer.ps1
#>
[CmdletBinding()]
param(
    [string]$Payload,
    [string]$OutputDir,
    # Packs an incomplete payload to check the script. The result has "-dryrun" in its name.
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
function Get-FullPath([string]$Path, [string]$Default) {
    if (-not $Path) { return Join-Path $root $Default }
    $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
}
$Payload = Get-FullPath $Payload 'build\payload'
$OutputDir = Get-FullPath $OutputDir 'build\installer'

$app = Join-Path $Payload 'Somike.exe'
if (-not (Test-Path $app)) { throw "No Somike.exe in $Payload. Run ./scripts/publish.ps1 first." }
$version = (Get-Item $app).VersionInfo.ProductVersion
if ($version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') { throw "Unexpected version '$version' in $app" }

$iscc = @(
    (Get-Command iscc.exe -ErrorAction SilentlyContinue).Source
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 not found. Install it with: winget install JRSoftware.InnoSetup' }

$name = "Somike-Setup-$version$(if ($DryRun) { '-dryrun' })"
$defines = @("/DAppVersion=$version", "/DAppVersionNumeric=$(($version -split '-')[0])", "/DPayloadDir=$Payload")
if ($DryRun) { $defines += '/DDryRun' }
& $iscc /Qp @defines "/O$OutputDir" "/F$name" (Join-Path $root 'packaging\somike.iss')
if ($LASTEXITCODE) { throw "ISCC failed ($LASTEXITCODE)" }

$setup = Join-Path $OutputDir "$name.exe"
if (-not (Test-Path $setup)) { throw "$setup was not created" }
Write-Host ("Setup program: {0} ({1:N1} MB)" -f $setup, ((Get-Item $setup).Length / 1MB))
