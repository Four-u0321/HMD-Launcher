import { native } from './native.js';
import { b64ToUtf8, sha256Hex, fmtDate } from './util.js';

export const MIRRORS = [
  { id: 'official', name: 'GitHub 官方直连', short: '官方直连', prefix: '', api: true },
  { id: 'gh-proxy', name: '国内镜像 gh-proxy.com', short: 'gh-proxy.com', prefix: 'https://gh-proxy.com/', api: true },
  { id: 'v4-gh-proxy', name: '国内镜像 v4.gh-proxy.org', short: 'v4.gh-proxy.org', prefix: 'https://v4.gh-proxy.org/', api: true },
  { id: 'ghproxy-net', name: '国内镜像 ghproxy.net', short: 'ghproxy.net', prefix: 'https://ghproxy.net/', api: false },
  { id: 'bravetime', name: '国内镜像 gh.bravetimes.cn', short: 'gh.bravetimes.cn', prefix: 'https://gh.bravetimes.cn/', api: true },
];

export const PLATFORMS = [
  { id: 'windows-x64', label: 'Windows x64', short: 'Win x64', os: 'windows', arch: 'x64', launcherAsset: 'horizon-launcher-windows-x64.zip', gameAsset: 'horizon-windows-x64.zip', icon: 'monitor' },
  { id: 'macos-x64', label: 'macOS Intel', short: 'macOS x64', os: 'macos', arch: 'x64', launcherAsset: 'horizon-launcher-macos-x64.zip', gameAsset: 'horizon-macos-x64.zip', icon: 'apple' },
  { id: 'macos-arm64', label: 'macOS Apple Silicon', short: 'macOS arm64', os: 'macos', arch: 'arm64', launcherAsset: 'horizon-launcher-macos-arm64.zip', gameAsset: 'horizon-macos-arm64.zip', icon: 'apple' },
  { id: 'windows-arm64', label: 'Windows arm64', short: 'Win arm64', os: 'windows', arch: 'arm64', launcherAsset: 'horizon-launcher-windows-arm64.zip', gameAsset: 'horizon-windows-arm64.zip', icon: 'monitor' },
  { id: 'linux-x64', label: 'Linux x64', short: 'Linux x64', os: 'linux', arch: 'x64', launcherAsset: 'horizon-launcher-linux-x86_64.tar.gz', gameAsset: 'horizon-linux-x86_64.tar.gz', icon: 'globe' },
];

export const LATEST_LAUNCHER_VERSION = '0.2.163';
export const NIGHTLY_SDK_URL = 'https://github.com/horizon-rust/horizon/releases/download/nightly/sdk.json';

export const KNOWN_LAUNCHER = {
  version: LATEST_LAUNCHER_VERSION,
  tag: 'launcher@' + LATEST_LAUNCHER_VERSION,
  files: {
    'horizon-launcher-macos-x64.zip': { size: 31278286, sha256: '8e63599a4ffcafb9086f0ff795a144277cfff7d5662179a4ecd2720744f5d197' },
    'horizon-launcher-macos-arm64.zip': { size: 29138748, sha256: '02fb50274ff8d048cb8626ebbfc8e6892664c8353353eaf3cd5338ddfd25139b' },
    'horizon-launcher-windows-x64.zip': { size: 31373476, sha256: 'b05cf2b21920c48432542ee3ca6005b92023438a8804b614347047c07f594028' },
    'horizon-launcher-windows-arm64.zip': { size: 29657333, sha256: '8bf3facc61e94aff876b3c841d4b6ea815e205433fb85daa6009a1deafe4d' },
    'horizon-launcher-linux-x86_64.tar.gz': { size: 40107187, sha256: 'b709fbf6b798aa80efb794568642cc13592b95a7e122dec9bafecf7ee05417f6' },
  },
};

export function mirrorById(id) {
  return MIRRORS.find((m) => m.id === id) || MIRRORS[0];
}

export function isGithubUrl(url) {
  return /^https:\/\/(github\.com|raw\.githubusercontent\.com|api\.github\.com|codeload\.github\.com)\//i.test(String(url || ''));
}

export function applyMirror(url, mirrorId) {
  if (!isGithubUrl(url)) return url;
  const m = mirrorById(mirrorId);
  if (!m.prefix) return url;
  return m.prefix + url;
}

