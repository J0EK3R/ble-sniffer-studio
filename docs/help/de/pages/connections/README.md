# Verbindungen

Die Seite Connections zeigt die Bluetooth-Verbindungen, die der Dongle verfolgt hat (neueste zuerst), und was über die Attribute (GATT) des Geräts dahinter bekannt ist.

## Was du siehst

Pro Verbindung: id, access address, state, Adressen von initiator und advertiser, interval, encryption, Anzahl der Frames, missed (verpasste Ereignisse), retrans. (Wiederholungen) und Anzahl der bekannten Attribute. Bei mehreren Dongles zeigt eine Spalte `dongle`, welcher Dongle die Verbindung hält.

Klicke auf eine Verbindung, dann siehst du ihre Attribute: handle, kind, uuid, name, properties und service. Die letzte Spalte sagt, wie sicher das Programm ist:

- **discovered**: in dieser Aufnahme gesehen,
- **cached**: aus einer früheren Verbindung desselben Geräts gelernt,
- **inferred**: aus dem Datenverkehr geschätzt.

## Gut zu wissen

- Die Seite ist leer, bis eine Verbindung verfolgt wurde: [Eine Verbindung verfolgen](../../guides/follow-connection/README.md).
- Verschlüsselte Daten bleiben verschlüsselt. Ab dem Start der Verschlüsselung steht bei den Daten "Encrypted payload"; nichts wird entschlüsselt.
- Die Seite braucht [Protokoll-Dekodierung](../../settings/dissection/README.md). Ist sie aus, steht nur ein Hinweis da.

## Siehe auch

- [Live](../live/README.md)
- [Geräte](../devices/README.md)
