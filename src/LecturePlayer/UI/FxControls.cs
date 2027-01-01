using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace LecturePlayer.UI;

/// <summary>
/// شريط تحكم مرسوم بتصميم البرنامج (رأسي للمعادل والميكسر، أفقي للإعدادات): السحب، العجلة، الأسهم،
/// والنقر المزدوج يعيد القيمة الافتراضية.
/// </summary>
internal sealed class FxFader : Control
{
    private float _value;
    private bool _drag;
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float Minimum { get; init; }
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float Maximum { get; init; } = 1;
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float Default { get; init; }
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float Step { get; init; } = 1;
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Vertical { get; init; } = true;
    /// <summary>الاسم فوق (أو يمين) الشريط.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Caption { get; set; } = "";
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<float, string> Format { get; set; } = v => v.ToString("0.#");
    /// <summary>خط عند هذه القيمة (صفر المعادل مثلًا).</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float? Mark { get; init; }
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color Fill { get; set; } = Theme.Accent;
    /// <summary>لون التعبئة تحت الخط (خفض في المعادل مثلًا)؛ null = نفس Fill.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color? FillBelow { get; set; }
    public event Action<FxFader>? ValueChanged;
    /// <summary>القيمة تغيّرت بسحب انتهى أو بأمر واحد (للحفظ).</summary>
    public event Action<FxFader>? Committed;

    public FxFader()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Font = new Font("Segoe UI", 8.5f);
        ForeColor = Theme.Text;
        BackColor = Theme.Panel;
        TabStop = true;
        Cursor = Cursors.Hand;
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float Value
    {
        get => _value;
        set
        {
            float v = Math.Clamp(float.IsFinite(value) ? value : Default, Minimum, Maximum);
            if (Step > 0) v = Minimum + (float)Math.Round((v - Minimum) / Step) * Step;
            v = Math.Clamp(v, Minimum, Maximum);
            if (v == _value) return;
            _value = v;
            Invalidate();
        }
    }

    /// <summary>يضبط القيمة كأن المستخدم غيّرها (يطلق الحدثين).</summary>
    public void SetByUser(float v)
    {
        float old = _value;
        Value = v;
        if (_value != old) { ValueChanged?.Invoke(this); }
    }

    private int P(int v) => LogicalToDeviceUnits(v);

    private Rectangle Track
    {
        get
        {
            if (Vertical) return new Rectangle(Width / 2 - P(3), P(20), P(6), Math.Max(10, Height - P(42)));
            int captionW = string.IsNullOrEmpty(Caption) ? 0 : Math.Min(P(150), Width / 3);
            int valueW = P(56);
            return new Rectangle(valueW + P(6), Height / 2 - P(3), Math.Max(10, Width - captionW - valueW - P(18)), P(6));
        }
    }

    private float Fraction => Maximum > Minimum ? (_value - Minimum) / (Maximum - Minimum) : 0;

