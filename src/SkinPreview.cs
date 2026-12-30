using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace HMDLauncher;

/// <summary>
/// 纯 GDI+ 的 Minecraft 皮肤 3D 预览：正交投影 + 平面贴图，支持拖动旋转、滚轮缩放、自动旋转。
/// 兼容 64×64（含第二层外套）与 64×32 旧版皮肤。
/// </summary>
internal sealed class SkinPreviewControl : Control
{
    private struct Vec3
    {
        public float X, Y, Z;
        public Vec3(float x, float y, float z) { X = x; Y = y; Z = z; }
    }

    private sealed class Face
    {
        public Vec3 P0, P1, P2, P3; // 贴图左上、右上、左下、右下对应的模型点
        public Vec3 Normal;
        public Rectangle Src;
        public bool Mirror;
    }

    private readonly List<Face> _baseFaces = new();
    private readonly List<Face> _overlayFaces = new();
    private readonly System.Windows.Forms.Timer _timer;
    private Bitmap _skin;
    private Bitmap? _cape;
    private Face? _capeFace;
    private bool _legacy;
    private bool _slim;
    private float _yaw = -0.46f;
    private float _pitch = 0.18f;
    private float _zoom = 1f;
    private bool _dragging;
    private Point _lastMouse;
    private bool _autoRotate = true;

