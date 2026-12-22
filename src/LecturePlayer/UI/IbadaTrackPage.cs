using System.Globalization;
using LecturePlayer.Data;

namespace LecturePlayer.UI;

/// <summary>
/// صفحة «متابعتي»: صلوات اليوم (في وقتها، جماعة، متأخرة، فاتت) مع التنقل بين الأيام، والأذكار، وورد القرآن، والقضاء، وآخر سبعة أيام.
/// كل تعديل يُحفظ فورًا (والحفظ يطلب المزامنة).
/// </summary>
internal sealed class IbadaTrackPage : Panel
{
    public sealed record Host(Func<IbadaLog?> Log, Func<DateOnly> Today, Func<DateOnly, PrayerTimes.Day?> Times, Func<DateTime> NowAtPlace,
        Action Save, string Device, Func<string> Where, Func<int?> AskNumber);

    private readonly Host _h;
    private DateOnly _day;
    private readonly Label _title = new(), _where = new(), _disabled = new(), _adhkar = new(), _quran = new();
    private readonly PillButton _prevDay = new("‹ اليوم السابق"), _nextDay = new("اليوم التالي ›");
    private readonly PillButton[,] _marks = new PillButton[5, 4];
    private readonly Label[] _qada = new Label[5];
    private readonly Panel _week = new() { Height = 190 };
    private readonly List<Card> _cardsOrder = new();
    private const int Days = 30;
    private readonly Panel _content = new() { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Window };
    private static readonly (PrayerStatus S, string T)[] Statuses = { (PrayerStatus.OnTime, "في وقتها"), (PrayerStatus.Jamaah, "جماعة"), (PrayerStatus.Late, "متأخرة"), (PrayerStatus.Missed, "فاتت") };

    internal DateOnly DayForTest => _day;
    internal void MarkForTest(Prayer p, PrayerStatus s) => Mark(p, s);
    internal bool CanMarkForTest(Prayer p) => _marks[Array.IndexOf(IbadaLog.FivePrayers, p), 0].Enabled;
    internal string QadaTextForTest(Prayer p) => _qada[Array.IndexOf(IbadaLog.FivePrayers, p)].Text;
    internal string QuranTextForTest => _quran.Text;
    internal string AdhkarTextForTest => _adhkar.Text;
    internal bool DisabledForTest => _disabled.Visible;

    public IbadaTrackPage(Host h)
    {
        _h = h;
        _day = h.Today();
        BackColor = Theme.Window;
        RightToLeft = RightToLeft.Yes;
        _disabled.Dock = DockStyle.Fill; _disabled.TextAlign = ContentAlignment.MiddleCenter; _disabled.ForeColor = Theme.Muted; _disabled.Visible = false;
        _disabled.Text = "المتابعة لا تعمل على شاشة الفصل أو الجهاز المشترك، حتى لا يبقى عليها شيء من عبادتك.\nالمواقيت والأذكار متاحة.";
        Controls.Add(_content);
        Controls.Add(_disabled);
        Build();
    }

