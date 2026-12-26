# MCP and web listener, LAN access

One listener serves MCP (`/mcp`), the web UI and a health check (`/healthz`). Settings > Access sets where it listens.

## Settings

- **MCP server**: serve MCP and the web UI. Without it there is no browser UI (the Windows window still works).
- **Bind address**: `127.0.0.1` = this PC only (the default), `0.0.0.0` = reachable from the LAN.
- **Port**: default 8780.
- **Web UI**: serve this web UI on the same port.
- **Block embedding in other sites**: off by default, so another page can show this web UI in an iframe. On sends `X-Frame-Options: SAMEORIGIN` and `Content-Security-Policy: frame-ancestors 'self'` with every answer. Applies at once, no restart.
- **Advanced**: token file, longest `wait_for`, largest tool answer.

All of these need a restart to take effect, except the embedding switch.

## Embedding the web UI in another page

With the embedding lock off, a page on another site can show this UI in an iframe, and a hostile page could use that for clickjacking (tricking you into clicking inside the hidden frame). Switch the lock on if you do not embed the UI. Limits when embedding: with the web login on, the session cookie is `SameSite=Strict` and is not sent inside a frame of another site, so the frame shows the login page; an HTTPS page cannot embed this plain HTTP UI (the browser blocks mixed content).

## Use it from another PC

1. Press **Allow other PCs (0.0.0.0)**.
2. Tick "I understand that other PCs connect over plain HTTP."
3. Windows blocks incoming connections by default. Run the shown firewall command once in an administrator PowerShell (**Copy command** copies it).
4. Press **Save** and restart the program.
5. On the other PC, open the address the command line program prints at start. With the login switched on it prints a login link per address instead, and the Windows app creates one in [Settings > Access > Token](../token/README.md) ("Login link for another browser").
6. For Claude on the other machine use **Copy claude command** in Settings > Access > Token, or **Show QR code** and scan it with a phone (the code contains the token).

**This PC only (127.0.0.1)** switches back.

## Good to know

- The connection is plain HTTP, without encryption. Use a trusted network, a VPN or a reverse proxy with TLS.
- A listener on `127.0.0.1` only answers requests addressed to `localhost`, `127.0.0.1` or `[::1]`.
- With the web login off, the UI opens without a login only for this PC's name (also with its own DNS suffix), `localhost` and its own IP addresses; any other name shows the login page.
- Do not run the command line program and the Windows app at the same time: they use the same port.

## Related

- [MCP not reachable](../../troubleshooting/mcp-not-reachable/README.md)
- [Status](../../pages/status/README.md)
