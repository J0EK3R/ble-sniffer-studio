# Several dongles

ble-sniffer-studio can capture with several dongles at once (for example one dongle per advertising channel, two
followed connections, or one BLE and one XN297L dongle). With one dongle nothing changes: config files, MCP tools,
MQTT topics and recordings are the same as before. The extras below appear only in **multi mode**.

Multi mode is on when the config file lists two or more `[[sniffer.dongle]]` entries (enabled or not).

## Configuration

```toml
[sniffer]
dedupe_window_ms = 5              # frames seen by two dongles within this time count once (0..50)

[[sniffer.dongle]]
id = "d1"                         # ^[a-z0-9][a-z0-9_-]{0,15}$, used in MCP, MQTT, UI and recordings
label = "Left"                    # free text
serial = "ABC123"                 # USB serial number (see --list-ports); survives a replug on another port
# port = "COM7"                   # alternative to serial; never both
# enabled = true                  # false: configured but not opened
# autostart = true                # default: [sniffer] autostart

[sniffer.dongle.initial]          # applied on every (re)connect of this dongle, merged over [sniffer.initial]
mode = "ble"
adv_channels = "37"
dwell_ms = 0
```

Rules: at most 8 entries; ids, serials and ports are unique; at most one entry names neither port nor serial (it finds
its dongle automatically among the ports the other entries do not use); `[sniffer] port` and `--port` cannot be combined
with several entries; at least one entry is enabled. Everything is checked at the start and when the Settings page saves.

The Settings page has the topic **Dongles > Dongle list**: "Detect dongles" lists the serial ports that look like a dongle (with the
serial number when the operating system reports one), "Add" / "Add all detected" create entries, and Save writes
`[[sniffer.dongle]]`. Port, serial and label of an existing entry apply at once (that dongle reconnects); adding,
removing and enabling needs a restart. "Save as startup configuration" on the Configure page writes
`[sniffer.dongle.initial]` of the selected dongle.

`--simulate-dongles N` starts N simulated dongles (implies `--simulate`) without a config file.

## Screenshots

Three simulated dongles (`--simulate-dongles 3`; the simulated dongles all hear the same traffic, so most frames count as duplicates):

![Live list with the dongle column](images/live-dongles.png)

![Dongles page](images/dongles.png)

## Recipes

1. **Three advertising channels, no gaps.** Three dongles, `adv_channels` 37, 38 and 39, `dwell_ms = 0`. The Dongles page
   has the preset "Split advertising channels" that sets this on the first three enabled BLE dongles (it asks first).
2. **Two followed hubs.** Two BLE dongles, each with `follow_device` on a different address (name the dongle with the
   `dongle` argument, or let the engine pick an idle one). Each dongle follows one connection; the Connections page
   shows which dongle holds which.
3. **BLE plus XN297L.** One dongle in mode `ble`, one in `xn297l`; the Live table shows both, the filter `kind` separates them.

## Identification and replug

A dongle is found by its USB serial number when the entry has one, otherwise by its port name. The serial survives
renumbering of COM ports. If the dongle is unplugged the entry stays and reconnects when it is back; if two ports report
the same serial, or a port is already used by another entry, the dongle reports an error naming both. On Windows the
serial of a composite device is read from its parent device; this was not checked against real hardware.

## Frames and duplicates

Every frame carries the id of the dongle that heard it (`dongle` in `get_frames`, MQTT frame payloads and the Live
table). When two dongles hear the same advertisement (same kind, channel and bytes, good CRC) within
`dedupe_window_ms` of host arrival time, only the first is stored; the other is counted in `duplicates`. The window
compares host arrival times, so USB latency jitter of a few milliseconds can let a duplicate through or, on very
busy channels, drop a genuine repetition: raise the window only if duplicates show up.

## Time

Each dongle has its own clock. The host aligns them: per dongle it keeps the minimum of (host time - device time)
over 10 seconds, follows it at most 1 ms per second, never runs backwards and restarts after a jump of more than 2 s.
Frame times of different dongles are comparable to a few milliseconds, not better. The device time `d` of a frame is
the dongle's own clock and is shown in the detail pane.

## Recording

A pcapng recording of all dongles is one file with one interface per dongle and link type; Wireshark names them after
the dongle (`d1 ble`, `d2 ble`, ...). Classic pcap holds one link type, so it needs one named dongle
(`record_start` with `dongle`, or the dongle select on the Recordings page). In multi mode a mode change of one dongle
does not end the recording. Single dongle recordings are byte-identical to earlier versions.

## MCP, MQTT and the UI

- MCP: in multi mode `status`, `configure`, `start`, `stop`, `follow_device`, `record_start`, `save_pcap`, `disconnect`
  and `connect` take an optional `dongle`; without it they act on all enabled dongles and the answer lists the
  result per dongle (`dongles`). `list_dongles` is appended as the last tool. `get_connections` entries carry `dongle`,
  `list_devices` entries carry `dongles`, and the display filter has `frame.dongle`. The `tools/list` of a single
  dongle is unchanged.
- MQTT: frame, event and decoded payloads carry `dongle`; topics are unchanged. Retained
  `<base>/dongles/<id>/status` and `<base>/dongles/<id>/availability` are added, and the retained status has a
  `dongles` list. Home Assistant gets one set of entities per dongle ([home-assistant.md](home-assistant.md#several-dongles)). After a crash the retained per-dongle availability can be stale until the next start.
- UI: the status bar shows one chip per dongle, the Live table a `dongle` column and filter, and a Dongles page lists
  state, counters and actions. Mode and capture settings per dongle are on the Configure page (dongle select).

## Limits

- At most 8 dongles. Each dongle follows at most one connection; two dongles may follow the same one: the frames are stored
  once (the second copy is a duplicate), each dongle's analyzer lists the connection, so it appears twice in `get_connections`.
  The request/response links of the dongle whose copies were dropped can point to sequence number 0.
- A dongle that fails at startup (old firmware, silent) is reported under its own id and retried on every reconnect; the
  others and the application keep running. The start fails only when every dongle fails.
- A port is owned by one dongle at a time. The claim ends when that dongle's link is not connected any more, so after a
  replug that swaps two ports each dongle finds its own again.
- Each dongle has its own link analyzer, so a connection followed by one dongle is decoded from that dongle's frames only.
- Time alignment and the duplicate window assume USB jitter of a few milliseconds.

## Hardware checklist

Not yet done on real hardware. With two real dongles check: both are found by serial after a replug on another port;
the Windows composite-device serial lookup returns the serials shown by `--list-ports`; the same advertisement on one
channel is stored once; three dongles on 37/38/39 show no gaps; the pcapng file opens in Wireshark with one interface
per dongle; COM renumbering after a replug reconnects the right dongle; a followed connection stays on its dongle.
