import { native } from './native.js';
import { b64ToUtf8, bytesToB64 } from './util.js';
import { makeAvatarDataUrl, validateSkinDataUrl, validateCapeDataUrl } from './skins.js';

export const DEFAULT_YGG_SERVER = 'https://littleskin.cn/api/yggdrasil';
const UA = 'HMDLauncher/1.2.1 (HMD Launcher)';

export function normalizeServer(raw) {
  let s = String(raw || '').trim().replace(/\/+$/, '');
  if (!s) return DEFAULT_YGG_SERVER;
  if (!/^https?:\/\//i.test(s)) s = 'https://' + s;
  let u;
  try { u = new URL(s); } catch { throw new Error('认证服务器地址不是有效的 http/https 地址'); }
  if (u.protocol !== 'http:' && u.protocol !== 'https:') throw new Error('认证服务器地址不是有效的 http/https 地址');
  if ((u.hostname === 'littleskin.cn' || u.hostname === 'www.littleskin.cn') && (u.pathname === '/' || !u.pathname)) {
    return 'https://littleskin.cn/api/yggdrasil';
  }
  return s.replace(/\/+$/, '');
}

function parseJson(text) {
  try { return JSON.parse(text); } catch { return null; }
}

function parseError(body) {
  const doc = parseJson(body);
  return {
    error: typeof doc?.error === 'string' ? doc.error : '',
    message: typeof doc?.errorMessage === 'string' ? doc.errorMessage : (typeof doc?.message === 'string' ? doc.message : ''),
  };
}

function isBadCredentialBody(body) {
  const { error, message } = parseError(body);
  const text = `${error} ${message}`.toLowerCase();
  if (text.includes('verify') || (text.includes('验证') && text.includes('邮箱')) || text.includes('banned') || text.includes('封禁') ||
      text.includes('frequent') || text.includes('频繁') || text.includes('throttle') || text.includes('不存在') ||
      text.includes('not found') || text.includes('not-existed')) return false;
  return text.includes('密码') || text.includes('password') || text.includes('credential') || text.includes('不匹配') ||
    error.toLowerCase() === 'invalid_credentials';
}

export function mapYggError(status, body, prefix = '登录失败') {
  const { error, message } = parseError(body);
  const detail = message || error;
  const lower = detail.toLowerCase();
  const forbidden = error.toLowerCase() === 'forbiddenoperationexception' || error.toLowerCase() === 'invalid_credentials' || status === 403;
  if (forbidden) {
    if ((lower.includes('邮箱') && lower.includes('验证')) || lower.includes('unverified') || lower.includes('not verified') ||
        lower.includes("isn't verified") || lower.includes('verify your email')) {
      return `${prefix}：LittleSkin 账号邮箱尚未验证，请先到 LittleSkin 网页完成邮箱验证`;
    }
    if (lower.includes('封禁') || lower.includes('banned')) return `${prefix}：账号已被 LittleSkin 封禁，请联系皮肤站管理员`;
    if (lower.includes('频繁') || lower.includes('frequent') || lower.includes('too many') || lower.includes('throttle')) {
      return `${prefix}：请求过于频繁，请等待几秒后重试`;
    }
    if (isBadCredentialBody(body)) return `${prefix}：账号或密码错误`;
    if (lower.includes('不存在') || lower.includes('not found') || lower.includes('not-existed')) {
      return `${prefix}：账号不存在，请检查是否使用在皮肤站注册的邮箱`;
    }
    if (detail) return `${prefix}：${detail}`;
    return `${prefix}：HTTP 403`;
  }
  if (status === 429) return `${prefix}：请求过于频繁，请稍后再试`;
  if (error.toLowerCase() === 'illegalargumentexception') return `${prefix}：请求参数不合法${detail ? `（${detail}）` : ''}`;
  return `${prefix}：HTTP ${status}${detail ? ' · ' + detail : ''}`;
}

async function request(server, path, method = 'GET', payload = null) {
  const headers = { 'Accept': 'application/json', 'User-Agent': UA };
  let body = null;
  if (payload != null) {
    headers['Content-Type'] = 'application/json; charset=utf-8';
    body = JSON.stringify(payload);
  }
  return native.httpText(method, server + path, headers, body, 25000);
}

function textProp(obj, name) {
  return obj && typeof obj === 'object' && typeof obj[name] === 'string' ? obj[name] : '';
}

async function tryDownloadDataUrl(url, isSkin = true) {
  if (!url || !/^https?:\/\//i.test(url)) return '';
  const r = await native.httpBytes(url, 25000);
  if (!r.ok || !r.bytes?.length || r.bytes.length > 4 * 1024 * 1024) return '';
  const dataUrl = `data:image/png;base64,${bytesToB64(r.bytes)}`;
  try {
    if (isSkin) await validateSkinDataUrl(dataUrl);
    else await validateCapeDataUrl(dataUrl);
    return dataUrl;
  } catch { return ''; }
}

export async function fetchProfileTextures(account) {
  const server = account.authServer || DEFAULT_YGG_SERVER;
  const id = String(account.uuid || '').replace(/-/g, '');
  if (!id) return account;
  const r = await request(server, `/sessionserver/session/minecraft/profile/${id}`);
  if (!r.ok) return account;
  const doc = parseJson(r.text);
  if (!doc) return account;
  let slim = account.slim || false;
  let skinUrl = '', capeUrl = '';
  const props = Array.isArray(doc.properties) ? doc.properties : [];
  for (const p of props) {
    if (p?.name !== 'textures' || !p.value) continue;
    try {
      const t = JSON.parse(b64ToUtf8(p.value));
      const textures = t.textures || {};
      if (textures.SKIN?.url) {
        skinUrl = textures.SKIN.url;
        slim = String(textures.SKIN.metadata?.model || '').toLowerCase() === 'slim';
      }
      if (textures.CAPE?.url) capeUrl = textures.CAPE.url;
    } catch { /* ignore */ }
  }
  const skinDataUrl = await tryDownloadDataUrl(skinUrl, true);
  const capeDataUrl = await tryDownloadDataUrl(capeUrl, false);
  return {
    ...account,
    name: typeof doc.name === 'string' && doc.name ? doc.name : account.name,
    slim,
    skinDataUrl: skinDataUrl || account.skinDataUrl || '',
    capeDataUrl: capeDataUrl || account.capeDataUrl || '',
    profileFetchedAt: Date.now(),
  };
}

export async function authenticateYggdrasil(serverRaw, usernameRaw, password) {
  const server = normalizeServer(serverRaw);
  let username = String(usernameRaw || '').trim();
  if (!username) throw new Error('请输入账号（邮箱或用户名）');
  if (!password) throw new Error('请输入密码');
  const clientToken = Math.random().toString(36).slice(2) + Date.now().toString(36);

  const attemptAuth = async (name) => request(server, '/authserver/authenticate', 'POST', {
    agent: { name: 'Minecraft', version: 1 },
    username: name, password, clientToken, requestUser: true,
  });

  let usedName = username;
  let r = await attemptAuth(usedName);
  if (r.status === 403 && usedName.includes('@') && usedName !== usedName.toLowerCase() && isBadCredentialBody(r.text)) {
    const lower = usedName.toLowerCase();
    const r2 = await attemptAuth(lower);
    if (r2.ok || !isBadCredentialBody(r2.text)) { r = r2; usedName = lower; }
  }
  if (!r.ok) throw new Error(mapYggError(r.status, r.text, '登录失败'));
  const doc = parseJson(r.text);
  if (!doc) throw new Error('认证服务器返回了无法解析的内容');
  const accessToken = textProp(doc, 'accessToken');
  if (!accessToken) throw new Error('认证服务器没有返回 accessToken');
  const returnedClient = textProp(doc, 'clientToken') || clientToken;

  let uuid = '', name = '';
  if (doc.selectedProfile && typeof doc.selectedProfile === 'object') {
    uuid = textProp(doc.selectedProfile, 'id');
    name = textProp(doc.selectedProfile, 'name');
  }
  if ((!uuid || !name) && Array.isArray(doc.availableProfiles) && doc.availableProfiles.length > 0) {
    uuid = textProp(doc.availableProfiles[0], 'id');
    name = textProp(doc.availableProfiles[0], 'name');
  }
  if (!uuid || !name) throw new Error('该账号下没有可用的游戏角色，请先在皮肤站创建角色');
  if (!/^[A-Za-z0-9_]{1,16}$/.test(name)) throw new Error(`角色名不合法：${name}`);

  const hex = uuid.replace(/[^0-9a-fA-F]/g, '').toLowerCase();
  if (hex.length !== 32) throw new Error('认证服务器返回的角色 UUID 格式不正确');
  const dashed = `${hex.slice(0,8)}-${hex.slice(8,12)}-${hex.slice(12,16)}-${hex.slice(16,20)}-${hex.slice(20)}`;

  let account = {
    id: 'ygg-' + dashed,
    kind: 'yggdrasil',
    name,
    uuid: dashed,
    authServer: server,
    accessToken,
    clientToken: returnedClient,
    loginName: usedName,
    slim: false,
    skinDataUrl: '',
    capeDataUrl: '',
    avatarDataUrl: '',
    updatedAt: Date.now(),
  };
  try { account = await fetchProfileTextures(account); } catch { /* 保留已认证账户 */ }
  if (!account.skinDataUrl) {
    account.skinDataUrl = '';
  } else {
    account.avatarDataUrl = await makeAvatarDataUrl(account.skinDataUrl);
  }
  return account;
}

export async function refreshYggdrasil(account) {
  if (!account || account.kind !== 'yggdrasil' || !account.accessToken) return { ok: false, account };
  const server = account.authServer || DEFAULT_YGG_SERVER;
  const payload = {
    accessToken: account.accessToken,
    clientToken: account.clientToken,
    selectedProfile: { id: account.uuid.replace(/-/g, ''), name: account.name },
    requestUser: true,
  };
  const r = await request(server, '/authserver/refresh', 'POST', payload);
  if (!r.ok) return { ok: false, account, error: mapYggError(r.status, r.text, '刷新令牌失败') };
  const doc = parseJson(r.text);
  if (!doc?.accessToken) return { ok: false, account, error: '认证服务器没有返回新的 accessToken' };
  const updated = { ...account, accessToken: doc.accessToken, clientToken: doc.clientToken || account.clientToken, updatedAt: Date.now() };
  return { ok: true, account: updated };
}

export async function refreshYggdrasilProfile(account) {
  let next = await fetchProfileTextures(account);
  if (next.skinDataUrl) next.avatarDataUrl = await makeAvatarDataUrl(next.skinDataUrl);
  return next;
}