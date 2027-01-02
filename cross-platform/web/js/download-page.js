import { native } from './native.js';
import { icon, esc, fmtBytes, fmtSpeed, fmtDate, fmtNum, timeAgo, copyText, debounce, toast } from './util.js';
import {
  MIRRORS, PLATFORMS, KNOWN_LAUNCHER, LATEST_LAUNCHER_VERSION, NIGHTLY_SDK_URL,
  applyMirror, orderedMirrors, mirrorById, testMirrors, getBestMirror,
  loadModCatalog, hmod, loadReleases, releases, releaseDownloadInfo,
} from './downloads.js';

const ui = {
  tab: 'horizon',
  hmodQuery: '',
  hmodKind: 'all',
  hmodSort: 'downloads',
  hmodPage: 1,
  releasePlatform: 'windows-x64',
  releaseKind: 'all',
  releaseLimit: 40,
  probeRunning: false,
  probeResults: {},
  refreshTick: 0,
};

const HMOD_PAGE_SIZE = 12;

export function initDownloadUI(appInfo) {
  if (appInfo.platform === 'macos') ui.releasePlatform = appInfo.arch === 'arm64' ? 'macos-arm64' : 'macos-x64';
  else ui.releasePlatform = 'windows-x64';
}

export function getDownloadUI() { return ui; }

function platformOf(id) { return PLATFORMS.find((p) => p.id === id) || PLATFORMS[0]; }

function mirrorLabel(setting) {
  if (!setting || setting === 'auto') {
    const best = getBestMirror();
    return best ? `自动（当前最快：${mirrorById(best).short}）` : '自动（优先国内镜像）';
  }
  return mirrorById(setting).short;
}

function mirrorGridHtml() {
  return MIRRORS.map((m) => {
    const r = ui.probeResults[m.id];
    let meta = '尚未测速';
    const cls = [];
    if (r) {
      if (r.ok) {
        meta = `${r.latencyMs} ms · ${fmtSpeed(r.bytesPerSec)}`;
        if (getBestMirror() === m.id) cls.push('best');
      } else {
        meta = `不可用：${r.error || '失败'}`;
        cls.push('bad');
      }
    }
    return `<div class="mirror-item ${cls.join(' ')}">
      <div class="mi-name">${esc(m.short)}${getBestMirror() === m.id && r?.ok ? ' ✓' : ''}</div>
      <div class="mi-meta" title="${esc(meta)}">${esc(meta)}</div>
    </div>`;
  }).join('');
}

function latestLauncherRelease(platformId) {
  if (!releases.loaded) return null;
  const it = releases.items.find((x) => x.kind === 'launcher' && x.assets?.[platformId]);
  if (!it) return null;
  return { item: it, version: it.version, asset: it.assets[platformId] };
}

function latestLauncherVersion() {
  if (releases.loaded) {
    const it = releases.items.find((x) => x.kind === 'launcher');
    if (it?.version) return it.version;
  }
  return LATEST_LAUNCHER_VERSION;
}

function knownLauncher(platformId) {
  const p = platformOf(platformId);
  const asset = p.launcherAsset;
  const dyn = latestLauncherRelease(platformId);
  const ext = asset.endsWith('.tar.gz') ? '.tar.gz' : '.zip';
  if (dyn) {
    return {
      platform: p, asset, url: dyn.asset.url,
      version: dyn.version,
      fileName: `Horizon-Launcher-${dyn.version}-${platformId}${ext}`,
      size: dyn.asset.size || 0,
      sha256: dyn.asset.sha256 || '',
    };
  }
  const meta = KNOWN_LAUNCHER.files[asset] || {};
  return {
    platform: p,
    asset,
    version: LATEST_LAUNCHER_VERSION,
    url: `https://github.com/horizon-rust/horizon/releases/download/launcher%40${LATEST_LAUNCHER_VERSION}/${asset}`,
    fileName: `Horizon-Launcher-${LATEST_LAUNCHER_VERSION}-${platformId}${ext}`,
    size: meta.size || 0,
    sha256: meta.sha256 || '',
  };
}

function knownGame(platformId) {
  const p = platformOf(platformId);
  const ext = p.gameAsset.endsWith('.tar.gz') ? '.tar.gz' : '.zip';
  return {
    platform: p,
    url: `https://github.com/horizon-rust/horizon/releases/download/nightly/${p.gameAsset}`,
    fileName: `Horizon-Nightly-${platformId}${ext}`,
    size: 0,
    sha256: '',
  };
}

