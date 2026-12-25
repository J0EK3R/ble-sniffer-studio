# MCP not reachable

**Symptom:** Claude (or another client) cannot connect, or gets an error such as 401.

## Steps

1. **Is the program running, and is MCP on?** The [Status](../../pages/status/README.md) page shows the MCP address in the Endpoint block, or "MCP is off". Switch **MCP server** on in [Settings > Access > MCP server](../../settings/listener/README.md) and restart.
2. **Try the health check** in a browser on the same PC: `http://127.0.0.1:8780/healthz` (your port may differ). If it does not answer, the program is not listening there.
3. **Port in use?** If the command line program stops at start with exit code 3, another program (maybe a second copy of this one) uses the port. Close it or choose another **Port** in Settings > Access > MCP server.
4. **401 or "unauthorized"**: the token is wrong or was regenerated. Press **Copy claude command** in [Settings > Access > Token](../../settings/token/README.md) and run the new command.
5. **From another PC:** the bind address must be `0.0.0.0`, the Windows firewall must allow the port, and the address in the command must be one the other PC can reach (do not use `127.0.0.1` there). See [MCP and web listener, LAN access](../../settings/listener/README.md).
6. **Browser asks for a login:** the login is switched on (or you used a name other than the IP address or the computer name): open the login link of the command line program, or make a new one in Settings > Access > Token.

## Good to know

- Recent calls appear on the Status page. If a client's calls show up there with "error", the connection works and the call itself failed.

## Related

- [MCP and access token](../../settings/token/README.md)
- [MQTT not connected](../mqtt-not-connected/README.md)
