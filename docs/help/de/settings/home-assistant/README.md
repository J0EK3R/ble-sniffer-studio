# Home Assistant (Erkennung und Steuerung)

Mit Settings > MQTT > Home Assistant erscheint der Sniffer von selbst in Home Assistant (MQTT-Discovery). Du kannst Home Assistant auch erlauben, die Aufnahme und die Aufzeichnung zu starten und zu stoppen. Voraussetzung: MQTT ist eingerichtet und verbunden, beide Seiten nutzen denselben Broker, und Home Assistant ist 2024.11 oder neuer.

## Einrichten

1. Richte zuerst [MQTT](../mqtt/README.md) ein und prüfe, dass es verbunden ist.
2. Lass **Show in Home Assistant** angehakt (ist standardmäßig so) und klicke **Save**.
3. Öffne in Home Assistant Einstellungen, Geräte & Dienste. Das Gerät **BLE Sniffer `<topic id>`** erscheint.
4. Nutzt dein Home Assistant ein anderes Discovery-Präfix als `homeassistant`, trage es unter Advanced als **Discovery prefix** ein.

Änderungen wirken sofort.

## Was erscheint

Ein Gerät mit ein paar langsamen Werten: Dongle verbunden, Modus, Frames pro Sekunde, CRC-Fehler, verfolgtes Gerät und die Programmversion, dazu "capturing" und "recording". Einzelne Frames werden nie zu Entitäten. Bei mehreren Dongles bekommt jeder Dongle einen eigenen Satz. Die Entitäten werden "nicht verfügbar", wenn das Programm endet oder den Broker verliert, und sind wieder da, sobald es wieder verbunden ist.

## Steuerung

Hake **Allow control from Home Assistant** an, dann gibt es Schalter für **Capture** und **Recording** und einen Text für den **Recording name** (statt reiner Anzeigewerte). Standardmäßig ist das aus.

**Warnung: Wer auf die Befehls-Topics deines Brokers schreiben kann, kann dann die Aufnahme starten und stoppen und Aufnahmedateien auf diesem PC anlegen.** Schütze den Broker mit Benutzern und Zugriffsregeln. Ist die Steuerung an, aber **Show in Home Assistant** aus, funktionieren die Befehle weiter, aber es gibt keine Entität und keinen Zustand in Home Assistant; nutze das nur, wenn du die MQTT-Entitäten selbst anlegst.

## Advanced

**State interval (s)** (5 bis 3600, Standard 10): wie oft Frames pro Sekunde und CRC-Fehler gesendet werden. **Device name**: der Name in Home Assistant (leer = `BLE Sniffer <topic id>`).

## Gut zu wissen

- Das Gerät wird aus Home Assistant entfernt, wenn du **Show in Home Assistant** ausschaltest oder die Topic id, das Präfix oder das Discovery-Präfix änderst. Das Beenden des Programms entfernt nichts.
- Wechselst du zu einem anderen Broker, lösche das alte Gerät in Home Assistant von Hand.
- Dokumentation von Home Assistant: [MQTT-Integration](https://www.home-assistant.io/integrations/mqtt/).

## Siehe auch

- [In Home Assistant erscheint nichts](../../troubleshooting/home-assistant/README.md)
- [MQTT nicht verbunden](../../troubleshooting/mqtt-not-connected/README.md)
