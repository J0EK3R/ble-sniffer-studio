# Fehlersuche

Suche das Symptom und folge den Schritten. Jedes Thema beginnt mit der schnellsten Prüfung.

## Dongle

- [Dongle nicht gefunden](../dongle-not-found/README.md): die Statusleiste zeigt `disconnected`, oder der letzte Fehler sagt, der Dongle wurde nicht gefunden
- [Dongle nach dem Umstecken nicht gefunden](../dongle-after-replug/README.md): es ging, dann hast du umgesteckt
- [Zwei Dongles sehen gleich aus / keine Seriennummer](../dongles-look-equal/README.md)
- [Doppelte Frames](../duplicate-frames/README.md)
- [Zeiten weichen zwischen Dongles ab](../times-differ/README.md)

## Verbindungen zu anderen Programmen

- [MCP nicht erreichbar](../mcp-not-reachable/README.md): Claude oder ein anderer PC kann sich nicht verbinden
- [MQTT nicht verbunden](../mqtt-not-connected/README.md)
- [In Home Assistant erscheint nichts](../home-assistant/README.md)

## Erste Prüfungen bei allem

- Sieh in die Statusleiste unten auf jeder Seite und auf die Seite [Status](../../pages/status/README.md): Dort steht der letzte Fehler.
- Stelle die Log-Stufe auf `DEBUG` ([Protokollierung](../../settings/logging/README.md)) und lies das Log auf der Seite Status.
- Kein Gerät zur Hand? Starte mit `--simulate`, um zu sehen, ob das Programm selbst funktioniert.

## Siehe auch

- [Hilfe: Start und Überblick](../../index/README.md)
