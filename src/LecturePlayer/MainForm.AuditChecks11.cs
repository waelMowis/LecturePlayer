using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LecturePlayer.Data;
using LecturePlayer.UI;
using LibVLCSharp.Shared;

namespace LecturePlayer;

/// <summary>
/// فحوص الجولة الرابعة من التدقيق (قراءة الكود سطرًا سطرًا): كل فحص يعيد إنتاج ملاحظة مسجّلة بمعرّفها (N-xx / S-x)
/// على الكود قبل إصلاحه، ثم يبقى فحص تراجع بعد الإصلاح. المعرّفات في Audit/17-Bugs-Register.md.
/// </summary>
internal sealed partial class MainForm
{
    private void RunAuditRound4Checks(Action<string, string, Func<string?>> A, string dir, string libPath, Func<Func<Task>, bool> RunTask)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(20); } return cond(); }
        string wdir = Path.Combine(dir, "r4"); Directory.CreateDirectory(wdir);
        var oldInput = Dialogs.SmokeInput;
        var oldAnswer = Dialogs.SmokeAnswer;
        var oldAsk = SmokeAskText;
        // حالة الواجهة ومحتوى المكتبة قبل هذه الفحوص: تعودان بعدها كما كانتا (الفحوص التالية تبدأ من لوحة الدورات)
        bool oldShelf = _shelfMode, oldLessons = _lessonsMode, oldCollapsed = _split.Panel2Collapsed;
        var keepBooks = _library.Books.Select(x => x.Id).ToHashSet(); var keepShelves = _library.Shelves.Select(x => x.Id).ToHashSet();
        var keepSessions = _library.Sessions.Select(x => x.Id).ToHashSet(); var keepClasses = _library.Classes.Select(x => x.Id).ToHashSet();
        var keepTopics = _library.Topics.Select(x => x.Id).ToHashSet(); var keepCourses = _library.Courses.Select(x => x.Id).ToHashSet();

        // دورة خاصة بهذه الفحوص (لا تعتمد على ما تركته الفحوص السابقة)
        var course = new Course { Id = "r4c", Name = "دورة الجولة الرابعة" };
        var grp = new LectureGroup { Id = "r4g", Name = "محاضرة الجولة الرابعة" };
        for (int i = 1; i <= 3; i++) grp.Videos.Add(new VideoItem { Path = Path.Combine(wdir, $"v{i}.mp4"), Title = "فيديو " + i, DurationMs = 60_000 });
        course.Groups.Add(grp);
        _library.Courses.Add(course);
        RebuildTree();

        try
        {
            RunRound4DataChecks(A, wdir);
            RunRound4UiChecks(A, wdir);
            RunRound4FlowChecks(A, wdir, libPath, RunTask);
            RunRound4ReviewChecks(A, wdir, libPath, RunTask);
        }
        finally
        {
            Dialogs.SmokeInput = oldInput;
            Dialogs.SmokeAnswer = oldAnswer;
            SmokeAskText = oldAsk;
            try { StopPlaybackCore(clearCurrent: true); CloseAllTabs(); } catch { }
            _library.Courses.RemoveAll(c => !keepCourses.Contains(c.Id));
            _library.Books.RemoveAll(x => !keepBooks.Contains(x.Id)); _library.Shelves.RemoveAll(x => !keepShelves.Contains(x.Id));
            _library.Sessions.RemoveAll(x => !keepSessions.Contains(x.Id)); _library.Classes.RemoveAll(x => !keepClasses.Contains(x.Id));
            _library.Topics.RemoveAll(x => !keepTopics.Contains(x.Id));
            _undo.Clear(); _deletedKeys.Clear(); _library.Deleted.Clear(); _library.Kept.Clear();
            try
            {
                if (!IsLessonLibrary)
                {
                    if (oldLessons) { if (!_lessonsMode) ShowLessonsView(); }
                    else if (_lessonsMode || _shelfMode != oldShelf) ShowShelf(oldShelf);
                }
                if (_split.Panel2Collapsed != oldCollapsed && !_fullscreen) ToggleSidePanel();
            }
            catch (Exception ex) { Console.WriteLine("AUDIT note round4-restore: " + ex.Message); }
            RebuildTree();
            _dirty = true; TrySaveLibrary(out _);
        }
    }

    // =====================================================================
    //  بيانات بحتة (بلا واجهة)
    // =====================================================================
    private void RunRound4DataChecks(Action<string, string, Func<string?>> A, string wdir)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(20); } return cond(); }
        // ---------- إصلاحات الجولات السابقة التي لم يكن لها فحص يفشل من غيرها ----------
        A("B-210", "خطوة من خطوات ما قبل الإغلاق ترمي استثناءً: لا تمنع ما بعدها (حفظ المكتبة والإغلاق)", () =>
        {
            bool second = false;
            try
            {
                CloseStep("فحص التدقيق", () => throw new InvalidOperationException("عطل مقصود في خطوة الإغلاق"));
                CloseStep("فحص التدقيق 2", () => second = true);
            }
            catch (Exception ex) { return "الاستثناء خرج من الخطوة: " + ex.Message; }
            return second ? null : "الخطوة التالية لم تُنفَّذ";
        });

        A("B-903", "أداة النظام (ipconfig) تُستدعى بمسارها الكامل من مجلد النظام، لا باسمها", () =>
        {
            string p = FocusBlocker.IpconfigPath;
            return Path.IsPathRooted(p) && string.Equals(Path.GetDirectoryName(p), Environment.SystemDirectory, StringComparison.OrdinalIgnoreCase) && File.Exists(p) ? null : "المسار: " + p;
        });

        A("B-905", "مكتبة محرر المعادلات المرفقة بإصدار مصحَّح (0.110.0 فما فوق)", () =>
        {
            string f = Path.Combine(ReaderPane.ReaderDir, "lib", "sci", "mathlive", "mathlive.esm.js");
            if (!File.Exists(f)) return "الملف غير موجود";
            string head;
            using (var r = new StreamReader(f)) { var buf = new char[200]; int n = r.Read(buf, 0, buf.Length); head = new string(buf, 0, n); }
            var m = System.Text.RegularExpressions.Regex.Match(head, @"MathLive (\d+)\.(\d+)\.(\d+)");
            if (!m.Success) return "رقم الإصدار غير موجود في أول الملف";
            var v = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
            return v >= new Version(0, 110, 0) ? null : "الإصدار المرفق " + v;
        });

        A("N-45", "روابط التشغيل العائدة من أداة يوتيوب: مخططات غير بث الشبكة (smb / file / مسار UNC) لا تصل إلى المشغّل", () =>
        {
            var bad = new List<string>();
            foreach (string u in new[] { "smb://10.0.0.9/share/v.mp4", "file:///C:/Windows/win.ini", @"\\10.0.0.9\share\v.mp4" })
            {
                try
                {
                    var s = YtDlp.ParseStream("{\"url\":" + JsonSerializer.Serialize(u) + ",\"vcodec\":\"h264\"}");
                    if (!M3u.IsAllowedUrl(s.VideoUrl)) bad.Add("url=" + s.VideoUrl);
                }
                catch (InvalidOperationException) { }
            }
            try
            {
                var s = YtDlp.ParseStream("{\"requested_formats\":[{\"url\":\"https://ok.example/v\",\"vcodec\":\"h264\"},{\"url\":\"smb://10.0.0.9/a\",\"vcodec\":\"none\"}],\"manifest_url\":\"file:///C:/x.m3u8\"}");
                if (s.AudioUrl != null && !M3u.IsAllowedUrl(s.AudioUrl)) bad.Add("audio=" + s.AudioUrl);
                if (s.ManifestUrl != null && !M3u.IsAllowedUrl(s.ManifestUrl)) bad.Add("manifest=" + s.ManifestUrl);
                if (s.Parts != null && s.Parts.Any(p => !M3u.IsAllowedUrl(p.Url))) bad.Add("part");
            }
            catch (InvalidOperationException) { }
            var ok = YtDlp.ParseStream("{\"url\":\"https://ok.example/v.m3u8\",\"vcodec\":\"h264\"}");
            if (ok.VideoUrl != "https://ok.example/v.m3u8") bad.Add("الرابط السليم تغيّر");
            var l = YtDlp.ParseListing("{\"webpage_url\":\"file:///C:/Windows/win.ini\",\"title\":\"x\"}", "https://example.com/watch?v=1");
            if (!MediaFiles.IsUrl(l.Entries[0].Url)) bad.Add("listing=" + l.Entries[0].Url);
            return bad.Count == 0 ? null : string.Join(" | ", bad);
        });

        A("N-46", "رمز دخول Moodle لا يُضاف إلا لروابط الموقع نفسه (لا لموقع يبدأ اسمه باسمه)", () =>
        {
            var acc = new MoodleAccount { Site = "https://moodle.example.edu" };
            acc.Token = "TKN-SECRET-123";
            _settings.MoodleAccounts.Add(acc);
            try
            {
                var bad = new List<string>();
                foreach (string u in new[]
                {
                    "https://moodle.example.edu.evil.test/pluginfile.php/1/mod_resource/content/1/x.pdf",
                    "https://moodle.example.edu@evil.test/pluginfile.php/1/x.pdf",
                    "https://moodle.example.education/pluginfile.php/1/x.pdf",
                    "http://moodle.example.edu/pluginfile.php/1/x.pdf",
                })
                    if (AuthorizedUrl(u).Contains("TKN-SECRET-123")) bad.Add(u);
                string own = AuthorizedUrl("https://moodle.example.edu/pluginfile.php/1/mod_resource/content/1/x.pdf");
                if (!own.Contains("token=TKN-SECRET-123") || !own.Contains("/webservice/pluginfile.php/")) bad.Add("رابط الموقع نفسه بلا رمز: " + own);
                return bad.Count == 0 ? null : "الرمز أُضيف إلى: " + string.Join(" | ", bad);
            }
            finally { _settings.MoodleAccounts.Remove(acc); }
        });

        A("N-23", "نص طويل إلى نوشن: التقطيع لا يشطر رمزًا من حرفين (إيموجي)", () =>
        {
            string text = new string('a', 1899) + "😀" + new string('b', 50);
            var arr = NotionClient.Rich(text);
            var sb = new StringBuilder();
            foreach (var item in arr)
            {
                string part = item!["text"]!["content"]!.GetValue<string>();
                if (part.Length > 0 && (char.IsHighSurrogate(part[^1]) || char.IsLowSurrogate(part[0]))) return "قطعة تبدأ أو تنتهي بنصف رمز";
                if (part.Length > 2000) return "قطعة أطول من حد نوشن: " + part.Length;
                sb.Append(part);
            }
            return sb.ToString() == text ? null : "النص تغيّر بعد التقطيع";
        });

        A("N-26", "البحث في النصوص المفرَّغة لا يتجمّد مع آلاف المقاطع", () =>
        {
            var idx = new TranscriptIndex();
            var v = new VideoItem { Path = @"C:\x\t.mp4", Title = "t" };
            var t = new Transcript();
            for (int i = 0; i < 20_000; i++) t.Cues.Add(new Cue(i * 1000L, i * 1000L + 900, $"شرح المتغيرات والدوال في المقطع رقم {i} مع كلمة مفتاح"));
            idx.Add(v, t, chunkChars: 10);
            if (idx.ChunkCount < 15_000) return "عدد المقاطع أقل من المتوقع: " + idx.ChunkCount;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var hits = idx.Search("مفتاح");
            var top = idx.Retrieve("ما هي المتغيرات والدوال؟");
            sw.Stop();
            Console.WriteLine($"AUDIT note N-26: {idx.ChunkCount} مقطعًا — بحث + استرجاع في {sw.ElapsedMilliseconds} م.ث");
            if (hits.Count == 0 || top.Count == 0) return "لا نتائج";
            return sw.ElapsedMilliseconds < 3000 ? null : $"استغرق {sw.ElapsedMilliseconds} م.ث";
        });

        A("N-38", "عناوين الفصول من ملاحظة متعددة الأسطر: لا يبقى فيها محرف رجوع السطر", () =>
        {
            var v = new VideoItem { Path = @"C:\x\c.mp4", Title = "c" };
            v.Bookmarks.Add(new Bookmark { TimeMs = 5000, Note = "السطر الأول\r\nالسطر الثاني=قيمة" });
            var ch = ChaptersOf(v);
            return ch.Any(c => c.Title.Contains('\r') || c.Title.Contains('\n')) ? "في العنوان محرف سطر جديد" : null;
        });

        A("N-39", "نسخة «للمشاركة» من موضوع: بلا معرّفات نوشن ولا خطة المحاضرات", () =>
        {
            var lib = new CourseLibrary();
            var t = new Topic { Name = "موضوع", Notion = new NotionTopicLink { PageId = "tp", CoursesDbId = "cdb", CoursesDsId = "cds" } };
            var c = new Course { Name = "دورة", TopicId = t.Id, NotionPageId = "cp", NotionDsId = "cds", NotionLecturesDbId = "ldb", NotionLecturesDsId = "lds" };
            var g = new LectureGroup { Name = "محاضرة", NotionPageId = "gp", NotionDsId = "lds", NotionNotesBlockId = "nb", Plan = new LecturePlan { Date = DateTime.Today, Attendance = "حضرت", Task = true } };
            g.Videos.Add(new VideoItem { Path = "https://www.youtube.com/watch?v=abc", Title = "v", NotionBlockId = "vb" });
            c.Groups.Add(g); lib.Topics.Add(t); lib.Courses.Add(c);
            var x = BuildExport(lib, t, new ExportOptions(WithProgress: false, OnlineOnly: false));
            var left = new List<string>();
            if (x.Topics.Any(z => z.Notion != null)) left.Add("ربط الموضوع");
            if (x.Courses.Any(z => z.NotionPageId != null || z.NotionDsId != null || z.NotionLecturesDbId != null || z.NotionLecturesDsId != null)) left.Add("صف الدورة");
            if (x.AllGroups.Any(z => z.NotionPageId != null || z.NotionDsId != null || z.NotionNotesBlockId != null)) left.Add("صف المحاضرة");
            if (x.AllVideos.Any(z => z.NotionBlockId != null)) left.Add("مربع الفيديو");
            if (x.AllGroups.Any(z => z.Plan != null)) left.Add("خطة المحاضرة");
            // النسخة «بتقدّمي» (نقل إلى جهازي الآخر) تحتفظ بها كما هي
            var y = BuildExport(lib, t, new ExportOptions(WithProgress: true, OnlineOnly: false));
            if (y.Courses[0].NotionPageId != "cp" || y.AllGroups.First().Plan == null) left.Add("النسخة الكاملة فقدت بياناتها");
            return left.Count == 0 ? null : "بقي في نسخة المشاركة: " + string.Join("، ", left);
        });

        A("N-19", "ملف شرح فيه عنصر ليس كائنًا أو حقل بنوع غير متوقع: يُقرأ الباقي ولا يُرمى استثناء", () =>
        {
            var doc = InkStore.Parse("{\"pages\":{\"1\":[5,\"x\",null,{\"id\":\"a\",\"ly\":7,\"u\":1},{\"id\":\"b\",\"u\":2},{\"id\":9}],\"2\":{\"not\":\"array\"}}}");
            int count = InkStore.Count(doc);
            int[] pages = InkStore.PagesWithInk(doc);
            var other = InkStore.Parse("{\"pages\":{\"1\":[{\"id\":\"c\",\"u\":3},7],\"3\":[{\"id\":\"d\",\"ly\":\"t\"}]}}");
            InkStore.Merge(doc, other);
            int after = InkStore.Count(doc);
            return count >= 2 && pages.Contains(1) && after >= count + 1 ? null : $"العدد={count} الصفحات={string.Join(",", pages)} بعد الدمج={after}";
        });

        A("N-60", "رسم الشرائح: عنصر معطوب لا يُضيع رسم بقية الشرائح، والقيم غير المعقولة تُنقّى", () =>
        {
            string lp = Path.Combine(wdir, "slides", "مكتبة" + Storage.LibraryExtension);
            string f = SlideInk.FileFor(lp, "bk1");
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            File.WriteAllText(f, "{\"v\":1,\"a\":1.78,\"pages\":{" +
                "\"1\":[{\"t\":\"Pen\",\"c\":\"ZZNOTHEX\",\"w\":0.005,\"p\":[0.1,0.1,0.2,0.2]},{\"t\":\"Pen\",\"c\":\"FFE03131\",\"w\":0.005,\"p\":[0.1,0.1,\"x\",0.2,0.3,0.3]},{\"t\":\"Line\",\"c\":\"FF1971C2\",\"w\":0.004,\"p\":[0.2,0.2,0.8,0.8]}]," +
                "\"2\":[{\"t\":\"Rect\",\"c\":\"FF2F9E44\",\"w\":1e30,\"p\":[1e30,-1e30,0.5,0.5]}]," +
                "\"3\":[{\"t\":\"Ellipse\",\"c\":\"FFF59F00\",\"w\":0.006,\"p\":[0.3,0.3,0.6,0.6]}]}}");
            var pages = SlideInk.Load(lp, "bk1");
            if (!pages.ContainsKey(3) || !pages.ContainsKey(1) || !pages[1].Any(i => i.Tool == ScreenInk.Tool.Line)) return "ضاع رسم سليم: الصفحات المقروءة " + string.Join(",", pages.Keys.OrderBy(k => k));
            foreach (var it in pages.Values.SelectMany(x => x))
            {
                if (!float.IsFinite(it.Width) || it.Width <= 0 || it.Width > 1) return "سُمك غير معقول: " + it.Width;
                if (it.Pts.Any(p => !float.IsFinite(p.X) || !float.IsFinite(p.Y) || Math.Abs(p.X) > 10 || Math.Abs(p.Y) > 10)) return "نقطة غير معقولة";
            }
            return null;
        });

        A("N-22", "ملف مكتبة فيه عناصر فارغة وقيم خارج المدى: يُفتح وتُصحَّح القيم", () =>
        {
            string json = "{\"name\":\"تالفة\",\"topics\":[null,{\"name\":\"م\"}],\"places\":[null],\"links\":[null],\"live\":[null],\"shelves\":[null,{\"name\":\"ر\"}]," +
                "\"sessions\":[null],\"classes\":[null]," +
                "\"books\":[null,{\"title\":\"ك\",\"path\":null},{\"title\":\"ك2\",\"path\":\"C:\\\\x\\\\b.pdf\",\"pageCount\":2147483647,\"lastPage\":-5}]," +
                "\"courses\":[null,{\"name\":\"د\",\"status\":99,\"studyDays\":[9,-1,2],\"tags\":[null,\"و\"],\"groups\":[null,{\"name\":\"مح\",\"attachments\":[null],\"videos\":[null,{\"path\":null,\"title\":\"بلا مسار\"},{\"path\":\"C:\\\\x\\\\a.mp4\",\"bookmarks\":[null,{\"timeMs\":5}]}]}]}]}";
            CourseLibrary lib;
            try { lib = Storage.FromJson(json, Path.Combine(wdir, "تالفة" + Storage.LibraryExtension)); }
            catch (Exception ex) { return "الفتح رمى: " + ex.GetType().Name + " — " + ex.Message; }
            var bad = new List<string>();
            if (lib.Courses.Any(c => c == null) || lib.Topics.Any(x => x == null) || lib.Books.Any(b => b == null) || lib.Shelves.Any(x => x == null)) bad.Add("عنصر فارغ بقي");
            var c = lib.Courses.FirstOrDefault();
            if (c == null) return "الدورة ضاعت";
            if (!Enum.IsDefined(typeof(CourseStatus), c.Status)) bad.Add("حالة خارج المدى: " + (int)c.Status);
            if (c.StudyDays.Any(d => (int)d < 0 || (int)d > 6)) bad.Add("يوم خارج المدى");
            if (c.Groups.Any(g => g == null) || c.AllVideos.Any(v => v == null || string.IsNullOrEmpty(v.Path))) bad.Add("فيديو فارغ أو بلا مسار");
            if (c.AllVideos.Count() != 1 || c.AllVideos.First().Bookmarks.Any(b => b == null)) bad.Add("الفيديو السليم أو علاماته");
            var bk = lib.Books.FirstOrDefault(b => b.Title == "ك2");
            if (bk == null) bad.Add("الكتاب السليم ضاع");
            else if (bk.PageCount > 1_000_000 || bk.LastPage < 0) bad.Add($"صفحات الكتاب: {bk.PageCount}/{bk.LastPage}");
            if (bk != null && bk.PageCount <= 1_000_000) { try { _ = bk.Sections().Count; } catch (Exception ex) { bad.Add("أقسام الكتاب: " + ex.GetType().Name); } }
            return bad.Count == 0 ? null : string.Join(" | ", bad);
        });

        A("N-17", "اسم ملف من عنوان: الأسماء المحجوزة في ويندوز والنقطة الأخيرة لا تمرّ", () =>
        {
            var bad = new List<string>();
            foreach (string n in new[] { "CON", "nul", "COM1", "LPT9", "aux.txt", "prn" })
            {
                string s = NotesExporter.SafeFileName(n);
                string stem = Path.GetFileNameWithoutExtension(s).ToUpperInvariant();
                if (stem is "CON" or "NUL" or "AUX" or "PRN" || System.Text.RegularExpressions.Regex.IsMatch(stem, "^(COM|LPT)[1-9]$")) bad.Add(n + "→" + s);
            }
            foreach (string n in new[] { "درس.", "درس ", "..." })
            {
                string s = NotesExporter.SafeFileName(n);
                if (s.EndsWith('.') || s.EndsWith(' ') || s.Length == 0) bad.Add("«" + n + "»→«" + s + "»");
            }
            if (NotesExporter.SafeFileName("الدرس الأول: مقدمة") != "الدرس الأول- مقدمة") bad.Add("اسم عادي تغيّر: " + NotesExporter.SafeFileName("الدرس الأول: مقدمة"));
            return bad.Count == 0 ? null : string.Join(" | ", bad);
        });

        A("N-66", "الفحص الآلي يعمل على مجلد بيانات خاص به: مجلد فيه بيانات مستخدم لا يُستعمل ولا يُمس", () =>
        {
            var bad = new List<string>();
            // هذا التشغيل نفسه: مجلد بياناته موسوم بعلامة الفحص
            if (!File.Exists(Path.Combine(Storage.AppDataDir, Storage.SmokeMarker))) bad.Add("مجلد بيانات هذا التشغيل بلا علامة الفحص: " + Storage.AppDataDir);
            // مجلد فيه بيانات حقيقية (إعدادات ومكتبة) وبلا علامة: يُختار مجلد آخر، ولا يتغيّر فيه شيء
            string real = Path.Combine(wdir, "بيانات مستخدم"); Directory.CreateDirectory(real);
            File.WriteAllText(Path.Combine(real, "settings.json"), "{\"lastLibraryPath\":\"G:\\\\My Drive\\\\WAEL.lpl\"}");
            File.WriteAllText(Path.Combine(real, "مكتبتي" + Storage.LibraryExtension), "{}");
            string picked = SmokeTest.IsolatedDataDir(real);
            if (string.Equals(Path.GetFullPath(picked), Path.GetFullPath(real), StringComparison.OrdinalIgnoreCase)) bad.Add("اختير مجلد بيانات المستخدم نفسه");
            if (Directory.GetFiles(real).Length != 2) bad.Add("تغيّر محتوى مجلد بيانات المستخدم");
            if (!File.Exists(Path.Combine(picked, Storage.SmokeMarker))) bad.Add("المجلد البديل بلا علامة");
            try { if (!string.Equals(Path.GetFullPath(picked), Path.GetFullPath(real), StringComparison.OrdinalIgnoreCase)) Directory.Delete(picked, recursive: true); } catch { }
            // مجلد فارغ، ثم المجلد نفسه بعد أن وُسم: يُستعمل
            string empty = Path.Combine(wdir, "بيانات فارغة"); Directory.CreateDirectory(empty);
            if (!string.Equals(SmokeTest.IsolatedDataDir(empty), empty, StringComparison.OrdinalIgnoreCase)) bad.Add("المجلد الفارغ لم يُستعمل");
            File.WriteAllText(Path.Combine(empty, "settings.json"), "{}");
            if (!string.Equals(SmokeTest.IsolatedDataDir(empty), empty, StringComparison.OrdinalIgnoreCase)) bad.Add("مجلد فحص سابق (موسوم) لم يُستعمل");
            // «المستندات\مسار» (مكتبة الحصص، الحصص المستلمة، التصدير، الرفوف المشتركة): في الفحص داخل مجلد بياناته، لا في مستندات المستخدم
            string data = Path.GetFullPath(Storage.AppDataDir).TrimEnd('\\') + "\\";
            string? origTeach = SmokeTeachingLibraryPath, origRoot = SmokeLessonRoot, origExport = SmokeExportFolder;
            try
            {
                SmokeTeachingLibraryPath = null; SmokeLessonRoot = null; SmokeExportFolder = null;
                foreach (var (name, path) in new[] { ("مكتبة الحصص", TeachingLibraryPath), ("الحصص المستلمة", LessonsInboxRoot), ("التصدير", DefaultExportRoot), ("جذر المستندات", Storage.DocsRoot) })
                {
                    string full = Path.GetFullPath(path);
                    if (!full.StartsWith(data, StringComparison.OrdinalIgnoreCase)) bad.Add($"{name} خارج مجلد بيانات الفحص: {full}");
                }
            }
            finally { SmokeTeachingLibraryPath = origTeach; SmokeLessonRoot = origRoot; SmokeExportFolder = origExport; }
            return bad.Count == 0 ? null : string.Join(" | ", bad);
        });

        A("N-21", "رابط يُسلَّم إلى أداة يوتيوب: بعد «--» دائمًا، وما ليس رابط ويب (خيار يبدأ بشرطة، مسار ملف) يُرفض", () =>
        {
            var bad = new List<string>();
            foreach (string u in new[] { "--exec=calc.exe", "-o", "file:///C:/Windows/win.ini", @"C:\Windows\win.ini", "", "smb://10.0.0.9/x" })
            {
                var a = new List<string> { "-J" };
                try { YtDlp.AddTarget(a, u); bad.Add("قُبل: " + u); } catch (InvalidOperationException) { }
                if (a.Count != 1) bad.Add("أُضيف شيء قبل الرفض: " + u);
            }
            var ok = new List<string> { "-J" };
            YtDlp.AddTarget(ok, "https://www.youtube.com/watch?v=dQw4w9WgXcQ");
            if (ok.Count != 3 || ok[1] != "--" || !ok[2].StartsWith("https://", StringComparison.Ordinal)) bad.Add("الرابط السليم: " + string.Join(" ", ok));
            return bad.Count == 0 ? null : string.Join(" | ", bad);
        });

        A("N-20", "مجلد تنزيل في اسمه علامة % (مثل «100% عملي»): لا تُقرأ العلامة جزءًا من قالب اسم الملف", () =>
        {
            var args = YtDlp.BuildDownloadArgs(new DownloadOptions(DownloadKind.Mp4), @"D:\دورات\100% عملي %(title)s", "%(title)s.%(ext)s", null);
            int i = args.IndexOf("-o");
            if (i < 0 || i + 1 >= args.Count) return "لا خيار -o في الأوامر";
            string o = args[i + 1];
            return o.Contains(@"100%% عملي %%(title)s") && o.EndsWith("%(title)s.%(ext)s", StringComparison.Ordinal) ? null : "قالب الإخراج: " + o;
        });

        A("N-61", "لقطات التراجع تُحفظ مضغوطة وتعود كما هي", () =>
        {
            var lib = new CourseLibrary { Name = "مكتبة كبيرة" };
            var c = new Course { Name = "دورة" };
            for (int gi = 0; gi < 40; gi++)
            {
                var g = new LectureGroup { Name = "محاضرة " + gi };
                for (int vi = 0; vi < 50; vi++) g.Videos.Add(new VideoItem { Path = $@"D:\دورات\دورة\محاضرة {gi}\فيديو {vi}.mp4", Title = "فيديو " + vi, DurationMs = 600_000, Notes = "ملاحظة 😀 " + vi });
                c.Groups.Add(g);
            }
            lib.Courses.Add(c);
            string snap = Storage.Serialize(lib);
            var u = new UndoStack(3);
            u.Push("أ", snap); u.Push("ب", snap);
            long stored = u.StoredBytes, raw = 2L * snap.Length * sizeof(char);
            Console.WriteLine($"AUDIT note N-61: لقطتان لمكتبة 2000 فيديو — نصًّا {raw / 1024} ك.ب، مضغوطتين {stored / 1024} ك.ب");
            var back = u.Undo("الحالية");
            var again = u.Redo("غيرها");
            if (back?.Snapshot != snap || back?.Label != "ب") return "اللقطة لم تعد كما حُفظت";
            if (again?.Snapshot != "الحالية") return "لقطة الإعادة لم تعد كما حُفظت";
            return stored * 5 < raw ? null : $"لا ضغط يُذكر: {stored} من {raw}";
        });

        A("S-2", "أداة تُنزَّل وقت التشغيل تُطابَق مع بصمتها الرسمية: ما لا يطابق يُرفض ولا يُستعمل", () =>
        {
            string sdir = Path.Combine(wdir, "sums"); Directory.CreateDirectory(sdir);
            string tool = Path.Combine(sdir, "src-tool.bin");
            File.WriteAllBytes(tool, Enumerable.Range(0, 70_000).Select(i => (byte)(i * 7 + i / 251)).ToArray());
            string sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(tool))).ToLowerInvariant();
            string F(string name, string text) { string p = Path.Combine(sdir, name); File.WriteAllText(p, text); return p; }
            using var server = new TestHttpServer();
            server.Serve("tool.exe", tool, "application/octet-stream");
            server.Serve("good", F("good.txt", $"{new string('a', 64)}  tool_x86.exe\n{sha}  tool.exe\n{new string('c', 64)}  tool.exe.sig\n"), "text/plain");
            server.Serve("wrong", F("wrong.txt", $"{new string('b', 64)}  tool.exe\n"), "text/plain");
            server.Serve("single", F("single.txt", "\r\nAlgorithm : SHA256\r\nHash      : " + sha.ToUpperInvariant() + "\r\nPath      : C:\\a\\tool.exe\r\n\r\n"), "text/plain");
            server.Serve("lfs", F("lfs.txt", "version https://git-lfs.github.com/spec/v1\noid sha256:" + sha + "\nsize 70000\n"), "text/plain");
            var bad = new List<string>();
            var quiet = new SilentProgress();
            Exception? Get(string target, YtDlp.Checksum? sum)
            {
                // الانتظار مع تدوير رسائل الواجهة: خادم الفحص يستقبل الاتصالات على خيط الواجهة (انتظار حاجب يجمّده حتى تنتهي المهلة)
                var t = Task.Run(async () =>
                {
                    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
                    await YtDlp.DownloadFileAsync(http, server.Url("tool.exe"), Path.Combine(sdir, target), "أداة الفحص", quiet, CancellationToken.None, sum);
                });
                if (!Until(() => t.IsCompleted, 120_000)) return new TimeoutException("التنزيل لم ينتهِ");
                return t.IsFaulted ? t.Exception!.GetBaseException() : t.IsCanceled ? new OperationCanceledException() : null;
            }
            bool Same(string target) => File.Exists(Path.Combine(sdir, target)) && File.ReadAllBytes(Path.Combine(sdir, target)).AsSpan().SequenceEqual(File.ReadAllBytes(tool));
            if (Get("ok.exe", new YtDlp.Checksum(server.Url("good"), "tool.exe")) is { } e1 || !Same("ok.exe")) bad.Add("ملف مطابق لقائمة البصمات لم يُقبل");
            if (Get("single.exe", new YtDlp.Checksum(server.Url("single"), null)) != null || !Same("single.exe")) bad.Add("ملف بصمة واحدة (صيغة Deno) لم يُقبل");
            if (Get("lfs.exe", new YtDlp.Checksum(server.Url("lfs"), null)) != null || !Same("lfs.exe")) bad.Add("مؤشر Git LFS لم يُقبل");
            if (Get("fixed.exe", new YtDlp.Checksum(null, null, sha.ToUpperInvariant())) != null || !Same("fixed.exe")) bad.Add("بصمة ثابتة مطابقة لم تُقبل");
            int before; lock (server.Requests) before = server.Requests.Count(q => q.Contains("tool.exe"));
            if (Get("bad.exe", new YtDlp.Checksum(server.Url("wrong"), "tool.exe")) is not InvalidDataException) bad.Add("ملف لا يطابق بصمته لم يُرفض");
            int tries; lock (server.Requests) tries = server.Requests.Count(q => q.Contains("tool.exe")) - before;
            if (tries != 2) bad.Add($"عدم التطابق: {tries} محاولة تنزيل (المنتظر 2)");
            if (File.Exists(Path.Combine(sdir, "bad.exe"))) bad.Add("الملف المرفوض بقي في مكانه");
            if (Get("bad2.exe", new YtDlp.Checksum(null, null, new string('d', 64))) is not InvalidDataException || File.Exists(Path.Combine(sdir, "bad2.exe"))) bad.Add("بصمة ثابتة غير مطابقة لم تُرفض");
            if (Directory.EnumerateFiles(sdir, "*.download").Any()) bad.Add("بقي ملف تنزيل مؤقت");
            // قائمة البصمات غير متاحة أو لا تذكر الملف: التنزيل يكمل (يُسجَّل «بلا مطابقة») — انقطاعها لا يعطّل الأداة
            if (Get("nolist.exe", new YtDlp.Checksum(server.Url("missing-list"), "tool.exe")) != null || !Same("nolist.exe")) bad.Add("غياب قائمة البصمات عطّل التنزيل");
            if (YtDlp.HashFromSums($"{new string('a', 64)}  yt-dlp_x86.exe\n{sha}  yt-dlp.exe\n", "yt-dlp.exe") != sha) bad.Add("سطر الملف المطلوب لم يُختر بالاسم الكامل");
            if (YtDlp.HashFromSums($"{sha}  a\n{new string('a', 64)}  b\n", null) != null) bad.Add("بصمتان بلا اسم: يجب ألا تُختار واحدة");
            return bad.Count == 0 ? null : string.Join(" | ", bad);
        });

        A("N-25", "تسجيل صوت طويل: الكاتب ينتقل إلى ملف جديد قبل حد WAV، والأجزاء تُضم بلا نقص", () =>
        {
            string adir = Path.Combine(wdir, "wavparts"); Directory.CreateDirectory(adir);
            var fmt = new NAudio.Wave.WaveFormat(8000, 16, 2);                      // 32000 بايت في الثانية
            var parts = new WavParts(Path.Combine(adir, "mic.wav"), fmt, limit: 40_000);
            var buf = new byte[3200];                                               // عُشر ثانية
            for (int i = 0; i < buf.Length; i += 4) { short v = (short)(Math.Sin(i / 4 * 0.2) * 8000); buf[i] = (byte)v; buf[i + 1] = (byte)(v >> 8); buf[i + 2] = buf[i]; buf[i + 3] = buf[i + 1]; }
            for (int i = 0; i < 50; i++) parts.Write(buf, 0, buf.Length);          // 5 ثوانٍ = 160000 بايت
            parts.Dispose();
            var files = parts.Files.ToList();
            static long DataBytes(string f) { using var r = new NAudio.Wave.WaveFileReader(f); return r.Length; }
            var sizes = files.Select(DataBytes).ToList();
            if (files.Count < 3) return $"لم ينتقل الكاتب إلى ملفات جديدة: {files.Count} ملف";
            if (sizes.Sum() != 160_000) return $"مجموع الصوت في الأجزاء {sizes.Sum()} بايت (المنتظر 160000)";
            if (sizes.Any(n => n == 0 || n % fmt.BlockAlign != 0)) return "جزء فارغ أو ينتهي في منتصف عيّنة";
            string? ff = Tools.FindFfmpeg();
            if (ff == null && string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
            {
                // على جهاز الفحص فقط: تُنزَّل الأداة نفسها التي ينزّلها البرنامج للمستخدم (بمطابقة بصمتها) ليُفحص الضم فعلًا
                var dl = Task.Run(() => Tools.DownloadFfmpegAsync(new SilentProgress(), CancellationToken.None));
                Until(() => dl.IsCompleted, 300_000);
                if (dl.IsFaulted) Console.WriteLine("AUDIT note N-25: تعذّر تنزيل ffmpeg — " + dl.Exception!.GetBaseException().Message);
                ff = Tools.FindFfmpeg();
            }
            if (ff == null) { Console.WriteLine("AUDIT note N-25: ffmpeg غير موجود — لم يُفحص الضم"); return null; }
            var join = Task.Run(() => WavParts.JoinAsync(ff, files, adir, "mic"));
            if (!Until(() => join.IsCompleted, 120_000) || join.IsFaulted) return "ضم الأجزاء لم ينتهِ أو رمى: " + join.Exception?.GetBaseException().Message;
            string joined = join.Result;
            if (joined == files[0]) return "تعذّر ضم الأجزاء (عاد الجزء الأول وحده)";
            var dur = Task.Run(() => ScreenRecorder.DurationAsync(ff, joined));
            if (!Until(() => dur.IsCompleted, 60_000) || dur.IsFaulted) return "قراءة مدة الملف المضموم لم تنتهِ";
            double d = dur.Result;
            Console.WriteLine($"AUDIT note N-25: {files.Count} أجزاء، مدة الملف المضموم {d:0.00} ث");
            return Math.Abs(d - 5.0) < 0.1 ? null : $"مدة الملف المضموم {d:0.00} ث (المنتظر 5.00)";
        });

        A("N-63", "ملف صار يُرى من مسار آخر (المجلد المتابَع): الدمج مع جهاز ما زال على المسار القديم لا يكرر الفيديو", () =>
        {
            string root = Path.Combine(wdir, "drive-new", "دورة", "جلسة 1");
            Directory.CreateDirectory(Path.Combine(root, "videos"));
            string file = Path.Combine(root, "videos", "part 01.mp4");
            File.WriteAllBytes(file, new byte[64]);
            string oldPath = Path.Combine(wdir, "drive-old-gone", "دورة", "جلسة 1", "videos", "part 01.mp4");
            CourseLibrary Make()
            {
                var lib = new CourseLibrary();
                var c = new Course { Id = "c63", Name = "دورة" };
                var g = new LectureGroup { Id = "g63", Name = "جلسة 1" };
                g.Videos.Add(new VideoItem { Path = oldPath, Title = "part 01", LastPositionMs = 1234, UpdatedUtc = DateTime.UtcNow.AddHours(-1) });
                c.Groups.Add(g); lib.Courses.Add(c);
                return lib;
            }
            var local = Make(); var remote = Make();
            var snap = new FolderLink.Snapshot(Path.Combine(wdir, "drive-new"), new List<FolderLink.CourseSnap>
            {
                new(Path.Combine(wdir, "drive-new", "دورة"), "دورة", new List<FolderLink.SessionSnap> { new(root, "جلسة 1", new List<string> { file }, new List<string>()) })
            });
            var r = FolderLink.Apply(local, null, null, snap, initial: false);
            var vids = local.AllVideos.ToList();
            if (r.PathsUpdated != 1 || vids.Count != 1 || !string.Equals(vids[0].Path, file, StringComparison.OrdinalIgnoreCase)) return $"لم يُحدَّث المسار كما المتوقع (محدَّث={r.PathsUpdated}، فيديوهات={vids.Count})";
            LibrarySync.Merge(local, remote);
            int n = local.AllVideos.Count();
            return n == 1 ? null : $"بعد الدمج صار في المكتبة {n} فيديو للملف نفسه";
        });
    }

    // =====================================================================
    //  أوامر الواجهة (على مكتبة التدقيق المفتوحة)
    // =====================================================================
    private void RunRound4UiChecks(Action<string, string, Func<string?>> A, string wdir)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(20); } return cond(); }
        // التراجع يستبدل كائنات المكتبة كلها: كل فحص يأخذ الدورة والمحاضرة من المكتبة الحالية بمعرّفيهما
        Course C4() => _library.Courses.First(c => c.Id == "r4c");
        LectureGroup G4() => C4().Groups.First(g => g.Id == "r4g");

        A("B-209", "حدث يصل من خيط المشغّل والبرنامج يُغلق: لا يُحوَّل إلى الواجهة", () =>
        {
            bool ran = false, ranOpen = false;
            _closing = true;
            try { Ui(() => ran = true); Application.DoEvents(); Thread.Sleep(60); Application.DoEvents(); }
            finally { _closing = false; }
            Ui(() => ranOpen = true);
            Until(() => ranOpen, 3000);
            return ran ? "نُفِّذ الإجراء والبرنامج في طور الإغلاق" : ranOpen ? null : "الإجراء العادي لم يُنفَّذ";
        });

        A("B-502", "تحديث قوائم يوتيوب: إن تبدّلت المكتبة أثناء قراءة القائمة فلا تعديل على غيرها", () =>
        {
            var g = new LectureGroup { Id = "pl502", Name = "قائمة الفحص", SourceUrl = "https://www.youtube.com/playlist?list=PLaudit502" };
            g.Videos.Add(new VideoItem { Path = "https://www.youtube.com/watch?v=aaaaaaaaaaa", Title = "قديم" });
            var c = new Course { Id = "c502", Name = "دورة القائمة" };
            c.Groups.Add(g);
            _library.Courses.Add(c);
            var orig = _library;
            var gate = new TaskCompletionSource<OnlineListing>(TaskCreationOptions.RunContinuationsAsynchronously);
            var oldSeam = YtDlp.SmokeListing;
            YtDlp.SmokeListing = _ => gate.Task;
            try
            {
                if (!g.IsPlaylist) return "المحاضرة ليست قائمة يوتيوب (شرط الفحص)";
                var t = SyncPlaylistsAsync(new[] { g }, quiet: true);
                var other = JsonSerializer.Deserialize<CourseLibrary>(Storage.Serialize(_library), Storage.JsonOptions)!;
                _library = other;      // المكتبة تبدّلت أثناء انتظار القائمة
                gate.SetResult(new OnlineListing("قائمة", true, new List<OnlineEntry>
                {
                    new("https://www.youtube.com/watch?v=aaaaaaaaaaa", "قديم", 0), new("https://www.youtube.com/watch?v=bbbbbbbbbbb", "جديد", 0)
                }));
                bool done;
                try { done = Until(() => t.IsCompleted, 20_000); }
                finally { _library = orig; }
                if (!done) return "التحديث لم ينتهِ";
                return g.Videos.Count == 1 ? null : $"أُضيف {g.Videos.Count - 1} فيديو مع أن المكتبة تبدّلت أثناء القراءة";
            }
            finally
            {
                YtDlp.SmokeListing = oldSeam;
                _library = orig;
                _library.Courses.RemoveAll(x => x.Id == "c502");
                _undo.Clear(); RebuildTree();
            }
        });

        A("N-31", "تحريك عنصر لا يتحرك (أول القائمة) لا يضيف نقطة تراجع فارغة", () =>
        {
            SelectItem(G4().Videos[0]);
            _undo.Clear();
            MoveSelected(-1);
            bool empty = _undo.CanUndo;
            _undo.Clear();
            SelectItem(G4().Videos[0]);
            MoveSelected(+1);
            bool real = _undo.CanUndo && G4().Videos[1].Title == "فيديو 1";
            if (real) UndoLast();
            _undo.Clear();
            return empty ? "أُضيفت نقطة تراجع بلا تغيير" : real ? null : "التحريك الفعلي لم يُسجَّل للتراجع";
        });

        A("N-62", "تغيير سرعة الدورة يُختم ليصل إلى الجهاز الآخر بالدمج", () =>
        {
            var course = C4();
            var oldG = _currentGroup; float oldRate = _activeRate; float? oldCourseRate = course.Rate;
            var before = course.InfoUpdatedUtc;
            try
            {
                _currentGroup = G4();
                SetRate(1.5f);
                if (course.Rate is not { } r || Math.Abs(r - 1.5f) > 0.01f) return "السرعة لم تُحفظ للدورة";
                var remote = new CourseLibrary();
                remote.Courses.Add(new Course { Id = course.Id, Name = course.Name, InfoUpdatedUtc = before });
                var mine = JsonSerializer.Deserialize<CourseLibrary>(Storage.Serialize(_library), Storage.JsonOptions)!;
                LibrarySync.Merge(remote, mine);
                return remote.Courses.First(c => c.Id == course.Id).Rate is { } rr && Math.Abs(rr - 1.5f) < 0.01f ? null : "الجهاز الآخر لم يأخذ السرعة الجديدة عند الدمج";
            }
            finally { _currentGroup = oldG; course.Rate = oldCourseRate; ApplyRateSilently(oldRate); _mp.SetRate(oldRate); }
        });

        A("N-34", "حذف مجموعة من «المجموعات والجدول» وحذف جلسة: يمكن التراجع عنهما", () =>
        {
            var cls = new ClassGroup { Name = "مجموعة التراجع", Schedule = { new ClassSlot { Day = 1, Start = "08:00", Minutes = 45 } } };
            var ses = new StudySession { Name = "جلسة التراجع", Plan = "خطة", Homework = "واجب" };
            _library.Classes.Add(cls); _library.Sessions.Add(ses);
            var oldAsk = SmokeAskText;
            try
            {
                var bad = new List<string>();
                _undo.Clear();
                ApplyClassRows(new List<(string Name, int Day, string Start, int Minutes, string? Id)>());
                if (_library.Classes.Any(c => c.Id == cls.Id)) return "المجموعة لم تُحذف أصلًا";
                if (!_undo.CanUndo) bad.Add("حذف المجموعة بلا نقطة تراجع");
                else { UndoLast(); if (!_library.Classes.Any(c => c.Id == cls.Id && c.Schedule.Count == 1)) bad.Add("التراجع لم يُعد المجموعة بجدولها"); }
                _undo.Clear();
                SmokeAskText = _ => "x";   // بلا نافذة تأكيد
                var live = _library.Sessions.FirstOrDefault(s => s.Id == ses.Id);
                if (live == null) return "الجلسة غير موجودة قبل الحذف";
                DeleteSession(live);
                if (_library.Sessions.Any(s => s.Id == ses.Id)) return "الجلسة لم تُحذف أصلًا";
                if (!_undo.CanUndo) bad.Add("حذف الجلسة بلا نقطة تراجع");
                else { UndoLast(); if (!_library.Sessions.Any(s => s.Id == ses.Id && s.Homework == "واجب")) bad.Add("التراجع لم يُعد الجلسة بواجبها"); }
                return bad.Count == 0 ? null : string.Join(" | ", bad);
            }
            finally
            {
                SmokeAskText = oldAsk;
                _library.Classes.RemoveAll(c => c.Id == cls.Id); _library.Sessions.RemoveAll(s => s.Id == ses.Id);
                _undo.Clear(); _deletedKeys.Clear();
            }
        });

        A("N-32", "«أزل من الحصة» لفيديو الحصة: يمكن التراجع عنه", () =>
        {
            var lessons = new Course { Id = "r4lc", Name = "حصص الفحص" };
            var lg = new LectureGroup { Id = "r4lg", Name = "حصة الفحص" };
            var rec = new VideoItem { Path = Path.Combine(wdir, "تسجيل الحصة.mp4"), Title = "تسجيل الحصة", Notes = "ملاحظة مهمة", LastPositionMs = 4000 };
            rec.Bookmarks.Add(new Bookmark { TimeMs = 1000, Note = "علامة" });
            lg.Videos.Add(rec); lessons.Groups.Add(lg); _library.Courses.Add(lessons);
            var ses = new StudySession { Name = "حصة الفحص", Lesson = true, GroupId = lg.Id };
            _library.Sessions.Add(ses);
            RebuildTree();
            try
            {
                _undo.Clear();
                RemoveLessonEntry(ses, new LessonEntry("", rec.Title, "", null, null, lg, rec));
                if (lg.Videos.Contains(rec)) return "الفيديو لم يُزل أصلًا";
                if (!_undo.CanUndo) return "الإزالة بلا نقطة تراجع (الفيديو وعلاماته وملاحظاته لا تعود)";
                UndoLast();
                var back = _library.AllGroups.FirstOrDefault(g => g.Id == "r4lg")?.Videos.FirstOrDefault();
                return back != null && back.Notes == "ملاحظة مهمة" && back.Bookmarks.Count == 1 ? null : "التراجع لم يُعد الفيديو بعلاماته";
            }
            finally
            {
                _library.Courses.RemoveAll(c => c.Id == "r4lc"); _library.Sessions.RemoveAll(s => s.Id == ses.Id);
                _undo.Clear(); _deletedKeys.Clear(); RebuildTree();
            }
        });

        A("N-35", "جدول المجموعة: حفظ الأيام من نافذة «الجدول» لا يمحو موعدًا ثانيًا في اليوم نفسه", () =>
        {
            var current = new List<ClassSlot>
            {
                new() { Day = 2, Start = "08:00", Minutes = 45 }, new() { Day = 2, Start = "12:00", Minutes = 45 }, new() { Day = 4, Start = "09:00", Minutes = 60 }
            };
            // النافذة تعرض أول موعد لكل يوم: عدّل المستخدم موعد اليوم 2 إلى 08:30 وترك اليوم 4 كما هو
            var edited = new List<ClassSlot> { new() { Day = 2, Start = "08:30", Minutes = 45 }, new() { Day = 4, Start = "09:00", Minutes = 60 } };
            var merged = MergeScheduleEdits(current, edited);
            bool keptSecond = merged.Any(s => s.Day == 2 && s.Start == "12:00");
            bool editedFirst = merged.Any(s => s.Day == 2 && s.Start == "08:30") && !merged.Any(s => s.Day == 2 && s.Start == "08:00");
            // مسح خانة اليوم 4 يحذف مواعيده
            var cleared = MergeScheduleEdits(current, new List<ClassSlot> { new() { Day = 2, Start = "08:00", Minutes = 45 } });
            bool dayRemoved = !cleared.Any(s => s.Day == 4);
            return keptSecond && editedFirst && dayRemoved ? null : $"الموعد الثاني بقي={keptSecond} التعديل={editedFirst} حذف اليوم={dayRemoved}";
        });

        A("N-54", "نوافذ الأدوات لا تمسك كائنات مكتبة أُغلقت: تُغلق مع تبديل المكتبة، وبعد التراجع يُحَلّ العنصر في المكتبة الحالية", () =>
        {
            var bad = new List<string>();
            var bound = new TextViewerForm("فحص: نافذة مرتبطة بعنصر", "نص", "x.txt") { Tag = LibraryBoundTag };
            var free = new TextViewerForm("فحص: نافذة عامة", "نص", "y.txt");
            try
            {
                bound.Show(this); free.Show(this);
                Application.DoEvents();
                CloseLibraryToolWindows();
                Application.DoEvents();
                if (!bound.IsDisposed) bad.Add("النافذة المرتبطة بعنصر من المكتبة لم تُغلق");
                if (free.IsDisposed) bad.Add("أُغلقت نافذة غير مرتبطة بالمكتبة");
            }
            finally { if (!bound.IsDisposed) bound.Close(); if (!free.IsDisposed) free.Close(); Activate(); }
            // بعد التراجع تُستبدل كائنات المكتبة: الفيديو القديم يُحَلّ إلى كائنه الحالي
            _undo.Clear();
            var old = G4().Videos[0];
            Checkpoint("فحص الحلّ");
            G4().Name = "اسم مؤقت";
            UndoLast();
            var live = LiveVideo(old);
            if (ReferenceEquals(live, old)) bad.Add("شرط الفحص: التراجع لم يستبدل الكائنات");
            else if (live == null || !ReferenceEquals(live, G4().Videos[0])) bad.Add("الفيديو لم يُحَلّ إلى كائنه في المكتبة الحالية");
            if (LiveVideo(new VideoItem { Path = Path.Combine(wdir, "ليس في المكتبة.mp4") }) != null) bad.Add("فيديو ليس في المكتبة حُلّ إلى شيء");
            _undo.Clear();
            return bad.Count == 0 ? null : string.Join(" | ", bad);
        });

        A("N-51", "اختصار تراجع يصل من صفحة منصة داخل البرنامج لا يتراجع عن تعديل المكتبة", () =>
        {
            _undo.Clear();
            Checkpoint("تعديل الفحص");
            string oldName = C4().Name;
            C4().Name = "اسم بعد التعديل";
            try
            {
                ForwardPageKey(Keys.Control | Keys.Z);
                Application.DoEvents();
                var now = _library.Courses.FirstOrDefault(c => c.Id == "r4c");
                bool undone = now == null || now.Name != "اسم بعد التعديل";
                return undone ? "ضغطة Ctrl+Z القادمة من الصفحة تراجعت عن تعديل في المكتبة" : null;
            }
            finally
            {
                var now = _library.Courses.FirstOrDefault(c => c.Id == "r4c");
                if (now != null) now.Name = oldName;
                _undo.Clear();
            }
        });

        A("N-56", "خانة الرقم: كتابة كسر لا تترك القيمة مخالفة للمعروض", () =>
        {
            using var nb = new NumberBox { Minimum = 0, Maximum = 100 };
            nb.Value = 3.7m;
            return ((int)nb.Value).ToString() == nb.Controls.OfType<TextBox>().First().Text ? null : $"المعروض «{nb.Controls.OfType<TextBox>().First().Text}» والقيمة {nb.Value} (تُؤخذ {(int)nb.Value})";
        });

        A("N-59", "شفافية أثر النقرة والليزر تبقى ضمن المدى حتى مع تأخر الرسم أو رجوع الساعة", () =>
        {
            var bad = new List<string>();
            foreach (double k in new[] { -0.5, 0, 0.5, 1.0, 1.02, 3.0 })
            {
                int a = CursorFx.ClickAlpha(k);
                if (a < 0 || a > 255) bad.Add($"النقرة k={k}→{a}");
            }
            foreach (double life in new[] { -1.0, 0, 0.4, 1.0, 1.5, 4.0 })
            {
                int a = ScreenInk.LaserAlpha(life);
                if (a < 0 || a > 255) bad.Add($"الليزر life={life}→{a}");
            }
            return bad.Count == 0 ? null : string.Join(" | ", bad);
        });

        A("N-58", "أقلام الشاشة: أداة الليزر والفأرة ساكنة لا تعيد رسم الشاشة 33 مرة في الثانية", () =>
        {
            using var ink = new ScreenInk(new Rectangle(Location.X + 40, Location.Y + 40, 240, 160), overlay: true) { Owner = this };
            try
            {
                ink.Show();
                Until(() => false, 150);
                ink.SetTool(ScreenInk.Tool.Laser);
                Until(() => false, 200);
                int r0 = ink.Renders;
                Until(() => false, 700);
                int idle = ink.Renders - r0;
                Console.WriteLine($"AUDIT note N-58: {idle} إعادة رسم في 0.7 ث والليزر ساكن");
                return idle <= 3 ? null : $"{idle} إعادة رسم كاملة في 0.7 ثانية بلا أي حركة";
            }
            finally { ink.SetTool(ScreenInk.Tool.Mouse); ink.Close(); }
        });

        A("N-33", "تلميحات عناصر الرئيسية التي تُعاد بناؤها لا تبقى محجوزة في الذاكرة بعد هدمها", () =>
        {
            GoHome();
            RefreshHome();
            Application.DoEvents();
            var olds = TipControlsUnder(_welcome);
            if (olds.Count == 0) { Console.WriteLine("AUDIT note N-33: لا عناصر بتلميحات في الرئيسية الآن — الفحص لم يقس شيئًا"); return null; }
            for (int i = 0; i < 3; i++) { RefreshHome(); Application.DoEvents(); }
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            int disposedAlive = CountDisposedAlive(olds), stillLive = CountLive(olds);
            Console.WriteLine($"AUDIT note N-33: {olds.Count} عنصرًا بتلميح قبل إعادة البناء — {disposedAlive} مهدومًا ما زال في الذاكرة، {stillLive} ما زال معروضًا");
            return disposedAlive == 0 ? null : $"{disposedAlive} عنصرًا مهدومًا ما زال محجوزًا (من {olds.Count})";
        });
    }

    // =====================================================================
    //  مسارات كاملة (استيراد، نوشن وهمي، خادم محلي، مكتبة الحصص)
    // =====================================================================
    private void RunRound4FlowChecks(Action<string, string, Func<string?>> A, string wdir, string libPath, Func<Func<Task>, bool> RunTask)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(20); } return cond(); }

        A("B-211", "إيقاف التشغيل بعد 92% من المقطع يعلّمه «شوهد» (لا الحفظ الدوري وحده)", () =>
        {
            string wav = Path.Combine(wdir, "مقطع طويل.wav");
            WriteSilentWav(wav, seconds: 40);
            var v = new VideoItem { Path = wav, Title = "مقطع طويل" };
            var g = new LectureGroup { Id = "g211", Name = "مشاهدة" };
            g.Videos.Add(v);
            var c = new Course { Id = "c211", Name = "دورة المشاهدة" };
            c.Groups.Add(g);
            _library.Courses.Add(c);
            RebuildTree();
            bool oldAuto = _settings.AutoPlayNext;
            try
            {
                _settings.AutoPlayNext = false;
                PlayVideo(g, v, 0);
                if (!Until(() => _mp.State == VLCState.Playing && _mp.Length > 30_000, 25_000)) return "المقطع لم يبدأ: " + _mp.State + " / " + _mp.Length;
                _duePosition = Environment.TickCount64 + 120_000;       // الحفظ الدوري (كل 5 ثوانٍ) خارج هذا الفحص
                long len = _mp.Length;
                _mp.Time = (long)(len * 0.94);
                if (!Until(() => _mp.Time >= len * 0.93, 10_000)) return "لم يصل الموضع إلى 93%: " + _mp.Time;
                _mp.SetPause(true);
                if (!Until(() => _mp.State == VLCState.Paused, 4000)) return "لم يتوقف مؤقتًا: " + _mp.State;
                if (v.Watched) return "عُلِّم «شوهد» قبل الإيقاف (شرط الفحص لم يتحقق)";
                SaveCurrentPosition();      // ما يُنادى عند الإيقاف والتبديل والإغلاق
                return v.Watched ? null : $"بقي غير مشاهَد بعد الإيقاف عند {_mp.Time * 100 / Math.Max(1, len)}%";
            }
            finally
            {
                StopPlaybackCore(clearCurrent: true);
                _settings.AutoPlayNext = oldAuto;
                _library.Courses.RemoveAll(x => x.Id == "c211");
                _duePosition = 0;
                RebuildTree();
            }
        });

        A("B-603", "النسخة المشروحة: إن تبدّلت المكتبة أثناء البناء فلا تُعدَّل بيانات مكتبة أخرى", () =>
        {
            if (!ReaderPane.Available) { Console.WriteLine("AUDIT note B-603: القارئ غير متاح — لم يُنفَّذ"); return null; }
            string pdf = Path.Combine(wdir, "كتاب الشرح.pdf");
            TestPdf.Write(pdf, 3, "Annot");
            var shelf = AddShelf("رف الشرح", null, checkpoint: false);
            var books = AddBooks(new[] { pdf }, shelf, checkpoint: false);
            var orig = _library;
            try
            {
                if (books.Count != 1) return "لم يُضف الكتاب";
                var book = books[0];
                var doc = InkStore.Empty();
                InkStore.Pages(doc)["1"] = new JsonArray(new JsonObject
                {
                    ["id"] = "a603", ["t"] = "shape", ["k"] = "ellipse", ["x1"] = 100, ["y1"] = 100, ["x2"] = 300, ["y2"] = 200,
                    ["c"] = "#e03131", ["sw"] = 3, ["ly"] = "p", ["u"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                });
                var first = BuildAnnotatedCopyAsync(book, quiet: true, fromDoc: doc);
                if (!Until(() => first.IsCompleted, 90_000) || first.IsFaulted || !first.Result) return "تعذّر بناء النسخة المشروحة (شرط الفحص)";
                var copy = AnnotatedCopyOf(book);
                if (copy == null) return "النسخة المشروحة لم تُضف (شرط الفحص)";
                Until(() => copy.PageCount == 3, 30_000);       // قراءة بيانات الملف الجديد تنتهي أولًا
                copy.PageCount = -7;
                var other = JsonSerializer.Deserialize<CourseLibrary>(Storage.Serialize(_library), Storage.JsonOptions)!;
                var again = BuildAnnotatedCopyAsync(book, quiet: true, fromDoc: doc);
                _library = other;                               // المكتبة تبدّلت أثناء البناء (كائن آخر)
                bool done;
                try { done = Until(() => again.IsCompleted, 90_000); }
                finally { _library = orig; }
                if (!done) return "البناء الثاني لم ينتهِ";
                return copy.PageCount == -7 ? null : "عُدِّلت بيانات النسخة مع أن المكتبة تبدّلت أثناء البناء";
            }
            finally
            {
                _library = orig;
                var ids = books.Select(b => b.Id).ToHashSet();
                _library.Books.RemoveAll(b => ids.Contains(b.Id) || (b.AnnotatedOf != null && ids.Contains(b.AnnotatedOf)));
                _library.Shelves.RemoveAll(x => x.Id == shelf.Id);
                _deletedKeys.Clear(); RebuildShelf();
            }
        });

        A("N-28", "رف أو حصة من ملف ZIP غير موثوق: لا كتاب يشير إلى خارج مجلد الفك، ولا ملفات تنفيذية تُفك، وشرح بلا روابط خارجية", () =>
        {
            string zdir = Path.Combine(wdir, "zip"); Directory.CreateDirectory(zdir);
            string outside = Path.Combine(zdir, "خارج الحزمة.pdf");
            TestPdf.Write(outside, 2, "Outside");
            string inner = Path.Combine(zdir, "داخل.pdf");
            TestPdf.Write(inner, 3, "Inside");
            string zip = Path.Combine(zdir, "رف مشبوه.zip");
            var shared = new CourseLibrary { Name = "رف مشبوه" };
            var sh = new Shelf { Name = "رف" };
            shared.Shelves.Add(sh);
            shared.Books.Add(new Book { Id = "inbook", Title = "داخل", Path = @"books\داخل.pdf", RelativePath = @"books\داخل.pdf", ShelfId = sh.Id });
            shared.Books.Add(new Book { Id = "outbook", Title = "خارج", Path = outside, ShelfId = sh.Id });
            shared.Books.Add(new Book { Id = "uncbook", Title = "شبكي", Path = @"\\192.0.2.77\share\secret.pdf", ShelfId = sh.Id });
            using (var fs = new FileStream(zip, FileMode.Create))
            using (var z = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                void Text(string name, string text) { using var w = new StreamWriter(z.CreateEntry(name).Open(), new UTF8Encoding(false)); w.Write(text); }
                Text("shared.lpl", Storage.Serialize(shared));
                z.CreateEntryFromFile(inner, "books/داخل.pdf");
                Text("books/run-me.bat", "@echo off\r\necho x\r\n");
                Text("setup.exe", "MZ");
                Text("books/link.lnk", "L");
                Text("books/script.ps1", "Write-Host x");
                Text("shared" + InkStore.FolderSuffix + "/inbook.json",
                    "{\"v\":1,\"pages\":{\"1\":[{\"id\":\"s1\",\"k\":\"sticker\",\"img\":\"https://evil.test/track.png\",\"u\":1}," +
                    "{\"id\":\"t1\",\"k\":\"text\",\"bg\":\"url(https://evil.test/bg.png)\",\"u\":1},{\"id\":\"p1\",\"k\":\"pen\",\"c\":\"#e03131\",\"u\":1}]},\"del\":{}}");
            }
            string dest = Path.Combine(zdir, "فك");
            string lp = Path.Combine(zdir, "مكتبة الاستيراد" + Storage.LibraryExtension);
            var r = ShelfShare.Import(zip, dest, new CourseLibrary(), null, lp);
            string root = Path.GetFullPath(dest).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var bad = new List<string>();
            var inb = r.Books.FirstOrDefault(b => b.Title == "داخل");
            if (inb == null || !File.Exists(inb.LocalPath) || !Path.GetFullPath(inb.LocalPath).StartsWith(root, StringComparison.OrdinalIgnoreCase)) bad.Add("الكتاب السليم لم يُستورد داخل مجلد الفك");
            foreach (var b in r.Books.Where(b => b.Title != "داخل"))
            {
                foreach (string pth in new[] { b.Path, b.LocalPath })
                {
                    if (string.IsNullOrEmpty(pth)) continue;
                    string full; try { full = Path.GetFullPath(pth); } catch { full = pth; }
                    if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) { bad.Add($"«{b.Title}» يشير إلى خارج الحزمة: {pth}"); break; }
                }
            }
            foreach (string f in Directory.EnumerateFiles(dest, "*", SearchOption.AllDirectories))
                if (Path.GetExtension(f).ToLowerInvariant() is ".bat" or ".exe" or ".lnk" or ".ps1") bad.Add("فُكّ ملف تنفيذي: " + Path.GetFileName(f));
            if (inb != null)
            {
                string ink = InkStore.FileFor(lp, inb.Id);
                string text = File.Exists(ink) ? File.ReadAllText(ink) : "";
                if (text.Contains("evil.test")) bad.Add("الشرح المستورد فيه رابط خارجي");
                if (!text.Contains("\"p1\"")) bad.Add("عنصر الشرح السليم ضاع");
            }
            return bad.Count == 0 ? null : string.Join(" | ", bad);
        });

        A("N-40", "حزمة H5P من Moodle: الرمز لا يُرسل إلى مضيف غير موقع Moodle، والحزمة الكبيرة لا تُنزَّل كلها إلى الذاكرة", () =>
        {
            string hdir = Path.Combine(wdir, "h5p"); Directory.CreateDirectory(hdir);
            string pkg = Path.Combine(hdir, "small.h5p");
            using (var fs = new FileStream(pkg, FileMode.Create))
            using (var z = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                using var w = new StreamWriter(z.CreateEntry("content/content.json").Open());
                w.Write("{\"interactiveVideo\":{\"video\":{\"files\":[{\"path\":\"https://www.youtube.com/watch?v=dQw4w9WgXcQ\",\"mime\":\"video/YouTube\"}]}}}");
            }
            string big = Path.Combine(hdir, "big.h5p");
            using (var fs = new FileStream(big, FileMode.Create)) fs.SetLength(120L * 1024 * 1024);
            using var server = new TestHttpServer();
            server.Serve("pluginfile.php/1/small.h5p", pkg, "application/zip");
            server.Serve("pluginfile.php/1/big.h5p", big, "application/zip");
            var bad = new List<string>();
            // (أ) الموقع المسجَّل غير هذا المضيف: لا رمز في الطلب
            using (var other = new MoodleClient("https://moodle.example.edu", "TKN-H5P-SECRET"))
            {
                var t = YouTubeInH5pPackageAsync(other, server.Url("pluginfile.php/1/small.h5p"), CancellationToken.None);
                Until(() => t.IsCompleted, 30_000);
                bool leaked; lock (server.Requests) leaked = server.Requests.Any(q => q.Contains("TKN-H5P-SECRET"));
                if (leaked) bad.Add("الرمز أُرسل إلى مضيف غير الموقع");
            }
            // (ب) الموقع هو هذا المضيف: الرمز يُرسل والمعرّف يُقرأ
            using (var own = new MoodleClient($"http://127.0.0.1:{server.Port}", "TKN-OWN"))
            {
                var t = YouTubeInH5pPackageAsync(own, server.Url("pluginfile.php/1/small.h5p"), CancellationToken.None);
                if (!Until(() => t.IsCompleted, 30_000) || t.IsFaulted || t.Result != "dQw4w9WgXcQ") bad.Add("حزمة الموقع نفسه لم تُقرأ: " + (t.IsFaulted ? t.Exception!.GetBaseException().Message : t.IsCompleted ? t.Result ?? "null" : "لم تنتهِ"));
                bool sent; lock (server.Requests) sent = server.Requests.Any(q => q.Contains("small.h5p") && q.Contains("token=TKN-OWN"));
                if (!sent) bad.Add("رمز الموقع نفسه لم يُرسل");
                // (ج) حزمة 120 ميجابايت: لا تُنزَّل كلها
                long before = server.BytesSent;
                var tb = YouTubeInH5pPackageAsync(own, server.Url("pluginfile.php/1/big.h5p"), CancellationToken.None);
                Until(() => tb.IsCompleted, 120_000);
                long got = server.BytesSent - before;
                Console.WriteLine($"AUDIT note N-40: نُزِّل {got / (1024 * 1024)} ميجابايت من حزمة 120");
                if (got > 80L * 1024 * 1024) bad.Add($"نُزِّلت الحزمة الكبيرة كلها ({got / (1024 * 1024)} ميجابايت)");
            }
            return bad.Count == 0 ? null : string.Join(" | ", bad);
        });

        A("N-52", "فتح عرض PowerPoint برمجيًّا: وحدات الماكرو معطَّلة لحظة الفتح، والإعداد يُعاد بعده", () =>
        {
            var fake = new FakePowerPoint();
            var oldFactory = PowerPointShow.TestFactory;
            string f = Path.Combine(wdir, "عرض فيه ماكرو.pptx");
            Pptx.WriteTest(f, ("شريحة", "نص", "", false));
            try
            {
                PowerPointShow.TestFactory = () => fake;
                using var show = new PowerPointShow();
                show.Open(f);
                var at = fake.Presentations.SecurityAtOpen;
                if (at.Count == 0) return "لم يُفتح العرض الوهمي";
                if (at.Any(x => x != 3)) return "قيمة AutomationSecurity لحظة الفتح: " + string.Join(",", at) + " (المطلوب 3 = تعطيل الماكرو)";
                return fake.AutomationSecurity == 1 ? null : "الإعداد لم يُعد بعد الفتح: " + fake.AutomationSecurity;
            }
            finally { PowerPointShow.TestFactory = oldFactory; }
        });

        A("N-49", "نسخة عمل لكتاب: إعادة إنشائها لا تكتب فوق نسخة عمل كتاب آخر بالعنوان نفسه", () =>
        {
            string da = Path.Combine(wdir, "wc", "أ"), db = Path.Combine(wdir, "wc", "ب");
            Directory.CreateDirectory(da); Directory.CreateDirectory(db);
            string fa = Path.Combine(da, "دفتر التكرار.pdf"), fb = Path.Combine(db, "دفتر التكرار.pdf");
            TestPdf.Write(fa, 3, "A"); TestPdf.Write(fb, 6, "B");
            var shelf = AddShelf("رف نسخ العمل", null, checkpoint: false);
            var books = AddBooks(new[] { fa, fb }, shelf, checkpoint: false);
            try
            {
                if (books.Count != 2) return "لم يُضف الكتابان";
                var wa = CreateWorkCopy(books[0], null);
                var wb = CreateWorkCopy(books[1], null);
                if (wa == null || wb == null) return "تعذّر إنشاء نسختي العمل";
                if (string.Equals(wa.LocalPath, wb.LocalPath, StringComparison.OrdinalIgnoreCase)) return "النسختان على ملف واحد من البداية";
                byte[] before = File.ReadAllBytes(wa.LocalPath);
                File.Delete(wb.LocalPath);                       // ملف نسخة العمل الثانية ضاع (حُذف أو نُقل)
                var wb2 = CreateWorkCopy(books[1], wb);          // «محرر الصفحات» يعيد إنشاءها
                if (wb2 == null) return "تعذّرت إعادة الإنشاء";
                byte[] after = File.ReadAllBytes(wa.LocalPath);
                if (!before.AsSpan().SequenceEqual(after)) return "نسخة عمل الكتاب الأول استُبدل محتواها بمحتوى الكتاب الثاني";
                return string.Equals(wb2.LocalPath, wa.LocalPath, StringComparison.OrdinalIgnoreCase) ? "النسختان صارتا على ملف واحد" : null;
            }
            finally
            {
                var ids = books.Select(b => b.Id).ToHashSet();
                _library.Books.RemoveAll(b => ids.Contains(b.Id) || (b.WorkCopyOf != null && ids.Contains(b.WorkCopyOf)));
                _library.Shelves.RemoveAll(x => x.Id == shelf.Id);
                _deletedKeys.Clear(); RebuildShelf();
            }
        });

        A("N-42", "تراجع بعد مزامنة نوشن: معرّفات الصفوف التي أنشأتها المزامنة لا تضيع (فلا تتكرر الصفوف)", () =>
        {
            var t = new Topic { Name = "موضوع نوشن الفحص", Notion = new NotionTopicLink { Layout = NotionSync.CurrentLayout, PageId = "tp42", CoursesDbId = "cdb42", CoursesDsId = "cds42" } };
            var t2 = new Topic { Name = "موضوع يُربط بعد اللقطة" };
            var c = new Course { Id = "c42", Name = "دورة 42", TopicId = t.Id };
            var g = new LectureGroup { Id = "g42", Name = "محاضرة 42" };
            g.Videos.Add(new VideoItem { Path = Path.Combine(wdir, "n42.mp4"), Title = "n42" });
            c.Groups.Add(g);
            var cB = new Course { Id = "c42b", Name = "دورة 42 ب", TopicId = t2.Id };
            _library.Topics.Add(t); _library.Topics.Add(t2); _library.Courses.Add(c); _library.Courses.Add(cB);
            try
            {
                _undo.Clear();
                Checkpoint("إعادة تسمية");
                c.Name = "دورة 42 (معدّلة)";
                // مزامنة نوشن التلقائية بعد اللقطة: أنشأت صف الدورة والمحاضرة ومربع الفيديو
                c.NotionPageId = "cp42"; c.NotionDsId = "cds42"; c.NotionLecturesDbId = "ldb42"; c.NotionLecturesDsId = "lds42";
                g.NotionPageId = "gp42"; g.NotionDsId = "lds42"; g.NotionNotesBlockId = "nb42"; g.Videos[0].NotionBlockId = "vb42";
                // وموضوع رُبط بنوشن بعد اللقطة: التراجع عنه يجب أن يفكّه كاملًا
                t2.Notion = new NotionTopicLink { Layout = NotionSync.CurrentLayout, PageId = "tp42b", CoursesDbId = "cdb42b", CoursesDsId = "cds42b" };
                cB.NotionPageId = "cp42b"; cB.NotionDsId = "cds42b";
                UndoLast();
                var c2 = _library.Courses.FirstOrDefault(x => x.Id == "c42");
                var cB2 = _library.Courses.FirstOrDefault(x => x.Id == "c42b");
                var tB2 = _library.Topics.FirstOrDefault(x => x.Id == t2.Id);
                if (c2 == null || cB2 == null || tB2 == null) return "عناصر الفحص ضاعت بعد التراجع";
                if (c2.Name != "دورة 42") return "التراجع لم يُعد الاسم";
                var g2 = c2.Groups.First();
                var lost = new List<string>();
                if (c2.NotionPageId != "cp42" || c2.NotionLecturesDsId != "lds42") lost.Add("صف الدورة");
                if (g2.NotionPageId != "gp42" || g2.NotionNotesBlockId != "nb42") lost.Add("صف المحاضرة");
                if (g2.Videos[0].NotionBlockId != "vb42") lost.Add("مربع الفيديو");
                if (lost.Count > 0) return "ضاع بعد التراجع: " + string.Join("، ", lost) + " ⇒ المزامنة التالية تنشئ صفوفًا مكررة";
                return tB2.Notion == null && cB2.NotionPageId == null ? null : "ربط موضوع أُنشئ بعد اللقطة بقي بعد التراجع عنه";
            }
            finally
            {
                _library.Courses.RemoveAll(x => x.Id is "c42" or "c42b");
                _library.Topics.RemoveAll(x => x.Id == t.Id || x.Id == t2.Id);
                _undo.Clear(); _deletedKeys.Clear(); RebuildTree();
            }
        });

        A("N-43", "دورة وُسم صفها في نوشن «اتشال من مسار» ثم عادت إلى الموضوع: يعود صفها ويتحدّث", () =>
        {
            var fake = new NotionFake();
            NotionClient.TestHandler = fake;
            string rootPage = fake.AddRootPage("مسار");
            string oldToken = _settings.NotionTokenProtected;
            string? oldParent = _settings.NotionParentPage;
            var stateBackup = _notionState;
            _settings.NotionToken = fake.Token;
            _settings.NotionParentPage = "https://www.notion.so/ws/Masar-" + rootPage.Replace("-", "");
            _notionState = new NotionState();
            var t = new Topic { Name = "موضوع الإرجاع" };
            var c = new Course { Id = "c43", Name = "دورة تعود", TopicId = t.Id };
            var g = new LectureGroup { Id = "g43", Name = "محاضرة تعود" };
            g.Videos.Add(new VideoItem { Path = Path.Combine(wdir, "n43.mp4"), Title = "n43", DurationMs = 60_000 });
            c.Groups.Add(g);
            _library.Topics.Add(t); _library.Courses.Add(c);
            RebuildTree();
            bool Sync(string what, Func<NotionSync, CancellationToken, Task> op)
            {
                Until(() => !_notionBusy, 15_000);
                var task = RunNotionAsync(what, op, quiet: true);
                return Until(() => task.IsCompleted, 40_000) && !task.IsFaulted && task.Result;
            }
            string? Status(string? pageId) => pageId != null && fake.Pages.TryGetValue(pageId, out var pg) ? pg.Props[NotionSync.CStatus]?["select"]?["name"]?.GetValue<string>() : null;
            try
            {
                if (!Sync("إنشاء", (s, ct) => s.CreateTopicAsync(t, rootPage, ct)) || c.NotionPageId == null || g.NotionPageId == null)
                    return "تعذّر إنشاء القاعدة على نوشن الوهمي: " + string.Join(" | ", _notionLog.TakeLast(2));
                _library.Courses.Remove(c);                      // حُذفت الدورة (أو نُقلت خارج الموضوع)
                if (!Sync("بعد الحذف", (s, ct) => s.SyncTopicAsync(t, ct))) return "مزامنة ما بعد الحذف فشلت: " + string.Join(" | ", _notionLog.TakeLast(2));
                if (Status(c.NotionPageId) != NotionSync.Removed) return "الصف لم يُوسم «اتشال من مسار» بعد الحذف (شرط الفحص): " + Status(c.NotionPageId);
                _library.Courses.Add(c);                         // عادت (تراجع عن الحذف)
                if (!Sync("بعد العودة", (s, ct) => s.SyncTopicAsync(t, ct))) return "مزامنة ما بعد العودة فشلت: " + string.Join(" | ", _notionLog.TakeLast(2));
                var bad = new List<string>();
                if (Status(c.NotionPageId) == NotionSync.Removed) bad.Add("صف الدورة ما زال «اتشال من مسار»");
                if (Status(g.NotionPageId) == NotionSync.Removed) bad.Add("صف المحاضرة ما زال «اتشال من مسار»");
                return bad.Count == 0 ? null : string.Join(" | ", bad) + " — والدورة موجودة في «مسار»";
            }
            finally
            {
                Until(() => !_notionBusy, 15_000);
                NotionClient.TestHandler = null;
                _settings.NotionTokenProtected = oldToken;
                _settings.NotionParentPage = oldParent;
                _notionState = stateBackup;
                _library.Courses.RemoveAll(x => x.Id == "c43");
                _library.Topics.RemoveAll(x => x.Id == t.Id);
                _deletedKeys.Clear(); RebuildTree();
            }
        });

        A("N-37", "كتاب مفتوح في مكتبتك يدخل أول حصة لمجموعة: يُفتح ملفه في مكتبة الحصص (لا «ملف الكتاب غير موجود»)", () =>
        {
            string tdir = Path.Combine(wdir, "n37");
            string teachPath = Path.Combine(tdir, "حصصي", "حصصي" + Storage.LibraryExtension);
            string myPath = Path.Combine(tdir, "مكتبتي", "مكتبة الكتاب" + Storage.LibraryExtension);
            Directory.CreateDirectory(Path.GetDirectoryName(teachPath)!); Directory.CreateDirectory(Path.GetDirectoryName(myPath)!);
            string pdf = Path.Combine(tdir, "كتاب يُحمل.pdf");
            TestPdf.Write(pdf, 4, "Carried");
            var teach = new CourseLibrary { Name = "حصصي" };
            teach.Classes.Add(new ClassGroup { Name = "فصل الحمل" });
            Storage.SaveLibrary(teachPath, teach);
            var mine = new CourseLibrary { Name = "مكتبة الكتاب" };
            var shelf = new Shelf { Name = "كتبي" };
            mine.Shelves.Add(shelf);
            var book = new Book { Title = "كتاب يُحمل", Path = pdf, LocalPath = pdf, ShelfId = shelf.Id, PageCount = 4 };
            mine.Books.Add(book);
            Storage.SaveLibrary(myPath, mine);
            string? origTeach = SmokeTeachingLibraryPath;
            string? origReturn = LessonReturnLibrary;
            string? fail = null;
            try
            {
                SmokeTeachingLibraryPath = teachPath; LessonReturnLibrary = null; _teachCache = null;
                if (!RunTask(() => SwitchLibraryQuietAsync(myPath, remember: false))) return "تعذّر فتح مكتبة الفحص";
                var tb = _library.Books.FirstOrDefault(b => b.Id == book.Id);
                if (tb == null) return "الكتاب ليس في المكتبة بعد فتحها";
                OpenBook(tb, 2);
                if (!Until(() => ReaderShown && _currentBook == tb, 30_000)) return "الكتاب لم يُفتح في مكتبته";
                StudySession? started = null;
                if (!RunTask(async () => started = await StartClassAsync(TeachingView.Classes.First(x => x.Name == "فصل الحمل"))) || started == null || !IsTeachingLibrary)
                    return "الحصة لم تبدأ في مكتبة الحصص";
                var carried = _library.Books.FirstOrDefault(b => b.Title == "كتاب يُحمل");
                if (carried == null) fail = "الكتاب لم يدخل مكتبة الحصص";
                else if (!File.Exists(BookFile(carried))) fail = $"الكتاب دخل مكتبة الحصص بلا ملف (المسار المحلي: «{carried.LocalPath}») ⇒ «ملف الكتاب غير موجود»";
                else if (!started.Tabs.Concat(started.Items ?? new()).Any(x => x.Kind == WorkTab.BookKind && x.Ref == carried.Id)) fail = "تبويب الكتاب ليس في الحصة";
                RunTask(() => FinishLessonAsync(started, null, null, null));
                return fail;
            }
            finally
            {
                if (IsTeachingLibrary) RunTask(LeaveTeachingAsync);
                LessonReturnLibrary = origReturn;
                SmokeTeachingLibraryPath = origTeach;
                _teachCache = null;
                try { CloseAllTabs(); } catch { }
                if (!SamePath(_libraryPath, libPath)) RunTask(() => SwitchLibraryQuietAsync(libPath, remember: false));
            }
        });
    }

    /// <summary>فحص «ليّن» خارج فحوص التدقيق الأولى (داخل فحوص القارئ والسبورة): يطبع نتيجته بالصيغة نفسها، ولا يُسقط التشغيل إلا في الوضع الصارم.</summary>
    internal static void AuditSoft(string id, string what, Func<string?> check)
    {
        string? why;
        try { why = check(); }
        catch (Exception ex) { why = ex.GetType().Name + ": " + ex.Message; }
        Console.WriteLine(why == null ? $"AUDIT {id}: PASS — {what}" : $"AUDIT {id}: FAIL — {what} — {why}");
        if (why != null && AuditStrict) throw new Exception($"audit check {id} failed: {why}");
    }

    /// <summary>فحوص الجولة الرابعة داخل صفحة القارئ (السبورة مفتوحة): تترك الصفحة كما كانت.</summary>
    private void RunRound4JsChecks(Func<string, string> Js, Func<Func<bool>, int, bool> Until)
    {
        const string Png = "'data:image/svg+xml;base64,'+btoa('<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"40\" height=\"30\"><rect width=\"40\" height=\"30\" fill=\"#1971c2\"/></svg>')";

        AuditSoft("N-12", "الموازنة: معادلة موزونة بمعامل كسري (1/2) تُعدّ موزونة", () =>
        {
            string r = Js("(()=>{const C=masar.sciTest().Chem;try{return String(C.isBalanced('H2 + 1/2 O2 -> H2O'))+'|'+String(C.isBalanced('H2 + 1/3 O2 -> H2O'))}catch(e){return 'err:'+e.message}})()");
            return r == "true|false" ? null : "النتيجة: " + r;
        });

        AuditSoft("N-14", "خط الأعداد بمدى أكبر من 200 (أثناء الكتابة يمرّ بأرقام كبيرة): يُرفض برسالة ولا يُرسم", () =>
        {
            Js("window.__r4n=null;(async()=>{const r={};try{const S=masar.sciTest().Sci;const t0=performance.now();" +
               "try{await S.render({k:'shape',type:'numline',p:{...S.defaults('numline'),from:0,to:5000}},'#111');r.huge='drawn'}catch(e){r.huge='rejected'}" +
               "r.ms=Math.round(performance.now()-t0);" +
               "try{const ok=await S.render({k:'shape',type:'numline',p:{...S.defaults('numline'),from:-5,to:5}},'#111');r.normal=!!(ok&&ok.url)}catch(e){r.normal=false}" +
               "}catch(e){r.err=String(e&&e.message||e)}window.__r4n=r})();'ok'");
            if (!Until(() => Js("String(!!window.__r4n)") == "true", 30_000)) return "لم ينتهِ (القارئ تجمّد؟)";
            string res = Js("JSON.stringify(window.__r4n)");
            return res.Contains("\"huge\":\"rejected\"") && res.Contains("\"normal\":true") && !res.Contains("\"err\"") ? null : res;
        });

        AuditSoft("N-13", "شكل الكسر بخيار «أرقام عربية»: البسط والمقام بأرقام عربية في الدائرة والشريط", () =>
        {
            Js("window.__r4f=null;(async()=>{const r={};try{const S=masar.sciTest().Sci;" +
               "const txt=async shape=>{const o=await S.render({k:'shape',type:'fraction',p:{...S.defaults('fraction'),n:12,k:10,shape,label:true,ar:true}},'#111');" +
               "return decodeURIComponent(escape(atob(o.url.split(',')[1])))};" +
               "const bar=await txt('bar'),pie=await txt('circle');" +
               "r.bar=bar.includes('١٠ / ١٢');r.pie=pie.includes('١٠ / ١٢');" +
               "}catch(e){r.err=String(e&&e.message||e)}window.__r4f=r})();'ok'");
            if (!Until(() => Js("String(!!window.__r4f)") == "true", 20_000)) return "لم ينتهِ";
            string res = Js("JSON.stringify(window.__r4f)");
            return res == "{\"bar\":true,\"pie\":true}" ? null : res;
        });

        AuditSoft("B-1401a", "أداة علمية تُفتح قبل اكتمال إدراج سابق: لا يغلقها اكتمال ذلك الإدراج", () =>
        {
            Js("window.__r4a=null;(async()=>{const r={};try{const S=masar.sciTest().Sci,A=S.apps,I=masar.inkTest().Ink;const png=" + Png + ";" +
               "A.frame('أداة أولى','①',[],document.createElement('div'));" +
               "const p=A.insert({app:'r4a'},png,null,200);" +
               "const second=A.frame('أداة ثانية','②',[],document.createElement('div'));" +
               "const it=await p;" +
               "r.secondOpen=A.win===second&&document.body.contains(second);" +
               "A.close();" +
               "if(it){const key=[...I.surfaces.keys()].find(k=>I.doc.items(k).some(i=>i.id===it.id));if(key)I.edit(key,items=>items.filter(i=>i.id!==it.id));r.placed=true}" +
               "}catch(e){r.err=String(e&&e.message||e)}window.__r4a=r})();'ok'");
            if (!Until(() => Js("String(!!window.__r4a)") == "true", 20_000)) return "لم ينتهِ";
            string res = Js("JSON.stringify(window.__r4a)");
            return res.Contains("\"secondOpen\":true") && res.Contains("\"placed\":true") && !res.Contains("\"err\"") ? null : res;
        });

        AuditSoft("B-1401b", "إدراج علمي: العنصر يوضع على الصفحة التي كانت أمامك لحظة الضغط، لا التي صارت حالية أثناء الانتظار", () =>
        {
            Js("window.__r4b=null;(async()=>{const r={};try{const S=masar.sciTest().Sci,A=S.apps,I=masar.inkTest().Ink,B=masar.boardTest();const png=" + Png + ";" +
               "const raf=()=>new Promise(q=>requestAnimationFrame(()=>requestAnimationFrame(q)));" +
               "const cur0=B.cur,n0=B.total;" +
               "B.addPage();await raf();await raf();" +
               "const added=B.cur;const addedId=B.curPage().id;r.addedHasSurface=I.surfaces.has(addedId);" +
               "B.goTo(cur0,true);await raf();" +
               "const target=B.curSurface().key;r.distinct=target!==addedId;" +
               "const p=A.store({app:'r4b'},png,null,200);" +
               "B.cur=added;" +
               "const it=await p;" +
               "const key=[...I.surfaces.keys()].find(k=>I.doc.items(k).some(i=>i.id===it.id));" +
               "r.same=key===target;" +
               "if(key)I.edit(key,items=>items.filter(i=>i.id!==it.id));" +
               "B.cur=added;B.removePage();await raf();B.goTo(cur0,true);await raf();" +
               "r.pages=B.total===n0;" +
               "}catch(e){r.err=String(e&&e.message||e)}window.__r4b=r})();'ok'");
            if (!Until(() => Js("String(!!window.__r4b)") == "true", 20_000)) return "لم ينتهِ";
            string res = Js("JSON.stringify(window.__r4b)");
            if (res.Contains("\"err\"") || !res.Contains("\"pages\":true")) return res;
            if (!res.Contains("\"addedHasSurface\":true") || !res.Contains("\"distinct\":true")) return "الفحص لم يستطع تجهيز صفحتين مختلفتين: " + res;
            return res.Contains("\"same\":true") ? null : "العنصر ذهب إلى الصفحة التي صارت حالية أثناء الانتظار: " + res;
        });

        AuditSoft("B-1401c", "صفحة أخيرة قصيرة اختيرت بالنقر: تبقى هي «الحالية» بعد تمرير عارض، فيوضع الإدراج عليها", () =>
        {
            Js("window.__r4d=null;(async()=>{const r={};try{const S=masar.sciTest().Sci,A=S.apps,I=masar.inkTest().Ink,B=masar.boardTest();const png=" + Png + ";" +
               "const sl=ms=>new Promise(q=>setTimeout(q,ms));" +
               "const cur0=B.cur,n0=B.total;" +
               "const p=B.addPage({w:1600,h:160},B.total);await sl(700);" +                    // صفحة قصيرة في الآخر: لا تصل إلى خط التتبع (40% من الارتفاع)
               "const last=B.total;r.onLast=B.cur===last&&B.curPage().id===p.id;" +
               "const sc=B.scroller,div=B.pagesEl.children[last-1];" +
               "r.short=div.offsetTop>sc.scrollTop+sc.clientHeight*0.4;" +                      // شرط الفحص: خط التتبع فوق الصفحة الأخيرة
               "sc.scrollTop=Math.max(0,sc.scrollTop-2);sc.dispatchEvent(new Event('scroll'));await sl(120);" +   // تمرير عارض (بكسلان)
               "r.stays=B.cur===last;" +
               "const it=await A.store({app:'r4d'},png,null,120);" +
               "const key=[...I.surfaces.keys()].find(k=>I.doc.items(k).some(i=>i.id===it.id));r.placed=key===p.id;" +
               "if(key)I.edit(key,items=>items.filter(i=>i.id!==it.id));" +
               "sc.scrollTop=0;sc.dispatchEvent(new Event('scroll'));await sl(120);r.tracks=B.cur===1;" +     // تمرير حقيقي بعيدًا: التتبع العادي يعود
               "B.goTo(last,true);await sl(300);B.removePage();await sl(300);B.goTo(Math.min(cur0,B.total),true);await sl(500);" +
               "r.pages=B.total===n0;" +
               "}catch(e){r.err=String(e&&e.message||e)}window.__r4d=r})();'ok'");
            if (!Until(() => Js("String(!!window.__r4d)") == "true", 30_000)) return "لم ينتهِ";
            string res = Js("JSON.stringify(window.__r4d)");
            if (res.Contains("\"err\"") || !res.Contains("\"pages\":true")) return res;
            if (!res.Contains("\"onLast\":true") || !res.Contains("\"short\":true")) return "الفحص لم يستطع تجهيز صفحة أخيرة قصيرة: " + res;
            return res.Contains("\"stays\":true") && res.Contains("\"placed\":true") && res.Contains("\"tracks\":true") ? null : "الصفحة الحالية تغيّرت بتمرير عارض: " + res;
        });

        AuditSoft("N-05", "عنصر شرح فيه رابط صورة خارجي (من ملف غير موثوق) لا يُحمَّل من الشبكة", () =>
        {
            Js("window.__r4c=null;(async()=>{const r={};try{const I=masar.inkTest().Ink,B=masar.boardTest(),key=B.curSurface().key;" +
               "const raf=()=>new Promise(q=>requestAnimationFrame(()=>requestAnimationFrame(q)));" +
               "const it=I.add(key,{t:'image',img:'https://evil.test/track.png',x:10,y:10,w:40,h:30});await raf();" +
               "r.ext=[...document.querySelectorAll('image,img')].some(e=>((e.getAttribute('href')||e.getAttributeNS('http://www.w3.org/1999/xlink','href')||e.getAttribute('src')||'')).startsWith('https://evil.test'));" +
               "I.edit(key,items=>items.filter(i=>i.id!==it.id));await raf();" +
               "}catch(e){r.err=String(e&&e.message||e)}window.__r4c=r})();'ok'");
            if (!Until(() => Js("String(!!window.__r4c)") == "true", 20_000)) return "لم ينتهِ";
            string res = Js("JSON.stringify(window.__r4c)");
            return res == "{\"ext\":false}" ? null : res;
        });

        RunRound4ReviewJsChecks(Js, Until);
    }

    /// <summary>آخر فحص في التشغيل كله: سقوط عملية عرض القارئ (ذاكرة، ملف PDF مُعدّ) ثم فتح كتاب من جديد.</summary>
    internal void RunRound4CrashCheck()
    {
        if (!ReaderPane.Available || !HasLibrary) { Console.WriteLine("AUDIT note N-16: القارئ غير متاح — لم يُنفَّذ"); return; }
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(20); } return cond(); }
        AuditSoft("B-906", "ملف PDF فيه مجرى مضغوط يتمدد فوق الحد (قنبلة ضغط): يُرفض المجرى ولا تُستنزف الذاكرة", () =>
        {
            string dir = Path.Combine(Path.GetTempPath(), "masar-bomb-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(dir);
            try
            {
                string pdf = Path.Combine(dir, "مجرى متمدد.pdf");
                File.WriteAllBytes(pdf, ObjStmPdf(3_000_000));   // بنية الملف كلها داخل مجرى كائنات مضغوط يتمدد إلى 3 ميجابايت
                var pane = EnsureReader();
                var ready = pane.EnsureReadyAsync();
                if (!Until(() => ready.IsCompleted, 40_000) || ready.IsFaulted) return "القارئ لم يجهز";
                ReaderPane.JobResult? Compose(string name)
                {
                    var t = pane.ComposeAsync(new[] { new ReaderPane.ComposePart(Pdf: pdf) }, Path.Combine(dir, name), "فحص", null, CancellationToken.None);
                    return Until(() => t.IsCompleted, 90_000) && !t.IsFaulted ? t.Result : null;
                }
                bool Eval(string js) { var t = pane.EvalAsync(js); return Until(() => t.IsCompleted, 15_000); }
                // بالحد الافتراضي (512 ميجابايت): ملف سليم يُعالَج
                var normal = Compose("normal.pdf");
                if (normal is not { Ok: true, Pages: 1 }) return "الملف بالحد الافتراضي لم يُعالَج: " + (normal?.Error ?? "لم ينتهِ");
                // بحد 256 كيلوبايت: المجرى (3 ميجابايت بعد الفك) يتجاوزه ⇒ يُرفض ولا يُفك كله
                if (!Eval("window.__pdfLibMaxInflate=262144;1")) return "تعذّر ضبط الحد";
                ReaderPane.JobResult? small;
                try { small = Compose("small.pdf"); } finally { Eval("delete window.__pdfLibMaxInflate;1"); }
                if (small == null) return "المعالجة بالحد الصغير لم تنتهِ";
                Console.WriteLine("AUDIT note B-906: بالحد الصغير — " + (small.Ok ? "قُبل" : "رُفض: " + small.Error));
                return !small.Ok ? null : "مجرى تمدد فوق الحد ولم يُرفض";
            }
            finally { try { Directory.Delete(dir, recursive: true); } catch { } }
        });

        AuditSoft("N-16", "سقوط عملية عرض القارئ: القارئ يُستعاد والكتاب يُفتح من جديد", () =>
        {
            string dir = Path.Combine(Path.GetTempPath(), "masar-crash-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(dir);
            string pdf = Path.Combine(dir, "كتاب السقوط.pdf");
            TestPdf.Write(pdf, 3, "Crash");
            var shelf = AddShelf("رف السقوط", null, checkpoint: false);
            var books = AddBooks(new[] { pdf }, shelf, checkpoint: false);
            try
            {
                if (books.Count != 1) return "لم يُضف كتاب الفحص";
                var b = books[0];
                OpenBook(b, 1);
                if (!Until(() => ReaderShown && _currentBook == b && _reader!.Info?.Pages == 3, 40_000)) return "الكتاب لم يُفتح قبل الاختبار";
                try { _ = _reader!.Web.CoreWebView2.CallDevToolsProtocolMethodAsync("Page.crash", "{}"); } catch (Exception ex) { return "تعذّر إسقاط عملية العرض: " + ex.Message; }
                Until(() => false, 4000);
                try { CloseReader(showHome: true); } catch (Exception ex) { Console.WriteLine("AUDIT note N-16: إغلاق القارئ بعد السقوط رمى " + ex.GetType().Name); }
                Until(() => false, 500);
                try { OpenBook(b, 2); } catch (Exception ex) { return "فتح الكتاب بعد السقوط رمى: " + ex.GetType().Name + " — " + ex.Message; }
                bool ok = Until(() => ReaderShown && _currentBook == b && _reader?.Info?.Pages == 3 && _reader.Current?.Page == 2, 45_000);
                return ok ? null : "بعد سقوط عملية العرض لم يُفتح الكتاب من جديد (القارئ ميت حتى إعادة تشغيل البرنامج)";
            }
            finally
            {
                try { CloseReader(showHome: true); } catch { }
                var ids = books.Select(x => x.Id).ToHashSet();
                _library.Books.RemoveAll(x => ids.Contains(x.Id));
                _library.Shelves.RemoveAll(x => x.Id == shelf.Id);
                _deletedKeys.Clear();
                try { RebuildShelf(); } catch { }
                try { Directory.Delete(dir, recursive: true); } catch { }
            }
        });
    }

    /// <summary>ملف WAV صامت (8 كيلوهرتز، أحادي، 8 بت) بالمدة المطلوبة — لفحوص التشغيل.</summary>
    private sealed class SilentProgress : IProgress<string> { public void Report(string value) { } }

    /// <summary>
    /// ملف PDF صغير بنيته كلها (الفهرس والصفحات) داخل «مجرى كائنات» مضغوط يتمدد عند الفك إلى padBytes من المسافات —
    /// صورة مصغّرة من «قنبلة الضغط».
    /// </summary>
    private static byte[] ObjStmPdf(int padBytes)
    {
        const string o2 = "<< /Type /Catalog /Pages 3 0 R >>", o3 = "<< /Type /Pages /Kids [4 0 R] /Count 1 >>", o4 = "<< /Type /Page /Parent 3 0 R /MediaBox [0 0 200 200] >>";
        int off3 = o2.Length + 1, off4 = off3 + o3.Length + 1;
        string header = $"2 0 3 {off3} 4 {off4} ";
        byte[] inner = Encoding.ASCII.GetBytes(header + o2 + "\n" + o3 + "\n" + o4 + "\n" + new string(' ', padBytes));
        using var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true)) z.Write(inner, 0, inner.Length);
        using var pdf = new MemoryStream();
        void W(string s) { byte[] b = Encoding.ASCII.GetBytes(s); pdf.Write(b, 0, b.Length); }
        W("%PDF-1.5\n");
        W($"1 0 obj\n<< /Type /ObjStm /N 3 /First {header.Length} /Length {packed.Length} /Filter /FlateDecode >>\nstream\n");
        packed.Position = 0; packed.CopyTo(pdf);
        W("\nendstream\nendobj\ntrailer\n<< /Root 2 0 R /Size 5 >>\nstartxref\n0\n%%EOF\n");
        return pdf.ToArray();
    }

    private static void WriteSilentWav(string path, int seconds)
    {
        const int rate = 8000;
        int n = rate * seconds;
        using var fs = new FileStream(path, FileMode.Create);
        using var w = new BinaryWriter(fs);
        w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + n); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate); w.Write((short)1); w.Write((short)8);
        w.Write(Encoding.ASCII.GetBytes("data")); w.Write(n);
        var buf = new byte[n];
        Array.Fill(buf, (byte)0x80);
        w.Write(buf);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private List<WeakReference> TipControlsUnder(Control root)
    {
        var list = new List<WeakReference>();
        var stack = new Stack<Control>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var c = stack.Pop();
            foreach (Control ch in c.Controls) stack.Push(ch);
            if (c != root && !string.IsNullOrEmpty(_toolTip.GetToolTip(c))) list.Add(new WeakReference(c));
        }
        return list;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CountDisposedAlive(List<WeakReference> refs) => refs.Count(w => w.Target is Control { IsDisposed: true });

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CountLive(List<WeakReference> refs) => refs.Count(w => w.Target is Control { IsDisposed: false });
}
