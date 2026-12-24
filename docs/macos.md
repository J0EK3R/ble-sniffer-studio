# ble-sniffer-studio on macOS

The package `ble-sniffer-studio-app-osx-arm64.zip` (Apple silicon; `osx-x64` for Intel is published but was never started) contains `ble-sniffer-studio.app`: the same UI as
on Windows (Photino.Blazor on WKWebView), the same host (MCP, MQTT, web UI), no login. Needs macOS 12 or newer; nothing else to install.

> Status: the bundle is built and ad-hoc signed in CI and CI tries to start it (best effort). **It was never run on a real Mac.** Use the
> [checklist](linux-macos-checklist.md) and report what differs.

## First start (Gatekeeper)

The app is signed ad hoc (valid signature, no developer account) and **not notarised**, so macOS asks once:

1. Unpack the ZIP, drag `ble-sniffer-studio.app` to Applications.
2. Either remove the download mark in Terminal: `xattr -dr com.apple.quarantine /Applications/ble-sniffer-studio.app`,
   or open the app once (it is refused), then System Settings > Privacy & Security > "Open Anyway". (Newer macOS versions removed the
   right-click "Open" bypass; the exact wording may differ and is to be confirmed by the first tester.)

## Serial port and dongle

Ports are the callout devices `/dev/cu.usbmodem*`. The dongle is found by its USB id from `ioreg` without configuration. The parser of the `ioreg` output was written
from the documented layout and tested with a hand written sample, not with real output: if the dongle is not found, run
`ioreg -r -c IOUSBHostDevice -l -a > ioreg.xml` and send the file, and use `--port /dev/cu.usbmodemXXXX` meanwhile.

## Known cosmetic issue

The Dock may show a generic "exec" icon and the menu bar the name `ble-sniffer-studio-app` instead of the app icon and name. The bundle executable is a small launcher
that starts the program in `Contents/Resources/app` (needed so that `codesign` accepts the bundle). A variant with the program itself as bundle executable was prepared
but could not be tried in CI (the hosted macOS runners did not start the job within the queue limit in four attempts), so it was dropped. Open.

## Platform services

| Action | How |
|---|---|
| Show in Finder | `open -R <file>` (selects it) or `open <folder>` |
| Choose file / folder / save | native macOS panels |
| Copy to clipboard | `pbcopy` |
| UF2 drive of the firmware update | the Finder mounts it as `/Volumes/UF2BOOT`; found by the scan |

Command line: `ble-sniffer-studio.app/Contents/MacOS/ble-sniffer-studio --simulate`. The headless program is in `ble-sniffer-studio-cli-osx-arm64.tar.gz`.
