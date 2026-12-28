using System.Drawing;
using System.Drawing.Drawing2D;

namespace HMDLauncher;

internal static class Theme
{
    public static readonly Color Bg = Color.FromArgb(13, 16, 23);
    public static readonly Color Panel = Color.FromArgb(20, 25, 35);
    public static readonly Color Panel2 = Color.FromArgb(26, 32, 45);
    public static readonly Color Border = Color.FromArgb(43, 52, 69);
    public static readonly Color Input = Color.FromArgb(15, 19, 28);
    public static readonly Color Text = Color.FromArgb(233, 238, 247);
    public static readonly Color Muted = Color.FromArgb(139, 152, 172);
    public static readonly Color Accent = Color.FromArgb(124, 92, 255);
    public static readonly Color Accent2 = Color.FromArgb(34, 211, 238);
    public static readonly Color Success = Color.FromArgb(63, 185, 128);
    public static readonly Color Danger = Color.FromArgb(248, 81, 73);
    public static readonly Color Warn = Color.FromArgb(210, 153, 34);

    /// <summary>UI 字体族：Win8+ 优先 Microsoft YaHei UI，Windows 7 回退到 Microsoft YaHei（微软雅黑）。</summary>
    public static readonly string UiFamily = PickFamily("Microsoft YaHei UI", "Microsoft YaHei", "Segoe UI", "Microsoft Sans Serif");
    public static readonly string MonoFamily = PickFamily("Consolas", "Courier New");

    private static string PickFamily(params string[] candidates)
    {
        foreach (var name in candidates)
        {
            try
            {
                using var ff = new FontFamily(name);
                if (!string.IsNullOrEmpty(ff.Name)) return name;
            }
            catch { /* 字体不存在时尝试下一个 */ }
        }
        return SystemFonts.DefaultFont.FontFamily.Name;
    }

    public static readonly Font FontUi = new(UiFamily, 9.5f, FontStyle.Regular);
    public static readonly Font FontUiBold = new(UiFamily, 9.5f, FontStyle.Bold);
    public static readonly Font FontSmall = new(UiFamily, 8.5f, FontStyle.Regular);
    public static readonly Font FontSmallBold = new(UiFamily, 8.5f, FontStyle.Bold);
    public static readonly Font FontInput = new(UiFamily, 10.5f, FontStyle.Regular);
    public static readonly Font FontTitle = new(UiFamily, 21f, FontStyle.Bold);
    public static readonly Font FontSub = new(UiFamily, 10f, FontStyle.Regular);
    public static readonly Font FontStep = new(UiFamily, 10f, FontStyle.Bold);
    public static readonly Font FontButton = new(UiFamily, 10f, FontStyle.Bold);
    public static readonly Font FontMono = new(MonoFamily, 9f, FontStyle.Regular);

    public static Color Blend(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb(
            (int)Math.Round(a.A + (b.A - a.A) * t),
            (int)Math.Round(a.R + (b.R - a.R) * t),
            (int)Math.Round(a.G + (b.G - a.G) * t),
            (int)Math.Round(a.B + (b.B - a.B) * t));
    }

    public static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = radius * 2f;
        if (d > r.Width) d = r.Width;
        if (d > r.Height) d = r.Height;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}