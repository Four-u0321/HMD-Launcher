# 把 HMD Launcher 发布到 GitHub

下面按「准备源码 → 建仓库 → 推送 → 发布 Release → 完善仓库主页」的顺序说明，命令可直接复制。  
本文假设你已经在 Windows 电脑上解压了 `HMD-Launcher-源码.zip`，并且已安装 Git（以及可选的 GitHub CLI `gh`）。

---

## 0. 先准备本地仓库

在解压后的 `HMD-Launcher` 文件夹中打开 PowerShell 或 Git Bash：

```powershell
cd HMD-Launcher
git init -b main
git config user.name "你的名字或否儿哟"
git config user.email "你的 GitHub 邮箱"
git add .
git status          # 确认没有把 .exe、bin/、obj/、accounts.json 加进去
git commit -m "feat: HMD Launcher v1.1.0（新界面、3D 皮肤预览、hmod 搜索与往期版本下载）"
```

> `.gitignore` 已忽略 `bin/`、`obj/`、`publish/`、`*.exe`、`*.zip` 等构建产物；源码仓库只提交代码与文档，exe 通过 GitHub Release 提供下载。

---

## 1. 在 GitHub 新建仓库

1. 打开 <https://github.com/new>；
2. **Repository name** 填 `HMD-Launcher`；
3. 可见性选择 **Public**；
4. **不要**勾选 “Add a README file”、“Add .gitignore”、“Choose a license”（因为本地已经有这些文件）；
5. 点击 **Create repository**，复制页面给出的仓库地址（HTTPS 或 SSH，例如 `https://github.com/你的用户名/HMD-Launcher.git`）。

### 可选：用 GitHub CLI 一步创建

```powershell
gh auth login
gh repo create HMD-Launcher --public --source=. --remote=origin --push
```

---

## 2. 关联远程仓库并推送

```powershell
git remote add origin https://github.com/你的用户名/HMD-Launcher.git
# 或者 SSH：git@github.com:你的用户名/HMD-Launcher.git

git push -u origin main
```

如果 GitHub 要求登录：
- HTTPS 方式请使用 GitHub 用户名 + **Personal Access Token（PAT）** 作为密码（GitHub 已不再支持账户密码直接推送）；
- 或者配置 SSH Key（推荐），并把 remote 改成 `git@github.com:...`。

推送完成后刷新 GitHub 仓库页面，应能看到 README、LICENSE、NOTICE、src、.github/workflows 等文件。

---

## 3. 发布 v1.1.0 Release

### 方式 A：手动发布（最简单）

1. 打标签并推送：

```powershell
git tag v1.1.0
git push origin v1.1.0
```

2. 打开 GitHub 仓库 → 右侧 **Releases** → **Draft a new release**；
3. **Choose a tag** 选 `v1.1.0`（或新建标签）；
4. **Release title** 填：`HMD Launcher v1.1.0（新界面 + 3D 皮肤预览 + hmod / 往期版本下载）`；
5. 正文可以写：

```markdown
## HMD Launcher v1.1.0（新界面 + 3D 皮肤预览 + hmod / 往期版本下载）

面向 Horizon（Minecraft Java 26.4.1 原生 Rust 客户端）的第三方启动器外壳，首个正式版本即包含「正版登录（官方启动器）」入口，以及离线登录、LittleSkin 登录、国内镜像与内存上限。

### 功能亮点
- **正版登录入口（调用 Horizon 官方启动器）**：HMD 不读取、不保存 Microsoft 令牌；点击「启动正版游戏」时调用本机 `horizon-launcher.exe play [--server <地址>]`，由官方启动器完成 Microsoft 登录校验、正版在线服、UUID 与皮肤
- 自动探测官方启动器路径（`Horizon Launcher\`、盘根 `F:\Horizon Launcher\`、`location.json` 等）；「打开官方启动器登录…」一键打开官方界面
- 正版模式下内存上限同样覆盖官方启动器 CLI 与其游戏子进程；结束游戏会清理整个进程树
- 离线登录：标准离线 UUID + 本地 PNG 皮肤 / Slim 模型 / 披风
- LittleSkin / Yggdrasil 第三方登录：真实角色 UUID、皮肤与在线服会话验证转发
- 下载安装：官方启动器与 Nightly 游戏本体，SHA-256 校验，国内镜像自动测速选择；同一页面还提供 **hmod 搜索下载**（Horizon 官方目录、版本选择、国内镜像、下载后自动安装并启用）与 **往期版本下载**（Horizon 启动器 / 游戏历史版本，国内镜像）
- 界面与预览：顶部导航栏、左侧登录方式与 3D 皮肤预览、右下角固定启动按钮
- 内存上限：Windows Job Object 限制游戏进程提交内存（1024–32768 MB，可关闭）
- **Windows 7 兼容**：.NET 6 单文件自包含 exe，无需安装 .NET

### 下载
- `HMD-Launcher-v1.1.0-win-x64.exe`（HMD Launcher 主程序，Windows 7 SP1 x64 / Windows 8.1 x64 / Windows 10 / 11 x64，自包含，无需安装 .NET）

### 使用说明
- 正版模式：先在官方 Horizon 启动器完成 Microsoft 登录；HMD 账户页添加「Microsoft 正版账户」，回到首页点「启动正版游戏」
- 离线 / LittleSkin 模式：在 HMD 账户页直接添加账户并启动
- 正版模式需要本机已安装官方 `horizon-launcher.exe`；HMD 不修改官方启动器，也不复用 Horizon 的 Azure client ID

### Windows 7 使用前提
- Windows 7 必须为 **SP1 64 位**，建议安装 Microsoft Visual C++ 2015-2019 Redistributable (x64) 与 KB3063858，并确保系统已启用 TLS 1.2 更新（KB3140245）
- 启动器界面、账户、下载、设置可在 Win7 使用；Horizon 官方客户端与官方启动器较新，未声明支持 Win7，游戏本体能否启动取决于官方客户端，如失败请升级到 Windows 10/11

### 注意
- 非官方粉丝作品，与 Horizon 官方、Mojang、Microsoft 无关联
- 正版登录由 Horizon 官方启动器完成；HMD 不读取、不保存 Microsoft 令牌
- 密码不保存；LittleSkin 令牌保存在本机 `%APPDATA%\HMDLauncher\accounts.json`，请勿分享
```

