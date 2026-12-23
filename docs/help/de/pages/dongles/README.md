# Dongles (mehrere Dongles)

Diese Seite gibt es nur, wenn das Programm mit zwei oder mehr Dongles läuft (siehe [Karte Dongles](../../settings/dongles/README.md)). Mit einem Dongle fehlt der Link Dongles in der Navigation, und die Seite verweist nur zurück auf Live.

## Was du siehst

Eine Zeile pro Dongle: id, label, port, serial, firmware, link, mode, running, Frames pro Sekunde, CRC-Fehler, Duplikate, verfolgtes Gerät und der letzte Fehler.

## Was du tun kannst

- **Start**, **Stop** für einen Dongle.
- **Release** gibt den seriellen Port frei (zum Beispiel, damit ein anderes Programm ihn nutzen kann). Der Dongle bleibt freigegeben, bis du **Connect** drückst.
- **Configure** öffnet die Seite [Konfigurieren](../configure/README.md) für diesen Dongle.
- **Split advertising channels**: gibt den ersten drei aktivierten BLE-Dongles je einen Advertising-Kanal (37, 38, 39, ohne Springen), damit keine Advertisements verpasst werden, während ein Dongle auf einem anderen Kanal ist. Es fragt vorher nach und braucht mindestens zwei solche Dongles.
- Unter der Tabelle zeigt **Ports that look like a dongle** erkannte Ports mit Seriennummer und dem Dongle, der sie benutzt.

Knöpfe eines ausgeschalteten (nicht aktivierten) Dongles sind gesperrt.

## Siehe auch

- [Mehrere Dongles (Rezepte)](../../guides/several-dongles/README.md)
- [Doppelte Frames](../../troubleshooting/duplicate-frames/README.md)
- [Dongle nach dem Umstecken nicht gefunden](../../troubleshooting/dongle-after-replug/README.md)
