---
id: general-settings
title: Allgemeine Einstellungen
summary: Datumsformat, tägliches KI-Limit, Aufbewahrung leerer Aufträge und Dauer der Anmeldung.
keywords: einstellungen, datumsformat, zeitformat, limit, budget, kosten, nutzung, aufbewahrung, sitzung, standard, version, über kenny
---

Die *Einstellungen* (im Kontomenü) bündeln alles, was du ändern kannst, während Kenny läuft. Änderungen gelten sofort, für alle, die diesen Kenny nutzen.

## Allgemein

- **Datums- und Zeitformat** bestimmen, wie Datumsangaben erscheinen. Ein Live-Beispiel zeigt das Ergebnis.
- **Aufgegebene leere Aufträge behalten** legt fest, wie lange unberührte, leere Aufträge im Posteingang bleiben. Gescannte Seiten und gespeicherte Entwürfe verfallen nie.
- **Angemeldet bleiben** legt fest, für wie viele Tage nach deinem letzten Besuch du angemeldet bleibst.

Jede Einstellung zeigt, ob sie auf dem Standard steht. Mit *Standard verwenden* kehrst du dorthin zurück. Ein auf dem Standard belassener Wert folgt der Konfiguration des Servers; ein von dir gespeicherter Wert hat Vorrang.

## Weitere Einstellungsseiten

Unter *Archiveinrichtung* findest du [Scanner](help:scanner-settings), [Tags](help:tags) und [Archivkontext](help:archive-context). Unter *Verwaltung* können Administratoren [Konten verwalten](help:accounts-and-administration), [exportieren und importieren](help:export-import), [den Papierkorb leeren](help:empty-trash) und [Entwicklungswerkzeuge](help:development-tools) öffnen. Deinen eigenen Namen, deine Sprache und dein Passwort änderst du unter *Mein Konto*.

## Über Kenny

*Über Kenny* zeigt, wann diese Version gebaut wurde und welche genaue Version läuft, was nützlich ist, wenn du um Hilfe bittest.

## Hier nicht änderbar

Serveradressen, Dateiorte und die Richtlinie für Online-Texterkennung legt fest, wer den Server betreibt.

## KI-Einstellungen

Öffne **Datenschutz & KI** im Kontomenü. **KI-Nutzung & Limits** zeigt die geschätzten Kosten für heute. Dort kannst du auch das Tageslimit ändern. Eine budgetierte Anfrage, die das Limit überschreiten würde, wird nicht gesendet.

Die **Übersicht** zeigt, welche KI und Texterkennung aktiv sind und wohin deine Daten gehen können. **Anbieter** vergleicht die Möglichkeiten; eine Karte auszuwählen erklärt sie nur. Administratoren können die **geführte Einrichtung** jederzeit starten; Kenny schlägt sie vor, solange keine KI-Wahl gespeichert ist: ein kurzer Comic, dann auswählen, verstehen, einrichten, prüfen und bestätigen. Das Öffnen ändert nichts.

Administratoren können **Mistral**, **Lokales Modell** oder **Keine KI** wählen und die Änderung vor der Bestätigung prüfen. Ohne KI bleiben lokale Texterkennung und Volltextsuche verfügbar; die Dokumentangaben gibst du selbst ein. Bereits gesendete Anfragen können noch abgeschlossen werden. Für Mistral kannst du einen API-Schlüssel hinterlegen oder ersetzen. Lass das Feld leer, um den gespeicherten Schlüssel oder die konfigurierte Schlüsseldatei zu nutzen. Kenny zeigt den gespeicherten Schlüssel nie an.

Für **Lokales Modell** gibst du die URL und Modell-ID des OpenAI-kompatiblen Servers ein. Nutze eine private oder Loopback-IP-Adresse und den Pfad `/v1/`. Kenny verbindet sich von seinem eigenen Server oder Container aus, nicht von deinem Browser. Cloud-Embeddings sind aus. Wenn der lokale Server ausfällt, wechselt Kenny nicht zu einem Cloud-Modell. Separat aktivierte Online-Texterkennung bleibt eingeschaltet.

*Servermodus verwenden* übernimmt den Modus des Servers, ohne den Schlüssel oder die Einstellungen für das lokale Modell zu entfernen. Kenny blockiert eine Änderung, die externe Texterkennung nebenbei aktivieren würde. Portable Exporte enthalten weder diese Verbindungsdaten noch den KI-Modus.

Wähle nach dem Speichern *Verbindung prüfen*, um den Chat mit dem aktiven Modell und Schlüssel zu testen. Die Übersicht im selben Tab zeigt das Ergebnis und ob sich die Einstellungen seitdem geändert haben. Kenny sendet eine kurze Testnachricht, keinen Dokumenttext. Beim Online-Anbieter können im Rahmen des Tageslimits Kosten entstehen.
