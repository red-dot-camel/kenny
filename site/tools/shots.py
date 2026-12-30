#!/usr/bin/env python3
"""Playwright half of capture-screenshots.sh: `shots.py seed` fills the demo archive, `shots.py shoot` takes the screenshots.
Reads WEB (port), USER_NAME, PASSWORD, ROOT (repo) from the environment; synthetic documents only."""
import os, re, sys, time
from playwright.sync_api import sync_playwright
from PIL import Image

WEB = "http://127.0.0.1:" + os.environ["WEB"]
ROOT = os.environ["ROOT"]
OUT = os.path.join(ROOT, "site/assets/screens")
SHOTS_LANG = os.environ.get("SHOTS_LANG", "en")
if SHOTS_LANG == "de":
    OUT = os.path.join(OUT, "de")
    CORPUS = os.path.join(ROOT, "docs/assets/samples")
    UPLOAD = (
        "Stapel_01/K001.pdf", "Stapel_01/K006.pdf", "Stapel_01/K016.pdf", "Stapel_01/K017.pdf",
        "Stapel_01/K022.pdf", "Stapel_01/K024.pdf", "Stapel_01/K032.pdf", "Stapel_01/K040.pdf",
        "Stapel_01/K044.pdf", "Stapel_01/K057.pdf", "Stapel_02/K066.pdf", "Stapel_02/K070.pdf",
        "Stapel_02/K092.pdf", "Stapel_03/K118.pdf", "Stapel_03/K141.pdf", "Stapel_04/K195.pdf",
    )
    LEAVE_IN_INBOX = {"K001.pdf", "K006.pdf", "K016.pdf", "K040.pdf", "K070.pdf"}
    REVIEW_DOC, QUERY, LOCALE = "K016.pdf", "Versicherung", "de-DE"
    ASK = "Wie hoch war der Jahresbeitrag bei der Wiesenblick Versicherung?"
    UI = {"add": "Zum Posteingang hinzufügen", "accept": "Annehmen & weiter", "ready": "Bereit zur Prüfung"}
else:
    CORPUS = os.path.join(ROOT, "docs/assets/samples/English_A4_200")
    UPLOAD = (
        "001_invoice_2023-01-14.pdf", "004_invoice_2024-04-14.pdf",
        "009_receipt_2023-07-14.pdf", "017_utility_2024-01-11.pdf",
        "025_water_2024-07-10.pdf", "033_bank_statement_2025-01-07.pdf",
        "041_insurance_2025-07-07.pdf", "049_medical_2026-01-04.pdf",
        "057_dental_2026-07-04.pdf", "065_prescription_2023-01-04.pdf",
        "073_employment_2023-07-04.pdf", "081_payslip_2024-01-01.pdf",
        "089_tax_2024-06-30.pdf", "097_tenancy_2024-12-28.pdf",
        "105_rent_2025-06-27.pdf", "113_council_2025-12-25.pdf",
    )
    LEAVE_IN_INBOX = {
        "001_invoice_2023-01-14.pdf", "017_utility_2024-01-11.pdf",
        "033_bank_statement_2025-01-07.pdf", "041_insurance_2025-07-07.pdf",
        "049_medical_2026-01-04.pdf",
    }
    REVIEW_DOC, QUERY, LOCALE = "041_insurance_2025-07-07.pdf", "invoice", "de-DE"
    ASK = "What was the total amount of the water bill?"
    UI = {"add": "Add to inbox", "accept": "Accept & next", "ready": "Ready for review"}
NAME_RE = r"K\d{3}\.pdf" if SHOTS_LANG == "de" else r"\d{3}_[A-Za-z_0-9-]+\.pdf"
LAST_UPLOAD = os.path.basename(UPLOAD[-1])
HIDE_PWA = "document.querySelectorAll('[data-pwa-install]').forEach(e => e.remove())"
DESKTOP = {"width": 1440, "height": 900}
MOBILE = {"width": 390, "height": 844}


def launch(p):
    exe = os.environ.get("CHROME")
    return p.chromium.launch(executable_path=exe) if exe else p.chromium.launch()


def sign_in(page):
    page.goto(WEB + "/sign-in")
    page.fill("#username", os.environ["USER_NAME"])
    page.fill("#password", os.environ["PASSWORD"])
    page.click("button[type=submit]")
    page.wait_for_load_state()


