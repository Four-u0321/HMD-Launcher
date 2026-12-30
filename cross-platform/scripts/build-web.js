const esbuild = require('esbuild');
const path = require('path');
const fs = require('fs');

const root = path.resolve(__dirname, '..');
const webDir = path.join(root, 'web');

async function main() {
  await esbuild.build({
    entryPoints: [path.join(webDir, 'js', 'main.js')],
    bundle: true,
    format: 'iife',
    target: ['es2020'],
    outfile: path.join(webDir, 'app.bundle.js'),
    minify: false,
    legalComments: 'none',
    define: { 'process.env.NODE_ENV': '"production"' },
    logLevel: 'info',
  });
  console.log('[build-web] web/app.bundle.js 已生成');

  const copyToAndroid = process.argv.includes('--android');
  const copyToElectron = process.argv.includes('--electron') || process.argv.includes('--all');
  if (copyToAndroid || process.argv.includes('--all')) {
    const assetWeb = path.join(root, 'android', 'assets', 'web');
    fs.mkdirSync(assetWeb, { recursive: true });
    for (const f of ['index.html', 'styles.css', 'app.bundle.js', 'icon.png']) {
      fs.copyFileSync(path.join(webDir, f), path.join(assetWeb, f));
    }
    console.log('[build-web] 已复制到 android/assets/web');
  }
  if (copyToElectron) {
    const macWeb = path.join(root, 'macos', 'web');
    fs.mkdirSync(macWeb, { recursive: true });
    for (const f of ['index.html', 'styles.css', 'app.bundle.js', 'icon.png']) {
      fs.copyFileSync(path.join(webDir, f), path.join(macWeb, f));
    }
    console.log('[build-web] 已复制到 macos/web');
  }
}

main().catch((e) => { console.error(e); process.exit(1); });