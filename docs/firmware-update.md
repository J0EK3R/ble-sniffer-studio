# Firmware update of the dongle

The Settings page has the topic **Dongles > Firmware** (with two options at the top). It shows the firmware each
dongle runs, checks the [firmware repository](https://github.com/J0EK3R/ble-sniffer-firmware) for a newer release on request, downloads
and verifies it, and flashes it onto one dongle. It works in the browser UI and in the Windows app, with one dongle or several.

![Confirmation before flashing](images/firmware-confirm.png)

## What you do

1. **Check for updates**: the page lists the releases (pre-releases only if "Offer pre-releases" is on) and marks dongles that are behind.
2. **Download** a release. Checksum, UF2 structure, family id and address range are verified; the file is kept in `<data dir>/firmware/<version>/`.
   Without a network, **Use a local .uf2 file** takes a file of your own after the same structure, family and range checks (no manifest, so the
   version cannot be compared afterwards; the SHA-256 is shown).
3. **Flash...** in the row of a dongle shows what will happen. **Flash now** starts it. Nothing is written before that click.
4. The dongle enters its bootloader: by command if it reports the capability `uf2boot` (firmware 2.2.0 or newer), otherwise the page asks you
   to press the button on the dongle once. The program finds the UF2BOOT drive, copies the file, waits for the dongle and checks the version.

![Waiting for the button](images/firmware-guided.png)

![Done](images/firmware-done.png)

## The result of a flash

Directly above the list of steps a banner states the outcome: success ("Update successful: dongle d2 now runs firmware 2.2.1 (was 2.2.0)",
`role=status`) or failure (message and hint, `role=alert`). It is scrolled into view, stays until **Dismiss** or the next flash, and for a
local file shows the version the dongle reports. About 10 s after the drive has vanished without a serial port the steps say that replugging
is safe now (never while the drive is still there). If the run ended with "did not come back" and the dongle of that run connects later, the
service notices it when the view is built (no extra thread) and the banner becomes a success (expected version) or a clear mismatch message.
Every activity log line of a failure names the step at which the flash ended.

## What is checked, and when

| Before anything is written | How |
|---|---|
| The file is the release | SHA-256 and size against the manifest (`manifest.json` of the release); the file is the sibling asset the manifest names |
| The file is a UF2 for this dongle | 512 byte blocks, magic numbers, flag, family id `0xADA52840`, numbering, payload at most 256 bytes at 256 byte aligned addresses |
| It cannot touch the bootloader | every block lies in `0x1000` .. `0xAD000` (the Nordic MBR below and the bootloader above are never written); the range of the image equals the one in the manifest |
| This studio may flash it | `min_studio` of the manifest |
| The target drive is the dongle's | `INFO_UF2.TXT` of the drive names one of the accepted bootloader identities (table below, compared exactly on both lines); exactly one new drive appeared after the dongle was asked to enter its bootloader; no drive of an accepted identity was mounted before |
| Nothing else is going on | one firmware operation at a time (server side), one dongle at a time |

The label of the drive (UF2BOOT) is not trusted, only `INFO_UF2.TXT` is.

### Accepted bootloader identities

Dongles ship with different UF2 bootloaders. The studio accepts the union of: its built-in identities, the primary pair of the release
manifest (`bootloader.model` / `bootloader.board_id`) and the optional list `bootloader.accepted` of the manifest (duplicates are fine). The built-in identities are always accepted: a manifest can add identities but never narrow the set.

| Bootloader | `Model:` | `Board-ID:` |
|---|---|---|
| 0.2.13 (primary) | `nRF52840 MDK USB Dongle` | `nRF52840-Dongle-v1` |
| 0.7.1 | `Makerdiary nRF52840 MDK USB Dongle` | `nRF52840-MDK-USB-DONGLE` |

Manifest form (schema stays 1; older studios ignore `accepted` and read the primary pair, so the primary must stay the 0.2.13 pair):

```json
"bootloader": {
  "model": "nRF52840 MDK USB Dongle",
  "board_id": "nRF52840-Dongle-v1",
  "accepted": [
    { "model": "Makerdiary nRF52840 MDK USB Dongle", "board_id": "nRF52840-MDK-USB-DONGLE" }
  ]
}
```

At most 8 entries, each with a non-empty `model` and `board_id`; a malformed entry makes the whole manifest invalid. A drive with any other
identity is refused ("The drive 'X / Y' is not the nRF52840 MDK USB Dongle"). The address range `0x1000` .. `0xAD000` is the same for both.

## What happens to the capture

A running recording is stopped and saved first and not restarted. The capture of the flashed dongle stops, the other dongles keep capturing.
The studio keeps the configuration and the wish to capture of the flashed dongle and applies both again when the new firmware answers, so the
dongle continues as before. If a flash fails, the port of the dongle is taken again and the normal reconnect handles the rest.

## Errors and what to do

| Message | Hint |
|---|---|
| Could not reach GitHub (...) | Check the connection or use a local .uf2 file. |
| No firmware release found. | Pre-releases are hidden unless "Offer pre-releases" is on. |
| The release manifest is not usable (...) | Nothing was written. Try again later. |
| This firmware needs ble-sniffer-studio X or newer. | Update the studio. |
| The downloaded file does not match the release / is not valid | Nothing was written. Try again; if it persists, report it. |
| The dongle is not connected. | Connect it first (Dongles page). |
| A UF2BOOT drive is already present. | Another dongle is in its bootloader: finish or unplug it first. |
| The dongle refused the bootloader command. | The guided step follows: press the button once. |
| The dongle is in its bootloader, but the UF2BOOT drive is not mounted. | Linux only: the bootloader is visible to the system (label `UF2BOOT` or USB id `2886:f00f`), but nothing mounted it. Install the automount rule (`install-linux.sh` does by default) or mount it for the service user, then Retry. No button press is asked for. |
| The UF2BOOT drive did not appear. | Press the button once (LED green), check the cable, flash again. (A dongle that ignored the command and restarted also ends up here: the page then asks for the button.) |
| The drive is not the nRF52840 MDK USB Dongle / more than one drive appeared | Unplug the other devices and flash again. |
| Copying to the drive failed | The dongle is still in the bootloader and cannot be damaged. Retry, or copy the saved file by hand. |
| The drive disappeared during the copy | Replug the dongle, press the button and flash again. The bootloader is never overwritten. |
| The dongle did not come back within 30 s | Unplug and replug; the program connects by itself. If a UF2BOOT drive shows up instead, copy the file again. After a flash that was started by command this is a known behaviour of firmware 2.2.x. If the button was used: in a virtual machine a likely cause is a USB pass-through by vendor/product id (the bootloader uses another id than the firmware): pass the dongle through by USB port. |
| The dongle reports X instead of Y after flashing | Flash again; if it persists, copy the file by hand and report it. |

A copy error that arrives when the drive vanishes after the whole file was written counts as success (the bootloader restarts by itself once
the last block is in): the error can come from the write of the last block, the flush, the close or a directory update. The sequence then
waits for the dongle and the version check decides; if the dongle only connects later with the expected version, the late return still turns
the result into a success. Only a drive that vanishes before the last block was written is "The drive disappeared during the copy".

## Network and security

- The network is used only by **Check for updates** and **Download**, and once at start if `[firmware] check_on_start = true`. That check never
  flashes. The only thing sent besides the request is the `User-Agent` `ble-sniffer-studio/<version>`.
- Addresses: the list of releases from `api.github.com`, files only from `https://github.com/J0EK3R/ble-sniffer-firmware/releases/download/`. Size
  limits: list 2 MiB, manifest 64 KiB, firmware file 1 MiB; timeouts 10 s (list) and 60 s (download).
- Flashing is an administrative action. It needs nothing beyond the protection of the UI itself (token login, Origin rule, `--no-auth` only on loopback);
  everybody who can use the UI can already change the settings. The target is a dongle id and a file the service verified itself, never a path from the
  browser; a local file arrives as bytes and is limited to 1 MiB.
- Firmware update is **not exposed over MCP or MQTT**: no tool, no topic, no change of `status`. `fw` and `fw_ok` remain the only firmware facts there.
- A flash runs in the background of the program, so closing the browser tab does not interrupt it. Closing the program during the copy is not supported.
- The stored files are verified again before every use, but they are not signed: anybody who can write into your user profile can replace them. The
  checks of the image (family id, range, drive) still apply.

## Platforms

| | |
|---|---|
| Windows (app and CLI) | the drive appears by itself; this is the tested target (see the [checklist](windows-checklist.md), section 11) |
| Linux, macOS (desktop app or CLI) | the program never mounts anything itself. If your desktop mounts the UF2BOOT drive (`/media/<user>/...`, `/run/media/<user>/...`, `/Volumes/...`) the flash works like on Windows. Otherwise check and download work, the page shows the saved file and the sequence ends with "The UF2BOOT drive did not appear" (or, on Linux, "...is in its bootloader, but the UF2BOOT drive is not mounted"); copy the saved file to the drive by hand. |
| Headless Linux (Raspberry Pi service) | `install-linux.sh` installs the udev rule `99-uf2boot-automount.rules`, which mounts the UF2BOOT drive for the service user below `/media/ble-sniffer/UF2BOOT`; `--no-automount` skips it ([raspberry-pi.md](raspberry-pi.md)). Hand copy stays the fallback |

## Settings

`[firmware] prereleases` (false) and `check_on_start` (false), see [config.md](config.md).

## Developer notes

- `Core/Firmware`: `ReleaseManifest` (contract C1), `Uf2Image`, `FirmwareFlasher` (the sequence), `Uf2BootDrives` (drive scan), `GitHubReleaseSource` (C3,
  the only code that creates an `HttpClient`), `FirmwareStore`. Host: `FirmwareService` behind `IFirmwareAccess`. UI: `FirmwareCard`.
- The contract between firmware and studio (manifest, bootloader command `bootloader uf2`, release assets) is defined in the firmware repository.
- Simulation: `SimulatedDongle` (bootloader state, drive, button, switches for every failure), `SimulatedFirmware` (stand-in images, release source,
  boot drives). `--simulate` offers 2.2.0 and the pre-release 2.3.0; the simulated dongle starts with 2.1.0 (button path), presses its own button
  1.5 s after being asked and needs 1.5 s to come back. Stand-in images are stored in a temporary folder, never next to real downloads.
- A local file is read by the page in 16 KiB pieces through small JavaScript helpers (`studio.pickFile`, `studio.readChunk`), not through the framework's
  `InputFile` stream: in this host the framework's stream channel did not deliver data (the read timed out), so it is not used.

## Hardware checklist (real dongle, Windows)

Not yet run, see [windows-checklist.md](windows-checklist.md), section 11. Nothing in this document has been verified on hardware.
