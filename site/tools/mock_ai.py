#!/usr/bin/env python3
"""Tiny OpenAI-compatible mock for Kenny screenshots (synthetic data only, no network).

Usage: mock_ai.py PORT SOLLWERTE_CSV [LOG_FILE]
Serves POST /v1/chat/completions. Metadata, tagging and research requests are answered from
docs/assets/samples/Sollwerte.csv, matched by sender and reference found in the OCR text.
"""
import csv, json, re, sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

PORT, CSV = int(sys.argv[1]), sys.argv[2]
LOG = sys.argv[3] if len(sys.argv) > 3 else None
ROWS = list(csv.DictReader(open(CSV, encoding="utf-8-sig"), delimiter=";"))
TYPES = {"Rechnung": "Rechnung", "Kassenbon": "Kassenbeleg", "Kontoauszug": "Kontoauszug", "Angebot": "Anschreiben"}


def norm(s):
    return re.sub(r"\s+", " ", s).strip()


def find_row(ocr):
    flat = norm(ocr)
    best, score = None, 0
    for r in ROWS:
        s = (2 if r["Absender"] and r["Absender"] in flat else 0) + (3 if r["Referenz"] and r["Referenz"] in flat else 0)
        if s > score:
            best, score = r, s
    return best


def doc_type(row):
    t = row["Dokumenttyp"]
    if t in TYPES:
        return TYPES[t]
    return "Abrechnung" if t.endswith("abrechnung") else "Anschreiben"


def iso(d):
    day, mon, year = d.split(".")
    return f"{year}-{mon}-{day}"


def metadata(ocr):
    r = find_row(ocr)
    if not r:
        return {"titel": "Schreiben", "datum": "", "datumsbeleg": "", "korrespondent": "", "partnerbeleg": "", "typ": "Sonstiges",
                "typbeleg": "", "tags": [], "felder": [], "kurz": "Der Inhalt ist nicht eindeutig lesbar.",
                "unsicher": "", "nicht_vorhanden": ["datum", "korrespondent", "typ"], "entscheidung": ""}
    flat = norm(ocr)
    kind = r["Dokumenttyp"]
    typebeleg = kind if kind in flat else r["Absender"]
    topic = r["Suchbegriff"] or kind
    fields = []
    if r["Referenz"] and r["Referenz"] in flat:
        fields.append({"name": "Rechnungsnummer", "wert": r["Referenz"], "beleg": r["Referenz"]})
    if r["Betrag in EUR"] and r["Betrag in EUR"] in flat:
        fields.append({"name": "Rechnungsbetrag", "wert": "EUR " + r["Betrag in EUR"], "beleg": r["Betrag in EUR"]})
    amount = f" Betrag: {r['Betrag in EUR']} EUR." if r["Betrag in EUR"] else ""
    return {
        "titel": f"{r['Absender']} – {kind} {topic}".replace(f"{kind} {kind}", kind),
        "datum": iso(r["Datum"]), "datumsbeleg": r["Datum"] if r["Datum"] in flat else "",
        "korrespondent": r["Absender"], "partnerbeleg": r["Absender"] if r["Absender"] in flat else "",
        "typ": doc_type(r), "typbeleg": typebeleg if typebeleg in flat else "",
        "tags": [], "felder": [f for f in fields if f["beleg"] in flat],
        "kurz": f"{kind} von {r['Absender']} vom {r['Datum']} zum Thema {topic}.{amount}",
        "unsicher": "", "nicht_vorhanden": [], "entscheidung": "",
    }


TAG_RULES = {  # tag name -> document types / sender words that make it apply
    "Energy & utilities": ("Stromabrechnung", "Wasserabrechnung", "Wärmeabrechnung"),
    "Insurance": ("Beitragsmitteilung", "Versicherung"),
    "Bank & investments": ("Kontoauszug",),
    "Purchases & warranties": ("Kassenbon", "Rechnung", "Angebot"),
    "Repairs & maintenance": ("Handwerkerankündigung", "Radwerk"),
    "Family & children": ("Elternbrief",),
    "Travel": ("Buchungsbestätigung",),
    "Home": ("Übergabeprotokoll", "Hausverwaltung"),
    "Subscriptions & memberships": ("Kursanmeldung",),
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
            hit = next((w for w in (r["Dokumenttyp"], r["Absender"]) if w in flat and any(x in w for x in words)), None)
            if hit:
                verdict, tag, quote, grund = "ja", name, hit, "Das Dokument passt zur Regel des Tags."
        out.append({"name": name, "tag": tag, "urteil": verdict, "grund": grund, "beleg": quote})
    return {"tags": out}


def research(user):
    # Cite the first evidence page; quote its first sentence-like line.
    try:
        data = json.loads(user)
    except ValueError:
        return {"status": "insufficient", "claims": [], "calculation": None, "insufficientReason": "Kein Beleg."}
    ev = data.get("evidence") or data.get("Evidence") or []
    claims = []
    for e in ev[:3]:
        text = e.get("text") or e.get("Text") or ""
        line = next((norm(x) for x in text.splitlines() if len(norm(x)) > 25), None)
        if line:
            claims.append({"text": line[:160], "citations": [{"documentId": e.get("documentId"), "pageId": e.get("pageId"),
                           "pageNumber": e.get("pageNumber", 1), "quote": line[:120]}]})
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
        if system.startswith("You answer questions"):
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
