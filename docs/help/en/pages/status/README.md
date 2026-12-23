# Status

The Status page shows how the program is doing. It updates every second.

## What you see

- **Endpoint**: the MCP address, the `claude mcp add` command for it (with `<token>` where your token belongs), whether a token is required, and the config file in use.
- **Dongle**: link state, port, firmware, mode, running, uptime and the last error.
- **Counters**: frames, CRC errors, frames per second and more.
- **MQTT**: the live state of the publisher, or a note that MQTT is off.
- **Recent MCP calls**: time, tool, duration and result of the latest calls from Claude or other clients.
- **Log**: the newest log lines.

## What to look for

- `link: connected` and `running`: all is well. `disconnected`: see [Dongle not found](../../troubleshooting/dongle-not-found/README.md).
- `mqtt: disconnected`: see [MQTT not connected](../../troubleshooting/mqtt-not-connected/README.md).
- A client that gets no answer and does not appear in the recent calls: see [MCP not reachable](../../troubleshooting/mcp-not-reachable/README.md).

## Related

- [MCP and access token](../../settings/token/README.md)
- [Logging](../../settings/logging/README.md)
