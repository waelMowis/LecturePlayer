using System.Diagnostics;
using LecturePlayer.Data;
using LibVLCSharp.Shared;

namespace LecturePlayer;

/// <summary>
/// سيناريو المستخدم السريع (المعرّف SC-): بدء حصة وإنهاؤها فجأة ← بث ← محاضرة ← إغلاق الكل ← حصة ← فتح جلسة (حصة سابقة)،
/// بين كل ضغطة والتالية 0 أو 40 أو 150 ms، ثلاث جولات. كل خطوة تُقاس بالمللي ثانية:
/// زمن الضغطة نفسها على الواجهة، والزمن حتى تستقر الحالة، وأطول توقف للواجهة أثناء الجولة (مسبار يطرق الواجهة كل 15 ms).
/// وبعد كل خطوة فحص دقيق للحالة: المكتبة المفتوحة، والجلسة، والتبويبات، وما يعمل في المشغّل فعلًا.
/// كله على مكتبة التدقيق ومكتبة حصص مؤقتة وملفات نغمة مولَّدة.
/// </summary>
internal sealed partial class MainForm
{
    /// <summary>للفحص: آخر جدول قياس للسيناريو (يُطبع ويُكتب في السجل).</summary>
    internal readonly List<string> ScenarioTimings = new();

