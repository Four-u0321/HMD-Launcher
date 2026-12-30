import { b64ToBytes } from './util.js';

const electron = typeof window !== 'undefined' ? window.hmdElectron : null;
const android = typeof window !== 'undefined' && window.AndroidHMD ? window.AndroidHMD : null;

export const PLATFORM = electron ? 'macos' : (android ? 'android' : 'web');
export const IS_ELECTRON = !!electron;
export const IS_ANDROID = !!android;

/* ---------- Android bridge helpers ---------- */
const androidPending = new Map();
let androidSeq = 0;
if (typeof window !== 'undefined') {
  window.__hmdCallback = (id, payload) => {
    const p = androidPending.get(id);
    if (!p) return;
    androidPending.delete(id);
    p.resolve(payload);
  };
}
function callAndroidWithTimeout(method, timeoutMs, ...args) {
  return new Promise((resolve, reject) => {
    const id = 'cb' + (++androidSeq);
    let settled = false;
    const timer = setTimeout(() => {
      if (settled) return;
      settled = true;
      androidPending.delete(id);
      reject(new Error('原生请求超时'));
    }, timeoutMs);
    const finish = (v) => {
      if (settled) return;
      settled = true;
      clearTimeout(timer);
      androidPending.delete(id);
      resolve(v);
    };
    const fail = (e) => {
      if (settled) return;
      settled = true;
      clearTimeout(timer);
      androidPending.delete(id);
      reject(e);
    };
    androidPending.set(id, { resolve: finish, reject: fail });
    try {
      window.AndroidHMD[method](id, ...args);
    } catch (e) {
      fail(e);
    }
  });
}
function callAndroid(method, ...args) {
  return callAndroidWithTimeout(method, 70000, ...args);
}
function callAndroidSync(method, ...args) {
  try {
    const raw = window.AndroidHMD[method](...args);
    if (!raw) return null;
    return typeof raw === 'string' ? JSON.parse(raw) : raw;
  } catch (e) {
    return { ok: false, error: String(e?.message || e) };
  }
}

/* ---------- generic fetch helpers ---------- */
async function jsFetchText(method, url, headers = {}, body = null, timeoutMs = 30000) {
  const ctrl = new AbortController();
  const timer = setTimeout(() => ctrl.abort(), timeoutMs);
  try {
    const res = await fetch(url, { method, headers, body, signal: ctrl.signal, cache: 'no-store', redirect: 'follow' });
    const text = await res.text();
    return { ok: res.ok, status: res.status, text, error: res.ok ? '' : `HTTP ${res.status}` };
  } catch (e) {
    return { ok: false, status: 0, text: '', error: e?.name === 'AbortError' ? '请求超时' : String(e?.message || e) };
  } finally {
    clearTimeout(timer);
  }
}

async function jsFetchBytes(url, timeoutMs = 45000) {
  const ctrl = new AbortController();
  const timer = setTimeout(() => ctrl.abort(), timeoutMs);
  try {
    const res = await fetch(url, { signal: ctrl.signal, cache: 'no-store', redirect: 'follow' });
    const buf = await res.arrayBuffer();
    return { ok: res.ok, status: res.status, bytes: new Uint8Array(buf), error: res.ok ? '' : `HTTP ${res.status}` };
  } catch (e) {
    return { ok: false, status: 0, bytes: new Uint8Array(), error: e?.name === 'AbortError' ? '请求超时' : String(e?.message || e) };
  } finally {
    clearTimeout(timer);
  }
}

