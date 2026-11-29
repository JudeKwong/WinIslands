#!/usr/bin/env node
/*
 * WinIslands Stream Deck plugin.
 *
 * Talks to the local WinIslands "上岛 API" (default http://127.0.0.1:9840) and to the
 * Stream Deck host over its local WebSocket. No npm dependencies: the RFC 6455 client
 * below is intentionally minimal so the plugin runs on the Node bundled with Stream Deck.
 */
'use strict';

const net = require('net');
const crypto = require('crypto');
const http = require('http');
const { execFile } = require('child_process');

/* ------------------------------------------------------------------ *
 * Minimal WebSocket client (text frames + ping/pong, no extensions)
 * ------------------------------------------------------------------ */
class MiniWebSocket {
  constructor(url, handlers) {
    this.handlers = handlers || {};
    this.buffer = Buffer.alloc(0);
    this.open = false;
    this.closed = false;
    const m = /^ws:\/\/([^/:]+):(\d+)(\/.*)?$/.exec(url);
    if (!m) throw new Error('unsupported websocket url: ' + url);
    this.host = m[1];
    this.port = Number(m[2]);
    this.path = m[3] || '/';
    this._connect();
  }

  _connect() {
    const key = crypto.randomBytes(16).toString('base64');
    this.socket = net.connect(this.port, this.host, () => {
      const req =
        'GET ' + this.path + ' HTTP/1.1\r\n' +
        'Host: ' + this.host + ':' + this.port + '\r\n' +
        'Upgrade: websocket\r\n' +
        'Connection: Upgrade\r\n' +
        'Sec-WebSocket-Key: ' + key + '\r\n' +
        'Sec-WebSocket-Version: 13\r\n\r\n';
      this.socket.write(req);
    });
    this.socket.on('error', (err) => {
      this.closed = true;
      if (this.handlers.onError) this.handlers.onError(err);
    });
    this.socket.on('close', () => {
      this.closed = true;
      if (this.handlers.onClose) this.handlers.onClose();
    });
    this.socket.on('data', (chunk) => this._onData(chunk));
  }

  _onData(chunk) {
    this.buffer = Buffer.concat([this.buffer, chunk]);
    if (!this.open) {
      const end = this.buffer.indexOf('\r\n\r\n');
      if (end < 0) return;
      const head = this.buffer.slice(0, end).toString('latin1');
      this.buffer = this.buffer.slice(end + 4);
      if (!/^HTTP\/1\.1 101/i.test(head)) {
        if (this.handlers.onError) this.handlers.onError(new Error('handshake failed: ' + head.split('\r\n')[0]));
        this.socket.end();
        return;
      }
      this.open = true;
      if (this.handlers.onOpen) this.handlers.onOpen();
    }
    this._drain();
  }

  _drain() {
    while (this.buffer.length >= 2) {
      const b0 = this.buffer[0];
      const b1 = this.buffer[1];
      const fin = (b0 & 0x80) !== 0;
      const opcode = b0 & 0x0f;
      const masked = (b1 & 0x80) !== 0;
      let len = b1 & 0x7f;
      let offset = 2;
      if (len === 126) {
        if (this.buffer.length < 4) return;
        len = this.buffer.readUInt16BE(2);
        offset = 4;
      } else if (len === 127) {
        if (this.buffer.length < 10) return;
        const big = this.buffer.readBigUInt64BE(2);
        if (big > BigInt(16 * 1024 * 1024)) { this.close(); return; }
        len = Number(big);
        offset = 10;
      }
      let mask = null;
      if (masked) {
        if (this.buffer.length < offset + 4) return;
        mask = this.buffer.slice(offset, offset + 4);
        offset += 4;
      }
      if (this.buffer.length < offset + len) return;
      const payload = Buffer.from(this.buffer.slice(offset, offset + len));
      if (mask) for (let i = 0; i < payload.length; i++) payload[i] ^= mask[i & 3];
      this.buffer = this.buffer.slice(offset + len);

      if (opcode === 0x8) { this.close(); return; }
      if (opcode === 0x9) { this._sendFrame(0xA, payload); continue; }
      if (opcode === 0xA) continue;
      if (opcode === 0x1 || opcode === 0x0) {
        if (fin && this.handlers.onMessage) this.handlers.onMessage(payload.toString('utf8'));
      }
    }
  }

