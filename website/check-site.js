#!/usr/bin/env node
/*
 * Static checks for the WinIslands website (#42).
 *
 *   node website/check-site.js
 *
 * - every local href/src resolves to an existing file (relative paths only)
 * - no root-absolute internal links ("/foo") that break GitHub Pages subpaths
 * - every download CTA points at the GitHub Releases page
 * - key content (download cards, FAQ, changelog) exists in static HTML so it works without JS
 */
'use strict';

const fs = require('fs');
const path = require('path');

const root = __dirname;
const releases = 'https://github.com/JudeKwong/WinIslands/releases';
const failures = [];
function check(name, ok, detail) {
  console.log((ok ? '  [ok] ' : '  [FAIL] ') + name + (detail ? ' — ' + detail : ''));
  if (!ok) failures.push(name);
}

const pages = fs.readdirSync(root).filter((f) => f.endsWith('.html'));

for (const page of pages) {
  const file = path.join(root, page);
  const html = fs.readFileSync(file, 'utf8');
  check(page + ' has <title>', /<title>[^<]+<\/title>/.test(html));

  const refs = [...html.matchAll(/(?:href|src)="([^"]+)"/g)].map((m) => m[1]);
  let missing = [];
  let absolute = [];
  for (const ref of refs) {
    if (/^(https?:|mailto:|data:|#|javascript:)/i.test(ref)) continue;
    if (ref.startsWith('/')) { absolute.push(ref); continue; }
    const clean = ref.split('#')[0].split('?')[0];
    if (!clean) continue;
    if (!fs.existsSync(path.join(root, clean))) missing.push(ref);
  }
  check(page + ' local refs exist', missing.length === 0, missing.join(', '));
  check(page + ' uses relative paths', absolute.length === 0, absolute.join(', '));
}

const index = fs.readFileSync(path.join(root, 'index.html'), 'utf8');
const downloadSection = index.slice(index.indexOf('id="download"'), index.indexOf('id="changelog"'));
check('download section exists', downloadSection.length > 0);
const dlButtons = [...downloadSection.matchAll(/<a[^>]*class="[^"]*btn[^"]*"[^>]*href="([^"]+)"/g)].map((m) => m[1]);
check('three download CTAs present', dlButtons.length === 3, String(dlButtons.length));
check('all download CTAs go to GitHub Releases', dlButtons.every((h) => h === releases), dlButtons.filter((h) => h !== releases).join(', '));
check('unified Windows filename documented', /WinIslands-\d+\.\d+\.\d+-for-Windows\.exe/.test(downloadSection));
check('Apple Silicon macOS filename documented', /WinIslands-\d+\.\d+\.\d+-for-MacOS-Apple-Silicon\.dmg/.test(downloadSection));
check('Intel macOS filename documented', /WinIslands-\d+\.\d+\.\d+-for-MacOS-Intel\.dmg/.test(downloadSection));
check('no legacy per-arch package names', !/(osx-|macos11-|-win-x64|-win-arm64|Setup-)/i.test(downloadSection));
check('no direct binary asset links', !/href="[^"]*\.(exe|zip|dmg|msi)"/i.test(index));
check('no-JS fallback note present', /<noscript>/.test(index));
check('static feature / download / changelog sections', /id="features"/.test(index) && /id="download"/.test(index) && /id="changelog"/.test(index));
check('no leftover scratch promo page', !fs.existsSync(path.join(root, 'promo.html')));

console.log(failures.length === 0 ? '\nWebsite checks: PASS' : '\nWebsite checks: ' + failures.length + ' failure(s)');
process.exit(failures.length === 0 ? 0 : 1);
