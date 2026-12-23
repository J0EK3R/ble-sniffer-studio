# MQTT

Settings > MQTT > Broker publishes frames and the status to an MQTT broker, for example for Home Assistant or your own scripts. Changes apply at once: saving connects, reconnects or stops the publisher.

## Set up

1. Tick **Publish to MQTT**.
2. Fill in **Broker host** and **Broker port** (`0` = 1883, or 8883 with TLS). Tick **Use TLS** if the broker needs it.
3. Fill in **User name** if the broker needs one. The **password** has its own field: type it and press **Save** in the save bar (together with the other changes). If the save is refused because of another value, the typed password stays and is stored by the next successful save. It is stored protected on this PC, never shown again, and never written to the config file. **Remove password** deletes it. A password in the environment variable `BLE_SNIFFER_MQTT_PASSWORD` wins and the field is then hidden.
4. **Topic id** names this PC in the topics (empty = the computer name), **Topic prefix** is the first part of every topic (default `ble-sniffer`).
5. Press **Save**, then **Test connection**. The test uses the values in the fields (also unsaved ones) and publishes nothing. It is limited to one per two seconds.

The line under Connection shows the live state of the publisher.

## Advanced

Skip the certificate name check (weakens TLS; only for a self-signed broker), CA certificate file, client id, keep-alive, status interval, a frame filter, rate limits and the queue size.

## Good to know

- Topics are below `<prefix>/<topic id>`: `availability` (online / offline), `status` and the frames.
- A broker that is missing or slow never slows the capture: frames are dropped and counted in the MQTT card of the [Status](../../pages/status/README.md) page.
- The Home Assistant switches have their own page: [Home Assistant (discovery and control)](../home-assistant/README.md).

## Related

- [MQTT not connected](../../troubleshooting/mqtt-not-connected/README.md)
- [Protocol dissection](../dissection/README.md) (decoded summaries to MQTT)
