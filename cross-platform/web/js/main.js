import {
  $, $$, esc, fmtBytes, fmtSpeed, fmtNum, fmtDate, timeAgo, debounce,
  readFileAsDataUrl, copyText, toast, openModal, closeModal, icon,
} from './util.js';
import { native, PLATFORM } from './native.js';
import {
  state, saveState, updateSettings, currentAccount, accountById,
  selectAccount, upsertAccount, removeAccount, createOfflineAccount,
  accountSkin, setAccountSkin, clearLocalData,
} from './state.js';
import { initPresetSkins, presetSkin, presetAvatar, makeAvatarDataUrl, validateSkinDataUrl, validateCapeDataUrl, SKIN_THEMES } from './skins.js';
import { createSkinViewer } from './skin3d.js';
import {
  DEFAULT_YGG_SERVER, authenticateYggdrasil, refreshYggdrasil, refreshYggdrasilProfile,
} from './yggdrasil.js';
import { fetchOfficialProfile } from './mojang.js';
import {
  MIRRORS, PLATFORMS, KNOWN_LAUNCHER, LATEST_LAUNCHER_VERSION,
  applyMirror, orderedMirrors, mirrorById, releases,
} from './downloads.js';
import {
  renderDownloadPage, bindDownloadPage, initDownloadUI,
} from './download-page.js';

let appInfo = { platform: PLATFORM, arch: 'x64', version: '1.2.2', dataDir: '', device: '' };
let skinViewer = null;
let launching = false;
let launchStatus = '';
let lastPage = '';
let activitySeq = 0;
const activeDownloads = new Map();

const envState = { loading: false, data: null };
const loginForm = {
  offlineName: '', offlineModel: 'classic', offlineError: '',
  yggServer: DEFAULT_YGG_SERVER, yggUser: '', yggPass: '', yggError: '', yggBusy: false,
  officialId: '', officialError: '', officialBusy: false,
};

function page() {
  const p = state.settings.page;
  return ['home', 'accounts', 'download', 'settings'].includes(p) ? p : 'home';
}

function currentPage() { return page(); }

function persist() { try { saveState(); } catch { /* ignore */ } }

/* ============================================================
 *  Helpers
 * ============================================================ */
function kindLabel(kind) {
  if (kind === 'yggdrasil') return 'LittleSkin / Yggdrasil';
  if (kind === 'official') return 'Microsoft 正版';
  return '离线账户';
}
function kindShort(kind) {
  if (kind === 'yggdrasil') return 'LittleSkin';
  if (kind === 'official') return '正版';
  return '离线';
}
function kindChipClass(kind) {
  if (kind === 'yggdrasil') return 'cyan';
  if (kind === 'official') return 'green';
  return 'accent';
}
function modelLabel(model) { return model === 'slim' ? '纤细模型（3px）' : '经典模型（4px）'; }
function avatarOf(acc, skin) {
  if (acc?.avatarDataUrl) return acc.avatarDataUrl;
  if (skin?.avatarDataUrl) return skin.avatarDataUrl;
  const sk = accountSkin(acc);
  return sk.avatarDataUrl || presetAvatar(sk.model, sk.theme || 'hmd');
}

function errorModal(title, msg, detail = '') {
  const body = `<div class="alert danger">${icon('info')}<div>${esc(msg)}</div></div>
    ${detail ? `<div class="dl-hash mt-12" style="max-height:180px;overflow:auto;white-space:pre-wrap">${esc(detail)}</div>` : ''}`;
  openModal({
    title, body, width: '600px',
    foot: `<button class="btn btn-primary" data-close-modal>知道了</button>`,
    onMount(wrap) { wrap.querySelectorAll('[data-close-modal]').forEach((b) => b.addEventListener('click', closeModal)); },
  });
}

/* ============================================================
 *  Topbar + navigation + global bindings
 * ============================================================ */
function updateTopbar() {
  $$('.nav-btn').forEach((b) => b.classList.toggle('active', b.dataset.nav === page()));
  const ver = $('#brandVer');
  if (ver) ver.textContent = 'v1.2.2';
}

function setPage(p) {
  if (!['home', 'accounts', 'download', 'settings'].includes(p)) p = 'home';
  state.settings.page = p;
  persist();
  render();
  const view = $('#view');
  if (view) view.scrollTop = 0;
}

function bindGlobalOnce() {
  document.addEventListener('click', (e) => {
    const navBtn = e.target.closest('[data-nav]');
    if (navBtn) { setPage(navBtn.dataset.nav); return; }
    const actionEl = e.target.closest('[data-action="go-home"]');
    if (actionEl) { setPage('home'); return; }
    const ext = e.target.closest('[data-external]');
    if (ext) { native.openExternal(ext.dataset.external); return; }
    const win = e.target.closest('[data-win]');
    if (win) {
      if (native.isElectron) native.windowControl(win.dataset.win);
      else toast('窗口控制仅在桌面端可用', 'info', 1800);
    }
  });
  document.addEventListener('keydown', (e) => {
    if ((e.key === 'Enter' || e.key === ' ') && e.target.matches?.('[data-action="go-home"]')) {
      e.preventDefault(); setPage('home');
    }
    if (e.key === 'Escape') closeModal();
  });
}

/* ============================================================
 *  Skin viewer lifecycle
 * ============================================================ */
function disposeSkinViewer() {
  if (skinViewer) {
    try { skinViewer.dispose(); } catch { /* ignore */ }
    skinViewer = null;
  }
}

async function mountSkinViewer() {
  disposeSkinViewer();
  const canvas = document.querySelector('#skinCanvas');
  if (!canvas) return;
  const emptyEl = document.querySelector('#skinEmpty');
  try {
    if (emptyEl) { emptyEl.style.display = 'grid'; emptyEl.textContent = '正在加载 3D 预览…'; }
    skinViewer = await createSkinViewer(canvas, {
      onError(err) { if (emptyEl) { emptyEl.style.display = 'grid'; emptyEl.textContent = err || '3D 预览不可用'; } },
    });
    // 页面在加载期间可能已切换
    if (!document.body.contains(canvas) || page() !== 'accounts') { disposeSkinViewer(); return; }
    const acc = currentAccount();
    const sk = accountSkin(acc);
    const useSkin = sk.skinDataUrl || presetSkin('classic', 'hmd').skin;
    await skinViewer.setSkin(useSkin, sk.model, sk.capeDataUrl || '');
    skinViewer.setAutoRotate(state.settings.autoRotate !== false);
    if (emptyEl) emptyEl.style.display = 'none';
  } catch (e) {
    if (emptyEl) { emptyEl.style.display = 'grid'; emptyEl.textContent = '3D 预览加载失败：' + (e?.message || e); }
  }
}

/* ============================================================
 *  Environment check
 * ============================================================ */
function envBoxesHtml() {
  const e = envState.data;
  if (envState.loading && !e) {
    return `<div class="env-box"><div class="ek">环境检测</div><div class="ev">正在检测…</div></div>
      <div class="env-box"><div class="ek">平台</div><div class="ev">${esc(appInfo.platform)}</div></div>
      <div class="env-box"><div class="ek">版本</div><div class="ev">HMD Launcher v1.2.2</div></div>`;
  }
  if (!e) {
    return `<div class="env-box"><div class="ek">环境检测</div><div class="ev">尚未检测</div></div>
      <div class="env-box"><div class="ek">平台</div><div class="ev">${esc(appInfo.platform)}</div></div>
      <div class="env-box"><div class="ek">版本</div><div class="ev">HMD Launcher v1.2.2</div></div>`;
  }
  if (e.error) {
    return `<div class="env-box"><div class="ek">环境检测</div><div class="ev">检测失败：${esc(e.error)}</div></div>`;
  }
  if (e.platform === 'macos') {
    return `<div class="env-box"><div class="ek">Horizon 官方启动器</div><div class="ev">${e.horizonInstalled ? '已检测到' : '未检测到（可在下载安装中一键安装）'}</div></div>
      <div class="env-box"><div class="ek">Horizon 游戏本体</div><div class="ev">${e.gameInstalled ? '已检测到' : '未检测到（官方启动器可自动安装）'}</div></div>
      <div class="env-box"><div class="ek">设备架构</div><div class="ev">${e.arch === 'arm64' ? 'Apple Silicon (arm64)' : 'Intel (x64)'}</div></div>`;
  }
  if (e.platform === 'android') {
    return `<div class="env-box"><div class="ek">设备</div><div class="ev">${esc(e.device || appInfo.device || 'Android')}</div></div>
      <div class="env-box"><div class="ek">架构</div><div class="ev">${esc(e.arch || appInfo.arch || 'arm64')}</div></div>
      <div class="env-box"><div class="ek">游戏启动</div><div class="ev">Horizon 暂无 Android 客户端</div></div>`;
  }
  return `<div class="env-box"><div class="ek">运行模式</div><div class="ev">网页预览</div></div>
    <div class="env-box"><div class="ek">本地启动</div><div class="ev">仅桌面端可用</div></div>
    <div class="env-box"><div class="ek">版本</div><div class="ev">HMD Launcher v1.2.2</div></div>`;
}

function envNoteHtml() {
  if (appInfo.platform === 'macos') {
    return 'macOS 版会优先调用官方 Horizon 启动器进行 Microsoft 正版启动；离线 / LittleSkin 账户会直接调用 horizon-client 并注入本地认证桥。首次运行如未安装游戏，请先在官方启动器中安装 Horizon。';
  }
  if (appInfo.platform === 'android') {
    return 'Horizon 官方目前仅支持 Windows、macOS 与 Linux，没有 Android 客户端。因此 Android 版定位为随身管理伴侣：账户、3D 皮肤预览、hmod 搜索下载与往期版本下载；游戏本体需要复制到电脑运行。';
  }
  return '当前为浏览器预览界面，可体验完整 UI 与 3D 皮肤预览；实际下载、账户登录和启动请使用 Windows 或 macOS 桌面版。';
}

