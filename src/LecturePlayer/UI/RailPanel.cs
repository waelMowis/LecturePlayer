using System.Drawing.Drawing2D;

namespace LecturePlayer.UI;

/// <summary>
/// الشريط الجانبي بمجموعات بارزة (طلب المستخدم 2026-12-15): كل مجموعة داخل إطار مدوّر، وبين المجموعات فراغ،
/// و«عبادتي» أولًا بإطار أخضر. الأزرار تُرص يدويًا (بلا FlowLayoutPanel) والإطار يُرسم على الخلفية وفوق كل زر.
/// </summary>
internal sealed class RailPanel : Panel
{
    private readonly List<(GlyphButton[] Buttons, bool Accent)> _groups = new();
    private readonly Dictionary<GlyphButton, int> _groupOf = new();
    private Rectangle[] _frames = Array.Empty<Rectangle>();

    public RailPanel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    /// <summary>ارتفاع الزر الآن (يصغر على الشاشات القصيرة).</summary>
    public int ButtonHeight { get; private set; }

    public void AddGroup(bool accent, params GlyphButton[] buttons)
    {
        int gi = _groups.Count;
        _groups.Add((buttons, accent));
        foreach (var b in buttons)
        {
            _groupOf[b] = gi;
            b.Overlay = PaintOverButton;
            b.VisibleChanged += (_, _) => Relayout();
            Controls.Add(b);
        }
    }

    public IEnumerable<GlyphButton> Buttons => _groups.SelectMany(g => g.Buttons);

    private int Px(int v) => LogicalToDeviceUnits(v);

    /// <summary>يرص الأزرار ويحسب الإطارات. الارتفاع: 52 وينزل حتى 36 لو المكان ضيق.</summary>
    public void Relayout()
    {
        var visible = _groups.Select(g => g.Buttons.Where(b => b.Visible).ToArray()).ToList();
        int count = visible.Sum(v => v.Length), groups = visible.Count(v => v.Length > 0);
        if (count == 0) return;
        int top = Px(6), gap = Px(10);
        int h = Math.Clamp((ClientSize.Height - top - Px(4) - gap * Math.Max(0, groups - 1)) / count, Px(36), Px(52));
        // أقصر من ذلك (تكبير 200% على شاشة 1080): الفراغ بين المجموعات والأزرار أصغر حتى لا يختفي آخرها تحت الإعدادات
        if (h * count + top + Px(4) + gap * Math.Max(0, groups - 1) > ClientSize.Height)
        {
            top = Px(3); gap = Px(5);
            h = Math.Clamp((ClientSize.Height - top - Px(2) - gap * Math.Max(0, groups - 1)) / count, Px(22), Px(36));
        }
        ButtonHeight = h;
        var frames = new Rectangle[_groups.Count];
        int y = top;
        for (int gi = 0; gi < visible.Count; gi++)
        {
            if (visible[gi].Length == 0) continue;
            int start = y;
            foreach (var b in visible[gi])
            {
                var r = new Rectangle(0, y, Width, h);
                if (b.Bounds != r) b.Bounds = r;
                y += h;
            }
            frames[gi] = Rectangle.FromLTRB(Px(3), start - Px(2), Px(60), y + Px(1));
            y += gap;
        }
        _frames = frames;
        Invalidate();
        foreach (var b in Buttons) b.Invalidate();
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); Relayout(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        for (int gi = 0; gi < _frames.Length; gi++) DrawFrame(e.Graphics, gi, Point.Empty);
    }

    private void PaintOverButton(Graphics g, GlyphButton b)
    {
        if (_groupOf.TryGetValue(b, out int gi) && gi < _frames.Length) DrawFrame(g, gi, b.Location);
    }

    private void DrawFrame(Graphics g, int gi, Point origin)
    {
        var f = _frames[gi];
        if (f.Width <= 0) return;
        f.Offset(-origin.X, -origin.Y);
        bool accent = _groups[gi].Accent;
        int radius = Px(10);
        using (var path = Round(f, radius))
        using (var pen = new Pen(accent ? Theme.Current.PinBorder : Theme.MenuBorder, 1))
            g.DrawPath(pen, path);
        if (!accent) return;
        // «عبادتي»: خط ثانٍ للداخل (إطار بعرض 2)
        var inner = Rectangle.FromLTRB(f.Left + 1, f.Top + 1, f.Right - 1, f.Bottom - 1);
        using (var path = Round(inner, radius - 1))
        using (var pen = new Pen(Theme.Current.PinBorder, 1))
            g.DrawPath(pen, path);
    }

    private static GraphicsPath Round(Rectangle r, int radius)
    {
        int d = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.Left, r.Top, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
