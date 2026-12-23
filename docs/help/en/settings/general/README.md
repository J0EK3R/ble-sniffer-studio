# General: files and saving

Under **General** you find the colour scheme, the files the application uses, and logging.

## Files

The **Files** page shows which config file is in use and why, the data directory (token, keys, secrets), the token file and the recordings folder, each with its full path. In the Windows app a folder button next to a path opens the Windows Explorer there (a file is selected in its folder); in the browser a copy button copies the path instead.

## How saving works

- Changes are collected in a draft. Nothing is written until you press **Save** in the bar at the bottom; **Discard** drops all changes.
- Save checks all values with the same rules as the program start. If one is wrong, nothing is written and you are taken to that setting.
- The old config file is kept as `.bak`. Comments in a hand-written file are not kept; the original is copied once to `.orig`.
- Secrets (token, MQTT password) are never written to the config file.

## Related

- [Settings: overview](../../pages/settings/README.md)
- [Appearance](../appearance/README.md)
- [Logging](../logging/README.md)