function updateEnvDom() {
  const box = document.querySelector('#envStrip');
  if (box) box.innerHTML = envBoxesHtml();
  const note = document.querySelector('#envNote');
  if (note) note.textContent = envNoteHtml();
}

async function refreshEnv(force = false) {
  if (envState.loading) return;
  if (envState.data && !force) return;
  envState.loading = true;
  updateEnvDom();
  try {
    const data = await native.checkEnv({ horizonPath: state.settings.horizonPath || '', gameDir: state.settings.gameDir || '' });
    envState.data = data || { platform: appInfo.platform };
  } catch (e) {
    envState.data = { error: e?.message || String(e) };
  }
  envState.loading = false;
  updateEnvDom();
  updateLaunchDock();
}

/* ============================================================
 *  Home page
 * ============================================================ */
function renderHome() {
  const plat = appInfo.platform;
  const platName = plat === 'macos' ? 'macOS 桌面版' : plat === 'android' ? 'Android 移动版' : '网页预览模式';
  const features = [
    ['sparkles', '3D 皮肤预览', '基于 Three.js 的实时 3D 预览，支持经典 / 纤细模型、64×64 皮肤、披风与自动旋转。'],
    ['shield', '正版账号 ID 绑定', '输入 Minecraft Java 版正版游戏名或 UUID，从 Mojang 公开档案获取皮肤与披风并在 3D 预览中生效。'],
    ['layers', 'LittleSkin / Yggdrasil 登录', '支持 LittleSkin 与其他 Yggdrasil 认证服务器，自动读取皮肤、披风与真实 UUID。'],
    ['zap', '国内镜像加速', '内置 gh-proxy、v4.gh-proxy 等 5 条线路，一键测速自动选最快，并校验官方 SHA-256。'],
    ['cube', 'hmod 搜索下载', '读取 Horizon 官方 hmod 注册表并校验索引，支持关键词、类型、作者与标签搜索。'],
    ['layers', '往期版本下载', '从 Horizon GitHub Releases 读取启动器与游戏本体历史版本，按平台筛选下载。'],
    ['gamepad', 'Windows / macOS / Android', 'Windows 版升级无边框标题栏；macOS 支持官方启动器与离线启动；Android 作为随身管理伴侣。'],
  ];
  return `<div class="page home-page">
    <section class="card hero">
      <div class="hero-copy">
        <div class="hero-badges">
          <span class="chip accent">v1.2.2 正式版</span>
          <span class="chip cyan">Windows · macOS · Android</span>
          <span class="chip">第三方开源 · 非官方作品</span>
        </div>
        <h1>为 <span class="grad">Horizon</span> 打造的<br/>第三方启动器</h1>
        <p>HMD Launcher 面向 Horizon（Rust 重写的 Minecraft Java 客户端）：支持离线账户、LittleSkin / Yggdrasil 登录、3D 皮肤预览、hmod 搜索下载与往期版本下载，并内置国内加速镜像。</p>
        <div class="hero-actions">
          <button class="btn btn-primary" data-nav="accounts">${icon('user')}进入账户与皮肤</button>
          <button class="btn" data-nav="download">${icon('download')}下载与安装</button>
          <button class="btn btn-ghost" data-external="https://github.com/Four-u0321/HMD-Launcher">${icon('external')}GitHub 仓库</button>
        </div>
        <div class="hero-meta">
          <div class="hero-stat"><strong>v1.2.2</strong><span>当前版本</span></div>
          <div class="hero-stat"><strong>3 端</strong><span>Win · macOS · Android</span></div>
          <div class="hero-stat"><strong>5 条</strong><span>国内下载线路</span></div>
          <div class="hero-stat"><strong>3D</strong><span>实时皮肤预览</span></div>
        </div>
      </div>
      <div class="hero-art">
        <div class="hero-orbit"></div>
        <div class="hero-window">
          <div class="hw-bar"><i></i><i></i><i></i><span>HMD Launcher v1.2.2 · ${esc(platName)}</span></div>
          <div class="hw-body">
            <div class="hw-left">
              <div class="hw-logo"><img src="icon.png" alt="" style="width:100%;height:100%;object-fit:contain;border-radius:10px" /></div>
              <div class="hw-line w80"></div>
              <div class="hw-line w60"></div>
              <div class="hw-line w40"></div>
              <div class="hw-btn">${plat === 'android' ? '随身管理伴侣' : '启动 Horizon'}</div>
            </div>
            <div class="hw-avatar">${icon(plat === 'macos' ? 'apple' : plat === 'android' ? 'android' : 'gamepad')}</div>
          </div>
        </div>
      </div>
    </section>

    <section class="feature-grid">
      ${features.map(([ic, title, desc]) => `<article class="card feature-card">
        <div class="f-icon">${icon(ic)}</div>
        <div><h3>${title}</h3><p>${desc}</p></div>
      </article>`).join('')}
    </section>

    <div class="home-cols">
      <section class="card card-pad">
        <div class="card-head"><h3 class="card-title"><span class="dot"></span>v1.2.2 更新内容</h3><span class="card-hint">最新正式版</span></div>
        <div class="update-list">
          <div class="update-item"><span class="u-ico">1</span><div><strong>高 DPI / 多分辨率自适应</strong>：按系统 DPI 与可用屏幕区域统一缩放字体、控件、窗口与弹窗，解决高分屏字体过大、文字重叠和按钮被遮挡。</div></div>
          <div class="update-item"><span class="u-ico">2</span><div><strong>登录与绑定弹窗适配</strong>：离线登录、LittleSkin / Yggdrasil 第三方登录、正版账号 ID 绑定弹窗全部随分辨率缩放，修复“显示密码”开关显示异常。</div></div>
          <div class="update-item"><span class="u-ico">3</span><div><strong>圆角窗口与列表重绘</strong>：无边框圆角窗口、hmod 列表与往期版本列表在放大后保持对齐，不再出现字体压住按钮。</div></div>
          <div class="update-item"><span class="u-ico">4</span><div><strong>跨平台同步</strong>：Windows、macOS 与 Android 共享 v1.2.2 界面与版本号，同时适配普通屏与高分辨率屏幕。</div></div>
        </div>
        <div class="btn-row mt-12">
          <button class="btn btn-small" data-nav="download">${icon('download')}前往下载安装</button>
          <button class="btn btn-small btn-ghost" data-external="https://github.com/Four-u0321/HMD-Launcher/releases">${icon('external')}查看 Releases</button>
        </div>
      </section>
      <div class="col gap-12">
        <section class="card card-pad">
          <div class="card-head"><h3 class="card-title"><span class="dot"></span>多端支持</h3><span class="chip cyan">当前：${esc(platName)}</span></div>
          <div class="platform-list">
            <div class="platform-row"><div class="p-ico">${icon('monitor')}</div><div class="grow"><strong>Windows x64</strong><span>单文件 exe · v1.2.2 · 圆角无边框</span></div><span class="chip accent">已升级</span></div>
            <div class="platform-row"><div class="p-ico">${icon('apple')}</div><div class="grow"><strong>macOS（Intel / Apple Silicon）</strong><span>Electron 桌面版 · 正版 ID 绑定</span></div><span class="chip accent">已升级</span></div>
            <div class="platform-row"><div class="p-ico">${icon('android')}</div><div class="grow"><strong>Android</strong><span>账户 / 3D 皮肤 / 正版 ID 绑定 / 下载管理</span></div><span class="chip cyan">已同步</span></div>
          </div>
          <div class="field-hint mt-8">Horizon 官方客户端目前仅支持 Windows、macOS、Linux；Android 版用于账户与资源管理，无法直接启动游戏。</div>
        </section>
        <section class="card card-pad">
          <div class="card-head"><h3 class="card-title"><span class="dot"></span>作者与社区</h3><span class="card-hint">非官方作品</span></div>
          <div class="detail-row"><span class="k">作者</span><span class="v">否儿哟</span></div>
          <div class="detail-row"><span class="k">B站主页</span><span class="v"><button class="btn btn-xs" data-external="https://space.bilibili.com/585915065/">打开主页 ↗</button></span></div>
          <div class="detail-row"><span class="k">粉丝群</span><span class="v">1070539712</span></div>
          <div class="detail-row"><span class="k">开源协议</span><span class="v">GPL-3.0</span></div>
        </section>
      </div>
    </div>
  </div>`;
}

/* ============================================================
 *  Accounts page
 * ============================================================ */
function officialBindFormHtml() {
  return `<form id="officialForm" class="method-pane" autocomplete="off" style="margin-top:10px">
    <div class="pane-head"><strong>绑定正版账号 ID</strong><span class="chip green">皮肤与披风</span></div>
    <div class="field">
      <label>正版账号 ID<span class="opt">游戏名或 UUID</span></label>
      <input class="input" id="officialId" value="${esc(loginForm.officialId)}" placeholder="例如 Notch 或 32 位 UUID" autocapitalize="off" spellcheck="false" />
    </div>
    ${loginForm.officialError ? `<div class="field-error mb-0" style="margin-bottom:10px">${esc(loginForm.officialError)}</div>` : ''}
    <button class="btn btn-primary btn-block" id="officialBindBtn" type="submit" ${loginForm.officialBusy ? 'disabled' : ''}>${loginForm.officialBusy ? '<span class="spinner"></span>正在获取皮肤与披风…' : `${icon('shield')}绑定正版 ID / 获取皮肤与披风`}</button>
    <div class="field-hint mt-8">从 Mojang 公开档案读取皮肤与披风，绑定后立即在左侧 3D 预览中生效；不会读取或保存 Microsoft 令牌。</div>
  </form>`;
}

