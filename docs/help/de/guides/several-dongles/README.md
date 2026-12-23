# Mehrere Dongles (Rezepte)

Mehrere Dongles hören mehr als einer. Diese Rezepte zeigen häufige Aufbauten. Richte zuerst die Dongles ein: [Dongle-Liste](../../settings/dongles/README.md).

## Einrichten

1. Stecke alle Dongles an.
2. Settings > Dongles > **Dongle list**: **Detect dongles**, **Add all detected**, **Save**.
3. Starte das Programm neu. Die Seite Dongles und die Spalte dongle erscheinen.

## Rezept 1: drei Advertising-Kanäle ohne Lücken

Ein Dongle pro Advertising-Kanal hört jedes Advertisement. Öffne [Dongles](../../pages/dongles/README.md), klicke **Split advertising channels** und bestätige. Die ersten drei aktivierten BLE-Dongles bekommen Kanal 37, 38 und 39 ohne Springen.

## Rezept 2: zwei Geräte verfolgen

Gib auf der Seite [Konfigurieren](../../pages/configure/README.md) zwei BLE-Dongles je ein anderes **follow device** (wähle zuerst den Dongle). Jeder Dongle verfolgt eine Verbindung; [Verbindungen](../../pages/connections/README.md) zeigt, welcher Dongle welche hält.

## Rezept 3: Bluetooth plus XN297L

Stelle auf der Seite Configure einen Dongle auf den Modus `ble` und einen auf `xn297l`. Die Live-Tabelle zeigt beide; der Filter **kind** trennt sie.

## Gut zu wissen

- Hören zwei Dongles dasselbe Advertisement, wird es nur einmal gespeichert: [Doppelte Frames](../../troubleshooting/duplicate-frames/README.md).
- Die Zeiten verschiedener Dongles liegen nah beieinander, aber nicht exakt: [Zeiten weichen zwischen Dongles ab](../../troubleshooting/times-differ/README.md).
- Eine Aufnahme aller Dongles ist eine pcapng-Datei mit einer Schnittstelle pro Dongle.

## Siehe auch

- [Dongles: Verbindung und Dongle-Liste](../../settings/dongles/README.md)
- [Aufnahmen und Wireshark](../recordings-wireshark/README.md)
