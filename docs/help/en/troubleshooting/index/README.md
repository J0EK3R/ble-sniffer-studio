# Troubleshooting

Find the symptom, then follow the steps. Each topic starts with the quickest check.

## Dongle

- [Dongle not found](../dongle-not-found/README.md): the status bar says `disconnected`, or the last error says the dongle was not found
- [Dongle not found after replug](../dongle-after-replug/README.md): it worked, then you replugged
- [Two dongles look equal / no serial](../dongles-look-equal/README.md)
- [Duplicate frames](../duplicate-frames/README.md)
- [Times differ between dongles](../times-differ/README.md)

## Connections to other programs

- [MCP not reachable](../mcp-not-reachable/README.md): Claude or another PC cannot connect
- [MQTT not connected](../mqtt-not-connected/README.md)
- [Nothing appears in Home Assistant](../home-assistant/README.md)

## First checks for everything

- Look at the status bar at the bottom of every page and at the [Status](../../pages/status/README.md) page: the last error is shown there.
- Switch the log level to `DEBUG` ([Logging](../../settings/logging/README.md)) and read the Log on the Status page.
- No hardware at hand? Start with `--simulate` to see whether the program itself works.

## Related

- [Help: start and overview](../../index/README.md)
