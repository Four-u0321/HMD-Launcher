'use strict';
/**
 * HMD Launcher v1.2.2 — macOS (Electron) main process.
 */
const { app, BrowserWindow, ipcMain, shell, Menu, dialog } = require('electron');
const path = require('path');
const fs = require('fs');
const os = require('os');
const core = require('./core');

const APP_NAME = 'HMD Launcher';
const APP_VERSION = core.APP_VERSION;

// 让测试/多开场景走独立目录；正式运行时即默认的 ~/Library/Application Support/HMD Launcher
if (process.env.HMD_USER_DATA) {
  try { app.setPath('userData', process.env.HMD_USER_DATA); } catch { /* ignore */ }
}
app.setName(APP_NAME);

let mainWindow = null;
let logFile = '';

function log(...args) {
  const line = `[${new Date().toISOString()}] ${args.map((a) => (typeof a === 'string' ? a : JSON.stringify(a))).join(' ')}`;
  console.log(line);
  if (logFile) {
    try { fs.mkdirSync(path.dirname(logFile), { recursive: true }); fs.appendFileSync(logFile, line + '\n'); } catch { /* ignore */ }
  }
}

function isTrustedSender(event) {
  return !!(mainWindow && !mainWindow.isDestroyed() && event.sender === mainWindow.webContents);
}

function validHttpUrl(raw) {
  try {
    const u = new URL(String(raw));
    return (u.protocol === 'https:' || u.protocol === 'http:') ? u.toString() : '';
  } catch { return ''; }
}

