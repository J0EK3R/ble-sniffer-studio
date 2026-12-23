# Protocol dissection

Dissection turns captured bytes into named fields, like Wireshark: link layer, L2CAP, ATT / GATT and SMP, plus several remote control protocols.

## Settings

- **Protocol dissection**: on by default. It gives you the protocol tree, the Info column, the display filter, the [Connections](../../pages/connections/README.md) page and the dissection tools for Claude. Switched off, the program behaves like the plain sniffer with exactly the 16 original tools. Needs a restart.
- **Publish decoded summaries to MQTT**: also publish the decoded one-line summaries below `<base>/decoded/...`. Needs MQTT and dissection. Applies at once.

## Good to know

- With dissection off the Live page has no display filter and the Connections page stays empty.
- Encrypted connections stay encrypted: the program shows "Encrypted payload" and decrypts nothing.

## Related

- [Live](../../pages/live/README.md)
- [MQTT](../mqtt/README.md)
