using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// فحوص «بحث في يوتيوب» (YS-01..YS-10): مرشّحات يوتيوب، قراءة النتائج، الشاشة والصفحة، الإضافة إلى كل نوع مكان
/// بلا تكرار، القائمة كلها مربوطة برابطها، بلا إنترنت، والاختفاء عند فتح شاشة أخرى. بلا شبكة: نتائج جاهزة.
/// </summary>
internal sealed partial class MainForm
{
    private void RunYtSearchChecks(Action<string, string, Func<string?>> A)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(15); } return cond(); }

        const string sample = """
            {"_type":"playlist","id":"linq","entries":[
             {"_type":"url","ie_key":"Youtube","id":"aaaaaaaaaa1","url":"https://www.youtube.com/watch?v=aaaaaaaaaa1","title":"شرح LINQ بالتفصيل","duration":2538.0,"channel":"قناة برمجة","view_count":120000,"timestamp":1733000000},
             {"_type":"url","ie_key":"Youtube","id":"bbbbbbbbbb2","url":"https://www.youtube.com/shorts/bbbbbbbbbb2","title":"LINQ في دقيقة","duration":59},
             {"_type":"url","ie_key":"YoutubeTab","id":"PLlinq","url":"https://www.youtube.com/playlist?list=PLlinq","title":"كورس LINQ كامل","thumbnails":[{"url":"https://i.ytimg.com/a.jpg"},{"url":"https://i.ytimg.com/b.jpg"}]},
             {"_type":"url","ie_key":"YoutubeTab","id":"UCabc","url":"https://www.youtube.com/channel/UCabc","title":"قناة"},
             {"_type":"url","ie_key":"Youtube","id":"ccccccccccc","url":"https://www.youtube.com/watch?v=ccccccccccc","title":"بث قادم","live_status":"is_upcoming"},
             null]}
            """;

        A("YS-01", "البحث في يوتيوب: مرشّحات الموقع (النوع والترتيب والمدة)، وقراءة النتائج بلا قنوات ولا بث قادم، ونصوص المشاهدات والتاريخ والمدة", () =>
        {
            if (YtDlp.SearchFilter(false, YtDlp.SearchSort.Relevance, YtDlp.SearchDuration.Any) != "EgIQAQ==") return "فيديوهات";
            if (YtDlp.SearchFilter(true, YtDlp.SearchSort.Relevance, YtDlp.SearchDuration.Long) != "EgIQAw==") return "قوائم (المدة لا تخصّها)";
            if (YtDlp.SearchFilter(false, YtDlp.SearchSort.Date, YtDlp.SearchDuration.Any) != "CAISAhAB") return "الأحدث";
            if (YtDlp.SearchFilter(false, YtDlp.SearchSort.Relevance, YtDlp.SearchDuration.Long) != "EgQQARgC") return "أكثر من 20 دقيقة";
            string url = YtDlp.SearchUrl("شرح LINQ & C#", false, YtDlp.SearchSort.Relevance, YtDlp.SearchDuration.Any);
            if (!url.StartsWith("https://www.youtube.com/results?search_query=", StringComparison.Ordinal) || url.Contains(' ') || url.Contains("& ") || !url.EndsWith("&sp=EgIQAQ%3D%3D", StringComparison.Ordinal)) return "الرابط: " + url;
            var hits = YtDlp.ParseSearch(sample);
            if (hits.Count != 3) return "عدد النتائج: " + hits.Count;
            var h = hits[0];
            if (h.IsPlaylist || h.DurationMs != 2_538_000 || h.Views != 120000 || h.Channel != "قناة برمجة" || h.Uploaded == null || h.Thumb != "https://i.ytimg.com/vi/aaaaaaaaaa1/mqdefault.jpg") return "الفيديو الأول: " + h;
            if (!hits[1].Url.Contains("/shorts/", StringComparison.Ordinal)) return "المقطع القصير";
            if (!hits[2].IsPlaylist || hits[2].Thumb != "https://i.ytimg.com/b.jpg") return "القائمة: " + hits[2];
            if (YtDlp.ViewsText(120000) != "120 ألف مشاهدة" || YtDlp.ViewsText(1_100_000) != "1.1 مليون مشاهدة" || YtDlp.ViewsText(null) != "") return "المشاهدات";
            var now = new DateTime(2026, 12, 11, 0, 0, 0, DateTimeKind.Utc);
            if (YtDlp.AgoText(now.AddDays(-400), now) != "منذ سنة" || YtDlp.AgoText(now.AddDays(-240), now) != "منذ 8 أشهر" || YtDlp.AgoText(now.AddDays(-60), now) != "منذ شهرين") return "التاريخ";
            if (YtTotalText((9 * 60 + 12) * 60_000L) != "9 ساعات و12 دقيقة" || YtTotalText(60 * 60_000L) != "ساعة") return "المدة الكلية: " + YtTotalText((9 * 60 + 12) * 60_000L);
            if (!YtLooksOffline("ERROR: [youtube:search_url] Unable to download API page: <urlopen error [Errno 11001] getaddrinfo failed>")) return "رسالة بلا إنترنت";
            return null;
        });

        // مكتبة الفحص: موضوع فيه دورة فيها محاضرة
        var topic = new Topic { Name = "فحص بحث يوتيوب" };
        var course = new Course { Name = "C# Advanced — فحص", TopicId = topic.Id };
        var lec = new LectureGroup { Name = "المحاضرة 1" };
        course.Groups.Add(lec);
        var oldSearch = YtDlp.SmokeSearch;
        var oldListing = YtDlp.SmokeListing;
        var searched = new List<string>();
        Exception? fail = null;
        YtDlp.SmokeSearch = (u, first, last) =>
        {
            searched.Add($"{u}|{first}:{last}");
            if (fail != null) return Task.FromException<List<YtHit>>(fail);
            var all = YtDlp.ParseSearch(sample);
            return Task.FromResult(u.Contains("EgIQAw", StringComparison.Ordinal) ? all.Where(x => x.IsPlaylist).ToList() : all.Where(x => !x.IsPlaylist).ToList());
        };
        YtDlp.SmokeListing = u => Task.FromResult(new OnlineListing("كورس LINQ كامل", true, new List<OnlineEntry>
        {
            new("https://www.youtube.com/watch?v=ddddddddd01", "مقدمة ولماذا LINQ", 760_000),
            new("https://www.youtube.com/watch?v=ddddddddd02", "Query syntax و Method syntax", 1_265_000),
            new("https://www.youtube.com/watch?v=ddddddddd03", "Filtering و Projection", 1_102_000),
        }));
        var oldRecent = _settings.YtRecent.ToList();
        try
        {
            _library.Topics.Add(topic);
            _library.Courses.Add(course);
            RebuildTree();

            A("YS-02", "شاشة «بحث في يوتيوب» تفتح في مساحة العرض والوجهة دورة القائمة، والبحث يعرض النتائج في الصفحة", () =>
            {
                ShowYtSearch(course);
                if (!YtSearchShown) return "لم تظهر";
                if (!ReferenceEquals(_ytDest, course)) return "الوجهة ليست الدورة";
                if (!Until(() => _ytView!.PageReady, 20000)) return "الصفحة لم تجهز";
                OnYtMessage("""{"t":"search","q":"شرح LINQ","kind":"video","dur":"any","sort":"rel"}""");
                if (!Until(() => !_ytLoading && _ytHits.Count == 2, 5000)) return "النتائج: " + _ytHits.Count;
                if (searched.Count == 0 || !searched[^1].EndsWith("|1:20", StringComparison.Ordinal)) return "الصفحة الأولى: " + string.Join(",", searched);
                var t = _ytView!.RowCountAsync();
                if (!Until(() => t.IsCompleted, 5000) || t.Result != 2) return "صفوف الصفحة: " + (t.IsCompleted ? t.Result : -2);
                var txt = _ytView.TextAsync();
                if (!Until(() => txt.IsCompleted, 5000) || !txt.Result.Contains("شرح LINQ بالتفصيل") || !txt.Result.Contains("120 ألف مشاهدة") || !txt.Result.Contains(course.Name)) return "نص الصفحة: " + (txt.IsCompleted ? txt.Result[..Math.Min(200, txt.Result.Length)] : "");
                OnYtMessage("""{"t":"more"}""");
                if (!Until(() => !_ytLoading, 5000) || !searched[^1].EndsWith("|3:22", StringComparison.Ordinal) || _ytHits.Count != 2) return "تحميل المزيد: " + searched[^1] + " / " + _ytHits.Count;
                return null;
            });

            A("YS-03", "إضافة فيديو من النتائج إلى الدورة: يدخل محاضرة «الفيديوهات» بعنوانه ومدته، ولا يتكرر، ويظهر «موجود في مكتبتك»", () =>
            {
                _ytDest = course; _ytDestNewCourse = false;
                OnYtMessage("""{"t":"add","urls":["https://www.youtube.com/watch?v=aaaaaaaaaa1"]}""");
                var g = course.Groups.FirstOrDefault(x => x.Name == UrlTarget.SinglesLecture);
                if (g == null || g.Videos.Count != 1) return "لم تُنشأ «الفيديوهات» أو عدد الفيديوهات " + g?.Videos.Count;
                var v = g.Videos[0];
                if (v.Title != "شرح LINQ بالتفصيل" || v.DurationMs != 2_538_000 || !v.IsOnline) return "الفيديو: " + v.Title + " " + v.DurationMs;
                OnYtMessage("""{"t":"add","urls":["https://www.youtube.com/watch?v=aaaaaaaaaa1"]}""");
                if (g.Videos.Count != 1) return "تكرّر";
                if (!_ytView!.LastSentForTest.Contains("موجود في «" + course.Name + "»")) return "لا علامة «موجود»";
                v.DurationMs = 1000_000; v.LastPositionMs = 620_000;
                PushYt();
                if (!_ytView.LastSentForTest.Contains("شاهدت 62%")) return "نسبة المشاهدة";
                if (_settings.YtRecent.FirstOrDefault() != "c:" + course.Id) return "آخر الأماكن";
                return null;
            });

            A("YS-04", "«دورة جديدة باسم الفيديو» تُنشأ في موضوع الدورة، و«المكتبة» تجمع الفيديوهات في دورة «فيديوهات من يوتيوب» واحدة", () =>
            {
                _ytTreeDest = course;
                YtChooseDest("newcourse", null);
                if (!_ytDestNewCourse || !YtDestShort().Contains(topic.Name)) return "الوجهة: " + YtDestShort();
                OnYtMessage("""{"t":"add","urls":["https://www.youtube.com/shorts/bbbbbbbbbb2"]}""");
                var nc = _library.Courses.FirstOrDefault(c => c.Name == "LINQ في دقيقة");
                if (nc == null || _library.TopicOf(nc) != topic || nc.AllVideos.Count() != 1) return "الدورة الجديدة";
                _library.Courses.Remove(nc);

                YtChooseDest("sel", null);
                if (_ytDestNewCourse || !ReferenceEquals(_ytDest, course)) return "«المحدد» لم يرجع";
                _ytDest = null;
                foreach (string id in new[] { "eeeeeeeee01", "eeeeeeeee02" })
                    YtAddEntries(new List<OnlineEntry> { new("https://www.youtube.com/watch?v=" + id, "فيديو " + id, 1000) }, null, null);
                var lib = _library.Courses.Where(c => c.Name == YtLibraryCourse && _library.TopicOf(c) == null).ToList();
                try { return lib.Count == 1 && lib[0].AllVideos.Count() == 2 ? null : $"دورات المكتبة {lib.Count}، فيديوهاتها {lib.FirstOrDefault()?.AllVideos.Count()}"; }
                finally { foreach (var c in lib) _library.Courses.Remove(c); _ytDest = course; }
            });

            A("YS-05", "قائمة تشغيل: تُفتح بفيديوهاتها ومدتها، و«أضف القائمة كلها» محاضرة باسمها مربوطة برابطها، وبعضها محاضرة بلا ربط", () =>
            {
                OnYtMessage("""{"t":"search","q":"كورس LINQ","kind":"playlist","dur":"any","sort":"rel"}""");
                if (!Until(() => !_ytLoading && _ytHits.Count == 1 && _ytHits[0].IsPlaylist, 5000)) return "نتائج القوائم: " + _ytHits.Count;
                if (searched[^1].Contains("EgQ", StringComparison.Ordinal)) return "مرشّح المدة على القوائم";
                OnYtMessage("""{"t":"open","url":"https://www.youtube.com/playlist?list=PLlinq"}""");
                if (!Until(() => _ytPlList != null, 5000)) return "لم تُفتح";
                if (!_ytView!.LastSentForTest.Contains("\"view\":\"playlist\"") || !_ytView.LastSentForTest.Contains(YtTotalText(760_000 + 1_265_000 + 1_102_000))) return "عرض القائمة";
                OnYtMessage("""{"t":"addpl","url":"https://www.youtube.com/playlist?list=PLlinq","urls":["https://www.youtube.com/watch?v=ddddddddd02"]}""");
                if (!Until(() => course.Groups.Any(g => g.Name == "كورس LINQ كامل"), 3000)) return "بعضها لم يُضف";
                var part = course.Groups.First(g => g.Name == "كورس LINQ كامل");
                if (part.Videos.Count != 1 || part.SourceUrl != null) return "بعضها: " + part.Videos.Count + " ربط=" + part.SourceUrl;
                course.Groups.Remove(part);
                OnYtMessage("""{"t":"addpl","url":"https://www.youtube.com/playlist?list=PLlinq"}""");
                if (!Until(() => course.Groups.Any(g => g.Name == "كورس LINQ كامل"), 3000)) return "القائمة لم تُضف";
                var whole = course.Groups.First(g => g.Name == "كورس LINQ كامل");
                if (whole.Videos.Count != 3 || whole.SourceUrl != "https://www.youtube.com/playlist?list=PLlinq") return "القائمة: " + whole.Videos.Count + " ربط=" + whole.SourceUrl;
                OnYtMessage("""{"t":"back"}""");
                return _ytPl == null && _ytView.LastSentForTest.Contains("\"view\":\"results\"") ? null : "الرجوع إلى النتائج";
            });

            A("YS-06", "بلا إنترنت: الصفحة تقول «البحث يحتاج اتصالًا بالإنترنت» بدل رسالة الأداة", () =>
            {
                fail = new InvalidOperationException("ERROR: [youtube:search_url] Unable to download API page: <urlopen error [Errno 11001] getaddrinfo failed>");
                try
                {
                    OnYtMessage("""{"t":"search","q":"LINQ","kind":"video","dur":"any","sort":"rel"}""");
                    if (!Until(() => !_ytLoading, 5000) || !_ytOffline) return "لم تُعرف حالة بلا إنترنت";
                    string? text = null;
                    if (!Until(() => { var t = _ytView!.TextAsync(); Until(() => t.IsCompleted, 2000); text = t.IsCompleted ? t.Result : ""; return text.Contains("البحث يحتاج اتصالًا بالإنترنت"); }, 6000)) return "نص الصفحة: " + text;
                    return null;
                }
                finally { fail = null; }
            });

            A("YS-07", "المعاينة شاشة منبثقة بمشغّل مستقل: تعمل دون أن تمس المشغّل الرئيسي أو المكتبة، و«أضف إلى» فيها يضيف إلى وجهة البحث، و✕ و Esc يغلقانها ويحرران المشغّل", () =>
            {
                string? formats = SmokeTest.RepoPath(Path.Combine("tests", "formats"));
                if (formats == null) return "tests/formats غير موجود";
                string file = Path.Combine(formats, "h264-aac.mp4");
                YtPreviewForm.SmokeResolve = _ => Task.FromResult(new OnlineStream(file, null, null, null, 0));
                var got = new List<string?>();
                YtDownloadSeamForTest = (du, _) => got.Add(du);
                var (oldV, oldG) = (_currentVideo, _currentGroup);
                try
                {
                    _ytDest = course; _ytDestNewCourse = false;
                    const string u = "https://www.youtube.com/watch?v=ccccccccc07";
                    OnYtMessage("""{"t":"preview","url":"https://www.youtube.com/watch?v=ccccccccc07","title":"معاينة LINQ","ms":10000}""");
                    var f = _ytPreview;
                    if (f is not { Visible: true }) return "لم تظهر شاشة المعاينة";
                    if (f.Owner != this) return "ليست فوق البرنامج";
                    if (!Until(() => f.PlayingForTest, 15_000)) return "لم تعمل المعاينة: " + f.OverlayTextForTest;
                    // الصورة تظهر فعلًا على الشاشة (لا مساحة سوداء). «يعمل» قد يصل قبل رسم أول إطار على جهاز CI البطيء،
                    // والإيقاف المؤقت وقتها يُبقي المساحة سوداء: يُنتظر ظهور الصورة أثناء التشغيل (حتى 8 ثوانٍ) ثم يُوقف مؤقتًا
                    double light = 0;
                    Until(() => (light = f.VideoBrightnessForTest()) >= 12, 8000);
                    f.PausePreview();
                    Until(() => false, 900);
                    light = Math.Max(light, f.VideoBrightnessForTest());
                    if (light < 12) return $"الصورة سوداء على الشاشة (إضاءة {light:0.0})";
                    if (f.VolumeForTest <= 0) return "الصوت صفر";
                    if (_currentVideo != oldV || _tempItems.Any(x => x.Path == u)) return "مسّت المشغّل الرئيسي";
                    if (_library.AllVideos.Any(x => x.Path == u)) return "أُضيفت إلى المكتبة وحدها";
                    if (!f.AddTextForTest.Contains("إلى: " + course.Name) || !f.AddTextForTest.StartsWith("＋")) return "زر الإضافة: " + f.AddTextForTest;
                    Until(() => false, 700);
                    SaveSmokeShot(f, "ytsearch-preview");
                    // نزّله: شاشة التنزيل بالرابط، والمعاينة تقف
                    var dl = typeof(YtPreviewForm).GetField("_dl", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(f) as PillButton;
                    dl!.PerformClick();
                    if (got.Count != 1 || got[0] != u) return "«نزّله» لم يفتح التنزيل بالرابط";
                    // أضف
                    var add = typeof(YtPreviewForm).GetField("_add", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(f) as PillButton;
                    add!.PerformClick();
                    if (!course.Groups.SelectMany(g => g.Videos).Any(x => x.Path == u)) return "«أضف» لم يضفه إلى الدورة";
                    if (!f.AddTextForTest.Contains("في مكتبتك")) return "بعد الإضافة: " + f.AddTextForTest;
                    // Esc يغلق ويحرر
                    var mp = f.PlayerForTest;
                    f.Activate();
                    var key = typeof(YtPreviewForm).GetMethod("ProcessCmdKey", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                    var m = new Message();
                    key.Invoke(f, new object[] { m, Keys.Escape });
                    if (!Until(() => f.IsDisposed, 10_000)) return "Esc لم يغلقها";
                    if (_ytPreview != null) return "بقيت مرجعًا بعد الإغلاق";
                    // فتحها ثانية ثم إغلاق البحث كله يغلقها
                    OnYtMessage("""{"t":"preview","url":"https://www.youtube.com/watch?v=ccccccccc07","title":"معاينة LINQ","ms":10000}""");
                    var f2 = _ytPreview;
                    if (f2 == null || f2 == f) return "لم تُفتح ثانية";
                    if (!f2.AddTextForTest.Contains("في مكتبتك")) return "الموجود في المكتبة: " + f2.AddTextForTest;
                    f2.Close();
                    if (!Until(() => f2.IsDisposed, 10_000)) return "✕ لم يغلقها";
                    return null;
                }
                finally
                {
                    YtPreviewForm.SmokeResolve = null; YtDownloadSeamForTest = null;
                    _ytPreview?.Close();
                    Until(() => _ytPreview == null, 5000);
                    foreach (var g in course.Groups) g.Videos.RemoveAll(x => x.Path == "https://www.youtube.com/watch?v=ccccccccc07");
                }
            });

            A("YS-08", "الشاشة تختفي عند فتح «عبادتي» وتعود عناصر التحكم كما كانت، وتعود بحالتها عند فتحها ثانية", () =>
            {
                bool chrome = _ytChromeWas;
                ShowIbada("quran");
                if (YtSearchShown) return "بقيت ظاهرة فوق «عبادتي»";
                if (ControlChromeVisible) return "عناصر التحكم ظاهرة فوق «عبادتي»";
                HideIbadaView();
                if (ControlChromeVisible != chrome) return "عناصر التحكم لم تعد كما كانت";
                ShowYtSearch();
                if (!YtSearchShown || _ytQuery != "LINQ") return "لم تعد بحالتها";
                HideYtSearchView();
                return ControlChromeVisible == chrome ? null : "عناصر التحكم بعد الإخفاء";
            });

            A("YS-09", "تبويب «🔎 يوتيوب» بزر ✕ وزر في شريط القوائم وأمر في «المكتبة»، والإغلاق يمسح النتائج ويغلق المتصفح (خاص بلا ذاكرة على القرص) ويحذف الصفحة", () =>
            {
                if (_ytQuick is not { Available: true } q || !q.Text!.Contains("يوتيوب")) return "لا زر «يوتيوب» في شريط القوائم";
                var lib = _menu.Items.OfType<ToolStripMenuItem>().First(i => i.Text == "المكتبة");
                static IEnumerable<ToolStripMenuItem> Flat(ToolStripItemCollection c) =>
                    c.OfType<ToolStripMenuItem>().SelectMany(i => new[] { i }.Concat(Flat(i.DropDownItems)));
                if (!Flat(lib.DropDownItems).Any(i => i.Text!.Contains("بحث في يوتيوب") && i.ShortcutKeyDisplayString == "Ctrl+Shift+Y")) return "لا أمر «بحث في يوتيوب» في «المكتبة»";
                q.PerformClick();
                if (!YtSearchShown || _tabStrip is not { } ts) return "الزر لم يفتح البحث";
                if (ts.YtRectForTest.IsEmpty || ts.YtCloseRectForTest.IsEmpty || !ts.YtActive) return "لا تبويب نشط بزر إغلاق";
                var view = _ytView!;
                if (!Until(() => view.PageReady, 45_000)) return "الصفحة لم تجهز";
                if (!view.InPrivateForTest) return "المتصفح ليس خاصًا (ذاكرته تبقى على القرص)";
                Until(() => false, 800);
                SaveSmokeShot(this, "ytsearch-tab");
                // تبويب فيديو يُفتح: البحث يختفي ويبقى تبويبه غير نشط
                ShowIbada("quran");
                if (YtSearchShown || ts.YtRectForTest.IsEmpty || ts.YtActive) return "بعد «عبادتي»: التبويب اختفى أو بقي نشطًا";
                Until(() => false, 500);
                SaveSmokeShot(this, "ytsearch-tab-behind");
                HideIbadaView();
                // نقرة على التبويب تعيده بحالته
                var r = ts.YtRectForTest;
                var up = typeof(Control).GetMethod("OnMouseUp", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                up.Invoke(ts, new object[] { new MouseEventArgs(MouseButtons.Left, 1, r.Right - 10, r.Top + r.Height / 2, 0) });
                if (!YtSearchShown || _ytQuery != "LINQ" || _ytView != view) return "النقر على التبويب لم يعده بحالته";
                // ✕
                var x = ts.YtCloseRectForTest;
                up.Invoke(ts, new object[] { new MouseEventArgs(MouseButtons.Left, 1, x.Left + x.Width / 2, x.Top + x.Height / 2, 0) });
                if (YtSearchShown || _ytView != null || !view.IsDisposed) return "✕ لم يغلق المتصفح";
                if (!ts.YtRectForTest.IsEmpty) return "بقي التبويب بعد ✕";
                Until(() => false, 300);
                SaveSmokeShot(this, "ytsearch-closed");
                if (_ytHits.Count > 0 || _ytQuery != "" || _ytPl != null || _ytPlList != null) return "بقيت النتائج في الذاكرة";
                if (!Until(() => !Directory.Exists(YtSearchView.PageDir), 4000)) return "بقي مجلد الصفحة";
                // يُفتح ثانية نظيفًا
                ShowYtSearch();
                if (!YtSearchShown || _ytView == null || _ytView == view || _ytQuery != "") return "الفتح بعد الإغلاق ليس نظيفًا";
                if (!Until(() => _ytView!.PageReady, 45_000)) return "الصفحة لم تجهز بعد الإغلاق";
                CloseYtSearch();
                return _ytOpen ? "بقي مفتوحًا" : null;
            });

            A("YS-10", "«أضف ▾» في النتيجة فيها التنزيل: «أضف ونزّل» يضيف إلى «إلى» ثم يفتح التنزيل بفيديو المكتبة، و«نزّل فقط» يفتحه بالرابط دون إضافة", () =>
            {
                var got = new List<(string? Url, List<VideoItem>? Vids)>();
                YtDownloadSeamForTest = (u, vs) => got.Add((u, vs));
                try
                {
                    ShowYtSearch(course);
                    _ytDest = course; _ytDestNewCourse = false;
                    var view = _ytView!;
                    if (!Until(() => view.PageReady, 45_000)) return "الصفحة لم تجهز";
                    OnYtMessage("""{"t":"search","q":"LINQ","kind":"video","dur":"any","sort":"rel"}""");
                    if (!Until(() => !_ytLoading && _ytHits.Count == 2, 5000)) return "النتائج: " + _ytHits.Count;
                    // القائمة نفسها في الصفحة
                    var mt = view.EvalForTestAsync("rowMenu(document.querySelector('.it'), { kind:'video', url:'https://www.youtube.com/watch?v=bbbbbbbbbb2' }); document.getElementById('menu').innerText");
                    if (!Until(() => mt.IsCompleted, 5000) || !mt.Result.Contains("أضف إلى «") || !mt.Result.Contains("ونزّله") || !mt.Result.Contains("نزّله فقط")) return "قائمة «أضف»: " + (mt.IsCompleted ? mt.Result : "");
                    Until(() => false, 400);
                    SaveSmokeShot(this, "ytsearch-add-download-menu");
                    var cl = view.EvalForTestAsync("closeMenu(); 'ok'");
                    Until(() => cl.IsCompleted, 3000);

                    // أضف ونزّل: فيديو ليس في المكتبة يُضاف إلى الدورة ثم يُنزَّل
                    foreach (var c in _library.Courses) foreach (var gg in c.Groups) gg.Videos.RemoveAll(v => Moodle.YouTubeIdIn(v.Path) == "bbbbbbbbbb2");
                    OnYtMessage("""{"t":"add","urls":["https://www.youtube.com/watch?v=bbbbbbbbbb2"],"dl":true}""");
                    var inCourse = course.Groups.SelectMany(x => x.Videos).FirstOrDefault(v => Moodle.YouTubeIdIn(v.Path) == "bbbbbbbbbb2");
                    if (inCourse == null) return "لم يُضف إلى الدورة";
                    if (got.Count != 1 || got[0].Url != null || got[0].Vids is not { Count: 1 } vs || vs[0] != inCourse) return "التنزيل لم يُفتح بفيديو المكتبة";
                    // موجود من قبل: لا يتكرر في المكتبة، والتنزيل يُفتح ثانية
                    OnYtMessage("""{"t":"add","urls":["https://www.youtube.com/watch?v=bbbbbbbbbb2"],"dl":true}""");
                    if (course.Groups.SelectMany(x => x.Videos).Count(v => Moodle.YouTubeIdIn(v.Path) == "bbbbbbbbbb2") != 1) return "تكرّر في المكتبة";
                    if (got.Count != 2) return "الموجود لم يُنزَّل";
                    // نزّل فقط: الرابط وحده، والمكتبة لا تتغير
                    int before = _library.AllVideos.Count();
                    OnYtMessage("""{"t":"dlonly","url":"https://www.youtube.com/playlist?list=PLlinq"}""");
                    if (got.Count != 3 || got[2].Url != "https://www.youtube.com/playlist?list=PLlinq" || got[2].Vids != null) return "«نزّل فقط» لم يفتح التنزيل بالرابط";
                    if (_library.AllVideos.Count() != before) return "«نزّل فقط» غيّر المكتبة";
                    // قائمة كاملة: تُضاف محاضرة ثم تُنزَّل فيديوهاتها
                    OnYtMessage("""{"t":"addpl","url":"https://www.youtube.com/playlist?list=PLlinq","dl":true}""");
                    if (!Until(() => got.Count == 4, 5000)) return "القائمة لم تُنزَّل";
                    if (got[3].Vids is not { Count: 3 } pv || pv.Any(v => _library.FindGroupOf(v) == null)) return "فيديوهات القائمة: " + got[3].Vids?.Count;
                    return null;
                }
                finally { YtDownloadSeamForTest = null; if (_ytOpen) CloseYtSearch(); }
            });
        }
        finally
        {
            YtDlp.SmokeSearch = oldSearch;
            YtDlp.SmokeListing = oldListing;
            if (_ytOpen) CloseYtSearch();
            _settings.YtRecent.Clear(); _settings.YtRecent.AddRange(oldRecent);
            _library.Courses.Remove(course);
            _library.Courses.RemoveAll(c => c.TopicId == topic.Id);
            _library.Topics.Remove(topic);
            _ytDest = null; _ytTreeDest = null; _ytDestChosen = false;
            RebuildTree();
        }
    }
}
