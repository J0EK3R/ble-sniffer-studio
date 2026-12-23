# In Home Assistant erscheint nichts

**Symptom:** Das Gerät "BLE Sniffer ..." fehlt in Home Assistant, oder seine Werte sind "nicht verfügbar".

## Schritte

1. **MQTT muss zuerst funktionieren.** Prüfe [MQTT nicht verbunden](../mqtt-not-connected/README.md): Die Statusleiste zeigt `mqtt: connected`.
2. **Ist es eingeschaltet?** Settings > MQTT > [Home Assistant](../../settings/home-assistant/README.md): **Show in Home Assistant** muss angehakt sein.
3. **Derselbe Broker?** Home Assistant (seine MQTT-Integration) und dieses Programm müssen denselben Broker benutzen.
4. **Discovery-Präfix:** Es muss zum Präfix der MQTT-Integration von Home Assistant passen (Standard `homeassistant`). Ändere es unter Advanced, falls deins abweicht.
5. **Broker-Regeln:** Der Broker-Benutzer dieses Programms muss unter `<discovery prefix>/` und unter seinen eigenen Topics veröffentlichen dürfen.
6. **Home-Assistant-Version:** 2024.11 oder neuer.
7. Sieh in Home Assistant unter Einstellungen, Geräte & Dienste, MQTT nach.

## MQTT läuft, aber die Erkennung scheitert

Verweigert der Broker das Schreiben unter dem Discovery-Präfix, trennt das Programm die MQTT-Verbindung nicht. Es schreibt eine Warnung ins Log (siehe Log auf der Seite [Status](../../pages/status/README.md)) und macht ohne die Entitäten weiter. Korrigiere die Broker-Regeln, oder nimm den Haken bei **Show in Home Assistant** weg, damit es nicht mehr versucht wird.

## Werte sind "nicht verfügbar"

Das Programm läuft nicht oder hat den Broker verloren. Sie kommen von selbst zurück, sobald es wieder verbunden ist.

## Schalter tun nichts

**Allow control from Home Assistant** muss an sein. Der Broker-Benutzer von Home Assistant muss auf `<prefix>/<topic id>/ha/...` veröffentlichen dürfen. Angenommen werden nur die Befehle `ON` und `OFF`.

## Siehe auch

- [MQTT](../../settings/mqtt/README.md)
