## What and why

<!-- What does this change, and why? Link the issue: "Fixes #123". -->

## How it was tested

- [ ] `./scripts/publish.ps1` (engine with warnings as errors, unit tests, app)
- [ ] Pages looked at with `./scripts/build-ui.ps1 -Screenshots build/shots`, if the interface changed
- [ ] On a real microphone (`somike-selftest --modes`), if the audio effect, routing or installer code changed

## Checklist

- [ ] `CHANGELOG.md` updated under *Unreleased* for changes that users notice
- [ ] Nothing that allocates, locks, logs or does I/O is reachable from `APOProcess`
