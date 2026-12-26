# MCP and access token

The access token protects the MCP endpoint and the web UI. Claude (or any MCP client) sends it with every call, and your browser trades it for a login session.

## What the page shows

Where the token comes from (stored, environment variable or token file), the full path, and the first characters (the rest is hidden). If authentication is off (`--no-auth`, only possible on this PC), the page says so.

## What you can do

- **Switch the login on** / **Switch the login off**: whether the web UI asks for the token (off by default). With the login off, anyone who can reach this port can use the web UI: settings, firmware flashing and copying the MCP token. MCP always needs the token. The login is waived only for this computer's name (with or without one of its own DNS suffixes, such as `claude-pi.fritz.box`), `localhost` and this computer's own IP addresses; a router alias or any other name gets the login page. Switching on keeps your browser logged in and shows a confirmation; other open pages go to the login. It applies at once and is saved in the config file.
- **Show** / **Hide** the full token, **Copy token**.
- **Copy claude command**: puts the complete `claude mcp add ...` line, with the token, on the clipboard. Run it on the machine that runs Claude. The address is a LAN address of this PC (as for the QR code); while Studio only listens on this PC the command keeps the loopback address, which only works on this PC.
- **Show QR code** / **Hide QR code**: shows the complete MCP access as a QR code (black on white, also in dark mode) with the MCP address below it. It contains the token: whoever scans it has full MCP access, so do not share a screenshot. The text is the `mcpServers` document as a `.mcp.json` file holds it (name `ble-sniffer`, type `http`, URL, `Authorization` header). Scan it with a phone, then save the text as `.mcp.json` in the project folder of Claude on that device. The address is a LAN address of this PC chosen by the program (not the one in your browser bar); other addresses are listed under the code. It needs a listener that is open to the network: while Studio only listens on this PC you get a hint instead (see [LAN access](../listener/README.md)). The code hides itself after 2 minutes, after Regenerate and when the token changes.
- **Login link for another browser** (only while the login is on): creates a link that logs in once and is valid for 10 minutes. Better than typing the token.
- **Regenerate token...** (only for the stored token): asks for confirmation, then **Replace the token**. Every MCP client and every browser needs the new token afterwards. The browser that regenerated stays logged in; other open tabs go back to the login.
- **Take over into the store** (token from the environment or a file): stores the same token, so the program no longer depends on the start environment. Remove the variable afterwards.

If a button cannot copy (some browsers refuse over plain HTTP), the text appears in a field: select it and press Ctrl+C.

## Good to know

- Keep the token private. Anyone with the token can control the dongle through MCP.
- The command line program also has `--show-token` and `--regenerate-token`.

## Related

- [MCP and web listener, LAN access](../listener/README.md)
- [MCP not reachable](../../troubleshooting/mcp-not-reachable/README.md)
