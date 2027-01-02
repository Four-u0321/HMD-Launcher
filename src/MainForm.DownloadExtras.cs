using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Windows.Forms;

namespace HMDLauncher;

internal sealed partial class MainForm
{
    // ---------- 下载安装子页签 ----------
    private readonly Panel _dlInstallHost = new();
    private readonly Panel _dlModPanel = new();
    private readonly Panel _dlHistPanel = new();
    private readonly SubTabButton[] _dlSubTabs = new SubTabButton[3];
    private int _dlTabIndex = -1;

    // ---------- hmod 搜索下载 ----------
    private readonly TextBox _txtModSearch = new();
    private readonly FlatSelect _cmbModSort = new();
    private readonly FlatToggle _chkModCompatible = new();
    private FlatButton _btnModRefresh = null!;
    private readonly DoubleBufferedListBox _lstMods = new();
    private readonly Label _lblModCount = new();
    private readonly CardPanel _modEmptyCard = new();
    private readonly Label _lblModEmpty = new();
    private readonly Label _lblModName = new();
    private readonly Label _lblModSub = new();
    private readonly Label _lblModSummary = new();
    private readonly Label _lblModMeta = new();
    private readonly Label _lblModVerLabel = new();
    private readonly FlatSelect _cmbModVersion = new();
    private readonly Label _lblModVerInfo = new();
    private FlatButton _btnModInstall = null!;
    private readonly Label _lblModStatus = new();
    private readonly Label _lblModStats = new();
    private readonly FlatProgressBar _modProgress = new();
    private FlatButton _btnModAction = null!;
    private readonly Font _modIconFont = Theme.F(13f, FontStyle.Bold);
    private readonly Font _modBadgeFont = Theme.F(7.5f, FontStyle.Bold);

    private List<ModProject> _modProjects = new();
    private List<ModProject> _modFiltered = new();
    private ModProject? _selectedMod;
    private bool _modLoaded;
    private bool _modLoading;
    private bool _modDownloading;
    private bool _syncingMod;
    private bool _syncingModVersion;
    private CancellationTokenSource? _modLoadCts;
    private CancellationTokenSource? _modDownloadCts;

    // ---------- 往期版本下载 ----------
    private readonly FlatSelect _cmbHistType = new();
    private readonly TextBox _txtHistFilter = new();
    private readonly Label _lblHistCount = new();
    private FlatButton _btnHistRefresh = null!;
    private readonly DoubleBufferedListBox _lstHist = new();
    private readonly CardPanel _histEmptyCard = new();
    private readonly Label _lblHistEmpty = new();
    private readonly Label _lblHistSel = new();
    private readonly Label _lblHistDetail = new();
    private readonly TextBox _txtHistDir = new();
    private FlatButton _btnHistBrowse = null!;
    private FlatButton _btnHistOpenDir = null!;
    private readonly FlatProgressBar _histProgress = new();
    private readonly Label _lblHistStatus = new();
    private readonly Label _lblHistStats = new();
    private FlatButton _btnHistAction = null!;

    private List<HorizonReleaseItem> _histAll = new();
    private List<HorizonReleaseItem> _histFiltered = new();
    private HorizonReleaseItem? _selectedHist;
    private bool _histLoaded;
    private bool _histLoading;
    private bool _histDownloading;
    private bool _syncingHist;
    private CancellationTokenSource? _histLoadCts;
    private CancellationTokenSource? _histDownloadCts;

    private void BuildDownloadTabBar(Panel page)
    {
        // 与 Android / macOS 端一致：页签放在标题下方的独立卡片行，不再挤在页头右侧
        var bar = MakeCard(8, 50, 832, 44);
        page.Controls.Add(bar);
        string[] titles = { "Horizon 启动器", "hmod 搜索下载", "往期版本下载" };
        int[] xs = { 10, 154, 318 };
        int[] ws = { 136, 156, 140 };
        for (int i = 0; i < titles.Length; i++)
        {
            var tab = new SubTabButton(titles[i]) { Bounds = new Rectangle(xs[i], 5, ws[i], 34) };
            int idx = i;
            tab.Click += (_, _) => ShowDownloadTab(idx);
            bar.Controls.Add(tab);
            _dlSubTabs[i] = tab;
        }
    }

    private void ShowDownloadTab(int index)
    {
        index = Math.Clamp(index, 0, 2);
        _dlTabIndex = index;
        for (int i = 0; i < _dlSubTabs.Length; i++)
            if (_dlSubTabs[i] is not null) _dlSubTabs[i].Selected = i == index;
        _dlInstallHost.Visible = index == 0;
        _dlModPanel.Visible = index == 1;
        _dlHistPanel.Visible = index == 2;
        if (index == 1) _ = EnsureModCatalogAsync(false);
        else if (index == 2) _ = EnsureHistoryAsync(false);
    }

    // ================= hmod 搜索下载 =================