async function jsProbe(url, timeoutMs = 12000) {
  const ctrl = new AbortController();
  const timer = setTimeout(() => ctrl.abort(), timeoutMs);
  const t0 = performance.now();
  try {
    const res = await fetch(url, { cache: 'no-store', signal: ctrl.signal, redirect: 'follow' });
    const latency = Math.round(performance.now() - t0);
    if (!res.ok) return { ok: false, status: res.status, latencyMs: latency, bytesPerSec: 0, bytes: 0, error: `HTTP ${res.status}` };
    const buf = await res.arrayBuffer();
    const totalMs = Math.max(1, performance.now() - t0);
    return { ok: true, status: res.status, latencyMs: latency, bytesPerSec: Math.round(buf.byteLength / (totalMs / 1000)), bytes: buf.byteLength, error: '' };
  } catch (e) {
    return { ok: false, status: 0, latencyMs: 0, bytesPerSec: 0, bytes: 0, error: e?.name === 'AbortError' ? '超时' : String(e?.message || e) };
  } finally {
    clearTimeout(timer);
  }
}

const downloadCallbacks = new Map();
const installCallbacks = new Map();
if (android && typeof window !== 'undefined') {
  window.__hmdDownloadProgress = (id, received, total, speed, phase) => {
    const cb = downloadCallbacks.get(id);
    if (cb) cb({ id, received, total, speed, phase });
  };
}
if (electron?.onDownloadProgress) {
  electron.onDownloadProgress((p) => {
    const cb = downloadCallbacks.get(p?.id) || installCallbacks.get(p?.id);
    if (cb) cb(p);
  });
}