function horizonTabHtml(ctx) {
  const info = ctx.appInfo;
  const platform = info.platform;
  const arch = info.arch || 'x64';
  const currentMac = platform === 'macos' ? (arch === 'arm64' ? 'macos-arm64' : 'macos-x64') : '';
  const otherMac = currentMac === 'macos-arm64' ? 'macos-x64' : 'macos-arm64';
  const cards = [];

  if (platform === 'macos') {
    const cur = knownLauncher(currentMac);
    const other = knownLauncher(otherMac);
    const game = knownGame(currentMac);
    cards.push(`<div class="card dl-card recommend">
      <div class="dl-card-head">
        <div class="dl-ico">${icon('apple')}</div>
        <div class="grow">
          <div class="dl-title">Horizon 官方启动器 ${esc(cur.version)} · ${esc(cur.platform.label)}</div>
          <div class="dl-desc">官方 macOS 启动器 ZIP（内含 Horizon.app），与你当前 Mac 架构匹配。支持 Microsoft 正版登录、Minecraft 资源准备与官方游戏更新。</div>
        </div>
      </div>
      <div class="dl-meta"><span class="chip accent">推荐 · 当前设备</span><span class="chip">${esc(cur.platform.label)}</span>${cur.size ? `<span class="chip">${fmtBytes(cur.size)}</span>` : ''}<span class="chip cyan">v${esc(cur.version)}</span></div>
      ${cur.sha256 ? `<div class="dl-hash" title="SHA-256">SHA-256 ${esc(cur.sha256)}</div>` : ''}
      <div class="dl-actions">
        <button class="btn btn-primary" data-dl-known data-platform="${currentMac}" data-kind="launcher">${icon('download')}下载 ZIP</button>
        <button class="btn" data-install-horizon data-platform="${currentMac}">${icon('package')}一键安装到 ~/Applications</button>
      </div>
    </div>`);
    cards.push(`<div class="card dl-card">
      <div class="dl-card-head">
        <div class="dl-ico">${icon('package')}</div>
        <div class="grow">
          <div class="dl-title">Horizon 游戏本体 · Nightly（${esc(game.platform.label)}）</div>
          <div class="dl-desc">官方 Nightly 游戏压缩包，约 100 MB。通常由 Horizon 官方启动器自动安装与准备；下载后可手动解压或留作备份。</div>
        </div>
      </div>
      <div class="dl-meta"><span class="chip cyan">Nightly</span><span class="chip">${esc(game.platform.label)}</span><span class="chip">约 103 MB</span></div>
      <div class="dl-actions">
        <button class="btn" data-dl-known data-platform="${currentMac}" data-kind="game">${icon('download')}下载 Nightly 游戏包</button>
      </div>
    </div>`);
    cards.push(`<div class="card dl-card">
      <div class="dl-card-head">
        <div class="dl-ico">${icon(other.asset.includes('arm64') ? 'apple' : 'monitor')}</div>
        <div class="grow">
          <div class="dl-title">Horizon 官方启动器 ${esc(other.version)} · ${esc(other.platform.label)}</div>
          <div class="dl-desc">另一架构的官方启动器，用于 Apple Silicon 或 Intel Mac（也可供转存到其他 Mac）。</div>
        </div>
      </div>
      <div class="dl-meta"><span class="chip">${esc(other.platform.label)}</span>${other.size ? `<span class="chip">${fmtBytes(other.size)}</span>` : ''}<span class="chip cyan">v${esc(other.version)}</span></div>
      <div class="dl-actions">
        <button class="btn" data-dl-known data-platform="${otherMac}" data-kind="launcher">${icon('download')}下载 ZIP</button>
      </div>
    </div>`);
  } else if (platform === 'android') {
    cards.push(`<div class="card dl-card recommend">
      <div class="dl-card-head">
        <div class="dl-ico">${icon('android')}</div>
        <div class="grow">
          <div class="dl-title">Android 版 HMD Launcher v1.2.2</div>
          <div class="dl-desc">你正在使用 Android 版。它可以管理离线账户与 LittleSkin / Yggdrasil 账户、预览 3D 皮肤、搜索并下载 hmod、浏览与下载 Horizon 往期版本。</div>
        </div>
      </div>
      <div class="dl-meta"><span class="chip accent">当前设备</span><span class="chip">Android</span><span class="chip cyan">v1.2.2</span></div>
      <div class="dl-actions">
        <button class="btn" data-dltab-jump="hmod">${icon('search')}去搜索 hmod</button>
        <button class="btn" data-dltab-jump="releases">${icon('layers')}浏览往期版本</button>
      </div>
    </div>`);
  } else {
    cards.push(`<div class="card dl-card recommend">
      <div class="dl-card-head">
        <div class="dl-ico">${icon('monitor')}</div>
        <div class="grow">
          <div class="dl-title">HMD Launcher v1.2.2 桌面版</div>
          <div class="dl-desc">Windows 版请使用 HMD-Launcher-v1.2.2-win-x64.exe；macOS 版请选择 Intel 或 Apple Silicon 对应压缩包。当前为浏览器预览界面。</div>
        </div>
      </div>
      <div class="dl-actions"><button class="btn" data-dltab-jump="releases">${icon('layers')}浏览 Horizon 往期版本</button></div>
    </div>`);
  }

  // 其它桌面平台安装包（Android 版尤其有用：可以先下载到手机再传到电脑）
  const desktopIds = platform === 'macos' ? ['windows-x64', 'linux-x64'] : ['windows-x64', 'macos-x64', 'macos-arm64'];
  const miniRows = desktopIds.map((id) => {
    const p = platformOf(id);
    const k = knownLauncher(id);
    return `<div class="release-row card" style="padding:9px 11px">
      <div class="r-main">
        <div class="r-title">${esc(p.label)} 启动器 <span class="chip cyan">v${esc(k.version)}</span></div>
        <div class="r-sub"><span>${esc(k.asset)}</span>${k.size ? `<span>${fmtBytes(k.size)}</span>` : ''}</div>
      </div>
      <div class="r-actions"><button class="btn btn-small" data-dl-known data-platform="${id}" data-kind="launcher">${icon('download')}下载</button></div>
    </div>`;
  }).join('');

  return `<div class="dl-section">
    <div class="dl-cards">${cards.join('')}</div>
    <div class="card card-pad mt-12">
      <div class="card-head"><h3 class="card-title"><span class="dot"></span>${platform === 'android' ? '电脑端安装包（可下载后传输到电脑）' : '其他平台官方启动器'}</h3><span class="card-hint">GitHub Releases · 国内镜像加速</span></div>
      <div class="release-list">${miniRows}</div>
      <div class="mirror-note">安装提示：macOS 首次打开未签名应用若提示“无法验证开发者”，请右键选择“打开”，或在终端执行 <span class="mono">xattr -dr com.apple.quarantine /Applications/Horizon.app</span>；Windows 解压后运行 Horizon Launcher 内的 horizon-launcher.exe 或使用官方 setup 安装包。</div>
    </div>
  </div>`;
}

