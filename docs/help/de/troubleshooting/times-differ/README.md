# Zeiten weichen zwischen Dongles ab

**Symptom:** Bei mehreren Dongles hat dasselbe Ereignis leicht unterschiedliche Zeiten, oder Frames zweier Dongles liegen nicht in der erwarteten Reihenfolge.

## Warum

Jeder Dongle hat seine eigene Uhr. Das Programm gleicht die Uhren an, aber nur auf wenige Millisekunden genau. Die Spalte `time` auf der Seite [Live](../../pages/live/README.md) ist diese angeglichene Zeit. Im Detailbereich steht zusätzlich die eigene Zeit `d` des Dongles.

## Was du tun kannst

- Vergleiche Zeiten verschiedener Dongles nur auf wenige Millisekunden genau. Um Ereignisse innerhalb einer Verbindung zu ordnen, nimm die Frames des Dongles, der sie verfolgt.
- Springt die Uhr eines Dongles um mehr als 2 Sekunden, beginnt der Abgleich neu; Zeiten um diesen Moment können daneben liegen.
- Benutze den Zeitunterschied zwischen Dongles nicht als Maß für Entfernung oder Latenz.

## Siehe auch

- [Doppelte Frames](../duplicate-frames/README.md)
- [Dongles (mehrere Dongles)](../../pages/dongles/README.md)
