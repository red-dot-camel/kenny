---
id: scanner-settings
title: Scannereinstellungen
summary: Netzwerkscanner hinzufügen, prüfen und entfernen.
keywords: scanner, scanner hinzufügen, ip-adresse, port, https, escl, airscan, preset, glasplatte, einzug, duplex
---

Kenny scannt mit Netzwerkscannern, die AirScan (eSCL) unterstützen. Alle, die Kenny nutzen, teilen dieselbe Scannerliste.

## Scanner hinzufügen

1. Wähle *Scanner hinzufügen* und gib ihm einen Namen.
2. Gib die IP-Adresse des Scanners ein, ohne `http://` und ohne Port. Trage den Port nur ein, wenn dein Scanner nicht den Standardport nutzt.
3. Aktiviere *HTTPS verwenden* nur, wenn der Scanner ein vertrauenswürdiges Zertifikat hat.
4. Lass *Scannermodul* für den Standardweg auf *Direktes eSCL*. Wähle *SANE AirScan*, um das im Kenny-Image enthaltene ausgereifte Scannerprogramm zu verwenden.
5. Bei SANE AirScan kannst du den SANE-Gerätenamen leer lassen, damit er aus der eSCL-Adresse abgeleitet wird, oder den genauen Namen aus `scanimage -L` eingeben.
6. Wähle *Scanner prüfen*. Findet Kenny ihn, werden die unterstützten Einzüge (Glasplatte, einseitiger Einzug, beidseitiger Einzug) aufgelistet. Speichere dann.

Die angezeigten Fähigkeiten stammen von der letzten Prüfung; sie sind nicht der aktuelle Status. Wähle *Bearbeiten* und prüfe erneut, um sie zu aktualisieren.

## Ändern oder entfernen

*Bearbeiten* ändert einen Scanner; *Entfernen* löscht ihn nach einer Rückfrage aus der Liste. Ein Scanner lässt sich nicht umbenennen, verschieben oder entfernen, solange ein unfertiger Scan auf ihn verweist. Schließe diesen Scan zuerst ab oder verwirf ihn.

Bearbeiten zwei Personen gleichzeitig die Liste, wird die spätere Speicherung abgelehnt, damit nichts verloren geht.

## Tipps

- Gib dem Scanner in deinem Router eine feste Adresse, damit sie sich nicht ändert.
- Kann Kenny einen Scanner nicht erreichen, siehe [Fehlerbehebung](help:troubleshooting).
- Zum Scannen gehe zur *Startseite*; siehe [Scannen und Hochladen](help:scan-and-upload).
