# ble-sniffer-studio

C# / .NET 10 application for the nRF52840 BLE / XN297L sniffer dongle: serial capture, MCP server (for Claude),
MQTT publisher, pcapng recording. Runs headless as a command line program on Windows and Linux. A desktop and web
UI follow.

It reproduces the behaviour of the Python `ble-sniffer-bridge` (same MCP tools, MQTT topics and configuration), see
[docs/parity.md](docs/parity.md).

## Quick start

```
dotnet run --project src/BleSnifferStudio.Cli -- --simulate --no-auth
```

starts the application with a simulated dongle and serves MCP on `http://127.0.0.1:8780/mcp`.

## Documentation

- [Development, build and test](docs/development.md)
- [Architecture](docs/architecture.md)
- [Configuration](docs/config.md)
- [Parity with the Python bridge](docs/parity.md)

MIT licence, see [LICENSE](LICENSE).
