---
id: archive-context
title: Archivkontext
summary: Das Vokabular und die Regeln, mit denen Kenny deine Dokumente versteht, als ein Text bearbeitet.
keywords: kontext, vokabular, regeln, korrespondenten, dokumenttypen, felder, json, omnom, fortgeschritten
---

Der *Archivkontext* beschreibt Kenny deinen Haushalt: die Personen, Korrespondenten, Dokumenttypen und eigenen Felder deines Archivs sowie die Regeln, sie auszufüllen. Kenny nutzt ihn, wenn er Angaben vorschlägt und prüft.

Dies ist eine Seite für Fortgeschrittene. Sie zeigt den vollständigen Kontext als einen Text (JSON), kompatibel mit OmNom. Die meisten müssen ihn nie bearbeiten. Für Tags gibt es eine einfachere Seite: [Tags](help:tags).

## Speichern und exportieren

*Speichern und exportieren* prüft zuerst den ganzen Text. Nur wenn er gültig ist, wird Kenny:

- das neue Vokabular sofort verwenden und
- eine Kopie für OmNom schreiben.

Wird ein entfernter Dokumenttyp oder ein entferntes Feld noch von einem Dokument benutzt oder lässt sich der Exportort nicht beschreiben, wird nichts gespeichert, und die Seite sagt dir den Grund.

## Gut zu wissen

- Der erste Start importiert den Kontext einmal. Danach ist die Kopie in Kenny maßgeblich; eine Änderung der Datei auf dem Server hat keine Wirkung.
- Alle, die diesen Kenny nutzen, teilen den Kontext.
- Der Kontext enthält Namen und Nummern deines Haushalts. Halte ihn privat; er wird nie ins Protokoll geschrieben.
- Bereits abgelegte Dokumente werden durch einen neuen Kontext nicht verändert. Prüfungen in der Dokumentprüfung nutzen jedes Mal den aktuellen Kontext.
