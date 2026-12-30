'use strict';
/**
 * Pure Node backend for the macOS Electron edition of HMD Launcher v1.2.0.
 * Kept free of Electron imports so it can be unit-tested on any OS.
 */
const fs = require('fs');
const os = require('os');
const path = require('path');
const http = require('http');
const https = require('https');
const crypto = require('crypto');
const { spawn, execFile } = require('child_process');
const { LittleSkinBridge, normalizeServer } = require('./little-skin-bridge');

const USER_AGENT = 'HMDLauncher/1.2.0 (macOS)';
const APP_VERSION = '1.2.0';

function expandHome(p) {
  if (!p) return '';
  let s = String(p).trim();
  if (s === '~') return os.homedir();
  if (s.startsWith('~/')) s = path.join(os.homedir(), s.slice(2));
  return s;
}

function uniqueExistingDirs(list) {
  const out = [];
  const seen = new Set();
  for (const dir of list) {
    if (!dir) continue;
    let full;
    try { full = path.resolve(dir); } catch { continue; }
    if (seen.has(full)) continue;
    try { if (fs.existsSync(full) && fs.statSync(full).isDirectory()) { seen.add(full); out.push(full); } } catch { /* ignore */ }
  }
  return out;
}

/* ---------------- Horizon data roots (mirror of backend::data_dir / data_location.rs) ---------------- */
function getRoots(settings = {}) {
  const home = os.homedir();
  const appSupport = path.join(home, 'Library', 'Application Support');
  let launcher = path.join(appSupport, 'horizon-launcher');
  let game = path.join(appSupport, 'horizon');
  let build = launcher;
  try {
    const locPath = path.join(appSupport, 'horizon-launcher-location', 'location.json');
    if (fs.existsSync(locPath)) {
      const doc = JSON.parse(fs.readFileSync(locPath, 'utf8'));
      const roots = doc && doc.roots ? doc.roots : doc;
      if (roots && typeof roots.launcher === 'string' && typeof roots.game === 'string' &&
          fs.existsSync(roots.launcher) && fs.existsSync(roots.game)) {
        launcher = roots.launcher;
        game = roots.game;
        build = typeof roots.build === 'string' ? roots.build : launcher;
      }
    }
  } catch { /* fall back to default */ }
  if (settings.gameDir) {
    const gd = expandHome(settings.gameDir);
    try {
      if (gd && fs.existsSync(gd) && fs.statSync(gd).isDirectory()) game = gd;
    } catch { /* ignore */ }
  }
  return { launcher, game, build, versionsDir: path.join(launcher, 'versions') };
}

function looksLikeVersionDir(dir) {
  try {
    return fs.existsSync(path.join(dir, 'horizon-client')) && fs.statSync(path.join(dir, 'horizon-client')).isFile();
  } catch { return false; }
}

function appPathFromBinary(bin) {
  const marker = '.app' + path.sep + 'Contents' + path.sep + 'MacOS' + path.sep;
  const idx = bin.indexOf(marker);
  if (idx >= 0) return bin.slice(0, idx + 4);
  return '';
}

function findOfficialLauncher(settings = {}) {
  const home = os.homedir();
  const candidates = [];
  const seen = new Set();
  const add = (binary, appPath = '') => {
    if (!binary) return;
    let full;
    try { full = path.resolve(expandHome(binary)); } catch { return; }
    if (seen.has(full)) return;
    try { if (!fs.existsSync(full) || !fs.statSync(full).isFile()) return; } catch { return; }
    seen.add(full);
    candidates.push({ binary: full, appPath: appPath || appPathFromBinary(full) });
  };
  const addLocation = (raw) => {
    if (!raw) return;
    const full = path.resolve(expandHome(raw));
    let st;
    try { st = fs.statSync(full); } catch { return; }
    if (st.isFile()) { add(full); return; }
    if (!st.isDirectory()) return;
    if (full.toLowerCase().endsWith('.app')) {
      add(path.join(full, 'Contents', 'MacOS', 'horizon-launcher'), full);
      return;
    }
    const app = path.join(full, 'Horizon.app');
    add(path.join(app, 'Contents', 'MacOS', 'horizon-launcher'), app);
    add(path.join(full, 'Horizon Launcher.app', 'Contents', 'MacOS', 'horizon-launcher'), path.join(full, 'Horizon Launcher.app'));
    add(path.join(full, 'horizon-launcher'));
  };

  addLocation(settings.horizonPath);
  addLocation(path.join(home, 'Applications', 'Horizon.app'));
  addLocation('/Applications/Horizon.app');
  addLocation(path.join(home, 'Applications', 'Horizon Launcher.app'));
  addLocation('/Applications/Horizon Launcher.app');
  addLocation(path.join(home, 'Applications', 'horizon-launcher'));
  addLocation(path.join(home, 'Library', 'Application Support', 'horizon-launcher', 'horizon-launcher'));
  return candidates[0] || null;
}

