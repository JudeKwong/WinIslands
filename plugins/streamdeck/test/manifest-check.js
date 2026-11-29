#!/usr/bin/env node
/*
 * Offline manifest validation for the WinIslands Stream Deck plugin.
 *
 *   node plugins/streamdeck/test/manifest-check.js
 *
 * Verifies the manifest parses, every UUID is unique, every icon / image path
 * resolves to a real file (Stream Deck appends .png/.svg and discovers @2x),
 * and that CodePath / PropertyInspectorPath exist.
 */
'use strict';

const path = require('path');
const fs = require('fs');

const pluginDir = path.join(__dirname, '..', 'com.judekwong.winislands.sdPlugin');
const failures = [];

function check(name, ok, detail) {
  console.log((ok ? '  [ok] ' : '  [FAIL] ') + name + (detail ? ' — ' + detail : ''));
  if (!ok) failures.push(name);
}

function resolveImage(rel, label) {
  const base = path.join(pluginDir, rel);
  const candidates = [base + '.png', base + '.svg', base + '@2x.png', base + '@2x.svg'];
  const found = candidates.filter((f) => fs.existsSync(f));
  check(label + ' -> ' + rel, found.length > 0, found.map((f) => path.basename(f)).join(', ') || 'missing');
}

const manifestPath = path.join(pluginDir, 'manifest.json');
check('manifest.json parses', fs.existsSync(manifestPath));
const manifest = JSON.parse(fs.readFileSync(manifestPath, 'utf8'));

check('SDKVersion present', Number(manifest.SDKVersion) >= 2, String(manifest.SDKVersion));
check('OS includes Windows 10+', Array.isArray(manifest.OS) &&
  manifest.OS.some((o) => /windows/i.test(o.Platform) && Number(o.MinimumVersion) >= 10));
check('OS includes macOS 11+', Array.isArray(manifest.OS) &&
  manifest.OS.some((o) => /^(mac|macos|darwin)$/i.test(o.Platform) && Number(o.MinimumVersion) >= 11));
check('CodePath exists', fs.existsSync(path.join(pluginDir, manifest.CodePath)), manifest.CodePath);
check('PropertyInspectorPath exists', fs.existsSync(path.join(pluginDir, manifest.PropertyInspectorPath)),
  manifest.PropertyInspectorPath);
resolveImage(manifest.Icon, 'plugin icon');
resolveImage(manifest.CategoryIcon, 'category icon');

check('at least one action', Array.isArray(manifest.Actions) && manifest.Actions.length > 0,
  String((manifest.Actions || []).length));
const uuids = new Set();
for (const action of manifest.Actions || []) {
  check('action UUID unique: ' + action.UUID, !uuids.has(action.UUID));
  uuids.add(action.UUID);
  resolveImage(action.Icon, 'action icon ' + action.UUID);
  for (const state of action.States || []) resolveImage(state.Image, 'action state ' + action.UUID);
}

console.log(failures.length === 0 ? '\nStream Deck manifest: PASS' : '\nStream Deck manifest: ' + failures.length + ' failure(s)');
process.exit(failures.length === 0 ? 0 : 1);
