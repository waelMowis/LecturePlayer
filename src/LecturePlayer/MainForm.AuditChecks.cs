using System.Diagnostics;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// فحوص التدقيق: كل فحص يعيد إنتاج مشكلة مسجّلة في مجلد Audit (بمعرّفها) ويطبع «AUDIT ‹المعرّف›: PASS/FAIL».
/// الفحوص مستقلة: فشل واحد لا يوقف الباقي، والنتيجة النهائية تُحسم في آخر الدالة.
/// </summary>
internal sealed partial class MainForm
{
    /// <summary>true = أي فشل يُسقط الفحص كله (بعد الإصلاح). false = تسجيل فقط (لإثبات الفشل قبل الإصلاح).</summary>
    internal static bool AuditStrict = true;

    internal void RunAuditChecks()
    {
        var failed = new List<string>();
        int passed = 0;
        void A(string id, string what, Func<string?> check)
        {
            string? why;
            try { why = check(); }
            catch (Exception ex) { why = ex.GetType().Name + ": " + ex.Message; }
            if (why == null) { passed++; Console.WriteLine($"AUDIT {id}: PASS — {what}"); }
            else { failed.Add(id); Console.WriteLine($"AUDIT {id}: FAIL — {what} — {why}"); }
        }
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(20); } return cond(); }
        void Run(Func<Task> f, int ms = 60_000) { var t = f(); if (!Until(() => t.IsCompleted, ms)) throw new Exception("timed out"); if (t.IsFaulted) throw t.Exception!.GetBaseException(); }

        string origLib = _libraryPath;
        string dir = Path.Combine(Path.GetTempPath(), "masar-audit-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        string libPath = Path.Combine(dir, "تدقيق" + Storage.LibraryExtension);
        string? samples = SmokeTest.RepoPath(Path.Combine("tests", "formats"));
        var t0 = DateTime.UtcNow.AddHours(-2);
        try
        {
            // ---------- فحوص بيانات بحتة (بلا واجهة) ----------
            A("B-203", "وقت المذاكرة لمقاطع أقصر من 30 ثانية لا يضيع", () =>
            {
                var tr = new SessionTracker(); var now = DateTime.UtcNow; int logged = 0;
                foreach (string clip in new[] { "a", "b", "c" })
                    for (int i = 0; i <= 20; i++) { now = now.AddSeconds(1); if (tr.Tick(now, true, "c1", "g1", clip, 1) is { } e) logged += e.Seconds; }
                if (tr.Flush(now) is { } last) logged += last.Seconds;
                // المقطع الأخير الأقصر من 30 ثانية يُرمى عند الإغلاق (حدّ مقصود للضوضاء)؛ ما قبله لا يضيع
                return logged >= 40 ? null : $"سُجّل {logged} ثانية من 60";
            });
            A("B-304", "تعديل محلي بعد حالة مختومة بوقت في المستقبل يبقى الأحدث", () =>
            {
                var v = new VideoItem { Path = @"C:\x\a.mp4", UpdatedUtc = DateTime.UtcNow.AddDays(30) };
                var before = v.UpdatedUtc; v.Touch();
                return v.UpdatedUtc > before ? null : "الختم رجع إلى الوراء";
            });
            A("B-312", "دمج حالة أحدث بلا ملاحظة لا يمحو ملاحظة موجودة", () =>
            {
                CourseLibrary Make(string? notes, long pos, DateTime at) => new()
                { Courses = { new Course { Id = "c", Groups = { new LectureGroup { Id = "g", Videos = { new VideoItem { Path = @"C:\x\a.mp4", Notes = notes, LastPositionMs = pos, UpdatedUtc = at } } } } } } };
                var local = Make("ملاحظتي", 1000, t0); var remote = Make(null, 5000, t0.AddMinutes(5));
                LibrarySync.Merge(local, remote);
                var v = local.AllVideos.First();
                return v.Notes == "ملاحظتي" && v.LastPositionMs == 5000 ? null : $"notes={v.Notes ?? "null"} pos={v.LastPositionMs}";
            });
            A("B-305", "إعادة تسمية دورة على جهاز آخر تصل بالدمج", () =>
            {
                var local = new CourseLibrary { Courses = { new Course { Id = "c", Name = "قديم", NameUpdatedUtc = t0 } } };
                var remote = new CourseLibrary { Courses = { new Course { Id = "c", Name = "جديد", NameUpdatedUtc = t0.AddMinutes(5) } } };
                LibrarySync.Merge(local, remote);
                return local.Courses[0].Name == "جديد" ? null : "الاسم بقي «" + local.Courses[0].Name + "»";
            });
            A("B-310", "رفّان كلٌّ منهما أب للآخر: يظهر أحدهما في الجذر", () =>
            {
                var lib = new CourseLibrary(); var a = new Shelf { Name = "أ" }; var b = new Shelf { Name = "ب" };
                a.ParentId = b.Id; b.ParentId = a.Id; lib.Shelves.Add(a); lib.Shelves.Add(b);
                var back = Storage.FromJson(Storage.Serialize(lib), libPath);
                return back.ShelvesIn(null).Any() ? null : "لا رف في الجذر";
            });
            A("B-313", "الترتيب الطبيعي بأرقام عربية مسبوقة بصفر", () =>
                NaturalComparer.Instance.Compare("درس ٠٢", "درس ٣") < 0 ? null : "«٠٢» جاءت بعد «٣»");
            A("B-404", "حقل مجهول في ملف المكتبة يبقى بعد القراءة والحفظ", () =>
            {
                string json = Storage.Serialize(new CourseLibrary { Name = "x" });
                json = json.TrimEnd().TrimEnd('}') + ",\n  \"futureField\": { \"k\": 5 }\n}";
                string again = Storage.Serialize(Storage.FromJson(json, libPath));
                return again.Contains("futureField") ? null : "الحقل سقط";
            });
            A("B-701", "قائمة M3U: المخططات غير الشبكية تُرفض", () =>
            {
                var list = M3u.Parse("#EXTM3U\n#EXTINF:-1,سليم\nhttp://example.com/a.m3u8\n#EXTINF:-1,smb\nsmb://host/share/a.mp4\n#EXTINF:-1,file\nfile:///C:/Windows/win.ini\n#EXTINF:-1,cam\ndshow://\n#EXTINF:-1,rtsp\nrtsp://example.com/live");
                var bad = list.Where(c => !c.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !c.Url.StartsWith("rtsp", StringComparison.OrdinalIgnoreCase)).Select(c => c.Url).ToList();
                return bad.Count == 0 && list.Count == 2 ? null : $"قُبل: {string.Join(" , ", bad)} (العدد {list.Count})";
            });
            A("B-303", "دورة حُذفت على جهاز تُحذف عند الآخر بالدمج", () =>
            {
                // الجهاز «ب» فتح المكتبة قبل الحذف
                string p = Path.Combine(dir, "sync" + Storage.LibraryExtension);
                var first = new CourseLibrary { Courses = { new Course { Id = "keep", Name = "تبقى" }, new Course { Id = "gone", Name = "تُحذف" } } };
                Storage.SaveLibrary(p, first);
                var deviceB = Storage.LoadLibrary(p);
                return AuditDeleteOnDeviceA(p, deviceB);
            });
            A("B-410", "«حفظ باسم»: مجلد الشرح يُنسخ مع المكتبة", () =>
            {
                string a = Path.Combine(dir, "قديمة", "أ" + Storage.LibraryExtension), b = Path.Combine(dir, "جديدة", "ب" + Storage.LibraryExtension);
                Directory.CreateDirectory(Path.GetDirectoryName(a)!); Directory.CreateDirectory(Path.GetDirectoryName(b)!);
                var lib = new CourseLibrary(); Storage.SaveLibrary(a, lib); Storage.SaveLibrary(b, lib);
                Directory.CreateDirectory(InkStore.DirFor(a));
                File.WriteAllText(InkStore.FileFor(a, "book1"), "{\"v\":1,\"pages\":{\"1\":[{\"id\":\"x\",\"u\":1}]}}");
                LibraryFiles.CopyCompanions(a, b, lib.AllVideos);
                return File.Exists(InkStore.FileFor(b, "book1")) ? null : "ملف الشرح غير موجود بجوار المكتبة الجديدة";
            });
            A("T-RESTORE", "نسخة احتياطية تُؤخذ وتُسترجع بمحتواها", () =>
            {
                string p = Path.Combine(dir, "bk" + Storage.LibraryExtension);
                Storage.SaveLibrary(p, new CourseLibrary { Courses = { new Course { Name = "قبل" } } });
                Storage.BackupIfDue(p, force: true);
                Storage.SaveLibrary(p, new CourseLibrary());
                var bk = new DirectoryInfo(Storage.BackupDir(p)).GetFiles("*" + Storage.LibraryExtension).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
                if (bk == null) return "لا نسخة";
                var restored = Storage.LoadLibrary(bk.FullName);
                try { Directory.Delete(Storage.BackupDir(p), true); } catch { }
                return restored.Courses.Count == 1 && restored.Courses[0].Name == "قبل" ? null : "المحتوى مختلف";
            });
            A("T-FUZZ", "المحلّلات لا تنهار ولا تتعلّق على مدخلات مشوّهة (600 محاولة)", () =>
            {
                var rnd = new Random(20261130); var sw = Stopwatch.StartNew(); int odd = 0;
                string baseJson = Storage.Serialize(new CourseLibrary { Courses = { new Course { Name = "د", Groups = { new LectureGroup { Name = "م", Videos = { new VideoItem { Path = @"C:\a.mp4" } } } } } } });
                string m3u = "#EXTM3U\n#EXTINF:-1 tvg-logo=\"x\" group-title=\"g\",اسم\nhttp://a/b\n";
                for (int i = 0; i < 200; i++)
                {
                    string Mut(string s) { var ch = s.ToCharArray(); for (int k = 0; k < 1 + rnd.Next(6); k++) { int at = rnd.Next(ch.Length); ch[at] = (char)rnd.Next(1, 0x7FF); } return rnd.Next(4) == 0 ? new string(ch)[..rnd.Next(ch.Length)] : new string(ch); }
                    try { Storage.FromJson(Mut(baseJson), libPath); } catch (System.Text.Json.JsonException) { } catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or ArgumentException) { odd++; }
                    M3u.Parse(Mut(m3u));
                    Transcript.Parse(Mut("WEBVTT\n\n00:00:01.000 --> 00:00:02.000\nنص\n\n1\n00:00:03,000 --> 00:00:04,000\nآخر\n"));
                }
                return sw.ElapsedMilliseconds < 30_000 ? null : $"بطيء: {sw.ElapsedMilliseconds} مللي ثانية";
            });
            A("T-LOAD100K", "قياس 100,000 فيديو (تسلسل وقراءة ودمج)", () =>
            {
                var lib = new CourseLibrary();
                for (int c = 0; c < 1000; c++)
                {
                    var course = new Course { Name = "دورة " + c };
                    for (int g = 0; g < 10; g++)
                    {
                        var grp = new LectureGroup { Name = "محاضرة " + g };
                        for (int v = 0; v < 10; v++) grp.Videos.Add(new VideoItem { Path = $@"C:\lib\{c}\{g}\{v}.mp4", Title = "فيديو", DurationMs = 600_000, UpdatedUtc = t0 });
                        course.Groups.Add(grp);
                    }
                    lib.Courses.Add(course);
                }
                var sw = Stopwatch.StartNew(); string json = Storage.Serialize(lib); long ser = sw.ElapsedMilliseconds;
                sw.Restart(); var back = Storage.FromJson(json, libPath); long de = sw.ElapsedMilliseconds;
                sw.Restart(); LibrarySync.Merge(lib, back); long mg = sw.ElapsedMilliseconds;
                Console.WriteLine($"AUDIT perf 100k: {lib.VideoCount} videos, json {json.Length / 1024 / 1024} MB, serialize {ser} ms, parse {de} ms, merge {mg} ms");
                return ser < 20_000 && de < 30_000 && mg < 60_000 ? null : $"serialize {ser} parse {de} merge {mg}";
            });
            A("T-JUNCTION", "مسح مجلد فيه حلقة Junction ينتهي", () =>
            {
                string root = Path.Combine(dir, "loop"), sub = Path.Combine(root, "دورة");
                Directory.CreateDirectory(sub);
                File.WriteAllBytes(Path.Combine(sub, "a.mp4"), new byte[16]);
                var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path.Combine(sub, "back")}\" \"{root}\"") { UseShellExecute = false, CreateNoWindow = true };
                using (var p = Process.Start(psi)) p?.WaitForExit(10_000);
                if (!Directory.Exists(Path.Combine(sub, "back"))) return null; // لا صلاحية لإنشاء Junction على هذا الجهاز: لا يُحسب فشلًا
                var sw = Stopwatch.StartNew();
                var task = Task.Run(() => (FolderLink.Scan(root)?.Courses.Sum(c => c.Sessions.Sum(x => x.Videos.Count)) ?? -1, MediaFiles.ScanFolder(root).Sum(g => g.Videos.Count)));
                bool done = task.Wait(40_000);
                try { Directory.Delete(Path.Combine(sub, "back")); } catch { }
                if (!done) return "لم ينتهِ خلال 40 ثانية";
                Console.WriteLine($"AUDIT junction: scan {task.Result.Item1} videos, legacy scan {task.Result.Item2} videos in {sw.ElapsedMilliseconds} ms");
                return task.Result.Item1 <= 2 && task.Result.Item2 <= 2 ? null : $"الفيديو الواحد عُدّ {task.Result.Item1} و{task.Result.Item2} مرة";
            });
            if (samples != null)
                A("T-BADMEDIA", "ملف مقطوع وملف فارغ وامتداد خاطئ: خطأ أو نهاية، بلا تعلّق", () =>
                {
                    string good = Directory.GetFiles(samples, "*.mp4").First();
                    byte[] bytes = File.ReadAllBytes(good);
                    string cut = Path.Combine(dir, "مقطوع.mp4"), empty = Path.Combine(dir, "فارغ.mkv"), wrong = Path.Combine(dir, "نص.mp4"), zip = Path.Combine(dir, "مضغوط.mp4");
                    File.WriteAllBytes(cut, bytes[..(bytes.Length / 3)]); File.WriteAllBytes(empty, Array.Empty<byte>());
                    File.WriteAllText(wrong, "هذا ليس فيديو"); File.WriteAllBytes(zip, new byte[] { 0x50, 0x4B, 3, 4, 0, 0, 0, 0 });
                    using var vlc = new LibVLCSharp.Shared.LibVLC("--vout=dummy", "--aout=adummy", "--quiet");
                    var outcomes = new List<string>();
                    foreach (string f in new[] { cut, empty, wrong, zip })
                    {
                        using var media = new LibVLCSharp.Shared.Media(vlc, f, LibVLCSharp.Shared.FromType.FromPath);
                        using var mp = new LibVLCSharp.Shared.MediaPlayer(media);
                        var ended = new ManualResetEventSlim(); string how = "timeout";
                        mp.EncounteredError += (_, _) => { how = "error"; ended.Set(); };
                        mp.EndReached += (_, _) => { how = "ended"; ended.Set(); };
                        mp.Play(); ended.Wait(15_000);
                        outcomes.Add(Path.GetFileName(f) + "=" + how);
                        ThreadPool.QueueUserWorkItem(_ => { try { mp.Stop(); } catch { } }); Thread.Sleep(200);
                    }
                    Console.WriteLine("AUDIT bad media: " + string.Join(", ", outcomes));
                    return outcomes.Any(o => o.EndsWith("timeout")) ? string.Join(", ", outcomes) : null;
                });

            // ---------- فحوص على النافذة، في مكتبة معزولة ----------
            var v1 = new VideoItem { Path = Path.Combine(dir, "v1.mp4"), Title = "v1", DurationMs = 100_000, Watched = true, LastPositionMs = 40_000, UpdatedUtc = t0 };
            var v2 = new VideoItem { Path = Path.Combine(dir, "v2.mp4"), Title = "v2", DurationMs = 100_000, Watched = true, UpdatedUtc = t0 };
            foreach (var v in new[] { v1, v2 }) File.WriteAllBytes(v.Path, new byte[32]);
            var seed = new CourseLibrary { Name = "تدقيق", Courses = { new Course { Id = "ac", Name = "دورة التدقيق", Groups = { new LectureGroup { Id = "ag", Name = "محاضرة", Videos = { v1, v2 } } } } } };
            Storage.SaveLibrary(libPath, seed);
            Run(() => SwitchLibraryQuietAsync(libPath, remember: false));
            if (!SamePath(_libraryPath, libPath)) throw new Exception("audit library did not open");
            Course C() => _library.Courses.First(c => c.Id == "ac");
            VideoItem V(int i) => C().Groups[0].Videos[i];

            A("B-302", "«تصفير التقدّم» ثم Ctrl+Z يعيد التقدّم", () =>
            {
                Dialogs.SmokeAnswer = true;
                try { ResetWatched(C().AllVideos, "الدورة"); } finally { Dialogs.SmokeAnswer = null; }
                if (V(0).Watched) return "التصفير لم يُنفَّذ";
                UndoLast();
                return V(0).Watched && V(1).Watched && V(0).LastPositionMs == 40_000 ? null : $"بعد التراجع: watched={V(0).Watched}/{V(1).Watched} pos={V(0).LastPositionMs}";
            });
            A("B-301", "W على دورة ثم Ctrl+Z يعيد حالتها", () =>
            {
                foreach (var v in C().AllVideos) { v.Watched = true; v.LastPositionMs = 0; }
                V(0).LastPositionMs = 40_000;
                _undo.Clear();
                SelectItem(C());
                Dialogs.SmokeAnswer = true;
                try { ToggleWatchedSelected(); } finally { Dialogs.SmokeAnswer = null; }
                if (V(0).Watched) return "W لم يغيّر شيئًا";
                UndoLast();
                return V(0).Watched && V(1).Watched ? null : $"بعد التراجع: watched={V(0).Watched}/{V(1).Watched}";
            });
            A("B-308", "استيراد المجلد نفسه إلى الدورة مرتين لا يكرّر", () =>
            {
                string folder = Path.Combine(dir, "استيراد"); Directory.CreateDirectory(folder);
                File.WriteAllBytes(Path.Combine(folder, "Part 01.mp4"), new byte[16]); File.WriteAllBytes(Path.Combine(folder, "Part 02.mp4"), new byte[16]);
                ImportFolder(folder, C()); int after1 = C().VideoCount;
                ImportFolder(folder, C()); int after2 = C().VideoCount;
                return after2 == after1 ? null : $"{after1} ثم {after2}";
            });
            A("B-205", "«فتح باستخدام» داخل مكتبة حصة مستلمة لا يضيف دورة (يعمل الملف مؤقتًا)", () =>
            {
                string f = Path.Combine(dir, "خارجي", "x.wav"); Directory.CreateDirectory(Path.GetDirectoryName(f)!); WriteToneWav(f, 3);
                int before = _library.Courses.Count; bool temp;
                _library.LessonOf = "audit";
                try { OpenExternalFiles(new[] { f }); temp = TempPlaying && _currentVideo is { } tv && SamePath(tv.Path, f); }
                finally { _library.LessonOf = null; StopPlaybackCore(clearCurrent: true); }
                int after = _library.Courses.Count;
                _library.Courses.RemoveAll(c => c.Name == "خارجي");
                return after != before ? "أُضيفت دورة داخل مكتبة الحصة" : temp ? null : "الملف لم يُشغَّل مؤقتًا داخل مكتبة الحصة";
            });
            A("B-201", "حدث «تغيّرت المدة» من وسائط سابقة لا يُكتب على الفيديو الحالي", () =>
            {
                var v = V(1); long keep = v.DurationMs;
                var (oldV, oldG) = (_currentVideo, _currentGroup);
                _currentVideo = v; _currentGroup = C().Groups[0];
                try { OnLengthChanged(987_654); } finally { _currentVideo = oldV; _currentGroup = oldG; }
                bool ok = v.DurationMs == keep; v.DurationMs = keep;
                return ok ? null : "المدة تغيّرت إلى 987654 والمشغّل لا يحمل هذا الفيديو";
            });
            A("B-202", "مؤقت النوم لا يُستهلك وفيديو يُجهَّز", () =>
            {
                var old = _resolvingVideo;
                _resolvingVideo = V(0); _sleepAtUtc = DateTime.UtcNow.AddSeconds(-1);
                try { SleepTick(); return _sleepAtUtc != null ? null : "المؤقت صُفِّر ولم يوقف شيئًا"; }
                finally { _resolvingVideo = old; _sleepAtUtc = null; HideBanner(null); }
            });
            A("B-407", "ملف مكتبة تغيّر بوقت تعديل أقدم (ساعة جهاز متأخرة) يُدمج", () =>
            {
                SaveLibrary();
                var remote = Storage.LoadLibrary(libPath);
                remote.Courses.Add(new Course { Id = "from-b", Name = "من الجهاز ب" });
                Storage.SaveLibrary(libPath, remote);
                File.SetLastWriteTimeUtc(libPath, DateTime.UtcNow.AddHours(-3));
                MergeExternalChanges();
                return _library.Courses.Any(c => c.Id == "from-b") ? null : "لم تُدمج الدورة المضافة";
            });
            A("B-501", "فيديو محذوف من محاضرة مربوطة بقائمة تشغيل لا يعيده التحديث", () =>
            {
                var g = new LectureGroup { Name = "قائمة", SourceUrl = "https://www.youtube.com/playlist?list=PLx" };
                var listing = new OnlineListing("قائمة", true, new List<OnlineEntry>
                {
                    new("https://www.youtube.com/watch?v=AAAAAAAAAAA", "أ", 1000), new("https://www.youtube.com/watch?v=BBBBBBBBBBB", "ب", 1000)
                });
                PlaylistSync.Apply(g, listing, DateTime.UtcNow);
                if (g.Videos.Count != 2) return "التحديث الأول أضاف " + g.Videos.Count;
                var gone = g.Videos[1];
                (g.IgnoredUrls ??= new()).Add(PlaylistSync.Key(gone.Path)); g.Videos.Remove(gone);
                PlaylistSync.Apply(g, listing, DateTime.UtcNow);
                return g.Videos.Count == 1 ? null : "الفيديو المحذوف عاد";
            });
            A("B-306", "التراجع عن حذف موضوع يرفع علامة الحذف عند الحفظ", () =>
            {
                var t = new Topic { Name = "موضوع التدقيق" }; t.TouchInfo();
                _library.Topics.Add(t); RebuildTree(); SaveLibrary();
                SmokeDeleteAll = false;
                try { SelectItem(t); DeleteSelected(); } finally { SmokeDeleteAll = null; }
                SaveLibrary();
                bool marked = _library.Deleted.ContainsKey(LibrarySync.TopicKey(t));
                UndoLast(); SaveLibrary();
                bool back = _library.Topics.Any(x => x.Id == t.Id), cleared = !_library.Deleted.ContainsKey(LibrarySync.TopicKey(t)) && _library.Kept.ContainsKey(LibrarySync.TopicKey(t));
                return marked && back && cleared ? null : $"marked={marked} back={back} cleared={cleared}";
            });
            A("B-408", "النسخة الاحتياطية الدورية تُؤخذ والبرنامج مفتوح", () =>
            {
                SaveLibrary();
                string bdir = Storage.BackupDir(_libraryPath);
                try { if (Directory.Exists(bdir)) Directory.Delete(bdir, true); } catch { }
                _dueBackup = 0; _dirty = false;
                OnUiTick();
                bool ok = Directory.Exists(bdir) && Directory.GetFiles(bdir, "*" + Storage.LibraryExtension).Length == 1;
                try { if (Directory.Exists(bdir)) Directory.Delete(bdir, true); } catch { }
                return ok ? null : "لم تُؤخذ نسخة";
            });
            A("B-403", "ملف إعدادات تالف: يُحفظ جانبًا وتُقرأ آخر نسخة سليمة", () =>
            {
                string sdir = Path.Combine(dir, "إعدادات"); Directory.CreateDirectory(sdir);
                string sp = Path.Combine(sdir, "settings.json");
                File.WriteAllText(sp, "{ \"lastLibraryPath\": \"C:\\\\x\\\\مكتبة.lpl\" }");
                var first = Storage.LoadSettingsFrom(sp);
                File.WriteAllText(sp, "{ \"lastLibraryPath\": \"C:");
                var second = Storage.LoadSettingsFrom(sp);
                bool aside = Directory.GetFiles(sdir, "settings.corrupt-*.json").Length == 1;
                return first.LastLibraryPath != null && second.LastLibraryPath == first.LastLibraryPath && aside ? null : $"restored={second.LastLibraryPath ?? "null"} aside={aside}";
            });
            A("B-204", "ذاكرة تخطي الصمت الأقدم من ملف الفيديو لا تُستعمل", () =>
            {
                var v = V(0); bool oldSkip = _settings.SkipSilence; var (oldV, oldG) = (_currentVideo, _currentGroup);
                string cache = SilencePath(v);
                Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
                File.WriteAllText(cache, "1000,9000");
                File.SetLastWriteTimeUtc(cache, DateTime.UtcNow.AddHours(-1));
                File.SetLastWriteTimeUtc(v.Path, DateTime.UtcNow);   // الفيديو استُبدل بعد حساب الصمت
                _settings.SkipSilence = true; _currentVideo = v; _silenceFor = null; _silence = null;
                try { PrepareSilence(); return _silence == null ? null : "استُعملت فترات صمت محسوبة لملف أقدم"; }
                finally { _settings.SkipSilence = oldSkip; _currentVideo = oldV; _currentGroup = oldG; _silence = null; _silenceFor = null; _silenceCts?.Cancel(); try { File.Delete(cache); } catch { } }
            });
            RunAuditScenarioChecks(A, dir, libPath, f => { try { Run(f); return true; } catch { return false; } });
            RunAuditScenarioChecks3(A, dir, libPath, f => { try { Run(f); return true; } catch { return false; } });
            RunAuditPlayerChecks(A, dir);
            RunAuditBookChecks(A, dir);
            RunAuditMixedChecks(A, dir, libPath, f => { try { Run(f); return true; } catch { return false; } });
            RunAuditMoreChecks(A, dir, libPath);
            RunAuditLastChecks(A, dir, libPath, f => { try { Run(f); return true; } catch { return false; } });
            RunAuditScaleChecks(A, dir, libPath, f => { try { Run(f); return true; } catch { return false; } });
            RunAuditFinalChecks(A, dir, libPath);
            RunAuditRound4Checks(A, dir, libPath, f => { try { Run(f); return true; } catch { return false; } });
            RunTempPlayChecks(A, dir, libPath, f => { try { Run(f); return true; } catch { return false; } });
            RunPackageChecks(A, dir, libPath, f => { try { Run(f); return true; } catch { return false; } });
            RunAccountChecks(A, dir, libPath, f => { try { Run(f); return true; } catch { return false; } });
            RunDriveLectureChecks(A, dir);
            RunWorkspaceChecks(A, dir, libPath, f => { try { Run(f); return true; } catch { return false; } });
            RunIbadaChecks(A, dir, libPath, f => { try { Run(f); return true; } catch { return false; } });
            RunAdhkarChecks(A);
            RunIbadaTrackChecks(A, dir);
            RunTasbihChecks(A);
            RunQuranChecks(A);
            RunIbadaViewChecks(A, dir, libPath, f => { try { Run(f); return true; } catch { return false; } });
            RunQuranPositionChecks(A, dir);
            RunPerfChecks(A);
            RunIbadaTextChecks(A);
            RunReaderChecks(A);
            RunYtSearchChecks(A);
            RunDiagramChecks(A, dir);
            RunCourseNotebookChecks(A, dir);
            RunTopBarChecks(A);
            RunOpenCloseChecks(A, dir);
            RunPlanChecks(A, dir);
            RunIbadaPinChecks(A, dir);
            RunCalendarChecks(A, dir);
            RunThemeChecks(A, dir);
            RunHomeWebChecks(A, dir, f => { try { Run(f); return true; } catch { return false; } });
            RunRemovedSyncChecks(A, dir);
            RunScenarioChecks(A, dir, libPath, f => { try { Run(f); return true; } catch { return false; } });
            A("B-405", "ملف «مكتبتي» غير صالح لا يُكتب فوقه", () => AuditCorruptDefault(dir));
        }
        catch (Exception ex) { failed.Add("SETUP"); Console.WriteLine("AUDIT SETUP: FAIL — " + ex); }
        finally
        {
            Dialogs.SmokeAnswer = null;
            try { StopPlaybackCore(clearCurrent: true); } catch { }
            if (!SamePath(_libraryPath, origLib)) { var back = SwitchLibraryQuietAsync(origLib, remember: true); Until(() => back.IsCompleted, 30_000); }
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
        Console.WriteLine($"AUDIT summary: {passed} passed, {failed.Count} failed" + (failed.Count > 0 ? " — " + string.Join(", ", failed) : ""));
        if (AuditStrict && failed.Count > 0) throw new Exception("audit checks failed: " + string.Join(", ", failed));
    }

    /// <summary>الجهاز «أ» يحذف دورة ويحفظ؛ الجهاز «ب» (نسخته أقدم) يدمج الملف.</summary>
    private static string? AuditDeleteOnDeviceA(string path, CourseLibrary deviceB)
    {
        var deviceA = Storage.LoadLibrary(path);
        var gone = deviceA.Courses.First(c => c.Id == "gone");
        AuditDelete(deviceA, gone);
        Storage.SaveLibrary(path, deviceA);
        LibrarySync.Merge(deviceB, Storage.LoadLibrary(path));
        return deviceB.Courses.Any(c => c.Id == "gone") ? "الدورة المحذوفة ما زالت عند الجهاز الآخر" : null;
    }

    /// <summary>حذف دورة كما يحذفها البرنامج (ومعه ما يسجّله الحذف في المكتبة، إن وُجد).</summary>
    private static void AuditDelete(CourseLibrary lib, Course c)
    {
        lib.Courses.Remove(c);
        lib.Deleted[LibrarySync.CourseKey(c)] = DateTime.UtcNow;   // ما يكتبه الحفظ بعد أي حذف
    }

    /// <summary>ملف المكتبة الافتراضية بمحتوى غير صالح: بعد محاولة الفتح يجب أن يبقى المحتوى الأصلي محفوظًا في مكان ما.</summary>
    private string? AuditCorruptDefault(string dir)
    {
        string def = Storage.DefaultLibraryPath;
        byte[]? original = File.Exists(def) ? File.ReadAllBytes(def) : null;
        var before = Directory.GetFiles(Path.GetDirectoryName(def)!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        const string garbage = "{ \"name\": \"مكتبتي\", \"courses\": [ { \"name\": \"دورة مهمة\"";   // JSON مقطوع
        try
        {
            File.WriteAllText(def, garbage);
            LoadLibrary(def, remember: false);
            Application.DoEvents();
            bool intact = File.Exists(def) && File.ReadAllText(def) == garbage;
            bool aside = Directory.GetFiles(Path.GetDirectoryName(def)!).Any(f => !before.Contains(f) && File.ReadAllText(f) == garbage);
            return intact || aside ? null : "المحتوى الأصلي لم يعد موجودًا: استُبدل بمكتبة فارغة";
        }
        finally
        {
            foreach (string f in Directory.GetFiles(Path.GetDirectoryName(def)!).Where(f => !before.Contains(f))) try { File.Delete(f); } catch { }
            if (original != null) File.WriteAllBytes(def, original); else try { File.Delete(def); } catch { }
            try { LoadLibrary(def, remember: false); } catch { }   // الذاكرة تطابق الملف المُعاد، فلا يُكتب فوقه عند التبديل التالي
        }
    }
}
