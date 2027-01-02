using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Drawing.Drawing2D;
using System.Text;
using System.Windows.Forms;

namespace HMDLauncher;

internal sealed partial class MainForm : Form
{
    private const string BiliUrl = "https://space.bilibili.com/585915065/";
    private const string ProjectVersion = "1.2.2";

    private readonly AppSettings _settings;
    private readonly List<Account> _accounts;
    private readonly Bitmap? _brandBitmap = LoadBrandBitmap();
    private Account? _runningGameAccount;

    private readonly Panel _pageHost = new();
    private readonly Panel _pageHome = new();
    private readonly Panel _pageAccounts = new();
    private readonly Panel _pageDownload = new();
    private readonly Panel _pageSettings = new();
    private readonly TopNavButton[] _navButtons = new TopNavButton[4];

    // 左侧登录方式 / 3D 皮肤预览
    private readonly PictureBox _picSideAvatar = new();
    private readonly Label _lblSideName = new();
    private readonly Label _lblSideKind = new();
    private readonly Label _lblSideUuid = new();
    private readonly SkinPreviewControl _skinPreview = new();
    private readonly Label _lblPreviewName = new();
    private readonly Label _lblPreviewMeta = new();

    // Home controls
    private readonly PictureBox _picHomeAvatar = new();
    private readonly Label _lblHomeName = new();
    private readonly Label _lblHomeKind = new();
    private readonly Label _lblHomeUuid = new();
    private readonly Label _lblHomeGameDir = new();
    private readonly Label _lblHomeGameStatus = new();
    private readonly Label _lblHomeConfig = new();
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
    private FlatButton _btnAccBind = null!;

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
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size((int)UiScale.DesignWidth, (int)UiScale.DesignHeight);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.None;
        MaximizeBox = false;
        MinimizeBox = true;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = Theme.FontUi;
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

        BuildTopBar();
        BuildLoginDock();
        BuildPreviewDock();

        _pageHost.Bounds = new Rectangle(348, 80, 848, 602);
        _pageHost.BackColor = Theme.Bg;
        Controls.Add(_pageHost);
        BuildHomePage();
        BuildAccountsPage();
        BuildSettingsPage();
        BuildDownloadPage();
        _pageHost.Controls.AddRange(new Control[] { _pageHome, _pageAccounts, _pageDownload, _pageSettings });
        foreach (var p in new[] { _pageHome, _pageAccounts, _pageDownload, _pageSettings })
        {
            p.Bounds = new Rectangle(0, 0, 848, 602);
            p.BackColor = Theme.Bg;
            p.Visible = false;
        }
        BuildLaunchDock();
        ApplyLabelTransparency(this);
        UiScale.Apply(this);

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

