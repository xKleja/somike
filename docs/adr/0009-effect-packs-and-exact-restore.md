# ADR 0009: Windows effect packs, and undoing setup exactly

- Status: accepted
- Date: 2026-12-25

## Context

Windows 11 can assign an *effect pack* to a microphone (Settings: "Audio
enhancements", e.g. Microsoft Voice Clarity). The choice is a value in the
endpoint's `FxProperties`, `{9e6136e0-57ab-4949-b57a-3627be142855},100`, a
`REG_SZ` with the device instance id of the pack:
`SWD\DRIVERENUM\{...}#VocaEffectPack&1&38cf50d&0`. "Device Default Effects"
has no such value. This is undocumented; it was read on Windows 11 build 26200.

Somike needs "Audio enhancements" on. Turning them on for a user who had them
off would also turn the selected pack on, and the pack may run instead of the
endpoint effect that is Somike.

## Decision

- Setup deletes the value and switches enhancements on, in the same plan and
  the same backup as the effect itself. Removal restores both.
- The engine reports a pack that is selected (`effectPack`). While Somike is
  installed that means Windows chose one again; running setup repairs it.
- A backup entry holds the value before and the value we wrote. Removal puts
  the original back only if the value is still ours. Something changed later
  by a driver, Windows or the user stays.
- Repairs keep the originals of the first installation. After a driver update
  that removed Somike, an original survives if its value is still ours.
- A new backup is complete before it replaces the old one. If a value cannot
  be restored, the others are, and the backup stays for another try. What
  happens when setup fails is in [ADR 0010](0010-changing-a-microphone-safely.md).

## Not verified

Unit tests cover this with a private registry hive. On one PC (fifine USB
microphone with Voice Clarity selected and enhancements off) the effect loads
and adds sound in default, communications and raw mode after setup. Nobody has
confirmed yet that

- deleting the value has the same effect as choosing "Device Default Effects",
  and that Windows does not select a pack again by itself (after an update,
  or when the microphone is plugged in again);
- Voice Clarity works again after Somike was removed and Windows Audio
  restarted.
