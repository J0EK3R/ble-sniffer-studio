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
   The script installs to `/opt/ble-sniffer-studio`, creates the system user `ble-sniffer` (group `dialout`), installs the systemd unit and a udev rule (the group may use the
   dongle, ModemManager leaves it alone) and starts the service. `--prefix`, `--no-lan` and `--uninstall` are explained by `--help`.
3. Replug the dongle once so the udev rule applies, then check: `systemctl status ble-sniffer-studio` and `ble-sniffer-studio --list-ports` (shows `2FE3:0100`).

## Use it

- **Network.** By default the service listens on all interfaces (`0.0.0.0:8780`, plain HTTP) and **always requires the access token**; `--no-lan` at install time keeps it on the Pi
  (use an SSH tunnel then). If `ufw` is active: `sudo ufw allow 8780/tcp`, only on a trusted LAN. Read [lan-access.md](lan-access.md) first: the traffic is not encrypted.
- **Web UI:** open `http://<pi>:8780/`. The login link is printed once per start to the journal: `journalctl -u ble-sniffer-studio | grep 'log in'` (a secret, valid 60 minutes, works once).
- **Token for MCP clients:** `sudo -u ble-sniffer XDG_CONFIG_HOME=/var/lib ble-sniffer-studio --show-token`; register as in [lan-access.md](lan-access.md).
- **Settings and data** live in `/var/lib/ble-sniffer-studio` (`config.toml`, token, recordings). Edit with the web UI Settings page (listener changes need `sudo systemctl restart ble-sniffer-studio`).
- **Logs:** `journalctl -u ble-sniffer-studio -f`. **Stop / start:** `sudo systemctl stop|start ble-sniffer-studio`.
- **Firmware update** of the dongle works from the web UI only if the UF2BOOT drive is mounted below `/media`; a Pi without a desktop mounts nothing, so mount it by hand
  (`sudo mkdir -p /media/UF2BOOT && sudo mount /dev/sda /media/UF2BOOT`) or copy the downloaded file ([firmware-update.md](firmware-update.md)).

## Troubleshooting

| Symptom | Cause / fix |
|---|---|
| `permission denied` on `/dev/ttyACM0` | the service user is not in `dialout`: `sudo usermod -aG dialout ble-sniffer`, restart the service |
| the dongle connects for a moment and drops | ModemManager probes it: the udev rule `99-ble-sniffer.rules` must be installed (`/etc/udev/rules.d`), replug |
| `cannot bind MCP port` | port 8780 is taken (`sudo ss -ltnp \| grep 8780`) or set `mcp.port` |
| no `ttyACM`, `--list-ports` shows nothing | cable / port; `dmesg \| tail` shows the enumeration; a hub without power can fail |
| browser cannot connect from the LAN | installed with `--no-lan`, or the firewall |

Uninstall: `sudo ./install-linux.sh --uninstall` (keeps the user and `/var/lib/ble-sniffer-studio`; the script prints how to remove them).
