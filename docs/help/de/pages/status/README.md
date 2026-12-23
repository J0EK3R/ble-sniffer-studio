# Status

Die Seite Status zeigt, wie es dem Programm geht. Sie aktualisiert sich jede Sekunde.

## Was du siehst

- **Endpoint**: die MCP-Adresse, der passende Befehl `claude mcp add` (mit `<token>` an der Stelle deines Tokens), ob ein Token nötig ist, und die benutzte Konfigurationsdatei.
- **Dongle**: Verbindungszustand, Port, Firmware, Modus, running, Laufzeit und letzter Fehler.
- **Counters**: Frames, CRC-Fehler, Frames pro Sekunde und mehr.
- **MQTT**: der aktuelle Zustand des Publishers, oder ein Hinweis, dass MQTT aus ist.
- **Recent MCP calls**: Zeit, Werkzeug, Dauer und Ergebnis der letzten Aufrufe von Claude oder anderen Clients.
- **Log**: die neuesten Protokollzeilen.

## Worauf du achten solltest

- `link: connected` und `running`: alles in Ordnung. `disconnected`: siehe [Dongle nicht gefunden](../../troubleshooting/dongle-not-found/README.md).
- `mqtt: disconnected`: siehe [MQTT nicht verbunden](../../troubleshooting/mqtt-not-connected/README.md).
- Ein Client bekommt keine Antwort und taucht bei den letzten Aufrufen nicht auf: siehe [MCP nicht erreichbar](../../troubleshooting/mcp-not-reachable/README.md).

## Siehe auch

- [MCP und Zugriffstoken](../../settings/token/README.md)
- [Protokollierung](../../settings/logging/README.md)
