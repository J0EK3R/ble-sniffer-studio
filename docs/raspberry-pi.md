# ble-sniffer-studio on a Raspberry Pi (headless)

A Raspberry Pi with the dongle plugged in runs ble-sniffer-studio as a service: the web UI and the MCP server are reachable over the LAN (token protected), MQTT and
Home Assistant work as on the PC. No screen is needed. The window app also exists for `linux-arm64` ([linux.md](linux.md)).

> Status: the package builds and its headless program starts in CI on a Linux arm64 runner; the install script is tested as a dry run into a temporary root
> and the unit with `systemd-analyze verify`. **Never run on a Raspberry Pi** (serial access, udev, systemd, performance are unchecked).

## Requirements

- Raspberry Pi 3, 4, 5 or Zero 2 W with **64-bit** Raspberry Pi OS (Bookworm or newer, Lite is fine). 32-bit OS is not supported.
- The dongle with firmware 2.1.0 or newer in a USB port.

## Install

1. Download the artifact `ble-sniffer-studio-cli-linux-arm64` of the latest CI run (a tarball) and copy it to the Pi.
2. On the Pi:
   ```
   mkdir ble-sniffer-studio && tar -xzf ble-sniffer-studio-cli-linux-arm64.tar.gz -C ble-sniffer-studio
   cd ble-sniffer-studio && sudo ./install-linux.sh --enable
   ```
   The script installs to `/opt/ble-sniffer-studio`, creates the system user `ble-sniffer` (group `dialout`), installs the systemd unit and two udev rules (the group may use the
   dongle, ModemManager leaves it alone; the UF2BOOT drive of the firmware update is mounted for the service user, see below) and starts the service. `--prefix`, `--no-lan`, `--no-automount` and `--uninstall` are explained by `--help`.
3. Replug the dongle once so the udev rule applies, then check: `systemctl status ble-sniffer-studio` and `ble-sniffer-studio --list-ports` (shows `2FE3:0100`).

## Use it

- **Network.** By default the service listens on all interfaces (`0.0.0.0:8780`, plain HTTP) and **MCP always requires the access token**; the web UI is **open without a login by default** (anyone on the LAN can use it, including settings and firmware flashing; switch the login on in Settings > Access > Token); `--no-lan` at install time keeps it on the Pi
  (use an SSH tunnel then). If `ufw` is active: `sudo ufw allow 8780/tcp`, only on a trusted LAN. Read [lan-access.md](lan-access.md) first: the traffic is not encrypted.
- **Web UI:** open `http://<pi>:8780/` (the journal lists the addresses). With the login switched on, a login link is printed once per start to the journal instead: `journalctl -u ble-sniffer-studio | grep 'log in'` (a secret, valid 60 minutes, works once).
- **Token for MCP clients:** `sudo -u ble-sniffer XDG_CONFIG_HOME=/var/lib ble-sniffer-studio --show-token`; register as in [lan-access.md](lan-access.md).
- **Settings and data** live in `/var/lib/ble-sniffer-studio` (`config.toml`, token, recordings). Edit with the web UI Settings page (listener changes need `sudo systemctl restart ble-sniffer-studio`).
- **Logs:** `journalctl -u ble-sniffer-studio -f`. **Stop / start:** `sudo systemctl stop|start ble-sniffer-studio`.
- **Firmware update** of the dongle works from the web UI (Settings > Dongles > Firmware). A Pi without a desktop mounts nothing, so the installer adds the udev rule
  `/etc/udev/rules.d/99-uf2boot-automount.rules` (`systemd-mount`, owner = the service user, mount point `/media/ble-sniffer/UF2BOOT`). On a desktop install that already
  mounts drives, install with `--no-automount` (the drive would be mounted twice). `--uninstall` removes the rule again, but only while it still carries the first line
  `# ble-sniffer-studio automount`; a rule of your own with that name is left alone.
  Check: put the dongle in its bootloader (the update does it), then `ls /media/ble-sniffer/UF2BOOT` shows `INFO_UF2.TXT`, and `journalctl -b | grep -i systemd-mount` shows the mount. If the page says "the dongle is in its bootloader, but the UF2BOOT drive is not mounted", the rule is
  missing or `systemd-mount` is not installed; mount it by hand or copy the saved file ([firmware-update.md](firmware-update.md)).
  If the dongle does not come back after a flash that was started by command, unplug it and plug it in again (known behaviour of firmware 2.2.x, being investigated in the
  firmware repository); the program connects by itself.

## Troubleshooting

| Symptom | Cause / fix |
|---|---|
| `permission denied` on `/dev/ttyACM0` | the service user is not in `dialout`: `sudo usermod -aG dialout ble-sniffer`, restart the service |
| the dongle connects for a moment and drops | ModemManager probes it: the udev rule `99-ble-sniffer.rules` must be installed (`/etc/udev/rules.d`), replug |
| the update says the drive is not mounted | the automount rule is missing (installed with `--no-automount`?) or `systemd-mount` is not installed (`systemd` package); see Firmware update above |
| `cannot bind MCP port` | port 8780 is taken (`sudo ss -ltnp \| grep 8780`) or set `mcp.port` |
| no `ttyACM`, `--list-ports` shows nothing | cable / port; `dmesg \| tail` shows the enumeration; a hub without power can fail |
| browser cannot connect from the LAN | installed with `--no-lan`, or the firewall |

Uninstall: `sudo ./install-linux.sh --uninstall` (keeps the user and `/var/lib/ble-sniffer-studio`; the script prints how to remove them).
