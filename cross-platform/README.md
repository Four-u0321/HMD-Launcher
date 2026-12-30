# HMD Launcher v1.2.0 — 跨平台版（macOS / Android）

HMD Launcher 是面向 [Horizon](https://github.com/horizon-rust/horizon) 的第三方开源启动器。本目录是 v1.2.0 的 **macOS（Electron）** 与 **Android（WebView 管理伴侣）** 源码，以及 macOS / Android / Web 共享的前端界面与构建脚本。Android 版本轮按要求暂不编译 APK，但共享 UI 与 android/assets/web 已同步新图标与文案。

- 版本：**1.2.0**（2026-12-30，已在 GitHub 发布）
- 作者：否儿哟 · B站主页 <https://space.bilibili.com/585915065/> · 粉丝群 1070539712
- 许可证：MIT（详见 `LICENSE`，第三方声明见 `NOTICE`）
- 性质：非官方粉丝作品，与 Horizon 官方、Mojang Studios、Microsoft 无关联。

## 目录结构

```
web/                    共享 Web UI（HTML/CSS + ES Module JS），esbuild 打包为 app.bundle.js
  index.html / styles.css / app.bundle.js
  js/util.js            基础工具（DOM、toast、剪贴板、b64 等）
  js/skins.js           默认皮肤、皮肤合成、头像生成
  js/skin3d.js          Three.js 3D 皮肤预览（相机距离 78，完整显示全身）
  js/native.js          平台桥：Electron (window.hmdElectron) / Android (window.AndroidHMD) / Web 预览
  js/yggdrasil.js       LittleSkin / Yggdrasil 登录、令牌刷新、皮肤披风档案
  js/state.js           账户、设置、账户切换（localStorage 持久化）
  js/downloads.js       5 条镜像、测速、SHA-256、IndexedDB 缓存、hmod 注册表、GitHub Releases 解析
  js/download-page.js   下载安装页：启动器 / hmod 搜索下载 / 往期版本
  js/main.js            顶栏导航、首页、账户与 3D 皮肤页、设置页、启动坞、下载活动面板
scripts/
  build-web.js          esbuild 打包；--android / --electron / --all 复制产物
  build-mac.js          @electron/packager 打包 Electron 45.8.3 → x64/arm64 .app → ad-hoc 签名 → zip
  build-android.js      aapt2 + javac + d8 + zipalign + apksigner 手动构建 APK
macos/
  main.js               Electron 主进程（窗口、IPC、日志）
  preload.js            contextBridge 暴露 window.hmdElectron
  core.js               纯 Node 后端：路径探测、下载、一键安装官方启动器、启动游戏
  little-skin-bridge.js 本地 LittleSkin 认证桥（127.0.0.1，/discovery 等）
android/
  AndroidManifest.xml
  src/io/github/fouru0321/hmd/MainActivity.java   WebView + AndroidHMD JS 桥 + 原生下载器
  res/                  图标、主题、颜色、字符串
  assets/web/           共享 UI 构建产物（由 build-web.js --android 生成）
  signing/hmd-release.jks 自签名密钥（密码 hmdlauncher2026，别名 hmd；升级必须复用）
build/
  icon.png / icon.icns  应用图标
  tools/rcodesign       Linux 下 ad-hoc 签名工具（apple-codesign 0.29.0，musl x86_64）
```

## 功能概览

- **共享 UI**：顶部导航（首页 / 账户与皮肤 / 下载安装 / 设置）；账户页左侧为登录方式 + 3D 皮肤预览，右侧为当前账户、账户列表、皮肤与外观、运行环境；右下角固定启动坞。
- **账户**：离线登录（Java 离线 UUID）、LittleSkin / Yggdrasil 登录（真实 UUID、皮肤、披风、令牌刷新）、正版账户占位（macOS 通过官方启动器）。
- **3D 皮肤预览**：Three.js，经典 / 纤细模型、披风、自定义皮肤 PNG、拖动旋转 / 滚轮缩放 / 双击复位。
- **下载安装**：国内镜像（官方直连、gh-proxy.com、v4.gh-proxy.org、ghproxy.net、gh.bravetimes.cn）测速与自动选择；hmod 官方注册表（校验索引 SHA-256）；往期版本（GitHub Releases 3 页，按平台/类型筛选）；Horizon 官方启动器最新版本动态获取（当前 0.2.163）。
- **macOS 专属**：一键安装官方启动器到 `~/Applications/Horizon.app`；正版账户调用 `horizon-launcher play [--server]`；离线 / LittleSkin 账户直接启动 `horizon-client` 并注入参数、皮肤环境变量；LittleSkin 启动时开启本地认证桥；日志 `~/Library/Application Support/HMD Launcher/logs/hmd.log`。
- **Android 专属**：原生下载器（MediaStore / 公共 Downloads，支持进度与 SHA-256）；Horizon 无 Android 客户端，启动按钮弹说明，不伪造启动。

## 构建

环境：Node.js 22+；macOS 包使用 Electron 45.8.3；Android 需要 JDK 17 与 Android SDK（platforms;android-34、build-tools;34.0.0）。

```bash
cd HMD-Launcher-跨平台
npm install

# 仅 Web UI（开发/预览）
npm run build:web

# macOS：先生成 web/app.bundle.js，再打包 x64/arm64 .app 并压缩为 dist/*.zip
npm run build:mac
# Linux 下使用 build/tools/rcodesign 或 RCODESIGN_PATH 做 ad-hoc 签名；macOS 下使用系统 codesign
# 也可单独指定：node scripts/build-mac.js arm64 | x64 | all

# Android：复制 web 产物到 android/assets/web，再编译签名 APK
npm run build:android
# 需要 ANDROID_SDK_ROOT（默认 /home/user/android-sdk）与 JAVA_HOME（默认 /home/user/jdk17）
```

## 平台桥接口约定

Electron `preload.js` 暴露 `window.hmdElectron`：`info()`、`http({method,url,headers,body,binary,timeoutMs})`、`probe(url)`、`download({id,url,fileName,subdir,sha256})`、`onDownloadProgress(cb)`（事件 `hmd:progress`）、`launchGame(payload)`、`openOfficialLauncher(payload)`、`installMacLauncher({id,url,fileName,sha256,version,arch})`、`checkEnv(settings)`、`openExternal(url)`、`windowControl(action)`。

Android `MainActivity.AndroidBridge`（`window.AndroidHMD`）：`deviceInfo()`、`http(id,method,url,headersJson,body)`、`httpBinary(id,url)`、`probe(id,url)`、`downloadAsync(id,url,fileName,sha256,subdir)`、`launchGame(payloadJson)`、`openExternal(url)`；网络请求与下载结果通过 `window.__hmdCallback(id, payload)` 返回，下载进度通过 `window.__hmdDownloadProgress(id, received, total, speed, phase)` 回传。

## 测试与限制

- Web UI、macOS mock（Playwright，注入 mock Electron 桥）、Android 390×844 mock 均已跑通，无 JS 报错；
- Electron 45.8.3 在 Linux xvfb 下实测了主进程、preload、IPC（HTTP/POST/二进制、探针、下载进度与 SHA-256 校验、一键安装官方启动器、离线启动、官方启动器调用）与 asar 打包后的运行；
- `macos/core.js` 在 Linux 上用 mock 的 `~/Library/Application Support/horizon-launcher`、mock `Horizon.app` 与 mock `horizon-client` 验证了离线与 LittleSkin 启动参数、环境变量与本地认证桥；
- **未在真实 macOS、Windows、Android 设备上完成最终安装/启动验证**；macOS 包为 ad-hoc 签名、未公证，首次打开需右键打开或执行 `xattr -dr com.apple.quarantine "/Applications/HMD Launcher.app"`；
- 当前版本未发布到 GitHub，也未更新官网。
