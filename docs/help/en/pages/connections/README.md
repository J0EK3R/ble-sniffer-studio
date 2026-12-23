# Connections

The Connections page shows the Bluetooth connections the dongle followed, newest first, and what is known about the attributes (GATT) of the device behind them.

## What you see

For each connection: id, access address, state, initiator and advertiser addresses, interval, encryption state, number of frames, missed events, retransmissions and the number of known attributes. With several dongles a `dongle` column shows which dongle holds the connection.

Click a connection to list its attributes: handle, kind, UUID, name, properties and service. The last column says how sure the program is:

- **discovered**: seen in this capture,
- **cached**: learned in an earlier connection of the same device,
- **inferred**: guessed from traffic.

## Good to know

- The page is empty until a connection was followed: [Following a connection](../../guides/follow-connection/README.md).
- Encrypted data stays encrypted. After encryption starts the payloads show as "Encrypted payload"; nothing is decrypted.
- The page needs [Protocol dissection](../../settings/dissection/README.md). With dissection off it only says so.

## Related

- [Live](../live/README.md)
- [Devices](../devices/README.md)
