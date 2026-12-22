# Vendor protocols in advertising data

Some remote controls for toy hubs send their commands inside the advertising data of ordinary BLE advertising packets.
The payload is not link-layer encrypted; it is a public obfuscation (two whitening passes and a CRC16). The project
`BleSnifferStudio.Dissectors` recognises these packets and shows the decoded datagram. It never decrypts Bluetooth
links and does not need keys.

## Supported

| Dissector | Protocols | Datagram |
|---|---|---|
| `vendor.mouldking` (`mouldking.*`) | MouldKing hubs MK2.0 to MK8.0 and JIE-STAR 4CH / 8CH hubs | 8 or 10 bytes: command, 2 byte device id, data, end byte |
| `vendor.powerbox` (`powerbox.*`) | PowerBox A series and battery module | 8 bytes, same layout |

The command byte names the device family and the kind (connect or command). Data bytes are shown raw; for the
commands whose channel layout is documented (JIE-STAR 4CH / 8CH, PowerBox, MK6.0) they are also split into ports
(`mouldking.port.a` ... `.h`: nibble 0 = stop, 1-7 reverse, 9-F forward; MK6.0 byte 0x80 = stop). Other commands
(for example MK3.8, MK4.0 / MK5.0) show the raw data bytes only.

## Frame shapes

A sender builds advertising data in one of a few shapes. A shape is recognised by the exact length of the advertising
data plus fixed bytes (AD structure header and the first 7 or 8 obfuscated bytes, which are constant).

| Shape label | Used by | Length |
|---|---|---|
| manufacturer data (company 0xFFF0) | MouldKing family | 31 |
| 16-bit service UUID list | MouldKing family | 31 |
| manufacturer data (company 0xFF00) | PowerBox | 25 |
| TX power level + 16-bit service UUID list | PowerBox | 28 |

Each MouldKing shape has three identifiers (device slots 1 to 3); the slot names the JIE-STAR 4CH hubs
(`JIE-STAR 4CH[1..3]`). The platform that sends a given shape is deliberately not named.

## What the tree shows

`mouldking` / `powerbox` node: frame shape, manufacturer, the obfuscated payload (byte range in the packet), the
datagram name, the decoded datagram (derived buffer "Decoded datagram": command, device id, data, ports, end byte)
and the CRC16. The summary is `<manufacturer> - <name> - Cmd[xx] ID[xx xx] <data>`.

## How sure is a match

- Strong: shape, seed bytes and CRC16 all fit. Shown without remark.
- Weak: the shape fits but the seed or the CRC16 does not. The frame is flagged `inferred` with a `warning` note
  ("CRC16 mismatch" / "seed bytes differ"); it is still decoded so a damaged frame can be read. Filter:
  `mouldking && inferred`.
- No match: advertising that merely resembles a shape (another length, another identifier) stays an ordinary
  advertising packet. Tests cover foreign advertisements, wrong length, wrong identifier and random bytes.

## Sources of the test vectors

- `tests/vectors/dissect/advertising-golden.json`: 104 advertising packets and the Info lines of the team's own
  Wireshark dissector for its test captures (two capture sets). The advertiser addresses are not kept.
- `tests/vectors/dissect/advertising-documented.json`: the test vector tables of the public protocol documentation
  (raw telegram, CRC16, whitening value, encoded bytes) for MK3.0, MK3.8, MK4.0, MK5.0, MK6.0, SCM4, SCM8 and
  PowerBox A series.

Two of the 104 captured frames carry a CRC16 that does not match their datagram; they decode like the Wireshark
dissector shows them but are marked uncertain.

## Known differences and gaps

- The CRC16 is stored low byte first (the documented vectors show this; the reference dissector does not check it).
- Not decoded: the "no flags" manufacturer shape of PowerBox and a fourth PowerBox shape (neither has a capture or a
  documented vector).
- MK4.0 and MK5.0 share the command byte `0x7D`, PowerBox A series and the battery module share their datagrams; the
  datagram alone does not tell them apart, so the summary names both.
- The end byte follows a device specific rule (complement of the command, or 0x100 minus the command); the tree only
  states which relation holds.
- The simulated dongle sends four sample frames (6 channel command, 8 channel command, PowerBox command, MK4.0 / MK5.0
  connect) so the UI and the tests show the decoding without hardware.
