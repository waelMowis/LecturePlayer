using System.Globalization;
using LecturePlayer.Data;

namespace LecturePlayer.UI;

/// <summary>
/// نافذة «عبادتي»: صفحات (المواقيت أولًا) بشريط أعلى النافذة.
/// الصفحات الأخرى تُضاف بـ <see cref="AddPage"/>. النافذة غير مقيِّدة: يبقى البرنامج يعمل خلفها.
/// </summary>
internal sealed class IbadaForm : Form
{
    private readonly AppSettings _settings;
    private readonly Func<DateTime> _nowUtc;
    private readonly FlowLayoutPanel _tabs = new() { Dock = DockStyle.Top, Height = 46, Padding = new Padding(8, 8, 8, 0), BackColor = Theme.Window, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
    private readonly Panel _body = new() { Dock = DockStyle.Fill, BackColor = Theme.Window, Padding = new Padding(10, 4, 10, 10) };
    private readonly Dictionary<string, (PillButton Button, Control Page, Action? OnShow)> _pages = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 15_000 };

    // ---- صفحة المواقيت ----
    private readonly Label _date = new(), _place = new(), _next = new(), _qibla = new();
    private readonly Label[] _names = new Label[6], _times = new Label[6];
    private readonly Panel[] _rows = new Panel[6];
    private readonly PillButton _changeCity = new("تغيير المدينة…"), _prefs = new("إعدادات المواقيت…");

    public string? CurrentPage { get; private set; }
    /// <summary>للفحص: الصلاة المميَّزة على أنها القادمة.</summary>
    internal Prayer? HighlightedForTest { get; private set; }
    internal string NextTextForTest => _next.Text;
    internal string TimeTextForTest(Prayer p) => _times[(int)p].Text;

    public event Action? ChangeCityRequested, PrefsRequested;

    public IbadaForm(AppSettings settings, Func<DateTime> nowUtc)
    {
        _settings = settings;
        _nowUtc = nowUtc;
        Text = "عبادتي";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        MaximizeBox = false;
        FormBorderStyle = FormBorderStyle.Sizable;
        RightToLeft = RightToLeft.Yes;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9.75f);
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(520, 600);
        MinimumSize = new Size(440, 520);
        HandleCreated += (_, _) => NativeMethods.UseDarkTitleBar(this);
        if (Theme.AppIcon is { } icon) Icon = icon;

