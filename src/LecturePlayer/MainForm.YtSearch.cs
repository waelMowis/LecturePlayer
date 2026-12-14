using System.Net.NetworkInformation;
using System.Text.Json;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// «🔎 بحث في يوتيوب» داخل مسار: شاشة تملأ مساحة العرض (مثل «عبادتي»)، والشجرة بجانبها.
/// البحث بأداة يوتيوب نفسها (بلا مفتاح)، والمعاينة لوحة خفيفة داخل الصفحة (MainForm.YtPreviewPanel.cs)، والإضافة بقواعد «إضافة رابط» نفسها:
/// إلى محاضرة أو دورة أو موضوع أو المكتبة. المضاف يُحفظ رابطًا في المكتبة فيتزامن ويُتابَع تقدّمه كأي محاضرة.
/// </summary>
internal sealed partial class MainForm
{
    private YtSearchView? _ytView;
    private ToolStripMenuItem _ytQuick = null!;
    private bool _ytChromeWas;
    internal bool YtSearchShown => _ytView is { Visible: true };
    /// <summary>تبويب «🔎 يوتيوب» ظاهر في شريط التبويبات (من الفتح حتى ✕).</summary>
    private bool _ytOpen;
    private bool _ytTreeHooked;
    internal bool YtOpenForTest => _ytOpen;
    internal YtSearchView? YtViewForTest => _ytView;

    /// <summary>مكان الإضافة: موضوع أو مصدر أو دورة أو محاضرة، وnull = المكتبة.</summary>
    private object? _ytDest;
    /// <summary>«دورة جديدة باسم الفيديو» في مكان الوجهة (موضوعها أو مصدرها).</summary>
    private bool _ytDestNewCourse;
    /// <summary>ما كان محددًا في الشجرة عند الفتح (أول بند في «أضف إلى»).</summary>
    private object? _ytTreeDest;
    private bool _ytQuietSelect;

    private string _ytQuery = "";
    private bool _ytPlaylists;
    private YtDlp.SearchSort _ytSort;
    private YtDlp.SearchDuration _ytDur;
    private readonly List<YtHit> _ytHits = new();
    private bool _ytMore, _ytLoading, _ytOffline, _ytBusyAdding;
    private string? _ytError;
    private int _ytReq;

    // القائمة المفتوحة (null = النتائج)
    private YtHit? _ytPl;
    private OnlineListing? _ytPlList;
    private string? _ytPlError;
    private int _ytPlReq;

    internal const string YtLibraryCourse = "فيديوهات من يوتيوب";
    internal object? YtDestForTest => _ytDest;
    internal bool YtDestNewCourseForTest => _ytDestNewCourse;
    internal IReadOnlyList<YtHit> YtHitsForTest => _ytHits;

    // =====================================================================
    //  الفتح والإخفاء
    // =====================================================================

    /// <param name="dest">مكان الإضافة (من قائمة دورة أو محاضرة). null = المحدد في الشجرة.</param>
    internal void ShowYtSearch(object? dest = null)
    {
        HideIbadaView();   // «عبادتي» و«خطتي» تختفيان (وتبقى تبويباتهما)
        _ytOpen = true;
        var v = EnsureYtView();
        _ytTreeDest = NormalizeDest(dest ?? _tree.SelectedNode?.Tag);
        if (dest != null || !_ytDestChosen) { _ytDest = _ytTreeDest; _ytDestNewCourse = false; }
        if (!v.Visible)
        {
            if (_fullscreen) ToggleFullscreen();
            PauseUnlessRadio();   // الراديو يكمل في الخلفية (معاينة فيديو توقفه)
            _ytChromeWas = ControlChromeVisible;
            ControlChromeVisible = false;
            v.Visible = true;
            v.BringToFront();
        }
        _ = v.EnsureAsync();
        PushYt();
        v.FocusSearch();
        RefreshTabStrip();
    }

    /// <summary>اختار المستخدم مكانًا من «أضف إلى» فلا يتغيّر بفتح الشاشة ثانية (يتغيّر بتحديد غيره في الشجرة).</summary>
    private bool _ytDestChosen;

    internal void HideYtSearchView()
    {
        if (_ytView is not { Visible: true } v) return;
        v.PausePreview();   // المعاينة لا تكمل بصوتها خلف شاشة أخرى
        v.Visible = false;
        ControlChromeVisible = _ytChromeWas;
        RefreshTabStrip();
    }

