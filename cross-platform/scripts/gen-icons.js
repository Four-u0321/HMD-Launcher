'use strict';
/**
 * 由 build/icon.svg 生成各平台图标（Windows .ico/.png，macOS .icns/web icon.png）。
 * 用法：node scripts/gen-icons.js [windows|mac|all]
 * 依赖：@resvg/resvg-js、png2icons（见 package.json）
 */
const fs = require('fs');
const path = require('path');
const { Resvg } = require('@resvg/resvg-js');
const png2icons = require('png2icons');

const mode = (process.argv[2] || 'all').toLowerCase();
const cpRoot = path.resolve(__dirname, '..');
const repoRoot = process.env.HMD_ICON_REPO_ROOT || path.resolve(cpRoot, '..');
const svgPath = path.join(cpRoot, 'build', 'icon.svg');

function renderPng(size) {
  const svg = fs.readFileSync(svgPath, 'utf8');
  const resvg = new Resvg(svg, { fitTo: { mode: 'width', value: size } });
  return Buffer.from(resvg.render().asPng());
}

const png1024 = renderPng(1024);
const png256 = renderPng(256);

if (mode === 'windows' || mode === 'all') {
  const outDir = path.join(repoRoot, 'src');
  fs.mkdirSync(outDir, { recursive: true });
  const ico = png2icons.createICO(png1024, png2icons.BICUBIC, 0, false);
  if (!ico) throw new Error('createICO failed');
  fs.writeFileSync(path.join(outDir, 'app.ico'), ico);
  fs.writeFileSync(path.join(outDir, 'app.png'), png256);
  console.log('[gen-icons] windows ->', path.join(outDir, 'app.ico'), ico.length);
}
if (mode === 'mac' || mode === 'all') {
  const icns = png2icons.createICNS(png1024, png2icons.BICUBIC, 0);
  if (!icns) throw new Error('createICNS failed');
  fs.mkdirSync(path.join(cpRoot, 'build'), { recursive: true });
  fs.mkdirSync(path.join(cpRoot, 'web'), { recursive: true });
  fs.writeFileSync(path.join(cpRoot, 'build', 'icon.icns'), icns);
  fs.writeFileSync(path.join(cpRoot, 'web', 'icon.png'), png256);
  console.log('[gen-icons] mac ->', path.join(cpRoot, 'build', 'icon.icns'), icns.length, 'web icon', png256.length);
}
