# HMD Launcher v1.2.0 更新说明

发布日期：2026-12-30
上一版本：v1.1.0

## 一、Windows 版（HMDLauncher.exe，.NET 6 单文件 x64）

- **无边框 + 圆角窗口**：继续使用无边框自绘顶栏，并新增圆角处理（Windows 11 使用 DWM 原生圆角，其他系统用 GDI Region 圆角回退）；保留顶栏拖动、自绘「最小化 — / 关闭 ✕」按钮。
- **界面与 Android / macOS 统一**：顶栏导航 + 左侧登录方式与 3D 皮肤预览 + 右侧内容区 + 右下角固定启动坞；调色板改为与共享 Web UI 一致的深蓝配色（`#070b12 / #0f1829 / #7c5cff / #39c6ff`）。
- **下载安装页重排修复**：
  - 子页签改为独立圆角卡片行：`Horizon 启动器` / `hmod 搜索下载` / `往期版本下载`；
  - 页头说明文字改为固定宽度 + 单行省略，不再向右延伸盖住页签或按钮；
  - 「Horizon 启动器」内容区整体下移并重新排布安装设置、步骤、状态、进度条、日志与底部按钮；
  - 修复 hmod 底部状态文字遮挡右侧按钮的问题，状态栏、进度条与「打开游戏目录」按钮分列左右；
  - 修复卡片内透明标签在局部重绘时出现深色背景块的问题；
  - 修复 hmod / 往期版本页面的说明文字在窗口较窄时被截断的问题。
- **全新应用图标**：紫 → 蓝 → 青渐变圆角图标，白色玻璃质感 H 搭配青紫渐变光束与星光；同步更新 exe 图标资源、窗口顶栏 logo、版本信息（FileVersion 1.2.0.0）。
- **PE 资源与启动方式**：`HMDLauncher.exe` 注入应用图标、manifest 与 VersionInfo，使用 Windows GUI 子系统（PE Subsystem = 2），双击启动不会弹出黑色控制台窗口。
- 其余功能与 v1.1.0 相同：正版登录入口、离线登录、LittleSkin 第三方登录、3D 皮肤预览、hmod 搜索下载、往期版本下载、国内镜像测速与 SHA-256 校验。

## 二、macOS 版（Electron 45.8.3）

提供两个独立压缩包：

- `HMD-Launcher-1.2.0-macOS-arm64.zip`（Apple Silicon：M1 / M2 / M3 / M4…）
- `HMD-Launcher-1.2.0-macOS-x64.zip`（Intel Mac）

v1.2.0 更新：

1. **全新界面**：顶部导航栏；账户页左侧为登录方式 + 3D 皮肤预览，右侧为当前账户 / 账户列表 / 皮肤与外观 / 运行环境；右下角固定启动坞；深色液态玻璃风格。
2. **与 Windows / Android 相同的品牌图标与配色**：重新生成 `.icns` 与共享 Web UI 图标，页面内品牌图标与 favicon 同步更新；打包时一并收入 `web/icon.png`。
3. **账户体系**：离线登录（Java 离线 UUID、经典 / 纤细模型、自定义皮肤与披风）；LittleSkin / Yggdrasil 第三方登录（自定义认证服务器、真实 UUID / 皮肤 / 披风，Token 仅保存在本机）；正版账户通过官方 `horizon-launcher play [--server]` 完成验证，HMD 不保存 Microsoft 令牌。
4. **3D 皮肤预览**：Three.js 实时渲染，支持拖动旋转、滚轮缩放、双击复位。
5. **一键安装 Horizon 官方启动器**：按当前 Mac 架构选择版本，自动选择国内镜像下载并校验 SHA-256，解压安装到 `~/Applications/Horizon.app`。
6. **离线 / LittleSkin 启动**：自动定位 Horizon 版本目录，注入离线皮肤 / 披风参数；LittleSkin 使用 `--session-file` 与本地认证桥（`127.0.0.1`）。
7. **下载安装**：包含「Horizon 启动器」「hmod 搜索下载」「往期版本下载」三个子页签；5 条国内镜像线路测速与自动选择。

## 三、Android 版

> 本轮按要求**暂不编译 APK**（Horizon 官方目前没有 Android 客户端，Android 版定位为随身管理伴侣，后续版本再正式发布）。

- 共享 Web UI 与 `android/assets/web` 已同步新版图标、品牌文案与配色；
- Android 原生桥与构建脚本保持可用，后续可直接执行 `node scripts/build-android.js` 重新打包。

## 四、通用修复与优化（延续自 v1.2.0 开发版）

- 修复 LittleSkin 登录后「刷新皮肤与披风」把成功返回值误判为失败的问题，刷新后正确写回皮肤、披风与模型；
- 统一下载页镜像选择、hmod 注册表校验（索引 SHA-256 + `downloads` 排序）、往期版本平台映射；
- 移动端（≤820px）布局适配：顶栏换行、单列卡片、底部启动坞、弹窗宽度限制，390×844 下无横向溢出；
- 修正 3D 预览相机过近、切换登录方式图标过大、hmod 统计图标过大等界面问题。

## 五、验证与已知限制

- **Windows**：在 Linux 云主机使用 .NET 6 SDK 交叉编译并注入 PE 资源；已通过 Wine 12（wow64）实际启动验证：无黑色标题栏、窗口圆角生效、首页 / 账户与皮肤 / 下载安装三个子页签布局正常，hmod 在线目录加载 641 条、往期版本加载 225 条；**尚未在真实 Windows 桌面做最终交互测试**。
- **macOS**：在 Linux 云主机打包并使用 rcodesign 做 ad-hoc 签名（未使用 Apple Developer ID 签名 / 未公证）。**未在真实 macOS 上运行**。
  - 首次打开若提示未验证开发者：右键 App → 打开；若提示已损坏或无法打开，请在终端执行：`xattr -dr com.apple.quarantine "/Applications/HMD Launcher.app"`；
  - 正版启动依赖本机已安装并登录 Microsoft 正版账号的 Horizon 官方启动器。
- **Android**：本轮未编译、未测试。
