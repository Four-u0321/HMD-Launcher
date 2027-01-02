using System.Drawing;
using System.Windows.Forms;

namespace HMDLauncher;

internal sealed class OfflineLoginDialog : Form
{
    private readonly TextBox _txtName = new();
    private readonly TextBox _txtSkin = new();
    private readonly FlatToggle _chkSlim = new();
    private readonly Label _lblUuid = new();

    public Account? Result { get; private set; }

    public OfflineLoginDialog()
    {
        Text = "离线登录 · HMD Launcher";
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(500, 330);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = Theme.FontUi;
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? null;

        var title = new Label
        {
            Text = "离线登录",
            Font = Theme.FontTitle,
            ForeColor = Theme.Text,
            AutoSize = true,
            Location = new Point(24, 18),
        };
        Controls.Add(title);

        var sub = MakeLabel("使用本地名称进入游戏，生成标准离线 UUID；可选手动指定皮肤。", Theme.FontSmall, Theme.Muted, 26, 58, 450, 20);
        Controls.Add(sub);

        Controls.Add(MakeLabel("玩家名称（1–16 位字母 / 数字 / 下划线）", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 26, 92, 430, 18));
        var nameBox = MakeTextBox(_txtName, 24, 112, 452);
        _txtName.PlaceholderText = "例如 Steve";
        _txtName.TextChanged += (_, _) => UpdateUuid();
        Controls.Add(nameBox);

        Controls.Add(MakeLabel("皮肤图片 PNG（64×64 或 64×32，可留空）", Theme.FontSmallBold, Color.FromArgb(154, 166, 186), 26, 158, 430, 18));
        var skinBox = MakeTextBox(_txtSkin, 24, 178, 360);
        _txtSkin.PlaceholderText = "选择皮肤文件…";
        Controls.Add(skinBox);
        var browse = new FlatButton("浏览…", Theme.Panel2, Color.FromArgb(34, 43, 60), Color.FromArgb(27, 34, 48), Theme.Text);
        browse.Bounds = new Rectangle(392, 176, 84, 32);
        browse.Click += (_, _) =>
        {
            using var ofd = new OpenFileDialog
            {
                Title = "选择皮肤 PNG",
                Filter = "PNG 图片 (*.png)|*.png|所有文件 (*.*)|*.*",
            };
            if (ofd.ShowDialog(this) == DialogResult.OK) _txtSkin.Text = ofd.FileName;
        };
        Controls.Add(browse);

        _chkSlim.Text = "细手臂模型（Slim / Alex）";
        _chkSlim.SetBounds(24, 226, 300, 28);
        Controls.Add(_chkSlim);

        _lblUuid.Font = Theme.FontSmall;
        _lblUuid.ForeColor = Theme.Accent2;
        _lblUuid.SetBounds(26, 262, 450, 18);
        _lblUuid.Text = "UUID：输入名称后自动生成";
        Controls.Add(_lblUuid);

        var cancel = new FlatButton("取消", Theme.Panel2, Color.FromArgb(34, 43, 60), Color.FromArgb(27, 34, 48), Theme.Text);
        cancel.Bounds = new Rectangle(278, 286, 90, 34);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(cancel);

        var ok = new FlatButton("添加离线账户", Theme.Accent, Color.FromArgb(143, 112, 255), Color.FromArgb(102, 74, 225), Color.White);
        ok.Bounds = new Rectangle(374, 286, 116, 34);
        ok.Click += (_, _) => Submit();
        Controls.Add(ok);
        AcceptButton = null;
        UiScale.Apply(this);
        _txtName.Focus();
    }

    private void UpdateUuid()
    {
        string name = _txtName.Text.Trim();
        _lblUuid.Text = OfflineUuid.ValidName(name)
            ? "UUID：" + OfflineUuid.Dash(OfflineUuid.ForName(name))
            : "UUID：名称需为 1–16 位字母、数字或下划线";
    }

