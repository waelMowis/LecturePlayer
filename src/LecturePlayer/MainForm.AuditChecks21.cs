using LecturePlayer.Data;
using LecturePlayer.UI;
using LibVLCSharp.Shared;

namespace LecturePlayer;

/// <summary>
/// فحوص شاشة «عبادتي» الكاملة والمصحف (I-23..I-28): التبويب المثبّت ومساحة العرض، والتعليم من بطاقات الصلوات،
/// وبطاقة الرئيسية، وعلامة «وقفت هنا» المتزامنة، وعرض السورة كاملة، والتمرير التلقائي في WebView2 حقيقي.
/// </summary>
internal sealed partial class MainForm
{
    private void RunIbadaViewChecks(Action<string, string, Func<string?>> A, string dir, string libPath, Func<Func<Task>, bool> RunTask)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(15); } return cond(); }
        var riyadh = new IbadaPlace { Name = "الرياض", CountryCode = "SA", Latitude = 24.68773, Longitude = 46.72185, TimeZone = "Asia/Riyadh" };
        var oldIbada = _settings.Ibada; var oldNow = IbadaNowForTest; var oldAcc = _settings.Account; var oldQ = Quran.ForTest; var oldQNow = QuranPage.NowForTest;
        string logBackup = LocalIbadaLogPath + ".before-view-test";
        try
        {
            _settings.Account = null;
            if (File.Exists(LocalIbadaLogPath)) File.Move(LocalIbadaLogPath, logBackup, overwrite: true);
            _ibadaLog = null;
            _settings.Ibada = new IbadaSettings { Place = riyadh, Remind = false, RemindAdhkar = false };
            var day = _settings.Ibada.For(new DateOnly(2026, 12, 5))!;
            void At(DateTime local) => IbadaNowForTest = () => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), riyadh.Zone());
            At(day.Dhuhr.AddMinutes(20));

            string vdir = Path.Combine(dir, "عبادتي-شاشة");
            Directory.CreateDirectory(vdir);
            string tone = Path.Combine(vdir, "نغمة.wav");
            WriteToneWav(tone, 30);
            var lib = new CourseLibrary { Name = "شاشة" };
            lib.Courses.Add(new Course { Name = "د", Groups = { new LectureGroup { Name = "م", Videos = { new VideoItem { Path = tone, Title = "نغمة" } } } } });
            string lf = Path.Combine(vdir, "شاشة" + Storage.LibraryExtension);
            Storage.SaveLibrary(lf, lib);

            A("I-23", "«عبادتي» تبويب مثبّت يأخذ مساحة العرض: يقف الفيديو، ويُخفى شريط التحكم، وفتح فيديو أو الرئيسية يعيد المساحة", () =>
            {
                if (!RunTask(() => SwitchLibraryQuietAsync(lf, remember: false)) || !SamePath(_libraryPath, lf)) return "فتح المكتبة";
                var g = _library.Courses[0].Groups[0];
                PlayVideo(g, g.Videos[0]);
                if (!Until(() => _mp.IsPlaying, 20_000)) return "التشغيل";
                if (_tabStrip is not { Visible: true } || !_tabStrip.PinText.Contains("عبادتي") || _tabStrip.PinRectForTest.IsEmpty) return "التبويب المثبّت: " + _tabStrip?.PinText;
                ShowIbada();
                if (!IbadaShown || !_tabStrip.PinActive) return "لم تظهر الشاشة";
                if (!Until(() => _mp.State == VLCState.Paused, 5_000)) return "لم يقف الفيديو: " + _mp.State;
                if (_controlCard.Visible) return "شريط التحكم ظاهر فوق «عبادتي»";
                if (_ibadaView!.Bounds.Width < _videoArea.ClientSize.Width - 2) return "لا تملأ مساحة العرض";
                PlayVideo(g, g.Videos[0]);
                if (IbadaShown || _tabStrip.PinActive) return "فتح فيديو لم يُخفِ «عبادتي»";
                if (!_controlCard.Visible) return "شريط التحكم لم يعد";
                ShowIbada();
                GoHome();
                if (IbadaShown) return "الرئيسية لم تُخفِ «عبادتي»";
                StopPlaybackCore(clearCurrent: true);
                return null;
            });

            A("I-24", "بطاقات الصلوات: «صلّيت» يسجّل في المتابعة، ولا تُعلَّم صلاة قبل وقتها، ولا تعليم على الجهاز المشترك", () =>
            {
                ShowIbada("prayer");
                var v = _ibadaView!;
                try
                {
                    v.RefreshPrayer();
                    if (!v.CanMarkForTest(Prayer.Dhuhr) || v.CanMarkForTest(Prayer.Asr)) return "العصر قبل وقته";
                    if (v.MarkTextForTest(Prayer.Dhuhr) != "صلّيت ✓") return "النص: " + v.MarkTextForTest(Prayer.Dhuhr);
                    v.MarkForTest(Prayer.Dhuhr, PrayerStatus.Jamaah);
                    v.RefreshPrayer();
                    if (IbadaLog.Load(LocalIbadaLogPath).Status(day.Date, Prayer.Dhuhr) != PrayerStatus.Jamaah) return "لم يُحفظ في السجل";
                    if (v.MarkTextForTest(Prayer.Dhuhr) != "✓ جماعة") return "البطاقة: " + v.MarkTextForTest(Prayer.Dhuhr);
                    _settings.Account = new GoogleAccountInfo { Email = "class@example.com", SharedDevice = true };
                    try { v.RefreshPrayer(); return v.MarkTextForTest(Prayer.Dhuhr) == "" ? null : "تعليم على الجهاز المشترك"; }
                    finally { _settings.Account = null; v.RefreshPrayer(); }
                }
                finally { HideIbadaView(); }
            });

            A("I-25", "بطاقة «عبادتي» في الرئيسية: الصلاة القادمة وصلوات اليوم بعلاماتها", () =>
            {
                RefreshHomeIbada();
                string t = HomeIbadaTextForTest;
                return t.Contains("الصلاة القادمة: العصر") && t.Contains("الظهر ✓") && t.Contains("الفجر —") ? null : t;
            });

            Quran.ForTest = new Quran(TestQuranText, TestQuranData);

            A("I-26", "«وقفت هنا»: الضغط على آية يحفظ علامتها (فتتزامن)، وتُفتح عليها الصفحة مميَّزة، والأحدث يكسب في الدمج", () =>
            {
                _settings.Ibada.QuranMode = "page";
                ShowIbada("quran");
                var page = _quranPage;
                if (page == null) return "لم تُفتح";
                try
                {
                    page.Go(2);   // العلامة على آية في الصفحة المعروضة (فحوص سابقة تركت المصحف على الصفحة الأخيرة)
                    page.HandleMessage("mark:2:1");
                    var log = IbadaLog.Load(LocalIbadaLogPath);
                    if (log.MarkSura != 2 || log.MarkAya != 1 || log.QuranPage != 2) return $"السجل {log.MarkSura}:{log.MarkAya} ص{log.QuranPage}";
                    if (!page.MarkButtonTextForTest.Contains("الثانية 1")) return "زر العلامة: " + page.MarkButtonTextForTest;
                    // قرأ بعد العلامة: يفتح حيث وقف فعلًا (الأحدث)، لا على العلامة القديمة — شكوى المستخدمين
                    page.Go(4);
                    HideIbadaView();
                    ShowIbada("quran");
                    if (page.PageForTest != 4) return "لم يفتح حيث وقف (رجع إلى العلامة القديمة): " + page.PageForTest;
                    _ibadaLog = null; _quranPage!.ForgetRenderForTest();   // كأنه فتح البرنامج من جديد
                    HideIbadaView(); ShowIbada("quran");
                    if (page.PageForTest != 4) return "بعد إعادة الفتح لم يفتح حيث وقف: " + page.PageForTest;
                    page.NavForTest("mark");
                    if (page.PageForTest != 2) return "زر العلامة لم يذهب إليها: " + page.PageForTest;
                    if (!page.HtmlForTest.Contains("<span class=\"a bm\" id=\"a2_1\"") || !page.HtmlForTest.Contains("masarGo('a2_1')")) return "التمييز أو التمرير إلى الآية";
                    var other = new IbadaLog(); other.SetMark(3, 1, DateTime.UtcNow.AddMinutes(5));
                    var mine = IbadaLog.Load(LocalIbadaLogPath); mine.Merge(other);
                    var older = new IbadaLog(); older.SetMark(1, 1, DateTime.UtcNow.AddDays(-1)); mine.Merge(older);
                    return mine is { MarkSura: 3, MarkAya: 1 } ? null : $"الدمج: {mine.MarkSura}:{mine.MarkAya}";
                }
                finally { HideIbadaView(); }
            });

            A("I-27", "السورة كاملة: كل آياتها بفواصل الصفحات، والاختيار يُحفظ، وبلوغ الصفحة التالية بالتمرير بعد مدة القراءة يُحسب في الورد", () =>
            {
                ShowIbada("quran");
                var page = _quranPage!;
                try
                {
                    page.SetModeForTest("page");
                    if (Storage.LoadSettings().Ibada.QuranMode != "page") return "لم يُحفظ الاختيار في الملف (الصفحات)";
                    page.SetModeForTest("sura");
                    if (_settings.Ibada.QuranMode != "sura" || page.ModeForTest != "sura") return "لم يُحفظ الاختيار";
                    if (Storage.LoadSettings().Ibada.QuranMode != "sura") return "لم يُحفظ الاختيار في الملف (السورة)";
                    page.ShowAt(2, 1, count: false);
                    string h = page.HtmlForTest;
                    if (!h.Contains("id=\"a2_1\"") || !h.Contains("id=\"a2_2\"") || h.Contains("id=\"a1_3\"")) return "آيات السورة";
                    if (!h.Contains("data-page=\"2\"") || !h.Contains("data-page=\"3\"")) return "فواصل الصفحات";
                    int before = IbadaLog.Load(LocalIbadaLogPath).Pages(IbadaToday());
                    var t = DateTime.UtcNow;
                    QuranPage.NowForTest = () => t;
                    page.ShowAt(2, 1, count: false);
                    QuranPage.NowForTest = () => t.AddSeconds(page.ReadSeconds + 1);
                    page.HandleMessage("page:3");
                    var l = IbadaLog.Load(LocalIbadaLogPath);
                    if (l.Pages(IbadaToday()) != before + 1 || l.QuranPage != 3) return $"الورد {l.Pages(IbadaToday())} الصفحة {l.QuranPage}";
                    page.GoSura(3);
                    return page.SuraForTest == 3 && page.HtmlForTest.Contains("id=\"a3_1\"") ? null : "السورة التالية";
                }
                finally { HideIbadaView(); }
            });

            A("I-28", "التمرير التلقائي في WebView2: يتحرك إلى أعلى بالسرعة المضبوطة، ويقف عند لمس عجلة الفأرة", () =>
            {
                Quran.ForTest = null;   // النص الحقيقي: سورة طويلة
                _settings.Ibada.QuranMode = "sura";
                ShowIbada("quran");
                var page = _quranPage!;
                try
                {
                    if (!Until(() => page.ReadyForTest, 30_000)) return "WebView2 لم يجهز";
                    page.ShowAt(2, 1, count: false);
                    Until(() => false, 1500);
                    double? Top()
                    {
                        var task = page.WebForTest.CoreWebView2.ExecuteScriptAsync("document.scrollingElement.scrollTop");
                        if (!Until(() => task.IsCompleted, 5000)) return null;
                        return double.TryParse(task.Result, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) ? v : null;
                    }
                    var before = Top();
                    if (before == null) return "لم يرد السكربت";
                    _settings.Ibada.QuranScrollSpeed = 120;
                    page.SetScrolling(true);
                    Until(() => false, 1800);
                    var after = Top();
                    if (after == null || after - before < 40) return $"لم يتحرك: {before} ← {after}";
                    _ = page.WebForTest.CoreWebView2.ExecuteScriptAsync("window.dispatchEvent(new WheelEvent('wheel'))");
                    return Until(() => !page.ScrollingForTest, 5000) ? null : "لم يقف عند العجلة";
                }
                finally { page.SetScrolling(false); HideIbadaView(); }
            });
        }
        finally
        {
            HideIbadaView();
            _settings.Ibada = oldIbada; IbadaNowForTest = oldNow; _settings.Account = oldAcc; Quran.ForTest = oldQ; QuranPage.NowForTest = oldQNow;
            _ibadaLog = null;
            try { File.Delete(LocalIbadaLogPath); } catch { }
            if (File.Exists(logBackup)) File.Move(logBackup, LocalIbadaLogPath, overwrite: true);
            try { StopPlaybackCore(clearCurrent: true); } catch { }
            if (!SamePath(_libraryPath, libPath)) RunTask(() => SwitchLibraryQuietAsync(libPath, remember: false));
        }
    }
}
