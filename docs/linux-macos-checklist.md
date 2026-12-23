# Linux / macOS checklist (real machines)

For the first run on a real Linux desktop, a Mac and a Raspberry Pi. Each step names the expected result; note what differs. Nothing here has been run on real hardware yet.
Get the packages from the latest `ci` run of the branch (artifacts, see [platforms.md](platforms.md)).

## 1. Linux desktop (x64 or arm64)

1. Install the libraries ([linux.md](linux.md)), unpack `ble-sniffer-studio-app-linux-*.tar.gz`, run `./ble-sniffer-studio-app --simulate`.
   Expected: a window with the left navigation; Live shows frames from "Sim Beacon" at about 30 per second; the status bar says `link: connected`, `port SIM0`; no login page.
2. Close the window, start it again twice. Expected: the process ends on close; a second instance while one runs prints "already running".
3. Run it in a Wayland session and in an X11 session. Expected: the same; note blank windows (then try `WEBKIT_DISABLE_COMPOSITING_MODE=1`).
4. Start without the libraries (or in a console without `DISPLAY`). Expected: a message naming what is missing, no crash dump; with a display the browser opens the web UI.
5. Plug the dongle, `./ble-sniffer-studio-app` without arguments (user in `dialout`). Expected: `link: connected`, port `/dev/ttyACMx`, firmware version, with no configuration.
   Not found: send `ble-sniffer-studio --list-ports` and `ls -l /sys/class/tty/ttyACM0/device/` (headless package).
6. Settings: "Show in file manager" next to a path (opens the folder), the choose button of a path (native dialog), "Copy token" (paste it elsewhere). Note which of
   `wl-copy` / `xclip` / `xsel` was present and what the UI showed without one.
7. Settings > Dongles > Firmware with a desktop that automounts the UF2BOOT drive: flash (needs a real dongle and a firmware release).
8. Unplug / replug the dongle 10 times. Expected: `link` leaves and returns to `connected`.
9. `--no-mcp`: the window still works. From another PC open `http://<host>:8780/` only if started with `--mcp-host 0.0.0.0`.

## 2. macOS (arm64)

1. Unpack `ble-sniffer-studio-app-osx-arm64.zip`, move the app to Applications, open it ([macos.md](macos.md): Gatekeeper). Note the exact steps that were needed.
2. Run `ble-sniffer-studio.app/Contents/MacOS/ble-sniffer-studio-app --simulate` in Terminal. Expected: window, Live frames, no login page; the Dock shows the app icon.
3. Plug the dongle, start without arguments. Expected: connected without configuration. Not found: attach the output of `ioreg -r -c IOUSBHostDevice -l -a` and `ls /dev/cu.*`.
4. "Show in Finder" selects the file; the choose button opens a native panel; copy token works; firmware flash with the Finder mounting `/Volumes/UF2BOOT`.
5. Intel Mac (`osx-x64`): does it start at all?

## 3. Raspberry Pi (headless, 64-bit OS)

1. Install as in [raspberry-pi.md](raspberry-pi.md), replug the dongle. Expected: `systemctl status ble-sniffer-studio` active; `ble-sniffer-studio --list-ports` shows `2FE3:0100`.
2. `curl http://127.0.0.1:8780/healthz` returns `{"ok":true}`; from another PC the web UI loads after logging in with the link from `journalctl`. Without the token the MCP endpoint answers 401.
3. `sudo reboot`: the service starts by itself and the dongle connects. Unplug / replug 10 times.
4. Compare CPU use with a capture running (`top`) and note the Pi model.
5. On a Pi with a desktop: the window app of `linux-arm64` (section 1).
