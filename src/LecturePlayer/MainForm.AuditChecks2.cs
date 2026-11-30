using System.IO.Compression;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// فحوص السيناريوهات (المجموعة الثانية): سيناريوهات كانت محكومة بقراءة الكود فقط في Audit/14–16، وإصلاحات بلا فحص.
/// المعرّف «S-…» لسيناريو، و«B-…» لإصلاح. تعمل داخل مكتبة التدقيق المعزولة.
/// </summary>
internal sealed partial class MainForm
{
    private void RunAuditScenarioChecks(Action<string, string, Func<string?>> A, string dir, string libPath, Func<Func<Task>, bool> RunTask)
    {
        var t0 = DateTime.UtcNow.AddHours(-3);
        CourseLibrary Lib(params Course[] cs) { var l = new CourseLibrary(); l.Courses.AddRange(cs); return l; }
        Course Crs(string id, string name, params VideoItem[] vs) => new() { Id = id, Name = name, Groups = { new LectureGroup { Id = "g-" + id, Name = "م", Videos = vs.ToList() } } };
        VideoItem Vid(string file, long pos = 0, DateTime? at = null) => new() { Path = @"C:\audit\" + file, Title = file, DurationMs = 100_000, LastPositionMs = pos, UpdatedUtc = at ?? t0 };

        // ---------- بيانات بحتة ----------
        A("S-NAT", "الترتيب الطبيعي: Part 2 قبل Part 10، والأصفار البادئة", () =>
        {
            var c = NaturalComparer.Instance;
            return c.Compare("Part 2", "Part 10") < 0 && c.Compare("Part 010", "Part 9") > 0 && c.Compare("a", "b") < 0 ? null : "ترتيب خاطئ";
        });
        A("S-URL", "نص يبدأ بشرطة أو بلا مخطط ليس رابطًا", () =>
            !MediaFiles.IsUrl("-o x http://a.com") && !MediaFiles.IsUrl("example.com/x") && MediaFiles.IsUrl("https://a.com/b") ? null : "IsUrl قبل نصًا ليس رابطًا");
        A("S-M3U-SCHEMES", "روابط البث: الشبكية فقط", () =>
        {
            string[] ok = { "http://a/b", "HTTPS://a/b", "rtsp://a/b", "rtmp://a/b", "udp://239.0.0.1:1234", "srt://a:9000" };
            string?[] bad = { null, "", "a/b", "file:///C:/x.mp3", @"C:\x.mp3", @"\\server\share\x.mp4", "smb://h/s", "dshow://", "screen://", "javascript:alert(1)" };
            var wrong = ok.Where(u => !M3u.IsAllowedUrl(u)).Concat(bad.Where(u => M3u.IsAllowedUrl(u)).Select(u => u ?? "null")).ToList();
            return wrong.Count == 0 ? null : string.Join(" , ", wrong);
        });
        A("S-MERGE-OLDER", "نسخة أقدم من المكتبة لا تكتب فوق حالة أحدث محليًا", () =>
        {
            var local = Lib(Crs("c", "د", Vid("a.mp4", 9000, t0.AddMinutes(30)))); var remote = Lib(Crs("c", "د", Vid("a.mp4", 100, t0)));
            LibrarySync.Merge(local, remote);
            return local.AllVideos.First().LastPositionMs == 9000 ? null : "الموضع رجع إلى " + local.AllVideos.First().LastPositionMs;
        });
        A("S-MERGE-NEW", "دورة أضافها جهاز آخر تُضاف، ودورتان بالاسم نفسه تبقيان", () =>
        {
            var local = Lib(Crs("c1", "الاسم", Vid("a.mp4"))); var remote = Lib(Crs("c1", "الاسم", Vid("a.mp4")), Crs("c2", "الاسم", Vid("b.mp4")));
            LibrarySync.Merge(local, remote);
            return local.Courses.Count == 2 && local.Courses.All(c => c.Name == "الاسم") ? null : "عدد الدورات " + local.Courses.Count;
        });
        A("S-TOMB-VIDEO", "علامة حذف فيديو من جهاز آخر تحذفه هنا", () =>
        {
            var keep = Vid("keep.mp4"); var gone = Vid("gone.mp4");
            var local = Lib(Crs("c", "د", keep, gone)); var remote = Lib(Crs("c", "د", Vid("keep.mp4")));
            remote.Deleted[LibrarySync.VideoKey(gone)] = DateTime.UtcNow;
            LibrarySync.Merge(local, remote);
            return local.AllVideos.Count() == 1 && local.AllVideos.First().Path == keep.Path ? null : "بقي " + local.AllVideos.Count() + " فيديو";
        });
        A("S-TOMB-KEPT", "التراجع عن الحذف (علامة إبقاء أحدث) يتغلب على علامة حذف أقدم", () =>
        {
            var local = Lib(Crs("c", "د", Vid("a.mp4"))); var remote = Lib();
            remote.Deleted["c:c"] = DateTime.UtcNow.AddMinutes(-10);
            local.Kept["c:c"] = DateTime.UtcNow;
            LibrarySync.Merge(local, remote);
            return local.Courses.Count == 1 ? null : "الدورة حُذفت مع أنها أُعيدت بعد الحذف";
        });
        A("S-TOMB-NEWER-DELETE", "حذف أحدث من علامة الإبقاء يُنفَّذ", () =>
        {
            var local = Lib(Crs("c", "د", Vid("a.mp4"))); var remote = Lib();
            local.Kept["c:c"] = DateTime.UtcNow.AddMinutes(-10);
            remote.Deleted["c:c"] = DateTime.UtcNow;
            LibrarySync.Merge(local, remote);
            return local.Courses.Count == 0 ? null : "الدورة بقيت مع أن الحذف أحدث";
        });
        A("S-TOMB-PRUNE", "علامات حذف أقدم من 180 يومًا تُنسى", () =>
        {
            var local = Lib(Crs("c", "د", Vid("a.mp4"))); var remote = Lib(Crs("c", "د", Vid("a.mp4")));
            local.Deleted["c:old"] = DateTime.UtcNow.AddDays(-200); local.Deleted["c:recent"] = DateTime.UtcNow.AddDays(-5);
            LibrarySync.Merge(local, remote);
            return !local.Deleted.ContainsKey("c:old") && local.Deleted.ContainsKey("c:recent") ? null : "القديمة باقية أو الحديثة سقطت";
        });
        A("S-BM-UNION", "علامات الفيديو تُجمع من الجهازين، والمحذوفة لا تعود", () =>
        {
            var a = new Bookmark { TimeMs = 1000, Note = "أ" }; var b = new Bookmark { TimeMs = 2000, Note = "ب" }; var x = new Bookmark { TimeMs = 3000, Note = "محذوفة" };
            var lv = Vid("a.mp4", 0, t0); lv.Bookmarks.Add(a);
            var rv = Vid("a.mp4", 500, t0.AddMinutes(5)); rv.Bookmarks.Add(b); rv.Bookmarks.Add(x);
            var local = Lib(Crs("c", "د", lv)); var remote = Lib(Crs("c", "د", rv));
            local.Deleted[LibrarySync.BookmarkKey(x)] = DateTime.UtcNow;
            LibrarySync.Merge(local, remote);
            var notes = local.AllVideos.First().Bookmarks.Select(m => m.Note).OrderBy(n => n).ToList();
            return notes.SequenceEqual(new[] { "أ", "ب" }) ? null : string.Join(",", notes);
        });
        A("S-SLEEP-GAP", "نوم الجهاز لا يضخّم وقت المذاكرة", () =>
        {
            var tr = new SessionTracker(); var now = DateTime.UtcNow; int logged = 0;
            for (int i = 0; i < 40; i++) { now = now.AddSeconds(1); if (tr.Tick(now, true, "c", "g", "v", 1) is { } e) logged += e.Seconds; }
            now = now.AddHours(2);
            if (tr.Tick(now, true, "c", "g", "v", 7200) is { } e2) logged += e2.Seconds;
            for (int i = 0; i < 40; i++) { now = now.AddSeconds(1); if (tr.Tick(now, true, "c", "g", "v", 1) is { } e) logged += e.Seconds; }
            if (tr.Flush(now) is { } last) logged += last.Seconds;
            return logged is >= 60 and <= 120 ? null : $"سُجّل {logged} ثانية (المتوقع نحو 80)";
        });
        A("S-ZIP-TRAVERSAL", "ملف مضغوط بمسار ‎../‎ لا يكتب خارج مجلد الوجهة", () =>
        {
            string zip = Path.Combine(dir, "evil.zip"), dest = Path.Combine(dir, "zip-dest", "in"), outside = Path.Combine(dir, "zip-dest", "evil.txt");
            using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(z.CreateEntry("../evil.txt").Open())) w.Write("x");
                using (var w = new StreamWriter(z.CreateEntry("ok.txt").Open())) w.Write("y");
            }
            try { ShelfShare.Import(zip, dest, new CourseLibrary(), null, libPath); } catch { /* ليس ملف رف: المهم ألا يُكتب شيء خارج الوجهة */ }
            return !File.Exists(outside) ? null : "كُتب ملف خارج مجلد الوجهة";
        });
        A("S-SAVE-CLEAN", "الحفظ لا يترك ملفات مؤقتة ويُقرأ كما كُتب (B-401 جزئيًا: لا يثبت الإفراغ إلى القرص)", () =>
        {
            string d = Path.Combine(dir, "save"); Directory.CreateDirectory(d); string p = Path.Combine(d, "x" + Storage.LibraryExtension);
            var lib = Lib(Crs("c", "دورة", Vid("a.mp4", 1234)));
            Storage.SaveLibrary(p, lib); Storage.SaveLibrary(p, lib);
            var extra = Directory.GetFiles(d).Where(f => !SamePath(f, p)).Select(Path.GetFileName).ToList();
            return extra.Count == 0 && Storage.LoadLibrary(p).AllVideos.First().LastPositionMs == 1234 ? null : "ملفات زائدة: " + string.Join(",", extra);
        });
        A("S-BACKUP-SEPARATE", "مكتبتان بالاسم نفسه في مجلدين: نسخ احتياطية منفصلة", () =>
            !SamePath(Storage.BackupDir(Path.Combine(dir, "one", "م.lpl")), Storage.BackupDir(Path.Combine(dir, "two", "م.lpl"))) ? null : "المجلد نفسه");
        A("B-409", "أحدث نسخة احتياطية تالفة تُتخطّى إلى السليمة قبلها", () =>
        {
            string p = Path.Combine(dir, "bk", "ب" + Storage.LibraryExtension); Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            Storage.SaveLibrary(p, Lib(Crs("c", "سليمة", Vid("a.mp4"))));
            Storage.BackupIfDue(p, force: true);
            string bad = Path.Combine(Storage.BackupDir(p), "2099-01-01_00-00-00" + Storage.LibraryExtension);
            File.WriteAllText(bad, "{ \"courses\": [ {"); File.SetLastWriteTimeUtc(bad, DateTime.UtcNow.AddMinutes(1));
            var good = Storage.LatestGoodBackup(p);
            try { return good is { } g && !SamePath(g.File, bad) && g.Library.Courses.Any(c => c.Name == "سليمة") ? null : "لم تُعَد النسخة السليمة"; }
            finally { try { Directory.Delete(Storage.BackupDir(p), true); } catch { } }
        });
        A("B-411", "نسخة احتياطية مختومة بتاريخ في المستقبل لا تمنع النسخ التالية", () =>
        {
            string p = Path.Combine(dir, "bk2", "ب" + Storage.LibraryExtension); Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            Storage.SaveLibrary(p, Lib(Crs("c", "د", Vid("a.mp4"))));
            Storage.BackupIfDue(p, force: true);
            string bdir = Storage.BackupDir(p);
            foreach (string f in Directory.GetFiles(bdir)) File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddDays(30));
            Thread.Sleep(1100);   // اسم النسخة بالثانية
            Storage.BackupIfDue(p);
            int n = Directory.GetFiles(bdir).Length;
            try { return n == 2 ? null : $"عدد النسخ {n} (المتوقع 2)"; }
            finally { try { Directory.Delete(bdir, true); } catch { } }
        });
        A("S-SETTINGS-MISSING", "ملف إعدادات غير موجود يعطي الإعدادات الافتراضية بلا خطأ", () =>
            Storage.LoadSettingsFrom(Path.Combine(dir, "no-such-settings.json")) != null ? null : "null");

        // ---------- على النافذة، في مكتبة التدقيق ----------
        Course C() => _library.Courses.First(c => c.Id == "ac");
        A("S-DELETE-UNDO", "حذف دورة ثم Ctrl+Z يعيدها بتقدّمها", () =>
        {
            var extra = Crs("del1", "دورة للحذف", new VideoItem { Path = Path.Combine(dir, "del.mp4"), Title = "del", DurationMs = 100_000, LastPositionMs = 55_000, Watched = true, UpdatedUtc = t0 });
            _library.Courses.Add(extra); RebuildTree();
            SelectItem(extra);
            Dialogs.SmokeAnswer = true;
            try { DeleteSelected(); } finally { Dialogs.SmokeAnswer = null; }
            if (_library.Courses.Any(c => c.Id == "del1")) return "الحذف لم يُنفَّذ";
            UndoLast();
            var back = _library.Courses.FirstOrDefault(c => c.Id == "del1");
            bool ok = back != null && back.AllVideos.First().LastPositionMs == 55_000 && back.AllVideos.First().Watched;
            _library.Courses.RemoveAll(c => c.Id == "del1"); RebuildTree();
            return ok ? null : "الدورة لم تعد بتقدّمها";
        });
        A("B-309", "إفلات فيديو على مكان لا يقبل لا يضيف نقطة تراجع", () =>
        {
            _undo.Clear();
            DropVideo(C().Groups[0].Videos[0], null);
            return !_undo.CanUndo ? null : "أُضيفت نقطة تراجع فارغة";
        });
        A("B-212", "إلغاء «دائمًا في الأعلى» والمشغل الصغير مفتوح يُبقي النافذة فوق", () =>
        {
            bool oldMini = _miniMode, oldSetting = _settings.AlwaysOnTop, oldTop = TopMost;
            try { _miniMode = true; _settings.AlwaysOnTop = true; ToggleAlwaysOnTop(); return TopMost && !_settings.AlwaysOnTop ? null : "النافذة نزلت تحت النوافذ"; }
            finally { _miniMode = oldMini; _settings.AlwaysOnTop = oldSetting; TopMost = oldTop; if (_alwaysOnTopItem != null) _alwaysOnTopItem.Checked = oldSetting; }
        });
        A("B-208", "«الطريقة المضمونة»: موضع أقل من موضع المتابعة لا يُحفظ فوقه", () =>
        {
            var v = C().Groups[0].Videos[0];
            try
            {
                _pipeKeepVideo = v; _pipeKeepMs = 60_000;
                bool keeps = KeepsPipeResume(v, 5_000) && !KeepsPipeResume(v, 61_000) && !KeepsPipeResume(C().Groups[0].Videos[1], 5_000);
                return keeps ? null : "الحارس لا يحمي الموضع";
            }
            finally { _pipeKeepVideo = null; }
        });
        A("S-LIVE-LOCAL", "محطة برابط ملف محلي لا تُشغَّل", () =>
        {
            StopPlaybackCore(clearCurrent: true);
            var before = _currentLive;
            PlayLive(new LiveChannel { Name = "محلي", Url = "file:///C:/Windows/win.ini", Kind = LiveKind.Radio });
            bool ok = ReferenceEquals(_currentLive, before);
            if (!ok) StopPlaybackCore(clearCurrent: true);
            HideBanner("live");
            return ok ? null : "شُغِّل الرابط المحلي";
        });
        A("B-307", "طابور قراءة المدد يُفرَّغ عند تبديل المكتبة", () =>
        {
            string other = Path.Combine(dir, "أخرى" + Storage.LibraryExtension);
            Storage.SaveLibrary(other, new CourseLibrary { Name = "أخرى" });
            _probeQueue.Enqueue(C().Groups[0].Videos[0]);
            if (!RunTask(() => SwitchLibraryQuietAsync(other, remember: false))) return "تعذّر التبديل";
            int left = _probeQueue.Count;
            if (!RunTask(() => SwitchLibraryQuietAsync(libPath, remember: false)) || !SamePath(_libraryPath, libPath)) throw new Exception("audit library did not reopen");
            return left == 0 ? null : $"بقي في الطابور {left}";
        });
        A("B-406", "ملف المكتبة تغيّر وهو مقفول: الحفظ يتأجل، ثم يُدمج التغيير ولا يضيع", () =>
        {
            if (!TrySaveLibrary(out _)) return "تعذّر الحفظ الأولي";
            var outside = Storage.LoadLibrary(libPath);
            outside.Courses.Add(Crs("ext406", "من جهاز آخر", Vid("ext406.mp4")));
            Thread.Sleep(1100);
            Storage.SaveLibrary(libPath, outside);
            // الجهاز الآخر ما زال يرفع الملف: وصل نصفه فقط (غير مقروء الآن، لكن الكتابة فوقه ممكنة — وهي ما يجب ألا يحدث)
            string full = File.ReadAllText(libPath);
            string half = full[..(full.Length / 2)];
            File.WriteAllText(libPath, half);
            _dirty = true;
            bool postponed = !TrySaveLibrary(out _);
            bool untouched = File.ReadAllText(libPath) == half;
            File.WriteAllText(libPath, full);   // اكتمل الرفع
            _dirty = true;
            bool saved = TrySaveLibrary(out string? err);
            bool merged = _library.Courses.Any(c => c.Id == "ext406") && Storage.LoadLibrary(libPath).Courses.Any(c => c.Id == "ext406");
            _library.Courses.RemoveAll(c => c.Id == "ext406"); _mergeReadFailures = 0; RebuildTree();
            return postponed && untouched && saved && merged ? null : $"postponed={postponed} untouched={untouched} saved={saved} ({err}) merged={merged}";
        });
    }
}
