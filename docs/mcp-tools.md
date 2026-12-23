# MCP tools

Endpoint: `POST http://127.0.0.1:8780/mcp` (JSON-RPC, `Authorization: Bearer <token>`), Streamable HTTP without
sessions. Protocol versions 2025-06-18, 2025-03-26 and 2024-11-05.

The firmware update is not exposed over MCP: no tool flashes a dongle, and `status` / `list_dongles` only report `fw` and `fw_ok` as before
([firmware-update.md](firmware-update.md)).

| Tool | Purpose |
|---|---|
| `status` | link, firmware, mode, running, effective config, buffer range, counters, recording, MQTT |
| `configure` | partial update of the BLE or XN297L settings (applied again after every reconnect) |
| `start`, `stop` | start / stop capturing |
| `follow_device` | follow a BLE device's connection |
| `get_frames` | read frames after `since` with filter, detail level and order |
| `wait_for` | block until matching frames exist (race free with `since`) |
| `mark` | insert a labelled marker, returns its `seq` |
| `record_start`, `record_stop` | live recording to pcapng / pcap |
| `save_pcap` | export frames from the ring buffer |
| `list_recordings`, `list_devices`, `clear_buffer` | housekeeping |
| `disconnect`, `connect` | release / take the serial port (e.g. for Wireshark live capture) |

With several dongles (see [multi-dongle.md](multi-dongle.md)) `status`, `configure`, `start`, `stop`, `follow_device`,
`record_start`, `save_pcap`, `disconnect` and `connect` take an optional string `dongle` (without it: all enabled dongles, one
result per dongle under `dongles`), `list_dongles` is appended as the last tool, and frames, connections and devices carry the
dongle. The `tools/list` of a single dongle does not change.

Dissection tools are appended when the dissection is on (see [dissectors.md](dissectors.md)):

| Tool | Purpose |
|---|---|
| `dissect_frame` | protocol tree of a buffered frame (`seq`) or of raw bytes (`hex`, `dir`); `tree_depth` (default 4, max 8) and `max_nodes` (default 120, max 200) bound the answer, which also respects `max_response_chars` |
| `get_connections` | followed connections with parameters, encryption state, counters and the key of the peer's GATT map |
| `get_gatt_map` | attributes known for a device (`address` = `peer` or access address of `get_connections`), each with its quality |
| `get_decoded_frames` | packet list with one summary per frame, plus a `flags` list when the content is not certain, filtered by a display filter (`dfilter`, see [dissectors.md](dissectors.md#display-filter)) and the usual `filter`; bounded by `max_scan`, `next_seq` continues |
| `export_decoded` | write the decoded packet list (`jsonl`, `text`, `csv`) to the recordings folder (the only one that writes a file). The file is written under a temporary name and renamed on success (nothing is left after an error or cancel); it stops at `limit` frames or 100 MB and then reports `byte_limit_reached` / `truncated` |

The authoritative list with all arguments is the `tools/list` answer; a test compares it with the Python bridge's
list (`tests/vectors/tools-list.json`). Race free test pattern: take `status.buffer.last_seq` (or the `seq` of `mark`)
before the stimulus and pass it as `since` to `wait_for`.

Register in Claude Code:
`claude mcp add --transport http ble-sniffer http://127.0.0.1:8780/mcp --header "Authorization: Bearer <token>"`

Cost: `get_decoded_frames` and `export_decoded` dissect every examined frame again (up to `max_scan`, default 200 000, can take
seconds); they are cancellable and hold no lock while doing so. The Live page caches the rows it shows.
