using System.Drawing.Drawing2D;

namespace LecturePlayer.UI;

/// <summary>
/// شريط التبويبات فوق مساحة العرض: تبويب لكل دورة أو كتاب أو سبورة أو عرض مفتوح،
/// وعلى اليسار «عبادتي» المثبّت (أخضر خفيف، يومض وقت الصلاة) ثم زر «الجلسة». الرسم يدوي من اليمين لليسار.
/// </summary>
internal sealed class TabStrip : Control
{
    public sealed record Item(string Glyph, string Title, string Tip, bool Active);

    private List<Item> _items = new();
    private readonly List<(Rectangle Tab, Rectangle Close)> _rects = new();
    private Rectangle _sessionRect, _moreRect, _actionRect, _pinRect, _extraRect, _extraClose, _ytRect, _ytClose, _pvRect, _pvClose, _dgRect, _dgClose, _radioRect, _radioClose, _radioPause;
    private bool _hoverPin, _hoverExtra, _hoverExtraClose, _hoverYt, _hoverYtClose, _hoverPv, _hoverPvClose, _hoverDg, _hoverDgClose, _hoverRadio, _hoverRadioClose, _hoverRadioPause;

    /// <summary>تبويب «خطتي» (التقويم): أول التبويبات من اليمين، يُغلق بـ ✕. فارغ = مغلق.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string ExtraText { get; set; } = "";
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool ExtraActive { get; set; }
    public event Action? ExtraClicked;
    public event Action? ExtraClosed;
    internal Rectangle ExtraRectForTest => _extraRect;
    internal Rectangle ExtraCloseRectForTest => _extraClose;
    internal static readonly Color ExtraAccent = Color.FromArgb(124, 92, 196);