function methodPaneHtml() {
  const m = state.settings.method || 'offline';
  if (m === 'yggdrasil') {
    return `<form id="yggForm" class="method-pane" autocomplete="off">
      <div class="pane-head"><strong>LittleSkin / Yggdrasil 登录</strong><span class="chip cyan">第三方认证</span></div>
      <div class="field">
        <label>认证服务器地址<span class="opt">默认 LittleSkin</span></label>
        <input class="input" id="yggServer" value="${esc(loginForm.yggServer)}" placeholder="https://littleskin.cn/api/yggdrasil" spellcheck="false" />
      </div>
      <div class="field">
        <label>账号（邮箱或玩家名）</label>
        <input class="input" id="yggUser" value="${esc(loginForm.yggUser)}" placeholder="LittleSkin 邮箱 / 角色名" autocapitalize="off" spellcheck="false" />
      </div>
      <div class="field">
        <label>密码<span class="opt">仅本次登录使用，不保存</span></label>
        <input class="input" id="yggPass" type="password" value="${esc(loginForm.yggPass)}" placeholder="LittleSkin 账号密码" />
      </div>
      ${loginForm.yggError ? `<div class="field-error mb-0" style="margin-bottom:10px">${esc(loginForm.yggError)}</div>` : ''}
      <button class="btn btn-primary btn-block" id="yggSubmit" type="submit" ${loginForm.yggBusy ? 'disabled' : ''}>${loginForm.yggBusy ? '<span class="spinner"></span>正在登录并获取皮肤…' : `${icon('shield')}登录并获取皮肤 / 3D 预览`}</button>
      <div class="field-hint mt-8">兼容 LittleSkin 等 Yggdrasil / authlib-injector 认证服务器。登录成功后会自动读取角色 UUID、皮肤与披风；密码不会写入本地 config。</div>
    </form>`;
  }
  if (m === 'official') {
    if (appInfo.platform === 'android') {
      return `<div class="method-pane">
        <div class="pane-head"><strong>Microsoft 正版账户</strong><span class="chip green">官方启动器</span></div>
        <div class="alert warn">${icon('info')}<div>Horizon 官方没有 Android 客户端，Android 版无法启动正版游戏；但可以绑定正版账号 ID 获取皮肤与披风并用于 3D 预览。</div></div>
        ${officialBindFormHtml()}
      </div>`;
    }
    if (appInfo.platform === 'macos') {
      return `<div class="pane-head"><strong>Microsoft 正版账户</strong><span class="chip green">官方启动器</span></div>
        <div class="method-pane">
          <div class="alert info" style="margin-bottom:10px">${icon('info')}<div>正版登录由 Horizon 官方启动器完成，HMD Launcher 不保存 Microsoft 令牌；启动时会自动调用官方启动器的 <span class="mono">play</span> 命令。</div></div>
          <div class="detail-row"><span class="k">官方启动器版本</span><span class="v">Horizon Launcher ${LATEST_LAUNCHER_VERSION}</span></div>
          <div class="detail-row"><span class="k">系统要求</span><span class="v">macOS 12+ · Intel x64 / Apple Silicon</span></div>
          <div class="btn-row mt-12">
            <button class="btn btn-small" id="btnOfficialAccount">${icon('shield')}添加正版账户占位</button>
            <button class="btn btn-small" id="btnOpenOfficial">${icon('external')}打开官方启动器登录</button>
          </div>
          ${officialBindFormHtml()}
        </div>`;
    }
    return `<div class="method-pane">
      <div class="pane-head"><strong>Microsoft 正版账户</strong><span class="chip green">官方启动器</span></div>
      <div class="alert info">${icon('info')}<div>网页预览模式无法调用本地 Horizon 官方启动器；可以直接绑定正版账号 ID 获取皮肤与披风并在 3D 预览中查看。</div></div>
      ${officialBindFormHtml()}
    </div>`;
  }
  return `<form id="offlineForm" class="method-pane" autocomplete="off">
    <div class="pane-head"><strong>离线登录</strong><span class="chip accent">本地账户</span></div>
    <div class="field">
      <label>游戏名称<span class="opt">1–16 位</span></label>
      <input class="input" id="offlineName" maxlength="16" value="${esc(loginForm.offlineName)}" placeholder="字母 / 数字 / 下划线" spellcheck="false" />
    </div>
    <div class="field">
      <label>皮肤模型</label>
      <div class="seg full" id="offlineModelSeg">
        <button type="button" data-offline-model="classic" class="${loginForm.offlineModel !== 'slim' ? 'active' : ''}">经典 4px</button>
        <button type="button" data-offline-model="slim" class="${loginForm.offlineModel === 'slim' ? 'active' : ''}">纤细 3px</button>
      </div>
    </div>
    ${loginForm.offlineError ? `<div class="field-error mb-0" style="margin-bottom:10px">${esc(loginForm.offlineError)}</div>` : ''}
    <button class="btn btn-primary btn-block" type="submit">${icon('user')}添加离线账户</button>
    <div class="field-hint mt-8">UUID 按 Java 离线模式算法生成（MD5 与离线玩家名），与 Horizon 离线启动保持一致；添加后可在下方 3D 预览中查看与更换皮肤。</div>
  </form>`;
}

function accountHeroHtml(acc) {
  if (!acc) {
    return `<div class="card card-pad">
      <div class="empty-state"><strong>还没有账户</strong>在左侧“登录方式”中添加离线账户，或登录 LittleSkin / Microsoft 正版账户。</div>
    </div>`;
  }
  const sk = accountSkin(acc);
  const avatar = avatarOf(acc, sk);
  const isOfficial = acc.kind === 'official';
  const officialBound = isOfficial && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(String(acc.uuid || ''));
  const sub = isOfficial
    ? (officialBound ? '已绑定正版账号 ID · Microsoft 登录与正版验证由 Horizon 官方启动器完成' : '由 Horizon 官方启动器管理 Microsoft 登录与正版验证 · 可绑定正版 ID 获取皮肤与披风')
    : acc.kind === 'yggdrasil'
      ? `认证服务器：${esc(acc.server || DEFAULT_YGG_SERVER)}`
      : '离线账户 · 本地生成 UUID';
  return `<div class="card acc-hero">
    <img class="avatar big" src="${esc(avatar)}" alt="" />
    <div class="grow">
      <div class="acc-hero-name">${esc(acc.name)}<span class="chip ${kindChipClass(acc.kind)}">${esc(kindLabel(acc.kind))}</span><span class="chip">${acc.skinModel === 'slim' ? '纤细' : '经典'}</span>${officialBound ? '<span class="chip cyan">正版 ID 已绑定</span>' : ''}</div>
      <div class="acc-hero-sub">${sub}</div>
      ${isOfficial && !officialBound ? '' : `<div class="uuid-line">UUID: ${esc(acc.uuid || '')}</div>`}
    </div>
    <div class="acc-hero-actions">
      ${acc.kind === 'yggdrasil' ? `<button class="btn btn-small" id="btnRefreshSkin">${icon('refresh')}刷新皮肤</button>` : ''}
      ${isOfficial ? `<button class="btn btn-small" id="btnOpenOfficial2">${icon('external')}官方启动器登录</button>` : `<button class="btn btn-small" data-copy-uuid="${esc(acc.uuid || '')}">${icon('copy')}复制 UUID</button>`}
    </div>
  </div>`;
}

function accountsListHtml() {
  if (!state.accounts.length) return '';
  return `<div class="card card-pad">
    <div class="card-head"><h3 class="card-title"><span class="dot"></span>账户列表</h3><span class="card-hint">共 ${state.accounts.length} 个 · 点击切换当前账户</span></div>
    <div class="accounts-grid">
      ${state.accounts.map((acc) => {
        const cur = acc.id === state.currentId;
        const sk = accountSkin(acc);
        return `<div class="account-card ${cur ? 'current' : ''}" data-account-id="${esc(acc.id)}" role="button" tabindex="0">
          <img class="avatar md" src="${esc(avatarOf(acc, sk))}" alt="" />
          <div class="grow" style="min-width:0">
            <div class="ac-name"><span class="ellipsis">${esc(acc.name)}</span>${cur ? '<span class="chip accent">当前</span>' : ''}</div>
            <div class="ac-sub">${esc(kindShort(acc.kind))} · ${acc.skinModel === 'slim' ? '纤细' : '经典'}</div>
          </div>
          <div class="ac-actions">
            <button class="icon-btn danger" data-account-delete="${esc(acc.id)}" title="删除账户" aria-label="删除账户">${icon('trash')}</button>
          </div>
        </div>`;
      }).join('')}
    </div>
  </div>`;
}