    private void Build()
    {
        int y = 4, w = 470;
        Card NewCard(int height)
        {
            var c = new Card { Fill = Theme.Panel, BackColor = Theme.Panel };
            c.SetBounds(4, y, w, height);
            _content.Controls.Add(c);
            _cardsOrder.Add(c);
            y += height + 8;
            return c;
        }
        Label L(Control parent, string text, int x, int top, int width, int height = 26, Color? color = null, bool bold = false)
        {
            var l = new Label { Text = text, ForeColor = color ?? Theme.Text, TextAlign = ContentAlignment.MiddleRight, Font = new Font("Segoe UI", bold ? 10.5f : 9.75f, bold ? FontStyle.Bold : FontStyle.Regular) };
            l.SetBounds(x, top, width, height);
            parent.Controls.Add(l);
            return l;
        }

        // ---- الصلوات ----
        var prayers = NewCard(250);
        _title.SetBounds(150, 10, 300, 28); _title.Font = new Font("Segoe UI", 11f, FontStyle.Bold); _title.TextAlign = ContentAlignment.MiddleRight;
        prayers.Controls.Add(_title);
        _prevDay.SetBounds(330, 210, 130, 30); _nextDay.SetBounds(12, 210, 130, 30);
        prayers.Controls.Add(_prevDay); prayers.Controls.Add(_nextDay);
        _prevDay.Click += (_, _) => { _day = _day.AddDays(-1); RefreshAll(); };
        _nextDay.Click += (_, _) => { if (_day < _h.Today()) { _day = _day.AddDays(1); RefreshAll(); } };
        for (int i = 0; i < 5; i++)
        {
            int top = 44 + i * 32;
            L(prayers, PrayerTimes.Names[(int)IbadaLog.FivePrayers[i]], 380, top, 80);
            for (int j = 0; j < 4; j++)
            {
                var b = new PillButton(Statuses[j].T) { Height = 28 };
                b.Width = 84;
                b.Location = new Point(290 - j * 90, top - 1);
                var (p, s) = (IbadaLog.FivePrayers[i], Statuses[j].S);
                b.Click += (_, _) => Mark(p, s);
                prayers.Controls.Add(b);
                _marks[i, j] = b;
            }
        }

        // ---- الأذكار والقرآن ----
        var more = NewCard(118);
        L(more, "الأذكار", 380, 10, 80, bold: true);
        _adhkar.SetBounds(12, 10, 360, 26); _adhkar.TextAlign = ContentAlignment.MiddleRight; more.Controls.Add(_adhkar);
        L(more, "ورد القرآن", 380, 44, 80, bold: true);
        _quran.SetBounds(12, 44, 360, 26); _quran.TextAlign = ContentAlignment.MiddleRight; more.Controls.Add(_quran);
        var plus1 = new PillButton("+ صفحة"); plus1.Location = new Point(360, 78);
        var plus = new PillButton("+ صفحات…"); plus.Location = new Point(250, 78);
        var goal = new PillButton("الهدف اليومي…"); goal.Location = new Point(120, 78);
        plus1.Click += (_, _) => AddPages(1);
        plus.Click += (_, _) => { if (_h.AskNumber() is int n and > 0) AddPages(n); };
        goal.Click += (_, _) => { if (_h.Log() is { } log && _h.AskNumber() is int n and >= 0) { log.SetGoal(n, DateTime.UtcNow); _h.Save(); RefreshAll(); } };
        more.Controls.Add(plus1); more.Controls.Add(plus); more.Controls.Add(goal);

        // ---- القضاء ----
        var qada = NewCard(200);
        L(qada, "صلوات للقضاء", 300, 10, 160, bold: true);
        L(qada, "«فاتت» تُضاف وحدها. وما فاتك قديمًا أضفه بـ «أضف…».", 12, 10, 280, 26, Theme.Muted);
        for (int i = 0; i < 5; i++)
        {
            int top = 42 + i * 30;
            var p = IbadaLog.FivePrayers[i];
            L(qada, PrayerTimes.Names[(int)p], 380, top, 80);
            _qada[i] = L(qada, "", 260, top, 110);
            var done = new PillButton("قضيت واحدة") { Height = 26 }; done.Location = new Point(140, top);
            var add = new PillButton("أضف…") { Height = 26 }; add.Location = new Point(50, top);
            done.Click += (_, _) => { if (_h.Log() is { } log && log.QadaRemaining(p) > 0) { log.DoneQada(p, _h.Device); _h.Save(); RefreshAll(); } };
            add.Click += (_, _) => { if (_h.Log() is { } log && _h.AskNumber() is int n and > 0) { log.AddQada(p, _h.Device, n); _h.Save(); RefreshAll(); } };
            qada.Controls.Add(done); qada.Controls.Add(add);
        }

        // ---- آخر سبعة أيام ----
        var week = NewCard(_week.Height + 44);
        L(week, "آخر ثلاثين يومًا", 300, 8, 160, bold: true);
        _week.SetBounds(12, 36, w - 24, _week.Height);
        _week.Paint += PaintWeek;
        week.Controls.Add(_week);

        _where.SetBounds(4, y, w, 24); _where.ForeColor = Theme.Muted; _where.TextAlign = ContentAlignment.MiddleRight;
        _content.Controls.Add(_where);
        _content.Resize += (_, _) => Arrange();
    }

    /// <summary>الشاشة العريضة: عمودان متجاوران (الصلوات والورد | القضاء والشهر) في وسط الشاشة؛ والضيقة: عمود واحد.</summary>
    private void Arrange()
    {
        if (_cardsOrder.Count < 4) return;
        int w = _cardsOrder[0].Width, gap = 16;
        bool two = _content.ClientSize.Width >= 2 * w + gap + 24;
        int total = two ? 2 * w + gap : w;
        int x0 = Math.Max(4, (_content.ClientSize.Width - total) / 2);
        int yA = 4, yB = 4;
        void Place(Card c, bool right)
        {
            // العمود الأيمن أولًا (العربية)
            int x = two ? (right ? x0 + w + gap : x0) : x0;
            if (two && !right) { c.Location = new Point(x, yB); yB += c.Height + 8; }
            else { c.Location = new Point(x, yA); yA += c.Height + 8; }
        }
        Place(_cardsOrder[0], true); Place(_cardsOrder[1], true);
        Place(_cardsOrder[2], false); Place(_cardsOrder[3], false);
        _where.Location = new Point(x0, Math.Max(yA, yB));
        _where.Width = total;
    }