    private void BuildModPanel(Panel panel)
    {
        // 搜索栏
        var cardSearch = MakeCard(8, 0, 832, 48);
        panel.Controls.Add(cardSearch);

        var searchBox = MakeTextBoxPanel(_txtModSearch, 14, 7, 340, 34);
        _txtModSearch.PlaceholderText = "搜索 hmod 名称、ID、简介或作者…";
        _txtModSearch.TextChanged += (_, _) => ApplyModFilter();
        cardSearch.Controls.Add(searchBox);

        _cmbModSort.AddItems("按下载量", "按名称", "按最近更新");
        _cmbModSort.Font = Theme.FontUi;
        _cmbModSort.SetBounds(362, 8, 134, 32);
        _cmbModSort.SelectedIndex = 0;
        _cmbModSort.SelectedIndexChanged += (_, _) => ApplyModFilter();
        cardSearch.Controls.Add(_cmbModSort);

        _chkModCompatible.Text = $"仅兼容 {_gameVersion}";
        _chkModCompatible.Font = Theme.FontSmall;
        _chkModCompatible.SetBounds(506, 10, 176, 30);
        _chkModCompatible.Checked = true;
        _chkModCompatible.CheckedChanged += (_, _) => ApplyModFilter();
        cardSearch.Controls.Add(_chkModCompatible);

        _btnModRefresh = MakeSmallButton("刷新目录", 694, 7, 124, 34);
        _btnModRefresh.Click += async (_, _) => await EnsureModCatalogAsync(true);
        cardSearch.Controls.Add(_btnModRefresh);

        // 左侧列表
        var cardList = MakeCard(8, 56, 512, 384);
        panel.Controls.Add(cardList);
        cardList.Controls.Add(MakeLabel("hmod 目录", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 16, 8, 140, 18));
        _lblModCount.Font = Theme.FontSmall;
        _lblModCount.BackColor = Color.Transparent;
        _lblModCount.ForeColor = Theme.Muted;
        _lblModCount.TextAlign = ContentAlignment.MiddleRight;
        _lblModCount.SetBounds(250, 8, 246, 18);
        _lblModCount.Text = "尚未加载";
        cardList.Controls.Add(_lblModCount);

        _lstMods.DrawMode = DrawMode.OwnerDrawFixed;
        _lstMods.ItemHeight = 60;
        _lstMods.BorderStyle = BorderStyle.None;
        _lstMods.BackColor = Theme.Input;
        _lstMods.ForeColor = Theme.Text;
        _lstMods.Font = Theme.FontUi;
        _lstMods.IntegralHeight = false;
        _lstMods.SetBounds(12, 30, 488, 344);
        _lstMods.DrawItem += ModList_DrawItem;
        _lstMods.SelectedIndexChanged += ModList_SelectedIndexChanged;
        cardList.Controls.Add(_lstMods);

        _modEmptyCard.Bounds = new Rectangle(12, 30, 488, 344);
        _modEmptyCard.Radius = 10;
        _modEmptyCard.Fill = Theme.Input;
        _modEmptyCard.Stroke = Theme.Border;
        _lblModEmpty.Dock = DockStyle.Fill;
        _lblModEmpty.TextAlign = ContentAlignment.MiddleCenter;
        _lblModEmpty.Font = Theme.FontUi;
        _lblModEmpty.ForeColor = Theme.Muted;
        _lblModEmpty.BackColor = Color.Transparent;
        _lblModEmpty.Text = "正在加载 hmod 目录…";
        _modEmptyCard.Controls.Add(_lblModEmpty);
        cardList.Controls.Add(_modEmptyCard);
        _modEmptyCard.Visible = true;

        // 右侧详情
        var cardDetail = MakeCard(528, 56, 312, 384);
        panel.Controls.Add(cardDetail);

        _lblModName.Font = Theme.F(10.5f, FontStyle.Bold);
        _lblModName.BackColor = Color.Transparent;
        _lblModName.ForeColor = Theme.Text;
        _lblModName.AutoEllipsis = true;
        _lblModName.SetBounds(12, 10, 288, 24);
        _lblModName.Text = "选择左侧的 hmod";
        cardDetail.Controls.Add(_lblModName);

        _lblModSub.Font = Theme.FontSmall;
        _lblModSub.BackColor = Color.Transparent;
        _lblModSub.ForeColor = Theme.Accent2;
        _lblModSub.AutoEllipsis = true;
        _lblModSub.SetBounds(12, 36, 288, 18);
        cardDetail.Controls.Add(_lblModSub);

        _lblModSummary.Font = Theme.FontSmall;
        _lblModSummary.BackColor = Color.Transparent;
        _lblModSummary.ForeColor = Color.FromArgb(176, 189, 208);
        _lblModSummary.AutoEllipsis = true;
        _lblModSummary.SetBounds(12, 58, 288, 62);
        _lblModSummary.Text = "搜索并选择一个 hmod，这里会显示简介、分类、兼容版本与下载选项。";
        cardDetail.Controls.Add(_lblModSummary);

        _lblModMeta.Font = Theme.FontSmall;
        _lblModMeta.BackColor = Color.Transparent;
        _lblModMeta.ForeColor = Theme.Muted;
        _lblModMeta.AutoEllipsis = true;
        _lblModMeta.SetBounds(12, 128, 288, 58);
        cardDetail.Controls.Add(_lblModMeta);

        _lblModVerLabel.Font = Theme.FontSmallBold;
        _lblModVerLabel.BackColor = Color.Transparent;
        _lblModVerLabel.ForeColor = Color.FromArgb(154, 166, 186);
        _lblModVerLabel.SetBounds(12, 192, 288, 18);
        _lblModVerLabel.Text = "选择版本";
        cardDetail.Controls.Add(_lblModVerLabel);

        _cmbModVersion.Font = Theme.FontUi;
        _cmbModVersion.SetBounds(12, 214, 288, 32);
        _cmbModVersion.SelectedIndexChanged += (_, _) =>
        {
            if (!_syncingModVersion) UpdateModVersionDetail();
        };
        cardDetail.Controls.Add(_cmbModVersion);

        _lblModVerInfo.Font = Theme.FontSmall;
        _lblModVerInfo.BackColor = Color.Transparent;
        _lblModVerInfo.ForeColor = Theme.Muted;
        _lblModVerInfo.SetBounds(12, 252, 288, 48);
        _lblModVerInfo.Text = "选择版本后可查看兼容性与文件大小。";
        cardDetail.Controls.Add(_lblModVerInfo);

        _btnModInstall = new FlatButton("下载并安装到游戏目录", Theme.Accent, Color.FromArgb(143, 112, 255), Color.FromArgb(102, 74, 225), Color.White)
        {
            Font = Theme.FontButton,
            Primary = true,
            Enabled = false,
        };
        _btnModInstall.Bounds = new Rectangle(12, 332, 288, 42);
        _btnModInstall.Click += async (_, _) => await InstallSelectedModAsync();
        cardDetail.Controls.Add(_btnModInstall);

        // 底部状态栏（文字限制在按钮左侧，不再被按钮遮挡）
        var cardStatus = MakeCard(8, 448, 832, 52);
        panel.Controls.Add(cardStatus);
        _lblModStatus.Font = Theme.FontUi;
        _lblModStatus.BackColor = Color.Transparent;
        _lblModStatus.ForeColor = Theme.Text;
        _lblModStatus.AutoEllipsis = true;
        _lblModStatus.SetBounds(14, 2, 654, 20);
        _lblModStatus.Text = "选择 hmod 并下载后会自动保存到游戏目录、校验 SHA-256 并启用。";
        cardStatus.Controls.Add(_lblModStatus);
        _lblModStats.Font = Theme.FontSmall;
        _lblModStats.BackColor = Color.Transparent;
        _lblModStats.ForeColor = Theme.Muted;
        _lblModStats.AutoEllipsis = true;
        _lblModStats.SetBounds(14, 21, 654, 17);
        cardStatus.Controls.Add(_lblModStats);
        _modProgress.Bounds = new Rectangle(14, 40, 654, 8);
        _modProgress.BackColor = Theme.Panel;
        cardStatus.Controls.Add(_modProgress);
        _btnModAction = MakeSmallButton("打开游戏目录", 682, 7, 136, 38);
        _btnModAction.Click += OnModActionClick;
        cardStatus.Controls.Add(_btnModAction);
    }

