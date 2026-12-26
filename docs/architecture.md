# Architecture

## Processes and data flow

```
+--------------------------- user session -----------------------------+
| Somike.exe (unelevated): WinUI 3 app (src/ui, C#)                    |
|     |  JSON messages over a C ABI (engine-contract.md)               |
| somike_engine.dll, on its own thread:                                |
|   EngineSession (commands, hotkeys, setup) + SoundboardBridge        |
|     -> AppController (UI-free app logic, settings)                   |
|          |- Soundboard (library, decode cache, search, downloads)    |
|          |     |- dsp::VoiceMixer  (5 ms fades)                      |
|          |     '- core::RenderStream -> speakers (monitor, optional) |
|          '- core::Router                                             |
|               |- core::LoopbackCapture  <- WASAPI process loopback   |
|               |     (MMCSS "Audio" thread, 48 kHz stereo float)      |
|               |- pump thread (sounds while no app audio flows)       |
|               '- dsp::RingWriter ----------------+                   |
+---------------------------------------------------|------------------+
                                                    v
                      %ProgramData%\Somike\ring-v1.bin  (memory-mapped)
                                                    ^
+------------------- audiodg.exe (Windows Audio) ---|------------------+
| once per microphone, before the split into modes: |                  |
|   driver -> EFX (endpoint fx): somike_apo.dll     |                  |
|                              InjectorApo (COM)    |                  |
|                                -> dsp::CaptureEffect                 |
|                                  1. dsp::VoiceChain (the user's own voice)
|                                  2. dsp::Injector |                  |
|                                     |- dsp::RingReader  -------------+
|                                     |- dsp::LinearResampler (rate + drift)
|                                     '- dsp::MixInto (channels, gains)
+----------------------------------------------------------------------+

somike-apoctl.exe (elevated via UAC, one-time):
  deploy DLL to %ProgramFiles%\Somike, register COM/APO, create ring file
  with DACL. Then stop Audiosrv, edit FxProperties with backup, start it and
  try the microphone. Reports back through a named pipe.
```

## Modules

