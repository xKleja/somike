# Somike

Somike sends the sound of one app, such as Spotify or a browser, into your real microphone. Everyone you talk to
in Discord, a game or a call hears it. You don't change the microphone in those apps, and Somike adds no virtual
audio device.

![Somike playing Spotify into the microphone](docs/images/home.png)

It is a native Windows 11 app that stays next to the clock. This is a fork of
[Eric-MR/somike](https://github.com/Eric-MR/somike), which came up with the idea and wrote the audio engine. The
fork keeps the engine and has a new interface.

## Install

You need Windows 11 on an x64 PC and a microphone.

1. Download `Somike-Setup-<version>.exe` from the [latest release](https://github.com/xKleja/somike/releases/latest)
   and open it.
2. Windows may show "Windows protected your PC", because the setup program is not code-signed. That message means
   that Windows doesn't know the file, not that it found something. You can
   [check the download](#check-the-download), then choose *More info*, *Run anyway*. If *Smart App Control* is on,
   Windows blocks Somike completely, and there is no exception for a single app.
3. Open Somike and follow the steps to set it up on your microphone. It first checks for calls and games, because
   Windows sound stops for a second. Windows asks for permission once.

To update, run the new setup program. It keeps your settings, also those of the original Somike 1.0.

### Check the download

Every release is built by GitHub from the code in this repository. With the [GitHub CLI](https://cli.github.com)
you can prove that for your file:

```powershell
gh attestation verify Somike-Setup-2.0.0.exe --repo xKleja/somike
```

Or compare the output of `Get-FileHash Somike-Setup-2.0.0.exe` with `SHA256SUMS.txt` in the release.

## Use

Pick the app that others should hear and choose **Start**, in the window or with **Ctrl+Alt+M** from anywhere. If the app
isn't running, Somike waits for it.

![The small window next to the clock](docs/images/flyout.png)

- A click on the icon next to the clock opens the most important controls. While music plays, you also see the
  song with its cover, and can pause or skip it.
- The icon shows the state. Microphone: not sending. Microphone with a moon: waiting for the app. Filled microphone:
  sending. Microphone with an x: something needs your attention.
- Closing the window keeps Somike running. To quit, right-click the icon.
- **All system audio** also sends the voices of the people in your call back to them. Pick a single app instead.
- To mute only yourself, switch off **Send my voice too** in Somike. Muting in the call or game also mutes the app.
- If music sounds thin or cuts out for others, turn off noise suppression in the app you talk in.

**My mic** changes your own voice in every app: volume, noise suppression, a noise gate and more. This keeps working
while Somike is closed.

![The My mic page](docs/images/mic.png)

There is also a soundboard for short sounds, from your own files or from an online search.

## Privacy

Somike has no account and no telemetry, and never records your microphone or the app's sound. It goes online for
three things:

- Once a day it asks GitHub for a newer version. It only tells you; it downloads nothing. You can turn this off in
  Settings.
- If a music player shares no cover, and only while the small window is open, it looks one up at
  [MusicBrainz](https://musicbrainz.org) and the [Cover Art Archive](https://coverartarchive.org), and sends them the
  title, artist and album. You can turn this off in Settings.
- When you search for, preview or add an online sound, it contacts [Openverse](https://openverse.org),
  [Myinstants](https://www.myinstants.com) and the sites that host the sounds. Myinstants currently turns down
  searches from apps, so Somike also offers to open the search there in your browser.

These sites see your IP address, as with any visit. Your settings, sounds, logs and found covers are in
`%LOCALAPPDATA%\Somike` and stay on your PC.

## Limits

- **Games with anti-cheat.** Somike doesn't touch games: it adds an effect to your microphone, inside the Windows
  audio engine. But nobody except the makers of an anti-cheat can say what it accepts, so there is no promise. If
  you can't risk an account, don't use Somike with it.
- **Apps that take the microphone for themselves** (exclusive mode, mostly music production software) skip all
  Windows effects, so they get your voice without the app's sound.
- **Other effects on the microphone.** Windows effect packs such as Voice Clarity can keep Somike from running. Somike
  tells you, and switches such a pack off when you set it up; removing Somike brings it back.
- **Driver and Windows updates** can remove Somike from the microphone. It notices and offers a repair.
- **Not supported:** Windows 10, which can't capture a single app, and ARM64 PCs, whose audio engine can't load
  Somike's effect.
- On Windows N editions the soundboard needs the *Media Feature Pack*.

## Uninstall

*Settings*, *Apps*, *Installed apps*, *Somike*, *Uninstall*. Every microphone gets its original settings back, and you
choose whether to keep your sounds and settings. To remove Somike from a microphone without uninstalling, use Somike's
settings.

## Build

You need Visual Studio 2022 or its Build Tools with C++, CMake, the .NET 10 SDK and Inno Setup 6.7.

```powershell
./scripts/publish.ps1 -Installer
```

This builds and tests everything and puts the setup program into `build/installer`. More in
[docs/building.md](docs/building.md). How it works is described in [docs/architecture.md](docs/architecture.md),
and why it is done this way in [docs/feasibility.md](docs/feasibility.md).

Problems and ideas are welcome as [issues](https://github.com/xKleja/somike/issues), security problems please
[in private](SECURITY.md).

## Licence

[MIT](LICENSE), copyright Eric-MR and the Somike contributors. Somike contains
[software by others](THIRD-PARTY-NOTICES.md).
