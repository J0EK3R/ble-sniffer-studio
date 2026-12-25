# MCP und Zugriffstoken

Das Zugriffstoken schützt den MCP-Endpunkt und die Web-Oberfläche. Claude (oder ein anderer MCP-Client) schickt es bei jedem Aufruf mit, und dein Browser tauscht es gegen eine Anmeldung ein.

## Was die Seite zeigt

Woher das Token kommt (gespeichert, Umgebungsvariable oder Token-Datei), den vollen Pfad und die ersten Zeichen (der Rest ist verdeckt). Ist die Anmeldung aus (`--no-auth`, nur auf diesem PC möglich), sagt die Seite das.

## Was du tun kannst

- **Switch the login on** / **Switch the login off**: ob die Web-Oberfläche das Token verlangt (standardmäßig aus). Bei ausgeschalteter Anmeldung kann jeder, der diesen Port erreicht, die Web-Oberfläche nutzen: Einstellungen, Firmware flashen und das MCP-Token kopieren. MCP braucht immer das Token. Beim Einschalten bleibt dein Browser angemeldet; andere offene Seiten gehen zur Anmeldung. Es gilt sofort und wird in der Konfigurationsdatei gespeichert.
- **Show** / **Hide** zeigt oder verbirgt das ganze Token, **Copy token** kopiert es.
- **Copy claude command**: legt die komplette Zeile `claude mcp add ...` mit dem Token in die Zwischenablage. Führe sie auf dem Rechner aus, auf dem Claude läuft. Öffne Settings unter der Adresse, die der andere Rechner erreicht, damit der Befehl die richtige Adresse enthält.
- **Login link for another browser** (nur bei eingeschalteter Anmeldung): erzeugt einen Link, der einmal anmeldet und 10 Minuten gilt. Besser, als das Token abzutippen.
- **Regenerate token...** (nur beim gespeicherten Token): fragt nach, dann **Replace the token**. Danach brauchen alle MCP-Clients und alle Browser das neue Token. Der Browser, der es erzeugt hat, bleibt angemeldet; andere offene Tabs gehen zurück zur Anmeldung.
- **Take over into the store** (Token aus Umgebung oder Datei): speichert dasselbe Token, damit das Programm nicht mehr von der Start-Umgebung abhängt. Entferne danach die Variable.

Kann ein Knopf nicht kopieren (manche Browser verweigern das über einfaches HTTP), erscheint der Text in einem Feld: markiere ihn und drücke Strg+C.

## Gut zu wissen

- Halte das Token geheim. Wer es hat, kann den Dongle per MCP steuern.
- Das Kommandozeilenprogramm kennt außerdem `--show-token` und `--regenerate-token`.

## Siehe auch

- [MCP- und Web-Listener, LAN-Zugriff](../listener/README.md)
- [MCP nicht erreichbar](../../troubleshooting/mcp-not-reachable/README.md)
