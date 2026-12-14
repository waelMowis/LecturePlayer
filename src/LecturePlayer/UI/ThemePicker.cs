using System.Drawing.Drawing2D;

namespace LecturePlayer.UI;

/// <summary>
/// «ثيم البرنامج» في الإعدادات: بطاقة لكل اختيار (تلقائي، غامق، فاتح، أزرق، ورقي) فيها معاينة صغيرة واسمه،
/// زي المعاينة المعتمدة بالظبط. الضغط يختار (والإعدادات بتطبّقه فورًا).
/// </summary>
internal sealed class ThemePicker : Control
{
    private string _value;
    private int _hover = -1;

    public ThemePicker(string value)
    {
        _value = value;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Cursor = Cursors.Hand;
        RightToLeft = RightToLeft.Yes;
        AccessibleRole = AccessibleRole.RadioButton;
        AccessibleName = "ثيم البرنامج";
    }

    /// <summary>الاختيار الحالي: auto / dark / light / blue / sepia.</summary>
    [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Value
    {
        get => _value;
        set
        {
            if (_value == value) return;
            _value = value;
            Invalidate();
            ValueChanged?.Invoke(value);
        }
    }

    public event Action<string>? ValueChanged;

    private Rectangle CardRect(int i)
    {
        int n = ThemeManager.Choices.Length, gap = LogicalToDeviceUnits(10);
        int w = (Width - gap * (n - 1)) / n;
        // من اليمين للشمال (RTL): «تلقائي» أول واحدة على اليمين
        int x = Width - (i + 1) * w - i * gap;
        return new Rectangle(x, 0, w, Height - 1);
    }

    private int Hit(Point p)
    {
        for (int i = 0; i < ThemeManager.Choices.Length; i++) if (CardRect(i).Contains(p)) return i;
        return -1;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Panel);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        for (int i = 0; i < ThemeManager.Choices.Length; i++)
        {
            var (key, name) = ThemeManager.Choices[i];
            var r = CardRect(i);
            bool on = key == _value;
            var rf = new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2);
            Modern.FillRound(g, i == _hover && !on ? Theme.PanelLight : Theme.Back, rf, 10);
            Modern.DrawRound(g, on ? Theme.Accent : Theme.Border, rf, 10, 2f);

            // المعاينة: خلفية الشباك + شريط جانبي بلون الأزرار + لوحتين
            int pad = LogicalToDeviceUnits(6);
            var mini = new Rectangle(r.X + pad, r.Y + pad, r.Width - 2 * pad, (int)(r.Height * 0.6));
            DrawMini(g, key, mini);

            var tr = new Rectangle(r.X + 2, mini.Bottom + 2, r.Width - 4, r.Bottom - mini.Bottom - 4);
            TextRenderer.DrawText(g, name, Font, tr, on ? Theme.Strong : Theme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.RightToLeft | TextFormatFlags.EndEllipsis);
        }
        if (Focused && ShowFocusCues)
        {
            int i = Array.FindIndex(ThemeManager.Choices, c => c.Key == _value);
            if (i >= 0) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(CardRect(i), -3, -3));
        }
    }

    private static void DrawMini(Graphics g, string key, Rectangle r)
    {
        float rad = 6;
        // «تلقائي»: نصها فاتح ونصها غامق
        if (key == ThemeManager.Auto)
        {
            var L = Palette.Light; var D = Palette.Dark;
            using (var clip = Theme.RoundRect(r, rad))
            {
                var st = g.Save();
                g.SetClip(clip);
                using (var bl = new SolidBrush(L.Window)) g.FillRectangle(bl, r);
                // الخط المايل بين النصين
                var dark = new[] { new PointF(r.X + r.Width * 0.55f, r.Y), new PointF(r.Right, r.Y), new PointF(r.Right, r.Bottom), new PointF(r.X + r.Width * 0.45f, r.Bottom) };
                using (var bd = new SolidBrush(D.Window)) g.FillPolygon(bd, dark);
                g.Restore(st);
            }
            Panels(g, r, D.Accent, L.Panel, D.Panel);
            return;
        }
        var p = Palette.ByKey(key) ?? Palette.Dark;
        Modern.FillRound(g, p.Window, r, rad);
        Panels(g, r, p.Accent, p.Panel, p.Panel);
    }

    /// <summary>ثلاث خانات زي المعاينة: الشريط الجانبي (يمين) واللوحتين.</summary>
    private static void Panels(Graphics g, Rectangle r, Color accent, Color p1, Color p2)
    {
        int pad = Math.Max(3, r.Height / 14), gap = Math.Max(2, r.Height / 18);
        var inner = Rectangle.Inflate(r, -pad, -pad);
        int rail = Math.Max(6, inner.Width / 9);
        int rest = inner.Width - rail - 2 * gap;
        int a = (int)(rest * 0.42);
        var railR = new RectangleF(inner.Right - rail, inner.Y, rail, inner.Height);
        var mid = new RectangleF(railR.X - gap - a, inner.Y, a, inner.Height);
        var left = new RectangleF(inner.X, inner.Y, mid.X - gap - inner.X, inner.Height);
        Modern.FillRound(g, accent, railR, 2);
        Modern.FillRound(g, p1, mid, 2);
        Modern.FillRound(g, p2, left, 2);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int h = Hit(e.Location);
        if (h != _hover) { _hover = h; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = -1; Invalidate(); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        Focus();
        int h = Hit(e.Location);
        if (h >= 0) Value = ThemeManager.Choices[h].Key;
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int i = Array.FindIndex(ThemeManager.Choices, c => c.Key == _value);
        // RTL: السهم الشمال = اللي بعده
        if (e.KeyCode == Keys.Left) i = Math.Min(ThemeManager.Choices.Length - 1, i + 1);
        else if (e.KeyCode == Keys.Right) i = Math.Max(0, i - 1);
        else return;
        Value = ThemeManager.Choices[i].Key;
        e.Handled = true;
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}
