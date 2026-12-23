# Capture: recording, buffer and duplicates

Settings > Capture holds where recordings go, how many frames the program keeps in memory and how several dongles share a duplicate window. (Which serial port to use, and starting the capture when connected, are under Settings > Dongles > Connection: see [Dongles](../dongles/README.md).)

## Recording

- **Recording directory**: where recordings are written. A relative path is relative to the config file. Needs a restart. Next to the path **Show in Explorer** (Windows app) or **Copy** (browser) and, in the Windows app, **Choose...** help you find or pick the folder.

## Buffer and duplicates

- **Buffer size (frames)** (Advanced): the ring buffer of the newest frames (100 to 1000000).
- **Duplicate window (ms)** (Advanced): for several dongles, see [Duplicate frames](../../troubleshooting/duplicate-frames/README.md).

## Good to know

- `ble-sniffer-studio --list-ports` prints the serial ports the command line program sees.
- If the dongle is unplugged, the program keeps trying to connect again.

## Related

- [Dongles](../dongles/README.md)
- [Protocol dissection](../dissection/README.md)
- [Dongle not found](../../troubleshooting/dongle-not-found/README.md)
- [Recordings](../../pages/recordings/README.md)
