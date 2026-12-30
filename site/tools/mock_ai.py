#!/usr/bin/env python3
"""Tiny OpenAI-compatible mock for Kenny screenshots (synthetic data only, no network).

Usage: mock_ai.py PORT MANIFEST_CSV [LOG_FILE]
Serves POST /v1/chat/completions. Metadata, tagging and research requests are answered from
a synthetic document manifest: the English manifest.csv, or the German Sollwerte.csv (semicolon separated).
"""
import csv, json, re, sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

PORT, CSV = int(sys.argv[1]), sys.argv[2]
LOG = sys.argv[3] if len(sys.argv) > 3 else None
GERMAN_TAGS = {  # Dokumenttyp -> default German tag names
    "Rechnung": "Einkäufe & Garantien", "Kontoauszug": "Bank & Geldanlage", "Lieferschein": "Einkäufe & Garantien",
    "Beitragsmitteilung": "Versicherung", "Handwerkerankündigung": "Handwerker & Reparaturen",
    "Elternbrief": "Schule & Ausbildung", "Kursanmeldung": "Schule & Ausbildung", "Übergabeprotokoll": "Wohnen",
    "Kassenbon": "Einkäufe & Garantien", "Teilnahmebescheinigung": "Schule & Ausbildung",
    "Terminbestätigung": "Gesundheit", "Kündigungsbestätigung": "Abos & Mitgliedschaften",
    "Buchungsbestätigung": "Reisen", "Rücksendeformular": "Einkäufe & Garantien",
    "Fahrtenbuch": "Fahrzeuge", "Eintrittskarte": "Abos & Mitgliedschaften",
}


def load_rows(path):
    with open(path, encoding="utf-8-sig") as f:
        if "Datei" not in f.readline():
            f.seek(0)
            return list(csv.DictReader(f))
        f.seek(0)
        rows = []
        for r in csv.DictReader(f, delimiter=";"):
            day, month, year = r["Datum"].split(".")
            rows.append({"category": r["Dokumenttyp"], "expected_title": r["Dokumenttyp"], "expected_correspondent": r["Absender"],
                         "document_date": f"{year}-{month}-{day}", "date_text": r["Datum"], "reference": r["Referenz"],
                         "suggested_tags": GERMAN_TAGS.get(r["Dokumenttyp"], ""), "german": True})
        return rows


ROWS = load_rows(CSV)


def norm(s):
    return re.sub(r"\s+", " ", s).strip()


def find_row(ocr):
    flat = norm(ocr)
    best, score = None, 0
    for r in ROWS:
        s = (2 if r["expected_correspondent"] and r["expected_correspondent"].lower() in flat.lower() else 0)
        s += (3 if r["reference"] and r["reference"].lower() in flat.lower() else 0)
        s += 2 if r.get("date_text") and r["date_text"] in flat else 0
        if s > score:
            best, score = r, s
    return best


def doc_type(row):
    if row.get("german"):
        return row["category"]
    category = row["category"]
    return {
        "invoice": "Rechnung",
        "receipt": "Kassenbeleg",
        "utility": "Abrechnung",
        "water": "Abrechnung",
        "bank_statement": "Kontoauszug",
        "insurance": "Versicherungspolice",
        "medical": "Sonstiges",
        "dental": "Sonstiges",
        "prescription": "Sonstiges",
        "tax": "Steuerbescheid",
        "employment": "Anschreiben",
        "payslip": "Bestandsmitteilung",
    }.get(category, "Anschreiben")


def metadata(ocr):
    r = find_row(ocr)
    if not r:
        return {"titel": "Document", "datum": "", "datumsbeleg": "", "korrespondent": "", "partnerbeleg": "", "typ": "Other",
                "typbeleg": "", "tags": [], "felder": [], "kurz": "The document text is not clearly readable.",
                "unsicher": "", "nicht_vorhanden": ["datum", "korrespondent", "typ"], "entscheidung": ""}
    flat = norm(ocr)
    kind = r["expected_title"]
    sender = r["expected_correspondent"]
    date = r["document_date"]
    reference = r["reference"]
    typebeleg = kind if kind.lower() in flat.lower() else sender
    fields = []
    if reference and reference.lower() in flat.lower():
        fields.append({"name": "Reference", "wert": reference, "beleg": reference})
    return {
        "titel": kind,
        "datum": date, "datumsbeleg": r.get("date_text", date) if r.get("date_text", date) in flat else "",
        "korrespondent": sender, "partnerbeleg": sender if sender.lower() in flat.lower() else "",
        "typ": doc_type(r), "typbeleg": typebeleg if typebeleg.lower() in flat.lower() else "",
        "tags": [{"name": tag.strip(), "beleg": sender} for tag in r["suggested_tags"].split(";") if tag.strip()],
        "felder": [f for f in fields if f["beleg"].lower() in flat.lower()],
        "kurz": f"{kind} von {sender} vom {r['date_text']}." if r.get("german") else f"{kind} from {sender}, dated {date}.",
        "unsicher": "", "nicht_vorhanden": [], "entscheidung": "",
    }


TAG_RULES = {  # tag name -> document categories / sender words that make it apply
    "Energy": ("utility", "water"),
    "Insurance": ("insurance",),
    "Bank": ("bank_statement",),
    "Finance": ("invoice", "receipt", "payslip", "tax"),
    "Healthcare": ("medical", "dental", "prescription"),
    "Home": ("tenancy", "rent", "council"),
    "Work": ("employment", "payslip"),
    "Subscriptions": ("membership",),
}


