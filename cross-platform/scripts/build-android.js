'use strict';
/**
 * 手动工具链打包 Android APK（无需 Gradle）：
 *   aapt2 compile/link -> javac -> d8 -> zipalign -> apksigner
 * 依赖：JDK 17（JAVA_HOME 或 /home/user/jdk17）、Android SDK（ANDROID_SDK_ROOT 或 /home/user/android-sdk，
 *       含 platforms;android-34 与 build-tools;34.0.0）。
 * 用法：node scripts/build-android.js
 */
const fs = require('fs');
const path = require('path');
const { execFileSync } = require('child_process');

const root = path.resolve(__dirname, '..');
const ANDROID = path.join(root, 'android');
const WORK = path.join(root, 'build', 'android-work');
const DIST = path.join(root, 'dist');
const VERSION = '1.2.0';
const VERSION_CODE = '10200';
const MIN_SDK = '26';
const TARGET_SDK = '34';
const BUILD_TOOLS_VERSION = process.env.BUILD_TOOLS_VERSION || '34.0.0';

function findSdk() {
  const candidates = [process.env.ANDROID_SDK_ROOT, process.env.ANDROID_HOME, '/home/user/android-sdk', '/opt/android-sdk'];
  for (const c of candidates) {
    if (c && fs.existsSync(path.join(c, 'platforms', 'android-34', 'android.jar'))) return c;
  }
  throw new Error('未找到 Android SDK（需要 platforms/android-34 与 build-tools/' + BUILD_TOOLS_VERSION + '）');
}
function findJava() {
  const candidates = [process.env.JAVA_HOME, '/home/user/jdk17', '/usr/lib/jvm/java-17-openjdk-amd64'];
  for (const c of candidates) {
    if (c && fs.existsSync(path.join(c, 'bin', 'javac'))) return c;
  }
  // 系统 javac 兜底
  try {
    const p = execFileSync('which', ['javac'], { encoding: 'utf8' }).trim();
    if (p) return path.dirname(path.dirname(p));
  } catch { /* ignore */ }
  throw new Error('未找到 JDK 17（设置 JAVA_HOME 或 /home/user/jdk17）');
}

function run(bin, args, opts = {}) {
  const env = Object.assign({}, process.env, opts.env || {});
  try {
    return execFileSync(bin, args, { stdio: 'pipe', encoding: 'utf8', env, maxBuffer: 32 * 1024 * 1024, cwd: opts.cwd || root });
  } catch (e) {
    const out = [e.stdout, e.stderr].filter(Boolean).join('\n');
    throw new Error(`${path.basename(bin)} 失败：\n${out.slice(0, 6000)}`);
  }
}

function collectFiles(dir, suffix, out = []) {
  for (const ent of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, ent.name);
    if (ent.isDirectory()) collectFiles(p, suffix, out);
    else if (ent.name.endsWith(suffix)) out.push(p);
  }
  return out;
}

