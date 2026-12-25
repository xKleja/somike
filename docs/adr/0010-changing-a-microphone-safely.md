# ADR 0010: Changing a microphone without breaking it

- Status: accepted
- Date: 2026-12-25

## Context

On the first real PC, setup wrote the new effect settings and then could not
restart Windows Audio: `RtkAudioUniversalService` depends on it, and Windows
refuses to stop a service that others need (0x8007041B). The audio engine kept
running with settings it had not started with. For minutes the microphone
failed to open with 0x887C003A. The code is in no SDK header and in no public
document; facility 0x87C is not the one of the audio client API (0x889) or of
audio effects (0x87D).

## Decision

One order for setup, repair, removal and updates of the effect
(`installer/audio_change.h`):

1. Open the microphone once, to know how it was before.
2. Check that Windows Audio and every service that depends on it, directly or
   not, may be stopped and started again. Otherwise nothing is changed.
3. Stop them, write the settings, start them. The engine never runs with
   settings it did not start with.
4. Open the microphone in shared mode, standard and raw. Nothing is recorded.
5. If it does not open: stop, write the settings from before, start, try
   again. If those do not work either (a repair), write the settings from
   before Somike.

"Does not open" leaves out what effects cannot cause: privacy settings, an app
that uses the microphone alone, an unplugged device. Raw mode counts only if it
worked before.

`somike-apoctl install` and `uninstall` only write together with
`--restart-audio`. `uninstall --force` is the way out for a PC where Windows
Audio can never be stopped: it only writes and asks for a restart of the PC.
The setup program offers it as "Remove anyway".

| Exit code | Meaning |
|---:|---|
| 0 | done, and the microphone opens |
| 1 | not done; the microphone is as before, or without Somike. Sound works |
| 3 | not done; the driver has an effect (choose a strategy) |
| 5 | done, but restart the PC: another audio service did not start again, or `--force` |
| 6 | not done, and restart the PC: sound or a service did not come back, or a setting could not be put back |

The last line of the output is a sentence for the user. The app shows it.

## Consequences

- Sound stops for about as long as Windows needs to stop and start the
  services: 2.3 s on that PC, before writing moved in between. Time limits:
  5 s for each service to stop, 10 s for Windows Audio, 30 s to start it again.
- If the helper itself is killed between stop and start, Windows Audio stays
  stopped until the PC restarts.
- Setup opens the microphone twice for a moment. Windows may show its
  microphone symbol.