function hmodCardHtml(p) {
  const first = p.name.trim().charAt(0).toUpperCase() || 'M';
  const tags = [...p.categories, ...p.tags].slice(0, 4);
  return `<article class="card hmod-card">
    <div class="hmod-top">
      <div class="hmod-badge">${esc(first)}</div>
      <div class="grow">
        <div class="hmod-name">${esc(p.name)}</div>
        <div class="hmod-author">${esc(p.authors.slice(0, 2).join('、') || '未知作者')} · ${esc(p.id)}</div>
      </div>
      <span class="chip ${p.kind === 'native-mod' ? 'warn' : 'cyan'}">${esc(p.kindLabel)}</span>
    </div>
    <div class="hmod-summary">${esc(p.summary || '暂无简介')}</div>
    <div class="hmod-tags">${tags.map((t) => `<span class="chip">${esc(t)}</span>`).join('')}${p.versions[0]?.game ? `<span class="chip green">MC ${esc(p.versions[0].game)}</span>` : ''}</div>
    <div class="hmod-foot">
      <span class="hmod-stats">${icon('download', 'ic-inline')} ${fmtNum(p.downloads)} 次下载 · ${p.versions.length} 个版本</span>
      <button class="btn btn-small btn-primary" data-hmod-open="${esc(p.id)}">查看版本 / 下载</button>
    </div>
  </article>`;
}

function filterHmods() {
  const q = ui.hmodQuery.trim().toLowerCase();
  let list = hmod.projects.filter((p) => {
    if (ui.hmodKind !== 'all' && p.kind !== ui.hmodKind) return false;
    if (!q) return true;
    const hay = [p.id, p.name, p.summary, ...p.authors, ...p.tags, ...p.categories].join(' ').toLowerCase();
    return q.split(/\s+/).every((w) => hay.includes(w));
  });
  if (ui.hmodSort === 'name') list.sort((a, b) => a.name.localeCompare(b.name, 'zh-CN'));
  else if (ui.hmodSort === 'updated') list.sort((a, b) => (b.versions[0]?.published || '').localeCompare(a.versions[0]?.published || ''));
  else list.sort((a, b) => b.downloads - a.downloads || a.name.localeCompare(b.name));
  return list;
}

