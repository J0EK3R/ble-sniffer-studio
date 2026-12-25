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

Without a file the defaults apply (MCP on `127.0.0.1:8780`, no MQTT). Relative paths inside the file are relative to
the file; without a file they are relative to the data directory, never to the working directory. A relative path given on the command line
(`--record-dir`) is relative to the directory the program was started in and shown as a full path in the UI.
Note that a `ble-sniffer-studio.toml` in the current directory takes precedence over the one in the data directory:
the Settings page always shows which file is in use and why.

## Data directory

One directory per user holds everything the program writes itself, so the CLI and the Windows app share it:
Windows `%APPDATA%\ble-sniffer-studio`, Linux/macOS `$XDG_CONFIG_HOME` or `~/.config` plus `ble-sniffer-studio`.

| File | Content |
|---|---|
| `secrets/mqtt-password` | the MQTT password written on the Settings page (Windows: protected with DPAPI for the user; elsewhere a file with user-only permissions); `BLE_SNIFFER_MQTT_PASSWORD` wins over it |
| `mcp-token.txt` | the stored access token (plain text, user-only permissions on Linux/macOS, usable as `token_file`) |
| `keys/` | keys of the web session protection (antiforgery); user-only directory, DPAPI protected on Windows |
| `config.toml` | created by the Settings page when no config file exists yet |
| `recordings/` | default recording directory when no config file sets `record_dir` |

## Access token

Precedence, highest first: the environment variable `BLE_SNIFFER_MCP_TOKEN`; `[mcp] token_file`; the stored token
(created on the first start and reused afterwards). `--no-auth` on a loopback host uses no token and creates no file;
`--no-auth` with another host is an error. The Settings page shows which source is in use. Only the stored token can be
regenerated; a token from the environment or a file can be taken over into the store (it stays the same token), after
which the variable can be removed. `ble-sniffer-studio --show-token` prints the stored token, `--regenerate-token` replaces it
(a running program keeps the old one until it is restarted; use the Settings page for a live change).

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
| `--require-login` | `[web] require_login` | ask for the access token in the web UI for this run (cannot be switched off in Settings meanwhile) |
| `--mqtt-host HOST`, `--mqtt-port N` | `[mqtt] host`, `port` | broker; giving a host enables MQTT |
| `--no-mqtt` | `[mqtt] enabled` | disable MQTT (wins over `--mqtt-host`) |
| `--log-level LEVEL` | `[log] level` | `DEBUG`, `INFO`, `WARNING`, `ERROR` |
| `--simulate` | | simulated dongle with synthetic traffic, no hardware needed |
| `--simulate-dongles N` | | N simulated dongles (2 to 8, implies `--simulate`), see [multi-dongle.md](multi-dongle.md) |
| `--startup-log PATH` | | Windows app only, for unattended runs (CI): milestones and startup errors go to the file, no error dialog, exit code 2 on a startup error |
| `--init-token PATH` | | write a random 256 bit token file (never overwrites) and exit |
| `--show-token` | | print the stored token (created on first use) and exit |
| `--regenerate-token` | | replace the stored token, print it and exit |
| `--version`, `-h` | | version, help |

Exit codes: 0 normal end, 2 configuration or usage error, 3 the MCP port cannot be bound. Ctrl+C and SIGTERM stop
the application in order: MCP, MQTT (publishes `offline`), dongle.

## Environment

| Variable | Meaning |
|---|---|
| `BLE_SNIFFER_MCP_TOKEN` | bearer token; wins over `[mcp] token_file` and the stored token |
| `BLE_SNIFFER_MQTT_USER` | MQTT user; wins over `[mqtt] username` |
| `BLE_SNIFFER_MQTT_PASSWORD` | MQTT password; wins over the one stored by the Settings page |
| `BLE_SNIFFER_CONFIG` | config file path |

Secrets never belong into the file: a `token` or `password` key is rejected.

## Sections

`[sniffer]`: `port`, `usb_ids` (default `["2FE3:0100"]`), `autostart` (true), `buffer_frames` (20000, 100..1000000),
`record_dir` (`recordings`), `dedupe_window_ms` (5, 0..50, only used with several dongles), and `[sniffer.initial]` with the keys of
the `configure` tool, applied after every (re)connect. `[[sniffer.dongle]]` entries (`id`, `label`, `serial`, `port`, `enabled`,
`autostart`, `[sniffer.dongle.initial]`) switch to several dongles: see [multi-dongle.md](multi-dongle.md).

