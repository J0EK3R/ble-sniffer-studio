# MQTT

Die Karte MQTT veröffentlicht Frames und den Status an einen MQTT-Broker, zum Beispiel für Home Assistant oder eigene Skripte. Änderungen wirken sofort: Speichern verbindet, verbindet neu oder stoppt den Publisher.

## Einrichten

1. Setze den Haken bei **Publish to MQTT**.
2. Trage **Broker host** und **Broker port** ein (`0` = 1883, mit TLS 8883). Setze **Use TLS**, wenn der Broker es braucht.
3. Trage **User name** ein, falls der Broker einen verlangt. Das **Passwort** hat ein eigenes Feld: eintippen und in der Speicherleiste **Save** klicken (zusammen mit den anderen Änderungen). Wird das Speichern wegen eines anderen Werts abgelehnt, bleibt das eingetippte Passwort stehen und wird beim nächsten erfolgreichen Speichern gespeichert. Es wird geschützt auf diesem PC gespeichert, nie wieder angezeigt und nie in die Konfigurationsdatei geschrieben. **Remove password** löscht es. Ein Passwort in der Umgebungsvariable `BLE_SNIFFER_MQTT_PASSWORD` hat Vorrang, das Feld ist dann ausgeblendet.
4. **Topic id** benennt diesen PC in den Topics (leer = Computername), **Topic prefix** ist der erste Teil jedes Topics (Standard `ble-sniffer`).
5. Klicke **Save**, dann **Test connection**. Der Test benutzt die Werte der Felder (auch ungespeicherte) und veröffentlicht nichts. Er ist auf einen pro zwei Sekunden begrenzt.

Die Zeile unter Connection zeigt den aktuellen Zustand des Publishers.

## Advanced

Zertifikatsnamen nicht prüfen (schwächt TLS, nur für einen Broker mit selbst signiertem Zertifikat), CA-Zertifikatsdatei, Client-ID, Keep-alive, Status-Intervall, ein Frame-Filter, Ratenbegrenzungen und die Warteschlangengröße.

## Gut zu wissen

- Die Topics liegen unter `<prefix>/<topic id>`: `availability` (online / offline), `status` und die Frames.
- Ein fehlender oder langsamer Broker bremst die Aufnahme nie: Frames werden verworfen und im Block MQTT auf der Seite [Status](../../pages/status/README.md) gezählt.
- Die Schalter für Home Assistant haben eine eigene Seite: [Home Assistant (Erkennung und Steuerung)](../home-assistant/README.md).

## Siehe auch

- [MQTT nicht verbunden](../../troubleshooting/mqtt-not-connected/README.md)
- [Protokoll-Dekodierung](../dissection/README.md) (dekodierte Zusammenfassungen an MQTT)
