# Home Assistant (discovery and control)

With Settings > MQTT > Home Assistant the sniffer shows up in Home Assistant by itself (MQTT discovery). You can also let Home Assistant start and stop the capture and the recording. It needs the MQTT set up and connected, one broker for both sides, and Home Assistant 2024.11 or newer.

## Set up

1. Set up [MQTT](../mqtt/README.md) first and check that it is connected.
2. Leave **Show in Home Assistant** ticked (it is by default) and press **Save**.
3. In Home Assistant open Settings, Devices and services. A device **BLE Sniffer `<topic id>`** appears.
4. If your Home Assistant uses another discovery prefix than `homeassistant`, set it under Advanced as **Discovery prefix**.

Changes apply at once.

## What appears

One device with a few slow values: dongle connected, mode, frames per second, CRC errors, followed device and the app version, plus "capturing" and "recording". Single frames never become entities. With several dongles each dongle gets its own set. The entities become "unavailable" when the program quits or loses the broker, and come back when it is back.

## Control

Tick **Allow control from Home Assistant** to get switches for **Capture** and **Recording** and a text for the **Recording name** (instead of read-only values). It is off by default.

**Warning: anybody who can write to the command topics of your broker can then start and stop the capture and create recording files on this PC.** Protect the broker with users and access rules. With control on but **Show in Home Assistant** off, the commands still work, but no entity and no state exist in Home Assistant; use that only if you create the MQTT entities yourself.

## Advanced

**State interval (s)** (5 to 3600, default 10): how often frames per second and CRC errors are sent. **Device name**: the name in Home Assistant (empty = `BLE Sniffer <topic id>`).

## Good to know

- The device is removed from Home Assistant when you switch **Show in Home Assistant** off or change the topic id, the prefix or the discovery prefix. Quitting the program removes nothing.
- If you move to another broker, delete the old device in Home Assistant by hand.
- Home Assistant documentation: [MQTT integration](https://www.home-assistant.io/integrations/mqtt/).

## Related

- [Nothing appears in Home Assistant](../../troubleshooting/home-assistant/README.md)
- [MQTT not connected](../../troubleshooting/mqtt-not-connected/README.md)
