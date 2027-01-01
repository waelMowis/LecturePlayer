using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// فحص منطق الحصص من ناحية المعلم والطالب (المواقف التي يقع فيها المستخدم فعلًا): إلغاء الحصة وحذفها نظيفًا،
/// وتبديل المكتبة والحصة مفتوحة، والأسماء، وفتح الحصة بعد إغلاق تبويباتها، والحصة المستلمة وحذفها، والملف التالف،
/// وعدم التبديل أثناء تصدير.
/// </summary>
internal sealed partial class MainForm
{
    internal void RunLessonLogicChecks()
    {
        static void Check(bool ok, string what) { if (!ok) Console.WriteLine("SOFTFAIL " + "lesson logic: " + what); }
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(20); } return cond(); }
        void Run(Func<Task> f, int ms = 90_000) { var t = f(); Check(Until(() => t.IsCompleted, ms), "timed out"); if (t.IsFaulted) throw t.Exception!.GetBaseException(); }
        T Wait<T>(Task<T> t, int ms = 90_000) { Check(Until(() => t.IsCompleted, ms), "timed out"); if (t.IsFaulted) throw t.Exception!.GetBaseException(); return t.Result; }
        if (!ReaderPane.Available) { Console.WriteLine("SMOKE lesson logic: reader not available — skipped"); return; }

        string origLib = _libraryPath;
        string? origTeach = SmokeTeachingLibraryPath, origRoot = SmokeLessonRoot;
        string dir = Path.Combine(Path.GetTempPath(), "masar-logic-" + Guid.NewGuid().ToString("N")[..8]);
        string userLib = Path.Combine(dir, "مكتبتي", "مكتبة المستخدم" + Storage.LibraryExtension);
        string otherLib = Path.Combine(dir, "أخرى", "مكتبة أخرى" + Storage.LibraryExtension);
        string teachPath = Path.Combine(dir, "حصصي", "حصصي" + Storage.LibraryExtension);
        Directory.CreateDirectory(Path.GetDirectoryName(userLib)!);
        Directory.CreateDirectory(Path.GetDirectoryName(otherLib)!);
        try
        {
            Storage.SaveLibrary(userLib, new CourseLibrary { Name = "مكتبة المستخدم" });
            Storage.SaveLibrary(otherLib, new CourseLibrary { Name = "مكتبة أخرى" });
            SmokeTeachingLibraryPath = teachPath;
            SmokeLessonRoot = Path.Combine(dir, "حصص");
            _teachCache = null;
            LessonReturnLibrary = null;
            Run(() => SwitchLibraryQuietAsync(userLib, remember: false));
            Check(SamePath(_libraryPath, userLib), "user library open");

            // ================= المعلم =================
            // م1: «شرح حصة» من مكتبتك ← مكتبة الحصص، والعودة محفوظة
            var free = Wait(CreateLessonAsync("حصة الإلغاء", null))!;
            Check(IsTeachingLibrary && SamePath(LessonReturnLibrary ?? "", userLib) && ActiveSession == free, "T1 lesson starts in the teaching library, your library remembered");
            Check(Until(() => ReaderShown && _currentBook?.Id == free.BoardId, 20_000), "T1 on its board");
            string boardFile = _library.Books.First(b => b.Id == free.BoardId).LocalPath;
            string? shelfId = free.ShelfId;
            Check(File.Exists(boardFile) && shelfId != null, "T1 board file and lesson shelf exist");

            // م2: «إلغاء الحصة»: كأنها لم تبدأ — لا حصة ولا سبورة ولا رف، والعودة إلى مكتبتك نظيفة
            Check(Wait(RemoveLessonAsync(free, cancel: true, ask: false)), "T2 cancel runs");
            Check(SamePath(_libraryPath, userLib) && _tabs.Count == 0 && !ReaderShown && ActiveSession == null && LessonReturnLibrary == null, "T2 back in your library, clean");
            var T = TeachingView;
            Check(!T.Sessions.Any(x => x.Id == free.Id) && !T.Books.Any(b => b.Id == free.BoardId) && !T.Shelves.Any(x => x.Id == shelfId) && !File.Exists(boardFile),
                $"T2 nothing left of the cancelled lesson: session={T.Sessions.Any(x => x.Id == free.Id)} board={T.Books.Any(b => b.Id == free.BoardId)} shelf={T.Shelves.Any(x => x.Id == shelfId)} file={File.Exists(boardFile)}");

            // م3: مجموعة وحصتها الأولى، ثم إنهاء بلا ملف: العودة، والمجموعة عند حصتها
            ClassGroup? cls = null;
            Run(async () => { await EnterTeachingAsync(); cls = new ClassGroup { Name = "فصل المنطق" }; _library.Classes.Add(cls); MarkDirty(); });
            var l1 = Wait(StartClassAsync(cls!))!;
            Check(l1.Name == "فصل المنطق — حصة 1" && ActiveSession == l1, "T3 first class lesson: " + l1.Name);
            Run(() => FinishLessonAsync(l1, "واجب 1", null, null));
            Check(SamePath(_libraryPath, userLib) && TeachingView.Classes.First(c => c.Id == cls!.Id).CurrentSessionId == l1.Id && TeachingView.Sessions.First(x => x.Id == l1.Id).Done, "T3 finished, back, class at lesson 1");

            // م4: حصة 2 ثم إلغاؤها: المجموعة ترجع إلى حصة 1، والاسم التالي لا يتكرر
            var l2 = Wait(StartClassAsync(TeachingView.Classes.First(c => c.Id == cls!.Id)))!;
            Check(l2.Name == "فصل المنطق — حصة 2", "T4 second lesson name: " + l2.Name);
            Check(Wait(RemoveLessonAsync(l2, cancel: true, ask: false)), "T4 cancel lesson 2");
            var c2 = TeachingView.Classes.First(c => c.Id == cls!.Id);
            Check(c2.CurrentSessionId == l1.Id && DefaultLessonName(c2) == "فصل المنطق — حصة 2", "T4 class back at lesson 1; next name: " + DefaultLessonName(c2));

            // م5: حصة 2 و3، ثم حذف حصة 2 (غير مفتوحة): الاسم التالي «حصة 4» لا «حصة 3» مكررة
            var l2b = Wait(StartClassAsync(TeachingView.Classes.First(c => c.Id == cls!.Id)))!;
            Run(() => FinishLessonAsync(l2b, null, null, null));
            var l3 = Wait(StartClassAsync(TeachingView.Classes.First(c => c.Id == cls!.Id)))!;
            Check(l3.Name == "فصل المنطق — حصة 3", "T5 third lesson: " + l3.Name);
            var l2here = _library.Sessions.First(x => x.Id == l2b.Id);
            Check(Wait(RemoveLessonAsync(l2here, cancel: false, ask: false)) && IsTeachingLibrary && ActiveSession == l3, "T5 deleting another (closed) lesson keeps the open one");
            Check(DefaultLessonName(_library.Classes.First(c => c.Id == cls!.Id)) == "فصل المنطق — حصة 4", "T5 no repeated name after a delete: " + DefaultLessonName(_library.Classes.First(c => c.Id == cls!.Id)));

            // م6: إعادة تسمية الحصة: سبورتها تتبع الاسم
            SmokeAskText = _ => "درس الكسور";
            try { RenameSession(l3); } finally { SmokeAskText = null; }
            Check(l3.Name == "درس الكسور" && _library.Books.First(b => b.Id == l3.BoardId).Title == "درس الكسور — سبورة", "T6 rename: board follows — " + _library.Books.First(b => b.Id == l3.BoardId).Title);

            // م7: المعلم يفتح مكتبة أخرى والحصة مفتوحة: الحصة تُغلق محفوظة (لم تنتهِ)، ولا «مكان عودة» قديم
            SwitchLibrary(otherLib);
            Check(Until(() => SamePath(_libraryPath, otherLib), 20_000) && ActiveSession == null && _tabs.Count == 0 && LessonReturnLibrary == null, "T7 switching library with a lesson open: closed cleanly, no stale return");
            Check(TeachingView.Sessions.First(x => x.Id == l3.Id) is { Done: false, Name: "درس الكسور" }, "T7 the lesson is saved, not finished");
            Check(!string.Equals(_settings.LastLibraryPath, teachPath, StringComparison.OrdinalIgnoreCase), "T7 the teaching library is not remembered as your last library");

            // م8: «تابع» الحصة من مكتبة أخرى: تُفتح على سبورتها
            OpenSessionAnywhere(TeachingView.Sessions.First(x => x.Id == l3.Id));
            Check(Until(() => IsTeachingLibrary && ActiveSession?.Id == l3.Id && ReaderShown && _currentBook?.Id == l3.BoardId, 30_000), "T8 continue from another library: opens on its board");
            Check(SamePath(LessonReturnLibrary ?? "", otherLib), "T8 returns to the library you came from");
            var live = ActiveSession!;

            // م9: أُغلقت كل تبويبات الحصة ثم فُتحت: ترجع بسبورتها (لا فارغة)
            CleanWorkspace();
            live.Tabs.Clear();
            OpenSessionProperly(live);
            Check(Until(() => ReaderShown && _currentBook?.Id == live.BoardId && _tabs.Count >= 1, 20_000), "T9 a lesson with no tabs reopens with its board");

            // م10: لا تبديل أثناء تصدير (ولا حصة جديدة في مكتبة خاطئة)
            _exporting = true;
            try
            {
                Check(!Wait(SwitchLibraryQuietAsync(userLib, remember: false)) && IsTeachingLibrary && ActiveSession == live, "T10 no library switch while an export is running");
            }
            finally { _exporting = false; HideBanner("busy"); }

            // م11: حصة محضّرة (لم تبدأ) ليست «تابع»، وتصير هي الحصة عند البدء
            var clsHere = _library.Classes.First(c => c.Id == cls!.Id);
            Run(() => FinishLessonAsync(live, null, null, null));
            Run(EnterTeachingAsync);
            clsHere = _library.Classes.First(c => c.Id == cls!.Id);
            var prep = CreateNextLesson(clsHere);
            prep.Plan = "خطة محضّرة";
            Check(!LessonStarted(prep) && clsHere.CurrentSessionId == prep.Id, "T11 a prepared lesson has not started");
            var started = Wait(StartClassAsync(clsHere))!;
            Check(started.Id == prep.Id && started.Lesson && started.Plan == "خطة محضّرة" && LessonStarted(started), "T11 the prepared lesson becomes the lesson, with its plan");
            Check(Wait(RemoveLessonAsync(started, cancel: true, ask: false)), "T11 cancel it");

            // ================= الطالب =================
            // ملف حصة من المعلم
            Run(() => SwitchLibraryQuietAsync(userLib, remember: false));
            LessonReturnLibrary = null;
            var give = Wait(CreateLessonAsync("حصة للطالب", null))!;
            Check(Until(() => ReaderShown && _currentBook?.Id == give.BoardId, 20_000), "S0 teacher lesson open");
            var ex = Wait(ExportSessionAsync(give, new SessionExportOptions(false, true, false), Path.Combine(dir, "تصدير"), CancellationToken.None), 180_000);
            Check(ex.Zip != null && File.Exists(ex.Zip), "S0 lesson zip");
            Run(() => FinishLessonAsync(give, "واجب الطالب", null, null));
            Check(SamePath(_libraryPath, userLib), "S0 back in the user library");

            // ط1: فتح الحصة من ملف: مكتبتها الخاصة، ومكتبتك تُتذكَّر
            var got = Wait(OpenLessonFileAsync(ex.Zip!), 120_000);
            Check(got != null && IsLessonLibrary && SamePath(LessonReturnLibrary ?? "", userLib) && ActiveSession == got, "S1 received lesson opens in its own library");
            string lessonLib = _libraryPath, lessonDir = Path.GetDirectoryName(lessonLib)!;

            // ط2: لا جلسة مذاكرة جديدة داخل مكتبة الحصة
            int before = _library.Sessions.Count;
            SmokeAskText = _ => "جلسة بالخطأ";
            try { Check(NewSessionDialog(fromTabs: false) == null && _library.Sessions.Count == before, "S2 no new study session inside a lesson's library"); }
            finally { SmokeAskText = null; }

            // ط3: الطالب أغلق كل التبويبات ثم فتح الحصة من القائمة: ترجع بسبورتها
            CleanWorkspace();
            got!.Tabs.Clear();
            var entry = ReceivedLessons(40).First(x => SamePath(x.Path, lessonLib));
            var again = Wait(OpenReceivedLessonAsync(entry));
            Check(again == got && Until(() => ReaderShown && _currentBook?.Id == got.BoardId, 20_000), "S3 reopening after closing every tab: back on its board");

            // ط4: فتح مكتبته من القائمة وهو داخل الحصة: خروج نظيف، ولا تُتذكَّر مكتبة الحصة
            SwitchLibrary(userLib);
            Check(Until(() => SamePath(_libraryPath, userLib), 20_000) && !IsLessonLibrary && LessonReturnLibrary == null && _tabs.Count == 0, "S4 opening your library from inside a lesson: clean exit");
            Check(!string.Equals(_settings.LastLibraryPath, lessonLib, StringComparison.OrdinalIgnoreCase) && !_settings.RecentFiles.Any(f => string.Equals(f, lessonLib, StringComparison.OrdinalIgnoreCase)),
                "S4 the lesson library is never your last / recent library");

            // ط5: المعلم داخل مكتبة الحصص (جاء من مكتبته) يفتح حصة من ملف ثم يغلقها: يعود إلى مكتبته هو
            Run(EnterTeachingAsync);
            Check(IsTeachingLibrary && SamePath(LessonReturnLibrary ?? "", userLib), "S5 in the teaching library");
            var same = Wait(OpenLessonFileAsync(ex.Zip!), 120_000);
            Check(same != null && IsLessonLibrary && SamePath(_libraryPath, lessonLib) && SamePath(LessonReturnLibrary ?? "", userLib), "S5 same file: your copy opens directly, return target kept");
            Run(CloseReceivedLessonAsync);
            Check(SamePath(_libraryPath, userLib) && LessonReturnLibrary == null && _tabs.Count == 0, "S5 closing returns to your own library");

            // ط6: «احذف الحصة» من داخل مكتبتها: تُغلق، ومجلدها إلى سلة المحذوفات، وتخرج من «حصص فتحتها»
            var open2 = Wait(OpenReceivedLessonAsync(ReceivedLessons(40).First(x => SamePath(x.Path, lessonLib))));
            Check(open2 != null && IsLessonLibrary, "S6 lesson open again");
            Check(Wait(RemoveLessonAsync(open2!, cancel: false, ask: false)), "S6 delete from inside");
            Check(SamePath(_libraryPath, userLib) && !Directory.Exists(lessonDir) && !ReceivedLessons(40).Any(x => SamePath(x.Path, lessonLib)), "S6 gone from the device and the list, back in your library");

            // ط7: ملف ليس حصة (ملف تالف باسم zip): رسالة واضحة، ولا شيء يتغير
            string junk = Path.Combine(dir, "ليس حصة.zip");
            File.WriteAllBytes(junk, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
            Dialogs.LastSmokeMessage = null;
            int folders = Directory.Exists(SmokeLessonRoot) ? Directory.GetDirectories(SmokeLessonRoot).Length : 0;
            Check(Wait(OpenLessonFileAsync(junk)) == null && SamePath(_libraryPath, userLib) && (Dialogs.LastSmokeMessage ?? "").Contains("ليس حصة")
                  && (Directory.Exists(SmokeLessonRoot) ? Directory.GetDirectories(SmokeLessonRoot).Length : 0) == folders, "S7 a file that is not a lesson: clear message, nothing changes");

            // ط8: حصة في القائمة حُذف مجلدها من خارج البرنامج: رسالة، وتخرج من القائمة
            var got2 = Wait(OpenLessonFileAsync(ex.Zip!), 120_000);
            Check(got2 != null && IsLessonLibrary, "S8 received again after the delete (new folder)");
            string lib2 = _libraryPath;
            Run(CloseReceivedLessonAsync);
            var ghost = new ReceivedLesson { Name = "حصة محذوفة", LessonId = "ghost", Path = Path.Combine(dir, "حصص", "لا شيء", "لا شيء" + Storage.LibraryExtension) };
            _settings.ReceivedLessons.Add(ghost);
            Check(Wait(OpenReceivedLessonAsync(ghost)) == null && SamePath(_libraryPath, userLib) && !_settings.ReceivedLessons.Contains(ghost), "S8 a missing lesson: message and removed from the list");

            // ط9: «أغلق الحصة» مرتين متتاليتين (نقر مزدوج): الثانية لا تفسد شيئًا
            Wait(OpenReceivedLessonAsync(ReceivedLessons(40).First(x => SamePath(x.Path, lib2))));
            var close1 = RunExclusiveAsync("إغلاق الحصة", CloseReceivedLessonAsync);
            var close2 = RunExclusiveAsync("إغلاق الحصة", CloseReceivedLessonAsync);
            Check(Until(() => close1.IsCompleted && close2.IsCompleted, 30_000) && SamePath(_libraryPath, userLib) && !IsLessonLibrary, "S9 double close is harmless");

            Console.WriteLine("SMOKE lesson logic (teacher + student): ok");
        }
        finally
        {
            SmokeAskText = null;
            _exporting = false;
            LessonReturnLibrary = null;
            _carry = null;
            SmokeTeachingLibraryPath = origTeach;
            SmokeLessonRoot = origRoot;
            _teachCache = null;
            _settings.ReceivedLessons.RemoveAll(x => x.Path.StartsWith(dir, StringComparison.OrdinalIgnoreCase));
            if (!SamePath(_libraryPath, origLib)) { var back = SwitchLibraryQuietAsync(origLib, remember: true); Until(() => back.IsCompleted, 30_000); }
            ShowShelf(false);
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }
}