    private float FromPoint(Point p)
    {
        var t = Track;
        float f = Vertical ? 1f - (p.Y - t.Top) / (float)Math.Max(1, t.Height) : (p.X - t.Left) / (float)Math.Max(1, t.Width);
        return Minimum + Math.Clamp(f, 0, 1) * (Maximum - Minimum);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        _drag = true;
        Capture = true;
        SetByUser(FromPoint(e.Location));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_drag) SetByUser(FromPoint(e.Location));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!_drag) return;
        _drag = false;
        Capture = false;
        Committed?.Invoke(this);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        SetByUser(Default);
        Committed?.Invoke(this);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        SetByUser(_value + Math.Sign(e.Delta) * Math.Max(Step, (Maximum - Minimum) / 40f));
        Committed?.Invoke(this);
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Up or Keys.Down or Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        float step = Math.Max(Step, (Maximum - Minimum) / 40f);
        float d = e.KeyCode switch { Keys.Up or Keys.Right => step, Keys.Down or Keys.Left => -step, Keys.PageUp => step * 5, Keys.PageDown => -step * 5, _ => 0 };
        if (e.KeyCode == Keys.Home) { SetByUser(Default); Committed?.Invoke(this); e.Handled = true; return; }
        if (d == 0) return;
        SetByUser(_value + d);
        Committed?.Invoke(this);
        e.Handled = true;
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        var t = Track;
        var fill = !Enabled ? Theme.Badge : FillBelow is Color below && Mark is float mk && _value < mk ? below : Fill;
        Modern.FillRound(g, Theme.Input, t, 3);
        float f = Fraction;
        float mf = Mark is float m && Maximum > Minimum ? (m - Minimum) / (Maximum - Minimum) : 0;
        var text = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        if (Vertical)
        {
            float y = t.Bottom - f * t.Height, my = t.Bottom - mf * t.Height;
            var r = new RectangleF(t.Left, Math.Min(y, my), t.Width, Math.Abs(my - y));
            if (r.Height > 0.5f) Modern.FillRound(g, fill, r, 3);
            if (Mark != null) using (var p = new Pen(Theme.Muted)) g.DrawLine(p, t.Left - 5, my, t.Right + 4, my);
            var knob = new RectangleF(Width / 2f - P(9), y - P(5), P(18), P(10));
            Modern.FillRound(g, Focused ? Theme.Text : Theme.Muted, knob, 4);
            TextRenderer.DrawText(g, Caption, Font, new Rectangle(0, 0, Width, P(18)), Theme.Muted, text);
            TextRenderer.DrawText(g, Format(_value), Font, new Rectangle(0, Height - P(20), Width, P(18)), Enabled ? Theme.Text : Theme.Muted, text);
        }
        else
        {
            float x = t.Left + f * t.Width, mx = t.Left + mf * t.Width;
            var r = new RectangleF(Math.Min(x, mx), t.Top, Math.Abs(mx - x), t.Height);
            if (r.Width > 0.5f) Modern.FillRound(g, fill, r, 3);
            if (Mark != null) using (var p = new Pen(Theme.Muted)) g.DrawLine(p, mx, t.Top - 5, mx, t.Bottom + 4);
            var knob = new RectangleF(x - P(5), Height / 2f - P(9), P(10), P(18));
            Modern.FillRound(g, Focused ? Theme.Text : Theme.Muted, knob, 4);
            int captionW = Width - t.Right - 10;
            TextRenderer.DrawText(g, Caption, Font, new Rectangle(t.Right + 8, 0, captionW, Height), Enabled ? Theme.Text : Theme.Muted,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.RightToLeft | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, Format(_value), Font, new Rectangle(0, 0, t.Left - 4, Height), Enabled ? Theme.Text : Theme.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }
}

/// <summary>مقياس مستوى رأسي (ديسيبل من −60 إلى 0) مع ذروة تتلاشى.</summary>
internal sealed class FxMeter : Control
{
    private float _level, _peak;
    private DateTime _peakAt;

    public FxMeter()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        BackColor = Theme.Panel;
        Width = 8;
    }

    /// <summary>مستوى خطي 0..1+ (يتلاشى بنعومة).</summary>
    public void Push(float linear)
    {
        float db = linear > 1e-5f ? 20f * MathF.Log10(linear) : -100f;
        float f = Math.Clamp((db + 60f) / 60f, 0f, 1f);
        _level = f > _level ? f : Math.Max(f, _level - 0.04f);
        if (f >= _peak || (DateTime.UtcNow - _peakAt).TotalSeconds > 1.2) { _peak = f; _peakAt = DateTime.UtcNow; }
        Invalidate();
    }

    public float Level => _level;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        var r = new Rectangle(0, 0, Width, Height);
        using (var b = new SolidBrush(Theme.Input)) g.FillRectangle(b, r);
        int h = (int)(_level * Height);
        if (h > 0)
        {
            var bar = new Rectangle(0, Height - h, Width, h);
            using var lg = new LinearGradientBrush(new Rectangle(0, 0, Width, Math.Max(1, Height)), Theme.Danger, Theme.Success, LinearGradientMode.Vertical);
            var blend = new ColorBlend
            {
                Colors = new[] { Theme.Danger, Theme.Folder, Theme.Success, Theme.Success },
                Positions = new[] { 0f, 0.1f, 0.3f, 1f }
            };
            lg.InterpolationColors = blend;
            g.FillRectangle(lg, bar);
        }
        if (_peak > 0.01f)
        {
            int y = Height - (int)(_peak * Height);
            using var p = new Pen(_peak > 0.97f ? Theme.Danger : Theme.Text);
            g.DrawLine(p, 0, y, Width, y);
        }
    }
}
