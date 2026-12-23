# Karte Dongles (mehrere Dongles)

Die Karte Dongles listet die Dongles, die das Programm benutzen soll. Zwei oder mehr Einträge schalten das Programm auf mehrere Dongles um (Neustart nötig); ohne Eintrag nimmt es den einen Dongle, den es findet.

## Was du tun kannst

1. Klicke **Detect dongles**. Die Ports, die wie ein Dongle aussehen, erscheinen mit der Seriennummer, wenn das Betriebssystem eine meldet.
2. **Add** neben einem Port oder **Add all detected**. Das obere **Add** legt einen leeren Eintrag an.
3. Trage nach Wunsch ein **label** ein (freier Text, zum Beispiel "Links").
4. Benenne jeden Dongle über die **serial** (bleibt beim Umstecken an einen anderen Port gleich) oder über den **port**, nicht beides.
5. Nimm den Haken bei **enabled** weg, um einen Eintrag zu behalten, ohne den Dongle zu öffnen. Das **Mülleimer**-Symbol vor einem Eintrag nimmt ihn aus der Karte; die Karte zeigt "Not saved yet", bis du **Save** klickst.
6. Klicke **Save**. Die Karte zeigt das Ergebnis.

## Wann was wirkt

- Port, Seriennummer und Label eines vorhandenen Eintrags wirken sofort (dieser Dongle verbindet sich neu).
- Hinzufügen, Entfernen und Aktivieren brauchen einen Neustart.

## Regeln

Höchstens 8 Einträge; ids, Seriennummern und Ports müssen verschieden sein; höchstens ein Eintrag darf weder Port noch Seriennummer nennen (er nimmt dann einen freien Dongle; bei zwei oder mehr Einträgen warnt die Karte vor so einem Eintrag, weil er nichts Brauchbares findet: ausfüllen oder entfernen); das Feld serial lehnt Portnamen wie `COM8` oder `/dev/ttyACM0` ab (nimm das Feld port); mindestens ein Eintrag muss aktiviert sein.

## Siehe auch

- [Mehrere Dongles (Rezepte)](../../guides/several-dongles/README.md)
- [Dongles (mehrere Dongles)](../../pages/dongles/README.md)
- [Zwei Dongles sehen gleich aus / keine Seriennummer](../../troubleshooting/dongles-look-equal/README.md)
