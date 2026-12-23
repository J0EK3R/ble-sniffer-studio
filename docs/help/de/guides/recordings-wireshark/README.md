# Aufnahmen und Wireshark

Eine Aufnahme speichert Frames in einer Datei, die Wireshark öffnen kann. Du kannst während des Mitschneidens aufnehmen oder speichern, was noch im Puffer ist.

## Live aufnehmen

1. Öffne [Aufnahmen](../../pages/recordings/README.md).
2. Gib unter **Live recording** einen Namen ein, lass das Format `pcapng` stehen und klicke **Start recording**.
3. Tu, was du aufzeichnen willst. Setze auf der Seite Live eine Markierung, wenn etwas passiert (Text eintippen, Enter drücken).
4. Klicke **Stop recording**. Die Datei erscheint in der Liste.

## Speichern, was schon da ist

Gib unter **Save the buffer** einen Namen ein, wähle die kind (`ble` oder `xn`) und klicke **Save**. Der Puffer enthält nur die neuesten Frames (standardmäßig 20000, siehe [Dongle und Aufnahme](../../settings/capture/README.md)).

## In Wireshark öffnen

1. Klicke im Browser neben der Datei auf **Download**. In der Windows-App klicke **Show in folder**.
2. Installiere [Wireshark](https://www.wireshark.org/download.html), falls noch nicht geschehen, und öffne die Datei (File, Open).
3. Bei pcapng erscheinen deine Markierungen als Paketkommentare.

## Gut zu wissen

- pcapng ist das bessere Format: Markierungen, und bei mehreren Dongles eine Schnittstelle pro Dongle. Klassisches pcap kennt nur einen Linktyp und braucht daher einen benannten Dongle.
- Wireshark dekodiert selbst. Das Programm zeigt seine eigene Sicht auf dieselben Bytes, beides eignet sich also zum Gegenprüfen.

## Siehe auch

- [Live](../../pages/live/README.md)
- [Mehrere Dongles (Rezepte)](../several-dongles/README.md)
