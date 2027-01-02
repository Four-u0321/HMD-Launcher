using System.Drawing;
using System.Windows.Forms;

namespace HMDLauncher;

/// <summary>
/// 统一的界面缩放：以 96 DPI 逻辑像素绘制设计稿，再按当前屏幕 DPI 与可用工作区一次性缩放。
/// 这样高 DPI（125% / 150% / 200%）与小分辨率屏幕上，控件边界和字体始终同比例变化，不会出现文字溢出或重叠。
/// </summary>
internal static class UiScale
{
    public const float DesignWidth = 1212f;
    public const float DesignHeight = 780f;

    public static float Scale { get; private set; } = 1f;
    public static int Dpi { get; private set; } = 96;

    public static void Initialize()
    {
        int dpi = 96;
        try
        {
            using var g = Graphics.FromHwnd(IntPtr.Zero);
            dpi = (int)Math.Round(g.DpiX);
        }
        catch { }
        if (dpi < 72 || dpi > 480) dpi = 96;
        Dpi = dpi;

        Rectangle wa = Rectangle.Empty;
        try { wa = Screen.PrimaryScreen?.WorkingArea ?? Rectangle.Empty; } catch { }
        if (wa.Width < 640 || wa.Height < 480) wa = new Rectangle(0, 0, 1920, 1040);

        float dpiScale = dpi / 96f;
        // 预留一点边距，确保无边框窗口完整落在工作区内（任务栏、高分屏和小屏都不裁切）。
        float fitW = Math.Max(1, wa.Width - 16) / DesignWidth;
        float fitH = Math.Max(1, wa.Height - 16) / DesignHeight;
        Scale = Math.Clamp(Math.Min(dpiScale, Math.Min(fitW, fitH)), 0.6f, 4f);
    }

    public static int S(float value) => (int)Math.Round(value * Scale);
    public static float SF(float value) => value * Scale;
    public static Point SP(Point p) => new(S(p.X), S(p.Y));
    public static Size SZ(Size s) => new(Math.Max(1, S(s.Width)), Math.Max(1, S(s.Height)));
    public static Rectangle SR(Rectangle r) => new(S(r.X), S(r.Y), Math.Max(1, S(r.Width)), Math.Max(1, S(r.Height)));
    public static Padding Pad(Padding p) => new(S(p.Left), S(p.Top), S(p.Right), S(p.Bottom));

    /// <summary>把按 96 DPI 设计的窗体及其全部子控件按当前比例缩放一次。</summary>
    public static void Apply(Form form)
    {
        if (form is null) return;
        form.AutoScaleMode = AutoScaleMode.None;
        form.SuspendLayout();
        try
        {
            form.ClientSize = SZ(form.ClientSize);
            ScaleChildren(form);
        }
        finally
        {
            form.ResumeLayout(false);
        }
    }

    private static void ScaleChildren(Control parent)
    {
        foreach (Control c in parent.Controls)
        {
            c.SuspendLayout();
            try
            {
                if (c.Dock == DockStyle.None)
                {
                    c.Location = SP(c.Location);
                    if (!c.AutoSize) c.Size = SZ(c.Size);
                }
                if (c.Padding != Padding.Empty) c.Padding = Pad(c.Padding);
                if (c is ListBox lb && lb.DrawMode != DrawMode.Normal)
                    lb.ItemHeight = Math.Max(1, S(lb.ItemHeight));
                if (c is CardPanel card)
                    card.Radius = S(card.Radius);
                ScaleChildren(c);
            }
            finally
            {
                c.ResumeLayout(false);
            }
        }
    }
}
