# Platforms and packaging

| Target | Project | Status |
|---|---|---|
| Windows desktop | `BleSnifferStudio.App.Windows` (WPF + BlazorWebView, WMI port detection) | builds in CI, needs the checklist run on a real PC |
| Windows / Linux headless | `BleSnifferStudio.Cli` (`ble-sniffer-studio`) | tested on Linux, built on Windows in CI |
| any browser | web UI served by the running program | tested with headless Chromium |
| macOS / Linux desktop | not built; use the CLI and a browser | possible later with another shell on the same UI library |

## Firmware update

Windows flashes the dongle from Settings > Dongles > Firmware (the UF2BOOT drive appears by itself). Linux and macOS flash if the desktop has mounted the
drive; otherwise they check and download and the file is copied by hand. Details: [firmware-update.md](firmware-update.md).

## Building the Windows app

`dotnet build BleSnifferStudio.sln` also compiles the WPF project on Linux (`EnableWindowsTargeting`). The CI job
`publish-windows` runs `scripts/publish-windows.ps1` and uploads three artifacts: the self-contained app, the
framework dependent app (needs the .NET 10 Desktop Runtime) and the self-contained CLI. Each is a ZIP: unpack and run
`ble-sniffer-studio-app.exe` or `ble-sniffer-studio.exe`.

The WebView2 runtime must be installed (included in Windows 11 and current Windows 10).

## Serial port detection

The Windows app lists COM ports through WMI (`Win32_PnPEntity`) to get VID/PID and the product string, so the dongle
(`2FE3:0100`, "XN297L Sniffer") is found without configuration. The CLI uses `System.IO.Ports` and, on Linux, sysfs.

## Token handling on Windows

The app uses `BLE_SNIFFER_MCP_TOKEN` if set, then `[mcp] token_file`, otherwise `%APPDATA%\ble-sniffer-studio\mcp-token.txt`, which it creates
with a random 256 bit value on the first start (the profile directory is private to the user; no DPAPI encryption: the token protects the listener against other
machines, not against other processes of the same user).