    private async Task EnsureModCatalogAsync(bool force)
    {
        if (_modLoading) return;
        if (_modLoaded && !force) return;
        _modLoading = true;
        _modLoadCts?.Dispose();
        _modLoadCts = new CancellationTokenSource();
        var ct = _modLoadCts.Token;

        _lblModStatus.ForeColor = Theme.Text;
        _lblModStatus.Text = "正在加载 Horizon 官方 hmod 目录…";
        _lblModStats.Text = "首次约 10–20 秒（约 7 MB），之后 6 小时内直接读本地缓存";
        _lblModEmpty.Text = "正在读取 Horizon 官方 hmod 注册表…\n首次加载约 10–20 秒，请稍候";
        _modEmptyCard.Visible = true;
        _modEmptyCard.BringToFront();
        UpdateModBusyUi();
        try
        {
            var progress = new Progress<double>(frac =>
            {
                if (!_modLoading) return;
                double pct = Math.Clamp(frac, 0, 1) * 100;
                _lblModEmpty.Text = frac < 0.05
                    ? "正在读取 Horizon 官方 hmod 注册表…\n首次加载约 10–20 秒，请稍候"
                    : $"正在下载 hmod 目录索引… {pct:0}%\n首次加载约 10–20 秒，请稍候";
                _lblModStats.Text = $"目录索引下载中 {pct:0}%（约 7 MB，加载后缓存 6 小时）";
            });
            Action<string> log = msg => PostToUi(() =>
            {
                if (_modLoading) _lblModStatus.Text = msg;
            });
            var result = await ModCatalog.LoadAsync(force, progress, log, ct);
            _modProjects = result.Snapshot.Projects;
            _modLoaded = true;
            _lblModStatus.ForeColor = result.Warning is not null ? Theme.Warn : Theme.Muted;
            _lblModStatus.Text = result.Warning ?? (result.FromCache
                ? $"已加载 {_modProjects.Count} 个 hmod（本地缓存，点「刷新目录」可在线更新）"
                : $"已加载 {_modProjects.Count} 个 hmod（Horizon 官方目录已更新）");
            _lblModStats.Text = "下载时自动优先使用国内镜像，完成后校验 SHA-256";
            _modProgress.Value = 100;
            _modEmptyCard.Visible = false;
            ApplyModFilter();
        }
        catch (OperationCanceledException)
        {
            _lblModStatus.ForeColor = Theme.Muted;
            _lblModStatus.Text = "已取消加载 hmod 目录";
        }
        catch (Exception ex)
        {
            _modLoaded = false;
            _lblModStatus.ForeColor = Theme.Danger;
            _lblModStatus.Text = "hmod 目录加载失败：" + DownloadEngine.ShortError(ex);
            _lblModStats.Text = "请检查网络后点击右上角「刷新目录」重试";
            _lblModEmpty.Text = "hmod 目录加载失败\n请点击右上角「刷新目录」重试";
            _modEmptyCard.Visible = true;
            _modEmptyCard.BringToFront();
        }
        finally
        {
            _modLoading = false;
            _modLoadCts?.Dispose();
            _modLoadCts = null;
            UpdateModBusyUi();
        }
    }

