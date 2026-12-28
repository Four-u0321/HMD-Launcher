using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Windows.Forms;

namespace HMDLauncher;

internal sealed partial class MainForm : Form
{
    private const string BiliUrl = "https://space.bilibili.com/585915065/";
    private const string ProjectVersion = "1.0.0";

    private readonly AppSettings _settings;
    private readonly List<Account> _accounts;
    private Account? _runningGameAccount;

    private readonly Panel _pageHost = new();
    private readonly Panel _pageHome = new();
    private readonly Panel _pageAccounts = new();
    private readonly Panel _pageDownload = new();
    private readonly Panel _pageSettings = new();
    private readonly NavButton[] _navButtons = new NavButton[4];

    // Home controls
    private readonly PictureBox _picHomeAvatar = new();
    private readonly Label _lblHomeName = new();
    private readonly Label _lblHomeKind = new();
    private readonly Label _lblHomeUuid = new();
    private readonly Label _lblHomeGameDir = new();
    private readonly Label _lblHomeGameStatus = new();
    private readonly TextBox _txtServerHome = new();
    private FlatButton _btnLaunch = null!;
    private FlatButton _btnStop = null!;
    private readonly Label _lblLaunchStatus = new();
    private readonly RichTextBox _logHome = new();

    // Accounts controls
    private readonly ListBox _lstAccounts = new();
    private readonly PictureBox _picAccAvatar = new();
    private readonly Label _lblAccName = new();
    private readonly Label _lblAccKind = new();
    private readonly Label _lblAccUuid = new();
    private readonly Label _lblAccServer = new();
    private readonly Label _lblAccSkin = new();
    private FlatButton _btnAccUse = null!;
    private FlatButton _btnAccSkin = null!;
    private FlatButton _btnAccCopy = null!;
    private FlatButton _btnAccOfficial = null!;

    // Settings controls
    private readonly FlatToggle _chkMirrorSettings = new();
    private readonly FlatSelect _cmbMirror = new();
    private FlatButton _btnTestSettings = null!;
    private readonly Label _lblMirrorResult = new();
    private readonly FlatToggle _chkMemLimit = new();
    private readonly TrackBar _trackMem = new();
    private readonly Label _lblMemValue = new();
    private readonly TextBox _txtGameDir = new();
    private readonly Label _lblSettingsStatus = new();

    // Download controls are in MainForm.Download.cs
    private LaunchedGame? _game;
    private LaunchedGame? _manualStopGame;
    private bool _launching;

    public MainForm()
    {
        _settings = AppStore.LoadSettings();
        _accounts = AppStore.LoadAccounts();
        if (_settings.PreferredMirrorIndex is >= 1 and <= 4)
            DownloadEngine.PreferredMirrorIndex = _settings.PreferredMirrorIndex;

        Text = "HMD Launcher";
        Icon = LoadAppIcon();
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        ClientSize = new Size(1100, 760);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = Theme.FontUi;
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

        BuildSidebar();
        _pageHost.Bounds = new Rectangle(212, 0, 888, 760);
        _pageHost.BackColor = Theme.Bg;
        Controls.Add(_pageHost);
        BuildHomePage();
        BuildAccountsPage();
        BuildSettingsPage();
        BuildDownloadPage();
        _pageHost.Controls.AddRange(new Control[] { _pageHome, _pageAccounts, _pageDownload, _pageSettings });
        foreach (var p in new[] { _pageHome, _pageAccounts, _pageDownload, _pageSettings })
        {
            p.Bounds = new Rectangle(0, 0, 888, 760);
            p.BackColor = Theme.Bg;
            p.Visible = false;
        }
        ApplyLabelTransparency(this);

        Load += (_, _) =>
        {
            RefreshAll();
            ShowPage(0);
            UpdateMemoryLabel();
            if (NetCompat.IsLegacyWindows)
                LogHome($"检测到 {NetCompat.WindowsLabel}：启动器界面、账户、下载与设置可正常使用；但 Horizon 官方客户端基于新版 Rust / Vulkan，可能无法在 Windows 7/8 上运行，若启动失败请升级到 Windows 10/11。");
        };
        FormClosing += OnFormClosing;
    }

    // ---------- Sidebar ----------
    private void BuildSidebar()
    {
        var side = new Panel
        {
            Bounds = new Rectangle(0, 0, 212, 760),
            BackColor = Color.FromArgb(16, 20, 30),
        };
        side.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var line = new Pen(Theme.Border, 1f);
            g.DrawLine(line, side.Width - 1, 0, side.Width - 1, side.Height);
            // Brand tile
            var tile = new RectangleF(18, 20, 44, 44);
            using (var path = Theme.RoundRect(tile, 13f))
            using (var b = new LinearGradientBrush(tile, Theme.Accent, Theme.Accent2, LinearGradientMode.ForwardDiagonal))
                g.FillPath(b, path);
            using (var f = new Font(Theme.UiFamily, 15f, FontStyle.Bold))
            using (var tb = new SolidBrush(Color.White))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString("H", f, tb, tile, sf);
            using (var f1 = new Font(Theme.UiFamily, 15f, FontStyle.Bold))
            using (var b1 = new SolidBrush(Theme.Text))
                g.DrawString("HMD", f1, b1, 70, 20);
            using (var f2 = new Font(Theme.UiFamily, 8.5f, FontStyle.Regular))
            using (var b2 = new SolidBrush(Theme.Muted))
                g.DrawString("Launcher", f2, b2, 71, 45);
            using (var line2 = new Pen(Theme.Border, 1f))
                g.DrawLine(line2, 16, 84, 196, 84);
        };
        Controls.Add(side);

