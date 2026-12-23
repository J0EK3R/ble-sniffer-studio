# Live

The Live page is the main screen. It shows the newest frames the dongle heard, newest first, and updates a few times a second.

## What you can do

- **Start / Stop** the capture. **Pause view** freezes the table so you can read it (capturing goes on); **Resume view** continues. **Clear buffer** empties the frame buffer.
- **mode**: BLE or XN297L (with several dongles the mode is set per dongle on the [Dongles](../dongles/README.md) page instead).
- **rows**: how many frames the table shows (100, 200 or 500).
- **marker**: type a label and press Enter (or **Mark**) to put a marker line into the frame list. Markers are also written into recordings.
- **Filter**: kind, MAC, AA (access address), name, channel, RSSI min / max, CRC, PDU and hex (`?` is a wildcard, for example `D6BE??8E`). Press **Apply**; **Reset** clears it. The **JSON** switch takes the same filter object as the MCP tools and reports errors in the same words.
- **Display filter** (only when [Protocol dissection](../../settings/dissection/README.md) is on): filters by decoded fields, for example `att.opcode == 0x12`. Errors name the position. Combined with the filter above.
- **Export decoded**: writes the decoded packet list (text, jsonl or csv) to the recordings folder.
- **Click a row** to see its fields and bytes on the right. For Bluetooth frames you also get the protocol tree: click a node to highlight its bytes, click a byte to select its node. **Filter to this device** keeps only this device.

## Good to know

- The table is a window onto the newest frames. If a filter matches only older frames, the table stays empty and says so; use a recording for older data.
- Colours mark markers and connection events. Tree nodes that are damaged, cut off, guessed or encrypted carry a text tag as well.
- With several dongles the table has a `dongle` column and a dongle filter.

## Related

- [Devices](../devices/README.md)
- [Connections](../connections/README.md)
- [Recordings](../recordings/README.md)
- [Following a connection](../../guides/follow-connection/README.md)
