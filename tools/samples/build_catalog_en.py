#!/usr/bin/env python3
"""Builds docs/assets/samples/en/catalog.json from the English demo corpus in the same folder.

Metadata that Kenny would otherwise get from OCR and the AI service is derived from the corpus manifest and the page text,
so that adding the sample set needs neither. Run extract_text.py first and pass its output:

    build_catalog_en.py <samples-folder> <text.json>

The text file maps PDF file names to pages; only the base name of each key is used.

Amounts are only kept when the numbers on the page agree with each other, because scanned pages contain OCR errors.
"""
import csv
import json
import re
import sys
from datetime import date, timedelta
from pathlib import Path

TAGS = {
    "invoice": ["Home", "Repairs & maintenance"],
    "receipt": ["Purchases & warranties"],
    "utility": ["Energy & utilities", "Home"],
    "water": ["Energy & utilities", "Home"],
    "bank_statement": ["Bank & investments"],
    "insurance": ["Insurance", "Home"],
    "medical": ["Health"],
    "dental": ["Health"],
    "prescription": ["Health"],
    "employment": ["Work"],
    "payslip": ["Work"],
    "tax": ["Taxes"],
    "tenancy": ["Home"],
    "rent": ["Home"],
    "council": ["Authorities", "Home"],
    "education": ["School & education"],
    "travel": ["Travel"],
    "hotel": ["Travel"],
    "vehicle": ["Vehicles", "Repairs & maintenance"],
    "warranty": ["Purchases & warranties"],
    "subscription": ["Subscriptions & memberships"],
    "delivery": ["Purchases & warranties"],
    "membership": ["Subscriptions & memberships"],
    "meeting": ["Home"],
    "quotation": ["Repairs & maintenance", "Home"],
}
SUBJECT = {
    "invoice": "Home services", "receipt": "Household purchases", "utility": "Electricity", "water": "Water and wastewater",
    "bank_statement": "Current account", "insurance": "Home insurance", "medical": "Routine consultation",
    "dental": "Dental treatment", "prescription": "Medication collection", "employment": "Employment",
    "payslip": "Salary", "tax": "Year-end summary", "tenancy": "Tenancy", "rent": "Rent",
    "council": "Council services", "education": "Course", "travel": "Rail journey", "hotel": "Hotel stay",
    "vehicle": "Vehicle service", "warranty": "Appliance warranty", "subscription": "Subscription renewal",
    "delivery": "Delivery", "membership": "Community club membership", "meeting": "Residents association",
    "quotation": "Proposed work",
}
# Categories whose page has a line-item table with subtotal, tax and total.
TABLE = {"invoice", "receipt", "utility", "water", "insurance", "dental", "tax", "council", "hotel", "subscription", "quotation"}
# Categories with one amount that cannot be cross-checked, and the label it follows on the page.
SINGLE = {
    "rent": r"Payment received\s*£([\d,]+\.\d\d)",
    "tenancy": r"monthly rent is\s*£([\d,]+\.\d\d)",
    "travel": r"Fare\s*£([\d,]+\.\d\d)",
    "membership": r"Annual contribution\s*£([\d,]+\.\d\d)",
}
FIELDS = {"reference": "Reference", "amount": "Amount", "due": "Due date", "subject": "Product / item"}
SUBJECT_PATTERNS = {
    "education": r"Programme\s+(.+)",
    "warranty": r"Product family\s+(.+)",
    "travel": r"Outbound journey\s+(.+?) to (.+?) \|",
    "employment": r"Permanent position:\s*(.+)",
}


def money(value: str) -> float:
    return float(value.replace(",", ""))


def table_total(text: str):
    flat = re.sub(r"\s+", " ", text)
    sub = re.search(r"Subtotal\s*[£$€]?\s*([\d,]+\.\d\d)", flat)
    tax = re.search(r"tax\s*[£$€]?\s*([\d,]+\.\d\d)", flat)
    tot = re.search(r"Total\s*[£$€]?\s*([\d,]+\.\d\d)", flat)
    s, x, t = (money(m.group(1)) if m else None for m in (sub, tax, tot))
    if s is not None and t is not None and abs(t - round(s * 1.2, 2)) <= 0.011:
        return t
    if s is not None and x is not None and abs(x - round(s * 0.2, 2)) <= 0.011:
        return round(s + x, 2)
    if x is not None and t is not None and abs(t - x * 6) <= 0.07:
        return t
    return None


def payslip_net(text: str):
    flat = re.sub(r"\s+", " ", text)

    def get(label):
        m = re.search(label + r"\s*£([\d,]+\.\d\d)", flat)
        return money(m.group(1)) if m else None

    basic, over, tax, emp, pension, net = (get(x) for x in (
        "Basic pay", "Overtime", "Income tax", "Employee contributions", "Pension contribution", "Net pay"))
    if None in (basic, over, tax, emp, pension, net):
        return None
    return net if abs(basic + over - tax - emp - pension - net) <= 0.011 else None


def amount(category: str, text: str, degraded: bool):
    if category in TABLE:
        return table_total(text)
    if category == "payslip":
        return payslip_net(text)
    if category in SINGLE and not degraded:
        m = re.search(SINGLE[category], re.sub(r"\s+", " ", text))
        return money(m.group(1)) if m else None
    return None