`[mcp]`: `enabled`, `host`, `port` (8780), `token_file`, `max_wait_s` (120), `max_response_chars` (30000).

`[web]`: `enabled` (true), `require_login` (false), `block_embedding` (false). `block_embedding = true` sends `X-Frame-Options: SAMEORIGIN` and
`Content-Security-Policy: frame-ancestors 'self'` with every response; off (the default, also without the key) the UI can be shown in an iframe of another site,
which a hostile page could use for clickjacking. With the web login on, the `SameSite=Strict` session cookie is not sent inside a frame of another site, and an
HTTPS page cannot embed the plain HTTP UI. It applies at once when changed in Settings > Access > Web UI and LAN. `require_login = true` makes the web UI ask for the access token (login page,
session cookie); the default (and a missing key) is an open web UI. It never affects `/mcp`, which always needs the bearer token.
The key is switched on and off at run time in Settings > Access > Token (no restart); `--require-login` forces it on for one run.
With the login off, anyone who can reach the port can use the web UI, including settings, firmware flashing and copying the MCP token. One Kestrel listener serves MCP, `/healthz` and the web UI (see [ui.md](ui.md)); it exists
only while MCP is enabled.

`[mqtt]`: `enabled`, `host`, `port` (0 = 1883, or 8883 with TLS), `username`, `tls`, `cafile`, `insecure`, `client_id`,
`id` (topic id, default host name), `prefix` (`ble-sniffer`), `keepalive`, `status_interval_s`. Home Assistant (see
[home-assistant.md](home-assistant.md)): `ha_discovery` (true), `ha_control` (false), `ha_discovery_prefix` (`homeassistant`;
1-64 characters of `A-Za-z0-9_-` and `/`, no wildcard), `ha_state_interval_s` (10; 5..3600), `ha_device_name` (empty = `BLE Sniffer <id>`;
at most 64 characters). They apply at once from the Settings page (Settings > MQTT > Home Assistant). `[mqtt.limits]`:
`filter`, `max_per_topic_per_s` (10), `max_total_per_s` (100), `adv_dedupe_ms` (1000), `queue_size` (2000).

`[dissect]`: `enabled` (true). `false` switches the whole dissection off: no analysis on the reader path, no Info column
summaries, no Connections page content, no `status.dissect` and only the 16 original MCP tools. `mqtt_decoded` (false) adds the
`decoded/...` MQTT topics (see [dissectors.md](dissectors.md#mqtt)).

`[firmware]`: `prereleases` (false) also offers pre-releases of the dongle firmware, `check_on_start` (false) asks GitHub once at start whether
a newer firmware exists (it never flashes). Both apply at once from the Settings page (Settings > Dongles > Firmware); see
[firmware-update.md](firmware-update.md). Without them the network is used only when you press "Check for updates".

`[log]`: `level`, `file` (rotating, 5 x 1 MB).

`[ui]`: `language` = `"system"` (default), `"en"` or `"de"`. The language of the user interface (English or German); `system` follows the
browser (Accept-Language) or the operating system and uses English when that is not German. It applies at once from the Settings page
(Settings > General > Appearance): saving a changed language reloads the page. Log output, MCP tool descriptions, MQTT topics and
dissector field names stay English.

## MQTT topics

Below `<prefix>/<id>`: `availability` (`online`/`offline`, retained, last will), `status` (retained), `frames/ble/<mac>`,
`frames/ble/conn/<access address>`, `frames/ble/_other`, `frames/xn297l/<address>` (`_raw`), `marker`, `event`.
Frames are filtered, de-duplicated (advertising only) and rate limited per topic and globally; markers and events are
not. A missing or stalled broker never slows the capture: frames are dropped and counted in `status.mqtt`.

Home Assistant adds (additive, details in [home-assistant.md](home-assistant.md)): `<base>/ha/state` (retained), `<base>/ha/result`,
and with `ha_control` the command topics `<base>/ha/capture/set`, `record/set`, `record_name/set` (and `<base>/ha/<dongle>/capture/set`
with several dongles); discovery goes to `<discovery prefix>/device/<node id>/config`. `status.mqtt.ha` counts commands.

## HTTP endpoint

`POST /mcp` (JSON-RPC, bearer token, `Origin` must match `Host`, 256 KiB body limit), `GET /healthz` (no token).
The default bind address is loopback; binding elsewhere needs a firewall rule and a token.
