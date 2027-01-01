---
id: maintenance
title: Archivwartung
summary: Kennys Vorschläge zum Aufräumen des Archivs Schritt für Schritt abarbeiten.
keywords: aufräumen, duplikate, korrespondenten, fehlendes feld, schwache texterkennung, sitzung, vorschläge, korrigieren
---

Bei aktivierter KI findest du unter *Recherche → Archivvorschläge prüfen* Unstimmigkeiten in abgelegten Dokumenten und kannst sie in kleinen Sitzungen beheben.

## So läuft eine Sitzung

1. Wähle *Vorschläge ansehen*. Kenny betrachtet nur Dokumente, die dein Konto sehen darf, und ordnet die Funde nach Wichtigkeit. Noch ändert sich nichts.
2. Entscheide einen Vorschlag nach dem anderen. Du siehst eine Vorschau, was sich genau ändern würde.
3. *Korrekturen bestätigen* wendet die Änderung an. *Überspringen* lässt alles, wie es ist. *Datensätze getrennt halten* sagt Kenny, dass zwei ähnliche Datensätze wirklich verschieden sind.
4. Am Ende listet ein Bericht die Datensätze auf, die geändert wurden.

Mit *Sitzung stoppen* kannst du jederzeit aufhören und später weitermachen; frühere Entscheidungen bleiben erhalten und werden nicht noch einmal gefragt.

## Wonach Kenny sucht

- **Doppelte Originale:** Dieselbe Datei wurde mehrfach abgelegt.
- **Uneinheitliche Korrespondenten:** Derselbe Absender ist unterschiedlich geschrieben.
- **Fehlendes typisiertes Feld:** Ein Feld, das ähnliche Dokumente haben, etwa ein Betrag.
- **Schwache Texterkennung:** Der erkannte Text einer Seite ist größtenteils unlesbar.

## Korrespondenten bereinigen

Administratoren können *Korrespondenten bereinigen* unabhängig von einer normalen Wartungssitzung öffnen. Kenny zeigt jeweils ein mögliches Duplikatpaar, die Dokumentzahlen, eine Vorschau und den Grund des Vorschlags. Ähnliche Schreibweise ist nur ein Vorschlag: Zusammenführungen erfolgen nie automatisch.

Identitäten auswählen, die kanonische Identität bestimmen und den Anzeigenamen bearbeiten. Beim Bestätigen werden die ausgewählten Dokumente in einem Vorgang neu zugeordnet; alle bisherigen Schreibweisen bleiben als durchsuchbare Aliase erhalten. *Getrennt halten* wird gemerkt, *Überspringen* verlässt nur den aktuellen Vorschlag. Letzte Zusammenführungen können rückgängig gemacht werden, sofern sich danach weder Korrespondent noch betroffene Dokumente geändert haben.

Im manuellen Bereich nach Namen oder Alias suchen, beliebige Identitäten auswählen, einen einzelnen Korrespondenten umbenennen oder mehrere zusammenführen. Eine Getrennt-Entscheidung kann zurückgesetzt werden, damit das Paar wieder vorgeschlagen wird.

## Archivintegrität prüfen

Administratoren können auf dieser Seite *Archivintegrität prüfen* starten. Kenny vergleicht Dokumentverweise mit gespeicherten Dateien und deren SHA-256-Prüfsummen, prüft die gespeicherte Seitenzahl von Aufträgen und meldet Originaldateien oder Auftragsordner ohne aktuellen Eintrag. Die Prüfung ist schreibgeschützt: Sie repariert, übernimmt oder löscht nichts. Ein ausstehender Seitenschreibvorgang wird als ungeprüft angezeigt, nicht als Schaden.

Während der Prüfung pausiert Kennys übrige Arbeit. Das Ergebnis *Beschäftigt* bedeutet, dass keine Prüfung ausgeführt wurde. Eine NAS-Sicherung wird nicht geprüft; siehe [Export, Import und Sicherung](help:export-import).

## Gut zu wissen

- Nur Dokumente im angesehenen Umfang können geändert werden. Hat sich ein Dokument nach der Vorschau geändert, bittet Kenny dich, es neu zu laden, bevor du weitermachst.
- Enthält ein gespeicherter Vorschlag ein Dokument, das du nicht mehr sehen darfst oder das im Papierkorb liegt, blendet Kenny Details und Umfang aus. Nicht verfügbare, noch offene Vorschläge können nur mit *Nicht verfügbare Vorschläge überspringen* übersprungen werden. Wurde eine bereits bestätigte Änderung unterbrochen, als der Zugriff verloren ging, setzt Kenny diese Sitzung nicht fort.
- Änderungen werden wie eine normale Korrektur geschrieben und erscheinen im Korrekturverlauf des Dokuments.
