using System.Globalization;
using System.Net;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// الرئيسية الجديدة (4.3.167): صفحة واحدة داخل WebView2 (UI/HomeWebView.cs + UI/Web/home.html)، بالتصميم المعتمد:
///   العمود الكبير: التحية وسطر يومك، «تابع من حيث توقفت»، ثم «دوراتي الجارية» قائمة مع فلتر الموضوع.
///   العمود الجانبي «يومك»: الصلاة القادمة ومواقيت اليوم (وحركة عند دخول وقت الأذان)، وخطتي اليوم، ومذاكرة اليوم وآخر 7 أيام، والتنبيهات.
/// تُستعمل حين تكون مكتبة مفتوحة وليس في الرئيسية حصص أو جلسات تُعرض. غير ذلك (بلا مكتبة، معلم بمجموعاته، مكتبة حصة)،
/// أو إن لم يعمل WebView2، تبقى الرئيسية القديمة كما هي.
///
/// كانت الرئيسية تُبنى قبل أن تظهر النافذة فتتخطى البناء (RefreshHome لا يعمل والرئيسية مخفية)، فتظهر بطاقات فارغة
/// وتلميح «اسحب مجلدًا» فوق مكتبة فيها دورات: الآن يُعلَّم ذلك (_homeStale) وتُبنى فور ظهورها.
/// </summary>
internal sealed partial class MainForm
{
    private HomeWebView? _homeWeb;
    private bool _homeStale, _homeWebMode, _homeRoleWanted;
    /// <summary>للفحوص: إيقاف الرئيسية الجديدة لاختبار القديمة.</summary>
    internal bool HomeWebDisabledForTest;
    internal HomeWebView? HomeWebForTest => _homeWeb;
    internal bool HomeWebModeForTest => _homeWebMode;
    internal Dictionary<string, object?>? LastHomeModelForTest;
    private static readonly Padding LegacyHomePadding = new(28, 20, 28, 12);

    private void InitHomeWeb()
    {
        var web = new HomeWebView { Dock = DockStyle.Fill, Visible = false };
        _homeWeb = web;
        web.LoadShot();
        web.HandleCreated += (_, _) => _ = web.EnsureAsync();
        web.Command += OnHomeCommand;
        web.FailedToStart += () => { if (_homeWebMode) { ApplyHomeMode(false); RefreshHome(); } };
        _welcome.Controls.Add(web);
        web.BringToFront();
        _welcome.VisibleChanged += (_, _) =>
        {
            ControlChromeVisible = _chromeWanted;   // الرئيسية تُخفي شريط التشغيل، وغيرها يعيده كما كان
            // بُنيت والرئيسية مخفية (عند التشغيل مثلًا): تُبنى الآن قبل أول رسم
            if (_welcome.Visible && _homeStale && IsHandleCreated)
                BeginInvoke(() => { if (_homeStale && _welcome.Visible) RefreshHome(); });
        };
    }

    private bool WebHomeWanted() => _homeWeb is { Failed: false } && !HomeWebDisabledForTest && HasLibrary && !_homeRoleWanted;

    /// <summary>الرئيسية الجديدة أو القديمة (تبديل الظهور فقط، بلا بناء).</summary>
    private void ApplyHomeMode(bool web)
    {
        if (_homeWeb == null || (_homeWebMode == web && _homeWeb.Visible == web)) return;
        _homeWebMode = web;
        _welcome.SuspendLayout();
        _welcome.Padding = web ? Padding.Empty : LegacyHomePadding;
        if (web)
        {
            foreach (Control c in _welcome.Controls) if (c != _homeWeb) { HideTips(c); c.Visible = false; }
            _homeWeb.Visible = true;
            _homeWeb.BringToFront();
        }
        else
        {
            _homeWeb.Visible = false;
            foreach (var c in new Control[] { _homeTop, _homeSummary, _homeSection, _homePlan, _homeCards }) c.Visible = true;
        }
        _welcome.ResumeLayout(true);
    }

    /// <summary>يُغلق أي تلميح ظاهر من بطاقات الرئيسية القديمة حتى لا يبقى معلقًا فوق الصفحة الجديدة.</summary>
    private void HideTips(Control c)
    {
        _toolTip.Hide(c);
        foreach (Control k in c.Controls) HideTips(k);
    }

