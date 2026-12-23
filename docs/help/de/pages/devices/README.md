# Geräte

Die Seite Devices listet alle Geräte, die der Dongle gehört hat, mit Zählern und Signalstärke. Hier suchst du ein Gerät aus, das du verfolgen willst.

## Was du siehst

kind (`ble` oder `xn`), id (die Adresse), name, Anzahl der Frames, Frames mit falscher CRC, letzter / bester / mittlerer RSSI, wann zuletzt gesehen, die benutzten PDU-Typen und Kanäle. Bei mehreren Dongles nennt die Spalte `dongles`, welche Dongles das Gerät gehört haben. Die Seite zeigt bis zu 200 Geräte.

## Was du tun kannst

- **kind**: alle Geräte, nur `ble` oder nur `xn`.
- **sort**: nach last seen (zuletzt gesehen), RSSI oder count (Anzahl).
- **Follow** (nur Bluetooth-Geräte): Der Dongle verfolgt dann die Verbindung dieses Geräts. Siehe [Eine Verbindung verfolgen](../../guides/follow-connection/README.md). Geht etwas schief, steht der Grund unter der Tabelle.

## Gut zu wissen

- Der RSSI ist die Stärke am Dongle, nicht am Gerät. Ein Wert um -50 dBm bedeutet nah, -90 dBm schwach.
- Ein Gerät, das ab und zu seine Adresse wechselt, erscheint in mehreren Zeilen.

## Siehe auch

- [Live](../live/README.md)
- [Verbindungen](../connections/README.md)
