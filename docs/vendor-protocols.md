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
| `vendor.cada` (`cada.*`) | CaDA RaceCar revision 1 and 2 and the answers of the car | 16 byte telegram ([CaDA RaceCar](#cada-racecar)) |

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

## CaDA RaceCar

Revision 1 uses the same obfuscation as the MouldKing family with its own constants (remote address "CAR", 16 byte
telegram, whitening value 0x26). The telegram starts with `75`, then the status (`10` scan / pairing request, `13`
control), the device address and the app identifier (3 bytes each). The 8 byte channel block of a control telegram is
encrypted with a cipher keyed by the 16 bit random value that is its first two bytes; the dissector decrypts it
(nibble swaps, XOR, substitution table, all from the public documentation) and shows random value, throttle
(positive = forward), steering (negative = left) and lights (front / rear). The decrypted block is marked as
`Generated`: its bytes are not on air as shown.

Revision 2 sends the telegram plain: command (`AA` connect, `BB` control), constant `11 11`, device id, app id,
throttle and steering XORed with the checksum, lights, checksum (sum of the clear bytes), sequence, footer `CC B8 92`
and a last footer byte (high nibble of the command). A wrong checksum gives a weak match (inferred, warning). In the
16-bit UUID list shape the telegram is followed by 8 session bytes that are shown raw.
The answers of the car (manufacturer data 0xFFF0 for revision 1, 0x11AA for revision 2) are shown field by field;
bytes the documentation does not explain are shown raw.

Vectors: `tests/vectors/dissect/cada-documented.json` (cipher pairs, six encoded revision 1 frames, six revision 2
telegrams of the public documentation; the two car answers are built from the documented layouts). The documentation
and the team's Wireshark dissector agree except for one step of the Lua inverse cipher (swap 0x08 reads a wrong byte
there); the documented cipher is used. The simulated dongle sends three CaDA frames.

## Known limits of GATT framing

- Prepare Write / Execute Write (long writes) are not framed; such values are shown as "not assembled".
- A handle mapping cached from an earlier connection also selects the protocol. Its summary ends with "(cached handle)"
  and a note says so; a device whose GATT table changed would be misread until a new discovery is captured.
- Derived commands show "(derived, not verified)" in the summary; weak advertising matches show the failed check
  ("(CRC16 mismatch)", "(seed bytes differ)", "(checksum mismatch)").
- At most 8 characteristic streams are followed per connection.

## XN297L handsets (MK4.0, SCM8)

The original 2.4 GHz handsets of the MK4.0 and the SCM8 are not advertising data: they send native XN297L frames
(capture them in XN297L mode with a 5 byte address and automatic payload length). The frame layer of the core
(`xn.*`: frequency, address in TX_ADDR order, payload, CRC16) hands the payload to the table `xn.payload`, where
`XnHandsetDissector` (`mk4remote.*`, `scm8remote.*`) recognises a handset by the four address bytes after the identity byte
and the payload length:

| Device | Phase | Address (TX_ADDR) | Payload |
|---|---|---|---|
| MK4.0 handset | bind | `<id> 03 4B 44 48` | 5 bytes: ID, `00 00 00` |
| MK4.0 handset | control | `<id> 6C DB 6E 0E` | 8 bytes: ID, CH1 to CH6 (0x80 neutral) |
| SCM8 handset | bind | `<id> 83 4A 58 34` | 3 bytes: ID, `00` |
| SCM8 handset | control | `<id> 8C 54 56 90` | 8 bytes: ID, sticks A to D (0x80 neutral), button bits E to H, toggle bits |

Which stick or button belongs to a channel of the MK4.0 handset is not determined by the documentation: its channels
are shown as CH1 to CH6. The SCM8 buttons follow the documented mapping (E1, E2, F1, ...); each toggle bit flips the
direction of one port A to D in the receiver, whether a set bit means "reversed" is not documented. A frame whose CRC
does not check out is not decoded by the core (no valid length), so it is never labelled as a handset.
Vectors: `tests/vectors/dissect/xn-handsets-documented.json` (the complete example frames of the public documentation;
decoding them also confirms scrambler, bit order and CRC of the frame layer). The simulated dongle sends the four
sample frames (bind and neutral control of each handset) in XN297L mode.

## GATT protocols (service 0xAE3A)

| Dissector | Protocols |
|---|---|
| `vendor.mkh` (`mkh.*`) | hub text protocol of the MKH4.0 and MKH6.0 hubs: messages `T` + length + command + payload + `W` on the write characteristic 0xAE3B, answers on the notify characteristic 0xAE3C |
| same dissector (`diy.*`, protocol `mkdiy`) | binary 18 byte frame `CC AA BB 01 ...` of the DIY module on 0xAE3B |

**Evidence.** The dissector is selected by the characteristic UUID (table `att.value`, keys `AE3B` / `AE3C`), so the handle must
have been learned from a discovery (captured in this connection, or cached from an earlier connection to the same device).
A value of a handle with no known characteristic gets the note "the characteristic of this handle is not known ... no device
protocol is applied" and stays raw bytes. The advertised device name is not consulted. Both device kinds use the same
characteristic; the payload form tells them apart (the documentation describes them as incompatible): text `T..W` or the
binary header `CC AA BB`. The hubs 4.0 and 6.0 share the text protocol; the port count (4 or 6) follows from the length of
the speed and position messages and from the hardware digit in the version answer.

**Stream framing.** A message may be split over several 20 byte writes, and several messages may share one notification.
`MkhFramer` (registered through `IDissectorRegistrar.RegisterFramer`) keeps one bounded state (261 bytes) per connection and
characteristic handle, at ingest time, in capture order. The result of each value (messages completed, characters waiting,
bytes skipped) is stored in the packet's annotation, so the Live and MCP views show "partial message (n characters so far)"
for the first writes and the whole message at the last one, in a derived buffer "Message n". Characters before a `T` are
skipped (the documented single ACK byte `0x01` is such a character); a character that cannot belong to a message drops it
and the framer resynchronises. After a gap (missed connection events), a possible repetition or an uncertain SDU the
buffered partial message is dropped, and a message that has a doubtful value among its parts is marked `(uncertain)`
(flag `warning`). A new connection starts with fresh state.

**Meaning.** All commands of the documentation are decoded (handshake, version, status, speed, position, limits, position
read, reset, stall protection, strength, configuration, disconnect, firmware mode) with typed fields
(`mkh.speed.a` ... `.f`, `mkh.target.*`, `mkh.mask`, `mkh.version`, ...). Commands that the documentation marks as derived
(`2 5 9 a b D` and their answers) carry the note "layout was not verified on a real hub". Unknown commands and layouts that
do not fit are shown as raw text with a warning, not guessed. The DIY frame shows the four speed bytes as offsets from the
neutral value 0x80 (which direction is forward is not documented), the checksum (documented rule) and the footer; a wrong
checksum marks the frame uncertain.

**Vectors.** `tests/vectors/dissect/mkh-documented.json` holds the test vector tables of the two hub documents (46 rows;
provenance per row: verified on hardware, documented, constructed). The 7 DIY frames and the worked checksum examples come
from the DIY documentation.

**Not covered.** The advertised name prefixes (`YX-01` ...) and the advertised service 0xAF30 are not evaluated. Notifications
of the DIY module (content unknown in the documentation) are shown as raw text/bytes.