function gameVersionAt(dir) {
  try {
    const lock = JSON.parse(fs.readFileSync(path.join(dir, 'research-lock.json'), 'utf8'));
    const v = lock && lock.minecraft && lock.minecraft.version;
    if (typeof v === 'string' && v) return v;
  } catch { /* fall through */ }
  try {
    const resRoot = path.join(dir, '.local', 'horizon-client');
    const subs = fs.readdirSync(resRoot).map((name) => path.join(resRoot, name))
      .filter((p) => {
        try { return fs.statSync(p).isDirectory() && (fs.existsSync(path.join(p, 'horizon-resources.json')) || fs.existsSync(path.join(p, 'asset-index.json'))); }
        catch { return false; }
      })
      .sort((a, b) => fs.statSync(b).mtimeMs - fs.statSync(a).mtimeMs);
    if (subs[0]) return path.basename(subs[0]);
  } catch { /* ignore */ }
  return '';
}

function buildInstall(versionDir, gameHome) {
  const mcVersion = gameVersionAt(versionDir);
  if (!mcVersion) throw new Error(`版本目录 ${path.basename(versionDir)} 缺少 research-lock.json，且找不到已准备的资源目录`);
  const resDir = path.join(versionDir, '.local', 'horizon-client', mcVersion);
  if (!fs.existsSync(resDir)) throw new Error(`版本 ${path.basename(versionDir)} 缺少资源目录 .local/horizon-client/${mcVersion}`);
  if (!fs.existsSync(path.join(resDir, 'horizon-resources.json')) && !fs.existsSync(path.join(resDir, 'asset-index.json'))) {
    throw new Error(`版本 ${path.basename(versionDir)} 的资源尚未准备完成（缺少 horizon-resources.json）`);
  }
  const bareClient = path.join(versionDir, 'horizon-client');
  if (!fs.existsSync(bareClient)) throw new Error(`版本 ${path.basename(versionDir)} 缺少 horizon-client 可执行文件`);
  // macOS 官方启动器会在版本目录里建立 Horizon.app（里面是 horizon-client 的硬链接），
  // 从 bundle 内启动可以让 Dock / Cmd+Tab 正确显示 Horizon 图标；没有 bundle 时退回裸二进制。
  const bundleClient = path.join(versionDir, 'Horizon.app', 'Contents', 'MacOS', 'horizon-client');
  let client = bareClient;
  try { if (fs.existsSync(bundleClient) && fs.statSync(bundleClient).isFile()) client = bundleClient; } catch { /* ignore */ }
  return {
    tag: path.basename(versionDir),
    versionDir,
    client,
    resourcesDir: resDir,
    gameHome,
    mcVersion,
  };
}

function locateGame(settings = {}) {
  const roots = getRoots(settings);
  let gameHome = roots.game;
  const versionRoots = [];
  const directDirs = [];
  const reasons = [];

  if (settings.gameDir) {
    const gd = path.resolve(expandHome(settings.gameDir));
    if (looksLikeVersionDir(gd)) {
      directDirs.push(gd);
      gameHome = roots.game;
    } else {
      if (fs.existsSync(gd)) gameHome = gd;
      versionRoots.push(path.join(gd, 'versions'));
      versionRoots.push(path.join(path.dirname(gd), 'launcher', 'versions'));
      versionRoots.push(path.join(path.dirname(gd), 'versions'));
    }
  }
  versionRoots.push(roots.versionsDir);
  // location.json 可能在使用自定义位置；始终也检查默认位置
  versionRoots.push(path.join(os.homedir(), 'Library', 'Application Support', 'horizon-launcher', 'versions'));

  const candidates = [];
  for (const dir of directDirs) candidates.push({ dir, mtime: fs.statSync(dir).mtimeMs });
  for (const vr of uniqueExistingDirs(versionRoots)) {
    let entries = [];
    try { entries = fs.readdirSync(vr, { withFileTypes: true }); } catch { continue; }
    for (const ent of entries) {
      if (!ent.isDirectory()) continue;
      if (ent.name.startsWith('.') || ent.name.includes('.staging-')) continue;
      const dir = path.join(vr, ent.name);
      if (!looksLikeVersionDir(dir)) continue;
      candidates.push({ dir, mtime: fs.statSync(dir).mtimeMs });
    }
  }
  candidates.sort((a, b) => b.mtime - a.mtime);
  for (const c of candidates) {
    try {
      return buildInstall(c.dir, gameHome);
    } catch (e) {
      reasons.push(e.message);
    }
  }
  let msg;
  if (!candidates.length) {
    msg = '未找到 Horizon 游戏本体（horizon-client）。请先在 Horizon 官方启动器中安装游戏并准备资源，或在“设置”中指定解压后的 Nightly 游戏目录。';
  } else {
    msg = '找到了 Horizon 游戏本体，但还没有可用的资源目录。请先运行一次 Horizon 官方启动器完成资源准备。';
    if (reasons.length) msg += ' 详情：' + reasons[0];
  }
  const err = new Error(msg);
  err.code = 'GAME_NOT_FOUND';
  throw err;
}

