<#
.SYNOPSIS
    Checks the Somike setup program on a clean test machine: install (or update from the original 1.0.0), files,
    permissions and registration, the app, update while it runs, uninstall, nothing left behind.

.DESCRIPTION
    For throwaway machines: CI runs it on fresh GitHub-hosted VMs. It changes the registry, may restart Windows
    Audio and UNINSTALLS Somike at the end. Needs PowerShell 7 and an elevated shell. The VMs have no microphone,
    so the audio path itself is not covered (that is somike-selftest on real hardware).

.EXAMPLE
    ./scripts/smoke-test.ps1 -Setup Somike-Setup-2.0.0.exe
    ./scripts/smoke-test.ps1 -Setup Somike-Setup-2.0.0.exe -UpdateFrom Somike-Setup-1.0.0.exe
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Setup,
    [string]$OutDir = 'smoke-results',
    # An older setup program to install first.
    [string]$UpdateFrom,
    # Setup must refuse this Windows (ARM64, or older than Windows 11).
    [switch]$ExpectRefusal
)

$ErrorActionPreference = 'Stop'
if (-not $env:GITHUB_ACTIONS -and -not $env:SOMIKE_TEST_MACHINE) {
    throw 'This uninstalls Somike and changes Windows. On a test machine, set SOMIKE_TEST_MACHINE=1 first.'
}
$Setup = (Resolve-Path $Setup).Path
New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path
$appDir = Join-Path $env:ProgramFiles 'Somike'
$exe = Join-Path $appDir 'Somike.exe'
$dataDir = Join-Path $env:LOCALAPPDATA 'Somike'
$machineData = Join-Path $env:ProgramData 'Somike'
$uninstallKey = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{88DD7E1A-5478-441D-8444-9CAE45D20948}_is1'
$apoKey = 'HKLM:\SOFTWARE\Classes\CLSID\{B5F655D4-FC22-4DDB-9240-494757B5BF74}'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$shortcut = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\Somike.lnk'
$version = if ((Split-Path $Setup -Leaf) -match '^Somike-Setup-(.+)\.exe$') { $Matches[1] } else { throw "Unexpected file name: $Setup" }