    /// <summary>
    /// ✕ على تبويب «يوتيوب»: يُغلق البحث كله ولا يبقى منه شيء في الذاكرة أو على القرص —
    /// النتائج والقائمة المفتوحة تُمسح، والمتصفح الداخلي يُغلق (بصوره وذاكرته)، ومجلد الصفحة يُحذف.
    /// ما أُضيف إلى المكتبة يبقى طبعًا، والوجهة الأخيرة (قائمة «أماكن حديثة») تبقى في الإعدادات.
    /// </summary>
    internal void CloseYtSearch()
    {
        bool was = YtSearchShown;
        _ytOpen = false;
        HideYtSearchView();
        _ytReq++; _ytPlReq++;   // أي بحث جارٍ تُهمل نتيجته
        _ytHits.Clear();
        _ytQuery = ""; _ytMore = _ytLoading = _ytOffline = false; _ytError = null;
        _ytPl = null; _ytPlList = null; _ytPlError = null;
        _ytDestChosen = false; _ytDestNewCourse = false;
        _ytPvUrl = null;
        _ytPreview?.Close();
        if (_ytView is { } v)
        {
            _ytView = null;
            _videoArea.Controls.Remove(v);
            try { v.Dispose(); } catch (Exception ex) { Log.Info("yt search dispose: " + ex.Message); }
        }
        if (!_pvOpen) YtSearchView.DeletePageDir();   // تبويب المعاينة يستعمل الصفحة نفسها
        RefreshTabStrip();
        if (was && !IsActive && !ReaderShown && !PresentationShown) GoHome();
    }

    private YtSearchView EnsureYtView()
    {
        if (_ytView is { IsDisposed: false } existing) return existing;
        var v = new YtSearchView { Dock = DockStyle.Fill, Visible = false };
        v.MessageReceived += msg => { if (!IsDisposed) BeginInvoke(() => OnYtMessage(msg)); };
        _videoArea.Controls.Add(v);
        _ytView = v;
        if (_ytTreeHooked) return v;
        _ytTreeHooked = true;
        _tree.AfterSelect += (_, e) =>
        {
            // تحديد في الشجرة والشاشة ظاهرة: يصير هو مكان الإضافة (كما في التصميم: «المحدد»)
            if (_ytQuietSelect || !YtSearchShown || e.Node?.Tag is not { } tag) return;
            var d = NormalizeDest(tag);
            if (d == null && tag is not null && tag is not Topic) return;   // كتاب أو بث: لا يغيّر الوجهة
            _ytTreeDest = d; _ytDest = d; _ytDestNewCourse = false; _ytDestChosen = false;
            PushYt();
        };
        return v;
    }

    /// <summary>عنصر الشجرة ← وجهة إضافة: فيديو ← محاضرته، فاصل ← موضوعه، وغير ذلك (كتب، بث) ← المكتبة.</summary>
    private object? NormalizeDest(object? tag) => tag switch
    {
        VideoItem v when !IsTemp(v) => _library.FindGroupOf(v),
        LectureGroup g when _library.FindCourseOf(g) != null => g,
        Course c when _library.Courses.Contains(c) => c,
        Place p when _library.Places.Contains(p) => p,
        Topic t when _library.Topics.Contains(t) => t,
        TopicDivider td => td.Topic,
        _ => null
    };

    // =====================================================================
    //  أسماء الأماكن
    // =====================================================================

    /// <summary>الاسم الكامل (في قائمة «أضف إلى»): «الفيديوهات» في C# Advanced.</summary>
    private string YtDestLabel(object? d) => d switch
    {
        LectureGroup g => $"«{g.Name}» في {_library.FindCourseOf(g)?.Name}",
        Course c => c.Name,
        Place p => p.Name,
        Topic t => t.Name,
        _ => "المكتبة"
    };

    /// <summary>الاسم القصير (أسفل الشاشة «إلى: …»): محاضرة «الفيديوهات» تُختصر إلى دورتها.</summary>
    private string YtDestShort()
    {
        if (_ytDestNewCourse) return "دورة جديدة" + (YtNewCourseHome() is { } h ? " في " + YtDestLabel(h) : "");
        return _ytDest switch
        {
            LectureGroup g when _library.FindCourseOf(g) is { } c => g.Name is UrlTarget.SinglesLecture ? c.Name : $"{c.Name} › {g.Name}",
            var d => YtDestLabel(d)
        };
    }

    /// <summary>أين تُنشأ «دورة جديدة باسم الفيديو»: موضوع الوجهة أو مصدرها.</summary>
    private object? YtNewCourseHome()
    {
        var course = _ytDest switch { Course c => c, LectureGroup g => _library.FindCourseOf(g), _ => null };
        if (course != null) return (object?)_library.PlaceOf(course) ?? _library.TopicOf(course);
        return _ytDest is Place or Topic ? _ytDest : null;
    }

    private static string YtKey(object? d) => d switch
    {
        LectureGroup g => "g:" + g.Id,
        Course c => "c:" + c.Id,
        Place p => "p:" + p.Id,
        Topic t => "t:" + t.Id,
        _ => "lib"
    };