        var names = new[] { "首页", "账户", "下载安装", "设置" };
        var hints = new[] { "启动游戏", "正版 / 离线 / LittleSkin", "游戏本体与镜像", "内存与下载渠道" };
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            var nb = new NavButton(names[i], hints[i])
            {
                Bounds = new Rectangle(12, 104 + i * 58, 188, 50),
            };
            nb.Click += (_, _) => ShowPage(index);
            _navButtons[i] = nb;
            side.Controls.Add(nb);
        }

        var lblAuthor = new LinkLabel
        {
            Text = "作者：否儿哟 · B站主页 ↗",
            Font = Theme.FontSmall,
            LinkColor = Theme.Accent2,
            ActiveLinkColor = Color.White,
            VisitedLinkColor = Theme.Accent2,
            LinkBehavior = LinkBehavior.HoverUnderline,
            BackColor = Color.Transparent,
            Bounds = new Rectangle(16, 646, 184, 20),
        };
        lblAuthor.LinkClicked += (_, _) => OpenUrl(BiliUrl);
        side.Controls.Add(lblAuthor);

        side.Controls.Add(new Label
        {
            Text = "粉丝群：1070539712",
            Font = Theme.FontSmall,
            ForeColor = Theme.Muted,
            BackColor = Color.Transparent,
            Bounds = new Rectangle(16, 670, 184, 18),
        });
        side.Controls.Add(new Label
        {
            Text = $"HMD Launcher v{ProjectVersion}",
            Font = Theme.FontSmall,
            ForeColor = Color.FromArgb(104, 118, 140),
            BackColor = Color.Transparent,
            Bounds = new Rectangle(16, 696, 184, 18),
        });
        side.Controls.Add(new Label
        {
            Text = "非官方粉丝作品\n与 Horizon 官方无关",
            Font = new Font(Theme.UiFamily, 7.5f, FontStyle.Regular),
            ForeColor = Color.FromArgb(88, 100, 120),
            BackColor = Color.Transparent,
            Bounds = new Rectangle(16, 718, 184, 32),
        });
    }

    private void ShowPage(int index)
    {
        var pages = new[] { _pageHome, _pageAccounts, _pageDownload, _pageSettings };
        for (int i = 0; i < pages.Length; i++)
        {
            pages[i].Visible = i == index;
            _navButtons[i].Selected = i == index;
        }
        if (index == 0) RefreshHome();
        else if (index == 1) RefreshAccounts();
        else if (index == 2) RefreshDownloadPage();
        else
        {
            RefreshSettings();
            if (_cmbMirror.IsHandleCreated) _cmbMirror.Refresh();
        }
    }

    // ---------- Home page ----------
    private void BuildHomePage()
    {
        AddPageHeader(_pageHome, "首页", "HMD Launcher · 第三方开源启动器");

        // Account card
        var cardAcc = MakeCard(22, 90, 844, 124);
        _pageHome.Controls.Add(cardAcc);
        cardAcc.Controls.Add(MakeLabel("当前账户", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 20, 12, 200, 18));
        _picHomeAvatar.SetBounds(20, 34, 70, 70);
        _picHomeAvatar.SizeMode = PictureBoxSizeMode.Zoom;
        _picHomeAvatar.BackColor = Color.Transparent;
        cardAcc.Controls.Add(_picHomeAvatar);
        _lblHomeName.Font = new Font(Theme.UiFamily, 14f, FontStyle.Bold);
        _lblHomeName.ForeColor = Theme.Text;
        _lblHomeName.SetBounds(108, 28, 460, 30);
        cardAcc.Controls.Add(_lblHomeName);
        _lblHomeKind.Font = Theme.FontSmall;
        _lblHomeKind.ForeColor = Theme.Accent2;
        _lblHomeKind.SetBounds(110, 58, 460, 18);
        cardAcc.Controls.Add(_lblHomeKind);
        _lblHomeUuid.Font = Theme.FontMono;
        _lblHomeUuid.ForeColor = Theme.Muted;
        _lblHomeUuid.SetBounds(110, 82, 520, 20);
        cardAcc.Controls.Add(_lblHomeUuid);
        var btnManage = MakeSmallButton("管理账户", 706, 42, 118, 38);
        btnManage.Click += (_, _) => ShowPage(1);
        cardAcc.Controls.Add(btnManage);

        // Game card
        var cardGame = MakeCard(22, 228, 844, 124);
        _pageHome.Controls.Add(cardGame);
        cardGame.Controls.Add(MakeLabel("游戏环境", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 20, 12, 200, 18));
        _lblHomeGameDir.Font = Theme.FontUi;
        _lblHomeGameDir.ForeColor = Theme.Text;
        _lblHomeGameDir.AutoEllipsis = true;
        _lblHomeGameDir.SetBounds(20, 42, 650, 22);
        cardGame.Controls.Add(_lblHomeGameDir);
        _lblHomeGameStatus.Font = Theme.FontSmall;
        _lblHomeGameStatus.ForeColor = Theme.Muted;
        _lblHomeGameStatus.AutoEllipsis = true;
        _lblHomeGameStatus.SetBounds(20, 70, 650, 36);
        cardGame.Controls.Add(_lblHomeGameStatus);
        var btnDetect = MakeSmallButton("重新检测", 706, 20, 118, 36);
        btnDetect.Click += (_, _) => { RefreshHome(); LogHome("已重新检测游戏环境"); };
        cardGame.Controls.Add(btnDetect);
        var btnOpenGame = MakeSmallButton("打开游戏目录", 706, 66, 118, 36);
        btnOpenGame.Click += (_, _) => OpenFolder(_settings.GameDir);
        cardGame.Controls.Add(btnOpenGame);

        // Launch card
        var cardLaunch = MakeCard(22, 366, 844, 162);
        _pageHome.Controls.Add(cardLaunch);
        cardLaunch.Controls.Add(MakeLabel("快速启动", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 20, 12, 200, 18));
        cardLaunch.Controls.Add(MakeLabel("服务器地址（可选，离线 / LittleSkin / 正版在线服）", Theme.FontSmall, Theme.Muted, 20, 44, 420, 18));
        var serverBox = MakeTextBoxPanel(_txtServerHome, 20, 64, 430);
        _txtServerHome.PlaceholderText = "例如 play.example.com 或留空进入标题界面";
        cardLaunch.Controls.Add(serverBox);

        _btnLaunch = new FlatButton("启动游戏", Theme.Accent, Color.FromArgb(143, 112, 255), Color.FromArgb(102, 74, 225), Color.White)
        {
            Font = Theme.FontButton,
        };
        _btnLaunch.Bounds = new Rectangle(652, 54, 168, 44);
        _btnLaunch.Click += async (_, _) => await LaunchGameAsync();
        cardLaunch.Controls.Add(_btnLaunch);

        _btnStop = new FlatButton("结束游戏", Theme.Panel2, Color.FromArgb(44, 55, 76), Color.FromArgb(34, 43, 60), Theme.Text)
        {
            Enabled = false,
        };
        _btnStop.Bounds = new Rectangle(522, 54, 118, 44);
        _btnStop.Click += async (_, _) => await StopGameAsync();
        cardLaunch.Controls.Add(_btnStop);

        _lblLaunchStatus.Font = Theme.FontSmall;
        _lblLaunchStatus.ForeColor = Theme.Muted;
        _lblLaunchStatus.AutoEllipsis = true;
        _lblLaunchStatus.SetBounds(20, 112, 800, 38);
        cardLaunch.Controls.Add(_lblLaunchStatus);

        // Log card
        var cardLog = MakeCard(22, 540, 844, 196);
        _pageHome.Controls.Add(cardLog);
        cardLog.Controls.Add(MakeLabel("运行日志", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 16, 10, 200, 18));
        var logBox = MakeTextBoxPanel(_logHome, 14, 34, 816, 150);
        _logHome.Multiline = true;
        _logHome.ReadOnly = true;
        _logHome.ScrollBars = RichTextBoxScrollBars.Vertical;
        _logHome.BackColor = Theme.Input;
        _logHome.ForeColor = Color.FromArgb(196, 208, 226);
        _logHome.Font = Theme.FontMono;
        _logHome.BorderStyle = BorderStyle.None;
        _logHome.Dock = DockStyle.Fill;
        logBox.Padding = new Padding(8, 6, 8, 6);
        logBox.Controls.Add(_logHome);
        cardLog.Controls.Add(logBox);
    }

    private void RefreshHome()
    {
        var acc = CurrentAccount;
        if (acc is null)
        {
            _picHomeAvatar.Image?.Dispose();
            _picHomeAvatar.Image = AvatarRenderer.RenderHead(null, 70);
            _lblHomeName.Text = "尚未添加账户";
            _lblHomeKind.Text = "正版（官方启动器）/ 离线 / LittleSkin";
            _lblHomeUuid.Text = "UUID：—";
        }
        else if (acc.Kind == AccountKind.Official)
        {
            _picHomeAvatar.Image?.Dispose();
            _picHomeAvatar.Image = AvatarRenderer.RenderHead(null, 70);
            _lblHomeName.Text = acc.Name;
            _lblHomeKind.Text = acc.KindLabel + " · Microsoft 正版登录";
            _lblHomeUuid.Text = "登录、UUID 与皮肤：由 Horizon 官方启动器管理";
        }
        else
        {
            _picHomeAvatar.Image?.Dispose();
            _picHomeAvatar.Image = AvatarRenderer.RenderHead(acc.SkinPath, 70);
            _lblHomeName.Text = acc.Name;
            _lblHomeKind.Text = acc.KindLabel + (acc.Slim ? " · Slim" : " · Classic");
            _lblHomeUuid.Text = "UUID：" + acc.UuidDashed;
        }

        _lblHomeGameDir.Text = "游戏目录：" + (string.IsNullOrWhiteSpace(_settings.GameDir) ? "未设置" : _settings.GameDir);
        try
        {
            var install = GameLocator.Locate(_settings.GameDir);
            _lblHomeGameStatus.ForeColor = Theme.Success;
            _lblHomeGameStatus.Text = $"已就绪 · {install.VersionTag} · Minecraft {install.McVersion}\n资源：{install.ResourcesDir}";
        }
        catch (Exception ex)
        {
            _lblHomeGameStatus.ForeColor = Theme.Warn;
            _lblHomeGameStatus.Text = ex.Message;
        }
        _txtServerHome.Text = _settings.LastServer;
        bool running = _game is not null && !SafeHasExited(_game.Process);
        _btnLaunch.Enabled = !running && !_launching;
        _btnLaunch.Text = running ? "游戏运行中" : (acc?.Kind == AccountKind.Official ? "启动正版游戏" : "启动游戏");
        _btnStop.Enabled = running;
    }

    // ---------- Accounts page ----------
    private void BuildAccountsPage()
    {
        AddPageHeader(_pageAccounts, "账户", "正版登录（官方启动器） · 离线登录 · LittleSkin 第三方登录 · 皮肤与 UUID");

        var cardList = MakeCard(22, 86, 334, 448);
        _pageAccounts.Controls.Add(cardList);
        cardList.Controls.Add(MakeLabel("账户列表", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 16, 12, 200, 18));
        var listBox = MakeTextBoxPanel(_lstAccounts, 14, 36, 306, 256);
        _lstAccounts.DrawMode = DrawMode.OwnerDrawFixed;
        _lstAccounts.ItemHeight = 54;
        _lstAccounts.BackColor = Theme.Input;
        _lstAccounts.ForeColor = Theme.Text;
        _lstAccounts.BorderStyle = BorderStyle.None;
        _lstAccounts.IntegralHeight = false;
        _lstAccounts.Dock = DockStyle.Fill;
        _lstAccounts.DrawItem += DrawAccountItem;
        _lstAccounts.SelectedIndexChanged += (_, _) => RefreshAccountDetail();
        _lstAccounts.DoubleClick += (_, _) => UseSelectedAccount();
        listBox.Padding = new Padding(4);
        listBox.Controls.Add(_lstAccounts);
        cardList.Controls.Add(listBox);

        var btnOfficial = new FlatButton("正版登录（官方启动器）", Theme.Accent, Color.FromArgb(143, 112, 255), Color.FromArgb(102, 74, 225), Color.White)
        {
            Font = Theme.FontUi,
        };
        btnOfficial.Bounds = new Rectangle(14, 300, 306, 36);
        btnOfficial.Click += (_, _) => AddOfficialAccount();
        cardList.Controls.Add(btnOfficial);
        var btnOffline = MakeSmallButton("离线登录", 14, 342, 146, 34);
        btnOffline.Click += (_, _) => AddOfflineAccount();
        cardList.Controls.Add(btnOffline);
        var btnYgg = MakeSmallButton("第三方登录", 168, 342, 152, 34);
        btnYgg.Click += (_, _) => AddYggdrasilAccount();
        cardList.Controls.Add(btnYgg);
        var btnDelete = new FlatButton("删除所选账户", Theme.Panel2, Color.FromArgb(48, 32, 40), Color.FromArgb(36, 24, 30), Color.FromArgb(255, 142, 134))
        {
            Font = Theme.FontUi,
        };
        btnDelete.Bounds = new Rectangle(14, 382, 306, 34);
        btnDelete.Click += (_, _) => DeleteSelectedAccount();
        cardList.Controls.Add(btnDelete);

        var cardDetail = MakeCard(366, 86, 500, 448);
        _pageAccounts.Controls.Add(cardDetail);
        _picAccAvatar.SetBounds(26, 26, 104, 104);
        _picAccAvatar.SizeMode = PictureBoxSizeMode.Zoom;
        _picAccAvatar.BackColor = Color.Transparent;
        cardDetail.Controls.Add(_picAccAvatar);
        _lblAccName.Font = new Font(Theme.UiFamily, 16f, FontStyle.Bold);
        _lblAccName.ForeColor = Theme.Text;
        _lblAccName.AutoEllipsis = true;
        _lblAccName.SetBounds(148, 28, 330, 32);
        cardDetail.Controls.Add(_lblAccName);
        _lblAccKind.Font = Theme.FontSmall;
        _lblAccKind.ForeColor = Theme.Accent2;
        _lblAccKind.SetBounds(150, 62, 330, 18);
        cardDetail.Controls.Add(_lblAccKind);
        _lblAccUuid.Font = Theme.FontMono;
        _lblAccUuid.ForeColor = Theme.Muted;
        _lblAccUuid.SetBounds(150, 86, 340, 20);
        cardDetail.Controls.Add(_lblAccUuid);
        _lblAccServer.Font = Theme.FontSmall;
        _lblAccServer.ForeColor = Theme.Muted;
        _lblAccServer.AutoEllipsis = true;
        _lblAccServer.SetBounds(150, 110, 340, 18);
        cardDetail.Controls.Add(_lblAccServer);

        _btnAccUse = new FlatButton("设为当前账户", Theme.Accent, Color.FromArgb(143, 112, 255), Color.FromArgb(102, 74, 225), Color.White);
        _btnAccUse.Bounds = new Rectangle(26, 152, 146, 38);
        _btnAccUse.Click += (_, _) => UseSelectedAccount();
        cardDetail.Controls.Add(_btnAccUse);
        _btnAccSkin = MakeSmallButton("更换离线皮肤…", 180, 152, 154, 38);
        _btnAccSkin.Click += (_, _) => ChangeOfflineSkin();
        cardDetail.Controls.Add(_btnAccSkin);
        _btnAccCopy = MakeSmallButton("复制 UUID", 342, 152, 130, 38);
        _btnAccCopy.Click += (_, _) =>
        {
            var acc = SelectedAccount;
            if (acc is null) return;
            try { Clipboard.SetText(acc.UuidDashed); _lblSettingsStatus.Text = ""; LogHome("已复制 UUID：" + acc.UuidDashed); } catch { }
        };
        cardDetail.Controls.Add(_btnAccCopy);
        _btnAccOfficial = MakeSmallButton("打开官方启动器登录…", 180, 152, 204, 38);
        _btnAccOfficial.Visible = false;
        _btnAccOfficial.Click += (_, _) => OpenOfficialLauncherForLogin();
        cardDetail.Controls.Add(_btnAccOfficial);

        _lblAccSkin.Font = Theme.FontSmall;
        _lblAccSkin.ForeColor = Theme.Muted;
        _lblAccSkin.SetBounds(28, 206, 444, 42);
        cardDetail.Controls.Add(_lblAccSkin);

        var note = new Label
        {
            Text = "说明\n• 正版账户（官方启动器）：保留 Microsoft 正版登录；由 Horizon 官方启动器完成登录/正版验证并启动游戏，HMD 不读取、不保存令牌。\n• 离线账户：标准离线 UUID（MD5(\"OfflinePlayer:\"+名称)）+ 本地皮肤。\n• LittleSkin / Yggdrasil：真实 UUID、皮肤与本地认证桥。\n• 三者都是独立账户，可在列表中切换「设为当前账户」。",
            Font = Theme.FontSmall,
            ForeColor = Color.FromArgb(110, 124, 146),
            BackColor = Color.Transparent,
            Bounds = new Rectangle(28, 258, 444, 176),
        };
        cardDetail.Controls.Add(note);

        var cardInfo = MakeCard(22, 550, 844, 186);
        _pageAccounts.Controls.Add(cardInfo);
        cardInfo.Controls.Add(MakeLabel("登录方式说明", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 20, 12, 200, 18));
        cardInfo.Controls.Add(new Label
        {
            Text = "1. 正版登录（保留 Microsoft 正版验证）：点「正版登录（官方启动器）」→「打开官方启动器登录…」完成 Microsoft 登录 → 回到 HMD 点「启动正版游戏」。HMD 调用官方 horizon-launcher.exe play，正版在线服、UUID 与皮肤都由官方启动器处理。\n2. 离线登录：名称 1–16 位（字母/数字/下划线），UUID 与 Java 版离线模式一致；可指定 64×64 或 64×32 皮肤。\n3. 第三方登录：兼容 LittleSkin 等 authlib-injector / Yggdrasil 服务器，默认地址 https://littleskin.cn/api/yggdrasil；启动时使用角色真实 UUID 与皮肤，并通过本地认证桥转发在线服会话验证。\n4. 密码只在登录那一刻使用，不会写入 accounts.json；第三方令牌保存在本机 %APPDATA%\\HMDLauncher，请勿分享配置文件。",
            Font = Theme.FontSmall,
            ForeColor = Theme.Muted,
            BackColor = Color.Transparent,
            Bounds = new Rectangle(20, 38, 806, 142),
        });
    }

    private Account? CurrentAccount =>
        _accounts.FirstOrDefault(a => a.Id == _settings.SelectedAccountId) ?? _accounts.FirstOrDefault();

    private Account? SelectedAccount
    {
        get
        {
            int i = _lstAccounts.SelectedIndex;
            return i >= 0 && i < _accounts.Count ? _accounts[i] : null;
        }
    }

    private void RefreshAccounts()
    {
        _lstAccounts.BeginUpdate();
        _lstAccounts.Items.Clear();
        foreach (var a in _accounts) _lstAccounts.Items.Add(a.Name + "  ·  " + a.KindLabel);
        _lstAccounts.EndUpdate();
        var cur = CurrentAccount;
        if (cur is not null)
        {
            int idx = _accounts.FindIndex(a => a.Id == cur.Id);
            if (idx >= 0) _lstAccounts.SelectedIndex = idx;
        }
        if (_accounts.Count == 0) _lstAccounts.SelectedIndex = -1;
        RefreshAccountDetail();
    }

    private void RefreshAccountDetail()
    {
        var acc = SelectedAccount;
        if (acc is null)
        {
            _picAccAvatar.Image?.Dispose();
            _picAccAvatar.Image = AvatarRenderer.RenderHead(null, 104);
            _lblAccName.Text = "未选择账户";
            _lblAccKind.Text = "";
            _lblAccUuid.Text = "";
            _lblAccServer.Text = "";
            _lblAccSkin.Text = "";
            _btnAccUse.Enabled = false;
            _btnAccSkin.Enabled = false;
            _btnAccSkin.Visible = true;
            _btnAccCopy.Enabled = false;
            _btnAccCopy.Visible = true;
            _btnAccOfficial.Visible = false;
            return;
        }
        bool official = acc.Kind == AccountKind.Official;
        _picAccAvatar.Image?.Dispose();
        _picAccAvatar.Image = AvatarRenderer.RenderHead(official ? null : acc.SkinPath, 104);
        _lblAccName.Text = acc.Name;
        bool current = acc.Id == CurrentAccount?.Id;
        if (official)
        {
            _lblAccKind.Text = "正版账户 · Microsoft 登录由官方启动器完成" + (current ? " · 当前使用" : "");
            _lblAccUuid.Text = "UUID / 皮肤：由 Horizon 官方启动器管理";
            _lblAccServer.Text = "HMD 不读取、不保存 Microsoft 令牌";
            string? exe = OfficialLauncherLocator.Find(_settings);
            _lblAccSkin.Text = exe is not null
                ? "官方启动器：" + exe + "\n启动方式：horizon-launcher.exe play（可选 --server）"
                : "未找到官方启动器 horizon-launcher.exe\n请先在「下载安装」页安装，或运行一次官方启动器";
            _btnAccUse.Enabled = !current;
            _btnAccSkin.Visible = false;
            _btnAccSkin.Enabled = false;
            _btnAccCopy.Visible = false;
            _btnAccCopy.Enabled = false;
            _btnAccOfficial.Visible = true;
            _btnAccOfficial.Enabled = true;
            return;
        }
        _lblAccKind.Text = acc.KindLabel + (acc.Slim ? " · 细手臂 Slim" : " · 经典 Classic") +
                          (current ? " · 当前使用" : "");
        _lblAccUuid.Text = "UUID：" + acc.UuidDashed;
        _lblAccServer.Text = acc.Kind == AccountKind.Yggdrasil ? "认证服务器：" + acc.AuthServer : "离线模式 · 本地 UUID";
        _lblAccSkin.Text = acc.SkinPath is not null && File.Exists(acc.SkinPath)
            ? $"皮肤文件：{Path.GetFileName(acc.SkinPath)}\n{(acc.CapePath is not null && File.Exists(acc.CapePath) ? "披风：已加载" : "披风：未设置")}"
            : "皮肤：使用默认皮肤";
        _btnAccUse.Enabled = !current;
        _btnAccSkin.Visible = true;
        _btnAccSkin.Enabled = acc.Kind == AccountKind.Offline;
        _btnAccCopy.Visible = true;
        _btnAccCopy.Enabled = true;
        _btnAccOfficial.Visible = false;
    }

    private void DrawAccountItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _accounts.Count) return;
        var acc = _accounts[e.Index];
        bool selected = (e.State & DrawItemState.Selected) != 0;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(e.Bounds.X + 2, e.Bounds.Y + 2, e.Bounds.Width - 4, e.Bounds.Height - 4);
        using (var path = Theme.RoundRect(rect, 10f))
        using (var fill = new SolidBrush(selected ? Color.FromArgb(52, 124, 92, 255) : Theme.Panel2))
            g.FillPath(fill, path);
        if (selected)
        {
            using var pen = new Pen(Color.FromArgb(140, Theme.Accent), 1f);
            using var path = Theme.RoundRect(rect, 10f);
            g.DrawPath(pen, path);
        }
        bool current = acc.Id == CurrentAccount?.Id;
        using (var nameFont = new Font(Theme.UiFamily, 10f, FontStyle.Bold))
        using (var nb = new SolidBrush(Theme.Text))
            g.DrawString(acc.Name, nameFont, nb, rect.X + 12, rect.Y + 8);
        Color kindColor = acc.Kind switch
        {
            AccountKind.Offline => Theme.Accent2,
            AccountKind.Yggdrasil => Theme.Success,
            _ => Color.FromArgb(255, 193, 94),
        };
        using (var sb = new SolidBrush(kindColor))
            g.DrawString(acc.KindLabel + (current ? " · 当前" : ""), Theme.FontSmall, sb, rect.X + 12, rect.Y + 29);
        if (current)
        {
            using var db = new SolidBrush(Theme.Success);
            g.FillEllipse(db, rect.Right - 22, rect.Y + 12, 8, 8);
        }
    }

    private void AddOfficialAccount()
    {
        var acc = _accounts.FirstOrDefault(a => a.Kind == AccountKind.Official);
        bool isNew = acc is null;
        if (acc is null)
        {
            acc = new Account
            {
                Kind = AccountKind.Official,
                Name = "Microsoft 正版账户",
                Uuid = "",
            };
            _accounts.Add(acc);
        }
        _settings.SelectedAccountId = acc.Id;
        SaveAll();
        RefreshAccounts();
        RefreshHome();
        LogHome("已选择正版账户：Microsoft 登录、UUID 与皮肤由 Horizon 官方启动器管理；HMD 不读取、不保存令牌");

        string? exe = OfficialLauncherLocator.Find(_settings);
        if (exe is null)
        {
            MessageBox.Show(this,
                "已添加「正版账户（官方启动器）」。\n\n但还没有找到 Horizon 官方启动器（horizon-launcher.exe）。请先在「下载安装」页安装官方启动器，或手动运行一次官方启动器并完成 Microsoft 登录。\n\n登录完成后回到 HMD，保持选择该正版账户并点击「启动正版游戏」。",
                "正版登录（官方启动器）", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (isNew)
        {
            var r = MessageBox.Show(this,
                "正版登录由 Horizon 官方启动器完成，HMD 不读取、不保存你的 Microsoft 令牌。\n\n现在打开官方启动器完成 Microsoft 登录吗？\n登录成功后回到 HMD，点击「启动正版游戏」即可由官方启动器完成正版验证并启动。",
                "正版登录（官方启动器）", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (r == DialogResult.Yes) OpenOfficialLauncherForLogin();
        }
    }

    private void OpenOfficialLauncherForLogin()
    {
        if (OfficialLauncherLocator.OpenGui(_settings, LogHome, out string? error))
            return;
        MessageBox.Show(this, error ?? "无法打开 Horizon 官方启动器。", "正版登录（官方启动器）",
            MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void AddOfflineAccount()
    {
        using var dlg = new OfflineLoginDialog();
        if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Result is null) return;
        var acc = dlg.Result;
        // Replace an existing offline account with the same name, otherwise append.
        int existing = _accounts.FindIndex(a => a.Kind == AccountKind.Offline &&
                                                string.Equals(a.Name, acc.Name, StringComparison.OrdinalIgnoreCase));
        if (existing >= 0)
        {
            acc.Id = _accounts[existing].Id;
            _accounts[existing] = acc;
        }
        else _accounts.Add(acc);
        _settings.SelectedAccountId = acc.Id;
        SaveAll();
        RefreshAccounts();
        RefreshHome();
        LogHome($"已添加离线账户：{acc.Name} · {acc.UuidDashed}");
    }

    private void AddYggdrasilAccount()
    {
        using var dlg = new YggdrasilLoginDialog();
        if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Result is null) return;
        var acc = dlg.Result;
        int existing = _accounts.FindIndex(a => a.Kind == AccountKind.Yggdrasil &&
                                                string.Equals(a.Uuid, acc.Uuid, StringComparison.OrdinalIgnoreCase) &&
                                                string.Equals(a.AuthServer, acc.AuthServer, StringComparison.OrdinalIgnoreCase));
        if (existing >= 0)
        {
            acc.Id = _accounts[existing].Id;
            _accounts[existing] = acc;
        }
        else _accounts.Add(acc);
        _settings.SelectedAccountId = acc.Id;
        SaveAll();
        RefreshAccounts();
        RefreshHome();
        LogHome($"已添加第三方账户：{acc.Name} · {acc.UuidDashed} · {acc.AuthServer}");
    }

    private void UseSelectedAccount()
    {
        var acc = SelectedAccount;
        if (acc is null) return;
        _settings.SelectedAccountId = acc.Id;
        SaveAll();
        RefreshAccounts();
        RefreshHome();
        LogHome("当前账户已切换为：" + acc.Name);
    }

    private void DeleteSelectedAccount()
    {
        var acc = SelectedAccount;
        if (acc is null) return;
        if (MessageBox.Show(this, $"确定删除账户「{acc.Name}」吗？\n只删除启动器里的账户记录，不会删除游戏存档。",
                "删除账户", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        _accounts.Remove(acc);
        if (_settings.SelectedAccountId == acc.Id)
            _settings.SelectedAccountId = _accounts.FirstOrDefault()?.Id ?? "";
        SaveAll();
        RefreshAccounts();
        RefreshHome();
        LogHome("已删除账户：" + acc.Name);
    }

    private void ChangeOfflineSkin()
    {
        var acc = SelectedAccount;
        if (acc is null || acc.Kind != AccountKind.Offline) return;
        using var ofd = new OpenFileDialog
        {
            Title = "选择离线皮肤 PNG（64×64 或 64×32）",
            Filter = "PNG 图片 (*.png)|*.png|所有文件 (*.*)|*.*",
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            using (var img = Image.FromFile(ofd.FileName))
            {
                if (img.Width != 64 || (img.Height != 64 && img.Height != 32))
                    throw new InvalidDataException("皮肤图片需要是 64×64 或 64×32 的 PNG。");
            }
            string dest = Path.Combine(AppStore.SkinsDir, acc.Uuid + ".png");
            File.Copy(ofd.FileName, dest, overwrite: true);
            acc.SkinPath = dest;
            acc.UpdatedAt = DateTime.Now;
            SaveAll();
            RefreshAccounts();
            RefreshHome();
            LogHome("已更新离线皮肤：" + acc.Name);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "更换皮肤失败：" + ex.Message, "HMD Launcher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    // ---------- Settings page ----------
    private void BuildSettingsPage()
    {
        AddPageHeader(_pageSettings, "设置", "下载渠道 · 游戏内存分配 · 游戏目录");

        // Download channel card
        var cardDl = MakeCard(22, 86, 844, 170);
        _pageSettings.Controls.Add(cardDl);
        cardDl.Controls.Add(MakeLabel("下载渠道（国内镜像）", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 20, 12, 300, 18));
        _chkMirrorSettings.Text = "优先使用国内镜像下载";
        _chkMirrorSettings.SetBounds(20, 44, 260, 28);
        _chkMirrorSettings.CheckedChanged += (_, _) =>
        {
            _settings.MirrorPreferred = _chkMirrorSettings.Checked;
            SyncMirrorUi();
            SaveSettingsQuiet();
        };
        cardDl.Controls.Add(_chkMirrorSettings);

        cardDl.Controls.Add(MakeLabel("国内镜像线路", Theme.FontSmall, Theme.Muted, 314, 42, 128, 18));
        _cmbMirror.AddItems(
            "自动测速（推荐）",
            "gh-proxy.com",
            "ghproxy.net",
            "gh.bravetimes.cn",
            "v4.gh-proxy.org");
        _cmbMirror.SetBounds(314, 64, 184, 32);
        _cmbMirror.SelectedIndexChanged += (_, _) =>
        {
            if (_syncingMirror) return;
            _settings.PreferredMirrorIndex = Math.Max(0, _cmbMirror.SelectedIndex);
            if (_settings.PreferredMirrorIndex > 0)
                DownloadEngine.PreferredMirrorIndex = _settings.PreferredMirrorIndex;
            SyncMirrorUi();
            SaveSettingsQuiet();
        };
        cardDl.Controls.Add(_cmbMirror);

        _btnTestSettings = MakeSmallButton("测试下载延迟", 518, 58, 138, 36);
        _btnTestSettings.Click += async (_, _) => await TestMirrorFromSettingsAsync();
        cardDl.Controls.Add(_btnTestSettings);

        _lblMirrorResult.Font = Theme.FontSmall;
        _lblMirrorResult.ForeColor = Theme.Muted;
        _lblMirrorResult.SetBounds(20, 102, 790, 54);
        _lblMirrorResult.AutoEllipsis = true;
        cardDl.Controls.Add(_lblMirrorResult);

        // Memory card
        var cardMem = MakeCard(22, 268, 844, 188);
        _pageSettings.Controls.Add(cardMem);
        cardMem.Controls.Add(MakeLabel("游戏内存分配", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 20, 12, 300, 18));
        _chkMemLimit.Text = "限制游戏进程内存上限";
        _chkMemLimit.SetBounds(20, 42, 260, 28);
        _chkMemLimit.CheckedChanged += (_, _) =>
        {
            if (_syncingSettings) { _trackMem.Enabled = _chkMemLimit.Checked; return; }
            _trackMem.Enabled = _chkMemLimit.Checked;
            if (_chkMemLimit.Checked && _trackMem.Value < 1024) _trackMem.Value = 4096;
            _settings.MemoryLimitMb = _chkMemLimit.Checked ? _trackMem.Value : 0;
            UpdateMemoryLabel();
            SaveSettingsQuiet();
        };
        cardMem.Controls.Add(_chkMemLimit);

        _trackMem.Minimum = 1024;
        _trackMem.Maximum = 32768;
        _trackMem.SmallChange = 512;
        _trackMem.LargeChange = 1024;
        _trackMem.TickFrequency = 2048;
        _trackMem.Value = 8192;
        _trackMem.BackColor = Theme.Panel;
        _trackMem.SetBounds(20, 84, 560, 40);
        _trackMem.ValueChanged += (_, _) =>
        {
            if (_syncingSettings) { UpdateMemoryLabel(); return; }
            if (_chkMemLimit.Checked)
            {
                _settings.MemoryLimitMb = _trackMem.Value;
                SaveSettingsQuiet();
            }
            UpdateMemoryLabel();
        };
        cardMem.Controls.Add(_trackMem);

        _lblMemValue.Font = new Font(Theme.UiFamily, 12f, FontStyle.Bold);
        _lblMemValue.ForeColor = Theme.Accent2;
        _lblMemValue.SetBounds(598, 84, 220, 30);
        cardMem.Controls.Add(_lblMemValue);
        cardMem.Controls.Add(new Label
        {
            Text = "通过 Windows 作业对象限制 horizon-client.exe 的提交内存（不是预分配）；关闭开关表示不限制。\n数值过小可能导致游戏崩溃或加载世界失败。只对通过 HMD 启动的游戏生效；正版模式下同时覆盖官方启动器 CLI 与其启动的游戏进程。",
            Font = Theme.FontSmall,
            ForeColor = Color.FromArgb(110, 124, 146),
            BackColor = Color.Transparent,
            Bounds = new Rectangle(20, 130, 800, 44),
        });

        // Game directory card
        var cardDir = MakeCard(22, 468, 844, 150);
        _pageSettings.Controls.Add(cardDir);
        cardDir.Controls.Add(MakeLabel("游戏目录", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 20, 12, 300, 18));
        var dirBox = MakeTextBoxPanel(_txtGameDir, 20, 44, 554, 36);
        _txtGameDir.PlaceholderText = @"例如 F:\rustmc\game";
        cardDir.Controls.Add(dirBox);
        var btnBrowse = MakeSmallButton("浏览…", 586, 44, 90, 36);
        btnBrowse.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog
            {
                Description = "选择 Horizon 游戏数据目录（包含 saves、logs、options.txt，通常是 F:\\rustmc\\game）",
                UseDescriptionForTitle = true,
                SelectedPath = Directory.Exists(_txtGameDir.Text) ? _txtGameDir.Text : "",
            };
            if (dlg.ShowDialog(this) == DialogResult.OK) _txtGameDir.Text = dlg.SelectedPath;
        };
        cardDir.Controls.Add(btnBrowse);
        var btnAutoDetect = MakeSmallButton("自动检测", 684, 44, 138, 36);
        btnAutoDetect.Click += (_, _) =>
        {
            _txtGameDir.Text = AppStore.AutoDetectGameDir(_settings.InstallRoot);
            LogHome("自动检测游戏目录：" + _txtGameDir.Text);
        };
        cardDir.Controls.Add(btnAutoDetect);
        cardDir.Controls.Add(new Label
        {
            Text = "目录中应包含 saves、logs 等文件夹；HMD 会自动在上级 launcher\\versions 或 %APPDATA%\\horizon-launcher 中寻找游戏本体与已准备的资源。",
            Font = Theme.FontSmall,
            ForeColor = Color.FromArgb(110, 124, 146),
            BackColor = Color.Transparent,
            Bounds = new Rectangle(20, 94, 804, 40),
        });

        var btnSave = new FlatButton("保存设置", Theme.Accent, Color.FromArgb(143, 112, 255), Color.FromArgb(102, 74, 225), Color.White)
        {
            Font = Theme.FontButton,
        };
        btnSave.Bounds = new Rectangle(724, 648, 142, 42);
        btnSave.Click += (_, _) => SaveSettingsFromUi(showMessage: true);
        _pageSettings.Controls.Add(btnSave);

        var btnOpenCfg = MakeSmallButton("打开配置目录", 554, 650, 154, 38);
        btnOpenCfg.Click += (_, _) => OpenFolder(AppStore.DataDir);
        _pageSettings.Controls.Add(btnOpenCfg);

        _lblSettingsStatus.Font = Theme.FontSmall;
        _lblSettingsStatus.ForeColor = Theme.Success;
        _lblSettingsStatus.SetBounds(24, 654, 520, 24);
        _pageSettings.Controls.Add(_lblSettingsStatus);
    }

    private bool _syncingMirror;
    private bool _syncingSettings;

    private void RefreshSettings()
    {
        _syncingMirror = true;
        _chkMirrorSettings.Checked = _settings.MirrorPreferred;
        int idx = _settings.PreferredMirrorIndex is >= 0 and <= 4 ? _settings.PreferredMirrorIndex : 0;
        _cmbMirror.SelectedIndex = idx;
        _syncingMirror = false;
        SyncMirrorUi();

        _syncingSettings = true;
        try
        {
            _chkMemLimit.Checked = _settings.MemoryLimitMb > 0;
            _trackMem.Value = Math.Clamp(_settings.MemoryLimitMb > 0 ? _settings.MemoryLimitMb : 8192, 1024, 32768);
        }
        finally { _syncingSettings = false; }
        _trackMem.Enabled = _chkMemLimit.Checked;
        UpdateMemoryLabel();
        _txtGameDir.Text = _settings.GameDir;
    }

    private void SyncMirrorUi()
    {
        bool on = _settings.MirrorPreferred;
        _chkMirrorSettings.Checked = on;
        _cmbMirror.Enabled = on;
        if (_cmbMirror.Visible && _cmbMirror.IsHandleCreated) _cmbMirror.Refresh();
        _btnTestSettings.Enabled = true;
        if (_btnTestDownload is not null) _btnTestDownload.Enabled = true;
        if (_chkMirrorDownload is not null) _chkMirrorDownload.Checked = on;
        if (!on)
            _lblMirrorResult.Text = "当前：GitHub 官方直连优先（失败后自动回退国内镜像）。打开开关后自动切换到国内镜像。";
        else if (_settings.PreferredMirrorIndex == 0)
            _lblMirrorResult.Text = "当前：国内镜像优先 · 自动测速选择最快线路（下载前会自动测速并切到最快镜像）。";
        else
            _lblMirrorResult.Text = $"当前：国内镜像优先 · {MirrorDisplayName(_settings.PreferredMirrorIndex)}（失败后自动回退其他镜像/官方）。";
    }

    private static string MirrorDisplayName(int idx) => idx switch
    {
        1 => "gh-proxy.com",
        2 => "ghproxy.net",
        3 => "gh.bravetimes.cn",
        4 => "v4.gh-proxy.org",
        _ => "自动测速",
    };

    private void UpdateMemoryLabel()
    {
        int mb = _trackMem.Value;
        _lblMemValue.Text = _chkMemLimit.Checked ? $"{mb} MB（{mb / 1024.0:0.0} GB）" : "不限制";
        _lblMemValue.ForeColor = _chkMemLimit.Checked ? Theme.Accent2 : Theme.Muted;
        _trackMem.Enabled = _chkMemLimit.Checked;
    }

    private void SaveSettingsFromUi(bool showMessage)
    {
        _settings.MirrorPreferred = _chkMirrorSettings.Checked;
        _settings.PreferredMirrorIndex = Math.Max(0, _cmbMirror.SelectedIndex);
        _settings.MemoryLimitMb = _chkMemLimit.Checked ? _trackMem.Value : 0;
        _settings.GameDir = _txtGameDir.Text.Trim().Trim('"');
        if (_settings.PreferredMirrorIndex > 0)
            DownloadEngine.PreferredMirrorIndex = _settings.PreferredMirrorIndex;
        AppStore.SaveSettings(_settings);
        SyncMirrorUi();
        RefreshHome();
        if (showMessage)
        {
            _lblSettingsStatus.ForeColor = Theme.Success;
            _lblSettingsStatus.Text = "设置已保存 " + DateTime.Now.ToString("HH:mm:ss");
        }
    }

    private void SaveSettingsQuiet() => AppStore.SaveSettings(_settings);

    private async Task TestMirrorFromSettingsAsync()
    {
        _btnTestSettings.Enabled = false;
        _btnTestSettings.Text = "正在测试…";
        _lblMirrorResult.ForeColor = Theme.Accent2;
        _lblMirrorResult.Text = "正在测试国内镜像与官方直连（请求 sdk.json 约 25 KB）…";
        try
        {
            var results = await DownloadEngine.TestSourcesAsync(LogHome, CancellationToken.None);
            var ok = results.Where(r => r.Success).OrderBy(r => r.LatencyMs).ToList();
            if (ok.Count == 0)
            {
                _lblMirrorResult.ForeColor = Theme.Danger;
                _lblMirrorResult.Text = "所有线路测试均失败，请检查网络连接；下载时会继续自动重试。";
                return;
            }
            var bestMirror = ok.FirstOrDefault(r => r.IsMirror);
            if (bestMirror is not null)
            {
                _settings.PreferredMirrorIndex = bestMirror.SourceIndex;
                DownloadEngine.PreferredMirrorIndex = bestMirror.SourceIndex;
                _syncingMirror = true;
                _cmbMirror.SelectedIndex = bestMirror.SourceIndex;
                _syncingMirror = false;
                AppStore.SaveSettings(_settings);
            }
            string fastest = bestMirror is not null
                ? $"最快国内镜像：{bestMirror.Name.Replace("国内镜像 ", "")}（{bestMirror.LatencyMs} ms）已设为当前首选"
                : $"国内镜像不可用，最快为 {ok[0].Name}（{ok[0].LatencyMs} ms）";
            var lines = ok.Take(3).Select(r => $"{r.Name.Replace("国内镜像 ", "")} {r.LatencyMs}ms").ToArray();
            _lblMirrorResult.ForeColor = Theme.Success;
            _lblMirrorResult.Text = fastest + "\n" + string.Join("  ·  ", lines);
        }
        catch (Exception ex)
        {
            _lblMirrorResult.ForeColor = Theme.Danger;
            _lblMirrorResult.Text = "测速失败：" + ex.Message;
        }
        finally
        {
            _btnTestSettings.Enabled = true;
            _btnTestSettings.Text = "测试下载延迟";
        }
    }

    // ---------- Launch ----------
    private async Task LaunchGameAsync()
    {
        if (_launching || (_game is not null && !SafeHasExited(_game.Process))) return;
        var acc = CurrentAccount;
        if (acc is null)
        {
            MessageBox.Show(this, "还没有账户。请先在「账户」页点「正版登录（官方启动器）」，或添加离线账户 / LittleSkin 第三方账户。",
                "HMD Launcher", MessageBoxButtons.OK, MessageBoxIcon.Information);
            ShowPage(1);
            return;
        }
        _settings.LastServer = _txtServerHome.Text.Trim();
        AppStore.SaveSettings(_settings);
        _launching = true;
        _btnLaunch.Enabled = false;
        _btnStop.Enabled = false;
        _btnLaunch.Text = "正在启动…";
        _lblLaunchStatus.ForeColor = Theme.Accent2;
        _lblLaunchStatus.Text = "正在校验账户并启动游戏…";
        LogHome($"—— 启动游戏 · 账户 {acc.Name}（{acc.KindLabel}）——");
        try
        {
            var launched = await GameLauncher.LaunchAsync(_settings, acc, _settings.LastServer, LogHome);
            _game = launched;
            _runningGameAccount = acc;
            AppStore.SaveAccounts(_accounts); // refreshed Yggdrasil token
            launched.Output += msg => LogHome(msg);
            bool officialAcc = acc.Kind == AccountKind.Official;
            launched.Exited += code => PostToUi(() =>
            {
                bool manual = ReferenceEquals(launched, _manualStopGame);
                if (manual)
                {
                    _lblLaunchStatus.ForeColor = Theme.Muted;
                    _lblLaunchStatus.Text = "已结束游戏";
                }
                else
                {
                    _lblLaunchStatus.ForeColor = code == 0 ? Theme.Success : Theme.Warn;
                    _lblLaunchStatus.Text = code == 0 ? "游戏已退出（退出码 0）" : $"{(officialAcc ? "正版启动器/游戏" : "游戏")}已退出（退出码 {code}）";
                    LogHome($"{(officialAcc ? "官方启动器/游戏" : "游戏")}已退出 · 退出码 {code}");
                    if (officialAcc && code != 0)
                        LogHome("提示：正版模式由 Horizon 官方启动器完成登录校验。若日志提示未登录或未拥有游戏，请在「账户」页选择正版账户后点「打开官方启动器登录…」完成 Microsoft 正版登录，再点击「启动正版游戏」。");
                }
                _game = null;
                _runningGameAccount = null;
                _launching = false;
                RefreshHome();
            });
            _lblLaunchStatus.ForeColor = Theme.Success;
            _lblLaunchStatus.Text = officialAcc
                ? $"正版模式运行中 · PID {launched.Process.Id} · 官方启动器已接管登录与游戏启动" +
                  (launched.MemoryLimitMb is > 0 ? $" · 内存上限 {launched.MemoryLimitMb} MB" : "")
                : $"游戏运行中 · PID {launched.Process.Id} · 账户 {launched.AccountName}" +
                  (launched.MemoryLimitMb is > 0 ? $" · 内存上限 {launched.MemoryLimitMb} MB" : "");
            LogHome(officialAcc ? "已请求 Horizon 官方启动器启动正版游戏，请稍候查看日志与游戏窗口。" : "游戏窗口已打开，祝游玩愉快！");
            RefreshHome();
        }
        catch (Exception ex)
        {
            _launching = false;
            _lblLaunchStatus.ForeColor = Theme.Danger;
            _lblLaunchStatus.Text = "启动失败：" + ex.Message;
            LogHome("启动失败：" + ex.Message);
            MessageBox.Show(this, ex.Message, "启动失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            RefreshHome();
        }
        finally
        {
            _launching = false;
        }
    }

    private async Task StopGameAsync()
    {
        var g = _game;
        if (g is null) return;
        _manualStopGame = g;
        _btnStop.Enabled = false;
        _lblLaunchStatus.ForeColor = Theme.Warn;
        _lblLaunchStatus.Text = "正在结束游戏…";
        try
        {
            if (!SafeHasExited(g.Process)) g.Process.Kill(entireProcessTree: true);
            await g.DisposeAsync();
        }
        catch { }
        _game = null;
        _runningGameAccount = null;
        _lblLaunchStatus.ForeColor = Theme.Muted;
        _lblLaunchStatus.Text = "已结束游戏";
        LogHome("已手动结束游戏");
        RefreshHome();
    }

    private static bool SafeHasExited(Process p)
    {
        try { return p.HasExited; } catch { return true; }
    }

    // ---------- Shared helpers ----------
    private static void ApplyLabelTransparency(Control root)
    {
        foreach (Control c in root.Controls)
        {
            if (c is Label lbl) lbl.BackColor = Color.Transparent;
            if (c.HasChildren) ApplyLabelTransparency(c);
        }
    }

    private void RefreshAll()
    {
        RefreshHome();
        RefreshAccounts();
        RefreshSettings();
        RefreshDownloadPage();
    }

    private void SaveAll()
    {
        AppStore.SaveSettings(_settings);
        AppStore.SaveAccounts(_accounts);
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        _settings.LastServer = _txtServerHome.Text.Trim();
        AppStore.SaveSettings(_settings);
        try { _testCts?.Cancel(); } catch { }
        if (_running)
        {
            var r = MessageBox.Show(this, "下载仍在进行中，确定要退出吗？", "HMD Launcher",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (r != DialogResult.Yes)
            {
                e.Cancel = true;
                return;
            }
            try { _cts?.Cancel(); } catch { }
        }
        if (_game is not null && !SafeHasExited(_game.Process))
        {
            // Let the game keep running, as the official launcher does.
            try { _game.Process.EnableRaisingEvents = false; } catch { }
        }
    }

    private void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show(this, "无法打开链接：" + ex.Message, "HMD Launcher", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private static void OpenFolder(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            if (!Directory.Exists(path)) Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Path.GetFullPath(path)}\"") { UseShellExecute = true });
        }
        catch { }
    }

    private void PostToUi(Action action)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(action); } catch { }
        }
        else action();
    }

    private void LogHome(string message)
    {
        PostToUi(() =>
        {
            if (_logHome.TextLength > 36_000) _logHome.Clear();
            _logHome.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
            _logHome.SelectionStart = _logHome.TextLength;
            _logHome.ScrollToCaret();
        });
    }

    private static void AddPageHeader(Panel page, string title, string subtitle)
    {
        page.Controls.Add(new Label
        {
            Text = title,
            Font = Theme.FontTitle,
            ForeColor = Theme.Text,
            BackColor = Color.Transparent,
            AutoSize = true,
            Location = new Point(22, 14),
        });
        page.Controls.Add(new Label
        {
            Text = subtitle,
            Font = Theme.FontSub,
            ForeColor = Theme.Muted,
            BackColor = Color.Transparent,
            AutoSize = true,
            Location = new Point(24, 52),
        });
    }

    private static CardPanel MakeCard(int x, int y, int w, int h) => new()
    {
        Bounds = new Rectangle(x, y, w, h),
        Radius = 18,
        Fill = Theme.Panel,
        Stroke = Theme.Border,
    };

    private static Label MakeLabel(string text, Font font, Color color, int x, int y, int w, int h) => new()
    {
        Text = text,
        Font = font,
        ForeColor = color,
        BackColor = Color.Transparent,
        AutoSize = false,
        TextAlign = ContentAlignment.MiddleLeft,
        Bounds = new Rectangle(x, y, w, h),
    };

    private static FlatButton MakeSmallButton(string text, int x, int y, int w, int h)
    {
        var b = new FlatButton(text, Theme.Panel2, Color.FromArgb(34, 43, 60), Color.FromArgb(27, 34, 48), Theme.Text)
        {
            Font = Theme.FontUi,
        };
        b.Bounds = new Rectangle(x, y, w, h);
        return b;
    }

    private static Panel MakeTextBoxPanel(Control box, int x, int y, int w, int h = 36)
    {
        var panel = new CardPanel
        {
            Bounds = new Rectangle(x, y, w, h),
            Radius = 10,
            Fill = Theme.Input,
            Stroke = Color.FromArgb(42, 53, 72),
        };
        box.BackColor = Theme.Input;
        box.ForeColor = Theme.Text;
        box.Font = box is RichTextBox ? Theme.FontMono : Theme.FontInput;
        if (box is TextBox tb)
        {
            tb.BorderStyle = BorderStyle.None;
            tb.SetBounds(10, (h - 22) / 2, w - 20, 22);
        }
        panel.Controls.Add(box);
        return panel;
    }

    private static Icon? LoadAppIcon()
    {
        try
        {
            using var stream = typeof(MainForm).Assembly.GetManifestResourceStream("HMDLauncher.app.ico");
            if (stream is not null) return new Icon(stream);
        }
        catch { }
        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe)) return Icon.ExtractAssociatedIcon(exe);
        }
        catch { }
        return null;
    }
}