function detectEnv(settings = {}) {
  const roots = getRoots(settings);
  const official = findOfficialLauncher(settings);
  let game = null;
  let gameError = '';
  try { game = locateGame(settings); } catch (e) { gameError = e.message; }
  return {
    platform: 'macos',
    arch: process.arch === 'arm64' ? 'arm64' : 'x64',
    horizonInstalled: !!official,
    launcherPath: official ? (official.appPath || official.binary) : '',
    launcherBinary: official ? official.binary : '',
    gameInstalled: !!game,
    gamePath: game ? game.client : '',
    versionDir: game ? game.versionDir : '',
    gameHome: game ? game.gameHome : roots.game,
    dataDir: roots.launcher,
    versionsDir: roots.versionsDir,
    gameError: game ? '' : gameError,
  };
}

/* ---------------- HTTP helpers ---------------- */
function rawHttpGet(url, { headers = {}, timeoutMs = 30000, maxBytes = 96 * 1024 * 1024, redirects = 6 } = {}) {
  return new Promise((resolve, reject) => {
    const go = (u, left) => {
      let parsed;
      try { parsed = new URL(u); } catch (e) { reject(new Error('无效链接：' + u)); return; }
      const lib = parsed.protocol === 'https:' ? https : http;
      const req = lib.get(parsed, {
        headers: Object.assign({ 'User-Agent': USER_AGENT, 'Accept': '*/*' }, headers),
      }, (res) => {
        const tHeaders = Date.now();
        const status = res.statusCode || 0;
        if ([301, 302, 303, 307, 308].includes(status) && res.headers.location) {
          res.resume();
          if (left <= 0) { reject(new Error('重定向次数过多')); return; }
          let next;
          try { next = new URL(res.headers.location, parsed).toString(); } catch { reject(new Error('重定向地址无效')); return; }
          go(next, left - 1);
          return;
        }
        const chunks = [];
        let size = 0;
        res.on('data', (c) => {
          size += c.length;
          if (size > maxBytes) { req.destroy(new Error('响应内容过大')); return; }
          chunks.push(c);
        });
        res.on('end', () => resolve({
          status, headers: res.headers, body: Buffer.concat(chunks), url: parsed.toString(), firstByteMs: tHeaders - start,
        }));
        res.on('error', reject);
      });
      const start = Date.now();
      req.on('error', (e) => reject(new Error('网络错误：' + e.message)));
      req.setTimeout(timeoutMs, () => req.destroy(new Error('请求超时')));
    };
    go(url, redirects);
  });
}

async function httpGetBuffer(url, { headers = {}, timeoutMs = 30000, maxBytes = 96 * 1024 * 1024 } = {}) {
  try {
    const r = await rawHttpGet(url, { headers, timeoutMs, maxBytes });
    if (r.status < 200 || r.status >= 300) {
      return { ok: false, status: r.status, bytes: new Uint8Array(), error: `HTTP ${r.status}` };
    }
    const bytes = new Uint8Array(r.body.buffer, r.body.byteOffset, r.body.byteLength);
    return { ok: true, status: r.status, bytes, error: '' };
  } catch (e) {
    return { ok: false, status: 0, bytes: new Uint8Array(), error: e.message || String(e) };
  }
}

