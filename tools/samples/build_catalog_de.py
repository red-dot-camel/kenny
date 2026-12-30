#!/usr/bin/env python3
"""Builds docs/assets/samples/de/catalog.json from the German test corpus in the same folder.

Metadata that Kenny would otherwise get from OCR and the AI service is derived from Sollwerte.csv and the page text.
Run extract_text.py first and pass its output:

    build_catalog_de.py <samples-folder> <text.json>

The text file maps PDF file names to pages; only the base name of each key is used.

Archive metadata stays German, so the field names are the ones of the archive context (docs/context.example.json).
"""
import csv
import json
import re
import sys
from datetime import date, timedelta
from pathlib import Path

MONTHS = ["Januar", "Februar", "März", "April", "Mai", "Juni", "Juli", "August", "September", "Oktober", "November", "Dezember"]
BILLING = {"Rechnung", "Zahlungserinnerung", "Stromabrechnung", "Wasserabrechnung", "Wärmeabrechnung"}
VENDOR_TAGS = {
    "Radwerk Föhrenau": ["Einkäufe & Garantien", "Fahrzeuge"],
    "Lichtatelier Süd": ["Einkäufe & Garantien", "Wohnen"],
    "Bürobedarf Fink": ["Einkäufe & Garantien", "Arbeit"],
    "Gartenmarkt Hecke": ["Einkäufe & Garantien", "Wohnen"],
    "Klanghaus Bogen": ["Einkäufe & Garantien"],
    "Netzwerkhaus Ost": ["Internet & Telefon"],
    "Nordlicht Foto": ["Einkäufe & Garantien"],
    "Werkzeug Huber": ["Handwerker & Reparaturen", "Einkäufe & Garantien"],
}
TYPE_TAGS = {
    "Abholbenachrichtigung": ["Abos & Mitgliedschaften"],
    "Anmeldung": ["Schule & Ausbildung"],
    "Beitragsmitteilung": ["Versicherung"],
    "Bestellformular": ["Einkäufe & Garantien"],
    "Buchungsbestätigung": ["Reisen"],
    "Eintrittskarte": ["Familie & Kinder"],
    "Elternbrief": ["Familie & Kinder", "Schule & Ausbildung"],
    "Fahrtenbuch": ["Fahrzeuge"],
    "Handwerkerankündigung": ["Wohnen", "Handwerker & Reparaturen"],
    "Inventarliste": ["Wohnen"],
    "Kassenbon": ["Einkäufe & Garantien"],
    "Kontoauszug": ["Bank & Geldanlage"],
    "Kursanmeldung": ["Schule & Ausbildung"],
    "Kündigungsbestätigung": ["Abos & Mitgliedschaften"],
    "Rücksendeformular": ["Einkäufe & Garantien"],
    "Sitzungsprotokoll": ["Wohnen"],
    "Stromabrechnung": ["Energie & Versorgung", "Wohnen"],
    "Wasserabrechnung": ["Energie & Versorgung", "Wohnen"],
    "Wärmeabrechnung": ["Energie & Versorgung", "Wohnen"],
    "Teilnahmebescheinigung": ["Schule & Ausbildung"],
    "Terminbestätigung": ["Gesundheit"],
    "Vereinszeitung": ["Abos & Mitgliedschaften"],
    "Übergabeprotokoll": ["Wohnen"],
}
def parse_date(value: str) -> date:
    day, month, year = value.split(".")
    return date(int(year), int(month), int(day))


def parse_amount(value: str) -> float:
    return float(value.replace(".", "").replace(",", "."))


def long_date(value: date) -> str:
    return f"{value.day}. {MONTHS[value.month - 1]} {value.year}"


def euro(value: float) -> str:
    return f"{value:,.2f}".replace(",", "X").replace(".", ",").replace("X", ".") + " €"


def due_date(kind: str, text: str, when: date):
    """The last 'bis zum' date, kept only when it is plausibly a payment deadline."""
    if kind not in {"Rechnung", "Zahlungserinnerung"}:
        return None
    found = re.findall(r"bis zum (\d\d\.\d\d\.\d{4})", re.sub(r"\s+", " ", text))
    for candidate in reversed(found):
        try:
            result = parse_date(candidate)
        except ValueError:
            continue
        if timedelta(0) <= result - when <= timedelta(days=60):
            return result
    return None


def tags(row) -> list[str]:
    kind = row["Dokumenttyp"]
    if kind in TYPE_TAGS:
        return TYPE_TAGS[kind]
    return VENDOR_TAGS.get(row["Absender"], ["Einkäufe & Garantien"])


def summary(row, when: date, amount, due, chain):
    kind, sender, recipient = row["Dokumenttyp"], row["Absender"], row["Empfänger"]
    text = f"{kind} von {sender}"
    if recipient:
        text += f" an {recipient}"
    text += f" vom {long_date(when)}"
    if row["Suchbegriff"]:
        text += f" zum Thema {row['Suchbegriff']}"
    text += "."
    if amount is not None:
        text += f" {row['Bedeutung'] or 'Betrag'}: {euro(amount)}."
    if due is not None:
        text += f" Zahlbar bis {long_date(due)}."
    if chain:
        text += f" Gehört zum Vorgang {chain}."
    return text


def main() -> None:
    root, texts_path = Path(sys.argv[1]), Path(sys.argv[2])
    texts = {Path(key).name: pages for key, pages in json.loads(texts_path.read_text(encoding="utf-8")).items()}
    rows = list(csv.DictReader((root / "de" / "Sollwerte.csv").open(encoding="utf-8-sig"), delimiter=";"))
    documents = []
    for row in rows:
        file = row["Datei"]
        pages = texts[file]
        assert len(pages) == int(row["Seiten"]), file
        when = parse_date(row["Datum"])
        text = "\n".join(page["text"] for page in pages)
        amount = parse_amount(row["Betrag in EUR"]) if row["Betrag in EUR"] else None
        due = due_date(row["Dokumenttyp"], text, when)
        billing = row["Dokumenttyp"] in BILLING
        fields = []
        number = row["Referenz"]
        if row["Dokumenttyp"] == "Zahlungserinnerung":
            # A reminder names the invoice it is about, not its own number.
            found = re.search(r"Rechnung\s+(RE-[\w-]+)", text)
            number = found.group(1) if found else ""
        if billing and number:
            fields.append({"name": "Rechnungsnummer", "kind": "Text", "text": number})
        if billing and amount is not None:
            fields.append({"name": "Rechnungsbetrag", "kind": "Money", "number": amount, "currency": "EUR"})
        if due is not None:
            fields.append({"name": "Fälligkeit", "kind": "Date", "date": due.isoformat()})
        if row["Suchbegriff"]:
            fields.append({"name": "Produkt / Gegenstand", "kind": "Text", "text": row["Suchbegriff"]})
        title = row["Dokumenttyp"]
        if row["Suchbegriff"]:
            title += f" – {row['Suchbegriff']}"
        title += f" – {MONTHS[when.month - 1]} {when.year}"
        documents.append({
            "file": file,
            "title": title,
            "summary": summary(row, when, amount, due, row["Vorgang"]),
            "date": when.isoformat(),
            "correspondent": row["Absender"],
            "type": row["Dokumenttyp"],
            "tags": tags(row),
            "fields": fields,
            "pages": pages,
        })
    catalog = {"language": "de", "label": "Deutsch", "documents": documents}
    (root / "de" / "catalog.json").write_text(json.dumps(catalog, ensure_ascii=False, indent=1) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