    public SkinPreviewControl()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Theme.Panel;
        TabStop = true;
        Cursor = Cursors.Hand;
        _skin = BuildDefaultSkin();
        BuildModel();
        _timer = new System.Windows.Forms.Timer { Interval = 50 };
        _timer.Tick += (_, _) =>
        {
            if (!_dragging && _autoRotate && Visible && IsHandleCreated)
            {
                _yaw += 0.012f;
                Invalidate();
            }
        };
    }

    public void SetSkin(string? skinPath, bool slim)
    {
        _slim = slim;
        var next = LoadSkin(skinPath, out bool legacy);
        _legacy = legacy;
        _skin?.Dispose();
        _skin = next;
        BuildModel();
        Invalidate();
    }

    public void SetCape(string? capePath)
    {
        var next = LoadCape(capePath);
        _cape?.Dispose();
        _cape = next;
        BuildModel();
        Invalidate();
    }

    public void SetAutoRotate(bool enabled)
    {
        _autoRotate = enabled;
        if (!enabled) Invalidate();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!_timer.Enabled) _timer.Start();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        _timer.Enabled = Visible && IsHandleCreated;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Stop();
            _timer.Dispose();
            _skin.Dispose();
            _cape?.Dispose();
            _cape = null;
        }
        base.Dispose(disposing);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            _dragging = true;
            _autoRotate = false; // 用户手动拖动时暂停自动旋转，方便仔细查看
            _lastMouse = e.Location;
            Focus();
            Capture = true;
            Cursor = Cursors.SizeAll;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragging) return;
        int dx = e.X - _lastMouse.X;
        int dy = e.Y - _lastMouse.Y;
        _lastMouse = e.Location;
        _yaw += dx * 0.011f;
        _pitch = Math.Clamp(_pitch + dy * 0.0075f, -0.35f, 0.75f);
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left)
        {
            _dragging = false;
            Capture = false;
            Cursor = Cursors.Hand;
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        _zoom = Math.Clamp(_zoom + e.Delta * 0.0006f, 0.72f, 1.75f);
        Invalidate();
    }

    protected override void OnDoubleClick(EventArgs e)
    {
        base.OnDoubleClick(e);
        _yaw = -0.46f;
        _pitch = 0.18f;
        _zoom = 1f;
        _autoRotate = true;
        Invalidate();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Left) { _yaw -= 0.12f; Invalidate(); }
        else if (e.KeyCode == Keys.Right) { _yaw += 0.12f; Invalidate(); }
        else if (e.KeyCode == Keys.Up) { _pitch = Math.Clamp(_pitch + 0.08f, -0.35f, 0.75f); Invalidate(); }
        else if (e.KeyCode == Keys.Down) { _pitch = Math.Clamp(_pitch - 0.08f, -0.35f, 0.75f); Invalidate(); }
    }

    private static Bitmap LoadSkin(string? path, out bool legacy)
    {
        legacy = false;
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var src = new Bitmap(fs);
                if (src.Width == 64 && (src.Height == 64 || src.Height == 32))
                {
                    legacy = src.Height == 32;
                    var copy = new Bitmap(64, 64, PixelFormat.Format32bppArgb);
                    using var g = Graphics.FromImage(copy);
                    g.Clear(Color.Transparent);
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(src, new Rectangle(0, 0, 64, src.Height), 0, 0, 64, src.Height, GraphicsUnit.Pixel);
                    return copy;
                }
            }
        }
        catch { }
        return BuildDefaultSkin();
    }

    private static Bitmap? LoadCape(string? path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var src = new Bitmap(fs);
            if (src.Width != 64 || src.Height != 32) return null;
            return new Bitmap(src);
        }
        catch { return null; }
    }

    private static Bitmap BuildDefaultSkin()
    {
        var bmp = new Bitmap(64, 64, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;

        Color hair = Color.FromArgb(31, 38, 58);
        Color skin = Color.FromArgb(241, 201, 165);
        Color skinShade = Color.FromArgb(214, 170, 136);
        Color shirt = Color.FromArgb(110, 91, 255);
        Color shirtHi = Color.FromArgb(34, 211, 238);
        Color pants = Color.FromArgb(38, 46, 66);
        Color shoes = Color.FromArgb(222, 228, 240);
        Color eye = Color.FromArgb(24, 30, 46);

        void Fill(int x, int y, int w, int h, Color c)
        {
            using var b = new SolidBrush(c);
            g.FillRectangle(b, x, y, w, h);
        }

        // Head base (0,0)-(32,16)
        Fill(8, 0, 8, 8, hair);               // top
        Fill(16, 0, 8, 8, skinShade);         // bottom
        Fill(0, 8, 32, 8, skin);              // sides
        Fill(0, 8, 32, 3, hair);              // hair cap around sides
        Fill(8, 8, 8, 3, hair);               // front hair
        Fill(8, 11, 8, 5, skin);              // face
        Fill(10, 12, 1, 1, eye);
        Fill(13, 12, 1, 1, eye);
        Fill(11, 14, 2, 1, Color.FromArgb(176, 118, 108)); // mouth
        Fill(7, 12, 1, 2, hair);              // sideburn
        Fill(16, 12, 1, 2, hair);

        // Body base (16,16)-(40,32)
        Fill(16, 16, 24, 16, shirt);
        Fill(20, 16, 8, 4, shirtHi);          // top stripe
        Fill(20, 20, 8, 2, Color.FromArgb(141, 124, 255)); // collar area
        Fill(23, 20, 2, 5, shirtHi);          // front zip
        Fill(20, 29, 8, 3, pants);            // belt
        Fill(16, 29, 4, 3, pants);
        Fill(28, 29, 4, 3, pants);
        Fill(32, 29, 8, 3, pants);

        void Arm(int u, int v)
        {
            Fill(u, v, 16, 16, shirt);
            Fill(u, v, 16, 5, Color.FromArgb(139, 122, 255));
            // front skin forearm (front face at u+4, v+4, 4x12)
            Fill(u + 4, v + 8, 4, 8, skin);
            // right/left/back faces forearm
            Fill(u, v + 8, 4, 8, skin);
            Fill(u + 8, v + 8, 4, 8, skinShade);
            Fill(u + 12, v + 8, 4, 8, skin);
        }
        Arm(40, 16); // right arm
        Arm(32, 48); // left arm

        void Leg(int u, int v)
        {
            Fill(u, v, 16, 16, pants);
            Fill(u, v, 16, 4, Color.FromArgb(52, 62, 88));
            // shoes at bottom of side faces (v+13..v+16)
            Fill(u, v + 13, 16, 3, shoes);
            Fill(u + 4, v + 13, 4, 3, Color.FromArgb(188, 198, 218));
        }
        Leg(0, 16);  // right leg
        Leg(16, 48); // left leg

        return bmp;
    }

    private void BuildModel()
    {
        _baseFaces.Clear();
        _overlayFaces.Clear();
        _capeFace = null;

        // 头部：8×8×8，中心 y=12
        AddBox(new Vec3(0, 12, 0), 8, 8, 8, 0, 0, false, false, 0);
        if (!_legacy)
            AddBox(new Vec3(0, 12, 0), 8, 8, 8, 32, 0, false, true, 0.55f);

        // 身体：8×12×4，中心 y=2
        AddBox(new Vec3(0, 2, 0), 8, 12, 4, 16, 16, false, false, 0);
        if (!_legacy)
            AddBox(new Vec3(0, 2, 0), 8, 12, 4, 16, 32, false, true, 0.28f);

        float armW = (_slim && !_legacy) ? 3f : 4f;
        float armX = 4f + armW / 2f;

        // 角色右手在观察者左侧（-X）；面朝 +Z
        AddBox(new Vec3(-armX, 2, 0), armW, 12, 4, 40, 16, false, false, 0);
        if (!_legacy)
            AddBox(new Vec3(-armX, 2, 0), armW, 12, 4, 40, 32, false, true, 0.28f);

        if (_legacy)
        {
            // 64×32 旧皮肤：没有第二层；左臂/左腿由右臂/右腿贴图镜像而来。
            // 角色左臂在 +X，使用右臂 UV 并做左右镜像。
            AddBox(new Vec3(armX, 2, 0), 4, 12, 4, 40, 16, true, false, 0);
            AddBox(new Vec3(-2, -10, 0), 4, 12, 4, 0, 16, false, false, 0);
            AddBox(new Vec3(2, -10, 0), 4, 12, 4, 0, 16, true, false, 0);
        }
        else
        {
            AddBox(new Vec3(armX, 2, 0), armW, 12, 4, 32, 48, false, false, 0);
            AddBox(new Vec3(armX, 2, 0), armW, 12, 4, 48, 48, false, true, 0.28f);
            AddBox(new Vec3(2, -10, 0), 4, 12, 4, 16, 48, false, false, 0);
            AddBox(new Vec3(2, -10, 0), 4, 12, 4, 0, 48, false, true, 0.28f);
            AddBox(new Vec3(-2, -10, 0), 4, 12, 4, 0, 16, false, false, 0);
            AddBox(new Vec3(-2, -10, 0), 4, 12, 4, 0, 32, false, true, 0.28f);
        }

        // 披风：10×16 贴图（64×32 披风 PNG 左上区域），挂在肩后并垂到脚踝上方。
        // 从背面看时 +X 在观察者左侧，因此贴图左上角对应 +X。
        if (_cape is not null)
        {
            _capeFace = new Face
            {
                P0 = new Vec3(5f, 8.2f, -2.65f),
                P1 = new Vec3(-5f, 8.2f, -2.65f),
                P2 = new Vec3(5f, -7.8f, -2.65f),
                P3 = new Vec3(-5f, -7.8f, -2.65f),
                Normal = new Vec3(0, 0, -1),
                Src = new Rectangle(0, 0, 10, 16),
                Mirror = false,
            };
        }
    }

    private void AddBox(Vec3 center, float w, float h, float d, int u, int v,
        bool mirror, bool overlay, float inflate)
    {
        if (!overlay) inflate = 0;
        w += inflate * 2f;
        h += inflate * 2f;
        d += inflate * 2f;
        float hw = w / 2f, hh = h / 2f, hd = d / 2f;
        float cx = center.X, cy = center.Y, cz = center.Z;

        // 使用原始尺寸计算 UV 布局（inflate 不改变 UV）
        float uvW = w - inflate * 2f, uvH = h - inflate * 2f, uvD = d - inflate * 2f;
        int x0 = u + (int)uvD;
        int y0 = v + (int)uvD;

        void Add(Vec3 p0, Vec3 p1, Vec3 p2, Vec3 p3, int rx, int ry, int rw, int rh, Vec3 normal)
        {
            var f = new Face
            {
                P0 = p0, P1 = p1, P2 = p2, P3 = p3,
                Normal = normal,
                Src = new Rectangle(rx, ry, rw, rh),
                Mirror = mirror,
            };
            (overlay ? _overlayFaces : _baseFaces).Add(f);
        }

        // 皮肤 UV 面板：u 为角色右侧面，u+D+W 为角色左侧面。
        // +X 是角色左侧（使用左侧面板），-X 是角色右侧（使用右侧面板）；
        // 镜像肢体（旧版 64×32 的左臂/左腿）则需要把两侧面板对调后再水平翻转。
        int srcXPlus = mirror ? u : u + (int)uvD + (int)uvW;
        int srcXMinus = mirror ? u + (int)uvD + (int)uvW : u;

        // Front (+Z)
        Add(new Vec3(cx - hw, cy + hh, cz + hd), new Vec3(cx + hw, cy + hh, cz + hd),
            new Vec3(cx - hw, cy - hh, cz + hd), new Vec3(cx + hw, cy - hh, cz + hd),
            x0, y0, (int)uvW, (int)uvH, new Vec3(0, 0, 1));
        // Back (-Z)
        Add(new Vec3(cx + hw, cy + hh, cz - hd), new Vec3(cx - hw, cy + hh, cz - hd),
            new Vec3(cx + hw, cy - hh, cz - hd), new Vec3(cx - hw, cy - hh, cz - hd),
            u + (int)uvD + (int)uvW + (int)uvD, y0, (int)uvW, (int)uvH, new Vec3(0, 0, -1));
        // +X 面（角色左侧 / 或镜像后的外侧）
        Add(new Vec3(cx + hw, cy + hh, cz + hd), new Vec3(cx + hw, cy + hh, cz - hd),
            new Vec3(cx + hw, cy - hh, cz + hd), new Vec3(cx + hw, cy - hh, cz - hd),
            srcXPlus, y0, (int)uvD, (int)uvH, new Vec3(1, 0, 0));
        // -X 面（角色右侧 / 或镜像后的内侧）
        Add(new Vec3(cx - hw, cy + hh, cz - hd), new Vec3(cx - hw, cy + hh, cz + hd),
            new Vec3(cx - hw, cy - hh, cz - hd), new Vec3(cx - hw, cy - hh, cz + hd),
            srcXMinus, y0, (int)uvD, (int)uvH, new Vec3(-1, 0, 0));
        // Top (+Y)：贴图上方是背后（-Z），下方是正面（+Z）
        Add(new Vec3(cx - hw, cy + hh, cz - hd), new Vec3(cx + hw, cy + hh, cz - hd),
            new Vec3(cx - hw, cy + hh, cz + hd), new Vec3(cx + hw, cy + hh, cz + hd),
            x0, v, (int)uvW, (int)uvD, new Vec3(0, 1, 0));
        // Bottom (-Y)：与 Top 同向，贴图上方是背后（-Z），下方是正面（+Z）
        Add(new Vec3(cx - hw, cy - hh, cz - hd), new Vec3(cx + hw, cy - hh, cz - hd),
            new Vec3(cx - hw, cy - hh, cz + hd), new Vec3(cx + hw, cy - hh, cz + hd),
            u + (int)uvD + (int)uvW, v, (int)uvW, (int)uvD, new Vec3(0, -1, 0));
    }

    private Vec3 Transform(Vec3 p)
    {
        float cy = MathF.Cos(_yaw), sy = MathF.Sin(_yaw);
        float x1 = p.X * cy + p.Z * sy;
        float z1 = -p.X * sy + p.Z * cy;
        float cp = MathF.Cos(_pitch), sp = MathF.Sin(_pitch);
        float y2 = p.Y * cp - z1 * sp;
        float z2 = p.Y * sp + z1 * cp;
        return new Vec3(x1, y2, z2);
    }

    private PointF Project(Vec3 world, float cx, float cy, float scale, out float depth)
    {
        var t = Transform(world);
        depth = t.Z;
        return new PointF(cx + t.X * scale, cy - t.Y * scale);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.CompositingQuality = CompositingQuality.HighQuality;
        if (Parent is not null)
        {
            var state = g.Save();
            try
            {
                g.TranslateTransform(-Left, -Top);
                InvokePaintBackground(Parent, new PaintEventArgs(g, new Rectangle(Left, Top, Width, Height)));
            }
            finally { g.Restore(state); }
        }
        else g.Clear(Theme.Panel);

        var stage = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var path = Theme.RoundRect(stage, 16f))
        {
            using var bg = new LinearGradientBrush(stage,
                Color.FromArgb(13, 17, 28), Color.FromArgb(19, 26, 42), LinearGradientMode.Vertical);
            g.FillPath(bg, path);
            using var border = new Pen(Color.FromArgb(44, 56, 80), 1f);
            g.DrawPath(border, path);
        }

        float cx = Width / 2f;
        float cy = Height / 2f - 4f;
        float scale = Math.Min((Width - 30f) / 19f, (Height - 36f) / 35f) * _zoom;
        if (scale <= 0.1f) return;

        // 柔和的径向背景光晕
        try
        {
            using var glowPath = new GraphicsPath();
            glowPath.AddEllipse(cx - 118f, cy - 128f, 236f, 256f);
            using var glow = new PathGradientBrush(glowPath)
            {
                CenterColor = Color.FromArgb(52, Theme.Accent),
                SurroundColors = new[] { Color.FromArgb(0, Theme.Accent) },
                CenterPoint = new PointF(cx, cy - 8f),
            };
            g.FillPath(glow, glowPath);
        }
        catch { }

        // 地面阴影与椭圆刻度
        var foot = Project(new Vec3(0, -16.3f, 0), cx, cy, scale, out _);
        try
        {
            using var floorPath = new GraphicsPath();
            floorPath.AddEllipse(cx - 88f, foot.Y - 26f, 176f, 60f);
            using var floorGlow = new PathGradientBrush(floorPath)
            {
                CenterColor = Color.FromArgb(44, Theme.Accent2),
                SurroundColors = new[] { Color.FromArgb(0, Theme.Accent2) },
                CenterPoint = new PointF(cx, foot.Y + 2f),
            };
            g.FillPath(floorGlow, floorPath);
        }
        catch { }
        using (var shadowOuter = new SolidBrush(Color.FromArgb(34, 0, 0, 0)))
            g.FillEllipse(shadowOuter, foot.X - scale * 8.8f, foot.Y - scale * 2.5f, scale * 17.6f, scale * 5f);
        using (var shadowInner = new SolidBrush(Color.FromArgb(72, 0, 0, 0)))
            g.FillEllipse(shadowInner, foot.X - scale * 5.6f, foot.Y - scale * 1.5f, scale * 11.2f, scale * 3f);
        using (var ring = new Pen(Color.FromArgb(36, Theme.Accent2), 1f))
            g.DrawEllipse(ring, foot.X - scale * 9.8f, foot.Y - scale * 2.8f, scale * 19.6f, scale * 5.6f);

        Vec3 light = new(-0.32f, 0.62f, 0.72f);
        float lightLen = MathF.Sqrt(light.X * light.X + light.Y * light.Y + light.Z * light.Z);
        light = new Vec3(light.X / lightLen, light.Y / lightLen, light.Z / lightLen);

        DrawAllFaces(g, cx, cy, scale, light);
    }

    private void DrawAllFaces(Graphics g, float cx, float cy, float scale, Vec3 light)
    {
        var drawList = new List<(Face Face, float Depth, PointF[] Pts, Bitmap Texture)>(
            _baseFaces.Count + _overlayFaces.Count + 1);

        void Collect(List<Face> faces, Bitmap? texture = null)
        {
            var tex = texture ?? _skin;
            foreach (var f in faces)
            {
                var tNormal = Transform(f.Normal);
                if (tNormal.Z <= 0.001f) continue; // 背面剔除

                var p0 = Project(f.P0, cx, cy, scale, out float d0);
                var p1 = Project(f.P1, cx, cy, scale, out float d1);
                var p2 = Project(f.P2, cx, cy, scale, out float d2);
                var p3 = Project(f.P3, cx, cy, scale, out float d3);
                float depth = (d0 + d1 + d2 + d3) * 0.25f;
                if (f.Mirror)
                {
                    // 镜像贴图：图像左上对应几何右上，左下对应几何右下
                    drawList.Add((f, depth, new[] { p1, p0, p3 }, tex));
                }
                else
                {
                    drawList.Add((f, depth, new[] { p0, p1, p2 }, tex));
                }
            }
        }

        Collect(_baseFaces);
        Collect(_overlayFaces);
        if (_capeFace is not null && _cape is not null)
            Collect(new List<Face> { _capeFace }, _cape);
        drawList.Sort((a, b) => a.Depth.CompareTo(b.Depth)); // 远 → 近

        using var attrs = new ImageAttributes();
        var cm = new ColorMatrix();
        foreach (var item in drawList)
        {
            var f = item.Face;
            var tNormal = Transform(f.Normal);
            float bright = 0.72f + 0.34f * Math.Max(0f, tNormal.X * light.X + tNormal.Y * light.Y + tNormal.Z * light.Z);
            bright = Math.Clamp(bright, 0.70f, 1.0f);
            cm.Matrix00 = bright;
            cm.Matrix11 = bright;
            cm.Matrix22 = bright;
            cm.Matrix33 = 1f;
            cm.Matrix44 = 1f;
            attrs.SetColorMatrix(cm);
            try
            {
                g.DrawImage(item.Texture, item.Pts, f.Src, GraphicsUnit.Pixel, attrs);
            }
            catch { continue; }
        }
    }
}
