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
| `app.settings` | `settings`: `liveHotkey` `{vk,mods,label}`, `liveHotkeyFailed`, `onlineSounds` |
| `setup.preflight` | `usingMic`: [names], `playing`: [names], `effectPack`: "" or e.g. "Voice Clarity", `enhancementsOff`, `driverEffect` |
| `setup.result` | `action`: `install`/`uninstall`, `outcome`: `ok`/`cancelled`/`refused`/`failed`, `message` |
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
  "mics": [{ "id": "", "name": "Microphone (fifine Microphone)", "isDefault": true }],
  "micId": "", "micMutedInWindows": false,
  "injector": { "installed": true, "enhancementsOff": false, "needsUpdate": false,
                "micInUse": false, "effectPack": "" },
  "sources": [{ "id": "spotify.exe", "name": "Spotify", "iconKey": "spotify.exe",
                "running": true, "active": true, "system": false, "voiceChat": false }],
  "sourceId": "spotify.exe",
  "live": { "on": false, "phase": "off|live|waiting|error", "message": "" },
  "gain": 1.0, "muteMic": false }
```

`effectPack` is non-empty when a Windows effect pack (e.g. Voice Clarity) is selected on the
microphone and may keep Somike from running. `voiceChat` marks sources whose sound contains
other people's voices (Discord, Teams, ...): the UI warns that they would hear themselves.

## UI -> engine

| cmd | fields |
|---|---|
| `ready` | `hwnd` (number): owner window for the Windows permission prompt |
| `ui.visible` | `value`: main window or tray flyout is on screen |
| `selectSource` / `selectMic` | `id` |
| `setLive` | `value`; `toggleLive` takes nothing |
| `setGain` | `value` 0..2 |
| `setMuteMic` | `value`: replace my voice with the app |
| `setup.check` | asks for `setup.preflight` |
| `setup` | `strategy`: omitted or `composite`. The UI has confirmed already |
| `uninstall` | the UI has confirmed already |
| `refresh`, `openLogs` | |
| `app.set` | any of `liveHotkey` `{vk,mods,label}` (vk 0 clears), `onlineSounds` |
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