| Library / binary | Responsibility | Depends on |
|---|---|---|
| `somike::protocol` (header-only) | Shared-memory layout, constants, APO identity | - |
| `somike::dsp` | Ring writer/reader, resampler, mixer, `Injector`; soundboard `VoiceMixer`, offline sinc converter, `FramePacer` and `PumpScheduler` (when the soundboard pump writes); `CaptureEffect` (all the APO does), `VoiceChain` (high-pass, RNNoise, volume, gate, compressor, limiter; ADR 0007) and the voice settings transport. **No Win32**, fully unit-tested | protocol, RNNoise |
| `somike::common` | RAII handles, HRESULT text, registry, file mapping, paths, logging. No shell32/user32 (linked into the APO) | protocol |
| `somike::installer` | Endpoint IDs, FxProperties snapshot, **pure install planner**, elevated operations with backup/restore | common, dsp |
| `somike::core` | Device + session enumeration, process-loopback capture, `Router` (ring producer, mixes the soundboard in), audio file decoding (Media Foundation), `RenderStream` (playback on the default device), settings, injector status, elevated-tool launcher | common, dsp, installer |
| `somike_apo.dll` | COM APO shell around `dsp::CaptureEffect` | dsp, common |
| `somike-apoctl.exe` | CLI: list/status/install/uninstall | core, installer |
| `somike_app_core` | `AppController` (plug-and-play logic: app grouping by process tree, live state machine with auto re-attach), `app_state` (the UI's JSON messages, unit-tested), icon cache; `Soundboard` (library file, imports, decode cache, Openverse and Myinstants catalogue, WinHTTP downloads, background `TaskRunner`) and its `SoundboardBridge` | core |
| `somike_engine.dll` | C ABI ([somike_engine.h](../src/engine/somike_engine.h)); `EngineThread` (apartment, message loop, command queue, lifetime), `EngineSession` (what each command does, what is reported when) | app_core |
| `Somike.exe` (`src/ui`) | The WinUI 3 app. Never touches audio APIs | somike_engine.dll at run time |

Rules of thumb: logic goes into the lowest layer that can hold it, and pure
logic (planning, DSP, protocol, settings codec) is separated from I/O so it
can be tested without hardware or administrator rights.

## Threading and real-time rules

- **APO (`APOProcess`)**: real-time thread of the audio engine. No allocation,
  locks, logging, system calls (except `GetTickCount64`) or exceptions.
  Buffers are allocated in `LockForProcess`, and the file is mapped there too.
- **Capture thread** (`LoopbackCapture`): event-driven WASAPI loop on an MMCSS
  "Audio" thread; mixes the soundboard into each block, writes to the ring and
  heartbeats every <=100 ms.
- **Pump thread** (`Router`, started by the first sound): while sounds play
  and no app audio arrived for 30 ms, writes the sounds every 10 ms (high
  resolution waitable timer) at the pace of the system clock (`FramePacer`).
  After a pause it leads in with 30 ms of silence, so the APO's re-priming
  reader skips silence instead of the start of the sound. Keeps the session
  open for 1.5 s after the last sound. Exactly one of capture thread and pump
  writes at a time (`write_mutex_`).
- **Soundboard**: decoding and downloads run on `TaskRunner` workers (COM MTA);
  results come back to the engine thread. The monitor
  output (`RenderStream`) opens on demand and closes after 3 s of silence.
- **Microphone page** (`VoiceController`): publishes the voice settings when they
  change and restores them if the ring has lost them. While the page is
  on screen, a capture thread (`MicCapture`) keeps the selected microphone
  open and the UI gets levels every 50 ms; "hear myself" passes the audio to
  a `RenderStream` through a lock-free FIFO. Both stop when the page or window
  is hidden.
- **Engine thread** (STA with a hidden message-only window): owns
  `AppController` and ticks it every 250 ms (sources every 1.5 s, injector
  status every 1 s, both six times slower while nobody looks and nothing is
  live); pushes JSON only when it changed. Messages that arrive while a COM or
  shell call pumps are put off, so state never changes underneath a caller.
  `Router` calls are serialised by a mutex.
- **Setup**: the elevated helper is awaited on a worker thread nobody waits
  for, because the permission prompt can stay open for any time.
  `somike_destroy` waits up to 8 s for the engine thread and then leaves it
  behind silenced, so a stuck audio service cannot block the app's exit.
- **Cross-process**: one producer, any number of consumers. Each APO instance
  (one per microphone: as the endpoint effect it runs before Windows splits
  the signal into the default/communications/raw streams) keeps its own read
  position, so no consumer ever writes control data. See
  [ipc-protocol.md](ipc-protocol.md).

## Failure model: "never break the microphone"

| Situation | Behaviour |
|---|---|
| Ring file missing / unmappable / incompatible version | APO passes the mic through |
| App not routing, crashed, or hung (heartbeat > 500 ms) | pass-through at full mic gain (a crash while "mute my voice" was on cannot leave the mic muted) |
| The engine hangs | the audio threads notice that it stopped answering for 5 s, end the session, and continue when it answers again |
| Crash or power loss while live, then a reboot | the ring file still says "streaming", but its heartbeat lies in the future of the restarted clock: ignored |
| Another Windows account | has no access to the ring until it runs setup itself |
| Windows selects an effect pack again (Voice Clarity) | reported as `effectPack`; setup repairs it |
| No voice settings published, or a write in progress | no voice processing, or the previous settings |
| Microphone format the noise suppression can't handle (over 8 channels, unusual rate) | only that stage is skipped |
| An older APO is still loaded after an update | it ignores the voice settings; the app notices missing levels and offers **Repair** |
| Setup, repair or removal fails at any point | the settings are only written while Windows Audio is stopped, the microphone is opened once afterwards, and if that fails the way back is the same ([ADR 0010](adr/0010-changing-a-microphone-safely.md)) |
| Ring runs dry | silence padding, re-prime to the target latency |
| Consumer far behind (> 150 ms) | jump to the target latency (40 ms) |
| Clock drift between source and microphone | proportional controller nudges the resampling ratio (max +-0.5 %) |
| Garbage in shared memory | indices masked with compile-time constants, gains sanitised, output clamped and NaN-free |
| Unsupported format | APO still locks and passes through (failing would count towards Windows disabling effects) |

## What a muted microphone still sends

Somike adds sound inside Windows, at the endpoint effect. What comes after that point can still silence it.

| Who mutes | Is the sent app heard? |
|---|---|
| "Send my voice too" is off | Yes, while Somike sends. The effect itself turns the voice off |
| Windows, and the device has a hardware mute (`micMuteInDevice`) | Expected: the device sends silence, the effect adds to it. Not measured yet |
| Windows, in software | Not known: it is not documented whether Windows applies this before or after the effect |
| A button on the microphone | Usually, if the microphone keeps running and sends silence. Not if it stops its stream or disconnects. Some buttons switch the mute in Windows instead: see above |
| The call app or game | No. It gets the sound and does not pass it on. The same goes for push-to-talk that is not pressed |

## Extension points (roadmap)

- **Code signing**: required for Smart App Control / WDAC machines, which
  block unsigned binaries (including the APO in `audiodg.exe`). The setup
  program (Inno Setup, `packaging/somike.iss`) and every binary would be
  signed in `release.yml` before the smoke tests, e.g. with Azure Trusted
  Signing.
- **Multiple sources mixed**: the soundboard already shares the ring with the
  routed app (ADR 0006); several `LoopbackCapture` instances could join the
  same mix.
- **Better resampler**: replace `LinearResampler` (same interface) with a
  polyphase/windowed-sinc implementation.
- **Wrap OEM effects**: load the original driver APO inside `somike_apo.dll`
  and process it first (Equalizer APO's approach) instead of composite chains.
- **Per-endpoint diagnostics / per-consumer targeting**: protocol v2.
- **Virtual-device fallback**: a different consumer of the same ring and
  `dsp::Injector` (see feasibility study, section 5).
