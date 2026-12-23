# Zwei Dongles sehen gleich aus / keine Seriennummer

**Symptom:** Bei mehreren Dongles zeigt die Liste zwei Ports, die gleich aussehen, oder die Spalte serial ist leer.

## Warum das wichtig ist

Ein Dongle kann über seine **Seriennummer** oder über seinen **Port** benannt werden. Die Seriennummer bleibt gleich, wenn du den Dongle an einen anderen Port steckst; ein Portname kann sich nach dem Umstecken ändern (COM-Nummern unter Windows, `ttyACM`-Nummern unter Linux).

## Schritte

1. Settings > Dongles > [Dongle list](../../settings/dongles/README.md), **Detect dongles**. Die Seriennummer steht da, wenn das Betriebssystem eine meldet.
2. **Mit Seriennummer:** Nimm **Add** oder **Add all detected**: Der Eintrag benutzt die Seriennummer.
3. **Ohne Seriennummer:** Der Eintrag benutzt den Port. Unterscheide die Dongles nacheinander: Ziehe einen ab, klicke **Detect dongles** und sieh, welcher Port fehlt. Gib jedem Eintrag ein **label** ("links", "rechts"), damit du ihn auf der Seite [Dongles](../../pages/dongles/README.md) erkennst.
4. Prüfe nach dem Umstecken auf der Seite Dongles, dass jedes Label noch am richtigen Dongle hängt.

## Zwei Ports mit derselben Seriennummer

Der Dongle meldet einen Fehler, der beide Ports nennt, weil nicht klar ist, welcher gemeint ist. Benenne diese Dongles stattdessen über den Port.

## Siehe auch

- [Dongle nach dem Umstecken nicht gefunden](../dongle-after-replug/README.md)
- [Mehrere Dongles (Rezepte)](../../guides/several-dongles/README.md)
