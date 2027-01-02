using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace HMDLauncher;

internal enum StepState
{
    Pending,
    Running,
    Done,
    Error,
}

/// <summary>A single install step: state icon, title and a detail line underneath.</summary>
internal sealed class StepRow : Control
{
    private StepState _state = StepState.Pending;
    private string _title = "";
    private string _detail = "";
    private int _number = 1;

    public StepRow()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Panel;
        Font = Theme.FontUi;
        Height = 48;
        TabStop = false;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Number
    {
        get => _number;
        set { _number = value; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowConnector { get; set; } = true;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public StepState State
    {
        get => _state;
        set { if (_state != value) { _state = value; Invalidate(); } }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Title
    {
        get => _title;
        set { _title = value ?? ""; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Detail
    {
        get => _detail;
        set { _detail = value ?? ""; Invalidate(); }
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? Theme.Bg);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        float sk = Math.Max(1f, Height / 48f);
        float cx = 24f * sk, cy = Height / 2f, r = 12f * sk;
        var circle = new RectangleF(cx - r, cy - r, r * 2, r * 2);

        if (ShowConnector)
        {
            using var line = new Pen(_state == StepState.Done ? Color.FromArgb(90, Theme.Success) : Color.FromArgb(34, 43, 60), 2f);
            g.DrawLine(line, cx, cy + r + 4f, cx, Height + 1f);
        }

        switch (_state)
        {
            case StepState.Pending:
                using (var b = new SolidBrush(Theme.Panel2))
                    g.FillEllipse(b, circle);
                using (var p = new Pen(Theme.Border, 1.4f))
                    g.DrawEllipse(p, circle);
                if (_number > 0)
                {
                    using var nb = new SolidBrush(Color.FromArgb(112, 126, 148));
                    using var nsf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    g.DrawString(_number.ToString(), Theme.FontSmallBold, nb, new RectangleF(circle.X, circle.Y - 0.5f, circle.Width, circle.Height), nsf);
                }
                break;
            case StepState.Running:
                using (var b = new SolidBrush(Color.FromArgb(48, 124, 92, 255)))
                    g.FillEllipse(b, circle);
                using (var p = new Pen(Theme.Accent, 2.2f))
                    g.DrawEllipse(p, circle);
                using (var b = new SolidBrush(Theme.Text))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString("…", Theme.FontSmallBold, b, new RectangleF(circle.X, circle.Y - 2f, circle.Width, circle.Height), sf);
                break;
            case StepState.Done:
                using (var b = new SolidBrush(Color.FromArgb(40, 63, 185, 128)))
                    g.FillEllipse(b, circle);
                using (var p = new Pen(Theme.Success, 1.8f))
                    g.DrawEllipse(p, circle);
                using (var p = new Pen(Theme.Success, 2.3f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(p, new[]
                    {
                        new PointF(cx - 5.4f, cy + 0.2f),
                        new PointF(cx - 1.6f, cy + 4.0f),
                        new PointF(cx + 5.8f, cy - 4.2f),
                    });
                break;
            case StepState.Error:
                using (var b = new SolidBrush(Color.FromArgb(48, 248, 81, 73)))
                    g.FillEllipse(b, circle);
                using (var p = new Pen(Theme.Danger, 1.8f))
                    g.DrawEllipse(p, circle);
                using (var p = new Pen(Theme.Danger, 2.3f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawLine(p, cx - 4.6f, cy - 4.6f, cx + 4.6f, cy + 4.6f);
                    g.DrawLine(p, cx + 4.6f, cy - 4.6f, cx - 4.6f, cy + 4.6f);
                }
                break;
        }

        float tx = 50f * sk;
        bool compact = Height < 44;
        float titleY = compact ? 0f : 5f * sk;
        float detailY = compact ? 18f : 26f * sk;
        var titleColor = _state == StepState.Pending ? Color.FromArgb(176, 189, 208) : Theme.Text;
        using (var b = new SolidBrush(titleColor))
            g.DrawString(_title, Theme.FontStep, b, tx, titleY);

        if (!string.IsNullOrEmpty(_detail))
        {
            using var b = new SolidBrush(_state == StepState.Error ? Color.FromArgb(255, 132, 124) : Theme.Muted);
            using var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            var rect = new RectangleF(tx, detailY, Math.Max(10, Width - tx - 8), compact ? Height - detailY - 1 : 20f * sk);
            g.DrawString(_detail, Theme.FontSmall, b, rect, sf);
        }
    }

    protected override void OnBackColorChanged(EventArgs e)
    {
        base.OnBackColorChanged(e);
        Invalidate();
    }
}

/// <summary>A flat rounded progress bar with a violet-to-cyan gradient.</summary>
internal sealed class FlatProgressBar : Control
{
    private double _value;

    public FlatProgressBar()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Height = 14;
        TabStop = false;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public double Value
    {
        get => _value;
        set
        {
            var v = Math.Clamp(value, 0, 100);
            if (Math.Abs(v - _value) > 0.001)
            {
                _value = v;
                Invalidate();
            }
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        float h = Math.Min(UiScale.SF(9f), Math.Max(2f, Height - 2f));
        var track = new RectangleF(0, (Height - h) / 2f, Width - 0.5f, h);
        using (var path = Theme.RoundRect(track, h / 2f))
        using (var b = new SolidBrush(Theme.Panel2))
            g.FillPath(b, path);

        if (_value > 0.2)
        {
            float w = (float)Math.Max(h, (Width - 0.5f) * _value / 100.0);
            var fill = new RectangleF(0, track.Y, Math.Min(w, track.Width), h);
            using var path = Theme.RoundRect(fill, h / 2f);
            using var brush = new LinearGradientBrush(track, Theme.Accent, Theme.Accent2, LinearGradientMode.Horizontal);
            g.FillPath(brush, path);
            if (_value >= 99.95)
            {
                using var glow = new SolidBrush(Color.FromArgb(60, 255, 255, 255));
                g.FillEllipse(glow, fill.Right - UiScale.SF(16f), track.Y - 1, UiScale.SF(12f), UiScale.SF(12f));
            }
        }
    }
}

/// <summary>Rounded card panel with a subtle glass gradient and top highlight.</summary>
internal sealed class CardPanel : Panel
{
    public int Radius { get; set; } = 16;
    private Color _fill = Theme.Panel;
    private Color _stroke = Theme.Border;

    public Color Fill
    {
        get => _fill;
        set { _fill = value; BackColor = value; Invalidate(); }
    }

    public Color Stroke
    {
        get => _stroke;
        set { _stroke = value; Invalidate(); }
    }

    public CardPanel()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        // 仅在整卡重绘时清理圆角外的父背景；透明子控件局部重绘时不要先把卡片内容擦成父背景
        if (e.ClipRectangle.Width >= Width && e.ClipRectangle.Height >= Height)
            g.Clear(Parent?.BackColor ?? Theme.Bg);
        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = Theme.RoundRect(rect, Radius);
        var top = Theme.Blend(_fill, Color.White, 0.05f);
        using (var fill = new LinearGradientBrush(new RectangleF(0, 0, Math.Max(1, Width), Math.Max(1, Height)), top, _fill, LinearGradientMode.Vertical))
            g.FillPath(fill, path);
        using (var pen = new Pen(_stroke, 1f))
            g.DrawPath(pen, path);
        if (Width > Radius * 2 + 10 && Height > 6)
        {
            using var hl = new Pen(Color.FromArgb(24, 255, 255, 255), 1f);
            g.DrawLine(hl, Radius + 2, 1.8f, Width - Radius - 2, 1.8f);
        }
    }
}

/// <summary>Flat button with hover / pressed / disabled look.</summary>
internal sealed class FlatButton : Button
{
    private bool _hover;
    private bool _down;
    private Color _base;
    private Color _hoverColor;
    private Color _downColor;

    public FlatButton(string text, Color baseColor, Color hoverColor, Color downColor, Color foreColor)
    {
        Text = text;
        _base = baseColor;
        _hoverColor = hoverColor;
        _downColor = downColor;
        ForeColor = foreColor;
        BackColor = baseColor;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        FlatAppearance.MouseOverBackColor = Color.Transparent;
        FlatAppearance.MouseDownBackColor = Color.Transparent;
        Font = Theme.FontButton;
        Cursor = Cursors.Hand;
        UseVisualStyleBackColor = false;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint, true);
        TabStop = true;
    }

    public bool Primary { get; set; }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs mevent) { _down = true; Invalidate(); base.OnMouseDown(mevent); }
    protected override void OnMouseUp(MouseEventArgs mevent) { _down = false; Invalidate(); base.OnMouseUp(mevent); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Bg);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        Color fill;
        if (!Enabled)
            fill = Color.FromArgb(27, 33, 47);
        else if (_down)
            fill = _downColor;
        else if (_hover)
            fill = _hoverColor;
        else
            fill = _base;

        using (var path = Theme.RoundRect(rect, UiScale.SF(10f)))
        {
            if (Primary && Enabled)
            {
                var from = _hover ? _hoverColor : _base;
                var to = _hover ? Theme.Accent2 : _hoverColor;
                using var brush = new LinearGradientBrush(rect, from, to, LinearGradientMode.Horizontal);
                g.FillPath(brush, path);
                using var hl = new Pen(Color.FromArgb(50, 255, 255, 255), 1f);
                g.DrawLine(hl, UiScale.SF(12f), 2f, Width - UiScale.SF(12f), 2f);
            }
            else
            {
                using var brush = new SolidBrush(fill);
                g.FillPath(brush, path);
                var borderColor = !Enabled
                    ? Color.FromArgb(30, 36, 49)
                    : (_hover ? Color.FromArgb(205, Theme.Accent2) : Theme.Border);
                using var pen = new Pen(borderColor, 1f);
                g.DrawPath(pen, path);
            }
        }

        var fore = Enabled ? ForeColor : Color.FromArgb(95, 106, 124);
        using var textBrush = new SolidBrush(fore);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(Text, Font, textBrush, new RectangleF(0, -1, Width, Height), sf);

        if (Focused && Enabled)
        {
            var focus = new RectangleF(UiScale.SF(3f), UiScale.SF(3f), Width - UiScale.SF(7f), Height - UiScale.SF(7f));
            using var path = Theme.RoundRect(focus, UiScale.SF(8f));
            using var pen = new Pen(Color.FromArgb(120, 255, 255, 255), 1f) { DashStyle = DashStyle.Dot };
            g.DrawPath(pen, path);
        }
    }
}

/// <summary>Modern pill toggle switch with a violet-to-cyan track when enabled.</summary>
internal sealed class FlatToggle : Control
{
    private bool _checked;
    private bool _hover;

    public FlatToggle()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = Theme.FontUi;
        Height = 30;
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.CheckButton;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            Invalidate();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? CheckedChanged;

    protected override void OnClick(EventArgs e)
    {
        if (Enabled) Checked = !Checked;
        base.OnClick(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Enabled && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter))
        {
            Checked = !Checked;
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (Parent is null) { e.Graphics.Clear(BackColor); return; }
        var g = e.Graphics;
        var state = g.Save();
        try
        {
            g.TranslateTransform(-Left, -Top);
            InvokePaintBackground(Parent, new PaintEventArgs(g, new Rectangle(Left, Top, Width, Height)));
        }
        finally { g.Restore(state); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        float tk = Math.Max(1f, Height / 30f);
        float w = 46f * tk, h = 24f * tk;
        float x = 1f * tk, y = (Height - h) / 2f;
        var track = new RectangleF(x, y, w, h);

        if (_checked && Enabled)
        {
            using var path = Theme.RoundRect(track, h / 2f);
            using var brush = new LinearGradientBrush(new RectangleF(x - 1, y - 1, w + 2, h + 2), Theme.Accent, Theme.Accent2, LinearGradientMode.Horizontal);
            g.FillPath(brush, path);
        }
        else
        {
            using var path = Theme.RoundRect(track, h / 2f);
            using var fill = new SolidBrush(_hover && Enabled ? Color.FromArgb(32, 40, 56) : Theme.Panel2);
            g.FillPath(fill, path);
            var border = !Enabled ? Color.FromArgb(30, 36, 49) : (_hover ? Theme.Accent : Theme.Border);
            using var pen = new Pen(border, 1.4f);
            g.DrawPath(pen, path);
        }

        float knobSize = h - 6f * tk;
        float knobX = _checked ? x + w - knobSize - 3f * tk : x + 3f * tk;
        float knobY = y + 3f * tk;
        using (var shadow = new SolidBrush(Color.FromArgb(55, 0, 0, 0)))
            g.FillEllipse(shadow, knobX, knobY + 1.2f * tk, knobSize, knobSize);
        using (var knob = new SolidBrush(Enabled ? Color.White : Color.FromArgb(120, 132, 150)))
            g.FillEllipse(knob, knobX, knobY, knobSize, knobSize);

        float tx = w + 12f * tk;
        var fore = !Enabled ? Color.FromArgb(95, 106, 124) : Theme.Text;
        using (var b = new SolidBrush(fore))
        using (var sf = new StringFormat
        {
            Alignment = StringAlignment.Near,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap,
        })
        {
            g.DrawString(Text, Font, b, new RectangleF(tx, -1, Math.Max(10, Width - tx - 2), Height + 1), sf);
        }

        if (Focused && Enabled)
        {
            var focus = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using var pen = new Pen(Color.FromArgb(100, 255, 255, 255), 1f) { DashStyle = DashStyle.Dot };
            using var path = Theme.RoundRect(focus, UiScale.SF(8f));
            g.DrawPath(pen, path);
        }
    }
}


/// <summary>Dark flat drop-down select (replaces the light system ComboBox arrow).</summary>
internal sealed class FlatSelect : Control
{
    private readonly List<string> _items = new();
    private int _selectedIndex = -1;
    private bool _hover;

    public IReadOnlyList<string> Items => _items;
    public event EventHandler? SelectedIndexChanged;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            int v = _items.Count == 0 ? -1 : Math.Clamp(value, -1, _items.Count - 1);
            if (_selectedIndex == v) return;
            _selectedIndex = v;
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void AddItems(params string[] items)
    {
        _items.AddRange(items);
        Invalidate();
    }

    public void Clear()
    {
        _items.Clear();
        _selectedIndex = -1;
        Invalidate();
    }

    /// <summary>Replaces the whole list and selects the given index (none if out of range), raising one change event.</summary>
    public void SetItems(IEnumerable<string> items, int selectedIndex)
    {
        _items.Clear();
        _items.AddRange(items);
        _selectedIndex = _items.Count == 0 ? -1 : Math.Clamp(selectedIndex, -1, _items.Count - 1);
        Invalidate();
        SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
    }

    public FlatSelect()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Theme.Input;
        ForeColor = Theme.Text;
        Font = Theme.FontInput;
        Height = 32;
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (Parent is null) { e.Graphics.Clear(BackColor); return; }
        var g = e.Graphics;
        var state = g.Save();
        try
        {
            g.TranslateTransform(-Left, -Top);
            InvokePaintBackground(Parent, new PaintEventArgs(g, new Rectangle(Left, Top, Width, Height)));
        }
        finally { g.Restore(state); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var path = Theme.RoundRect(rect, UiScale.SF(9f)))
        using (var fill = new SolidBrush(Enabled ? Theme.Input : Color.FromArgb(20, 26, 38)))
            g.FillPath(fill, path);
        using (var path = Theme.RoundRect(rect, UiScale.SF(9f)))
        using (var pen = new Pen(!Enabled ? Color.FromArgb(30, 36, 49) : (_hover ? Theme.Accent : Color.FromArgb(48, 60, 82)), 1f))
            g.DrawPath(pen, path);

        // Chevron
        using var cp = new Pen(Enabled ? Theme.Accent2 : Color.FromArgb(80, 92, 112), 1.8f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round,
        };
        float cx = Width - UiScale.SF(18f), cy = Height / 2f - UiScale.SF(1f);
        g.DrawLines(cp, new[] { new PointF(cx - UiScale.SF(4.5f), cy - UiScale.SF(2f)), new PointF(cx, cy + UiScale.SF(2.6f)), new PointF(cx + UiScale.SF(4.5f), cy - UiScale.SF(2f)) });

        if (Focused && Enabled)
        {
            using var fp = new Pen(Color.FromArgb(110, Theme.Accent2), 1f) { DashStyle = DashStyle.Dot };
            using var path = Theme.RoundRect(rect, UiScale.SF(9f));
            g.DrawPath(fp, path);
        }

        string text = _selectedIndex >= 0 && _selectedIndex < _items.Count ? _items[_selectedIndex] : "";
        var textRect = new Rectangle(UiScale.S(12), 0, Math.Max(0, Width - UiScale.S(36)), Height);
        TextRenderer.DrawText(g, text, Font, textRect, Enabled ? Color.FromArgb(233, 238, 247) : Color.FromArgb(110, 122, 142),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
            TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); if (IsHandleCreated) Update(); base.OnEnabledChanged(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left) ShowMenu();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Enabled && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter || e.KeyCode == Keys.Down && e.Alt))
        {
            ShowMenu();
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    private SelectPopup? _popup;

    private void ShowMenu()
    {
        if (!Enabled || _items.Count == 0) return;
        if (_popup is not null && !_popup.IsDisposed) { _popup.Close(); return; }
        var popup = new SelectPopup(_items, _selectedIndex, Width, i => SelectedIndex = i);
        _popup = popup;
        popup.FormClosed += (_, _) => { if (ReferenceEquals(_popup, popup)) _popup = null; };
        var p = PointToScreen(new Point(0, Height + 4));
        var screen = Screen.FromControl(this).WorkingArea;
        if (p.Y + popup.Height > screen.Bottom)
            p.Y = Math.Max(screen.Top, PointToScreen(new Point(0, 0)).Y - popup.Height - 4);
        if (p.X + popup.Width > screen.Right)
            p.X = Math.Max(screen.Left, screen.Right - popup.Width - 4);
        popup.Location = p;
        popup.Show(FindForm());
        popup.Activate();
    }
}

/// <summary>Dark custom popup list used by FlatSelect.</summary>
internal sealed class SelectPopup : Form
{
    private static readonly int ItemHeight = UiScale.S(32);
    private static readonly int Pad = UiScale.S(4);
    private const int MaxVisible = 10;
    private readonly IReadOnlyList<string> _items;
    private readonly int _selected;
    private readonly Action<int> _onPick;
    private int _hover = -1;
    private int _scroll;
    private readonly int _visibleCount;

    public SelectPopup(IReadOnlyList<string> items, int selected, int width, Action<int> onPick)
    {
        _items = items;
        _selected = selected;
        _onPick = onPick;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(19, 25, 36);
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Width = Math.Max(UiScale.S(140), width);
        _visibleCount = Math.Min(Math.Max(1, items.Count), MaxVisible);
        Height = _visibleCount * ItemHeight + Pad * 2;
        KeyPreview = true;
    }

    private void EnsureVisible(int index)
    {
        if (index < 0) return;
        if (index < _scroll) _scroll = index;
        else if (index >= _scroll + _visibleCount) _scroll = index - _visibleCount + 1;
        _scroll = Math.Clamp(_scroll, 0, Math.Max(0, _items.Count - _visibleCount));
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _hover = _selected;
        EnsureVisible(_hover);
        Invalidate();
        Activate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.FromArgb(19, 25, 36));
        using (var border = new Pen(Color.FromArgb(56, 68, 94), 1f))
            g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);

        for (int row = 0; row < _visibleCount; row++)
        {
            int i = _scroll + row;
            if (i < 0 || i >= _items.Count) break;
            var r = new Rectangle(Pad, Pad + row * ItemHeight, Width - Pad * 2, ItemHeight);
            if (i == _hover)
            {
                using var path = Theme.RoundRect(new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2), UiScale.SF(7f));
                using var bg = new SolidBrush(i == _selected ? Color.FromArgb(86, 124, 92, 255) : Color.FromArgb(46, 124, 92, 255));
                g.FillPath(bg, path);
            }
            var font = i == _selected ? Theme.FontUiBold : Theme.FontUi;
            var color = i == _selected ? Color.FromArgb(176, 236, 250) : Color.FromArgb(233, 238, 247);
            int hpad = UiScale.S(10);
            TextRenderer.DrawText(g, _items[i], font, new Rectangle(r.X + hpad, r.Y, r.Width - hpad * 2, r.Height), color,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }

        if (_items.Count > _visibleCount)
        {
            // 细滚动条，提示还有更多版本
            float trackX = Width - UiScale.SF(5.5f);
            float trackY = Pad + UiScale.SF(2f), trackH = Height - Pad * 2 - UiScale.SF(4f);
            using (var tb = new SolidBrush(Color.FromArgb(32, 40, 56)))
                g.FillRectangle(tb, trackX, trackY, UiScale.SF(2.5f), trackH);
            float thumbH = Math.Max(UiScale.SF(18f), trackH * _visibleCount / _items.Count);
            float thumbY = trackY + (trackH - thumbH) * (_scroll / (float)Math.Max(1, _items.Count - _visibleCount));
            using var th = new SolidBrush(Color.FromArgb(120, 140, 170));
            using var path = Theme.RoundRect(new RectangleF(trackX, thumbY, UiScale.SF(2.5f), thumbH), UiScale.SF(1.25f));
            g.FillPath(th, path);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int row = (e.Y - Pad) / ItemHeight;
        int idx = (row >= 0 && row < _visibleCount) ? _scroll + row : -1;
        if (idx < 0 || idx >= _items.Count) idx = -1;
        if (idx != _hover) { _hover = idx; Invalidate(); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (_items.Count > _visibleCount)
        {
            int next = Math.Clamp(_scroll - Math.Sign(e.Delta), 0, _items.Count - _visibleCount);
            if (next != _scroll)
            {
                _scroll = next;
                Invalidate();
            }
        }
        base.OnMouseWheel(e);
    }

    protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            int row = (e.Y - Pad) / ItemHeight;
            int idx = (row >= 0 && row < _visibleCount) ? _scroll + row : -1;
            if (idx >= 0 && idx < _items.Count)
            {
                _onPick(idx);
                Close();
                return;
            }
        }
        else if (e.Button == MouseButtons.Right)
        {
            Close();
        }
        base.OnMouseUp(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) { Close(); return; }
        if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
        {
            if (_hover >= 0 && _hover < _items.Count) _onPick(_hover);
            Close();
            return;
        }
        if (e.KeyCode == Keys.Down) { _hover = Math.Min(_items.Count - 1, _hover + 1); EnsureVisible(_hover); Invalidate(); e.Handled = true; }
        else if (e.KeyCode == Keys.Up) { _hover = Math.Max(0, _hover - 1); EnsureVisible(_hover); Invalidate(); e.Handled = true; }
        else if (e.KeyCode == Keys.PageDown) { _hover = Math.Min(_items.Count - 1, _hover + _visibleCount); EnsureVisible(_hover); Invalidate(); e.Handled = true; }
        else if (e.KeyCode == Keys.PageUp) { _hover = Math.Max(0, _hover - _visibleCount); EnsureVisible(_hover); Invalidate(); e.Handled = true; }
        base.OnKeyDown(e);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        Close();
    }
}

internal sealed class DarkMenuColors : ProfessionalColorTable
{
    public override Color SeparatorDark => Color.FromArgb(46, 58, 80);
    public override Color SeparatorLight => Color.FromArgb(46, 58, 80);
    public override Color MenuItemPressedGradientBegin => Color.FromArgb(70, 124, 92, 255);
    public override Color MenuItemPressedGradientEnd => Color.FromArgb(70, 124, 92, 255);
    public override Color MenuBorder => Color.FromArgb(52, 64, 88);
    public override Color ToolStripBorder => Color.FromArgb(52, 64, 88);
    public override Color ToolStripGradientBegin => Color.FromArgb(19, 25, 36);
    public override Color ToolStripGradientMiddle => Color.FromArgb(19, 25, 36);
    public override Color ToolStripGradientEnd => Color.FromArgb(19, 25, 36);
    public override Color OverflowButtonGradientBegin => Color.FromArgb(19, 25, 36);
    public override Color OverflowButtonGradientMiddle => Color.FromArgb(19, 25, 36);
    public override Color OverflowButtonGradientEnd => Color.FromArgb(19, 25, 36);

    public override Color ToolStripDropDownBackground => Color.FromArgb(19, 25, 36);
    public override Color ImageMarginGradientBegin => Color.FromArgb(19, 25, 36);
    public override Color ImageMarginGradientMiddle => Color.FromArgb(19, 25, 36);
    public override Color ImageMarginGradientEnd => Color.FromArgb(19, 25, 36);
    public override Color MenuItemBorder => Color.FromArgb(110, 124, 92, 255);
    public override Color MenuItemSelected => Color.FromArgb(60, 124, 92, 255);
    public override Color MenuItemSelectedGradientBegin => Color.FromArgb(60, 124, 92, 255);
    public override Color MenuItemSelectedGradientEnd => Color.FromArgb(60, 124, 92, 255);
    public override Color CheckBackground => Color.FromArgb(124, 92, 255);
    public override Color CheckSelectedBackground => Color.FromArgb(143, 112, 255);
}


/// <summary>Small pill tab used inside a page (e.g. 下载安装 的子页面切换)。</summary>
internal sealed class SubTabButton : Control
{
    private readonly string _title;
    private bool _hover;
    private bool _selected;

    public bool Selected
    {
        get => _selected;
        set { if (_selected != value) { _selected = value; Invalidate(); } }
    }

    public SubTabButton(string title)
    {
        _title = title;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Bg;
        TabStop = false;
        Cursor = Cursors.Hand;
        MouseEnter += (_, _) => { _hover = true; Invalidate(); };
        MouseLeave += (_, _) => { _hover = false; Invalidate(); };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Bg);
        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var path = Theme.RoundRect(rect, UiScale.SF(10f)))
        {
            if (Selected)
            {
                using var brush = new LinearGradientBrush(rect,
                    Color.FromArgb(78, 124, 92, 255), Color.FromArgb(34, 34, 211, 238), LinearGradientMode.Horizontal);
                g.FillPath(brush, path);
                using var pen = new Pen(Color.FromArgb(118, 156, 138, 255), 1f);
                g.DrawPath(pen, path);
            }
            else if (_hover)
            {
                using var brush = new SolidBrush(Color.FromArgb(30, 36, 49));
                g.FillPath(brush, path);
                using var pen = new Pen(Color.FromArgb(58, 72, 98), 1f);
                g.DrawPath(pen, path);
            }
            else
            {
                using var brush = new SolidBrush(Color.FromArgb(19, 25, 36));
                g.FillPath(brush, path);
                using var pen = new Pen(Color.FromArgb(43, 52, 69), 1f);
                g.DrawPath(pen, path);
            }
        }
        using var f = Theme.F(9f, Selected ? FontStyle.Bold : FontStyle.Regular);
        using var b = new SolidBrush(Selected ? Color.White : (_hover ? Theme.Text : Color.FromArgb(178, 192, 212)));
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        g.DrawString(_title, f, b, new RectangleF(4, -1, Width - 8, Height), sf);
    }
}

/// <summary>ListBox with double buffering to stop owner-drawn rows from flickering while scrolling.</summary>
internal sealed class DoubleBufferedListBox : ListBox
{
    public DoubleBufferedListBox()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
    }
}
