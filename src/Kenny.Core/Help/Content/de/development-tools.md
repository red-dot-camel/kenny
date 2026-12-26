---
id: development-tools
title: Entwicklungswerkzeuge (Administratoren)
summary: Aus einem Entwicklungs-Paperless importieren, Sichtbarkeit erweitern und alle Dokumente zurücksetzen. Das Zurücksetzen ist unumkehrbar.
keywords: entwicklung, zurücksetzen, alles löschen, paperless, import, administrator, sichtbarkeit
---

*Einstellungen → Entwicklung* ist für Administratoren und zum Ausprobieren von Kenny. Trotz des Namens ist die Seite auf jedem Kenny verfügbar.

> **Das Zurücksetzen löscht alle Dokumente, Aufträge, Einstellungen, Tags, den Verlauf und gespeicherte Dateien dieses Kenny. Das lässt sich nicht rückgängig machen.** Konten bleiben erhalten. Nutze es nicht bei einem Archiv, das du noch brauchst.

## Dokumente im Haushalt sichtbar machen

Neben dem Zurücksetzen können Administratoren **jedes aktuelle Dokument** einschließlich Papierkorb nach Eingabe von `HOUSEHOLD VISIBLE` im Haushalt sichtbar machen. Diese administrative Migration ändert nur die Sichtbarkeit und meldet die Anzahl geänderter Dokumente. Eigentum, Metadaten, Dateien und OCR-Text bleiben gleich. Für jedes geänderte Dokument bleibt ein Protokolleintrag erhalten. Vor der bestätigten Aktion ist das kein Weg, private Dokumente zu lesen.

## Dokumente zurücksetzen

Erstelle zuerst einen [Export](help:export-import), falls du die Daten noch brauchen könntest. Warte, bis laufende Arbeit beendet ist, tippe dann die auf der Seite genannte Bestätigung und wähle die Löschen-Schaltfläche. Kenny beginnt neu mit seinen Standard-Tags in deiner Sprache. Die heutigen Ausgaben zählen weiter zum Tageslimit.

Schlägt ein Zurücksetzen fehl, füge keine Daten hinzu, bevor du es erfolgreich wiederholt hast; die Instanz kann halb leer sein.

## Paperless-Import

Nur für die Entwicklung. Er liest einen vorbereiteten Paperless-Export, prüft, dass Export und Paperless übereinstimmen, und legt die Dokumente in deinem Konto ab. Ein Import kann pausieren und mit demselben Modus fortgesetzt werden. Ein Modus erzeugt die Angaben für jedes Dokument mit dem KI-Dienst neu, was Geld kosten und Stunden dauern kann; das Tageslimit gilt weiterhin.
