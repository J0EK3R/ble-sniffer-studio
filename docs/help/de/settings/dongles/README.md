# Dongles: Verbindung und Dongle-Liste

Die Dongle-Liste (Settings > Dongles > Dongle list) listet die Dongles, die das Programm benutzen soll. Zwei oder mehr Einträge schalten das Programm auf mehrere Dongles um (Neustart nötig); ohne Eintrag nimmt es den einen Dongle, den es findet.

## Verbindung

Unter Settings > Dongles > Connection legst du fest, welchen seriellen Port das Programm nimmt und ob sofort aufgenommen wird.

- **Serial port**: leer heißt, das Programm findet den Dongle selbst (über den Produktnamen "XN297L Sniffer" oder die USB-IDs unten). Trage hier den Port ein (zum Beispiel `COM7` oder `/dev/ttyACM0`), wenn die automatische Suche scheitert oder mehrere serielle Geräte angeschlossen sind. Wirkt sofort. Wird ignoriert, wenn die Dongle-Liste unten zwei oder mehr Einträge hat.
- **Start capturing when connected**: Die Aufnahme startet, sobald der Dongle verbunden ist. Braucht einen Neustart.
- **USB ids for auto-detection** (Advanced): kommagetrennte Liste, Standard `2FE3:0100`.

## Dongle-Liste: Was du tun kannst

1. Klicke **Detect dongles**. Die Ports, die wie ein Dongle aussehen, erscheinen mit der Seriennummer, wenn das Betriebssystem eine meldet.
2. **Add** neben einem Port oder **Add all detected**. Das obere **Add** legt einen leeren Eintrag an.
3. Trage nach Wunsch ein **label** ein (freier Text, zum Beispiel "Links").
4. Benenne jeden Dongle über die **serial** (bleibt beim Umstecken an einen anderen Port gleich) oder über den **port**, nicht beides.
5. Nimm den Haken bei **enabled** weg, um einen Eintrag zu behalten, ohne den Dongle zu öffnen. Das **Mülleimer**-Symbol vor einem Eintrag nimmt ihn aus der Liste; die Seite zeigt "Not saved yet", bis du **Save** klickst.
6. Klicke **Save**. Die Speicherleiste zeigt das Ergebnis.

## Wann was wirkt

- Port, Seriennummer und Label eines vorhandenen Eintrags wirken sofort (dieser Dongle verbindet sich neu).
- Hinzufügen, Entfernen und Aktivieren brauchen einen Neustart.

## Regeln

Höchstens 8 Einträge; ids, Seriennummern und Ports müssen verschieden sein; höchstens ein Eintrag darf weder Port noch Seriennummer nennen (er nimmt dann einen freien Dongle; bei zwei oder mehr Einträgen warnt die Liste vor so einem Eintrag, weil er nichts Brauchbares findet: ausfüllen oder entfernen); das Feld serial lehnt Portnamen wie `COM8` oder `/dev/ttyACM0` ab (nimm das Feld port); mindestens ein Eintrag muss aktiviert sein.

## Siehe auch

- [Mehrere Dongles (Rezepte)](../../guides/several-dongles/README.md)
- [Dongles (mehrere Dongles)](../../pages/dongles/README.md)
- [Zwei Dongles sehen gleich aus / keine Seriennummer](../../troubleshooting/dongles-look-equal/README.md)