function skinManagerHtml(acc) {
  if (!acc) return '';
  const sk = accountSkin(acc);
  const model = sk.model;
  if (acc.kind === 'official') {
    const bound = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(String(acc.uuid || ''));
    return `<div class="card card-pad">
      <div class="card-head"><h3 class="card-title"><span class="dot"></span>皮肤与外观</h3><span class="card-hint">Microsoft 正版</span></div>
      ${bound
        ? `<div class="detail-row"><span class="k">正版 ID</span><span class="v">${esc(acc.name)}</span></div>
           <div class="detail-row"><span class="k">UUID</span><span class="v mono">${esc(acc.uuid)}</span></div>
           <div class="detail-row"><span class="k">皮肤</span><span class="v">${sk.skinDataUrl && acc.customSkin ? '已从 Mojang 公开档案加载' : (acc.skinDataUrl ? '默认 / 已缓存皮肤' : '未获取')}</span></div>
           <div class="detail-row"><span class="k">披风</span><span class="v">${sk.capeDataUrl ? '已加载，左侧 3D 预览可见' : '该账号未设置披风或未获取'}</span></div>
           <div class="btn-row mt-12"><button class="btn btn-small" id="btnRefreshOfficialSkin" type="button">${icon('refresh')}刷新正版皮肤与披风</button></div>
           <div class="field-hint mt-8">皮肤 / 披风来自 Mojang 公开档案，只保存在本机；正版启动与登录仍由 Horizon 官方启动器完成。</div>`
        : `<div class="alert info">${icon('info')}<div>在左侧“正版”页输入你的正版账号 ID（Minecraft Java 版游戏名或 UUID），即可获取正版皮肤与披风并在左侧 3D 预览中生效。</div></div>`}
    </div>`;
  }
  const themes = SKIN_THEMES.map((t) => `<button class="skin-chip ${!acc.customSkin && (acc.skinTheme || 'hmd') === t.id ? 'active' : ''}" data-skin-theme="${t.id}" title="默认主题：${esc(t.name)}"><img src="${esc(presetAvatar(model, t.id))}" alt="${esc(t.name)}" /></button>`).join('');
  return `<div class="card card-pad">
    <div class="card-head"><h3 class="card-title"><span class="dot"></span>皮肤与外观</h3><span class="card-hint">左侧实时 3D 预览</span></div>
    <div class="drop-zone" id="skinDrop">
      <img class="avatar lg" src="${esc(avatarOf(acc, sk))}" alt="" />
      <div class="grow">
        <div style="font-size:12.5px;font-weight:700;color:#e9f1fc">上传自定义皮肤 PNG</div>
        <div class="field-hint">拖拽到此处，或点击选择文件；接受 64×64 或 64×32 像素皮肤，最大 2 MB。</div>
      </div>
      <input type="file" id="skinFileInput" accept=".png,image/png" hidden />
      <button class="btn btn-small btn-primary" id="btnPickSkin" type="button">${icon('upload')}选择皮肤 PNG</button>
    </div>
    <div class="setting-row" style="margin-top:8px">
      <div class="s-info"><strong>皮肤模型</strong><span>经典 4px 手臂 / 纤细 3px 手臂，仅影响本地预览与离线 / LittleSkin 启动。</span></div>
      <div class="seg" id="skinModelSeg">
        <button type="button" data-skin-model="classic" class="${model === 'classic' ? 'active' : ''}">经典 4px</button>
        <button type="button" data-skin-model="slim" class="${model === 'slim' ? 'active' : ''}">纤细 3px</button>
      </div>
    </div>
    <div class="row wrap gap-12 mt-8">
      <div class="grow" style="min-width:200px">
        <div class="row between"><span class="small" style="color:#c9d7eb;font-weight:650">默认主题皮肤</span><span class="chip">${acc.customSkin ? '当前为自定义皮肤' : '当前为默认皮肤'}</span></div>
        <div class="skin-chips">${themes}</div>
      </div>
      <div class="col gap-6" style="min-width:170px">
        <div class="row gap-6 wrap">
          <input type="file" id="capeFileInput" accept=".png,image/png" hidden />
          <button class="btn btn-small" id="btnPickCape" type="button">${icon('upload')}上传披风 PNG</button>
          ${sk.capeDataUrl ? `<button class="btn btn-small btn-ghost" id="btnClearCape" type="button">${icon('trash')}移除披风</button>` : ''}
        </div>
        ${acc.kind === 'yggdrasil' ? `<button class="btn btn-small btn-ghost" id="btnRefreshSkin2" type="button">${icon('refresh')}从 LittleSkin 刷新皮肤与披风</button>` : ''}
        <div class="field-hint">${sk.capeDataUrl ? '已设置披风，3D 预览中可见。' : '支持 64×32 像素披风 PNG（可选）。'}</div>
      </div>
    </div>
    ${acc.kind === 'yggdrasil' ? `<div class="field-hint mt-8">当前皮肤来自 LittleSkin 档案${acc.customSkin ? '，并已用本地上传的皮肤临时覆盖' : ''}。点“刷新皮肤”会重新从 Yggdrasil 会话服务器读取并覆盖本地皮肤。</div>` : `<div class="field-hint mt-8">离线账户皮肤只保存在本机，可随时上传、更换主题或调整模型；启动时会随账户一并提供给 Horizon。</div>`}
  </div>`;
}

function renderAccounts() {
  const acc = currentAccount();
  const sk = accountSkin(acc);
  const model = sk.model || 'classic';
  const displayName = acc ? acc.name : '演示模型';
  const subMeta = acc
    ? kindLabel(acc.kind)
    : '尚未选择账户 · 可先体验 3D 预览';
  const method = state.settings.method || 'offline';
  return `<div class="page accounts-page">
    <div class="page-head">
      <div>
        <div class="eyebrow">Account &amp; Skin</div>
        <h1 class="page-title">账户与皮肤</h1>
        <div class="page-sub">正版登录（官方启动器） · 离线登录 · LittleSkin 第三方登录 · 3D 实时皮肤预览</div>
      </div>
      <div class="head-actions"><span class="chip cyan">${esc(appInfo.platform === 'macos' ? `macOS ${appInfo.arch === 'arm64' ? 'Apple Silicon' : 'Intel'}` : appInfo.platform === 'android' ? 'Android' : '网页预览')}</span></div>
    </div>
    <div class="account-layout">
      <aside class="account-left">
        <section class="card card-pad">
          <div class="card-head"><h3 class="card-title"><span class="dot"></span>登录方式</h3><span class="card-hint">切换后立即生效</span></div>
          <div class="seg full method-tabs" id="methodTabs">
            <button type="button" data-method="offline" class="${method === 'offline' ? 'active' : ''}">${icon('user')}离线</button>
            <button type="button" data-method="yggdrasil" class="${method === 'yggdrasil' ? 'active' : ''}">${icon('shield')}LittleSkin</button>
            <button type="button" data-method="official" class="${method === 'official' ? 'active' : ''}">${icon('check')}正版</button>
          </div>
          ${methodPaneHtml()}
        </section>

        <section class="card preview-card">
          <div class="card-head" style="margin-bottom:9px">
            <h3 class="card-title"><span class="dot"></span>3D 皮肤预览</h3>
            <span class="card-hint">拖动旋转 · 滚轮缩放 · 双击复位</span>
          </div>
          <div class="preview-stage">
            <canvas id="skinCanvas"></canvas>
            <div class="preview-badge">3D SKIN PREVIEW</div>
            <div class="skin-empty" id="skinEmpty" style="display:none">正在加载 3D 预览…</div>
            <div class="preview-tools">
              <button class="btn btn-xs" id="btnResetView" type="button" title="重置视角">${icon('refresh')}重置</button>
              <button class="btn btn-xs" id="btnAutoRotate" type="button">${icon('sparkles')}${state.settings.autoRotate !== false ? '暂停旋转' : '自动旋转'}</button>
            </div>
          </div>
          <div class="preview-foot">
            <div class="preview-name"><span class="ellipsis">${esc(displayName)}</span><span class="chip ${acc ? kindChipClass(acc.kind) : ''}">${acc ? esc(kindShort(acc.kind)) : '演示'}</span></div>
            <div class="preview-meta"><span>${esc(subMeta)}</span><span>·</span><span>${modelLabel(model)}</span>${sk.capeDataUrl ? '<span>·</span><span>披风</span>' : ''}</div>
            <div class="preview-hint">实时 3D 渲染：皮肤层、第二层装饰与披风均可见。上传的皮肤仅保存在本机。</div>
          </div>
        </section>
      </aside>

      <div class="account-right">
        ${accountHeroHtml(acc)}
        ${accountsListHtml()}
        ${skinManagerHtml(acc)}
        <section class="card card-pad">
          <div class="card-head"><h3 class="card-title"><span class="dot"></span>运行环境</h3><span class="card-hint">启动前检测</span></div>
          <div class="env-strip" id="envStrip">${envBoxesHtml()}</div>
          <div class="field-hint mt-8" id="envNote">${esc(envNoteHtml())}</div>
          <div class="btn-row mt-8">
            <button class="btn btn-small" id="btnRefreshEnv" type="button">${icon('refresh')}重新检测环境</button>
            ${appInfo.platform === 'macos' ? `<button class="btn btn-small" data-nav="download">${icon('download')}去下载 / 安装官方启动器</button>` : ''}
          </div>
        </section>
      </div>
    </div>
  </div>`;
}

/* ============================================================
 *  Settings page
 * ============================================================ */
