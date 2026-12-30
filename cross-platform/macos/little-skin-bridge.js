'use strict';
/**
 * Localhost-only bridge that speaks the Minecraft services discovery protocol and forwards
 * session-server calls (join / profile) to a Yggdrasil server such as LittleSkin.
 * Node port of the Windows HMD-Launcher LittleSkinBridge.cs, so the unmodified macOS
 * horizon-client can complete authlib-injector-compatible online-mode joins.
 */
const http = require('http');

function normalizeServer(raw) {
  let s = String(raw || '').trim();
  if (!s) s = 'https://littleskin.cn/api/yggdrasil';
  if (!/^https?:\/\//i.test(s)) s = 'https://' + s;
  s = s.replace(/\/+$/, '');
  s = s.replace(/\/authserver$/i, '');
  return s;
}

class LittleSkinBridge {
  constructor(authServer, log = () => {}) {
    this.authServer = normalizeServer(authServer);
    this.log = log;
    this.server = null;
    this.baseUrl = '';
  }

  async start() {
    this.server = http.createServer((req, res) => {
      this.handle(req, res).catch((err) => {
        this.log(`LittleSkin 桥请求失败：${err && err.message ? err.message : err}`);
        try { this.send(res, 500, { error: 'InternalError' }); } catch { /* ignore */ }
      });
    });
    await new Promise((resolve, reject) => {
      this.server.once('error', reject);
      this.server.listen(0, '127.0.0.1', () => resolve());
    });
    const addr = this.server.address();
    this.baseUrl = `http://127.0.0.1:${addr.port}`;
    this.log(`LittleSkin 本地认证桥已启动：${this.baseUrl}`);
    return this.baseUrl;
  }

  async close() {
    if (!this.server) return;
    const srv = this.server;
    this.server = null;
    await new Promise((resolve) => { try { srv.close(() => resolve()); } catch { resolve(); } });
  }

  send(res, status, obj, raw = null) {
    if (status === 204) {
      res.writeHead(204, { 'Cache-Control': 'no-store', 'Connection': 'close' });
      res.end();
      return;
    }
    const body = raw != null ? raw : Buffer.from(JSON.stringify(obj), 'utf8');
    res.writeHead(status, {
      'Content-Type': 'application/json; charset=utf-8',
      'Content-Length': body.length,
      'Cache-Control': 'no-store',
      'Connection': 'close',
    });
    res.end(body);
  }

  readBody(req) {
    return new Promise((resolve, reject) => {
      const chunks = [];
      let size = 0;
      req.on('data', (c) => {
        size += c.length;
        if (size > 4 * 1024 * 1024) { reject(new Error('request body too large')); req.destroy(); return; }
        chunks.push(c);
      });
      req.on('end', () => resolve(Buffer.concat(chunks).toString('utf8')));
      req.on('error', reject);
    });
  }

  async fetchForward(url, options = {}) {
    const ctrl = new AbortController();
    const timer = setTimeout(() => ctrl.abort(), 20000);
    try {
      const resp = await fetch(url, {
        method: options.method || 'GET',
        headers: Object.assign({ 'User-Agent': 'HMDLauncher/1.2.0' }, options.headers || {}),
        body: options.body,
        signal: ctrl.signal,
        redirect: 'follow',
      });
      const text = await resp.text();
      return { status: resp.status, text };
    } finally {
      clearTimeout(timer);
    }
  }

  buildDiscovery() {
    const b = this.baseUrl;
    return {
      discovery: {
        session: {
          endpoints: {
            join: { uri: b + '/session/join' },
            verify: { uri: b + '/session/verify' },
            getProfileById: { uri: b + '/session/profile/{profileId}' },
          },
        },
        authentication: {
          endpoints: {
            getPublicKeys: { uri: b + '/publickeys' },
          },
        },
        profiles: {
          endpoints: {
            getByName: { uri: b + '/profile/name/{name}' },
            getTexture: {
              validUris: [
                'https://textures.minecraft.net/texture/{textureId}',
                'http://textures.minecraft.net/texture/{textureId}',
                'https://textures.littleskin.cn/',
                'http://textures.littleskin.cn/',
                'https://littleskin.cn/',
              ],
            },
          },
        },
        player: {
          endpoints: {
            getAttributes: { uri: b + '/attributes' },
            getCertificates: { uri: b + '/certificates' },
            getBlocklist: { uri: b + '/blocklist' },
            sendReport: { uri: b + '/report' },
          },
        },
      },
    };
  }

  async fetchPublicKeys() {
    try {
      const r = await this.fetchForward(this.authServer);
      if (r.status < 200 || r.status >= 300) return { profilePropertyKeys: [], playerCertificateKeys: [] };
      let doc;
      try { doc = JSON.parse(r.text); } catch { return { profilePropertyKeys: [], playerCertificateKeys: [] }; }
      let pem = typeof doc.signaturePublickey === 'string' ? doc.signaturePublickey : '';
      if (!pem && doc.meta && typeof doc.meta.signaturePublickey === 'string') pem = doc.meta.signaturePublickey;
      if (!pem) return { profilePropertyKeys: [], playerCertificateKeys: [] };
      const base64 = pem.split(/[\r\n]+/).map((l) => l.trim()).filter((l) => l && !l.startsWith('-----')).join('');
      if (!base64) return { profilePropertyKeys: [], playerCertificateKeys: [] };
      return { profilePropertyKeys: [{ publicKey: base64 }], playerCertificateKeys: [] };
    } catch (err) {
      this.log(`获取 LittleSkin 公钥失败：${err.message}`);
      return { profilePropertyKeys: [], playerCertificateKeys: [] };
    }
  }

  async handle(req, res) {
    const method = (req.method || 'GET').toUpperCase();
    const fullUrl = req.url || '/';
    const qIndex = fullUrl.indexOf('?');
    const pathOnly = qIndex >= 0 ? fullUrl.slice(0, qIndex) : fullUrl;
    const query = qIndex >= 0 ? fullUrl.slice(qIndex) : '';

    if (method === 'GET' && pathOnly === '/discovery') {
      this.send(res, 200, this.buildDiscovery());
      return;
    }
    if (method === 'GET' && pathOnly === '/publickeys') {
      this.send(res, 200, await this.fetchPublicKeys());
      return;
    }
    if (method === 'GET' && pathOnly === '/attributes') {
      this.send(res, 200, {
        privileges: {
          multiplayerServer: { enabled: true },
          multiplayerRealms: { enabled: false },
          onlineChat: { enabled: true },
          telemetry: { enabled: false },
        },
        profanityFilterPreferences: { enabled: false },
      });
      return;
    }
    if (method === 'GET' && pathOnly === '/blocklist') { this.send(res, 200, { blockedProfiles: [] }); return; }
    if (method === 'GET' && pathOnly === '/certificates') { this.send(res, 200, { playerCertificateKeys: [] }); return; }

    if (method === 'POST' && pathOnly === '/session/join') {
      const body = await this.readBody(req);
      try {
        const r = await this.fetchForward(this.authServer + '/sessionserver/session/minecraft/join', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json; charset=utf-8' },
          body,
        });
        if (r.status >= 200 && r.status < 300) {
          this.log('LittleSkin 会话验证：成功');
          this.send(res, 204, null);
        } else {
          this.log(`LittleSkin 会话验证失败：HTTP ${r.status}`);
          this.send(res, r.status, null, Buffer.from(r.text || '{}', 'utf8'));
        }
      } catch (err) {
        this.log(`LittleSkin 会话验证请求失败：${err.message}`);
        this.send(res, 503, { error: 'Unavailable', errorMessage: 'LittleSkin session server unreachable' });
      }
      return;
    }

    if (method === 'GET' && pathOnly.startsWith('/session/profile/')) {
      const id = pathOnly.slice('/session/profile/'.length);
      try {
        const r = await this.fetchForward(`${this.authServer}/sessionserver/session/minecraft/profile/${id}${query}`);
        this.send(res, r.status, null, Buffer.from(r.text || '', 'utf8'));
      } catch {
        this.send(res, 404, { error: 'NotFound' });
      }
      return;
    }

    if (method === 'GET' && pathOnly.startsWith('/profile/name/')) {
      const encoded = pathOnly.slice('/profile/name/'.length);
      let name = encoded;
      try { name = decodeURIComponent(encoded); } catch { /* keep */ }
      try {
        const r = await this.fetchForward(`${this.authServer}/api/users/profiles/minecraft/${encodeURIComponent(name)}`);
        if (r.status >= 200 && r.status < 300) {
          this.send(res, r.status, null, Buffer.from(r.text || '', 'utf8'));
        } else {
          this.send(res, 204, null);
        }
      } catch {
        this.send(res, 204, null);
      }
      return;
    }

    if (method === 'GET' && pathOnly === '/session/verify') { this.send(res, 204, null); return; }
    if (method === 'POST' && pathOnly === '/report') { await this.readBody(req); this.send(res, 204, null); return; }

    this.send(res, 404, { error: 'NotFound' });
  }
}

module.exports = { LittleSkinBridge, normalizeServer };