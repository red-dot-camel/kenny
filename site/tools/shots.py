#!/usr/bin/env python3
"""Playwright half of capture-screenshots.sh: `shots.py seed` fills the demo archive, `shots.py shoot` takes the screenshots.
Reads WEB (port), USER_NAME, PASSWORD, ROOT (repo) from the environment; synthetic documents only."""
import os, re, sys, time
from playwright.sync_api import sync_playwright
from PIL import Image

WEB = "http://127.0.0.1:" + os.environ["WEB"]
ROOT = os.environ["ROOT"]
OUT = os.path.join(ROOT, "site/assets/screens")
SAMPLES = os.path.join(ROOT, "docs/assets/samples/Stapel_01/K%03d.pdf")
UPLOAD = (1, 3, 4, 6, 10, 11, 13, 14, 16, 17, 18, 20, 24, 26, 29, 30, 31, 32, 33, 36, 38)
LEAVE_IN_INBOX = ("K001.pdf", "K016.pdf", "K029.pdf", "K006.pdf", "K033.pdf")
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
        m = re.match(r"K\d+\.pdf", a.inner_text())
        if m:
            links[m.group()] = a.get_attribute("href")
    return links


def seed():
    with sync_playwright() as p:
        b = launch(p)
        page = b.new_page(viewport=DESKTOP)
        sign_in(page)
        if not job_links(page):
            page.goto(WEB + "/")
            page.set_input_files("input[type=file]", [SAMPLES % n for n in UPLOAD])
            page.click("text=Add to inbox")
            page.locator("span.font-semibold", has_text="K038.pdf").wait_for(timeout=180_000)  # result list = uploads done
            for _ in range(120):  # wait for OCR + mock analysis of every upload
                time.sleep(2)
                job_links(page)
                if re.search(r"Ready for review\s*%d" % len(UPLOAD), page.inner_text("main")):
                    break
        for name, href in job_links(page).items():
            if name in LEAVE_IN_INBOX:
                continue
            page.goto(WEB + "/" + href)
            page.wait_for_load_state("networkidle")
            time.sleep(2)  # let the Blazor circuit connect before clicking
            page.click("button:has-text('Accept & next')")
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
            ctx = b.new_context(viewport=size, device_scale_factor=scale, color_scheme="light", locale="de-DE")
            page = ctx.new_page()
            sign_in(page)
            if not prefix:
                page.goto(WEB + "/")
                settle(page)
                save(page, "home")
                page.goto(WEB + "/inbox")
                settle(page)
                save(page, "inbox")
                open_review(page, "K016.pdf")
                save(page, "review")
                search(page, "Abrechnung")
                save(page, "research-results")
                page.click("main a[href^='archive/'] >> nth=0")
                settle(page, 3)
                save(page, "document")
                page.goto(WEB + "/settings/tags")
                settle(page)
                save(page, "settings-tags")
            else:
                open_review(page, "K016.pdf")
                save(page, "mobile-review")
                search(page, "Abrechnung")
                save(page, "mobile-research")
            ctx.close()
        b.close()


{"seed": seed, "shoot": shoot}[sys.argv[1]]()