function renderSettings() {
  const s = state.settings;
  const mirror = s.mirror || 'auto';
  return `<div class="page settings-page">
    <div class="page-head">
      <div>
        <div class="eyebrow">Settings</div>
        <h1 class="page-title">设置</h1>
        <div class="page-sub">启动参数、下载镜像与本地数据 · 修改会自动保存</div>
      </div>
      <div class="head-actions"><span class="chip cyan">v1.2.2</span></div>
    </div>
    <div class="settings-grid">
      <section class="card">
        <div class="card-head"><h3 class="card-title"><span class="dot"></span>启动设置</h3><span class="card-hint">离线 / LittleSkin 启动使用</span></div>
        <div class="field">
          <label>默认服务器地址<span class="opt">可选，留空直连</span></label>
          <input class="input" id="setServer" value="${esc(s.server || '')}" placeholder="例如 play.example.com 或 host:port" spellcheck="false" />
          <div class="field-hint">右下角启动坞中的服务器地址也会实时同步到这里。</div>
        </div>
        <div class="field">
          <label>Horizon 游戏目录<span class="opt">可选，留空自动检测</span></label>
          <input class="input" id="setGameDir" value="${esc(s.gameDir || '')}" placeholder="Horizon 游戏本体所在目录" spellcheck="false" />
          <div class="field-hint">macOS 默认会检测 ~/Library/Application Support/horizon 与官方启动器 versions 目录；通常无需填写。</div>
        </div>
        <div class="field" style="margin-bottom:0">
          <label>Horizon 官方启动器路径<span class="opt">可选</span></label>
          <input class="input" id="setHorizonPath" value="${esc(s.horizonPath || '')}" placeholder="例如 /Applications/Horizon.app 或 ~/Applications/Horizon.app" spellcheck="false" />
          <div class="field-hint">正版账户启动与“打开官方启动器”会优先使用该路径；留空自动检测。</div>
        </div>
      </section>

      <section class="card">
        <div class="card-head"><h3 class="card-title"><span class="dot"></span>下载与外观</h3><span class="card-hint">自动保存</span></div>
        <div class="field">
          <label>下载镜像策略</label>
          <select class="select" id="setMirror">
            <option value="auto" ${mirror === 'auto' ? 'selected' : ''}>自动选择（优先最快的国内镜像）</option>
            <option value="official" ${mirror === 'official' ? 'selected' : ''}>GitHub 官方直连优先</option>
            ${MIRRORS.filter((m) => m.id !== 'official').map((m) => `<option value="${m.id}" ${mirror === m.id ? 'selected' : ''}>${esc(m.name)}</option>`).join('')}
          </select>
          <div class="field-hint">可在“下载安装”页面对各线路一键测速并自动选择最快线路。</div>
        </div>
        <div class="setting-row">
          <div class="s-info"><strong>3D 皮肤预览自动旋转</strong><span>打开账户页时让模型缓慢旋转展示，随时可手动拖动。</span></div>
          <label class="switch"><input type="checkbox" id="setAutoRotate" ${s.autoRotate !== false ? 'checked' : ''} /><span></span></label>
        </div>
        <div class="setting-row">
          <div class="s-info"><strong>离线默认纤细模型</strong><span>新添加的离线账户默认使用 3px 纤细手臂；已有账户不受影响。</span></div>
          <label class="switch"><input type="checkbox" id="setSlimDefault" ${s.slimDefault ? 'checked' : ''} /><span></span></label>
        </div>
        <div class="setting-row">
          <div class="s-info"><strong>清空本地数据</strong><span>删除本机保存的账户、皮肤、设置与页面状态（不会删除已下载文件）。</span></div>
          <button class="btn btn-small btn-danger" id="btnClearData" type="button">${icon('trash')}清空数据</button>
        </div>
      </section>

      <section class="card">
        <div class="card-head"><h3 class="card-title"><span class="dot"></span>关于 HMD Launcher</h3><span class="card-hint">作者：否儿哟</span></div>
        <div class="about-box">
          <div class="about-logo"><img src="icon.png" alt="HMD Launcher" /></div>
          <div class="about-name">HMD Launcher</div>
          <div class="about-version">v1.2.2 · Windows / macOS / Android · GPL-3.0</div>
          <div class="about-links">
            <button class="btn btn-small" data-external="https://github.com/Four-u0321/HMD-Launcher">${icon('external')}GitHub 仓库</button>
            <button class="btn btn-small" data-external="https://space.bilibili.com/585915065/">${icon('external')}B站主页</button>
          </div>
        </div>
        <div class="detail-row mt-12"><span class="k">当前平台</span><span class="v">${esc(appInfo.platform)} ${esc(appInfo.arch || '')}</span></div>
        <div class="detail-row"><span class="k">数据目录</span><span class="v">${esc(appInfo.dataDir || '—')}</span></div>
        <div class="detail-row"><span class="k">粉丝群</span><span class="v">1070539712</span></div>
        <div class="detail-row"><span class="k">Horizon 支持</span><span class="v">Windows · macOS · Linux</span></div>
      </section>

      <section class="card">
        <div class="card-head"><h3 class="card-title"><span class="dot"></span>平台说明</h3><span class="card-hint">v1.2.2</span></div>
        <div class="alert info" style="margin-bottom:9px">${icon('info')}<div>${esc(envNoteHtml())}</div></div>
        <div class="detail-row"><span class="k">Windows</span><span class="v">单文件 exe · 无边框标题栏 · LittleSkin / 离线 / 正版官方启动器</span></div>
        <div class="detail-row"><span class="k">macOS</span><span class="v">Intel x64 / Apple Silicon arm64 · 官方启动器 0.2.140</span></div>
        <div class="detail-row"><span class="k">Android</span><span class="v">账户 / 3D 皮肤预览 / hmod 搜索下载 / 往期版本下载</span></div>
      </section>
    </div>
  </div>`;
}

/* ============================================================
 *  Page render + binding
 * ============================================================ */
function render(opts = {}) {
  const view = $('#view');
  if (!view) return;
  const keepScroll = !!opts.keepScroll;
  const scrollTop = keepScroll ? view.scrollTop : 0;
  const p = page();
  disposeSkinViewer();
  updateTopbar();
  if (p === 'home') view.innerHTML = renderHome();
  else if (p === 'accounts') view.innerHTML = renderAccounts();
  else if (p === 'download') view.innerHTML = renderDownloadPage(ctx);
  else view.innerHTML = renderSettings();

  if (p === 'accounts') bindAccounts();
  else if (p === 'download') bindDownloadPage(ctx);
  else if (p === 'settings') bindSettings();
  else bindHome();

  if (keepScroll) view.scrollTop = scrollTop;
  else if (lastPage !== p) view.scrollTop = 0;
  lastPage = p;

  if (!envState.data && !envState.loading) refreshEnv(false);
  if (p === 'accounts') mountSkinViewer();
  updateLaunchDock();
}

function rerender(opts = {}) { render(opts); }

function bindHome() {
  // 首页只用全局委托事件（data-nav / data-external）
}

function bindSettings() {
  const onSaved = debounce(() => toast('设置已保存', 'success', 1400), 500);
  const bindText = (id, key) => {
    const el = document.querySelector('#' + id);
    el?.addEventListener('change', () => {
      updateSettings({ [key]: el.value.trim() });
      if (key === 'horizonPath') envState.data = null;
      onSaved();
    });
  };
  bindText('setServer', 'server');
  bindText('setGameDir', 'gameDir');
  bindText('setHorizonPath', 'horizonPath');
  document.querySelector('#setMirror')?.addEventListener('change', (e) => {
    updateSettings({ mirror: e.target.value }); onSaved();
  });
  document.querySelector('#setAutoRotate')?.addEventListener('change', (e) => {
    updateSettings({ autoRotate: !!e.target.checked }); onSaved();
  });
  document.querySelector('#setSlimDefault')?.addEventListener('change', (e) => {
    updateSettings({ slimDefault: !!e.target.checked }); onSaved();
  });
  document.querySelector('#btnClearData')?.addEventListener('click', () => {
    openModal({
      title: '清空本地数据',
      body: `<div class="alert warn">${icon('info')}<div>将删除本机保存的所有账户（离线 / LittleSkin / 正版占位）、自定义皮肤、设置与登录缓存，且无法恢复。已下载的 hmod、启动器与游戏文件不会被删除。</div></div>`,
      foot: `<button class="btn" data-close-modal>取消</button><button class="btn btn-danger" id="btnClearConfirm">${icon('trash')}确认清空</button>`,
      onMount(wrap) {
        wrap.querySelectorAll('[data-close-modal]').forEach((b) => b.addEventListener('click', closeModal));
        wrap.querySelector('#btnClearConfirm')?.addEventListener('click', () => {
          clearLocalData();
          loginForm.offlineName = ''; loginForm.yggUser = ''; loginForm.yggPass = ''; loginForm.yggError = '';
          loginForm.yggServer = DEFAULT_YGG_SERVER; loginForm.offlineError = '';
          envState.data = null;
          closeModal();
          toast('本地数据已清空', 'success');
          render();
        });
      },
    });
  });
}

/* ============================================================
 *  Accounts bindings
 * ============================================================ */
