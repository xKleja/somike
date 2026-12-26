# ADR 0008: WinUI 3 app and a native engine DLL

- Status: accepted
- Date: 2026-12-25

## Context

Somike 2 replaces the WebView2 interface with a WinUI 3 tray app. The capture,
ring and setup code stays C++: it shares the memory layout with the APO
(ADR 0002).

## Decision

- `somike_engine.dll` contains everything but the UI and has four C functions:
  version, create, post, destroy. Both directions carry the JSON messages the
  old UI already used ([engine-contract.md](../engine-contract.md)). A new
  field needs no new function, and either side ignores what it does not know.
- The engine owns a thread. The app may call from any thread and gets every
  message from the engine's.
- The engine shows no windows. The UI asks, picks files and explains; the
  engine checks and does.
- Setup still runs in `somike-apoctl.exe`, so the app never runs elevated. The
  engine starts only the helper in its own folder. The helper writes its
  report into a named pipe whose random name the engine passes. It creates no
  file where the user can write, so no link can redirect an elevated write.
- All native binaries take imported DLLs from System32 only.

## Consequences

- The app needs three native files next to it. A damaged or replaced file in
  that folder is not detected, because the binaries are not signed. Installed
  to Program Files, only administrators can replace them.
- `somike_create_for_test` runs the engine with all files in a given folder.
  It is exported for the tests and is not part of the contract.
