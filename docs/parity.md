# Parity with the Python bridge

ble-sniffer-studio reproduces the Python `ble-sniffer-bridge` 0.1.1 (same MCP tools, MQTT topics, configuration keys,
filter language and recordings). The 16 tool definitions equal the Python `tools/list` byte for byte (descriptions,
schemas, key order); decoder output, filters, pcap files and MQTT payloads are checked against golden vectors
generated from the Python code.

## Deviations

| # | Area | Difference |
|---|---|---|
| D1 | MCP | `serverInfo` is `ble-sniffer-studio` with the Studio version; the instructions text is identical |
| D2 | MCP | default port 8780 (8765 belongs to another tool); same `[mcp] host/port` keys |
| D3 | `status` | additive field `impl: "ble-sniffer-studio"` |
| D4 | JSON | numbers compare equal as JSON, the text may differ (`-71.0` vs `-71`); `rssi_avg` is rounded to one decimal, on exact ties the result can differ from Python's banker's rounding |
| D5 | filters | `where` uses strict JSON type equality (Python's `True == 1` quirk is not reproduced) |
| D6 | config | new `[web]` section (a file containing it is rejected by the Python bridge); lookup name is `ble-sniffer-studio.toml` |
| D7 | config | the CLI never writes the config file; a future GUI Save rewrites it and keeps the old one as `<file>.bak` |
| D8 | recording | the pcapng interface / application name is `ble-sniffer-studio` (golden tests compare with the Python name) |
| D9 | logging | .NET log line format; same levels and 5 x 1 MB rotation |
| D10 | MQTT | the status payload reports the Studio version; MQTT 3.1.1 like Python |
| D11 | HTTP | verbs other than GET/POST answer 405 (Python: 501); an invalid `Content-Length` is rejected by Kestrel with a plain 400 (no JSON body) |
| D12 | recorder | flushes on the next write after 0.5 s like Python, no timer |
| D13 | not ported | Python's unused firmware-twin parsers (`parse_connect_ind` etc.) |
| D14 | UI | web UI and desktop window are additions; the Live table shows the newest 100-500 matching frames instead of a virtualised view of the whole buffer |
| D15 | Windows | the token file under `%APPDATA%` is created by the app on first start; no DPAPI encryption |
| D16 | UI | the Live view reads the newest 20,000 buffer frames at most (no total match count), so a refresh costs the same for any buffer size |
| D17 | MCP | five tools (`dissect_frame`, `get_connections`, `get_gatt_map`, `get_decoded_frames`, `export_decoded`; the last one writes a file into the recordings folder) are appended after the 16 originals, which are unchanged |
| D18 | config | new `[dissect]` section (the Python bridge rejects unknown sections); `enabled = false` restores the exact 16-tool surface |
| D19 | MCP | `status` gains an additive `dissect` object (counters); absent when the dissection is off |
| D20 | MQTT | additive and opt-in (`[dissect] mqtt_decoded`): `decoded/ble/...` topics next to the unchanged `frames/...` topics |
| D21 | `decoded` | the legacy `ll` text and all `decoded` fields stay byte-identical; the new link layer is authoritative where they differ (the old text names garbage opcodes on encrypted links) |
| D22 | dissection | advertising vendor protocols (MouldKing family, PowerBox) are decoded by a separate project; the legacy `decoded` fields are unchanged, the summary of a recognised frame names the vendor protocol ([vendor protocols](vendor-protocols.md)) |
| D23 | simulation | the simulated dongle additionally sends four vendor sample frames (one per half second); the three existing advertisers are unchanged |
| D24 | MQTT / export | decoded topics, `export_decoded` and `get_decoded_frames` add a `flags` list (warning, inferred, ...) whenever the content of a frame is not certain |
| D25 | simulation | the simulated GATT session carries a hub text protocol session (handshake, version, speed, position) instead of neutral ASCII text |
| D30 | Settings | The Settings page writes `[mqtt]` and the other sections into the config file (no `token`/`password` keys), stores the MQTT password in a separate secret store and applies MQTT and dongle changes without a restart; there is no counterpart in the Python bridge |
| D29 | Token | The CLI creates and stores a token on the first start instead of exiting with code 2 (`--show-token`, `--regenerate-token`); a login link replaces typing the token in a browser. Without a token source the Python bridge still exits with 2 |
| D31 | config | additive: `[[sniffer.dongle]]` entries and `[sniffer] dedupe_window_ms` (the Python bridge rejects them); without entries the configuration is unchanged |
| D32 | MCP | additive and only with several dongles: optional `dongle` argument on nine tools, the `list_dongles` tool (last), `dongle` in frames, connections and devices; the single dongle `tools/list` is unchanged |
| D33 | MQTT | additive and only with several dongles: `dongle` in payloads, retained `dongles/<id>/status` and `availability` topics, a `dongles` list in the status; topics of the frames are unchanged |
| D34 | recording | with several dongles a pcapng file has one interface per dongle and link type; classic pcap needs one named dongle; single dongle files are byte-identical |
| D35 | config / MQTT | additive: `[mqtt]` keys `ha_discovery`, `ha_control`, `ha_discovery_prefix`, `ha_state_interval_s`, `ha_device_name` (the Python bridge rejects them) and the topics below `<base>/ha/` plus the Home Assistant discovery document; the existing topics and payloads are unchanged. The Python bridge has no Home Assistant support |
| D36 | UI | the in-app help (German and English, a "?" icon on every page, `docs/help`) exists only in Studio; the Python bridge has no UI help |

## Known limits (not fixed, reviewed)

- Home Assistant control (task 166): commands that are rejected (junk) share the bounded command queue (8) with valid ones, so a flood of garbage on a command topic can drop a real command (counted in `status.mqtt.ha.dropped`; use broker ACLs). A control call that ignores its cancellation token and fails later leaves an unobserved task exception (harmless).
- `get_frames since=0` copies the buffer under the engine lock (up to 1,000,000 references); the serial OS buffer
  absorbs the pause. A bounded copy needs an engine API change and is left for a later release.
- The link keeps one cancellation registration per reconnect until `stop` (tiny, bounded by the number of reconnects).
- The login throttle is per client address only; there is no minimum token length.
- `Microsoft.AspNetCore.App.Internal.Assets` (blazor.web.js in the Windows app) is pinned separately from the runtime;
  keep both on the same 10.0 patch level when updating.
- Several dongles (task 168): the second dongle on one connection sees frames that were dropped as duplicates, so its
  analyzer can show sequence number 0 in request/response links. Concurrent `follow_device` calls without `dongle` can pick
  the same idle dongle. A host stall of more than 2 s re-anchors the clock of a dongle and the slew limit (1 ms per second)
  needs a long time to recover. The duplicate table keeps the newest sighting per key, so in an XN297L burst with repeats
  closer than the window the dongle that heard more repeats loses its extra copies, and copies that arrive later than the
  window pass as separate frames.

## Implementation choices

- Hand written command line parser (no System.CommandLine) and a small rotating file logger (no Serilog): the flag set
  is small and fixed, and it keeps the dependency list short.
- Settings are read with Tomlyn and converted to JSON nodes, so the config validation messages stay identical.
- UI: Blazor class library shared by the browser UI and the WPF shell (see [ui.md](ui.md), [platforms.md](platforms.md)).
| D26 | simulation | the simulated dongle sends three CaDA RaceCar sample frames (two revision 1, one revision 2) in the cycle of vendor frames |
| D27 | dissection | XN297L frames with a decoded address and payload are dissected as a field tree (`xn.*`, previously a flat list of the decoded fields); the packet list shows a summary only for recognised device protocols |
| D28 | simulation | in XN297L mode the simulated dongle cycles through the generic remote frame and the four documented handset sample frames |
