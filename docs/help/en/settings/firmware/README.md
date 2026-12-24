# Firmware (update the dongle)

The Firmware page shows which firmware each dongle runs, looks for a newer release on GitHub when you ask, downloads and checks it, and flashes it onto one dongle. Nothing happens by itself: the network is used only when you press **Check for updates** or **Download** (or once at start, if you switch that on in the **Firmware updates** setting above), and nothing is written to a dongle before you confirm.

## What you can do

1. Press **Check for updates**. The page lists the newest release and says whether a dongle is behind. Pre-releases (test versions) appear only if **Offer pre-releases** is on in the **Firmware updates** setting.
2. Press **Download** next to a release. The file is checked (checksum, UF2 structure, family id, address range) and kept on this computer.
3. No network? Press **Use a local .uf2 file** and choose a file. It gets the same structure, family and range checks; its checksum is shown so you can compare it with the one the publisher gives.
4. Press **Flash...** in the row of a dongle. The page shows what will happen. Press **Flash now** to start, or **Cancel**.
5. If the dongle needs the button (firmware older than 2.2.0, or the command failed), the page asks you to press the button on the dongle once: the LED turns green and a drive named UF2BOOT appears. The program finds the drive, copies the file, waits for the dongle and checks the new version.

6. When the flash is over, a highlighted result stands directly above the steps: green "Update successful: dongle d2 now runs firmware 2.2.1 (was 2.2.0)" or a red message with what to do. It stays until you press **Dismiss** or start the next flash. For a local file the card shows the version the dongle reports (it cannot compare it with an expected one).
7. If the drive is gone and the dongle shows no serial port for about 10 s, the steps say that unplugging and replugging is safe now. If the dongle then connects after the 30 s limit, the red message turns into the real result: green when it runs the expected version, otherwise a clear message.

## What happens to your capture

- A running recording is stopped and saved first. It is not started again.
- The capture of the flashed dongle stops. The other dongles keep capturing.
- After the flash the dongle gets its configuration back and continues capturing if it did before.
- The dongle is unavailable for about a minute.

## Safety

- Only one firmware operation runs at a time, and only one dongle at a time.
- The program writes only to a drive whose `INFO_UF2.TXT` names this dongle's bootloader, and only if exactly one such drive appeared after you started.
- Images are limited to the application area. The bootloader of the dongle cannot be overwritten.

## If something goes wrong

| Message | What to do |
|---|---|
| Could not reach GitHub | Check the connection or use a local .uf2 file. |
| The downloaded file does not match the release | Nothing was written. Try again. |
| A UF2BOOT drive is already present | Another dongle is in its bootloader: finish or unplug it first. |
| The dongle is in its bootloader, but the UF2BOOT drive is not mounted | Linux without a desktop: mount the UF2BOOT drive (the headless install does it with its automount rule), then press Retry. No button press is needed. |
| The UF2BOOT drive did not appear | Press the button on the dongle once, check the USB cable, flash again. |
| The drive is not the nRF52840 MDK USB Dongle | Unplug other boards and flash again. |
| Copying to the drive failed | The dongle is still in the bootloader and cannot be damaged. Flash again, or copy the saved file by hand. |
| The drive disappeared during the copy | Replug the dongle, press the button and flash again. |
| The dongle did not come back | Unplug and replug it. If a UF2BOOT drive shows up instead, flash again. If you used the button and the studio runs in a virtual machine, a likely cause is a USB pass-through by vendor/product id (the bootloader uses another id than the firmware): pass the dongle through by USB port. |
| The dongle reports another version | Flash again; if it persists, copy the file by hand and report it. |

## Good to know

- On Windows the drive appears by itself. On Linux and macOS the drive must be mounted by your desktop; if it is not, the downloaded file is in the folder shown on the page and can be copied by hand.
- Firmware update is not available over MCP or MQTT, only here.

## Related

- [Capture](../capture/README.md)
- [Dongle list (several dongles)](../dongles/README.md)
- [Dongle does not show up / port name](../../troubleshooting/dongle-not-found/README.md)
