# Logging

Settings > General > Logging sets how much the program writes about itself. Both settings need a restart.

## Settings

- **Log level**: `DEBUG`, `INFO`, `WARNING` or `ERROR`. The level applies to the console, the activity feed (the Log on the [Status](../../pages/status/README.md) page) and the file.
- **Log file** (Advanced): the file is rotated (5 files of 1 MB). Empty means no file.

## When to use it

Leave it at `INFO` normally. Choose `DEBUG` when you look for a problem, for example a dongle that does not connect, and look at the Log on the Status page or in the file. Switch back afterwards.

## Related

- [Status](../../pages/status/README.md)
- [Troubleshooting](../../troubleshooting/index/README.md)
