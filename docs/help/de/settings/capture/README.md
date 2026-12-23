# Aufnahme: Ordner, Puffer und Duplikate

Unter Settings > Capture legst du fest, wohin Aufnahmen gehen, wie viele Frames das Programm im Speicher behält und wie sich mehrere Dongles ein Duplikat-Fenster teilen. (Welchen seriellen Port das Programm nimmt und ob sofort aufgenommen wird, steht unter Settings > Dongles > Connection: siehe [Dongles](../dongles/README.md).)

## Aufnahme

- **Recording directory**: wohin Aufnahmen geschrieben werden. Ein relativer Pfad gilt relativ zur Konfigurationsdatei. Braucht einen Neustart. Neben dem Pfad helfen **Show in Explorer** (Windows-App) oder **Copy** (Browser) und in der Windows-App **Choose...**, den Ordner zu finden oder zu wählen.

## Puffer und Duplikate

- **Buffer size (frames)** (Advanced): der Ringpuffer der neuesten Frames (100 bis 1000000).
- **Duplicate window (ms)** (Advanced): für mehrere Dongles, siehe [Doppelte Frames](../../troubleshooting/duplicate-frames/README.md).

## Gut zu wissen

- `ble-sniffer-studio --list-ports` gibt die seriellen Ports aus, die das Kommandozeilenprogramm sieht.
- Wird der Dongle abgezogen, versucht das Programm weiter, sich wieder zu verbinden.

## Siehe auch

- [Dongles](../dongles/README.md)
- [Protokoll-Dekodierung](../dissection/README.md)
- [Dongle nicht gefunden](../../troubleshooting/dongle-not-found/README.md)
- [Aufnahmen](../../pages/recordings/README.md)