async function httpText(method, url, headers = {}, body = null, timeoutMs = 30000) {
  // POST is used only by the renderer's Yggdrasil login; GETs are the common path.
  if ((method || 'GET').toUpperCase() === 'GET') {
    const r = await httpGetBuffer(url, { headers, timeoutMs, maxBytes: 24 * 1024 * 1024 });
    if (!r.ok) return { ok: false, status: r.status, text: '', error: r.error };
    const text = Buffer.from(r.bytes).toString('utf8');
    return { ok: true, status: r.status, text, error: '' };
  }
  try {
    const ctrl = new AbortController();
    const timer = setTimeout(() => ctrl.abort(), timeoutMs || 30000);
    const resp = await fetch(url, {
      method: String(method).toUpperCase(),
      headers: Object.assign({ 'User-Agent': USER_AGENT }, headers || {}),
      body: body == null ? undefined : String(body),
      signal: ctrl.signal,
      redirect: 'follow',
    });
    const text = await resp.text();
    clearTimeout(timer);
    return { ok: resp.ok, status: resp.status, text, error: resp.ok ? '' : `HTTP ${resp.status}` };
  } catch (e) {
    return { ok: false, status: 0, text: '', error: e.name === 'AbortError' ? '请求超时' : (e.message || String(e)) };
  }
}

async function probeUrl(url, timeoutMs = 12000) {
  const t0 = Date.now();
  try {
    const r = await rawHttpGet(url, { timeoutMs, maxBytes: 5 * 1024 * 1024 });
    const totalMs = Math.max(1, Date.now() - t0);
    if (r.status < 200 || r.status >= 300) {
      return { ok: false, status: r.status, latencyMs: r.firstByteMs, bytesPerSec: 0, bytes: r.body.length, error: `HTTP ${r.status}` };
    }
    return {
      ok: true, status: r.status, latencyMs: Math.max(1, r.firstByteMs),
      bytesPerSec: Math.round(r.body.length / (totalMs / 1000)), bytes: r.body.length, error: '',
    };
  } catch (e) {
    return { ok: false, status: 0, latencyMs: 0, bytesPerSec: 0, bytes: 0, error: e.message === '请求超时' ? '超时' : (e.message || String(e)) };
  }
}

function streamDownload(url, dest, { onProgress = null, timeoutMs = 60000, redirects = 8 } = {}) {
  return new Promise((resolve, reject) => {
    const started = Date.now();
    const go = (u, left) => {
      let parsed;
      try { parsed = new URL(u); } catch { reject(new Error('无效下载链接')); return; }
      if (!/^https?:$/.test(parsed.protocol)) { reject(new Error('仅支持 http/https 下载')); return; }
      const lib = parsed.protocol === 'https:' ? https : http;
      const req = lib.get(parsed, { headers: { 'User-Agent': USER_AGENT, 'Accept': '*/*' } }, (res) => {
        const status = res.statusCode || 0;
        if ([301, 302, 303, 307, 308].includes(status) && res.headers.location) {
          res.resume();
          if (left <= 0) { reject(new Error('重定向次数过多')); return; }
          let next;
          try { next = new URL(res.headers.location, parsed).toString(); } catch { reject(new Error('重定向地址无效')); return; }
          go(next, left - 1);
          return;
        }
        if (status !== 200) {
          let b = '';
          res.on('data', (c) => { if (b.length < 400) b += c.toString('utf8'); });
          res.on('end', () => reject(new Error(`HTTP ${status}${b ? '：' + b.replace(/\s+/g, ' ').slice(0, 160) : ''}`)));
          return;
        }
        const total = parseInt(res.headers['content-length'] || '0', 10) || 0;
        const hash = crypto.createHash('sha256');
        let received = 0, lastEmit = 0, settled = false;
        const out = fs.createWriteStream(dest);
        const fail = (err) => {
          if (settled) return;
          settled = true;
          try { res.destroy(); } catch { /* ignore */ }
          try { out.destroy(); } catch { /* ignore */ }
          try { fs.rmSync(dest, { force: true }); } catch { /* ignore */ }
          reject(err);
        };
        res.on('data', (chunk) => {
          received += chunk.length;
          hash.update(chunk);
          if (!out.write(chunk)) res.pause();
          const now = Date.now();
          if (onProgress && (now - lastEmit > 160 || (total > 0 && received === total))) {
            lastEmit = now;
            const elapsed = Math.max(0.05, (now - started) / 1000);
            onProgress({ received, total, speed: Math.round(received / elapsed), phase: 'download' });
          }
        });
        res.on('error', fail);
        res.on('aborted', () => fail(new Error('下载连接中断')));
        out.on('error', fail);
        out.on('drain', () => res.resume());
        res.on('end', () => {
          out.end(() => {
            if (settled) return;
            settled = true;
            resolve({ bytes: received, total, sha256: hash.digest('hex') });
          });
        });
      });
      req.on('error', (e) => reject(new Error('网络错误：' + e.message)));
      req.setTimeout(timeoutMs, () => req.destroy(new Error('连接超时')));
    };
    go(url, redirects);
  });
}

