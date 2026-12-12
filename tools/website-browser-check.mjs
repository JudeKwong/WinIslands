import fs from 'node:fs/promises';
import path from 'node:path';

const args = process.argv.slice(2);
function arg(name, fallback) {
  const i = args.indexOf('--' + name);
  return i >= 0 && args[i + 1] ? args[i + 1] : fallback;
}
const url = arg('url', 'http://127.0.0.1:8765/');
const cdpBase = arg('cdp', 'http://127.0.0.1:9223');
const screenshotRel = arg('screenshot', 'output/playwright/website-changelog.png');
const screenshot = path.resolve(process.cwd(), screenshotRel);
const releaseData = JSON.parse(await fs.readFile(path.resolve(process.cwd(), 'website/data/releases.json'), 'utf8'));
const expectedReleases = releaseData.releases.length;

const failures = [];
function check(name, ok, detail = '') {
  console.log((ok ? '  [ok] ' : '  [FAIL] ') + name + (detail ? ' - ' + detail : ''));
  if (!ok) failures.push(name);
}
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

const tabRes = await fetch(cdpBase + '/json/new?' + encodeURIComponent(url), { method: 'PUT' });
if (!tabRes.ok) throw new Error('cannot create browser tab: HTTP ' + tabRes.status);
const tab = await tabRes.json();
const ws = new WebSocket(tab.webSocketDebuggerUrl);
await new Promise((resolve, reject) => {
  ws.onopen = resolve;
  ws.onerror = () => reject(new Error('CDP websocket failed'));
});
let seq = 0;
const pending = new Map();
ws.onmessage = (event) => {
  const message = JSON.parse(event.data);
  if (!message.id || !pending.has(message.id)) return;
  const item = pending.get(message.id);
  pending.delete(message.id);
  if (message.error) item.reject(new Error(JSON.stringify(message.error)));
  else item.resolve(message.result);
};
function cdp(method, params = {}) {
  return new Promise((resolve, reject) => {
    const id = ++seq;
    pending.set(id, { resolve, reject });
    ws.send(JSON.stringify({ id, method, params }));
  });
}
async function evaluate(expression) {
  const result = await cdp('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true });
  if (result.exceptionDetails) throw new Error(result.exceptionDetails.text || 'page evaluation failed');
  return result.result.value;
}
async function waitFor(expression, timeout = 8000) {
  const started = Date.now();
  while (Date.now() - started < timeout) {
    if (await evaluate(expression)) return true;
    await sleep(120);
  }
  return false;
}

try {
  await cdp('Page.enable');
  await cdp('Runtime.enable');
  await cdp('Emulation.setDeviceMetricsOverride', { width: 1440, height: 1100, deviceScaleFactor: 1, mobile: false });
  await cdp('Page.reload', { ignoreCache: true });
  check('release cards load', await waitFor(`document.querySelectorAll('#releaseList .release').length === ${expectedReleases}`), String(await evaluate("document.querySelectorAll('#releaseList .release').length")));

  const initial = await evaluate(`(() => ({
    title: document.title,
    cards: document.querySelectorAll('.dl-card[data-os]').length,
    recommended: document.querySelectorAll('.dl-card.is-recommended').length,
    recommendedOs: document.querySelector('.dl-card.is-recommended')?.getAttribute('data-os') || '',
    releases: document.querySelectorAll('#releaseList .release').length,
    firstVersion: document.querySelector('#releaseList .release .release-version')?.textContent || '',
    updated: document.getElementById('releaseUpdated')?.textContent || ''
  }))()`);
  check('page title present', Boolean(initial.title), initial.title);
  check('three platform cards present', initial.cards === 3, String(initial.cards));
  check('Windows card recommended in Windows browser', initial.recommended === 1 && initial.recommendedOs === 'windows', initial.recommendedOs);
  check(expectedReleases + ' releases rendered', initial.releases === expectedReleases, String(initial.releases));
  check('newest release is 3.2.4', initial.firstVersion === 'v3.2.4', initial.firstVersion);
  check('release updated date rendered', initial.updated.includes('数据更新于'), initial.updated);

  await evaluate(`(() => { const i = document.getElementById('releaseSearch'); i.value = 'macOS 11'; i.dispatchEvent(new Event('input', { bubbles: true })); })()`);
  await sleep(250);
  const filtered = await evaluate("document.querySelectorAll('#releaseList .release').length");
  check('release search filters', filtered > 0 && filtered < expectedReleases, String(filtered));

  await evaluate(`(() => { const i = document.getElementById('releaseSearch'); i.value = 'zzzz-no-match'; i.dispatchEvent(new Event('input', { bubbles: true })); })()`);
  await sleep(250);
  const noResult = await evaluate("document.querySelector('.release-no-results')?.textContent || ''");
  check('no-result message shown', noResult.includes('没有匹配'), noResult);

  await evaluate(`(() => { const i = document.getElementById('releaseSearch'); i.value = ''; i.dispatchEvent(new Event('input', { bubbles: true })); document.querySelector('[data-release-lang="en"]').click(); })()`);
  await sleep(300);
  const english = await evaluate(`({
    link: document.querySelector('.release-link')?.textContent || '',
    summary: document.querySelector('.release-summary')?.textContent || '',
    placeholder: document.getElementById('releaseSearch')?.placeholder || '',
    active: document.querySelector('[data-release-lang="en"]')?.classList.contains('is-active') || false,
    recommended: document.querySelector('.dl-recommend')?.textContent || ''
  })`);
  check('English release link', english.link.includes('View on GitHub'), english.link);
  check('English release summary', english.summary.includes('(Stable)'), english.summary);
  check('English search placeholder', english.placeholder.includes('Search'), english.placeholder);
  check('English button active', english.active === true);
  check('recommendation badge switches language', english.recommended.includes('Recommended'), english.recommended);

  await evaluate("document.querySelector('[data-release-lang=\"zh\"]').click()");
  await sleep(250);
  const chinese = await evaluate(`({ detail: document.querySelector('.release-link')?.textContent || '', summary: document.querySelector('.release-summary')?.textContent || '' })`);
  check('Chinese release link restored', chinese.detail.includes('GitHub Release'), chinese.detail);
  check('Chinese summary restored', chinese.summary.includes('正式版'), chinese.summary);

  await evaluate("(() => { document.documentElement.style.scrollBehavior = 'auto'; const el = document.getElementById('changelog'); const y = el.getBoundingClientRect().top + window.scrollY - 64; window.scrollTo(0, y); })()");
  await sleep(1200);
  const visual = await evaluate(`(() => { const el = document.getElementById('changelog'); const r = el.getBoundingClientRect(); const cs = getComputedStyle(el); const card = document.querySelector('#releaseList .release'); const cr = card?.getBoundingClientRect(); return { top: Math.round(r.top), height: Math.round(r.height), opacity: cs.opacity, cards: document.querySelectorAll('#releaseList .release').length, firstCardTop: cr ? Math.round(cr.top) : -1 }; })()`);
  check('changelog scrolled into view', visual.top >= 0 && visual.top < 180, JSON.stringify(visual));
  check('changelog visible height', visual.height > 400, String(visual.height));
  check('changelog not transparent', Number(visual.opacity) > 0.95, visual.opacity);
  check('first release card visible', visual.firstCardTop > visual.top && visual.firstCardTop < 500, String(visual.firstCardTop));
  const shot = await cdp('Page.captureScreenshot', { format: 'png', captureBeyondViewport: false });
  await fs.mkdir(path.dirname(screenshot), { recursive: true });
  await fs.writeFile(screenshot, Buffer.from(shot.data, 'base64'));
  check('screenshot captured', true, screenshot);
} finally {
  try { await fetch(cdpBase + '/json/close/' + tab.id); } catch { /* ignore */ }
  await sleep(100);
}

console.log(failures.length ? '\nWebsite browser checks: ' + failures.length + ' failure(s)' : '\nWebsite browser checks: PASS');
process.exitCode = failures.length ? 1 : 0;
await sleep(250);
