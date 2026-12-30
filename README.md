# HMD Launcher

> **HMD Launcher** 是一个面向 [Horizon](https://github.com/horizon-rust/horizon)（Minecraft Java 26.4.1 原生 Rust 客户端）的第三方开源图形启动器。  
> 它在不修改 Horizon 源码的前提下，为官方客户端补齐了 **正版登录入口（调用 Horizon 官方启动器，保留 Microsoft 正版验证）、离线登录、LittleSkin / Yggdrasil 第三方登录、皮肤与 UUID、皮肤 3D 预览、国内镜像下载、游戏内存上限** 等实用功能。

- 作者：**否儿哟**
- B站主页：<https://space.bilibili.com/585915065/>
- 粉丝群：**1070539712**
- 当前版本：**v1.2.1**（正版账号 ID 绑定 + 正版皮肤 / 披风 3D 预览；Windows 无边框圆角窗口 + macOS Electron 版；Android 共享 UI 同步；Windows 7 兼容）
- 许可证：MIT（HMD 自身代码；第三方声明见 [NOTICE](NOTICE)）
- 性质：**非官方粉丝作品**，与 Horizon 官方、Mojang Studios、Microsoft 均无关联

> **v1.2.1 更新摘要**：新增「正版账号 ID 绑定」——在账户页输入 Minecraft Java 版正版游戏名或 UUID，从 Mojang 公开档案获取正版皮肤与披风，并直接加载到 3D 皮肤预览（支持披风背面渲染、Classic / Slim 模型，HMD 不读取、不保存 Microsoft 令牌）；正版账户头像、列表与首页信息同步更新；Windows / macOS / Android 共享界面与功能同步升级。完整说明见 [docs/release-notes-v1.2.1.md](docs/release-notes-v1.2.1.md)。

> 仓库地址：<https://github.com/Four-u0321/HMD-Launcher>（仓库名 `HMD-Launcher`）。  
> 发布到 GitHub 的完整步骤见 [docs/GitHub发布步骤.md](docs/GitHub发布步骤.md)。

---

## 一、它是什么

Horizon 官方启动器目前以正版 Microsoft 账户为主，并且国内网络直接访问 GitHub / 官方服务可能较慢。HMD Launcher 是一个**独立的外壳程序**：

- 自带现代化的深色 WinForms 界面；
- 负责账户管理、镜像测速与下载游戏/启动器、设置游戏目录和内存上限；
- 正版账户通过调用官方 `horizon-launcher.exe play` 完成 Microsoft 登录校验与游戏启动（HMD 不读取、不保存令牌），离线 / LittleSkin 账户则调用 `horizon-client.exe` 并通过官方客户端原生参数与环境变量传入账户、皮肤、资源目录等信息；
- **不修改**官方启动器文件，**不重新分发** Horizon 二进制或 Minecraft 资源（下载功能在运行时从 Horizon 官方 GitHub Release 拉取并做 SHA-256 校验）。

HMD 只导出、保存与自身有关的配置（`%APPDATA%\HMDLauncher`），不会破坏官方启动器的数据位置，除非你在安装页主动确认切换。

---

## 二、核心功能

### 1. 正版登录（保留 Microsoft 正版验证，调用官方启动器）
- 「账户」→「正版登录（官方启动器）」添加正版账户；HMD 不读取、不保存你的 Microsoft 令牌，也不修改官方启动器文件；
- **正版账号 ID 绑定**：在账户详情点「绑定正版 ID / 获取皮肤」，输入 Minecraft Java 版正版游戏名或 32 位 UUID，自动通过 Mojang 公开档案获取皮肤与披风，保存到本机并立即在 3D 预览生效；
- 「官方启动器登录」可直接打开本机 `horizon-launcher.exe` 完成 Microsoft 正版登录；登录成功后回到 HMD；
- 点「启动正版游戏」时，HMD 调用官方 `horizon-launcher.exe play`（填了服务器地址会追加 `--server <地址>`），由官方启动器完成登录校验、正版在线服、UUID 与皮肤；
- 自动探测官方启动器位置：安装目录下的 `Horizon Launcher\`、`F:\rustmc\Horizon Launcher\`、`F:\Horizon Launcher\` 等常见路径与 `location.json` 记录的位置；
- 运行日志实时显示官方启动器输出；「结束游戏」会结束官方启动器与游戏进程树；
- 「设置」里的内存上限同样作用于官方启动器 CLI 及其启动的游戏子进程（Job Object 继承）。

### 2. 离线登录（标准离线 UUID + 本地皮肤）
- 在「账户」页点击「离线登录」即可添加离线账户，名称支持 1–16 位字母、数字、下划线；
- 自动生成与 Java 版一致的离线 UUID：`UUID.nameUUIDFromBytes("OfflinePlayer:" + 名称)`（MD5，version 3，RFC 4122 variant）；
- 可指定 64×64 或 64×32 的 PNG 皮肤，并选择 经典（Classic）/ 细手臂（Slim）模型；
- 启动时通过官方客户端原生参数 `--name` 传入离线名，通过 `HORIZON_OFFLINE_SKIN`、`HORIZON_OFFLINE_SKIN_MODEL`、`HORIZON_OFFLINE_CAPE` 注入本地皮肤/披风，游戏内角色正常显示对应皮肤与离线 UUID。

### 3. LittleSkin / Yggdrasil 第三方登录（真实 UUID + 皮肤）
- 「账户」→「第三方登录」，默认认证服务器为 `https://littleskin.cn/api/yggdrasil`，也兼容其他 Yggdrasil / authlib-injector 服务器；
- 使用账号密码完成 `/authserver/authenticate` 登录（**密码只用于本次请求，不会保存**）；
- 读取角色真实 UUID、名称、皮肤与披风（通过 `/sessionserver/session/minecraft/profile/{uuid}` 解析 `textures` 属性），下载皮肤到本地；
- 启动时通过 `--session-file` 传入角色会话，让游戏使用该角色的 **真实 UUID、名称与皮肤**；
- 启动器会同时启动一个仅监听 `127.0.0.1` 的本地认证桥，并通过 `HORIZON_API_DISCOVERY` 让游戏把登录服务器的会话验证转发到 LittleSkin 的 `/sessionserver/session/minecraft/join`，用于连接兼容 authlib-injector 的在线模式服务器；
- 本地桥同时提供 LittleSkin 的签名公钥（`authentication.getPublicKeys`）与纹理域名白名单，尽量让游戏正确校验并加载角色的皮肤纹理。

### 4. 下载安装与国内镜像
- 「下载安装」页内置了多线路下载引擎：
  - 自动获取 Horizon Nightly 版本信息与 `horizon-windows-x64.zip` 的 SHA-256 校验清单；
  - 下载 Horizon Launcher 0.2.139 与 Horizon Nightly 游戏本体；
  - 校验 SHA-256 后解压，写入 `launcher\versions\<tag>`、`game`、`Horizon Launcher\horizon-launcher.exe`、`settings.json`、`location.json`；
- 内置 5 条下载线路：GitHub 官方直连 + 4 个国内镜像（gh-proxy.com、ghproxy.net、gh.bravetimes.cn、v4.gh-proxy.org）；
- **默认国内镜像优先**，且可一键「测试下载延迟」：逐个请求 `sdk.json` 测首字节延迟与均速，自动把最快的可用国内镜像设为当前首选；
- 「设置」页和「下载安装」页的国内镜像开关、线路选择实时同步并持久化；关闭开关时改为官方直连优先（失败自动回退镜像）；
- 下载安装完成后会提示打开 Official Launcher 完成资源准备（`.local\horizon-client\<MC版本>`），因为 Minecraft 原版资源需要正版账户在官方启动器内准备。
- 「下载安装」页顶部提供三个子页面：
  - **一键安装**：上面的默认安装流程（Horizon 启动器 0.2.139 + 当前 Nightly 游戏本体）；
  - **hmod 搜索下载**：读取 Horizon 官方 hmod 注册表（600+ 个内容 Mod / 原生 Mod），支持按名称、ID、简介、作者搜索，按下载量 / 名称 / 最近更新排序，可勾选「仅兼容 26.4.1」过滤不兼容版本；选中后可选择任意版本，下载自动优先走国内镜像并校验 SHA-256，完成后写入 `<游戏目录>\horizon-mods\<id>.hmod`（原生 Mod 为 `<游戏目录>\horizon-native-mods\<id>.hmod`）并在 `horizon-mods.txt` 中自动写入 `mod.<id>:true` 启用；目录索引与往期列表缓存 6 小时；
  - **往期版本下载**：通过国内镜像读取 GitHub Releases，列出 **Horizon 启动器 0.2.0 至今** 以及 **Nightly / 早期 0.2.x 游戏本体** 的 Windows x64 版本，可按类型（启动器 / 游戏）和版本号筛选；选择保存目录后下载对应 zip（默认 `<安装目录>\past-versions`），同样优先国内镜像并校验 SHA-256。

### 5. 游戏内存分配上限
- 「设置」→「游戏内存分配」可开启内存上限，范围 **1024–32768 MB**（1–32 GB），默认 **不限制**；
- 通过 Windows **作业对象（Job Object）** 的 `JOB_OBJECT_LIMIT_PROCESS_MEMORY | JOB_OBJECT_LIMIT_JOB_MEMORY` 限制游戏进程的**提交内存上限**（不是预先分配，也不是硬性保留内存）；正版模式下同时覆盖官方 `horizon-launcher.exe` 与其启动的游戏子进程；
- 只对通过 HMD 启动的游戏进程生效；如果设置失败会写入运行日志但不会阻止游戏启动；
- 数值过小可能导致加载世界失败或游戏崩溃，建议根据物理内存与游戏版本酌情设置（低配设备可从 4096–8192 MB 试起）。

### 6. 皮肤 3D 预览与全新界面
- 左侧新增 **3D 皮肤预览**：纯 GDI+ 实时渲染 Minecraft 角色模型（头、身体、四肢与第二层外套/帽子/袖口/裤脚），无需显卡加速，低配电脑也能流畅显示；
- 自动读取当前账户的皮肤：正版账户使用绑定正版 ID 后从 Mojang 档案获取的皮肤与披风（旋转到背面可见披风），LittleSkin 账户使用从皮肤站下载的真实皮肤与披风，离线账户使用添加时选择的本地 PNG，未设置皮肤时显示默认像素皮肤；
- 自动识别 64×64 新格式与 64×32 旧格式，支持 Classic 4px 宽手臂与 Slim 3px 细手臂；旧版 64×32 皮肤会按原版规则镜像左臂与左腿；
- 交互：默认缓慢自动旋转；**按住左键拖动可 360° 旋转（拖动时暂停自动旋转，方便细看），滚轮缩放，方向键微调，双击复位并恢复自动旋转**；
- 整体界面改为 **顶部导航栏**（首页 / 账户 / 下载安装 / 设置）；下方左侧固定显示登录方式与 3D 皮肤预览，右侧为当前页面内容，**启动按钮固定在右下角启动坞**，在任何页面都能直接启动游戏；
- 顶部导航栏右侧保留作者 B 站主页超链接与粉丝群信息。

### 7. 其它
- 「首页」自动检测 Horizon 游戏目录、版本目录与已准备资源（`.local\horizon-client\<版本>\asset-index.json`），显示当前账户头像/名称/类型/UUID；
- 支持快速填写服务器地址（`--server`），一键启动/结束游戏，运行日志实时显示游戏输出；
- 「设置」可修改游戏目录、自动检测目录、打开配置目录；
- 现代深色界面，顶部导航栏带作者 B 站主页超链接与粉丝群信息。

---

## 三、使用方法

### 环境要求
- **Windows 7 SP1 x64 / Windows 8.1 x64 / Windows 10 / 11 x64**；
- 仅提供 64 位（win-x64）版本，不支持 32 位系统；
- 已通过官方 Horizon 启动器或 HMD 的「下载安装」页安装 Horizon Nightly（Minecraft 26.4.1）；
- 首次使用前，官方 Horizon 至少运行过一次「构建并游玩」，让 `.local\horizon-client\26.4.1` 资源准备完成（否则启动时会提示资源未准备）。

### Windows 7 兼容说明
- 项目已从 .NET 8 迁移到 **.NET 6（net6.0-windows）**：.NET 6 是最后一个支持 Windows 7 SP1 的 .NET 版本，启动器为**自包含单文件 exe，无需另装 .NET 运行时**；
- 在 Windows 7 上建议先安装以下系统前置（多数已打过补丁的 Win7 已有，如缺失可能导致启动器无法启动或联网失败）：
  1. **Windows 7 SP1**（64 位）及系统根证书更新；
  2. **Microsoft Visual C++ 2015-2019 Redistributable（x64）**；
  3. **KB3063858**（Windows 7 SP1 x64 的 TLS/系统组件更新，微软文档列为 .NET 6 在 Win7 的前置）；
  4. 确保系统已启用 **TLS 1.2**（启动器已主动只用 TLS 1.2，兼容 Win7 的 Schannel；若测速或 LittleSkin 登录提示网络/安全通道错误，请安装系统 TLS 1.2 更新 KB3140245 并开启注册表补丁）；
- 已做 Win7 适配：`app.manifest` 声明兼容 Windows 7/8/8.1/10/11，Windows 7 缺少「Microsoft YaHei UI」字体时自动回退到「微软雅黑 / Segoe UI / Microsoft Sans Serif」，入口处忽略 Win7 不支持的高 DPI API；
- **重要限制**：HMD Launcher 本身（界面、账户管理、下载、设置、测速）可在 Windows 7 上运行；但 Horizon 官方客户端是较新的 Rust / 图形栈构建，官方并未声明支持 Windows 7，**游戏本体能否在 Windows 7 成功启动取决于 Horizon 官方客户端**，如启动失败请升级到 Windows 10/11。启动器检测到 Windows 7/8 时会在运行日志中给出提示，但不会阻止启动。
- 说明：.NET 6 已于 2024-11-12 停止官方支持；启动器只使用其兼容 Win7 的本地桌面/网络 API，并已通过 TLS 1.2 适配。

### 快速上手
1. 运行 `HMD Launcher.exe`；
2. 在左侧「登录方式」卡片登录（或点「管理账户 / 切换当前账户」在「账户」页管理）：
   - 正版：点击「正版登录（官方启动器）」→ 在弹窗点「是」打开官方启动器完成 Microsoft 登录（或之后点「打开官方启动器登录…」）→ 回到 HMD 保持选择「Microsoft 正版账户」；
   - 离线玩：点击「离线登录」，输入名称（可加皮肤 PNG、选 Slim）→「添加离线账户」；
   - LittleSkin：点击「第三方登录」，确认认证服务器地址，输入皮肤站账号密码 →「登录并获取皮肤」；
   - 登录成功后左侧「3D 皮肤预览」会显示当前角色皮肤，可拖动旋转、滚轮缩放；
3. 打开「设置」页：
   - 保持「优先使用国内镜像下载」开启；可点「测试下载延迟」自动选最快镜像；
   - 需要限制内存时打开开关并拖动滑块；
   - 确认「游戏目录」为 `F:\rustmc\game`（默认会自动检测）；
4. 回到「首页」：正版账户显示「启动正版游戏」，离线/LittleSkin 显示「启动游戏」；需要直连服务器时可在服务器地址栏填写地址；
5. 游戏运行中可点「结束游戏」结束；退出后启动器会显示退出码并恢复可启动状态。

### 配置文件位置
- `%APPDATA%\HMDLauncher\settings.json`：启动器设置（目录、镜像选择、内存上限、当前账户 ID 等）；
- `%APPDATA%\HMDLauncher\accounts.json`：账户列表（包含 LittleSkin 的 accessToken；**请注意不要分享该文件**，密码不保存）；
- `%APPDATA%\HMDLauncher\skins\`：离线/第三方账户皮肤与披风缓存。

---

## 四、从源码构建

需要 **.NET 6 SDK（6.0.4xx）**（Windows / Linux 均可交叉发布 win-x64）。

> 注意：请使用 .NET 6 SDK 而不是 .NET 7/8/9 SDK 构建发布版，否则生成的 exe 需要 Windows 10 及以上，无法在 Windows 7 上运行。

```powershell
# Windows PowerShell
.\build.ps1
# 输出：HMD Launcher.exe（仓库根目录）及 publish\HMDLauncher.exe
```

或手动执行：

```powershell
dotnet publish .\HMD-Launcher.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none `
  -o publish
```

GitHub Actions 工作流 `.github/workflows/build.yml` 会在：
- 手动触发（Actions → Build HMD Launcher → Run workflow）时构建并上传 artifact；
- 推送 `v*` 标签（如 `v1.1.0`）时自动构建并创建/更新对应 Release，附上 `HMD-Launcher-<版本号>-win-x64.exe`（例如 `HMD-Launcher-v1.1.0-win-x64.exe`）。

### 源码结构
```
HMD-Launcher/
├─ HMD-Launcher.csproj        # .NET 6（net6.0-windows）WinForms 项目，兼容 Windows 7 SP1（win-x64 单文件发布）
├─ Program.cs                 # 入口
├─ src/
│  ├─ MainForm.cs             # 主窗口、顶部导航、左侧登录与 3D 预览卡、首页/账户/设置/启动逻辑
│  ├─ MainForm.Download.cs    # 下载安装页（一键安装 + 子页签）与镜像测速页面
│  ├─ MainForm.DownloadExtras.cs # hmod 搜索下载、往期版本下载子页面
│  ├─ ModCatalog.cs           # Horizon 官方 hmod 注册表读取、索引校验与缓存
│  ├─ HorizonReleases.cs      # 往期版本 GitHub Releases 列表获取与缓存
│  ├─ SkinPreview.cs          # GDI+ 正交投影 3D 皮肤渲染控件（64×64 / 64×32、Classic / Slim）
│  ├─ Config.cs               # 设置、账户模型、本地存储、离线 UUID
│  ├─ YggdrasilClient.cs      # LittleSkin / Yggdrasil 登录、刷新、皮肤下载
│  ├─ LittleSkinBridge.cs     # 本地 127.0.0.1 认证桥（discovery/join/profile/公钥）
│  ├─ GameLauncher.cs         # 定位官方客户端/官方启动器、启动参数、会话注入、内存 Job 限制
│  ├─ OfficialLauncher.cs     # 官方 horizon-launcher.exe 路径探测与打开登录
│  ├─ Dialogs.cs              # 离线登录 / 第三方登录对话框
│  ├─ DownloadEngine.cs       # 下载引擎（多线路、测速、SHA-256 校验）
│  ├─ Installer.cs            # 解压安装、写入 settings/location
│  ├─ Controls.cs / Theme.cs  # 自绘控件与深色主题（含 Win7 字体回退）
│  ├─ NetCompat.cs            # Win7 兼容辅助：TLS 1.2 SslOptions、旧版 Windows 检测
│  ├─ Program.cs              # 入口（TLS 1.2 启用、Win7 安全的 HighDPI 兼容处理）
│  └─ app.ico / app.manifest  # 清单声明支持 Windows 7 / 8 / 8.1 / 10 / 11
├─ docs/GitHub发布步骤.md
├─ .github/workflows/build.yml
├─ build.ps1
├─ LICENSE / NOTICE / README.md
```

---

## 五、工作原理（简述）

1. **正版账户**：HMD 不接触 Microsoft 令牌，也不复用 Horizon 的 Azure client ID；启动时调用本机官方 `horizon-launcher.exe play [--server <地址>]`，由官方启动器完成设备码登录、Xbox/XSTS/Minecraft 正版验证、UUID 与皮肤，并等待官方启动器与游戏退出。
2. **离线账户**：`OfflineUuid.ForName(name)` 计算标准离线 UUID；启动参数追加 `--name <name>`，设置 `HORIZON_OFFLINE_SKIN` / `HORIZON_OFFLINE_SKIN_MODEL` / `HORIZON_OFFLINE_CAPE`。
3. **第三方账户**：
   - 登录后保存 `accessToken`、`clientToken` 与角色 UUID；
   - 启动前刷新令牌并写入临时会话文件 `%TEMP%\hmd-session-<guid>.json`（`{name, uuid, access_token, user_type:"msa"}`），通过 `--session-file` 交给客户端（官方客户端格式要求，读取后自动删除）；
   - 本地认证桥把 `/discovery`、`/publickeys`、`/session/join`、`/session/profile/{id}`、`/profile/name/{name}` 等请求转换为 LittleSkin 的 Yggdrasil 接口。
4. **游戏定位**：在 `..\launcher\versions`、`..\versions`、`gameDir\versions`、`%APPDATA%\horizon-launcher\versions`、`InstallRoot\versions` 中寻找带 `horizon-client.exe` 的最新版本目录，并读取 `research-lock.json` / `.local\horizon-client\<mcver>\asset-index.json` 确认资源。
5. **启动命令**：`horizon-client.exe --resources <资源目录> --game-dir <游戏目录> --home <游戏目录>`，工作目录为游戏目录，环境变量 `HORIZON_HOME=<游戏目录>`；按需追加 `--name` / `--session-file` / `--server`。
6. **内存上限**：创建匿名 Job Object，设置提交内存限制后 `AssignProcessToJobObject` 到游戏进程（正版模式为官方启动器 CLI，游戏子进程继承）；`结束游戏` 会结束整个进程树并释放 Job 句柄与本地桥。

---

## 六、已知限制与注意事项

- **正版 Microsoft 账户**：正版登录由 Horizon 官方启动器完成（`horizon-launcher.exe play`），因此需要本机已安装官方启动器并完成过一次 Microsoft 登录；HMD 不读取、不保存 Microsoft 令牌。HMD 不是官方启动器的修改版，没有复用 Horizon 的 Azure client ID，也不会绕过 Mojang 正版验证；若官方日志提示未登录或未拥有游戏，请先在官方启动器登录。
- **第三方账户远端皮肤**：本地玩家皮肤通过官方客户端的离线皮肤环境变量回退，基本可用；其他玩家 / 多人服务器中皮肤能否显示取决于 LittleSkin 的签名与纹理域名配置以及 Horizon 的 `requireSecure` 校验，不保证与原版 Java + authlib-injector 完全一致。官方个人档案预览请求仍指向 `api.minecraftservices.com`，第三方账户可能显示默认预览。
- **令牌存储**：LittleSkin 的 accessToken 以明文保存在 `%APPDATA%\HMDLauncher\accounts.json`，这是本机配置文件，请不要上传或分享；密码不会保存。
- **内存上限**：是提交内存硬上限，设置过低会导致崩溃；关闭开关即完全不限制。只约束通过 HMD 启动的进程（正版模式覆盖官方启动器 CLI 及其游戏子进程），不影响直接打开官方启动器启动的游戏。
- **官方启动器路径**：如果官方启动器不在常见路径，HMD 会提示未找到；请先手动运行一次官方启动器或将其放到 `F:\Horizon Launcher\` 等常见位置。
- **下载安装**：安装后的首次资源准备仍需官方启动器（正版 Minecraft 资源）；如果已有官方数据目录，HMD 在切换数据位置前会弹窗确认。
- **hmod 下载**：Mod 目录索引来自 Horizon 官方 `dl.playhorizon.dev`（约 7 MB，首次打开约 10–20 秒，之后 6 小时内读缓存）；hmod 文件下载走与主安装相同的国内镜像。下载并安装到游戏目录前请先退出游戏；原生 Mod 放入 `horizon-native-mods` 后，首次用官方启动器启动时仍需按官方提示在本地构建（需要 Rust 工具链）；内容 Mod 下次启动游戏生效。
- **往期版本下载**：只把所选历史版本保存为 zip 到指定目录，不会自动覆盖当前已安装的启动器或游戏；需要时请自行解压或替换。GitHub Releases API 同样优先通过国内镜像请求，首次获取约 5–10 秒，之后缓存 6 小时。
- **LittleSkin 兼容性**：只实现了 Yggdrasil 常用接口（authenticate / refresh / profile / session join / name lookup），未实现全部扩展接口（如令牌吊销、改名等）；如皮肤站调整接口可能需要更新。
- **杀毒误报**：单文件自包含 exe 体积约 64 MB，使用 `IncludeNativeLibrariesForSelfExtract`，首次启动会解压到临时目录；个别杀毒软件可能误报，请添加信任或自行从源码构建。
- **Windows 7 限制**：启动器可运行于 Windows 7 SP1 x64，但 Horizon 官方游戏客户端较新，官方未承诺支持 Windows 7；游戏本体是否可运行不由 HMD 决定。另 .NET 6 已停止支持，Win7 用户请做好离线备份。

---

## 七、作者与致谢

- 作者：**否儿哟**
- B站主页：<https://space.bilibili.com/585915065/>
- 粉丝群：**1070539712**
- 致谢：Horizon 项目（Minecraft Java 原生 Rust 客户端）及其开源社区；LittleSkin 皮肤站。

> 本项目为非官方粉丝作品，与 Horizon 官方团队、Mojang Studios、Microsoft、LittleSkin 官方均无关。  
> Horizon 上游代码采用 LGPL-3.0-or-later 许可证；HMD Launcher 自身原创代码采用 MIT 许可证。详见 [LICENSE](LICENSE) 与 [NOTICE](NOTICE)。
