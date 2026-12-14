using System.Globalization;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// الرئيسية بعد إعادة التصميم (4.3.137) — من اليمين، ومن الأعلى إلى الأسفل:
///   1) الترويسة: التحية والتاريخ، وعلى الطرف الآخر «＋ أضف» (كل طرق الإضافة في قائمة واحدة) و«📅 خطتي».
///   2) ثلاث بطاقات ملخّص بعرض متساوٍ: الصلاة القادمة، واليوم في «خطتي»، ومذاكرة اليوم والأيام المتتالية.
///   3) الحصص والجلسات (فقط إن كان عندك ما يُعرض: مجموعات أو جلسات).
///   4) «تابع ما بدأته» والموضوعات في سطر واحد، ثم بطاقات الدورات.
/// كانت ستة أزرار إضافة وبطاقة «عبادتي» كبيرة وسطر إحصاءات وثلاثة أزرار للحصص فوق الدورات: الآن كلها في مكانها.
/// </summary>
internal sealed partial class MainForm
{
    private readonly Panel _homeTop = new(), _homeSummary = new(), _homeSection = new();
    private readonly Label _homeGreet = new(), _homeDate = new();
    private readonly Panel _homeCardIbada = new(), _homeCardPlan = new(), _homeCardStudy = new();
    private readonly Label _homePlanTitle = new(), _homePlanLine = new(), _homeStudyTitle = new(), _homeStudyLine = new();
    private PillButton? _homeAddButton;
    internal string HomeSummaryTextForTest => string.Join(" | ", new[] { _homeIbadaTitle, _homePlanTitle, _homePlanLine, _homeStudyTitle, _homeStudyLine }.Select(l => l.Text));
    internal ContextMenuStrip? LastHomeAddMenu;

    private void BuildHomeTop()
    {
        int S(int v) => LogicalToDeviceUnits(v);
        _homeTop.Dock = DockStyle.Top;
        _homeTop.Height = S(64);
        _homeTop.BackColor = Theme.Panel;
        _homeTop.RightToLeft = RightToLeft.Yes;

        var text = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Panel };
        _homeGreet.Dock = DockStyle.Top; _homeGreet.Height = S(36);
        _homeGreet.Font = new Font("Segoe UI", 17f, FontStyle.Bold); _homeGreet.ForeColor = Theme.Strong;
        _homeGreet.TextAlign = ContentAlignment.MiddleRight;
        _homeDate.Dock = DockStyle.Fill; _homeDate.ForeColor = Theme.Muted; _homeDate.Font = new Font("Segoe UI", 10f);
        _homeDate.TextAlign = ContentAlignment.TopRight;
        text.Controls.Add(_homeDate); text.Controls.Add(_homeGreet);

