# Windows checklist (real dongle)

Run this on the Windows PC with the nRF52840 dongle (firmware 2.1.0 or newer). Each step names the expected result;
note what differs.

## 1. Get the app

1. Open the latest `ci` run of the branch on GitHub, download the artifact `ble-sniffer-studio-app-win-x64` and
   unpack the ZIP to e.g. `C:\Tools\ble-sniffer-studio`.
   Expected: a folder with `ble-sniffer-studio-app.exe` and many DLLs.
2. WebView2: Windows 11 has it. On Windows 10 install the "Evergreen runtime" from Microsoft. Without it the app
   must show a message box naming the missing runtime and exit (also check: start with a broken config file, and with
   port 8780 taken: a message box each, no crash dialog). Expected: the app window shows the UI (left navigation,
   status bar).

## 2. Simulated start (no dongle)

1. In a terminal: `ble-sniffer-studio-app.exe --simulate`.
   Expected: window opens, Live shows frames from "Sim Beacon" and friends at about 30 per second, status bar
   `link: connected`, `port SIM0`.
2. Close the window. Expected: the process ends (check Task Manager); starting it again works (single instance:
   a second start while it runs shows "already running").

3. Expected: the app icon (blue tile, magnifier with a USB plug as handle) in the title bar, on the taskbar and on both `.exe` files in
   Explorer. An old icon in Explorer after an update is only its icon cache.

## 3. Real dongle: port detection

1. Plug in the dongle, start `ble-sniffer-studio-app.exe` without arguments.
   Expected: status bar `link: connected`, `port COMx`, `fw 2.1.0` within a few seconds, no configuration needed.
2. Status page, Dongle card: `fw_ok true`. Expected: no firmware warning on Configure.
3. If it does not connect: run `ble-sniffer-studio.exe --list-ports` (CLI ZIP). Expected: your dongle is listed with
   `2FE3:0100`. Send the output if not.
   Version 0.5.2 fixed a WMI error ("Operation is not valid due to the current state of the object.") that kept the link disconnected with port null;
   if it still occurs, set `port = "COMx"` under `[sniffer]`, which no longer needs the port listing.

## 4. Live capture

1. Live page, mode BLE, Start (autostart is on by default). Expected: advertising frames from nearby devices,
   Devices page fills with names and RSSI.
2. Press a button on a known device, filter by its MAC, click a row. Expected: decoded fields and hex dump.
3. Mode XN297L, Apply and start, press a remote. Expected: frames with `addr` and `payload`.

## 5. Unplug / replug

Repeat 20 times: unplug the dongle, wait 3 seconds, plug it in.
Expected: status bar `link` leaves `connected` on unplug (no freeze, no crash) and returns to `connected` within
about 10 seconds; the mode and running state are restored; Status page "reconnects" counts up.

## 6. MCP and Claude Code

1. Port: `netstat -ano | findstr 8780` shows the app listening on 127.0.0.1. If another program uses 8780 the app
   shows "cannot bind MCP port" and exits; start it with `--mcp-port` in the CLI or free the port.
2. Token: `type %APPDATA%\ble-sniffer-studio\mcp-token.txt`.
3. `curl http://127.0.0.1:8780/healthz` returns `{"ok":true}`.
4. Register in Claude Code:
   `claude mcp add --transport http ble-sniffer http://127.0.0.1:8780/mcp --header "Authorization: Bearer <token>"`
   Expected: `claude mcp list` shows it connected; asking Claude for `status` returns link `connected`.
5. Ask Claude to start capturing and to wait for a frame from a device you trigger. Expected: the Status page lists
   the calls under "Recent MCP calls".

## 7. Browser and LAN (optional)

1. Open `http://127.0.0.1:8780/` in a browser, log in with the token. Expected: same UI as in the window.
2. To reach it from another PC set `[mcp] host = "0.0.0.0"` in `%APPDATA%\ble-sniffer-studio\config.toml` (copy
   `config.example.toml`), allow the port in the Windows firewall and log in with the token from the other PC.

## 8. Recording and Wireshark

Recordings, record 10 s, stop, "Show in folder" (Explorer opens with the file selected; in a browser the button is
"Download"). Expected: the file opens in Wireshark with BLE frames and your marks as
packet comments.

## 8.1 Dissection with a real connection

1. Follow a device (Devices page, "Follow") and connect to it with a phone or another central.
2. Connections page: the connection appears with interval and hop; frames and attributes grow.
3. Live: the Info column names ATT requests and responses; click a response and check that the highlighted bytes
   match the tree. Reassembled messages show an extra tab.
4. Let the central discover the services: the Connections page lists the attributes as "discovered". Reconnect: they
   are "cached".
5. Pair (if the device supports it): from LL_START_ENC_REQ on, payloads show as "Encrypted payload"; that is expected.
6. Mark every anomaly: missing ATT answers (missed events), wrong names, tree errors.
7. MCP: `get_connections`, `get_gatt_map`, `dissect_frame` return the same facts.

## 9. MQTT (optional)

In the config file set `[mqtt] enabled = true`, `host = "<broker>"` (credentials only in the environment:
`BLE_SNIFFER_MQTT_USER` / `BLE_SNIFFER_MQTT_PASSWORD`). Expected: Status page MQTT card `connected`; topics
`ble-sniffer/<pc name>/...` on the broker, `availability` retained `online`, `offline` after closing the app.

## 10. Save startup configuration

Configure, change the dwell time, "Save as startup configuration". Expected: `%APPDATA%\...\config.toml` (or the
file in the working directory) contains `[sniffer.initial]`; an existing file is kept as `.bak`.