$results = [Collections.Generic.List[object]]::new()
function Test-Step([string]$Name, [bool]$Ok, [string]$Detail = '') {
    $results.Add([pscustomobject]@{ Check = $Name; Ok = $Ok; Detail = $Detail })
    Write-Host "[$(if ($Ok) { 'PASS' } else { 'FAIL' })] $Name$(if ($Detail) { " - $Detail" })"
}
function Wait-Until([scriptblock]$Condition, [int]$Seconds) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        if (& $Condition) { return $true }
        Start-Sleep -Milliseconds 300
    }
    [bool](& $Condition)
}
# Returns the exit code; -1 when it does not finish.
function Invoke-Program([string]$File, [string[]]$Arguments, [int]$Seconds = 300) {
    $process = Start-Process $File -ArgumentList $Arguments -PassThru
    if (-not $process.WaitForExit($Seconds * 1000)) { $process.Kill(); return -1 }
    $process.ExitCode
}
function Invoke-Setup([string]$File, [string]$Log, [string[]]$More = @()) {
    Invoke-Program $File (@('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', "/LOG=`"$OutDir\$Log`"") + $More)
}
function Write-Summary {
    $results | ConvertTo-Json | Set-Content "$OutDir\results.json"
    $failed = @($results | Where-Object { -not $_.Ok }).Count
    $lines = @("### Somike smoke test: $title", '', '| Result | Check | Detail |', '|---|---|---|')
    $lines += $results | ForEach-Object { "| $(if ($_.Ok) { 'pass' } else { '**FAIL**' }) | $($_.Check) | $($_.Detail -replace '\r?\n', ' ' -replace '\|', '/') |" }
    $lines += '', "$($results.Count - $failed) of $($results.Count) checks passed."
    $lines | Set-Content "$OutDir\summary.md"
    if ($env:GITHUB_STEP_SUMMARY) { $lines | Add-Content $env:GITHUB_STEP_SUMMARY }
    Write-Host $lines[-1]
    exit [int]($failed -gt 0)
}

$os = Get-CimInstance Win32_OperatingSystem
$title = "$($os.Caption) (build $($os.BuildNumber), $env:PROCESSOR_ARCHITECTURE)$(if ($UpdateFrom) { ', update from ' + (Split-Path $UpdateFrom -Leaf) })"
Write-Host $title

if ($ExpectRefusal) {
    $code = Invoke-Setup $Setup 'install.log'
    Test-Step 'setup refuses this Windows' ($code -gt 0) "exit code $code"
    Test-Step 'nothing was installed' (-not (Test-Path $appDir) -and -not (Test-Path $uninstallKey))
    Write-Summary
}

# Hosted VMs may ship with Windows Audio stopped; real PCs always run it.
$audio = Get-Service Audiosrv -ErrorAction SilentlyContinue
if ($audio -and $audio.Status -ne 'Running') {
    try { Set-Service Audiosrv -StartupType Automatic; Start-Service Audiosrv } catch { Write-Host "Windows Audio does not start: $_" }
}

# ---------------------------------------------------------------- the version before
if ($UpdateFrom) {
    $code = Invoke-Setup (Resolve-Path $UpdateFrom).Path 'install-old.log' @('/TASKS=setupmic')
    Test-Step 'the old version installs' ($code -eq 0 -and (Test-Path $exe)) "exit code $code"
    $old = Start-Process $exe -PassThru
    Start-Sleep -Seconds 5
    # What 1.0 leaves behind on a PC where it was used.
    New-Item -ItemType Directory -Force "$dataDir\WebView2", "$dataDir\Soundboard" | Out-Null
    'left by 1.0' | Set-Content "$appDir\setup-mic.log"
    'left by 1.0' | Set-Content "$dataDir\WebView2\test.txt"
}

# ---------------------------------------------------------------- install
$code = Invoke-Setup $Setup 'install.log'
Test-Step 'setup succeeds' ($code -eq 0) "exit code $code"
foreach ($file in 'somike_engine.dll', 'somike-apoctl.exe', 'somike_apo.dll', 'somike-selftest.exe', 'Somike.pri',
    'README.md', 'LICENSE.txt', 'THIRD-PARTY-NOTICES.md', 'unins000.exe') {
    Test-Step "installed $file" (Test-Path "$appDir\$file")
}
$names = @(Get-ChildItem $appDir -File | ForEach-Object Name)
Test-Step 'the app is called Somike.exe' ($names -ccontains 'Somike.exe')
$product = if (Test-Path $exe) { (Get-Item $exe).VersionInfo.ProductVersion }
Test-Step "the app is version $version" ($product -eq $version) "$product"
$entry = Get-ItemProperty $uninstallKey -ErrorAction SilentlyContinue
Test-Step 'one entry in Settings, Apps' ($entry.DisplayName -eq 'Somike' -and $entry.DisplayVersion -eq $version -and
    $entry.Publisher -eq 'xKleja') "$($entry.DisplayName) $($entry.DisplayVersion), $($entry.Publisher)"
Test-Step 'Start menu shortcut' ((Test-Path $shortcut) -and
    (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut).TargetPath -eq $exe)
Test-Step 'does not start with Windows by itself' ($null -eq (Get-ItemProperty $runKey -ErrorAction SilentlyContinue).Somike)
if ($UpdateFrom) {
    Test-Step 'the running old version was closed' $old.HasExited
    Test-Step 'files of the old version are gone' (-not (Test-Path "$appDir\setup-mic.log") -and
        -not (Test-Path "$appDir\*.old-*") -and -not (Test-Path "$dataDir\WebView2"))
    Test-Step 'sounds and settings are kept' (Test-Path "$dataDir\Soundboard")
} else {
    Test-Step 'no microphone is touched without asking' (-not (Test-Path $apoKey))
}

# Windows loads these files into its audio engine, so only administrators may change them.
$write = [Security.AccessControl.FileSystemRights]'WriteData, AppendData, Delete, ChangePermissions, TakeOwnership'
$trusted = 'S-1-5-18', 'S-1-5-32-544', 'S-1-3-0', 'S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464'
$loose = foreach ($path in $appDir, $exe, "$appDir\somike_apo.dll", "$appDir\somike_engine.dll", "$appDir\somike-apoctl.exe") {
    if (-not (Test-Path $path)) { continue }
    (Get-Acl $path).GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier]) |
        Where-Object { $_.AccessControlType -eq 'Allow' -and ($_.FileSystemRights -band $write) -and $_.IdentityReference.Value -notin $trusted } |
        ForEach-Object { "$path $($_.IdentityReference.Value)" }
}
Test-Step 'only administrators can change the files' (-not $loose) ($loose -join '; ')

# ---------------------------------------------------------------- tools
$apoctl = "$appDir\somike-apoctl.exe"
$usage = & $apoctl 2>&1 | Out-String
Test-Step "somike-apoctl is version $version" ($usage -match "somike-apoctl $([regex]::Escape($version))\s") ($usage -split "`n")[0].Trim()
foreach ($command in 'list', 'status') {
    & $apoctl $command 2>&1 | Set-Content "$OutDir\apoctl-$command.txt"
    Test-Step "somike-apoctl $command runs" ($LASTEXITCODE -in 0, 1) "exit code $LASTEXITCODE"
}

# ---------------------------------------------------------------- the app
foreach ($page in 'home', 'mic', 'soundboard', 'settings') {
    $png = "$OutDir\$page.png"
    $code = Invoke-Program $exe @('--demo', 'main', '--screenshot', "`"$png`"", '--page', $page) 60
    Test-Step "page $page opens (demo data)" ($code -eq 0 -and (Test-Path $png) -and (Get-Item $png).Length -gt 5KB) "exit code $code"
}
$crashLog = "$dataDir\crash.log"
$app = Start-Process $exe -ArgumentList '--tray' -PassThru
Start-Sleep -Seconds 10
Test-Step 'the app starts with the real engine and keeps running' (-not $app.HasExited)
$second = Invoke-Program $exe @('--tray') 20
Test-Step 'a second start hands over to the first' ($second -eq 0 -and -not $app.HasExited) "exit code $second"
$null = Invoke-Program $exe @('--exit') 20
Test-Step 'Somike.exe --exit ends it' ($app.WaitForExit(15000) -and $app.ExitCode -eq 0) "exit code $($app.ExitCode)"
if (-not $app.HasExited) { $app.Kill() }

# ---------------------------------------------------------------- update while it runs, now with the microphone task
$app = Start-Process $exe -ArgumentList '--tray' -PassThru
Start-Sleep -Seconds 5
$code = Invoke-Setup $Setup 'update.log' @('/TASKS=connectmic')
Test-Step 'update over the running app succeeds' ($code -eq 0) "exit code $code"
Test-Step 'the update closed the app first' $app.HasExited
if (-not $app.HasExited) { $app.Kill() }
Test-Step 'no crash was logged' (-not (Test-Path $crashLog)) $(if (Test-Path $crashLog) { Get-Content $crashLog -TotalCount 3 | Out-String })
Get-ChildItem $dataDir, $machineData -Filter *.log -ErrorAction SilentlyContinue | Copy-Item -Destination $OutDir

# ---------------------------------------------------------------- uninstall while it runs
Set-ItemProperty $runKey Somike "`"$exe`" --tray"
New-Item -ItemType Directory -Force "$dataDir\Soundboard" | Out-Null
$app = Start-Process $exe -ArgumentList '--tray' -PassThru
Start-Sleep -Seconds 5
$null = Invoke-Program "$appDir\unins000.exe" @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$OutDir\uninstall.log`"")
# The uninstaller continues in a copy of itself.
Test-Step 'uninstall removes the program' (Wait-Until { -not (Test-Path $uninstallKey) -and -not (Test-Path $appDir) } 120)
Test-Step 'uninstall closed the app first' $app.HasExited
if (-not $app.HasExited) { $app.Kill() }
Test-Step 'shortcut removed' (-not (Test-Path $shortcut))
Test-Step 'start with Windows removed' ($null -eq (Get-ItemProperty $runKey -ErrorAction SilentlyContinue).Somike)
Test-Step 'audio effect unregistered' (-not (Test-Path $apoKey) -and -not (Test-Path 'HKLM:\SOFTWARE\Somike'))
Test-Step 'ProgramData\Somike removed' (-not (Test-Path $machineData))
Test-Step 'a silent uninstall keeps sounds and settings' (Test-Path "$dataDir\Soundboard")
Write-Summary
