# Duplicate frames

**Symptom:** with several dongles the same advertisement appears twice, or the number of duplicates on the [Dongles](../../pages/dongles/README.md) page is high, or frames you expected are missing.

## How it works

When two dongles hear the same advertisement (same channel and bytes, good CRC) within a short time, only the first is stored. The other is counted as a duplicate. The window is **Duplicate window (ms)** in [Settings > Capture > Buffer and duplicates](../../settings/capture/README.md) (Advanced). Default 5 ms, `0` switches it off, the largest value is 50. It needs a restart.

## Steps

- **Duplicates still show up:** raise the window a little (for example to 10 ms). The times of the two copies differ by USB delay.
- **A real repetition is missing:** on a very busy channel a window that is too large can swallow a genuine repeat. Lower it.
- **Same connection followed by two dongles:** the frames are stored once, but the connection can appear twice on the [Connections](../../pages/connections/README.md) page, once per dongle.

## Related

- [Times differ between dongles](../times-differ/README.md)
- [Several dongles (recipes)](../../guides/several-dongles/README.md)
