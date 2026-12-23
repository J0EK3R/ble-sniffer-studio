# Dongle not found

**Symptom:** the status bar shows `link: disconnected` (red), the Status page shows a last error such as "sniffer dongle not found; set 'port' in the config or use --port", and no frames arrive.

## Steps

1. **Check the plug.** Plug the dongle in directly or through a good cable. Wait a few seconds: the program tries again by itself every few seconds (2 to 10).
2. **Another program may hold the port.** A second instance of this program, Wireshark or a serial terminal can keep the port. Close it. With several dongles press **Release** and then **Connect** on the [Dongles](../../pages/dongles/README.md) page.
3. **Name the port yourself.** Open Settings, card [Dongle and capture](../../settings/capture/README.md), and enter the **Serial port** (`COM7` on Windows, `/dev/ttyACM0` on Linux). Save: it applies at once. On Windows look up the COM number in Device Manager under Ports; with the command line program `ble-sniffer-studio --list-ports` lists them.
4. **"several dongles found"** means more than one port looks like a dongle. Set the Serial port, or use the [Dongles card](../../settings/dongles/README.md).
5. **"could not open port"** on Linux: your user needs the right to use the serial port (often the group `dialout`).
6. **Different USB id?** If your dongle reports another id, add it to **USB ids for auto-detection** (Advanced) in the same card.

## Still nothing?

Start the program with `--simulate`. If that works, the program is fine and the problem is the dongle, the cable or the port.

## Related

- [Dongle not found after replug](../dongle-after-replug/README.md)
- [Status](../../pages/status/README.md)
