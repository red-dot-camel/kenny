---
id: processing-and-ocr
title: Verarbeitung und OCR
summary: Was Kenny nach einem Scan oder Upload automatisch tut und was OCR bedeutet.
keywords: ocr, texterkennung, tesseract, mistral, ki, verbesserung, ausrichten, leerseite, analyse, vorschlag
---

Nach einem Scan oder Upload arbeitet Kenny das Dokument Schritt für Schritt ab. Du musst nichts tun und kannst die Seite schließen: Der Auftrag läuft weiter, auch nach einem Neustart von Kenny.

## Was passiert

1. **Seiten verbessern.** Kenny richtet leicht schiefe Seiten gerade und verbessert den Kontrast. Leere Seiten eines beidseitigen Scans werden weggelassen und in der Prüfung durchgestrichen gezeigt. Kenny schneidet Seiten nie automatisch zu, und die Original-Scans bleiben erhalten.
2. **Text lesen (OCR).** *OCR* macht aus dem Bild einer Seite durchsuchbaren Text. Kenny erledigt das mit Tesseract auf deinem eigenen Server. Ein hochgeladenes PDF mit brauchbarer Textebene behält diese.
3. **Angaben vorschlagen.** Kenny schlägt Titel, Zusammenfassung, Datum, Korrespondent, Dokumenttyp und Tags vor und prüft jeden Vorschlag am Text. Zweifelhafte Vorschläge werden zurückgehalten und dir gezeigt.

Es wird immer nur ein Auftrag verarbeitet. Die anderen warten und starten von selbst. Während die
KI arbeitet, zeigt die Auftragsseite, ob Kenny Metadaten oder Tag-Regeln vorbereitet, auf die KI
wartet, eine Antwort prüft oder nach einem vorübergehenden Problem erneut versucht. Dieser Status
enthält keinen Dokumenttext.

## Optionale Online-Dienste

Je nach Einrichtung deines Kenny kann ein KI-Dienst den Text lesen, um die Angaben vorzuschlagen, und auch für die Texterkennung genutzt werden. Ist er nicht verfügbar, kannst du die Angaben von Hand ausfüllen. Ein auf der Auftragsseite angezeigter erneuter Versuch läuft automatisch; du musst nichts tun. Geschätzte Kosten siehst du unter *KI-Nutzung & Limits*, und ein Tageslimit schützt vor Überraschungen; siehe [Allgemeine Einstellungen](help:general-settings). Was wohin gesendet wird, steht unter [Datenschutz und Datenverarbeitung](help:privacy-and-data).

## Wenn es nicht klappt

Ein Auftrag, der nicht verarbeitet werden kann, wird als *Fehlgeschlagen* markiert und erscheint unter *Aufmerksamkeit nötig*. Wähle *Erneut verarbeiten* oder *Verwerfen*; siehe [Posteingang und Aufmerksamkeit](help:inbox-and-attention). Ist der Auftrag fertig, [prüfe ihn](help:review-documents).
