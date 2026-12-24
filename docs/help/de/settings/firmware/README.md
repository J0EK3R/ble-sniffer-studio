# Firmware (Dongle aktualisieren)

Die Seite Firmware zeigt, welche Firmware jeder Dongle hat, sucht auf Wunsch bei GitHub nach einer neueren Version, lädt sie herunter, prüft sie und spielt sie auf einen Dongle auf. Nichts passiert von selbst: Das Netzwerk wird nur benutzt, wenn du **Check for updates** oder **Download** drückst (oder einmal beim Start, wenn du das bei **Firmware updates** weiter oben einschaltest), und es wird nichts auf einen Dongle geschrieben, bevor du bestätigt hast.

## Was du tun kannst

1. Klicke **Check for updates**. Die Seite nennt die neueste Version und sagt, ob ein Dongle älter ist. Vorabversionen (Testversionen) erscheinen nur, wenn **Offer pre-releases** bei **Firmware updates** eingeschaltet ist.
2. Klicke **Download** neben einer Version. Die Datei wird geprüft (Prüfsumme, UF2-Aufbau, Family-ID, Adressbereich) und auf diesem Rechner aufbewahrt.
3. Kein Netz? Klicke **Use a local .uf2 file** und wähle eine Datei. Sie bekommt dieselben Prüfungen von Aufbau, Family-ID und Adressbereich; ihre Prüfsumme wird angezeigt, damit du sie mit der des Herausgebers vergleichen kannst.
4. Klicke **Flash...** in der Zeile eines Dongles. Die Seite zeigt, was passieren wird. **Flash now** startet, **Cancel** bricht ab.
5. Braucht der Dongle den Knopf (Firmware älter als 2.2.0, oder der Befehl hat nicht geklappt), bittet dich die Seite, einmal den Knopf am Dongle zu drücken: Die LED wird grün und ein Laufwerk namens UF2BOOT erscheint. Das Programm findet das Laufwerk, kopiert die Datei, wartet auf den Dongle und prüft die neue Version.

6. Ist der Flash vorbei, steht direkt über den Schritten ein hervorgehobenes Ergebnis: grün „Update successful: dongle d2 now runs firmware 2.2.1 (was 2.2.0)“ oder eine rote Meldung mit dem nächsten Schritt. Es bleibt, bis du **Dismiss** klickst oder den nächsten Flash startest. Bei einer lokalen Datei zeigt die Karte die Version, die der Dongle meldet (ein Vergleich mit einer erwarteten Version ist nicht möglich).
7. Ist das Laufwerk weg und der Dongle zeigt etwa 10 s keinen seriellen Port, steht in den Schritten, dass Abziehen und Einstecken jetzt gefahrlos ist. Meldet sich der Dongle nach dem 30-s-Limit doch noch, wird aus der roten Meldung das echte Ergebnis: grün bei der erwarteten Version, sonst eine klare Meldung.

## Was mit deiner Aufnahme passiert

- Eine laufende Aufnahme wird zuerst beendet und gespeichert. Sie wird nicht neu gestartet.
- Die Aufnahme des geflashten Dongles stoppt. Die anderen Dongles nehmen weiter auf.
- Nach dem Flashen bekommt der Dongle seine Einstellungen zurück und nimmt wieder auf, wenn er es vorher tat.
- Der Dongle ist etwa eine Minute lang nicht verfügbar.

## Sicherheit

- Es läuft immer nur ein Firmware-Vorgang und immer nur ein Dongle.
- Das Programm schreibt nur auf ein Laufwerk, dessen `INFO_UF2.TXT` den Bootloader dieses Dongles nennt, und nur, wenn nach deinem Start genau ein solches Laufwerk neu erschienen ist.
- Abbilder sind auf den Anwendungsbereich begrenzt. Der Bootloader des Dongles kann nicht überschrieben werden.

## Wenn etwas schiefgeht

| Meldung | Was zu tun ist |
|---|---|
| Could not reach GitHub | Verbindung prüfen oder eine lokale .uf2-Datei benutzen. |
| The downloaded file does not match the release | Es wurde nichts geschrieben. Noch einmal versuchen. |
| A UF2BOOT drive is already present | Ein anderer Dongle ist im Bootloader: erst beenden oder abziehen. |
| The dongle is in its bootloader, but the UF2BOOT drive is not mounted | Nur Linux ohne Desktop: das UF2BOOT-Laufwerk einbinden (die Headless-Installation macht das mit ihrer Automount-Regel), dann Wiederholen. Ein Knopfdruck ist nicht nötig. |
| The UF2BOOT drive did not appear | Einmal den Knopf am Dongle drücken, USB-Kabel prüfen, erneut flashen. |
| The drive is not the nRF52840 MDK USB Dongle | Andere Boards abziehen und erneut flashen. |
| Copying to the drive failed | Der Dongle ist noch im Bootloader und kann nicht beschädigt werden. Erneut flashen oder die gespeicherte Datei von Hand kopieren. |
| The drive disappeared during the copy | Dongle neu einstecken, Knopf drücken und erneut flashen. |
| The dongle did not come back | Abziehen und neu einstecken. Erscheint stattdessen ein UF2BOOT-Laufwerk, erneut flashen. In einer virtuellen Maschine ist die wahrscheinliche Ursache eine USB-Weiterleitung per Hersteller-/Produkt-ID (der Bootloader nutzt eine andere ID als die Firmware): den Dongle per USB-Port weiterleiten. |
| Der Dongle meldet eine andere Version | Erneut flashen; bleibt es dabei, die Datei von Hand kopieren und den Fehler melden. |

## Gut zu wissen

- Unter Windows erscheint das Laufwerk von selbst. Unter Linux und macOS muss dein Desktop das Laufwerk einbinden; tut er es nicht, liegt die heruntergeladene Datei in dem Ordner, den die Seite zeigt, und kann von Hand kopiert werden.
- Das Firmware-Update ist über MCP und MQTT nicht erreichbar, nur hier.

## Siehe auch

- [Aufnahme](../capture/README.md)
- [Dongles: Verbindung und Dongle-Liste](../dongles/README.md)
- [Dongle wird nicht gefunden / Portname](../../troubleshooting/dongle-not-found/README.md)