        // Dock.Left في نافذة من اليمين لليسار يبقى على اليسار: الأزرار في الطرف المقابل للتحية
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Left, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight, RightToLeft = RightToLeft.No, BackColor = Theme.Panel, Padding = new Padding(0, S(14), 0, 0)
        };
        _homeAddButton = new PillButton("＋  أضف", PillStyle.Primary) { Height = S(34), Margin = new Padding(0, 0, S(8), 0) };
        _homeAddButton.Click += (_, _) => ShowHomeAddMenu(_homeAddButton);
        var plan = new PillButton("📅  خطتي", PillStyle.Ghost) { Height = S(34), Margin = new Padding(0, 0, S(8), 0) };
        plan.Click += (_, _) => ShowPlan();
        SetTip(_homeAddButton, "أضف مجلد دورة، أو رابط يوتيوب، أو دورة من منصة، أو كتبًا، أو عرض PowerPoint، أو بثًا مباشرًا");
        SetTip(plan, "تقويم المذاكرة: أضف المهام والمحاضرات ومواعيد الحضور");
        buttons.Controls.Add(_homeAddButton);
        buttons.Controls.Add(plan);
        _homeTop.Controls.Add(text);
        _homeTop.Controls.Add(buttons);

        // البطاقات الثلاث
        _homeSummary.Dock = DockStyle.Top;
        _homeSummary.Height = S(84);
        _homeSummary.BackColor = Theme.Panel;
        _homeSummary.Padding = new Padding(0, S(6), 0, S(10));
        _homeSummary.Resize += (_, _) => LayoutHomeSummary();
        SummaryCard(_homeCardIbada, _homeIbadaTitle, _homeIbadaLine, Theme.Success, () => ShowIbada());
        SummaryCard(_homeCardPlan, _homePlanTitle, _homePlanLine, TabStrip.ExtraAccent, () => ShowPlan());
        SummaryCard(_homeCardStudy, _homeStudyTitle, _homeStudyLine, Theme.Accent, ShowStats);
        SetTip(_homeCardIbada, "افتح «عبادتي»: المواقيت والأذكار والمصحف والمتابعة");
        SetTip(_homeCardPlan, "افتح «خطتي»: تقويم المذاكرة");
        SetTip(_homeCardStudy, "الإحصائيات: مذاكرتك يومًا بيوم");
        _homeSummary.Controls.Add(_homeCardStudy);
        _homeSummary.Controls.Add(_homeCardPlan);
        _homeSummary.Controls.Add(_homeCardIbada);

        // «تابع ما بدأته» والموضوعات في سطر واحد
        _homeSection.Dock = DockStyle.Top;
        _homeSection.Height = S(48);
        _homeSection.BackColor = Theme.Panel;
        _homeSection.RightToLeft = RightToLeft.Yes;
    }

    private void SummaryCard(Panel card, Label title, Label line, Color accent, Action click)
    {
        int S(int v) => LogicalToDeviceUnits(v);
        card.BackColor = Theme.Back;
        card.Cursor = Cursors.Hand;
        card.RightToLeft = RightToLeft.Yes;
        card.Padding = new Padding(S(12), S(8), S(16), S(8));
        title.Dock = DockStyle.Top; title.Height = S(30); title.AutoEllipsis = true;
        title.Font = new Font("Segoe UI", 12f, FontStyle.Bold); title.ForeColor = Theme.Strong; title.TextAlign = ContentAlignment.MiddleRight;
        line.Dock = DockStyle.Fill; line.AutoEllipsis = true;
        line.Font = new Font("Segoe UI", 10f); line.ForeColor = Theme.Muted; line.TextAlign = ContentAlignment.TopRight;
        card.Controls.Add(line);
        card.Controls.Add(title);
        foreach (Control c in new Control[] { card, title, line })
        {
            c.Click += (_, _) => click();
            c.MouseEnter += (_, _) => card.BackColor = Theme.PanelLight;
            c.MouseLeave += (_, _) => { if (!card.ClientRectangle.Contains(card.PointToClient(Cursor.Position))) card.BackColor = Theme.Back; };
        }
        title.BackColor = line.BackColor = Color.Transparent;
        card.Paint += (_, e) =>
        {
            using var b = new SolidBrush(accent);
            e.Graphics.FillRectangle(b, card.Width - S(4), 0, S(4), card.Height);
        };
    }

    /// <summary>
    /// البطاقات الظاهرة بعرض متساوٍ من اليمين. في النافذة الضيقة (أقل من 250 نقطة للبطاقة) تنزل إلى صف ثانٍ
    /// بدل أن تُقصّ نصوصها.
    /// </summary>
    private void LayoutHomeSummary()
    {
        var cards = new[] { _homeCardIbada, _homeCardPlan, _homeCardStudy }.Where(c => c.Visible).ToList();
        if (cards.Count == 0) return;
        int S(int v) => LogicalToDeviceUnits(v);
        int gap = S(12), cardH = S(68);
        var area = _homeSummary.DisplayRectangle;
        int cols = Math.Clamp((area.Width + gap) / (S(250) + gap), 1, cards.Count);
        int rows = (cards.Count + cols - 1) / cols;
        int want = _homeSummary.Padding.Vertical + rows * cardH + (rows - 1) * gap;
        if (_homeSummary.Height != want) { _homeSummary.Height = want; area = _homeSummary.DisplayRectangle; }
        int w = (area.Width - gap * (cols - 1)) / cols;
        for (int i = 0; i < cards.Count; i++)
        {
            int r = i / cols, c = i % cols;
            cards[i].Bounds = new Rectangle(area.Right - (c + 1) * w - c * gap, area.Top + r * (cardH + gap), w, cardH);
        }
    }

    private void RefreshHomeTop()
    {
        var now = DateTime.Now;
        _homeGreet.Text = now.Hour < 12 ? "صباح الخير" : "مساء الخير";
        var ar = CultureInfo.GetCultureInfo("ar-EG");
        _homeDate.Text = $"{ar.DateTimeFormat.GetDayName(now.DayOfWeek)} {now.Day} {ar.DateTimeFormat.GetMonthName(now.Month)} {now.Year}";
        if (_homeAddButton != null) _homeAddButton.Visible = HasLibrary;

        bool ibada = _settings.Ibada.PinMode != "hidden";
        if (_homeCardIbada.Visible != ibada) _homeCardIbada.Visible = ibada;

        // اليوم في «خطتي»
        var today = CalendarPlan.Occurrences(_library.Calendar ?? new(), now.Date, now.Date.AddDays(1));
        var next = today.FirstOrDefault(o => !o.Done && (o.Event.AllDay || o.End > now));
        _homePlanTitle.Text = today.Count == 0 ? "📅  لا مواعيد اليوم"
            : $"📅  اليوم: {today.Count} {(today.Count == 1 ? "موعد" : today.Count == 2 ? "موعدان" : today.Count <= 10 ? "مواعيد" : "موعدًا")}" + (today.All(o => o.Done) ? "  ✓" : "");
        _homePlanLine.Text = today.Count == 0 ? "افتح «خطتي» لتضيف مهمة أو محاضرة أو موعد حضور"
            : next == null ? "أنجزت مواعيد اليوم"
            : "التالي: " + (next.Event.AllDay ? "" : next.Start.ToString("h:mm tt", ar) + "  ") + next.Event.Title;

        // مذاكرة اليوم
        var entries = JournalEntries;
        double mins = TodayMinutes();
        var streak = StudyStats.Streak(StudyStats.DailyMinutes(entries), TodayLocal);
        _homeStudyTitle.Text = $"⏱  اليوم {mins:0} من {_settings.DailyGoalMinutes} دقيقة" + (mins >= _settings.DailyGoalMinutes ? "  ✓" : "");
        _homeStudyLine.Text = string.Join("   ·   ", new[]
        {
            streak.Current > 0 ? $"🔥 {streak.Current} {(streak.Current == 1 ? "يوم" : streak.Current == 2 ? "يومان" : streak.Current <= 10 ? "أيام" : "يومًا")} متتالية" : "ابدأ سلسلة أيامك اليوم",
            ReadingGoalText(), "الإحصائيات ←"
        }.Where(x => x.Length > 0));
        LayoutHomeSummary();
    }

    /// <summary>«＋ أضف»: كل طرق الإضافة في قائمة واحدة (كانت ستة أزرار فوق الدورات).</summary>
    private void ShowHomeAddMenu(Control? anchor, Point? screen = null)
    {
        var m = new ContextMenuStrip { Renderer = new DarkRenderer(), RightToLeft = RightToLeft.Yes, ShowImageMargin = false };
        m.Items.Add(MenuItem("📁  مجلد فيديوهات (دورة)…", ImportCourseDialog));
        m.Items.Add(MenuItem("🔎  بحث في يوتيوب…", () => ShowYtSearch()));
        m.Items.Add(MenuItem("🔗  رابط يوتيوب أو قائمة تشغيل…", () => AddUrlsDialog(null)));
        m.Items.Add(SubMenuOf("🎓  دورة من منصة",
            MenuItem("يوديمي (بحسابك)…", () => UdemyImport()),
            MenuItem("مهارة تك أو أي موقع Moodle…", () => MoodleImport()),
            MenuItem("منصة الإبداع (كلاسيرا)…", () => ClasseraImport())));
        m.Items.Add(MenuItem("📚  كتب (PDF)…", () => { if (!_shelfMode || _split.Panel2Collapsed) ToggleShelf(); AddBooksDialog(SelectedShelfContext()); }));
        m.Items.Add(MenuItem("📊  عرض PowerPoint…", () => AddPresentationsDialog(SelectedShelfContext())));
        m.Items.Add(MenuItem("📻  بث مباشر أو راديو…", ShowLiveWindow));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(MenuItem("📅  موعد في «خطتي»…", () => ShowPlan(v => v.Call("openNew", new { date = CalendarPlan.DayKey(DateTime.Today), from = "19:00", to = "20:00" }))));
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        if (anchor != null) m.Show(anchor, new Point(0, anchor.Height));
        else m.Show(screen ?? Cursor.Position);
        LastHomeAddMenu = m;
    }
}
