using System.Globalization;
using LecturePlayer.Data;

namespace LecturePlayer.UI;

/// <summary>
/// شاشة «عبادتي» الكاملة داخل مساحة العرض الرئيسية (تبويب مثبّت في أول شريط التبويبات):
/// شريط علوي بالصلاة القادمة وعدّ تنازلي بالثانية والتاريخ الهجري، وأقسام جانبية (المواقيت، الأذكار، المصحف، متابعتي)،
/// وبطاقات الصلوات الكبيرة وعلى كل منها «صلّيت».
/// </summary>
internal sealed class IbadaView : Panel
{
    private readonly AppSettings _settings;
    private readonly Func<DateTime> _nowUtc;
    private readonly HeaderLine _header = new() { Dock = DockStyle.Top, BackColor = Theme.Panel };
    private readonly FlowLayoutPanel _nav = new() { Dock = DockStyle.Right, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Panel, Padding = new Padding(10, 14, 10, 10) };
    private readonly Panel _body = new() { Dock = DockStyle.Fill, BackColor = Theme.Window, Padding = new Padding(18, 14, 18, 14) };
    private readonly Dictionary<string, (NavButton Button, Control Page, Action? OnShow)> _pages = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };

    // ---- الشريط العلوي ----
    private readonly Label _nextName = new(), _countdown = new(), _date = new(), _place = new();
    internal string DateTextForTest => _date.Text;

    // ---- المواقيت ----
    private readonly PrayerCard[] _cards = new PrayerCard[6];
    private readonly Label _qibla = new(), _method = new(), _adhkarLine = new();
    private readonly PillButton _changeCity = new("تغيير المدينة…"), _prefs = new("إعدادات المواقيت…"), _morningBtn = new("أذكار الصباح"), _eveningBtn = new("أذكار المساء");
    private DateOnly _shownDay;

    public string? CurrentPage { get; private set; }
    internal Prayer? HighlightedForTest { get; private set; }
    internal string NextTextForTest => _nextName.Text + " " + _countdown.Text;
    internal string TimeTextForTest(Prayer p) => _cards[(int)p].TimeText;
    internal string MarkTextForTest(Prayer p) => _cards[(int)p].MarkText;
    internal bool CanMarkForTest(Prayer p) => _cards[(int)p].MarkEnabled;
    internal void MarkForTest(Prayer p, PrayerStatus s) => Marked?.Invoke(p, s);

    public event Action? ChangeCityRequested, PrefsRequested;
    /// <summary>تعليم صلاة من بطاقتها (اليوم).</summary>
    public event Action<Prayer, PrayerStatus>? Marked;
    public event Action<string>? AdhkarRequested;
    /// <summary>حال الصلاة اليوم؛ null = لا متابعة (جهاز مشترك).</summary>
    public Func<DateOnly, Prayer, PrayerStatus?>? StatusOf;
    /// <summary>هل أُتمّ قسم الأذكار اليوم.</summary>
    public Func<DateOnly, string, bool>? AdhkarDoneOf;

    public IbadaView(AppSettings settings, Func<DateTime> nowUtc)
    {
        _settings = settings;
        _nowUtc = nowUtc;
        Dock = DockStyle.Fill;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        RightToLeft = RightToLeft.Yes;
        Font = new Font("Segoe UI", 10f);
        Visible = false;

        BuildHeader();
        _nav.Width = LogicalToDeviceUnits(200);
        Controls.Add(_body);
        Controls.Add(_nav);
        Controls.Add(_header);
        AddPage("prayer", "🕌", "المواقيت", BuildPrayerPage(), RefreshPrayer);
        _timer.Tick += (_, _) => Tick();
        VisibleChanged += (_, _) => { if (Visible) { _timer.Start(); Tick(); } else _timer.Stop(); };
        Disposed += (_, _) => _timer.Dispose();
        ShowPage("prayer");
        // مساحة ضيقة (شاشة مكبَّرة والمكتبة ظاهرة): الأقسام أضيق والمواقيت صفّان
        Resize += (_, _) =>
        {
            int w = LogicalToDeviceUnits(Width < LogicalToDeviceUnits(700) ? 140 : 200);
            if (_nav.Width == w) return;
            _nav.Width = w;
            foreach (var p in _pages.Values) p.Button.Width = w - _nav.Padding.Horizontal;
        };
    }

    // =====================================================================
    //  الهيكل
    // =====================================================================

    private sealed class NavButton : Control
    {
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Active { get => _active; set { _active = value; Invalidate(); } }
        private bool _active, _hot;
        private readonly string _glyph;
        public NavButton(string glyph, string text)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            _glyph = glyph; Text = text; Cursor = Cursors.Hand;
            Font = new Font("Segoe UI", 12f);
            Margin = new Padding(0, 0, 0, 6);
        }
        protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hot = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? Theme.Panel);
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var b = new SolidBrush(_active ? Theme.AccentDark : _hot ? Theme.PanelLight : Theme.Panel)) g.FillRectangle(b, r);
            if (_active) using (var a = new SolidBrush(Theme.Success)) g.FillRectangle(a, Width - LogicalToDeviceUnits(4), 0, LogicalToDeviceUnits(4), Height);
            TextRenderer.DrawText(g, _glyph + "   " + Text, Font, new Rectangle(LogicalToDeviceUnits(10), 0, Width - LogicalToDeviceUnits(22), Height), _active ? Theme.SelText : Theme.Text,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.RightToLeft | TextFormatFlags.SingleLine);
        }
    }

    public void AddPage(string key, string glyph, string title, Control page, Action? onShow = null)
    {
        var b = new NavButton(glyph, title) { Width = _nav.Width - _nav.Padding.Horizontal, Height = LogicalToDeviceUnits(48) };
        b.Click += (_, _) => ShowPage(key);
        _nav.Controls.Add(b);
        page.Dock = DockStyle.Fill;
        page.Visible = false;
        _body.Controls.Add(page);
        _pages[key] = (b, page, onShow);
    }

    public void ShowPage(string key)
    {
        if (!_pages.ContainsKey(key)) return;
        foreach (var (k, (b, p, _)) in _pages) { p.Visible = k == key; b.Active = k == key; }
        CurrentPage = key;
        _pages[key].OnShow?.Invoke();
    }

    /// <summary>شريط الصلاة القادمة: سطر واحد منخفض (الصلاة ووقتها، والعدّ التنازلي، ثم التاريخ والمدينة).</summary>
    private void BuildHeader()
    {
        _header.Height = LogicalToDeviceUnits(48);
        _header.Parts = () => new (string, Font, Color)[]
        {
            (_nextName.Text, HeaderLine.Big, Theme.Strong),
            (_countdown.Text, HeaderLine.Mid, Theme.Success),
            (_date.Text, HeaderLine.Small, Theme.Text),
            (_place.Text, HeaderLine.Small, Theme.Muted),
        };
    }

    /// <summary>يرسم أجزاء السطر من اليمين إلى اليسار بفواصل خفيفة؛ وما لا يتسع (المدينة أولًا) يُختصر بـ «…».</summary>
    private sealed class HeaderLine : Control
    {
        internal static readonly Font Big = new("Segoe UI", 14f, FontStyle.Bold), Mid = new("Segoe UI", 12f), Small = new("Segoe UI", 10.5f);
        public Func<(string Text, Font Font, Color Color)[]>? Parts;

        public HeaderLine()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            if (Parts == null) return;
            const TextFormatFlags f = TextFormatFlags.RightToLeft | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.EndEllipsis;
            int pad = LogicalToDeviceUnits(24), gap = LogicalToDeviceUnits(14), x = Width - pad;
            bool first = true;
            foreach (var (text, font, color) in Parts())
            {
                if (string.IsNullOrWhiteSpace(text)) continue;
                if (!first)
                {
                    var dot = TextRenderer.MeasureText(e.Graphics, "·", Small, Size.Empty, TextFormatFlags.NoPadding);
                    x -= gap;
                    if (x - dot.Width < pad) break;
                    TextRenderer.DrawText(e.Graphics, "·", Small, new Rectangle(x - dot.Width, 0, dot.Width, Height), Theme.Muted, f);
                    x -= dot.Width + gap;
                }
                first = false;
                int w = TextRenderer.MeasureText(e.Graphics, text, font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
                int room = x - pad;
                if (room < LogicalToDeviceUnits(40)) break;
                w = Math.Min(w, room);
                TextRenderer.DrawText(e.Graphics, text, font, new Rectangle(x - w, 0, w, Height), color, f);
                x -= w;
            }
        }
    }

    // =====================================================================
    //  المواقيت
    // =====================================================================

    /// <summary>بطاقة صلاة: الاسم والوقت والحال وزر «صلّيت».</summary>
    private sealed class PrayerCard : Panel
    {
        private readonly Label _name = new(), _time = new(), _state = new();
        private readonly PillButton _mark = new("صلّيت ✓");
        public string TimeText => _time.Text;
        public string MarkText => _mark.Visible ? _mark.Text : "";
        public bool MarkEnabled => _mark.Visible && _mark.Enabled;
        public event Action<Control>? MarkClicked;
        private bool _tight;
        public PrayerCard(string name, bool markable)
        {
            BackColor = Theme.Panel; Margin = new Padding(6); Padding = new Padding(10);
            _name.Text = name; _name.Dock = DockStyle.Top; _name.Height = LogicalToDeviceUnits(36); _name.Font = new Font("Segoe UI", 15f); _name.TextAlign = ContentAlignment.MiddleCenter;
            _time.Dock = DockStyle.Top; _time.Height = LogicalToDeviceUnits(56); _time.Font = new Font("Segoe UI", 24f, FontStyle.Bold); _time.TextAlign = ContentAlignment.MiddleCenter; _time.RightToLeft = RightToLeft.No;
            _state.Dock = DockStyle.Top; _state.Height = LogicalToDeviceUnits(28); _state.ForeColor = Theme.Muted; _state.TextAlign = ContentAlignment.MiddleCenter;
            var host = new Panel { Dock = DockStyle.Top, Height = LogicalToDeviceUnits(48), BackColor = Theme.Panel };
            _mark.Anchor = AnchorStyles.None; _mark.Height = LogicalToDeviceUnits(36);
            host.Controls.Add(_mark);
            host.Resize += (_, _) => _mark.Location = new Point((host.Width - _mark.Width) / 2, 6);
            _mark.Visible = markable;
            // ستة كروت في مساحة ضيقة (شاشة مكبَّرة والمكتبة ظاهرة): خط أصغر بدل وقت مقصوص
            Resize += (_, _) =>
            {
                bool tight = Width < LogicalToDeviceUnits(118);
                if (tight == _tight) return;
                _tight = tight;
                _name.Font = new Font("Segoe UI", tight ? 10.5f : 15f);
                _time.Font = new Font("Segoe UI", tight ? 14f : 24f, FontStyle.Bold);
            };
            _mark.Click += (_, _) => MarkClicked?.Invoke(_mark);
            Controls.Add(host); Controls.Add(_state); Controls.Add(_time); Controls.Add(_name);
        }
        public void Set(string time, string state, bool highlight, bool passed, string? mark, bool canMark)
        {
            _time.Text = time;
            _state.Text = state;
            BackColor = highlight ? Theme.AccentDark : Theme.Panel;
            foreach (Control c in Controls) c.BackColor = BackColor;
            _name.ForeColor = _time.ForeColor = passed && !highlight ? Theme.Muted : highlight ? Theme.SelText : Theme.Strong;
            if (mark == null) { _mark.Visible = false; return; }
            _mark.Text = mark;
            _mark.Style = mark.StartsWith("✓") ? PillStyle.Primary : PillStyle.Ghost;
            _mark.Enabled = canMark;
            _mark.Visible = true;
        }
    }

    private Control BuildPrayerPage()
    {
        var page = new Panel { BackColor = Theme.Window, AutoScroll = true };
        page.HandleCreated += (_, _) => NativeMethods.UseDarkExplorerTheme(page);
        foreach (var b in new[] { _changeCity, _prefs, _morningBtn, _eveningBtn }) b.Height = LogicalToDeviceUnits(32);
        var grid = new TableLayoutPanel { Dock = DockStyle.Top, Height = LogicalToDeviceUnits(240), ColumnCount = 6, RowCount = 1, BackColor = Theme.Window, RightToLeft = RightToLeft.Yes };
        for (int i = 0; i < 6; i++)
        {
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 6));
            var p = (Prayer)i;
            var card = new PrayerCard(PrayerTimes.Names[i], p != Prayer.Sunrise) { Dock = DockStyle.Fill };
            card.MarkClicked += anchor => ShowMarkMenu(p, anchor);
            _cards[i] = card;
            grid.Controls.Add(card, i, 0);
        }

        var info = new Panel { Dock = DockStyle.Top, Height = LogicalToDeviceUnits(112), BackColor = Theme.Window, Padding = new Padding(6, 12, 6, 0) };
        _qibla.Dock = DockStyle.Top; _qibla.Height = LogicalToDeviceUnits(28); _qibla.TextAlign = ContentAlignment.MiddleRight; _qibla.Font = new Font("Segoe UI", 11f);
        _method.Dock = DockStyle.Top; _method.Height = LogicalToDeviceUnits(24); _method.TextAlign = ContentAlignment.MiddleRight; _method.ForeColor = Theme.Muted;
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Top, Height = LogicalToDeviceUnits(44), FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Window };
        buttons.Controls.Add(_changeCity); buttons.Controls.Add(_prefs);
        info.Controls.Add(buttons); info.Controls.Add(_method); info.Controls.Add(_qibla);
        _changeCity.Click += (_, _) => ChangeCityRequested?.Invoke();
        _prefs.Click += (_, _) => PrefsRequested?.Invoke();

        var adhkar = new Panel { Dock = DockStyle.Top, Height = LogicalToDeviceUnits(64), BackColor = Theme.Panel, Padding = new Padding(LogicalToDeviceUnits(16), LogicalToDeviceUnits(10), LogicalToDeviceUnits(16), LogicalToDeviceUnits(10)), Margin = new Padding(6) };
        _adhkarLine.Dock = DockStyle.Fill; _adhkarLine.TextAlign = ContentAlignment.MiddleRight; _adhkarLine.Font = new Font("Segoe UI", 11.5f);
        var ab = new FlowLayoutPanel { Dock = DockStyle.Left, Width = LogicalToDeviceUnits(330), FlowDirection = FlowDirection.LeftToRight, BackColor = Theme.Panel };
        ab.Controls.Add(_morningBtn); ab.Controls.Add(_eveningBtn);
        _morningBtn.Click += (_, _) => AdhkarRequested?.Invoke(AdhkarBook.Morning);
        _eveningBtn.Click += (_, _) => AdhkarRequested?.Invoke(AdhkarBook.Evening);
        adhkar.Controls.Add(_adhkarLine); adhkar.Controls.Add(ab);

        var gap = new Panel { Dock = DockStyle.Top, Height = LogicalToDeviceUnits(12), BackColor = Theme.Window };
        int shown = 6;
        page.Resize += (_, _) =>
        {
            int cols = page.ClientSize.Width < LogicalToDeviceUnits(500) ? 3 : 6;
            if (cols == shown) return;
            shown = cols;
            page.SuspendLayout(); grid.SuspendLayout();
            grid.ColumnStyles.Clear(); grid.RowStyles.Clear();
            for (int i = 0; i < 6; i++) grid.SetCellPosition(_cards[i], new TableLayoutPanelCellPosition(i % cols, i / cols));
            grid.ColumnCount = cols; grid.RowCount = 6 / cols;
            for (int i = 0; i < cols; i++) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / cols));
            for (int i = 0; i < grid.RowCount; i++) grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / grid.RowCount));
            grid.Height = LogicalToDeviceUnits(cols == 3 ? 420 : 240);
            ab.Dock = cols == 3 ? DockStyle.Bottom : DockStyle.Left;
            ab.Height = LogicalToDeviceUnits(42); ab.Width = LogicalToDeviceUnits(330);
            adhkar.Height = LogicalToDeviceUnits(cols == 3 ? 112 : 64);
            _qibla.Height = LogicalToDeviceUnits(cols == 3 ? 50 : 28);
            info.Height = LogicalToDeviceUnits(cols == 3 ? 134 : 112);
            grid.ResumeLayout(); page.ResumeLayout();
        };
        page.Controls.Add(info); page.Controls.Add(adhkar); page.Controls.Add(gap); page.Controls.Add(grid);
        return page;
    }

    private static readonly (PrayerStatus S, string T)[] Statuses = { (PrayerStatus.OnTime, "في وقتها"), (PrayerStatus.Jamaah, "جماعة"), (PrayerStatus.Late, "متأخرة"), (PrayerStatus.Missed, "فاتت") };
    public static string StatusText(PrayerStatus s) => Statuses.FirstOrDefault(x => x.S == s).T ?? "";

    private void ShowMarkMenu(Prayer p, Control anchor)
    {
        var m = new ContextMenuStrip { Renderer = new DarkRenderer(), RightToLeft = RightToLeft.Yes, ShowImageMargin = false };
        var cur = StatusOf?.Invoke(DateOnly.FromDateTime(NowAtPlace()), p);
        foreach (var (s, t) in Statuses)
        {
            var it = new ToolStripMenuItem(t) { Checked = cur == s };
            it.Click += (_, _) => { Marked?.Invoke(p, s); RefreshPrayer(); };
            m.Items.Add(it);
        }
        if (cur is not null and not PrayerStatus.None)
        {
            m.Items.Add(new ToolStripSeparator());
            var clear = new ToolStripMenuItem("إلغاء التعليم");
            clear.Click += (_, _) => { Marked?.Invoke(p, PrayerStatus.None); RefreshPrayer(); };
            m.Items.Add(clear);
        }
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        m.Show(anchor, new Point(0, anchor.Height));
    }

    public static string Clock(DateTime t) => t.ToString("h:mm", CultureInfo.InvariantCulture) + (t.Hour < 12 ? " ص" : " م");

    public static string Span(TimeSpan d)
    {
        int m = (int)Math.Ceiling(d.TotalMinutes);
        if (m < 60) return m <= 1 ? "دقيقة" : m == 2 ? "دقيقتان" : m <= 10 ? $"{m} دقائق" : $"{m} دقيقة";
        int h = m / 60, r = m % 60;
        string hs = h == 1 ? "ساعة" : h == 2 ? "ساعتان" : h <= 10 ? $"{h} ساعات" : $"{h} ساعة";
        return r == 0 ? hs : $"{hs} و{(r == 1 ? "دقيقة" : r == 2 ? "دقيقتان" : r <= 10 ? $"{r} دقائق" : $"{r} دقيقة")}";
    }

    /// <summary>الصلاة القادمة (الشروق ليس صلاة) ووقتها، اليوم أو فجر الغد.</summary>
    public static (Prayer Prayer, DateTime At, bool Tomorrow)? NextPrayer(IbadaSettings s, DateTime nowAtPlace)
    {
        var today = s.Today(nowAtPlace);
        if (today == null) return null;
        foreach (var p in IbadaLog.FivePrayers)
            if (today[p] > nowAtPlace) return (p, today[p], false);
        var tomorrow = s.For(DateOnly.FromDateTime(nowAtPlace).AddDays(1))!;
        return (Prayer.Fajr, tomorrow.Fajr, true);
    }

    private DateTime NowAtPlace() => _settings.Ibada.Place is { } p ? TimeZoneInfo.ConvertTimeFromUtc(_nowUtc(), p.Zone()) : _nowUtc().ToLocalTime();


    /// <summary>كل ثانية: العدّ التنازلي؛ وعند تغيّر اليوم أو مرور صلاة تُحدَّث البطاقات.</summary>
    private void Tick()
    {
        var s = _settings.Ibada;
        if (s.Place == null) { RefreshHeader(); return; }
        var now = NowAtPlace();
        if (DateOnly.FromDateTime(now) != _shownDay || NextPrayer(s, now) is { Tomorrow: false } n && HighlightedForTest != n.Prayer) RefreshPrayer();
        RefreshHeader();
    }

    private void RefreshHeader()
    {
        var s = _settings.Ibada;
        if (s.Place == null)
        {
            _nextName.Text = "عبادتي";
            _countdown.Text = "اختر مدينتك لتظهر مواقيت الصلاة";
            _date.Text = PrayerTimes.GregorianText(DateOnly.FromDateTime(DateTime.Now));
            _place.Text = "";
            _header.Invalidate();
            return;
        }
        var now = NowAtPlace();
        var date = DateOnly.FromDateTime(now);
        _date.Text = PrayerTimes.GregorianText(date) + "  ·  " + PrayerTimes.HijriText(date, s.HijriAdjust);
        _place.Text = s.Place.Label;
        if (NextPrayer(s, now) is { } n)
        {
            var left = n.At - now;
            _nextName.Text = $"{PrayerTimes.Names[(int)n.Prayer]}{(n.Tomorrow ? " (غدًا)" : "")}  {Clock(n.At)}";
            _countdown.Text = "بعد " + (left.TotalHours >= 1 ? $"{(int)left.TotalHours}:{left.Minutes:00}:{left.Seconds:00}" : $"{left.Minutes:00}:{left.Seconds:00}");
        }
        _header.Invalidate();
    }

    public void RefreshPrayer()
    {
        RefreshHeader();
        var s = _settings.Ibada;
        if (s.Place == null)
        {
            foreach (var c in _cards) c.Set("—", "", false, false, null, false);
            _qibla.Text = _method.Text = _adhkarLine.Text = "";
            HighlightedForTest = null;
            return;
        }
        var now = NowAtPlace();
        var date = DateOnly.FromDateTime(now);
        _shownDay = date;
        var day = s.For(date)!;
        var next = NextPrayer(s, now);
        HighlightedForTest = next is { Tomorrow: false } n0 ? n0.Prayer : null;
        bool tracking = StatusOf != null && StatusOf(date, Prayer.Fajr) != null;
        for (int i = 0; i < 6; i++)
        {
            var p = (Prayer)i;
            var at = day[p];
            bool passed = now >= at;
            bool hi = HighlightedForTest == p;
            string state = hi ? "القادمة — بعد " + Span(at - now) : p == Prayer.Sunrise ? "" : passed ? "دخل وقتها" : "";
            string? mark = null;
            if (p != Prayer.Sunrise && tracking)
            {
                var st = StatusOf!(date, p) ?? PrayerStatus.None;
                mark = st == PrayerStatus.None ? "صلّيت ✓" : "✓ " + StatusText(st);
                if (st == PrayerStatus.Missed) mark = "✗ فاتت";
            }
            _cards[i].Set(Clock(at), state, hi, passed, mark, passed);
        }
        _qibla.Text = $"🧭  القبلة: {PrayerTimes.Qibla(s.Place.Latitude, s.Place.Longitude):0}° من الشمال باتجاه عقارب الساعة";
        _method.Text = PrayerTimes.Methods[s.Method].Name + (s.HanafiAsr ? "، العصر على المذهب الحنفي" : "");
        bool m = AdhkarDoneOf?.Invoke(date, AdhkarBook.Morning) == true, e = AdhkarDoneOf?.Invoke(date, AdhkarBook.Evening) == true;
        _adhkarLine.Text = $"📿  أذكار الصباح {(m ? "✓ أتممتها" : "—")}      أذكار المساء {(e ? "✓ أتممتها" : "—")}";
    }
}
