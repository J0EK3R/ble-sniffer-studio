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
  `[sniffer.initial]` into the config file (the old file is copied to `<file>.bak`; a hand-written file is also kept once as `<file>.orig`; comments are not kept).
- **Recordings**: live recording, saving the buffer, list of files with download (in the desktop window: "Show in folder"
  opens Explorer; a recording that was ended by a write error is reported on the page and in the status bar).
- **Dongles** (only with several dongles, see [multi-dongle.md](multi-dongle.md)): table of the dongles with link, mode, rates, errors and follow
  state; Start, Stop, Release, Connect per dongle; the preset "Split advertising channels". The status bar then shows one chip per dongle, the
  Live table a `dongle` column and filter; Configure and Recordings have a dongle select. The Settings page has the topic **Dongles > Dongle list** for the entries.
- **Status**: endpoint, counters, MQTT state, recent MCP calls, log.

![Devices](images/devices-light.png)

![Protocol tree and bytes (simulated data)](images/live-dissection.png)

Vendor advertising decoded (display filter `mouldking || powerbox`, simulated data):

![Vendor advertising and display filter (simulated data)](images/vendor-dissection.png)

![Connections (simulated data)](images/connections.png)

## Settings page

**Access token.** Starts with the **web login** switch ("Switch the login on" / "Switch the login off"): off by default, saved to `[web] require_login`
and effective at once. Switching on keeps the browser you clicked in logged in and sends other open pages to the login; while on, only a logged-in session can switch it off. Then it shows where the token comes from (stored, environment, token file) with its full path, the first
characters masked, and buttons Show, Copy token, Copy claude command (the `claude mcp add` line for a LAN address of this PC chosen by the host), Show QR code (the whole
`mcpServers` JSON with the token as an inline SVG, black on white; a hint instead while the listener is loopback-only, hidden after 2 minutes, Regenerate or a token change), Login link for another browser (only while the login is on), Regenerate (stored token only, with confirmation) and, for a token from
the environment or a file, Take over into the store. Regenerating invalidates the old token for MCP and every
browser session at once; the browser that regenerated stays logged in, other open tabs return to the login. The
desktop window uses the Windows clipboard directly.

**Copying over plain HTTP.** Browsers only offer the clipboard API on `localhost` and HTTPS. On a LAN address the page uses
the browser's copy command instead (a selected hidden text field); if even that is refused the text is shown in a
field for Ctrl+C.

**Firmware** (Settings > Dongles > Firmware): installed firmware per dongle, check for newer releases of the dongle firmware, download, a local
`.uf2` file, and "Flash..." with a confirmation. The network is used only by the buttons. See [firmware-update.md](firmware-update.md).

**Settings.** The page is built like the options of Visual Studio: a tree of topics on the left (General, Dongles, Capture, Access, MQTT) and, on the right, all settings of the selected topic and of the topics below it, under sub headings. A search field with a filter above the tree finds settings by name, key or help text (the tree shows the hits with counts and the right side lists all of them, grouped by topic; clicking a topic narrows the list to it; "Only changed" lists what you have edited), coloured dots at the nodes show problems, and ONE save bar at the bottom saves the changes of all topics together. Every topic has its own address (`/settings/<topic>`, for example `/settings/mqtt/broker`); `/settings` opens the first one. Every key of the config file is on the page (the file stays an equal alternative): listener
(MCP, web UI, bind address, port), dongle and capture, MQTT, protocol dissection, logging. Common settings are visible, rare ones are
under "Advanced". Each setting says whether a change **applies at once** (serial port, MQTT) or **needs a restart**;
a value set by the command line or the environment is shown disabled with that note, because saving the file could not
change it. Save validates with the same rules as the loader, merges the changed keys into the config file, keeps the previous
file as `.bak` and never writes a secret. A file the application did not write is also copied once to `config.toml.orig` (never overwritten, so its comments survive there); the page says so before the first save. The new text is parsed again and compared with the intended settings before the file is replaced: if a value cannot be written, the file stays untouched and the page says why. A change that is saved but cannot be applied at once (for example the secret store is unreadable) is reported as "saved, but not applied". If no config file exists yet, it is created in the data directory
(`%APPDATA%\ble-sniffer-studio\config.toml`) including the folder. Settings > General > Files always shows which file is in use
and why (for example a `ble-sniffer-studio.toml` in the working directory takes precedence), the data directory, the token
file and the recording directory with full paths. The startup configuration of the dongle (`[sniffer.initial]`) is saved
on the Configure page. LAN access is one button in Settings > Access > Web UI and LAN (it asks for the plain-HTTP confirmation and shows the Windows firewall command to copy).