    /// <summary>يبني حالة الرئيسية كلها ويرسلها للصفحة (لا تُرسم ثانية إن لم يتغير شيء).</summary>
    private void RenderWebHome()
    {
        if (_homeWeb == null) return;
        var m = BuildHomeModel();
        LastHomeModelForTest = m;
        _homeWeb.Render(m);
    }

    private static string H(string? s) => WebUtility.HtmlEncode(s ?? "");

    private static string Minutes(long ms)
    {
        int m = (int)Math.Round(ms / 60000.0);
        if (m < 60) return $"{Math.Max(m, 1)} د";
        return m % 60 == 0 ? $"{m / 60} س" : $"{m / 60} س {m % 60} د";
    }

    private static readonly string[] MonoColors = { "#2f6fd1", "#1f7a6d", "#7a4fc4", "#b4532a", "#a2386b", "#3d6b2a", "#0f6e8c" };

    private string MonoColor(Course c)
    {
        string key = c.TopicId ?? c.Id;
        int h = 0;
        foreach (char ch in key) h = h * 31 + ch;
        return MonoColors[(h & 0x7fffffff) % MonoColors.Length];
    }

    private static string Mono(string name) => (name.FirstOrDefault(char.IsLetter) is var ch && ch != default ? ch.ToString() : "•").ToUpperInvariant();