function main() {
  const sdk = findSdk();
  const javaHome = findJava();
  const bt = path.join(sdk, 'build-tools', BUILD_TOOLS_VERSION);
  const platformJar = path.join(sdk, 'platforms', 'android-34', 'android.jar');
  for (const tool of ['aapt2', 'd8', 'zipalign', 'apksigner']) {
    if (!fs.existsSync(path.join(bt, tool))) throw new Error(`缺少 ${bt}/${tool}`);
  }
  const env = { JAVA_HOME: javaHome, PATH: `${path.join(javaHome, 'bin')}:${bt}:${process.env.PATH}` };
  const tool = (name) => path.join(bt, name);
  const javaTool = (name) => path.join(javaHome, 'bin', name);

  fs.rmSync(WORK, { recursive: true, force: true });
  fs.mkdirSync(WORK, { recursive: true });
  fs.mkdirSync(DIST, { recursive: true });

  // 0. 确保 assets/web 是最新共享 UI
  const assetsWeb = path.join(ANDROID, 'assets', 'web');
  for (const f of ['index.html', 'styles.css', 'app.bundle.js']) {
    if (!fs.existsSync(path.join(assetsWeb, f))) throw new Error(`缺少 ${assetsWeb}/${f}，请先运行 node scripts/build-web.js --android`);
  }

  // 1. aapt2 compile + link
  console.log('[android] aapt2 compile 资源…');
  const resZip = path.join(WORK, 'res.zip');
  run(tool('aapt2'), ['compile', '--dir', path.join(ANDROID, 'res'), '-o', resZip], { env });
  const genDir = path.join(WORK, 'gen');
  fs.mkdirSync(genDir, { recursive: true });
  const baseApk = path.join(WORK, 'base.apk');
  console.log('[android] aapt2 link…');
  run(tool('aapt2'), [
    'link', '-o', baseApk,
    '-I', platformJar,
    '--manifest', path.join(ANDROID, 'AndroidManifest.xml'),
    '-R', resZip,
    '-A', path.join(ANDROID, 'assets'),
    '--java', genDir,
    '--min-sdk-version', MIN_SDK,
    '--target-sdk-version', TARGET_SDK,
    '--version-code', VERSION_CODE,
    '--version-name', VERSION,
    '--auto-add-overlay',
  ], { env });

  // 2. javac
  console.log('[android] javac 编译 Java 源码…');
  const classesDir = path.join(WORK, 'classes');
  fs.mkdirSync(classesDir, { recursive: true });
  const sources = [...collectFiles(genDir, '.java'), ...collectFiles(path.join(ANDROID, 'src'), '.java')];
  const argFile = path.join(WORK, 'sources.txt');
  fs.writeFileSync(argFile, sources.map((s) => JSON.stringify(s)).join('\n'));
  run(javaTool('javac'), [
    '-encoding', 'UTF-8', '-source', '8', '-target', '8', '-Xlint:-options',
    '-classpath', platformJar,
    '-d', classesDir, `@${argFile}`,
  ], { env });
  const classFiles = collectFiles(classesDir, '.class');
  console.log(`[android] javac 完成，共 ${sources.length} 个源文件 / ${classFiles.length} 个 class`);

  // 3. d8 -> classes.dex
  console.log('[android] d8 生成 dex…');
  const classesJar = path.join(WORK, 'classes.jar');
  run(javaTool('jar'), ['cf', classesJar, '-C', classesDir, '.'], { env });
  const dexDir = path.join(WORK, 'dex');
  fs.mkdirSync(dexDir, { recursive: true });
  run(tool('d8'), ['--release', '--lib', platformJar, '--min-api', MIN_SDK, '--output', dexDir, classesJar], { env });
  const dexFiles = fs.readdirSync(dexDir).filter((f) => f.endsWith('.dex'));
  if (!dexFiles.includes('classes.dex')) throw new Error('d8 未生成 classes.dex');
  console.log('[android] d8 完成：' + dexFiles.join(', '));

  // 4. 合并 dex 到 APK
  const unaligned = path.join(WORK, 'unaligned.apk');
  fs.copyFileSync(baseApk, unaligned);
  for (const f of dexFiles) {
    run('zip', ['-q', '-j', unaligned, path.join(dexDir, f)], { env });
  }
  const aligned = path.join(WORK, 'aligned.apk');
  run(tool('zipalign'), ['-f', '-p', '4', unaligned, aligned], { env });

  // 5. 签名（自签名发布密钥，后续升级 APK 必须用同一 keystore）
  const signDir = path.join(ANDROID, 'signing');
  fs.mkdirSync(signDir, { recursive: true });
  const ks = path.join(signDir, 'hmd-release.jks');
  const storePass = 'hmdlauncher2026';
  const keyAlias = 'hmd';
  if (!fs.existsSync(ks)) {
    console.log('[android] 生成签名密钥…');
    run(javaTool('keytool'), [
      '-genkeypair', '-keystore', ks, '-alias', keyAlias, '-keyalg', 'RSA', '-keysize', '2048',
      '-validity', '10000', '-storepass', storePass, '-keypass', storePass,
      '-dname', 'CN=HMD Launcher, OU=HMD, O=HMD Launcher, L=Jianou, ST=Fujian, C=CN',
    ], { env });
  }
  const outApk = path.join(DIST, `HMD-Launcher-${VERSION}-Android.apk`);
  try { fs.rmSync(outApk, { force: true }); } catch { /* ignore */ }
  console.log('[android] apksigner 签名…');
  run(tool('apksigner'), [
    'sign', '--ks', ks, '--ks-key-alias', keyAlias,
    '--ks-pass', `pass:${storePass}`, '--key-pass', `pass:${storePass}`,
    '--out', outApk, aligned,
  ], { env });

  console.log('[android] 校验 APK 签名与结构…');
  const verify = run(tool('apksigner'), ['verify', '--verbose', '--print-certs', outApk], { env });
  const stat = fs.statSync(outApk);
  console.log(verify.split('\n').filter((l) => /Verified using|Signer #1 certificate (DN|SHA-256)|APK Signature Scheme/.test(l)).join('\n'));
  const badging = run(tool('aapt2'), ['dump', 'badging', outApk], { env });
  console.log(badging.split('\n').filter((l) => /^package:|^sdkVersion:|^targetSdkVersion:|^application-label:|^launchable-activity:/.test(l)).join('\n'));
  console.log(`[android] 完成：${outApk}（${(stat.size / 1048576).toFixed(2)} MB）`);
}

main();