---
id: watched-folder
title: Überwachter Ordner
summary: PDFs von Scanner oder Computer über einen geteilten Netzwerkordner in Kenny aufnehmen.
keywords: überwachter ordner, netzwerkordner, nas, smb, scan in ordner, pdf, aufnahme
---

Der überwachte Ordner ist eine optionale Aufnahme für Geräte ohne AirScan. Die Serververwaltung bindet einen Netzwerkordner in Kenny ein; der Browser kann ihn nicht konfigurieren.

## Dokument hinzufügen

Speichere ein PDF pro Dokument. Dateien in einem Unterordner mit dem Namen eines Kenny-Kontos werden diesem Konto zugeordnet. Eine Datei direkt im Hauptordner verwendet das eingerichtete Standardkonto.

Kenny wartet, bis sich eine Datei nicht mehr ändert. Danach wandert sie über `.processing` nach `processed`; abgelehnte Dateien bleiben in `failed`. Verborgene und temporäre Dateien werden ignoriert.

## Prüfen

Jedes PDF gelangt in den normalen *Eingang* und muss vor der Ablage weiterhin von einer Person geprüft werden. Eine Datei in der Freigabe wird nicht automatisch abgelegt.

Der Status zeigt nur Anzahlen und den letzten Prüfzeitpunkt, keine Dateinamen. Ist der Ordner nicht verfügbar, prüfe Einbindung und Berechtigungen oder wende dich an die Serververwaltung.
