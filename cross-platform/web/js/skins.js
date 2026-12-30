import { loadImage } from './util.js';

const PALETTES = {
  hmd: {
    skin: '#f0c5a3', skinShade: '#d7a583', hair: '#26314b', eye: '#58d9ff',
    jacket: '#4168ff', jacketDark: '#2d4bcc', shirt: '#f4f8ff', trim: '#45d9ff',
    pants: '#1f2d52', pantsDark: '#15203b', shoe: '#0b1222', accent: '#9a86ff', cup: '#39c8ff',
  },
  violet: {
    skin: '#f2c8b1', skinShade: '#d8a78e', hair: '#3e2d61', eye: '#cf9dff',
    jacket: '#7c5cff', jacketDark: '#5b43d6', shirt: '#f6f1ff', trim: '#51d8ff',
    pants: '#2b2648', pantsDark: '#1d1935', shoe: '#0e0b1c', accent: '#ffadd9', cup: '#ff8fcf',
  },
  mint: {
    skin: '#efc7a8', skinShade: '#d5a482', hair: '#1f3e3f', eye: '#5ff0c6',
    jacket: '#1fa88f', jacketDark: '#157b6c', shirt: '#f0fff9', trim: '#7bf7d7',
    pants: '#18323a', pantsDark: '#10242b', shoe: '#08151a', accent: '#5ad9ff', cup: '#7bf7d7',
  },
};

function regions(u, v, w, h, d) {
  return {
    top: [u + d, v, w, d],
    bottom: [u + d, v + d + h, w, d],
    right: [u, v + d, d, h],
    left: [u + d + w, v + d, d, h],
    front: [u + d, v + d, w, h],
    back: [u + d + w + d, v + d, w, h],
  };
}

function fill(ctx, r, color) {
  ctx.fillStyle = color;
  ctx.fillRect(r[0], r[1], r[2], r[3]);
}

function paintHeadBase(ctx, r, p) {
  Object.values(r).forEach((face) => fill(ctx, face, p.skin));
  fill(ctx, r.top, p.hair);
  fill(ctx, r.back, p.hair);
  fill(ctx, r.left, p.hair);
  fill(ctx, r.right, p.hair);
  // 侧面和背面加一点层次
  ctx.fillStyle = p.skinShade;
  ctx.fillRect(r.back[0], r.back[1] + r.back[3] - 2, r.back[2], 2);
  ctx.fillRect(r.left[0], r.left[1] + 5, 1, 3);
  ctx.fillRect(r.right[0] + r.right[2] - 1, r.right[1] + 5, 1, 3);
  // 前脸
  const [fx, fy, fw] = r.front;
  ctx.fillStyle = p.hair;
  ctx.fillRect(fx, fy, fw, 2);
  ctx.fillRect(fx, fy, 1, 4);
  ctx.fillRect(fx + fw - 1, fy, 1, 4);
  // 刘海缺口
  ctx.fillStyle = p.skin;
  ctx.fillRect(fx + 3, fy, 2, 1);
  // 眼睛
  ctx.fillStyle = '#ffffff';
  ctx.fillRect(fx + 1, fy + 4, 2, 1);
  ctx.fillRect(fx + 5, fy + 4, 2, 1);
  ctx.fillStyle = p.eye;
  ctx.fillRect(fx + 2, fy + 4, 1, 1);
  ctx.fillRect(fx + 5, fy + 4, 1, 1);
  ctx.fillStyle = p.skinShade;
  ctx.fillRect(fx + 3, fy + 6, 2, 1);
  ctx.fillRect(fx + 3, fy + 5, 2, 1);
}

function paintHeadOverlay(ctx, r, p) {
  // 耳机头带 + 耳罩（透明底叠加）
  const [tx, ty, tw, th] = r.top;
  ctx.fillStyle = p.cup;
  ctx.fillRect(tx + 1, ty + 2, tw - 2, 2);
  ctx.fillStyle = p.accent;
  ctx.fillRect(tx + 1, ty + 2, 2, 1);
  ctx.fillRect(tx + tw - 3, ty + 2, 2, 1);
  const cup = (side) => {
    const [x, y, w, h] = r[side];
    ctx.fillStyle = p.cup;
    ctx.fillRect(x + 2, y + 3, Math.max(2, w - 4), 4);
    ctx.fillStyle = '#0c1526';
    ctx.fillRect(x + 3, y + 4, Math.max(1, w - 6), 2);
  };
  cup('left'); cup('right');
}

