# Dongles (several dongles)

This page exists only when the program runs with two or more dongles (see [Dongles card](../../settings/dongles/README.md)). With one dongle the navigation has no Dongles link, and the page just points you back to Live.

## What you see

One row per dongle: id, label, port, serial, firmware, link state, mode, running, frames per second, CRC errors, duplicates, followed device and the last error.

## What you can do

- **Start**, **Stop** one dongle.
- **Release** gives the serial port back (for example so another program can use it); the dongle stays released until you press **Connect**.
- **Configure** opens the [Configure](../configure/README.md) page for that dongle.
- **Split advertising channels**: gives the first three enabled BLE dongles one advertising channel each (37, 38, 39, no hopping), so no advertisement is missed while one dongle is busy on another channel. It asks for confirmation first and needs at least two such dongles.
- Below the table, **Ports that look like a dongle** lists detected ports with their serial number and which dongle uses them.

Buttons of a dongle that is switched off (not enabled) are disabled.

## Related

- [Several dongles (recipes)](../../guides/several-dongles/README.md)
- [Duplicate frames](../../troubleshooting/duplicate-frames/README.md)
- [Dongle not found after replug](../../troubleshooting/dongle-after-replug/README.md)
