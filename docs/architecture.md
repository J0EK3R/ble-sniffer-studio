# Architecture

```
Cli, App.Windows, App.Desktop -> Host -> Mcp  -> Core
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
| `App.Windows` | WPF window hosting the UI in a BlazorWebView; runs the same `StudioApp` as the CLI; `WindowsModule` (WMI port list, Explorer actions). |
| `App.Desktop` | Shell shared by the Linux and macOS start projects: options, single instance, start / stop of `StudioApp`, the Photino.Blazor window (in-process, like the WPF one; `StudioApp.AddDesktopServices` hands it the desktop scope), the fallback without a window, and the file manager / clipboard services built on command lines (`IPlatformCommands`). |
| `App.Linux`, `App.MacOS` | Thin start projects (`Program.cs` plus the command lines of the system: `xdg-open`, `wl-copy` / `xclip` / `xsel`; `open`, `pbcopy`). |
| `Host` | `StudioApp`: builds the Autofac container from the modules in `Host/Composition`, runs start and the ordered shutdown; `WebServer` is the Kestrel listener (`/mcp`, `/healthz`, web UI). |
| `Cli` | `ble-sniffer-studio` executable: argument parsing, exit codes, signal handling; `CliModule` (console logging). |

## Composition

One Autofac container per process, built by `StudioApp` (the only place that knows the container). The libraries (`Core`,
`Dissectors`, `Mcp`, `Mqtt`, `UI`) have no container reference: they use constructor injection only, and
`ArchitectureTests` checks it. The modules live in `Host/Composition` because Host is the one project that sees all
libraries; the start projects add their platform module.

| Module | Registers |
|---|---|
| `CoreModule` | settings, logger factory, `ActivityLog`, default serial access, `EngineOptions`, the `SnifferEngine` |
| `DissectionModule` | the `IDissectorModule`s the engine receives (later plug-ins add theirs here) |
| `MqttModule` | connection factory, `MqttHost` (owns the current `MqttPublisher`, applies changes live, also when MQTT starts off), the secret store for the MQTT password |
| `McpModule` | `Limits`, `ToolContext`, `McpDispatcher`; nothing when MCP is off |
| `UiModule` | `StudioContext`, `SettingsService` (Settings page: validation, merge into the config file, live apply), `TokenService`, `ListenerState` (the bound port) |
| `WebModule` | `McpHttp`, `WebAuth`, `WebEndpoints`, `WebServer`; nothing when MCP is off |
| `SimulationModule` | simulated dongle and port list (`--simulate`, tests) |
| `CliModule` / `WindowsModule` | platform parts, see above |

`StudioApp` registers its own modules first and `StudioOptions.Modules` last, so a platform module replaces defaults
(the last registration wins). All components are single instances. The web server hosts ASP.NET Core in a child scope
of the same container (`AutofacChildLifetimeScopeServiceProviderFactory`), so pages and endpoints see exactly the
engine, activity feed and MQTT publisher of MCP and the engine. The desktop window gets another child scope
(`StudioApp.CreateDesktopServices`): the WebView services plus a `StudioContext` without login and with file actions.
Replacing a component at run time (task 163: the MQTT publisher) means changing its registration in the module, e.g.
to a factory, plus its shutdown step.

### Disposal

Autofac disposes in reverse creation order, which is not the order the application needs. Therefore the components
with an order (`SnifferEngine`, `MqttPublisher`, `WebServer`) are registered `ExternallyOwned`, so the container never
disposes them, and each module adds one `ShutdownStep` (name, order, action). `StudioApp.StopAsync` runs the steps
sorted by `ShutdownOrder` exactly once: web server (100), MQTT (200, publishes offline), engine (300, stops the
dongle). A failing step is logged and the next one still runs. Afterwards the desktop scopes and the container are
disposed; they own only what has no ordering requirement (logger factory last). `StopBlocking` runs all of it on the
thread pool, so the WPF thread is never needed.

## Data flow

The dongle sends text lines over a serial port. `DongleLink` reads them on a dedicated thread; `SnifferEngine` decodes
them into `Frame`s, appends them to the ring buffer, updates the device table, feeds the recorder and offers every
frame to subscribers (the MQTT publisher). The MCP tools read the same engine. The firmware forgets its settings when
the port is opened, so the engine keeps the desired state and applies it again after every (re)connect.

`wait_for` is race free: waiters share a completion source that is captured under the same lock that scans the buffer,
so a frame cannot slip in between the scan and the wait.

### Several dongles

`SnifferEngine` is the hub: it owns the shared ring buffer (one global `seq`), the device table, the recorder, the
subscribers and the `wait_for` waiters. One `DongleUnit` per dongle owns the serial link, the decoder, the link analyzer,
the capture settings, the desired state and the counters; units reach the hub through `IUnitHost`. `FrameDeduper` drops a
frame that another dongle already delivered within the dedupe window, and `ClockAligner` maps the device clocks onto the host
clock. With one dongle the hub holds one unit `d1` and behaves exactly as before. See [multi-dongle.md](multi-dongle.md).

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
