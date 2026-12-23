# Einstellungen (Überblick)

Die Seite Settings hat eine Karte pro Thema. Alles, was du in die Konfigurationsdatei schreiben kannst, kannst du auch hier einstellen.

## Die Karten

- **Access token**: [MCP und Zugriffstoken](../../settings/token/README.md)
- **Appearance**: [Darstellung (hell / dunkel / System)](../../settings/appearance/README.md)
- **Files**: welche Konfigurationsdatei benutzt wird und warum, dazu Datenordner, Token-Datei und Aufnahmeordner mit vollen Pfaden
- **MCP and web listener**: [MCP- und Web-Listener, LAN-Zugriff](../../settings/listener/README.md)
- **Dongle and capture**: [Dongle und Aufnahme](../../settings/dongle/README.md)
- **Dongles**: [Karte Dongles (mehrere Dongles)](../../settings/dongles/README.md)
- **MQTT**: [MQTT](../../settings/mqtt/README.md)
- **Home Assistant**: [Home Assistant (Erkennung und Steuerung)](../../settings/home-assistant/README.md)
- **Protocol dissection**: [Protokoll-Dekodierung](../../settings/dissection/README.md)
- **Firmware**: [Firmware (Dongle aktualisieren)](../../settings/firmware/README.md)
- **Logging**: [Protokollierung](../../settings/logging/README.md)

## So arbeiten die Karten

- Häufige Einstellungen sind sichtbar, seltene stehen unter **Advanced**.
- Jede Einstellung sagt, wann eine Änderung wirkt: **applies at once** (sofort) oder **needs a restart** (Neustart nötig).
- Ein Wert, der per Kommandozeile oder Umgebungsvariable gesetzt ist, erscheint gesperrt mit dem Hinweis "set by command line or environment". Ändere ihn dort, denn Speichern in der Datei könnte ihn nicht ändern.
- **Save** prüft die Werte nach denselben Regeln wie der Programmstart und aktualisiert dann die Konfigurationsdatei. Die alte Datei bleibt als `.bak` erhalten. Lässt sich etwas nicht schreiben, bleibt die Datei unverändert und die Karte nennt den Grund.
- Geheimnisse (Token, MQTT-Passwort) werden nie in die Konfigurationsdatei geschrieben.

## Siehe auch

- [Hilfe: Start und Überblick](../../index/README.md)
