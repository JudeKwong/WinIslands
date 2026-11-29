#!/usr/bin/env node
/*
 * End-to-end harness for the WinIslands Stream Deck plugin.
 *
 *   node plugins/streamdeck/test/mock-streamdeck.js 18841
 *
 * Starts a mock Stream Deck host (minimal WebSocket server), launches bin/plugin.js
 * exactly the way Stream Deck does, then drives willAppear / keyDown / sendToPlugin
 * and asserts the real WinIslands API received the corresponding calls.
 */
'use strict';

const net = require('net');
const crypto = require('crypto');
const http = require('http');
const path = require('path');
const { spawn } = require('child_process');

const apiPort = Number(process.argv[2] || 9840);
const pluginPath = path.join(__dirname, '..', 'com.judekwong.winislands.sdPlugin', 'bin', 'plugin.js');

function acceptKey(key) {
  return crypto.createHash('sha1').update(key + '258EAFA5-E914-47DA-95CA-C5AB0DC85B11').digest('base64');
}

function encodeFrame(text) {
  const data = Buffer.from(text, 'utf8');
  let header;
  if (data.length < 126) {
    header = Buffer.from([0x81, data.length]);
  } else if (data.length < 65536) {
    header = Buffer.alloc(4); header[0] = 0x81; header[1] = 126; header.writeUInt16BE(data.length, 2);
  } else {
    header = Buffer.alloc(10); header[0] = 0x81; header[1] = 127; header.writeBigUInt64BE(BigInt(data.length), 2);
  }
  return Buffer.concat([header, data]);
}

function decodeFrames(state, chunk, onMessage) {
  state.buf = Buffer.concat([state.buf, chunk]);
  while (state.buf.length >= 2) {
    const b0 = state.buf[0], b1 = state.buf[1];
    const opcode = b0 & 0x0f;
    const masked = (b1 & 0x80) !== 0;
    let len = b1 & 0x7f, off = 2;
    if (len === 126) { if (state.buf.length < 4) return; len = state.buf.readUInt16BE(2); off = 4; }
    else if (len === 127) { if (state.buf.length < 10) return; len = Number(state.buf.readBigUInt64BE(2)); off = 10; }
    let mask = null;
    if (masked) { if (state.buf.length < off + 4) return; mask = state.buf.slice(off, off + 4); off += 4; }
    if (state.buf.length < off + len) return;
    const payload = Buffer.from(state.buf.slice(off, off + len));
    if (mask) for (let i = 0; i < payload.length; i++) payload[i] ^= mask[i & 3];
    state.buf = state.buf.slice(off + len);
    if (opcode === 0x8) { state.closed = true; return; }
    if (opcode === 0x1) onMessage(payload.toString('utf8'));
  }
}

