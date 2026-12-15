using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace LecturePlayer.UI;

/// <summary>
/// ألوان الثيم الحالي + أيقونات الشجرة + رسم المنيوهات. الثيمات: غامق (الأصلي) وفاتح وأزرق وورقي (<see cref="Palette"/>).
/// الألوان خصائص تقرأ من <see cref="Current"/>، فكود الرسم يأخذ الثيم الجديد عند أول إعادة رسم؛
/// والألوان المحفوظة في الأدوات تبدّلها <see cref="ThemeManager"/> عند التبديل.
/// </summary>
internal static class Theme
{
    private static Palette _current = Palette.Dark;
    /// <summary>الثيم المطبَّق الآن (لا يكون «تلقائي»: ده بيتحوّل لفاتح أو غامق قبل التطبيق).</summary>
    public static Palette Current => _current;
    /// <summary>يغيّر الباليتة فقط. التبديل وأنت شغال (وإعادة تلوين الشبابيك المفتوحة) في <see cref="ThemeManager.Apply"/>.</summary>
    internal static void Use(Palette p) => _current = p;
    public static bool IsDark => _current.IsDark;

    // التصميم «كروت عايمة»: خلفية الشباك أغمق/أفتح، وكل لوحة كارت بحواف مدورة وحد رفيع
    public static Color Window => _current.Window;      // الفراغ بين الكروت والمنيو
    private static Icon? _appIcon;

    /// <summary>أيقونة البرنامج (من جوه الـ exe) لكل الشبابيك.</summary>
    public static Icon? AppIcon
    {
        get
        {
            if (_appIcon != null) return _appIcon;
            try
            {
                using var s = typeof(Theme).Assembly.GetManifestResourceStream("LecturePlayer.ico");
                if (s != null) _appIcon = new Icon(s);
            }
            catch { }
            return _appIcon;
        }
    }

    public static Color Back => _current.Back;              // المحتوى جوه الكروت
    public static Color Panel => _current.Panel;            // لون الكارت
    public static Color PanelLight => _current.PanelLight;  // hover
    public static Color Border => _current.Border;
    public static Color Text => _current.Text;
    public static Color Muted => _current.Muted;
    /// <summary>نص بارز (العناوين، التبويب النشط): أبيض في الغامق والأزرق، وشبه أسود في الفاتح والورقي.</summary>
    public static Color Strong => _current.Strong;
    /// <summary>نص فوق خلفية التحديد <see cref="AccentDark"/>.</summary>
    public static Color SelText => _current.SelText;
    public static Color Accent => _current.Accent;
    public static Color AccentDark => _current.AccentDark;  // التحديد
    public static Color Success => _current.Success;
    public static Color Folder => _current.Folder;
    public static Color Danger => _current.Danger;
    public static Color CourseColor => _current.CourseColor;
    /// <summary>لون «المصدر» في الشجرة.</summary>
    public static Color PlaceColor => _current.PlaceColor;

    public static Color Input => _current.Input;
    public static Color InputBorder => _current.InputBorder;
    public static Color SelectionInactive => _current.SelectionInactive;
    public static Color Badge => _current.Badge;
    public static Color IndentGuide => _current.IndentGuide;
    public static Color MenuBack => _current.MenuBack;
    public static Color MenuBorder => _current.MenuBorder;
    /// <summary>خلفية بلاطات الشاشة الرئيسية.</summary>
    public static Color Tile => _current.Tile;
    /// <summary>تحذير (برتقالي): نص على خلفية الكارت.</summary>
    public static Color Warning => _current.Warning;

    /// <summary>
    /// لون hover/ضغط «أفتح» من اللون ده بدرجة t: في الثيمات الغامقة يقرّب للأبيض، وفي الفاتحة يقرّب للأسود
    /// (عشان الـ hover يبان في الاتنين).
    /// </summary>
    public static Color Lift(Color c, double t) => Modern.Blend(c, IsDark ? Color.White : Color.Black, IsDark ? t : t * 0.6);

