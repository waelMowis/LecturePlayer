using LecturePlayer.Data;
using LibVLCSharp.Shared;

namespace LecturePlayer;

/// <summary>
/// فحوص «كمّل من مكان ما وقفت» (المعرّف W-): آخر التبويبات تعود عند فتح المكتبة على الجهاز نفسه أو على جهاز آخر،
/// والتبويب الأخير يُفتح والفيديو متوقف على ثانيته، والتعارض بين جهازين يُسأل عنه، والأحدث يكسب في الدمج.
/// «الجهاز الآخر» = اسم جهاز مختلف على الجهاز نفسه (<see cref="Storage.DeviceNameForTest"/>).
/// </summary>
internal sealed partial class MainForm
{
    private void RunWorkspaceChecks(Action<string, string, Func<string?>> A, string dir, string libPath, Func<Func<Task>, bool> RunTask)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(15); } return cond(); }

        // مكتبة بدورتين وفيديو في كل منهما، وكتاب
        string wdir = Path.Combine(dir, "مساحة العمل");
        Directory.CreateDirectory(wdir);
        string v1 = Path.Combine(wdir, "أ.wav"), v2 = Path.Combine(wdir, "ب.wav");
        WriteToneWav(v1, 20); WriteToneWav(v2, 20);
        var lib = new CourseLibrary { Name = "مساحة" };
        var c1 = new Course { Name = "الأولى", Groups = { new LectureGroup { Name = "م", Videos = { new VideoItem { Path = v1, Title = "أ" } } } } };
        var c2 = new Course { Name = "الثانية", Groups = { new LectureGroup { Name = "م", Videos = { new VideoItem { Path = v2, Title = "ب" } } } } };
        lib.Courses.Add(c1); lib.Courses.Add(c2);
        string lf = Path.Combine(wdir, "مساحة" + Storage.LibraryExtension);
        Storage.SaveLibrary(lf, lib);

        WorkTab Tab(Course c, string video) => new() { Kind = WorkTab.CourseKind, Ref = c.Id, GroupId = c.Groups[0].Id, ItemPath = video, Title = c.Name };
        bool Open(string path) => RunTask(() => SwitchLibraryQuietAsync(path, remember: false, restoreTabs: true)) && SamePath(_libraryPath, path);
        bool Playing(string video) => _currentVideo != null && SamePath(_currentVideo.Path, video);

        var oldActivate = ActivateTabsForTest;
        string? oldDevice = Storage.DeviceNameForTest;
        try
        {
            ActivateTabsForTest = true;

            A("W-01", "الجهاز نفسه: تبويبان مفتوحان ثم إغلاق المكتبة وفتحها: يعودان، والأخير يُفتح على ثانيته والفيديو متوقف", () =>
            {
                Storage.DeviceNameForTest = "جهاز-أ";
                if (!Open(lf)) return "فتح";
                var g1 = _library.Courses[0].Groups[0]; var g2 = _library.Courses[1].Groups[0];
                PlayVideo(g1, g1.Videos[0]);
                if (!Until(() => Playing(v1) && _mp.IsPlaying, 20_000)) return "تشغيل الأول";
                PlayVideo(g2, g2.Videos[0], 7_000);
                if (!Until(() => Playing(v2) && _mp.IsPlaying && _mp.Time > 6_000, 20_000)) return "تشغيل الثاني";
                Thread.Sleep(300);
                SaveTabsForClose();
                SaveCurrentPosition();
                if (!TrySaveLibrary(out var err)) return "حفظ: " + err;
                StopPlaybackCore(clearCurrent: true);
                if (!RunTask(() => SwitchLibraryQuietAsync(libPath, remember: false))) return "مكتبة أخرى";
                if (!Open(lf)) return "إعادة الفتح";
                if (_tabs.Count != 2) return "عدد التبويبات: " + _tabs.Count;
                if (!Until(() => Playing(v2) && _mp.State is VLCState.Paused, 20_000)) return $"الأخير لم يُفتح متوقفًا: {_currentVideo?.Title} {_mp.State}";
                if (!Until(() => _mp.Time > 5_000, 5_000)) return "لم يعد إلى ثانيته: " + _mp.Time;
                if (_mp.Mute) return "بقي الصوت مكتومًا بعد الإيقاف";
                StopPlaybackCore(clearCurrent: true);
                return null;
            });

            A("W-02", "جهاز آخر لم يُفتح عليه شيء: تبويبات الجهاز الأول تعود وحدها، والأخير يُفتح", () =>
            {
                if (!RunTask(() => SwitchLibraryQuietAsync(libPath, remember: false))) return "مكتبة أخرى";
                Storage.DeviceNameForTest = "جهاز-ب";
                _settings.OpenTabs.Remove(TabsKeyFor(lf));   // لا شيء محفوظ على «جهاز-ب»
                if (!Open(lf)) return "فتح";
                if (_tabs.Count != 2 || !_tabs.Any(t => t.ItemPath == v1) || !_tabs.Any(t => t.ItemPath == v2)) return "التبويبات: " + string.Join(",", _tabs.Select(t => t.Title));
                if (_bannerKey != "workspace" || _bannerActionHandler != null) return "لا شريط «رجعت تبويباتك»";
                if (!Until(() => Playing(v2), 20_000)) return "الأخير لم يُفتح";
                StopPlaybackCore(clearCurrent: true);
                return null;
            });

            A("W-03", "جهاز آخر عليه تبويبات مختلفة: تبقى تبويباته ويُسأل «كمّل من هناك»؛ والضغط يأتي بتبويبات الجهاز الآخر", () =>
            {
                // «جهاز-أ» يعمل الآن على الدورة الأولى وحدها (أحدث)
                if (!RunTask(() => SwitchLibraryQuietAsync(libPath, remember: false))) return "مكتبة أخرى";
                var l = Storage.LoadLibrary(lf);
                l.Workspace = new LibraryWorkspace { Tabs = { Tab(l.Courses[0], v1), Tab(l.Courses[1], v2) }, Active = 0, Device = "جهاز-أ", UpdatedUtc = DateTime.UtcNow.AddMinutes(1) };
                Storage.SaveLibrary(lf, l);
                // «جهاز-ب» عنده تبويب واحد قديم
                Storage.DeviceNameForTest = "جهاز-ب";
                _settings.OpenTabs[TabsKeyFor(lf)] = new TabsState { Tabs = { Tab(l.Courses[1], v2) }, Active = 0, UpdatedUtc = DateTime.UtcNow.AddHours(-1) };
                if (!Open(lf)) return "فتح";
                if (_tabs.Count != 1) return "استُبدلت تبويبات هذا الجهاز بلا سؤال: " + _tabs.Count;
                if (_bannerKey != "workspace" || _bannerActionHandler == null) return "لا شريط «كمّل من هناك»";
                _bannerActionHandler();
                if (_tabs.Count != 2) return "«كمّل من هناك» لم يأتِ بالتبويبات: " + _tabs.Count;
                if (!Until(() => Playing(v1), 20_000)) return "تبويب الجهاز الآخر الأخير لم يُفتح: " + _currentVideo?.Title;
                StopPlaybackCore(clearCurrent: true);
                return null;
            });

            A("W-04", "الدمج بين جهازين: مساحة العمل الأحدث تكسب في الاتجاهين، والأقدم لا يكتب فوقها", () =>
            {
                var a = Storage.LoadLibrary(lf); var b = Storage.LoadLibrary(lf);
                a.Workspace = new LibraryWorkspace { Tabs = { Tab(a.Courses[0], v1) }, Active = 0, Device = "أ", UpdatedUtc = DateTime.UtcNow };
                b.Workspace = new LibraryWorkspace { Tabs = { Tab(b.Courses[1], v2) }, Active = 0, Device = "ب", UpdatedUtc = DateTime.UtcNow.AddMinutes(-5) };
                var r1 = LibrarySync.Merge(a, b);
                if (a.Workspace!.Device != "أ" || r1.UpdatedWorkspace) return "الأقدم كتب فوق الأحدث";
                var r2 = LibrarySync.Merge(b, a);
                if (b.Workspace!.Device != "أ" || !r2.UpdatedWorkspace) return "الأحدث لم يصل";
                return r2.Total == 0 ? null : "مساحة العمل عُدّت تغييرًا يُعلن عنه";
            });

            A("W-05", "تبويب لشيء لم يعد موجودًا (كتاب حُذف) يُسقط بلا خطأ، والتبويب النشط يبقى صحيحًا", () =>
            {
                if (!RunTask(() => SwitchLibraryQuietAsync(libPath, remember: false))) return "مكتبة أخرى";
                Storage.DeviceNameForTest = "جهاز-ج";
                var l = Storage.LoadLibrary(lf);
                var gone = new WorkTab { Kind = WorkTab.BookKind, Ref = "لا-يوجد", Title = "كتاب محذوف" };
                l.Workspace = new LibraryWorkspace { Tabs = { gone, Tab(l.Courses[0], v1), Tab(l.Courses[1], v2) }, Active = 2, Device = "جهاز-د", UpdatedUtc = DateTime.UtcNow.AddMinutes(2) };
                Storage.SaveLibrary(lf, l);
                _settings.OpenTabs.Remove(TabsKeyFor(lf));
                if (!Open(lf)) return "فتح";
                if (_tabs.Count != 2 || _tabs.Any(t => t.Ref == "لا-يوجد")) return "التبويبات: " + _tabs.Count;
                if (!Until(() => Playing(v2), 20_000)) return "التبويب النشط خطأ: " + _currentVideo?.Title;
                StopPlaybackCore(clearCurrent: true);
                return null;
            });

            A("W-07", "تبويب مستعاد لم يعمل فيديوه: الفيديو الذي تشغّله بعده لا يقف وحده", () =>
            {
                // بلا استعادة: لا تبويب مستعاد معلّق يغيّر الحالة أثناء الفحص
                if (!RunTask(() => SwitchLibraryQuietAsync(libPath, remember: false))) return "مكتبة أخرى";
                if (!RunTask(() => SwitchLibraryQuietAsync(lf, remember: false)) || !SamePath(_libraryPath, lf)) return "فتح";
                StopPlaybackCore(clearCurrent: true);
                Until(() => false, 600);
                _pauseOnPlayingUntilUtc = DateTime.UtcNow.AddSeconds(15);   // كما يتركه OpenRestoredTab
                _pauseOnPlayingPath = Path.Combine(wdir, "غير-موجود.wav");
                var g = _library.Courses[0].Groups[0];
                PlayVideo(g, g.Videos[0]);
                if (!Until(() => Playing(v1) && _mp.IsPlaying, 20_000)) return "التشغيل";
                Thread.Sleep(900); Application.DoEvents();
                string? r = _mp.IsPlaying ? null : "وقف الفيديو وحده: " + _mp.State;
                StopPlaybackCore(clearCurrent: true);
                return r;
            });

            A("W-06", "فتح آخر مكتبة عند التشغيل: داخل بحسابه على جهاز شخصي نعم (ويُعطَّل من الإعدادات)، وعلى الجهاز المشترك لا", () =>
            {
                var s = new AppSettings();
                if (ShouldOpenLastOnStart(s)) return "بلا حساب ولا إعداد";
                s.Account = new GoogleAccountInfo { SharedDevice = false };
                if (!ShouldOpenLastOnStart(s)) return "حساب على جهاز شخصي";
                s.OpenLastWhenSignedIn = false;
                if (ShouldOpenLastOnStart(s)) return "عُطّل من الإعدادات ولم يُحترم";
                s.OpenLastWhenSignedIn = true; s.Account.SharedDevice = true;
                return ShouldOpenLastOnStart(s) ? "جهاز مشترك" : null;
            });
        }
        finally
        {
            ActivateTabsForTest = oldActivate;
            _pauseOnPlayingUntilUtc = default; _pauseOnPlayingPath = null;
            Storage.DeviceNameForTest = oldDevice;
            try { StopPlaybackCore(clearCurrent: true); } catch { }
            _settings.OpenTabs.Remove(TabsKeyFor(lf));
            if (!SamePath(_libraryPath, libPath)) RunTask(() => SwitchLibraryQuietAsync(libPath, remember: false));
        }
    }
}
