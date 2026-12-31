// Usage: KENNY_USER=... KENNY_PASSWORD=... node probe.js /trash /maintenance ... (synthetic data only).
// Optional: KENNY_URL, CHROME_PATH, PLAYWRIGHT_MODULE, TL=1 for the mutation timeline.
// Exits 1 if a route replaces its prerendered content with a loading state or fewer fields when the circuit starts.
const { chromium } = require(process.env.PLAYWRIGHT_MODULE || 'playwright');
const B = process.env.KENNY_URL || 'http://localhost:5080';
const routes = process.argv.slice(2);
let bad = false;
const init = () => {
  window.__s = []; window.__cls = 0;
  new PerformanceObserver(l => { for (const e of l.getEntries()) if (!e.hadRecentInput) window.__cls += e.value; })
    .observe({ type: 'layout-shift', buffered: true });
  const snap = () => {
    const m = document.querySelector('main') || document.body;
    if (!m) return;
    window.__s.push({ t: Math.round(performance.now()), len: m.innerText.length,
      spin: m.querySelectorAll('.spinner,[aria-busy=true]').length,
      inputs: m.querySelectorAll('input,select,textarea').length });
  };
  new MutationObserver(snap).observe(document, { subtree: true, childList: true, characterData: true, attributes: false });
};
(async () => {
  const br = await chromium.launch({ executablePath: process.env.CHROME_PATH, args: ['--no-sandbox'] });
  const ctx = await br.newContext({ viewport: { width: 1280, height: 800 } });
  const pg = await ctx.newPage();
  await pg.goto(B + '/sign-in');
  await pg.fill('#username', process.env.KENNY_USER); await pg.fill('#password', process.env.KENNY_PASSWORD);
  await Promise.all([pg.waitForURL(u => !u.pathname.startsWith('/sign-in')), pg.click('button[type=submit]')]);
  await pg.addInitScript(init);
  for (const r of routes) {
    await pg.goto(B + r, { waitUntil: 'load' });
    await pg.waitForTimeout(2500);
    const d = await pg.evaluate(() => ({ s: window.__s, cls: window.__cls }));
    const s = d.s; let max = 0, maxInputs = 0, seen = false, dip = null;
    for (const x of s) {
      if (seen && (x.len < 0.7 * max || x.spin > 0 || x.inputs < maxInputs)) { dip = x; break; }
      max = Math.max(max, x.len); maxInputs = Math.max(maxInputs, x.inputs);
      if (x.len >= 150) seen = true;
    }
    if (process.env.TL) console.log('  ' + r + ' ' + s.map(x => x.t + ':' + x.len + (x.spin ? 's' : '') + '/' + x.inputs).join(' '));
    if (dip) bad = true;
    console.log(`${r.padEnd(34)} samples=${String(s.length).padStart(3)} maxLen=${String(max).padStart(5)} cls=${d.cls.toFixed(3)} ${dip ? 'FLICKER ' + JSON.stringify(dip) : 'stable'}`);
  }
  await br.close();
  if (bad) process.exitCode = 1;
})();