export function getBestMirror() {
  try { return localStorage.getItem('hmd_best_mirror') || ''; } catch { return ''; }
}
export function setBestMirror(id) {
  try { localStorage.setItem('hmd_best_mirror', id); } catch { /* ignore */ }
}

export function orderedMirrors(setting = 'auto', forApi = false) {
  let list = [...MIRRORS];
  if (setting === 'official') {
    list.sort((a) => (a.id === 'official' ? -1 : 1));
  } else if (setting && setting !== 'auto') {
    const pref = mirrorById(setting);
    list = [pref, ...list.filter((m) => m.id !== pref.id)];
  } else {
    const best = getBestMirror();
    const autoOrder = [best, 'gh-proxy', 'v4-gh-proxy', 'official', 'bravetime', 'ghproxy-net'].filter(Boolean);
    const seen = new Set();
    list = [];
    for (const id of autoOrder) {
      const m = MIRRORS.find((x) => x.id === id);
      if (m && !seen.has(m.id)) { seen.add(m.id); list.push(m); }
    }
    for (const m of MIRRORS) if (!seen.has(m.id)) list.push(m);
  }
  if (forApi) list = list.filter((m) => m.api);
  return list;
}

export function githubUrlForSetting(url, setting = 'auto', forApi = false) {
  if (!isGithubUrl(url)) return url;
  const list = orderedMirrors(setting, forApi);
  // api.github.com 与 codeload 需要支持 API/通用代理的线路；跳过不支持的
  const m = list.find((x) => !forApi || x.id !== 'ghproxy-net') || list[0];
  return applyMirror(url, m.id);
}

export async function testMirrors(onUpdate = null) {
  const tasks = MIRRORS.map(async (m) => {
    const url = applyMirror(NIGHTLY_SDK_URL, m.id);
    const r = await native.probe(url);
    const item = { id: m.id, name: m.name, short: m.short, ...r };
    onUpdate?.(item);
    return item;
  });
  const results = await Promise.all(tasks);
  const ok = results.filter((r) => r.ok && r.bytes > 0);
  if (ok.length) {
    ok.sort((a, b) => a.latencyMs - b.latencyMs || b.bytesPerSec - a.bytesPerSec);
    // 速度与延迟综合：优先低延迟，其次高速度
    const best = ok[0];
    setBestMirror(best.id);
  }
  return results;
}

