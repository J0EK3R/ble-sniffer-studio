# Settings (Überblick)

Settings hat links einen Baum mit Themen und rechts die Einstellungen des gewählten Themas, wie die Optionen von Visual Studio. Alles, was du in der Konfigurationsdatei schreiben kannst, kannst du auch hier einstellen.

## Der Baum

Klicke ein Thema an, dann siehst du seine Einstellungen. Ein Thema mit Unterthemen zeigt alle Einstellungen darunter, gruppiert unter den Namen der Unterthemen. Die fünf Hauptthemen:

- **General**: [Dateien und Speichern](../../settings/general/README.md), [Erscheinungsbild (hell / dunkel / System)](../../settings/appearance/README.md), [Logging](../../settings/logging/README.md)
- **Dongles**: [Verbindung und Liste der Dongles (mehrere Dongles)](../../settings/dongles/README.md), [Firmware (Dongle aktualisieren)](../../settings/firmware/README.md)
- **Capture**: [Aufnahmeordner, Puffer und Duplikate](../../settings/capture/README.md), [Protokoll-Dekodierung](../../settings/dissection/README.md)
- **Access**: [MCP-Server und Web-Oberfläche, LAN-Zugriff](../../settings/listener/README.md), [Zugriffstoken](../../settings/token/README.md)
- **MQTT**: [Broker und Topics](../../settings/mqtt/README.md), [Home Assistant (Erkennung und Steuerung)](../../settings/home-assistant/README.md)

Jedes Thema hat eine eigene Adresse, zum Beispiel `/settings/mqtt/broker`, du kannst also ein Lesezeichen setzen. Mit der Tastatur: Pfeil hoch und runter gehen durch den Baum, Pfeil rechts und links öffnen und schließen ein Thema, Pos1 und Ende springen zum ersten und letzten Thema, Eingabe wählt aus. In einem schmalen Fenster steckt der Baum hinter dem Knopf **Topics**.

## Suche und Filter

Das Suchfeld über dem Baum filtert beim Tippen. Es sucht im Namen, in der Erklärung, im Schlüssel aus der Konfigurationsdatei (zum Beispiel `mqtt.port`), im Namen des Themas und im aktuellen Wert, nie in Passwörtern oder Token. Der Baum zeigt dann nur Themen mit Treffern, die rechte Seite listet alle passenden Einstellungen aller Themen, jedes Thema unter seiner eigenen Überschrift (seltene Einstellungen unter **Advanced** werden auch gefunden), und die Treffer sind hervorgehoben. Klicke ein Thema im Baum an, um die Liste auf dieses Thema zu beschränken; wenn du weitertippst, siehst du wieder alle Treffer. Eine Zeile sagt, wie viele Einstellungen gefunden wurden. **Esc** oder der Löschen-Knopf beendet die Suche und bringt das Thema zurück, das vorher offen war. **Only changed from default** zeigt nur Einstellungen, die vom Standard abweichen.

## Speichern

- Du kannst Einstellungen in mehreren Themen ändern. Geschrieben wird erst, wenn du unten in der Leiste auf **Save** drückst; sie sagt zum Beispiel "3 changes, restart needed". **Discard** verwirft alle Änderungen. Eine kleine Zahl an einem Thema zeigt, wie viele Änderungen darin stecken.
- Jede Einstellung sagt, wann eine Änderung wirkt: Einstellungen, die einen Neustart brauchen, tragen die Marke **needs a restart**, alle anderen wirken sofort.
- Ein Wert, der über die Kommandozeile oder die Umgebung gesetzt ist, erscheint ausgegraut mit dem Hinweis "set by command line or environment". Ändere ihn dort, denn Speichern in der Datei könnte ihn nicht ändern.
- **Save** prüft alle Werte mit denselben Regeln wie der Programmstart und schreibt die Konfigurationsdatei dann einmal. Die alte Datei bleibt als `.bak` erhalten. Ist ein Wert falsch, wird nichts geschrieben und du wirst zu dieser Einstellung geführt; eine laufende Suche wird vorher gelöscht, damit die Einstellung sichtbar ist.
- Verlässt du Settings mit ungespeicherten Änderungen, wirst du gefragt, ob du speichern, verwerfen oder bleiben willst.
- Während des Speicherns lassen sich die Einstellungen nicht ändern.
- Geheimnisse (Token, MQTT-Passwort) werden nie in die Konfigurationsdatei geschrieben.

## Statuspunkte

Neben **Dongles** und **MQTT** (und ihren Unterthemen) zeigt eine kleine Marke den Zustand: alle Dongles verbunden / MQTT verbunden, teilweise verbunden oder nicht verbunden. Der Zustand steht auch als Text für Screenreader und als Tooltip da.

## Pfade

Jeder Pfad hat einen Knopf. In der Windows-App öffnet der Ordner-Knopf den Windows-Explorer an dieser Stelle (eine Datei wird in ihrem Ordner markiert); bearbeitbare Pfade haben außerdem **Choose...** mit dem Datei- oder Ordnerdialog von Windows. Im Browser kopiert ein Kopieren-Knopf den Pfad.

## Siehe auch

- [Hilfe: Start und Überblick](../../index/README.md)
