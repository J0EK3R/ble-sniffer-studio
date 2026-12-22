# What the BLE stack decodes

The sniffer sees packets on the air, not the host's view of a connection. This page lists what is decoded and where
the limits are.

## Decoded layers

- Advertising: PDU types, addresses, AD structures (flags, names, UUIDs, manufacturer data, service data, TX power).
- CONNECT_IND with all link layer parameters; the access address starts connection tracking.
- Data channel header (LLID, NESN, SN, MD), CRC, LL control PDUs (version, feature, connection update, channel map,
  encryption, termination, PHY, length, ...).
- L2CAP basic frames and the LE signaling channel; SMP (pairing PDUs and error codes).
- ATT (all opcodes) and GATT: services, characteristics, descriptors, well-known value formats (device name, battery
  level, CCCD). Unknown characteristics are shown as raw bytes.

## GATT map

The analyzer learns the attribute table from discovery responses (Read By Group Type, Read By Type, Find Information,
Find By Type Value) and from reads of the device name. A map is kept per device (advertiser address, else access
address; 16 devices, 2048 attributes each). Attribute quality:

- **discovered**: seen in this capture,
- **cached**: learned in an earlier connection of the same device (a central usually does not discover again),
- **inferred**: guessed from traffic, for example a CCCD write.

Handles without any information are shown as handles only.

## Limits

- Encrypted links: after LL_START_ENC_REQ every non-empty payload is shown as "Encrypted payload"; nothing is decrypted.
  If the start of encryption was missed, three start fragments with an implausible channel id mark the link as
  "probably encrypted".
- Missed packets: the sniffer cannot hear everything. A gap in connection events or a firmware gap flag breaks pending
  reassembly and marks the next packets as uncertain; a response may then be shown as unmatched.
- Retransmissions: a packet whose SN equals the SN of the previous good packet of the same direction is a
  retransmission and does not feed reassembly.
- At most 8 connections are tracked; an L2CAP message larger than 1024 bytes is not reassembled.

## Verification status

Verified against an independent source (a Bluetooth controller implementation and the team's firmware parser): the
CONNECT_IND layout (a test replays a vector the firmware parser decodes to the same values), the LL control layouts,
header bits, ATT opcodes, SMP codes and error names, L2CAP signaling codes, HCI error names.

Decision (deviation from the first plan): the retransmission rule compares SN with the previous packet of the same
direction instead of using the opposite direction's NESN, because the latter misclassifies packets the receiver lost.

Not verified: no Wireshark cross-check was possible (tshark is not available on the development machine); the
direction of LL_START_ENC_REQ and Core version names above 5.4 rest on memory and the firmware tests.
