using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace HMDLauncher;

internal sealed partial class MainForm
{
    private TextBox _txtInstallRoot = new();
    private FlatToggle? _chkMirrorDownload;
    private FlatButton? _btnTestDownload;
    private Label _lblTestSummaryDownload = new();
    private readonly StepRow[] _steps = new StepRow[4];
    private FlatProgressBar _progress = new();
    private Label _lblStatus = new();
    private Label _lblStats = new();
    private Label _lblPercent = new();
    private RichTextBox _logDownload = new();
    private FlatButton? _btnStartDownload;
    private FlatButton? _btnCancelDownload;
    private FlatButton? _btnOpenDownload;
    private FlatButton? _btnOpenOfficial;

    private CancellationTokenSource? _cts;
    private CancellationTokenSource? _testCts;
    private bool _running;
    private bool _testing;
    private int _currentStep;
    private InstallResult? _lastResult;
    private string _gameVersion = "26.4.1";
    private bool _downloadPageBuilt;

    private static readonly string[] StepTitles =
    {
        "获取版本信息",
        "下载 Horizon 启动器",
        "下载游戏本体",
        "解压并完成安装",
    };

    private static readonly string[] StepDetails =
    {
        "读取 Nightly 的版本号与 SHA-256 校验清单",
        $"Horizon Launcher {DownloadEngine.LauncherVersion} · 约 29.3 MB",
        "Horizon Nightly（Minecraft 26.4.1）· 约 99.3 MB",
        "写入版本目录、启动器配置与数据位置",
    };

    private void BuildDownloadPage()
    {
        _downloadPageBuilt = true;
        AddPageHeader(_pageDownload, "下载安装", "一键安装 Horizon · hmod 搜索下载 · 往期版本下载 · 国内镜像加速 · SHA-256 校验");

        // 顶部子页面切换（一键安装 / hmod 搜索下载 / 往期版本下载）
        BuildDownloadTabBar(_pageDownload);

        // 页签独立成卡片行（与 Android / macOS 端一致），内容区从 y=102 开始（848 × 500）
        var host = _dlInstallHost;
        host.Bounds = new Rectangle(0, 102, 848, 500);
        host.BackColor = Theme.Bg;
        _pageDownload.Controls.Add(host);

        var modPanel = _dlModPanel;
        modPanel.Bounds = new Rectangle(0, 102, 848, 500);
        modPanel.BackColor = Theme.Bg;
        _pageDownload.Controls.Add(modPanel);

        var histPanel = _dlHistPanel;
        histPanel.Bounds = new Rectangle(0, 102, 848, 500);
        histPanel.BackColor = Theme.Bg;
        _pageDownload.Controls.Add(histPanel);

        BuildInstallPanel(host);
        BuildModPanel(modPanel);
        BuildHistoryPanel(histPanel);
        ShowDownloadTab(0);
    }

    private void BuildInstallPanel(Panel host)
    {
        // Settings card
        var card = MakeCard(8, 0, 832, 104);
        host.Controls.Add(card);
        card.Controls.Add(MakeLabel("安装目录", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 16, 6, 120, 18));
        var dirBox = MakeTextBoxPanel(_txtInstallRoot, 14, 24, 548, 34);
        _txtInstallRoot.Text = _settings.InstallRoot;
        _txtInstallRoot.PlaceholderText = @"例如 F:\rustmc";
        card.Controls.Add(dirBox);
        var btnBrowse = MakeSmallButton("浏览…", 566, 24, 84, 34);
        btnBrowse.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog
            {
                Description = "选择游戏安装目录（建议 F:\\rustmc）",
                UseDescriptionForTitle = true,
                ShowNewFolderButton = true,
                SelectedPath = Directory.Exists(_txtInstallRoot.Text) ? _txtInstallRoot.Text : "",
            };
            if (dlg.ShowDialog(this) == DialogResult.OK) _txtInstallRoot.Text = dlg.SelectedPath;
        };
        card.Controls.Add(btnBrowse);
        var btnOpenOfficial = MakeSmallButton("官方启动器", 654, 24, 162, 34);
        _btnOpenOfficial = btnOpenOfficial;
        btnOpenOfficial.Click += (_, _) => OpenOfficialLauncher();
        card.Controls.Add(btnOpenOfficial);