function hmodResultsHtml(ctx) {
  if (!hmod.loaded) return '';
  const list = filterHmods();
  const pages = Math.max(1, Math.ceil(list.length / HMOD_PAGE_SIZE));
  ui.hmodPage = Math.min(Math.max(1, ui.hmodPage), pages);
  const slice = list.slice((ui.hmodPage - 1) * HMOD_PAGE_SIZE, ui.hmodPage * HMOD_PAGE_SIZE);
  const grid = slice.length
    ? `<div class="hmod-grid">${slice.map(hmodCardHtml).join('')}</div>`
    : `<div class="empty-state"><strong>没有匹配的 hmod</strong>换个关键词，或把类型切换到“全部”再试试。</div>`;
  const pager = pages > 1 ? `<div class="pager">
      <button class="btn btn-small" data-hmod-page="${ui.hmodPage - 1}" ${ui.hmodPage <= 1 ? 'disabled' : ''}>上一页</button>
      <span class="pager-info">第 ${ui.hmodPage} / ${pages} 页 · 共 ${list.length} 个 hmod</span>
      <button class="btn btn-small" data-hmod-page="${ui.hmodPage + 1}" ${ui.hmodPage >= pages ? 'disabled' : ''}>下一页</button>
    </div>` : `<div class="pager"><span class="pager-info">共 ${list.length} 个 hmod</span></div>`;
  return `${grid}${pager}`;
}

function hmodTabHtml(ctx) {
  const warn = hmod.warning ? `<div class="alert warn mt-8">${icon('info')}<div>${esc(hmod.warning)}</div></div>` : '';
  const err = hmod.error ? `<div class="alert danger mt-8">${icon('info')}<div>${esc(hmod.error)}</div></div>` : '';
  if (hmod.loading) {
    return `<div class="card"><div class="loading-box"><span class="spinner dark"></span><div>${esc(hmod.progress || '正在加载 hmod 目录…')}</div></div></div>`;
  }
  if (!hmod.loaded) {
    return `<div class="card"><div class="loading-box">
      <div><strong style="color:#dbe7f8">尚未加载 hmod 目录</strong></div>
      <div class="small muted">从 Horizon 官方注册表（dl.playhorizon.dev）读取完整目录索引，首次约 7 MB，下载前会校验 SHA-256。</div>
      <button class="btn btn-primary" data-hmod-reload>${icon('refresh')}加载 hmod 目录</button>
      ${err}${warn}
    </div></div>`;
  }
  const kind = ui.hmodKind;
  return `<div class="dl-section">
    ${warn}
    <div class="toolbar mt-8">
      <div class="search-wrap">${icon('search')}<input class="input" id="hmodSearch" placeholder="搜索 hmod 名称、简介、作者、标签…" value="${esc(ui.hmodQuery)}" autocomplete="off" /></div>
      <select class="select" id="hmodKind" style="width:132px">
        <option value="all" ${kind === 'all' ? 'selected' : ''}>全部类型</option>
        <option value="mod" ${kind === 'mod' ? 'selected' : ''}>内容 Mod</option>
        <option value="native-mod" ${kind === 'native-mod' ? 'selected' : ''}>原生 Mod</option>
      </select>
      <select class="select" id="hmodSort" style="width:138px">
        <option value="downloads" ${ui.hmodSort === 'downloads' ? 'selected' : ''}>下载最多</option>
        <option value="updated" ${ui.hmodSort === 'updated' ? 'selected' : ''}>最近更新</option>
        <option value="name" ${ui.hmodSort === 'name' ? 'selected' : ''}>按名称</option>
      </select>
      <button class="btn btn-small" data-hmod-refresh>${icon('refresh')}刷新目录</button>
      <span class="result-count">目录生成：${esc(fmtDate(hmod.generated))} · 已缓存</span>
    </div>
    <div id="hmodResults">${hmodResultsHtml(ctx)}</div>
  </div>`;
}

function releaseListHtml(ctx) {
  if (!releases.loaded) return '';
  const platformId = ui.releasePlatform;
  const items = releases.items.filter((it) => it.assets?.[platformId] && (ui.releaseKind === 'all' || it.kind === ui.releaseKind));
  const shown = items.slice(0, ui.releaseLimit);
  if (!items.length) {
    return `<div class="empty-state"><strong>该平台暂无可用版本</strong>可以切换上方的平台筛选查看 Windows / macOS / Linux 的 Horizon 往期版本。</div>`;
  }
  const rows = shown.map((it) => {
    const info = releaseDownloadInfo(it, platformId);
    const idx = releases.items.indexOf(it);
    return `<div class="release-row card">
      <div class="r-main">
        <div class="r-title">${esc(it.displayName)} <span class="chip ${it.kind === 'launcher' ? 'accent' : 'cyan'}">${it.kind === 'launcher' ? '启动器' : '游戏本体'}</span></div>
        <div class="r-sub"><span>${esc(it.publishedDate)}</span><span>${esc(info.name)}</span>${info.size ? `<span>${fmtBytes(info.size)}</span>` : ''}<span class="mono">${esc(it.tag)}</span></div>
        ${info.sha256 ? `<div class="r-hash" title="${esc(info.sha256)}">SHA-256 ${esc(info.sha256)}</div>` : ''}
      </div>
      <div class="r-actions">
        <button class="btn btn-small btn-primary" data-release-dl="${idx}" data-platform="${platformId}">${icon('download')}下载</button>
      </div>
    </div>`;
  }).join('');
  const more = items.length > shown.length
    ? `<div class="pager"><button class="btn btn-small" data-release-more>加载更多（还有 ${items.length - shown.length} 个）</button></div>` : '';
  return `${rows}${more}`;
}

