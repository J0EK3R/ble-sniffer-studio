# Using ble-sniffer-studio from another PC

The default listener only answers on this PC (`127.0.0.1:8780`). To use MCP (for example from Claude on another
machine) or the web UI over the LAN:

1. **Let it listen on the LAN.** Start with `--mcp-host 0.0.0.0` (or set `[mcp] host = "0.0.0.0"`, or use Settings,
   which writes the file; the listener settings need a restart). Allow the port in the Windows firewall, in an
   administrator PowerShell:

   ```powershell
   New-NetFirewallRule -DisplayName ble-sniffer-studio -Direction Inbound -Protocol TCP -LocalPort 8780 -Action Allow -Profile Private
   ```

2. **Open the web UI on the other PC.** By default the web UI has **no login**: the CLI prints the plain addresses
   (computer name and IPv4 addresses), open one in the browser. If you switched the login on (Settings, "Switch the login on",
   or `[web] require_login = true`), the CLI prints one login link per address instead: open it once in the browser and press "Log in". The Windows app has no console: open Settings, "Login link for
   another browser" and paste the link into the other browser (valid 10 minutes, works once). The link cannot be used a second time.

3. **Register MCP in Claude.** Settings, "Copy claude command" puts the complete `claude mcp add ...` line (with the
   token) on the clipboard; run it on the machine that runs Claude. The command contains a LAN address of this PC chosen
   by the program (docker / virtual adapters and link-local addresses are skipped), whatever address your browser used.
   While the listener only serves this PC (step 1 not done) the command keeps the loopback address, which works on this PC only.
   "Show QR code" shows the same access as a QR code for a phone: the text is the `mcpServers` JSON of a `.mcp.json`
   file (not an argument of `claude mcp add`), so save the scanned text as `.mcp.json` on the device that runs Claude.
   The code contains the token (anyone who scans it has full MCP access; plain HTTP, see below); it hides after 2 minutes.

## Things to know

- **Security: with the login off (the default) anyone on the LAN can use the web UI**, including Settings, firmware flashing and
  "Copy token" (which reveals the MCP token). Only `/mcp` keeps requiring the token. Switch the login on in Settings > Access > Token
  (or set `[web] require_login = true`) on a network you do not fully trust. The login is only waived for requests whose Host is this computer's name (`claude-pi`), the name plus one of its own DNS
  suffixes (`claude-pi.fritz.box`, `claude-pi.local`), `localhost`/loopback or one of this computer's own IP addresses. Any other name
  (a router alias, a CNAME, a reverse proxy name) or a foreign IP address gets the login page (DNS rebinding protection): log in once with
  the login link or the token, or open the UI by IP address or computer name.

- The connection is plain HTTP. Anyone who can read your network traffic can see the login link, the token or the session
  cookie. A login link is better than typing the token because it is useless after its first use. Use a trusted LAN,
  a VPN or a reverse proxy with TLS.
- Regenerate the token in Settings if it may have leaked. Every MCP client then gets 401 until it uses the new
  token (copy the new command), and all browsers must log in again.
- The token is stored in `mcp-token.txt` in the data directory (see [config.md](config.md)); `ble-sniffer-studio --show-token`
  prints it for scripts. A token from `BLE_SNIFFER_MCP_TOKEN` or `[mcp] token_file` keeps working and wins; Settings can take it over
  into the store.
- While the listener is bound to the loopback address it only answers requests whose Host is `localhost`, `127.0.0.1` or `[::1]`
  (against DNS rebinding); responses carry `Referrer-Policy: same-origin` and `X-Frame-Options: DENY`.
- Known limits: the session cookie has no `Secure` flag (plain HTTP by design), a weak token from the environment can be guessed offline from a captured cookie, and wrong bearer tokens on `/mcp` are not rate limited. Use the stored 256-bit token.
- CLI and Windows app share the data directory, so both use the same token and settings when run alternately. Do not run both at the same time
  (they use the same port).
