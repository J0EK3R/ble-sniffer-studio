# Live

Live ist die Hauptseite. Sie zeigt die neuesten Frames, die der Dongle gehört hat, den neuesten zuerst, und aktualisiert sich ein paar Mal pro Sekunde.

## Was du tun kannst

- **Start / Stop** startet und stoppt die Aufnahme. **Pause view** friert die Tabelle ein, damit du in Ruhe lesen kannst (die Aufnahme läuft weiter); **Resume view** geht weiter. **Clear buffer** leert den Frame-Puffer.
- **mode**: BLE oder XN297L (bei mehreren Dongles stellst du den Modus pro Dongle auf der Seite [Dongles](../dongles/README.md) ein).
- **rows**: wie viele Frames die Tabelle zeigt (100, 200 oder 500).
- **marker**: Text eintippen und Enter drücken (oder **Mark**), dann steht eine Markierung in der Frame-Liste. Markierungen kommen auch in Aufnahmen.
- **Filter**: kind, MAC, AA (Access Address), name, channel, RSSI min / max, CRC, PDU und hex (`?` ist ein Platzhalter, zum Beispiel `D6BE??8E`). **Apply** wendet den Filter an, **Reset** löscht ihn. Der Schalter **JSON** nimmt dasselbe Filterobjekt wie die MCP-Werkzeuge und meldet Fehler mit denselben Worten.
- **Display filter** (nur wenn [Protokoll-Dekodierung](../../settings/dissection/README.md) eingeschaltet ist): filtert nach dekodierten Feldern, zum Beispiel `att.opcode == 0x12`. Fehler nennen die Stelle. Er wirkt zusätzlich zum Filter darüber.
- **Export decoded**: schreibt die dekodierte Paketliste (text, jsonl oder csv) in den Aufnahmeordner.
- **Klick auf eine Zeile** zeigt rechts ihre Felder und Bytes. Bei Bluetooth-Frames gibt es auch den Protokollbaum: Ein Klick auf einen Knoten hebt seine Bytes hervor, ein Klick auf ein Byte wählt den zugehörigen Knoten. **Filter to this device** zeigt nur noch dieses Gerät.

## Gut zu wissen

- Die Tabelle ist ein Ausschnitt der neuesten Frames. Passt ein Filter nur auf ältere Frames, bleibt die Tabelle leer und sagt das; für ältere Daten nimm eine Aufnahme.
- Farben markieren Markierungen und Verbindungsereignisse. Baumknoten, die defekt, abgeschnitten, geschätzt oder verschlüsselt sind, tragen zusätzlich ein Textkürzel.
- Bei mehreren Dongles hat die Tabelle eine Spalte `dongle` und einen Dongle-Filter.

## Siehe auch

- [Geräte](../devices/README.md)
- [Verbindungen](../connections/README.md)
- [Aufnahmen](../recordings/README.md)
- [Eine Verbindung verfolgen](../../guides/follow-connection/README.md)