export const native = {
  platform: PLATFORM,
  isElectron: IS_ELECTRON,
  isAndroid: IS_ANDROID,
  async info() {
    if (electron) return electron.info();
    if (android) {
      const d = callAndroidSync('deviceInfo') || {};
      return {
        platform: 'android', arch: d.arch || 'arm64', version: '1.2.0',
        dataDir: '应用私有存储 / 公共下载目录', device: d.model || 'Android', sdk: d.sdk || 0,
      };
    }
    return { platform: 'web', arch: 'x64', version: '1.2.0', dataDir: '浏览器本地存储（预览模式）', device: navigator.userAgent || '浏览器' };
  },
  async httpText(method, url, headers = {}, body = null, timeoutMs = 30000) {
    if (electron) {
      return electron.http({ method, url, headers, body, binary: false, timeoutMs });
    }
    if (android) {
      const r = await jsFetchText(method, url, headers, body, timeoutMs);
      if (r.status !== 0 || r.ok) return r;
      const fb = await callAndroid('http', method, url, JSON.stringify(headers || {}), body == null ? '' : String(body));
      return fb || { ok: false, status: 0, text: '', error: '网络请求失败' };
    }
    return jsFetchText(method, url, headers, body, timeoutMs);
  },
  async httpBytes(url, timeoutMs = 45000) {
    if (electron) {
      const r = await electron.http({ method: 'GET', url, headers: {}, body: null, binary: true, timeoutMs });
      if (!r?.ok) return { ok: false, status: r?.status || 0, bytes: new Uint8Array(), error: r?.error || '下载失败' };
      return { ok: true, status: r.status, bytes: b64ToBytes(r.base64 || ''), error: '' };
    }
    if (android) {
      const r = await jsFetchBytes(url, timeoutMs);
      if (r.status !== 0 || r.ok) return r;
      const fb = await callAndroid('httpBinary', url);
      if (fb?.ok) return { ok: true, status: fb.status || 200, bytes: b64ToBytes(fb.base64 || ''), error: '' };
      return { ok: false, status: 0, bytes: new Uint8Array(), error: fb?.error || r.error || '下载失败' };
    }
    return jsFetchBytes(url, timeoutMs);
  },
  async probe(url) {
    if (electron) return electron.probe(url);
    if (android) {
      const r = await jsProbe(url);
      if (r.status !== 0 || r.ok) return r;
      const fb = await callAndroid('probe', url);
      return fb || r;
    }
    return jsProbe(url);
  },
  async download({ url, fileName, subdir = '', sha256 = '', onProgress = null }) {
    if (electron) {
      const id = 'dl' + Date.now() + Math.random().toString(36).slice(2, 6);
      if (onProgress) downloadCallbacks.set(id, onProgress);
      try {
        const result = await electron.download({ id, url, fileName, subdir, sha256 });
        return result || { ok: false, error: '下载失败' };
      } finally {
        downloadCallbacks.delete(id);
      }
    }
    if (android) {
      // Android 原生下载器：支持进度回传、SHA-256 校验，并保存到 公共下载/HMDLauncher/<subdir>/
      const id = 'dl' + Date.now() + Math.random().toString(36).slice(2, 6);
      return await new Promise((resolve, reject) => {
        let settled = false;
        const cleanup = () => {
          androidPending.delete(id);
          downloadCallbacks.delete(id);
        };
        const timer = setTimeout(() => {
          if (settled) return;
          settled = true;
          cleanup();
          reject(new Error('Android 下载超时，请检查网络或在设置中切换镜像后重试'));
        }, 30 * 60 * 1000);
        const finish = (v) => {
          if (settled) return;
          settled = true;
          clearTimeout(timer);
          cleanup();
          resolve(v);
        };
        const fail = (e) => {
          if (settled) return;
          settled = true;
          clearTimeout(timer);
          cleanup();
          reject(e);
        };
        androidPending.set(id, { resolve: finish, reject: fail });
        if (onProgress) {
          downloadCallbacks.set(id, onProgress);
          onProgress({ phase: 'queued', received: 0, total: 0 });
        }
        try {
          window.AndroidHMD.downloadAsync(id, url, fileName || 'download.bin', sha256 || '', subdir || '');
        } catch (e) {
          fail(e);
        }
      });
    }
    try {
      window.open(url, '_blank', 'noopener');
      return { ok: true, message: '已在新窗口打开下载链接', path: '' };
    } catch {
      return { ok: false, error: '无法打开下载链接' };
    }
  },
  async openExternal(url) {
    if (electron) return electron.openExternal(url);
    if (android) { try { window.AndroidHMD.openExternal(url); } catch { /* ignore */ } return { ok: true }; }
    window.open(url, '_blank', 'noopener');
    return { ok: true };
  },
  async launchGame(payload) {
    if (electron) return electron.launchGame(payload);
    if (android) return callAndroidSync('launchGame', JSON.stringify(payload)) || { ok: false, error: '启动失败' };
    return { ok: false, error: '当前为网页预览模式，无法真正启动游戏；请在 macOS / Windows 桌面版中使用启动功能。' };
  },
  async openOfficialLauncher(payload = {}) {
    if (electron) return electron.openOfficialLauncher(payload);
    if (android) return { ok: false, error: 'Horizon 官方目前未发布 Android 客户端。' };
    await this.openExternal('https://playhorizon.dev/download');
    return { ok: true, message: '已打开 Horizon 官方下载页', external: true };
  },
  async installMacLauncher(payload) {
    if (electron) {
      const { onProgress, ...rest } = payload || {};
      const id = 'inst' + Date.now() + Math.random().toString(36).slice(2, 6);
      if (onProgress) installCallbacks.set(id, onProgress);
      try {
        return await electron.installMacLauncher({ ...rest, id });
      } finally {
        installCallbacks.delete(id);
      }
    }
    return { ok: false, error: '仅 macOS 桌面版支持一键安装官方启动器' };
  },
  async checkEnv(settings = {}) {
    if (electron) return electron.checkEnv(settings);
    if (android) {
      const d = callAndroidSync('deviceInfo') || {};
      return {
        platform: 'android', android: true, horizonInstalled: false,
        device: d.model || 'Android', sdk: d.sdk || 0, arch: d.arch || 'arm64',
        note: 'Horizon 官方客户端目前仅支持 Windows / macOS / Linux，尚未发布 Android 版。',
      };
    }
    return { platform: 'web', horizonInstalled: false, note: '浏览器预览模式，不读写本地 Horizon 安装。' };
  },
  async windowControl(action) {
    if (electron) return electron.windowControl(action);
    return { ok: true };
  },
  webUrl(url) {
    if (electron?.shellOpen) return url;
    return url;
  },
};