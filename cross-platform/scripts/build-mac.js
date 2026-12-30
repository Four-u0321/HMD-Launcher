'use strict';
/**
 * 打包 HMD Launcher macOS 版（x64 / arm64）。
 * 用法：node scripts/build-mac.js [x64|arm64|all]
 * 产物：build/mac-out/HMD Launcher-darwin-<arch>/HMD Launcher.app 及 .zip
 */
const fs = require('fs');
const path = require('path');
const crypto = require('crypto');
const { execFileSync } = require('child_process');
const packager = require('@electron/packager');

const root = path.resolve(__dirname, '..');
const ELECTRON_VERSION = '45.8.3';
const APP_VERSION = '1.2.1';
const BUILD = path.join(root, 'build');
const STAGE = path.join(BUILD, 'mac-stage');
const OUT = path.join(BUILD, 'mac-out');
const DIST = path.join(root, 'dist');

function copyFile(src, dest) {
  fs.mkdirSync(path.dirname(dest), { recursive: true });
  fs.copyFileSync(src, dest);
}

function prepareStage() {
  fs.rmSync(STAGE, { recursive: true, force: true });
  fs.mkdirSync(STAGE, { recursive: true });
  for (const f of ['main.js', 'preload.js', 'core.js', 'little-skin-bridge.js']) {
    copyFile(path.join(root, 'macos', f), path.join(STAGE, f));
  }
  const webSrc = path.join(root, 'web');
  const webDest = path.join(STAGE, 'web');
  fs.mkdirSync(webDest, { recursive: true });
  for (const f of ['index.html', 'styles.css', 'app.bundle.js', 'icon.png']) {
    copyFile(path.join(webSrc, f), path.join(webDest, f));
  }
  const pkg = {
    name: 'hmd-launcher',
    productName: 'HMD Launcher',
    version: APP_VERSION,
    description: 'HMD Launcher - Horizon 非官方启动器（macOS 版）',
    author: '否儿哟',
    license: 'MIT',
    main: 'main.js',
    private: true,
  };
  fs.writeFileSync(path.join(STAGE, 'package.json'), JSON.stringify(pkg, null, 2));
  console.log('[build-mac] 临时工程目录已准备：', STAGE);
}

function findRcodesign() {
  const candidates = [
    process.env.RCODESIGN_PATH,
    path.join(BUILD, 'tools', 'rcodesign'),
  ];
  for (const c of candidates) {
    if (c && fs.existsSync(c)) return c;
  }
  try {
    const p = execFileSync('which', ['rcodesign'], { encoding: 'utf8' }).trim();
    if (p) return p;
  } catch { /* ignore */ }
  return '';
}

function adHocSign(appPath) {
  if (process.platform === 'darwin' && fs.existsSync('/usr/bin/codesign')) {
    console.log('[build-mac] codesign --force --deep --sign - ...');
    execFileSync('/usr/bin/codesign', ['--force', '--deep', '--sign', '-', appPath], { stdio: 'inherit' });
    return 'codesign(ad-hoc)';
  }
  const rcodesign = findRcodesign();
  if (!rcodesign) {
    console.warn('[build-mac] 警告：未找到 rcodesign，跳过 ad-hoc 签名（Apple Silicon 可能无法直接打开未签名应用）');
    return '';
  }
  console.log('[build-mac] rcodesign ad-hoc 签名（递归签名所有嵌套 bundle / Mach-O）…');
  execFileSync(rcodesign, ['sign', appPath], { stdio: 'inherit' });
  return 'rcodesign(ad-hoc)';
}

function sha256File(file) {
  const h = crypto.createHash('sha256');
  const fd = fs.openSync(file, 'r');
  try {
    const buf = Buffer.alloc(1024 * 1024);
    let n;
    while ((n = fs.readSync(fd, buf, 0, buf.length, null)) > 0) h.update(buf.subarray(0, n));
  } finally { fs.closeSync(fd); }
  return h.digest('hex');
}

async function packageArch(arch) {
  const appPaths = await packager({
    dir: STAGE,
    out: OUT,
    name: 'HMD Launcher',
    executableName: 'HMD Launcher',
    platform: 'darwin',
    arch,
    electronVersion: ELECTRON_VERSION,
    icon: path.join(BUILD, 'icon.icns'),
    appBundleId: 'dev.hmd.launcher',
    appCategoryType: 'public.app-category.games',
    appCopyright: '© 2026 否儿哟 · 非官方粉丝作品，与 Horizon 官方无关',
    asar: true,
    overwrite: true,
    prune: true,
    ignore: [/^\/web\/js($|\/)/],
    extendInfo: {
      CFBundleShortVersionString: APP_VERSION,
      CFBundleVersion: APP_VERSION,
      LSMinimumSystemVersion: '11.0',
      NSHighResolutionCapable: true,
      LSApplicationCategoryType: 'public.app-category.games',
    },
  });

  fs.mkdirSync(DIST, { recursive: true });
  const results = [];
  for (const outDir of appPaths) {
    // @electron/packager 返回的是输出目录（.../HMD Launcher-darwin-<arch>），.app 在其内部
    const bundleDir = fs.existsSync(path.join(outDir, 'HMD Launcher.app')) ? outDir : path.dirname(outDir);
    const appPath = path.join(bundleDir, 'HMD Launcher.app');
    if (!fs.existsSync(appPath)) throw new Error('未找到打包生成的 HMD Launcher.app：' + outDir);
    const signMethod = adHocSign(appPath);
    const zipName = `HMD-Launcher-${APP_VERSION}-macOS-${arch}.zip`;
    const zipPath = path.join(DIST, zipName);
    try { fs.rmSync(zipPath, { force: true }); } catch { /* ignore */ }
    console.log(`[build-mac] 压缩 ${path.basename(appPath)} -> ${zipPath}`);
    execFileSync('zip', ['-qry', zipPath, path.basename(appPath)], { cwd: bundleDir, stdio: 'inherit' });
    const stat = fs.statSync(zipPath);
    const sha256 = sha256File(zipPath);
    results.push({ arch, appPath, bundleDir, zipPath, zipName, size: stat.size, sha256, signing: signMethod, electronVersion: ELECTRON_VERSION });
    console.log(`[build-mac] ${arch} 完成：${(stat.size / 1048576).toFixed(1)} MB · SHA-256 ${sha256.slice(0, 16)}… · 签名 ${signMethod || '未签名'}`);
  }
  return results;
}

async function main() {
  const arg = (process.argv[2] || 'all').toLowerCase();
  const arches = arg === 'all' ? ['arm64', 'x64'] : [arg];
  for (const a of arches) {
    if (!['x64', 'arm64'].includes(a)) throw new Error('未知架构：' + a);
  }
  fs.rmSync(OUT, { recursive: true, force: true });
  prepareStage();
  const all = [];
  for (const arch of arches) {
    const res = await packageArch(arch);
    all.push(...res);
  }
  fs.writeFileSync(path.join(OUT, 'build-info.json'), JSON.stringify(all, null, 2));
  console.log('[build-mac] 全部完成：');
  for (const r of all) console.log(`  ${r.arch}: ${r.zipPath} (${(r.size / 1048576).toFixed(1)} MB)`);
}

main().catch((e) => { console.error('[build-mac] 失败：', e); process.exit(1); });