    private object? YtFromKey(string key, out bool ok)
    {
        ok = true;
        if (key == "lib") return null;
        string id = key.Length > 2 ? key[2..] : "";
        object? d = key[..Math.Min(2, key.Length)] switch
        {
            "g:" => _library.AllGroups.FirstOrDefault(x => x.Id == id),
            "c:" => _library.Courses.FirstOrDefault(x => x.Id == id),
            "p:" => _library.Places.FirstOrDefault(x => x.Id == id),
            "t:" => _library.Topics.FirstOrDefault(x => x.Id == id),
            _ => null
        };
        ok = d != null;
        return d;
    }

    private List<object> YtMenu()
    {
        var m = new List<object>();
        bool selOn = !_ytDestNewCourse && Equals(_ytDest, _ytTreeDest);
        m.Add(new { key = "sel", label = YtDestLabel(_ytTreeDest) + " (المحدد)", on = selOn });
        var course = _ytTreeDest switch { Course c => c, LectureGroup g => _library.FindCourseOf(g), _ => null };
        if (course != null) m.Add(new { key = "newlec", label = $"محاضرة جديدة في {course.Name}…", on = false });

        string treeKey = YtKey(_ytTreeDest);
        var recent = _settings.YtRecent.Where(k => k != treeKey)
            .Select(k => (Key: k, Dest: YtFromKey(k, out bool ok), Ok: ok)).Where(x => x.Ok).Take(3).ToList();
        // المكان الحالي إن لم يكن «المحدد» ولا في الأخيرة (اختير للتو من «اختر…»)
        if (!selOn && !_ytDestNewCourse && !recent.Any(r => Equals(r.Dest, _ytDest)))
            recent.Insert(0, (YtKey(_ytDest), _ytDest, true));
        if (recent.Count > 0)
        {
            m.Add(new { key = "-", label = "", on = false });
            m.Add(new { key = "#", label = "آخر الأماكن", on = false });
            foreach (var r in recent)
                m.Add(new { key = "r:" + r.Key, label = YtDestLabel(r.Dest), on = !_ytDestNewCourse && !selOn && Equals(r.Dest, _ytDest) });
        }
        m.Add(new { key = "-", label = "", on = false });
        m.Add(new { key = "pick", label = "اختر دورة أو موضوعًا آخر…", on = false });
        m.Add(new { key = "newcourse", label = "دورة جديدة باسم الفيديو", on = _ytDestNewCourse });
        return m;
    }

    private void RememberYtDest()
    {
        if (_ytDestNewCourse) return;
        string k = YtKey(_ytDest);
        _settings.YtRecent.Remove(k);
        _settings.YtRecent.Insert(0, k);
        if (_settings.YtRecent.Count > 8) _settings.YtRecent.RemoveRange(8, _settings.YtRecent.Count - 8);
    }

    // =====================================================================
    //  ما يُرسل إلى الصفحة
    // =====================================================================

    /// <summary>فيديوهات المكتبة برقم يوتيوب (لعلامة «موجود في مكتبتك»).</summary>
    private Dictionary<string, VideoItem> YtLibraryIndex()
    {
        var map = new Dictionary<string, VideoItem>(StringComparer.Ordinal);
        foreach (var v in _library.AllVideos)
            if (v.IsOnline && Moodle.YouTubeIdIn(v.Path) is { } id) map.TryAdd(id, v);
        return map;
    }

    private object? YtHave(Dictionary<string, VideoItem> index, string url)
    {
        if (Moodle.YouTubeIdIn(url) is not { } id || !index.TryGetValue(id, out var v)) return null;
        int pct = v.Watched ? 100 : v.DurationMs > 0 ? (int)Math.Clamp(v.LastPositionMs * 100 / v.DurationMs, 0, 100) : 0;
        string where = _library.FindCourseOf(v)?.Name ?? "مكتبتك";
        string text = $"موجود في «{where}»" + (v.Watched ? " · شوهد" : pct > 0 ? $" · شاهدت {pct}%" : "");
        return new { text, pct, watched = v.Watched };
    }

    private static string YtKind(bool playlists) => playlists ? "playlist" : "video";
    private static string YtDurKey(YtDlp.SearchDuration d) => d switch
    {
        YtDlp.SearchDuration.Short => "short", YtDlp.SearchDuration.Medium => "medium", YtDlp.SearchDuration.Long => "long", _ => "any"
    };
    private static string YtSortKey(YtDlp.SearchSort s) => s switch { YtDlp.SearchSort.Date => "date", YtDlp.SearchSort.Views => "views", _ => "rel" };

    /// <summary>«9 ساعات و12 دقيقة».</summary>
    internal static string YtTotalText(long ms)
    {
        long min = (long)Math.Round(ms / 60000.0);
        if (min <= 0) return "";
        long h = min / 60, m = min % 60;
        static string H(long n) => n == 1 ? "ساعة" : n == 2 ? "ساعتان" : n <= 10 ? $"{n} ساعات" : $"{n} ساعة";
        static string M(long n) => n == 1 ? "دقيقة" : n == 2 ? "دقيقتان" : n <= 10 ? $"{n} دقائق" : $"{n} دقيقة";
        return h == 0 ? M(m) : m == 0 ? H(h) : H(h) + " و" + M(m);
    }

