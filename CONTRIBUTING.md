# Contributing

Reports from real setups help most: which microphones, apps and Windows builds work, and which don't.

- Something is broken: open a [bug report](https://github.com/xKleja/somike/issues/new?template=bug_report.yml) with
  the output of `somike-apoctl status`.
- It works, or doesn't, with your microphone or app: a
  [compatibility report](https://github.com/xKleja/somike/issues/new?template=compatibility.yml) takes a minute.
- A security problem: see [SECURITY.md](SECURITY.md).

Everyone follows the [code of conduct](CODE_OF_CONDUCT.md).

## Build and test

```powershell
./scripts/build.ps1                             # engine, debug, with unit tests
./scripts/build.ps1 -Preset ci                  # engine as in CI: release, warnings are errors
./scripts/build-ui.ps1 -Screenshots build/shots # app, and a picture of every page with demo data
./scripts/publish.ps1 -Installer                # everything, up to the setup program
```

See [docs/building.md](docs/building.md) for what you need and for debugging.

## Rules

1. **Layers.** Dependencies point one way: `protocol` <- `dsp` <- `common` <- `installer` <- `core` <- `app` <-
   `engine`. The audio effect (`src/apo`) uses only `protocol`, `dsp` and `common`. The app (`src/ui`, C#) talks to the
   engine only through [docs/engine-contract.md](docs/engine-contract.md). Put logic where it can be unit-tested.
2. **The audio effect must never fail.** Code reachable from `APOProcess` doesn't allocate, lock, log, do I/O or
   throw, and treats shared memory as untrusted. When in doubt it passes the microphone through. After repeated
   failures Windows turns off all effects of the device.
3. **The shared file has a version.** Changes to the layout or meaning of
   `src/protocol/include/somike/protocol/shared_ring.h` raise `kVersion` and update
   [docs/ipc-protocol.md](docs/ipc-protocol.md).
4. **No silent system changes.** Changes to the registry or system files go through `somike-apoctl`, which backs up
   what it changes and has `--dry-run`. The app says what will happen first.
5. **Native interface.** Stock WinUI 3 controls and theme resources, short plain texts, usable with the keyboard and
   a screen reader.

## Commits and pull requests

- Branch from `main` and open a pull request against it; CI must pass.
- Use [Conventional Commits](https://www.conventionalcommits.org/) (`feat:`, `fix:`, `docs:`, `build:`, `ci:`).
- One change per pull request, with tests for new logic.
- Add what users notice to `CHANGELOG.md` under *Unreleased*, and important design decisions to `docs/adr/`.