function registerIpc() {
  ipcMain.handle('hmd:info', async () => ({
    platform: 'macos',
    hostPlatform: process.platform,
    arch: process.arch === 'arm64' ? 'arm64' : 'x64',
    version: APP_VERSION,
    dataDir: app.getPath('userData'),
    device: `${os.type()} ${os.release()} · ${os.cpus()?.[0]?.model || 'Mac'}`,
    electron: process.versions.electron,
  }));

  ipcMain.handle('hmd:checkEnv', async (_event, settings = {}) => core.detectEnv(settings || {}));

  ipcMain.handle('hmd:http', async (event, req = {}) => {
    if (!isTrustedSender(event)) return { ok: false, status: 0, text: '', error: '不受信任的调用' };
    if (process.env.HMD_TEST_DENY_NET === '1') return { ok: false, status: 0, text: '', error: '测试模式禁用网络' };
    const url = validHttpUrl(req.url);
    if (!url) return { ok: false, status: 0, text: '', base64: '', error: '仅支持 http/https 地址' };
    const headers = {};
    if (req.headers && typeof req.headers === 'object') {
      for (const [k, v] of Object.entries(req.headers)) {
        if (typeof k === 'string' && v != null) headers[k] = String(v);
      }
    }
    const method = String(req.method || 'GET').toUpperCase();
    const timeoutMs = Math.min(90000, Math.max(1000, Number(req.timeoutMs) || 30000));
    if (req.binary) {
      const r = await core.httpGetBuffer(url, { headers, timeoutMs });
      if (!r.ok) return { ok: false, status: r.status, base64: '', error: r.error || `HTTP ${r.status}` };
      return { ok: true, status: r.status, base64: Buffer.from(r.bytes).toString('base64'), error: '' };
    }
    const body = req.body == null ? null : String(req.body);
    if (req.binary === false && req.binary !== undefined) {
      // 兼容 native.js 每次统一传入 binary:false 的情况
    }
    const r = await core.httpText(method, url, headers, body, timeoutMs);
    return { ok: r.ok, status: r.status, text: r.text || '', error: r.error || '' };
  });

  ipcMain.handle('hmd:probe', async (_event, rawUrl) => {
    const url = validHttpUrl(rawUrl);
    if (!url) return { ok: false, status: 0, latencyMs: 0, bytesPerSec: 0, bytes: 0, error: '无效链接' };
    return core.probeUrl(url, 12000);
  });

  ipcMain.handle('hmd:download', async (event, payload = {}) => {
    if (!isTrustedSender(event)) return { ok: false, error: '不受信任的调用' };
    const url = validHttpUrl(payload.url);
    if (!url) return { ok: false, error: '仅支持 http/https 下载链接' };
    const id = String(payload.id || '');
    const sender = event.sender;
    const sha256 = /^[a-f0-9]{64}$/i.test(String(payload.sha256 || '')) ? String(payload.sha256) : '';
    const allowedSub = ['', 'launcher', 'game', 'hmods', 'releases'];
    const subdir = allowedSub.includes(String(payload.subdir || '')) ? String(payload.subdir || '') : '';
    log(`下载开始：${payload.fileName} ← ${url.slice(0, 120)}${subdir ? ' [' + subdir + ']' : ''}`);
    const res = await core.handleDownload({
      url, fileName: payload.fileName, subdir, sha256, id,
      downloadsDir: app.getPath('downloads'),
      onProgress: (p) => { try { sender.send('hmd:progress', Object.assign({ id }, p)); } catch { /* ignore */ } },
    });
    log(res.ok ? `下载完成：${res.path}` : `下载失败：${res.error}`);
    return res;
  });

  ipcMain.handle('hmd:installMacLauncher', async (event, payload = {}) => {
    if (!isTrustedSender(event)) return { ok: false, error: '不受信任的调用' };
    const url = validHttpUrl(payload.url);
    if (!url) return { ok: false, error: '仅支持 http/https 下载链接' };
    const id = String(payload.id || '');
    const sender = event.sender;
    const sha256 = /^[a-f0-9]{64}$/i.test(String(payload.sha256 || '')) ? String(payload.sha256) : '';
    const version = String(payload.version || '').slice(0, 40);
    const arch = payload.arch === 'x64' ? 'x64' : 'arm64';
    log(`官方启动器一键安装开始：${version || 'unknown'} ${arch}`);
    const res = await core.installOfficialLauncher({
      url, fileName: payload.fileName, sha256, version, arch,
    }, {
      onProgress: (p) => { try { sender.send('hmd:progress', Object.assign({ id }, p)); } catch { /* ignore */ } },
    });
    log(res.ok ? `官方启动器已安装：${res.path}` : `官方启动器安装失败：${res.error}`);
    return res;
  });

  ipcMain.handle('hmd:launchGame', async (event, payload = {}) => {
    if (!isTrustedSender(event)) return { ok: false, error: '不受信任的调用' };
    const account = payload.account || {};
    log(`启动请求：账户类型=${account.kind || '?'} 名称=${account.name || ''}`);
    const res = await core.launchGame(payload, { log: (m) => log('  ' + m) });
    log(res.ok ? `启动成功：${res.message}` : `启动失败：${res.error}`);
    if (res.detail) log('启动输出：\n' + String(res.detail).slice(0, 1200));
    return res;
  });

  ipcMain.handle('hmd:openOfficialLauncher', async (event, payload = {}) => {
    if (!isTrustedSender(event)) return { ok: false, error: '不受信任的调用' };
    return core.openOfficialLauncher(payload || {});
  });

  ipcMain.handle('hmd:openExternal', async (_event, rawUrl) => {
    const url = validHttpUrl(rawUrl);
    if (!url) return { ok: false, error: '仅支持打开 http/https 链接' };
    try { await shell.openExternal(url); return { ok: true }; } catch (e) { return { ok: false, error: e.message || String(e) }; }
  });

  ipcMain.handle('hmd:windowControl', async (event, action) => {
    if (!isTrustedSender(event) || !mainWindow) return { ok: false };
    if (action === 'minimize') mainWindow.minimize();
    else if (action === 'close') mainWindow.close();
    else if (action === 'maximize' || action === 'toggle-maximize') {
      if (mainWindow.isMaximized()) mainWindow.unmaximize(); else mainWindow.maximize();
    }
    return { ok: true };
  });
}