    private void PushYt(string? toast = null, bool err = false, bool reset = false, IEnumerable<string>? added = null)
    {
        if (_ytView == null) return;
        var index = YtLibraryIndex();
        var now = DateTime.UtcNow;
        var items = _ytHits.Select(h => new
        {
            url = h.Url, id = h.Id, kind = h.IsPlaylist ? "playlist" : "video", title = h.Title, channel = h.Channel,
            views = YtDlp.ViewsText(h.Views), ago = YtDlp.AgoText(h.Uploaded, now), ms = h.DurationMs, thumb = h.Thumb,
            have = h.IsPlaylist ? null : YtHave(index, h.Url)
        }).ToList();
        object? pl = _ytPl == null ? null : new
        {
            url = _ytPl.Url, title = _ytPlList?.Title ?? _ytPl.Title, channel = _ytPl.Channel, thumb = _ytPl.Thumb,
            total = _ytPlList == null ? "" : YtTotalText(_ytPlList.Entries.Sum(e => e.DurationMs)),
            loading = _ytPlList == null && _ytPlError == null, error = _ytPlError,
            entries = (_ytPlList?.Entries ?? new List<OnlineEntry>()).Select(e => new { url = e.Url, title = e.Title, ms = e.DurationMs, have = YtHave(index, e.Url) != null })
        };
        _ytView.Send(new
        {
            reset, toast, err, added,
            pv = _ytPvUrl != null ? YtPvInfo(_ytPvUrl) : null,
            pvVol = YtPvVolume,
            state = new
            {
                view = _ytPl != null ? "playlist" : "results", q = _ytQuery, kind = YtKind(_ytPlaylists), dur = YtDurKey(_ytDur), sort = YtSortKey(_ytSort),
                items, more = _ytMore, loading = _ytLoading, error = _ytError, offline = _ytOffline,
                dest = YtDestShort(), menu = YtMenu(), pl
            }
        });
    }

    // =====================================================================
    //  أوامر الصفحة
    // =====================================================================

    private void OnYtMessage(string msg)
    {
        JsonElement m;
        try { using var doc = JsonDocument.Parse(msg); m = doc.RootElement.Clone(); }
        catch { return; }
        string S(string name) => m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        List<string> Urls() => m.TryGetProperty("urls", out var a) && a.ValueKind == JsonValueKind.Array
            ? a.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).Where(MediaFiles.IsUrl).ToList()
            : new List<string>();