function releasesTabHtml(ctx) {
  const warnCls = releases.warning ? 'warn' : '';
  const warn = releases.warning ? `<div class="alert warn mt-8">${icon('info')}<div>${esc(releases.warning)}</div></div>` : '';
  const err = releases.error ? `<div class="alert danger mt-8">${icon('info')}<div>${esc(releases.error)}</div></div>` : '';
  const platformNote = ctx.appInfo.platform === 'android'
    ? `<div class="alert info mt-8">${icon('info')}<div>Android 无法直接运行 Horizon 游戏，但可以在此浏览并下载 Windows / macOS / Linux 的往期启动器与游戏包，保存到手机的“下载/HMDLauncher/releases”目录后再传到电脑使用。</div></div>`
    : '';
  const top = `<div class="toolbar mt-8">
      <select class="select" id="releasePlatform" style="width:210px">
        ${PLATFORMS.map((p) => `<option value="${p.id}" ${p.id === ui.releasePlatform ? 'selected' : ''}>${esc(p.label)}</option>`).join('')}
      </select>
      <select class="select" id="releaseKind" style="width:130px">
        <option value="all" ${ui.releaseKind === 'all' ? 'selected' : ''}>全部类型</option>
        <option value="launcher" ${ui.releaseKind === 'launcher' ? 'selected' : ''}>启动器</option>
        <option value="game" ${ui.releaseKind === 'game' ? 'selected' : ''}>游戏本体</option>
      </select>
      <button class="btn btn-small" data-releases-refresh>${icon('refresh')}刷新列表</button>
      <span class="result-count" id="releaseCount"></span>
    </div>`;
  if (releases.loading) {
    return `<div class="card"><div class="loading-box"><span class="spinner dark"></span><div>正在通过镜像获取 Horizon 往期版本列表…</div></div></div>`;
  }
  if (!releases.loaded) {
    return `<div class="card"><div class="loading-box">
      <div><strong style="color:#dbe7f8">尚未获取往期版本列表</strong></div>
      <div class="small muted">通过国内镜像读取 GitHub Releases（最多 3 页 / 300 个版本），包含启动器和游戏本体。</div>
      <button class="btn btn-primary" data-releases-load>${icon('refresh')}加载往期版本</button>
      ${err}${warn}
    </div></div>`;
  }
  return `<div class="dl-section">${platformNote}${top}${warn}${err}<div id="releaseList" class="release-list mt-8">${releaseListHtml(ctx)}</div></div>`;
}

function updateReleaseCount() {
  const el = document.querySelector('#releaseCount');
  if (!el || !releases.loaded) return;
  const n = releases.items.filter((it) => it.assets?.[ui.releasePlatform] && (ui.releaseKind === 'all' || it.kind === ui.releaseKind)).length;
  el.textContent = `共 ${n} 个可用版本 · 已缓存 ${timeAgo(releases.fetchedAt)}`;
}