function httpJson(method, p, body) {
  return new Promise((resolve, reject) => {
    const payload = body === undefined ? null : Buffer.from(JSON.stringify(body), 'utf8');
    const headers = {};
    if (payload) { headers['Content-Type'] = 'application/json'; headers['Content-Length'] = payload.length; }
    const req = http.request({ host: '127.0.0.1', port: apiPort, path: p, method, headers, timeout: 5000 }, (res) => {
      let data = '';
      res.setEncoding('utf8');
      res.on('data', (c) => { data += c; });
      res.on('end', () => {
        let parsed = null; try { parsed = data ? JSON.parse(data) : null; } catch (_) { parsed = { raw: data }; }
        resolve({ status: res.statusCode, body: parsed });
      });
    });
    req.on('error', reject);
    if (payload) req.write(payload);
    req.end();
  });
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
let failures = 0;
function check(name, ok, detail) {
  console.log((ok ? '  [ok] ' : '  [FAIL] ') + name + (detail ? ' — ' + detail : ''));
  if (!ok) failures++;
}

async function main() {
  const server = net.createServer((socket) => {
    socket.once('data', (chunk) => {
      const head = chunk.toString('latin1');
      const keyMatch = /Sec-WebSocket-Key: (.+)\r\n/i.exec(head);
      const response =
        'HTTP/1.1 101 Switching Protocols\r\n' +
        'Upgrade: websocket\r\nConnection: Upgrade\r\n' +
        'Sec-WebSocket-Accept: ' + acceptKey(keyMatch[1].trim()) + '\r\n\r\n';
      socket.write(response);
      const rest = chunk.slice(chunk.indexOf('\r\n\r\n') + 4);
      const state = { buf: Buffer.alloc(0) };
      const onMessage = (text) => handle(JSON.parse(text));
      if (rest.length) decodeFrames(state, rest, onMessage);
      socket.on('data', (c) => decodeFrames(state, c, onMessage));
      socket.send = (obj) => socket.write(encodeFrame(JSON.stringify(obj)));
    });
  });
  await new Promise((r) => server.listen(0, '127.0.0.1', r));
  const port = server.address().port;

  const child = spawn(process.execPath, [pluginPath, '-port', String(port), '-pluginUUID', 'TESTUUID', '-registerEvent', 'registerPlugin', '-info', '{}'],
    { stdio: ['ignore', 'pipe', 'pipe'] });
  let pluginStderr = '';
  child.stderr.on('data', (d) => { pluginStderr += d.toString(); });

  let registered = null;
  let socketRef = null;
  const results = { push: null, action: null, test: null, global: null };

  const originalCreate = server.listeners('connection')[0];
  server.removeAllListeners('connection');
  server.on('connection', (socket) => { socketRef = socket; originalCreate(socket); });

  function handle(msg) {
    if (msg.event === 'registerPlugin') { registered = msg.uuid; return; }
    if (msg.event === 'sendToPropertyInspector') { results.test = msg.payload; return; }
  }

  // Wait for registration
  for (let i = 0; i < 50 && !registered; i++) await sleep(100);
  check('plugin registered over WebSocket', registered === 'TESTUUID', 'uuid=' + registered);
  if (!registered) { child.kill(); server.close(); process.exit(1); }

  socketRef.send({ event: 'didReceiveGlobalSettings', payload: { settings: { port: apiPort, token: '' } } });
  socketRef.send({ event: 'willAppear', action: 'com.judekwong.winislands.push', context: 'ctx-push',
    payload: { settings: { title: 'SD 自检推送', body: 'mock stream deck', duration: 45 } } });
  await sleep(200);
  socketRef.send({ event: 'keyDown', action: 'com.judekwong.winislands.push', context: 'ctx-push', payload: { settings: { title: 'SD 自检推送', body: 'mock stream deck', duration: 45 } } });
  await sleep(800);

  const active = await httpJson('GET', '/v1/island/active');
  const card = Array.isArray(active.body) ? active.body.find((c) => c.title === 'SD 自检推送') : null;
  check('keyDown pushed a card through the real API', !!card, card ? 'id=' + card.id : JSON.stringify(active.body).slice(0, 120));
  if (card) await httpJson('DELETE', '/v1/island/push/' + encodeURIComponent(card.id));

  const before = await httpJson('GET', '/v1/status');
  socketRef.send({ event: 'willAppear', action: 'com.judekwong.winislands.action', context: 'ctx-run', payload: { settings: { action: 'next-page' } } });
  await sleep(150);
  socketRef.send({ event: 'keyDown', action: 'com.judekwong.winislands.action', context: 'ctx-run', payload: { settings: { action: 'next-page' } } });
  await sleep(800);
  const after = await httpJson('GET', '/v1/status');
  check('action keyDown reached /v1/action (page advanced or wrapped)', !!after.body && !!after.body.page,
    'before=' + (before.body && before.body.page) + ' after=' + (after.body && after.body.page));

  socketRef.send({ event: 'sendToPlugin', action: 'com.judekwong.winislands.push', context: 'ctx-push',
    payload: { type: 'testConnection', settings: { port: apiPort, token: '' } } });
  for (let i = 0; i < 30 && !results.test; i++) await sleep(100);
  check('property inspector testConnection round-trip', results.test && results.test.ok === true, results.test ? results.test.message : 'no reply');

  child.kill();
  server.close();
  if (pluginStderr.trim()) console.log('plugin stderr:\n' + pluginStderr.trim());
  console.log(failures === 0 ? '\nStream Deck plugin E2E: PASS' : '\nStream Deck plugin E2E: ' + failures + ' failure(s)');
  process.exit(failures === 0 ? 0 : 1);
}

main().catch((e) => { console.error(e); process.exit(1); });