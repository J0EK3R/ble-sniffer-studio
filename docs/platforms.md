# Platforms and packaging

| Target | Project | Status |
|---|---|---|
| Windows desktop | `BleSnifferStudio.App.Windows` (WPF + BlazorWebView, WMI port detection) | built and started in CI (window smoke test); the [checklist](windows-checklist.md) is for a real dongle |
| Linux desktop (x64, arm64) | `BleSnifferStudio.App.Linux` (Photino.Blazor, WebKitGTK) | built, and started in CI on a virtual X display (UI rendered, screenshot); **never run on a real desktop or a Pi** |
| macOS desktop (arm64) | `BleSnifferStudio.App.MacOS` (Photino.Blazor, WKWebView) | built and ad-hoc signed in CI; the app bundle also started on the hosted macOS runner (UI rendered, screenshot). That start test stays non-blocking (`continue-on-error`, failure shown as a warning) until it has proven stable over more runs; **never run on a real Mac by a person** |
| macOS desktop (x64) | same project | published, **never started** |
| Windows / Linux / macOS headless | `BleSnifferStudio.Cli` (`ble-sniffer-studio`) | tested on Linux (x64, arm64) and Windows in CI; Raspberry Pi: [guide](raspberry-pi.md), untested on hardware |
| any browser | web UI served by the running program | tested with headless Chromium |

Linux and macOS share one shell project, `BleSnifferStudio.App.Desktop` (options, host start, window, fallback, command line based services);
the two start projects only add their command lines (about 60 lines each). Like the Windows window the Linux / macOS window talks to the
engine in-process: no login, no listener needed (`--no-mcp` still gives a working window), and the window gets file manager, choose dialogs and clipboard.

## What is tested where

| | Linux (CI) | macOS (CI) | real hardware |
|---|---|---|---|
| port detection | unit tests against a fake sysfs tree (ttyACM and ttyUSB layout), phantom `ttyS*` hidden | unit tests against a hand written ioreg plist (not captured) | **none** |
| window starts, UI renders | yes, Xvfb, `ui-rendered` + screenshot | yes on the hosted runner, `ui-rendered` + screenshot (non-blocking step, passed in the runs so far) | **none** |
| file manager, clipboard, dialogs | command lines unit-tested; no tool is started | command lines unit-tested | **none** |
| systemd unit, udev rule, install script | `systemd-analyze verify`, shellcheck, dry run into a temp root | n/a | **none** (no Raspberry Pi) |
| serial access with a dongle | not possible in CI | not possible in CI | **none** |
| Wayland | not tested (the CI display is X11) | n/a | **none** |

The checklist for the first run on real machines is [linux-macos-checklist.md](linux-macos-checklist.md).

## Firmware update

Windows flashes the dongle from Settings > Dongles > Firmware (the UF2BOOT drive appears by itself). Linux and macOS flash if the desktop has mounted the
drive (`/media/<user>/...`, `/run/media/<user>/...`, `/Volumes/...`); a headless Raspberry Pi mounts nothing: mount the drive by hand below `/media` or copy the
file yourself. Details: [firmware-update.md](firmware-update.md).

## Building

`dotnet build BleSnifferStudio.sln` builds everything on Windows, Linux and macOS without an extra workload (the WPF project compiles on Linux
through `EnableWindowsTargeting`; the Linux / macOS projects are plain `net10.0`).

CI (`.github/workflows/ci.yml`) builds and tests on Linux x64 and arm64, Windows and macOS and uploads these artifacts:

| Artifact | Content |
|---|---|
| `ble-sniffer-studio-app-win-x64`, `-fdd`, `ble-sniffer-studio-cli-win-x64` | Windows ZIPs (see below) |
| `ble-sniffer-studio-app-linux-x64`, `-arm64` | tarball, self-contained window app + `README-linux.txt` + `.desktop` file; needs GTK 3 and WebKitGTK 4.1 from the system ([linux.md](linux.md)) |
| `ble-sniffer-studio-cli-linux-x64`, `-arm64` | tarball, self-contained headless program + `install-linux.sh`, systemd unit, udev rule ([raspberry-pi.md](raspberry-pi.md)) |
| `ble-sniffer-studio-app-osx-arm64`, `-osx-x64` | ZIP with `ble-sniffer-studio.app`, ad-hoc signed, **not notarised** ([macos.md](macos.md)) |
| `ble-sniffer-studio-cli-osx-arm64`, `-osx-x64` | tarball, headless program, ad-hoc signed |
| `screenshot-linux-*`, `screenshot-macos` | what the smoke test saw (for looking at, not a test) |

Linux builds come from `scripts/publish-linux.sh`, macOS from `scripts/package-macos.sh`, Windows from `scripts/publish-windows.ps1`. 32-bit Raspberry Pi OS
(`linux-arm`) is not offered: use the 64-bit OS.

## Building the Windows app

The CI job `publish-windows` runs `scripts/publish-windows.ps1` and uploads three artifacts: the self-contained app, the
framework dependent app (needs the .NET 10 Desktop Runtime) and the self-contained CLI. Each is a ZIP: unpack and run
`ble-sniffer-studio-app.exe` or `ble-sniffer-studio.exe`.

The WebView2 runtime must be installed (included in Windows 11 and current Windows 10).

## Serial port detection

The dongle (`2FE3:0100`, "XN297L Sniffer") is found without configuration on every platform:

- **Windows** (app): WMI (`Win32_PnPEntity`) gives VID/PID and the product string; the CLI uses `System.IO.Ports` names.
- **Linux**: sysfs. `/sys/class/tty/<name>/device` is resolved to its real directory and the parents are walked up to the USB device (`idVendor`, `idProduct`,
  `product`, `manufacturer`, `serial`); this works for `ttyACM` (the link points at the USB interface) and `ttyUSB` (one level deeper). Version 0.7.0 and older
  never read the ids on Linux, so `--list-ports` showed no VID:PID and only "the only serial port" or `--port` worked. The 32 phantom `ttyS*` entries
  of a PC (no `device` link) are hidden from the list and from the automatic selection; a port named with `--port` always works.
- **macOS**: ports are `/dev/cu.*` (the `tty.*` twins are dropped); ids come from `ioreg -r -c IOUSBHostDevice -l -a`. If `ioreg` fails the ports are listed
  without ids and the selection falls back to the configured port, a serial number or "the only port".

## Token handling

The Windows app uses `BLE_SNIFFER_MCP_TOKEN` if set, then `[mcp] token_file`, otherwise `%APPDATA%\ble-sniffer-studio\mcp-token.txt`, which it creates
with a random 256 bit value on the first start (the profile directory is private to the user; no DPAPI encryption: the token protects the listener against other
machines, not against other processes of the same user). On Linux and macOS the same file lives in `$XDG_CONFIG_HOME/ble-sniffer-studio` or `~/.config/ble-sniffer-studio`.