export function renderDownloadPage(ctx) {
  const mirror = ctx.state.settings.mirror || 'auto';
  const info = ctx.appInfo;
  const tab = ui.tab;
  const body = tab === 'hmod' ? hmodTabHtml(ctx) : tab === 'releases' ? releasesTabHtml(ctx) : horizonTabHtml(ctx);
  return `<div class="page dl-page">
    <div class="page-head">
      <div>
        <div class="eyebrow">Download Center</div>
        <h1 class="page-title">下载与安装</h1>
        <div class="page-sub">国内加速镜像 · SHA-256 校验 · Horizon 启动器、hmod 模组与往期版本</div>
      </div>
      <div class="head-actions"><span class="chip cyan">${esc(info.platform === 'macos' ? `macOS ${info.arch === 'arm64' ? 'Apple Silicon' : 'Intel'}` : info.platform === 'android' ? `Android ${info.arch || ''}` : '桌面预览')}</span></div>
    </div>
    <div class="dl-top">
      <section class="card mirror-panel">
        <div class="mirror-head">
          <h3 class="card-title"><span class="dot"></span>国内加速镜像</h3>
          <span class="chip accent">当前优先：${esc(mirrorLabel(mirror))}</span>
          <span class="grow"></span>
          <button class="btn btn-small btn-primary" id="btnTestMirrors" ${ui.probeRunning ? 'disabled' : ''}>${ui.probeRunning ? '<span class="spinner"></span>正在测试各线路…' : `${icon('zap')}测速并自动选最快`}</button>
        </div>
        <div class="mirror-config">
          <select class="select" id="mirrorSelect">
            <option value="auto" ${mirror === 'auto' ? 'selected' : ''}>自动选择（优先最快的国内镜像）</option>
            <option value="official" ${mirror === 'official' ? 'selected' : ''}>GitHub 官方直连优先</option>
            ${MIRRORS.filter((m) => m.id !== 'official').map((m) => `<option value="${m.id}" ${mirror === m.id ? 'selected' : ''}>${esc(m.name)}</option>`).join('')}
          </select>
          <div class="mirror-note" style="margin-top:0">自动模式会优先使用上次测速最快的线路；GitHub 上的启动器、游戏包与往期版本都会通过所选线路下载。游戏文件仍按官方 SHA-256 校验，hmod 来自 Horizon 官方注册表。</div>
        </div>
        <div class="mirror-grid" id="mirrorGrid">${mirrorGridHtml()}</div>
        <div class="mirror-note">测速方式：通过各线路请求 Horizon 的 sdk.json（约 25 KB），记录首字节延迟和平均速度，不消耗额外流量。</div>
      </section>
    </div>
    <div class="tabs" id="dlTabs">
      <button class="tab ${tab === 'horizon' ? 'active' : ''}" data-dltab="horizon">${icon('package')}Horizon 启动器</button>
      <button class="tab ${tab === 'hmod' ? 'active' : ''}" data-dltab="hmod">${icon('cube')}hmod 搜索下载 ${hmod.loaded ? `<span class="count">${hmod.projects.length}</span>` : ''}</button>
      <button class="tab ${tab === 'releases' ? 'active' : ''}" data-dltab="releases">${icon('layers')}往期版本下载 ${releases.loaded ? `<span class="count">${releases.items.length}</span>` : ''}</button>
    </div>
    <div id="dlTabContent">${body}</div>
  </div>`;
}

/* ---------------- bindings ---------------- */
export function bindDownloadPage(ctx) {
  const view = document.querySelector('#view');
  if (!view) return;

  document.querySelector('#mirrorSelect')?.addEventListener('change', (e) => {
    ctx.updateSettings({ mirror: e.target.value });
    ctx.rerender();
  });

  document.querySelector('#btnTestMirrors')?.addEventListener('click', async () => {
    if (ui.probeRunning) return;
    ui.probeRunning = true;
    ui.probeResults = {};
    ctx.rerender();
    try {
      const results = await testMirrors((r) => {
        ui.probeResults[r.id] = r;
        const grid = document.querySelector('#mirrorGrid');
        if (grid) grid.innerHTML = mirrorGridHtml();
      });
      results.forEach((r) => { ui.probeResults[r.id] = r; });
      const ok = results.filter((r) => r.ok).sort((a, b) => a.latencyMs - b.latencyMs);
      ui.probeRunning = false;
      if (ok.length) toast(`已选择最快线路：${ok[0].short}（${ok[0].latencyMs} ms）`, 'success');
      else toast('所有线路测速均失败，请检查网络连接', 'error');
      ctx.rerender();
    } catch (e) {
      ui.probeRunning = false;
      toast('测速失败：' + (e?.message || e), 'error');
      ctx.rerender();
    }
  });

  if (ui.tab === 'horizon' && !releases.loaded && !releases.loading) ensureReleases(ctx);
  view.querySelectorAll('[data-dltab]').forEach((b) => b.addEventListener('click', () => {
    ui.tab = b.dataset.dltab;
    ctx.rerender();
    if (ui.tab === 'hmod') ensureHmod(ctx);
    if (ui.tab === 'releases') ensureReleases(ctx);
    if (ui.tab === 'horizon' && !releases.loaded) ensureReleases(ctx);
  }));
  view.querySelectorAll('[data-dltab-jump]').forEach((b) => b.addEventListener('click', () => {
    ui.tab = b.dataset.dltabJump;
    ui.probeRunning = false;
    ctx.rerender();
    if (ui.tab === 'hmod') ensureHmod(ctx);
    if (ui.tab === 'releases') ensureReleases(ctx);
  }));

  // Horizon 启动器 / 游戏包下载
  view.querySelectorAll('[data-dl-known]').forEach((b) => b.addEventListener('click', () => {
    const platformId = b.dataset.platform;
    const kind = b.dataset.kind;
    const item = kind === 'game' ? knownGame(platformId) : knownLauncher(platformId);
    ctx.startDownload({
      officialUrl: item.url,
      fileName: item.fileName,
      subdir: kind === 'game' ? 'game' : 'launcher',
      sha256: item.sha256 || '',
      subdirLabel: kind === 'game' ? 'game' : 'launcher',
    });
  }));
  view.querySelectorAll('[data-install-horizon]').forEach((b) => b.addEventListener('click', () => {
    ctx.installMacHorizon(b.dataset.platform);
  }));

  // hmod
  if (ui.tab === 'hmod') {
    if (hmod.loaded) {
      const search = document.querySelector('#hmodSearch');
      search?.addEventListener('input', debounce(() => {
        ui.hmodQuery = search.value;
        ui.hmodPage = 1;
        updateHmodResultsDom(ctx);
      }, 120));
      document.querySelector('#hmodKind')?.addEventListener('change', (e) => {
        ui.hmodKind = e.target.value; ui.hmodPage = 1; updateHmodResultsDom(ctx);
      });
      document.querySelector('#hmodSort')?.addEventListener('change', (e) => {
        ui.hmodSort = e.target.value; ui.hmodPage = 1; updateHmodResultsDom(ctx);
      });
      document.querySelector('[data-hmod-refresh]')?.addEventListener('click', () => loadHmodForce(ctx));
      document.querySelector('[data-hmod-reload]')?.addEventListener('click', () => loadHmodForce(ctx));
      bindHmodResultsDom(ctx);
    } else {
      document.querySelector('[data-hmod-reload]')?.addEventListener('click', () => loadHmodForce(ctx));
      ensureHmod(ctx, true);
    }
  }

  // releases
  if (ui.tab === 'releases') {
    if (releases.loaded) bindReleasesDom(ctx);
    else document.querySelector('[data-releases-load]')?.addEventListener('click', () => loadReleasesForce(ctx));
    ensureReleases(ctx);
  }
}

