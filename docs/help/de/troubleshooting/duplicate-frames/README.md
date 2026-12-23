# Doppelte Frames

**Symptom:** Bei mehreren Dongles erscheint dasselbe Advertisement doppelt, die Zahl der Duplikate auf der Seite [Dongles](../../pages/dongles/README.md) ist hoch, oder erwartete Frames fehlen.

## So funktioniert es

Hören zwei Dongles dasselbe Advertisement (gleicher Kanal und gleiche Bytes, gute CRC) kurz nacheinander, wird nur das erste gespeichert. Das andere wird als Duplikat gezählt. Das Zeitfenster ist **Duplicate window (ms)** in [Settings > Capture > Buffer and duplicates](../../settings/capture/README.md) (Advanced). Standard 5 ms, `0` schaltet es aus, der größte Wert ist 50. Es braucht einen Neustart.

## Schritte

- **Duplikate erscheinen trotzdem:** Erhöhe das Fenster etwas (zum Beispiel auf 10 ms). Die Zeiten der beiden Kopien unterscheiden sich durch die USB-Verzögerung.
- **Eine echte Wiederholung fehlt:** Auf einem sehr vollen Kanal kann ein zu großes Fenster eine echte Wiederholung verschlucken. Verkleinere es.
- **Dieselbe Verbindung von zwei Dongles verfolgt:** Die Frames werden einmal gespeichert, aber die Verbindung kann auf der Seite [Verbindungen](../../pages/connections/README.md) zweimal erscheinen, einmal pro Dongle.

## Siehe auch

- [Zeiten weichen zwischen Dongles ab](../times-differ/README.md)
- [Mehrere Dongles (Rezepte)](../../guides/several-dongles/README.md)