    /// <summary>لون CSS «#rrggbb».</summary>
    public static string Hex(Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";

    public static void StyleButton(Button b)
    {
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = PanelLight;
        b.FlatAppearance.MouseDownBackColor = AccentDark;
        b.BackColor = Panel;
        b.ForeColor = Text;
        b.UseVisualStyleBackColor = false;
        b.TabStop = false;
        b.Cursor = Cursors.Hand;
    }

    // ---------------- أيقونات الشجرة (مرسومة بالكود، مفيش ملفات صور) ----------------

    public static ImageList CreateTreeIcons(int size)
    {
        var il = new ImageList { ImageSize = new Size(size, size), ColorDepth = ColorDepth.Depth32Bit };
        il.Images.Add("topic", Icon(size, g => DrawStack(g, size, Accent)));
        il.Images.Add("topicDone", Icon(size, g => DrawStack(g, size, Success)));
        il.Images.Add("place", Icon(size, g => DrawBuilding(g, size, PlaceColor)));
        il.Images.Add("placeDone", Icon(size, g => DrawBuilding(g, size, Success)));
        il.Images.Add("course", Icon(size, g => DrawBook(g, size, CourseColor)));
        il.Images.Add("courseDone", Icon(size, g => DrawBook(g, size, Success)));
        il.Images.Add("group", Icon(size, g => DrawFolder(g, size, Folder)));
        il.Images.Add("groupDone", Icon(size, g => DrawFolder(g, size, Success)));
        il.Images.Add("video", Icon(size, g => DrawCircle(g, size, Muted, filled: false, inner: DrawTriangle)));
        il.Images.Add("partial", Icon(size, g => DrawPartial(g, size)));
        il.Images.Add("watched", Icon(size, g => DrawCircle(g, size, Success, filled: true, inner: DrawCheck)));
        il.Images.Add("playing", Icon(size, g => DrawCircle(g, size, Accent, filled: true, inner: DrawTriangle)));
        il.Images.Add("online", Icon(size, g => DrawGlobe(g, size)));
        il.Images.Add("missing", Icon(size, g => DrawCircle(g, size, Danger, filled: true, inner: DrawCross)));
        return il;
    }

    /// <summary>اللون العادي لأيقونة النوع (topic / place / course).</summary>
    public static Color DefaultKindColor(string kind) => kind switch
    {
        "topic" => Accent,
        "place" => PlaceColor,
        _ => CourseColor
    };

    /// <summary>
    /// أيقونة مخصصة: شكل المستخدم (أو شكل النوع العادي) باللون اللي اختاره،
    /// ولو خلص: علامة ✓ خضرا صغيرة في الركن بدل مانقلب الأيقونة كلها أخضر (عشان لونه يفضل باين).
    /// </summary>
    public static Bitmap NodeIcon(int size, string kind, string? glyph, Color color, bool done) => Icon(size, g =>
    {
        if (IconGlyphs.Exists(glyph)) IconGlyphs.Draw(g, glyph!, new RectangleF(0, 0, size, size), color);
        else DrawKind(g, size, kind, color);
        if (done) DrawDoneBadge(g, size);
    });

    public static void DrawKind(Graphics g, int size, string kind, Color color)
    {
        switch (kind)
        {
            case "topic": DrawStack(g, size, color); break;
            case "place": DrawBuilding(g, size, color); break;
            default: DrawBook(g, size, color); break;
        }
    }

    private static void DrawDoneBadge(Graphics g, int s)
    {
        float d = Math.Max(7f, s * 0.52f);
        var r = new RectangleF(s - d, s - d, d, d);
        using (var ring = new SolidBrush(Panel))
            g.FillEllipse(ring, RectangleF.Inflate(r, 1f, 1f));
        using (var b = new SolidBrush(Success)) g.FillEllipse(b, r);
        DrawCheck(g, r, Color.White);
    }

    private static Bitmap Icon(int size, Action<Graphics> paint)
    {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        paint(g);
        return bmp;
    }

    private static void DrawFolder(Graphics g, int s, Color c)
    {
        float p = s * 0.08f;
        using var back = new SolidBrush(ControlPaint.Dark(c, 0.1f));
        using var front = new SolidBrush(c);
        g.FillRectangle(back, p, s * 0.18f, s * 0.42f, s * 0.2f);
        using var path = RoundRect(new RectangleF(p, s * 0.28f, s - 2 * p, s * 0.58f), s * 0.1f);
        g.FillPath(front, path);
    }

    /// <summary>أيقونة طبقات (للموضوع): 3 كروت فوق بعض.</summary>
    private static void DrawStack(Graphics g, int s, Color c)
    {
        for (int i = 2; i >= 0; i--)
        {
            float off = i * s * 0.14f;
            var r = new RectangleF(s * 0.1f + off, s * 0.1f + (2 - i) * s * 0.14f, s * 0.62f, s * 0.5f);
            using var b = new SolidBrush(i == 0 ? c : ControlPaint.Dark(c, 0.15f + i * 0.12f));
            using var path = RoundRect(r, s * 0.08f);
            g.FillPath(b, path);
        }
    }

    /// <summary>أيقونة مبنى (للمكان): سقف مثلث وتحته جسم وباب.</summary>
    private static void DrawBuilding(Graphics g, int s, Color c)
    {
        using var roof = new SolidBrush(ControlPaint.Dark(c, 0.15f));
        g.FillPolygon(roof, new[] { new PointF(s * 0.5f, s * 0.06f), new PointF(s * 0.94f, s * 0.38f), new PointF(s * 0.06f, s * 0.38f) });
        using (var b = new SolidBrush(c))
        using (var path = RoundRect(new RectangleF(s * 0.16f, s * 0.38f, s * 0.68f, s * 0.54f), s * 0.06f))
            g.FillPath(b, path);
        using var door = new SolidBrush(Color.FromArgb(230, Color.White));
        g.FillRectangle(door, s * 0.42f, s * 0.6f, s * 0.16f, s * 0.32f);
    }

    /// <summary>أيقونة كتاب (للكورس).</summary>
    private static void DrawBook(Graphics g, int s, Color c)
    {
        var body = new RectangleF(s * 0.16f, s * 0.08f, s * 0.68f, s * 0.84f);
        using (var b = new SolidBrush(c))
        using (var path = RoundRect(body, s * 0.1f))
            g.FillPath(b, path);
        using var spine = new SolidBrush(ControlPaint.Dark(c, 0.25f));
        g.FillRectangle(spine, body.X, body.Y + s * 0.04f, s * 0.12f, body.Height - s * 0.08f);
        using var pen = new Pen(Color.FromArgb(220, Color.White), Math.Max(1f, s / 14f));
        float x1 = body.X + s * 0.24f, x2 = body.Right - s * 0.1f;
        g.DrawLine(pen, x1, body.Y + body.Height * 0.32f, x2, body.Y + body.Height * 0.32f);
        g.DrawLine(pen, x1, body.Y + body.Height * 0.5f, x2, body.Y + body.Height * 0.5f);
    }

    private static void DrawCircle(Graphics g, int s, Color c, bool filled, Action<Graphics, RectangleF, Color> inner)
    {
        var r = new RectangleF(s * 0.1f, s * 0.1f, s * 0.8f, s * 0.8f);
        if (filled)
        {
            using var b = new SolidBrush(c);
            g.FillEllipse(b, r);
            inner(g, r, Color.White);
        }
        else
        {
            using var pen = new Pen(c, Math.Max(1f, s / 12f));
            g.DrawEllipse(pen, r);
            inner(g, r, c);
        }
    }

    /// <summary>كرة أرضية (فيديو من النت).</summary>
    private static void DrawGlobe(Graphics g, int s)
    {
        var r = new RectangleF(s * 0.1f, s * 0.1f, s * 0.8f, s * 0.8f);
        using var pen = new Pen(Accent, Math.Max(1f, s / 13f));
        g.DrawEllipse(pen, r);
        g.DrawEllipse(pen, r.X + r.Width * 0.3f, r.Y, r.Width * 0.4f, r.Height);
        g.DrawLine(pen, r.X, r.Y + r.Height / 2f, r.Right, r.Y + r.Height / 2f);
    }

    private static void DrawPartial(Graphics g, int s)
    {
        var r = new RectangleF(s * 0.1f, s * 0.1f, s * 0.8f, s * 0.8f);
        using var pen = new Pen(Accent, Math.Max(1f, s / 12f));
        using var b = new SolidBrush(Accent);
        g.DrawEllipse(pen, r);
        g.FillPie(b, r.X, r.Y, r.Width, r.Height, -90, 180);
    }

    private static void DrawTriangle(Graphics g, RectangleF r, Color c)
    {
        float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, h = r.Height * 0.42f;
        using var b = new SolidBrush(c);
        g.FillPolygon(b, new[]
        {
            new PointF(cx - h * 0.4f, cy - h * 0.55f),
            new PointF(cx - h * 0.4f, cy + h * 0.55f),
            new PointF(cx + h * 0.6f, cy)
        });
    }

    private static void DrawCheck(Graphics g, RectangleF r, Color c)
    {
        using var pen = new Pen(c, Math.Max(1.5f, r.Width / 7f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLines(pen, new[]
        {
            new PointF(r.X + r.Width * 0.27f, r.Y + r.Height * 0.52f),
            new PointF(r.X + r.Width * 0.44f, r.Y + r.Height * 0.68f),
            new PointF(r.X + r.Width * 0.74f, r.Y + r.Height * 0.34f)
        });
    }

    private static void DrawCross(Graphics g, RectangleF r, Color c)
    {
        using var pen = new Pen(c, Math.Max(1.5f, r.Width / 7f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        float a = r.Width * 0.32f;
        g.DrawLine(pen, r.X + a, r.Y + a, r.Right - a, r.Bottom - a);
        g.DrawLine(pen, r.Right - a, r.Y + a, r.X + a, r.Bottom - a);
    }

    public static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        if (d <= 0.5f) { path.AddRectangle(r); return path; }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

/// <summary>ألوان المنيوهات والتولبار الغامقة.</summary>
internal sealed class DarkColorTable : ProfessionalColorTable
{
    public override Color MenuStripGradientBegin => Theme.Panel;
    public override Color MenuStripGradientEnd => Theme.Panel;
    public override Color ToolStripDropDownBackground => Theme.MenuBack;
    public override Color ImageMarginGradientBegin => Theme.MenuBack;
    public override Color ImageMarginGradientMiddle => Theme.MenuBack;
    public override Color ImageMarginGradientEnd => Theme.MenuBack;
    public override Color MenuBorder => Theme.MenuBorder;
    public override Color MenuItemBorder => Theme.Accent;
    public override Color MenuItemSelected => Theme.Accent;   // العنصر المحدد في القايمة المنسدلة: أزرق
    public override Color MenuItemSelectedGradientBegin => Theme.PanelLight;
    public override Color MenuItemSelectedGradientEnd => Theme.PanelLight;
    public override Color MenuItemPressedGradientBegin => Theme.PanelLight;
    public override Color MenuItemPressedGradientMiddle => Theme.PanelLight;
    public override Color MenuItemPressedGradientEnd => Theme.PanelLight;
    public override Color SeparatorDark => Theme.Border;
    public override Color SeparatorLight => Theme.Border;
    public override Color ToolStripGradientBegin => Theme.Panel;
    public override Color ToolStripGradientMiddle => Theme.Panel;
    public override Color ToolStripGradientEnd => Theme.Panel;
    public override Color ToolStripBorder => Theme.Panel;
    public override Color StatusStripGradientBegin => Theme.Panel;
    public override Color StatusStripGradientEnd => Theme.Panel;
    public override Color ButtonSelectedHighlight => Theme.PanelLight;
    public override Color ButtonSelectedGradientBegin => Theme.PanelLight;
    public override Color ButtonSelectedGradientMiddle => Theme.PanelLight;
    public override Color ButtonSelectedGradientEnd => Theme.PanelLight;
    public override Color ButtonSelectedBorder => Theme.Border;
    public override Color ButtonPressedGradientBegin => Theme.AccentDark;
    public override Color ButtonPressedGradientMiddle => Theme.AccentDark;
    public override Color ButtonPressedGradientEnd => Theme.AccentDark;
    public override Color ButtonCheckedGradientBegin => Theme.AccentDark;
    public override Color ButtonCheckedGradientMiddle => Theme.AccentDark;
    public override Color ButtonCheckedGradientEnd => Theme.AccentDark;
    public override Color CheckBackground => Theme.AccentDark;
    public override Color CheckSelectedBackground => Theme.Accent;
    public override Color CheckPressedBackground => Theme.Accent;
}

internal sealed class DarkRenderer : ToolStripProfessionalRenderer
{
    public DarkRenderer() : base(new DarkColorTable()) => RoundedEdges = false;

    // من غير الحد الفاتح اللي الويندوز بيرسمه فوق شريط الحالة وحوالين الشرايط
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        if (e.ToolStrip is ToolStripDropDown) base.OnRenderToolStripBorder(e);
    }

    /// <summary>
    /// شريط القوائم بمجموعات (طلب المستخدم 2026-12-15، التصميم المعتمد designs/menu-groups/v3): كل مجموعة تبدأ
    /// بـ <see cref="MenuGroupHead"/> (أيقونتها على اليمين) داخل إطار مدوّر بخلفية PanelLight وحد ممزوج بلونها،
    /// والفاصل <see cref="MenuBarDivider"/> مسافة بين الإطارات.
    /// </summary>
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        base.OnRenderToolStripBackground(e);
        if (e.ToolStrip is ToolStripDropDown || !e.ToolStrip.Items.OfType<MenuGroupHead>().Any()) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (var (r, head) in MenuGroupRects(e.ToolStrip))
        {
            using var path = Theme.RoundRect(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), 7);
            using var fill = new SolidBrush(Theme.PanelLight);
            using var pen = new Pen(Modern.Blend(Theme.MenuBorder, head.Color, 0.35), 1);
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
        }
    }

    /// <summary>إطار كل مجموعة: من خلية أيقونتها إلى آخر عنصر ظاهر قبل الفاصل التالي.</summary>
    internal static List<(Rectangle Rect, MenuGroupHead Head)> MenuGroupRects(ToolStrip strip)
    {
        var rects = new List<(Rectangle, MenuGroupHead)>();
        Rectangle? cur = null;
        MenuGroupHead? head = null;
        void Close() { if (cur is { } c && head != null) rects.Add((Rectangle.FromLTRB(c.Left, c.Top - 2, c.Right, c.Bottom - 1), head)); cur = null; head = null; }
        foreach (ToolStripItem it in strip.Items)
        {
            if (it is MenuBarDivider) { Close(); continue; }
            if (!it.Available || it.Alignment != ToolStripItemAlignment.Left || it.Bounds.Width == 0) continue;
            if (it is MenuGroupHead h) { Close(); head = h; }
            else if (it is not ToolStripMenuItem || head == null) continue;
            cur = cur is { } c ? Rectangle.Union(c, it.Bounds) : it.Bounds;
        }
        Close();
        return rects;
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        // زر سريع مضغوط (نافذة ضيقة): رمزه فقط في الوسط، واسمه كاملًا في التلميح
        if (!e.Item.IsOnDropDown && e.Item.Name == "quick" && !e.Item.AutoSize && !string.IsNullOrEmpty(e.Text))
        {
            string glyph = System.Globalization.StringInfo.GetNextTextElement(e.Text.Trim());
            TextRenderer.DrawText(e.Graphics, glyph, e.TextFont, new Rectangle(Point.Empty, e.Item.Size), Theme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            return;
        }
        bool dropSelected = e.Item.Selected && e.Item.IsOnDropDown && e.Item.Enabled;
        e.TextColor = !e.Item.Enabled ? Theme.Muted : dropSelected ? Color.White : Theme.Text;
        base.OnRenderItemText(e);
    }

    // الأزرار في المنيو الرئيسي: hover رمادي (مش أزرق) زي المحررات الحديثة
    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        bool grouped = !e.Item.IsOnDropDown && e.Item.Owner is { } own && own.Items.OfType<MenuGroupHead>().Any();
        if (!e.Item.IsOnDropDown && (e.Item.Selected || e.Item.Pressed))
        {
            // hover مدور على عناصر الشريط اللي فوق (داخل إطار المجموعة: درجة أغمق من خلفيتها)
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = Theme.RoundRect(new RectangleF(1, 2, e.Item.Width - 2, e.Item.Height - 4), 5);
            using var b = new SolidBrush(grouped ? (e.Item.Pressed ? Theme.InputBorder : Theme.Border) : e.Item.Pressed ? Theme.Border : Theme.PanelLight);
            e.Graphics.FillPath(b, path);
            return;
        }
        if (grouped)
        {
            // الأزرار السريعة (+سبورة، يوتيوب…) كبسولة بلون التمييز الخفيف داخل المجموعة؛ الباقي بلا خلفية فوق الإطار
            if (e.Item.Name == "quick")
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                float k = e.Item.Owner!.DeviceDpi / 96f;
                using var path = Theme.RoundRect(new RectangleF(1, 4 * k, e.Item.Width - 2, e.Item.Height - 8 * k), 5);
                using var b = new SolidBrush(Modern.Blend(Theme.PanelLight, Theme.Accent, 0.16));
                e.Graphics.FillPath(b, path);
            }
            return;
        }
        if (e.Item.IsOnDropDown && e.Item.Selected && e.Item.Enabled)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = Theme.RoundRect(new RectangleF(4, 1, e.Item.Width - 8, e.Item.Height - 2), 4);
            using var b = new SolidBrush(Theme.Accent);
            e.Graphics.FillPath(b, path);
            return;
        }
        base.OnRenderMenuItemBackground(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = Theme.Text;
        base.OnRenderArrow(e);
    }
}

internal static class NativeMethods
{
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string? pszSubIdList);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    // الأدوات اللي اتطلب لها سكرول/رأس/شريط عنوان بلون الثيم: بيتعاد تطبيقها لما الثيم يتغير
    private static readonly List<(WeakReference<Control> Ctl, int Kind)> _tracked = new();
    private const int KindExplorer = 0, KindHeader = 1, KindTitle = 2;

    private static void Track(Control c, int kind)
    {
        lock (_tracked)
        {
            _tracked.RemoveAll(t => !t.Ctl.TryGetTarget(out var x) || x.IsDisposed);
            foreach (var t in _tracked) if (t.Kind == kind && t.Ctl.TryGetTarget(out var x) && ReferenceEquals(x, c)) return;
            _tracked.Add((new WeakReference<Control>(c), kind));
        }
    }

    /// <summary>سكرول بار وأسهم الشجرة بلون الثيم (ويندوز 10/11). الاسم القديم باقي: بيمشي مع الثيم الحالي.</summary>
    public static void UseDarkExplorerTheme(Control c)
    {
        Track(c, KindExplorer);
        try { SetWindowTheme(c.Handle, Theme.IsDark ? "DarkMode_Explorer" : "Explorer", null); } catch { }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    /// <summary>
    /// رأس جدول بلون الثيم: المساحة الفارغة بعد آخر عمود يرسمها ويندوز نفسه (مش الرسم الخاص)،
    /// فكانت تظهر مربعًا أبيض في أول الرأس.
    /// </summary>
    public static void UseDarkHeader(ListView lv)
    {
        Track(lv, KindHeader);
        try
        {
            IntPtr header = SendMessage(lv.Handle, 0x101F /* LVM_GETHEADER */, IntPtr.Zero, IntPtr.Zero);
            if (header != IntPtr.Zero) SetWindowTheme(header, Theme.IsDark ? "DarkMode_ItemsView" : "ItemsView", null);
        }
        catch { }
    }

    /// <summary>شريط عنوان النافذة بلون الثيم: غامق في الغامق والأزرق، وفاتح في الفاتح والورقي (ويندوز 10 20H1+ / 11).</summary>
    public static void UseDarkTitleBar(Form f)
    {
        Track(f, KindTitle);
        try
        {
            int on = Theme.IsDark ? 1 : 0;
            if (DwmSetWindowAttribute(f.Handle, 20, ref on, sizeof(int)) != 0)
                DwmSetWindowAttribute(f.Handle, 19, ref on, sizeof(int)); // إصدارات ويندوز 10 القديمة
            // ويندوز 11: الأزرق والورقي ليهم لون شريط من المعاينة (DWMWA_CAPTION_COLOR / TEXT_COLOR)؛ الغامق والفاتح = لون ويندوز نفسه.
            // ويندوز 10 بيتجاهلهم.
            const int Default = unchecked((int)0xFFFFFFFF);
            int cap = Theme.Current.Key switch { "blue" => ColorTranslator.ToWin32(Color.FromArgb(14, 28, 48)), "sepia" => ColorTranslator.ToWin32(Color.FromArgb(239, 230, 208)), _ => Default };
            int text = Theme.Current.Key switch { "blue" => ColorTranslator.ToWin32(Color.FromArgb(227, 236, 247)), "sepia" => ColorTranslator.ToWin32(Color.FromArgb(46, 38, 24)), _ => Default };
            DwmSetWindowAttribute(f.Handle, 35, ref cap, sizeof(int));
            DwmSetWindowAttribute(f.Handle, 36, ref text, sizeof(int));
        }
        catch { }
    }

    /// <summary>بعد تبديل الثيم: كل اللي اتسجّل بياخد اللون الجديد.</summary>
    internal static void ReapplyAll()
    {
        List<(WeakReference<Control> Ctl, int Kind)> list;
        lock (_tracked) list = _tracked.ToList();
        foreach (var (w, kind) in list)
        {
            if (!w.TryGetTarget(out var c) || c.IsDisposed || !c.IsHandleCreated) continue;
            try
            {
                if (kind == KindExplorer) UseDarkExplorerTheme(c);
                else if (kind == KindHeader && c is ListView lv) UseDarkHeader(lv);
                else if (kind == KindTitle && c is Form f) UseDarkTitleBar(f);
            }
            catch { }
        }
    }

    /// <summary>للفحص: عدد الأدوات المسجّلة.</summary>
    internal static int TrackedCount { get { lock (_tracked) return _tracked.Count(t => t.Ctl.TryGetTarget(out var c) && !c.IsDisposed); } }
}
