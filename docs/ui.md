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
  For a BLE frame the detail pane shows the protocol summary, the bytes and the protocol tree. A click on a tree node
  highlights its bytes, a click on a byte selects the innermost node. Reassembled L2CAP messages have their own tab
  next to "Frame". The Info column shows the same one-line summary (for example `ATT Read By Type Response, 4 item(s)`).
  Nodes are marked (also with a text tag, not by colour alone) when they are malformed, truncated, inferred or encrypted.
  Below the filter bar a **display filter** (`att.opcode == 0x12 && att.handle in {0x0010..0x0014}`) narrows the table
  by decoded fields; errors name the position. "Export decoded" writes the packet list to the recordings folder.
- **Connections**: followed connections (state, interval, encryption, missed events, retransmissions) and the GATT
  attributes known for the selected device with their quality (discovered, cached, inferred).
- **Devices**: devices seen on the air with counters and RSSI, sort and kind filter, "Follow" for BLE devices.
- **Configure**: the settings of the selected mode, Apply / Apply and start, "Save as startup configuration" writes
  `[sniffer.initial]` into the config file (the old file is copied to `<file>.bak`, comments are not kept).
- **Recordings**: live recording, saving the buffer, list of files with download (in the desktop window: "Show in folder"
  opens Explorer; a recording that was ended by a write error is reported on the page and in the status bar).
- **Status**: endpoint, counters, MQTT state, recent MCP calls, log.

![Devices](images/devices-light.png)

![Protocol tree and bytes (simulated data)](images/live-dissection.png)

Vendor advertising decoded (display filter `mouldking || powerbox`, simulated data):

![Vendor advertising and display filter (simulated data)](images/vendor-dissection.png)

![Connections (simulated data)](images/connections.png)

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
  `get_frames` / recordings for older data. A refresh looks at the newest 20,000 buffer frames at most, so its cost
  does not depend on the buffer size (guarded by a test that counts the examined frames); a filter that matches
  only older frames shows nothing in Live (use `get_frames`).
- The web UI is served by the MCP listener: with `[mcp] enabled = false` there is no browser UI (the desktop window
  still works in-process).
- The desktop window needs the WebView2 runtime.
