#!/usr/bin/env node
// Measures the Research page in a real Chrome through the DevTools protocol, from the user's action to painted results.
// Synthetic benchmark data only (docs/testing/verification.md, "Research page benchmark"). No dependencies beyond Node 22+.
//
//   KENNY_BENCH_PASSWORD_FILE=~/.config/kenny/bench_password node tools/research-benchmark/research-benchmark.mjs \
//     --url http://127.0.0.1:5090 --user anna --rounds 5 [--only load,search,filter,return,memory] [--enter]
//     [--mobile] [--cpu 4] [--network wifi|4g] [--out /tmp/r.json]
//
// The password is read from a file and never printed. Results contain timings and counts, never document content.

import { spawn } from "node:child_process";
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir, homedir } from "node:os";
import { join } from "node:path";
import { setTimeout as sleep } from "node:timers/promises";

const args = Object.fromEntries(process.argv.slice(2).reduce((pairs, arg, index, all) => {
    if (arg.startsWith("--")) pairs.push([arg.slice(2), all[index + 1] === undefined || all[index + 1].startsWith("--") ? "1" : all[index + 1]]);
    return pairs;
}, []));
const baseUrl = (args.url ?? "http://127.0.0.1:5090").replace(/\/$/, "");
const user = args.user ?? "anna";
const rounds = Number(args.rounds ?? 5);
const passwordFile = (process.env.KENNY_BENCH_PASSWORD_FILE ?? "~/.config/kenny/bench_password").replace(/^~/, homedir());
const chromePath = process.env.CHROME ?? "/usr/bin/google-chrome-stable";
const only = args.only ? new Set(args.only.split(",")) : null;

// Typical, compound, transliterated, misspelled, identifier, common-word and unmatched searches.
const typical = ["Telekom", "Telekom Rechnung", "Telekom Rechnung 2025", "Gebäudeversicherung", "Heizkostenabrechnung",
    "Schornsteinfeger", "Nebenkostenabrechnung"];
const fuzzy = ["Gebaeudeversicherung", "Rechnug", "Schornsteinfger"];
const identifier = ["RE-2025-004231"];
const common = ["Rechnung", "Versicherung"];
const empty = ["Zyxwvut Qqqq"];

const networks = {
    wifi: { offline: false, latency: 8, downloadThroughput: 50_000_000 / 8, uploadThroughput: 20_000_000 / 8 },
    "4g": { offline: false, latency: 60, downloadThroughput: 9_000_000 / 8, uploadThroughput: 3_000_000 / 8 },
};

// Installed in every document before its scripts: paint, layout shift, long tasks, mutation batches and the frame after
// each batch, user input times and the identity of the search box (a new element means the component rendered again).
const probe = `(() => {
  const k = window.__kb = { lcp: 0, cls: 0, fcp: 0, longTasks: [], batches: [], input: 0, boxes: [] };
  new PerformanceObserver(l => { for (const e of l.getEntries()) k.lcp = e.startTime; }).observe({ type: "largest-contentful-paint", buffered: true });
  new PerformanceObserver(l => { for (const e of l.getEntries()) if (!e.hadRecentInput) k.cls += e.value; }).observe({ type: "layout-shift", buffered: true });
  new PerformanceObserver(l => { for (const e of l.getEntries()) if (e.name === "first-contentful-paint") k.fcp = e.startTime; }).observe({ type: "paint", buffered: true });
  new PerformanceObserver(l => { for (const e of l.getEntries()) k.longTasks.push([e.startTime, e.duration]); }).observe({ type: "longtask", buffered: true });
  for (const type of ["keydown", "pointerdown", "click", "input", "paste"])
    addEventListener(type, () => { k.input = performance.now(); }, true);
  let known = null;
  const observer = new MutationObserver(records => {
    const now = performance.now();
    let results = false;
    for (const r of records) {
      if (r.type === "attributes" && r.attributeName !== "src") continue;
      const target = r.target instanceof Element ? r.target : r.target.parentElement;
      if (target?.closest?.(".research-grid, .research-list, .research-result") ||
          [...r.addedNodes, ...r.removedNodes].some(n => n instanceof Element && (n.matches(".research-result, .research-grid, .research-list") || n.querySelector?.(".research-result"))))
        results = true;
    }
    const box = document.querySelector("#research-search");
    if (box && box !== known) { known = box; k.boxes.push(now); }
    const batch = { at: now, results, paint: 0 };
    k.batches.push(batch);
    requestAnimationFrame(() => setTimeout(() => { batch.paint = performance.now(); }, 0));
  });
  const start = () => observer.observe(document.documentElement, { childList: true, subtree: true, characterData: true, attributes: true, attributeFilter: ["disabled", "class", "src"] });
  if (document.documentElement) start(); else addEventListener("DOMContentLoaded", start);
})();`;

