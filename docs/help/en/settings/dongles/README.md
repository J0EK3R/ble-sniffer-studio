# Dongles card (several dongles)

The Dongles card lists the dongles the program should use. Two or more entries switch the program to several dongles (needs a restart); with no entry it uses the one dongle it finds.

## What you can do

1. Press **Detect dongles**. The ports that look like a dongle appear, with the serial number when the operating system reports one.
2. **Add** next to a port, or **Add all detected**. **Add** at the top creates an empty entry.
3. Fill in a **label** if you like (free text, for example "Left").
4. Name each dongle by **serial** (survives a replug on another port) or by **port**, not both.
5. Untick **enabled** to keep an entry without opening the dongle. **Remove** deletes an entry.
6. Press **Save**. The card shows the result.

## What applies when

- Port, serial and label of an existing entry apply at once (that dongle reconnects).
- Adding, removing and enabling need a restart.

## Rules

At most 8 entries; ids, serials and ports must be different; at most one entry may name neither port nor serial (it then takes a free dongle); at least one entry must be enabled.

## Related

- [Several dongles (recipes)](../../guides/several-dongles/README.md)
- [Dongles (several dongles)](../../pages/dongles/README.md)
- [Two dongles look equal / no serial](../../troubleshooting/dongles-look-equal/README.md)
