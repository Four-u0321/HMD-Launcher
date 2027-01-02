using System.Drawing;
using System.Drawing.Drawing2D;

namespace HMDLauncher;

internal static class Theme
{
    public static readonly Color Bg = Color.FromArgb(7, 11, 18);
    public static readonly Color Panel = Color.FromArgb(15, 24, 41);
    public static readonly Color Panel2 = Color.FromArgb(19, 31, 53);
    public static readonly Color Border = Color.FromArgb(29, 44, 71);
    public static readonly Color Input = Color.FromArgb(8, 14, 25);
    public static readonly Color Text = Color.FromArgb(238, 243, 251);
    public static readonly Color Muted = Color.FromArgb(134, 152, 182);
    public static readonly Color Accent = Color.FromArgb(124, 92, 255);
    public static readonly Color Accent2 = Color.FromArgb(57, 198, 255);
    public static readonly Color Success = Color.FromArgb(53, 214, 160);
    public static readonly Color Danger = Color.FromArgb(255, 107, 122);
    public static readonly Color Warn = Color.FromArgb(255, 191, 90);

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

    /// <summary>按设计点数（96 DPI 下的 pt）创建随界面整体缩放的像素字体，避免系统 DPI 与控件布局不同步。</summary>
    public static Font F(float designPoints, FontStyle style = FontStyle.Regular) =>
        new(UiFamily, Math.Max(1f, designPoints * 96f / 72f * UiScale.Scale), style, GraphicsUnit.Pixel);

    public static Font MonoF(float designPoints, FontStyle style = FontStyle.Regular) =>
        new(MonoFamily, Math.Max(1f, designPoints * 96f / 72f * UiScale.Scale), style, GraphicsUnit.Pixel);

    public static readonly Font FontUi = F(9.5f, FontStyle.Regular);
    public static readonly Font FontUiBold = F(9.5f, FontStyle.Bold);
    public static readonly Font FontSmall = F(8.5f, FontStyle.Regular);
    public static readonly Font FontSmallBold = F(8.5f, FontStyle.Bold);
    public static readonly Font FontInput = F(10.5f, FontStyle.Regular);
    public static readonly Font FontTitle = F(21f, FontStyle.Bold);
    public static readonly Font FontSub = F(10f, FontStyle.Regular);
    public static readonly Font FontStep = F(10f, FontStyle.Bold);
    public static readonly Font FontButton = F(10f, FontStyle.Bold);
    public static readonly Font FontMono = MonoF(9f, FontStyle.Regular);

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