class Cdp {
    #socket; #next = 1; #pending = new Map(); #listeners = new Set();
    static async connect(url) {
        const cdp = new Cdp();
        cdp.#socket = new WebSocket(url);
        await new Promise((resolve, reject) => { cdp.#socket.onopen = resolve; cdp.#socket.onerror = reject; });
        cdp.#socket.onmessage = message => {
            const data = JSON.parse(message.data);
            if (data.id && cdp.#pending.has(data.id)) {
                const { resolve, reject } = cdp.#pending.get(data.id);
                cdp.#pending.delete(data.id);
                if (data.error) reject(new Error(data.error.message)); else resolve(data.result);
            } else for (const listener of cdp.#listeners) listener(data);
        };
        return cdp;
    }
    send(method, params = {}, sessionId) {
        const id = this.#next++;
        this.#socket.send(JSON.stringify({ id, method, params, sessionId }));
        return new Promise((resolve, reject) => this.#pending.set(id, { resolve, reject }));
    }
    on(listener) { this.#listeners.add(listener); return () => this.#listeners.delete(listener); }
    close() { this.#socket.close(); }
}

class Page {
    constructor(cdp, sessionId) { this.cdp = cdp; this.sessionId = sessionId; this.frames = []; this.requests = new Map(); }
    send(method, params) { return this.cdp.send(method, params, this.sessionId); }
    async eval(expression) {
        const result = await this.send("Runtime.evaluate", { expression, awaitPromise: true, returnByValue: true });
        if (result.exceptionDetails) throw new Error(result.exceptionDetails.exception?.description ?? result.exceptionDetails.text);
        return result.result.value;
    }
    async waitFor(expression, timeout = 20_000) {
        const until = Date.now() + timeout;
        while (Date.now() < until) {
            if (await this.eval(expression).catch(() => false)) return true;
            await sleep(15);
        }
        throw new Error(`Timed out waiting for ${expression}`);
    }
    // Waits until neither the DOM nor the circuit has changed for a while.
    async settle(quiet = 500, timeout = 20_000) {
        const until = Date.now() + timeout;
        while (Date.now() < until) {
            const last = await this.eval("Math.max(0, ...window.__kb.batches.map(b => b.at)) + performance.timeOrigin").catch(() => 0);
            const frame = this.frames.at(-1)?.wall ?? 0;
            if (Date.now() - Math.max(last, frame) > quiet) return;
            await sleep(50);
        }
    }
    async key(text) {
        await this.send("Input.dispatchKeyEvent", { type: "keyDown", text, key: text, unmodifiedText: text });
        await this.send("Input.dispatchKeyEvent", { type: "keyUp", key: text });
    }
    async press(key, code = key, keyCode = 0) {
        await this.send("Input.dispatchKeyEvent", { type: "rawKeyDown", key, code, windowsVirtualKeyCode: keyCode });
        if (key === "Enter") await this.send("Input.dispatchKeyEvent", { type: "char", text: "\r", key, code, windowsVirtualKeyCode: keyCode });
        await this.send("Input.dispatchKeyEvent", { type: "keyUp", key, code, windowsVirtualKeyCode: keyCode });
    }
}

const percentile = (values, share) => {
    const sorted = values.filter(Number.isFinite).sort((a, b) => a - b);
    return sorted.length === 0 ? NaN : sorted[Math.min(sorted.length - 1, Math.floor(sorted.length * share))];
};
const results = {};
const record = (name, value) => { if (Number.isFinite(value)) (results[name] ??= []).push(value); };
const forgetWarmUp = () => { for (const key of Object.keys(results)) if (key.startsWith("warm-up")) delete results[key]; };

async function launch() {
    const profile = mkdtempSync(join(tmpdir(), "kenny-bench-chrome-"));
    const chrome = spawn(chromePath, ["--headless=new", "--remote-debugging-port=0", `--user-data-dir=${profile}`, "--no-first-run",
        "--no-default-browser-check", "--disable-extensions", "--disable-background-networking", "--disable-component-update",
        "--disable-renderer-backgrounding", "--disable-background-timer-throttling", "about:blank"], { stdio: ["ignore", "ignore", "pipe"] });
    const url = await new Promise((resolve, reject) => {
        let output = "";
        chrome.stderr.on("data", chunk => {
            output += chunk;
            const match = output.match(/DevTools listening on (ws:\/\/\S+)/);
            if (match) resolve(match[1]);
        });
        chrome.on("exit", () => reject(new Error("Chrome exited")));
    });
    const cdp = await Cdp.connect(url);
    const version = await cdp.send("Browser.getVersion");
    return { cdp, version: version.product, close: () => { cdp.close(); chrome.kill(); setTimeout(() => rmSync(profile, { recursive: true, force: true }), 500); } };
}

async function openPage(cdp) {
    const { targetId } = await cdp.send("Target.createTarget", { url: "about:blank" });
    const { sessionId } = await cdp.send("Target.attachToTarget", { targetId, flatten: true });
    const page = new Page(cdp, sessionId);
    cdp.on(message => {
        if (message.sessionId !== sessionId) return;
        const p = message.params;
        if (message.method === "Network.webSocketFrameSent") page.frames.push({ dir: "out", wall: Date.now(), size: p.response.payloadData.length });
        if (message.method === "Network.webSocketFrameReceived") page.frames.push({ dir: "in", wall: Date.now(), size: p.response.payloadData.length });
        if (message.method === "Network.requestWillBeSent") page.requests.set(p.requestId, { url: p.request.url, bytes: 0 });
        if (message.method === "Network.loadingFinished" && page.requests.has(p.requestId)) page.requests.get(p.requestId).bytes = p.encodedDataLength;
    });
    await page.send("Page.enable");
    await page.send("Network.enable");
    await page.send("Runtime.enable");
    await page.send("Page.addScriptToEvaluateOnNewDocument", { source: probe });
    if (args.mobile) {
        await page.send("Emulation.setDeviceMetricsOverride", { width: 390, height: 844, deviceScaleFactor: 3, mobile: true });
        await page.send("Emulation.setTouchEmulationEnabled", { enabled: true, maxTouchPoints: 5 });
    } else {
        await page.send("Emulation.setDeviceMetricsOverride", { width: 1440, height: 900, deviceScaleFactor: 1, mobile: false });
    }
    if (args.cpu) await page.send("Emulation.setCPUThrottlingRate", { rate: Number(args.cpu) });
    if (args.network) await page.send("Network.emulateNetworkConditions", networks[args.network]);
    return page;
}

async function navigate(page, url) {
    const loaded = new Promise(resolve => {
        const off = page.cdp.on(message => { if (message.sessionId === page.sessionId && message.method === "Page.loadEventFired") { off(); resolve(); } });
    });
    await page.send("Page.navigate", { url });
    await loaded;
}

async function signIn(page) {
    const password = readFileSync(passwordFile, "utf8").trim();
    await navigate(page, `${baseUrl}/sign-in`);
    await page.waitFor("!!document.querySelector('#username')");
    await page.eval(`(() => { const f = document.querySelector('#username').form;
        document.querySelector('#username').value = ${JSON.stringify(user)};
        document.querySelector('#password').value = ${JSON.stringify(password)}; f.requestSubmit(); })()`);
    await page.waitFor("location.pathname === '/' && !!document.querySelector('a[href=\"research\"]')");
}

async function researchLoad(page, label, how) {
    page.frames = [];
    page.requests.clear();
    if (how === "direct") await navigate(page, `${baseUrl}/research`);
    else {
        await navigate(page, `${baseUrl}/`);
        await page.waitFor("!!document.querySelector('header a[href=\"research\"]') && !!window.Blazor");
        await page.settle(300);
        page.frames = [];
        page.requests.clear();
        await page.eval("window.__kb.batches = []; window.__kb.boxes = []; window.__kb.longTasks = []; window.__kb.navStart = performance.now(); document.querySelector('header a[href=\"research\"]').click()");
    }
    await page.waitFor("!!document.querySelector('.research-explorer .research-result, .research-explorer section.card')", 30_000);
    await page.settle(700);
    const metrics = await page.eval(`(() => {
        const k = window.__kb, nav = performance.getEntriesByType("navigation")[0], base = k.navStart ?? 0;
        const resources = performance.getEntriesByType("resource").filter(r => r.startTime >= base);
        return { ttfb: k.navStart ? NaN : nav.responseStart, fcp: k.navStart ? NaN : k.fcp, lcp: k.navStart ? NaN : k.lcp, cls: k.cls,
          domNodes: document.getElementsByTagName("*").length,
          boxes: k.boxes.map(t => t - base), lastBatch: Math.max(...k.batches.map(b => b.paint || b.at)) - base,
          resultPaints: k.batches.filter(b => b.results).map(b => b.paint - base),
          longTasks: k.longTasks.filter(t => t[0] >= base).map(t => t[1]),
          thumbs: resources.filter(r => r.name.includes("/thumbnail")).map(r => ({ end: r.responseEnd - base, bytes: r.transferSize })) };
    })()`);
    const httpRequests = [...page.requests.values()].filter(r => !r.url.startsWith("data:"));
    record(`${label}: TTFB`, metrics.ttfb);
    record(`${label}: FCP`, metrics.fcp);
    record(`${label}: LCP`, metrics.lcp);
    record(`${label}: CLS`, metrics.cls);
    record(`${label}: first results painted`, metrics.resultPaints[0]);
    // Blazor replaces the prerendered search box when the circuit renders the page; the last box is the live one.
    record(`${label}: search box interactive`, metrics.boxes.at(-1));
    record(`${label}: search box replaced (count)`, metrics.boxes.length);
    record(`${label}: complete (last DOM change painted)`, metrics.lastBatch);
    record(`${label}: result list renders`, metrics.resultPaints.length);
    record(`${label}: HTTP requests`, httpRequests.length);
    record(`${label}: HTTP kB`, httpRequests.reduce((sum, r) => sum + r.bytes, 0) / 1000);
    record(`${label}: thumbnails requested`, metrics.thumbs.length);
    record(`${label}: thumbnails done`, Math.max(0, ...metrics.thumbs.map(t => t.end)));
    record(`${label}: circuit messages`, page.frames.length);
    record(`${label}: long tasks`, metrics.longTasks.length);
    record(`${label}: DOM nodes`, metrics.domNodes);
}

// Types like a person (about 8 characters per second), then waits; presses Enter only if asked.
async function search(page, label, text, { enter, typingDelay = 120, paste = false } = {}) {
    await page.eval("document.querySelector('#research-search').focus(); document.querySelector('#research-search').select()");
    await page.press("Backspace", "Backspace", 8);
    await page.settle(400);
    await page.eval("window.__kb.batches = []; window.__kb.longTasks = []");
    page.frames = [];
    page.requests.clear();
    // A paste replaces the text in one input event, as the browser reports it.
    if (paste) await page.eval(`(() => { const b = document.querySelector('#research-search'); b.value = ${JSON.stringify(text)};
        b.dispatchEvent(new InputEvent('input', { bubbles: true, inputType: 'insertFromPaste', data: ${JSON.stringify(text)} })); })()`);
    else for (const character of text) { await page.key(character); await sleep(typingDelay); }
    const lastKey = await page.eval("window.__kb.input");
    let start = lastKey;
    if (enter) { await page.press("Enter", "Enter", 13); start = await page.eval("window.__kb.input"); }
    const wanted = JSON.stringify(text);
    await page.waitFor(`[...document.querySelectorAll('.research-explorer [data-research-query], .research-explorer button.badge')]
        .some(e => (e.dataset.researchQuery ?? e.textContent.replace(/\\s*×\\s*$/, '').trim()) === ${wanted})`, 30_000);
    await page.settle(enter ? 400 : 700);
    const m = await page.eval(`(() => { const k = window.__kb; return {
        batches: k.batches.map(b => ({ at: b.at, paint: b.paint, results: b.results })),
        longTasks: k.longTasks.map(t => t[1]) }; })()`);
    const after = m.batches.filter(b => b.at >= start);
    const resultBatches = after.filter(b => b.results);
    const firstResults = resultBatches[0]?.paint ?? NaN;
    record(`${label}: to first results painted`, firstResults - start);
    record(`${label}: to stable`, Math.max(...after.map(b => b.paint)) - start);
    record(`${label}: circuit messages sent`, page.frames.filter(f => f.dir === "out").length);
    record(`${label}: result list renders`, resultBatches.length);
    record(`${label}: thumbnails requested`, [...page.requests.values()].filter(r => r.url.includes("/thumbnail")).length);
    record(`${label}: long tasks`, m.longTasks.length);
}

// Applies a tag filter through the menu, then removes it again with its badge.
async function filter(page, label) {
    await page.eval("window.__kb.batches = []");
    const name = await page.eval(`(() => { const d = [...document.querySelectorAll('details.research-menu')].find(x => x.querySelector('input[type=checkbox]'));
        d.open = true; const box = [...d.querySelectorAll('input[type=checkbox]')].find(c => !c.checked && /^(Haus|Versicherung|Bank)$/.test(c.parentElement.textContent.trim()));
        box.click(); return box.parentElement.textContent.trim(); })()`);
    const start = await page.eval("window.__kb.input");
    const badge = `[...document.querySelectorAll('.research-explorer button.badge')].some(b => b.textContent.trim().startsWith(${JSON.stringify(name)}))`;
    await page.waitFor(badge);
    await page.settle(400);
    const m = await page.eval("window.__kb.batches.map(b => ({ at: b.at, paint: b.paint, results: b.results }))");
    const after = m.filter(b => b.at >= start);
    record(`${label}: to first results painted`, after.find(b => b.results)?.paint - start);
    record(`${label}: to stable`, Math.max(...after.map(b => b.paint)) - start);
    await page.eval(`document.querySelector('details.research-menu[open]')?.removeAttribute('open');
        [...document.querySelectorAll('.research-explorer button.badge')].find(b => b.textContent.trim().startsWith(${JSON.stringify(name)})).click()`);
    await page.waitFor(`!(${badge})`);
    await page.settle(400);
}

// Opens the first result, waits for the document, then goes back and measures until the results are painted again.
async function returnTrip(page, label) {
    await page.eval("document.querySelector('.research-result a[data-research-document]').click()");
    await page.waitFor("location.pathname.startsWith('/archive/') && !!document.querySelector('[data-archive-editor]')", 30_000);
    await page.settle(400);
    page.frames = [];
    page.requests.clear();
    await page.eval("window.__kb.batches = []; window.__kb.boxes = []; window.__kb.backAt = performance.now(); history.back()");
    await page.waitFor("location.pathname === '/research' && !!document.querySelector('.research-result')", 30_000);
    await page.settle(600);
    const m = await page.eval(`(() => { const k = window.__kb; return { start: k.backAt ?? 0,
        batches: k.batches.map(b => ({ at: b.at, paint: b.paint, results: b.results })) }; })()`);
    const results = m.batches.filter(b => b.results);
    record(`${label}: back to first results painted`, results[0]?.paint - m.start);
    record(`${label}: back to stable`, Math.max(...m.batches.map(b => b.paint)) - m.start);
    record(`${label}: result list renders`, results.length);
    record(`${label}: HTTP requests`, page.requests.size);
    record(`${label}: thumbnails requested`, [...page.requests.values()].filter(r => r.url.includes("/thumbnail")).length);
}

const want = name => !only || only.has(name);
const browser = await launch();
const environment = { chrome: browser.version, url: baseUrl, rounds, mobile: !!args.mobile, cpu: Number(args.cpu ?? 1),
    network: args.network ?? "none", enter: !!args.enter, at: new Date().toISOString() };
console.error(JSON.stringify(environment));
try {
    const page = await openPage(browser.cdp);
    await signIn(page);
    await researchLoad(page, "warm-up", "direct");
    forgetWarmUp();

    if (want("load")) {
        // Opening Research resumes the saved search; the same one is used for every build.
        await search(page, "warm-up", "Telekom Rechnung", { enter: true });
        forgetWarmUp();
        for (let round = 0; round < rounds; round++) {
            await page.send("Network.clearBrowserCache");
            await researchLoad(page, "Load, empty browser cache", "direct");
            await researchLoad(page, "Load, warm browser cache", "direct");
            await researchLoad(page, "Navigate from home", "link");
        }
    }
    if (want("search")) {
        await search(page, "warm-up", "Telekom", { enter: true });
        forgetWarmUp();
        const enter = !!args.enter;
        for (let round = 0; round < rounds; round++) {
            for (const text of typical) await search(page, "Typical search", text, { enter });
            for (const text of fuzzy) await search(page, "Misspelled search", text, { enter });
            for (const text of identifier) await search(page, "Identifier search", text, { enter });
            for (const text of common) await search(page, "Common-word search", text, { enter });
            for (const text of empty) await search(page, "No-match search", text, { enter });
            await search(page, "Pasted query", "Heizkostenabrechnung 2024", { enter, paste: true });
            await search(page, "Typed then Enter", "Telekom Rechnung", { enter: true });
        }
    }
    if (want("filter")) {
        await search(page, "warm-up", "Rechnung", { enter: true });
        forgetWarmUp();
        for (let round = 0; round < rounds; round++) await filter(page, "Tag filter with text");
    }
    if (want("return")) {
        await search(page, "warm-up", "Versicherung", { enter: true });
        forgetWarmUp();
        for (let round = 0; round < rounds; round++) await returnTrip(page, "Return from document");
    }
    if (want("memory")) {
        await page.send("HeapProfiler.collectGarbage");
        const before = (await page.send("Runtime.getHeapUsage")).usedSize;
        const nodesBefore = await page.eval("document.getElementsByTagName('*').length");
        const texts = [...typical, ...fuzzy, ...common];
        for (let i = 0; i < 100; i++) {
            if (i % 10 === 9) await returnTrip(page, "Endurance return");
            else if (i % 10 === 4) await filter(page, "Endurance filter");
            else await search(page, "Endurance search", texts[i % texts.length], { enter: true, typingDelay: 30 });
        }
        await page.send("HeapProfiler.collectGarbage");
        const after = (await page.send("Runtime.getHeapUsage")).usedSize;
        const counters = await page.send("Memory.getDOMCounters").catch(() => ({}));
        record("Endurance: JS heap before (MB)", before / 1e6);
        record("Endurance: JS heap after 100 interactions (MB)", after / 1e6);
        record("Endurance: DOM nodes before", nodesBefore);
        record("Endurance: DOM nodes after", await page.eval("document.getElementsByTagName('*').length"));
        record("Endurance: live documents", counters.documents);
        record("Endurance: JS event listeners", counters.jsEventListeners);
    }
} finally {
    browser.close();
}

const summary = Object.entries(results).map(([name, values]) => ({ name, n: values.length,
    p50: Math.round(percentile(values, 0.5) * 10) / 10, p95: Math.round(percentile(values, 0.95) * 10) / 10 }));
for (const row of summary) console.log(`${row.name.padEnd(56)} n=${String(row.n).padStart(3)}  p50 ${String(row.p50).padStart(8)}  p95 ${String(row.p95).padStart(8)}`);
if (args.out) writeFileSync(args.out, JSON.stringify({ environment, summary, results }, null, 1));