internal sealed class NavButton : Button
{
    private readonly string _title;
    private readonly string _hint;
    private bool _hover;
    private bool _selected;
    public bool Selected
    {
        get => _selected;
        set { if (_selected != value) { _selected = value; Invalidate(); } }
    }

    public NavButton(string title, string hint)
    {
        _title = title;
        _hint = hint;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        BackColor = Color.FromArgb(16, 20, 30);
        TabStop = false;
        Cursor = Cursors.Hand;
        MouseEnter += (_, _) => { _hover = true; Invalidate(); };
        MouseLeave += (_, _) => { _hover = false; Invalidate(); };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var path = Theme.RoundRect(rect, 12f))
        {
            if (Selected)
            {
                using var brush = new LinearGradientBrush(rect, Color.FromArgb(64, 124, 92, 255), Color.FromArgb(26, 34, 211, 238), LinearGradientMode.Horizontal);
                g.FillPath(brush, path);
            }
            else if (_hover)
            {
                using var brush = new SolidBrush(Color.FromArgb(26, 36, 46, 66));
                g.FillPath(brush, path);
            }
        }
        if (Selected)
        {
            using var bar = new SolidBrush(Theme.Accent2);
            using var barPath = Theme.RoundRect(new RectangleF(0, 12, 3.5f, Height - 24), 2f);
            g.FillPath(bar, barPath);
        }
        using (var f = new Font(Theme.UiFamily, 10.5f, FontStyle.Bold))
        using (var b = new SolidBrush(Selected ? Color.White : (_hover ? Theme.Text : Color.FromArgb(190, 202, 220))))
            g.DrawString(_title, f, b, 18, 7);
        using (var b = new SolidBrush(Selected ? Color.FromArgb(180, 225, 245) : Color.FromArgb(105, 119, 140)))
            g.DrawString(_hint, Theme.FontSmall, b, 19, 28);
    }
}