function updateHmodResultsDom(ctx) {
  const box = document.querySelector('#hmodResults');
  if (!box) return;
  box.innerHTML = hmodResultsHtml(ctx);
  bindHmodResultsDom(ctx);
}

function bindHmodResultsDom(ctx) {
  const view = document.querySelector('#view');
  if (!view) return;
  view.querySelectorAll('[data-hmod-open]').forEach((b) => b.addEventListener('click', () => {
    const p = hmod.projects.find((x) => x.id === b.dataset.hmodOpen);
    if (p) openHmodModal(ctx, p);
  }));
  view.querySelectorAll('[data-hmod-page]').forEach((b) => b.addEventListener('click', () => {
    const n = Number(b.dataset.hmodPage);
    if (Number.isFinite(n)) { ui.hmodPage = n; updateHmodResultsDom(ctx); document.querySelector('#hmodResults')?.scrollIntoView({ block: 'start', behavior: 'smooth' }); }
  }));
}

async function ensureHmod(ctx, force = false) {
  if (hmod.loading) return;
  if (hmod.loaded && !force) return;
  if (!force && hmod.error) return;
  if (force) hmod.error = '';
  try {
    await loadModCatalog({ force, onProgress: () => {} });
    if (ctx.currentPage() === 'download' && ui.tab === 'hmod') ctx.rerender({ keepScroll: true });
  } catch (e) {
    toast('加载 hmod 目录失败：' + (e?.message || e), 'error', 5500);
    if (ctx.currentPage() === 'download' && ui.tab === 'hmod') ctx.rerender({ keepScroll: true });
  }
}

function loadHmodForce(ctx) {
  if (hmod.loading) return;
  ui.hmodPage = 1;
  ensureHmod(ctx, true);
}