function paintBodyBase(ctx, r, p) {
  Object.values(r).forEach((face) => fill(ctx, face, p.jacket));
  // 下半部分深色过渡
  fill(ctx, [r.front[0], r.front[1] + 9, r.front[2], 3], p.jacketDark);
  fill(ctx, [r.back[0], r.back[1] + 9, r.back[2], 3], p.jacketDark);
  fill(ctx, [r.left[0], r.left[1] + 8, r.left[2], 4], p.jacketDark);
  fill(ctx, [r.right[0], r.right[1] + 8, r.right[2], 4], p.jacketDark);
  // 白色内搭
  const [fx, fy, fw] = r.front;
  ctx.fillStyle = p.shirt;
  ctx.fillRect(fx + 3, fy, 2, 6);
  ctx.fillStyle = p.trim;
  ctx.fillRect(fx + fw - 2, fy + 1, 1, 5);
  // 背面字母装饰条
  const [bx, by, bw] = r.back;
  ctx.fillStyle = p.trim;
  ctx.fillRect(bx + 2, by + 3, bw - 4, 2);
  ctx.fillStyle = p.accent;
  ctx.fillRect(bx + 3, by + 6, bw - 6, 1);
}

function paintBodyOverlay(ctx, r, p) {
  const [fx, fy, fw, fh] = r.front;
  ctx.fillStyle = p.trim;
  ctx.fillRect(fx + 4, fy + 1, 1, 8);
  ctx.fillStyle = p.accent;
  ctx.fillRect(fx + 1, fy + 10, fw - 2, 1);
}

function paintArmBase(ctx, r, p, right) {
  Object.values(r).forEach((face) => fill(ctx, face, p.jacket));
  // 袖口与手
  const handH = 3;
  for (const side of ['front', 'back', 'left', 'right']) {
    const [x, y, w, h] = r[side];
    fill(ctx, [x, y, w, 8], p.jacket);
    ctx.fillStyle = right ? p.jacketDark : p.jacket;
    ctx.fillRect(x, y + 7, w, 1);
    fill(ctx, [x, y + h - handH, w, handH], p.skin);
    ctx.fillStyle = p.skinShade;
    ctx.fillRect(x, y + h - 1, w, 1);
  }
  fill(ctx, r.top, p.jacket);
  fill(ctx, r.bottom, p.skin);
  // 肩部装饰
  const [fx, fy, fw] = r.front;
  ctx.fillStyle = p.trim;
  ctx.fillRect(fx, fy + 1, 1, 5);
  ctx.fillStyle = p.accent;
  ctx.fillRect(fx + fw - 2, fy + 1, 1, 2);
}

function paintArmOverlay(ctx, r, p) {
  for (const side of ['front', 'back', 'left', 'right']) {
    const [x, y, w] = r[side];
    ctx.fillStyle = p.trim;
    ctx.fillRect(x, y + 7, w, 1);
  }
}

function paintLegBase(ctx, r, p, right) {
  Object.values(r).forEach((face) => fill(ctx, face, p.pants));
  for (const side of ['front', 'back', 'left', 'right']) {
    const [x, y, w, h] = r[side];
    fill(ctx, [x, y, w, 9], p.pants);
    ctx.fillStyle = p.pantsDark;
    ctx.fillRect(x, y + 8, w, 1);
    fill(ctx, [x, y + h - 3, w, 3], p.shoe);
    ctx.fillStyle = right ? p.trim : p.accent;
    ctx.fillRect(x + Math.max(0, Math.floor(w / 2) - 1), y + h - 2, 2, 1);
  }
  fill(ctx, r.top, p.pants);
  fill(ctx, r.bottom, p.shoe);
}

function paintLegOverlay(ctx, r, p) {
  const [fx, fy, fw] = r.front;
  ctx.fillStyle = p.pantsDark;
  ctx.fillRect(fx, fy, fw, 1);
  ctx.fillStyle = p.trim;
  ctx.fillRect(fx + 1, fy + 2, 1, 4);
}

/**
 * 生成一张 64x64 像素风默认皮肤（经典/纤细）。
 */