internal static class AvatarRenderer
{
    /// <summary>Renders the 8×8 face (with hat layer) of a 64×64 / 64×32 skin, or a default gradient avatar.</summary>
    public static Bitmap RenderHead(string? skinPath, int size)
    {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        using (var path = Theme.RoundRect(new RectangleF(0, 0, size, size), size * 0.22f))
        using (var bg = new LinearGradientBrush(new RectangleF(0, 0, size, size),
                   Color.FromArgb(60, 52, 74), Color.FromArgb(28, 42, 66), LinearGradientMode.ForwardDiagonal))
            g.FillPath(bg, path);

        try
        {
            if (!string.IsNullOrWhiteSpace(skinPath) && File.Exists(skinPath))
            {
                byte[] bytes = File.ReadAllBytes(skinPath);
                using var ms = new MemoryStream(bytes);
                using var skin = new Bitmap(ms);
                if (skin.Width == 64 && (skin.Height == 64 || skin.Height == 32))
                {
                    var dest = new Rectangle(0, 0, size, size);
                    using var clipPath = Theme.RoundRect(new RectangleF(0, 0, size, size), size * 0.22f);
                    g.SetClip(clipPath);
                    g.DrawImage(skin, dest, new Rectangle(8, 8, 8, 8), GraphicsUnit.Pixel);
                    if (skin.Height == 64)
                        g.DrawImage(skin, dest, new Rectangle(40, 8, 8, 8), GraphicsUnit.Pixel);
                    g.ResetClip();
                    return bmp;
                }
            }
        }
        catch { }
        using (var b = new SolidBrush(Color.FromArgb(230, 240, 250, 255)))
        using (var f = new Font(Theme.UiFamily, size * 0.34f, FontStyle.Bold))
        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            g.DrawString("?", f, b, new RectangleF(0, 0, size, size), sf);
        return bmp;
    }
}