def tagging(system, ocr):
    candidates = json.loads(system[system.index("Kandidaten:") + len("Kandidaten:"):])
    r = find_row(ocr)
    flat = norm(ocr)
    out = []
    for c in candidates:
        name = c["name"]
        verdict, tag, quote, grund = "nein", "", "", "Kein Hinweis im Text."
        if r:
            words = TAG_RULES.get(name, ())
            hit = name in r["suggested_tags"].split(";") if r.get("german") else r["category"] in words or any(
                w.lower() in flat.lower()
                for w in (r["expected_correspondent"],)
                if w
            ) and name in r["suggested_tags"]
            if hit:
                verdict, tag, quote, grund = "ja", name, r["expected_correspondent"], "Das Dokument passt zur Regel des Tags."
        out.append({"name": name, "tag": tag, "urteil": verdict, "grund": grund, "beleg": quote})
    return {"tags": out}


STOPWORDS = {"which", "what", "wann", "welche", "welcher", "wieviel", "wie", "hoch", "bitte", "about", "does", "were", "have", "habe", "meine", "meinen", "meiner", "gezahlt", "paid", "much", "ist", "der", "die", "das", "bei", "mein", "the", "for", "from"}


def keywords(text):
    return [w for w in re.findall(r"[\wÄÖÜäöüß-]{5,}", text) if w.lower() not in STOPWORDS]


def plan(user):
    try:
        question = json.loads(user).get("question", "")
    except ValueError:
        question = user
    words = keywords(question)[:3]
    return {"kind": "lookup", "queries": [{"text": " ".join(words) or question}]}


def has(word, text):
    return re.search(r"\b" + re.escape(word), text.lower()) is not None


def research(user):
    # Cite the evidence lines that share the most words with the question.
    try:
        data = json.loads(user)
    except ValueError:
        return {"status": "insufficient", "claims": [], "calculation": None, "insufficientReason": "Kein Beleg."}
    wanted = {w.lower() for w in keywords(data.get("question", ""))}
    pages = []
    for e in (data.get("evidence") or data.get("Evidence") or [])[:3]:
        raw = (e.get("text") or e.get("Text") or "").splitlines()
        # two neighbouring non-empty lines, so a sentence that wraps stays together; the quote is an exact substring
        pages.append((e, [raw[i].lstrip() + "\n" + raw[i + 1].strip() for i in range(len(raw) - 1)
                          if raw[i].strip() and raw[i + 1].strip()] + [x.strip() for x in raw if x.strip()]))
    every = [line.lower() for _, lines in pages for line in lines]
    # words that occur in few lines (such as "Jahresbeitrag") count more than the sender's name
    weight = {w: 1 / max(1, sum(has(w, line) for line in every)) for w in wanted}
    claims = []
    for e, lines in pages:
        money = re.search(r"hoch|much|total|cost|premium|beitrag|betrag|price|preis", data.get("question", ""), re.I)
        scored = sorted(lines, key=lambda x: -(sum(weight[w] for w in wanted if has(w, x))
                                               + (2 if money and re.search(r"€|EUR|£|GBP", x) else 0)))
        if scored and any(has(w, scored[0]) for w in wanted):
            quote = scored[0]
            claims.append({"text": norm(quote),
                           "citations": [{"documentId": e.get("documentId"), "pageId": e.get("pageId"),
                                          "pageNumber": e.get("pageNumber", 1), "quote": quote}]})
    if not claims:
        return {"status": "insufficient", "claims": [], "calculation": None, "insufficientReason": "Kein Beleg."}
    return {"status": "answered", "claims": claims, "calculation": None, "insufficientReason": ""}


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *a):
        pass

    def do_POST(self):
        body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        msgs = body["messages"]
        flat = lambda m: m["content"] if isinstance(m["content"], str) else "".join(p.get("text", "") for p in m["content"])
        system = next((flat(m) for m in msgs if m["role"] in ("system", "developer")), "")
        user = flat(msgs[-1])
        try:
            ocr = json.loads(user).get("OCR", "")
        except ValueError:
            ocr = user
        if system.startswith("You turn an archive question"):
            reply, kind = plan(user), "plan"
        elif system.startswith("You answer questions"):
            reply, kind = research(user), "research"
        elif "Kandidaten:" in system and "urteil" in system:
            reply, kind = tagging(system, ocr), "tagging"
        else:
            reply, kind = metadata(ocr), "metadata"
        if LOG:
            with open(LOG, "a") as f:
                f.write(json.dumps({"kind": kind, "user": user[:3000], "reply": reply}, ensure_ascii=False) + "\n")
        out = json.dumps({"id": "mock", "object": "chat.completion", "created": 0, "model": body.get("model", "mock"),
                          "choices": [{"index": 0, "finish_reason": "stop",
                                       "message": {"role": "assistant", "content": json.dumps(reply, ensure_ascii=False)}}],
                          "usage": {"prompt_tokens": 100, "completion_tokens": 100, "total_tokens": 200}}).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(out)))
        self.end_headers()
        self.wfile.write(out)


ThreadingHTTPServer(("127.0.0.1", PORT), Handler).serve_forever()
