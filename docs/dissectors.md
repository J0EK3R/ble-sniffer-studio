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

## Known limits

The full list is in [ble-stack.md](ble-stack.md#known-limits-reviewed-not-fixed). One that concerns tools: "clear
buffer" removes the frames but keeps the analyzer state, so `first_seq` / `last_seq` of `get_connections` can point to
frames that are gone.