    private Dictionary<string, object?> BuildHomeModel()
    {
        var now = DateTime.Now;
        var ar = CultureInfo.GetCultureInfo("ar-EG");
        string first = (Account?.Name ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";

        // الدورات الجارية بنفس ترتيب الرئيسية القديمة، و«تابع من حيث توقفت» = آخر دورة عملت فيها
        var courses = _library.Courses
            .Where(c => c.VideoCount > 0 && !c.IsCompleted && c.Status != CourseStatus.Done && InHomeScope(c))
            .OrderBy(c => c.Status is CourseStatus.Paused or CourseStatus.Planned ? 1 : 0)
            .ThenByDescending(c => c.Priority)
            .ThenByDescending(c => c.LastActivityUtc)
            .ThenBy(c => _library.Courses.IndexOf(c))
            .ToList();
        var hero = courses.Where(c => c.LastActivityUtc > DateTime.MinValue).MaxBy(c => c.LastActivityUtc) ?? courses.FirstOrDefault();
        VideoItem? NextOf(Course c) => c.Groups.SelectMany(g => g.Videos).FirstOrDefault(v => !v.Watched && IsAvailable(v));
        int Pct(Course c) => (int)Math.Round(c.WatchedCount * 100.0 / Math.Max(1, c.VideoCount));

        Dictionary<string, object?>? resume = null;
        if (hero != null)
        {
            var next = NextOf(hero);
            var all = hero.AllVideos.ToList();
            resume = new()
            {
                ["id"] = hero.Id,
                ["tag"] = hero.LastActivityUtc > DateTime.MinValue ? "تابع من حيث توقفت · " + RelativeDay(hero.LastActivityUtc) : "ابدأ من هنا",
                ["title"] = hero.Name,
                ["path"] = HomePath(hero, ""),
                ["no"] = next != null ? (all.IndexOf(next) + 1).ToString("00") : "✓",
                ["next"] = next?.Title ?? "أكملت كل المتاح من هذه الدورة",
                ["dur"] = next is { DurationMs: > 0 } ? Minutes(next.DurationMs) : "",
                ["at"] = next is { LastPositionMs: > 5000 } ? TimeFormat.Format(next.LastPositionMs) : null,
                ["pct"] = Pct(hero),
                ["done"] = hero.WatchedCount,
                ["total"] = hero.VideoCount,
                ["left"] = hero.RemainingMs > 0 ? Minutes(hero.RemainingMs) : "0 د",
            };
        }

        // الكتب الجارية (اثنان على الأكثر) مع الدورات: 6 بطاقات على الأكثر، والباقي «في المكتبة»
        var books = _settings.HomeTopicFilter == "" ? HomeBooks().Take(2).ToList() : new List<Book>();
        var rest = courses.Where(c => c != hero).Take(6 - books.Count).ToList();
        var shown = new List<Dictionary<string, object?>>();
        foreach (var c in rest)
        {
            var next = NextOf(c);
            shown.Add(new()
            {
                ["kind"] = "course", ["id"] = c.Id, ["mono"] = Mono(c.Name), ["color"] = MonoColor(c), ["title"] = c.Name,
                ["path"] = HomePath(c, _settings.HomeTopicFilter), ["next"] = next?.Title ?? "—", ["pct"] = Pct(c),
                ["when"] = c.LastActivityUtc > DateTime.MinValue ? RelativeDay(c.LastActivityUtc) : "لم تبدأ",
            });
        }
        foreach (var b in books)
            shown.Add(new()
            {
                ["kind"] = "book", ["id"] = b.Id, ["color"] = "#8a5a1c", ["title"] = b.Title,
                ["path"] = "كتاب" + (_library.ShelfOf(b) is { } sh ? " · " + sh.Name : ""),
                ["next"] = b.PageCount > 0 ? $"صفحة {Math.Max(1, b.LastPage)} من {b.PageCount}" : "في البداية",
                ["pct"] = (int)Math.Round(b.Fraction * 100),
                ["when"] = b.LastOpenedUtc is { } lo ? RelativeDay(lo) : "",
            });
        int more = Math.Max(0, courses.Count - (hero != null ? 1 : 0) - rest.Count);

        bool emptyLibrary = _library.Courses.Count == 0 && _library.Books.Count == 0;
        Dictionary<string, object?>? notice = null;
        if (hero == null && shown.Count == 0 && !emptyLibrary)
            notice = new()
            {
                ["title"] = _settings.HomeTopicFilter != "" ? "لا توجد دورات جارية في هذا الموضوع ✓"
                    : _library.Courses.Count == 0 ? "مكتبتك فيها كتب فقط" : "أكملت كل الدورات ✓",
                ["text"] = _library.Courses.Count == 0 ? "أضف دورة من «أضف»، أو افتح كتابًا من الرف." : "أضف دورة جديدة من «أضف»، أو راجع ما أنهيته من المكتبة.",
            };

        // الموضوعات: الكل، وكل موضوع، وبلا موضوع
        var topics = new List<Dictionary<string, object?>>();
        if (_library.Topics.Count > 0)
        {
            string f = _settings.HomeTopicFilter;
            string? onTopic = f.StartsWith("p:") ? _library.Places.FirstOrDefault(p => p.Id == f[2..]) is { } sp ? _library.TopicOf(sp)?.Id : null : f;
            topics.Add(new() { ["key"] = "", ["name"] = "الكل", ["on"] = f == "" });
            foreach (var t in _library.Topics) topics.Add(new() { ["key"] = t.Id, ["name"] = t.Name, ["on"] = onTopic == t.Id });
            if (_library.CoursesOf(null).Any()) topics.Add(new() { ["key"] = "-", ["name"] = TopicStats.NoTopicName, ["on"] = f == "-" });
        }

        var today = BuildHomeToday(now, ar);
        double mins = TodayMinutes();
        int goal = _settings.DailyGoalMinutes;
        var nextVid = hero != null ? NextOf(hero) : null;
        string summary = mins >= goal
            ? $"حققت هدف اليوم: <b>{mins:0} دقيقة</b> من {goal} ✓"
            : $"باقي <b>{Math.Max(1, goal - (int)mins)} دقيقة</b> على هدف اليوم" + (nextVid != null ? $"، وأقرب ما تكمله: <b><bdi>{H(nextVid.Title)}</bdi></b>" : "");

        return new()
        {
            ["now"] = now.ToString("s", CultureInfo.InvariantCulture),
            ["greeting"] = now.Hour < 12 ? "صباح الخير" : "مساء الخير",
            ["name"] = first,
            ["date"] = $"{ar.DateTimeFormat.GetDayName(now.DayOfWeek)} {now.Day} {ar.DateTimeFormat.GetMonthName(now.Month)} {now.Year}",
            ["summary"] = emptyLibrary ? null : summary,
            ["hasLibrary"] = HasLibrary,
            ["resume"] = resume,
            ["notice"] = notice,
            ["topics"] = topics,
            ["items"] = shown,
            ["moreCount"] = more,
            ["today"] = today,
            ["notes"] = BuildHomeNotes(),
        };
    }

    /// <summary>«الموضوع › المصدر» فوق اسم الدورة (بلا الجزء المتفلتر عليه أصلًا).</summary>
    private string HomePath(Course c, string filterKey)
    {
        var parts = new List<string>();
        if (filterKey == "" && _library.TopicOf(c) is { } topic) parts.Add(topic.Name);
        if (_library.PlaceOf(c) is { } place)
        {
            var pp = _library.ParentOf(place);
            string fid = filterKey.StartsWith("p:") ? filterKey[2..] : "";
            if (pp != null && pp.Id != fid && place.Id != fid) parts.Add(pp.Name);
            if (place.Id != fid) parts.Add(place.Name);
        }
        return string.Join(" › ", parts);
    }

    private Dictionary<string, object?> BuildHomeToday(DateTime now, CultureInfo ar)
    {
        // الصلاة: القادمة، ومواقيت اليوم بعلامات ما صليته، و«حان الآن» أول 10 دقائق من دخول الوقت
        Dictionary<string, object?>? prayer = null;
        var s = _settings.Ibada;
        if (s.Place != null && _settings.Ibada.PinMode != "hidden")
        {
            var at = TimeZoneInfo.ConvertTimeFromUtc(IbadaUtcNow(), s.Place.Zone());
            var day = s.Today(at);
            var date = DateOnly.FromDateTime(at);
            var log = IbadaLogNow();
            var n = IbadaView.NextPrayer(s, at);
            Dictionary<string, object?>? adhan = null;
            var list = new List<Dictionary<string, object?>>();
            if (day != null)
                foreach (var p in IbadaLog.FivePrayers)
                {
                    var t = day[p];
                    if (at >= t && at < t.AddMinutes(10)) adhan = new() { ["name"] = PrayerTimes.Names[(int)p], ["time"] = IbadaView.Clock(t) };
                    var st = log?.Status(date, p) ?? PrayerStatus.None;
                    list.Add(new()
                    {
                        ["n"] = PrayerTimes.Names[(int)p], ["t"] = t.ToString("h:mm", CultureInfo.InvariantCulture),
                        ["ok"] = st is PrayerStatus.OnTime or PrayerStatus.Jamaah or PrayerStatus.Late,
                        ["next"] = n is { Tomorrow: false } nx && nx.Prayer == p,
                    });
                }
            if (n is { } np)
                prayer = new()
                {
                    ["city"] = s.Place.Name, ["name"] = PrayerTimes.Names[(int)np.Prayer] + (np.Tomorrow ? " (غدًا)" : ""),
                    ["time"] = IbadaView.Clock(np.At), ["in"] = IbadaView.Span(np.At - at), ["list"] = list, ["adhan"] = adhan,
                };
        }

        // خطتي اليوم
        var occ = CalendarPlan.Occurrences(_library.Calendar ?? new(), now.Date, now.Date.AddDays(1));
        var plan = new Dictionary<string, object?>
        {
            ["count"] = occ.Count == 0 ? "" : occ.Count == 1 ? "موعد واحد" : occ.Count == 2 ? "موعدان" : occ.Count <= 10 ? $"{occ.Count} مواعيد" : $"{occ.Count} موعدًا",
            ["items"] = occ.Take(4).Select(o => new Dictionary<string, object?>
            {
                ["h"] = o.Event.AllDay ? "اليوم كله" : o.Start.ToString("h:mm tt", ar), ["t"] = o.Event.Title, ["done"] = o.Done,
            }).ToList(),
        };

        // مذاكرة اليوم وآخر 7 أيام
        var daily = StudyStats.DailyMinutes(JournalEntries);
        var streak = StudyStats.Streak(daily, TodayLocal);
        string[] letters = { "ح", "ن", "ث", "ر", "خ", "ج", "س" };
        var week = Enumerable.Range(0, 7).Select(i => TodayLocal.AddDays(i - 6)).Select(d => new Dictionary<string, object?>
        {
            ["d"] = letters[(int)d.DayOfWeek], ["m"] = (int)Math.Round(d == TodayLocal ? TodayMinutes() : daily.GetValueOrDefault(d)),
        }).ToList();
        int cur = streak.Current;
        var study = new Dictionary<string, object?>
        {
            ["min"] = (int)Math.Round(TodayMinutes()), ["goal"] = _settings.DailyGoalMinutes, ["streak"] = cur,
            ["streakText"] = cur == 1 ? "يوم" : cur == 2 ? "يومان" : cur <= 10 ? $"{cur} أيام" : $"{cur} يومًا",
            ["week"] = week,
        };
        return new() { ["prayer"] = prayer, ["plan"] = plan, ["study"] = study };
    }

    private List<Dictionary<string, object?>> BuildHomeNotes()
    {
        var notes = new List<Dictionary<string, object?>>();
        int due = ReviewScheduler.Due(_library, DateTime.UtcNow).Count;
        if (due > 0) notes.Add(new() { ["a"] = "review", ["icon"] = "review", ["html"] = $"<b>{due}</b> {(due == 1 ? "مراجعة مستحقة" : due == 2 ? "مراجعتان مستحقتان" : "مراجعات مستحقة")} اليوم" });
        var fresh = NewVideos().Where(x => _library.FindCourseOf(x.Group) is { } fc && InHomeScope(fc)).ToList();
        if (fresh.Count > 0)
        {
            var g = fresh.Select(x => x.Group).Distinct().ToList();
            notes.Add(new() { ["a"] = "fresh", ["icon"] = "fresh", ["html"] = $"<b>{fresh.Count}</b> {(fresh.Count <= 10 ? "فيديوهات جديدة" : "فيديو جديدًا")} في <bdi>{H(g[0].Name)}</bdi>" + (g.Count > 1 ? $" و{g.Count - 1} غيرها" : "") });
        }
        foreach (var p in StudyPlanner.Today(_library, JournalEntries, TodayLocal, _settings.Rate)
                     .Where(p => p.Status is PlanStatus.Overdue or PlanStatus.Unrealistic && InHomeScope(p.Course)).Take(2))
            notes.Add(new() { ["a"] = "deadline", ["id"] = p.Course.Id, ["icon"] = "warn",
                ["html"] = (p.Status == PlanStatus.Overdue ? "<b>فات موعد</b> إنهاء " : "<b>موعد غير واقعي</b> لـ ") + $"<bdi>{H(p.Course.Name)}</bdi>" });
        return notes;
    }

    private void OnHomeCommand(string a, string id, Point at, string[] paths)
    {
        Course? C() => _library.Courses.FirstOrDefault(c => c.Id == id);
        switch (a)
        {
            case "resume" or "course": if (C() is { } c) PlayCourse(c); break;
            case "lectures":
                if (C() is { } lc) { if (_split.Panel2Collapsed) ToggleSidePanel(); SelectItem(lc); }
                break;
            case "book": if (_library.Books.FirstOrDefault(b => b.Id == id) is { } b) OpenBook(b); break;
            case "deadline": if (C() is { } dc) EditCourseInfo(dc); break;
            case "topic": _settings.HomeTopicFilter = id; RefreshHome(); break;
            case "library": if (_split.Panel2Collapsed) ToggleSidePanel(); break;
            case "plan": ShowPlan(); break;
            case "ibada": ShowIbada(); break;
            case "stats": ShowStats(); break;
            case "review": ShowReview(); break;
            case "fresh":
                var fresh = NewVideos().Where(x => _library.FindCourseOf(x.Group) is { } fc && InHomeScope(fc)).ToList();
                if (fresh.Count > 0) PlayVideo(fresh[0].Group, fresh[0].Video);
                break;
            case "add": ShowHomeAddMenu(null, at); break;
            case "addFolder": ImportCourseDialog(); break;
            case "addYoutube": ShowYtSearch(); break;
            case "addPlatform": ShowPlatformMenu(at); break;
            case "addBooks": if (!_shelfMode || _split.Panel2Collapsed) ToggleShelf(); AddBooksDialog(SelectedShelfContext()); break;
            case "live": ShowLiveWindow(); break;
            case "tour": StartTourOrGuide(); break;
            case "drop" when paths.Length > 0:
                OnExternalDrop(new DragEventArgs(new DataObject(DataFormats.FileDrop, paths), 0, at.X, at.Y, DragDropEffects.Copy, DragDropEffects.Copy), null);
                break;
            case "dropUrl" when Uri.TryCreate(id, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps):
                if (EnsureOwnLibrary()) _ = AddUrlsAsync(new[] { id }, null, playFirst: true);
                break;
        }
    }

    private void ShowPlatformMenu(Point screen)
    {
        var m = new ContextMenuStrip { Renderer = new DarkRenderer(), RightToLeft = RightToLeft.Yes, ShowImageMargin = false };
        m.Items.Add(MenuItem("🎓  يوديمي (بحسابك)…", () => UdemyImport()));
        m.Items.Add(MenuItem("🎓  مهارة تك أو أي موقع Moodle…", () => MoodleImport()));
        m.Items.Add(MenuItem("🎓  منصة الإبداع (كلاسيرا)…", () => ClasseraImport()));
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        m.Show(screen);
    }
}