async function downloadToFile(url, destPath, { sha256 = '', onProgress = null, timeoutMs = 60000 } = {}) {
  fs.mkdirSync(path.dirname(destPath), { recursive: true });
  const tmp = destPath + '.part';
  try { fs.rmSync(tmp, { force: true }); } catch { /* ignore */ }
  let result;
  try {
    result = await streamDownload(url, tmp, { onProgress, timeoutMs });
  } catch (e) {
    try { fs.rmSync(tmp, { force: true }); } catch { /* ignore */ }
    throw e;
  }
  if (sha256) {
    onProgress && onProgress({ received: result.bytes, total: result.bytes, phase: 'verify' });
    if (result.sha256.toLowerCase() !== String(sha256).toLowerCase()) {
      try { fs.rmSync(tmp, { force: true }); } catch { /* ignore */ }
      throw new Error(`SHA-256 校验失败（期望 ${String(sha256).slice(0, 16)}…，实际 ${result.sha256.slice(0, 16)}…），文件可能被镜像篡改或下载不完整`);
    }
  }
  try { fs.renameSync(tmp, destPath); } catch (e) {
    try { fs.rmSync(destPath, { force: true }); fs.renameSync(tmp, destPath); } catch { try { fs.rmSync(tmp, { force: true }); } catch { /* ignore */ } throw e; }
  }
  return { path: destPath, bytes: result.bytes, sha256: result.sha256, verified: !!sha256 };
}

function safeFileName(name, fallback = 'download.bin') {
  let base = String(name || '').replace(/[\\/:*?"<>|\x00-\x1f]/g, '_').replace(/^\.+/, '').trim();
  if (!base) base = fallback;
  if (base.length > 180) {
    const ext = path.extname(base).slice(0, 16);
    base = base.slice(0, 180 - ext.length) + ext;
  }
  return base;
}

async function handleDownload({ url, fileName, subdir = '', sha256 = '', id = '', downloadsDir, onProgress = null }) {
  try {
    const base = downloadsDir || path.join(os.homedir(), 'Downloads');
    const safeSub = String(subdir || '').split(/[\\/]+/).filter((s) => s && s !== '.' && s !== '..').join(path.sep);
    const dir = path.join(base, 'HMDLauncher', safeSub);
    const dest = path.join(dir, safeFileName(fileName));
    const res = await downloadToFile(url, dest, { sha256, onProgress });
    return {
      ok: true, path: res.path, bytes: res.bytes, verified: res.verified,
      message: `下载完成并已校验 SHA-256：${res.path}`,
    };
  } catch (e) {
    return { ok: false, error: e.message || String(e) };
  }
}

/* ---------------- Official launcher install ---------------- */
function runFile(bin, args, opts = {}) {
  return new Promise((resolve, reject) => {
    execFile(bin, args, Object.assign({ timeout: 120000, maxBuffer: 16 * 1024 * 1024 }, opts), (err, stdout, stderr) => {
      if (err) {
        const detail = String(stderr || stdout || '').trim().slice(0, 400);
        reject(new Error(`${path.basename(bin)} 执行失败：${err.message}${detail ? '（' + detail + '）' : ''}`));
      } else resolve({ stdout: String(stdout || ''), stderr: String(stderr || '') });
    });
  });
}

function findAppInDir(dir, depth = 0) {
  if (depth > 3) return '';
  let entries = [];
  try { entries = fs.readdirSync(dir, { withFileTypes: true }); } catch { return ''; }
  for (const ent of entries) {
    if (ent.isDirectory() && ent.name.endsWith('.app')) return path.join(dir, ent.name);
  }
  for (const ent of entries) {
    if (!ent.isDirectory() || ent.name === '__MACOSX') continue;
    const found = findAppInDir(path.join(dir, ent.name), depth + 1);
    if (found) return found;
  }
  return '';
}

async function installOfficialLauncher(payload = {}, { onProgress = null } = {}) {
  const { url, fileName = 'Horizon.zip', sha256 = '', version = '', arch = '' } = payload;
  const home = os.homedir();
  const appsDir = path.join(home, 'Applications');
  fs.mkdirSync(appsDir, { recursive: true });
  const destApp = path.join(appsDir, 'Horizon.app');
  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'hmd-horizon-install-'));
  const zipPath = path.join(tmpDir, safeFileName(fileName, 'Horizon.zip'));
  const extractDir = path.join(tmpDir, 'extract');
  const report = (p) => { try { onProgress && onProgress(p); } catch { /* ignore */ } };
  let backup = '';
  try {
    report({ phase: 'download', received: 0, total: 0 });
    const dl = await downloadToFile(url, zipPath, { sha256, onProgress: report });
    report({ phase: 'install', received: dl.bytes, total: dl.bytes });
    fs.mkdirSync(extractDir, { recursive: true });
    const useDitto = process.platform === 'darwin' && fs.existsSync('/usr/bin/ditto');
    if (useDitto) {
      await runFile('/usr/bin/ditto', ['-x', '-k', zipPath, extractDir]);
    } else {
      await runFile('/usr/bin/unzip', ['-q', '-o', zipPath, '-d', extractDir]);
    }
    const appSrc = findAppInDir(extractDir);
    if (!appSrc) throw new Error('压缩包内未找到 Horizon.app，可能下载到的不是官方 macOS 启动器包');
    if (fs.existsSync(destApp)) {
      backup = destApp + '.bak-' + Date.now();
      fs.renameSync(destApp, backup);
    }
    if (useDitto) {
      await runFile('/usr/bin/ditto', [appSrc, destApp]);
    } else {
      fs.cpSync(appSrc, destApp, { recursive: true });
    }
    try { fs.chmodSync(path.join(destApp, 'Contents', 'MacOS', 'horizon-launcher'), 0o755); } catch { /* ignore */ }
    if (process.platform === 'darwin') {
      try { await runFile('/usr/bin/xattr', ['-dr', 'com.apple.quarantine', destApp]); } catch { /* ignore */ }
    }
    if (backup) { try { fs.rmSync(backup, { recursive: true, force: true }); } catch { /* ignore */ } backup = ''; }
    return {
      ok: true, path: destApp, version,
      message: `Horizon 官方启动器${version ? ' ' + version : ''} 已安装到 ${destApp}`,
    };
  } catch (e) {
    // 如果覆盖失败，尽量恢复旧版本
    if (backup && fs.existsSync(backup)) {
      try {
        if (fs.existsSync(destApp)) fs.rmSync(destApp, { recursive: true, force: true });
        fs.renameSync(backup, destApp);
        backup = '';
      } catch { /* ignore */ }
    }
    return { ok: false, error: e.message || String(e) };
  } finally {
    if (backup) { try { fs.rmSync(backup, { recursive: true, force: true }); } catch { /* ignore */ } }
    try { fs.rmSync(tmpDir, { recursive: true, force: true }); } catch { /* ignore */ }
  }
}