function bindAccounts() {
  const view = $('#view');
  if (!view) return;
  const acc = currentAccount();

  // method tabs
  view.querySelectorAll('#methodTabs [data-method]').forEach((b) => b.addEventListener('click', () => {
    updateSettings({ method: b.dataset.method });
    loginForm.yggError = ''; loginForm.offlineError = '';
    render({ keepScroll: true });
  }));

  // offline form
  const offlineName = view.querySelector('#offlineName');
  offlineName?.addEventListener('input', () => { loginForm.offlineName = offlineName.value; });
  view.querySelectorAll('[data-offline-model]').forEach((b) => b.addEventListener('click', () => {
    loginForm.offlineModel = b.dataset.offlineModel;
    view.querySelectorAll('[data-offline-model]').forEach((x) => x.classList.toggle('active', x === b));
  }));
  view.querySelector('#offlineForm')?.addEventListener('submit', (e) => {
    e.preventDefault();
    const name = (loginForm.offlineName || '').trim();
    if (!name) { loginForm.offlineError = '请输入游戏名称（1–16 位字母、数字、下划线）'; render({ keepScroll: true }); return; }
    const model = loginForm.offlineModel === 'slim' || (loginForm.offlineModel !== 'classic' && state.settings.slimDefault) ? 'slim' : 'classic';
    const existing = state.accounts.find((a) => a.kind === 'offline' && a.name.toLowerCase() === name.toLowerCase());
    if (existing) {
      selectAccount(existing.id);
      loginForm.offlineError = `已存在同名离线账户「${existing.name}」，已为你切换为当前账户。`;
      loginForm.offlineName = '';
      render({ keepScroll: true });
      return;
    }
    try {
      const created = createOfflineAccount(name, model);
      loginForm.offlineName = ''; loginForm.offlineError = '';
      updateSettings({ method: 'offline' });
      toast(`已添加离线账户：${created.name}`, 'success');
      render({ keepScroll: true });
    } catch (err) {
      loginForm.offlineError = err?.message || '创建离线账户失败';
      render({ keepScroll: true });
    }
  });

  // yggdrasil form
  const yServer = view.querySelector('#yggServer');
  const yUser = view.querySelector('#yggUser');
  const yPass = view.querySelector('#yggPass');
  yServer?.addEventListener('input', () => { loginForm.yggServer = yServer.value; });
  yUser?.addEventListener('input', () => { loginForm.yggUser = yUser.value; });
  yPass?.addEventListener('input', () => { loginForm.yggPass = yPass.value; });
  view.querySelector('#yggForm')?.addEventListener('submit', async (e) => {
    e.preventDefault();
    if (loginForm.yggBusy) return;
    loginForm.yggError = '';
    const server = (loginForm.yggServer || '').trim() || DEFAULT_YGG_SERVER;
    const username = (loginForm.yggUser || '').trim();
    const password = loginForm.yggPass || '';
    if (!username || !password) { loginForm.yggError = '请输入 LittleSkin 账号和密码'; render({ keepScroll: true }); return; }
    loginForm.yggBusy = true;
    render({ keepScroll: true });
    try {
      const result = await authenticateYggdrasil(server, username, password);
      const acc = { ...result.account, skinModel: result.account.slim ? 'slim' : (result.account.skinModel || 'classic') };
      upsertAccount(acc, true);
      loginForm.yggPass = ''; loginForm.yggError = ''; loginForm.yggUser = '';
      updateSettings({ method: 'yggdrasil' });
      toast(`已登录：${result.account.name}`, 'success', 3200);
      envState.data = null;
      render({ keepScroll: true });
    } catch (err) {
      loginForm.yggPass = '';
      loginForm.yggError = err?.message || '登录失败';
      render({ keepScroll: true });
    } finally {
      loginForm.yggBusy = false;
    }
  });

  // official buttons
  view.querySelector('#btnOfficialAccount')?.addEventListener('click', addOfficialAccount);
  view.querySelectorAll('#btnOpenOfficial, #btnOpenOfficial2').forEach((b) => b.addEventListener('click', () => openOfficialLauncher()));
  const officialIdInput = view.querySelector('#officialId');
  officialIdInput?.addEventListener('input', () => { loginForm.officialId = officialIdInput.value; });
  view.querySelector('#officialForm')?.addEventListener('submit', async (e) => {
    e.preventDefault();
    if (loginForm.officialBusy) return;
    await bindOfficialProfile(loginForm.officialId);
  });
  view.querySelector('#btnRefreshOfficialSkin')?.addEventListener('click', async () => {
    const a = currentAccount();
    if (a?.kind === 'official') await bindOfficialProfile(a.uuid || a.name);
  });
  view.querySelector('#btnRefreshEnv')?.addEventListener('click', () => refreshEnv(true));

  // current account actions
  view.querySelector('#btnRefreshSkin')?.addEventListener('click', refreshCurrentSkin);
  view.querySelector('#btnRefreshSkin2')?.addEventListener('click', refreshCurrentSkin);
  view.querySelectorAll('[data-copy-uuid]').forEach((b) => b.addEventListener('click', async () => {
    await copyText(b.dataset.copyUuid);
    toast('UUID 已复制到剪贴板', 'success', 1800);
  }));

  // account cards
  view.querySelectorAll('[data-account-id]').forEach((card) => {
    card.addEventListener('click', (e) => {
      if (e.target.closest('[data-account-delete]')) return;
      selectAccount(card.dataset.accountId);
      render({ keepScroll: true });
    });
    card.addEventListener('keydown', (e) => {
      if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); selectAccount(card.dataset.accountId); render({ keepScroll: true }); }
    });
  });
  view.querySelectorAll('[data-account-delete]').forEach((btn) => btn.addEventListener('click', (e) => {
    e.stopPropagation();
    const target = accountById(btn.dataset.accountDelete);
    if (!target) return;
    openModal({
      title: '删除账户',
      body: `<div class="alert warn">${icon('info')}<div>确认删除${esc(kindLabel(target.kind))}「${esc(target.name)}」？该账户的自定义皮肤与本地保存的令牌会一并移除。</div></div>`,
      foot: `<button class="btn" data-close-modal>取消</button><button class="btn btn-danger" id="btnDelConfirm">${icon('trash')}删除</button>`,
      onMount(wrap) {
        wrap.querySelectorAll('[data-close-modal]').forEach((b) => b.addEventListener('click', closeModal));
        wrap.querySelector('#btnDelConfirm')?.addEventListener('click', () => {
          removeAccount(target.id);
          closeModal();
          toast('账户已删除', 'success', 1800);
          render({ keepScroll: true });
        });
      },
    });
  }));

  // preview controls
  view.querySelector('#btnResetView')?.addEventListener('click', () => skinViewer?.reset?.());
  view.querySelector('#btnAutoRotate')?.addEventListener('click', () => {
    const next = state.settings.autoRotate === false;
    updateSettings({ autoRotate: next });
    skinViewer?.setAutoRotate?.(next);
    const btn = view.querySelector('#btnAutoRotate');
    if (btn) btn.innerHTML = `${icon('sparkles')}${next ? '暂停旋转' : '自动旋转'}`;
  });

  // skin upload / theme / model
  if (acc && acc.kind !== 'official') {
    const fileInput = view.querySelector('#skinFileInput');
    const pick = () => fileInput?.click();
    view.querySelector('#btnPickSkin')?.addEventListener('click', pick);
    fileInput?.addEventListener('change', async () => {
      const f = fileInput.files?.[0];
      if (f) await handleSkinFile(f);
    });
    const drop = view.querySelector('#skinDrop');
    if (drop) {
      drop.addEventListener('dragover', (e) => { e.preventDefault(); drop.classList.add('dragover'); });
      drop.addEventListener('dragleave', () => drop.classList.remove('dragover'));
      drop.addEventListener('drop', async (e) => {
        e.preventDefault(); drop.classList.remove('dragover');
        const f = e.dataTransfer?.files?.[0];
        if (f) await handleSkinFile(f);
      });
      drop.addEventListener('click', (e) => { if (e.target === drop || e.target.closest('.grow')) pick(); });
    }

    view.querySelectorAll('[data-skin-theme]').forEach((b) => b.addEventListener('click', () => {
      const theme = b.dataset.skinTheme;
      const model = acc.skinModel === 'slim' ? 'slim' : 'classic';
      const preset = presetSkin(model, theme);
      setAccountSkin(acc.id, { skinDataUrl: preset.skin, avatarDataUrl: preset.avatar, skinTheme: theme, customSkin: false });
      toast('已切换默认主题皮肤', 'success', 1600);
      render({ keepScroll: true });
    }));

    view.querySelectorAll('[data-skin-model]').forEach((b) => b.addEventListener('click', () => {
      const model = b.dataset.skinModel === 'slim' ? 'slim' : 'classic';
      const patch = { skinModel: model };
      if (acc.kind === 'offline' && !acc.customSkin) {
        const preset = presetSkin(model, acc.skinTheme || 'hmd');
        patch.skinDataUrl = preset.skin;
        patch.avatarDataUrl = preset.avatar;
        patch.customSkin = false;
      }
      setAccountSkin(acc.id, patch);
      render({ keepScroll: true });
    }));

    const capeInput = view.querySelector('#capeFileInput');
    view.querySelector('#btnPickCape')?.addEventListener('click', () => capeInput?.click());
    capeInput?.addEventListener('change', async () => {
      const f = capeInput.files?.[0];
      if (f) await handleCapeFile(f);
    });
    view.querySelector('#btnClearCape')?.addEventListener('click', () => {
      setAccountSkin(acc.id, { capeDataUrl: '' });
      toast('已移除披风', 'success', 1600);
      render({ keepScroll: true });
    });
  }
}

async function handleSkinFile(file) {
  const acc = currentAccount();
  if (!acc) return;
  try {
    if (file.size > 2 * 1024 * 1024) throw new Error('皮肤文件过大（PNG 最大 2 MB）');
    if (file.type && file.type !== 'image/png') throw new Error('仅支持 PNG 格式皮肤');
    const dataUrl = await readFileAsDataUrl(file);
    const ok = await validateSkinDataUrl(dataUrl);
    if (!ok) throw new Error('皮肤尺寸必须为 64×64 或 64×32 像素 PNG');
    const avatar = await makeAvatarDataUrl(dataUrl);
    setAccountSkin(acc.id, { skinDataUrl: dataUrl, avatarDataUrl: avatar, customSkin: true });
    toast('皮肤已更新，3D 预览已同步', 'success', 2200);
    render({ keepScroll: true });
  } catch (e) {
    toast('上传皮肤失败：' + (e?.message || e), 'error', 4200);
  }
}

async function handleCapeFile(file) {
  const acc = currentAccount();
  if (!acc) return;
  try {
    if (file.size > 1024 * 1024) throw new Error('披风文件过大（PNG 最大 1 MB）');
    const dataUrl = await readFileAsDataUrl(file);
    const ok = await validateCapeDataUrl(dataUrl);
    if (!ok) throw new Error('披风尺寸必须为 64×32 像素 PNG');
    setAccountSkin(acc.id, { capeDataUrl: dataUrl });
    toast('披风已更新', 'success', 2000);
    render({ keepScroll: true });
  } catch (e) {
    toast('上传披风失败：' + (e?.message || e), 'error', 4200);
  }
}

