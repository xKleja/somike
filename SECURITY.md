# Security

Somike runs code inside the Windows audio engine (`somike_apo.dll` in `audiodg.exe`), and setting it up on a microphone
changes the registry with administrator rights. Reports are very welcome.

## Report a problem

Please don't open a public issue. Use
[Report a vulnerability](https://github.com/xKleja/somike/security/advisories/new) on the *Security* tab of this
repository; only the maintainer sees it. Tell us the Somike version, the Windows build, how to reproduce the problem
and what it allows. Once it is fixed, the report is published and names you, unless you prefer otherwise.

If the problem is also in the [original Somike](https://github.com/Eric-MR/somike), say so, so that it can be fixed
there too.

Only the latest release gets fixes.

## Of special interest

- The audio effect reading the shared file `%ProgramData%\Somike\ring-v1.bin`, which it must treat as untrusted.
- What runs with administrator rights: `somike-apoctl` (registry below `MMDevices`, backup in
  `HKLM\SOFTWARE\Somike`) and the setup program, including the user folders that uninstalling can delete.
- Permissions of the files and registry keys that Somike creates.
- What comes from the network: search results, sound files, covers and the answer to the update check.

That the files are not code-signed is known. How to check a download is in the
[README](README.md#check-the-download).