        if (OnPvMessage(m, S("t"), fromTab: false)) return;
        switch (S("t"))
        {
            case "ready": PushYt(); break;
            case "search":
                _ytQuery = S("q").Trim();
                _ytPlaylists = S("kind") == "playlist";
                _ytDur = S("dur") switch { "short" => YtDlp.SearchDuration.Short, "medium" => YtDlp.SearchDuration.Medium, "long" => YtDlp.SearchDuration.Long, _ => YtDlp.SearchDuration.Any };
                _ytSort = S("sort") switch { "date" => YtDlp.SearchSort.Date, "views" => YtDlp.SearchSort.Views, _ => YtDlp.SearchSort.Relevance };
                _ytHits.Clear(); _ytPl = null; _ytPlList = null;
                _ = YtSearchAsync(more: false);
                break;
            case "more": _ = YtSearchAsync(more: true); break;
            case "play": YtPlayFromLibrary(S("url")); break;
            case "open":
                if (_ytHits.FirstOrDefault(h => h.Url == S("url")) is { IsPlaylist: true } hit) _ = YtOpenPlaylistAsync(hit);
                break;
            case "back":
                _ytPl = null; _ytPlList = null; _ytPlError = null; _ytPlReq++;
                PushYt(reset: true);
                break;
            case "dest": YtChooseDest(S("key"), null); break;
            case "add":
            {
                var urls = Urls();
                string key = S("key");
                bool dl = m.TryGetProperty("dl", out var dv) && dv.ValueKind == JsonValueKind.True;
                if (urls.Count == 0) break;
                if (key.Length > 0) YtChooseDest(key, () => YtAddVideos(urls, download: dl));
                else YtAddVideos(urls, download: dl);
                break;
            }
            case "addpl":
            {
                string url = S("url"), key = S("key");
                bool dl = m.TryGetProperty("dl", out var dv) && dv.ValueKind == JsonValueKind.True;
                var subset = m.TryGetProperty("urls", out _) ? Urls() : null;
                void Go() => _ = YtAddPlaylistAsync(url, subset, dl);
                if (key.Length > 0) YtChooseDest(key, Go); else Go();
                break;
            }
            case "dlonly":
            {
                // تنزيل دون إضافة: شاشة «تنزيل من يوتيوب» نفسها (الجودة، MP3، المجلد)، والقائمة كلها إن كانت قائمة
                string url = S("url");
                if (!MediaFiles.IsUrl(url)) break;
                if (YtDownloadSeamForTest != null) { YtDownloadSeamForTest(url, null); break; }
                OpenDownloadDialog(url);
                break;
            }
        }
    }

    /// <summary>اختيار مكان من «أضف إلى». then: ما يُفعل بعده (إضافة من زر صف). «اختر…» و«محاضرة جديدة» قد يُلغيان.</summary>
    private void YtChooseDest(string key, Action? then)
    {
        void Set(object? d, bool newCourse)
        {
            _ytDest = d; _ytDestNewCourse = newCourse; _ytDestChosen = true;
            PushYt();
            then?.Invoke();
        }
        switch (key)
        {
            case "sel": Set(_ytTreeDest, false); _ytDestChosen = false; break;
            case "newcourse": Set(_ytDest, true); break;
            case "newlec":
            {
                var course = _ytTreeDest switch { Course c => c, LectureGroup g => _library.FindCourseOf(g), _ => null };
                if (course == null) return;
                _ytQuietSelect = true;
                LectureGroup? ng;
                try { ng = AddGroup(course: course); }
                finally { _ytQuietSelect = false; }
                if (ng != null) { _ytTreeDest = ng; Set(ng, false); }
                break;
            }
            case "pick": ShowYtPickMenu(d => Set(d, false)); break;
            default:
                if (key.StartsWith("r:", StringComparison.Ordinal) && YtFromKey(key[2..], out bool ok) is var rd && ok) Set(rd, false);
                break;
        }
    }

    /// <summary>«اختر دورة أو موضوعًا آخر…»: الموضوعات ومصادرها ودوراتها.</summary>
    private void ShowYtPickMenu(Action<object?> pick)
    {
        var menu = new ContextMenuStrip { Renderer = new DarkRenderer(), RightToLeft = RightToLeft.Yes, ShowImageMargin = false };
        ToolStripMenuItem CourseItem(Course c) => MenuItem("🎬  " + Modern.Bidi(c.Name), () => pick(c));
        ToolStripMenuItem PlaceMenu(Place p)
        {
            var sub = new ToolStripMenuItem("🏫  " + Modern.Bidi(p.Name)) { ForeColor = Theme.Text };
            sub.DropDownItems.Add(MenuItem($"«{p.Name}» نفسه (دورة جديدة فيه)", () => pick(p)));
            var courses = _library.CoursesInPlace(p).ToList();
            var kids = _library.ChildrenOf(p).ToList();
            if (courses.Count + kids.Count > 0) sub.DropDownItems.Add(new ToolStripSeparator());
            foreach (var k in kids) sub.DropDownItems.Add(PlaceMenu(k));
            foreach (var c in courses) sub.DropDownItems.Add(CourseItem(c));
            return sub;
        }
        menu.Items.Add(MenuItem("📚  المكتبة (دورة «" + YtLibraryCourse + "»)", () => pick(null)));
        foreach (var t in _library.Topics)
        {
            var sub = new ToolStripMenuItem("📚  " + Modern.Bidi(t.Name)) { ForeColor = Theme.Text };
            sub.DropDownItems.Add(MenuItem($"«{t.Name}» نفسه (دورة جديدة فيه)", () => pick(t)));
            var places = _library.TopPlacesOf(t).ToList();
            var direct = _library.DirectCoursesOf(t).ToList();
            if (places.Count + direct.Count > 0) sub.DropDownItems.Add(new ToolStripSeparator());
            foreach (var p in places) sub.DropDownItems.Add(PlaceMenu(p));
            foreach (var c in direct) sub.DropDownItems.Add(CourseItem(c));
            menu.Items.Add(sub);
        }
        var loose = _library.Courses.Where(c => _library.TopicOf(c) == null && _library.PlaceOf(c) == null).ToList();
        if (loose.Count > 0)
        {
            menu.Items.Add(new ToolStripSeparator());
            foreach (var c in loose) menu.Items.Add(CourseItem(c));
        }
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        menu.Show(Cursor.Position);
    }

    // =====================================================================
    //  البحث
    // =====================================================================

    private async Task YtSearchAsync(bool more)
    {
        if (_ytQuery.Length == 0 || (more && _ytLoading)) return;
        int req = ++_ytReq;
        _ytLoading = true; _ytError = null; _ytOffline = false;
        if (!more) { _ytHits.Clear(); _ytMore = false; }
        PushYt(reset: !more);
        if (YtDlp.SmokeSearch == null && !await EnsureYtDlpAsync())
        {
            if (req != _ytReq) return;
            _ytLoading = false; _ytError = "البحث يحتاج إلى أدوات يوتيوب، ولم تُنزَّل.";
            PushYt();
            return;
        }
        YtDlp.CookiesBrowser = _settings.OnlineCookiesBrowser;
        List<YtHit> page;
        try
        {
            page = await YtWithUpdateAsync(() => YtDlp.SearchAsync(_ytQuery, _ytPlaylists, _ytSort, _ytDur, more ? _ytHits.Count : 0, CancellationToken.None));
        }
        catch (Exception ex)
        {
            if (req != _ytReq || IsDisposed) return;
            Log.Error("yt search", ex);
            _ytLoading = false;
            if (YtLooksOffline(ex.Message)) _ytOffline = true;
            else if (more) { PushYt(toast: "تعذّر تحميل المزيد — حاول مرة أخرى", err: true); return; }
            else _ytError = YtDlp.Explain(ex.Message).Message;
            PushYt();
            return;
        }
        if (req != _ytReq || IsDisposed) return;
        var known = new HashSet<string>(_ytHits.Select(h => h.Id), StringComparer.Ordinal);
        _ytHits.AddRange(page.Where(h => known.Add(h.Id)));
        _ytMore = page.Count >= YtDlp.SearchPageSize - 2;
        _ytLoading = false;
        Log.Info($"yt search: {page.Count} result(s){(more ? " (more)" : "")}");
        PushYt();
    }

    /// <summary>خطأ بلا إنترنت (لا شبكة، أو تعذّر الوصول إلى يوتيوب أصلًا).</summary>
    internal static bool YtLooksOffline(string raw)
    {
        bool net;
        try { net = NetworkInterface.GetIsNetworkAvailable(); } catch { net = true; }
        if (!net) return true;
        string r = raw ?? "";
        return r.Contains("getaddrinfo", StringComparison.OrdinalIgnoreCase) || r.Contains("Failed to resolve", StringComparison.OrdinalIgnoreCase)
            || r.Contains("No address associated", StringComparison.OrdinalIgnoreCase) || r.Contains("Network is unreachable", StringComparison.OrdinalIgnoreCase)
            || r.Contains("No connection could be made", StringComparison.OrdinalIgnoreCase) || r.Contains("[WinError 10065]", StringComparison.OrdinalIgnoreCase)
            || r.Contains("[Errno 11001]", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>يوتيوب غيّر شيئًا: تُحدَّث الأداة مرة في كل تشغيل للبرنامج ويُعاد الطلب.</summary>
    private async Task<T> YtWithUpdateAsync<T>(Func<Task<T>> run)
    {
        try { return await run(); }
        catch (Exception ex) when (!_ytdlpAutoUpdated && YtDlp.MightBeFixedByUpdate(ex.Message))
        {
            _ytdlpAutoUpdated = true;
            Log.Error("yt search (updating yt-dlp and retrying)", ex);
            try { Log.Info("yt-dlp auto-update: " + await YtDlp.UpdateAsync(CancellationToken.None)); } catch (Exception uex) { Log.Error("yt-dlp auto-update", uex); }
            return await run();
        }
    }

    private async Task YtOpenPlaylistAsync(YtHit hit)
    {
        int req = ++_ytPlReq;
        _ytPl = hit; _ytPlList = null; _ytPlError = null;
        PushYt(reset: true);
        if (YtDlp.SmokeListing == null && !await EnsureYtDlpAsync()) { if (req == _ytPlReq) { _ytPlError = "يحتاج إلى أدوات يوتيوب."; PushYt(); } return; }
        try
        {
            var list = await YtWithUpdateAsync(() => YtDlp.ListAsync(hit.Url, true, CancellationToken.None));
            if (req != _ytPlReq || IsDisposed) return;
            _ytPlList = list;
        }
        catch (Exception ex)
        {
            if (req != _ytPlReq || IsDisposed) return;
            Log.Error("yt playlist " + hit.Url, ex);
            _ytPlError = YtLooksOffline(ex.Message) ? "القائمة تحتاج اتصالًا بالإنترنت" : YtDlp.Explain(ex.Message).Message;
        }
        PushYt();
    }

    // =====================================================================
    //  «شغّله في مشغّل مسار»: شاشة منبثقة بمشغّل مستقل (فيديو منع صاحبه عرضه خارج يوتيوب)
    // =====================================================================

    private YtPreviewForm? _ytPreview;
    internal YtPreviewForm? YtPreviewForTest => _ytPreview;

    private void YtPreview(string url, string title)
    {
        if (!MediaFiles.IsUrl(url)) return;
        if (PlayingNow) PausePlayback();
        if (_ytPreview is not { IsDisposed: false } f)
        {
            f = new YtPreviewForm(_libVLC,
                (u, ct) => ResolveWithAutoUpdateAsync(u, YtDlp.StreamMode.Muxed, ct, () => _ytPreview is { IsDisposed: false }, 720),
                YtPreviewPipe, _mp.Volume > 0 ? _mp.Volume : 80);
            f.AddClicked += p =>
            {
                YtAddVideos(new List<string> { p.Url });
                YtPreviewSetAdd(p);
            };
            f.DownloadClicked += p =>
            {
                p.PausePreview();
                if (YtDownloadSeamForTest != null) YtDownloadSeamForTest(p.Url, null);
                else OpenDownloadDialog(p.Url);
            };
            f.FormClosed += (_, _) => { if (_ytPreview == f) _ytPreview = null; };
            _ytPreview = f;
        }
        f.Load(url, title);
        YtPreviewSetAdd(f);
        if (!f.Visible) f.Show(this); else f.Activate();
        Log.Info("yt preview: " + url);
    }

    /// <summary>زر الإضافة في المعاينة ومكانها: وجهة البحث، أو دورة الفيديو إن كان في المكتبة.</summary>
    private void YtPreviewSetAdd(YtPreviewForm f)
    {
        if (Moodle.YouTubeIdIn(f.Url) is { } id && YtLibraryIndex().TryGetValue(id, out var v))
            f.SetAdd(true, _library.FindCourseOf(v)?.Name ?? "مكتبتك");
        else
            f.SetAdd(false, YtDestShort());
    }

    /// <summary>الطريقة المضمونة: أداة يوتيوب تسحب ملفًا واحدًا (صورة وصوت) والمشغّل يعرضه وهو يُسحب.</summary>
    private static string? YtPreviewPipe(string url)
    {
        try { return StreamProxy.Shared.RegisterPipe(() => YtDlp.StartPipe(url, "18/b[ext=mp4][height<=720]/b"), "video/mp4"); }
        catch (Exception ex) { Log.Error("yt preview pipe", ex); return null; }
    }

    private void YtPlayFromLibrary(string url)
    {
        if (Moodle.YouTubeIdIn(url) is not { } id || !YtLibraryIndex().TryGetValue(id, out var v) || _library.FindGroupOf(v) is not { } g) return;
        SelectItem(v);
        PlayVideo(g, v);
    }

    // =====================================================================
    //  الإضافة
    // =====================================================================

    /// <summary>
    /// الوسم الذي يُعطى لـ UrlTarget حسب الوجهة: «دورة جديدة» ← مكانها (موضوع/مصدر)،
    /// والمكتبة ← دورة «فيديوهات من يوتيوب» (تُنشأ مرة) للفيديوهات، أما القائمة فدورة باسمها.
    /// </summary>
    private (object? Tag, string? NewName) YtTargetTag(bool playlist)
    {
        if (_ytDestNewCourse) return (YtNewCourseHome(), null);
        if (_ytDest == null && !playlist)
        {
            var c = _library.Courses.FirstOrDefault(x => x.Name == YtLibraryCourse && _library.TopicOf(x) == null && _library.PlaceOf(x) == null);
            return c != null ? (c, null) : (null, YtLibraryCourse);
        }
        return (_ytDest, null);
    }

    /// <summary>فيديوهات من النتائج (أو بعض فيديوهات قائمة) ← الوجهة. playlistTitle: محاضرة جديدة باسم القائمة.</summary>
    private void YtAddVideos(List<string> urls, string? playlistTitle = null, string? playlistUrl = null, bool download = false)
    {
        var entries = new List<OnlineEntry>();
        foreach (string u in urls)
        {
            var hit = _ytHits.FirstOrDefault(h => h.Url == u);
            var pe = _ytPlList?.Entries.FirstOrDefault(e => e.Url == u);
            if (hit is { IsPlaylist: true }) continue;
            entries.Add(pe ?? (hit != null ? new OnlineEntry(hit.Url, hit.Title, hit.DurationMs) : new OnlineEntry(u, u, 0)));
        }
        YtAddEntries(entries, playlistTitle, playlistUrl, download);
    }

    private async Task YtAddPlaylistAsync(string url, List<string>? subset, bool download = false)
    {
        if (!MediaFiles.IsUrl(url) || _ytBusyAdding) return;
        var list = _ytPl?.Url == url ? _ytPlList : null;
        if (list == null)
        {
            if (YtDlp.SmokeListing == null && !await EnsureYtDlpAsync()) return;
            _ytBusyAdding = true;
            PushYt(toast: "جارٍ جلب فيديوهات القائمة…");
            try { list = await YtWithUpdateAsync(() => YtDlp.ListAsync(url, true, CancellationToken.None)); }
            catch (Exception ex)
            {
                Log.Error("yt add playlist " + url, ex);
                PushYt(toast: "تعذّرت إضافة القائمة: " + YtDlp.Explain(ex.Message).Message, err: true);
                return;
            }
            finally { _ytBusyAdding = false; }
            if (IsDisposed) return;
        }
        string title = list.Title ?? _ytHits.FirstOrDefault(h => h.Url == url)?.Title ?? "قائمة تشغيل";
        var entries = subset == null ? list.Entries : list.Entries.Where(e => subset.Contains(e.Url)).ToList();
        if (subset == null) YtAddEntries(entries, title, url, download);   // القائمة كلها: مربوطة برابطها فيجلب «تحديث» الجديد
        else YtAddEntries(entries, title, null, download);
    }

    /// <summary>القلب: ينشئ المكان (بقواعد «إضافة رابط») ويضيف ما ليس فيه، ثم يبلّغ الصفحة.</summary>
    internal void YtAddEntries(List<OnlineEntry> entries, string? playlistTitle, string? playlistUrl, bool download = false)
    {
        if (entries.Count == 0 || !EnsureOwnLibrary()) return;
        if (download)
        {
            // «أضف ونزّل»: الإضافة أولًا (أو الموجود في المكتبة كما هو)، ثم تنزيل فيديوهاتها إلى المكتبة
            YtAddEntries(entries, playlistTitle, playlistUrl);
            YtDownloadEntries(entries, playlistTitle);
            return;
        }
        // وجهة حُذفت بعد اختيارها: المحدد في الشجرة، وإلا المكتبة
        if (_ytDest != null && NormalizeDest(_ytDest) == null) { _ytDest = NormalizeDest(_tree.SelectedNode?.Tag); _ytDestNewCourse = false; }

        // كلها في المكتبة بالفعل (النتائج تعلّمها «موجود»): لا مكان يُنشأ فارغًا
        var index = YtLibraryIndex();
        if (entries.All(e => Moodle.YouTubeIdIn(e.Url) is { } id && index.ContainsKey(id))) { PushYt(toast: "موجود في المكتبة بالفعل"); return; }

        Checkpoint("إضافة من يوتيوب");
        var (tag, newName) = YtTargetTag(playlistTitle != null);
        var st = new UrlTarget(this, tag, newName);
        var listing = new OnlineListing(playlistTitle, playlistTitle != null, entries);
        var (course, group) = st.Place(listing, playlistUrl);

        var have = new HashSet<string>(group.Videos.Select(v => Moodle.YouTubeIdIn(v.Path) ?? v.Path), StringComparer.Ordinal);
        var added = new List<VideoItem>();
        foreach (var e in entries)
        {
            if (!have.Add(Moodle.YouTubeIdIn(e.Url) ?? e.Url)) continue;
            var v = VideoItem.FromUrl(e);
            group.Videos.Add(v);
            added.Add(v);
        }

        RememberYtDest();
        if (added.Count == 0)
        {
            RebuildTree();
            PushYt(toast: "موجود في المكتبة بالفعل");
            return;
        }
        group.Expanded = true;
        course.Expanded = true;
        MarkDirty();
        _ytQuietSelect = true;
        try { RebuildTree(); }
        finally { _ytQuietSelect = false; }
        string where = playlistTitle != null || group.Name is UrlTarget.SinglesLecture ? course.Name : $"{course.Name} › {group.Name}";
        string toast = added.Count == 1 ? $"✓ أُضيف «{added[0].Title}» إلى {where}" : $"✓ أُضيف {added.Count} فيديو إلى {where}";
        ShowStatus(toast, 4);
        Log.Info($"yt add: {added.Count} video(s) → {course.Id}/{group.Id}");
        PushYt(toast: toast, added: entries.Select(e => e.Url));
    }

    /// <summary>للفحص: بدل شاشة التنزيل (الرابط أو فيديوهات المكتبة).</summary>
    internal Action<string?, List<VideoItem>?>? YtDownloadSeamForTest;

    /// <summary>
    /// فيديوهات هذه النتائج في المكتبة ← شاشة التنزيل المعتادة بها (كما من قائمة المحاضرة): تُنزَّل إلى المكتبة
    /// فتعمل دون إنترنت، وما نُزّل من قبل لا يُعاد.
    /// </summary>
    private void YtDownloadEntries(List<OnlineEntry> entries, string? playlistTitle)
    {
        var index = YtLibraryIndex();
        var vids = entries.Select(e => Moodle.YouTubeIdIn(e.Url) is { } id && index.TryGetValue(id, out var v) ? v : null)
            .OfType<VideoItem>().Distinct().ToList();
        if (vids.Count == 0) return;
        var todo = vids.Where(v => v.IsDownloadable && !IsDownloaded(v)).ToList();
        if (todo.Count == 0) { PushYt(toast: vids.Count == 1 ? "منزّل على جهازك بالفعل ✓" : "كلها منزّلة على جهازك بالفعل ✓"); return; }
        if (YtDownloadSeamForTest != null) { YtDownloadSeamForTest(null, todo); return; }
        DownloadFromLibrary(todo, playlistTitle ?? (todo.Count == 1 ? todo[0].Title : _library.FindCourseOf(todo[0])?.Name ?? "يوتيوب"));
    }
}
