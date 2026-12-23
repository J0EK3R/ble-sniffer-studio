# Several dongles (recipes)

Several dongles hear more than one. These recipes show common set-ups. Set up the dongles first: [Dongle list](../../settings/dongles/README.md).

## Set up

1. Plug in all dongles.
2. Settings > Dongles > **Dongle list**: **Detect dongles**, **Add all detected**, **Save**.
3. Restart the program. The Dongles page and the dongle column appear.

## Recipe 1: three advertising channels, no gaps

One dongle per advertising channel hears every advertisement. Open [Dongles](../../pages/dongles/README.md) and press **Split advertising channels**, then confirm. The first three enabled BLE dongles get channel 37, 38 and 39 without hopping.

## Recipe 2: follow two devices

Give two BLE dongles a different **follow device** each on the [Configure](../../pages/configure/README.md) page (choose the dongle first). Each dongle follows one connection; [Connections](../../pages/connections/README.md) shows which dongle holds which.

## Recipe 3: Bluetooth plus XN297L

Set one dongle to mode `ble` and one to `xn297l` on the Configure page. The Live table shows both; the filter **kind** separates them.

## Good to know

- Two dongles that hear the same advertisement store it once: [Duplicate frames](../../troubleshooting/duplicate-frames/README.md).
- Times of different dongles are close, not exact: [Times differ between dongles](../../troubleshooting/times-differ/README.md).
- A recording of all dongles is one pcapng file with one interface per dongle.

## Related

- [Dongle list (several dongles)](../../settings/dongles/README.md)
- [Recordings and Wireshark](../recordings-wireshark/README.md)
