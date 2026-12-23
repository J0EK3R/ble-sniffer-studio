# Dongle nicht gefunden

**Symptom:** Die Statusleiste zeigt `link: disconnected` (rot), die Seite Status nennt einen letzten Fehler wie "sniffer dongle not found; set 'port' in the config or use --port", und es kommen keine Frames.

## Schritte

1. **Stecker prüfen.** Stecke den Dongle direkt oder über ein gutes Kabel an. Warte ein paar Sekunden: Das Programm versucht es von selbst alle paar Sekunden erneut (2 bis 10).
2. **Ein anderes Programm hält vielleicht den Port.** Eine zweite Instanz dieses Programms, Wireshark oder ein Terminalprogramm kann den Port belegen. Schließe es. Bei mehreren Dongles klicke auf der Seite [Dongles](../../pages/dongles/README.md) **Release** und dann **Connect**.
3. **Gib den Port selbst an.** Öffne Settings, Karte [Dongle und Aufnahme](../../settings/capture/README.md), und trage den **Serial port** ein (`COM7` unter Windows, `/dev/ttyACM0` unter Linux). Speichere: Es wirkt sofort. Unter Windows findest du die COM-Nummer im Geräte-Manager unter Anschlüsse; beim Kommandozeilenprogramm listet `ble-sniffer-studio --list-ports` sie auf.
4. **"several dongles found"** heißt: Mehr als ein Port sieht wie ein Dongle aus. Trage den Serial port ein oder nutze die [Karte Dongles](../../settings/dongles/README.md).
5. **"could not open port"** unter Linux: Dein Benutzer braucht das Recht, den seriellen Port zu benutzen (oft die Gruppe `dialout`).
6. **Andere USB-ID?** Meldet dein Dongle eine andere ID, trage sie unter **USB ids for auto-detection** (Advanced) in derselben Karte ein.

## Immer noch nichts?

Starte das Programm mit `--simulate`. Funktioniert das, ist das Programm in Ordnung, und das Problem liegt am Dongle, am Kabel oder am Port.

## Siehe auch

- [Dongle nach dem Umstecken nicht gefunden](../dongle-after-replug/README.md)
- [Status](../../pages/status/README.md)