function openHmodModal(ctx, p) {
  const versions = p.versions.length ? p.versions.map((v, i) => `<div class="version-row">
      <div class="vr-main">
        <div class="vr-title">${esc(v.version)} ${v.game ? `<span class="chip green">MC ${esc(v.game)}</span>` : ''} ${i === 0 ? '<span class="chip accent">最新</span>' : ''}</div>
        <div class="vr-sub">${esc(v.fileName || '')} · ${fmtBytes(v.fileSize)} · ${esc(fmtDate(v.published))}${v.sha256 ? `<br>SHA-256 ${esc(v.sha256)}` : ''}</div>
      </div>
      <button class="btn btn-small btn-primary" data-hmod-dl="${i}">${icon('download')}下载</button>
    </div>`).join('') : '<div class="empty-state">该 hmod 暂无可用版本记录。</div>';
  const tags = [...p.categories, ...p.tags];
  const body = `
    <div class="row wrap gap-6 mb-12"><span class="chip ${p.kind === 'native-mod' ? 'warn' : 'cyan'}">${esc(p.kindLabel)}</span>${tags.map((t) => `<span class="chip">${esc(t)}</span>`).join('')}</div>
    <p class="small muted" style="margin:0 0 12px;line-height:1.75;user-select:text">${esc(p.summary || '暂无简介')}</p>
    <div class="detail-row"><span class="k">项目 ID</span><span class="v mono">${esc(p.id)}</span></div>
    <div class="detail-row"><span class="k">作者</span><span class="v">${esc(p.authors.join('、') || '未知')}</span></div>
    <div class="detail-row"><span class="k">下载量</span><span class="v">${fmtNum(p.downloads)} 次</span></div>
    ${p.source ? `<div class="detail-row"><span class="k">源码 / 主页</span><span class="v"><button class="btn btn-xs" data-hmod-source="${esc(p.source)}">打开链接 ↗</button></span></div>` : ''}
    <div class="mt-12" style="font-size:12px;font-weight:700;color:#dbe7f8">可用版本（${p.versions.length}）</div>
    <div class="mt-8">${versions}</div>
    <div class="field-hint mt-8">下载将通过所选线路保存到“下载/HMDLauncher/hmods”；文件哈希已随版本一同展示。</div>`;
  ctx.openModal({
    title: p.name,
    body,
    width: '660px',
    onMount(wrap) {
      wrap.querySelectorAll('[data-hmod-dl]').forEach((b) => b.addEventListener('click', () => {
        const v = p.versions[Number(b.dataset.hmodDl)];
        if (!v) return;
        ctx.startDownload({
          officialUrl: v.fileUrl,
          fileName: `${p.id}-${v.version}-${(v.fileName || p.id + '.hmod').replace(/[\\/:*?"<>|]+/g, '_')}`,
          subdir: 'hmods',
          sha256: v.fileSha256 || '',
        });
      }));
      wrap.querySelectorAll('[data-hmod-source]').forEach((b) => b.addEventListener('click', () => native.openExternal(b.dataset.hmodSource)));
    },
  });
}

function bindReleasesDom(ctx) {
  const view = document.querySelector('#view');
  if (!view) return;
  const selP = document.querySelector('#releasePlatform');
  const selK = document.querySelector('#releaseKind');
  const rerenderList = () => {
    const box = document.querySelector('#releaseList');
    if (box) box.innerHTML = releaseListHtml(ctx);
    bindReleaseListDom(ctx);
    updateReleaseCount();
  };
  selP?.addEventListener('change', (e) => { ui.releasePlatform = e.target.value; ui.releaseLimit = 40; rerenderList(); });
  selK?.addEventListener('change', (e) => { ui.releaseKind = e.target.value; ui.releaseLimit = 40; rerenderList(); });
  view.querySelector('[data-releases-refresh]')?.addEventListener('click', () => loadReleasesForce(ctx));
  view.querySelector('[data-releases-load]')?.addEventListener('click', () => loadReleasesForce(ctx));
  bindReleaseListDom(ctx);
  updateReleaseCount();
}

function bindReleaseListDom(ctx) {
  const view = document.querySelector('#view');
  if (!view) return;
  view.querySelectorAll('[data-release-dl]').forEach((b) => b.addEventListener('click', () => {
    const item = releases.items[Number(b.dataset.releaseDl)];
    const platformId = b.dataset.platform;
    if (!item) return;
    const info = releaseDownloadInfo(item, platformId);
    if (!info) return;
    ctx.startDownload({
      officialUrl: info.url,
      fileName: info.fileName,
      subdir: 'releases',
      sha256: info.sha256 || '',
    });
  }));
  view.querySelector('[data-release-more]')?.addEventListener('click', () => {
    ui.releaseLimit += 40;
    const box = document.querySelector('#releaseList');
    if (box) { box.innerHTML = releaseListHtml(ctx); bindReleaseListDom(ctx); }
  });
}

async function ensureReleases(ctx) {
  if (releases.loading || releases.loaded) return;
  try {
    await loadReleases({ force: false, setting: ctx.state.settings.mirror || 'auto' });
    if (ctx.currentPage() === 'download' && (ui.tab === 'releases' || ui.tab === 'horizon')) ctx.rerender({ keepScroll: true });
  } catch (e) {
    toast('获取往期版本失败：' + (e?.message || e), 'error', 5500);
    if (ctx.currentPage() === 'download' && ui.tab === 'releases') ctx.rerender({ keepScroll: true });
  }
}

function loadReleasesForce(ctx) {
  if (releases.loading) return;
  ui.releaseLimit = 40;
  loadReleases({ force: true, setting: ctx.state.settings.mirror || 'auto' }).then(() => {
    if (ctx.currentPage() === 'download') ctx.rerender({ keepScroll: true });
  }).catch((e) => {
    toast('刷新往期版本失败：' + (e?.message || e), 'error', 5500);
    if (ctx.currentPage() === 'download') ctx.rerender({ keepScroll: true });
  });
}