    private void Submit()
    {
        string name = _txtName.Text.Trim();
        if (!OfflineUuid.ValidName(name))
        {
            MessageBox.Show(this, "玩家名称不合法：需要 1–16 位字母、数字或下划线。", "HMD Launcher",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        string? skin = null;
        string input = _txtSkin.Text.Trim().Trim('"');
        if (input.Length > 0)
        {
            if (!File.Exists(input))
            {
                MessageBox.Show(this, "找不到所选的皮肤文件。", "HMD Launcher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            try
            {
                using var img = Image.FromFile(input);
                if (img.Width != 64 || (img.Height != 64 && img.Height != 32))
                {
                    MessageBox.Show(this, "皮肤图片需要是 64×64 或 64×32 的 PNG。", "HMD Launcher",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }
            catch
            {
                MessageBox.Show(this, "皮肤图片无法读取，请选择有效的 PNG。", "HMD Launcher",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string uuid = OfflineUuid.ForName(name);
            string dest = Path.Combine(AppStore.SkinsDir, uuid + ".png");
            try
            {
                File.Copy(input, dest, overwrite: true);
                skin = dest;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "保存皮肤失败：" + ex.Message, "HMD Launcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
        }
        Result = new Account
        {
            Kind = AccountKind.Offline,
            Name = name,
            Uuid = OfflineUuid.ForName(name),
            SkinPath = skin,
            CapePath = null,
            Slim = _chkSlim.Checked,
            UpdatedAt = DateTime.Now,
        };
        DialogResult = DialogResult.OK;
        Close();
    }

    private static Label MakeLabel(string text, Font font, Color color, int x, int y, int w, int h) => new()
    {
        Text = text, Font = font, ForeColor = color, Location = new Point(x, y), Size = new Size(w, h),
        AutoEllipsis = true,
    };

    private static Panel MakeTextBox(TextBox box, int x, int y, int w)
    {
        var panel = new CardPanel
        {
            Bounds = new Rectangle(x, y, w, 34),
            Radius = 9,
            Fill = Theme.Input,
            Stroke = Color.FromArgb(42, 53, 72),
        };
        box.BorderStyle = BorderStyle.None;
        box.BackColor = Theme.Input;
        box.ForeColor = Theme.Text;
        box.Font = Theme.FontInput;
        box.SetBounds(10, 7, w - 20, 22);
        panel.Controls.Add(box);
        return panel;
    }
}

internal sealed class YggdrasilLoginDialog : Form
{
    private readonly TextBox _txtServer = new();
    private readonly TextBox _txtUser = new();
    private readonly TextBox _txtPassword = new();
    private readonly Label _lblStatus = new();
    private readonly FlatButton _btnLogin;
    private readonly FlatButton _btnCancel;

    public Account? Result { get; private set; }

    public YggdrasilLoginDialog()
    {
        Text = "第三方登录（LittleSkin / Yggdrasil）· HMD Launcher";
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(540, 420);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = Theme.FontUi;
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? null;

        var title = new Label
        {
            Text = "第三方登录",
            Font = Theme.FontTitle,
            ForeColor = Theme.Text,
            AutoSize = true,
            Location = new Point(24, 18),
        };
        Controls.Add(title);

        Controls.Add(new Label
        {
            Text = "兼容 LittleSkin 等 Yggdrasil / authlib-injector 认证服务器，保存角色 UUID 与皮肤。",
            Font = Theme.FontSmall,
            ForeColor = Theme.Muted,
            AutoEllipsis = true,
            Location = new Point(26, 58),
            Size = new Size(490, 20),
        });

        Controls.Add(MakeLabel("认证服务器地址（默认 LittleSkin）", 26, 90));
        Controls.Add(MakeTextBox(_txtServer, 24, 110, 492));
        _txtServer.Text = YggdrasilClient.DefaultServer;

        Controls.Add(MakeLabel("账号（邮箱 / 用户名）", 26, 156));
        Controls.Add(MakeTextBox(_txtUser, 24, 176, 492));

        var lblPassword = MakeLabel("密码（仅本次登录使用，不会保存）", 26, 222);
        lblPassword.Size = new Size(330, 18);
        Controls.Add(lblPassword);
        Controls.Add(MakeTextBox(_txtPassword, 24, 242, 492));
        _txtPassword.UseSystemPasswordChar = true;

        var chkShowPassword = new FlatToggle
        {
            Text = "显示密码",
            Font = Theme.FontSmall,
            Bounds = new Rectangle(384, 213, 132, 28),
        };
        chkShowPassword.CheckedChanged += (_, _) =>
        {
            _txtPassword.UseSystemPasswordChar = !chkShowPassword.Checked;
        };
        Controls.Add(chkShowPassword);
        chkShowPassword.BringToFront();

        var hint = new Label
        {
            Text = "提示：第一次使用请先在 skin 站注册并创建角色。启动器会下载角色的皮肤 / 披风，\n并用角色 UUID 启动游戏；密码不会被写入配置文件。",
            Font = Theme.FontSmall,
            ForeColor = Color.FromArgb(110, 124, 146),
            Location = new Point(26, 290),
            Size = new Size(490, 38),
        };
        Controls.Add(hint);

        _lblStatus.Font = Theme.FontSmall;
        _lblStatus.ForeColor = Theme.Accent2;
        _lblStatus.Location = new Point(26, 334);
        _lblStatus.Size = new Size(492, 20);
        _lblStatus.AutoEllipsis = true;
        Controls.Add(_lblStatus);

        _btnCancel = new FlatButton("取消", Theme.Panel2, Color.FromArgb(34, 43, 60), Color.FromArgb(27, 34, 48), Theme.Text);
        _btnCancel.Bounds = new Rectangle(304, 368, 92, 34);
        _btnCancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(_btnCancel);

        _btnLogin = new FlatButton("登录并获取皮肤", Theme.Accent, Color.FromArgb(143, 112, 255), Color.FromArgb(102, 74, 225), Color.White);
        _btnLogin.Bounds = new Rectangle(404, 368, 112, 34);
        _btnLogin.Click += async (_, _) => await LoginAsync();
        Controls.Add(_btnLogin);
        UiScale.Apply(this);
        _txtServer.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; _txtUser.Focus(); } };
        _txtUser.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; _txtPassword.Focus(); } };
        _txtPassword.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; _ = LoginAsync(); } };
    }

    private async Task LoginAsync()
    {
        if (_btnLogin.Enabled == false) return;
        _btnLogin.Enabled = false;
        _btnCancel.Enabled = false;
        _lblStatus.ForeColor = Theme.Accent2;
        _lblStatus.Text = "正在连接认证服务器并登录…";
        try
        {
            string server = _txtServer.Text.Trim();
            string user = _txtUser.Text.Trim();
            string pass = _txtPassword.Text;
            var account = await Task.Run(() => YggdrasilClient.AuthenticateAsync(server, user, pass, CancellationToken.None));
            Result = account;
            _lblStatus.ForeColor = Theme.Success;
            _lblStatus.Text = $"登录成功：{account.Name} · {account.UuidDashed}";
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            string message = ex.Message;
            if (message.Contains("账号或密码错误", StringComparison.Ordinal))
                message += "\n\n请确认：账号填的是 LittleSkin 注册邮箱，密码是 LittleSkin 密码；\n如果平时用 Passkey 或第三方登录，请先在 LittleSkin 网页设置 / 重置密码后再试。";
            _lblStatus.ForeColor = Theme.Danger;
            _lblStatus.Text = message.Length > 80 ? message[..80] + "…" : message;
            MessageBox.Show(this, message, "登录失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            if (!IsDisposed)
            {
                _btnLogin.Enabled = true;
                _btnCancel.Enabled = true;
            }
        }
    }

    private static Label MakeLabel(string text, int x, int y) => new()
    {
        Text = text,
        Font = Theme.FontSmallBold,
        ForeColor = Color.FromArgb(154, 166, 186),
        Location = new Point(x, y),
        Size = new Size(480, 18),
    };

    private static Panel MakeTextBox(TextBox box, int x, int y, int w)
    {
        var panel = new CardPanel
        {
            Bounds = new Rectangle(x, y, w, 34),
            Radius = 9,
            Fill = Theme.Input,
            Stroke = Color.FromArgb(42, 53, 72),
        };
        box.BorderStyle = BorderStyle.None;
        box.BackColor = Theme.Input;
        box.ForeColor = Theme.Text;
        box.Font = Theme.FontInput;
        box.SetBounds(10, 7, w - 20, 22);
        panel.Controls.Add(box);
        return panel;
    }
}

internal sealed class OfficialBindDialog : Form
{
    private readonly TextBox _txtId = new();
    private readonly Label _lblStatus = new();
    private readonly FlatButton _btnBind;
    private readonly FlatButton _btnCancel;

    public MojangProfileResult? Result { get; private set; }

    public OfficialBindDialog(string? initialId)
    {
        Text = "绑定正版账号 ID · HMD Launcher";
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(540, 348);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = Theme.FontUi;
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? null;

        Controls.Add(new Label
        {
            Text = "绑定正版账号 ID",
            Font = Theme.FontTitle,
            ForeColor = Theme.Text,
            AutoSize = true,
            Location = new Point(24, 18),
        });
        Controls.Add(new Label
        {
            Text = "输入 Minecraft Java 版正版游戏名或 UUID，读取公开档案中的皮肤与披风。",
            Font = Theme.FontSmall,
            ForeColor = Theme.Muted,
            AutoEllipsis = true,
            Location = new Point(26, 58),
            Size = new Size(490, 20),
        });

        Controls.Add(new Label
        {
            Text = "正版账号 ID（游戏名 / 32 位 UUID）",
            Font = Theme.FontSmallBold,
            ForeColor = Color.FromArgb(154, 166, 186),
            Location = new Point(26, 96),
            Size = new Size(480, 18),
            AutoEllipsis = true,
        });
        var box = MakeTextBox(_txtId, 24, 116, 492);
        _txtId.PlaceholderText = "例如 Notch 或正版 UUID";
        _txtId.Text = string.IsNullOrWhiteSpace(initialId) ? "" : initialId.Trim();
        Controls.Add(box);

        var hint = new Label
        {
            Text = "提示：仅查询 Mojang 公开档案并下载皮肤 / 披风到本机，\n不会读取或保存你的 Microsoft 令牌；正版启动仍由 Horizon 官方启动器完成。",
            Font = Theme.FontSmall,
            ForeColor = Color.FromArgb(110, 124, 146),
            BackColor = Color.Transparent,
            Location = new Point(26, 164),
            Size = new Size(490, 40),
        };
        Controls.Add(hint);

        _lblStatus.Font = Theme.FontSmall;
        _lblStatus.ForeColor = Theme.Accent2;
        _lblStatus.Location = new Point(26, 220);
        _lblStatus.Size = new Size(492, 36);
        _lblStatus.AutoEllipsis = true;
        _lblStatus.Text = "绑定成功后，3D 皮肤预览会立即切换为你的正版皮肤与披风。";
        Controls.Add(_lblStatus);

        _btnCancel = new FlatButton("取消", Theme.Panel2, Color.FromArgb(34, 43, 60), Color.FromArgb(27, 34, 48), Theme.Text);
        _btnCancel.Bounds = new Rectangle(286, 296, 84, 34);
        _btnCancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(_btnCancel);

        _btnBind = new FlatButton("绑定并获取皮肤", Theme.Accent, Color.FromArgb(143, 112, 255), Color.FromArgb(102, 74, 225), Color.White);
        _btnBind.Bounds = new Rectangle(378, 296, 138, 34);
        _btnBind.Click += async (_, _) => await BindAsync();
        Controls.Add(_btnBind);

        UiScale.Apply(this);
        _txtId.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                _ = BindAsync();
            }
        };
        Shown += (_, _) => _txtId.Focus();
    }

    private async Task BindAsync()
    {
        if (!_btnBind.Enabled) return;
        string id = _txtId.Text.Trim();
        if (id.Length == 0)
        {
            _lblStatus.ForeColor = Theme.Danger;
            _lblStatus.Text = "请输入正版账号 ID（游戏名或 UUID）";
            _txtId.Focus();
            return;
        }
        _btnBind.Enabled = false;
        _btnCancel.Enabled = false;
        _lblStatus.ForeColor = Theme.Accent2;
        _lblStatus.Text = "正在读取 Mojang 公开档案并获取皮肤 / 披风…";
        try
        {
            var profile = await Task.Run(() => MojangProfileClient.FetchAsync(id, CancellationToken.None));
            Result = profile;
            _lblStatus.ForeColor = Theme.Success;
            _lblStatus.Text = $"绑定成功：{profile.Name}" + (profile.SkinPath is null ? "（未获取到皮肤，使用默认皮肤）" : "") +
                              (profile.SkinPath is not null && profile.CapePath is null ? "（该账号未设置披风）" : "");
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            string message = ex.Message;
            _lblStatus.ForeColor = Theme.Danger;
            _lblStatus.Text = message.Length > 96 ? message[..96] + "…" : message;
            MessageBox.Show(this, message, "绑定正版账号失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            if (!IsDisposed)
            {
                _btnBind.Enabled = true;
                _btnCancel.Enabled = true;
            }
        }
    }

    private static Panel MakeTextBox(TextBox box, int x, int y, int w)
    {
        var panel = new CardPanel
        {
            Bounds = new Rectangle(x, y, w, 34),
            Radius = 9,
            Fill = Theme.Input,
            Stroke = Color.FromArgb(42, 53, 72),
        };
        box.BorderStyle = BorderStyle.None;
        box.BackColor = Theme.Input;
        box.ForeColor = Theme.Text;
        box.Font = Theme.FontInput;
        box.SetBounds(10, 7, w - 20, 22);
        panel.Controls.Add(box);
        return panel;
    }
}
