# MQTT nicht verbunden

**Symptom:** Die Statusleiste zeigt `mqtt: disconnected` (rot), oder bei deinem Broker kommt nichts an. (`mqtt: off` heißt nur, dass MQTT nicht eingeschaltet ist.)

## Schritte

1. Öffne Settings, Karte [MQTT](../../settings/mqtt/README.md). Prüfe, ob **Publish to MQTT** angehakt ist und **Broker host** und **Broker port** stimmen. Der Port `0` bedeutet 1883, mit TLS 8883.
2. Klicke **Test connection**. Du bekommst "Connected to ...", "No answer from ... within ... seconds" (falscher Host oder Port, Firewall, Broker aus) oder "The connection failed:" mit dem Grund (zum Beispiel abgelehnte Anmeldung oder ein Zertifikatsproblem).
3. **Benutzer und Passwort:** Der Broker verlangt vielleicht beides. Tippe das Passwort neu ein und klicke **Save password**. Ein Passwort in der Umgebungsvariable `BLE_SNIFFER_MQTT_PASSWORD` hat Vorrang vor dem gespeicherten.
4. **TLS:** Hake **Use TLS** nur an, wenn der Broker an diesem Port TLS spricht. Bei einem selbst signierten Zertifikat trage unter Advanced die CA-Zertifikatsdatei ein; "Skip the certificate name check" ist der letzte Ausweg.
5. **Zugriffsregeln am Broker:** Der Benutzer muss unter `<prefix>/<topic id>/` veröffentlichen dürfen (und für Home Assistant unter dem Discovery-Präfix).
6. **Netzwerk:** Erreicht dieser PC den Broker (Firewall, VPN, gleiches Netz)?

## Gut zu wissen

- Ein fehlender Broker bremst die Aufnahme nie. Frames werden verworfen und gezählt: Sieh in die Karte MQTT auf der Seite [Status](../../pages/status/README.md).
- MQTT-Einstellungen wirken nach **Save** sofort; ein Neustart ist nicht nötig.

## Siehe auch

- [In Home Assistant erscheint nichts](../home-assistant/README.md)
- [Protokollierung](../../settings/logging/README.md)
