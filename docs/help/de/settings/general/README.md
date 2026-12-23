# Allgemein: Dateien und Speichern

Unter **General** findest du das Farbschema, die Dateien der Anwendung und das Logging.

## Dateien

Die Seite **Files** zeigt, welche Konfigurationsdatei benutzt wird und warum, dazu das Datenverzeichnis (Token, Schlüssel, Geheimnisse), die Token-Datei und den Aufnahmeordner, jeweils mit vollem Pfad. In der Windows-App öffnet der Ordner-Knopf neben einem Pfad den Windows-Explorer an dieser Stelle (eine Datei wird in ihrem Ordner markiert); im Browser kopiert ein Kopieren-Knopf stattdessen den Pfad.

## So funktioniert das Speichern

- Änderungen sammeln sich in einem Entwurf. Erst wenn du unten in der Leiste auf **Save** drückst, wird geschrieben; **Discard** verwirft alle Änderungen.
- Save prüft alle Werte mit denselben Regeln wie der Programmstart. Ist einer falsch, wird nichts geschrieben und du wirst zu dieser Einstellung geführt.
- Die alte Konfigurationsdatei bleibt als `.bak` erhalten. Kommentare einer von Hand geschriebenen Datei bleiben nicht erhalten; das Original wird einmal als `.orig` kopiert.
- Geheimnisse (Token, MQTT-Passwort) werden nie in die Konfigurationsdatei geschrieben.

## Siehe auch

- [Settings: Überblick](../../pages/settings/README.md)
- [Erscheinungsbild](../appearance/README.md)
- [Logging](../logging/README.md)