function buildMenu() {
  if (process.platform !== 'darwin') {
    Menu.setApplicationMenu(null);
    return;
  }
  const template = [
    {
      label: APP_NAME,
      submenu: [
        { label: `关于 ${APP_NAME}`, role: 'about' },
        { type: 'separator' },
        { label: '隐藏', role: 'hide' },
        { label: '隐藏其他', role: 'hideOthers' },
        { label: '全部显示', role: 'unhide' },
        { type: 'separator' },
        { label: `退出 ${APP_NAME}`, role: 'quit' },
      ],
    },
    {
      label: '编辑',
      submenu: [
        { label: '撤销', role: 'undo' }, { label: '重做', role: 'redo' }, { type: 'separator' },
        { label: '剪切', role: 'cut' }, { label: '复制', role: 'copy' }, { label: '粘贴', role: 'paste' },
        { label: '全选', role: 'selectAll' },
      ],
    },
    {
      label: '窗口',
      submenu: [
        { label: '最小化', role: 'minimize' }, { label: '缩放', role: 'zoom' }, { label: '关闭', role: 'close' },
      ],
    },
  ];
  Menu.setApplicationMenu(Menu.buildFromTemplate(template));
}

function createWindow() {
  const isMac = process.platform === 'darwin';
  mainWindow = new BrowserWindow({
    width: 1280,
    height: 820,
    minWidth: 1000,
    minHeight: 680,
    show: false,
    backgroundColor: '#070b12',
    title: APP_NAME,
    frame: true,
    titleBarStyle: isMac ? 'hiddenInset' : 'hidden',
    trafficLightPosition: isMac ? { x: 18, y: 23 } : undefined,
    autoHideMenuBar: !isMac,
    webPreferences: {
      preload: path.join(__dirname, 'preload.js'),
      contextIsolation: true,
      nodeIntegration: false,
      sandbox: true,
      webSecurity: true,
      spellcheck: false,
      backgroundThrottling: false,
      devTools: !app.isPackaged ? true : false,
    },
  });

  mainWindow.once('ready-to-show', () => { mainWindow.show(); });

  mainWindow.webContents.setWindowOpenHandler(({ url }) => {
    const ok = validHttpUrl(url);
    if (ok) shell.openExternal(ok).catch(() => {});
    return { action: 'deny' };
  });
  mainWindow.webContents.on('will-navigate', (event, url) => {
    const target = validHttpUrl(url);
    if (target) shell.openExternal(target).catch(() => {});
    event.preventDefault();
  });

  mainWindow.on('closed', () => { mainWindow = null; });

  const devUrl = process.env.HMD_DEV_URL;
  const indexPath = path.join(__dirname, 'web', 'index.html');
  if (devUrl && !app.isPackaged) {
    mainWindow.loadURL(devUrl);
  } else {
    mainWindow.loadFile(indexPath).catch((err) => {
      dialog.showErrorBox('HMD Launcher 加载失败', `无法加载界面文件：${indexPath}\n${err.message}`);
    });
  }
}

const gotLock = app.requestSingleInstanceLock();
if (!gotLock) {
  app.quit();
} else {
  app.on('second-instance', () => {
    if (mainWindow) {
      if (mainWindow.isMinimized()) mainWindow.restore();
      mainWindow.show();
      mainWindow.focus();
    }
  });

  app.whenReady().then(() => {
    logFile = path.join(app.getPath('userData'), 'logs', 'hmd.log');
    log(`HMD Launcher ${APP_VERSION} 启动（Electron ${process.versions.electron} / ${process.platform} ${process.arch}）`);
    app.setAboutPanelOptions({
      applicationName: APP_NAME,
      applicationVersion: APP_VERSION,
      copyright: '作者：否儿哟 · B站主页 https://space.bilibili.com/585915065/ · 粉丝群 1070539712',
      credits: '非官方粉丝作品，与 Horizon 官方无关。',
    });
    registerIpc();
    buildMenu();
    createWindow();
  });

  app.on('activate', () => {
    if (BrowserWindow.getAllWindows().length === 0) createWindow();
  });

  app.on('window-all-closed', () => { app.quit(); });

  app.on('web-contents-created', (_event, contents) => {
    contents.on('will-attach-webview', (e) => e.preventDefault());
  });
}

function isMac() { return process.platform === 'darwin'; }