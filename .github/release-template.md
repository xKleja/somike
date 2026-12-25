{{CHANGES}}

## Install

You need Windows 11 on an x64 PC and a microphone.

1. Download and open **`Somike-Setup-{{VERSION}}.exe`**.
2. The setup program is not code-signed, so Windows may show "Windows protected your PC". Check the download
   first if you like (below), then choose *More info*, *Run anyway*. If *Smart App Control* is on, Windows blocks
   Somike completely.
3. Open Somike, pick an app and follow the steps to connect your microphone.

To update, run the new setup program. Your settings and sounds are kept.

## Check the download

`gh attestation verify Somike-Setup-{{VERSION}}.exe --repo {{REPO}}` (with the
[GitHub CLI](https://cli.github.com)) proves that GitHub built the file from this repository. Or compare
`Get-FileHash Somike-Setup-{{VERSION}}.exe` with `SHA256SUMS.txt`.

`Somike-{{VERSION}}-symbols.zip` is only needed to analyse crashes.
