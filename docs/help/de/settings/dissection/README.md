# Protokoll-Dekodierung

Die Dekodierung macht aus den aufgezeichneten Bytes benannte Felder, wie Wireshark: Link Layer, L2CAP, ATT / GATT und SMP, dazu mehrere Fernbedienungs-Protokolle.

## Einstellungen

- **Protocol dissection**: standardmäßig an. Sie liefert den Protokollbaum, die Info-Spalte, den Display filter, die Seite [Verbindungen](../../pages/connections/README.md) und die Dekodier-Werkzeuge für Claude. Ausgeschaltet verhält sich das Programm wie der einfache Sniffer mit genau den 16 ursprünglichen Werkzeugen. Braucht einen Neustart.
- **Publish decoded summaries to MQTT**: veröffentlicht zusätzlich die dekodierten Einzeiler unter `<base>/decoded/...`. Braucht MQTT und Dekodierung. Wirkt sofort.

## Gut zu wissen

- Ohne Dekodierung hat die Seite Live keinen Display filter, und die Seite Connections bleibt leer.
- Verschlüsselte Verbindungen bleiben verschlüsselt: Das Programm zeigt "Encrypted payload" und entschlüsselt nichts.

## Siehe auch

- [Live](../../pages/live/README.md)
- [MQTT](../mqtt/README.md)
