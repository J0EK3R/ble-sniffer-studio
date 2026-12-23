# Dongle and capture

The card "Dongle and capture" says which serial port to use, whether to capture right away and where recordings go.

## Settings

- **Serial port**: empty means the program finds the dongle itself (by product name "XN297L Sniffer", or by the USB ids below). Fill it in (for example `COM7` or `/dev/ttyACM0`) when auto-detection fails or you have several serial devices. Applies at once.
- **Start capturing when connected**: capture starts as soon as the dongle is connected. Needs a restart.
- **Recording directory**: where recordings are written. A relative path is relative to the config file. Needs a restart.
- **Advanced**: **Buffer size (frames)**, the ring buffer of the newest frames (100 to 1000000); **Duplicate window (ms)** for several dongles (see [Duplicate frames](../../troubleshooting/duplicate-frames/README.md)); **USB ids for auto-detection**, a comma separated list, default `2FE3:0100`.

With the Dongles card in use (two or more entries), the Serial port setting is ignored.

## Good to know

- `ble-sniffer-studio --list-ports` prints the serial ports the command line program sees.
- If the dongle is unplugged, the program keeps trying to connect again.

## Related

- [Dongles card (several dongles)](../dongles/README.md)
- [Dongle not found](../../troubleshooting/dongle-not-found/README.md)
- [Recordings](../../pages/recordings/README.md)
