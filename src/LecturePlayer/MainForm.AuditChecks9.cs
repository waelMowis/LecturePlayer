using System.Diagnostics;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>فحوص السيناريوهات (المجموعة التاسعة): أحجام كبيرة، قناة النسخة الواحدة، الإفلات والتراجع، اختصارات الكتاب. المعرّفات «V-…».</summary>
internal sealed partial class MainForm
{
    private void RunAuditScaleChecks(Action<string, string, Func<string?>> A, string dir, string libPath, Func<Func<Task>, bool> RunTask)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(20); } return cond(); }
        string vdir = Path.Combine(dir, "scale"); Directory.CreateDirectory(vdir);

        A("V-EXPLAIN", "أخطاء يوتيوب (خاص، محذوف، طلب انتظار) تُشرح برسالة مفهومة", () =>
        {
            string priv = YtDlp.Explain("ERROR: [youtube] abc: Private video. Sign in if you've been granted access").Message;
            string gone = YtDlp.Explain("ERROR: [youtube] abc: Video unavailable. This video has been removed by the uploader").Message;
            string wait = YtDlp.Explain("ERROR: unable to download: HTTP Error 429: Too Many Requests").Message;
            return priv.Contains("خاص") && gone.Length > 10 && gone != priv && wait.Length > 10 ? null : $"{priv} | {gone} | {wait}";
        });
        A("V-IPC", "قناة النسخة الواحدة: ما ترسله نسخة ثانية (ملفات بأسماء عربية) يصل كما هو", () =>
        {
            using var inst = new SingleInstance();
            IReadOnlyList<string>? got = null;
            inst.Listen(paths => got = paths.ToList());
            var sent = new[] { Path.Combine(vdir, "ملف أول.mp4"), Path.Combine(vdir, "مكتبة" + Storage.LibraryExtension) };
            bool ok = Until(() => SingleInstance.Send(sent, 3000), 6000);
            if (!ok) return "الإرسال لم ينجح";
            return Until(() => got != null, 5000) && got!.SequenceEqual(sent) ? null : "وصل: " + (got == null ? "لا شيء" : string.Join(" | ", got));
        });
        A("V-TREE-10K", "عشرة آلاف دورة في الشجرة: البناء في زمن مقبول (قياس)", () =>
        {
            var extra = new List<Course>(10_000);
            for (int i = 0; i < 10_000; i++) extra.Add(new Course { Id = "big" + i, Name = "دورة كبيرة " + i, Groups = { new LectureGroup { Name = "م", Videos = { new VideoItem { Path = $@"C:\big\{i}.mp4", Title = "ف", DurationMs = 60_000 } } } } });
            // حدود الأداء في آخر الفحص الآلي موضوعة لمكتبة 5000 فيديو: قياس هذا الحجم يُسجَّل هنا وحده ولا يدخل في ذلك الحكم
            Dictionary<string, long> keep; lock (Data.Perf.Last) { keep = new(Data.Perf.Max); Data.Perf.Max.Clear(); }
            _library.Courses.AddRange(extra);
            try
            {
                var sw = Stopwatch.StartNew(); RebuildTree(); Application.DoEvents(); long ms = sw.ElapsedMilliseconds;
                int nodes = _tree.GetNodeCount(true);
                _library.Courses.RemoveAll(c => c.Id.StartsWith("big")); RebuildTree(); Application.DoEvents();
                string steps; lock (Data.Perf.Last) steps = string.Join(", ", Data.Perf.Max.OrderByDescending(x => x.Value).Take(5).Select(x => x.Key + " " + x.Value + " ms"));
                Console.WriteLine($"AUDIT perf tree 10k courses: {ms} ms, nodes {nodes}; slowest steps while it was loaded: {steps}");
                return ms < 20_000 ? null : $"بناء الشجرة أخذ {ms} مللي ثانية";
            }
            finally
            {
                if (_library.Courses.RemoveAll(c => c.Id.StartsWith("big")) > 0) { RebuildTree(); Application.DoEvents(); }
                lock (Data.Perf.Last) { Data.Perf.Max.Clear(); foreach (var kv in keep) Data.Perf.Max[kv.Key] = kv.Value; }
            }
        });
        A("B-311", "إفلات ملفات على مكان فارغ ثم Ctrl+Z: تزول الدورة التي أُنشئت لها أيضًا", () =>
        {
            string folder = Path.Combine(vdir, "دورة بالإفلات"); Directory.CreateDirectory(folder);
            var files = new[] { Path.Combine(folder, "أ.mp4"), Path.Combine(folder, "ب.mp4") };
            foreach (string f in files) File.WriteAllBytes(f, new byte[16]);
            _undo.Clear();
            var e = new DragEventArgs(new DataObject(DataFormats.FileDrop, files), 0, 0, 0, DragDropEffects.Copy, DragDropEffects.Copy);
            try
            {
                OnExternalDrop(e, null);
                Application.DoEvents();
                if (!_library.Courses.Any(c => c.Name == "دورة بالإفلات" && c.AllVideos.Count() == 2)) return "الإفلات لم يُنشئ الدورة";
                for (int i = 0; i < 5 && _undo.CanUndo; i++) UndoLast();
                return _library.Courses.All(c => c.Name != "دورة بالإفلات") ? null : "بقيت دورة فارغة بعد التراجع";
            }
            finally { StopPlaybackCore(clearCurrent: true); _library.Courses.RemoveAll(c => c.Name == "دورة بالإفلات"); _undo.Clear(); RebuildTree(); }
        });
        A("C-02", "ملف مكتبة يصل من ويندوز والبرنامج يعمل: يُفتح في النافذة نفسها", () =>
        {
            _dirty = true; if (!TrySaveLibrary(out string? e0)) return "تعذّر الحفظ: " + e0;
            string other = Path.Combine(dir, "من ويندوز" + Storage.LibraryExtension);
            Storage.SaveLibrary(other, new CourseLibrary { Name = "من ويندوز", Courses = { new Course { Id = "outside", Name = "دورة في المكتبة الأخرى" } } });
            try
            {
                OpenLibraryFromOutside(other);
                bool opened = Until(() => SamePath(_libraryPath, other) && _library.Courses.Any(c => c.Id == "outside"), 30_000);
                return opened ? null : "المكتبة لم تُفتح: " + _libraryPath;
            }
            finally { if (!SamePath(_libraryPath, libPath) && (!RunTask(() => SwitchLibraryQuietAsync(libPath, remember: false)) || !SamePath(_libraryPath, libPath))) throw new Exception("audit library did not reopen"); }
        });

        if (!ReaderPane.Available) { Console.WriteLine("AUDIT note V-reader: لم تُنفَّذ فحوص القارئ — WebView2 غير متاح في هذا التشغيل"); return; }
        bool oldShelf = _shelfMode; var oldAsk = SmokeAskText;
        string big = Path.Combine(vdir, "كتاب كبير.pdf"), small = Path.Combine(vdir, "كتاب الاختصارات.pdf");
        try
        {
            SmokeAskText = s => s;
            A("V-BOOK-3000", "كتاب من 3000 صفحة: يُفتح ويُنتقل إلى آخره (قياس)", () =>
            {
                var sw = Stopwatch.StartNew(); TestPdf.Write(big, 3000, "Big"); long write = sw.ElapsedMilliseconds;
                var book = AddBooks(new[] { big }, null).First();
                sw.Restart(); OpenBook(book);
                if (!Until(() => ReaderShown && ReferenceEquals(_currentBook, book) && _reader!.Info?.Pages == 3000, 120_000)) return "لم يُفتح خلال دقيقتين: pages=" + _reader?.Info?.Pages;
                long open = sw.ElapsedMilliseconds;
                _ = _reader!.GoToAsync(2990);
                bool moved = Until(() => book.LastPage == 2990, 30_000);
                Console.WriteLine($"AUDIT perf book 3000 pages: write {write} ms, open {open} ms, file {new FileInfo(big).Length / 1024} KB, jump ok={moved}");
                return moved ? null : "الانتقال إلى الصفحة 2990 لم يُحفظ: " + book.LastPage;
            });
            A("V-BOOK-KEYS", "والكتاب معروض: B تضيف علامة صفحة، وB والمسافة في خانة نص لا تفعلان شيئًا", () =>
            {
                TestPdf.Write(small, 8, "Keys");
                var book = AddBooks(new[] { small }, null).First();
                OpenBook(book);
                if (!Until(() => ReaderShown && ReferenceEquals(_currentBook, book) && _reader!.Info?.Pages == 8, 40_000)) return "لم يُفتح";
                _ = _reader!.GoToAsync(4);
                if (!Until(() => book.LastPage == 4, 15_000)) return "لم ينتقل إلى الصفحة 4";
                Activate(); _tree.Focus(); Application.DoEvents();
                int n = book.Marks.Count;
                var m1 = Message.Create(_tree.Handle, 0x0100, (IntPtr)(int)Keys.B, IntPtr.Zero);
                ProcessCmdKey(ref m1, Keys.B);
                if (book.Marks.Count != n + 1) return "B لم تضف علامة";
                book.Marks.Clear(); n = -1;   // الصفحة بلا علامة الآن: أي B تصل إلى الكتاب من خانة النص ستضيف واحدة (علامة ثانية على الصفحة نفسها لا تُضاف، فكان الفحص لا يكشف شيئًا)
                var box = new TextBox { Width = 80, Left = 4, Top = 4 };
                Controls.Add(box); box.BringToFront();
                try
                {
                    box.Focus(); Application.DoEvents();
                    if (!box.Focused) { Console.WriteLine("AUDIT note V-BOOK-KEYS: نصف الفحص (الكتابة في خانة نص) لم يُنفَّذ — لا تركيز"); return null; }
                    var m2 = Message.Create(box.Handle, 0x0100, (IntPtr)(int)Keys.B, IntPtr.Zero); ProcessCmdKey(ref m2, Keys.B);
                    var m3 = Message.Create(box.Handle, 0x0100, (IntPtr)(int)Keys.Space, IntPtr.Zero); ProcessCmdKey(ref m3, Keys.Space);
                    Until(() => false, 800);
                    Console.WriteLine("AUDIT note V-BOOK-KEYS: نُفِّذ كاملًا");
                    return book.Marks.Count == n + 1 && book.LastPage == 4 ? null : $"marks={book.Marks.Count - n} page={book.LastPage}";
                }
                finally { Controls.Remove(box); box.Dispose(); }
            });
        }
        finally
        {
            SmokeAskText = oldAsk;
            if (ReaderShown) CloseReader(showHome: true);
            Until(() => !ReaderShown, 8000);
            _library.Books.RemoveAll(x => SamePath(x.LocalPath, big) || SamePath(x.LocalPath, small));
            CloseAllTabs(); _undo.Clear(); _deletedKeys.Clear(); _library.Deleted.Clear(); _library.Kept.Clear();
            if (_shelfMode != oldShelf) ShowShelf(oldShelf);
            if (_shelfMode) RebuildShelf();
            _dirty = true; TrySaveLibrary(out _);
        }
    }

    /// <summary>
    /// فحص المليون فيديو: يحجز نحو 3 جيجابايت مؤقتًا، فيعمل وحده في آخر الفحص الآلي كله حتى لا يؤثر ضغط الذاكرة على ما بعده.
    /// </summary>
    internal void RunAuditHeavyChecks()
    {
        string libPath = Path.Combine(Path.GetTempPath(), "masar-audit-heavy" + Storage.LibraryExtension);
        string? why = null;
        void A(string id, string what, Func<string?> check)
        {
            try { why = check(); } catch (Exception ex) { why = ex.GetType().Name + ": " + ex.Message; }
            Console.WriteLine(why == null ? $"AUDIT {id}: PASS — {what}" : $"AUDIT {id}: FAIL — {what} — {why}");
        }
        A("V-MILLION", "مليون فيديو: تسلسل وقراءة بلا انهيار (قياس)", () =>
        {
            try
            {
                var lib = new CourseLibrary(); var at = DateTime.UtcNow;
                for (int c = 0; c < 1000; c++)
                {
                    var course = new Course { Name = "د" + c };
                    for (int g = 0; g < 10; g++)
                    {
                        var grp = new LectureGroup { Name = "م" + g };
                        for (int v = 0; v < 100; v++) grp.Videos.Add(new VideoItem { Path = $@"C:\m\{c}\{g}\{v}.mp4", Title = "ف", DurationMs = 600_000, UpdatedUtc = at });
                        course.Groups.Add(grp);
                    }
                    lib.Courses.Add(course);
                }
                var sw = Stopwatch.StartNew(); string json = Storage.Serialize(lib); long ser = sw.ElapsedMilliseconds; int mb = json.Length / 1024 / 1024;
                lib = null!;
                sw.Restart(); var back = Storage.FromJson(json, libPath); long de = sw.ElapsedMilliseconds; int n = back.AllVideos.Count();
                Console.WriteLine($"AUDIT perf 1M: {n} videos, json {mb} MB, serialize {ser} ms, parse {de} ms, private {Process.GetCurrentProcess().PrivateMemorySize64 / 1024 / 1024} MB");
                return n == 1_000_000 && ser < 120_000 && de < 180_000 ? null : $"videos {n} serialize {ser} parse {de}";
            }
            catch (OutOfMemoryException) { return "الذاكرة لم تكفِ لمليون فيديو"; }
            finally
            {
                System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers(); GC.Collect();
            }
        });
        if (why != null && AuditStrict) throw new Exception("audit heavy check failed: " + why);
    }
}
