import { offlineUuid, validOfflineName, uid } from './util.js';
import { presetSkin, presetAvatar, SKIN_THEMES } from './skins.js';

const KEY = 'hmd_launcher_v120_state';

function defaultState() {
  return {
    settings: {
      page: 'home',
      method: 'offline',
      mirror: 'auto',
      server: '',
      gameDir: '',
      horizonPath: '',
      autoRotate: true,
      slimDefault: false,
      downloadPlatform: '',
    },
    accounts: [],
    currentId: '',
  };
}

function load() {
  try {
    const raw = localStorage.getItem(KEY);
    if (!raw) return defaultState();
    const parsed = JSON.parse(raw);
    const d = defaultState();
    return {
      ...d,
      ...parsed,
      settings: { ...d.settings, ...(parsed.settings || {}) },
      accounts: Array.isArray(parsed.accounts) ? parsed.accounts.filter((a) => a && a.id && a.name) : [],
      currentId: typeof parsed.currentId === 'string' ? parsed.currentId : '',
    };
  } catch {
    return defaultState();
  }
}

export const state = load();

export function saveState() {
  try { localStorage.setItem(KEY, JSON.stringify(state)); } catch { /* 存储空间不足时忽略 */ }
}

export function getSettings() { return state.settings; }

export function updateSettings(patch) {
  Object.assign(state.settings, patch);
  saveState();
}

export function currentAccount() {
  return state.accounts.find((a) => a.id === state.currentId) || null;
}

export function accountById(id) {
  return state.accounts.find((a) => a.id === id) || null;
}

export function selectAccount(id) {
  if (!accountById(id)) return null;
  state.currentId = id;
  saveState();
  return currentAccount();
}

export function upsertAccount(account, select = true) {
  const idx = state.accounts.findIndex((a) => a.id === account.id);
  if (idx >= 0) state.accounts[idx] = { ...state.accounts[idx], ...account };
  else state.accounts.unshift(account);
  if (select) state.currentId = account.id;
  saveState();
  return account;
}

export function removeAccount(id) {
  state.accounts = state.accounts.filter((a) => a.id !== id);
  if (state.currentId === id) state.currentId = state.accounts[0]?.id || '';
  saveState();
}

export function createOfflineAccount(nameRaw, model = 'classic') {
  const name = String(nameRaw || '').trim();
  if (!validOfflineName(name)) throw new Error('离线账户名需为 1–16 位字母、数字或下划线');
  const exists = state.accounts.find((a) => a.kind === 'offline' && a.name.toLowerCase() === name.toLowerCase());
  if (exists) {
    if (model !== exists.skinModel && !exists.customSkin) {
      const theme = exists.skinTheme || pickTheme(name);
      const preset = presetSkin(model, theme);
      exists.skinModel = model;
      exists.skinDataUrl = preset.skin;
      exists.avatarDataUrl = preset.avatar;
      saveState();
    }
    selectAccount(exists.id);
    return exists;
  }
  const uuid = offlineUuid(name);
  const theme = pickTheme(name);
  const preset = presetSkin(model, theme);
  const account = {
    id: 'offline-' + uuid,
    kind: 'offline',
    name,
    uuid,
    skinModel: model === 'slim' ? 'slim' : 'classic',
    skinTheme: theme,
    customSkin: false,
    skinDataUrl: preset.skin,
    avatarDataUrl: preset.avatar,
    capeDataUrl: '',
    createdAt: Date.now(),
  };
  upsertAccount(account, true);
  return account;
}

function pickTheme(name) {
  const idx = Array.from(name).reduce((s, c) => s + c.charCodeAt(0), 0) % SKIN_THEMES.length;
  return SKIN_THEMES[idx].id;
}

export function accountSkin(account) {
  if (!account) return { skinDataUrl: '', capeDataUrl: '', avatarDataUrl: '', model: 'classic', isPreset: true, theme: 'hmd' };
  const model = account.skinModel === 'slim' ? 'slim' : 'classic';
  const theme = account.skinTheme || 'hmd';
  if (account.skinDataUrl) {
    return {
      skinDataUrl: account.skinDataUrl,
      capeDataUrl: account.capeDataUrl || '',
      avatarDataUrl: account.avatarDataUrl || presetAvatar(model, theme),
      model, isPreset: false, theme,
    };
  }
  const preset = presetSkin(model, theme);
  return {
    skinDataUrl: preset.skin,
    capeDataUrl: account.capeDataUrl || '',
    avatarDataUrl: preset.avatar,
    model, isPreset: true, theme,
  };
}

export function setAccountSkin(accountId, patch) {
  const acc = accountById(accountId);
  if (!acc) return;
  Object.assign(acc, patch);
  saveState();
}

export function clearLocalData() {
  try { localStorage.removeItem(KEY); } catch { /* ignore */ }
  Object.assign(state, defaultState());
  saveState();
}