/* ---------------- Launching ---------------- */
function cleanEnvForGame(baseEnv) {
  const env = Object.assign({}, baseEnv || process.env);
  for (const key of [
    'HORIZON_API_DISCOVERY', 'HORIZON_SESSION_FILE', 'HORIZON_ACCOUNT_SESSIONS',
    'HORIZON_OFFLINE_SKIN', 'HORIZON_OFFLINE_SKIN_MODEL', 'HORIZON_OFFLINE_CAPE',
    'MC_DEBUG_DEFAULT_SKIN_OVERRIDE', 'ELECTRON_RUN_AS_NODE',
  ]) delete env[key];
  return env;
}

function writeDataUrlPng(dataUrl, dest) {
  const prefix = 'data:image/png;base64,';
  if (!dataUrl || typeof dataUrl !== 'string' || !dataUrl.startsWith(prefix)) return false;
  try {
    const buf = Buffer.from(dataUrl.slice(prefix.length), 'base64');
    if (buf.length < 64) return false;
    fs.writeFileSync(dest, buf);
    return true;
  } catch { return false; }
}

function spawnAndReport(program, args, { cwd, env, cleanup = null, timeoutMs = 1500, successMessage, failurePrefix = '游戏进程启动失败' }) {
  return new Promise((resolve) => {
    let output = '';
    let child;
    let settled = false;
    const append = (d) => {
      if (output.length < 16000) output += d.toString('utf8');
    };
    const finish = (res) => {
      if (settled) return;
      settled = true;
      clearTimeout(timer);
      resolve(res);
    };
    try {
      child = spawn(program, args, {
        cwd: cwd && fs.existsSync(cwd) ? cwd : os.homedir(),
        env,
        stdio: ['ignore', 'pipe', 'pipe'],
        detached: true,
      });
    } catch (e) {
      if (cleanup) { try { cleanup(); } catch { /* ignore */ } }
      resolve({ ok: false, error: `${failurePrefix}：${e.message || e}` });
      return;
    }
    let cleaned = false;
    const runCleanup = () => {
      if (cleaned) return;
      cleaned = true;
      if (cleanup) { try { cleanup(); } catch { /* ignore */ } }
    };
    const tail = () => output.trim().split(/\r?\n/).filter(Boolean).slice(-10).join('\n').slice(0, 1600);
    const timer = setTimeout(() => {
      if (settled) return;
      try { child.unref(); } catch { /* ignore */ }
      finish({ ok: true, pid: child.pid, message: successMessage || `已启动（PID ${child.pid}）` });
    }, timeoutMs);
    child.stdout.on('data', append);
    child.stderr.on('data', append);
    child.on('error', (err) => {
      runCleanup();
      finish({ ok: false, error: `${failurePrefix}：${err.message || err}`, detail: tail() });
    });
    child.on('exit', (code, signal) => {
      runCleanup();
      if (!settled) {
        const detail = tail();
        const reason = code === 0 ? '进程立即退出（代码 0）' : `进程退出（${code != null ? '代码 ' + code : '信号 ' + signal}）`;
        let err = `${failurePrefix}：${reason}`;
        if (/No Microsoft account signed in/i.test(detail)) err = 'Horizon 官方启动器尚未登录 Microsoft 正版账号，请先在官方启动器中完成登录';
        else if (/No Minecraft|owns Minecraft|does not own/i.test(detail)) err = '当前 Microsoft 账号没有购买 Minecraft: Java Edition，或官方启动器尚未完成正版验证';
        else if (/not prepared|prepare/i.test(detail)) err = 'Horizon 游戏资源尚未准备完成，请先在官方启动器中完成资源准备';
        finish({ ok: false, error: err, detail });
      }
    });
  });
}

