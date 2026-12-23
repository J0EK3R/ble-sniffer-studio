# Dongle und Aufnahme

Die Karte "Dongle and capture" legt fest, welchen seriellen Port das Programm nimmt, ob sofort aufgenommen wird und wohin die Aufnahmen gehen.

## Einstellungen

- **Serial port**: leer heißt, das Programm findet den Dongle selbst (über den Produktnamen "XN297L Sniffer" oder die USB-IDs unten). Trage hier den Port ein (zum Beispiel `COM7` oder `/dev/ttyACM0`), wenn die automatische Suche scheitert oder mehrere serielle Geräte angeschlossen sind. Wirkt sofort.
- **Start capturing when connected**: Die Aufnahme startet, sobald der Dongle verbunden ist. Braucht einen Neustart.
- **Recording directory**: wohin Aufnahmen geschrieben werden. Ein relativer Pfad gilt relativ zur Konfigurationsdatei. Braucht einen Neustart.
- **Advanced**: **Buffer size (frames)**, der Ringpuffer der neuesten Frames (100 bis 1000000); **Duplicate window (ms)** für mehrere Dongles (siehe [Doppelte Frames](../../troubleshooting/duplicate-frames/README.md)); **USB ids for auto-detection**, kommagetrennte Liste, Standard `2FE3:0100`.

Wird die Karte Dongles benutzt (zwei oder mehr Einträge), wird die Einstellung Serial port ignoriert.

## Gut zu wissen

- `ble-sniffer-studio --list-ports` gibt die seriellen Ports aus, die das Kommandozeilenprogramm sieht.
- Wird der Dongle abgezogen, versucht das Programm weiter, sich wieder zu verbinden.

## Siehe auch

- [Karte Dongles (mehrere Dongles)](../dongles/README.md)
- [Dongle nicht gefunden](../../troubleshooting/dongle-not-found/README.md)
- [Aufnahmen](../../pages/recordings/README.md)
