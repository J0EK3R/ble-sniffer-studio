# MCP- und Web-Listener, LAN-Zugriff

Ein Listener bedient MCP (`/mcp`), die Web-Oberfläche und einen Gesundheitstest (`/healthz`). Settings > Access legt fest, wo er zuhört.

## Einstellungen

- **MCP server**: MCP und Web-Oberfläche anbieten. Ohne ihn gibt es keine Browser-Oberfläche (das Windows-Fenster funktioniert weiter).
- **Bind address**: `127.0.0.1` = nur dieser PC (Standard), `0.0.0.0` = aus dem LAN erreichbar.
- **Port**: Standard 8780.
- **Web UI**: diese Web-Oberfläche auf demselben Port anbieten.
- **Block embedding in other sites**: standardmäßig aus, damit eine andere Seite diese Web-Oberfläche in einem iframe zeigen kann. An sendet `X-Frame-Options: SAMEORIGIN` und `Content-Security-Policy: frame-ancestors 'self'` mit jeder Antwort. Gilt sofort, ohne Neustart.
- **Advanced**: Token-Datei, längstes `wait_for`, größte Werkzeug-Antwort.

Alle diese Einstellungen brauchen einen Neustart, außer dem Schalter zum Einbetten.

## Die Web-Oberfläche in eine andere Seite einbetten

Ist die Einbettungssperre aus, kann eine Seite auf einer anderen Website diese Oberfläche in einem iframe zeigen, und eine feindliche Seite könnte das für Clickjacking nutzen (du klickst unbemerkt in den versteckten Frame). Schalte die Sperre ein, wenn du die Oberfläche nicht einbettest. Grenzen beim Einbetten: Bei eingeschalteter Anmeldung ist das Session-Cookie `SameSite=Strict` und wird in einem Frame einer anderen Website nicht gesendet, der Frame zeigt dann die Anmeldeseite; eine HTTPS-Seite kann diese einfache HTTP-Oberfläche nicht einbetten (der Browser blockiert gemischte Inhalte).

## Von einem anderen PC aus nutzen

1. Klicke **Allow other PCs (0.0.0.0)**.
2. Setze den Haken bei "I understand that other PCs connect over plain HTTP."
3. Windows blockiert eingehende Verbindungen standardmäßig. Führe den angezeigten Firewall-Befehl einmal in einer PowerShell als Administrator aus (**Copy command** kopiert ihn).
4. Klicke **Save** und starte das Programm neu.
5. Öffne auf dem anderen PC die Adresse, die das Kommandozeilenprogramm beim Start ausgibt. Bei eingeschalteter Anmeldung gibt es stattdessen einen Login-Link pro Adresse aus, und die Windows-App erzeugt einen in [Settings > Access > Token](../token/README.md) ("Login link for another browser").
6. Für Claude auf dem anderen Rechner nimm **Copy claude command** in Settings > Access > Token oder **Show QR code** und scanne den Code mit dem Handy (der Code enthält das Token).

**This PC only (127.0.0.1)** schaltet zurück.

## Gut zu wissen

- Die Verbindung ist einfaches HTTP, ohne Verschlüsselung. Nimm ein vertrauenswürdiges Netz, ein VPN oder einen Reverse-Proxy mit TLS.
- Ein Listener auf `127.0.0.1` beantwortet nur Anfragen an `localhost`, `127.0.0.1` oder `[::1]`.
- Bei ausgeschalteter Web-Anmeldung öffnet sich die Oberfläche nur für den Namen dieses PCs (auch mit eigenem DNS-Suffix), `localhost` und die eigenen IP-Adressen ohne Anmeldung; jeder andere Name zeigt die Anmeldeseite.
- Starte Kommandozeilenprogramm und Windows-App nicht gleichzeitig: Sie benutzen denselben Port.

## Siehe auch

- [MCP nicht erreichbar](../../troubleshooting/mcp-not-reachable/README.md)
- [Status](../../pages/status/README.md)