    // ---------- 圆角无边框窗口 ----------
    private const int WINDOW_CORNER_RADIUS = 18;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ClassStyle |= 0x20000; // CS_DROPSHADOW：无边框窗口保留系统投影
            try
            {
                // 与 Android 界面一致的圆角卡片观感；高 DPI 下同样生效
                var ver = Environment.OSVersion.Version;
                if (ver.Major > 10 || (ver.Major == 10 && ver.Build >= 22000))
                    cp.ExStyle &= ~0x00000080; // WS_EX_TOOLWINDOW 关闭，保留任务栏图标
            }
            catch { }
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try
        {
            int pref = 2; // DWMWCP_ROUND：Windows 11 原生圆角 + 抗锯齿
            DwmSetWindowAttribute(Handle, 33, ref pref, sizeof(int));
        }
        catch { }
        ApplyRoundedRegion();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        ApplyRoundedRegion();
    }

    private void ApplyRoundedRegion()
    {
        if (Width <= 0 || Height <= 0) return;
        try
        {
            using var path = Theme.RoundRect(new RectangleF(0, 0, Width, Height), UiScale.SF(WINDOW_CORNER_RADIUS));
            var old = Region;
            Region = new Region(path);
            old?.Dispose();
        }
        catch { }
    }

    // ---------- 顶部菜单栏 ----------
    private void BuildTopBar()
    {
        var top = new Panel
        {
            Bounds = new Rectangle(0, 0, ClientSize.Width, 64),
            BackColor = Color.FromArgb(10, 14, 22),
        };
        top.MouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) BeginWindowDrag();
        };
        top.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var bg = new LinearGradientBrush(top.ClientRectangle,
                       Color.FromArgb(10, 14, 22), Color.FromArgb(15, 20, 33), LinearGradientMode.Horizontal))
                g.FillRectangle(bg, top.ClientRectangle);

            // brand icon：使用与 Android / macOS 相同的新版 HMD 图标
            if (_brandBitmap is not null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(_brandBitmap, UiScale.SR(new Rectangle(15, 13, 38, 38)));
            }
            else
            {
                var tile = UiScale.SR(new Rectangle(16, 14, 36, 36));
                using var path = Theme.RoundRect(tile, UiScale.SF(11f));
                using var b = new LinearGradientBrush(tile, Theme.Accent, Theme.Accent2, LinearGradientMode.ForwardDiagonal);
                g.FillPath(b, path);
                using var f = Theme.F(13f, FontStyle.Bold);
                using var tb = new SolidBrush(Color.White);
                using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString("H", f, tb, tile, sf);
            }

            using (var f1 = Theme.F(13.5f, FontStyle.Bold))
            using (var b1 = new SolidBrush(Theme.Text))
                g.DrawString("HMD", f1, b1, UiScale.S(60), UiScale.S(8));
            using (var f2 = Theme.F(8.5f, FontStyle.Regular))
            using (var b2 = new SolidBrush(Color.FromArgb(126, 142, 166)))
                g.DrawString("Launcher", f2, b2, UiScale.S(122), UiScale.S(13));
            using (var f3 = Theme.F(7.5f, FontStyle.Regular))
            using (var b3 = new SolidBrush(Color.FromArgb(82, 96, 120)))
                g.DrawString("v" + ProjectVersion, f3, b3, UiScale.S(61), UiScale.S(34));

            using var line = new Pen(Theme.Border, 1f);
            g.DrawLine(line, 0, top.Height - 1, top.Width, top.Height - 1);
        };
        Controls.Add(top);

        var names = new[] { "首页", "账户与皮肤", "下载安装", "设置" };
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            var nb = new TopNavButton(names[i])
            {
                Bounds = new Rectangle(184 + i * 108, 13, 100, 38),
            };
            nb.Click += (_, _) => ShowPage(index);
            _navButtons[i] = nb;
            top.Controls.Add(nb);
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
            TextAlign = ContentAlignment.MiddleRight,
            Bounds = new Rectangle(836, 13, 270, 20),
        };
        lblAuthor.LinkClicked += (_, _) => OpenUrl(BiliUrl);
        top.Controls.Add(lblAuthor);

        var lblFans = new Label
        {
            Text = "粉丝群：1070539712",
            Font = Theme.FontSmall,
            ForeColor = Color.FromArgb(112, 126, 150),
            BackColor = Color.Transparent,
            TextAlign = ContentAlignment.MiddleRight,
            Bounds = new Rectangle(836, 34, 270, 18),
        };
        top.Controls.Add(lblFans);

        // 无边框窗口：自绘最小化 / 关闭按钮（顶栏空白处可拖动窗口）
        AddWindowButton(top, "—", new Rectangle(1120, 16, 38, 32), false, (_, _) => WindowState = FormWindowState.Minimized);
        AddWindowButton(top, "✕", new Rectangle(1164, 16, 38, 32), true, (_, _) => Close());
    }

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

    private void BeginWindowDrag()
    {
        const int WM_NCLBUTTONDOWN = 0xA1;
        const int HT_CAPTION = 0x2;
        ReleaseCapture();
        SendMessage(Handle, WM_NCLBUTTONDOWN, HT_CAPTION, 0);
    }

    private static void AddWindowButton(Panel top, string glyph, Rectangle bounds, bool isClose, EventHandler onClick)
    {
        var btn = new Label
        {
            Text = glyph,
            Font = Theme.F(isClose ? 10.5f : 12f, FontStyle.Regular),
            ForeColor = Color.FromArgb(154, 166, 186),
            BackColor = Color.Transparent,
            TextAlign = ContentAlignment.MiddleCenter,
            AutoSize = false,
            Bounds = bounds,
            Cursor = Cursors.Hand,
        };
        btn.MouseEnter += (_, _) =>
        {
            btn.BackColor = isClose ? Color.FromArgb(196, 62, 74) : Color.FromArgb(38, 48, 68);
            btn.ForeColor = Color.White;
        };
        btn.MouseLeave += (_, _) =>
        {
            btn.BackColor = Color.Transparent;
            btn.ForeColor = Color.FromArgb(154, 166, 186);
        };
        btn.Click += onClick;
        top.Controls.Add(btn);
        btn.BringToFront();
    }

    // ---------- 左侧：登录方式 ----------
    private void BuildLoginDock()
    {
        var card = MakeCard(16, 80, 316, 252);
        Controls.Add(card);
        card.Controls.Add(MakeLabel("登录方式", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 16, 12, 120, 18));
        var badge = MakeLabel("当前账户", Theme.FontSmall, Theme.Accent2, 204, 12, 96, 18);
        badge.TextAlign = ContentAlignment.MiddleRight;
        card.Controls.Add(badge);

        _picSideAvatar.SetBounds(16, 38, 46, 46);
        _picSideAvatar.SizeMode = PictureBoxSizeMode.Zoom;
        _picSideAvatar.BackColor = Color.Transparent;
        card.Controls.Add(_picSideAvatar);
        _lblSideName.Font = Theme.F(11.5f, FontStyle.Bold);
        _lblSideName.ForeColor = Theme.Text;
        _lblSideName.AutoEllipsis = true;
        _lblSideName.SetBounds(72, 36, 228, 24);
        card.Controls.Add(_lblSideName);
        _lblSideKind.Font = Theme.FontSmall;
        _lblSideKind.ForeColor = Theme.Accent2;
        _lblSideKind.AutoEllipsis = true;
        _lblSideKind.SetBounds(72, 58, 228, 18);
        card.Controls.Add(_lblSideKind);
        _lblSideUuid.Font = Theme.FontSmall;
        _lblSideUuid.ForeColor = Theme.Muted;
        _lblSideUuid.AutoEllipsis = true;
        _lblSideUuid.SetBounds(72, 79, 228, 18);
        card.Controls.Add(_lblSideUuid);

        var btnOfficial = new FlatButton("正版登录（官方启动器）", Theme.Accent, Color.FromArgb(143, 112, 255), Color.FromArgb(102, 74, 225), Color.White)
        {
            Font = Theme.FontUi,
            Primary = true,
        };
        btnOfficial.Bounds = new Rectangle(16, 108, 284, 40);
        btnOfficial.Click += (_, _) => AddOfficialAccount();
        card.Controls.Add(btnOfficial);

        var btnOffline = MakeSmallButton("离线登录", 16, 158, 138, 36);
        btnOffline.Click += (_, _) => AddOfflineAccount();
        card.Controls.Add(btnOffline);

        var btnYgg = MakeSmallButton("LittleSkin 登录", 162, 158, 138, 36);
        btnYgg.Click += (_, _) => AddYggdrasilAccount();
        card.Controls.Add(btnYgg);

        var btnManage = MakeSmallButton("管理账户 / 切换当前账户", 16, 204, 284, 32);
        btnManage.Click += (_, _) => ShowPage(1);
        card.Controls.Add(btnManage);
    }

    // ---------- 左侧：3D 皮肤预览 ----------
    private void BuildPreviewDock()
    {
        var card = MakeCard(16, 344, 316, 420);
        Controls.Add(card);
        card.Controls.Add(MakeLabel("3D 皮肤预览", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 16, 12, 130, 18));
        var hint = MakeLabel("拖动旋转 · 滚轮缩放", Theme.FontSmall, Color.FromArgb(105, 120, 144), 146, 12, 154, 18);
        hint.TextAlign = ContentAlignment.MiddleRight;
        card.Controls.Add(hint);

        _skinPreview.Bounds = new Rectangle(12, 34, 292, 320);
        card.Controls.Add(_skinPreview);

        _lblPreviewName.Font = Theme.F(10.5f, FontStyle.Bold);
        _lblPreviewName.ForeColor = Theme.Text;
        _lblPreviewName.TextAlign = ContentAlignment.MiddleLeft;
        _lblPreviewName.AutoEllipsis = true;
        _lblPreviewName.SetBounds(16, 360, 284, 22);
        card.Controls.Add(_lblPreviewName);
        _lblPreviewMeta.Font = Theme.FontSmall;
        _lblPreviewMeta.ForeColor = Theme.Muted;
        _lblPreviewMeta.TextAlign = ContentAlignment.MiddleLeft;
        _lblPreviewMeta.AutoEllipsis = true;
        _lblPreviewMeta.SetBounds(16, 383, 284, 20);
        card.Controls.Add(_lblPreviewMeta);
    }

    // ---------- 右下角：启动坞 ----------
    private void BuildLaunchDock()
    {
        var dock = MakeCard(348, 696, 848, 68);
        Controls.Add(dock);

        var serverBox = MakeTextBoxPanel(_txtServerHome, 14, 16, 286, 36);
        _txtServerHome.PlaceholderText = "服务器地址（可选）";
        dock.Controls.Add(serverBox);

        _lblLaunchStatus.Font = Theme.FontSmall;
        _lblLaunchStatus.ForeColor = Theme.Muted;
        _lblLaunchStatus.AutoEllipsis = true;
        _lblLaunchStatus.TextAlign = ContentAlignment.MiddleLeft;
        _lblLaunchStatus.SetBounds(310, 12, 214, 44);
        _lblLaunchStatus.Text = "准备就绪";
        dock.Controls.Add(_lblLaunchStatus);

        _btnStop = new FlatButton("结束游戏", Theme.Panel2, Color.FromArgb(44, 55, 76), Color.FromArgb(34, 43, 60), Theme.Text)
        {
            Font = Theme.FontUi,
            Enabled = false,
        };
        _btnStop.Bounds = new Rectangle(532, 16, 84, 36);
        _btnStop.Click += async (_, _) => await StopGameAsync();
        dock.Controls.Add(_btnStop);

        _btnLaunch = new FlatButton("启动游戏", Theme.Accent, Color.FromArgb(143, 112, 255), Color.FromArgb(102, 74, 225), Color.White)
        {
            Font = Theme.F(12f, FontStyle.Bold),
            Primary = true,
        };
        _btnLaunch.Bounds = new Rectangle(624, 12, 210, 44);
        _btnLaunch.Click += async (_, _) => await LaunchGameAsync();
        dock.Controls.Add(_btnLaunch);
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
        else if (index == 2)
        {
            RefreshDownloadPage();
            UpdateSkinPreview(CurrentAccount);
        }
        else
        {
            RefreshSettings();
            UpdateSkinPreview(CurrentAccount);
            if (_cmbMirror.IsHandleCreated) _cmbMirror.Refresh();
        }
    }

    // ---------- Home page ----------
    private void BuildHomePage()
    {
        AddPageHeader(_pageHome, "首页", "当前账户 · 游戏环境 · 启动配置与运行日志");

        // 游戏环境卡片
        var cardEnv = MakeCard(8, 64, 832, 146);
        _pageHome.Controls.Add(cardEnv);
        cardEnv.Controls.Add(MakeLabel("游戏环境", Theme.FontSmallBold, Theme.Accent2, 20, 12, 200, 18));
        _lblHomeGameDir.Font = Theme.FontUi;
        _lblHomeGameDir.ForeColor = Theme.Text;
        _lblHomeGameDir.AutoEllipsis = true;
        _lblHomeGameDir.SetBounds(20, 40, 648, 24);
        cardEnv.Controls.Add(_lblHomeGameDir);
        _lblHomeGameStatus.Font = Theme.FontSmall;
        _lblHomeGameStatus.ForeColor = Theme.Muted;
        _lblHomeGameStatus.AutoEllipsis = true;
        _lblHomeGameStatus.SetBounds(20, 68, 648, 58);
        cardEnv.Controls.Add(_lblHomeGameStatus);
        var btnDetect = MakeSmallButton("重新检测", 688, 26, 124, 36);
        btnDetect.Click += (_, _) => { RefreshHome(); LogHome("已重新检测游戏环境"); };
        cardEnv.Controls.Add(btnDetect);
        var btnOpenGame = MakeSmallButton("打开游戏目录", 688, 72, 124, 36);
        btnOpenGame.Click += (_, _) => OpenFolder(_settings.GameDir);
        cardEnv.Controls.Add(btnOpenGame);

        // 当前账户摘要
        var cardAcc = MakeCard(8, 222, 410, 140);
        _pageHome.Controls.Add(cardAcc);
        cardAcc.Controls.Add(MakeLabel("当前账户", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 18, 12, 200, 18));
        _picHomeAvatar.SetBounds(18, 44, 56, 56);
        _picHomeAvatar.SizeMode = PictureBoxSizeMode.Zoom;
        _picHomeAvatar.BackColor = Color.Transparent;
        cardAcc.Controls.Add(_picHomeAvatar);
        _lblHomeName.Font = Theme.F(12f, FontStyle.Bold);
        _lblHomeName.ForeColor = Theme.Text;
        _lblHomeName.AutoEllipsis = true;
        _lblHomeName.SetBounds(86, 40, 306, 24);
        cardAcc.Controls.Add(_lblHomeName);
        _lblHomeKind.Font = Theme.FontSmall;
        _lblHomeKind.ForeColor = Theme.Accent2;
        _lblHomeKind.AutoEllipsis = true;
        _lblHomeKind.SetBounds(88, 62, 306, 18);
        cardAcc.Controls.Add(_lblHomeKind);
        _lblHomeUuid.Font = Theme.FontSmall;
        _lblHomeUuid.ForeColor = Theme.Muted;
        _lblHomeUuid.AutoEllipsis = true;
        _lblHomeUuid.SetBounds(88, 84, 192, 18);
        cardAcc.Controls.Add(_lblHomeUuid);
        var btnManage = MakeSmallButton("账户管理", 288, 88, 106, 30);
        btnManage.Click += (_, _) => ShowPage(1);
        cardAcc.Controls.Add(btnManage);

        // 启动配置摘要
        var cardCfg = MakeCard(430, 222, 410, 140);
        _pageHome.Controls.Add(cardCfg);
        cardCfg.Controls.Add(MakeLabel("启动配置", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 18, 12, 200, 18));
        _lblHomeConfig.Font = Theme.FontSmall;
        _lblHomeConfig.ForeColor = Theme.Muted;
        _lblHomeConfig.AutoEllipsis = true;
        _lblHomeConfig.SetBounds(18, 38, 264, 78);
        cardCfg.Controls.Add(_lblHomeConfig);
        var btnCfg = MakeSmallButton("打开设置", 288, 88, 106, 30);
        btnCfg.Click += (_, _) => ShowPage(3);
        cardCfg.Controls.Add(btnCfg);

        // 运行日志
        var cardLog = MakeCard(8, 374, 832, 220);
        _pageHome.Controls.Add(cardLog);
        cardLog.Controls.Add(MakeLabel("运行日志", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 16, 10, 200, 18));
        var logBox = MakeTextBoxPanel(_logHome, 14, 34, 804, 172);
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

    private void RefreshSideLoginCard()
    {
        var acc = CurrentAccount;
        _picSideAvatar.Image?.Dispose();
        if (acc is null)
        {
            _picSideAvatar.Image = AvatarRenderer.RenderHead(null, 46);
            _lblSideName.Text = "尚未添加账户";
            _lblSideKind.Text = "请选择下方登录方式";
            _lblSideUuid.Text = "UUID：—";
        }
        else if (acc.Kind == AccountKind.Official)
        {
            bool bound = acc.OfficialBound;
            _picSideAvatar.Image = AvatarRenderer.RenderHead(bound ? acc.SkinPath : null, 46);
            _lblSideName.Text = acc.Name;
            _lblSideKind.Text = bound ? "正版账户 · 已绑定正版 ID" : "正版账户 · 官方启动器";
            _lblSideUuid.Text = bound ? "UUID：" + acc.UuidDashed : "账户页绑定正版 ID 获取皮肤";
        }
        else
        {
            _picSideAvatar.Image = AvatarRenderer.RenderHead(acc.SkinPath, 46);
            _lblSideName.Text = acc.Name;
            _lblSideKind.Text = (acc.Kind == AccountKind.Yggdrasil ? "LittleSkin" : acc.KindLabel) + (acc.Slim ? " · Slim" : " · Classic");
            _lblSideUuid.Text = "UUID：" + acc.UuidDashed;
        }
    }

    private void UpdateSkinPreview(Account? acc)
    {
        if (acc is null)
        {
            _skinPreview.SetSkin(null, false);
            _lblPreviewName.Text = "默认皮肤";
            _lblPreviewMeta.Text = "登录后在这里显示你的 Minecraft 皮肤";
            return;
        }
        if (acc.Kind == AccountKind.Official)
        {
            bool bound = acc.OfficialBound;
            _skinPreview.SetSkin(bound ? acc.SkinPath : null, acc.Slim);
            _skinPreview.SetCape(bound ? acc.CapePath : null);
            _lblPreviewName.Text = acc.Name;
            bool officialHasSkin = bound && !string.IsNullOrWhiteSpace(acc.SkinPath) && File.Exists(acc.SkinPath);
            bool officialHasCape = bound && !string.IsNullOrWhiteSpace(acc.CapePath) && File.Exists(acc.CapePath);
            _lblPreviewMeta.Text = bound
                ? "正版账户" + (officialHasSkin ? " · 已加载皮肤" : " · 未获取到皮肤") + (officialHasCape ? " · 披风" : "")
                : "绑定正版 ID 后在这里显示皮肤与披风";
            return;
        }
        _skinPreview.SetSkin(acc.SkinPath, acc.Slim);
        _skinPreview.SetCape(acc.CapePath);
        bool hasSkin = !string.IsNullOrWhiteSpace(acc.SkinPath) && File.Exists(acc.SkinPath);
        bool hasCape = !string.IsNullOrWhiteSpace(acc.CapePath) && File.Exists(acc.CapePath);
        string kind = acc.Kind == AccountKind.Yggdrasil ? "LittleSkin" : acc.KindLabel;
        _lblPreviewName.Text = acc.Name;
        _lblPreviewMeta.Text = kind + (acc.Slim ? " · Slim" : " · Classic") + (hasSkin ? " · 已加载皮肤" : " · 默认皮肤") + (hasCape ? " · 披风" : "");
    }

    private void RefreshHome()
    {
        var acc = CurrentAccount;
        _picHomeAvatar.Image?.Dispose();
        if (acc is null)
        {
            _picHomeAvatar.Image = AvatarRenderer.RenderHead(null, 56);
            _lblHomeName.Text = "尚未添加账户";
            _lblHomeKind.Text = "正版（官方启动器）/ 离线 / LittleSkin";
            _lblHomeUuid.Text = "UUID：—";
        }
        else if (acc.Kind == AccountKind.Official)
        {
            bool bound = acc.OfficialBound;
            _picHomeAvatar.Image = AvatarRenderer.RenderHead(bound ? acc.SkinPath : null, 56);
            _lblHomeName.Text = acc.Name;
            _lblHomeKind.Text = bound ? "正版账户 · 已绑定正版 ID" : acc.KindLabel + " · Microsoft 正版登录";
            _lblHomeUuid.Text = bound ? "UUID：" + acc.UuidDashed : "未绑定正版 ID · 可在账户页绑定";
        }
        else
        {
            _picHomeAvatar.Image = AvatarRenderer.RenderHead(acc.SkinPath, 56);
            _lblHomeName.Text = acc.Name;
            _lblHomeKind.Text = acc.KindLabel + (acc.Slim ? " · Slim" : " · Classic");
            _lblHomeUuid.Text = "UUID：" + acc.UuidDashed;
        }

        RefreshSideLoginCard();
        UpdateSkinPreview(acc);

        string mem = _settings.MemoryLimitMb > 0 ? $"{_settings.MemoryLimitMb} MB" : "不限制";
        string mirror = !_settings.MirrorPreferred
            ? "GitHub 官方直连优先"
            : (_settings.PreferredMirrorIndex == 0
                ? "国内镜像 · 自动测速"
                : "国内镜像 · " + MirrorDisplayName(_settings.PreferredMirrorIndex));
        _lblHomeConfig.Text = $"内存上限：{mem}\n下载渠道：{mirror}\n启动方式：{(acc?.Kind == AccountKind.Official ? "Horizon 官方启动器" : "HMD + 本地认证桥")}";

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
        _btnLaunch.Text = running ? "游戏运行中" : "启动游戏";
        _btnStop.Enabled = running;
    }

    // ---------- Accounts page ----------
    private void BuildAccountsPage()
    {
        AddPageHeader(_pageAccounts, "账户", "正版登录（官方启动器） · 离线登录 · LittleSkin 第三方登录 · 皮肤与 UUID");

        var cardList = MakeCard(8, 64, 294, 356);
        _pageAccounts.Controls.Add(cardList);
        cardList.Controls.Add(MakeLabel("账户列表", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 16, 10, 200, 18));
        var listBox = MakeTextBoxPanel(_lstAccounts, 12, 36, 270, 244);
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

        var lblListHint = new Label
        {
            Text = "在左侧「登录方式」添加新账户",
            Font = Theme.FontSmall,
            ForeColor = Color.FromArgb(105, 120, 144),
            BackColor = Color.Transparent,
            Bounds = new Rectangle(16, 286, 262, 18),
        };
        cardList.Controls.Add(lblListHint);

        var btnDelete = new FlatButton("删除所选账户", Theme.Panel2, Color.FromArgb(48, 32, 40), Color.FromArgb(36, 24, 30), Color.FromArgb(255, 142, 134))
        {
            Font = Theme.FontUi,
        };
        btnDelete.Bounds = new Rectangle(12, 310, 270, 34);
        btnDelete.Click += (_, _) => DeleteSelectedAccount();
        cardList.Controls.Add(btnDelete);

        var cardDetail = MakeCard(314, 64, 526, 356);
        _pageAccounts.Controls.Add(cardDetail);
        _picAccAvatar.SetBounds(20, 20, 96, 96);
        _picAccAvatar.SizeMode = PictureBoxSizeMode.Zoom;
        _picAccAvatar.BackColor = Color.Transparent;
        cardDetail.Controls.Add(_picAccAvatar);
        _lblAccName.Font = Theme.F(15f, FontStyle.Bold);
        _lblAccName.ForeColor = Theme.Text;
        _lblAccName.AutoEllipsis = true;
        _lblAccName.SetBounds(132, 22, 372, 30);
        cardDetail.Controls.Add(_lblAccName);
        _lblAccKind.Font = Theme.FontSmall;
        _lblAccKind.ForeColor = Theme.Accent2;
        _lblAccKind.AutoEllipsis = true;
        _lblAccKind.SetBounds(134, 54, 372, 18);
        cardDetail.Controls.Add(_lblAccKind);
        _lblAccUuid.Font = Theme.FontSmall;
        _lblAccUuid.ForeColor = Theme.Muted;
        _lblAccUuid.AutoEllipsis = true;
        _lblAccUuid.SetBounds(134, 76, 372, 20);
        cardDetail.Controls.Add(_lblAccUuid);
        _lblAccServer.Font = Theme.FontSmall;
        _lblAccServer.ForeColor = Theme.Muted;
        _lblAccServer.AutoEllipsis = true;
        _lblAccServer.SetBounds(134, 98, 372, 18);
        cardDetail.Controls.Add(_lblAccServer);

        _btnAccUse = new FlatButton("设为当前账户", Theme.Accent, Color.FromArgb(143, 112, 255), Color.FromArgb(102, 74, 225), Color.White)
        {
            Font = Theme.FontUi,
        };
        _btnAccUse.Bounds = new Rectangle(20, 124, 114, 34);
        _btnAccUse.Click += (_, _) => UseSelectedAccount();
        cardDetail.Controls.Add(_btnAccUse);
        _btnAccSkin = MakeSmallButton("更换离线皮肤…", 142, 124, 136, 34);
        _btnAccSkin.Click += (_, _) => ChangeOfflineSkin();
        cardDetail.Controls.Add(_btnAccSkin);
        _btnAccCopy = MakeSmallButton("复制 UUID", 286, 124, 98, 34);
        _btnAccCopy.Click += (_, _) =>
        {
            var acc = SelectedAccount;
            if (acc is null) return;
            try { Clipboard.SetText(acc.UuidDashed); _lblSettingsStatus.Text = ""; LogHome("已复制 UUID：" + acc.UuidDashed); } catch { }
        };
        cardDetail.Controls.Add(_btnAccCopy);
        _btnAccOfficial = MakeSmallButton("官方启动器登录", 142, 124, 142, 34);
        _btnAccOfficial.Visible = false;
        _btnAccOfficial.Click += (_, _) => OpenOfficialLauncherForLogin();
        cardDetail.Controls.Add(_btnAccOfficial);
        _btnAccBind = new FlatButton("绑定正版 ID / 获取皮肤", Theme.Accent, Color.FromArgb(143, 112, 255), Color.FromArgb(102, 74, 225), Color.White)
        {
            Font = Theme.FontSmallBold,
        };
        _btnAccBind.Bounds = new Rectangle(292, 124, 214, 34);
        _btnAccBind.Visible = false;
        _btnAccBind.Click += (_, _) => BindOfficialAccount();
        cardDetail.Controls.Add(_btnAccBind);

        _lblAccSkin.Font = Theme.FontSmall;
        _lblAccSkin.ForeColor = Theme.Muted;
        _lblAccSkin.SetBounds(22, 166, 486, 44);
        cardDetail.Controls.Add(_lblAccSkin);

        var note = new Label
        {
            Text = "• 正版：官方启动器完成登录与验证；可绑定正版 ID 获取皮肤 / 披风并在 3D 预览生效\n• 离线：标准离线 UUID + 本地皮肤（支持 64×64 / 64×32）\n• LittleSkin：真实 UUID 与皮肤 / 披风，密码仅本次使用、不保存\n• HMD 不保存 Microsoft 令牌；第三方令牌保存在本机 %APPDATA%\\HMDLauncher\n• 点选左侧列表账户，可在左下 3D 预览查看皮肤与披风",
            Font = Theme.FontSmall,
            ForeColor = Color.FromArgb(110, 124, 146),
            BackColor = Color.Transparent,
            Bounds = new Rectangle(22, 216, 486, 126),
        };
        cardDetail.Controls.Add(note);

        var cardInfo = MakeCard(8, 432, 832, 162);
        _pageAccounts.Controls.Add(cardInfo);
        cardInfo.Controls.Add(MakeLabel("账户与登录说明", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 20, 12, 200, 18));
        cardInfo.Controls.Add(new Label
        {
            Text = "1. 正版：左侧点「正版登录（官方启动器）」→ 在账户页点「绑定正版 ID / 获取皮肤」输入正版游戏名或 UUID → 皮肤与披风立即在 3D 预览生效；启动仍由官方启动器完成登录验证。\n2. 离线：名称 1–16 位（字母/数字/下划线），UUID 与 Java 离线模式一致；可指定 64×64 或 64×32 皮肤。\n3. LittleSkin：默认地址 https://littleskin.cn/api/yggdrasil；首次使用请先完成邮箱验证并创建角色；登录后左侧 3D 预览会显示下载到的皮肤与披风。\n4. 密码只在登录时使用；HMD 不保存 Microsoft 令牌；第三方令牌保存在本机 %APPDATA%\\HMDLauncher，请勿分享配置文件。",
            Font = Theme.FontSmall,
            ForeColor = Theme.Muted,
            BackColor = Color.Transparent,
            Bounds = new Rectangle(20, 38, 796, 114),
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
        UpdateSkinPreview(acc ?? CurrentAccount);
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
            _btnAccBind.Visible = false;
            return;
        }
        bool official = acc.Kind == AccountKind.Official;
        _picAccAvatar.Image?.Dispose();
        _picAccAvatar.Image = AvatarRenderer.RenderHead(acc.SkinPath, 104);
        _lblAccName.Text = acc.Name;
        bool current = acc.Id == CurrentAccount?.Id;
        if (official)
        {
            bool bound = acc.OfficialBound;
            bool hasSkin = bound && !string.IsNullOrWhiteSpace(acc.SkinPath) && File.Exists(acc.SkinPath);
            bool hasCape = bound && !string.IsNullOrWhiteSpace(acc.CapePath) && File.Exists(acc.CapePath);
            string? exe = OfficialLauncherLocator.Find(_settings);
            _lblAccKind.Text = (bound ? "正版账户 · 已绑定正版 ID" : "正版账户 · 尚未绑定正版 ID") +
                               (current ? " · 当前使用" : "");
            _lblAccUuid.Text = bound ? "UUID：" + acc.UuidDashed : "UUID：未绑定（输入正版 ID 获取皮肤与披风）";
            _lblAccServer.Text = "Microsoft 登录由官方启动器完成 · HMD 不保存令牌";
            _lblAccSkin.Text = (bound
                    ? $"皮肤：{(hasSkin ? "已加载" : "未获取到")} · 披风：{(hasCape ? "已加载" : "未设置")} · 3D 预览已同步"
                    : "绑定正版账号 ID 后可获取皮肤与披风，并在左下 3D 预览中生效") +
                "\n" + (exe is not null ? "官方启动器：已检测到" : "官方启动器：未找到（请先在下载安装页安装）");
            _btnAccUse.Enabled = !current;
            _btnAccSkin.Visible = false;
            _btnAccSkin.Enabled = false;
            _btnAccCopy.Visible = false;
            _btnAccCopy.Enabled = false;
            _btnAccOfficial.Visible = true;
            _btnAccOfficial.Enabled = true;
            _btnAccBind.Visible = true;
            _btnAccBind.Enabled = true;
            _btnAccBind.Text = bound ? "重新绑定 / 刷新皮肤披风" : "绑定正版 ID / 获取皮肤";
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
        _btnAccBind.Visible = false;
    }

    private void DrawAccountItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _accounts.Count) return;
        var acc = _accounts[e.Index];
        bool selected = (e.State & DrawItemState.Selected) != 0;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float k = UiScale.Scale;
        var rect = new RectangleF(e.Bounds.X + 2 * k, e.Bounds.Y + 2 * k, e.Bounds.Width - 4 * k, e.Bounds.Height - 4 * k);
        using (var path = Theme.RoundRect(rect, UiScale.SF(10f)))
        using (var fill = new SolidBrush(selected ? Color.FromArgb(52, 124, 92, 255) : Theme.Panel2))
            g.FillPath(fill, path);
        if (selected)
        {
            using var pen = new Pen(Color.FromArgb(140, Theme.Accent), 1f);
            using var path = Theme.RoundRect(rect, UiScale.SF(10f));
            g.DrawPath(pen, path);
        }
        bool current = acc.Id == CurrentAccount?.Id;
        using (var nameFont = Theme.F(10f, FontStyle.Bold))
        using (var nb = new SolidBrush(Theme.Text))
            g.DrawString(acc.Name, nameFont, nb, rect.X + UiScale.SF(12f), rect.Y + UiScale.SF(8f));
        Color kindColor = acc.Kind switch
        {
            AccountKind.Offline => Theme.Accent2,
            AccountKind.Yggdrasil => Theme.Success,
            _ => Color.FromArgb(255, 193, 94),
        };
        using (var sb = new SolidBrush(kindColor))
            g.DrawString(acc.KindLabel + (current ? " · 当前" : ""), Theme.FontSmall, sb, rect.X + UiScale.SF(12f), rect.Y + UiScale.SF(29f));
        if (current)
        {
            using var db = new SolidBrush(Theme.Success);
            g.FillEllipse(db, rect.Right - UiScale.SF(22f), rect.Y + UiScale.SF(12f), UiScale.SF(8f), UiScale.SF(8f));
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
        LogHome("已选择正版账户：Microsoft 登录由 Horizon 官方启动器完成；可在「账户与皮肤」页绑定正版 ID 获取皮肤与披风；HMD 不读取、不保存令牌");

        string? exe = OfficialLauncherLocator.Find(_settings);
        if (exe is null)
        {
            MessageBox.Show(this,
                "已添加「正版账户（官方启动器）」。\n\n但还没有找到 Horizon 官方启动器（horizon-launcher.exe）。请先在「下载安装」页安装官方启动器，或手动运行一次官方启动器并完成 Microsoft 登录。\n\n登录完成后回到 HMD，保持选择该正版账户并点击右下角「启动游戏」；在「账户与皮肤」页可绑定正版账号 ID 获取皮肤与披风并用于 3D 预览。",
                "正版登录（官方启动器）", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (isNew)
        {
            var r = MessageBox.Show(this,
                "正版登录由 Horizon 官方启动器完成，HMD 不读取、不保存你的 Microsoft 令牌。\n\n现在打开官方启动器完成 Microsoft 登录吗？\n登录成功后回到 HMD，可在「账户与皮肤」页绑定正版账号 ID 获取皮肤与披风，再点击右下角「启动游戏」由官方启动器完成正版验证并启动。",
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

    private void BindOfficialAccount()
    {
        var acc = SelectedAccount;
        if (acc is null || acc.Kind != AccountKind.Official)
            acc = _accounts.FirstOrDefault(a => a.Kind == AccountKind.Official);
        if (acc is null)
        {
            MessageBox.Show(this, "请先点击左侧「正版登录（官方启动器）」添加正版账户。", "绑定正版账号 ID",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        string? initial = acc.OfficialBound ? acc.UuidDashed : "";
        using var dlg = new OfficialBindDialog(initial);
        if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Result is null) return;
        var r = dlg.Result;
        acc.Name = r.Name;
        acc.Uuid = r.Uuid;
        acc.SkinPath = r.SkinPath;
        acc.CapePath = r.CapePath;
        acc.Slim = r.Slim;
        acc.UpdatedAt = DateTime.Now;
        _settings.SelectedAccountId = acc.Id;
        SaveAll();
        RefreshAccounts();
        RefreshHome();
        bool hasSkin = !string.IsNullOrWhiteSpace(acc.SkinPath) && File.Exists(acc.SkinPath);
        bool hasCape = !string.IsNullOrWhiteSpace(acc.CapePath) && File.Exists(acc.CapePath);
        LogHome($"已绑定正版账号 ID：{acc.Name} · UUID {acc.UuidDashed} · 皮肤{(hasSkin ? "已加载" : "未获取")} · 披风{(hasCape ? "已加载" : "未设置")} · 3D 预览已同步");
        _lblSettingsStatus.Text = "";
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
        var cardDl = MakeCard(8, 56, 832, 146);
        _pageSettings.Controls.Add(cardDl);
        cardDl.Controls.Add(MakeLabel("下载渠道（国内镜像）", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 18, 10, 300, 18));
        _chkMirrorSettings.Text = "优先使用国内镜像下载";
        _chkMirrorSettings.SetBounds(18, 38, 260, 28);
        _chkMirrorSettings.CheckedChanged += (_, _) =>
        {
            _settings.MirrorPreferred = _chkMirrorSettings.Checked;
            SyncMirrorUi();
            SaveSettingsQuiet();
        };
        cardDl.Controls.Add(_chkMirrorSettings);

        cardDl.Controls.Add(MakeLabel("国内镜像线路", Theme.FontSmall, Theme.Muted, 304, 36, 128, 18));
        _cmbMirror.AddItems(
            "自动测速（推荐）",
            "gh-proxy.com",
            "ghproxy.net",
            "gh.bravetimes.cn",
            "v4.gh-proxy.org");
        _cmbMirror.SetBounds(304, 58, 204, 32);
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

        _btnTestSettings = MakeSmallButton("测试下载延迟", 524, 54, 138, 36);
        _btnTestSettings.Click += async (_, _) => await TestMirrorFromSettingsAsync();
        cardDl.Controls.Add(_btnTestSettings);

        _lblMirrorResult.Font = Theme.FontSmall;
        _lblMirrorResult.ForeColor = Theme.Muted;
        _lblMirrorResult.SetBounds(18, 96, 796, 42);
        _lblMirrorResult.AutoEllipsis = true;
        cardDl.Controls.Add(_lblMirrorResult);

        // Memory card
        var cardMem = MakeCard(8, 212, 832, 184);
        _pageSettings.Controls.Add(cardMem);
        cardMem.Controls.Add(MakeLabel("游戏内存分配", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 18, 10, 300, 18));
        _chkMemLimit.Text = "限制游戏进程内存上限";
        _chkMemLimit.SetBounds(18, 36, 260, 28);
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
        _trackMem.SetBounds(18, 72, 520, 44);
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

        _lblMemValue.Font = Theme.F(12f, FontStyle.Bold);
        _lblMemValue.ForeColor = Theme.Accent2;
        _lblMemValue.SetBounds(552, 78, 250, 30);
        cardMem.Controls.Add(_lblMemValue);
        cardMem.Controls.Add(new Label
        {
            Text = "通过 Windows 作业对象限制 horizon-client.exe 提交内存（非预分配）；数值过小可能崩溃，关闭表示不限制。\n只对通过 HMD 启动的游戏生效；正版模式下覆盖官方启动器及其启动的游戏进程。",
            Font = Theme.FontSmall,
            ForeColor = Color.FromArgb(110, 124, 146),
            BackColor = Color.Transparent,
            Bounds = new Rectangle(18, 132, 796, 44),
        });

        // Game directory card
        var cardDir = MakeCard(8, 402, 832, 124);
        _pageSettings.Controls.Add(cardDir);
        cardDir.Controls.Add(MakeLabel("游戏目录", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 18, 10, 300, 18));
        var dirBox = MakeTextBoxPanel(_txtGameDir, 18, 40, 548, 36);
        _txtGameDir.PlaceholderText = @"例如 F:\rustmc\game";
        cardDir.Controls.Add(dirBox);
        var btnBrowse = MakeSmallButton("浏览…", 570, 40, 88, 36);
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
        var btnAutoDetect = MakeSmallButton("自动检测", 662, 40, 150, 36);
        btnAutoDetect.Click += (_, _) =>
        {
            _txtGameDir.Text = AppStore.AutoDetectGameDir(_settings.InstallRoot);
            LogHome("自动检测游戏目录：" + _txtGameDir.Text);
        };
        cardDir.Controls.Add(btnAutoDetect);
        cardDir.Controls.Add(new Label
        {
            Text = "目录含 saves、logs；HMD 会自动查找 launcher\\versions 与 %APPDATA%\\horizon-launcher。",
            Font = Theme.FontSmall,
            ForeColor = Color.FromArgb(110, 124, 146),
            BackColor = Color.Transparent,
            Bounds = new Rectangle(18, 84, 796, 34),
        });

        var btnSave = new FlatButton("保存设置", Theme.Accent, Color.FromArgb(143, 112, 255), Color.FromArgb(102, 74, 225), Color.White)
        {
            Font = Theme.FontButton,
            Primary = true,
        };
        btnSave.Bounds = new Rectangle(690, 534, 150, 42);
        btnSave.Click += (_, _) => SaveSettingsFromUi(showMessage: true);
        _pageSettings.Controls.Add(btnSave);

        var btnOpenCfg = MakeSmallButton("打开配置目录", 8, 536, 154, 38);
        btnOpenCfg.Click += (_, _) => OpenFolder(AppStore.DataDir);
        _pageSettings.Controls.Add(btnOpenCfg);

        _lblSettingsStatus.Font = Theme.FontSmall;
        _lblSettingsStatus.ForeColor = Theme.Success;
        _lblSettingsStatus.SetBounds(178, 542, 496, 24);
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
            MessageBox.Show(this, "还没有账户。请先在左侧「登录方式」点「正版登录（官方启动器）」，或添加离线账户 / LittleSkin 第三方账户。",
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
                        LogHome("提示：正版模式由 Horizon 官方启动器完成登录校验。若日志提示未登录或未拥有游戏，请在左侧「登录方式」选择正版账户后点「打开官方启动器登录…」完成 Microsoft 正版登录，再点击右下角「启动游戏」。");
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
        if (_running || _modDownloading || _histDownloading)
        {
            var r = MessageBox.Show(this, "下载仍在进行中，确定要退出吗？", "HMD Launcher",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (r != DialogResult.Yes)
            {
                e.Cancel = true;
                return;
            }
            try { _cts?.Cancel(); } catch { }
            try { _modDownloadCts?.Cancel(); } catch { }
            try { _histDownloadCts?.Cancel(); } catch { }
        }
        try { _modLoadCts?.Cancel(); } catch { }
        try { _histLoadCts?.Cancel(); } catch { }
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

    private static void AddPageHeader(Panel page, string title, string subtitle, int rightReserve = 0)
    {
        page.Controls.Add(new Label
        {
            Text = title,
            Font = Theme.F(16f, FontStyle.Bold),
            ForeColor = Theme.Text,
            BackColor = Color.Transparent,
            AutoSize = true,
            Location = new Point(22, 0),
        });
        // 固定宽度 + 单行省略：标题下方说明文字再长也不会盖住右侧按钮 / 页签
        int subWidth = Math.Max(160, Math.Max(page.ClientSize.Width, 848) - 24 - 10 - rightReserve);
        page.Controls.Add(new Label
        {
            Text = subtitle,
            Font = Theme.FontSmall,
            ForeColor = Theme.Muted,
            BackColor = Color.Transparent,
            AutoSize = false,
            AutoEllipsis = true,
            Bounds = new Rectangle(24, 33, subWidth, 22),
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

    private static Bitmap? LoadBrandBitmap()
    {
        try
        {
            // 直接读取 PNG 资源，避免部分环境下 GDI+ 解析 PNG 压缩 ICO 失败而回退成旧版占位图标
            using var stream = typeof(MainForm).Assembly.GetManifestResourceStream("HMDLauncher.app.png");
            if (stream is not null)
            {
                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                ms.Position = 0;
                using var img = new Bitmap(ms);
                return new Bitmap(img);
            }
        }
        catch { }
        try
        {
            using var stream = typeof(MainForm).Assembly.GetManifestResourceStream("HMDLauncher.app.ico");
            if (stream is not null)
            {
                using var icon = new Icon(stream, new Size(256, 256));
                return icon.ToBitmap();
            }
        }
        catch { }
        return null;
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

internal sealed class TopNavButton : Control
{
    private readonly string _title;
    private bool _hover;
    private bool _selected;

    public bool Selected
    {
        get => _selected;
        set { if (_selected != value) { _selected = value; Invalidate(); } }
    }

    public TopNavButton(string title)
    {
        _title = title;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Color.FromArgb(10, 14, 22);
        TabStop = false;
        Cursor = Cursors.Hand;
        MouseEnter += (_, _) => { _hover = true; Invalidate(); };
        MouseLeave += (_, _) => { _hover = false; Invalidate(); };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        // 顶栏是横向渐变：按按钮中心位置取近似底色，避免出现一块块平色矩形
        float bgT = Parent is null ? 0f : (Left + Width / 2f) / Math.Max(1f, Parent.Width);
        g.Clear(Theme.Blend(Color.FromArgb(10, 14, 22), Color.FromArgb(15, 20, 33), bgT));
        var rect = new RectangleF(0.5f, 1.5f, Width - 1.5f, Height - 3f);
        using (var path = Theme.RoundRect(rect, UiScale.SF(11f)))
        {
            if (Selected)
            {
                using var brush = new LinearGradientBrush(rect,
                    Color.FromArgb(62, 124, 92, 255), Color.FromArgb(24, 34, 211, 238), LinearGradientMode.Horizontal);
                g.FillPath(brush, path);
                using var pen = new Pen(Color.FromArgb(94, 156, 138, 255), 1f);
                g.DrawPath(pen, path);
            }
            else if (_hover)
            {
                using var brush = new SolidBrush(Color.FromArgb(28, 38, 50, 72));
                g.FillPath(brush, path);
            }
        }

        using var f = Theme.F(10f, FontStyle.Bold);
        using var b = new SolidBrush(Selected ? Color.White : (_hover ? Theme.Text : Color.FromArgb(178, 192, 212)));
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(_title, f, b, new RectangleF(0, 0, Width, Height - 3), sf);

        if (Selected)
        {
            using var bar = new SolidBrush(Theme.Accent2);
            using var barPath = Theme.RoundRect(new RectangleF(Width / 2f - 10f, Height - 5.5f, 20f, 2.5f), 1.4f);
            g.FillPath(bar, barPath);
        }
    }
}

internal static class AvatarRenderer
{
    /// <summary>Renders the 8×8 face (with hat layer) of a 64×64 / 64×32 skin, or a default gradient avatar.</summary>
    public static Bitmap RenderHead(string? skinPath, int size)
    {
        size = Math.Max(8, UiScale.S(size));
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
        using (var f = new Font(Theme.UiFamily, size * 0.34f, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            g.DrawString("?", f, b, new RectangleF(0, 0, size, size), sf);
        return bmp;
    }
}
