using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

internal sealed partial class MainForm
{
    /// <summary>
    /// «مكتبة الحصص»: نقل حصص مكتبة قديمة إليها (بالشرح، والملفات في أماكنها، ونسخة احتياطية)، وبدء الحصة من مكتبتك
    /// (تُحفظ وتُغلق وتُفتح مكتبة الحصص بلا وميض، والملفات المفتوحة تدخل أول حصة)، والإنهاء يعيدك نظيفًا،
    /// والمجموعات تظهر في الرئيسية وقائمة «الحصص» وتبويب «الحصص» من مكتبتك، وأوامرها تُنفَّذ في مكتبة الحصص.
    /// </summary>
    internal void RunTeachingChecks()
    {
        static void Check(bool ok, string what) { if (!ok) Console.WriteLine("SOFTFAIL " + "teaching: " + what); }
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(20); } return cond(); }
        void Run(Func<Task> f, int ms = 60_000) { var t = f(); Check(Until(() => t.IsCompleted, ms), "timed out"); if (t.IsFaulted) throw t.Exception!.GetBaseException(); }
        string origLib = _libraryPath;
        string? origTeach = SmokeTeachingLibraryPath;
        string dir = Path.Combine(Path.GetTempPath(), "masar-teach-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        string teachPath = Path.Combine(dir, "حصصي", "حصصي" + Storage.LibraryExtension);
        string oldPath = Path.Combine(dir, "قديمة", "مكتبة قديمة" + Storage.LibraryExtension);
        try
        {
            // ---------- مكتبة من إصدار سابق فيها مجموعتان وحصة بسبورتها وكتاب بشرحه ودورة «حصصي» ----------
            Directory.CreateDirectory(Path.GetDirectoryName(oldPath)!);
            string pdf = Path.Combine(dir, "كتاب المنهج.pdf");
            TestPdf.Write(pdf, 5, "Curriculum");
            string boardFile = Path.Combine(dir, "قديمة", "سبورة قديمة" + BookFiles.BoardExtension);
            File.WriteAllText(boardFile, "{\"v\":1,\"pages\":[{\"id\":\"p1\",\"w\":1600,\"h\":900}]}");
            var old = new CourseLibrary { Name = "مكتبة قديمة" };
            var lessonsShelf = new Shelf { Name = LessonsName, Kind = LessonsShelfKind };
            var userShelf = new Shelf { Name = "كتبي" };
            old.Shelves.Add(lessonsShelf); old.Shelves.Add(userShelf);
            var textbook = new Book { Title = "كتاب المنهج", Path = pdf, LocalPath = pdf, ShelfId = userShelf.Id, PageCount = 5 };
            var board = new Book { Title = "حصة قديمة — سبورة", Path = boardFile, LocalPath = boardFile, ShelfId = lessonsShelf.Id, IconKey = "whiteboard", PageCount = 1 };
            old.Books.Add(textbook); old.Books.Add(board);
            var clsA = new ClassGroup { Name = "فصل النقل أ", Schedule = { new ClassSlot { Day = (int)DateTime.Now.DayOfWeek, Start = "00:00", Minutes = 1439 } } };
            var clsB = new ClassGroup { Name = "فصل النقل ب" };
            old.Classes.Add(clsA); old.Classes.Add(clsB);
            var lessonCourse = new Course { Name = LessonsName };
            var lg = new LectureGroup { Name = "حصة قديمة" };
            lg.Videos.Add(new VideoItem { Path = Path.Combine(dir, "شرح.mp4"), Title = "شرح" });
            lessonCourse.Groups.Add(lg);
            old.Courses.Add(lessonCourse);
            var oldLesson = new StudySession
            {
                Name = "حصة قديمة", ClassId = clsA.Id, Lesson = true, Done = true, BoardId = board.Id, GroupId = lg.Id,
                Tabs = new() { new WorkTab { Kind = WorkTab.BookKind, Ref = textbook.Id, Page = 4, Title = textbook.Title }, new WorkTab { Kind = WorkTab.BookKind, Ref = board.Id, Title = board.Title } }
            };
            oldLesson.Items = oldLesson.Tabs.Select(t => t.Copy()).ToList();
            clsA.CurrentSessionId = oldLesson.Id;
            old.Sessions.Add(oldLesson);
            old.Sessions.Add(new StudySession { Name = "جلسة مذاكرة تبقى" });
            Storage.SaveLibrary(oldPath, old);
            string oldInk = InkStore.FileFor(oldPath, textbook.Id);
            Directory.CreateDirectory(Path.GetDirectoryName(oldInk)!);
            File.WriteAllText(oldInk, "{\"v\":1,\"pages\":{}}");

            SmokeTeachingLibraryPath = teachPath;
            LessonReturnLibrary = null;
            ShowLessonsView();
            int s0 = StatStripBuilds, h0 = StatHomeBuilds, t0 = StatTreeBuilds, l0 = StatLessonsBuilds;
            Run(() => SwitchLibraryQuietAsync(oldPath, remember: false));
            Console.WriteLine($"SMOKE teaching: switch builds strip={StatStripBuilds - s0} home={StatHomeBuilds - h0} tree={StatTreeBuilds - t0} lessons={StatLessonsBuilds - l0}");
            Check(StatStripBuilds - s0 <= 1 && StatHomeBuilds - h0 <= 1 && StatTreeBuilds - t0 <= 1 && StatLessonsBuilds - l0 <= 1,
                $"switching libraries builds each part once (no flicker): strip={StatStripBuilds - s0} home={StatHomeBuilds - h0} tree={StatTreeBuilds - t0} lessons={StatLessonsBuilds - l0}");
            Check(_libraryPath == oldPath && !IsTeachingLibrary, "the old library is open");
            Check(_library.Classes.Count == 0 && _library.Sessions.Count == 1 && _library.Sessions[0].Name == "جلسة مذاكرة تبقى" && !_library.Books.Any(b => b.Id == board.Id)
                  && _library.Books.Any(b => b.Id == textbook.Id) && !_library.Courses.Any(c => c.Name == LessonsName) && !_library.Shelves.Any(s => s.Kind == LessonsShelfKind),
                "migration: classes, lessons, the board, «حصصي» shelf and course leave your library; the textbook and study session stay");
            Check(LastLessonsMigration != null && Directory.GetFiles(Storage.BackupDir(oldPath)).Length > 0, "migration summary + backup: " + LastLessonsMigration);
            var T = TeachingView;
            Check(File.Exists(teachPath) && T.Classes.Count == 2 && T.Sessions.Count == 1 && T.Books.Any(b => b.Id == board.Id && b.LocalPath == boardFile)
                  && T.Books.Any(b => string.Equals(b.LocalPath, pdf, StringComparison.OrdinalIgnoreCase)) && T.Courses.Any(c => c.Name == LessonsName && c.AllVideos.Count() == 1),
                "teaching library holds the classes, the lesson, the board (same file), the textbook (same file) and the lesson videos");
            var tl = T.Sessions[0];
            Check(tl.Tabs.All(t => T.Books.Any(b => b.Id == t.Ref)) && tl.Tabs[0].Page == 4, "migrated lesson tabs point into the teaching library");
            Check(File.Exists(InkStore.FileFor(teachPath, T.Books.First(b => string.Equals(b.LocalPath, pdf, StringComparison.OrdinalIgnoreCase)).Id)), "the textbook's explanation (ink) is copied");
            Check(File.Exists(boardFile) && File.Exists(pdf), "files stay where they are");

            // ---------- من مكتبتك: الرئيسية والقائمة والتبويب تعرض مجموعات مكتبة الحصص ----------
            GoHome();
            RefreshHome();
            string RoleText() => string.Join("|", _homeRole.Controls.Cast<Control>().SelectMany(c => new[] { c }.Concat(c.Controls.Cast<Control>()).Concat(c.Controls.Cast<Control>().SelectMany(x => x.Controls.Cast<Control>())))
                .Select(c => c is ActionTile at ? at.Title + " " + at.Subtitle : c.Text + " " + c.AccessibleDescription));
            Check(RoleText().Contains("فصل النقل أ") && RoleText().Contains("حصص اليوم"), "home shows today's class from the teaching library: " + RoleText());
            var menu = LessonsMenuItems();
            Check(menu.OfType<ToolStripMenuItem>().Any(i => i.Text!.Contains("مكتبة الحصص")) && menu.OfType<ToolStripMenuItem>().Any(i => i.Text!.Contains("فصل النقل أ")),
                "«الحصص» menu: the teaching library and today's class");
            ShowLessonsView();
            Check(_lessonsTree.Nodes.Cast<TreeNode>().Any(n => n.Text == "مكتبة الحصص" && n.Nodes.Count >= 2), "lessons tab: «مكتبة الحصص» branch with the classes");
            SaveSmokeShot(this, "teaching-from-library");

            // ---------- «ابدأ الحصة» من مكتبتك والكتاب مفتوح: تُفتح مكتبة الحصص، والكتاب يدخل أول حصة للمجموعة ب ----------
            var tb = _library.Books.First(b => b.Id == textbook.Id);
            OpenBook(tb, 3);
            Check(Until(() => ReaderShown && _currentBook == tb && tb.LastPage == 3, 20_000), "textbook open at page 3 in your library");
            int strip0 = StatStripBuilds, home0 = StatHomeBuilds, tree0 = StatTreeBuilds;
            StudySession? started = null;
            Run(async () => started = await StartClassAsync(TeachingView.Classes.First(c => c.Name == "فصل النقل ب")));
            Console.WriteLine($"SMOKE teaching: enter builds strip={StatStripBuilds - strip0} home={StatHomeBuilds - home0} tree={StatTreeBuilds - tree0}");
            Check(IsTeachingLibrary && LessonReturnLibrary == oldPath && started != null && ActiveSession == started && started.ClassId != null, "start class: the teaching library opens, your library is remembered");
            var carried = started!.Tabs.FirstOrDefault(t => t.Kind == WorkTab.BookKind && _library.Books.FirstOrDefault(b => b.Id == t.Ref) is { } b && string.Equals(b.LocalPath, pdf, StringComparison.OrdinalIgnoreCase));
            Check(carried != null && carried.Page == 3 && _library.Books.Count(b => string.Equals(b.LocalPath, pdf, StringComparison.OrdinalIgnoreCase)) == 1,
                "the open textbook (page 3) enters the first lesson — one entry for the same file");
            Check(_library.Books.Any(b => b.Id == started.BoardId) && Path.GetDirectoryName(_library.Books.First(b => b.Id == started.BoardId).LocalPath)!.StartsWith(Path.GetDirectoryName(teachPath)!),
                "the new board lives next to the teaching library");
            var menu2 = LessonsMenuItems();
            Check(menu2.OfType<ToolStripMenuItem>().Any(i => i.Text!.Contains("ارجع إلى مكتبتك «مكتبة قديمة»")), "«↩ ارجع إلى مكتبتك» in the teaching library");

            // ---------- «إنهاء الحصة»: تُغلق مكتبة الحصص وتعود إلى مكتبتك نظيفة ----------
            strip0 = StatStripBuilds; home0 = StatHomeBuilds; tree0 = StatTreeBuilds;
            Run(() => FinishLessonAsync(started, "واجب النقل", null, null));
            Console.WriteLine($"SMOKE teaching: finish+leave builds strip={StatStripBuilds - strip0} home={StatHomeBuilds - home0} tree={StatTreeBuilds - tree0}");
            Check(!IsTeachingLibrary && _libraryPath == oldPath && _tabs.Count == 0 && !ReaderShown && ActiveSession == null && LessonReturnLibrary == null,
                $"finishing returns to your library, clean: lib={Path.GetFileName(_libraryPath)} tabs={_tabs.Count}");
            Check(TeachingView.Sessions.First(x => x.Id == started.Id) is { Done: true, Homework: "واجب النقل" }, "the lesson is saved as done in the teaching library");

            // ---------- أوامر المجموعات من مكتبتك تُنفَّذ في مكتبة الحصص ----------
            SmokeAskText = _ => "مجموعة من مكتبتك";
            try
            {
                NewClassDialog();
                Check(Until(() => IsTeachingLibrary && _library.Classes.Any(c => c.Name == "مجموعة من مكتبتك"), 20_000), "new class from your library opens the teaching library and adds it there");
            }
            finally { SmokeAskText = null; }
            Check(LessonReturnLibrary == oldPath, "and remembers your library");
            Run(LeaveTeachingAsync);
            Check(_libraryPath == oldPath && !IsTeachingLibrary, "«↩ ارجع إلى مكتبتك»");

            // ---------- مرة ثانية: لا نقل (لا شيء باقٍ) ----------
            LastLessonsMigration = null;
            Run(() => SwitchLibraryQuietAsync(oldPath, remember: false));
            Check(LastLessonsMigration == null && TeachingView.Classes.Count == 3, "migration runs once");
            ShowShelf(false);
            Console.WriteLine("SMOKE teaching library: ok");
        }
        finally
        {
            SmokeAskText = null;
            LessonReturnLibrary = null;
            SmokeTeachingLibraryPath = origTeach;
            _teachCache = null;
            if (!SamePath(_libraryPath, origLib)) { var back = SwitchLibraryQuietAsync(origLib, remember: true); Until(() => back.IsCompleted, 30_000); }
            ShowShelf(false);
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }
}
