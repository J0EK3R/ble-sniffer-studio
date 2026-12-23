<img src="assets/icon/icon-128.png" alt="" width="64" height="64">

# ble-sniffer-studio

C# / .NET 10 application for the nRF52840 BLE / XN297L sniffer dongle: live capture, device table, MCP server for
Claude, MQTT publisher and pcapng recording. It runs as a desktop app (Windows; Linux and macOS are new and untested on real machines),
as a headless command line program (also as a service on a Raspberry Pi) and serves the same UI to a web browser.

![Live view](docs/images/live-light.png)

## Features

- Live frame table with filters, marks, detail view and hex dump; device table; configuration of both radio modes
- Recording (pcapng / pcap) and export of the ring buffer, openable in Wireshark
- Protocol dissection like Wireshark: link layer, L2CAP, ATT / GATT, SMP with a tree, byte highlighting, request/response
  matching and a Connections page ([dissectors](docs/dissectors.md), [BLE stack](docs/ble-stack.md))
- Display filter (`att.opcode == 0x12 && ...`) and export of the decoded packet list; vendor advertising protocols of
  remote controls are decoded ([vendor protocols](docs/vendor-protocols.md))
- MCP server (16 tools plus 5 dissection tools) on `127.0.0.1:8780` with bearer token
- MQTT publisher with retained status and last will ([topics](docs/config.md#mqtt-topics))
- Home Assistant: the sniffer shows up by itself (MQTT discovery), optional control of capture and recording ([guide](docs/home-assistant.md))
- Same behaviour as the Python `ble-sniffer-bridge` ([parity](docs/parity.md))
- Several dongles at once (per-channel capture, two followed hubs, BLE plus XN297L), one pcapng with an interface per dongle
- In-app help in German and English (the "? Help" link on every page; the texts are readable in [docs/help](docs/help))
- Settings like the options of Visual Studio: topic tree, search with filter, one save bar ([UI](docs/ui.md))
- Firmware update of the dongle from the Settings page: check, download, verify and flash, with a confirmation ([guide](docs/firmware-update.md))
- Works without hardware: `--simulate` runs a simulated dongle

## Quick start

```
dotnet run --project src/BleSnifferStudio.Cli -- --simulate --no-auth
```

then open <http://127.0.0.1:8780/>. The desktop apps come from the CI artifacts: Windows [checklist](docs/windows-checklist.md),
[Linux](docs/linux.md), [macOS](docs/macos.md), [Raspberry Pi](docs/raspberry-pi.md) (what is tested where: [platforms](docs/platforms.md)).

## Documentation

- [Windows checklist (real dongle)](docs/windows-checklist.md) and [Linux / macOS / Raspberry Pi checklist](docs/linux-macos-checklist.md)
- [Linux](docs/linux.md), [macOS](docs/macos.md), [Raspberry Pi](docs/raspberry-pi.md)
- [UI guide](docs/ui.md)
- [Vendor protocols](docs/vendor-protocols.md), [Dissectors](docs/dissectors.md) and [what the BLE stack decodes](docs/ble-stack.md)
- [Firmware update](docs/firmware-update.md)
- [Configuration](docs/config.md) and [several dongles](docs/multi-dongle.md)
- [MCP tools](docs/mcp-tools.md)
- [Architecture](docs/architecture.md)
- [Platforms and packaging](docs/platforms.md)
- [Development, build and test](docs/development.md)
- [Parity with the Python bridge](docs/parity.md)

MIT licence, see [LICENSE](LICENSE).
