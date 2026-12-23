# Dongles: connection and dongle list

The Dongle list (Settings > Dongles > Dongle list) lists the dongles the program should use. Two or more entries switch the program to several dongles (needs a restart); with no entry it uses the one dongle it finds.

## Connection

Settings > Dongles > Connection says which serial port to use and whether to capture right away.

- **Serial port**: empty means the program finds the dongle itself (by product name "XN297L Sniffer", or by the USB ids below). Fill it in (for example `COM7` or `/dev/ttyACM0`) when auto-detection fails or you have several serial devices. Applies at once. It is ignored when the dongle list below has two or more entries.
- **Start capturing when connected**: capture starts as soon as the dongle is connected. Needs a restart.
- **USB ids for auto-detection** (Advanced): a comma separated list, default `2FE3:0100`.

## Dongle list: what you can do

1. Press **Detect dongles**. The ports that look like a dongle appear, with the serial number when the operating system reports one.
2. **Add** next to a port, or **Add all detected**. **Add** at the top creates an empty entry.
3. Fill in a **label** if you like (free text, for example "Left").
4. Name each dongle by **serial** (survives a replug on another port) or by **port**, not both.
5. Untick **enabled** to keep an entry without opening the dongle. The **trash can** icon in front of an entry removes it from the list; it shows "Not saved yet" until you press **Save**.
6. Press **Save**. The save bar shows the result.

## What applies when

- Port, serial and label of an existing entry apply at once (that dongle reconnects).
- Adding, removing and enabling need a restart.

## Rules

At most 8 entries; ids, serials and ports must be different; at most one entry may name neither port nor serial (it then takes a free dongle; with two or more entries the list warns about such an entry, because it finds nothing useful: fill it in or remove it); the serial field refuses port names such as `COM8` or `/dev/ttyACM0` (use the port field); at least one entry must be enabled.

## Related

- [Several dongles (recipes)](../../guides/several-dongles/README.md)
- [Dongles (several dongles)](../../pages/dongles/README.md)
- [Two dongles look equal / no serial](../../troubleshooting/dongles-look-equal/README.md)
