# MCP nicht erreichbar

**Symptom:** Claude (oder ein anderer Client) kann sich nicht verbinden oder bekommt einen Fehler wie 401.

## Schritte

1. **Läuft das Programm, und ist MCP an?** Die Seite [Status](../../pages/status/README.md) zeigt im Block Endpoint die MCP-Adresse, oder "MCP is off". Schalte **MCP server** in [Settings > Access > MCP server](../../settings/listener/README.md) ein und starte neu.
2. **Gesundheitstest:** Öffne im Browser auf demselben PC `http://127.0.0.1:8780/healthz` (dein Port kann anders sein). Kommt keine Antwort, hört das Programm dort nicht zu.
3. **Port belegt?** Bricht das Kommandozeilenprogramm beim Start mit Exit-Code 3 ab, benutzt ein anderes Programm (vielleicht eine zweite Kopie dieses) den Port. Schließe es oder wähle in Settings > Access > MCP server einen anderen **Port**.
4. **401 oder "unauthorized"**: Das Token ist falsch oder wurde neu erzeugt. Klicke in [Settings > Access > Token](../../settings/token/README.md) **Copy claude command** und führe den neuen Befehl aus.
5. **Von einem anderen PC:** Die Bind address muss `0.0.0.0` sein, die Windows-Firewall muss den Port erlauben, und die Adresse im Befehl muss eine sein, die der andere PC erreicht (dort nicht `127.0.0.1`). Siehe [MCP- und Web-Listener, LAN-Zugriff](../../settings/listener/README.md).
6. **Der Browser verlangt eine Anmeldung:** Die Anmeldung ist eingeschaltet (oder du hast einen anderen Namen als die IP-Adresse oder den Rechnernamen benutzt): Öffne den Login-Link des Kommandozeilenprogramms oder erzeuge in Settings > Access > Token einen neuen.

## Gut zu wissen

- Aktuelle Aufrufe stehen auf der Seite Status. Tauchen Aufrufe eines Clients dort mit "error" auf, funktioniert die Verbindung, und der Aufruf selbst ist fehlgeschlagen.

## Siehe auch

- [MCP und Zugriffstoken](../../settings/token/README.md)
- [MQTT nicht verbunden](../mqtt-not-connected/README.md)