        _chkMirrorDownload = new FlatToggle
        {
            Text = "优先使用国内镜像下载",
            Checked = _settings.MirrorPreferred,
            Bounds = new Rectangle(14, 64, 256, 28),
        };
        _chkMirrorDownload.CheckedChanged += (_, _) =>
        {
            if (_syncMirrorDownload) return;
            _settings.MirrorPreferred = _chkMirrorDownload!.Checked;
            SyncMirrorUi();
            SaveSettingsQuiet();
        };
        card.Controls.Add(_chkMirrorDownload);

        _lblTestSummaryDownload.Font = Theme.FontSmall;
        _lblTestSummaryDownload.ForeColor = Theme.Muted;
        _lblTestSummaryDownload.AutoEllipsis = true;
        _lblTestSummaryDownload.SetBounds(282, 64, 360, 32);
        _lblTestSummaryDownload.Text = "尚未测试 · 点右侧按钮测各线路延迟";
        card.Controls.Add(_lblTestSummaryDownload);

        _btnTestDownload = MakeSmallButton("测试下载延迟", 654, 62, 162, 32);
        _btnTestDownload.Click += async (_, _) => await RunDownloadLatencyTestAsync();
        card.Controls.Add(_btnTestDownload);

        // Steps card
        var stepsCard = MakeCard(8, 110, 832, 172);
        host.Controls.Add(stepsCard);
        stepsCard.Controls.Add(MakeLabel("安装步骤", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 16, 6, 200, 18));
        for (int i = 0; i < 4; i++)
        {
            _steps[i] = new StepRow
            {
                Number = i + 1,
                Title = StepTitles[i],
                Detail = StepDetails[i],
                ShowConnector = i < 3,
                Bounds = new Rectangle(12, 24 + i * 36, 808, 36),
                BackColor = Theme.Panel,
            };
            stepsCard.Controls.Add(_steps[i]);
        }

        // Status / progress
        _lblStatus.Font = Theme.FontUi;
        _lblStatus.ForeColor = Theme.Text;
        _lblStatus.SetBounds(10, 287, 700, 22);
        _lblStatus.Text = "准备就绪";
        host.Controls.Add(_lblStatus);
        _lblPercent.Font = Theme.FontUiBold;
        _lblPercent.ForeColor = Theme.Accent2;
        _lblPercent.TextAlign = ContentAlignment.MiddleRight;
        _lblPercent.SetBounds(744, 285, 94, 24);
        _lblPercent.Text = "0%";
        host.Controls.Add(_lblPercent);
        _progress = new FlatProgressBar
        {
            Bounds = new Rectangle(10, 314, 828, 16),
            BackColor = Theme.Bg,
            Value = 0,
        };
        host.Controls.Add(_progress);
        _lblStats.Font = Theme.FontSmall;
        _lblStats.ForeColor = Theme.Muted;
        _lblStats.SetBounds(10, 332, 828, 18);
        _lblStats.Text = "";
        host.Controls.Add(_lblStats);

        // Log card
        var logCard = MakeCard(8, 358, 832, 98);
        host.Controls.Add(logCard);
        logCard.Controls.Add(MakeLabel("安装日志", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 16, 6, 200, 18));
        var logBox = MakeTextBoxPanel(_logDownload, 12, 26, 808, 64);
        _logDownload.Multiline = true;
        _logDownload.ReadOnly = true;
        _logDownload.ScrollBars = RichTextBoxScrollBars.Vertical;
        _logDownload.BackColor = Theme.Input;
        _logDownload.ForeColor = Color.FromArgb(196, 208, 226);
        _logDownload.Font = Theme.FontMono;
        _logDownload.BorderStyle = BorderStyle.None;
        _logDownload.Dock = DockStyle.Fill;
        logBox.Padding = new Padding(8, 5, 8, 5);
        logBox.Controls.Add(_logDownload);
        logCard.Controls.Add(logBox);

