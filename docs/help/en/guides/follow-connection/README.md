# Following a connection

A Bluetooth connection hops between channels. The dongle can only follow one if it hears the start of the connection. Then you see the connection, its parameters and the attributes of the device.

## Steps

1. Open [Devices](../../pages/devices/README.md). Find your device (look at the name, the address and the RSSI).
2. Press **Follow** in its row. Now the dongle waits for a connection to that device.
3. Make the connection: connect to the device with your phone or another central. If it is already connected, disconnect it first and connect again, because the dongle must hear the connection request.
4. Open [Connections](../../pages/connections/README.md). The connection appears with its interval and counters. Click it to list the attributes of the device. They fill in while the central discovers services.
5. Open [Live](../../pages/live/README.md). The Info column names the requests and responses (for example `ATT Read By Type Response`). Click a row: the tree shows the fields and highlights the bytes.

## Good to know

- With several dongles each dongle follows at most one connection; the Connections page shows which dongle holds which.
- After encryption starts the data is not readable: the program shows "Encrypted payload".
- Missed packets can make a request and its response look unrelated. The page marks such results as uncertain.
- The same can be set on the [Configure](../../pages/configure/README.md) page ("follow device").

## Related

- [Protocol dissection](../../settings/dissection/README.md)
- [Recordings and Wireshark](../recordings-wireshark/README.md)
