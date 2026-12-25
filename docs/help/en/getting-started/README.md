# Getting started

This is the shortest way from a plugged-in dongle to your first captured frames.

## Steps

1. **Plug in the dongle.** The program finds it by itself (USB id `2FE3:0100`, product "XN297L Sniffer").
2. **Start the program.** The Windows app opens its own window. The command line program (`ble-sniffer-studio`) serves the same screens to a browser at `http://127.0.0.1:8780/`.
3. **Open the web UI (browser only).** By default there is no login: open the address the command line program prints. If you switched the login on, it prints a login link instead: open it and press "Log in" (works once, valid 60 minutes). The Windows app needs no login.
4. **Look at the status bar** at the bottom. `link: connected` and `running` mean the dongle captures. Capturing starts by itself unless you switched off "Start capturing when connected" in [Settings > Dongles > Connection](../settings/dongles/README.md). Otherwise press **Start** on the Live page.
5. **Open [Live](../pages/live/README.md).** Choose the mode (BLE or XN297L), and click a row to see its fields and bytes.
6. **Open [Devices](../pages/devices/README.md)** to see which devices are on the air.

No dongle at hand? Start the program with `--simulate`: a simulated dongle sends synthetic traffic, so you can try every page.

## What next

- Follow a Bluetooth connection: [Following a connection](../guides/follow-connection/README.md)
- Record for Wireshark: [Recordings and Wireshark](../guides/recordings-wireshark/README.md)
- Use it from Claude or from another PC: [MCP and access token](../settings/token/README.md), [MCP and web listener, LAN access](../settings/listener/README.md)
- Something is wrong: [Troubleshooting](../troubleshooting/index/README.md)

## Related

- [Help: start and overview](../index/README.md)
- [Status](../pages/status/README.md)