export async function fetchTextSmart(officialUrl, { headers = {}, setting = 'auto', forApi = false } = {}) {
  const list = orderedMirrors(setting, forApi);
  let lastErr = '';
  for (const m of list) {
    const url = applyMirror(officialUrl, m.id);
    const r = await native.httpText('GET', url, headers, null, 22000);
    if (r.ok && r.text) {
      // API 被镜像返回错误 JSON 的情况交给调用方处理；若是明显代理错误页则继续尝试
      if (forApi && /^\s*\{\s*"message"\s*:\s*"/.test(r.text) && !r.text.includes('"tag_name"') && !r.text.trim().startsWith('[')) {
        lastErr = `线路 ${m.short} 返回错误：${r.text.slice(0, 100)}`;
        continue;
      }
      return { ok: true, text: r.text, via: m, status: r.status };
    }
    lastErr = `${m.short}：${r.error || 'HTTP ' + r.status}`;
  }
  return { ok: false, text: '', via: null, error: lastErr || '所有线路均不可用' };
}

/* ---------------- IndexedDB 缓存 ---------------- */
function openDb() {
  return new Promise((resolve, reject) => {
    try {
      const req = indexedDB.open('hmd_launcher_cache', 1);
      req.onupgradeneeded = () => {
        const db = req.result;
        if (!db.objectStoreNames.contains('kv')) db.createObjectStore('kv');
      };
      req.onsuccess = () => resolve(req.result);
      req.onerror = () => reject(req.error || new Error('IndexedDB 打开失败'));
    } catch (e) { reject(e); }
  });
}

export async function cacheGet(key) {
  try {
    const db = await openDb();
    return await new Promise((resolve) => {
      const tx = db.transaction('kv', 'readonly');
      const req = tx.objectStore('kv').get(key);
      req.onsuccess = () => resolve(req.result ?? null);
      req.onerror = () => resolve(null);
    });
  } catch { return null; }
}

export async function cacheSet(key, value) {
  try {
    const db = await openDb();
    await new Promise((resolve) => {
      const tx = db.transaction('kv', 'readwrite');
      tx.objectStore('kv').put(value, key);
      tx.oncomplete = () => resolve();
      tx.onerror = () => resolve();
    });
  } catch { /* ignore */ }
}

export async function cacheClear() {
  try {
    const db = await openDb();
    await new Promise((resolve) => {
      const tx = db.transaction('kv', 'readwrite');
      tx.objectStore('kv').clear();
      tx.oncomplete = () => resolve();
      tx.onerror = () => resolve();
    });
  } catch { /* ignore */ }
}

/* ---------------- hmod 目录 ---------------- */
const HMOD_REGISTRY_URL = 'https://dl.playhorizon.dev/dist/registry.json';
const HMOD_TTL = 6 * 3600 * 1000;

export const hmod = {
  loaded: false,
  loading: false,
  error: '',
  warning: '',
  progress: '',
  fetchedAt: 0,
  generated: '',
  projects: [],
};

function parseModIndex(bytes) {
  const text = new TextDecoder('utf-8').decode(bytes);
  const root = JSON.parse(text);
  const projects = [];
  const arr = Array.isArray(root.projects) ? root.projects : [];
  const str = (o, k) => (o && typeof o[k] === 'string' ? o[k] : '');
  const num = (o, k) => (o && typeof o[k] === 'number' ? o[k] : 0);
  const strs = (o, k) => (Array.isArray(o?.[k]) ? o[k].filter((x) => typeof x === 'string' && x.trim()) : []);
  for (const p of arr) {
    const kind = str(p, 'kind');
    if (kind !== 'mod' && kind !== 'native-mod') continue;
    const id = str(p, 'id');
    if (!id) continue;
    const versions = [];
    if (Array.isArray(p.versions)) {
      for (const v of p.versions) {
        const f = v?.file;
        if (!f || typeof f !== 'object' || !str(f, 'url')) continue;
        versions.push({
          version: str(v, 'version') || '?',
          published: str(v, 'published'),
          api: str(v, 'api'),
          game: str(v, 'game'),
          fileName: str(f, 'name'),
          fileUrl: str(f, 'url'),
          fileSize: num(f, 'size'),
          fileSha256: str(f, 'sha256').toLowerCase(),
        });
      }
    }
    versions.sort((a, b) => (b.published || '').localeCompare(a.published || ''));
    projects.push({
      id, kind, kindLabel: kind === 'native-mod' ? '原生 Mod' : '内容 Mod',
      name: str(p, 'name') || id,
      summary: str(p, 'summary'),
      authors: strs(p, 'authors'),
      categories: strs(p, 'categories'),
      tags: strs(p, 'tags'),
      license: str(p, 'license'),
      source: str(p, 'source'),
      downloads: num(p, 'downloads'),
      versions,
    });
  }
  projects.sort((a, b) => b.downloads - a.downloads || a.name.localeCompare(b.name));
  return { generated: str(root, 'generated'), projects };
}

export async function loadModCatalog({ force = false, onProgress = null } = {}) {
  if (hmod.loading) return hmod;
  if (!force && hmod.loaded && Date.now() - hmod.fetchedAt < HMOD_TTL) return hmod;
  hmod.loading = true;
  hmod.error = '';
  hmod.warning = '';
  const report = (msg) => { hmod.progress = msg; onProgress?.(msg); };

  if (!force) {
    const cached = await cacheGet('hmod_index_v1');
    if (cached && cached.projects?.length && Date.now() - cached.fetchedAt < HMOD_TTL) {
      Object.assign(hmod, { loaded: true, loading: false, fetchedAt: cached.fetchedAt, generated: cached.generated, projects: cached.projects, progress: '已读取本地缓存' });
      onProgress?.('已读取本地缓存');
      return hmod;
    }
  }

  try {
    report('正在读取 Horizon 官方 hmod 注册表…');
    const reg = await native.httpText('GET', HMOD_REGISTRY_URL, { 'Accept': 'application/json,*/*', 'Cache-Control': 'no-cache' }, null, 25000);
    if (!reg.ok || !reg.text) throw new Error(reg.error || `注册表请求失败（HTTP ${reg.status}）`);
    let payloadText = reg.text;
    try {
      const env = JSON.parse(reg.text);
      if (typeof env.payload === 'string') payloadText = b64ToUtf8(env.payload);
    } catch { /* 可能直接就是 payload */ }
    const payload = JSON.parse(payloadText);
    const base = Array.isArray(payload.bases) && payload.bases[0] ? payload.bases[0] : '';
    const idx = payload.index || {};
    const expectedSha = String(idx.sha256 || '').toLowerCase();
    const expectedSize = Number(idx.size || 0);
    if (!base || expectedSha.length !== 64) throw new Error('注册表信息格式无法识别');
    const indexUrl = base.replace('{tag}', 'objects').replace('{file}', expectedSha);

    report(`正在下载 hmod 目录索引${expectedSize ? `（约 ${(expectedSize / 1048576).toFixed(1)} MB）` : ''}…`);
    const bytesRes = await native.httpBytes(indexUrl, 60000);
    if (!bytesRes.ok || !bytesRes.bytes?.length) throw new Error(bytesRes.error || 'hmod 索引下载失败');
    if (expectedSize > 0 && bytesRes.bytes.length !== expectedSize) {
      throw new Error(`hmod 索引大小不符（应为 ${expectedSize} 字节，实际 ${bytesRes.bytes.length} 字节），可能刚更新，请重试`);
    }
    report('正在校验 SHA-256…');
    const actualSha = await sha256Hex(bytesRes.bytes);
    if (actualSha !== expectedSha) throw new Error('hmod 目录索引 SHA-256 校验失败（内容可能刚刚更新），请点击重试');
    report('正在解析目录…');
    const parsed = parseModIndex(bytesRes.bytes);
    Object.assign(hmod, {
      loaded: true, loading: false, error: '', progress: '',
      fetchedAt: Date.now(), generated: parsed.generated, projects: parsed.projects,
    });
    await cacheSet('hmod_index_v1', { fetchedAt: hmod.fetchedAt, generated: hmod.generated, projects: hmod.projects });
    return hmod;
  } catch (e) {
    const cached = await cacheGet('hmod_index_v1');
    if (cached && cached.projects?.length) {
      Object.assign(hmod, {
        loaded: true, loading: false, fetchedAt: cached.fetchedAt, generated: cached.generated, projects: cached.projects,
        warning: `在线更新失败（${e?.message || e}），已使用本地缓存（${new Date(cached.fetchedAt).toLocaleString('zh-CN')}）`,
        error: '', progress: '',
      });
      return hmod;
    }
    hmod.loading = false;
    let msg = e?.message || String(e);
    if (native.platform === 'web' && /fetch|cors|跨域|failed/i.test(msg)) {
      msg = '浏览器预览受 CORS 跨域限制，无法直接读取 Horizon 官方注册表；请使用 macOS / Android 桌面或移动客户端加载 hmod 目录。';
    }
    hmod.error = msg;
    hmod.progress = '';
    throw new Error(msg);
  }
}

/* ---------------- Horizon 往期版本 ---------------- */
const API_BASE = 'https://api.github.com/repos/horizon-rust/horizon/releases?per_page=100&page=';
const RELEASES_TTL = 6 * 3600 * 1000;

export const releases = {
  loaded: false,
  loading: false,
  error: '',
  warning: '',
  fetchedAt: 0,
  items: [],
};

function slug(v) {
  return String(v || '').trim().toLowerCase().replace(/[^a-z0-9._-]+/g, '-').replace(/^-+|-+$/g, '');
}

function parseReleasePage(text, map, seen) {
  const arr = JSON.parse(text);
  if (!Array.isArray(arr)) {
    const msg = arr?.message ? `GitHub API：${arr.message}` : 'GitHub API 响应格式无法识别';
    throw new Error(msg);
  }
  if (arr.length === 0) return false;
  for (const rel of arr) {
    const tag = typeof rel?.tag_name === 'string' ? rel.tag_name : '';
    if (!tag) continue;
    let kind = '', version = '', displayName = '';
    if (/^launcher@/i.test(tag)) {
      kind = 'launcher'; version = tag.slice('launcher@'.length); displayName = `Horizon 启动器 ${version}`;
    } else if (/^nightly/i.test(tag)) {
      kind = 'game'; version = tag;
      const title = String(rel.name || '').trim();
      const clean = /^nightly/i.test(title) ? title : (title ? `Nightly ${title}` : 'Nightly');
      displayName = `Horizon ${clean}`;
    } else if (/^v0\./i.test(tag)) {
      kind = 'game'; version = tag.replace(/^v/i, ''); displayName = `Horizon ${version}`;
    } else continue;
    const assetsArr = Array.isArray(rel.assets) ? rel.assets : [];
    const assets = {};
    for (const p of PLATFORMS) {
      const wanted = kind === 'launcher' ? p.launcherAsset : p.gameAsset;
      const a = assetsArr.find((x) => x && x.name === wanted);
      if (!a || !a.browser_download_url) continue;
      let sha = typeof a.digest === 'string' && a.digest.toLowerCase().startsWith('sha256:') ? a.digest.slice(7).toLowerCase() : '';
      assets[p.id] = {
        name: a.name, url: a.browser_download_url, size: Number(a.size || 0), sha256: sha,
      };
    }
    if (!Object.keys(assets).length) continue;
    const key = tag;
    if (seen.has(key)) continue;
    seen.add(key);
    const published = rel.published_at || '';
    map.push({
      tag, kind, version, displayName, releaseTitle: rel.name || displayName,
      publishedAt: published, publishedDate: fmtDate(published),
      htmlUrl: rel.html_url || '', assets,
    });
  }
  return true;
}

export async function loadReleases({ force = false, setting = 'auto', onProgress = null } = {}) {
  if (releases.loading) return releases;
  if (!force && releases.loaded && Date.now() - releases.fetchedAt < RELEASES_TTL) return releases;
  releases.loading = true;
  releases.error = '';
  releases.warning = '';
  onProgress?.('正在获取 Horizon 往期版本列表…');

  if (!force) {
    const cached = await cacheGet('horizon_releases_v2');
    if (cached && cached.items?.length && Date.now() - cached.fetchedAt < RELEASES_TTL) {
      Object.assign(releases, { loaded: true, loading: false, fetchedAt: cached.fetchedAt, items: cached.items });
      return releases;
    }
  }

  const items = [], seen = new Set();
  let warning = '';
  try {
    for (let page = 1; page <= 3; page++) {
      onProgress?.(`正在获取往期版本列表（第 ${page}/3 页）…`);
      const r = await fetchTextSmart(API_BASE + page, {
        headers: { 'Accept': 'application/vnd.github+json', 'User-Agent': 'HMDLauncher/1.2.0' },
        setting, forApi: true,
      });
      if (!r.ok) {
        if (items.length === 0) throw new Error(r.error || '获取版本列表失败');
        warning = `后续版本页获取失败（${r.error}），已显示已获取的版本`;
        break;
      }
      try {
        const before = items.length;
        const more = parseReleasePage(r.text, items, seen);
        if (!more) break;
        if (items.length === before && page === 1) throw new Error('GitHub Releases 没有返回可用的 Horizon 版本');
      } catch (e) {
        if (items.length === 0) throw e;
        warning = `解析版本列表失败（${e.message}），已显示已获取的版本`;
        break;
      }
    }
    items.sort((a, b) => new Date(b.publishedAt).getTime() - new Date(a.publishedAt).getTime());
    Object.assign(releases, { loaded: true, loading: false, fetchedAt: Date.now(), items, warning, error: '' });
    if (!warning) await cacheSet('horizon_releases_v2', { fetchedAt: releases.fetchedAt, items });
    return releases;
  } catch (e) {
    const cached = await cacheGet('horizon_releases_v2');
    if (cached && cached.items?.length) {
      Object.assign(releases, {
        loaded: true, loading: false, fetchedAt: cached.fetchedAt, items: cached.items,
        warning: `在线获取失败（${e?.message || e}），已使用本地缓存（${new Date(cached.fetchedAt).toLocaleString('zh-CN')}）`,
        error: '',
      });
      return releases;
    }
    releases.loading = false;
    releases.error = e?.message || String(e);
    throw e;
  }
}

export function releaseDownloadInfo(item, platformId) {
  const asset = item.assets?.[platformId];
  if (!asset) return null;
  const p = PLATFORMS.find((x) => x.id === platformId);
  const ext = asset.name.endsWith('.tar.gz') ? '.tar.gz' : (asset.name.slice(asset.name.lastIndexOf('.')) || '.zip');
  const base = item.kind === 'launcher'
    ? `Horizon-Launcher-${slug(item.version)}-${platformId}`
    : `Horizon-${slug(item.tag)}-${platformId}`;
  return { ...asset, fileName: base + ext };
}