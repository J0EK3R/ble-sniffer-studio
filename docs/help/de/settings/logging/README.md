# Protokollierung

Settings > General > Logging legt fest, wie viel das Programm über sich selbst schreibt. Beide Einstellungen brauchen einen Neustart.

## Einstellungen

- **Log level**: `DEBUG`, `INFO`, `WARNING` oder `ERROR`. Die Stufe gilt für die Konsole, den Aktivitäts-Feed (das Log auf der Seite [Status](../../pages/status/README.md)) und die Datei.
- **Log file** (Advanced): Die Datei wird rotiert (5 Dateien zu je 1 MB). Leer heißt: keine Datei.

## Wann du es brauchst

Lass es normalerweise auf `INFO`. Wähle `DEBUG`, wenn du ein Problem suchst, zum Beispiel einen Dongle, der sich nicht verbindet, und sieh dir das Log auf der Seite Status oder in der Datei an. Stelle es danach zurück.

## Siehe auch

- [Status](../../pages/status/README.md)
- [Fehlersuche](../../troubleshooting/index/README.md)
