# Engine contract (UI <-> somike_engine.dll)

The WinUI app (`src/ui`, C#) never touches audio APIs. It loads `somike_engine.dll`
([somike_engine.h](../src/engine/somike_engine.h)) and exchanges UTF-8 JSON messages.
Both sides ignore unknown fields and unknown message types. Changing a field needs a
change here, in the engine, in `src/ui/Engine/Messages.cs` and in `DemoEngine.cs`.

The engine owns one thread (STA, message loop, hidden window for global hotkeys). It sends
nothing until it receives `ready`; then it sends every state message once, and afterwards
only changes.

## Engine -> UI

| type | payload |
|---|---|
| `state` | `state`: see below |
| `level` | `value` 0..1: routed app audio, ~20/s while live and `ui.visible` is true |
| `icons` | `icons`: `{ "spotify.exe": "data:image/png;base64,..." }` (only new ones) |
| `toast` | `text`, `tone`: `info` or `err` |
| `app.settings` | `settings`: `liveHotkey` `{vk,mods,label}` (vk 0: none), `liveHotkeyFailed` (another program uses it). Also the answer to every `app.set`, even a refused one |
| `setup.preflight` | `usingMic`: [names], `playing`: [names], `effectPack`: "" or e.g. "Voice Clarity", `enhancementsOff`, `driverEffect` |
| `setup.result` | `action`: `install`/`uninstall`, `id`: the microphone, `outcome`: `ok`/`cancelled`/`refused`/`failed`, `message`, `restartPc` |
| `mic.state` | `settings` `{gainDb,highPass,noiseSuppression,suppression,gate,gateDb,compressor,limiter}`, `monitor`, `test`: `off`/`running`/`noaccess`/`failed` |
| `mic.meter` | `live,effect,effectMissing,level,output,reduction,speech,gateOpen,suppressing` (dB), ~20/s while `mic.visible` |
| `sb.library` | `library`: `ready`, `settings` `{micVolume,monitor,monitorVolume,stopHotkey,stopHotkeyFailed}`, `sounds` [`{id,name,emoji,color,volume,durationMs,hotkey,hotkeyFailed,broken,credit}`] |
| `sb.playing` | `playing` [`{id,pos,len}`], `loading` [id] |
| `sb.results` | `query,page,pageCount,total,error,warning,items` [`{id,title,creator,license,source,url,durationMs,state}`] |
| `sb.online` | `id`, `state`: `idle`/`loading`/`previewing`/`adding`/`added`/`failed` |

`state`:

```json
{ "view": "main|setup",
  "setup": { "busy": false, "message": "", "error": false },
  "mics": [{ "id": "", "name": "Microphone (fifine Microphone)", "isDefault": true, "installed": true }],
  "micId": "", "micMutedInWindows": false, "micMuteInDevice": true,
  "injector": { "installed": true, "enhancementsOff": false, "needsUpdate": false,
                "micInUse": false, "notRunning": false, "effectPack": "" },
  "sources": [{ "id": "spotify.exe", "name": "Spotify", "iconKey": "spotify.exe",
                "running": true, "active": true, "system": false, "voiceChat": false }],
  "sourceId": "spotify.exe",
  "live": { "on": false, "phase": "off|live|waiting|error", "message": "" },
  "gain": 1.0, "muteMic": false }
```

`sources` are apps that opened a sound connection, never all programs. Sound of helper programs (Edge WebView2, ...)
counts for the app behind them. The last 8 apps the user chose stay listed with `running: false` while they are closed.
`sourceId` is "" until something is chosen; it never becomes `system` by itself.

`micMuteInDevice`: a mute in Windows silences the device itself, before Somike's effect, so an app that Somike sends
should still be heard. `false`: Windows mutes in software, and whether that also silences what Somike sends is not known.

`setup.result`: `ok` means that Windows opened the microphone with the new settings. After `failed` the microphone is as
it was before, or runs without Somike; `message` says which, and when the PC has to be restarted. `message` is a whole
text for the user in every case. `restartPc` is true when the PC has to be restarted, which can also
follow `ok`: another audio service did not come back.

`mic.state.test` keeps `noaccess` or `failed` while the engine tries again in the background (after 2, 5, 10, then every
30 s).

`notRunning`: an app records from the microphone, but Windows has not loaded Somike's effect. Windows Audio has to
restart once; running `setup` again does that. (An app that uses the microphone in exclusive mode looks the same:
Windows runs no effects for it.)

`effectPack` is non-empty when a Windows effect pack (e.g. Voice Clarity) is selected on the
microphone and may keep Somike from running; `setup` switches it off and removing Somike brings
it back. While Somike is installed, a non-empty value means Windows selected one again: `setup`
repairs that. `mics[].installed` says that Somike is set up on
that microphone; `injector` describes the selected one. `voiceChat` marks sources whose sound contains other people's voices (Discord,
Teams, ...): the UI warns that they would hear themselves. On the `system` source it is true
while such an app is running; Windows cannot leave single apps out of "all system audio".

`view` is `setup` also when another Windows user installed Somike: this account gets access to
the microphone link by running setup once. `needsUpdate` means that running `setup` again would
improve an installation that works.

## UI -> engine

| cmd | fields |
|---|---|
| `ready` | `hwnd` (number): owner window for the Windows permission prompt |
| `ui.visible` | `value`: main window or tray flyout is on screen. `false` also closes the microphone of the microphone page, ends `hotkey.capture`, and lets the engine look for apps less often |
| `selectSource` / `selectMic` | `id` |
| `forgetSource` | `id`: takes an app that is not running off the list |
| `setLive` | `value`; `toggleLive` takes nothing |
| `setGain` | `value` 0..2 |
| `setMuteMic` | `value`: true sends only the app, without my voice |
| `setup.check` | asks for `setup.preflight`. Setup, repair and removal restart Windows Audio, which interrupts `usingMic` and `playing` |
| `setup` | `strategy`: omitted or `composite` (after `refused`). Also repairs. The UI has confirmed already |
| `uninstall` | `id`: optional, a microphone from `mics`; omitted: the selected one. The UI has confirmed already |
| `refresh`, `openLogs` | |
| `app.set` | `liveHotkey` `{vk,mods,label}` (vk 0 clears). Refused with an error `toast` if the key would break typing or a sound uses it |
| `hotkey.capture` | `value`: true while the UI records a hotkey (global hotkeys pause) |
| `mic.set` | `settings`: any subset |
| `mic.recommended`, `mic.reset`, `mic.openPrivacy` | |
| `mic.visible`, `mic.monitor` | `value` |
| `sb.play`, `sb.stop`, `sb.test`, `sb.remove`, `sb.preview`, `sb.add` | `id` |
| `sb.stopAll`, `sb.openFolder` | |
| `sb.import` | `paths`: [string]. The UI shows the file picker |
| `sb.rename` | `id`, `value` |
| `sb.look` | `id`, `emoji`, `color` |
| `sb.volume` | `id`, `value` 0..2 |
| `sb.move` | `id`, `index` |
| `sb.hotkey` | `id` ("" = stop-all key), `vk`, `mods`, `label` |
| `sb.settings` | any of `micVolume`, `monitor`, `monitorVolume` |
| `sb.search` | `query`, `page` |
| `sb.openLink` | `url` (the engine checks it against an allow list) |