function addOfficialAccount() {
  if (native.platform !== 'macos') {
    toast('正版账户占位仅用于 macOS 官方启动器', 'info', 3000);
    return;
  }
  let acc = state.accounts.find((a) => a.kind === 'official');
  if (!acc) {
    const preset = presetSkin('classic', 'violet');
    acc = {
      id: 'official-microsoft', kind: 'official', name: 'Microsoft 正版',
      uuid: '', skinModel: 'classic', skinTheme: 'violet',
      customSkin: false, skinDataUrl: preset.skin, avatarDataUrl: preset.avatar,
      capeDataUrl: '', createdAt: Date.now(), official: true,
    };
    upsertAccount(acc, true);
    toast('已添加正版账户占位，绑定正版 ID 后可获取皮肤与披风', 'success', 3600);
  } else {
    selectAccount(acc.id);
    toast('已切换为正版账户占位', 'info', 2000);
  }
  updateSettings({ method: 'official' });
  render({ keepScroll: true });
}

async function bindOfficialProfile(idRaw) {
  if (loginForm.officialBusy) return;
  const id = String(idRaw || '').trim();
  if (!id) {
    loginForm.officialError = '请输入正版账号 ID（游戏名或 UUID）';
    render({ keepScroll: true });
    return;
  }
  loginForm.officialBusy = true;
  loginForm.officialError = '';
  render({ keepScroll: true });
  try {
    const profile = await fetchOfficialProfile(id);
    let acc = state.accounts.find((a) => a.kind === 'official');
    const preset = presetSkin(profile.slim ? 'slim' : 'classic', acc?.skinTheme || 'violet');
    const skinDataUrl = profile.skinDataUrl || acc?.skinDataUrl || preset.skin;
    const avatarDataUrl = profile.avatarDataUrl || acc?.avatarDataUrl || preset.avatar;
    const next = {
      ...(acc || {}),
      id: acc?.id || 'official-microsoft',
      kind: 'official',
      name: profile.name,
      uuid: profile.uuid,
      skinModel: profile.slim ? 'slim' : 'classic',
      skinDataUrl,
      avatarDataUrl,
      capeDataUrl: profile.capeDataUrl || '',
      customSkin: !!profile.skinDataUrl,
      official: true,
      officialBound: true,
      updatedAt: Date.now(),
      createdAt: acc?.createdAt || Date.now(),
    };
    upsertAccount(next, true);
    updateSettings({ method: 'official' });
    loginForm.officialId = profile.name;
    loginForm.officialError = '';
    const tip = profile.skinDataUrl
      ? `已绑定正版 ID：${profile.name}${profile.capeDataUrl ? ' · 皮肤与披风已加载' : ' · 皮肤已加载（未设置披风）'}`
      : `已绑定正版 ID：${profile.name} · 未获取到皮肤`;
    toast(tip + '，3D 预览已更新', 'success', 3600);
  } catch (e) {
    loginForm.officialError = e?.message || '获取正版皮肤与披风失败';
    toast(loginForm.officialError, 'error', 4200);
  } finally {
    loginForm.officialBusy = false;
    render({ keepScroll: true });
  }
}

async function openOfficialLauncher() {
  const res = await native.openOfficialLauncher({ horizonPath: state.settings.horizonPath || '', server: state.settings.server || '' });
  if (res?.ok) {
    toast(res.message || '已打开 Horizon 官方启动器', res.external ? 'info' : 'success', 4200);
  } else {
    errorModal('无法打开 Horizon 官方启动器', res?.error || '未找到官方启动器，请在“下载安装”中下载并安装。', res?.detail || '');
  }
}

async function refreshCurrentSkin() {
  const acc = currentAccount();
  if (!acc || acc.kind !== 'yggdrasil') return;
  toast('正在从认证服务器刷新皮肤与披风…', 'info', 2200);
  try {
    const next = await refreshYggdrasilProfile(acc);
    if (!next || next.profileFetchedAt === acc.profileFetchedAt) {
      toast('刷新失败：认证服务器没有返回可用的档案，请稍后再试', 'error', 4200);
      return;
    }
    const merged = {
      ...acc, ...next,
      skinModel: next.slim ? 'slim' : (acc.skinModel || 'classic'),
      customSkin: !!next.skinDataUrl,
    };
    upsertAccount(merged, acc.id === state.currentId);
    toast('皮肤与披风已从 LittleSkin 刷新', 'success', 2600);
    render({ keepScroll: true });
  } catch (e) {
    toast('刷新失败：' + (e?.message || e), 'error', 4200);
  }
}

/* ============================================================
 *  Launch dock
 * ============================================================ */
function launchLabel() {
  const acc = currentAccount();
  if (appInfo.platform === 'android') return '启动游戏';
  if (acc?.kind === 'official') return '用官方启动器启动';
  return launching ? '启动中…' : '启动游戏';
}

function dockStatusText() {
  if (launching) return launchStatus || '正在准备…';
  if (launchStatus) return launchStatus;
  if (appInfo.platform === 'android') return 'Horizon 暂无 Android 客户端';
  const acc = currentAccount();
  if (!acc) return '请先添加账户';
  if (appInfo.platform === 'macos') {
    const e = envState.data;
    if (e?.horizonInstalled) return acc.kind === 'official' ? '将调用官方启动器' : '启动器已就绪';
    if (e && !e.horizonInstalled) return '未检测到官方启动器';
    return '启动前自动检查环境';
  }
  if (appInfo.platform === 'web') return '网页预览模式';
  return acc.kind === 'yggdrasil' ? 'LittleSkin 已连接' : '离线模式';
}

function updateLaunchDock() {
  const root = document.querySelector('#launchDock');
  if (!root) return;
  const acc = currentAccount();
  const sk = accountSkin(acc);
  const avatar = acc ? avatarOf(acc, sk) : '';
  const disabled = launching;
  root.innerHTML = `<div class="launch-dock" id="launchDockInner">
    <div class="dock-account">
      ${acc ? `<img class="avatar sm" src="${esc(avatar)}" alt="" />` : `<div class="avatar sm" style="display:grid;place-items:center;color:#7f93b3">${icon('user')}</div>`}
      <div style="min-width:0">
        <div class="da-name">${esc(acc ? acc.name : '未登录')}</div>
        <div class="da-kind">${esc(acc ? kindShort(acc.kind) : '请先添加账户')}</div>
      </div>
    </div>
    <div class="dock-server">
      <input class="input" id="dockServer" placeholder="服务器地址（留空直连）" value="${esc(state.settings.server || '')}" spellcheck="false" autocomplete="off" />
    </div>
    <div class="dock-status" title="${esc(dockStatusText())}">${esc(dockStatusText())}</div>
    <button class="btn btn-primary btn-launch" id="btnLaunch" ${disabled ? 'disabled' : ''}>${launching ? '<span class="spinner"></span>启动中…' : `${icon(appInfo.platform === 'android' ? 'info' : 'play')}${launchLabel()}`}</button>
  </div>`;
  const btn = document.querySelector('#btnLaunch');
  btn?.addEventListener('click', doLaunch);
  const serverInput = document.querySelector('#dockServer');
  serverInput?.addEventListener('input', () => {
    updateSettings({ server: serverInput.value.trim() });
    const setServer = document.querySelector('#setServer');
    if (setServer) setServer.value = state.settings.server;
  });
  serverInput?.addEventListener('keydown', (e) => { if (e.key === 'Enter' && !launching) doLaunch(); });
}

function showAndroidLaunchModal(acc) {
  openModal({
    title: 'Android 版启动说明',
    width: '600px',
    body: `<div class="alert warn">${icon('info')}<div>Horizon 官方目前仅支持 Windows、macOS 与 Linux，<strong>没有 Android 客户端</strong>。因此 Android 版 HMD Launcher 不能直接启动 Horizon 游戏。</div></div>
      <div class="detail-row mt-12"><span class="k">当前账户</span><span class="v">${esc(acc?.name || '未登录')}</span></div>
      <div class="card card-pad mt-12" style="background:rgba(8,14,26,.5)">
        <div style="font-size:12.5px;font-weight:700;color:#e8f1fc;margin-bottom:6px">Android 版可以做什么？</div>
        <div class="update-list">
          <div class="update-item"><span class="u-ico">1</span><div>添加离线账户或登录 LittleSkin / Yggdrasil，实时 3D 预览皮肤并上传自定义皮肤 / 披风。</div></div>
          <div class="update-item"><span class="u-ico">2</span><div>在“下载安装 → hmod 搜索下载”中搜索并下载 hmod 模组到手机下载目录。</div></div>
          <div class="update-item"><span class="u-ico">3</span><div>在“往期版本下载”中浏览并下载 Windows / macOS / Linux 的 Horizon 启动器与游戏包，再传到电脑使用。</div></div>
        </div>
      </div>
      <div class="field-hint mt-12">如果你希望在电脑上启动游戏，请使用 Windows 或 macOS 版 HMD Launcher，或前往 Horizon 官方下载页获取官方客户端。</div>`,
    foot: `<button class="btn" data-open-horizon-download>${icon('external')}Horizon 官方下载页</button><button class="btn btn-primary" data-close-modal>知道了</button>`,
    onMount(wrap) {
      wrap.querySelectorAll('[data-close-modal]').forEach((b) => b.addEventListener('click', closeModal));
      wrap.querySelector('[data-open-horizon-download]')?.addEventListener('click', () => {
        native.openExternal('https://playhorizon.dev/download');
        closeModal();
      });
    },
  });
}

