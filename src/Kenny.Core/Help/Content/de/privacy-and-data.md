---
id: privacy-and-data
title: Datenschutz und Datenverarbeitung
summary: Wo deine Dokumente liegen, was deinen Server verlässt und wer was sehen kann.
keywords: datenschutz, daten, sicherheit, cloud, mistral, ki, extern, privat, haushalt, cookies, telemetrie, offline, tracking
---

Kenny läuft auf deinem eigenen Server. Deine Dokumente, ihr Text und deine Angaben werden dort gespeichert, nicht bei einer Firma namens Kenny. Diese Hilfe ist Teil von Kenny; sie funktioniert ohne Internet, stellt keine externen Anfragen und sieht sich deine Dokumente nicht an.

## Was deinen Server verlassen kann

Einige Funktionen nutzen Online-Dienste, je nachdem, wie dein Kenny eingerichtet ist:

- **Scanner.** Kenny spricht mit deinem Scanner in deinem Netzwerk.
- **Texterkennung.** Normalerweise auf deinem Server. Ist die externe Texterkennung aktiviert, kann Kenny ein aufbereitetes PDF an den konfigurierten Dienst senden.
- **Vorschläge und Tags.** Der KI-Dienst erhält den Dokumenttext und relevante Regeln, um Angaben und Tags vorzuschlagen. *Regel testen* sendet Beispieldokumente.
- **Frag Kenny.** Der KI-Dienst erhält deine Frage, das Gespräch für Nachfragen und Text aus relevanten Seiten oder Abschnitten. Dazu kommen Dokumenttitel und -daten, Dokument- und Seiten-IDs sowie Seitenzahlen. Das Gespräch bleibt nur im aktuellen Browsertab und wird nicht in Kennys Archiv gespeichert.
- **Suchindex.** Kenny kann Titel, Datumsangaben, Zusammenfassungen und Seitentexte im Hintergrund an den KI-Dienst senden, um die Suche nach Bedeutung zu verbessern, und beim Suchen deine Suchbegriffe.

Unter **Datenschutz & KI** im Kontomenü siehst du die aktiven Einstellungen und welche Daten die konfigurierten Dienste erhalten können. Beim Öffnen wird kein Anbieter kontaktiert. Kenny kann Einstellungen zur Aufbewahrung oder Trainingsnutzung nicht überprüfen. Ein selbst betriebener Endpunkt kann Anfragen weiterleiten, auch wenn Kenny selbst nicht auf einen anderen Anbieter ausweicht. Die Kosten sind geschätzt; budgetierte Anfragen nutzen das Tageslimit, siehe [Allgemeine Einstellungen](help:general-settings).

## Wer was sehen kann

- Für alles außer der Anmeldeseite ist eine Anmeldung nötig. Das Abmelden beendet die Sitzung.
- Aufträge ohne zugeordnetes Dokument, Scanner, Tags und Einstellungen werden geteilt. Neu abgelegte Scans, Uploads und exakte Paperless-Importe sind standardmäßig *Im Haushalt sichtbar*; der Besitzer kann ein einzelnes neues Dokument ausdrücklich *Privat* anlegen. Administratoren können die privaten Dokumente anderer nicht lesen, aber ein [Export](help:export-import) enthält die Dokumente aller Konten.
- Nur der Besitzer kann die Sichtbarkeit ändern oder ein Dokument in den [Papierkorb](help:delete-and-trash) legen. Die separate Entwicklungsmigration kann nach einer getippten Administratorbestätigung jedes aktuelle Dokument im Haushalt sichtbar machen.

## Dein Browser

Kenny hält Dokumente aus dem Speicher des Browsers heraus. Die installierte App (PWA) speichert nur einige öffentliche Bilder und einen Offline-Hinweis, nie Dokumente, Suchergebnisse oder Kontodaten. Kenny hat kein Tracking und keine Analyse.

## Protokolle

Das Serverprotokoll enthält Zahlen, IDs, Zeiten und Fehlerarten, nie Dokumentinhalte oder Benutzernamen.
