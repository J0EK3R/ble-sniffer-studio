# Architecture

```
Cli, App.Windows -> Host -> Mcp  -> Core
                        -> Mqtt -> Core
                        -> UI   -> Core, Mcp
```

| Project | Responsibility |
|---|---|
| `Core` | protocol and decoder, ring buffer, device registry, filters, settings, recording (pcapng/pcap), dongle link, `SnifferEngine`, simulated dongle. No ASP.NET and no UI reference (checked by `ArchitectureTests`). |
| `Dissectors` | Vendor protocol dissectors (`IDissectorModule`); depends on `Core` only, the host registers it. |
| `Mcp` | JSON-RPC dispatcher (`McpDispatcher`), schema validation, the 16 tools. Transport neutral: takes bytes, returns status and body. |
| `Mqtt` | `MqttPublisher` (frames, retained status, last will), token buckets, de-duplication; `IMqttConnection` abstracts MQTTnet. |
| `UI` | Razor class library with all pages; depends on `Core` and `Mcp` (tool call records) only, talks to the engine through `StudioContext`. |
| `App.Windows` | WPF window hosting the UI in a BlazorWebView; runs the same `StudioApp` as the CLI. |
| `Host` | `StudioApp`: builds engine, MQTT and the Kestrel listener (`/mcp`, `/healthz`), logging, shutdown order. |
| `Cli` | `ble-sniffer-studio` executable: argument parsing, exit codes, signal handling. |

## Data flow

The dongle sends text lines over a serial port. `DongleLink` reads them on a dedicated thread; `SnifferEngine` decodes
them into `Frame`s, appends them to the ring buffer, updates the device table, feeds the recorder and offers every
frame to subscribers (the MQTT publisher). The MCP tools read the same engine. The firmware forgets its settings when
the port is opened, so the engine keeps the desired state and applies it again after every (re)connect.

`wait_for` is race free: waiters share a completion source that is captured under the same lock that scans the buffer,
so a frame cannot slip in between the scan and the wait.

## Threading

- reader thread: decodes and ingests frames, never blocks (subscribers only enqueue);
- supervisor task: connect, back-off, release/reacquire of the port;
- control operations are serialised by an async semaphore, data access by a short lock;
- MQTT: one pump task and one connection task, a bounded channel in between.

## Testing without hardware

`SimulatedDongle` implements the serial opener with the firmware's text protocol; `SimulatedTraffic` produces
advertisers and a remote control. `--simulate` uses both. Golden vectors in `tests/vectors` are generated from the
Python bridge by `tools/export-vectors.py` and pin down decoder output, filters, pcap bytes, MQTT topics and the tool
list.

## Dissection

Two tiers (details in [dissectors.md](dissectors.md)). Tier 1, `LinkAnalyzer`, runs on the serial reader thread before a
frame is ingested: it tracks connections (sequence numbers, missed events, L2CAP reassembly, ATT request/response
pairs, GATT learning) in O(frame length) without I/O, under its own short lock that nothing else waits on. The result
is an immutable `LinkAnnotation` stored in `Frame.Link`. Tier 2 builds the protocol tree lazily and statelessly when a
page or MCP tool asks for it; a failing dissector becomes an error node and is switched off after 20 errors a minute.