async function doLaunch() {
  if (launching) return;
  const acc = currentAccount();
  if (!acc) {
    toast('请先在“账户与皮肤”中添加账户', 'error', 2400);
    setPage('accounts');
    return;
  }
  if (appInfo.platform === 'android') {
    showAndroidLaunchModal(acc);
    return;
  }
  launching = true;
  launchStatus = '准备启动…';
  updateLaunchDock();
  let launchAcc = { ...acc };
  try {
    if (acc.kind === 'yggdrasil') {
      launchStatus = '刷新 LittleSkin 令牌…';
      updateLaunchDock();
      try {
        const rr = await refreshYggdrasil(acc);
        if (rr?.ok && rr.account) {
          launchAcc = rr.account;
          upsertAccount(rr.account, acc.id === state.currentId);
        } else if (rr?.error && /令牌|token|过期|失效|重新登录|invalid/i.test(rr.error)) {
          throw new Error(rr.error);
        }
      } catch (e) {
        if (/令牌|token|过期|失效|重新登录|invalid/i.test(e?.message || '')) throw e;
        // 网络异常时仍尝试使用本地缓存的令牌
      }
    }
    const skin = accountSkin(launchAcc);
    const payload = {
      account: {
        ...launchAcc,
        skinDataUrl: skin.skinDataUrl,
        skinModel: skin.model,
        capeDataUrl: skin.capeDataUrl || '',
      },
      settings: {
        server: state.settings.server || '',
        gameDir: state.settings.gameDir || '',
        horizonPath: state.settings.horizonPath || '',
      },
      platform: appInfo.platform,
      appVersion: '1.2.2',
    };
    launchStatus = launchAcc.kind === 'official' ? '正在调用 Horizon 官方启动器…' : '正在启动 Horizon…';
    updateLaunchDock();
    const res = await native.launchGame(payload);
    if (res?.ok) {
      launchStatus = res.message || '已启动';
      toast(res.message || '游戏已启动', 'success', 4200);
      if (res.accountUpdated) upsertAccount(res.accountUpdated, false);
    } else if (res?.external) {
      launchStatus = res.message || '已打开官方下载页';
      toast(res.message || '已打开 Horizon 下载页', 'info', 3600);
    } else {
      launchStatus = '启动失败';
      const msg = res?.error || '启动失败';
      toast(msg, 'error', 6000);
      errorModal('启动失败', msg, res?.detail || '');
    }
  } catch (e) {
    launchStatus = '启动失败';
    const msg = e?.message || String(e);
    toast(msg, 'error', 6000);
    errorModal('启动失败', msg);
  } finally {
    launching = false;
    updateLaunchDock();
  }
}

/* ============================================================
 *  Download activity panel & startDownload
 * ============================================================ */
function ensureActivityRoot() {
  let root = document.querySelector('#dlActivity');
  if (!root) {
    root = document.createElement('div');
    root.id = 'dlActivity';
    root.className = 'dl-activity';
    document.body.appendChild(root);
  }
  return root;
}

function renderActivityItem(item) {
  const root = ensureActivityRoot();
  let el = root.querySelector(`[data-act-id="${item.id}"]`);
  if (!el) {
    el = document.createElement('div');
    el.className = 'dl-act card';
    el.dataset.actId = item.id;
    el.innerHTML = `<div class="row between gap-8">
        <div class="act-name ellipsis" title="${esc(item.name)}">${esc(item.name)}</div>
        <button class="icon-btn act-close" type="button" title="关闭">✕</button>
      </div>
      <div class="progress"><i style="width:0%"></i></div>
      <div class="pr-sub">准备下载…</div>`;
    el.querySelector('.act-close').addEventListener('click', () => { activeDownloads.delete(item.id); el.remove(); });
    root.appendChild(el);
  }
  const pct = item.percent;
  const bar = el.querySelector('.progress > i');
  if (bar) bar.style.width = `${Math.max(0, Math.min(100, pct))}%`;
  const sub = el.querySelector('.pr-sub');
  if (sub) sub.textContent = item.sub;
  el.classList.toggle('done', item.state === 'done');
  el.classList.toggle('failed', item.state === 'failed');
}

function createActivity(name) {
  const id = 'act' + (++activitySeq);
  const item = { id, name, percent: 0, sub: '准备下载…', state: 'active', timer: null };
  activeDownloads.set(id, item);
  renderActivityItem(item);
  return item;
}

function finishActivity(item, state, sub) {
  item.state = state;
  item.sub = sub;
  if (state === 'done') item.percent = 100;
  renderActivityItem(item);
  item.timer = setTimeout(() => {
    activeDownloads.delete(item.id);
    const el = document.querySelector(`[data-act-id="${item.id}"]`);
    if (el) el.remove();
  }, state === 'done' ? 6000 : 20000);
}

function chosenMirrorId() {
  const setting = state.settings.mirror || 'auto';
  if (setting === 'auto') return orderedMirrors('auto', false)[0]?.id || 'gh-proxy';
  return mirrorById(setting).id;
}

async function startDownload({ officialUrl, fileName, subdir = '', sha256 = '', subdirLabel = '' }) {
  let url = officialUrl;
  try {
    const mid = chosenMirrorId();
    url = applyMirror(officialUrl, mid);
  } catch { /* ignore */ }
  const item = createActivity(fileName);
  const baseSub = subdirLabel ? `保存到“下载/HMDLauncher/${subdirLabel}”` : (subdir ? `保存到“下载/HMDLauncher/${subdir}”` : '');
  try {
    const res = await native.download({
      url, fileName, subdir, sha256,
      onProgress(p) {
        if (!p) return;
        if (p.phase === 'done' || p.total === 0 && p.received === 0) return;
        const pct = p.total > 0 ? (p.received / p.total) * 100 : 0;
        item.percent = pct;
        const speed = p.speed ? ` · ${fmtSpeed(p.speed)}` : '';
        item.sub = `${fmtBytes(p.received)}${p.total ? ' / ' + fmtBytes(p.total) : ''}${speed}${p.phase === 'verify' ? ' · 正在校验 SHA-256…' : ''}`;
        renderActivityItem(item);
      },
    });
    if (res?.ok) {
      const msg = res.message || (res.path ? `下载完成：${res.path}` : '下载完成');
      finishActivity(item, 'done', msg);
      toast(msg, 'success', 4600);
      return res;
    }
    const err = res?.error || '下载失败';
    finishActivity(item, 'failed', err);
    toast('下载失败：' + err, 'error', 6000);
    return res;
  } catch (e) {
    const err = e?.message || String(e);
    finishActivity(item, 'failed', err);
    toast('下载失败：' + err, 'error', 6000);
    return { ok: false, error: err };
  }
}

async function installMacHorizon(platformId) {
  if (!native.isElectron || appInfo.platform !== 'macos') {
    toast('一键安装仅在 macOS 桌面版可用；其他平台请下载 ZIP 手动安装', 'info', 3600);
    return;
  }
  const p = PLATFORMS.find((x) => x.id === platformId) || PLATFORMS.find((x) => x.id === 'macos-arm64');
  const asset = p.launcherAsset;
  let version = LATEST_LAUNCHER_VERSION;
  let meta = KNOWN_LAUNCHER.files[asset] || {};
  let official = `https://github.com/horizon-rust/horizon/releases/download/launcher%40${LATEST_LAUNCHER_VERSION}/${asset}`;
  if (releases.loaded) {
    const latest = releases.items.find((x) => x.kind === 'launcher' && x.assets?.[platformId]);
    if (latest) {
      version = latest.version || version;
      const a = latest.assets[platformId];
      meta = { size: a.size, sha256: a.sha256 };
      official = a.url;
    }
  }
  const url = applyMirror(official, chosenMirrorId());
  const item = createActivity(`Horizon 官方启动器 ${version} · ${p.label}`);
  item.sub = '正在下载官方启动器…';
  renderActivityItem(item);
  try {
    const res = await native.installMacLauncher({
      url, fileName: `Horizon-Launcher-${version}-${p.id}.zip`,
      sha256: meta.sha256 || '', arch: platformId === 'macos-arm64' ? 'arm64' : 'x64',
      version,
      onProgress(pg) {
        if (!pg) return;
        if (pg.total > 0) { item.percent = (pg.received / pg.total) * 100; item.sub = `${fmtBytes(pg.received)} / ${fmtBytes(pg.total)}${pg.speed ? ' · ' + fmtSpeed(pg.speed) : ''}`; }
        else if (pg.phase === 'install') { item.sub = '正在解压并安装到 ~/Applications…'; }
        else if (pg.phase === 'verify') { item.sub = '正在校验 SHA-256…'; }
        renderActivityItem(item);
      },
    });
    if (res?.ok) {
      finishActivity(item, 'done', res.message || `已安装到 ${res.path || '~/Applications'}`);
      toast(res.message || 'Horizon 官方启动器已安装', 'success', 5000);
      refreshEnv(true);
    } else {
      const err = res?.error || '安装失败';
      finishActivity(item, 'failed', err);
      toast('安装失败：' + err, 'error', 6000);
    }
  } catch (e) {
    const err = e?.message || String(e);
    finishActivity(item, 'failed', err);
    toast('安装失败：' + err, 'error', 6000);
  }
}

/* ============================================================
 *  Boot
 * ============================================================ */
let ctx = null;

async function boot() {
  try { await initPresetSkins(); } catch (e) { console.error('initPresetSkins', e); }
  try { appInfo = await native.info(); } catch { /* fallback */ }
  appInfo.platform = appInfo.platform || PLATFORM;
  appInfo.version = '1.2.2';

  document.body.classList.add('platform-' + appInfo.platform);
  document.body.classList.toggle('desktop-electron', !!native.isElectron);
  if (appInfo.platform === 'macos') document.body.classList.add('platform-desktop');
  if (appInfo.platform === 'android') document.body.classList.add('platform-mobile');

  initDownloadUI(appInfo);
  if (state.settings.method !== 'yggdrasil' && state.settings.method !== 'official') state.settings.method = 'offline';
  loginForm.offlineModel = state.settings.slimDefault ? 'slim' : 'classic';

  ctx = {
    get appInfo() { return appInfo; },
    get state() { return state; },
    updateSettings, saveState: persist,
    currentPage, rerender,
    toast, openModal: openModal, closeModal,
    startDownload, installMacHorizon,
    refreshEnv,
  };

  bindGlobalOnce();
  render();
  refreshEnv(false);
}

boot();