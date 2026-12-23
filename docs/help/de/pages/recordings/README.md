# Aufnahmen

Auf der Seite Recordings schreibst du Frames in Dateien, die du in Wireshark öffnen kannst, und siehst die vorhandenen Dateien.

## Was du tun kannst

- **Live recording**: Gib einen **name** ein, wähle das **format** (`pcapng` oder `pcap`) und klicke **Start recording**. Solange die Aufnahme läuft, zeigt die Seite Datei, Frame-Anzahl und Größe. **Stop recording** beendet sie. Bei mehreren Dongles kannst du einen Dongle oder alle wählen.
- **Save the buffer**: schreibt die Frames, die noch im Puffer sind, in eine Datei. Wähle die **kind** (`ble` oder `xn`), denn eine Datei enthält nur einen Linktyp.
- **Dateien**: Die Liste zeigt jede Aufnahme mit Größe und Zeit. Im Browser hat jede Datei einen Knopf **Download**; in der Windows-App öffnet **Show in folder** den Explorer.

## Gut zu wissen

- Ein Name hat 1 bis 64 Buchstaben, Ziffern, Punkte, Unterstriche oder Bindestriche und beginnt nicht mit einem Punkt. Das Programm hängt einen UTC-Zeitstempel an und überschreibt nie eine Datei.
- pcapng speichert deine Markierungen als Paketkommentare. Das klassische pcap kann das nicht.
- Bei mehreren Dongles hat eine pcapng-Datei eine Schnittstelle pro Dongle; klassisches pcap braucht einen benannten Dongle.
- Wird eine Aufnahme durch einen Schreibfehler beendet (zum Beispiel volle Platte), melden das die Seite und die Statusleiste.
- Die Dateien liegen im Aufnahmeordner, der über der Liste steht. Du änderst ihn in [Dongle und Aufnahme](../../settings/capture/README.md).

## Siehe auch

- [Aufnahmen und Wireshark](../../guides/recordings-wireshark/README.md)
- [Live](../live/README.md)