export function generatePresetSkin(model = 'classic', theme = 'hmd') {
  const p = PALETTES[theme] || PALETTES.hmd;
  const armW = model === 'slim' ? 3 : 4;
  const c = document.createElement('canvas');
  c.width = 64; c.height = 64;
  const ctx = c.getContext('2d');
  ctx.imageSmoothingEnabled = false;
  ctx.clearRect(0, 0, 64, 64);

  // 头部
  const head = regions(0, 0, 8, 8, 8);
  paintHeadBase(ctx, head, p);
  paintHeadOverlay(ctx, regions(32, 0, 8, 8, 8), p);

  // 躯干
  const body = regions(16, 16, 8, 12, 4);
  paintBodyBase(ctx, body, p);
  paintBodyOverlay(ctx, regions(16, 32, 8, 12, 4), p);

  // 右臂 (u=40,v=16) / 左臂 (u=32,v=48)
  const rArm = regions(40, 16, armW, 12, 4);
  paintArmBase(ctx, rArm, p, true);
  paintArmOverlay(ctx, regions(40, 32, armW, 12, 4), p);

  const lArm = regions(32, 48, armW, 12, 4);
  paintArmBase(ctx, lArm, p, false);
  paintArmOverlay(ctx, regions(48, 48, armW, 12, 4), p);

  // 右腿 (u=0,v=16) / 左腿 (u=16,v=48)
  const rLeg = regions(0, 16, 4, 12, 4);
  paintLegBase(ctx, rLeg, p, true);
  paintLegOverlay(ctx, regions(0, 32, 4, 12, 4), p);

  const lLeg = regions(16, 48, 4, 12, 4);
  paintLegBase(ctx, lLeg, p, false);
  paintLegOverlay(ctx, regions(0, 48, 4, 12, 4), p);

  return c.toDataURL('image/png');
}

const presetCache = new Map();
const avatarCache = new Map();

export async function initPresetSkins() {
  for (const theme of Object.keys(PALETTES)) {
    for (const model of ['classic', 'slim']) {
      const key = `${theme}:${model}`;
      if (presetCache.has(key)) continue;
      const skin = generatePresetSkin(model, theme);
      const avatar = await makeAvatarDataUrl(skin);
      presetCache.set(key, { skin, avatar });
    }
  }
}

export function presetSkin(model = 'classic', theme = 'hmd') {
  return presetCache.get(`${theme}:${model === 'slim' ? 'slim' : 'classic'}`) || null;
}

export function presetAvatar(model = 'classic', theme = 'hmd') {
  return presetCache.get(`${theme}:${model === 'slim' ? 'slim' : 'classic'}`)?.avatar || '';
}

export async function makeAvatarDataUrl(skinDataUrl) {
  const key = String(skinDataUrl || '').slice(-80) + ':' + String(skinDataUrl || '').length;
  if (avatarCache.has(key)) return avatarCache.get(key);
  try {
    const img = await loadImage(skinDataUrl);
    const c = document.createElement('canvas');
    c.width = 64; c.height = 64;
    const ctx = c.getContext('2d');
    ctx.imageSmoothingEnabled = false;
    ctx.clearRect(0, 0, 64, 64);
    ctx.drawImage(img, 8, 8, 8, 8, 0, 0, 64, 64);
    if (img.height >= 64) ctx.drawImage(img, 40, 8, 8, 8, 0, 0, 64, 64);
    const url = c.toDataURL('image/png');
    avatarCache.set(key, url);
    return url;
  } catch {
    return '';
  }
}

export async function validateSkinDataUrl(dataUrl) {
  const img = await loadImage(dataUrl);
  if (img.width !== 64 || (img.height !== 64 && img.height !== 32)) {
    throw new Error('皮肤 PNG 必须是 64×64 或 64×32 像素');
  }
  return { width: img.width, height: img.height, slim64: img.height === 64 };
}

export async function validateCapeDataUrl(dataUrl) {
  const img = await loadImage(dataUrl);
  if (img.width > 512 || img.height > 512) {
    throw new Error('披风图片尺寸过大（最大 512×512）');
  }
  return { width: img.width, height: img.height };
}

export const SKIN_THEMES = [
  { id: 'hmd', name: 'HMD 蓝' },
  { id: 'violet', name: '星云紫' },
  { id: 'mint', name: '薄荷青' },
];