def job_links(page):
    page.goto(WEB + "/inbox")
    links = {}
    for a in page.query_selector_all("main a[href^='jobs/']"):
        m = re.search(NAME_RE, a.inner_text())
        if m:
            links[m.group()] = a.get_attribute("href")
    return links


def seed():
    with sync_playwright() as p:
        b = launch(p)
        page = b.new_page(viewport=DESKTOP)
        sign_in(page)
        if not job_links(page):
            page.goto(WEB + "/home")
            page.set_input_files("input[type=file]", [os.path.join(CORPUS, path) for path in UPLOAD])
            page.click("text=" + UI["add"])
            page.locator("span.font-semibold", has_text=LAST_UPLOAD.removesuffix(".pdf")).wait_for(timeout=180_000)
            for _ in range(120):  # wait for OCR + mock analysis of every upload
                time.sleep(2)
                job_links(page)
                if re.search(re.escape(UI["ready"]) + r"\s*%d" % len(UPLOAD), page.inner_text("main")):
                    break
        for name, href in job_links(page).items():
            if name in LEAVE_IN_INBOX:
                continue
            page.goto(WEB + "/" + href)
            page.wait_for_load_state("networkidle")
            time.sleep(2)  # let the Blazor circuit connect before clicking
            page.locator("button:has-text('%s'):not([disabled])" % UI["accept"]).wait_for(timeout=60_000)
            page.click("button:has-text('%s')" % UI["accept"])
            page.wait_for_function("n => !document.querySelector('h1')?.innerText.includes(n)", arg=name, timeout=30_000)
        b.close()


def save(page, name, **kw):
    page.evaluate(HIDE_PWA)
    tmp = os.path.join(OUT, name + ".tmp.png")
    page.screenshot(path=tmp, **kw)
    im = Image.open(tmp).convert("RGB")
    if im.width > 1600:
        im = im.resize((1600, round(im.height * 1600 / im.width)), Image.LANCZOS)
    im.save(os.path.join(OUT, name + ".webp"), "WEBP", quality=85, method=6)
    os.remove(tmp)


def settle(page, secs=2):
    page.wait_for_load_state("networkidle")
    time.sleep(secs)


def search(page, query):
    page.goto(WEB + "/research")
    settle(page)
    page.fill("#research-search", query)
    page.click("button.btn-primary[type=submit]")
    time.sleep(3)


def open_review(page, name):
    href = job_links(page)[name]
    page.goto(WEB + "/" + href)
    settle(page, 3)


def shoot():
    os.makedirs(OUT, exist_ok=True)
    with sync_playwright() as p:
        b = launch(p)
        for size, scale, prefix in ((DESKTOP, 2, ""), (MOBILE, 2, "mobile-")):
            ctx = b.new_context(viewport=size, device_scale_factor=scale, color_scheme="light", locale=LOCALE)
            page = ctx.new_page()
            sign_in(page)
            if not prefix:
                page.goto(WEB + "/home")
                settle(page)
                save(page, "home")
                page.goto(WEB + "/inbox")
                settle(page)
                save(page, "inbox")
                open_review(page, REVIEW_DOC)
                save(page, "review")
                search(page, QUERY)
                save(page, "research-results")
                page.click("main a[href^='archive/'] >> nth=0")
                settle(page, 3)
                save(page, "document")
                page.goto(WEB + "/settings/tags")
                settle(page)
                save(page, "settings-tags")
            else:
                open_review(page, REVIEW_DOC)
                save(page, "mobile-review")
                search(page, QUERY)
                save(page, "mobile-research")
            ctx.close()
        b.close()


def ask():
    """The Ask Kenny home with one answered question; the answer comes from the mock AI."""
    os.makedirs(OUT, exist_ok=True)
    with sync_playwright() as p:
        b = launch(p)
        ctx = b.new_context(viewport={"width": 1440, "height": 640}, device_scale_factor=2, color_scheme="light", locale=LOCALE)
        page = ctx.new_page()
        sign_in(page)
        page.goto(WEB + "/")
        settle(page, 3)
        page.fill("#ask-question", ASK)
        page.click("button.btn-primary[type=submit]")
        page.locator("ol a[href^='archive/']").first.wait_for(timeout=60_000)
        settle(page, 2)
        save(page, "ask")
        b.close()


{"seed": seed, "shoot": shoot, "ask": ask}[sys.argv[1]]()