    private void Mark(Prayer p, PrayerStatus s)
    {
        if (_h.Log() is not { } log) return;
        if (!Reached(p)) return;
        var cur = log.Status(_day, p);
        log.Mark(_day, p, cur == s ? PrayerStatus.None : s, DateTime.UtcNow);   // الضغط على المختار يلغيه
        _h.Save();
        RefreshAll();
    }

    /// <summary>لا تُعلَّم صلاة لم يدخل وقتها.</summary>
    private bool Reached(Prayer p)
    {
        if (_day < _h.Today()) return true;
        var t = _h.Times(_day);
        return t == null || _h.NowAtPlace() >= t[p];
    }

    private void AddPages(int n)
    {
        if (_h.Log() is not { } log) return;
        log.AddPages(_day, _h.Device, n);
        _h.Save();
        RefreshAll();
    }

    /// <summary>عند فتح الصفحة: اليوم الحالي (الصفحة تبقى مفتوحة بين الأيام).</summary>
    public void ShowToday() { _day = _h.Today(); RefreshAll(); }

    public void RefreshAll()
    {
        var log = _h.Log();
        _disabled.Visible = log == null;
        _content.Visible = log != null;
        if (log == null) return;
        var today = _h.Today();
        if (_day > today) _day = today;
        _title.Text = _day == today ? "صلوات اليوم" : _day == today.AddDays(-1) ? "صلوات أمس" : "صلوات " + PrayerTimes.GregorianText(_day, withYear: false);
        _nextDay.Enabled = _day < today;
        _prevDay.Enabled = _day > today.AddDays(-60);
        for (int i = 0; i < 5; i++)
        {
            var p = IbadaLog.FivePrayers[i];
            var st = log.Status(_day, p);
            bool can = Reached(p);
            for (int j = 0; j < 4; j++)
            {
                _marks[i, j].Style = st == Statuses[j].S ? PillStyle.Primary : PillStyle.Ghost;
                _marks[i, j].Enabled = can;
            }
            int q = log.QadaRemaining(p);
            _qada[i].Text = q == 0 ? "لا شيء" : q == 1 ? "صلاة واحدة" : q == 2 ? "صلاتان" : q <= 10 ? $"{q} صلوات" : $"{q} صلاة";
        }
        bool m = log.HasAdhkar(_day, AdhkarBook.Morning), e = log.HasAdhkar(_day, AdhkarBook.Evening);
        int tasbih = log.TasbihTotal(_day);
        _adhkar.Text = $"الصباح {(m ? "✓" : "—")}     المساء {(e ? "✓" : "—")}" + (tasbih > 0 ? $"     المسبحة {tasbih}" : "");
        int pages = log.Pages(_day);
        _quran.Text = (log.QuranGoal > 0 ? $"{pages} من {log.QuranGoal} صفحة" + (pages >= log.QuranGoal ? " ✓" : "") : $"{pages} صفحة") + (log.QuranPage > 0 ? $"   ·   وصلت إلى صفحة {log.QuranPage}" : "");
        _where.Text = _h.Where();
        _week.Invalidate();
    }

    private void PaintWeek(object? sender, PaintEventArgs e)
    {
        if (_h.Log() is not { } log) return;
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var today = _h.Today();
        int nameW = 70, cols = Days;
        float cw = (_week.Width - nameW) / (float)cols, rh = (_week.Height - 22) / 5f;
        using var f = new Font("Segoe UI", 8.5f);
        using var muted = new SolidBrush(Theme.Muted);
        var rtl = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
        var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        for (int c = 0; c < cols; c++)
        {
            var d = today.AddDays(-c);
            float x = _week.Width - nameW - (c + 1) * cw;
            if (c % 5 == 0) g.DrawString(c == 0 ? "اليوم" : d.Day.ToString(CultureInfo.InvariantCulture), f, muted, new RectangleF(x - cw, 0, cw * 3, 20), center);
            for (int r = 0; r < 5; r++)
            {
                var st = log.Status(d, IbadaLog.FivePrayers[r]);
                var color = st switch
                {
                    PrayerStatus.Jamaah => Theme.Success,
                    PrayerStatus.OnTime => Color.FromArgb(96, 170, 110),
                    PrayerStatus.Late => Theme.Folder,
                    PrayerStatus.Missed => Theme.Danger,
                    _ => Theme.Back,
                };
                using var b = new SolidBrush(color);
                g.FillRectangle(b, x + 1, 22 + r * rh + 2, cw - 2, rh - 4);
            }
        }
        for (int r = 0; r < 5; r++)
            g.DrawString(PrayerTimes.Names[(int)IbadaLog.FivePrayers[r]], f, muted, new RectangleF(_week.Width - nameW, 22 + r * rh, nameW - 4, rh), rtl);
    }
}
