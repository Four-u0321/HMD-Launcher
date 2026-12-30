import { native } from './native.js';
import { b64ToUtf8, bytesToB64, normalizeUuid } from './util.js';
import { makeAvatarDataUrl, validateSkinDataUrl, validateCapeDataUrl } from './skins.js';

const UA = 'HMDLauncher/1.2.1 (HMD Launcher)';
const NAME_RE = /^[A-Za-z0-9_]{1,16}$/;

function parseJson(text) {
  try { return JSON.parse(text); } catch { return null; }
}

async function getJson(url, what) {
  const r = await native.httpText('GET', url, { 'Accept': 'application/json', 'User-Agent': UA }, null, 25000);
  if (r.status === 404 || r.status === 204) {
    const err = new Error('找不到该正版账号，请确认 Minecraft Java 版游戏名 / UUID 是否正确');
    err.notFound = true;
    throw err;
  }
  if (r.status === 429) throw new Error('Mojang 接口请求过于频繁，请稍等片刻后再试');
  if (!r.ok) throw new Error(`${what}失败：${r.error || ('HTTP ' + r.status)}`);
  const doc = parseJson(r.text);
  if (!doc) throw new Error(`${what}返回了无法解析的内容`);
  return doc;
}

function hexUuid(input) {
  const hex = String(input || '').replace(/[^0-9a-fA-F]/g, '').toLowerCase();
  return hex.length === 32 ? hex : '';
}

export async function fetchOfficialProfile(inputRaw) {
  const input = String(inputRaw || '').trim();
  if (!input) throw new Error('请输入正版账号 ID（Minecraft Java 版游戏名或 UUID）');

  let uuid = '';
  let name = '';
  const directHex = hexUuid(input);
  const looksDashed = input.length === 36 && (input.match(/-/g) || []).length === 4;
  if (directHex && (input.length === 32 || looksDashed)) {
    uuid = directHex;
  } else {
    if (!NAME_RE.test(input)) {
      throw new Error('正版账号 ID 不合法：请输入 1–16 位 Minecraft Java 版游戏名（字母、数字、下划线）或 32 位 UUID');
    }
    const escaped = encodeURIComponent(input);
    const endpoints = [
      `https://api.mojang.com/users/profiles/minecraft/${escaped}`,
      `https://api.minecraftservices.com/minecraft/profile/lookup/name/${escaped}`,
    ];
    let lastError = null;
    for (const url of endpoints) {
      try {
        const doc = await getJson(url, '查询正版账号');
        const id = hexUuid(doc?.id);
        if (!id) throw new Error('Mojang 返回的账号 UUID 无效');
        uuid = id;
        name = typeof doc?.name === 'string' ? doc.name : input;
        break;
      } catch (e) {
        if (e?.notFound) throw new Error(`找不到正版账号 ID「${input}」，请确认是 Minecraft Java 版的游戏名（区分大小写）`);
        lastError = e;
      }
    }
    if (!uuid) throw lastError || new Error('查询正版账号失败，请检查网络后重试');
  }

  const profile = await getJson(`https://sessionserver.mojang.com/session/minecraft/profile/${uuid}`, '读取正版档案');
  if (typeof profile?.name === 'string' && profile.name) name = profile.name;
  if (!name) name = 'Microsoft 正版账户';

  let slim = false;
  let skinUrl = '';
  let capeUrl = '';
  for (const p of Array.isArray(profile?.properties) ? profile.properties : []) {
    if (p?.name !== 'textures' || !p.value) continue;
    try {
      const t = JSON.parse(b64ToUtf8(p.value));
      const textures = t?.textures || {};
      if (textures.SKIN?.url) {
        skinUrl = textures.SKIN.url;
        slim = String(textures.SKIN.metadata?.model || '').toLowerCase() === 'slim';
      }
      if (textures.CAPE?.url) capeUrl = textures.CAPE.url;
    } catch { /* ignore */ }
  }

  let skinDataUrl = '';
  let capeDataUrl = '';
  if (skinUrl) {
    const r = await native.httpBytes(skinUrl, 30000);
    if (r.ok && r.bytes?.length && r.bytes.length <= 4 * 1024 * 1024) {
      const dataUrl = `data:image/png;base64,${bytesToB64(r.bytes)}`;
      try {
        if (await validateSkinDataUrl(dataUrl)) skinDataUrl = dataUrl;
      } catch { /* ignore */ }
    }
  }
  if (capeUrl) {
    const r = await native.httpBytes(capeUrl, 30000);
    if (r.ok && r.bytes?.length && r.bytes.length <= 4 * 1024 * 1024) {
      const dataUrl = `data:image/png;base64,${bytesToB64(r.bytes)}`;
      try {
        if (await validateCapeDataUrl(dataUrl)) capeDataUrl = dataUrl;
      } catch { /* ignore */ }
    }
  }
  const avatarDataUrl = skinDataUrl ? await makeAvatarDataUrl(skinDataUrl) : '';
  return {
    uuid: normalizeUuid(uuid),
    name,
    slim,
    skinDataUrl,
    capeDataUrl,
    avatarDataUrl,
  };
}
