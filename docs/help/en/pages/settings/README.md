# Settings (overview)

Settings has a tree of topics on the left and the settings of the selected topic on the right, like the options of Visual Studio. Everything you can write in the config file can also be set here.

## The tree

Click a topic to see its settings. A topic with sub topics shows all settings below it, grouped under the names of the sub topics. The five top topics:

- **General**: [Files and saving](../../settings/general/README.md), [Appearance (light / dark / system)](../../settings/appearance/README.md), [Logging](../../settings/logging/README.md)
- **Dongles**: [Connection and the list of dongles (several dongles)](../../settings/dongles/README.md), [Firmware (update the dongle)](../../settings/firmware/README.md)
- **Capture**: [Recording folder, buffer and duplicates](../../settings/capture/README.md), [Protocol dissection](../../settings/dissection/README.md)
- **Access**: [MCP server and web UI, LAN access](../../settings/listener/README.md), [Access token](../../settings/token/README.md)
- **MQTT**: [Broker and topics](../../settings/mqtt/README.md), [Home Assistant (discovery and control)](../../settings/home-assistant/README.md)

Every topic has its own address, for example `/settings/mqtt/broker`, so you can bookmark it. With the keyboard: Up and Down move through the tree, Right and Left open and close a topic, Home and End jump to the first and last topic, Enter selects. On a narrow window the tree is behind the button **Topics**.

## Search and filter

The search field above the tree filters while you type. It looks at the name, the explanation, the key from the config file (for example `mqtt.port`), the topic name and the current value, never at passwords or tokens. The tree then shows only topics with hits, the right side lists all matching settings of all topics, each topic under its own heading (rare settings under **Advanced** are found too), and the hits are highlighted. Click a topic in the tree to narrow the list to that topic; typing again shows all hits once more. A line tells how many settings were found. **Esc** or the clear button ends the search and brings back the topic you had open. **Only changed from default** shows only settings that differ from their default.

## Saving

- You can change settings in several topics. Nothing is written until you press **Save** in the bar at the bottom, which says for example "3 changes, restart needed". **Discard** drops all changes. A small number at a topic shows how many changes are in it.
- Each setting says when a change takes effect: settings that need a restart carry the mark **needs a restart**, all others apply at once.
- A value set by the command line or the environment is shown disabled, marked "set by command line or environment". Change it there, because saving the file could not change it.
- **Save** checks all values with the same rules as the program start, then updates the config file once. The old file is kept as `.bak`. If one value is wrong, nothing is written and you are taken to that setting; an active search is cleared first so the setting is visible.
- If you leave Settings with unsaved changes, you are asked whether to save, discard or stay.
- While a save runs the settings cannot be edited.
- Secrets (token, MQTT password) are never written to the config file.

## Status dots

Next to **Dongles** and **MQTT** (and their sub topics) a small mark shows the state: all dongles connected / MQTT connected, partly connected, or not connected. The state is also written as text for screen readers and shown as a tooltip.

## Paths

Every path has a button. In the Windows app a folder button opens the Windows Explorer there (a file is selected in its folder); editable paths also have **Choose...** with the Windows file or folder dialog. In the browser a copy button copies the path.

## Related

- [Help: start and overview](../../index/README.md)
