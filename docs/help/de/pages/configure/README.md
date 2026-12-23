# Konfigurieren

Hier stellst du die Funkoptionen des Dongles ein. Der Dongle vergisst seine Einstellungen jedes Mal, wenn sein Port geöffnet wird. Deshalb sendet das Programm sie nach jedem Wiederverbinden erneut.

## Was du tun kannst

1. Bei mehreren Dongles wähle zuerst den **dongle**.
2. Wähle den **mode**: BLE oder XN297L. Die Felder darunter hängen vom Modus ab.
3. Ändere die Felder. Neben jedem steht ein kurzer Hinweis.
4. **Apply** sendet die Einstellungen, **Apply and start** sendet sie und startet die Aufnahme.
5. **Save as startup configuration** speichert die Einstellungen in der Konfigurationsdatei (`[sniffer.initial]`, bei mehreren Dongles der Eintrag des gewählten Dongles), damit sie nach jedem Start gelten. Die vorherige Datei bleibt als `.bak` erhalten; Kommentare in einer von Hand geschriebenen Datei bleiben nicht erhalten. Der Knopf ist gesperrt, wenn die Sitzung keine Datei speichern kann.
6. **Reload current** zeigt die Einstellungen, die der Dongle gerade benutzt.

## Die Felder

- **BLE**: advertising channels (`37,38,39`), dwell ms (`0` = auf dem Kanal bleiben), min RSSI dBm (`-127` = aus), only advertising, follow scan responses, follow device (`AA:BB:CC:DD:EE:FF` oder `off`).
- **XN297L**: sync mode (address, promiscuous, raw), address, address length, payload length, channels (zum Beispiel `2,26,80` oder `0-83`), dwell ms, rate, scrambled, extra bytes, raw sync word und raw length.

Ist die Firmware des Dongles älter, als das Programm erwartet, warnt die Seite, dass einige Optionen ignoriert werden könnten.

## Siehe auch

- [Live](../live/README.md)
- [Dongle und Aufnahme](../../settings/capture/README.md)
- [Dongles (mehrere Dongles)](../dongles/README.md)
