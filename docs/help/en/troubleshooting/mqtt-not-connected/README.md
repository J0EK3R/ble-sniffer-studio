# MQTT not connected

**Symptom:** the status bar shows `mqtt: disconnected` (red), or nothing arrives at your broker. (`mqtt: off` just means MQTT is not switched on.)

## Steps

1. Open Settings > MQTT > [Broker](../../settings/mqtt/README.md). Check that **Publish to MQTT** is ticked and the **Broker host** and **Broker port** are right. The port `0` means 1883, or 8883 with TLS.
2. Press **Test connection**. You get "Connected to ...", "No answer from ... within ... seconds" (wrong host or port, firewall, broker down) or "The connection failed:" with the reason (for example a refused login or a certificate problem).
3. **User and password:** the broker may need both. Type the password again and press **Save password**. A password in the environment variable `BLE_SNIFFER_MQTT_PASSWORD` wins over the stored one.
4. **TLS:** tick **Use TLS** only when the broker speaks TLS on that port. With a self-signed certificate set the CA certificate file under Advanced; "Skip the certificate name check" is the last resort.
5. **Access rules on the broker:** the user must be allowed to publish below `<prefix>/<topic id>/` (and for Home Assistant below the discovery prefix).
6. **Network:** can this PC reach the broker (firewall, VPN, same network)?

## Good to know

- A broker that is missing never slows the capture. Frames are dropped and counted: look at the MQTT block on the [Status](../../pages/status/README.md) page.
- MQTT settings apply at once after **Save**; no restart is needed.

## Related

- [Nothing appears in Home Assistant](../home-assistant/README.md)
- [Logging](../../settings/logging/README.md)
