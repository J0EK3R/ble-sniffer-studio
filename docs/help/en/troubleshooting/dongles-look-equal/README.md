# Two dongles look equal / no serial

**Symptom:** with several dongles the list shows two ports that look the same, or the serial column is empty.

## Why it matters

A dongle can be named by its **serial number** or by its **port**. The serial stays the same when you plug the dongle into another port; a port name can change after a replug (COM numbers on Windows, `ttyACM` numbers on Linux).

## Steps

1. Settings > Dongles > [Dongle list](../../settings/dongles/README.md), **Detect dongles**. The serial is shown when the operating system reports one.
2. **With a serial:** use **Add** or **Add all detected**: the entry uses the serial.
3. **Without a serial:** the entry uses the port. Tell the dongles apart one at a time: unplug one, press **Detect dongles**, and see which port is gone. Give each entry a **label** ("left", "right") so you recognise it on the [Dongles](../../pages/dongles/README.md) page.
4. After a replug check on the Dongles page that each label still sits on the right dongle.

## Two ports with the same serial

The dongle reports an error naming both ports, because it cannot know which one is meant. Name those dongles by port instead.

## Related

- [Dongle not found after replug](../dongle-after-replug/README.md)
- [Several dongles (recipes)](../../guides/several-dongles/README.md)
