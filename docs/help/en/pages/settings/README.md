# Settings (overview of the cards)

The Settings page has one card per topic. Everything you can write in the config file can also be set here.

## The cards

- **Access token**: [MCP and access token](../../settings/token/README.md)
- **Appearance**: [Appearance (light / dark / system)](../../settings/appearance/README.md)
- **Files**: which config file is in use and why, the data directory, the token file and the recordings folder, with full paths
- **MCP and web listener**: [MCP and web listener, LAN access](../../settings/listener/README.md)
- **Dongle and capture**: [Dongle and capture](../../settings/dongle/README.md)
- **Dongles**: [Dongles card (several dongles)](../../settings/dongles/README.md)
- **MQTT**: [MQTT](../../settings/mqtt/README.md)
- **Home Assistant**: [Home Assistant (discovery and control)](../../settings/home-assistant/README.md)
- **Protocol dissection**: [Protocol dissection](../../settings/dissection/README.md)
- **Firmware**: [Firmware (update the dongle)](../../settings/firmware/README.md)
- **Logging**: [Logging](../../settings/logging/README.md)

## How the cards work

- Common settings are visible; rare ones are under **Advanced**.
- Each setting says when a change takes effect: **applies at once** or **needs a restart**.
- A value set by the command line or the environment is shown disabled, marked "set by command line or environment". Change it there, because saving the file could not change it.
- **Save** checks the values with the same rules as the program start, then updates the config file. The old file is kept as `.bak`. If something cannot be written, the file stays untouched and the card says why.
- Secrets (token, MQTT password) are never written to the config file.

## Related

- [Help: start and overview](../../index/README.md)