  _sendFrame(opcode, payload) {
    if (!this.socket || this.socket.destroyed) return;
    const data = Buffer.isBuffer(payload) ? payload : Buffer.from(String(payload), 'utf8');
    const len = data.length;
    let header;
    if (len < 126) {
      header = Buffer.alloc(2);
      header[1] = 0x80 | len;
    } else if (len < 65536) {
      header = Buffer.alloc(4);
      header[1] = 0x80 | 126;
      header.writeUInt16BE(len, 2);
    } else {
      header = Buffer.alloc(10);
      header[1] = 0x80 | 127;
      header.writeBigUInt64BE(BigInt(len), 2);
    }
    header[0] = 0x80 | opcode;
    const mask = crypto.randomBytes(4);
    const masked = Buffer.alloc(len);
    for (let i = 0; i < len; i++) masked[i] = data[i] ^ mask[i & 3];
    this.socket.write(Buffer.concat([header, mask, masked]));
  }

  send(text) { if (this.open) this._sendFrame(0x1, text); }
  close() { try { if (this.open) this._sendFrame(0x8, Buffer.alloc(0)); } catch (_) {} try { this.socket.end(); } catch (_) {} this.closed = true; }
}

/* ------------------------------------------------------------------ *
 * WinIslands REST client
 * ------------------------------------------------------------------ */
class IslandApi {
  constructor(options) {
    this.host = options.host || '127.0.0.1';
    this.port = Number(options.port) || 9840;
    this.token = options.token || '';
  }

  request(method, path, body) {
    return new Promise((resolve, reject) => {
      const payload = body === undefined ? null : Buffer.from(JSON.stringify(body), 'utf8');
      const headers = { Accept: 'application/json' };
      if (payload) {
        headers['Content-Type'] = 'application/json; charset=utf-8';
        headers['Content-Length'] = payload.length;
      }
      if (this.token) headers['X-WinIslands-Token'] = this.token;
      const req = http.request({ host: this.host, port: this.port, path, method, headers, timeout: 8000 }, (res) => {
        let data = '';
        res.setEncoding('utf8');
        res.on('data', (c) => { data += c; });
        res.on('end', () => {
          let parsed = null;
          try { parsed = data ? JSON.parse(data) : null; } catch (_) { parsed = { raw: data }; }
          if (res.statusCode >= 200 && res.statusCode < 300) resolve(parsed);
          else reject(new Error('HTTP ' + res.statusCode + ': ' + (parsed && (parsed.error || parsed.raw) || '')));
        });
      });
      req.on('timeout', () => req.destroy(new Error('timeout')));
      req.on('error', reject);
      if (payload) req.write(payload);
      req.end();
    });
  }

  health() { return this.request('GET', '/v1/health'); }
  status() { return this.request('GET', '/v1/status'); }
  push(card) { return this.request('POST', '/v3/island/push', card); }
  action(name) { return this.request('POST', '/v1/action', { action: name }); }
}

/* ------------------------------------------------------------------ *
 * Stream Deck plumbing
 * ------------------------------------------------------------------ */
const ACTION_PUSH = 'com.judekwong.winislands.push';
const ACTION_CLIPBOARD = 'com.judekwong.winislands.clipboard';
const ACTION_RUN = 'com.judekwong.winislands.action';

const DEFAULT_SETTINGS = {
  title: '完成任务',
  body: '来自 Stream Deck',
  icon: '\uE73E',
  type: 'success',
  duration: 30,
  action: 'next-page',
};

function parseArgs(argv) {
  const out = {};
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i];
    if (a.startsWith('-')) out[a.slice(1)] = argv[i + 1];
  }
  return out;
}

function readClipboard() {
  return new Promise((resolve) => {
    if (process.platform === 'darwin') {
      // macOS 11+ 自带 pbpaste，无需额外依赖或权限。
      return execFile('/usr/bin/pbpaste', [], { timeout: 3000 },
        (err, stdout) => resolve(err ? '' : String(stdout || '').replace(/\r\n/g, '\n').trim()));
    }
    if (process.platform !== 'win32') return resolve('');
    execFile('powershell.exe', ['-NoProfile', '-NonInteractive', '-Command', 'Get-Clipboard -Raw'], { timeout: 3000, windowsHide: true },
      (err, stdout) => resolve(err ? '' : String(stdout || '').replace(/\r\n/g, '\n').trim()));
  });
}

class Plugin {
  constructor(args) {
    this.uuid = args.pluginUUID;
    this.registerEvent = args.registerEvent;
    this.contexts = new Map();
    this.global = { port: 9840, token: '' };
    this.ws = new MiniWebSocket('ws://127.0.0.1:' + args.port, {
      onOpen: () => this.ws.send(JSON.stringify({ event: this.registerEvent, uuid: this.uuid })),
      onMessage: (text) => this.onMessage(text),
      onError: (err) => console.error('[streamdeck] ws error: ' + err.message),
    });
  }

