using System.Net.Http;
using LecturePlayer.Data;

namespace LecturePlayer;

/// <summary>
/// فحوص «عبادتي» — المتابعة (I-14..): العلامات والقضاء والورد، والدمج بين جهازين، والمزامنة عبر Drive (خادم وهمي)،
/// ومكان السجل (الحساب أو الجهاز، ولا شيء على الجهاز المشترك)، وصفحة «متابعتي».
/// </summary>
internal sealed partial class MainForm
{
    private void RunIbadaTrackChecks(Action<string, string, Func<string?>> A, string dir)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(15); } return cond(); }
        T Wait<T>(Func<Task<T>> f, int ms = 120_000)
        {
            var t = Task.Run(f);
            if (!Until(() => t.IsCompleted, ms)) throw new Exception("انتهت المهلة");
            return t.GetAwaiter().GetResult();
        }
        var d1 = new DateOnly(2026, 12, 5);
        var t0 = new DateTime(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc);

        A("I-14", "السجل: علامة الصلاة تُستبدل، والقضاء (فاتت + المضاف − المقضي)، وصفحات الورد تُجمع من الأجهزة", () =>
        {
            var log = new IbadaLog();
            log.Mark(d1, Prayer.Fajr, PrayerStatus.Missed, t0);
            log.Mark(d1.AddDays(1), Prayer.Fajr, PrayerStatus.Missed, t0);
            if (log.QadaRemaining(Prayer.Fajr) != 2) return "فاتت: " + log.QadaRemaining(Prayer.Fajr);
            log.Mark(d1, Prayer.Fajr, PrayerStatus.Late, t0.AddMinutes(1));
            if (log.Status(d1, Prayer.Fajr) != PrayerStatus.Late || log.QadaRemaining(Prayer.Fajr) != 1) return "الاستبدال";
            log.AddQada(Prayer.Fajr, "أ", 10);
            log.DoneQada(Prayer.Fajr, "ب", 3);
            if (log.QadaRemaining(Prayer.Fajr) != 8) return "القضاء: " + log.QadaRemaining(Prayer.Fajr);
            log.DoneQada(Prayer.Fajr, "أ", 50);
            if (log.QadaRemaining(Prayer.Fajr) != 0) return "القضاء سالب";
            log.AddPages(d1, "أ", 4); log.AddPages(d1, "ب", 3); log.AddPages(d1, "أ", 2);
            if (log.Pages(d1) != 9) return "الصفحات: " + log.Pages(d1);
            // ساعة الجهاز متأخرة: التعديل التالي لا يصبح «أقدم»
            log.Mark(d1, Prayer.Dhuhr, PrayerStatus.OnTime, t0);
            log.Mark(d1, Prayer.Dhuhr, PrayerStatus.Jamaah, t0.AddHours(-3));
            var m = log.Find(d1)!.Prayers["Dhuhr"];
            return m.Status == PrayerStatus.Jamaah && m.UpdatedUtc > t0 ? null : "الوقت رجع إلى الوراء";
        });

        A("I-15", "الدمج بين جهازين: الأحدث يكسب، والأذكار تُجمع، وعدّادات كل جهاز بأكبرها، والدمج المتكرر لا يغيّر شيئًا", () =>
        {
            var a = new IbadaLog(); var b = new IbadaLog();
            a.Mark(d1, Prayer.Asr, PrayerStatus.Late, t0);
            b.Mark(d1, Prayer.Asr, PrayerStatus.Jamaah, t0.AddMinutes(5));
            b.Mark(d1, Prayer.Maghrib, PrayerStatus.OnTime, t0);
            a.AdhkarDone(d1, AdhkarBook.Morning, t0); b.AdhkarDone(d1, AdhkarBook.Evening, t0);
            a.AddQada(Prayer.Isha, "أ", 5); b.AddQada(Prayer.Isha, "ب", 2); b.DoneQada(Prayer.Isha, "ب", 1);
            a.AddPages(d1, "أ", 3); b.AddPages(d1, "ب", 6);
            a.SetGoal(10, t0); b.SetGoal(5, t0.AddDays(1));
            b.SetQuranPage(42, t0); a.SetQuranPage(40, t0.AddMinutes(-1));
            var ab = IbadaLog.Deserialize(IbadaLog.Serialize(a)); ab.Merge(b);
            var ba = IbadaLog.Deserialize(IbadaLog.Serialize(b)); ba.Merge(a);
            foreach (var (n, l) in new[] { ("أ+ب", ab), ("ب+أ", ba) })
            {
                if (l.Status(d1, Prayer.Asr) != PrayerStatus.Jamaah || l.Status(d1, Prayer.Maghrib) != PrayerStatus.OnTime) return n + ": الصلوات";
                if (!l.HasAdhkar(d1, AdhkarBook.Morning) || !l.HasAdhkar(d1, AdhkarBook.Evening)) return n + ": الأذكار";
                if (l.QadaRemaining(Prayer.Isha) != 6 || l.Pages(d1) != 9) return $"{n}: القضاء {l.QadaRemaining(Prayer.Isha)} الصفحات {l.Pages(d1)}";
                if (l.QuranGoal != 5 || l.QuranPage != 42) return $"{n}: الهدف {l.QuranGoal} الصفحة {l.QuranPage}";
            }
            string once = IbadaLog.Serialize(ab);
            ab.Merge(b); ab.Merge(a);
            return IbadaLog.Serialize(ab) == once ? null : "الدمج المتكرر غيّر السجل";
        });

        A("I-16", "المزامنة عبر Drive: تعديل على جهازين قبل المزامنة يُدمج ولا تُنشأ نسخة متعارضة، ويصل كاملًا إلى الجهازين", () =>
        {
            var fake = new GoogleFake();
            fake.Install();
            try
            {
                fake.AccessTokens.Add("tok");
                Task<string> Tok(bool force, CancellationToken ct) => Task.FromResult("tok");
                string root = Path.Combine(dir, "عبادتي-مزامنة");
                DriveMirror Device(string name) => new(new GoogleDrive(new HttpClient(fake, false), Tok), Path.Combine(root, name), Path.Combine(root, name + ".state.json"));
                var A1 = Device("أ"); var B1 = Device("ب");
                string fa = Path.Combine(A1.LocalRoot, IbadaLog.FileName), fb = Path.Combine(B1.LocalRoot, IbadaLog.FileName);
                var la = new IbadaLog(); la.Mark(d1, Prayer.Fajr, PrayerStatus.Jamaah, t0); la.Save(fa);
                Wait(() => A1.SyncAsync(CancellationToken.None));
                Wait(() => B1.SyncAsync(CancellationToken.None));
                if (!File.Exists(fb) || IbadaLog.Load(fb).Status(d1, Prayer.Fajr) != PrayerStatus.Jamaah) return "لم يصل إلى الجهاز الثاني";
                // تعديل على الجهازين قبل المزامنة
                la = IbadaLog.Load(fa); la.Mark(d1, Prayer.Dhuhr, PrayerStatus.OnTime, t0.AddHours(1)); la.AddPages(d1, "أ", 2); la.Save(fa);
                var lb = IbadaLog.Load(fb); lb.Mark(d1, Prayer.Asr, PrayerStatus.Late, t0.AddHours(2)); lb.AddPages(d1, "ب", 5); lb.Save(fb);
                Wait(() => A1.SyncAsync(CancellationToken.None));
                var rb = Wait(() => B1.SyncAsync(CancellationToken.None));
                if (rb.Merged != 1 || rb.ConflictCopies != 0) return "الدمج على الجهاز الثاني: " + rb;
                Wait(() => A1.SyncAsync(CancellationToken.None));
                foreach (var (n, f) in new[] { ("الأول", fa), ("الثاني", fb) })
                {
                    var l = IbadaLog.Load(f);
                    if (l.Status(d1, Prayer.Fajr) != PrayerStatus.Jamaah || l.Status(d1, Prayer.Dhuhr) != PrayerStatus.OnTime || l.Status(d1, Prayer.Asr) != PrayerStatus.Late || l.Pages(d1) != 7)
                        return $"الجهاز {n} ينقصه تعديل (صفحات {l.Pages(d1)})";
                }
                return Directory.EnumerateFiles(root, "*نسخة من جهاز آخر*", SearchOption.AllDirectories).Any() ? "نُسخة متعارضة" : null;
            }
            finally { GoogleFake.Uninstall(); }
        });

        var oldAcc = _settings.Account;
        var oldIbada = _settings.Ibada;
        var oldNow = IbadaNowForTest;
        var oldNumber = SmokeIbadaNumber;
        string localBackup = LocalIbadaLogPath + ".before-test";
        try
        {
            if (File.Exists(LocalIbadaLogPath)) File.Move(LocalIbadaLogPath, localBackup, overwrite: true);
            _ibadaLog = null;

            A("I-17", "مكان السجل: الجهاز بلا حساب، ومجلد الحساب على الجهاز الشخصي (ويُدمج فيه سجل الجهاز)، ولا سجل على الجهاز المشترك", () =>
            {
                _settings.Account = null;
                if (IbadaLogPath != LocalIbadaLogPath) return "بلا حساب: " + IbadaLogPath;
                var local = IbadaLogNow()!;
                local.Mark(d1, Prayer.Isha, PrayerStatus.OnTime, t0);
                SaveIbadaLog();
                if (!File.Exists(LocalIbadaLogPath)) return "لم يُحفظ على الجهاز";
                var acc = new GoogleAccountInfo { Email = "ibada-test@example.com", Subject = "ibada-sub", SharedDevice = false };
                _settings.Account = acc;
                string accPath = Path.Combine(AccountRootFor(acc), IbadaLog.FileName);
                try
                {
                    if (IbadaLogPath != accPath) return "الحساب: " + IbadaLogPath;
                    var log = IbadaLogNow();
                    if (log?.Status(d1, Prayer.Isha) != PrayerStatus.OnTime) return "لم يُدمج سجل الجهاز في سجل الحساب";
                    if (!File.Exists(accPath) || !File.Exists(LocalIbadaLogPath)) return "الملفات بعد الدمج";
                    acc.SharedDevice = true;
                    if (IbadaLogPath != null || IbadaLogNow() != null) return "الجهاز المشترك له سجل";
                    return null;
                }
                finally
                {
                    _settings.Account = null;
                    try { Directory.Delete(AccountRootFor(acc), recursive: true); } catch { }
                }
            });

            A("I-18", "صفحة «متابعتي»: التعليم يُحفظ، ولا تُعلَّم صلاة لم يدخل وقتها، والقضاء والورد، وإتمام الأذكار يظهر ويمنع تذكيرها", () =>
            {
                _settings.Account = null; _ibadaLog = null;
                try { File.Delete(LocalIbadaLogPath); } catch { }
                var riyadh = new IbadaPlace { Name = "الرياض", CountryCode = "SA", Latitude = 24.68773, Longitude = 46.72185, TimeZone = "Asia/Riyadh" };
                _settings.Ibada = new IbadaSettings { Place = riyadh, Remind = false };
                var day = _settings.Ibada.For(d1)!;
                IbadaNowForTest = () => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(day.Dhuhr.AddMinutes(20), DateTimeKind.Unspecified), riyadh.Zone());
                ShowIbada("track");
                var page = _trackPage;
                if (page == null || _ibadaForm == null) return "لم تُفتح";
                try
                {
                    if (page.DisabledForTest) return "معطّلة بلا سبب";
                    if (page.DayForTest != d1) return "اليوم: " + page.DayForTest;
                    if (!page.CanMarkForTest(Prayer.Dhuhr) || page.CanMarkForTest(Prayer.Asr)) return "العصر قبل وقته";
                    page.MarkForTest(Prayer.Dhuhr, PrayerStatus.Jamaah);
                    page.MarkForTest(Prayer.Fajr, PrayerStatus.Missed);
                    page.MarkForTest(Prayer.Asr, PrayerStatus.OnTime);   // لم يدخل وقته: لا شيء
                    var saved = IbadaLog.Load(LocalIbadaLogPath);
                    if (saved.Status(d1, Prayer.Dhuhr) != PrayerStatus.Jamaah || saved.Status(d1, Prayer.Asr) != PrayerStatus.None) return "الحفظ";
                    if (page.QadaTextForTest(Prayer.Fajr) != "صلاة واحدة") return "القضاء: " + page.QadaTextForTest(Prayer.Fajr);
                    page.MarkForTest(Prayer.Dhuhr, PrayerStatus.Jamaah);   // الضغط مرة ثانية يلغي
                    if (IbadaLog.Load(LocalIbadaLogPath).Status(d1, Prayer.Dhuhr) != PrayerStatus.None) return "الإلغاء";
                    SmokeIbadaNumber = () => 10;
                    IbadaLogNow()!.SetGoal(10, DateTime.UtcNow);
                    IbadaLogNow()!.AddPages(d1, Storage.DeviceName, 10);
                    SaveIbadaLog(); page.RefreshAll();
                    if (!page.QuranTextForTest.StartsWith("10 من 10 صفحة ✓")) return "الورد: " + page.QuranTextForTest;
                    OnAdhkarCompleted(AdhkarBook.Evening);
                    if (!page.AdhkarTextForTest.Contains("المساء ✓")) return "الأذكار: " + page.AdhkarTextForTest;
                    _adhkarDoneToday.Clear();
                    return AdhkarDone(d1, AdhkarBook.Evening) ? null : "الإتمام في السجل لا يمنع التذكير";
                }
                finally { _ibadaForm?.Close(); Application.DoEvents(); }
            });
        }
        finally
        {
            _settings.Account = oldAcc;
            _settings.Ibada = oldIbada;
            IbadaNowForTest = oldNow;
            SmokeIbadaNumber = oldNumber;
            _adhkarDoneToday.Clear();
            _ibadaLog = null;
            try { File.Delete(LocalIbadaLogPath); } catch { }
            if (File.Exists(localBackup)) File.Move(localBackup, LocalIbadaLogPath, overwrite: true);
        }
    }
}