    private void RunScenarioChecks(Action<string, string, Func<string?>> A, string dir, string libPath, Func<Func<Task>, bool> RunTask)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(5); } return cond(); }
        static void Pump(int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); do { Application.DoEvents(); Thread.Sleep(2); } while (DateTime.UtcNow < w); }

        string sdir = Path.Combine(dir, "سيناريو"); Directory.CreateDirectory(sdir);
        string teachPath = Path.Combine(sdir, "حصصي", "حصصي" + Storage.LibraryExtension);
        Directory.CreateDirectory(Path.GetDirectoryName(teachPath)!);
        string lectureFile = Path.Combine(sdir, "محاضرة السيناريو.wav"); WriteToneWav(lectureFile, 40);
        string radioFile = Path.Combine(sdir, "بث السيناريو.wav"); WriteToneWav(radioFile, 90);
        var teach = new CourseLibrary { Name = "حصصي" };
        var clsSeed = new ClassGroup { Name = "فصل السيناريو" };
        teach.Classes.Add(clsSeed);
        Storage.SaveLibrary(teachPath, teach);
        var channel = new LiveChannel { Name = "بث السيناريو", Url = new Uri(radioFile).AbsoluteUri, Kind = LiveKind.Radio };

        string? origTeach = SmokeTeachingLibraryPath;
        string? oldLocal = M3u.SmokeLocalFile;
        bool wasShelf = _shelfMode, wasLessons = _lessonsMode, wasCollapsed = _split.Panel2Collapsed;
        string? origReturn = LessonReturnLibrary;
        bool oldAuto = _settings.AutoPlayNext;
        var known = new HashSet<string>();
        StudySession? previous = null;   // «الجلسة» التي تُفتح أثناء الحصة: حصة سابقة للمجموعة نفسها

        bool Playing(Func<bool> what) => what() && _mp.State == VLCState.Playing && _mp.Time > 100;
        VideoItem? LectureInLibrary() => _library.AllVideos.FirstOrDefault(v => SamePath(v.Path, lectureFile));
        ClassGroup TeachClass() => TeachingView.Classes.First(c => c.Id == clsSeed.Id);
        bool NewLessonActive(bool idle = true) => ActiveSession is { Lesson: true } s && s.ClassId == clsSeed.Id && !known.Contains(s.Id) && (!idle || BusyOperation == null);

        // مسبار الواجهة: يطرقها كل 15 ms ويسجّل أطول انتظار (توقف الواجهة الفعلي بالمللي ثانية)
        long probeMax = 0; string probeAt = "";
        var probeStop = new CancellationTokenSource();
        string stepNow = "";
        void StartProbe()
        {
            probeMax = 0; probeAt = "";
            var token = probeStop.Token;
            new Thread(() =>
            {
                var sw = new Stopwatch();
                while (!token.IsCancellationRequested && !IsDisposed)
                {
                    using var done = new ManualResetEventSlim();
                    sw.Restart();
                    try { BeginInvoke(new Action(done.Set)); } catch { return; }
                    done.Wait(10_000);
                    long ms = sw.ElapsedMilliseconds;
                    if (ms > probeMax) { probeMax = ms; probeAt = stepNow; }
                    Thread.Sleep(15);
                }
            }) { IsBackground = true, Name = "scenario-probe" }.Start();
        }

        A("SC-00", "ضغطة على عملية أخرى أثناء انتقال لا تضيع: تُنفَّذ بعده بالترتيب، والأحدث يحل محل المنتظر، والمكرر يُتجاهل، والأمر المؤجل (تشغيل البث) بعد الانتقال", () =>
        {
            var order = new List<string>();
            var gate = new TaskCompletionSource();
            var gates = new List<TaskCompletionSource> { gate };
            try
            {
            var first = RunExclusiveAsync("انتقال طويل", async () => { order.Add("1"); await gate.Task; order.Add("1-end"); });
            var dup = RunExclusiveAsync("انتقال طويل", () => { order.Add("dup"); return Task.CompletedTask; });
            if (!dup.IsCompleted || dup.Result) return "المكرر لم يُتجاهل";
            var b = RunExclusiveAsync("ب", () => { order.Add("ب"); return Task.CompletedTask; });
            var c = RunExclusiveAsync("ج", () => { order.Add("ج"); return Task.CompletedTask; });
            if (!Until(() => b.IsCompleted, 1000) || b.Result) return "«ب» لم يُستبدل بالأحدث «ج»";
            if (PendingOperation != "ج") return "المنتظر: " + PendingOperation;
            RunWhenIdle("تشغيل", () => order.Add("idle"));
            if (!HasDeferredAction) return "الأمر لم يؤجَّل والانتقال جارٍ";
            gate.SetResult();
            if (!Until(() => first.IsCompleted && c.IsCompleted && !HasDeferredAction && order.Contains("idle"), 3000)) return "لم ينتهِ: " + string.Join(",", order);
            string got = string.Join(",", order);
            if (got != "1,1-end,ج,idle") return "الترتيب: " + got;
            if (!c.Result || BusyOperation != null || PendingOperation != null) return "الحالة بعد الانتهاء غير نظيفة";
            // عملية جديدة بعد أمر مؤجل تلغيه (الضغطة الأحدث تكسب)
            order.Clear();
            gate = new TaskCompletionSource();
            var g2 = gate; gates.Add(g2);
            var t1 = RunExclusiveAsync("انتقال", async () => { await g2.Task; });
            RunWhenIdle("تشغيل", () => order.Add("idle"));
            var t2 = RunExclusiveAsync("أحدث", () => { order.Add("أحدث"); return Task.CompletedTask; });
            g2.SetResult();
            Until(() => t1.IsCompleted && t2.IsCompleted, 3000);
            Until(() => false, 200);
            return string.Join(",", order) == "أحدث" ? null : "بعد عملية أحدث: " + string.Join(",", order);
            }
            finally
            {
                // فشل في المنتصف لا يترك «انتقالًا» عالقًا يعطّل كل ما بعده
                foreach (var g in gates) g.TrySetResult();
                Until(() => BusyOperation == null && PendingOperation == null, 3000);
            }
        });

        try
        {
            _settings.AutoPlayNext = false;
            M3u.SmokeLocalFile = channel.Url;
            SmokeTeachingLibraryPath = teachPath; LessonReturnLibrary = null; _teachCache = null;
            if (!SamePath(_libraryPath, libPath) && !RunTask(() => SwitchLibraryQuietAsync(libPath, remember: false))) throw new Exception("audit library did not reopen");
            var course = new Course { Id = "scn", Name = "دورة السيناريو", Groups = { new LectureGroup { Id = "scg", Name = "محاضرات", Videos = { new VideoItem { Path = lectureFile, Title = "محاضرة السيناريو", DurationMs = 40_000 } } } } };
            _library.Courses.RemoveAll(c => c.Id == "scn");
            _library.Courses.Add(course);
            _library.Sessions.RemoveAll(s => s.Name == "جلسة السيناريو");
            var study = new StudySession { Name = "جلسة السيناريو", Tabs = { new WorkTab { Kind = WorkTab.CourseKind, Ref = "scn", GroupId = "scg", ItemPath = lectureFile, Title = "دورة السيناريو" } } };
            _library.Sessions.Add(study);
            RebuildTree();
            _dirty = true; TrySaveLibrary(out _);

            // حصة سابقة حقيقية للمجموعة (بدء وإنهاء عاديان) لتُفتح «جلسة» أثناء الحصة الجديدة
            StudySession? seeded = null;
            if (!RunTask(async () => seeded = await StartClassAsync(TeachClass())) || seeded == null) throw new Exception("seed lesson did not start");
            known.Add(seeded.Id);
            if (!RunTask(() => FinishLessonAsync(seeded, null, null, null))) throw new Exception("seed lesson did not finish");
            previous = seeded;

            int round = 0;
            foreach (int gap in new[] { 150, 40, 0 })
            {
                round++;
                int r = round;
                A($"SC-0{r}", $"السيناريو السريع (الجولة {r}، بين الضغطات {gap} ms): حصة تُنهى فجأة ← بث ← محاضرة ← إغلاق الكل ← حصة ← فتح جلسة — كل خطوة تستقر على الحالة الصحيحة", () =>
                {
                    var rows = new List<string>();
                    long Click(string step, Action a)
                    {
                        stepNow = step;
                        var sw = Stopwatch.StartNew();
                        a();
                        long ms = sw.ElapsedMilliseconds;
                        rows.Add($"{step}: click {ms} ms");
                        return ms;
                    }
                    long Settle(string step, Func<bool> ok, int maxMs)
                    {
                        var sw = Stopwatch.StartNew();
                        bool good = Until(ok, maxMs);
                        long ms = sw.ElapsedMilliseconds;
                        rows[^1] += good ? $", settled {ms} ms" : $", NOT settled after {ms} ms";
                        return good ? ms : -1;
                    }
                    int releases0 = StatFreezeGuardReleases;
                    int lessons0 = TeachingView.Sessions.Count(s => s.ClassId == clsSeed.Id);
                    var clicks = new List<long>();
                    string? why = null;
                    StartProbe();
                    try
                    {
                        // 1) بدء الحصة، وإنهاؤها فجأة بمجرد ظهورها
                        clicks.Add(Click("start lesson", () => StartClass(TeachClass())));
                        // الجولة الأخيرة: «إنهاء» بمجرد ظهور الحصة، ولو كان بدؤها لم يكتمل بعد (سبورتها تُحمَّل)
                        if (Settle("start lesson", () => NewLessonActive(idle: gap > 0), 20_000) < 0) return "الحصة لم تبدأ: " + Describe();
                        var lesson1 = ActiveSession!;
                        known.Add(lesson1.Id);
                        Pump(gap);
                        clicks.Add(Click("end lesson abruptly", () => _ = RunExclusiveAsync("إنهاء الحصة", () => FinishLessonAsync(lesson1, null, null, null))));
                        Pump(gap);

                        // 2) البث، والإنهاء (والعودة إلى مكتبتك) قد يكون جاريًا
                        clicks.Add(Click("open live", () => PlayLiveFromUser(channel)));
                        if (Settle("open live", () => BusyOperation == null && !IsTeachingLibrary && SamePath(_libraryPath, libPath) && Playing(() => _currentLive?.Url == channel.Url), 20_000) < 0)
                            return $"بعد إنهاء الحصة وفتح البث: {Describe()}";
                        if (ActiveSession != null) return "بقيت جلسة مفتوحة بعد إنهاء الحصة: " + ActiveSession.Name;
                        if (TeachingView.Sessions.FirstOrDefault(s => s.Id == lesson1.Id) is not { Done: true }) return "الحصة المنهاة فجأة لم تُحفظ منتهية";
                        Pump(gap);

                        // 3) محاضرة من مكتبتك
                        var lec = LectureInLibrary();
                        if (lec == null || _library.FindGroupOf(lec) is not { } lg) return "المحاضرة ليست في مكتبتك";
                        clicks.Add(Click("open lecture", () => { SelectItem(lec); PlayVideo(lg, lec); }));
                        if (Settle("open lecture", () => _currentLive == null && Playing(() => ReferenceEquals(_currentVideo, lec)), 15_000) < 0) return "المحاضرة لم تعمل بدل البث: " + Describe();
                        Pump(gap);

                        // 4) إغلاق الكل
                        clicks.Add(Click("close all", CloseAllTabs));
                        if (Settle("close all", () => _tabs.Count == 0 && _currentVideo == null && _currentLive == null && _mp.State is not (VLCState.Playing or VLCState.Opening or VLCState.Buffering), 5000) < 0)
                            return "بعد «إغلاق الكل» ما زال شيء مفتوحًا: " + Describe();
                        Pump(gap);

                        // 5) حصة جديدة
                        clicks.Add(Click("start lesson again", () => StartClass(TeachClass())));
                        if (Settle("start lesson again", () => NewLessonActive() && ReaderShown && _currentBook?.Id == ActiveSession!.BoardId, 20_000) < 0) return "الحصة الثانية لم تُفتح على سبورتها: " + Describe();
                        var lesson2 = ActiveSession!;
                        known.Add(lesson2.Id);
                        Pump(gap);

                        // 6) فتح جلسة (الحصة السابقة) أثناء الحصة
                        var prev = _library.Sessions.FirstOrDefault(s => s.Id == previous!.Id);
                        if (prev == null) return "الحصة السابقة ليست في مكتبة الحصص";
                        clicks.Add(Click("open session", () => OpenSessionAnywhere(prev)));
                        if (Settle("open session", () => ActiveSession?.Id == prev.Id && BusyOperation == null && ReaderShown && _currentBook?.Id == prev.BoardId, 15_000) < 0)
                            return "الجلسة لم تُفتح على سبورتها: " + Describe();
                        if (_library.Sessions.FirstOrDefault(s => s.Id == lesson2.Id) is not { } kept || kept.BoardId == null || kept.Tabs.Count == 0)
                            return "الحصة الجارية ضاعت أو فقدت تبويباتها عند فتح الجلسة";

                        // الحصص: واحدة لكل «بدء»، لا أكثر ولا أقل
                        int made = TeachingView.Sessions.Count(s => s.ClassId == clsSeed.Id) - lessons0;
                        if (made != 2) return $"عدد الحصص الجديدة {made} بدل 2";
                        if (StatFreezeGuardReleases != releases0) return "علق الرسم موقوفًا 4 ث (شبكة الأمان أعادته)";
                        // الضغطة نفسها لا تحبس الواجهة
                        if (clicks.Max() > 600) why = $"أطول ضغطة حبست الواجهة {clicks.Max()} ms";
                        previous = lesson2;
                        // الحصة الثانية تُعلَّم منتهية (كما ينهيها المعلم)، وإلا فـ «ابدأ الحصة» في الجولة التالية يكملها — وهذا صحيح لا خطأ
                        kept.Done = true; kept.UpdatedUtc = DateTime.UtcNow;
                        MarkDirty();
                        return why;
                    }
                    finally
                    {
                        probeStop.Cancel(); probeStop = new CancellationTokenSource();
                        rows.Add($"longest UI stall {probeMax} ms at «{probeAt}»");
                        string table = $"round {r} (gap {gap} ms): " + string.Join(" | ", rows);
                        ScenarioTimings.Add(table);
                        Console.WriteLine("SCENARIO " + table);
                        Log.Info("scenario " + table);
                        // تنظيف الجولة: الجلسة تُغلق ونعود إلى مكتبتك
                        if (ActiveSession != null) RunTask(() => CloseSessionCleanAsync(markDone: false));
                        if (IsTeachingLibrary) RunTask(LeaveTeachingAsync);
                        if (!SamePath(_libraryPath, libPath)) RunTask(() => SwitchLibraryQuietAsync(libPath, remember: false));
                        try { CloseAllTabs(); } catch { }
                    }
                });
            }

            A("SC-04", "جلسة مذاكرة من مكتبتك بعد السيناريو: تُفتح على محاضرتها وتعمل، وتُغلق نظيفة", () =>
            {
                var s = _library.Sessions.FirstOrDefault(x => x.Name == "جلسة السيناريو");
                if (s == null) return "الجلسة ليست في مكتبتك";
                var sw = Stopwatch.StartNew();
                OpenSessionAnywhere(s);
                long click = sw.ElapsedMilliseconds;
                if (!Until(() => ActiveSession == s && _currentVideo != null && SamePath(_currentVideo.Path, lectureFile) && _mp.State == VLCState.Playing, 15_000)) return "لم تعمل: " + Describe();
                long open = sw.ElapsedMilliseconds;
                RunTask(() => CloseSessionCleanAsync(markDone: false));
                Console.WriteLine($"SCENARIO study session: click {click} ms, playing after {open} ms");
                return ActiveSession == null && _tabs.Count == 0 ? null : "لم تُغلق نظيفة";
            });

            A("SC-05", "بعد كل السيناريو: المكتبتان تُقرآن سليمتين من القرص، وكل حصة لها سبورة على القرص، ولا عملية عالقة", () =>
            {
                if (BusyOperation != null) return "عملية عالقة: " + BusyOperation;
                var t = Storage.LoadLibrary(teachPath);
                var mine = Storage.LoadLibrary(libPath);
                if (!mine.Courses.Any(c => c.Id == "scn")) return "دورة السيناريو ضاعت من مكتبتك";
                var lessons = t.Sessions.Where(s => s.ClassId == clsSeed.Id).ToList();
                if (lessons.Count != 7) return $"الحصص في مكتبة الحصص {lessons.Count} بدل 7";
                foreach (var l in lessons)
                {
                    var b = t.Books.FirstOrDefault(x => x.Id == l.BoardId);
                    if (b == null || !File.Exists(b.LocalPath)) return $"«{l.Name}» بلا سبورة على القرص";
                }
                return lessons.Select(l => l.Id).Distinct().Count() == lessons.Count ? null : "حصة مكررة";
            });
        }
        finally
        {
            probeStop.Cancel();
            if (ActiveSession != null) RunTask(() => CloseSessionCleanAsync(markDone: false));
            if (IsTeachingLibrary) RunTask(LeaveTeachingAsync);
            SmokeTeachingLibraryPath = origTeach; LessonReturnLibrary = origReturn; _teachCache = null;
            _settings.AutoPlayNext = oldAuto; M3u.SmokeLocalFile = oldLocal;
            if (!SamePath(_libraryPath, libPath)) RunTask(() => SwitchLibraryQuietAsync(libPath, remember: false));
            _library.Courses.RemoveAll(c => c.Id == "scn");
            _library.Sessions.RemoveAll(s => s.Name == "جلسة السيناريو");
            RebuildTree();
            _dirty = true; TrySaveLibrary(out _);
            // لوحة المكتبة كما كانت (فتح السبورات يعرض «الكتب»): الفحوص التالية تبدأ من الحال نفسها
            if (wasLessons) ShowLessonsView(); else ShowShelf(wasShelf);
            if (_split.Panel2Collapsed != wasCollapsed) ToggleSidePanel();
        }

        string Describe() =>
            $"lib={Path.GetFileNameWithoutExtension(_libraryPath)} teaching={IsTeachingLibrary} busy={BusyOperation ?? "-"} session={ActiveSession?.Name ?? "-"} tabs={_tabs.Count} " +
            $"live={_currentLive?.Name ?? "-"} video={(_currentVideo == null ? "-" : Path.GetFileName(_currentVideo.Path))} book={_currentBook?.Title ?? "-"} reader={ReaderShown} vlc={_mp.State} t={_mp.Time}";
    }
}

