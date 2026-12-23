# Eine Verbindung verfolgen

Eine Bluetooth-Verbindung springt zwischen Kanälen. Der Dongle kann ihr nur folgen, wenn er den Beginn der Verbindung hört. Dann siehst du die Verbindung, ihre Parameter und die Attribute des Geräts.

## Schritte

1. Öffne [Geräte](../../pages/devices/README.md). Suche dein Gerät (achte auf Namen, Adresse und RSSI).
2. Klicke in seiner Zeile auf **Follow**. Jetzt wartet der Dongle auf eine Verbindung zu diesem Gerät.
3. Baue die Verbindung auf: Verbinde dich mit dem Gerät, zum Beispiel mit dem Handy oder einer anderen Zentrale. Ist es schon verbunden, trenne es zuerst und verbinde neu, denn der Dongle muss die Verbindungsanfrage hören.
4. Öffne [Verbindungen](../../pages/connections/README.md). Die Verbindung erscheint mit Intervall und Zählern. Klicke sie an, um die Attribute des Geräts zu sehen. Sie füllen sich, während die Zentrale die Dienste erkundet.
5. Öffne [Live](../../pages/live/README.md). Die Info-Spalte nennt Anfragen und Antworten (zum Beispiel `ATT Read By Type Response`). Klicke eine Zeile an: Der Baum zeigt die Felder und hebt die Bytes hervor.

## Gut zu wissen

- Bei mehreren Dongles verfolgt jeder Dongle höchstens eine Verbindung; die Seite Connections zeigt, welcher Dongle welche hält.
- Nach dem Start der Verschlüsselung sind die Daten nicht lesbar: Das Programm zeigt "Encrypted payload".
- Verpasste Pakete können dazu führen, dass Anfrage und Antwort nicht zusammenpassen. Die Seite markiert solche Ergebnisse als unsicher.
- Dasselbe lässt sich auf der Seite [Konfigurieren](../../pages/configure/README.md) einstellen ("follow device").

## Siehe auch

- [Protokoll-Dekodierung](../../settings/dissection/README.md)
- [Aufnahmen und Wireshark](../recordings-wireshark/README.md)
