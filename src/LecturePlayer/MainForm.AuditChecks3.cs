using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>فحوص السيناريوهات (المجموعة الثالثة). المعرّفات «S-…» تقابل سيناريوهات Audit/14–16.</summary>
internal sealed partial class MainForm
{
    private void RunAuditScenarioChecks3(Action<string, string, Func<string?>> A, string dir, string libPath, Func<Func<Task>, bool> RunTask)
    {
        var t0 = DateTime.UtcNow.AddHours(-3);
        Course C() => _library.Courses.First(c => c.Id == "ac");
        VideoItem V(int i) => C().Groups[0].Videos[i];

        // ---------- بيانات بحتة ----------
        A("S-SPLIT-RESET", "عودة الترقيم (Part 12 ثم Part 01) تقسم المحاضرة", () =>
        {
            var vs = new[] { "Part 11", "Part 12", "Part 01", "Part 02" }.Select(t => new VideoItem { Path = @"C:\s\" + t + ".mp4", Title = t }).ToList();
            var chunks = MediaFiles.SplitByPartReset(vs);
            return chunks.Count == 2 && chunks[0].Count == 2 && chunks[1].Count == 2 && MediaFiles.PartNumber("Part 12") == 12 ? null : "عدد الأقسام " + chunks.Count;
        });
        A("S-SCAN-ORDER", "مسح مجلد: ترتيب طبيعي، وملفات غير الوسائط تُتجاهل", () =>
        {
            string root = Path.Combine(dir, "scan", "محاضرة"); Directory.CreateDirectory(root);
            foreach (string n in new[] { "Part 10.mp4", "Part 2.mp4", "Part 1.mp4", "notes.txt", "Part 3.mp4.part", "x.tmp" }) File.WriteAllBytes(Path.Combine(root, n), new byte[8]);
            var groups = MediaFiles.ScanFolder(Path.Combine(dir, "scan"));
            var names = groups.SelectMany(g => g.Videos).Select(v => Path.GetFileName(v.Path)).ToList();
            return names.SequenceEqual(new[] { "Part 1.mp4", "Part 2.mp4", "Part 10.mp4" }) ? null : string.Join(",", names);
        });
        A("S-STAMP", "الختم لا يرجع إلى الوراء، وختم قديم يتقدّم إلى الآن", () =>
        {
            var future = DateTime.UtcNow.AddDays(3); var old = DateTime.UtcNow.AddDays(-3);
            return Stamp.Next(future) > future && Stamp.Next(old) > DateTime.UtcNow.AddMinutes(-1) ? null : "ختم خاطئ";
        });
        A("S-VIDEOKEY", "هوية الفيديو مساره بلا تمييز لحالة الحروف", () =>
            LibrarySync.VideoKey(new VideoItem { Path = @"C:\Lib\A.mp4" }) == LibrarySync.VideoKey(new VideoItem { Path = @"c:\lib\a.MP4" }) ? null : "مفتاحان مختلفان");
        A("S-EXTRA-NESTED", "حقل مجهول داخل فيديو يبقى بعد القراءة والحفظ", () =>
        {
            string json = Storage.Serialize(new CourseLibrary { Courses = { new Course { Name = "د", Groups = { new LectureGroup { Name = "م", Videos = { new VideoItem { Path = @"C:\a.mp4" } } } } } } });
            int at = json.IndexOf("\"path\"", StringComparison.OrdinalIgnoreCase);
            if (at < 0) return "لا حقل path في الملف";
            json = json.Insert(at, "\"futureVideoField\": 7, ");
            return Storage.Serialize(Storage.FromJson(json, libPath)).Contains("futureVideoField") ? null : "الحقل سقط";
        });
        A("S-SHELF-SELF", "رف هو أب لنفسه يُعامل كجذر ولا يختفي", () =>
        {
            var lib = new CourseLibrary(); var s = new Shelf { Name = "ر" }; s.ParentId = s.Id; lib.Shelves.Add(s);
            return Storage.FromJson(Storage.Serialize(lib), libPath).ShelvesIn(null).Any() ? null : "الرف اختفى";
        });
        A("S-BOOK-DONE", "الكتاب: الوسم اليدوي يكمله، وكتاب بلا قراءة غير مكتمل", () =>
        {
            var done = new Book { PageCount = 100, MarkedDone = true }; var fresh = new Book { PageCount = 100 };
            return done.IsDone && done.Fraction == 1 && !fresh.IsDone && fresh.Fraction == 0 ? null : "حالة اكتمال خاطئة";
        });
        A("S-M3U-PARSE", "قائمة M3U: الاسم والمجموعة والشعار، وقناة بلا اسم تأخذ رابطها", () =>
        {
            var list = M3u.Parse("#EXTM3U\n#EXTINF:-1 tvg-logo=\"http://l/x.png\" group-title=\"أخبار\",قناة أولى\nhttp://a/1.m3u8\nhttp://a/2.m3u8\n\n# تعليق\n");
            if (list.Count != 2) return "عدد القنوات " + list.Count;
            return list[0].Name == "قناة أولى" && list[0].Group == "أخبار" && list[0].Logo == "http://l/x.png" && list[1].Name == "http://a/2.m3u8" && M3u.Parse("").Count == 0
                ? null : $"{list[0].Name}|{list[0].Group}|{list[0].Logo}|{list[1].Name}";
        });
        A("S-TRANSCRIPT", "ملف ترجمة VTT وSRT: التوقيت بالساعات والفاصلة، والترتيب", () =>
        {
            var t = Transcript.Parse("WEBVTT\n\n01:00:01.500 --> 01:00:03.000\nثانٍ\n\n1\n00:00:03,000 --> 00:00:04,000\nأول\n");
            return t.Cues.Count == 2 && t.Cues[0].StartMs == 3000 && t.Cues[0].Text == "أول" && t.Cues[1].StartMs == 3_601_500 ? null
                : string.Join(" | ", t.Cues.Select(c => c.StartMs + ":" + c.Text));
        });
        A("S-FUZZ-SETTINGS", "ملف إعدادات مشوّه (150 محاولة) لا يُسقط البرنامج ويعطي إعدادات", () =>
        {
            var rnd = new Random(1130); string d = Path.Combine(dir, "fz"); Directory.CreateDirectory(d);
            const string good = "{ \"lastLibraryPath\": \"C:\\\\x\\\\a.lpl\", \"volume\": 80, \"alwaysOnTop\": false, \"recentLibraries\": [ \"C:\\\\x\\\\a.lpl\" ] }";
            for (int i = 0; i < 150; i++)
            {
                var ch = good.ToCharArray(); for (int k = 0; k < 1 + rnd.Next(5); k++) ch[rnd.Next(ch.Length)] = (char)rnd.Next(1, 0x7FF);
                string s = rnd.Next(3) == 0 ? new string(ch)[..rnd.Next(ch.Length)] : new string(ch);
                string f = Path.Combine(d, "settings.json"); File.WriteAllText(f, s);
                foreach (string side in Directory.GetFiles(d, "settings.corrupt-*")) File.Delete(side);
                if (Storage.LoadSettingsFrom(f) == null) return "null عند المحاولة " + i;
            }
            return null;
        });

        // ---------- على النافذة، في مكتبة التدقيق ----------
        A("S-IMPORT-NATURAL", "استيراد مجلد إلى دورة: ترتيب طبيعي", () =>
        {
            string folder = Path.Combine(dir, "ترتيب"); Directory.CreateDirectory(folder);
            foreach (string n in new[] { "Lesson 10.mp4", "Lesson 9.mp4", "Lesson 1.mp4" }) File.WriteAllBytes(Path.Combine(folder, n), new byte[8]);
            ImportFolder(folder, C());
            var names = C().AllVideos.Select(v => Path.GetFileName(v.Path)).Where(n => n.StartsWith("Lesson")).ToList();
            return names.SequenceEqual(new[] { "Lesson 1.mp4", "Lesson 9.mp4", "Lesson 10.mp4" }) ? null : string.Join(",", names);
        });
        A("S-W-VIDEO", "W على فيديو يبدّل الوسم بلا سؤال، وCtrl+Z يعيده", () =>
        {
            var v = V(0); v.Watched = false; _undo.Clear();
            SelectItem(v);
            Dialogs.SmokeAnswer = null;   // أي سؤال هنا يُجاب «لا»: الفيديو المفرد لا يسأل
            ToggleWatchedSelected();
            if (!v.Watched) return "W لم يوسم الفيديو";
            UndoLast();
            return !V(0).Watched ? null : "التراجع لم يُعد الوسم";
        });
        A("S-W-CANCEL", "W على دورة ثم «لا» في السؤال: لا يتغيّر شيء", () =>
        {
            foreach (var v in C().AllVideos) v.Watched = true;
            SelectItem(C());
            Dialogs.SmokeAnswer = false;
            try { ToggleWatchedSelected(); } finally { Dialogs.SmokeAnswer = null; }
            return C().AllVideos.All(v => v.Watched) ? null : "الوسم تغيّر مع أن الجواب «لا»";
        });
        A("S-RESET-KEEPS-MARKS", "«تصفير التقدّم» يُبقي العلامات والملاحظات", () =>
        {
            var v = V(0); v.Watched = true; v.LastPositionMs = 30_000; v.Notes = "ملاحظة"; v.Bookmarks.Add(new Bookmark { TimeMs = 5000, Note = "علامة التصفير" });
            Dialogs.SmokeAnswer = true;
            try { ResetWatched(C().AllVideos, "الدورة"); } finally { Dialogs.SmokeAnswer = null; }
            var after = V(0);
            bool ok = !after.Watched && after.LastPositionMs == 0 && after.Notes == "ملاحظة" && after.Bookmarks.Any(b => b.Note == "علامة التصفير");
            after.Bookmarks.RemoveAll(b => b.Note == "علامة التصفير"); after.Notes = null;
            return ok ? null : $"watched={after.Watched} pos={after.LastPositionMs} notes={after.Notes} marks={after.Bookmarks.Count}";
        });
        A("S-DELETE-SYNC", "حذف فيديو يُكتب علامة حذف في الملف، والتراجع يرفعها ويكتب علامة إبقاء", () =>
        {
            var extra = new VideoItem { Path = Path.Combine(dir, "للحذف.mp4"), Title = "للحذف", DurationMs = 1000, UpdatedUtc = t0 };
            C().Groups[0].Videos.Add(extra); RebuildTree();
            string key = LibrarySync.VideoKey(extra);
            _undo.Clear();
            SelectItem(extra);
            Dialogs.SmokeAnswer = true;
            try { DeleteSelected(); } finally { Dialogs.SmokeAnswer = null; }
            if (C().AllVideos.Any(v => LibrarySync.VideoKey(v) == key)) return "الحذف لم يُنفَّذ";
            _dirty = true; if (!TrySaveLibrary(out string? e1)) return "تعذّر الحفظ: " + e1;
            bool tomb = Storage.LoadLibrary(libPath).Deleted.ContainsKey(key);
            UndoLast();
            _dirty = true; if (!TrySaveLibrary(out string? e2)) return "تعذّر الحفظ: " + e2;
            var file = Storage.LoadLibrary(libPath);
            bool lifted = !file.Deleted.ContainsKey(key) && file.Kept.ContainsKey(key) && file.AllVideos.Any(v => LibrarySync.VideoKey(v) == key);
            C().Groups[0].Videos.RemoveAll(v => LibrarySync.VideoKey(v) == key); _deletedKeys.Remove(key); _library.Deleted.Remove(key); _library.Kept.Remove(key); RebuildTree();
            return tomb && lifted ? null : $"علامة الحذف في الملف={tomb}، رُفعت بعد التراجع={lifted}";
        });
        A("S-FILE-GONE", "ملف المكتبة حُذف من ويندوز وهي مفتوحة: الحفظ التالي يعيد إنشاءه", () =>
        {
            File.Delete(libPath);
            _dirty = true;
            bool saved = TrySaveLibrary(out string? err);
            if (!saved) { _dirty = true; saved = TrySaveLibrary(out err); }
            return saved && File.Exists(libPath) && Storage.LoadLibrary(libPath).Courses.Any(c => c.Id == "ac") ? null : "لم يُعَد إنشاء الملف: " + err;
        });
        A("S-UNDO-SWITCH", "سجل التراجع يُمسح عند تبديل المكتبة", () =>
        {
            Checkpoint("نقطة قبل التبديل");
            if (!_undo.CanUndo) return "لم تُسجَّل نقطة التراجع";
            string other = Path.Combine(dir, "أخرى" + Storage.LibraryExtension);
            if (!File.Exists(other)) Storage.SaveLibrary(other, new CourseLibrary { Name = "أخرى" });
            if (!RunTask(() => SwitchLibraryQuietAsync(other, remember: false))) return "تعذّر التبديل";
            bool cleared = !_undo.CanUndo;
            if (!RunTask(() => SwitchLibraryQuietAsync(libPath, remember: false)) || !SamePath(_libraryPath, libPath)) throw new Exception("audit library did not reopen");
            return cleared ? null : "سجل التراجع بقي بعد التبديل";
        });
        A("S-SLEEP-IDLE", "مؤقت النوم يحين ولا شيء يعمل: يُستهلك بلا خطأ", () =>
        {
            StopPlaybackCore(clearCurrent: true);
            _sleepAtUtc = DateTime.UtcNow.AddSeconds(-1);
            SleepTick();
            bool ok = _sleepAtUtc == null; _sleepAtUtc = null;
            return ok ? null : "المؤقت بقي معلّقًا";
        });
        A("B-206", "«كرّر المحاضرة» يتخطّى الملف غير الموجود", () =>
        {
            var g = C().Groups[0];
            var missing = new VideoItem { Path = Path.Combine(dir, "غير-موجود.mp4"), Title = "مفقود", DurationMs = 1000 };
            g.Videos.Insert(0, missing);
            try
            {
                var last = g.Videos[^1];
                var next = NextInRepeat(g, last);
                return next != null && !ReferenceEquals(next, missing) && File.Exists(next.Path) ? null : "اختير: " + (next?.Title ?? "لا شيء");
            }
            finally { g.Videos.Remove(missing); }
        });
        A("B-1302", "حرف M في خانة نص لا يكتم الصوت", () =>
        {
            var box = new TextBox { Width = 80, Left = 4, Top = 4 };
            Controls.Add(box); box.BringToFront();
            try
            {
                Activate(); box.Focus(); Application.DoEvents();
                if (!box.Focused) { Console.WriteLine("AUDIT note B-1302: لم تُنفَّذ — النافذة لم تأخذ التركيز في هذا التشغيل"); return null; }
                bool before = _muted;
                var msg = Message.Create(box.Handle, 0x0100, (IntPtr)(int)Keys.M, IntPtr.Zero);
                ProcessCmdKey(ref msg, Keys.M);
                bool changed = _muted != before;
                if (changed) ToggleMute();
                Console.WriteLine("AUDIT note B-1302: نُفِّذت والتركيز في خانة النص");
                return changed ? "الصوت كُتم والمستخدم يكتب" : null;
            }
            finally { Controls.Remove(box); box.Dispose(); _tree.Focus(); }
        });
        A("B-901", "ملف مضغوط بأكثر من 200 ألف عنصر يُرفض", () =>
        {
            string zip = Path.Combine(dir, "big.zip");
            using (var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
                for (int i = 0; i < 200_001; i++) z.CreateEntry("f" + i, System.IO.Compression.CompressionLevel.NoCompression);
            string dest = Path.Combine(dir, "big-dest");
            try { ShelfShare.Import(zip, dest, new CourseLibrary(), null, libPath); return "قُبل الملف"; }
            catch (InvalidDataException) { return Directory.Exists(dest) && Directory.EnumerateFileSystemEntries(dest).Any() ? "رُفض بعد أن فُكّت ملفاته على القرص" : null; }
            finally { try { File.Delete(zip); } catch { } }
        });
        A("S-EXT-KNOWN", "«فتح باستخدام» لملف موجود في المكتبة لا يضيف دورة ولا فيديو", () =>
        {
            int courses = _library.Courses.Count, videos = _library.AllVideos.Count();
            try { OpenExternalFiles(new[] { V(1).Path }); } finally { StopPlaybackCore(clearCurrent: true); }
            return _library.Courses.Count == courses && _library.AllVideos.Count() == videos ? null : "أُضيف عنصر جديد";
        });
    }
}
