# Dongle not found after replug

**Symptom:** you unplugged a dongle and the dongle stays disconnected, or the wrong dongle answers to a name.

## Steps

1. **Wait a moment.** An entry stays when its dongle is gone and reconnects when the dongle is back.
2. **Look at the [Dongles](../../pages/dongles/README.md) page:** link state and last error of each dongle.
3. **Named by port?** A new port number does not match the entry any more. Open Settings > Dongles > [Dongle list](../../settings/dongles/README.md), **Detect dongles**, and correct the port. Better: name the dongle by its serial. Port, serial and label changes apply at once.
4. **Named by serial and still not found?** The error says "no dongle with serial ..." and lists the ports found. Compare the serial with the one in the list.
5. **"already used by dongle ..."** means two entries point to the same port. Fix the entries.
6. **Released?** A released dongle stays away until you press **Connect**.

## Related

- [Two dongles look equal / no serial](../dongles-look-equal/README.md)
- [Dongle not found](../dongle-not-found/README.md)