6. 把构建好的 `HMD Launcher.exe` 重命名为 `HMD-Launcher-v1.1.0-win-x64.exe`（GitHub Release 附件名使用 ASCII 字符）后拖到附件区域（Assets）；
7. 点击 **Publish release**。

### 方式 B：让 GitHub Actions 自动构建并附加到 Release

仓库已包含 `.github/workflows/build.yml`，逻辑是：推送 `v*` 标签时，自动在 `windows-latest` 上编译，并把 `HMD-Launcher-<标签名>-win-x64.exe` 上传到对应的 GitHub Release。

```powershell
git tag v1.1.0
git push origin v1.1.0
```

推送标签后打开仓库 **Actions** 页查看 `Build HMD Launcher` 运行结果；成功后到 **Releases** 页即可看到自动创建的版本和附件。  
如果同时用方式 A 手动传了附件，注意不要重复上传同名文件。

也可以手动触发构建：**Actions → Build HMD Launcher → Run workflow**，构建完成后在该次运行页面底部下载 `HMD-Launcher-win-x64` artifact。

> 首次使用 Actions 若提示需要开启工作流权限：仓库 **Settings → Actions → General → Workflow permissions** 选择 **Read and write permissions** 并保存（`softprops/action-gh-release` 需要写权限创建 Release）。

---

## 4. 完善仓库主页

进入仓库 **Settings** 或首页右侧 **About**（齿轮图标）：

- **Description**：`HMD Launcher — 第三方开源的 Horizon Minecraft 启动器：正版登录（调用官方启动器）、离线登录、LittleSkin 登录、国内镜像下载与内存上限设置`
- **Website**：可填你的 B 站主页 `https://space.bilibili.com/585915065/`
- **Topics**：`minecraft`、`horizon`、`minecraft-launcher`、`littleskin`、`yggdrasil`、`winforms`、`csharp`、`rust`
- 确认 License 显示为 MIT（来自 LICENSE 文件），并在 README 中保留非官方声明与上游 LGPL 说明。

之后每次发新版：

```powershell
git add .
git commit -m "feat: v1.1.0 更新内容"
git push origin main
git tag v1.1.0
git push origin v1.1.0
```

再到 Releases 查看自动生成的版本（或手动补写更新说明）。

---

## 5. 发布前检查清单

- [ ] 仓库里没有 `accounts.json`、`settings.json`、`*.exe`、`publish/`、`bin/`、`obj/`；
- [ ] `README.md` 已写明非官方粉丝项目、系统要求、已知限制与作者信息；
- [ ] `LICENSE`（MIT）与 `NOTICE`（Horizon 上游 LGPL-3.0-or-later 等第三方说明）都在仓库根目录；
- [ ] `HMD Launcher.exe` 已在 Windows 10/11 实际运行测试（登录、测速、启动游戏、退出）；如面向 Win7 发布，建议找一台 Windows 7 SP1 x64 实机再测一遍启动、测速与 LittleSkin 登录；
- [ ] Release 说明里写清「首次需用官方启动器准备资源」「正版登录由官方启动器完成、HMD 不保存 Microsoft 令牌」「LittleSkin 令牌本地明文保存请勿分享配置」；
- [ ] 不把 Horizon 官方二进制或 Minecraft 资源打包进仓库/Release（只发布 HMD Launcher 自身）。

---

## 6. 常见问题

**Q：`git push` 报 `support for password authentication was removed`？**  
A：GitHub 不再允许用账户密码推送。请到 GitHub **Settings → Developer settings → Personal access tokens** 生成一个带 `repo` 权限的 token，推送时密码处粘贴 token；或者配置 SSH Key。

**Q：Actions 构建成功但 Release 没附件？**  
A：确认触发方式是推送 `v*` 标签（不是只推 main），并检查 `Settings → Actions → General → Workflow permissions` 是否为 Read and write。

**Q：仓库显示的语言不是 C#？**  
A：正常现象，GitHub 会根据文件字节统计；只要 `src/*.cs` 占比最高即可。

**Q：想同时发布源码压缩包？**  
A：GitHub Release 会自动提供 `Source code (zip)`；无需额外上传源码 zip。
