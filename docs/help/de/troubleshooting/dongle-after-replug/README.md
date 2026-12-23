# Dongle nach dem Umstecken nicht gefunden

**Symptom:** Du hast einen Dongle abgezogen, und er bleibt getrennt, oder ein Name gehört zum falschen Dongle.

## Schritte

1. **Einen Moment warten.** Ein Eintrag bleibt bestehen, wenn sein Dongle fehlt, und verbindet sich neu, sobald der Dongle wieder da ist.
2. **Sieh auf die Seite [Dongles](../../pages/dongles/README.md):** Verbindungszustand und letzter Fehler jedes Dongles.
3. **Über den Port benannt?** Eine neue Portnummer passt nicht mehr zum Eintrag. Öffne Settings > Dongles > [Dongle list](../../settings/dongles/README.md), **Detect dongles**, und korrigiere den Port. Besser: Benenne den Dongle über die Seriennummer. Änderungen an Port, Seriennummer und Label wirken sofort.
4. **Über die Seriennummer benannt und trotzdem nicht gefunden?** Der Fehler lautet "no dongle with serial ..." und listet die gefundenen Ports. Vergleiche die Seriennummer mit der in der Liste.
5. **"already used by dongle ..."** heißt: Zwei Einträge zeigen auf denselben Port. Korrigiere die Einträge.
6. **Freigegeben?** Ein freigegebener (released) Dongle bleibt weg, bis du **Connect** klickst.

## Siehe auch

- [Zwei Dongles sehen gleich aus / keine Seriennummer](../dongles-look-equal/README.md)
- [Dongle nicht gefunden](../dongle-not-found/README.md)
