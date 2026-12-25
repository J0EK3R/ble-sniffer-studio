# Erste Schritte

Der kürzeste Weg vom angesteckten Dongle zu den ersten aufgezeichneten Frames.

## Schritte

1. **Dongle anstecken.** Das Programm findet ihn selbst (USB-ID `2FE3:0100`, Produktname "XN297L Sniffer").
2. **Programm starten.** Die Windows-App öffnet ein eigenes Fenster. Das Kommandozeilenprogramm (`ble-sniffer-studio`) zeigt dieselben Seiten im Browser unter `http://127.0.0.1:8780/`.
3. **Web-Oberfläche öffnen (nur im Browser).** Standardmäßig gibt es keine Anmeldung: Öffne die Adresse, die das Kommandozeilenprogramm ausgibt. Hast du die Anmeldung eingeschaltet, gibt es stattdessen einen Login-Link aus: Öffne ihn und klicke auf "Log in" (gilt einmal, 60 Minuten). Die Windows-App braucht keine Anmeldung.
4. **Statusleiste ansehen** (ganz unten). `link: connected` und `running` bedeuten: Der Dongle nimmt auf. Die Aufnahme startet von selbst, außer du hast "Start capturing when connected" in [Settings > Capture > Buffer and duplicates](../settings/capture/README.md) ausgeschaltet. Dann klicke auf der Seite Live auf **Start**.
5. **Öffne [Live](../pages/live/README.md).** Wähle den Modus (BLE oder XN297L) und klicke auf eine Zeile, um Felder und Bytes zu sehen.
6. **Öffne [Geräte](../pages/devices/README.md)**, um zu sehen, welche Geräte in der Luft sind.

Kein Dongle zur Hand? Starte das Programm mit `--simulate`: Ein simulierter Dongle liefert künstlichen Datenverkehr, damit du jede Seite ausprobieren kannst.

## Wie geht es weiter

- Eine Bluetooth-Verbindung verfolgen: [Eine Verbindung verfolgen](../guides/follow-connection/README.md)
- Für Wireshark aufnehmen: [Aufnahmen und Wireshark](../guides/recordings-wireshark/README.md)
- Von Claude oder einem anderen PC aus nutzen: [MCP und Zugriffstoken](../settings/token/README.md), [MCP- und Web-Listener, LAN-Zugriff](../settings/listener/README.md)
- Etwas stimmt nicht: [Fehlersuche](../troubleshooting/index/README.md)

## Siehe auch

- [Hilfe: Start und Überblick](../index/README.md)
- [Status](../pages/status/README.md)
