# Configuration

Sources, highest priority first: command line flags, environment variables (token, MQTT user and password, config
file path), the TOML file, built in defaults. The whole configuration is validated before anything starts. An error
prints `configuration error: <reason>` to stderr and exits with code **2**. Unknown sections and keys and values of
the wrong type are errors. [`config.example.toml`](../config.example.toml) is a commented starting point.

## Config file lookup

With `--config PATH` that file is used (a missing file is an error). Otherwise the first existing file of:

1. the path in the environment variable `BLE_SNIFFER_CONFIG`,
2. `ble-sniffer-studio.toml` in the current directory,
3. Windows `%APPDATA%\ble-sniffer-studio\config.toml`, Linux/macOS `~/.config/ble-sniffer-studio/config.toml`.

Without a file the defaults apply (MCP on `127.0.0.1:8780`, no MQTT) and a token is still required. Relative paths
inside the file are relative to the file.

## Command line

| Flag | Overrides | Meaning |
|---|---|---|
| `--config PATH` | | config file |
| `--port NAME` | `[sniffer] port` | serial port, e.g. `COM7`, `/dev/ttyACM0` |
| `--list-ports` | | print serial ports and exit |
| `--record-dir DIR` | `[sniffer] record_dir` | recordings directory |
| `--mcp-host HOST`, `--mcp-port N` | `[mcp] host`, `port` | MCP listener (default 127.0.0.1:8780) |
| `--no-mcp` | `[mcp] enabled` | no listener (no token needed) |
| `--no-auth` | | no token check; loopback hosts only |
| `--no-web` | `[web] enabled` | do not serve the web UI |
| `--mqtt-host HOST`, `--mqtt-port N` | `[mqtt] host`, `port` | broker; giving a host enables MQTT |
| `--no-mqtt` | `[mqtt] enabled` | disable MQTT (wins over `--mqtt-host`) |
| `--log-level LEVEL` | `[log] level` | `DEBUG`, `INFO`, `WARNING`, `ERROR` |
| `--simulate` | | simulated dongle with synthetic traffic, no hardware needed |
| `--startup-log PATH` | | Windows app only, for unattended runs (CI): milestones and startup errors go to the file, no error dialog, exit code 2 on a startup error |
| `--init-token PATH` | | write a random 256 bit token file (never overwrites) and exit |
| `--version`, `-h` | | version, help |

Exit codes: 0 normal end, 2 configuration or usage error, 3 the MCP port cannot be bound. Ctrl+C and SIGTERM stop
the application in order: MCP, MQTT (publishes `offline`), dongle.

## Environment

| Variable | Meaning |
|---|---|
| `BLE_SNIFFER_MCP_TOKEN` | bearer token; wins over `[mcp] token_file` |
| `BLE_SNIFFER_MQTT_USER` | MQTT user; wins over `[mqtt] username` |
| `BLE_SNIFFER_MQTT_PASSWORD` | MQTT password, the only way to set it |
| `BLE_SNIFFER_CONFIG` | config file path |

Secrets never belong into the file: a `token` or `password` key is rejected.

## Sections

`[sniffer]`: `port`, `usb_ids` (default `["2FE3:0100"]`), `autostart` (true), `buffer_frames` (20000, 100..1000000),
`record_dir` (`recordings`), and `[sniffer.initial]` with the keys of the `configure` tool, applied after every
(re)connect.

`[mcp]`: `enabled`, `host`, `port` (8780), `token_file`, `max_wait_s` (120), `max_response_chars` (30000).

`[web]`: `enabled` (true). One Kestrel listener serves MCP, `/healthz` and the web UI (see [ui.md](ui.md)); it exists
only while MCP is enabled.

`[mqtt]`: `enabled`, `host`, `port` (0 = 1883, or 8883 with TLS), `username`, `tls`, `cafile`, `insecure`, `client_id`,
`id` (topic id, default host name), `prefix` (`ble-sniffer`), `keepalive`, `status_interval_s`. `[mqtt.limits]`:
`filter`, `max_per_topic_per_s` (10), `max_total_per_s` (100), `adv_dedupe_ms` (1000), `queue_size` (2000).

`[dissect]`: `enabled` (true). `false` switches the whole dissection off: no analysis on the reader path, no Info column
summaries, no Connections page content, no `status.dissect` and only the 16 original MCP tools. `mqtt_decoded` (false) adds the
`decoded/...` MQTT topics (see [dissectors.md](dissectors.md#mqtt)).

`[log]`: `level`, `file` (rotating, 5 x 1 MB).

## MQTT topics

Below `<prefix>/<id>`: `availability` (`online`/`offline`, retained, last will), `status` (retained), `frames/ble/<mac>`,
`frames/ble/conn/<access address>`, `frames/ble/_other`, `frames/xn297l/<address>` (`_raw`), `marker`, `event`.
Frames are filtered, de-duplicated (advertising only) and rate limited per topic and globally; markers and events are
not. A missing or stalled broker never slows the capture: frames are dropped and counted in `status.mqtt`.

## HTTP endpoint

`POST /mcp` (JSON-RPC, bearer token, `Origin` must match `Host`, 256 KiB body limit), `GET /healthz` (no token).
The default bind address is loopback; binding elsewhere needs a firewall rule and a token.