        // Buttons
        _btnOpenDownload = MakeSmallButton("打开安装目录", 8, 464, 132, 34);
        _btnOpenDownload.Enabled = false;
        _btnOpenDownload.Click += (_, _) =>
        {
            string root = _lastResult?.Root ?? _settings.InstallRoot;
            if (Directory.Exists(root)) OpenFolder(root);
        };
        host.Controls.Add(_btnOpenDownload);

        _btnCancelDownload = new FlatButton("取消", Theme.Panel2, Color.FromArgb(44, 55, 76), Color.FromArgb(34, 43, 60), Theme.Text)
        {
            Font = Theme.FontUi,
            Visible = false,
        };
        _btnCancelDownload.Bounds = new Rectangle(440, 462, 128, 36);
        _btnCancelDownload.Click += (_, _) => CancelInstall();
        host.Controls.Add(_btnCancelDownload);

        _btnStartDownload = new FlatButton("开始下载并安装", Theme.Accent, Color.FromArgb(143, 112, 255), Color.FromArgb(102, 74, 225), Color.White)
        {
            Font = Theme.FontButton,
            Primary = true,
        };
        _btnStartDownload.Bounds = new Rectangle(588, 462, 252, 36);
        _btnStartDownload.Click += async (_, _) => await StartInstallAsync();
        host.Controls.Add(_btnStartDownload);
    }

    private bool _syncMirrorDownload;

    private void RefreshDownloadPage()
    {
        if (!_downloadPageBuilt) return;
        if (!_running && _txtInstallRoot.Text != _settings.InstallRoot)
            _txtInstallRoot.Text = _settings.InstallRoot;
        _syncMirrorDownload = true;
        if (_chkMirrorDownload is not null) _chkMirrorDownload.Checked = _settings.MirrorPreferred;
        _syncMirrorDownload = false;
        RefreshDownloadExtrasUi();
    }

    private void LogDownload(string message)
    {
        PostToUi(() =>
        {
            if (_logDownload.TextLength > 36_000) _logDownload.Clear();
            _logDownload.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
            _logDownload.SelectionStart = _logDownload.TextLength;
            _logDownload.ScrollToCaret();
        });
    }

    private void SetDownloadProgress(double value)
    {
        value = Math.Clamp(value, 0, 100);
        _progress.Value = value;
        _lblPercent.Text = $"{value:0}%";
    }

    private void SetStep(int index, StepState state, string? detail = null)
    {
        if (index < 0 || index >= _steps.Length) return;
        _steps[index].State = state;
        if (detail is not null) _steps[index].Detail = detail;
    }

    private void ResetSteps()
    {
        for (int i = 0; i < _steps.Length; i++)
        {
            _steps[i].State = StepState.Pending;
            _steps[i].Detail = StepDetails[i];
        }
    }

    private void SetDownloadRunningUi(bool running)
    {
        _running = running;
        _txtInstallRoot.Enabled = !running;
        if (_chkMirrorDownload is not null) _chkMirrorDownload.Enabled = !running && !_testing;
        if (_btnTestDownload is not null) _btnTestDownload.Enabled = !running && !_testing;
        if (_btnStartDownload is not null)
        {
            _btnStartDownload.Visible = !running;
            _btnStartDownload.Enabled = !running && !_testing;
        }
        if (_btnCancelDownload is not null)
        {
            _btnCancelDownload.Visible = running;
            _btnCancelDownload.Enabled = running;
        }
        if (_btnOpenDownload is not null) _btnOpenDownload.Enabled = !running && !_testing;
        if (_btnOpenOfficial is not null) _btnOpenOfficial.Enabled = !running && !_testing;
    }

    private void SetDownloadTestUi(bool testing)
    {
        _testing = testing;
        if (_chkMirrorDownload is not null) _chkMirrorDownload.Enabled = !testing && !_running;
        if (_btnTestDownload is not null)
        {
            _btnTestDownload.Enabled = !testing && !_running;
            _btnTestDownload.Text = testing ? "正在测试…" : "测试下载延迟";
        }
        if (_btnStartDownload is not null) _btnStartDownload.Enabled = !testing && !_running;
        if (_btnOpenDownload is not null) _btnOpenDownload.Enabled = !testing && !_running;
        if (_btnOpenOfficial is not null) _btnOpenOfficial.Enabled = !testing && !_running;
    }

    private async Task RunDownloadLatencyTestAsync()
    {
        if (_running || _testing) return;
        _testCts = new CancellationTokenSource();
        var ct = _testCts.Token;
        SetDownloadTestUi(true);
        _lblTestSummaryDownload.ForeColor = Theme.Accent2;
        _lblTestSummaryDownload.Text = "正在测试各线路…";
        try
        {
            var results = await DownloadEngine.TestSourcesAsync(LogDownload, ct);
            ct.ThrowIfCancellationRequested();
            LogDownload("—— 线路测试结果 ——");
            foreach (var r in results)
                LogDownload(DownloadEngine.FormatTestResult(r));
            var ok = results.Where(r => r.Success).OrderBy(r => r.LatencyMs).ToList();
            if (ok.Count == 0)
            {
                _lblTestSummaryDownload.ForeColor = Theme.Danger;
                _lblTestSummaryDownload.Text = "所有线路测试均失败，请检查网络";
                LogDownload("所有线路都不可用，请检查网络连接后重试。");
                return;
            }
            var bestMirror = ok.FirstOrDefault(r => r.IsMirror);
            if (bestMirror is not null)
                ApplyMirrorSelection(bestMirror.SourceIndex);
            string summary;
            if (_settings.MirrorPreferred)
            {
                summary = bestMirror is not null
                    ? $"最快国内镜像：{bestMirror.Name.Replace("国内镜像 ", "")}（{bestMirror.LatencyMs} ms）"
                    : $"国内镜像不可用，将使用 {ok[0].Name}（{ok[0].LatencyMs} ms）";
            }
            else
            {
                var best = ok[0];
                summary = $"最快：{best.Name}（{best.LatencyMs} ms）";
            }
            _lblTestSummaryDownload.ForeColor = Theme.Success;
            _lblTestSummaryDownload.Text = summary;
            LogDownload(summary + (bestMirror is not null ? "；已设为当前首选镜像。" : "。"));
        }
        catch (OperationCanceledException)
        {
            _lblTestSummaryDownload.ForeColor = Theme.Muted;
            _lblTestSummaryDownload.Text = "测试已取消";
            LogDownload("已取消线路测试");
        }
        catch (Exception ex)
        {
            _lblTestSummaryDownload.ForeColor = Theme.Danger;
            _lblTestSummaryDownload.Text = "测试失败";
            LogDownload($"线路测试出错：{ex.Message}");
        }
        finally
        {
            _testCts?.Dispose();
            _testCts = null;
            SetDownloadTestUi(false);
        }
    }

    private void ApplyMirrorSelection(int index)
    {
        _settings.PreferredMirrorIndex = Math.Clamp(index, 0, 4);
        if (_settings.PreferredMirrorIndex > 0)
            DownloadEngine.PreferredMirrorIndex = _settings.PreferredMirrorIndex;
        _syncingMirror = true;
        if (_cmbMirror.Items.Count > _settings.PreferredMirrorIndex)
            _cmbMirror.SelectedIndex = _settings.PreferredMirrorIndex;
        _syncingMirror = false;
        AppStore.SaveSettings(_settings);
        SyncMirrorUi();
    }

    private async Task<int> ResolveDownloadSourceModeAsync(Action<string> log, CancellationToken ct)
    {
        if (!_settings.MirrorPreferred)
        {
            log("下载方式：GitHub 官方直连优先（失败自动切换国内镜像）");
            return 0;
        }
        if (_settings.PreferredMirrorIndex == 0)
        {
            log("国内镜像：正在自动测速并选择最快线路…");
            var results = await DownloadEngine.TestSourcesAsync(log, ct);
            foreach (var r in results) log(DownloadEngine.FormatTestResult(r));
            var best = results.Where(r => r.Success && r.IsMirror).OrderBy(r => r.LatencyMs).FirstOrDefault();
            if (best is null)
            {
                log("国内镜像均不可用，本次改用官方直连优先。");
                return 0;
            }
            ApplyMirrorSelection(best.SourceIndex);
            log($"已自动切换到国内镜像：{best.Name.Replace("国内镜像 ", "")}（延迟 {best.LatencyMs} ms）");
        }
        DownloadEngine.PreferredMirrorIndex = Math.Clamp(_settings.PreferredMirrorIndex, 1, 4);
        log($"下载方式：国内镜像优先（首选 {DownloadEngine.PreferredMirrorName}）");
        return 1;
    }

    private void CancelInstall()
    {
        if (_cts is null) return;
        if (_btnCancelDownload is not null) _btnCancelDownload.Enabled = false;
        _lblStatus.Text = "正在取消…";
        try { _cts.Cancel(); } catch { }
    }

    private static bool SamePath(string a, string b)
    {
        try
        {
            return string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'),
                StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static bool IsProcessRunning(string name)
    {
        try { return Process.GetProcessesByName(name).Length > 0; }
        catch { return false; }
    }

    private async Task StartInstallAsync()
    {
        if (_running || _testing) return;

        string raw = _txtInstallRoot.Text.Trim().Trim('"');
        if (raw.Length == 0)
        {
            MessageBox.Show(this, "请先选择安装目录。", "HMD Launcher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        string root;
        try { root = Path.GetFullPath(raw); }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"安装目录无效：{ex.Message}", "HMD Launcher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        string? rootOfDrive = Path.GetPathRoot(root);
        if (rootOfDrive is not null && SamePath(root, rootOfDrive))
        {
            MessageBox.Show(this, "请不要直接安装到磁盘根目录，请选择子文件夹，例如 F:\\rustmc。", "HMD Launcher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (File.Exists(root))
        {
            MessageBox.Show(this, "所选路径是一个文件，请选择文件夹。", "HMD Launcher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (IsProcessRunning("horizon-launcher") || IsProcessRunning("horizon-client"))
        {
            MessageBox.Show(this, "检测到 Horizon 启动器或游戏正在运行。\n请先完全退出它们，再点击“开始下载并安装”。",
                "HMD Launcher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string launcherData = Path.Combine(root, "launcher");
        string? existingRoot = Installer.ExistingLauncherRoot();
        if (!string.IsNullOrEmpty(existingRoot) && !SamePath(existingRoot, launcherData))
        {
            var answer = MessageBox.Show(this,
                $"检测到已有 Horizon 数据位置：\n{existingRoot}\n\n继续安装会把 Horizon 的数据位置切换到：\n{launcherData}\n\n旧目录中的文件不会被删除，但官方启动器之后将使用新目录。\n\n是否继续？",
                "切换数据位置确认", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;
        }

        try { Directory.CreateDirectory(root); }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"无法创建安装目录：\n{ex.Message}", "HMD Launcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        _settings.InstallRoot = root;
        _settings.GameDir = Directory.Exists(Path.Combine(root, "game")) ? Path.Combine(root, "game") : _settings.GameDir;
        AppStore.SaveSettings(_settings);

        _lastResult = null;
        ResetSteps();
        SetDownloadProgress(0);
        _lblStats.Text = "";
        _lblStatus.Text = "准备开始…";
        _logDownload.Clear();
        _cts = new CancellationTokenSource();
        SetDownloadRunningUi(true);
        LogDownload("HMD Launcher · 下载安装开始");
        LogDownload($"安装目录：{root}");

        string tempDir = Path.Combine(Path.GetTempPath(), "HMDInstaller");
        string launcherZip = Path.Combine(tempDir, "horizon-launcher-windows-x64.zip");
        string gameZip = Path.Combine(tempDir, "horizon-windows-x64.zip");
        var ct = _cts.Token;
        bool success = false;

        try
        {
            Directory.CreateDirectory(tempDir);
            var log = new Action<string>(LogDownload);
            int sourceMode = await ResolveDownloadSourceModeAsync(log, ct);

            // -------- Step 0: metadata --------
            _currentStep = 0;
            SetStep(0, StepState.Running, "正在读取 Nightly 版本信息与校验清单…");
            _lblStatus.Text = "正在获取版本信息…";
            var info = await DownloadEngine.GetNightlyInfoAsync(log, ct, sourceMode);
            _gameVersion = string.IsNullOrEmpty(info.GameVersion) ? "26.4.1" : info.GameVersion;
            _steps[2].Detail = $"Horizon Nightly（Minecraft {_gameVersion}）· 约 99.3 MB";
            SetStep(0, StepState.Done, $"Nightly {info.Date} · {info.Sha7} · Minecraft {_gameVersion}");
            SetDownloadProgress(3);
            LogDownload($"目标版本：Nightly {info.Date} · {info.Sha7}（Minecraft {_gameVersion}）");
            LogDownload($"校验清单：horizon-windows-x64.zip → {info.ZipSha256[..16]}…");

            // -------- Step 1: launcher --------
            _currentStep = 1;
            SetStep(1, StepState.Running, "正在下载 Horizon Launcher…");
            _lblStatus.Text = "正在下载 Horizon 启动器…";
            var p1 = new Progress<TransferProgress>(p => OnTransfer(p, 3, 17));
            await DownloadEngine.DownloadFileAsync(DownloadEngine.LauncherUrl, launcherZip,
                DownloadEngine.LauncherSha256, DownloadEngine.LauncherSize, p1, log, ct, sourceMode);
            SetStep(1, StepState.Done, $"Horizon Launcher {DownloadEngine.LauncherVersion} · 29.3 MB · SHA-256 校验通过");
            SetDownloadProgress(20);
            _lblStats.Text = "";
            LogDownload("启动器下载并校验完成");

            // -------- Step 2: game --------
            _currentStep = 2;
            SetStep(2, StepState.Running, "正在下载 Horizon Nightly…");
            _lblStatus.Text = "正在下载游戏本体…";
            var p2 = new Progress<TransferProgress>(p => OnTransfer(p, 20, 62));
            await DownloadEngine.DownloadFileAsync(DownloadEngine.NightlyGameUrl, gameZip,
                info.ZipSha256, null, p2, log, ct, sourceMode);
            long gameSize = new FileInfo(gameZip).Length;
            SetStep(2, StepState.Done, $"Nightly {info.Date} · {info.Sha7} · {DownloadEngine.FormatSize(gameSize)} · SHA-256 校验通过");
            SetDownloadProgress(82);
            _lblStats.Text = "";
            LogDownload("游戏本体下载并校验完成");

            // -------- Step 3: install --------
            _currentStep = 3;
            SetStep(3, StepState.Running, "正在解压并写入文件…");
            _lblStatus.Text = "正在解压并完成安装…";
            var p3 = new Progress<InstallProgress>(p =>
            {
                SetDownloadProgress(82 + Math.Clamp(p.Fraction, 0, 1) * 18);
                _lblStats.Text = p.Status;
                SetStep(3, StepState.Running, p.Status);
            });
            var result = await Installer.InstallAsync(root, launcherZip, gameZip, info, p3, log, true, ct);
            _lastResult = result;
            _settings.InstallRoot = result.Root;
            string gameDir = Path.Combine(result.Root, "game");
            if (Directory.Exists(gameDir)) _settings.GameDir = gameDir;
            AppStore.SaveSettings(_settings);
            SetDownloadProgress(100);
            _lblStats.Text = "";
            SetStep(3, StepState.Done, $"已安装到 {result.Root} · 需要准备资源后即可启动");
            _lblStatus.Text = "安装完成";
            LogDownload("全部完成！首次使用请先运行一次官方启动器并点击「构建并游玩」，让它从正版 Minecraft 准备资源。");
            success = true;
            SetDownloadRunningUi(false);
            RefreshHome();
            RefreshSettings();

            var go = MessageBox.Show(this,
                $"Horizon 下载安装完成！\n\n版本：Nightly {info.Date} · {info.Sha7}（Minecraft {_gameVersion}）\n目录：{result.Root}\n\n是否现在打开 Horizon 官方启动器完成资源准备 / 正版登录？",
                "HMD Launcher", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (go == DialogResult.Yes) OpenOfficialLauncher();
        }
        catch (OperationCanceledException)
        {
            SetStep(_currentStep, StepState.Pending, "已取消");
            _lblStatus.Text = "已取消";
            _lblStats.Text = "";
            SetDownloadProgress(0);
            LogDownload("已取消本次下载安装");
            SetDownloadRunningUi(false);
        }
        catch (Exception ex)
        {
            SetStep(_currentStep, StepState.Error, $"失败：{DownloadEngine.ShortError(ex)}");
            _lblStatus.Text = "安装失败";
            _lblStats.Text = "";
            LogDownload($"错误：{ex.Message}");
            SetDownloadRunningUi(false);
            MessageBox.Show(this,
                $"操作失败：\n{ex.Message}\n\n可以查看下方日志了解详情，然后点击“开始下载并安装”重试。",
                "HMD Launcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            if (success)
            {
                DownloadEngine.TryDelete(launcherZip);
                DownloadEngine.TryDelete(gameZip);
            }
        }
    }

    private void OnTransfer(TransferProgress p, double stepBase, double stepWeight)
    {
        PostToUi(() =>
        {
            if (p.TotalBytes is > 0)
            {
                double frac = (double)p.BytesReceived / p.TotalBytes.Value;
                SetDownloadProgress(stepBase + Math.Clamp(frac, 0, 1) * stepWeight);
                var sb = new StringBuilder();
                sb.Append($"{DownloadEngine.FormatSize(p.BytesReceived)} / {DownloadEngine.FormatSize(p.TotalBytes.Value)}");
                if (p.BytesPerSecond > 1)
                {
                    sb.Append($"  ·  {DownloadEngine.FormatSize((long)p.BytesPerSecond)}/s");
                    double remain = (p.TotalBytes.Value - p.BytesReceived) / p.BytesPerSecond;
                    if (remain > 0 && remain < 86400)
                        sb.Append($"  ·  剩余 {(int)(remain / 60):00}:{(int)(remain % 60):00}");
                }
                _lblStats.Text = sb.ToString();
            }
            else
            {
                _lblStats.Text = $"已下载 {DownloadEngine.FormatSize(p.BytesReceived)}" +
                                (p.BytesPerSecond > 1 ? $"  ·  {DownloadEngine.FormatSize((long)p.BytesPerSecond)}/s" : "");
            }
        });
    }

    private void OpenOfficialLauncher()
    {
        try
        {
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(_settings.InstallRoot))
                candidates.Add(Path.Combine(_settings.InstallRoot, "Horizon Launcher", "horizon-launcher.exe"));
            try
            {
                string? launcherRoot = Installer.ExistingLauncherRoot();
                if (!string.IsNullOrWhiteSpace(launcherRoot))
                {
                    string? parent = Directory.GetParent(launcherRoot.TrimEnd('\\', '/'))?.FullName;
                    if (parent is not null) candidates.Add(Path.Combine(parent, "Horizon Launcher", "horizon-launcher.exe"));
                }
            }
            catch { }
            candidates.Add(@"F:\rustmc\Horizon Launcher\horizon-launcher.exe");
            string? exe = candidates.FirstOrDefault(File.Exists);
            if (exe is null)
            {
                MessageBox.Show(this, "找不到官方 Horizon 启动器。\n请先在「下载安装」页安装，或手动打开官方启动器。",
                    "HMD Launcher", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                WorkingDirectory = Path.GetDirectoryName(exe)!,
                UseShellExecute = true,
            });
            LogDownload("已打开 Horizon 官方启动器：" + exe);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "无法启动官方启动器：" + ex.Message, "HMD Launcher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
