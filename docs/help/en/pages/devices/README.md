# Devices

The Devices page lists every device the dongle has heard, with counters and signal strength. It is the place to pick a device to follow.

## What you see

Kind (`ble` or `xn`), id (the address), name, count of frames, frames with a bad CRC, last / best / average RSSI, when it was last seen, the PDU types and channels it used. With several dongles a `dongles` column names the dongles that heard it. The page shows up to 200 devices.

## What you can do

- **kind**: show all devices, only `ble` or only `xn`.
- **sort**: by last seen, by RSSI or by count.
- **Follow** (Bluetooth devices only): the dongle then follows the connection of that device. See [Following a connection](../../guides/follow-connection/README.md). If something goes wrong, the reason appears under the table.

## Good to know

- The RSSI is the strength at the dongle, not at the device. A value near -50 dBm is close, -90 dBm is weak.
- A device that changes its address now and then shows up as several rows.

## Related

- [Live](../live/README.md)
- [Connections](../connections/README.md)
