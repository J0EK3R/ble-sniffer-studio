# Dissectors

Like Wireshark, the studio turns captured bytes into a tree of named fields. This page describes the framework and how
to add a dissector. What the built-in BLE stack decodes is in [ble-stack.md](ble-stack.md).

## Concepts

- `FieldNode`: label, optional abbreviation (`att.handle`), typed value, display text, `ByteRange`, flags
  (info, warning, malformed, truncated, inferred, encrypted, generated, error) and children.
- `ByteRange(Buffer, Offset, Length)`: buffer 0 is the frame, buffers 1 and up are derived data such as a reassembled
  L2CAP message. The UI highlights ranges in the matching buffer.
- `FieldTreeBuilder`: collects nodes under a budget (1500 nodes, depth 12, 4096 text characters). A range outside its
  buffer throws in strict mode (tests) and is clamped otherwise.
- `Cursor`: bounds-checked reads that add nodes; a short read adds a "truncated" node instead of throwing.
- `DissectorRegistry`: tables keyed by string. A dissector is chosen by override, then exact key, then the best
  heuristic probe. The override value `none` disables a layer.
- `DissectionPipeline`: runs the chain (maximum 16 layers) and contains failures: an exception becomes an error node;
  20 errors within a minute disable that dissector until restart.

The built-in chain is table `frame` / `ble` to `l2cap` / `pdu` to `l2cap.cid` (`0004` ATT, `0005` signaling, `0006`
SMP). The table `att.value`, keyed by characteristic UUID, is the hook for vendor dissectors.

## Adding a dissector

1. Implement `IDissector` (and `IHeuristicDissector` if it is chosen by content).
2. Register it in an `IDissectorModule`, for example `registrar.Register("att.value", "0000ae3b-...", new MyDissector())`.
3. Pass the module to `DissectionService`.
4. Test it with `AnalyzerRig` (strict builders) including truncated and bit-flipped input.

## Two tiers

Stateful work (connection tracking, reassembly, request matching) happens once per frame in `LinkAnalyzer` on the reader
thread and is stored in `Frame.Link`. Dissectors are stateless readers of that annotation, so a tree can be rebuilt at
any time and in any order. `[dissect] enabled = false` disables both tiers.

Stream framers (`IValueFramer`, registered by a module) belong to tier 1: they assemble messages that a device splits over
several writes or notifications, one bounded state per connection and characteristic, reset after gaps and doubtful packets
(see [vendor protocols](vendor-protocols.md#gatt-protocols-service-0xae3a)).

## Display filter

The Live page (field "display filter"), `get_decoded_frames` and `export_decoded` accept a Wireshark-like expression
over the tree fields. It is ANDed with the existing filter.

```
att.opcode == 0x12 && att.handle in {0x0010..0x0014}
gatt.uuid == "ae3b"                  (short, 128-bit and upper/lower case spellings are the same UUID)
proto == "smp" || malformed
dir == "S->M" && summary contains "Notification"
ll.adv.addr == C0:DE:00:00:00:01
```

- Operators `==  !=  <  <=  >  >=  contains  startswith  in {a b c..d}`, combinators `&&  ||  !  ( )`.
- Literals: decimal or `0x` numbers, `"strings"`, addresses `AA:BB:CC:DD:EE:FF`.
- A field alone is true when the frame has it. `==` and `!=` are false when the field is absent; when a field
  occurs several times `==` means "any equals" and `!=` means "none equals".
- Pseudo fields: `proto` (protocol layers of the frame), `dir`, `seq`, `len`, `summary`, and the flags `malformed`,
  `inferred`, `encrypted`, `truncated`, `warning`, `error`.
- Errors name the position and suggest field names (`unknown field 'att.opcod' ... did you mean 'att.opcode'?`).
- Cost: at most 500 characters, 24 nesting levels, 64 set items. The Live page applies the filter to the newest
  2000 frames; the MCP tools scan in pages of 1000 frames (the capture engine lock is held only to copy a page) and
  stop after `max_scan` frames (default 20000, at most 200000); `next_seq` continues a stopped scan.

Field names come from the `FieldCatalog`: the built-in BLE names plus the names a module lists through
`IFieldProvider`. A test checks that the simulated session emits no field that is missing in the catalog.

## Export

`export_decoded` (MCP) and "Export decoded" (Live page) write the summary line of every matching frame as `text`
(one line per frame), `jsonl` or `csv` into the recordings folder (name rules as for recordings, never overwrites).
pcap / pcapng recordings are unchanged; open them in Wireshark for an independent view.

## MQTT

`[dissect] mqtt_decoded = true` (off by default) additionally publishes, for every frame that was published on a
`frames/ble/...` topic (same filter, de-duplication and rate limits), a compact summary:
`<base>/decoded/ble/conn/<aa>` for data frames and `<base>/decoded/ble/<mac>` for advertising frames that a protocol
above the link layer recognised. Payload: `{seq,t,dir,proto,summary[,att{op,handle,uuid,value_hex,n}][,vendor{...}]}`,
bounded (summary 200 characters, value hex 64 bytes, 12 vendor fields). Existing topics and payloads are unchanged. When the content of a frame is not certain (warning, inferred, malformed,
truncated, encrypted) the payload, the packet list of `get_decoded_frames` and every export format carry a `flags` list
(text: `[warning]` suffix, csv: `flags` column), so a doubtful value is never presented as certain; the display filter
flags `warning`, `inferred`, ... select the same frames.

## Known limits

The full list is in [ble-stack.md](ble-stack.md#known-limits-reviewed-not-fixed). One that concerns tools: "clear
buffer" removes the frames but keeps the analyzer state, so `first_seq` / `last_seq` of `get_connections` can point to
frames that are gone.

## XN297L frames

Frames of the XN297L mode with a decoded address and payload are dissected too: the core registers the frame layer
(`xn.*`) under table `frame`, key `xn`, and passes the payload to table `xn.payload` (key = address as hex, TX_ADDR
order). Device protocols register heuristics on that table; they find address and CRC verdict in
`DissectContext.Xn`. See [vendor protocols](vendor-protocols.md#xn297l-handsets-mk40-scm8).
