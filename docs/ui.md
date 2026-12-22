# User interface

The UI is a Blazor component library (`BleSnifferStudio.UI`) shown in two places: in the Windows app inside a
WebView2 window, and in any browser through the listener of the running program (`http://127.0.0.1:8780/` by
default, `--no-web` switches it off). Both are clients of the same in-process engine, exactly like the MCP tools, so
what you see is what Claude sees.

![Live, dark](images/live-dark.png)

## Pages

- **Live**: mode (BLE / XN297L), Start, Stop, pause the view, clear the buffer, marker box (Enter sends). The filter
  bar has a field for every filter key; the JSON switch accepts the same filter object as the MCP tools and reports
  errors with the same texts. The table shows the newest 100 to 500 matching frames (newest first, a refresh at most
  4 times per second); a click opens the decoded fields and a hex dump. Marks and connection events are highlighted.
- **Devices**: devices seen on the air with counters and RSSI, sort and kind filter, "Follow" for BLE devices.
- **Configure**: the settings of the selected mode, Apply / Apply and start, "Save as startup configuration" writes
  `[sniffer.initial]` into the config file (the old file is copied to `<file>.bak`, comments are not kept).
- **Recordings**: live recording, saving the buffer, list of files with download.
- **Status**: endpoint, counters, MQTT state, recent MCP calls, log.

![Devices](images/devices-light.png)

## Web access and login

Without a token the web UI is only offered on loopback (`--no-auth`). With a token the browser first shows a login
page; the token is exchanged for a signed session cookie (HttpOnly, SameSite strict, 7 days). Failed logins are
limited to 5 per minute and client. Pages, the `/_blazor` connection, framework files and downloads need the
cookie; `/mcp` keeps the bearer token and `/healthz` stays open. A browser supplied `Origin` must match the `Host`.
There is no TLS: use loopback, a trusted LAN or a reverse proxy.

![Recordings](images/recordings-light.png)

Downloads accept recording file names only (`.pcap` / `.pcapng`, no path separators); everything else is a 404.

## Limits

- The Live table is a window onto the newest rows, not a scrolling view of the whole buffer; use filters or
  `get_frames` / recordings for older data. Reading 200 rows out of a 150,000 frame buffer takes a few milliseconds
  (guarded by a test).
- The desktop window needs the WebView2 runtime.