async function launchOfficial(account, settings, server, log) {
  const official = findOfficialLauncher(settings);
  if (!official) {
    return { ok: false, error: '未找到 Horizon 官方启动器。请先在“下载安装”页面下载并安装官方启动器，或在“设置”中填写 Horizon.app 路径。' };
  }
  const args = ['play'];
  if (server && server.trim()) args.push('--server', server.trim());
  log(`正版账户：调用 Horizon 官方启动器完成 Microsoft 登录校验并启动游戏（HMD 不读取、不保存令牌）`);
  log('官方启动器：' + official.binary);
  log('命令：horizon-launcher ' + args.join(' '));
  const env = cleanEnvForGame(process.env);
  const res = await spawnAndReport(official.binary, args, {
    cwd: official.appPath ? path.dirname(official.appPath) : path.dirname(official.binary),
    env, timeoutMs: 1800,
    successMessage: 'Horizon 官方启动器已启动',
    failurePrefix: 'Horizon 官方启动器启动失败',
  });
  if (res.ok) res.message = `Horizon 官方启动器已启动（PID ${res.pid}），正在校验 Microsoft 正版账号并拉起游戏`;
  return res;
}

async function launchGame(payload = {}, { log = () => {}, platform = 'darwin' } = {}) {
  const account = payload.account || {};
  const settings = payload.settings || {};
  const server = typeof settings.server === 'string' ? settings.server.trim() : '';
  const logs = [];
  const logLine = (msg) => { logs.push(String(msg)); try { log(msg); } catch { /* ignore */ } };

  if (account.kind === 'official') {
    return launchOfficial(account, settings, server, logLine);
  }
  if (account.kind === 'offline') {
    if (!/^[A-Za-z0-9_]{1,16}$/.test(String(account.name || ''))) {
      return { ok: false, error: '离线账户名不合法（1–16 位，仅字母、数字、下划线）' };
    }
  } else if (account.kind !== 'yggdrasil') {
    return { ok: false, error: '未知账户类型：' + String(account.kind || '') };
  }

  let install;
  try {
    install = locateGame(settings);
  } catch (e) {
    return { ok: false, error: e.message || String(e) };
  }
  logLine(`已定位游戏版本：${install.tag} · Minecraft ${install.mcVersion}`);
  logLine(`游戏程序：${install.client}`);
  try { fs.mkdirSync(install.gameHome, { recursive: true }); } catch { /* ignore */ }

  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'hmd-launch-'));
  let bridge = null;
  let sessionFile = '';
  let cleaned = false;
  const cleanup = async () => {
    if (cleaned) return;
    cleaned = true;
    try { if (bridge) await bridge.close(); } catch { /* ignore */ }
    bridge = null;
    try { fs.rmSync(tmpDir, { recursive: true, force: true }); } catch { /* ignore */ }
  };

  try {
    const env = cleanEnvForGame(process.env);
    env.HORIZON_HOME = install.gameHome;
    // 避免把 Launcher 自身的渲染兼容变量传给游戏
    for (const k of ['LIBGL_ALWAYS_SOFTWARE', 'GALLIUM_DRIVER', 'WEBKIT_DISABLE_DMABUF_RENDERER', 'WEBKIT_DISABLE_COMPOSITING_MODE']) delete env[k];

    const skinPath = path.join(tmpDir, 'skin.png');
    if (writeDataUrlPng(account.skinDataUrl, skinPath)) {
      env.HORIZON_OFFLINE_SKIN = skinPath;
      env.HORIZON_OFFLINE_SKIN_MODEL = account.skinModel === 'slim' ? 'slim' : 'classic';
    }
    const capePath = path.join(tmpDir, 'cape.png');
    if (writeDataUrlPng(account.capeDataUrl, capePath)) env.HORIZON_OFFLINE_CAPE = capePath;

    const args = ['--resources', install.resourcesDir, '--game-dir', install.gameHome, '--home', install.gameHome];
    if (account.kind === 'offline') {
      args.push('--name', account.name);
      logLine(`离线账户：${account.name} · UUID ${account.uuid || ''}`);
    } else {
      if (!account.accessToken) {
        await cleanup();
        return { ok: false, error: '第三方账户令牌缺失，请在“账户与皮肤”页重新登录 LittleSkin' };
      }
      sessionFile = path.join(tmpDir, 'session.json');
      const sessionPayload = {
        name: account.name,
        uuid: account.uuid,
        access_token: account.accessToken,
        user_type: 'msa',
      };
      fs.writeFileSync(sessionFile, JSON.stringify(sessionPayload), { encoding: 'utf8', mode: 0o600 });
      args.push('--session-file', sessionFile);
      const authServer = normalizeServer(account.authServer || account.server);
      bridge = new LittleSkinBridge(authServer, logLine);
      const baseUrl = await bridge.start();
      env.HORIZON_API_DISCOVERY = baseUrl + '/discovery';
      logLine(`第三方账户：${account.name} · UUID ${account.uuid} · ${authServer}`);
    }
    if (server) {
      args.push('--server', server);
      logLine(`直连服务器：${server}`);
    }
    logLine(`启动命令：${path.basename(install.client)} ${args.join(' ')}`);

    // 玩家人工设置的游戏目录优先；否则使用 Horizon 默认 game_home
    const res = await spawnAndReport(install.client, args, {
      cwd: install.gameHome,
      env,
      cleanup: () => { cleanup().catch(() => {}); },
      timeoutMs: 1400,
      successMessage: `已启动 Horizon（PID ${''}）`,
      failurePrefix: 'Horizon 启动失败',
    });
    if (res.ok) {
      res.message = account.kind === 'yggdrasil'
        ? `已启动 Horizon（PID ${res.pid}）· LittleSkin 本地认证桥运行中，请保持 HMD Launcher 打开`
        : `已启动 Horizon（PID ${res.pid}）`;
      logLine(res.message);
    } else {
      await cleanup();
      res.detail = [res.detail, logs.slice(-6).join('\n')].filter(Boolean).join('\n');
    }
    return res;
  } catch (e) {
    await cleanup();
    return { ok: false, error: '启动失败：' + (e.message || String(e)), detail: logs.slice(-8).join('\n') };
  }
}