    private void ApplyModFilter()
    {
        if (!_modLoaded) return;

        IEnumerable<ModProject> query = _modProjects;
        if (_chkModCompatible.Checked)
            query = query.Where(p => p.Supports(_gameVersion));

        string term = _txtModSearch.Text.Trim();
        if (term.Length > 0)
        {
            string[] tokens = term.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            query = query.Where(p =>
            {
                string hay = p.Name + "\n" + p.Id + "\n" + p.Summary + "\n" + p.License + "\n" +
                             string.Join(" ", p.Authors) + "\n" + string.Join(" ", p.Categories) + "\n" + string.Join(" ", p.Tags);
                return tokens.All(t => hay.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0);
            });
        }

        query = _cmbModSort.SelectedIndex switch
        {
            1 => query.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase),
            2 => query.OrderByDescending(p => p.LatestPublished, StringComparer.Ordinal).ThenByDescending(p => p.Downloads),
            _ => query.OrderByDescending(p => p.Downloads).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase),
        };
        _modFiltered = query.ToList();

        string keepId = _selectedMod?.Id ?? "";
        _syncingMod = true;
        _lstMods.BeginUpdate();
        _lstMods.Items.Clear();
        foreach (var p in _modFiltered) _lstMods.Items.Add(p.Name);
        _lstMods.EndUpdate();

        int sel = _modFiltered.FindIndex(p => p.Id == keepId);
        if (sel < 0 && _modFiltered.Count > 0) sel = 0;
        if (sel >= 0) _lstMods.SelectedIndex = sel;
        _lstMods.TopIndex = 0;
        _syncingMod = false;

        _lblModCount.Text = $"共 {_modProjects.Count} 个 · 当前显示 {_modFiltered.Count} 个";
        if (_modFiltered.Count == 0)
        {
            ShowModDetail(null);
            _lblModEmpty.Text = _modProjects.Count == 0
                ? "hmod 目录里没有可用的 Mod"
                : (_chkModCompatible.Checked
                    ? $"没有兼容 MC {_gameVersion} 的 hmod\n关闭「仅兼容 {_gameVersion}」可查看全部 {_modProjects.Count} 个"
                    : "没有匹配的 hmod\n换个关键词试试");
            _modEmptyCard.Visible = true;
            _modEmptyCard.BringToFront();
        }
        else
        {
            _modEmptyCard.Visible = false;
            ShowModDetail(_modFiltered[sel]);
        }
        UpdateModBusyUi();
    }

    private void ModList_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_syncingMod) return;
        int i = _lstMods.SelectedIndex;
        if (i >= 0 && i < _modFiltered.Count) ShowModDetail(_modFiltered[i]);
        else ShowModDetail(null);
        UpdateModBusyUi();
    }

    private void ShowModDetail(ModProject? p)
    {
        _selectedMod = p;
        _syncingModVersion = true;
        if (p is null)
        {
            _cmbModVersion.Clear();
            _syncingModVersion = false;
            _lblModName.Text = "选择左侧的 hmod";
            _lblModSub.Text = "";
            _lblModSummary.Text = "搜索并选择一个 hmod，这里会显示简介、分类、兼容版本与下载选项。";
            _lblModMeta.Text = "";
            _lblModVerInfo.ForeColor = Theme.Muted;
            _lblModVerInfo.Text = "选择版本后可查看兼容性与文件大小。";
            _btnModInstall.Enabled = false;
            return;
        }

        _lblModName.Text = p.Name;
        _lblModSub.Text = $"{p.Id} · {p.KindLabel}" + (string.IsNullOrEmpty(p.License) ? "" : $" · {p.License}");
        _lblModSummary.Text = ClipText(string.IsNullOrWhiteSpace(p.Summary) ? "暂无简介" : p.Summary, 112);
        string authors = p.Authors.Length > 0 ? string.Join(", ", p.Authors.Take(3)) : "—";
        string cats = p.Categories.Length > 0 ? string.Join(" / ", p.Categories.Take(3)) : "未分类";
        _lblModMeta.Text = $"作者：{authors}\n分类：{cats}\n下载 {p.Downloads:N0} 次 · 共 {p.Versions.Count} 个版本";

        int defaultIdx = 0;
        if (p.Versions.Count > 0)
        {
            var preferred = p.PickDefaultVersion(_gameVersion);
            if (preferred is not null) defaultIdx = p.Versions.IndexOf(preferred);
            defaultIdx = Math.Max(0, defaultIdx);
        }
        var labels = p.Versions.Select(v =>
        {
            string date = v.Published.Length >= 10 ? v.Published[..10] : v.Published;
            return string.IsNullOrEmpty(v.Game) ? $"{v.Version}  ·  {date}" : $"{v.Version}  ·  MC {v.Game}  ·  {date}";
        });
        _cmbModVersion.SetItems(labels, defaultIdx);
        _syncingModVersion = false;
        UpdateModVersionDetail();
    }

    private void UpdateModVersionDetail()
    {
        var p = _selectedMod;
        int idx = _cmbModVersion.SelectedIndex;
        if (p is null || idx < 0 || idx >= p.Versions.Count)
        {
            _lblModVerInfo.ForeColor = Theme.Muted;
            _lblModVerInfo.Text = "选择版本后可查看兼容性与文件大小。";
            _btnModInstall.Enabled = false;
            return;
        }
        var v = p.Versions[idx];
        bool compat = ModProject.SameGame(v.Game, _gameVersion);
        string head = compat
            ? $"兼容当前游戏 MC {_gameVersion}"
            : $"⚠ 版本标记 MC {v.Game}，当前游戏 {_gameVersion}，可能不兼容";
        string sha = v.FileSha256.Length >= 16 ? v.FileSha256[..16] + "…" : (v.FileSha256.Length > 0 ? v.FileSha256 : "未提供");
        string date = v.Published.Length >= 10 ? v.Published[..10] : v.Published;
        _lblModVerInfo.ForeColor = compat ? Theme.Muted : Theme.Warn;
        _lblModVerInfo.Text = $"{head}\n{DownloadEngine.FormatSize(v.FileSize)} · {date} · SHA-256 {sha}";
        if (!_modLoading && !_modDownloading) _btnModInstall.Enabled = true;
    }

    private void ModList_DrawItem(object? sender, DrawItemEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var bg = new SolidBrush(Theme.Input)) g.FillRectangle(bg, e.Bounds);
        if (e.Index < 0 || e.Index >= _modFiltered.Count) return;
        var p = _modFiltered[e.Index];
        bool selected = (e.State & DrawItemState.Selected) != 0;
        float k = UiScale.Scale;
        var row = new RectangleF(e.Bounds.X + 4 * k, e.Bounds.Y + 3 * k, e.Bounds.Width - 8 * k, e.Bounds.Height - 6 * k);

        if (selected)
        {
            using var path = Theme.RoundRect(row, UiScale.SF(10f));
            using (var brush = new LinearGradientBrush(row, Color.FromArgb(64, 124, 92, 255), Color.FromArgb(30, 34, 211, 238), LinearGradientMode.Horizontal))
                g.FillPath(brush, path);
            using var pen = new Pen(Color.FromArgb(96, 156, 138, 255), 1f);
            g.DrawPath(pen, path);
        }

        // 图标：按 ID 稳定的渐变色 + 首字母
        var icon = new RectangleF(row.X + 8 * k, row.Y + 10 * k, 40 * k, 40 * k);
        Color baseColor = ModMonogramColor(p.Id);
        using (var iconPath = Theme.RoundRect(icon, UiScale.SF(10f)))
        using (var brush = new LinearGradientBrush(icon, Theme.Blend(baseColor, Color.White, 0.22f), Theme.Blend(baseColor, Color.Black, 0.18f), LinearGradientMode.ForwardDiagonal))
            g.FillPath(brush, iconPath);
        string initial = p.Name.Length > 0 ? p.Name[..1].ToUpperInvariant() : "?";
        using (var ib = new SolidBrush(Color.White))
        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            g.DrawString(initial, _modIconFont, ib, new RectangleF(icon.X, icon.Y - k, icon.Width, icon.Height), sf);

        int x = (int)(row.X + 56 * k);
        int rightX = (int)(row.Right - 88 * k);

        // 类型徽标
        string kindText = p.IsNative ? "原生" : "内容";
        var pill = new RectangleF(x, row.Y + 9 * k, 38 * k, 18 * k);
        using (var pillPath = Theme.RoundRect(pill, UiScale.SF(6f)))
        {
            Color pc = p.IsNative ? Theme.Accent2 : Theme.Success;
            using var pb = new SolidBrush(Color.FromArgb(p.IsNative ? 34 : 32, pc));
            g.FillPath(pb, pillPath);
            using var pp = new Pen(Color.FromArgb(90, pc), 1f);
            g.DrawPath(pp, pillPath);
        }
        using (var kb = new SolidBrush(p.IsNative ? Color.FromArgb(165, 243, 252) : Color.FromArgb(167, 243, 208)))
        using (var ksf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            g.DrawString(kindText, _modBadgeFont, kb, new RectangleF(pill.X, pill.Y - 0.5f * k, pill.Width, pill.Height), ksf);

        // 名称与简介
        var nameRect = new Rectangle(x + UiScale.S(44), (int)(row.Y + 7 * k), Math.Max(20, rightX - x - UiScale.S(48)), UiScale.S(20));
        TextRenderer.DrawText(g, p.Name, Theme.FontUiBold, nameRect, Theme.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        var sumRect = new Rectangle(x, (int)(row.Y + 30 * k), Math.Max(20, rightX - x), UiScale.S(19));
        TextRenderer.DrawText(g, p.Summary, Theme.FontSmall, sumRect, Color.FromArgb(139, 152, 172),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);

        // 右侧：下载量 + 最新兼容版本
        var dlRect = new Rectangle(rightX, (int)(row.Y + 8 * k), Math.Max(20, (int)(row.Right - rightX - 8 * k)), UiScale.S(18));
        TextRenderer.DrawText(g, "↓ " + FormatCompact(p.Downloads), Theme.FontSmall, dlRect, Color.FromArgb(154, 166, 186),
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        bool supports = p.Supports(_gameVersion);
        var ver = p.PickDefaultVersion(_gameVersion);
        string verText = supports && ver is not null ? "v" + ver.Version : (ver is null ? "" : $"仅 {ver.Game}");
        var verRect = new Rectangle(rightX, (int)(row.Y + 29 * k), Math.Max(20, (int)(row.Right - rightX - 8 * k)), UiScale.S(18));
        TextRenderer.DrawText(g, verText, Theme.FontSmall, verRect, supports ? Color.FromArgb(139, 152, 172) : Theme.Warn,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
    }

    private async Task InstallSelectedModAsync()
    {
        if (_modDownloading || _modLoading) return;
        var p = _selectedMod;
        int idx = _cmbModVersion.SelectedIndex;
        if (p is null || idx < 0 || idx >= p.Versions.Count) return;
        var v = p.Versions[idx];
        string gameDir = _settings.GameDir;
        if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
        {
            MessageBox.Show(this, "还没有设置有效的游戏目录，请先到「设置」页选择游戏目录。", "hmod 下载", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (IsGameClientRunning())
        {
            MessageBox.Show(this, "检测到 Horizon 游戏正在运行，请先退出游戏再安装 hmod。", "hmod 下载", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string folder = Path.Combine(gameDir, p.IsNative ? "horizon-native-mods" : "horizon-mods");
        string dest = Path.Combine(folder, p.Id + ".hmod");
        string tmpDir = Path.Combine(Path.GetTempPath(), "HMDLauncher-mods");
        string temp = Path.Combine(tmpDir, p.Id + ".hmod");
        bool native = p.IsNative;

        _modDownloading = true;
        _modDownloadCts?.Dispose();
        _modDownloadCts = new CancellationTokenSource();
        var cts = _modDownloadCts;
        var ct = cts.Token;
        _modProgress.Value = 0;
        _lblModStats.Text = "";
        _lblModStatus.ForeColor = Theme.Muted;
        _lblModStatus.Text = $"准备下载 {p.Name} {v.Version}…";
        UpdateModBusyUi();

        int sourceMode = _settings.MirrorPreferred ? 1 : 0;
        ApplyExtraMirrorPreference();
        string installedName = p.Name, installedVer = v.Version;

        try
        {
            var progress = new Progress<TransferProgress>(t =>
            {
                if (!ReferenceEquals(_modDownloadCts, cts)) return;
                double frac = t.TotalBytes is > 0 ? Math.Min(1, t.BytesReceived / (double)t.TotalBytes.Value) : 0;
                _modProgress.Value = frac * 100;
                _lblModStats.Text = FormatTransferStats(t);
            });
            Action<string> log = msg => PostToUi(() =>
            {
                if (!ReferenceEquals(_modDownloadCts, cts)) return;
                _lblModStatus.ForeColor = Theme.Muted;
                _lblModStatus.Text = msg.Trim();
            });

            await DownloadEngine.DownloadFileAsync(v.FileUrl, temp, string.IsNullOrEmpty(v.FileSha256) ? null : v.FileSha256,
                v.FileSize > 0 ? v.FileSize : null, progress, log, ct, sourceMode);

            Directory.CreateDirectory(folder);
            try
            {
                if (File.Exists(dest)) File.Delete(dest);
                File.Move(temp, dest);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new IOException("无法写入 hmod 文件（可能正被游戏占用），请关闭游戏后重试", ex);
            }
            EnableModLine(gameDir, p.Id);

            _modProgress.Value = 100;
            _lblModStatus.ForeColor = Theme.Success;
            _lblModStatus.Text = $"已安装 {p.Name} {v.Version}";
            _lblModStats.Text = $"已写入 {dest}";
            string extra = native
                ? "\n\n这是原生 Mod：首次用 Horizon 官方启动器启动时会在本地构建，请按官方提示完成。"
                : "\n\n内容 Mod 会在下次启动游戏时加载。";
            MessageBox.Show(this,
                $"已安装 {installedName} {installedVer}\n\n保存位置：\n{dest}\n\n已自动在 horizon-mods.txt 中启用（mod.{p.Id}:true）。{extra}",
                "hmod 已安装", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (OperationCanceledException)
        {
            _lblModStatus.ForeColor = Theme.Muted;
            _lblModStatus.Text = "已取消下载";
            _lblModStats.Text = "";
            _modProgress.Value = 0;
        }
        catch (Exception ex)
        {
            _lblModStatus.ForeColor = Theme.Danger;
            _lblModStatus.Text = "安装失败：" + DownloadEngine.ShortError(ex);
            _lblModStats.Text = "";
            MessageBox.Show(this, "hmod 下载或安装失败：\n" + DownloadEngine.ShortError(ex), "hmod 下载", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            DownloadEngine.TryDelete(temp);
            if (ReferenceEquals(_modDownloadCts, cts))
            {
                _modDownloading = false;
                _modDownloadCts.Dispose();
                _modDownloadCts = null;
            }
            UpdateModBusyUi();
        }
    }

    private void OnModActionClick(object? sender, EventArgs e)
    {
        if (_modDownloading)
        {
            try { _modDownloadCts?.Cancel(); } catch { }
            return;
        }
        string dir = _settings.GameDir;
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            MessageBox.Show(this, "还没有设置有效的游戏目录，请先到「设置」页选择游戏目录。", "hmod 下载", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        OpenFolder(dir);
    }

    private void UpdateModBusyUi()
    {
        bool canInteract = !_modLoading && !_modDownloading;
        _txtModSearch.Enabled = canInteract;
        _cmbModSort.Enabled = canInteract;
        _chkModCompatible.Enabled = canInteract;
        _lstMods.Enabled = canInteract;
        _cmbModVersion.Enabled = canInteract && _selectedMod is not null && _cmbModVersion.Items.Count > 0;
        _btnModRefresh.Enabled = canInteract;
        _btnModInstall.Enabled = canInteract && _selectedMod is not null && _cmbModVersion.SelectedIndex >= 0;
        _btnModInstall.Text = _modDownloading ? "正在下载并安装…" : "下载并安装到游戏目录";
        _btnModAction.Text = _modDownloading ? "取消下载" : "打开游戏目录";
        _btnModAction.Enabled = true;
    }

    private static bool IsGameClientRunning()
    {
        try
        {
            return System.Diagnostics.Process.GetProcessesByName("horizon-client").Length > 0;
        }
        catch { return false; }
    }

    private static void EnableModLine(string gameDir, string modId)
    {
        string path = Path.Combine(gameDir, "horizon-mods.txt");
        var lines = new List<string>();
        if (File.Exists(path))
        {
            try { lines.AddRange(File.ReadAllLines(path, Encoding.UTF8)); } catch { }
        }
        string prefix = $"mod.{modId}:";
        int found = lines.FindIndex(l => l.TrimStart().StartsWith(prefix, StringComparison.Ordinal));
        if (found >= 0) lines[found] = prefix + "true";
        else lines.Add(prefix + "true");
        File.WriteAllLines(path, lines, new UTF8Encoding(false));
    }

    // ================= 往期版本下载 =================

    private void BuildHistoryPanel(Panel panel)
    {
        var cardFilter = MakeCard(8, 0, 832, 58);
        panel.Controls.Add(cardFilter);

        _cmbHistType.AddItems("全部版本", "Horizon 启动器", "Horizon 游戏");
        _cmbHistType.Font = Theme.FontUi;
        _cmbHistType.SetBounds(14, 15, 166, 32);
        _cmbHistType.SelectedIndex = 0;
        _cmbHistType.SelectedIndexChanged += (_, _) => ApplyHistFilter();
        cardFilter.Controls.Add(_cmbHistType);

        var searchBox = MakeTextBoxPanel(_txtHistFilter, 190, 14, 282, 34);
        _txtHistFilter.PlaceholderText = "筛选版本号，例如 0.2.15 / 12-28…";
        _txtHistFilter.TextChanged += (_, _) => ApplyHistFilter();
        cardFilter.Controls.Add(searchBox);

        _lblHistCount.Font = Theme.FontSmall;
        _lblHistCount.BackColor = Color.Transparent;
        _lblHistCount.ForeColor = Theme.Muted;
        _lblHistCount.TextAlign = ContentAlignment.MiddleRight;
        _lblHistCount.AutoEllipsis = true;
        _lblHistCount.SetBounds(478, 18, 214, 22);
        _lblHistCount.Text = "尚未加载";
        cardFilter.Controls.Add(_lblHistCount);

        _btnHistRefresh = MakeSmallButton("刷新列表", 700, 14, 118, 34);
        _btnHistRefresh.Click += async (_, _) => await EnsureHistoryAsync(true);
        cardFilter.Controls.Add(_btnHistRefresh);

        // 版本列表
        var cardList = MakeCard(8, 64, 832, 236);
        panel.Controls.Add(cardList);
        cardList.Controls.Add(MakeLabel("版本", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 26, 6, 180, 18));
        cardList.Controls.Add(MakeLabel("类型", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 312, 6, 60, 18));
        cardList.Controls.Add(MakeLabel("发布日期", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 388, 6, 90, 18));
        cardList.Controls.Add(MakeLabel("大小", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 524, 6, 60, 18));
        cardList.Controls.Add(MakeLabel("文件", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 606, 6, 160, 18));

        _lstHist.DrawMode = DrawMode.OwnerDrawFixed;
        _lstHist.ItemHeight = 44;
        _lstHist.BorderStyle = BorderStyle.None;
        _lstHist.BackColor = Theme.Input;
        _lstHist.ForeColor = Theme.Text;
        _lstHist.Font = Theme.FontUi;
        _lstHist.IntegralHeight = false;
        _lstHist.SetBounds(12, 28, 808, 200);
        _lstHist.DrawItem += HistList_DrawItem;
        _lstHist.SelectedIndexChanged += HistList_SelectedIndexChanged;
        cardList.Controls.Add(_lstHist);

        _histEmptyCard.Bounds = new Rectangle(12, 28, 808, 200);
        _histEmptyCard.Radius = 10;
        _histEmptyCard.Fill = Theme.Input;
        _histEmptyCard.Stroke = Theme.Border;
        _lblHistEmpty.Dock = DockStyle.Fill;
        _lblHistEmpty.TextAlign = ContentAlignment.MiddleCenter;
        _lblHistEmpty.Font = Theme.FontUi;
        _lblHistEmpty.ForeColor = Theme.Muted;
        _lblHistEmpty.BackColor = Color.Transparent;
        _lblHistEmpty.Text = "打开此页后会通过国内镜像获取往期版本列表…";
        _histEmptyCard.Controls.Add(_lblHistEmpty);
        cardList.Controls.Add(_histEmptyCard);

        // 下载操作
        var cardAction = MakeCard(8, 308, 832, 192);
        panel.Controls.Add(cardAction);

        _lblHistSel.Font = Theme.FontUiBold;
        _lblHistSel.BackColor = Color.Transparent;
        _lblHistSel.ForeColor = Theme.Text;
        _lblHistSel.AutoEllipsis = true;
        _lblHistSel.SetBounds(14, 8, 804, 24);
        _lblHistSel.Text = "请选择要下载的版本";
        cardAction.Controls.Add(_lblHistSel);

        _lblHistDetail.Font = Theme.FontSmall;
        _lblHistDetail.BackColor = Color.Transparent;
        _lblHistDetail.ForeColor = Theme.Muted;
        _lblHistDetail.SetBounds(14, 32, 804, 34);
        _lblHistDetail.Text = "列表包含 Horizon 启动器与 Horizon 游戏本体的往期 Windows x64 版本，下载同样优先使用国内镜像并校验 SHA-256。";
        cardAction.Controls.Add(_lblHistDetail);

        var dirBox = MakeTextBoxPanel(_txtHistDir, 14, 70, 560, 34);
        _txtHistDir.PlaceholderText = "选择往期版本保存目录…";
        _txtHistDir.Font = Theme.FontUi;
        cardAction.Controls.Add(dirBox);

        _btnHistBrowse = MakeSmallButton("浏览…", 582, 70, 76, 34);
        _btnHistBrowse.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog
            {
                Description = "选择往期版本保存目录",
                UseDescriptionForTitle = true,
                ShowNewFolderButton = true,
                SelectedPath = Directory.Exists(_txtHistDir.Text) ? _txtHistDir.Text : "",
            };
            if (dlg.ShowDialog(this) == DialogResult.OK) _txtHistDir.Text = dlg.SelectedPath;
        };
        cardAction.Controls.Add(_btnHistBrowse);

        _btnHistOpenDir = MakeSmallButton("打开保存目录", 664, 70, 152, 34);
        _btnHistOpenDir.Click += (_, _) =>
        {
            string dir = _txtHistDir.Text.Trim();
            if (dir.Length > 0) OpenFolder(dir);
        };
        cardAction.Controls.Add(_btnHistOpenDir);

        _histProgress.Bounds = new Rectangle(14, 108, 804, 12);
        _histProgress.BackColor = Theme.Panel;
        cardAction.Controls.Add(_histProgress);

        _lblHistStatus.Font = Theme.FontSmall;
        _lblHistStatus.BackColor = Color.Transparent;
        _lblHistStatus.ForeColor = Theme.Muted;
        _lblHistStatus.AutoEllipsis = true;
        _lblHistStatus.SetBounds(14, 126, 598, 20);
        cardAction.Controls.Add(_lblHistStatus);

        _lblHistStats.Font = Theme.FontSmall;
        _lblHistStats.BackColor = Color.Transparent;
        _lblHistStats.ForeColor = Theme.Muted;
        _lblHistStats.TextAlign = ContentAlignment.MiddleRight;
        _lblHistStats.AutoEllipsis = true;
        _lblHistStats.SetBounds(616, 126, 202, 20);
        cardAction.Controls.Add(_lblHistStats);

        _btnHistAction = new FlatButton("下载所选版本", Theme.Accent, Color.FromArgb(143, 112, 255), Color.FromArgb(102, 74, 225), Color.White)
        {
            Font = Theme.FontButton,
            Primary = true,
            Enabled = false,
        };
        _btnHistAction.Bounds = new Rectangle(632, 150, 184, 34);
        _btnHistAction.Click += async (_, _) =>
        {
            if (_histDownloading)
            {
                try { _histDownloadCts?.Cancel(); } catch { }
                return;
            }
            await DownloadSelectedHistoryAsync();
        };
        cardAction.Controls.Add(_btnHistAction);

        RefreshHistorySaveDir(false);
        UpdateHistBusyUi();
    }

    private string DefaultHistoryDir()
    {
        string root = _settings.InstallRoot;
        if (string.IsNullOrWhiteSpace(root)) root = Installer.DefaultRoot();
        return Path.Combine(root, "past-versions");
    }

    private void RefreshHistorySaveDir(bool force)
    {
        if (!force && !string.IsNullOrWhiteSpace(_txtHistDir.Text)) return;
        _txtHistDir.Text = !string.IsNullOrWhiteSpace(_settings.PastVersionsDir)
            ? _settings.PastVersionsDir
            : DefaultHistoryDir();
    }

    private async Task EnsureHistoryAsync(bool force)
    {
        if (_histLoading || _histDownloading) return;
        if (_histLoaded && !force) return;
        _histLoading = true;
        _histLoadCts?.Dispose();
        _histLoadCts = new CancellationTokenSource();
        var ct = _histLoadCts.Token;

        _lblHistEmpty.Text = "正在获取往期版本列表…\n首次约 5–10 秒，之后会缓存 6 小时";
        _histEmptyCard.Visible = true;
        _histEmptyCard.BringToFront();
        _lblHistStatus.ForeColor = Theme.Muted;
        _lblHistStatus.Text = "正在通过国内镜像获取 GitHub Releases 列表…";
        _lblHistStats.Text = "";
        UpdateHistBusyUi();

        int sourceMode = _settings.MirrorPreferred ? 1 : 0;
        ApplyExtraMirrorPreference();

        try
        {
            Action<string> log = msg => PostToUi(() =>
            {
                if (_histLoading) _lblHistStatus.Text = msg.Trim();
            });
            var result = await HorizonReleases.LoadAsync(force, sourceMode, log, ct);
            _histAll = result.Items;
            _histLoaded = true;
            _lblHistStatus.ForeColor = result.Warning is not null ? Theme.Warn : Theme.Muted;
            _lblHistStatus.Text = result.Warning ?? (result.FromCache
                ? $"已加载 {_histAll.Count} 个往期版本（本地缓存，点「刷新列表」可更新）"
                : $"已加载 {_histAll.Count} 个往期 Windows 版本");
            _lblHistStats.Text = "";
            ApplyHistFilter();
        }
        catch (OperationCanceledException)
        {
            _lblHistStatus.ForeColor = Theme.Muted;
            _lblHistStatus.Text = "已取消加载往期版本列表";
        }
        catch (Exception ex)
        {
            _histLoaded = false;
            _lblHistStatus.ForeColor = Theme.Danger;
            _lblHistStatus.Text = "加载失败：" + DownloadEngine.ShortError(ex);
            _lblHistEmpty.Text = "往期版本列表加载失败\n请点击右上角「刷新列表」重试";
            _histEmptyCard.Visible = true;
            _histEmptyCard.BringToFront();
            _lblHistCount.Text = "加载失败";
        }
        finally
        {
            _histLoading = false;
            _histLoadCts?.Dispose();
            _histLoadCts = null;
            UpdateHistBusyUi();
        }
    }

    private void ApplyHistFilter()
    {
        if (_histAll.Count == 0)
        {
            _histFiltered = new List<HorizonReleaseItem>();
            _syncingHist = true;
            _lstHist.Items.Clear();
            _syncingHist = false;
            _selectedHist = null;
            _lblHistCount.Text = _histLoaded ? "没有可用的版本" : "尚未加载";
            ShowHistDetail(null);
            return;
        }

        IEnumerable<HorizonReleaseItem> q = _histAll;
        if (_cmbHistType.SelectedIndex == 1) q = q.Where(x => x.IsLauncher);
        else if (_cmbHistType.SelectedIndex == 2) q = q.Where(x => !x.IsLauncher);

        string term = _txtHistFilter.Text.Trim();
        if (term.Length > 0)
        {
            string[] tokens = term.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            q = q.Where(x =>
            {
                string hay = x.DisplayName + "\n" + x.Tag + "\n" + x.Version + "\n" + x.FileName;
                return tokens.All(t => hay.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0);
            });
        }
        _histFiltered = q.ToList();

        string keepTag = _selectedHist?.Tag ?? "";
        _syncingHist = true;
        _lstHist.BeginUpdate();
        _lstHist.Items.Clear();
        foreach (var item in _histFiltered) _lstHist.Items.Add(item.DisplayName);
        _lstHist.EndUpdate();
        int sel = _histFiltered.FindIndex(x => x.Tag == keepTag && x.AssetName == (_selectedHist?.AssetName ?? ""));
        if (sel < 0 && _histFiltered.Count > 0) sel = 0;
        if (sel >= 0) _lstHist.SelectedIndex = sel;
        _lstHist.TopIndex = 0;
        _syncingHist = false;

        int launcherCount = _histAll.Count(x => x.IsLauncher);
        int gameCount = _histAll.Count - launcherCount;
        _lblHistCount.Text = $"显示 {_histFiltered.Count} 个 · 启动器 {launcherCount} · 游戏 {gameCount}";
        if (_histFiltered.Count == 0)
        {
            _selectedHist = null;
            ShowHistDetail(null);
            _lblHistEmpty.Text = "没有匹配的往期版本\n换个筛选条件试试";
            _histEmptyCard.Visible = true;
            _histEmptyCard.BringToFront();
        }
        else
        {
            _histEmptyCard.Visible = false;
            _selectedHist = _histFiltered[sel];
            ShowHistDetail(_selectedHist);
        }
        UpdateHistBusyUi();
    }

    private void HistList_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_syncingHist) return;
        int i = _lstHist.SelectedIndex;
        if (i >= 0 && i < _histFiltered.Count)
        {
            _selectedHist = _histFiltered[i];
            ShowHistDetail(_selectedHist);
            UpdateHistBusyUi();
        }
        else
        {
            _selectedHist = null;
            ShowHistDetail(null);
            UpdateHistBusyUi();
        }
    }

    private void ShowHistDetail(HorizonReleaseItem? item)
    {
        if (item is null)
        {
            _lblHistSel.Text = "请选择要下载的版本";
            _lblHistDetail.Text = "列表包含 Horizon 启动器与 Horizon 游戏本体的往期 Windows x64 版本，下载同样优先使用国内镜像并校验 SHA-256。";
            return;
        }
        _lblHistSel.Text = item.DisplayName + (item.IsLauncher ? " · 启动器" : " · 游戏本体");
        string sha = item.Sha256.Length >= 16 ? item.Sha256[..16] + "…" : (string.IsNullOrEmpty(item.Sha256) ? "未提供" : item.Sha256);
        _lblHistDetail.Text = $"标签 {item.Tag}  ·  {item.AssetName}  ·  {item.PublishedDate}\n保存为 {item.FileName}  ·  SHA-256 {sha}";
    }

    private void HistList_DrawItem(object? sender, DrawItemEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var bg = new SolidBrush(Theme.Input)) g.FillRectangle(bg, e.Bounds);
        if (e.Index < 0 || e.Index >= _histFiltered.Count) return;
        var item = _histFiltered[e.Index];
        bool selected = (e.State & DrawItemState.Selected) != 0;
        float k = UiScale.Scale;
        var row = new RectangleF(e.Bounds.X + 4 * k, e.Bounds.Y + 3 * k, e.Bounds.Width - 8 * k, e.Bounds.Height - 6 * k);
        if (selected)
        {
            using var path = Theme.RoundRect(row, UiScale.SF(9f));
            using (var brush = new LinearGradientBrush(row, Color.FromArgb(62, 124, 92, 255), Color.FromArgb(30, 34, 211, 238), LinearGradientMode.Horizontal))
                g.FillPath(brush, path);
            using var pen = new Pen(Color.FromArgb(96, 156, 138, 255), 1f);
            g.DrawPath(pen, path);
        }

        int y = (int)row.Y;
        int h = (int)row.Height;
        TextRenderer.DrawText(g, item.DisplayName, Theme.FontUiBold, new Rectangle(UiScale.S(14), y, UiScale.S(270), h), Theme.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);

        // 类型徽标
        var pill = new RectangleF(UiScale.SF(292f), y + (h - UiScale.S(20)) / 2f, UiScale.SF(52f), UiScale.SF(20f));
        using (var pp = Theme.RoundRect(pill, UiScale.SF(7f)))
        {
            Color pc = item.IsLauncher ? Theme.Accent : Theme.Accent2;
            using var pb = new SolidBrush(Color.FromArgb(36, pc));
            g.FillPath(pb, pp);
            using var pen = new Pen(Color.FromArgb(95, pc), 1f);
            g.DrawPath(pen, pp);
        }
        using (var kb = new SolidBrush(item.IsLauncher ? Color.FromArgb(208, 200, 255) : Color.FromArgb(165, 243, 252)))
        using (var ksf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            g.DrawString(item.KindLabel, Theme.FontSmall, kb, new RectangleF(pill.X, pill.Y - 0.5f * k, pill.Width, pill.Height), ksf);

        TextRenderer.DrawText(g, item.PublishedDate, Theme.FontSmall, new Rectangle(UiScale.S(376), y, UiScale.S(122), h), Color.FromArgb(176, 189, 208),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        TextRenderer.DrawText(g, DownloadEngine.FormatSize(item.Size), Theme.FontSmall, new Rectangle(UiScale.S(512), y, UiScale.S(76), h), Color.FromArgb(176, 189, 208),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        int fileW = Math.Max(UiScale.S(40), e.Bounds.Width - UiScale.S(594 + 8));
        TextRenderer.DrawText(g, item.FileName, Theme.FontSmall, new Rectangle(UiScale.S(594), y, fileW, h), Color.FromArgb(122, 138, 160),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
    }

    private async Task DownloadSelectedHistoryAsync()
    {
        if (_histDownloading || _histLoading) return;
        var item = _selectedHist;
        if (item is null) return;

        string dir = _txtHistDir.Text.Trim();
        if (dir.Length == 0)
        {
            MessageBox.Show(this, "请先选择往期版本的保存目录。", "往期版本下载", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        try
        {
            dir = Path.GetFullPath(dir);
            Directory.CreateDirectory(dir);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "保存目录无效：" + DownloadEngine.ShortError(ex), "往期版本下载", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        string dest = Path.Combine(dir, item.FileName);
        if (File.Exists(dest))
        {
            var r = MessageBox.Show(this, $"文件已存在：\n{dest}\n\n是否覆盖？", "往期版本下载", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (r != DialogResult.Yes) return;
        }

        _txtHistDir.Text = dir;
        _settings.PastVersionsDir = dir;
        SaveSettingsQuiet();

        _histDownloading = true;
        _histDownloadCts?.Dispose();
        _histDownloadCts = new CancellationTokenSource();
        var cts = _histDownloadCts;
        var ct = cts.Token;
        _histProgress.Value = 0;
        _lblHistStats.Text = "";
        _lblHistStatus.ForeColor = Theme.Muted;
        _lblHistStatus.Text = $"准备下载 {item.DisplayName}…";
        UpdateHistBusyUi();

        int sourceMode = _settings.MirrorPreferred ? 1 : 0;
        ApplyExtraMirrorPreference();

        try
        {
            var progress = new Progress<TransferProgress>(t =>
            {
                if (!ReferenceEquals(_histDownloadCts, cts)) return;
                double frac = t.TotalBytes is > 0 ? Math.Min(1, t.BytesReceived / (double)t.TotalBytes.Value) : 0;
                _histProgress.Value = frac * 100;
                _lblHistStats.Text = FormatTransferStats(t);
            });
            Action<string> log = msg => PostToUi(() =>
            {
                if (!ReferenceEquals(_histDownloadCts, cts)) return;
                _lblHistStatus.ForeColor = Theme.Muted;
                _lblHistStatus.Text = msg.Trim();
            });

            await DownloadEngine.DownloadFileAsync(item.Url, dest, string.IsNullOrEmpty(item.Sha256) ? null : item.Sha256,
                item.Size > 0 ? item.Size : null, progress, log, ct, sourceMode);

            _histProgress.Value = 100;
            _lblHistStatus.ForeColor = Theme.Success;
            _lblHistStatus.Text = $"下载完成：{item.FileName}";
            _lblHistStats.Text = DownloadEngine.FormatSize(item.Size);
            var open = MessageBox.Show(this,
                $"已下载 {item.DisplayName}\n\n保存位置：\n{dest}\n\nSHA-256 校验已通过（国内镜像优先）。\n是否打开保存目录？",
                "往期版本下载完成", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (open == DialogResult.Yes) OpenFolder(dir);
        }
        catch (OperationCanceledException)
        {
            _lblHistStatus.ForeColor = Theme.Muted;
            _lblHistStatus.Text = "已取消下载";
            _lblHistStats.Text = "";
            _histProgress.Value = 0;
        }
        catch (Exception ex)
        {
            _lblHistStatus.ForeColor = Theme.Danger;
            _lblHistStatus.Text = "下载失败：" + DownloadEngine.ShortError(ex);
            _lblHistStats.Text = "";
            MessageBox.Show(this, "往期版本下载失败：\n" + DownloadEngine.ShortError(ex), "往期版本下载", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            if (ReferenceEquals(_histDownloadCts, cts))
            {
                _histDownloading = false;
                _histDownloadCts.Dispose();
                _histDownloadCts = null;
            }
            UpdateHistBusyUi();
        }
    }

    private void UpdateHistBusyUi()
    {
        bool idle = !_histLoading && !_histDownloading;
        _cmbHistType.Enabled = idle;
        _txtHistFilter.Enabled = idle;
        _lstHist.Enabled = idle;
        _btnHistRefresh.Enabled = idle;
        _txtHistDir.Enabled = !_histDownloading;
        _btnHistBrowse.Enabled = !_histDownloading;
        _btnHistAction.Enabled = _histDownloading || (!_histLoading && _selectedHist is not null);
        _btnHistAction.Text = _histDownloading ? "取消下载" : "下载所选版本";
    }

    private void RefreshDownloadExtrasUi()
    {
        if (_dlTabIndex == 1)
        {
            // 游戏版本变化时更新兼容筛选提示与列表
            _chkModCompatible.Text = $"仅兼容 {_gameVersion}";
            if (_modLoaded) ApplyModFilter();
        }
        if (_histAll.Count == 0) RefreshHistorySaveDir(false);
    }

    private void ApplyExtraMirrorPreference()
    {
        if (_settings.MirrorPreferred && _settings.PreferredMirrorIndex is >= 1 and <= 4)
            DownloadEngine.PreferredMirrorIndex = _settings.PreferredMirrorIndex;
    }

    private static string FormatTransferStats(TransferProgress t)
    {
        string got = DownloadEngine.FormatSize(t.BytesReceived);
        string total = t.TotalBytes is > 0 ? " / " + DownloadEngine.FormatSize(t.TotalBytes.Value) : "";
        string speed = t.BytesPerSecond >= 1024 * 1024
            ? $"{t.BytesPerSecond / (1024 * 1024):0.0} MB/s"
            : t.BytesPerSecond >= 1024
                ? $"{t.BytesPerSecond / 1024:0} KB/s"
                : $"{t.BytesPerSecond:0} B/s";
        return $"{got}{total} · {speed}";
    }

    private static string FormatCompact(long n)
    {
        if (n >= 1_000_000) return $"{n / 1_000_000.0:0.#}M";
        if (n >= 10_000) return $"{n / 10_000.0:0.#}万";
        if (n >= 1_000) return $"{n / 1_000.0:0.#}k";
        return n.ToString();
    }

    private static string ClipText(string text, int max)
    {
        text = text.Replace("\r", " ").Replace("\n", " ").Trim();
        if (text.Length <= max) return text;
        return text[..max].TrimEnd() + "…";
    }

    private static Color ModMonogramColor(string seed)
    {
        Color[] palette =
        {
            Color.FromArgb(99, 102, 241), Color.FromArgb(14, 165, 233), Color.FromArgb(16, 185, 129),
            Color.FromArgb(245, 158, 11), Color.FromArgb(244, 63, 94), Color.FromArgb(139, 92, 246),
            Color.FromArgb(20, 184, 166), Color.FromArgb(249, 115, 22),
        };
        unchecked
        {
            uint h = 2166136261;
            foreach (char c in seed) { h ^= c; h *= 16777619; }
            return palette[(int)(h % (uint)palette.Length)];
        }
    }
}
