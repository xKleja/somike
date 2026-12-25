# Building, testing and releasing

## What you need

- Windows 11 x64
- Visual Studio 2022 or newer, or its Build Tools, with *Desktop development with C++* and the Windows SDK 10.0.26100
- CMake 3.25+ and Ninja. Visual Studio brings both; the scripts find its Ninja, CMake must be on `PATH`
  (`winget install Kitware.CMake`)
- The [.NET 10 SDK](https://dotnet.microsoft.com/download). If `dotnet` on `PATH` is an older one, set `SOMIKE_DOTNET`
  to the right `dotnet.exe`
- For the setup program: Inno Setup 6.7+ (`winget install JRSoftware.InnoSetup`)
- PowerShell 7 and, for the first build, network access: GoogleTest, nlohmann/json and RNNoise are fetched and
  hash-checked by CMake, the .NET packages come from nuget.org

## Scripts

| Command | Result |
|---|---|
| `./scripts/build.ps1` | Engine, debug build and unit tests, in `build/debug/bin` |
| `./scripts/build.ps1 -Preset ci` | Engine as in CI: release, warnings are errors, in `build/ci/bin` |
| `./scripts/build-ui.ps1` | App in `build/ui`, for development |
| `./scripts/build-ui.ps1 -Screenshots build/shots` | The same, plus pictures of the pages with demo data |
| `./scripts/publish.ps1` | Engine (`ci`), tests and app as they are shipped, in `build/payload` |
| `./scripts/publish.ps1 -Installer` | The same, plus `build/installer/Somike-Setup-<version>.exe` |

`-Jobs 4` limits how many processors a build uses. Files:

| File | What it is |
|---|---|
| `Somike.exe` | The app (`src/ui`, C# and WinUI 3) |
| `somike_engine.dll` | The engine: finds apps, captures sound, soundboard, hotkeys ([contract](engine-contract.md)) |
| `somike_apo.dll` | The audio effect that Windows loads into `audiodg.exe` |
| `somike-apoctl.exe` | Sets Somike up on microphones and removes it; the part that needs administrator rights |
| `somike-selftest.exe` | Checks the whole chain on a real microphone |

The app contains .NET and the Windows App SDK. `src/ui/Somike.csproj` keeps that small: only the WinUI packages,
unused code trimmed, one language. Trimming leaves `Somike.dll` itself alone, but the published app can still behave
differently from a development build, so check changes with `publish.ps1` too.

## Working on the interface

`Somike.exe --demo` runs with made-up devices and apps and never touches audio. `--demo live`, `--demo setup` and
others show certain states, see `src/ui/Engine/DemoEngine.cs`. `--screenshot file.png --page mic --theme dark` draws
a page off screen and ends.

## Trying the audio effect

```powershell
cd build/ci/bin
./somike-apoctl list                      # microphones
./somike-apoctl install --dry-run         # what would change
# in an elevated shell; sound stops for a second:
./somike-apoctl install --restart-audio
./somike-apoctl status                    # "consumer (APO): last seen N ms ago"
./somike-apoctl uninstall --all --restart-audio
```

The effect only runs while an app uses the microphone.

- `somike-selftest` plays a quiet 1 kHz tone, routes it, records the microphone and prints the level. Expect
  `RESULT: PASS`. `--modes` checks every way in which apps record; Discord uses raw mode. Leave calls first.
- The effect logs what happens outside of audio processing to `%ProgramData%\Somike\apo.log`. It doesn't use
  `OutputDebugString`: with a listener attached, calls can block for seconds, and Windows then turns off all effects.
- To debug it, attach an elevated debugger to `audiodg.exe` while an app records. Breakpoints in `APOProcess` stop
  all sound.
- If Windows turned effects off after a failure, `somike-apoctl status` says "Audio enhancements: DISABLED".
  `install` turns them on again.
- Engine log: `%LOCALAPPDATA%\Somike\somike.log`. Crashes of the app: `crash.log` in the same folder.

With *Smart App Control* on, Windows runs no unsigned programs. That includes your own builds and the unit tests, so
build on a PC without it or in CI.

## Testing the setup program

[`scripts/smoke-test.ps1`](../scripts/smoke-test.ps1) installs a setup program, checks files, permissions and
registration, opens every page, updates over the running app and uninstalls. It changes the machine and removes
Somike, so it only starts on GitHub's machines or where `SOMIKE_TEST_MACHINE` is set.

CI runs it for every push to `main` and every pull request on Windows Server 2025 (the base of Windows 11 24H2),
once from nothing and once over the original Somike 1.0.0. It also checks that setup refuses Windows older than 11
and ARM64. These machines have no microphone, so the sound itself needs `somike-selftest --modes` on real hardware.

For work on the packaging alone, `publish.ps1 -DryRun -Installer` accepts missing files and marks the result with
`-dryrun`.

## Releases

1. Set the version in `CMakeLists.txt` and in `src/ui/Somike.csproj`. A test version has a suffix such as `-beta.1`:
   `SOMIKE_VERSION_SUFFIX` in the first, part of `<Version>` in the second.
2. Give the changes in `CHANGELOG.md` a heading `## [x.y.z] - YYYY-MM-DD` and update the links at the end.
   `./scripts/release-notes.ps1 -Version x.y.z -OutFile build/notes.md` shows the release text.
3. Merge to `main`, then `git tag -a v2.0.0 -m "Somike 2.0.0"` and `git push origin v2.0.0`.

[`release.yml`](../.github/workflows/release.yml) stops if the tag, both versions and the changelog don't match. It
builds, tests and smoke-tests like CI, then publishes the setup program, the debug symbols and `SHA256SUMS.txt`
with an attestation that says from which commit GitHub built them. Versions with a suffix become pre-releases,
which the update check of the app doesn't offer.

The files are not code-signed.
