using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace LecturePlayer.UI;

/// <summary>
/// شاشة البداية (التصميم المعتمد 2026-12-17: designs/splash/splash.html — نفس الرسم خطوة بخطوة):
/// مربع 360×360 متحرك: بطاقات الشعار تنزلق إلى مكانها، ثم زر التشغيل وشريط التقدم، واسم «مسار» والسطر التعريفي،
/// و«المسار» أسفلها تسير عليه نقطة مضيئة حتى تظهر النافذة الرئيسية.
/// تعمل على خيط واجهة خاص بها (<see cref="StartThread"/>) لأن الخيط الرئيسي مشغول بتحميل VLC وبناء النافذة،
/// فتبقى الحركة ناعمة طوال الفتح. لا تسرق التركيز.
/// </summary>
internal sealed class Splash : Form
{
    public const int Size0 = 360;
    private readonly string _version;
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 16 };
    private readonly System.Diagnostics.Stopwatch _clock = new();
    private FontFamily? _family;
    private PrivateFontCollection? _fonts;

    /// <summary>للفحص: آخر شاشة بداية أُنشئت، وعدد الإطارات المرسومة.</summary>
    internal static Splash? LastForTest;
    internal int FramesForTest;
    /// <summary>للفحص: الوقت المثبّت للرسم (null = الساعة الحقيقية).</summary>
    internal int? FixedTimeForTest;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Status { get; set; } = "يجهّز مكتبتك…";

    public Splash(string version)
    {
        _version = version;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false;
        BackColor = Color.FromArgb(0x11, 0x1a, 0x2e);
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        RightToLeft = RightToLeft.Yes;
        Text = "مسار";
        Size = new Size(LogicalToDeviceUnits(Size0), LogicalToDeviceUnits(Size0));
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        LoadFont();
        _tick.Tick += (_, _) => Invalidate();
        LastForTest = this;
    }

    private void LoadFont()
    {
        foreach (string p in new[] { Path.Combine(AppContext.BaseDirectory, "Diagrams", "ReadexPro.ttf"), Path.Combine(AppContext.BaseDirectory, "Help", "ReadexPro.ttf") })
        {
            try
            {
                if (!File.Exists(p)) continue;
                _fonts = new PrivateFontCollection();
                _fonts.AddFontFile(p);
                if (_fonts.Families.Length > 0) { _family = _fonts.Families[0]; return; }
            }
            catch { _fonts?.Dispose(); _fonts = null; }
        }
    }

    // لا تسرق التركيز من نافذة أخرى يعمل فيها المستخدم أثناء الفتح
    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000; /* WS_EX_NOACTIVATE */ return cp; }
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // زوايا مستديرة: ويندوز 11 يرسمها بنفسه، وويندوز 10 بمنطقة مقصوصة
        int round = 2;
        bool dwm = false;
        try { dwm = DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int)) == 0 && Environment.OSVersion.Version.Build >= 22000; } catch { }
        if (!dwm)
        {
            using var gp = RoundRect(0, 0, Width, Height, LogicalToDeviceUnits(16));
            Region = new Region(gp);
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _clock.Start();
        _tick.Start();
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnPaint(PaintEventArgs e)
    {
        int t = FixedTimeForTest ?? (int)_clock.ElapsedMilliseconds;
        Draw(e.Graphics, t, Width / (float)Size0);
        FramesForTest++;
    }

    /// <summary>للفحص وصور CI: إطار عند الزمن t (مللي ثانية) بالمقاس الحقيقي.</summary>
    internal Bitmap RenderFrame(int t)
    {
        var bmp = new Bitmap(Width, Height);
        using var g = Graphics.FromImage(bmp);
        Draw(g, t, Width / (float)Size0);
        return bmp;
    }

    // ---------------- الرسم (مطابق لـ splash.html) ----------------

    private static float Clamp(float v, float a, float b) => Math.Max(a, Math.Min(b, v));
    private static float Prog(int t, float a, float b) => Clamp((t - a) / (b - a), 0, 1);
    private static float EaseOut(float x) => 1 - MathF.Pow(1 - x, 3);
    private static float EaseBack(float x) { const float c1 = 1.70158f, c3 = c1 + 1; return 1 + c3 * MathF.Pow(x - 1, 3) + c1 * MathF.Pow(x - 1, 2); }
    private static Color A(Color c, float a) => Color.FromArgb((int)Math.Round(Clamp(a, 0, 1) * 255), c);
    private static Color Hex(int rgb) => Color.FromArgb((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);

    private static GraphicsPath RoundRect(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath();
        r = Math.Min(r, Math.Min(w, h) / 2);
        if (r <= 0.01f) { p.AddRectangle(new RectangleF(x, y, w, h)); return p; }
        float d = r * 2;
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    private static readonly PointF[] Nodes = { new(64, 318), new(122, 306), new(180, 318), new(238, 330), new(296, 318) };

    /// <summary>نقطة على «المسار»: u من 0 إلى 1 من اليمين إلى اليسار (اتجاه القراءة).</summary>
    private static PointF PathPoint(float u)
    {
        int n = Nodes.Length - 1;
        float f = Clamp(u, 0, 1) * n;
        int i = Math.Min(n - 1, (int)MathF.Floor(f));
        float k = f - i;
        var a = Nodes[n - i]; var b = Nodes[n - i - 1];
        float s = (1 - MathF.Cos(k * MathF.PI)) / 2;
        return new PointF(a.X + (b.X - a.X) * k, a.Y + (b.Y - a.Y) * s);
    }

    private Font TextFont(float px, bool bold)
    {
        if (_family != null)
        {
            try { return new Font(_family, px, bold && _family.IsStyleAvailable(FontStyle.Bold) ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); }
            catch { }
        }
        return new Font("Segoe UI", px, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
    }

    /// <summary>نص في المنتصف وخط قاعدته عند y (مثل fillText في الصفحة).</summary>
    private static void DrawCentered(Graphics g, string s, Font f, Color c, float cx, float baseline)
    {
        var fam = f.FontFamily;
        float ascent = f.Size * fam.GetCellAscent(f.Style) / fam.GetEmHeight(f.Style);
        using var sf = new StringFormat(StringFormatFlags.DirectionRightToLeft | StringFormatFlags.NoWrap | StringFormatFlags.NoClip) { Alignment = StringAlignment.Center };
        using var br = new SolidBrush(c);
        g.DrawString(s, f, br, new RectangleF(cx - 170, baseline - ascent, 340, f.Size * 2), sf);
    }

    private void Draw(Graphics g, int t, float scale)
    {
        const float W = Size0;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        var state = g.Save();
        g.ScaleTransform(scale, scale);

        // الخلفية
        using (var bg = new LinearGradientBrush(new PointF(0, 0), new PointF(W, W), Hex(0x17233d), Hex(0x0b1020)))
            g.FillRectangle(bg, 0, 0, W, W);
        // توهج خلف الشعار
        float glowA = 0.30f * EaseOut(Prog(t, 150, 900));
        if (glowA > 0.005f)
        {
            using var gp = new GraphicsPath();
            gp.AddEllipse(180 - 150, 122 - 150, 300, 300);
            using var pg = new PathGradientBrush(gp) { CenterPoint = new PointF(180, 122), CenterColor = A(Hex(0x2b8cf0), glowA), SurroundColors = new[] { Color.FromArgb(0, 0x2b, 0x8c, 0xf0) } };
            g.FillPath(pg, gp);
        }
        // شبكة نقاط خفيفة
        using (var dot = new SolidBrush(A(Color.White, 0.045f)))
            for (int y = 18; y < W; y += 24) for (int x = 18; x < W; x += 24) g.FillRectangle(dot, x, y, 1.6f, 1.6f);

        // الشعار: ثلاث بطاقات تنزلق إلى مكانها
        (int dx, int dy, int col, int d)[] cards = { (22, -22, 0x1c3a68, 0), (11, -11, 0x2158a6, 110), (0, 0, -1, 220) };
        foreach (var (dx, dy, col, d) in cards)
        {
            float p = EaseBack(Prog(t, d, d + 420)), o = Prog(t, d, d + 220);
            if (o <= 0) continue;
            float x = 107 + dx + (1 - p) * 34, y = 92 + dy - (1 - p) * 34;
            using var path = RoundRect(x, y, 124, 82, 13);
            if (col >= 0) { using var b = new SolidBrush(A(Hex(col), o)); g.FillPath(b, path); }
            else
            {
                using (var fg = new LinearGradientBrush(new PointF(x, y - 0.5f), new PointF(x, y + 82.5f), A(Hex(0x2b8cf0), o), A(Hex(0x1667c9), o))) g.FillPath(fg, path);
                using var pen = new Pen(A(Color.White, 0.16f * o), 1);
                g.DrawPath(pen, path);
            }
        }
        // زر التشغيل
        float ps = EaseBack(Prog(t, 480, 760));
        if (ps > 0.001f)
        {
            var s2 = g.Save();
            g.TranslateTransform(172, 126);
            g.ScaleTransform(ps, ps);
            var tri = new[] { new PointF(-11, -17), new PointF(19, 0), new PointF(-11, 17) };
            g.FillPolygon(Brushes.White, tri);
            using (var pen = new Pen(Color.White, 5) { LineJoin = LineJoin.Round }) g.DrawPolygon(pen, tri);
            g.Restore(s2);
        }
        // شريط التقدم داخل البطاقة الأمامية
        float bo = Prog(t, 420, 600);
        if (bo > 0)
        {
            using (var track = RoundRect(121, 160, 96, 5, 2.5f)) using (var b = new SolidBrush(A(Color.White, 0.28f * bo))) g.FillPath(b, track);
            float fw = 96 * 0.62f * EaseOut(Prog(t, 560, 1200));
            if (fw > 1) { using var fill = RoundRect(217 - fw, 160, fw, 5, 2.5f); using var b = new SolidBrush(A(Hex(0x4ade80), bo)); g.FillPath(b, fill); }
        }
        // الاسم والسطر التعريفي
        float tt = EaseOut(Prog(t, 520, 900));
        if (tt > 0) using (var f = TextFont(36, true)) DrawCentered(g, "مسار", f, A(Color.White, tt), 180, 236 + (1 - tt) * 12);
        float st = EaseOut(Prog(t, 700, 1050));
        if (st > 0) using (var f = TextFont(13.5f, false)) DrawCentered(g, "محاضراتك وكتبك ومذاكرتك في مكان واحد", f, A(Hex(0xa9b8cf), st), 180, 264 + (1 - st) * 8);

        // «المسار»: خط يُرسم ثم نقطة مضيئة تسير عليه وتضيء المحطات
        float reveal = EaseOut(Prog(t, 850, 1300));
        if (reveal > 0)
        {
            const int steps = 60;
            var pts = new List<PointF>();
            for (int i = 0; i <= steps * reveal; i++) pts.Add(PathPoint(i / (float)steps));
            if (pts.Count >= 2) using (var pen = new Pen(A(Color.White, 0.16f), 2) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) g.DrawLines(pen, pts.ToArray());
            float loop = t < 1300 ? -1 : ((t - 1300) % 1600) / 1600f;
            for (int i = 0; i < Nodes.Length; i++)
            {
                float u = (Nodes.Length - 1 - i) / (float)(Nodes.Length - 1);
                if (u > reveal + 1e-6f) continue;
                float lit = loop >= 0 && loop >= u ? Clamp(1 - (loop - u) * 2.2f, 0.25f, 1) : 0.25f;
                using var b = new SolidBrush(A(Hex(0x4ade80), lit));
                g.FillEllipse(b, Nodes[i].X - 4.5f, Nodes[i].Y - 4.5f, 9, 9);
            }
            if (loop >= 0)
                for (int k = 6; k >= 0; k--)
                {
                    var p = PathPoint(Math.Max(0, loop - k * 0.018f));
                    float r = 5.5f - k * 0.55f;
                    using var b = new SolidBrush(A(Hex(0x7dc4ff), (1 - k / 7f) * 0.9f));
                    g.FillEllipse(b, p.X - r, p.Y - r, r * 2, r * 2);
                }
        }
        // الحالة والإصدار
        float sa = Prog(t, 900, 1200);
        if (sa > 0) using (var f = TextFont(11, false)) DrawCentered(g, $"{Status} · الإصدار {_version}", f, A(Hex(0x7b8aa3), sa), 180, 350);
        // إطار رفيع
        using (var border = RoundRect(0.5f, 0.5f, W - 1, W - 1, 16)) using (var pen = new Pen(A(Color.White, 0.09f), 1)) g.DrawPath(pen, border);
        g.Restore(state);
    }

    /// <summary>يظهر ويُرسم فورًا (حلقة الرسائل لم تبدأ بعد، فالرسم يُطلب صراحة).</summary>
    public void ShowNow()
    {
        Show();
        Update();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _tick.Dispose(); _fonts?.Dispose(); _fonts = null; }
        base.Dispose(disposing);
    }

    // ---------------- خيط شاشة البداية ----------------

    /// <summary>
    /// يشغّل شاشة البداية على خيط واجهة خاص (STA) فتتحرك بنعومة والخيط الرئيسي مشغول. Close() آمن من أي خيط وأكثر من مرة.
    /// </summary>
    internal sealed class Host
    {
        private Splash? _form;
        private readonly ManualResetEventSlim _shown = new();
        private volatile bool _closed;

        public static Host Start(string version, int waitMs = 400)
        {
            var h = new Host();
            var th = new Thread(() =>
            {
                try
                {
                    if (h._closed) return;
                    var f = new Splash(version);
                    h._form = f;
                    f.Shown += (_, _) => { h._shown.Set(); if (h._closed) f.Close(); };
                    Application.Run(f);
                }
                catch (Exception ex) { LecturePlayer.Data.Log.Error("splash thread", ex); }
                finally { h._shown.Set(); h._form?.Dispose(); }
            }) { IsBackground = true, Name = "splash" };
            th.SetApartmentState(ApartmentState.STA);
            th.Start();
            h._shown.Wait(waitMs);   // تظهر قبل أن يبدأ التحميل الثقيل (بحد أقصى)
            return h;
        }

        public Splash? FormForTest => _form;

        public void Close()
        {
            if (_closed) return;
            _closed = true;
            var f = _form;
            try { if (f is { IsHandleCreated: true, IsDisposed: false }) f.BeginInvoke(f.Close); } catch { }
        }
    }
}
