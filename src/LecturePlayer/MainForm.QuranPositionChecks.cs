using System.Net.Http;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// فحوص مكان القراءة في المصحف (I-31..I-34) بعد شكوى «وقفت في مكان وفتحت لقيت مكان تاني»:
/// المكان بالآية مع صفحته، والأحدث يكسب على العلامة القديمة، والرجوع إلى المصحف لا يحرّك القارئ، وما يصل بالمزامنة،
/// والدمج عبر Drive بلا كتابة فوق السجل ولا رفع متبادل بلا نهاية، والبسملة منفصلة في كل السور (ومنها التين والقدر).
/// </summary>
internal sealed partial class MainForm
{
    private void RunQuranPositionChecks(Action<string, string, Func<string?>> A, string dir)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(15); } return cond(); }
        T Wait<T>(Func<Task<T>> f, int ms = 120_000)
        {
            var t = Task.Run(f);
            if (!Until(() => t.IsCompleted, ms)) throw new Exception("انتهت المهلة");
            return t.GetAwaiter().GetResult();
        }
        var q = new Quran(TestQuranText, TestQuranData);   // الصفحات: 1:1-2 | 1:3،2:1 | 2:2 | 3:1
        var t0 = new DateTime(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc);

        static string Pos(Quran q, IbadaLog l) { var (page, at) = QuranPage.SavedPosition(q, l); return at is { } x ? $"{page}:{x.Sura}:{x.Aya}" : $"{page}"; }

        A("I-31", "مكان القراءة: الآية مع صفحتها، والأحدث يكسب في الدمج، والعلامة القديمة لا تغلب قراءة بعدها، والآية التي لا تطابق صفحتها تُهمل", () =>
        {
            var log = new IbadaLog();
            log.SetQuranPage(3, t0, 2, 2);
            if (Pos(q, log) != "3:2:2") return "المكان بالآية: " + Pos(q, log);
            log.SetMark(2, 1, t0.AddMinutes(-5));
            log.SetQuranPage(4, t0.AddMinutes(1), 3, 1);
            if (Pos(q, log) != "4:3:1") return "العلامة القديمة غلبت القراءة بعدها";
            // سجل من إصدار قديم: العلامة أحدث من الصفحة
            var legacy = new IbadaLog { QuranPage = 1, QuranPageUpdatedUtc = t0 };
            legacy.SetMark(2, 2, t0.AddMinutes(3));
            if (Pos(q, legacy) != "3:2:2") return "السجل القديم: " + Pos(q, legacy);
            // دمجه إصدار قديم: صفحة جديدة وآية قديمة من صفحة أخرى
            var mixed = new IbadaLog { QuranPage = 4, ReadSura = 2, ReadAya = 2, QuranPageUpdatedUtc = t0 };
            if (Pos(q, mixed) != "4") return "آية لا تطابق صفحتها: " + Pos(q, mixed);
            // الدمج: الأحدث يكسب ومعه آيته
            var a = new IbadaLog(); a.SetQuranPage(2, t0, 1, 3);
            var b = new IbadaLog(); b.SetQuranPage(3, t0.AddMinutes(2), 2, 2);
            var ab = IbadaLog.Deserialize(IbadaLog.Serialize(a)); ab.Merge(b);
            var ba = IbadaLog.Deserialize(IbadaLog.Serialize(b)); ba.Merge(a);
            foreach (var (n, l) in new[] { ("أ←ب", ab), ("ب←أ", ba) })
                if (l is not { QuranPage: 3, ReadSura: 2, ReadAya: 2 }) return $"{n}: {l.QuranPage} {l.ReadSura}:{l.ReadAya}";
            // ملف إصدار قديم بلا آية يُقرأ، والآية تُحفظ في الملف
            var old = IbadaLog.Deserialize("{\"quranPage\":3,\"quranPageUpdatedUtc\":\"2026-12-01T00:00:00Z\"}");
            if (old is not { QuranPage: 3, ReadSura: 0 }) return "ملف قديم";
            var back = IbadaLog.Deserialize(IbadaLog.Serialize(ab));
            return back is { ReadSura: 2, ReadAya: 2 } ? null : "الآية لم تُحفظ في الملف";
        });

        var oldQ = Quran.ForTest; var oldAcc = _settings.Account; var oldNow = QuranPage.NowForTest; var oldMode = _settings.Ibada.QuranMode;
        string logBackup = LocalIbadaLogPath + ".before-position-test";
        try
        {
            Quran.ForTest = q;
            _settings.Account = null;
            if (File.Exists(LocalIbadaLogPath)) File.Move(LocalIbadaLogPath, logBackup, overwrite: true);
            _ibadaLog = null;

            A("I-32", "الرجوع إلى المصحف يبقى على السطر نفسه بلا إعادة رسم، والتمرير يحفظ الآية، ومكان أحدث من جهاز آخر يُفتح عند الرجوع أو بعد المزامنة إن لم تبدأ القراءة", () =>
            {
                _settings.Ibada.QuranMode = "page";
                _quranPage?.ForgetRenderForTest();   // فحوص سابقة رسمت المصحف الحقيقي
                ShowIbada("quran");
                var page = _quranPage;
                if (page == null) return "لم تُفتح";
                try
                {
                    page.Go(3);
                    page.HandleMessage("pos:2:2");
                    var l = IbadaLog.Load(LocalIbadaLogPath);
                    if (l is not { QuranPage: 3, ReadSura: 2, ReadAya: 2 }) return $"التمرير لم يحفظ الآية: {l.QuranPage} {l.ReadSura}:{l.ReadAya}";
                    page.HandleMessage("pos:3:1");   // آية ليست في الصفحة المعروضة: تُهمل
                    if (IbadaLog.Load(LocalIbadaLogPath).ReadSura != 2) return "حُفظت آية غير معروضة";
                    int renders = page.RenderCountForTest;
                    ShowIbada("track"); ShowIbada("quran");
                    if (page.RenderCountForTest != renders || page.PageForTest != 3) return "الرجوع إلى المصحف أعاد رسمه (يضيع السطر)";
                    HideIbadaView(); ShowIbada("quran");
                    if (page.RenderCountForTest != renders) return "إعادة فتح «عبادتي» أعادت رسم المصحف";
                    // جهاز آخر قرأ بعدها (وصل بالمزامنة): يُفتح عليه عند الرجوع، والآية أعلى الشاشة
                    ShowIbada("track");
                    var other = IbadaLog.Load(LocalIbadaLogPath); other.SetQuranPage(4, DateTime.UtcNow.AddMinutes(1), 3, 1); other.Save(LocalIbadaLogPath);
                    File.SetLastWriteTimeUtc(LocalIbadaLogPath, DateTime.UtcNow.AddSeconds(5));
                    ShowIbada("quran");
                    if (page.PageForTest != 4 || !page.HtmlForTest.Contains("masarGo('a3_1', true)")) return "لم يفتح على المكان الأحدث من الجهاز الآخر: " + page.PageForTest;
                    // وهو ظاهر ولم يتحرك: المزامنة تنقله
                    other = IbadaLog.Load(LocalIbadaLogPath); other.SetQuranPage(2, DateTime.UtcNow.AddMinutes(2), 1, 3); other.Save(LocalIbadaLogPath);
                    File.SetLastWriteTimeUtc(LocalIbadaLogPath, DateTime.UtcNow.AddSeconds(10));
                    IbadaAfterSync();
                    if (page.PageForTest != 2) return "بعد المزامنة لم ينتقل والقارئ لم يبدأ: " + page.PageForTest;
                    // بدأ يقرأ: المزامنة لا تسحبه من مكانه
                    page.HandleMessage("pos:1:3");
                    other = IbadaLog.Load(LocalIbadaLogPath); other.SetQuranPage(4, DateTime.UtcNow.AddMinutes(3), 3, 1); other.Save(LocalIbadaLogPath);
                    File.SetLastWriteTimeUtc(LocalIbadaLogPath, DateTime.UtcNow.AddSeconds(15));
                    IbadaAfterSync();
                    if (page.PageForTest != 2) return "المزامنة سحبت القارئ وهو يقرأ";
                    // تغيير العرض يبقى على الآية نفسها
                    page.HandleMessage("pos:2:1");
                    page.SetModeForTest("sura");
                    if (page.SuraForTest != 2 || !page.HtmlForTest.Contains("masarGo('a2_1', true)")) return "عرض السورة لم يبقَ على الآية";
                    page.SetModeForTest("page");
                    return page.PageForTest == 2 && page.HtmlForTest.Contains("masarGo('a2_1', true)") ? null : "عرض الصفحة لم يبقَ على الآية";
                }
                finally { HideIbadaView(); _settings.Ibada.QuranMode = "page"; }
            });

            A("I-33", "الجهاز المشترك (بلا سجل): الرجوع إلى المصحف يبقى على الصفحة ولا يرجع إلى الأولى", () =>
            {
                ShowIbada("quran");
                var page = _quranPage!;
                try
                {
                    page.Go(3);
                    var real = _settings.Account;
                    _settings.Account = new GoogleAccountInfo { Email = "shared@test", SharedDevice = true };
                    try
                    {
                        if (IbadaLogNow() != null) return "سجل على الجهاز المشترك";
                        ShowIbada("track"); ShowIbada("quran");
                        return page.PageForTest == 3 ? null : "رجع إلى الصفحة " + page.PageForTest;
                    }
                    finally { _settings.Account = real; _ibadaLog = null; }
                }
                finally { HideIbadaView(); }
            });
        }
        finally
        {
            HideIbadaView();
            Quran.ForTest = oldQ; _settings.Account = oldAcc; QuranPage.NowForTest = oldNow; _settings.Ibada.QuranMode = oldMode;
            _ibadaLog = null;
            try { _quranPage?.ForgetRenderForTest(); } catch { }
            try { File.Delete(LocalIbadaLogPath); } catch { }
            if (File.Exists(logBackup)) File.Move(logBackup, LocalIbadaLogPath, overwrite: true);
        }

        A("I-34", "المزامنة عبر Drive: مكان القراءة يصل إلى الجهاز الآخر بآيته، والتنزيل يدمج ولا يكتب فوق السجل، ولا يتبادل جهازان الرفع بلا نهاية، والتعارض يكسب فيه الأحدث", () =>
        {
            var fake = new GoogleFake();
            fake.Install();
            try
            {
                fake.AccessTokens.Add("tok");
                Task<string> Tok(bool force, CancellationToken ct) => Task.FromResult("tok");
                string root = Path.Combine(dir, "مكان-القراءة-مزامنة");
                DriveMirror Device(string name) => new(new GoogleDrive(new HttpClient(fake, false), Tok), Path.Combine(root, name), Path.Combine(root, name + ".state.json"));
                var A1 = Device("أ"); var B1 = Device("ب");
                string fa = Path.Combine(A1.LocalRoot, IbadaLog.FileName), fb = Path.Combine(B1.LocalRoot, IbadaLog.FileName);
                var la = new IbadaLog(); la.SetQuranPage(10, t0, 2, 62); la.Save(fa);
                Wait(() => A1.SyncAsync(CancellationToken.None));
                Wait(() => B1.SyncAsync(CancellationToken.None));
                // ب عنده ملف وما تغيّرش، وأ قرأ أبعد: ينزل إلى ب بالدمج، وب لا يرفع شيئًا
                la = IbadaLog.Load(fa); la.SetQuranPage(12, t0.AddMinutes(10), 2, 77); la.Save(fa);
                Wait(() => A1.SyncAsync(CancellationToken.None));
                var rb = Wait(() => B1.SyncAsync(CancellationToken.None));
                if (IbadaLog.Load(fb) is not { QuranPage: 12, ReadSura: 2, ReadAya: 77 }) return "لم يصل المكان إلى ب";
                if (rb.Uploaded != 0) return "ب رفع بعد تنزيل لا جديد فيه: " + rb;
                var ra = Wait(() => A1.SyncAsync(CancellationToken.None));
                var rb2 = Wait(() => B1.SyncAsync(CancellationToken.None));
                if (ra.Changes != 0 || rb2.Changes != 0) return $"رفع وتنزيل متبادل بلا تغيير: أ {ra} | ب {rb2}";
                // تعارض: الاثنان قرآ قبل المزامنة، ب أحدث
                la = IbadaLog.Load(fa); la.SetQuranPage(13, t0.AddMinutes(20), 2, 84); la.Save(fa);
                var lb = IbadaLog.Load(fb); lb.SetQuranPage(40, t0.AddMinutes(30), 3, 92); lb.Save(fb);
                Wait(() => A1.SyncAsync(CancellationToken.None));
                Wait(() => B1.SyncAsync(CancellationToken.None));
                Wait(() => A1.SyncAsync(CancellationToken.None));
                foreach (var (n, f) in new[] { ("أ", fa), ("ب", fb) })
                    if (IbadaLog.Load(f) is not { QuranPage: 40, ReadSura: 3, ReadAya: 92 }) return $"الجهاز {n}: لم يكسب الأحدث";
                return Directory.EnumerateFiles(root, "*نسخة من جهاز آخر*", SearchOption.AllDirectories).Any() ? "نسخة متعارضة" : null;
            }
            finally { GoogleFake.Uninstall(); }
        });

        A("I-36", "علامات التوقف (البيانات): إضافة وتسمية وحذف، والدمج بين جهازين (الأحدث لكل علامة، والمحذوفة لا تعود)، و«وقفت هنا» القديمة تصير علامة مرة واحدة، والنص المنسوخ كما في المصحف", () =>
        {
            var a = new IbadaLog();
            var b1 = a.AddBookmark(3, 92, "أ", t0);
            var b2 = a.AddBookmark(18, 1, "أ", t0.AddMinutes(1));
            if (b1.Color == b2.Color || a.LiveBookmarks.First().Id != b2.Id) return "اللون أو الترتيب (الأحدث أولًا)";
            var b = IbadaLog.Deserialize(IbadaLog.Serialize(a));
            a.RenameBookmark(b1.Id, "  ورد الفجر  ", "أ", t0.AddMinutes(5));
            b.DeleteBookmark(b1.Id, t0.AddMinutes(3));               // حذف أقدم من التسمية: التسمية تكسب
            b.DeleteBookmark(b2.Id, t0.AddMinutes(6));               // حذف أحدث: لا تعود
            var b3 = b.AddBookmark(67, 1, "ب", t0.AddMinutes(7));
            var ab = IbadaLog.Deserialize(IbadaLog.Serialize(a)); ab.Merge(b);
            var ba = IbadaLog.Deserialize(IbadaLog.Serialize(b)); ba.Merge(a);
            foreach (var (n, l) in new[] { ("أ←ب", ab), ("ب←أ", ba) })
            {
                var live = l.LiveBookmarks.ToList();
                if (live.Count != 2 || live.All(x => x.Id != b1.Id) || live.All(x => x.Id != b3.Id)) return $"{n}: {string.Join(",", live.Select(x => x.Sura + ":" + x.Aya))}";
                if (l.Bookmark(b1.Id)!.Name != "ورد الفجر") return n + ": الاسم";
                if (l.Bookmark(b2.Id) != null) return n + ": المحذوفة عادت";
            }
            string once = IbadaLog.Serialize(ab); ab.Merge(b); ab.Merge(a);
            if (IbadaLog.Serialize(ab) != once) return "الدمج المتكرر غيّر السجل";
            // «وقفت هنا» القديمة
            var old = new IbadaLog(); old.SetMark(2, 255, t0);
            if (!old.MigrateLegacyMark() || old.MigrateLegacyMark()) return "النقل مرة واحدة";
            if (old.Bookmark(IbadaLog.LegacyMarkId) is not { Sura: 2, Aya: 255, Name: "وقفت هنا" }) return "العلامة المنقولة";
            old.SetMark(2, 256, t0.AddMinutes(1));   // إصدار قديم على جهاز آخر حرّكها
            if (!old.MigrateLegacyMark() || old.Bookmark(IbadaLog.LegacyMarkId)!.Aya != 256) return "لم تتبع العلامة القديمة";
            old.DeleteBookmark(IbadaLog.LegacyMarkId, t0.AddMinutes(2));
            if (old.MigrateLegacyMark() || old.LiveBookmarks.Any()) return "عادت بعد حذفها";
            if (QuranPage.Ago(t0, t0.AddSeconds(20)) != "الآن" || QuranPage.Ago(t0, t0.AddMinutes(2)) != "قبل دقيقتين" || QuranPage.Ago(t0, t0.AddMinutes(5)) != "قبل ٥ دقائق") return "الوقت";
            var real = Quran.Current;
            if (real == null) return null;
            if (!QuranPage.AyahForCopy(real, 2, 255).StartsWith(real.Page(42).First(x => x.Sura == 2 && x.Aya == 255).Text + " ﴿٢٥٥﴾", StringComparison.Ordinal)) return "النسخ: آية الكرسي";
            string ya = QuranPage.AyahForCopy(real, 36, 1);
            if (ya.Contains("ٱللَّهِ") || !ya.Contains("[سورة يس: ١]")) return "النسخ: البسملة ليست من الآية الأولى، أو اسم السورة";
            string kahf1 = Quran.SplitBasmala(real.Page(real.PageOf(18, 1)).First(x => x.Sura == 18 && x.Aya == 1).Text).Remainder;
            return QuranPage.Snippet(real, 18, 1) == string.Join(' ', kahf1.Split(' ').Take(7)) + " …" ? null : "أول كلمات الكهف: " + QuranPage.Snippet(real, 18, 1);
        });

        var oldQ2 = Quran.ForTest; var oldAcc2 = _settings.Account; var oldTheme = ThemeManager.Choice;
        var oldChosen = _settings.Ibada.ReaderThemeChosen; var oldLight = _settings.Ibada.ReaderLight; var oldMode2 = _settings.Ibada.QuranMode;
        string logBackup2 = LocalIbadaLogPath + ".before-marks-test";
        try
        {
            Quran.ForTest = null;
            _settings.Account = null;
            if (File.Exists(LocalIbadaLogPath)) File.Move(LocalIbadaLogPath, logBackup2, overwrite: true);
            _ibadaLog = null;
            _settings.Ibada.ReaderThemeChosen = false; _settings.Ibada.ReaderLight = false; _settings.Ibada.QuranMode = "page";

            A("I-37", "علامات التوقف في WebView2: زر «العلامات» يفتح اللوحة بآخر مكان وعلاماتك، والضغط على آية يفتح قائمتها فتضيف علامة، والحذف من اللوحة، والأربعة ثيمات", () =>
            {
                var oldBounds = Bounds; var oldState = WindowState;
                var log = IbadaLogNow()!;
                var now = DateTime.UtcNow;
                log.SetQuranPage(62, now.AddMinutes(-2), 3, 92, Storage.DeviceName);
                log.AddBookmark(3, 92, Storage.DeviceName, now.AddMinutes(-2));
                var fajr = log.AddBookmark(3, 190, "لابتوب البيت", now.AddDays(-1)); log.RenameBookmark(fajr.Id, "ورد الفجر", "لابتوب البيت", now.AddDays(-1));
                var kahf = log.AddBookmark(18, 1, "الجوال", now.AddDays(-4)); log.RenameBookmark(kahf.Id, "الكهف يوم الجمعة", "الجوال", now.AddDays(-4));
                SaveIbadaLog();
                _quranPage?.ForgetRenderForTest();
                ShowIbada("quran");
                var page = _quranPage!;
                string Js(string js) { var t = page.WebForTest.CoreWebView2.ExecuteScriptAsync(js); return Until(() => t.IsCompleted, 5000) && t.IsCompletedSuccessfully ? t.Result : ""; }
                try
                {
                    if (!Until(() => page.ReadyForTest, 30_000)) return "WebView2 لم يجهز";
                    if (page.PageForTest != 62) return "لم يفتح على آخر مكان: " + page.PageForTest;
                    if (!Until(() => Js("document.querySelectorAll('#mq .a.bm').length") == "1", 8000)) return "تظليل العلامة في الصفحة";
                    Js("document.querySelector('#mbar [data-nav=marks]').click()");
                    if (!Until(() => page.MarksOpenForTest && Js("document.querySelectorAll('#mbm .bm-row').length") == "3", 8000)) return "اللوحة لم تُفتح بالعلامات الثلاث: " + Js("document.querySelectorAll('#mbm .bm-row').length");
                    if (!Js("document.querySelector('#mbm .bm-last').textContent").Contains("آل عمران ٩٢")) return "آخر مكان في اللوحة";
                    // الصور بحجم شاشة لابتوب (نافذة الفحص صغيرة جدًا فتظهر اللوحة وحدها)
                    var wa = Screen.FromControl(this).WorkingArea;
                    WindowState = FormWindowState.Normal;
                    Bounds = new Rectangle(wa.X, wa.Y, Math.Min(1366, wa.Width), Math.Min(800, wa.Height));
                    Until(() => false, 1200);
                    Js("document.getElementById('a3_92').scrollIntoView({ block: 'start' })");
                    Until(() => false, 400);
                    foreach (var p in Palette.All)
                    {
                        ThemeManager.Apply(p.Key);
                        Until(() => false, 500);
                        SaveSmokeShot(_ibadaView!, "quran-marks-" + p.Key);
                    }
                    ThemeManager.Apply("light");
                    // قائمة الآية ← «ضع علامة هنا»
                    Js("(() => { const a = document.getElementById('a3_95'); const r = a.getClientRects()[0]; a.dispatchEvent(new MouseEvent('click', { bubbles: true, clientX: r.left + 20, clientY: r.top + 10 })); })()");
                    if (!Until(() => Js("!!document.getElementById('amenu')") == "true", 5000)) return "قائمة الآية لم تظهر";
                    Until(() => false, 300);
                    SaveSmokeShot(_ibadaView!, "quran-ayah-menu");
                    Js("document.querySelector('#amenu [data-am=add]').click()");
                    if (!Until(() => IbadaLogNow()!.LiveBookmarks.Any(x => x.Sura == 3 && x.Aya == 95), 5000)) return "لم تُضف العلامة من القائمة";
                    if (!Until(() => Js("document.querySelectorAll('#mbm .bm-row').length") == "4" && Js("document.querySelectorAll('#mq .a.bm').length") == "2", 5000)) return "اللوحة أو التظليل بعد الإضافة";
                    if (IbadaLog.Load(LocalIbadaLogPath).LiveBookmarks.Count() != 4) return "لم تُحفظ في الملف (فلا تتزامن)";
                    // الحذف
                    Js($"document.querySelector('#mbm .bm-row[data-id=\"{kahf.Id}\"] [data-bm=del]').click()");
                    if (!Until(() => Js("document.querySelectorAll('#mbm .bm-row').length") == "3", 5000)) return "الحذف من اللوحة";
                    // الإغلاق
                    Js("document.querySelector('#mbm [data-bm=close]').click()");
                    return Until(() => !page.MarksOpenForTest && Js("document.getElementById('mbm').className") == "\"\"", 5000) ? null : "الإغلاق";
                }
                finally { ThemeManager.Apply(oldTheme); if (page.MarksOpenForTest) page.ToggleMarksForTest(); HideIbadaView(); WindowState = oldState; Bounds = oldBounds; }
            });
        }
        finally
        {
            HideIbadaView();
            Quran.ForTest = oldQ2; _settings.Account = oldAcc2;
            _settings.Ibada.ReaderThemeChosen = oldChosen; _settings.Ibada.ReaderLight = oldLight; _settings.Ibada.QuranMode = oldMode2;
            _ibadaLog = null;
            try { _quranPage?.ForgetRenderForTest(); } catch { }
            try { File.Delete(LocalIbadaLogPath); } catch { }
            if (File.Exists(logBackup2)) File.Move(logBackup2, LocalIbadaLogPath, overwrite: true);
        }

        A("I-35", "البسملة منفصلة فوق كل سورة (عدا الفاتحة والتوبة) بلا حرف ناقص، ومنها التين والقدر (بِّسْمِ في نص Tanzil)", () =>
        {
            var old = Quran.ForTest; Quran.ForTest = null;
            try
            {
                var real = Quran.Current;
                if (real == null) return "لا مصحف مضمّن";
                var bad = new List<int>();
                for (int s = 2; s <= 114; s++)
                {
                    if (s == 9) continue;
                    var first = real.Page(real.PageOf(s, 1)).First(a => a.Sura == s && a.Aya == 1);
                    var (has, rest) = Quran.SplitBasmala(first.Text);
                    // لا يضيع حرف: البسملة (بصورتها في النص) + الباقي = الآية كما هي
                    if (!has || !Quran.BasmalaForms.Any(b => b + " " + rest == first.Text)) { bad.Add(s); continue; }
                    string html = QuranPage.BuildHtml(real, new[] { first }, null, 0, 0, null, null);
                    if (!html.Contains("<div class=\"basmala\">" + System.Net.WebUtility.HtmlEncode(Quran.Basmala) + "</div>")) bad.Add(s);
                    else if (!html.Contains("data-a=\"1\">" + System.Net.WebUtility.HtmlEncode(rest) + "</span>")) bad.Add(s);   // الآية بعد البسملة كاملة كما في النص
                }
                if (bad.Count > 0) return "سور بقيت فيها البسملة داخل الآية الأولى: " + string.Join("، ", bad);
                var fatiha = real.Page(1).First();
                if (Quran.SplitBasmala(real.Page(real.PageOf(9, 1)).First(a => a.Sura == 9).Text).HasBasmala) return "التوبة";
                return fatiha.Text == Quran.Basmala ? null : "الفاتحة";
            }
            finally { Quran.ForTest = old; }
        });
    }
}
