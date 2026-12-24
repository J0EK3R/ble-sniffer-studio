# ble-sniffer-studio on Linux (desktop window)

The package `ble-sniffer-studio-app-linux-x64` (or `-arm64`) is a self-contained tarball: unpack it and start `./ble-sniffer-studio-app`. The window is the same UI
as on Windows (Photino.Blazor on WebKitGTK), runs the same host (MCP, MQTT, web UI) and needs no login. Options: `--simulate`, `--config PATH`, `--port NAME`,
`--no-mcp`, `--startup-log PATH`; everything else comes from `config.toml` and the environment like in the CLI ([config.md](config.md)).

> Status: built, and started in CI on a virtual X display. Not yet run on a real desktop, on Wayland or on a Raspberry Pi: use the
> [checklist](linux-macos-checklist.md) and report what differs.

## Libraries

The window needs GTK 3 and WebKitGTK **4.1** (not 4.0) from the system: Ubuntu 22.04 and newer, Debian 12 and newer, Raspberry Pi OS Bookworm and newer.

| System | Install |
|---|---|
| Debian, Ubuntu, Raspberry Pi OS | `sudo apt install libgtk-3-0 libwebkit2gtk-4.1-0 libnotify4` |
| Fedora | `sudo dnf install gtk3 webkit2gtk4.1 libnotify` |
| Arch | `sudo pacman -S gtk3 webkit2gtk-4.1 libnotify` |

Without them, or without a graphical session (no `DISPLAY` and no `WAYLAND_DISPLAY`), the app prints which library is missing and does not crash. With a display
and a running web UI it then opens the web UI in your default browser with a one-time login link (end it with Ctrl+C); without a display use the headless program.
Exit codes: 0 normal, 1 already running, 2 startup error (bad config, port 8780 taken), 3 no window and no browser.

## Serial access

The dongle is a serial device (`/dev/ttyACM0`): your user must be in the group `dialout` (`sudo usermod -aG dialout $USER`, then log in again; Arch: `uucp`).
The dongle is found by its USB id without configuration; `ble-sniffer-studio --list-ports` (headless package) shows what the system reports. ModemManager
can grab the port for a few seconds: the udev rule of the [headless package](raspberry-pi.md) prevents that.

## Platform services

| Action | How |
|---|---|
| Show in file manager | `xdg-open` on the folder (a file opens its folder; selecting the file is not portable) |
| Choose file / folder / save | native GTK dialogs |
| Copy to clipboard | `wl-copy` (Wayland), `xclip` or `xsel` (X11); install one of them. Without a tool the UI shows the text to copy by hand |
| UF2 drive of the firmware update | found if your desktop mounts it below `/media/<user>` or `/run/media/<user>`; otherwise copy the file by hand ([firmware-update.md](firmware-update.md)); the headless package ships an automount rule ([raspberry-pi.md](raspberry-pi.md)) |

## Blank window on Ubuntu 24.04 (AppArmor and user namespaces)

**Symptom:** the window opens (white or empty) but the UI never appears; no error, so the browser fallback does not start either. After about 20 seconds the app
prints a message that names this section (and the startup log gets a `watchdog:` line). The web view of WebKitGTK runs its pages in a sandbox (bubblewrap) that needs
an unprivileged *user namespace*; Ubuntu 24.04 restricts that by default (`kernel.apparmor_restrict_unprivileged_userns=1`). Check with
`sysctl kernel.apparmor_restrict_unprivileged_userns` and `journalctl -k | grep -i apparmor | grep -i userns`.

**Remedies, best first. All of them are untested on a real Ubuntu desktop:**

1. *AppArmor profile for the app* (keeps the restriction for everything else). Save as `/etc/apparmor.d/ble-sniffer-studio` and adjust the path, then
   `sudo apparmor_parser -r /etc/apparmor.d/ble-sniffer-studio`:
   ```
   abi <abi/4.0>,
   include <tunables/global>
   profile ble-sniffer-studio /home/YOU/ble-sniffer-studio/ble-sniffer-studio-app flags=(unconfined) {
     userns,
   }
   ```
   If the page stays blank, the restriction may hit `/usr/bin/bwrap` itself; Ubuntu ships a profile for it in newer releases (`apparmor-profiles`), or add the same kind of profile for `/usr/bin/bwrap`.
2. *Allow user namespaces system wide:* `sudo sysctl -w kernel.apparmor_restrict_unprivileged_userns=0` (persist in `/etc/sysctl.d/`). The sandbox stays on; every program may then create user namespaces.
3. *Do not use the window:* run the headless program and a browser ([raspberry-pi.md](raspberry-pi.md), [lan-access.md](lan-access.md)); the app also keeps its web UI running after the message.

`WEBKIT_DISABLE_SANDBOX_THIS_IS_DANGEROUS=1` switches the sandbox off; the app never sets it and it is not recommended.

**Finding in CI (2026-12-23):** on the GitHub runners (Ubuntu 24.04, x64 and arm64, `kernel.apparmor_restrict_unprivileged_userns = 1`, WebKitGTK 4.1 from the distribution) the window rendered the UI **without** any relaxation or profile, so the restriction alone does not
break the web view there. The blank window therefore depends on more than that setting (WebKitGTK / bubblewrap version, a desktop session with its own AppArmor profiles); the cause on a given machine is not established. The watchdog and the remedies are there for the case it happens; the first real report decides which remedy is right.

## Troubleshooting

- Blank window on Ubuntu 24.04: see the section above. Blank or black window in a virtual machine or without GPU: `WEBKIT_DISABLE_COMPOSITING_MODE=1 ./ble-sniffer-studio-app`.
- `--startup-log /tmp/studio.log` writes the milestones (`window-shown`, `webview-initialized`, `ui-rendered`) and errors; send it with a bug report.
- Menu entry: copy `ble-sniffer-studio.desktop` to `~/.local/share/applications/` and set `Exec=` to the full path (the icon is `app-icon.png`).