def subject(category: str, text: str) -> str:
    pattern = SUBJECT_PATTERNS.get(category)
    flat = re.sub(r"[ \t]+", " ", text)
    if pattern and (m := re.search(pattern, flat)):
        if category == "travel":
            return f"{m.group(1).strip()} to {m.group(2).strip()}"
        return m.group(1).strip().rstrip(".")
    return SUBJECT[category]


def title(kind: str, item: str, when: date) -> str:
    if item.lower() in kind.lower() or kind.lower() in item.lower():
        return f"{kind} – {when:%B %Y}"
    return f"{kind} – {item} – {when:%B %Y}"


def fmt_amount(value: float) -> str:
    return f"£{value:,.2f}"


def summary(category, kind, name, recipient, when, total, due, item):
    on = f"{when:%-d %B %Y}"
    who = f", addressed to {recipient}," if recipient else ""
    text = {
        "invoice": f"Invoice for home services from {name}{who} dated {on}.",
        "receipt": f"Purchase receipt from {name}{who} dated {on}.",
        "utility": f"Electricity statement from {name}{who} dated {on}, with meter readings and charges for the billing period.",
        "water": f"Water and wastewater bill from {name}{who} dated {on}.",
        "bank_statement": f"Current account statement from {name}{who} dated {on}, listing the transactions of the period.",
        "insurance": f"Home insurance renewal from {name}{who} dated {on}, with the proposed cover and premium.",
        "medical": f"Appointment confirmation from {name}{who} dated {on}.",
        "dental": f"Dental treatment estimate from {name}{who} dated {on}.",
        "prescription": f"Record from {name}{who} of a medication collection, dated {on}. It is not a prescription.",
        "employment": f"Employment confirmation from {name}{who} dated {on}.",
        "payslip": f"Monthly payslip from {name}{who} dated {on}.",
        "tax": f"Year-end tax summary from {name}{who} dated {on}.",
        "tenancy": f"Tenancy agreement summary from {name}{who} dated {on}.",
        "rent": f"Confirmation from {name}{who} that the rent was received, dated {on}.",
        "council": f"Council service charge notice from {name}{who} dated {on}.",
        "education": f"Course enrolment confirmation from {name}{who} dated {on}.",
        "travel": f"Rail booking confirmation from {name}{who} dated {on}.",
        "hotel": f"Accommodation confirmation from {name}{who} dated {on}.",
        "vehicle": f"Vehicle service report from {name}{who} dated {on}.",
        "warranty": f"Warranty registration confirmation from {name}{who} dated {on}.",
        "subscription": f"Subscription renewal notice from {name}{who} dated {on}.",
        "delivery": f"Dispatch and packing note from {name}{who} dated {on}.",
        "membership": f"Membership confirmation from {name}{who} dated {on}.",
        "meeting": f"Minutes of a residents association meeting, from {name}, dated {on}.",
        "quotation": f"Quotation from {name}{who} for proposed work, dated {on}.",
    }[category]
    if item != SUBJECT[category] and category in SUBJECT_PATTERNS:
        text += f" Subject: {item}."
    if total is not None:
        text += f" Amount: {fmt_amount(total)}."
    if due is not None:
        text += f" Due {due:%-d %B %Y}."
    return text


def main() -> None:
    root, texts_path = Path(sys.argv[1]), Path(sys.argv[2])
    texts = {Path(key).name: pages for key, pages in json.loads(texts_path.read_text(encoding="utf-8")).items()}
    rows = list(csv.DictReader((root / "en" / "manifest.csv").open(encoding="utf-8-sig")))
    documents = []
    for row in rows:
        file = row["filename"]
        pages = texts[file]
        assert len(pages) == int(row["pages"]), file
        category = row["category"]
        when = date.fromisoformat(row["document_date"])
        text = "\n".join(page["text"] for page in pages)
        degraded = "degraded" in row["pdf_type"]
        total = amount(category, text, degraded)
        due = when + timedelta(days=30) if category in TABLE and "Payment due" in text else None
        item = subject(category, text)
        fields = [{"name": FIELDS["reference"], "kind": "Text", "text": row["reference"]}]
        if total is not None:
            fields.append({"name": FIELDS["amount"], "kind": "Money", "number": total, "currency": "GBP"})
        if due is not None:
            fields.append({"name": FIELDS["due"], "kind": "Date", "date": due.isoformat()})
        fields.append({"name": FIELDS["subject"], "kind": "Text", "text": item})
        documents.append({
            "file": file,
            "title": title(row["expected_title"], item, when),
            "summary": summary(category, row["expected_title"], row["expected_correspondent"], row["recipient"], when, total, due, item),
            "date": when.isoformat(),
            "correspondent": row["expected_correspondent"],
            "type": row["expected_title"],
            "tags": TAGS[category],
            "fields": fields,
            "pages": pages,
        })
    catalog = {"language": "en", "label": "English", "documents": documents}
    (root / "en" / "catalog.json").write_text(json.dumps(catalog, ensure_ascii=False, indent=1) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