async function openOfficialLauncher(payload = {}) {
  const official = findOfficialLauncher({ horizonPath: payload.horizonPath || '' });
  if (!official) {
    return { ok: false, error: '未找到 Horizon 官方启动器。请在“下载安装”页面下载并安装官方启动器，或在“设置”中填写 Horizon.app 路径。' };
  }
  try {
    if (official.appPath && process.platform === 'darwin' && fs.existsSync('/usr/bin/open')) {
      const child = spawn('/usr/bin/open', ['-na', official.appPath], { detached: true, stdio: 'ignore' });
      child.unref();
    } else {
      const child = spawn(official.binary, [], { cwd: path.dirname(official.binary), detached: true, stdio: 'ignore' });
      child.unref();
    }
    return { ok: true, message: '已打开 Horizon 官方启动器，请在其中完成 Microsoft 正版账号登录' };
  } catch (e) {
    return { ok: false, error: '无法打开 Horizon 官方启动器：' + (e.message || String(e)) };
  }
}

module.exports = {
  APP_VERSION, USER_AGENT,
  expandHome, getRoots, findOfficialLauncher, locateGame, detectEnv,
  httpText, httpGetBuffer, probeUrl, downloadToFile, handleDownload, safeFileName,
  installOfficialLauncher, launchGame, openOfficialLauncher,
  _internal: { rawHttpGet, streamDownload, writeDataUrlPng, spawnAndReport, cleanEnvForGame },
};