        Controls.Add(_body);
        Controls.Add(_tabs);
        AddPage("prayer", "المواقيت", BuildPrayerPage(), RefreshPrayer);
        _timer.Tick += (_, _) => { if (CurrentPage == "prayer") RefreshPrayer(); };
        _timer.Start();
        FormClosed += (_, _) => _timer.Dispose();
        ShowPage("prayer");
    }

    public void AddPage(string key, string title, Control page, Action? onShow = null)
    {
        var b = new PillButton(title) { Margin = new Padding(0, 0, 6, 0) };
        b.Click += (_, _) => ShowPage(key);
        _tabs.Controls.Add(b);
        page.Dock = DockStyle.Fill;
        page.Visible = false;
        _body.Controls.Add(page);
        _pages[key] = (b, page, onShow);
    }

    public void ShowPage(string key)
    {
        if (!_pages.ContainsKey(key)) return;
        foreach (var (k, (b, p, _)) in _pages)
        {
            bool on = k == key;
            p.Visible = on;
            b.Style = on ? PillStyle.Primary : PillStyle.Ghost;
        }
        CurrentPage = key;
        _pages[key].OnShow?.Invoke();
    }

    // =====================================================================
    //  المواقيت
    // =====================================================================

    private Control BuildPrayerPage()
    {
        var page = new Panel { BackColor = Theme.Window };
        var card = new Card { Fill = Theme.Panel, BackColor = Theme.Panel, Dock = DockStyle.Fill, Padding = new Padding(16, 12, 16, 12) };
        page.Controls.Add(card);

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Panel, Padding = new Padding(0, 6, 0, 0) };
        bottom.Controls.Add(_changeCity);
        bottom.Controls.Add(_prefs);
        _changeCity.Click += (_, _) => ChangeCityRequested?.Invoke();
        _prefs.Click += (_, _) => PrefsRequested?.Invoke();

        var list = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, BackColor = Theme.Panel, Padding = new Padding(0, 6, 0, 6) };
        for (int i = 0; i < 6; i++)
        {
            list.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / 6));
            var row = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 2), BackColor = Theme.Back };
            _names[i] = new Label { Dock = DockStyle.Right, Width = 160, Text = PrayerTimes.Names[i], Font = new Font("Segoe UI", 12f), TextAlign = ContentAlignment.MiddleRight, ForeColor = Theme.Text, Padding = new Padding(0, 0, 12, 0) };
            _times[i] = new Label { Dock = DockStyle.Left, Width = 160, Font = new Font("Segoe UI", 13f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.Text, Padding = new Padding(12, 0, 0, 0), RightToLeft = RightToLeft.No };
            row.Controls.Add(_names[i]);
            row.Controls.Add(_times[i]);
            _rows[i] = row;
            list.Controls.Add(row, 0, i);
        }

        _date.Dock = DockStyle.Top; _date.Height = 30; _date.Font = new Font("Segoe UI", 12.5f, FontStyle.Bold); _date.TextAlign = ContentAlignment.MiddleRight;
        _place.Dock = DockStyle.Top; _place.Height = 24; _place.ForeColor = Theme.Muted; _place.TextAlign = ContentAlignment.MiddleRight; _place.AutoEllipsis = true;
        _next.Dock = DockStyle.Top; _next.Height = 44; _next.Font = new Font("Segoe UI", 12f); _next.ForeColor = Theme.Success; _next.TextAlign = ContentAlignment.MiddleRight;
        _qibla.Dock = DockStyle.Bottom; _qibla.Height = 24; _qibla.ForeColor = Theme.Muted; _qibla.TextAlign = ContentAlignment.MiddleRight;

        card.Controls.Add(list);
        card.Controls.Add(_qibla);
        card.Controls.Add(bottom);
        card.Controls.Add(_next);
        card.Controls.Add(_place);
        card.Controls.Add(_date);
        return page;
    }

    private static readonly CultureInfo Ar = CultureInfo.GetCultureInfo("ar-SA");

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
        foreach (var p in new[] { Prayer.Fajr, Prayer.Dhuhr, Prayer.Asr, Prayer.Maghrib, Prayer.Isha })
            if (today[p] > nowAtPlace) return (p, today[p], false);
        var tomorrow = s.For(DateOnly.FromDateTime(nowAtPlace).AddDays(1))!;
        return (Prayer.Fajr, tomorrow.Fajr, true);
    }

    public void RefreshPrayer()
    {
        var s = _settings.Ibada;
        if (s.Place == null)
        {
            _date.Text = "اختر مدينتك";
            _place.Text = "تُحسب المواقيت على جهازك من موقع المدينة، بلا إنترنت.";
            _next.Text = "";
            foreach (var t in _times) t.Text = "—";
            _qibla.Text = "";
            HighlightedForTest = null;
            return;
        }
        var tz = s.Place.Zone();
        var now = TimeZoneInfo.ConvertTimeFromUtc(_nowUtc(), tz);
        var date = DateOnly.FromDateTime(now);
        var day = s.For(date)!;
        _date.Text = now.ToString("dddd d MMMM yyyy", Ar) + "   ·   " + PrayerTimes.HijriText(date, s.HijriAdjust);
        _place.Text = s.Place.Label + "   ·   " + PrayerTimes.Methods[s.Method].Name + (s.HanafiAsr ? "، العصر حنفي" : "");
        var next = NextPrayer(s, now);
        for (int i = 0; i < 6; i++) _times[i].Text = Clock(day[(Prayer)i]);
        HighlightedForTest = next is { Tomorrow: false } n0 ? n0.Prayer : null;
        for (int i = 0; i < 6; i++)
        {
            bool hi = HighlightedForTest == (Prayer)i;
            _rows[i].BackColor = hi ? Theme.AccentDark : Theme.Back;
            _names[i].ForeColor = i == (int)Prayer.Sunrise ? Theme.Muted : Theme.Text;
        }
        if (next is { } n)
            _next.Text = $"الصلاة القادمة: {PrayerTimes.Names[(int)n.Prayer]}{(n.Tomorrow ? " (غدًا)" : "")} {Clock(n.At)} — بعد {Span(n.At - now)}";
        _qibla.Text = $"القبلة: {PrayerTimes.Qibla(s.Place.Latitude, s.Place.Longitude):0}° من الشمال باتجاه عقارب الساعة";
    }
}