internal sealed partial class MainForm
{
    internal static string? CloseLoadTeachPath, CloseLoadLibPath, CloseLoadLessonId, CloseLoadSessionId;

    /// <summary>
    /// آخر خطوة في الفحص الآلي قبل إغلاق البرنامج: حصة ← فتح جلسة (حصة سابقة) ← ويُغلق البرنامج فورًا بلا انتظار
    /// (الفحص يغلقه بعد عودة هذه الدالة مباشرة). ما بعد الإغلاق يُفحص في <see cref="SmokeTest"/>: المكتبتان سليمتان والزمن.
    /// </summary>
    internal void PrepareCloseUnderLoad()
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(5); } return cond(); }
        void Run(Func<Task> f) { var t = f(); if (!Until(() => t.IsCompleted, 60_000)) throw new Exception("close-under-load: timed out"); if (t.IsFaulted) throw t.Exception!.GetBaseException(); }
        string d = Path.Combine(Path.GetTempPath(), "masar-close-load-" + Guid.NewGuid().ToString("N")[..8]);
        string teachPath = Path.Combine(d, "حصصي", "حصصي" + Storage.LibraryExtension), libPath = Path.Combine(d, "مكتبتي" + Storage.LibraryExtension);
        Directory.CreateDirectory(Path.GetDirectoryName(teachPath)!);
        var teach = new CourseLibrary { Name = "حصصي" };
        var cls = new ClassGroup { Name = "فصل الإغلاق" };
        teach.Classes.Add(cls);
        Storage.SaveLibrary(teachPath, teach);
        Storage.SaveLibrary(libPath, new CourseLibrary { Name = "مكتبتي" });
        SmokeTeachingLibraryPath = teachPath; LessonReturnLibrary = null; _teachCache = null;
        Run(() => SwitchLibraryQuietAsync(libPath, remember: false));
        StudySession? a = null, b = null;
        Run(async () => a = await StartClassAsync(TeachingView.Classes.First(c => c.Id == cls.Id)));
        Run(() => FinishLessonAsync(a!, null, null, null));
        Run(async () => b = await StartClassAsync(TeachingView.Classes.First(c => c.Id == cls.Id)));
        var prev = _library.Sessions.First(s => s.Id == a!.Id);
        OpenSessionAnywhere(prev);   // ولا انتظار: الإغلاق يأتي فورًا
        CloseLoadTeachPath = teachPath; CloseLoadLibPath = libPath; CloseLoadLessonId = b!.Id; CloseLoadSessionId = a!.Id;
        Console.WriteLine($"SMOKE close under load: lesson + session open, closing now (session={ActiveSession?.Name})");
    }

    /// <summary>بعد خروج الفحص: الإغلاق تحت الحمل حفظ كل شيء، وكان سريعًا.</summary>
    internal static Exception? CloseUnderLoadVerdict()
    {
        if (CloseLoadTeachPath == null) return null;
        try
        {
            string summary = Boot.CloseSummary();
            Console.WriteLine("SMOKE close under load: perf close " + summary);
            var t = Storage.LoadLibrary(CloseLoadTeachPath);
            Storage.LoadLibrary(CloseLoadLibPath!);
            var lesson = t.Sessions.FirstOrDefault(s => s.Id == CloseLoadLessonId);
            var session = t.Sessions.FirstOrDefault(s => s.Id == CloseLoadSessionId);
            if (lesson == null || session == null) return new Exception("close under load: a lesson was lost");
            foreach (var s in new[] { lesson, session })
                if (t.Books.FirstOrDefault(x => x.Id == s.BoardId) is not { } board || !File.Exists(board.LocalPath))
                    return new Exception($"close under load: «{s.Name}» lost its board");
            if (lesson.Tabs.Count == 0 || session.Tabs.Count == 0) return new Exception("close under load: lesson tabs lost");
            // الشباك يختفي خلال ثانية من طلب الإغلاق (الحفظ قبله)
            var phases = Boot.ClosePhases;
            long toHidden = phases.TakeWhile(p => p.What != "saved").Sum(p => p.Ms) + phases.FirstOrDefault(p => p.What == "saved").Ms;
            if (toHidden > 1500) return new Exception($"close under load: window stayed {toHidden} ms before hiding ({summary})");
            return null;
        }
        catch (Exception ex) { return ex; }
    }
}
