# Nothing appears in Home Assistant

**Symptom:** the device "BLE Sniffer ..." is missing in Home Assistant, or its values say "unavailable".

## Steps

1. **MQTT must work first.** Check [MQTT not connected](../mqtt-not-connected/README.md): the status bar shows `mqtt: connected`.
2. **Is it switched on?** Settings > MQTT > [Home Assistant](../../settings/home-assistant/README.md): **Show in Home Assistant** must be ticked.
3. **Same broker?** Home Assistant (its MQTT integration) and this program must use the same broker.
4. **Discovery prefix:** it must match the prefix of the Home Assistant MQTT integration (default `homeassistant`). Change it under Advanced if yours differs.
5. **Broker rules:** the broker user of this program must be allowed to publish below `<discovery prefix>/` and its own topics.
6. **Home Assistant version:** 2024.11 or newer.
7. In Home Assistant look under Settings, Devices and services, MQTT.

## MQTT works, but discovery fails

If the broker refuses writes to the discovery prefix, the program does not drop the MQTT connection. It logs a warning (see the Log on the [Status](../../pages/status/README.md) page) and carries on without the entities. Fix the broker rules, or untick **Show in Home Assistant** to stop it from trying.

## Values say "unavailable"

The program is not running, or it lost the broker. They come back by themselves when it is connected again.

## Switches do nothing

**Allow control from Home Assistant** must be on. The broker user of Home Assistant must be allowed to publish to `<prefix>/<topic id>/ha/...`. Only commands `ON` and `OFF` are accepted.

## Related

- [MQTT](../../settings/mqtt/README.md)
