# Configure

Here you set the radio options of the dongle. The dongle forgets its settings whenever its port is opened, so the program sends them again after every reconnect.

## What you can do

1. With several dongles, choose the **dongle** first.
2. Choose the **mode**: BLE or XN297L. The fields below change with the mode.
3. Change the fields. A short hint is next to each one.
4. Press **Apply** to send the settings, or **Apply and start** to send them and start the capture.
5. **Save as startup configuration** stores the settings in the config file (`[sniffer.initial]`, or the entry of the selected dongle), so they are used after every start. The previous file is kept as `.bak`; comments in a hand-written file are not kept. The button is disabled when the session cannot save a file.
6. **Reload current** shows the settings the dongle uses now.

## The fields

- **BLE**: advertising channels (`37,38,39`), dwell ms (`0` = stay on the channel), min RSSI dBm (`-127` = off), only advertising, follow scan responses, follow device (`AA:BB:CC:DD:EE:FF`, or `off`).
- **XN297L**: sync mode (address, promiscuous, raw), address, address length, payload length, channels (for example `2,26,80` or `0-83`), dwell ms, rate, scrambled, extra bytes, raw sync word and raw length.

If the firmware of the dongle is older than the program expects, the page warns that some options may be ignored.

## Related

- [Live](../live/README.md)
- [Dongle and capture](../../settings/capture/README.md)
- [Dongles (several dongles)](../dongles/README.md)