    /// <summary>تبويب «بحث في يوتيوب»: بعد «خطتي» من اليمين، يُغلق بـ ✕ (والإغلاق يفرّغ الشاشة). فارغ = مغلق.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string YtText { get; set; } = "";
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool YtActive { get; set; }
    public event Action? YtClicked;
    public event Action? YtClosed;
    internal Rectangle YtRectForTest => _ytRect;
    internal Rectangle YtCloseRectForTest => _ytClose;
    internal static readonly Color YtAccent = Color.FromArgb(229, 57, 53);
    /// <summary>«▶ معاينة: …»: فيديو من بحث يوتيوب في تبويب مستقل بحجم أكبر، بعد «يوتيوب» من اليمين، يُغلق بـ ✕. فارغ = مغلق.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string PvText { get; set; } = "";
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool PvActive { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string PvTip { get; set; } = "";
    public event Action? PvClicked;
    public event Action? PvClosed;
    internal Rectangle PvRectForTest => _pvRect;
    internal Rectangle PvCloseRectForTest => _pvClose;
    /// <summary>«🌐 مواقعي»: موقع مفتوح داخل «مسار» (أيقونته أو حرف ملوّن، واسمه)، بعد «معاينة» من اليمين، يُغلق بـ ✕.</summary>
    public sealed record SiteItem(string Letter, Color Back, string Title, string Tip, bool Active, Image? Icon);
    private List<SiteItem> _siteItems = new();
    private readonly List<(Rectangle Tab, Rectangle Close)> _siteRects = new();
    private int _hoverSite = -1;
    private bool _hoverSiteClose;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public List<SiteItem> SiteItems { get => _siteItems; set => _siteItems = value ?? new(); }
    public event Action<int>? SiteClicked;
    public event Action<int>? SiteClosed;
    /// <summary>زر «+» بعد تبويبات المواقع: صفحة جديدة في المتصفح (يظهر ما دام هناك موقع مفتوح).</summary>
    public event Action? SitePlusClicked;
    private Rectangle _sitePlusRect;
    internal bool HasSitePlusForTest => !_sitePlusRect.IsEmpty;
    private bool _hoverSitePlus;
    internal Rectangle SiteRectForTest(int i) => i >= 0 && i < _siteRects.Count ? _siteRects[i].Tab : Rectangle.Empty;
    internal Rectangle SiteCloseRectForTest(int i) => i >= 0 && i < _siteRects.Count ? _siteRects[i].Close : Rectangle.Empty;

    /// <summary>«◆ المخططات»: تبويب يُغلق بـ ✕ (أول التبويبات من اليمين).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string DgText { get; set; } = "";
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool DgActive { get; set; }
    public event Action? DgClicked;
    public event Action? DgClosed;
    internal Rectangle DgRectForTest => _dgRect;
    internal Rectangle DgCloseRectForTest => _dgClose;
    internal static readonly Color DgAccent = Color.FromArgb(86, 182, 194);

    /// <summary>
    /// الراديو يعمل في الخلفية (وأنت في «عبادتي» أو كتاب أو غيرهما): زر صغير «📻 المحطة ⏸ ✕».
    /// الضغط عليه يرجع إلى الراديو، و⏸ يوقفه مؤقتًا ويكمله، و✕ يوقفه. فارغ = لا يظهر.
    /// </summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string RadioText { get; set; } = "";
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool RadioPaused { get; set; }
    public event Action? RadioClicked;
    public event Action? RadioPauseClicked;
    public event Action? RadioClosed;
    internal Rectangle RadioRectForTest => _radioRect;
    internal Rectangle RadioPauseRectForTest => _radioPause;
    internal Rectangle RadioCloseRectForTest => _radioClose;
    internal static readonly Color RadioAccent = Color.FromArgb(217, 164, 65);

    /// <summary>تبويب «عبادتي» المثبّت في أقصى يسار الشريط (لا يُغلق). فارغ = لا يظهر.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string PinText { get; set; } = "";
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string PinTip { get; set; } = "";
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool PinActive { get; set; }
    public event Action? PinClicked;
    /// <summary>زر الفأرة الأيمن على «عبادتي» (عرض كامل، مصغّر، إخفاء).</summary>
    public event Action<Point>? PinMenu;
    /// <summary>زر الفأرة الأيمن على فراغ الشريط (لإظهار «عبادتي» إن كان مخفيًا).</summary>
    public event Action<Point>? StripMenu;
    internal Rectangle PinRectForTest => _pinRect;
    internal Rectangle SessionRectForTest => _sessionRect;
    internal Rectangle FirstTabRectForTest => _rects.Count > 0 ? _rects[0].Tab : Rectangle.Empty;
    internal bool PinFlashPhaseForTest => _flashOn;

    // وقت الصلاة: التبويب يومض (مؤقت خاص به يعمل فقط أثناء الوميض)
    private readonly System.Windows.Forms.Timer _flash = new() { Interval = 550 };
    private bool _flashOn;
    /// <summary>يومض «عبادتي» (دخل وقت الصلاة ولم يُلتفت إليه بعد).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool PinFlash
    {
        get => _flash.Enabled;
        set
        {
            if (_flash.Enabled == value) return;
            _flash.Enabled = value;
            _flashOn = value;
            Invalidate();
        }
    }

    // ألوان «عبادتي»: أخضر خفيف على الخلفية الداكنة
    internal static Color PinBack => Theme.Current.PinBack;
    internal static Color PinBackHover => Theme.Current.PinBackHover;
    internal static Color PinBackActive => Theme.Current.PinBackActive;
    internal static Color PinBackFlash => Theme.Current.PinBackFlash;
    internal static Color PinBorder => Theme.Current.PinBorder;
    internal static Color PinText2 => Theme.Current.PinText;
    private int _hover = -1;
    private bool _hoverClose, _hoverSession, _hoverMore, _hoverAction;
    private int _visible;
    private readonly ToolTip _tip = new() { InitialDelay = 500 };
    private string _lastTip = "";

    /// <summary>نص زر الجلسة (مثل «📚 بلا جلسة ▾»).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string SessionText { get; set; } = "";
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool SessionActive { get; set; }
    /// <summary>زر إجراء بجوار زر الجلسة (مثل «⏹ إنهاء الحصة») — فارغ = لا يظهر.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string ActionText { get; set; } = "";
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string ActionTip { get; set; } = "";
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string SessionTip { get; set; } = "الجلسة: احفظ التبويبات المفتوحة باسم وارجع إليها لاحقًا";

    public event Action<int>? TabClicked;
    public event Action<int>? TabClosed;
    public event Action<int, Point>? TabMenu;
    public event Action<Point>? SessionClicked;
    public event Action<Point>? MoreClicked;
    public event Action? ActionClicked;

    public TabStrip()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9.25f);
        Height = 34;
        TabStop = false;
        _flash.Tick += (_, _) => { _flashOn = !_flashOn; if (!_pinRect.IsEmpty) Invalidate(_pinRect); };
    }

    public IReadOnlyList<Item> Items => _items;
    /// <summary>عدد التبويبات الظاهرة (الباقي في «▾ المزيد»).</summary>
    public int VisibleCount => _visible;

    public void SetItems(List<Item> items)
    {
        _items = items;
        _hover = -1;
        _hoverClose = false;
        // المستطيلات تُحسب الآن (لا عند الرسم): حركة الفأرة قد تسبق الرسم، وبمستطيلات قديمة يشير رقم التبويب إلى عنصر لم يعد موجودًا
        Layout2();
        Invalidate();
    }

    private int S(int v) => LogicalToDeviceUnits(v);

    private void Layout2()
    {
        _rects.Clear();
        int h = Height - S(6);
        int y = S(4);
        // «عبادتي» المثبّت في أقصى اليسار، ثم زر الحصص والجلسات بجواره
        _pinRect = Rectangle.Empty;
        int x0 = S(4);
        if (PinText.Length > 0)
        {
            int pw = Math.Min(S(300), TextRenderer.MeasureText(PinText, Font).Width + S(24));
            _pinRect = new Rectangle(x0, y, pw, h);
            x0 = _pinRect.Right + S(8);
        }
        int sw = SessionText.Length == 0 ? 0 : Math.Min(S(260), TextRenderer.MeasureText(SessionText, Font).Width + S(24));
        _sessionRect = sw == 0 ? Rectangle.Empty : new Rectangle(x0, y, sw, h);
        _actionRect = ActionText.Length == 0 ? Rectangle.Empty
            : new Rectangle((_sessionRect.IsEmpty ? x0 - S(6) : _sessionRect.Right) + S(6), y, Math.Min(S(180), TextRenderer.MeasureText(ActionText, Font).Width + S(22)), h);
        int right = Width - S(4);
        // «◆ المخططات» أول التبويبات من اليمين
        _dgRect = _dgClose = Rectangle.Empty;
        if (DgText.Length > 0)
        {
            int dw = Math.Clamp(TextRenderer.MeasureText(DgText, Font).Width + S(48), S(110), S(200));
            _dgRect = new Rectangle(right - dw, y, dw, h);
            _dgClose = new Rectangle(_dgRect.Left + S(6), _dgRect.Top + (h - S(18)) / 2, S(18), S(18));
            right = _dgRect.Left - S(4);
        }
        // «خطتي» (التقويم) بعده
        _extraRect = _extraClose = Rectangle.Empty;
        if (ExtraText.Length > 0)
        {
            int ew = Math.Clamp(TextRenderer.MeasureText(ExtraText, Font).Width + S(48), S(110), S(200));
            _extraRect = new Rectangle(right - ew, y, ew, h);
            _extraClose = new Rectangle(_extraRect.Left + S(6), _extraRect.Top + (h - S(18)) / 2, S(18), S(18));
            right = _extraRect.Left - S(4);
        }
        // «بحث في يوتيوب» بعده
        _ytRect = _ytClose = Rectangle.Empty;
        if (YtText.Length > 0)
        {
            int yw = Math.Clamp(TextRenderer.MeasureText(YtText, Font).Width + S(48), S(110), S(200));
            _ytRect = new Rectangle(right - yw, y, yw, h);
            _ytClose = new Rectangle(_ytRect.Left + S(6), _ytRect.Top + (h - S(18)) / 2, S(18), S(18));
            right = _ytRect.Left - S(4);
        }
        // «▶ معاينة» بعد «يوتيوب»
        _pvRect = _pvClose = Rectangle.Empty;
        if (PvText.Length > 0)
        {
            int vw = Math.Clamp(TextRenderer.MeasureText(PvText, Font).Width + S(48), S(140), S(240));
            _pvRect = new Rectangle(right - vw, y, vw, h);
            _pvClose = new Rectangle(_pvRect.Left + S(6), _pvRect.Top + (h - S(18)) / 2, S(18), S(18));
            right = _pvRect.Left - S(4);
        }
        // المواقع المفتوحة بعد «معاينة»
        _siteRects.Clear();
        bool plus = _siteItems.Count > 0 && SitePlusClicked != null;
        int plusRoom = plus ? h + S(2) : 0;   // زر + يبقى ظاهرًا: التبويبات تضيق له
        foreach (var si in _siteItems)
        {
            int sw2 = Math.Clamp(TextRenderer.MeasureText(si.Title, Font).Width + S(66), S(120), S(230));
            if (right - sw2 - plusRoom < S(200)) sw2 = Math.Max(S(96), right - plusRoom - S(200));
            var r = new Rectangle(right - sw2, y, sw2, h);
            _siteRects.Add((r, new Rectangle(r.Left + S(6), r.Top + (h - S(18)) / 2, S(18), S(18))));
            right = r.Left - S(4);
        }
        _sitePlusRect = Rectangle.Empty;
        if (plus && right - h > S(100))
        {
            _sitePlusRect = new Rectangle(right - h, y + S(2), h - S(4), h - S(4));
            right = _sitePlusRect.Left - S(6);
        }
        // الراديو في الخلفية بعدهم
        _radioRect = _radioClose = _radioPause = Rectangle.Empty;
        if (RadioText.Length > 0)
        {
            int rw = Math.Clamp(TextRenderer.MeasureText(RadioText, Font).Width + S(72), S(140), S(240));
            _radioRect = new Rectangle(right - rw, y, rw, h);
            _radioClose = new Rectangle(_radioRect.Left + S(6), _radioRect.Top + (h - S(18)) / 2, S(18), S(18));
            _radioPause = new Rectangle(_radioClose.Right + S(4), _radioClose.Top - S(2), S(22), S(22));
            right = _radioRect.Left - S(4);
        }
        int left = (!_actionRect.IsEmpty ? _actionRect.Right : !_sessionRect.IsEmpty ? _sessionRect.Right : _pinRect.IsEmpty ? 0 : _pinRect.Right) + S(10);
        int moreW = S(46);
        int avail = right - left;
        if (_items.Count == 0) { _visible = 0; _moreRect = Rectangle.Empty; return; }

        var natural = _items.Select(i => Math.Clamp(TextRenderer.MeasureText(i.Glyph + "  " + i.Title, Font).Width + S(48), S(110), S(240))).ToList();
        int min = S(96);
        int total = natural.Sum() + S(4) * _items.Count;
        List<int> widths = natural;
        if (total > avail)
        {
            int each = Math.Max(min, (avail - S(4) * _items.Count) / _items.Count);
            widths = natural.Select(w => Math.Min(w, each)).ToList();
        }
        // ما لا يتسع يذهب إلى «المزيد»
        _visible = 0;
        int x = right, need = 0;
        for (int i = 0; i < _items.Count; i++)
        {
            int w = widths[i];
            bool last = i == _items.Count - 1;
            int reserve = last ? 0 : moreW + S(4);
            if (need + w + S(4) + reserve > avail && i > 0) break;
            need += w + S(4);
            _visible++;
        }
        for (int i = 0; i < _visible; i++)
        {
            int w = widths[i];
            var r = new Rectangle(x - w, y, w, h);
            var c = new Rectangle(r.Left + S(6), r.Top + (h - S(18)) / 2, S(18), S(18));
            _rects.Add((r, c));
            x -= w + S(4);
        }
        _moreRect = _visible < _items.Count ? new Rectangle(x - moreW, y, moreW, h) : Rectangle.Empty;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Layout2();
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);

        if (!_pinRect.IsEmpty)
        {
            bool flash = PinFlash && _flashOn;
            using var path = Round(_pinRect, S(8));
            using var fill = new SolidBrush(flash ? PinBackFlash : PinActive ? PinBackActive : _hoverPin ? PinBackHover : PinBack);
            using var pen = new Pen(PinActive || PinFlash ? Theme.Success : PinBorder);
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
            if (PinActive)
            {
                using var acc = new SolidBrush(Theme.Success);
                g.FillRectangle(acc, _pinRect.Left + S(8), _pinRect.Bottom - S(3), _pinRect.Width - S(16), S(3));
            }
            TextRenderer.DrawText(g, PinText, Font, _pinRect, flash ? Color.White : PinActive ? Theme.Strong : PinText2,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.RightToLeft | TextFormatFlags.SingleLine);
        }

        // زر الجلسة
        if (!_sessionRect.IsEmpty)
        using (var path = Round(_sessionRect, S(8)))
        using (var fill = new SolidBrush(_hoverSession ? Theme.PanelLight : SessionActive ? Theme.AccentDark : Theme.Panel))
        using (var pen = new Pen(SessionActive ? Theme.Accent : Theme.Border))
        {
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
        }
        TextRenderer.DrawText(g, SessionText, Font, _sessionRect, SessionActive ? Theme.SelText : Theme.Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.RightToLeft);

        if (!_actionRect.IsEmpty)
        {
            using var path = Round(_actionRect, S(8));
            using var fill = new SolidBrush(_hoverAction ? Theme.Danger : Theme.Panel);
            using var pen = new Pen(Theme.Danger);
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
            TextRenderer.DrawText(g, ActionText, Font, _actionRect, _hoverAction ? Color.White : Theme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.RightToLeft);
        }

        DrawExtraTab(g, _extraRect, _extraClose, ExtraText, ExtraActive, _hoverExtra, _hoverExtraClose, ExtraAccent);
        DrawExtraTab(g, _ytRect, _ytClose, YtText, YtActive, _hoverYt, _hoverYtClose, YtAccent);
        DrawExtraTab(g, _pvRect, _pvClose, PvText, PvActive, _hoverPv, _hoverPvClose, YtAccent);
        DrawExtraTab(g, _dgRect, _dgClose, DgText, DgActive, _hoverDg, _hoverDgClose, DgAccent);
        for (int i = 0; i < _siteRects.Count && i < _siteItems.Count; i++) DrawSiteTab(g, i);
        if (!_sitePlusRect.IsEmpty)
        {
            using var path = Round(_sitePlusRect, S(7));
            using var fill = new SolidBrush(_hoverSitePlus ? Theme.PanelLight : Theme.Back);
            using var pen = new Pen(Theme.Border);
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
            using var plus = new Pen(_hoverSitePlus ? Theme.Strong : Theme.Text, Math.Max(1.5f, S(2) * 0.8f));
            int cx = _sitePlusRect.Left + _sitePlusRect.Width / 2, cy = _sitePlusRect.Top + _sitePlusRect.Height / 2, r = S(6);
            g.DrawLine(plus, cx - r, cy, cx + r, cy);
            g.DrawLine(plus, cx, cy - r, cx, cy + r);
        }
        DrawRadioChip(g);

        for (int i = 0; i < _rects.Count && i < _items.Count; i++)
        {
            var (r, c) = _rects[i];
            var it = _items[i];
            bool hot = i == _hover;
            using (var path = Round(r, S(8)))
            using (var fill = new SolidBrush(it.Active ? Theme.Panel : hot ? Theme.PanelLight : Theme.Back))
            {
                g.FillPath(fill, path);
                if (it.Active)
                {
                    using var pen = new Pen(Theme.Border);
                    g.DrawPath(pen, path);
                    using var acc = new SolidBrush(Theme.Accent);
                    g.FillRectangle(acc, r.Left + S(8), r.Bottom - S(3), r.Width - S(16), S(3));
                }
            }
            var textRect = new Rectangle(c.Right + S(4), r.Top, r.Right - c.Right - S(10), r.Height);
            TextRenderer.DrawText(g, it.Glyph + "  " + it.Title, Font, textRect, it.Active ? Theme.Strong : Theme.Muted,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.RightToLeft | TextFormatFlags.SingleLine);
            if (it.Active || hot)
            {
                bool hc = hot && _hoverClose;
                if (hc) using (var b = new SolidBrush(Theme.Danger)) g.FillEllipse(b, c);
                TextRenderer.DrawText(g, "✕", Font, c, hc ? Color.White : Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }

        if (!_moreRect.IsEmpty)
        {
            using var path = Round(_moreRect, S(8));
            using var fill = new SolidBrush(_hoverMore ? Theme.PanelLight : Theme.Back);
            g.FillPath(fill, path);
            TextRenderer.DrawText(g, $"▾ {_items.Count - _visible}", Font, _moreRect, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    private static GraphicsPath Round(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        int d = radius * 2;
        p.AddArc(r.Left, r.Top, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    private int HitTab(Point p)
    {
        for (int i = 0; i < _rects.Count && i < _items.Count; i++) if (_rects[i].Tab.Contains(p)) return i;
        return -1;
    }

    /// <summary>تبويب خاص يُغلق بـ ✕ («خطتي» و«بحث في يوتيوب»): خط ملوّن أسفله وهو ظاهر.</summary>
    private void DrawExtraTab(Graphics g, Rectangle rect, Rectangle close, string text, bool active, bool hover, bool hoverClose, Color accent)
    {
        if (rect.IsEmpty) return;
        using (var path = Round(rect, S(8)))
        using (var fill = new SolidBrush(active ? Theme.Panel : hover ? Theme.PanelLight : Theme.Back))
        {
            g.FillPath(fill, path);
            if (active)
            {
                using var pen = new Pen(Theme.Border);
                g.DrawPath(pen, path);
                using var acc = new SolidBrush(accent);
                g.FillRectangle(acc, rect.Left + S(8), rect.Bottom - S(3), rect.Width - S(16), S(3));
            }
        }
        var tr = new Rectangle(close.Right + S(4), rect.Top, rect.Right - close.Right - S(10), rect.Height);
        TextRenderer.DrawText(g, text, Font, tr, active ? Theme.Strong : Theme.Text,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.RightToLeft | TextFormatFlags.SingleLine);
        // زر الإغلاق ظاهر دائمًا: إغلاق التقويم كان غير واضح
        if (hoverClose) using (var b = new SolidBrush(Theme.Danger)) g.FillEllipse(b, close);
        TextRenderer.DrawText(g, "✕", Font, close, hoverClose ? Color.White : Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    /// <summary>تبويب موقع: مثل التبويبات الخاصة، وعلى يمين الاسم أيقونة الموقع (أو حرفه على مربع ملوّن).</summary>
    private void DrawSiteTab(Graphics g, int i)
    {
        var (rect, close) = _siteRects[i];
        var it = _siteItems[i];
        bool hover = i == _hoverSite, hoverClose = hover && _hoverSiteClose;
        using (var path = Round(rect, S(8)))
        using (var fill = new SolidBrush(it.Active ? Theme.Panel : hover ? Theme.PanelLight : Theme.Back))
        {
            g.FillPath(fill, path);
            if (it.Active)
            {
                using var pen = new Pen(Theme.Border);
                g.DrawPath(pen, path);
                using var acc = new SolidBrush(Theme.Accent);
                g.FillRectangle(acc, rect.Left + S(8), rect.Bottom - S(3), rect.Width - S(16), S(3));
            }
        }
        int fs = S(16);
        var icon = new Rectangle(rect.Right - S(10) - fs, rect.Top + (rect.Height - fs) / 2, fs, fs);
        if (it.Icon != null)
        {
            var old = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            try { g.DrawImage(it.Icon, icon); } catch { }
            g.InterpolationMode = old;
        }
        else
        {
            using var ip = Round(icon, S(4));
            using var ib = new SolidBrush(it.Back);
            g.FillPath(ib, ip);
            using var lf = new Font(Font.FontFamily, Font.Size * 0.78f, FontStyle.Bold);
            TextRenderer.DrawText(g, it.Letter, lf, icon, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        var tr = new Rectangle(close.Right + S(4), rect.Top, icon.Left - S(6) - close.Right - S(4), rect.Height);
        TextRenderer.DrawText(g, it.Title, Font, tr, it.Active ? Theme.Strong : Theme.Text,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.RightToLeft | TextFormatFlags.SingleLine);
        if (hoverClose) using (var b = new SolidBrush(Theme.Danger)) g.FillEllipse(b, close);
        TextRenderer.DrawText(g, "✕", Font, close, hoverClose ? Color.White : Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    /// <summary>زر الراديو في الخلفية: إطار بلون الراديو، والاسم، ثم ⏸/▶ و✕ ظاهرين دائمًا.</summary>
    private void DrawRadioChip(Graphics g)
    {
        if (_radioRect.IsEmpty) return;
        using (var path = Round(_radioRect, S(8)))
        using (var fill = new SolidBrush(_hoverRadio && !_hoverRadioClose && !_hoverRadioPause ? Theme.PanelLight : Theme.Back))
        using (var pen = new Pen(RadioAccent))
        {
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
        }
        var tr = new Rectangle(_radioPause.Right + S(4), _radioRect.Top, _radioRect.Right - _radioPause.Right - S(10), _radioRect.Height);
        TextRenderer.DrawText(g, RadioText, Font, tr, Theme.Text,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.RightToLeft | TextFormatFlags.SingleLine);
        // ⏸ / ▶ مرسومان (لا خط): يظهران بالشكل نفسه على كل جهاز
        using (var b = new SolidBrush(_hoverRadioPause ? RadioAccent : Theme.PanelLight)) g.FillEllipse(b, _radioPause);
        var c = new PointF(_radioPause.Left + _radioPause.Width / 2f, _radioPause.Top + _radioPause.Height / 2f);
        using (var ib = new SolidBrush(_hoverRadioPause ? Color.Black : Theme.Text))
        {
            float u = S(4);
            if (RadioPaused)
                g.FillPolygon(ib, new[] { new PointF(c.X - u * 0.8f, c.Y - u * 1.2f), new PointF(c.X - u * 0.8f, c.Y + u * 1.2f), new PointF(c.X + u * 1.2f, c.Y) });
            else
            {
                g.FillRectangle(ib, c.X - u * 1.05f, c.Y - u * 1.1f, u * 0.7f, u * 2.2f);
                g.FillRectangle(ib, c.X + u * 0.35f, c.Y - u * 1.1f, u * 0.7f, u * 2.2f);
            }
        }
        if (_hoverRadioClose) using (var b = new SolidBrush(Theme.Danger)) g.FillEllipse(b, _radioClose);
        TextRenderer.DrawText(g, "✕", Font, _radioClose, _hoverRadioClose ? Color.White : Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); Layout2(); }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int h = HitTab(e.Location);
        bool hc = h >= 0 && _rects[h].Close.Contains(e.Location);
        bool hs = _sessionRect.Contains(e.Location), hm = !_moreRect.IsEmpty && _moreRect.Contains(e.Location);
        bool ha = !_actionRect.IsEmpty && _actionRect.Contains(e.Location);
        bool hp = !_pinRect.IsEmpty && _pinRect.Contains(e.Location);
        bool hx = !_extraRect.IsEmpty && _extraRect.Contains(e.Location), hxc = hx && _extraClose.Contains(e.Location);
        bool hy = !_ytRect.IsEmpty && _ytRect.Contains(e.Location), hyc = hy && _ytClose.Contains(e.Location);
        bool hd = !_dgRect.IsEmpty && _dgRect.Contains(e.Location), hdc = hd && _dgClose.Contains(e.Location);
        bool hv = !_pvRect.IsEmpty && _pvRect.Contains(e.Location), hvc = hv && _pvClose.Contains(e.Location);
        int hst = -1;
        for (int i = 0; i < _siteRects.Count; i++) if (_siteRects[i].Tab.Contains(e.Location)) { hst = i; break; }
        bool hstc = hst >= 0 && _siteRects[hst].Close.Contains(e.Location);
        bool hsp = !_sitePlusRect.IsEmpty && _sitePlusRect.Contains(e.Location);
        if (hsp != _hoverSitePlus) { _hoverSitePlus = hsp; Invalidate(); }
        bool hr = !_radioRect.IsEmpty && _radioRect.Contains(e.Location), hrc = hr && _radioClose.Contains(e.Location), hrp = hr && _radioPause.Contains(e.Location);
        if (h != _hover || hc != _hoverClose || hs != _hoverSession || hm != _hoverMore || ha != _hoverAction || hp != _hoverPin || hx != _hoverExtra || hxc != _hoverExtraClose || hy != _hoverYt || hyc != _hoverYtClose || hd != _hoverDg || hdc != _hoverDgClose || hv != _hoverPv || hvc != _hoverPvClose
            || hr != _hoverRadio || hrc != _hoverRadioClose || hrp != _hoverRadioPause || hst != _hoverSite || hstc != _hoverSiteClose)
        {
            _hover = h; _hoverClose = hc; _hoverSession = hs; _hoverMore = hm; _hoverAction = ha; _hoverPin = hp; _hoverExtra = hx; _hoverExtraClose = hxc; _hoverYt = hy; _hoverYtClose = hyc; _hoverDg = hd; _hoverDgClose = hdc; _hoverPv = hv; _hoverPvClose = hvc;
            _hoverRadio = hr; _hoverRadioClose = hrc; _hoverRadioPause = hrp;
            _hoverSite = hst; _hoverSiteClose = hstc;
            Invalidate();
        }
        string tip = h >= 0 && h < _items.Count ? (hc ? "إغلاق التبويب (Ctrl+W)" : _items[h].Tip) : hs ? SessionTip : ha ? ActionTip : hp ? PinTip
            : hxc ? "إغلاق «خطتي»" : hx ? "خطتي: تقويم المذاكرة — شهر وأسبوع ويوم"
            : hyc ? "إغلاق البحث في يوتيوب (تُمسح النتائج والصور من الذاكرة)" : hy ? "بحث في يوتيوب (Ctrl+Shift+Y)"
            : hvc ? "إغلاق المعاينة" : hv ? PvTip
            : hsp ? "صفحة جديدة في المتصفح (Ctrl+T)"
            : hstc ? "إغلاق الموقع (Ctrl+W)" : hst >= 0 && hst < _siteItems.Count ? _siteItems[hst].Tip
            : hdc ? "إغلاق «المخططات» (يُحفظ آخر تعديل)" : hd ? "المخططات (Ctrl+Alt+D)"
            : hrc ? "إيقاف الراديو" : hrp ? (RadioPaused ? "تشغيل الراديو" : "إيقاف الراديو مؤقتًا") : hr ? "الراديو يعمل في الخلفية: اضغط للرجوع إليه" : "";
        if (tip != _lastTip) { _lastTip = tip; _tip.SetToolTip(this, tip); }
        Cursor = h >= 0 || hs || hm || ha || hp || hx || hy || hv || hd || hr || hst >= 0 || hsp ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -1; _hoverClose = _hoverSession = _hoverMore = _hoverAction = _hoverPin = _hoverExtra = _hoverExtraClose = _hoverYt = _hoverYtClose = _hoverPv = _hoverPvClose = _hoverDg = _hoverDgClose = false;
        _hoverRadio = _hoverRadioClose = _hoverRadioPause = false;
        _hoverSite = -1; _hoverSiteClose = false; _hoverSitePlus = false;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!_pinRect.IsEmpty && _pinRect.Contains(e.Location))
        {
            if (e.Button == MouseButtons.Left) PinClicked?.Invoke();
            else if (e.Button == MouseButtons.Right) PinMenu?.Invoke(PointToScreen(e.Location));
            return;
        }
        if (!_extraRect.IsEmpty && _extraRect.Contains(e.Location))
        {
            if (e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Left && _extraClose.Contains(e.Location))) ExtraClosed?.Invoke();
            else if (e.Button == MouseButtons.Left) ExtraClicked?.Invoke();
            return;
        }
        if (!_ytRect.IsEmpty && _ytRect.Contains(e.Location))
        {
            if (e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Left && _ytClose.Contains(e.Location))) YtClosed?.Invoke();
            else if (e.Button == MouseButtons.Left) YtClicked?.Invoke();
            return;
        }
        if (!_pvRect.IsEmpty && _pvRect.Contains(e.Location))
        {
            if (e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Left && _pvClose.Contains(e.Location))) PvClosed?.Invoke();
            else if (e.Button == MouseButtons.Left) PvClicked?.Invoke();
            return;
        }
        if (!_dgRect.IsEmpty && _dgRect.Contains(e.Location))
        {
            if (e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Left && _dgClose.Contains(e.Location))) DgClosed?.Invoke();
            else if (e.Button == MouseButtons.Left) DgClicked?.Invoke();
            return;
        }
        if (!_sitePlusRect.IsEmpty && _sitePlusRect.Contains(e.Location)) { if (e.Button == MouseButtons.Left) SitePlusClicked?.Invoke(); return; }
        for (int i = 0; i < _siteRects.Count; i++)
        {
            if (!_siteRects[i].Tab.Contains(e.Location)) continue;
            if (e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Left && _siteRects[i].Close.Contains(e.Location))) SiteClosed?.Invoke(i);
            else if (e.Button == MouseButtons.Left) SiteClicked?.Invoke(i);
            return;
        }
        if (!_radioRect.IsEmpty && _radioRect.Contains(e.Location))
        {
            if (e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Left && _radioClose.Contains(e.Location))) RadioClosed?.Invoke();
            else if (e.Button == MouseButtons.Left && _radioPause.Contains(e.Location)) RadioPauseClicked?.Invoke();
            else if (e.Button == MouseButtons.Left) RadioClicked?.Invoke();
            return;
        }
        if (!_sessionRect.IsEmpty && _sessionRect.Contains(e.Location)) { SessionClicked?.Invoke(PointToScreen(new Point(_sessionRect.Left, _sessionRect.Bottom))); return; }
        if (!_actionRect.IsEmpty && _actionRect.Contains(e.Location)) { if (e.Button == MouseButtons.Left) ActionClicked?.Invoke(); return; }
        if (!_moreRect.IsEmpty && _moreRect.Contains(e.Location)) { MoreClicked?.Invoke(PointToScreen(new Point(_moreRect.Left, _moreRect.Bottom))); return; }
        int h = HitTab(e.Location);
        if (h < 0) { if (e.Button == MouseButtons.Right) StripMenu?.Invoke(PointToScreen(e.Location)); return; }
        if (e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Left && _rects[h].Close.Contains(e.Location))) { TabClosed?.Invoke(h); return; }
        if (e.Button == MouseButtons.Right) { TabMenu?.Invoke(h, PointToScreen(e.Location)); return; }
        if (e.Button == MouseButtons.Left) TabClicked?.Invoke(h);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _flash.Dispose(); _tip.Dispose(); }
        base.Dispose(disposing);
    }
}