**Appearance.** Like the system (default), Light or Dark. It applies at once and is remembered per browser (and by the
desktop window). A small script in the head of every page applies the choice before the first paint, so a dark choice
never flashes white while the page loads.

Known limit: the leave guard of the Settings page covers navigation inside the UI, a reload and closing the browser tab. Closing the window of the Windows app is not guarded, unsaved changes are lost.

### MQTT

Settings > MQTT applies at once: saving connects, reconnects or stops the publisher without a restart. The password is
write-only (a damaged or foreign-user secret store never stops the application: the page asks for the password again): it is stored in the secret store (see [config.md](config.md)), never sent back to the browser and never written
to the config file, the logs or any MCP answer. **Test connection** connects with the values in the fields (also unsaved ones)
and the typed password (the stored one only while host, port, TLS and user are the saved ones), reports the result and publishes nothing. Tests are limited to one per two seconds.

![Settings page, light](images/settings-light.png)
![Settings page, dark](images/settings-dark.png)
![Settings > MQTT](images/settings-mqtt.png)

## Language

The UI exists in English and German (resources `Strings.resx` and `Strings.de.resx` of `BleSnifferStudio.UI`; the key is the English text,
a missing German entry falls back to English). The language is chosen in Settings > General > Appearance (`[ui] language`): System follows
the browser or the operating system, English, or Deutsch. Saving a changed language reloads the page, no restart is needed. The browser UI
sets the culture of every request (and so of its circuit) from the setting; the desktop windows set it for the process. Machine interfaces
(log, MCP, MQTT, dissector field names, service messages such as the firmware result lines) are not translated. A new text in a page needs an
entry in both resource files; `StringsResourceTests` fails otherwise.

## Help

Every page has a **? Help** link in the navigation that opens the help topic of that page; on the Settings page each topic has a small
**?** next to its title for the help of that topic. The help is a normal page of the UI (`/help`, `/help/<topic>`), so it follows the
light / dark / system choice and works offline: the texts are Markdown files (`docs/help/<language>/<topic>/README.md`, readable on
GitHub) embedded in `BleSnifferStudio.UI.dll`. **Back** and **Forward** use the history of the browser or the window; links between
topics open inside the help, `http` / `https` links open in a new tab. The language is Automatic (it follows the language of the UI), Deutsch or English; the choice is remembered per browser. A topic missing in German is shown in English.

Safety: raw HTML in a topic is shown as text, links keep their target only when they are a relative link to an existing topic or an
`http(s)` address, images are replaced by their text, and the topic of an address is only a key into the embedded set (no file access).
Rules for authors and the list of tests: [help/README.md](help/README.md).

![Help topic of the Live page, dark](images/help-dark.png)

## Web access and login

Without a token the web UI is only offered on loopback (`--no-auth`). **By default the web UI is open: no login, also on a LAN
listener** (anyone who can reach the port can use it, including settings, firmware flashing and the token card; `/mcp` still
needs the bearer token). The login is switched on in the token card or with `[web] require_login = true` / `--require-login`.
The UI can be embedded in an iframe of another site unless `[web] block_embedding` is on (see [config.md](config.md) for the clickjacking risk and limits).
While it is off, the web UI is served without cookie only for requests whose Host is an IP address, `localhost` or starts with the computer name; any other name gets the login page (DNS rebinding protection). The CLI prints the plain addresses then, not login links.
With the login on, the browser first shows a login
page; the token is exchanged for a signed session cookie (HttpOnly, SameSite strict, 7 days). The CLI prints a
**login link** at startup (`http://<host>:<port>/login?code=...`) directly to the error stream, never to a log file: the
code is valid 60 minutes and works once. Opening the link only shows a "Log in" button (so link previews cannot use
it up); the Settings page creates further links (10 minutes). Failed logins and wrong codes are limited to 5 per minute
and client. Pages, the `/_blazor` connection, framework files and downloads need the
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