  api(settings) {
    const s = settings || {};
    return new IslandApi({ port: s.port || this.global.port, token: s.token || this.global.token });
  }

  onMessage(text) {
    let msg;
    try { msg = JSON.parse(text); } catch (_) { return; }
    switch (msg.event) {
      case 'willAppear':
        this.contexts.set(msg.context, { action: msg.action, settings: Object.assign({}, DEFAULT_SETTINGS, msg.payload && msg.payload.settings) });
        break;
      case 'didReceiveSettings':
        if (this.contexts.has(msg.context)) this.contexts.get(msg.context).settings = Object.assign({}, DEFAULT_SETTINGS, msg.payload && msg.payload.settings);
        break;
      case 'willDisappear':
        this.contexts.delete(msg.context);
        break;
      case 'didReceiveGlobalSettings':
        this.global = Object.assign({ port: 9840, token: '' }, msg.payload && msg.payload.settings);
        break;
      case 'keyDown':
        this.run(msg.context, msg.action, msg.payload && msg.payload.settings);
        break;
      case 'sendToPlugin':
        this.onPropertyInspector(msg);
        break;
      default:
        break;
    }
  }

  send(obj) { this.ws.send(JSON.stringify(obj)); }

  async run(context, action, settings) {
    const merged = Object.assign({}, DEFAULT_SETTINGS, settings || {});
    try {
      if (action === ACTION_PUSH) {
        await this.api(merged).push({
          title: merged.title || '完成任务',
          body: merged.body || '',
          icon: merged.icon || '\uE73E',
          type: merged.type || 'success',
          duration_seconds: Number(merged.duration) || 30,
        });
      } else if (action === ACTION_CLIPBOARD) {
        const text = await readClipboard();
        if (!text) throw new Error('剪贴板是空的');
        const lines = text.split('\n').filter((l) => l.trim().length > 0);
        await this.api(merged).push({
          title: (lines[0] || '剪贴板').slice(0, 80),
          body: lines.slice(1).join('\n').slice(0, 240),
          icon: '\uE77F',
          duration_seconds: Number(merged.duration) || 30,
        });
      } else if (action === ACTION_RUN) {
        await this.api(merged).action(merged.action || 'next-page');
      } else {
        throw new Error('未知动作 ' + action);
      }
      this.send({ event: 'showOk', context });
    } catch (err) {
      console.error('[streamdeck] ' + (err && err.message));
      this.send({ event: 'showAlert', context });
      this.setTitle(context, '连接失败');
      setTimeout(() => this.setTitle(context, ''), 2500);
    }
  }

  setTitle(context, title) { this.send({ event: 'setTitle', context, payload: { title, target: 0 } }); }

  onPropertyInspector(msg) {
    const payload = msg.payload || {};
    if (payload.type === 'testConnection') {
      this.api(payload.settings).health()
        .then((h) => this.send({ event: 'sendToPropertyInspector', action: msg.action, payload: { type: 'testResult', ok: true, message: '已连接 · ' + (h.app || 'WinIslands') + ' ' + (h.version || '') } }))
        .catch((e) => this.send({ event: 'sendToPropertyInspector', action: msg.action, payload: { type: 'testResult', ok: false, message: '连接失败：' + e.message } }));
    }
  }
}

/* ------------------------------------------------------------------ *
 * Self test (no Stream Deck needed): node plugin.js --selftest [port]
 * ------------------------------------------------------------------ */
async function selfTest(port) {
  const api = new IslandApi({ port: port || 9840 });
  const health = await api.health();
  console.log('health:', JSON.stringify(health));
  const id = 'streamdeck-selftest-' + Date.now();
  const pushed = await api.push({ id, title: 'Stream Deck 自检', body: 'plugin.js --selftest', icon: '\uE73E', duration_seconds: 30 });
  console.log('push:', JSON.stringify(pushed));
  const status = await api.status();
  console.log('status:', JSON.stringify(status));
  const removed = await api.request('DELETE', '/v1/island/push/' + encodeURIComponent(id));
  console.log('remove:', JSON.stringify(removed));
  console.log('selftest ok');
}

if (require.main === module) {
  const argv = process.argv.slice(2);
  if (argv[0] === '--selftest') {
    selfTest(argv[1]).catch((e) => { console.error('selftest failed: ' + e.message); process.exit(1); });
  } else {
    const args = parseArgs(argv);
    if (!args.port || !args.pluginUUID) {
      console.error('usage: node plugin.js -port <port> -pluginUUID <uuid> -registerEvent <event> -info <json>');
      process.exit(2);
    }
    new Plugin(args);
  }
}

module.exports = { MiniWebSocket, IslandApi, selfTest };