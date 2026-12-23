# Times differ between dongles

**Symptom:** with several dongles the same event has slightly different times, or frames of two dongles are not in the exact order you expect.

## Why

Each dongle has its own clock. The program lines the clocks up, but only to a few milliseconds. The `time` column of the [Live](../../pages/live/README.md) page is that aligned time. The detail pane also shows the dongle's own time `d`.

## What to do

- Compare times of different dongles only to within a few milliseconds. To order events inside one connection, use frames of the dongle that follows it.
- When the clock of a dongle jumps by more than 2 seconds, the alignment starts again, so times around that moment can be off.
- Do not use the time difference between dongles as a measurement of distance or latency.

## Related

- [Duplicate frames](../duplicate-frames/README.md)
- [Dongles (several dongles)](../../pages/dongles/README.md)
