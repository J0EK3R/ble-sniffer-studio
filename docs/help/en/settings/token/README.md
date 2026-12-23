# MCP and access token

The access token protects the MCP endpoint and the web UI. Claude (or any MCP client) sends it with every call, and your browser trades it for a login session.

## What the page shows

Where the token comes from (stored, environment variable or token file), the full path, and the first characters (the rest is hidden). If authentication is off (`--no-auth`, only possible on this PC), the page says so.

## What you can do

- **Show** / **Hide** the full token, **Copy token**.
- **Copy claude command**: puts the complete `claude mcp add ...` line, with the token, on the clipboard. Run it on the machine that runs Claude. Open Settings at the address the other machine can reach, so the command has the right address.
- **Login link for another browser**: creates a link that logs in once and is valid for 10 minutes. Better than typing the token.
- **Regenerate token...** (only for the stored token): asks for confirmation, then **Replace the token**. Every MCP client and every browser needs the new token afterwards. The browser that regenerated stays logged in; other open tabs go back to the login.
- **Take over into the store** (token from the environment or a file): stores the same token, so the program no longer depends on the start environment. Remove the variable afterwards.

If a button cannot copy (some browsers refuse over plain HTTP), the text appears in a field: select it and press Ctrl+C.

## Good to know

- Keep the token private. Anyone with the token can control the dongle through MCP.
- The command line program also has `--show-token` and `--regenerate-token`.

## Related

- [MCP and web listener, LAN access](../listener/README.md)
- [MCP not reachable](../../troubleshooting/mcp-not-reachable/README.md)
