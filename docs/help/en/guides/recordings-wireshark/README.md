# Recordings and Wireshark

A recording saves frames to a file that Wireshark can open. You can record while you capture, or save what is still in the buffer.

## Record live

1. Open [Recordings](../../pages/recordings/README.md).
2. Under **Live recording** enter a name, keep the format `pcapng`, and press **Start recording**.
3. Do what you want to capture. Put a marker with the Live page whenever something happens (type a label, press Enter).
4. Press **Stop recording**. The file appears in the list.

## Save what you already have

Under **Save the buffer** enter a name, choose the kind (`ble` or `xn`) and press **Save**. The buffer holds the newest frames only (20000 by default, see [Dongle and capture](../../settings/capture/README.md)).

## Open it in Wireshark

1. In a browser press **Download** next to the file. In the Windows app press **Show in folder**.
2. Install [Wireshark](https://www.wireshark.org/download.html) if you have not yet, and open the file (File, Open).
3. With pcapng your markers show as packet comments.

## Good to know

- pcapng is the better format: markers, and one interface per dongle with several dongles. Classic pcap holds one link type, so it needs one named dongle.
- Wireshark has its own protocol decoding. The program shows its own view of the same bytes, so the two are good for a cross-check.

## Related

- [Live](../../pages/live/README.md)
- [Several dongles (recipes)](../several-dongles/README.md)
