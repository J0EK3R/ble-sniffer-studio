# What the BLE stack decodes

The sniffer sees packets on the air, not the host's view of a connection. This page lists what is decoded and where
the limits are.

## Decoded layers

- Advertising: PDU types, addresses, AD structures (flags, names, UUIDs, manufacturer data, service data, TX power).
- CONNECT_IND with all link layer parameters. The frame is shown, but it does not start connection tracking by
  itself (it may belong to a neighbour's connection): the firmware's `I conn new` line does, and takes over the
  addresses and parameters of the CONNECT_IND with the same access address.
- Data channel header (LLID, NESN, SN, MD), CRC, LL control PDUs (version, feature, connection update, channel map,
  encryption, termination, PHY, length, ...).
- L2CAP basic frames and the LE signaling channel; SMP (pairing PDUs and error codes).
- ATT (all opcodes) and GATT: services, characteristics, descriptors, well-known value formats (device name, battery
  level, CCCD). Unknown characteristics are shown as raw bytes.

## Several dongles

Each dongle has its own link analyzer: a connection is decoded from the frames of the dongle that follows it, and
its `get_connections` entry names that dongle. Two dongles never share a connection state, so a second dongle that hears the
same connection does not improve the decoding (see [multi-dongle.md](multi-dongle.md)).

## GATT map

The analyzer learns the attribute table from discovery responses (Read By Group Type, Read By Type, Find Information,
Find By Type Value) and from a plain Read (offset 0) of the Device Name handle that the same connection discovered. A map is kept per device (advertiser address, else access
address; 16 devices, 2048 attributes each). The device key includes the address type (`.../public`,
`.../random`): the same six bytes as a public and as a random address are two devices. Attribute quality:

- **discovered**: seen in this capture,
- **cached**: learned in an earlier connection of the same device (a central usually does not discover again),
- **inferred**: guessed from traffic, for example a CCCD write.

Handles without any information are shown as handles only.

## Limits

- Encrypted links: after LL_START_ENC_REQ every non-empty payload is shown as "Encrypted payload"; nothing is decrypted.
  If the start of encryption was missed, three start fragments with an implausible channel id mark the link as
  "probably encrypted".
- Missed packets: the sniffer cannot hear everything. A gap in connection events or a firmware gap flag breaks pending
  reassembly and marks the next packets as uncertain. An ATT request that was open at that moment stays a candidate:
  the response is shown with "match uncertain", and nothing is learned from the pair (no handle, UUID or device name).
- Retransmissions: a packet with the SN of the previous packet of its direction is skipped as a retransmission only
  when it is proven: no gap flag, no skipped event, no second packet of the same direction in one event, the previous
  packet of the direction was in the same or the previous connection event, and the NESN of the other side (first
  packet after it, and the latest one) never acknowledged it. Otherwise the packet is analysed like a new one and
  marked "possible retransmission" (a missed packet can make a new packet carry the same SN). Consequence: when
  the other direction is not heard at all, a real retransmission is not recognised and its content appears twice.
  Exception: a packet with the same SN, LLID and payload as the previous non-empty packet of its direction, in the
  same or the next event and without gap or skipped event, is shown as "likely retransmission" and not appended to a
  reassembly (a lost acknowledgement makes the sender repeat a fragment). If a doubtful fragment does go into an SDU,
  the SDU, the completing frame, the tree and the Info column say "content not certain" and nothing is learned
  from it (GATT map, names, request matching).
- At most 8 connections are tracked (a connection that is followed is never evicted); an L2CAP message larger than
  1024 bytes is not reassembled; a continuation that is longer than the announced SDU breaks the SDU.

## Known limits (reviewed, not fixed)

- `I conn upd` and `I conn lost` carry no access address, so they are applied to the connection of the last
  `I conn new` (the firmware follows one connection at a time).
- "Clear buffer" removes the frames but keeps the analyzer state: the connection list stays, and its first and last
  frame numbers (`first_seq`, `last_seq`) may point to frames that are gone.
- Attributes learned from a connection stay "cached" after a GATT change on the device (Service Changed is not
  evaluated).
- A bad-CRC packet does not break a pending reassembly by itself (only the retransmission verdict is made uncertain).

## Verification status

Verified against an independent source (a Bluetooth controller implementation and the team's firmware parser): the
CONNECT_IND layout (a test replays a vector the firmware parser decodes to the same values), the LL control layouts,
header bits, ATT opcodes, SMP codes and error names, L2CAP signaling codes, HCI error names.

Decision: the retransmission rule starts from the SN of the previous packet of the same direction and demands the
NESN of the other direction as a second witness (see Limits). NESN alone would misclassify packets the receiver lost.

Not verified: no Wireshark cross-check was possible (tshark is not available on the development machine); the
direction of LL_START_ENC_REQ and Core version names above 5.4 rest on memory and the firmware tests.
