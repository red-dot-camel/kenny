---
id: export-import
title: Export, Import und Sicherung
summary: Ganz Kenny in einer ZIP-Datei speichern und in einem neuen, leeren Kenny wiederherstellen.
keywords: export, import, sicherung, backup, wiederherstellen, zip, umziehen, migrieren, portabel, herunterladen
---

*Einstellungen → Export & Import* ist für Administratoren. Die Seite speichert ein komplettes Kenny in einer ZIP-Datei und stellt es in einem neuen wieder her. Nutze sie für den Umzug auf einen anderen Server oder um eine Kopie jahrelang aufzubewahren.

> Die Datei enthält die **privaten Dokumente aller Konten** und ist **nicht verschlüsselt**. Wer sie hat, kann alles lesen. Bewahre sie auf einem verschlüsselten Datenträger auf und lösche Kopien, die du nicht mehr brauchst.

## Export

Wähle *Alles exportieren*. Kenny arbeitet währenddessen weiter, und du kannst die Seite verlassen. Ist der Export fertig, zeigt die Seite, was er enthält. Wähle *Herunterladen*. Kenny löscht seine eigene Kopie nach einigen Tagen, oder früher mit *Vom Server löschen*.

Die Datei enthält die Originaldokumente, den erkannten Text, Angaben und Tags, Korrekturen, noch nicht abgelegte Scans und Einstellungen. Passwörter sind nicht enthalten.

## Import

1. Richte einen neuen Kenny ein und melde dich als Administrator an, mit demselben Benutzernamen wie zuvor.
2. Öffne *Export & Import*, wähle die Datei und warte auf den Upload. Bricht die Verbindung ab, wähle dieselbe Datei erneut, um fortzusetzen.
3. Kenny prüft die ganze Datei und zeigt, was sie enthält. Noch hat sich nichts geändert.
4. Bestätige mit *Wiederherstellen*. Scanne oder lade nichts hoch, bis es fertig ist.
5. Setze unter *Einstellungen → Konten* neue Passwörter für die anderen Personen.

Ein Import funktioniert nur, solange Kenny noch **leer** ist. Kenny führt einen Export nie mit vorhandenen Dokumenten zusammen und ersetzt sie nie. Die Einstellungen, Tags und gespeicherten Recherche-Ansichten der Datei ersetzen die im neuen Kenny.

## Keine Serversicherung

Ein Export ist keine Sicherung des Servers selbst mit seinen Schlüsseln und Passwörtern. Wer deinen Server betreibt, sollte ihn getrennt sichern. Bewahre beides auf.

Die schreibgeschützte [Archivintegritätsprüfung für Administratoren](help:maintenance) vergleicht die aktuellen Datensätze mit Dateien in Kennys Datenordnern. Sie prüft keine Sicherung und beweist nicht, dass sie wiederhergestellt werden kann. Eine Wiederherstellung muss separat geprobt werden.
