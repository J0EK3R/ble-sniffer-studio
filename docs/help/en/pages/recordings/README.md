# Recordings

The Recordings page writes frames to files you can open in Wireshark and lists the files already there.

## What you can do

- **Live recording**: enter a **name**, choose the **format** (`pcapng` or `pcap`) and press **Start recording**. While it runs the page shows the file, the frame count and the size. **Stop recording** ends it. With several dongles you can pick one dongle or all dongles.
- **Save the buffer**: writes the frames that are still in the buffer to a file. Choose the **kind** (`ble` or `xn`), because one file holds one link type.
- **Files**: the list shows every recording with size and time. In a browser each file has a **Download** button; in the Windows app **Show in folder** opens Explorer.

## Good to know

- A name has 1 to 64 letters, digits, dots, underscores or hyphens and must not start with a dot. The program adds a UTC time stamp, and never overwrites a file.
- pcapng keeps your markers as packet comments. Classic pcap does not.
- With several dongles a pcapng file has one interface per dongle; classic pcap needs one named dongle.
- If a recording is ended by a write error (for example a full disk), the page and the status bar say so.
- Files go to the recording directory shown above the list. You can change it in [Dongle and capture](../../settings/capture/README.md).

## Related

- [Recordings and Wireshark](../../guides/recordings-wireshark/README.md)
- [Live](../live/README.md)
