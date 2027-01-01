using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

internal sealed partial class MainForm
{
    /// <summary>«📘 شرح حصة»: القائمة والزرار، والحصة بسبورتها ودفترها (مقطع لكل حصة في دفتر المجموعة)، والمحتويات الثابتة والإضافة والإزالة.</summary>
    internal void RunLessonChecks()
    {
        static void Check(bool ok, string what) { if (!ok) Console.WriteLine("SOFTFAIL " + "lesson: " + what); }
        // المكتبة المفتوحة الآن هي «مكتبة الحصص» لهذا الفحص (المجموعات والحصص فيها مباشرة) — RunTeachingChecks تفحص الانتقال
        SmokeTeachingLibraryPath = _libraryPath;
        _teachCache = null;
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(20); } return cond(); }
        T Wait<T>(Task<T> t, int ms) { Check(Until(() => t.IsCompleted, ms), "timed out"); if (t.IsFaulted) throw t.Exception!.GetBaseException(); return t.Result; }
        static IEnumerable<ToolStripMenuItem> All(ToolStripItemCollection c) =>
            c.OfType<ToolStripMenuItem>().SelectMany(i => new[] { i }.Concat(All(i.DropDownItems)));

        // ---------- القائمة والزرار ----------
        ApplyLessonQuick();
        Check(_lessonQuick.Text!.Contains("شرح حصة") && _lessonQuick.Available, "quick lesson button: " + _lessonQuick.Text);
        var heads = _lessonMenu.DropDownItems.OfType<ToolStripLabel>().Select(l => l.Text ?? "").ToList();
        Check(heads.Contains("حصة جديدة") && heads.Contains("حصصي وجلساتي") && heads.Contains("حصة من ملف") && heads.Contains("المجموعات"), "«الحصص» groups: " + string.Join(" | ", heads));
        var keys = All(_lessonMenu.DropDownItems).Select(i => i.ShortcutKeys).ToList();
        Check(keys.Contains(Keys.Control | Keys.Alt | Keys.L) && keys.Contains(Keys.Control | Keys.Alt | Keys.O), "lesson shortcuts");
        if (!HasLibrary || !ReaderPane.Available) { Console.WriteLine("SMOKE lesson: menus ok, reader/library not available — skipped"); return; }
        CloseAllTabs();
        _sessionId = null;

        SmokeDialogShots = true;
        try { NewLessonDialog(); } finally { SmokeDialogShots = false; }

        string dir = Path.Combine(Path.GetTempPath(), "masar-ls-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        string pdf = Path.Combine(dir, "كتاب الحصة.pdf");
        TestPdf.Write(pdf, 6, "Lesson Book");
        string mp4 = Path.Combine(dir, "شرح المعلم.mp4");
        File.WriteAllBytes(mp4, new byte[2048]);
        bool hadLessons = _library.Shelves.Any(s => s.Kind == LessonsShelfKind), hadNotebooks = _library.Shelves.Any(s => s.Kind == NotebooksShelfKind);
        var cls = new ClassGroup { Name = "مجموعة الفحص" };
        _library.Classes.Add(cls);
        var made = new List<StudySession>();
        var books = new List<Book>();
        try
        {
            // ---------- الحصة الأولى: سبورة في «حصصي» ودفتر جديد للمجموعة ----------
            var s1 = Wait(CreateLessonAsync("حصة الفحص 1", cls.Id), 20_000)!;
            made.Add(s1);
            var board = _library.Books.FirstOrDefault(b => b.Id == s1.BoardId);
            var nb = _library.Books.FirstOrDefault(b => b.Id == s1.NotebookId);
            if (board != null) books.Add(board);
            if (nb != null) books.Add(nb);
            Check(ActiveSession == s1 && s1.Lesson && s1.ClassId == cls.Id && cls.CurrentSessionId == s1.Id, "lesson opened as the class lesson");
            var s1Shelf = _library.Shelves.FirstOrDefault(x => x.Id == s1.ShelfId);
            var clsShelf = _library.Shelves.FirstOrDefault(x => x.Id == cls.ShelfId);
            Check(s1Shelf != null && clsShelf != null && s1Shelf.Name == "حصة الفحص 1" && s1Shelf.ParentId == clsShelf.Id && clsShelf.Name == cls.Name
                  && _library.Shelves.FirstOrDefault(x => x.Id == clsShelf.ParentId)?.Kind == LessonsShelfKind, "one shelf per lesson: «حصصي ← المجموعة ← الحصة»");
            Check(board != null && board.IsBoard && !board.IsNotebook && board.Title == "حصة الفحص 1 — سبورة" && _library.ShelfOf(board) == s1Shelf, "board in the lesson shelf: " + board?.Title);
            Check(nb != null && nb.IsNotebook && cls.NotebookId == nb.Id && _library.ShelfOf(nb) == clsShelf && nb.Title == "دفتر — مجموعة الفحص", "class notebook in the class shelf: " + nb?.Title);
            Check(s1.Items is { Count: 2 } && s1.Tabs.Count == 2, "board + notebook items");
            Check(Until(() => ReaderShown && _currentBook == board, 20_000), "lesson opens on its board");
            bool inkOn = false;
            Check(Until(() => { var t = InkToolsOnAsync(); Until(() => t.IsCompleted, 3000); return inkOn = t.IsCompleted && t.Result; }, 15_000), "lesson opens with the explanation tools ready (pen on)");
            SaveSmokeShot(this, "lesson-tools");
            Check(_tabStrip.SessionText.Contains("👥") && _tabStrip.SessionText.Contains("حصة الفحص 1") && _tabStrip.ActionText.Contains("إنهاء"), "tab strip shows the class lesson: " + _tabStrip.SessionText);

            // ---------- محتويات ثابتة: كتاب يُفتح ثم يُغلق تبويبه ويبقى ----------
            Check(AddFilesToLesson(s1, new[] { pdf, mp4 }, openFirst: true) == 2, "book + video added");
            var book = _library.Books.First(b => string.Equals(b.LocalPath, Path.GetFullPath(pdf), StringComparison.OrdinalIgnoreCase));
            books.Add(book);
            Check(_library.ShelfOf(book) == s1Shelf, "new book goes to the lesson shelf");
            Check(Until(() => ReaderShown && _currentBook == book && _tabs.Any(t => t.Ref == book.Id), 20_000), "book opened in a tab");
            CloseTab(_tabs.First(t => t.Ref == book.Id));
            Check(!_tabs.Any(t => t.Ref == book.Id) && s1.Items!.Any(t => t.Ref == book.Id), "closed tab stays in the lesson");
            var link = AddLessonLink(s1, "https://youtu.be/dQw4w9WgXcQ?t=5", "رابط الفحص");
            Check(link != null && link.Path == "https://www.youtube.com/watch?v=dQw4w9WgXcQ" && LessonGroup(s1, false)?.Videos.Contains(link) == true, "youtube link (link only) in the lesson lecture");
            var lg = LessonGroup(s1, false)!;
            Check(_library.FindCourseOf(lg)?.Name == LessonsName && lg.Name == s1.Name && lg.Videos.Count == 2, "lesson lecture in course «حصصي»");
            var entries = LessonEntries(s1);
            Check(entries.Count == 5 && entries.Count(e => e.Glyph == "🔗") == 1 && entries.Count(e => e.Glyph == "🎬") == 1 && entries.Any(e => e.Detail == "سبورة الحصة") && entries.Any(e => e.Detail.StartsWith("دفتر الحصة")),
                "contents: " + string.Join(" | ", entries.Select(e => e.Glyph + e.Title + ":" + e.Detail)));
            SmokeDialogShots = true;
            try { LessonContentsDialog(s1); } finally { SmokeDialogShots = false; }
            RemoveLessonEntry(s1, entries.First(e => e.Book == book));
            Check(!s1.Items!.Any(t => t.Ref == book.Id) && _library.Books.Contains(book) && File.Exists(pdf), "«أزل من الحصة» keeps the file");
            RemoveLessonEntry(s1, entries.First(e => e.Video == link));
            Check(lg.Videos.Count == 1 && LessonEntries(s1).Count == 3, "link removed");
            // ترجع للتصدير
            AddFilesToLesson(s1, new[] { pdf }, openFirst: false);
            link = AddLessonLink(s1, "https://www.youtube.com/watch?v=dQw4w9WgXcQ", "رابط الفحص")!;
            s1.Plan = "مقدمة\nالدرس";
            s1.Homework = "حل تمارين الصفحة 2";

            // الحصة تُحفظ وتُقرأ بحقولها
            var back = JsonSerializer.Deserialize<StudySession>(JsonSerializer.Serialize(s1))!;
            Check(back.Lesson && back.Items?.Count == s1.Items!.Count && back.Items.Count == 3 && back.BoardId == s1.BoardId && back.NotebookSection == s1.NotebookSection && back.GroupId == s1.GroupId, "lesson fields persist");

            // ---------- الحصة الثانية والدفتر مفتوح: مقطع جديد في نفس الدفتر (من جوّه القارئ) ----------
            OpenBook(nb!);
            Check(Until(() => ReaderShown && _currentBook == nb && _reader!.Info != null, 20_000), "notebook open");
            var s2 = Wait(CreateLessonAsync("حصة الفحص 2", cls.Id), 20_000)!;
            made.Add(s2);
            if (_library.Books.FirstOrDefault(b => b.Id == s2.BoardId) is { } b2) books.Add(b2);
            Check(s1.Done && ActiveSession == s2 && cls.CurrentSessionId == s2.Id, "previous class lesson ended");
            Check(s2.NotebookId == nb!.Id && s2.NotebookSection != null && s2.NotebookSection != s1.NotebookSection, "same class notebook, new section");
            Check(s2.ShelfId != null && s2.ShelfId != s1.ShelfId && _library.Shelves.First(x => x.Id == s2.ShelfId).ParentId == clsShelf.Id, "second lesson: its own shelf in the class shelf");

            // ---------- تبويب «الحصص»: المجموعة ← الحصة ← كل محتواها ----------
            // سبورة الحصة مفتوحة فالقائمة الجانبية مطوية لها: زر «الحصص» يظهرها أولًا (كما يفعل _segLessons وقائمة «المكتبة: الحصص»)
            if (_split.Panel2Collapsed) ToggleSidePanel();
            ShowLessonsView();
            Check(_lessonsMode && _lessonsCard.Visible && !_shelfCard.Visible && !_treeCard.Visible && _segLessons!.Style == PillStyle.Primary && _segBooks!.Style != PillStyle.Primary, "lessons view shown");
            var clsNode = _lessonsTree.Nodes.Cast<TreeNode>().FirstOrDefault(n => n.Tag == cls);
            Check(clsNode != null && clsNode.Nodes.Count == 2 && clsNode.Nodes[0].Tag == s2 && clsNode.Nodes[1].Tag == s1, "class node with its two lessons (newest first)");
            var s1Node = clsNode!.Nodes[1];
            var kinds = s1Node.Nodes.Cast<TreeNode>().Select(n => n.Tag).OfType<SessionItem>().ToList();
            Check(kinds.Count == 5 && kinds.Count(k => k.Book is { IsBoard: true, IsNotebook: false }) == 1 && kinds.Count(k => k.Book is { IsNotebook: true }) == 1
                  && kinds.Count(k => k.Book == book) == 1 && kinds.Count(k => k.Video != null) == 2, "lesson node holds every kind: " + string.Join(" | ", s1Node.Nodes.Cast<TreeNode>().Select(n => n.Text)));
            Check(clsNode.Nodes[0].IsExpanded, "the open lesson is expanded");
            Until(() => false, 300);
            SaveSmokeShot(this, "lessons-view");
            OpenLessonsNode(s1Node.Nodes.Cast<TreeNode>().First(n => n.Tag is SessionItem { Book: { } bb } && bb == book));
            Check(ActiveSession == s1 && Until(() => ReaderShown && _currentBook == book, 20_000), "double-click a file opens its lesson and the file");
            OpenSession(s2);
            ShowShelf(false);
            Check(!_lessonsMode && !_lessonsCard.Visible && _treeCard.Visible, "back to courses");

            // ---------- كل حاجة ليها مكان واحد: رف «حصصي» ودورة «حصصي» في «الحصص» فقط ----------
            IEnumerable<TreeNode> AllNodes(TreeNodeCollection c) => c.Cast<TreeNode>().SelectMany(x => AllNodes(x.Nodes).Prepend(x));
            Check(!AllNodes(_tree.Nodes).Any(n => n.Tag is Course { Name: LessonsName }), "«الدورات» has no «حصصي» course (lesson videos are in «الحصص»)");
            ShowShelf(true);
            Check(!AllNodes(_shelfTree.Nodes).Any(n => n.Tag is Shelf { Kind: LessonsShelfKind } || n.Tag is Book bb && (bb.Id == s1.BoardId || bb == book)),
                "«الكتب» has no lesson shelf, board or lesson book");
            Check(_library.Books.Contains(book) && IsLessonBook(book), "the lesson book is still in the library (hidden from «الكتب»)");
            // «انقله إلى الكتب»: يظهر في «الكتب» ويبقى في الحصة
            MoveToBooksMenu(book).DropDownItems.OfType<ToolStripMenuItem>().First().PerformClick();
            Check(!IsLessonBook(book) && ShelfNodeOf(book) != null && SessionItems(s1).Any(e => e.Book == book), "«انقله إلى الكتب»: visible in «الكتب» and still in the lesson");
            SaveSmokeShot(this, "books-without-lessons");
            ShowShelf(false);
            Check(Until(() => JsonNode.Parse(File.ReadAllText(nb.LocalPath)) is JsonObject m && (m["sections"] as JsonArray)?.Count == 2
                && m["sections"]![1]!["name"]?.GetValue<string>() == "حصة الفحص 2" && m["sec"]?.GetValue<string>() == s2.NotebookSection, 10_000), "section «حصة الفحص 2» saved in the notebook");

            // ---------- التصدير: PDF كامل وملف «مسار» ----------
            if (ReaderShown) CloseReader(showHome: true);
            Until(() => false, 300);
            JsonNode Rect(string id, string color) => JsonNode.Parse($$"""{"id":"{{id}}","t":"shape","k":"rect","x1":100,"y1":300,"x2":400,"y2":500,"c":"{{color}}","sw":3,"ly":"p","u":1}""")!;
            JsonObject Ink(params (string Page, string Id)[] marks)
            {
                var d = JsonNode.Parse("{\"v\":1,\"pages\":{},\"del\":{}}")!.AsObject();
                foreach (var (p, id) in marks) d["pages"]![p] = new JsonArray(Rect(id, "#e03131"));
                return d;
            }
            string FirstPage(string file, string? sec = null) => (JsonNode.Parse(File.ReadAllText(file))!["pages"] as JsonArray)!.OfType<JsonObject>().First(p => sec == null || (string?)p["sec"] == sec)["id"]!.GetValue<string>();
            InkStore.Save(InkStore.FileFor(_libraryPath, board!.Id), Ink((FirstPage(board.LocalPath), "a")));
            InkStore.Save(InkStore.FileFor(_libraryPath, nb!.Id), Ink((FirstPage(nb.LocalPath, s1.NotebookSection), "b"), (FirstPage(nb.LocalPath, s2.NotebookSection), "c")));
            InkStore.Save(InkStore.FileFor(_libraryPath, book.Id), Ink(("2", "d")));
            string outDir = Path.Combine(dir, "out");
            SmokeExportFolder = outDir;
            SmokeDialogShots = true;
            try { ExportSessionDialog(s1); } finally { SmokeDialogShots = false; }
            var ex = Wait(ExportSessionAsync(s1, new SessionExportOptions(true, true, false), outDir, CancellationToken.None), 180_000);
            Console.WriteLine($"SMOKE lesson export: pdf {ex.PdfPages}p, zip {ex.Zip != null}, notes: {string.Join(" | ", ex.Notes)}");
            Check(ex.Pdf != null && ex.PdfPages == 6, $"lesson pdf: cover + board + notebook section + explained page + videos page + homework = 6 (got {ex.PdfPages})");
            Check(PdfHasText(ex.Pdf!, "/URI") && PdfHasText(ex.Pdf!, "youtube.com/watch?v=dQw4w9WgXcQ"), "clickable youtube link in the pdf");
            var full = Wait(ExportSessionAsync(s1, new SessionExportOptions(true, false, false, FullBooks: true), Path.Combine(dir, "full"), CancellationToken.None), 180_000);
            Check(full.PdfPages == 11, $"«الكتاب كامل في PDF»: 6 book pages instead of 1 (got {full.PdfPages})");
            using (var z = ZipFile.OpenRead(ex.Zip!))
            {
                var names = z.Entries.Select(e => e.FullName).ToList();
                Check(names.Count(n => n.StartsWith("books/")) == 3 && names.Count(n => n.StartsWith("videos/")) == 1 && names.Count(n => n.Contains(".annotations/")) == 3
                      && names.Contains(SessionManifest) && names.Contains(Path.GetFileName(ex.Pdf!)), "lesson zip entries: " + string.Join(", ", names));
                var nbEntry = z.Entries.First(e => e.FullName == "books/" + Path.GetFileName(nb.LocalPath));
                using (var rd = new StreamReader(nbEntry.Open())) Check((JsonNode.Parse(rd.ReadToEnd())!["pages"] as JsonArray)!.Count == 1, "zip notebook = this lesson's section only");
                var annNb = z.Entries.First(e => e.FullName.EndsWith("/" + nb.Id + ".json"));
                using (var rd = new StreamReader(annNb.Open())) Check((JsonNode.Parse(rd.ReadToEnd())!["pages"] as JsonObject)!.Count == 1, "zip notebook ink = section pages only");
                var man = z.GetEntry(SessionManifest)!;
                using var mr = new StreamReader(man.Open());
                var mj = JsonNode.Parse(mr.ReadToEnd())!;
                Check((int?)mj["v"] == LessonManifestVersion && (string?)mj["kind"] == "lesson" && (string?)mj["lessonId"] == s1.Id && (mj["videos"] as JsonArray)?.Count == 2, "manifest v2");
            }

            // ---------- الطالب: «📂 افتح حصة» — في مكتبة خاصة بها، وعند إغلاقها تعود مكتبتك ----------
            // نسخة أحدث من الحصة نفسها (وقت تصدير جديد) — لفحص «حدّث» / «افتح نسختي السابقة»
            var ex2 = Wait(ExportSessionAsync(s1, new SessionExportOptions(false, true, false), Path.Combine(dir, "out2"), CancellationToken.None), 180_000);
            Check(ex2.Zip != null, "second export (newer version of the same lesson)");
            string mainLib = _libraryPath;
            int mainSessions = _library.Sessions.Count, mainBooks = _library.Books.Count;
            SmokeLessonRoot = Path.Combine(dir, "recv");
            SmokeDialogShots = true;
            try { Wait(OpenLessonFileAsync(ex.Zip!), 30_000); } finally { SmokeDialogShots = false; }
            Check(_libraryPath == mainLib, "the open dialog alone changes nothing");
            SmokeLessonUpdate = null;
            LastImportedSession = null;
            var got = Wait(OpenLessonFileAsync(ex.Zip!), 60_000);
            Check(got != null && got == LastImportedSession && got.Lesson && got.ImportedFrom != null && got.LessonId == s1.Id && got.Name == s1.Name && got.Homework == s1.Homework, "lesson received");
            made.Add(got!);
            Check(IsLessonLibrary && _library.LessonOf == s1.Id && _libraryPath.StartsWith(SmokeLessonRoot) && Path.GetFileName(_libraryPath) == s1.Name + Storage.LibraryExtension
                  && File.Exists(_libraryPath) && _library.Name == s1.Name && _library.Sessions.Count == 1 && _library.Classes.Count == 0, "opened in its own library: " + _libraryPath);
            var gotBooks = (got!.Items ?? new()).Select(t => _library.Books.FirstOrDefault(b => b.Id == t.Ref)).OfType<Book>().ToList();
            Check(gotBooks.Count == 3 && _library.Books.Count == 3 && gotBooks.All(b => File.Exists(b.LocalPath) && b.LocalPath.StartsWith(SmokeLessonRoot)), "received books (full copies) only");
            var gb = gotBooks.FirstOrDefault(b => b.Id == got.BoardId);
            var gn = gotBooks.FirstOrDefault(b => b.Id == got.NotebookId);
            Check(gb != null && gb.IsBoard && gn != null && gn.IsNotebook && got.NotebookSection == s1.NotebookSection && gn.PageCount == 1, "received board + notebook section");
            Check(_library.ShelfOf(gb!) is { ParentId: null } rsh && rsh.Name == s1.Name && gotBooks.All(b => _library.ShelfOf(b) == rsh) && _library.Shelves.Count == 1, "one shelf named after the lesson");
            Check(InkStore.PagesWithInk(InkStore.Load(InkStore.FileFor(_libraryPath, gotBooks.First(b => !b.IsBoard && !b.IsNotebook).Id))).SequenceEqual(new[] { 2 }) && InkStore.Count(InkStore.Load(InkStore.FileFor(_libraryPath, gb!.Id))) == 1, "received ink");
            var glg = LessonGroup(got, false);
            Check(glg != null && glg.Videos.Count == 2 && glg.Videos.Any(v => v.Path == link.Path) && glg.Videos.Any(v => !v.IsOnline && File.Exists(v.Path) && v.Path.StartsWith(SmokeLessonRoot)), "received video + link");
            Check(ActiveSession == got && Until(() => ReaderShown && _currentBook == gb, 20_000), "received lesson opens on its board");
            Check(_tabStrip.SessionText.Contains("📘") && _tabStrip.ActionText.Contains("إغلاق الحصة"), "student: «⏹ إغلاق الحصة»: " + _tabStrip.ActionText);
            Check(_lessonsMode && _lessonsTree.Nodes.Count == 1 && _lessonsTree.Nodes[0].Nodes.Count == 1 && _lessonsTree.Nodes[0].Nodes[0].Nodes.Count == 5, "lessons view shows the received lesson with its 5 items");
            Check(ReceivedLessons().FirstOrDefault()?.Path == _libraryPath, "remembered in «حصص فتحتها»");
            Check(!EnsureLibraryForLesson("فحص"), "no new lesson inside a received lesson's library");
            Check(_segCourses is { Enabled: false } && _segBooks is { Enabled: false } && _segLessons is { Enabled: true }, "received lesson library: only «الحصص» (courses and books are off)");
            ShowShelf(true);
            Check(_lessonsMode && !_shelfMode, "«الكتب» stays on «الحصص» in a lesson's library");
            Until(() => false, 300);
            SaveSmokeShot(this, "lesson-received");
            Task Run(Func<Task> f) { var t = f(); Check(Until(() => t.IsCompleted, 30_000), "timed out"); if (t.IsFaulted) throw t.Exception!.GetBaseException(); return t; }
            // عملية واحدة في المرة: الضغطة الثانية أثناء الإغلاق تُتجاهل
            int strip0 = StatStripBuilds, home0 = StatHomeBuilds, lessons0 = StatLessonsBuilds, tree0 = StatTreeBuilds;
            var closing = RunExclusiveAsync("إغلاق الحصة", CloseReceivedLessonAsync);
            var second = RunExclusiveAsync("إغلاق الحصة", CloseReceivedLessonAsync);
            Check(second.IsCompleted && !second.Result, "a second close while closing is ignored");
            Check(Until(() => closing.IsCompleted, 30_000) && closing.Result, "exclusive close completed");
            Console.WriteLine($"SMOKE transitions: close received lesson builds strip={StatStripBuilds - strip0} home={StatHomeBuilds - home0} lessons={StatLessonsBuilds - lessons0} tree={StatTreeBuilds - tree0}");
            Check(StatStripBuilds - strip0 <= 1 && StatHomeBuilds - home0 <= 1 && StatLessonsBuilds - lessons0 <= 1 && StatTreeBuilds - tree0 <= 1,
                $"closing the lesson builds each part once (no flicker): strip={StatStripBuilds - strip0} home={StatHomeBuilds - home0} lessons={StatLessonsBuilds - lessons0} tree={StatTreeBuilds - tree0}");
            Check(_settings.OpenTabs.TryGetValue(TabsKeyFor(mainLib), out var keptTabs) && keptTabs.Tabs.Count > 0 && _tabs.Count == 0,
                "back clean, and your library's saved tabs are kept (not wiped)");
            Check(_segCourses is { Enabled: true } && _segBooks is { Enabled: true }, "back in your library: «الدورات» and «الكتب» are on again");
            Check(!IsLessonLibrary && _libraryPath == mainLib && _library.Sessions.Count == mainSessions && _library.Books.Count == mainBooks && _tabs.Count == 0 && !ReaderShown && ActiveSession == null,
                $"closing the lesson returns to your library, clean: lessonLib={IsLessonLibrary} same={_libraryPath == mainLib} sessions={_library.Sessions.Count}/{mainSessions} books={_library.Books.Count}/{mainBooks} tabs={_tabs.Count} reader={ReaderShown} active={ActiveSession?.Name}");
            // إعادة الفتح من «حصص فتحتها» من غير الملف المضغوط
            var entry = ReceivedLessons().First(x => x.LessonId == s1.Id);
            var swOpen = System.Diagnostics.Stopwatch.StartNew();
            var reopened = Wait(OpenReceivedLessonAsync(entry), 30_000);
            long openMs = swOpen.ElapsedMilliseconds;
            Console.WriteLine($"SMOKE perf: reopen a received lesson {openMs} ms");
            Check(openMs < 3000, $"reopening a lesson is quick ({openMs} ms, limit 3000)");
            Check(Until(() => ReaderShown && _currentBook?.Id == reopened?.BoardId, 20_000), "a received lesson opens on its board");
            Check(IsLessonLibrary && _libraryPath == entry.Path && reopened?.Name == s1.Name && ActiveSession == reopened, "reopened from «حصص فتحتها»");
            // مكتبة الحصة لا تُتذكَّر كمكتبتك، والخروج منها ظاهر دائمًا (حتى بعد إغلاق ملفاتها)
            Check(!string.Equals(_settings.LastLibraryPath, entry.Path, StringComparison.OrdinalIgnoreCase) && !_settings.RecentFiles.Any(f => string.Equals(f, entry.Path, StringComparison.OrdinalIgnoreCase)),
                "a lesson library is never remembered as your library (last / recent)");
            CleanWorkspace();
            Check(IsLessonLibrary && ActiveSession == null && _tabs.Count == 0 && _tabStrip.ActionText.Contains("إغلاق الحصة"),
                $"inside a lesson library with its files closed, «إغلاق الحصة» is still there: «{_tabStrip.ActionText}»");
            Run(CloseReceivedLessonAsync);
            // الملف نفسه مرة ثانية (نفس وقت التصدير): تُفتح نسختك مباشرة — بلا سؤال ولا مجلد جديد
            int folders1 = Directory.GetDirectories(SmokeLessonRoot).Length;
            var same = Wait(OpenLessonFileAsync(ex.Zip!), 60_000);
            Check(same != null && IsLessonLibrary && _libraryPath == entry.Path && ReceivedLessons(40).Count(x => x.LessonId == s1.Id) == 1 && Directory.GetDirectories(SmokeLessonRoot).Length == folders1,
                "the same file again opens your copy directly (no question, no new folder)");
            Run(CloseReceivedLessonAsync);
            // نسخة أحدث: الشباك بزرّين («حدّث إلى النسخة الجديدة» / «افتح نسختي السابقة»)
            SmokeDialogShots = true;
            try { Wait(OpenLessonFileAsync(ex2.Zip!), 30_000); } finally { SmokeDialogShots = false; }
            Check(!IsLessonLibrary && _libraryPath == mainLib, "the update dialog alone changes nothing");
            // «افتح نسختي السابقة»: نسختك القديمة بشرحك، والقائمة كما هي
            SmokeLessonUpdate = false;
            var prev = Wait(OpenLessonFileAsync(ex2.Zip!), 60_000);
            Check(prev != null && IsLessonLibrary && _libraryPath == entry.Path && ReceivedLessons(40).Count(x => x.LessonId == s1.Id) == 1 && Directory.GetDirectories(SmokeLessonRoot).Length == folders1,
                "«افتح نسختي السابقة» opens your earlier copy");
            // «حدّث إلى النسخة الجديدة» (من داخل الحصة القديمة): تحل محلها في القائمة، ومجلد القديمة يبقى
            SmokeLessonUpdate = true;
            var again = Wait(OpenLessonFileAsync(ex2.Zip!), 60_000);
            var upd = ReceivedLessons(40).Where(x => x.LessonId == s1.Id).ToList();
            Check(again != null && IsLessonLibrary && _libraryPath != entry.Path && upd.Count == 1 && upd[0].Path == _libraryPath && File.Exists(entry.Path), "update replaces it in the list (old folder kept)");
            SmokeLessonUpdate = null;
            Run(CloseReceivedLessonAsync);
            Check(!IsLessonLibrary && _libraryPath == mainLib, "back to your library (not the earlier lesson)");
            // بعد التحديث: الملف الأحدث نفسه مرة ثانية يفتح مباشرة
            var same2 = Wait(OpenLessonFileAsync(ex2.Zip!), 60_000);
            Check(same2 != null && IsLessonLibrary && _libraryPath == upd[0].Path, "after updating, the same new file opens directly");
            Run(CloseReceivedLessonAsync);
            Check(!IsLessonLibrary && _libraryPath == mainLib, "back to your library (not the first lesson)");
            // إصلاح إعدادات الإصدارات السابقة: مكتبة الحصة كانت تُتذكَّر كآخر مكتبة وفي «الأخيرة» وبعد التحديث
            string? lastLib = _settings.LastLibraryPath, reopenAfter = _settings.ReopenAfterUpdate;
            _settings.LastLibraryPath = entry.Path;
            _settings.RecentFiles.Insert(0, entry.Path);
            _settings.ReopenAfterUpdate = entry.Path;
            HealLessonLibrarySettings();
            Check(_settings.LastLibraryPath == null && !_settings.RecentFiles.Any(f => string.Equals(f, entry.Path, StringComparison.OrdinalIgnoreCase))
                  && !string.Equals(_settings.ReopenAfterUpdate, entry.Path, StringComparison.OrdinalIgnoreCase),
                "old settings healed: a lesson library is not your last / recent / reopen-after-update library");
            _settings.LastLibraryPath = lastLib;
            _settings.ReopenAfterUpdate = reopenAfter;

            // ملف تالف (بلا مكتبته): لا يبقى مجلد فارغ، والعودة إلى مكتبتك
            string bad = Path.Combine(dir, "تالف — مسار.zip");
            File.Copy(ex.Zip!, bad, overwrite: true);
            using (var z = ZipFile.Open(bad, ZipArchiveMode.Update))
                foreach (var en in z.Entries.Where(en => en.FullName.EndsWith(Storage.LibraryExtension, StringComparison.OrdinalIgnoreCase)).ToList()) en.Delete();
            var folders0 = Directory.GetDirectories(SmokeLessonRoot).Length;
            SmokeLessonUpdate = true; // يحاول الاستيراد (لا يفتح النسخة السابقة)
            var broken = Wait(OpenLessonFileAsync(bad), 60_000);
            SmokeLessonUpdate = null;
            Check(broken == null && !IsLessonLibrary && _libraryPath == mainLib && Directory.GetDirectories(SmokeLessonRoot).Length == folders0, "a broken lesson file leaves no folder behind");

            // سجل «حصص فتحتها»: سطر واحد لكل حصة، والنسخ الأقدم تُعرف وتُحذف إلى سلة المحذوفات، والإزالة والحذف
            var cur = ReceivedLessons(40).First(x => x.LessonId == s1.Id);
            string oldDir = Path.GetFullPath(Path.GetDirectoryName(entry.Path)!).TrimEnd('\\'), curDir = Path.GetFullPath(Path.GetDirectoryName(cur.Path)!).TrimEnd('\\');
            Check(cur.Path != entry.Path && cur.Created != null, "the current copy is the updated one, with its export time");
            _settings.ReceivedLessons.Add(new ReceivedLesson { Name = cur.Name, LessonId = cur.LessonId, Path = entry.Path, OpenedUtc = cur.OpenedUtc.AddMinutes(-5) });
            Check(ReceivedLessons(40).Count(x => x.LessonId == s1.Id) == 1 && ReceivedLessons(40).First(x => x.LessonId == s1.Id).Path == cur.Path,
                "two copies of the same lesson show as one line (the newest)");
            var older = OlderLessonCopies(cur);
            Check(older.Count == 1 && string.Equals(older[0], oldDir, StringComparison.OrdinalIgnoreCase), "the older copy is found: " + string.Join(" | ", older));
            Check(DeleteOlderLessonCopies(older, ask: false) == 1 && !Directory.Exists(oldDir) && Directory.Exists(curDir), "«احذف النسخ الأقدم»: the older copy goes to the recycle bin, yours stays");
            ForgetReceivedLesson(cur);
            Check(!ReceivedLessons(40).Any(x => x.LessonId == s1.Id) && Directory.Exists(curDir), "«أزلها من حصص فتحتها»: out of the list, folder kept");
            _settings.ReceivedLessons.Insert(0, cur);
            Check(!Wait(DeleteReceivedLessonAsync(new ReceivedLesson { Name = "مكتبتك", Path = mainLib }, ask: false), 30_000) && File.Exists(mainLib),
                "never deletes anything outside the lessons folder (your library is safe)");
            Check(Wait(DeleteReceivedLessonAsync(cur, ask: false), 30_000) && !Directory.Exists(curDir) && !ReceivedLessons(40).Any(x => x.LessonId == s1.Id) && _libraryPath == mainLib,
                "«احذفها من الجهاز»: folder to the recycle bin and out of the list");
            string auto1 = UniqueDayLessonName();
            Check(System.Text.RegularExpressions.Regex.IsMatch(auto1, @"^حصة \d+ — ") && !TeachingView.Sessions.Any(x => x.Name == auto1), "automatic lesson names never repeat: " + auto1);

            // جلسة مذاكرة بملفين: الإغلاق يبني كل جزء مرة واحدة، والجلسة تبقى بملفاتها
            var fb1 = _library.Books.First(b => b.Id == book.Id);
            var fb2 = _library.Books.First(b => b.Id == nb.Id);
            var study = new StudySession { Name = "جلسة فحص الإغلاق", Tabs = new() { BookTab(fb1), BookTab(fb2) } };
            _library.Sessions.Add(study);
            made.Add(study);
            OpenSession(study);
            Check(Until(() => ReaderShown && _tabs.Count == 2, 20_000), "study session open");
            ShowLessonsView();
            strip0 = StatStripBuilds; home0 = StatHomeBuilds; lessons0 = StatLessonsBuilds;
            Run(() => CloseSessionCleanAsync(markDone: false));
            Console.WriteLine($"SMOKE transitions: close study session builds strip={StatStripBuilds - strip0} home={StatHomeBuilds - home0} lessons={StatLessonsBuilds - lessons0}");
            Check(StatStripBuilds - strip0 <= 1 && StatHomeBuilds - home0 <= 1 && StatLessonsBuilds - lessons0 <= 1 && _tabs.Count == 0 && !ReaderShown && study.Tabs.Count == 2,
                $"closing a session: each part built once, the session keeps its files: strip={StatStripBuilds - strip0} home={StatHomeBuilds - home0} lessons={StatLessonsBuilds - lessons0} kept={study.Tabs.Count}");
            ShowShelf(false);
            Console.WriteLine("SMOKE lesson export/open: ok");

            // ---------- حصة بلا مجموعة والدفتر مقفول: دفتر جديد للحصة ----------
            var s3 = Wait(CreateLessonAsync("حصة حرة", null), 20_000)!;
            made.Add(s3);
            foreach (var id in new[] { s3.BoardId, s3.NotebookId }) if (_library.Books.FirstOrDefault(b => b.Id == id) is { } x) books.Add(x);
            Check(s3.ClassId == null && s3.NotebookId != nb.Id && _library.Books.First(b => b.Id == s3.NotebookId).Title == "حصة حرة — دفتر", "own notebook without a class");
            Check(_library.ShelfOf(_library.Books.First(b => b.Id == s3.NotebookId))?.Id == s3.ShelfId && _library.Shelves.First(x => x.Id == s3.ShelfId).ParentId == LessonsShelf().Id,
                "free lesson: its notebook in its own shelf under «حصصي»");
            Until(() => false, 500);
            SaveSmokeShot(this, "lesson");

            // ---------- «إنهاء الحصة»: الحفظ في المكان المختار، وتُغلق الملفات كلها ويعود البرنامج إلى الرئيسية ----------
            Check(Until(() => ReaderShown && _tabs.Count >= 2, 20_000), "free lesson open with its tabs");
            string savePath = Path.Combine(dir, "مكان مختار", "حصة حرة — مسار.zip");
            Directory.CreateDirectory(Path.GetDirectoryName(savePath)!);
            var fin = FinishLessonAsync(s3, "واجب الحصة الحرة", new SessionExportOptions(true, true, false), savePath);
            Check(Until(() => fin.IsCompleted, 180_000), "finish lesson timed out");
            if (fin.IsFaulted) throw fin.Exception!.GetBaseException();
            Check(ActiveSession == null && _tabs.Count == 0 && !ReaderShown && !PresentationShown && _currentVideo == null && _welcome.Visible, $"workspace cleaned, home shown: tabs={_tabs.Count} reader={ReaderShown} home={_welcome.Visible}");
            Check(s3.Done && s3.Homework == "واجب الحصة الحرة" && s3.Tabs.Count >= 2, "lesson ended with its places kept");
            string savedPdf = Path.Combine(Path.GetDirectoryName(savePath)!, "حصة حرة.pdf");
            Check(File.Exists(savePath) && File.Exists(savedPdf) && LastSessionExport?.Zip == savePath && LastSessionExport.Folder == Path.GetDirectoryName(savePath),
                $"saved where chosen: zip={File.Exists(savePath)} pdf={File.Exists(savedPdf)}");
            Until(() => false, 300);
            SaveSmokeShot(this, "lesson-ended");
            Console.WriteLine("SMOKE lesson: ok");
        }
        finally
        {
            SmokeLessonFiles = null;
            SmokeExportFolder = null;
            SmokeLessonRoot = null;
            SmokeLessonUpdate = null;
            if (_sessionId != null) EndSession(markDone: false);
            if (ReaderShown) CloseReader(showHome: true);
            // المكتبة قد تكون أُعيد تحميلها (بعد مكتبة الحصة): الحذف بالأرقام لا بالكائنات
            if (IsLessonLibrary) { var back = CloseReceivedLessonAsync(); Until(() => back.IsCompleted, 30_000); }
            _settings.ReceivedLessons.RemoveAll(x => x.Path.StartsWith(dir, StringComparison.OrdinalIgnoreCase));
            var madeIds = made.Select(x => x.Id).ToHashSet();
            _library.Sessions.RemoveAll(x => madeIds.Contains(x.Id));
            var bookIds = books.Select(b => b.Id).ToHashSet();
            foreach (var b in _library.Books.Where(x => bookIds.Contains(x.Id)).ToList())
            {
                if (b.IsBoard) try { File.Delete(b.LocalPath); } catch { }
                try { File.Delete(InkStore.FileFor(_libraryPath, b.Id)); } catch { }
                _library.Books.Remove(b);
            }
            foreach (var c in _library.Courses.Where(c => c.Name == LessonsName)) c.Groups.RemoveAll(g => made.Any(s => s.GroupId == g.Id));
            _library.Courses.RemoveAll(c => c.Name == LessonsName && c.Groups.Count == 0);
            // رفوف الحصص والمجموعات الفارغة (متداخلة: نكرر حتى لا يبقى شيء)
            bool UnderLessons(Shelf sh) { for (var p = _library.Shelves.FirstOrDefault(x => x.Id == sh.ParentId); p != null; p = _library.Shelves.FirstOrDefault(x => x.Id == p.ParentId)) if (p.Kind == LessonsShelfKind) return true; return false; }
            while (_library.Shelves.RemoveAll(sh => sh.Kind == null && UnderLessons(sh) && !_library.Books.Any(x => x.ShelfId == sh.Id) && !_library.Shelves.Any(c => c.ParentId == sh.Id)) > 0) { }
            _library.Classes.RemoveAll(c => c.Id == cls.Id);
            if (!hadLessons) _library.Shelves.RemoveAll(s => s.Kind == LessonsShelfKind && !_library.Books.Any(x => x.ShelfId == s.Id));
            if (!hadNotebooks) _library.Shelves.RemoveAll(s => s.Kind == NotebooksShelfKind && !_library.Books.Any(x => x.ShelfId == s.Id));
            _tabs.Clear(); _activeTab = -1; TabsChanged();
            RebuildTree();
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    /// <summary>نص داخل ملف PDF (مباشرة أو داخل مجرى مضغوط — pdf-lib بيضغط الكائنات).</summary>
    private static bool PdfHasText(string file, string needle)
    {
        byte[] data = File.ReadAllBytes(file);
        var latin = Encoding.Latin1;
        string raw = latin.GetString(data);
        if (raw.Contains(needle)) return true;
        for (int i = raw.IndexOf("stream", StringComparison.Ordinal); i >= 0; i = raw.IndexOf("stream", i + 6, StringComparison.Ordinal))
        {
            if (i >= 3 && raw.Substring(i - 3, 3) == "end") continue;
            int start = i + 6;
            if (start < raw.Length && raw[start] == '\r') start++;
            if (start < raw.Length && raw[start] == '\n') start++;
            int end = raw.IndexOf("endstream", start, StringComparison.Ordinal);
            if (end < 0) break;
            try
            {
                using var zs = new ZLibStream(new MemoryStream(data, start, end - start), CompressionMode.Decompress);
                using var ms = new MemoryStream();
                zs.CopyTo(ms);
                if (latin.GetString(ms.ToArray()).Contains(needle)) return true;
            }
            catch { }
        }
        return false;
    }
}
