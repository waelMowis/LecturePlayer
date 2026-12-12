using LecturePlayer.Data;

namespace LecturePlayer;

/// <summary>
/// فحوص «عبادتي» — الأذكار (I-11..): العدّاد والانتقال، وصفحة القارئ والإتمام، والتذكير بعد الفجر والعصر.
/// تُستعمل نصوص تجريبية (ليست أذكارًا) حتى لا يُختبر نص شرعي بغير مصدره.
/// </summary>
internal sealed partial class MainForm
{
    private static AdhkarBook TestAdhkarBook() => new()
    {
        Source = "تجريبي",
        Categories =
        {
            new AdhkarCategory { Id = AdhkarBook.Morning, Title = "قسم الصباح التجريبي", Items = { new Dhikr { Text = "نص تجريبي أول", Count = 3, Virtue = "فضل تجريبي", Reference = "مرجع تجريبي" }, new Dhikr { Text = "نص تجريبي ثانٍ", Count = 1 }, new Dhikr { Text = "نص تجريبي ثالث", Count = 2 } } },
            new AdhkarCategory { Id = AdhkarBook.Evening, Title = "قسم المساء التجريبي", Items = { new Dhikr { Text = "نص مسائي تجريبي", Count = 1 } } },
        },
    };

    private void RunAdhkarChecks(Action<string, string, Func<string?>> A)
    {
        A("I-11", "عدّاد الذكر: ينقص حتى الصفر ثم ينتقل، والقسم يتم بعد آخر ذكر، والسابق والتالي", () =>
        {
            var p = new AdhkarProgress(TestAdhkarBook()[AdhkarBook.Morning]!);
            if (p.Index != 0 || p.Remaining != 3 || p.Total != 3) return $"البداية {p.Index}/{p.Remaining}";
            if (p.Tap() || p.Tap()) return "انتقل قبل الصفر";
            if (!p.Tap() || p.Index != 1 || p.Remaining != 1) return $"لم ينتقل: {p.Index}/{p.Remaining}";
            p.Previous();
            if (p.Index != 0 || p.Remaining != 3) return "السابق لا يعيد العدّ";
            p.Next(); p.Next();
            if (p.Index != 2 || p.Remaining != 2) return "التالي";
            p.Tap();
            if (p.Done) return "انتهى قبل الصفر";
            p.Tap();
            return p.Done && !p.Tap() ? null : "لم ينتهِ القسم";
        });

        var oldBook = AdhkarBook.ForTest;
        var oldIbada = _settings.Ibada;
        var oldNow = IbadaNowForTest;
        var riyadh = new IbadaPlace { Name = "الرياض", CountryCode = "SA", Latitude = 24.68773, Longitude = 46.72185, TimeZone = "Asia/Riyadh" };
        // سجل المتابعة فارغ أثناء الفحص (إتمام الأذكار يُسجَّل فيه ويمنع تذكيرها)، ويعود كما كان بعده
        string logBackup = LocalIbadaLogPath + ".before-adhkar-test";
        var oldAcc = _settings.Account;
        try
        {
            _settings.Account = null;
            if (File.Exists(LocalIbadaLogPath)) File.Move(LocalIbadaLogPath, logBackup, overwrite: true);
            _ibadaLog = null;
            AdhkarBook.ForTest = TestAdhkarBook();
            _settings.Ibada = new IbadaSettings { Place = riyadh, Remind = false };
            var day = _settings.Ibada.For(new DateOnly(2026, 12, 5))!;
            DateTime Utc(DateTime local) => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), riyadh.Zone());
            void At(DateTime local) => IbadaNowForTest = () => Utc(local);
            string BannerNow() => BannerActive && _bannerKey == "ibada" ? _bannerText.Text : "";
            _adhkarDoneToday.Clear(); _adhkarProgress.Clear();

            A("I-12", "صفحة الأذكار: الذكر والعدّاد والانتقال، والإتمام يُسجَّل، والتقدّم يبقى في اليوم نفسه ويبدأ من جديد غدًا", () =>
            {
                At(day.Fajr.AddMinutes(30));
                ShowAdhkar(AdhkarBook.Morning);
                var page = _adhkarPage;
                if (page == null || !IbadaShown) return "لم تُفتح الصفحة";
                try
                {
                    if (_ibadaView!.CurrentPage != "adhkar") return "الصفحة: " + _ibadaView!.CurrentPage;
                    if (page.TextForTest != "نص تجريبي أول" || page.CounterForTest != "3") return $"البداية: {page.TextForTest} [{page.CounterForTest}]";
                    page.TapForTest(); page.TapForTest();
                    if (page.CounterForTest != "1") return "العدّ: " + page.CounterForTest;
                    page.TapForTest();
                    if (page.TextForTest != "نص تجريبي ثانٍ") return "لم ينتقل: " + page.TextForTest;
                    // إغلاق وفتح في اليوم نفسه: يكمل
                    HideIbadaView(); Application.DoEvents();
                    ShowAdhkar(AdhkarBook.Morning);
                    page = _adhkarPage!;
                    if (page.TextForTest != "نص تجريبي ثانٍ") return "لم يكمل بعد إعادة الفتح: " + page.TextForTest;
                    for (int i = 0; i < 6 && page.ProgressForTest is { Done: false }; i++) page.TapForTest();
                    if (page.ProgressForTest is not { Done: true }) return "لم يتم القسم";
                    if (!_adhkarDoneToday.Contains($"{day.Date:yyyy-MM-dd}|{AdhkarBook.Morning}")) return "لم يُسجَّل الإتمام";
                    if (!page.TextForTest.Contains("أتممت")) return "رسالة الإتمام: " + page.TextForTest;
                    // ملاحظة مستخدم: بعد الإتمام لا يبقى «التالي» ولا «السابق»، والزر الأوسط «↺ من البداية»
                    if (page.NextVisibleForTest || page.PrevVisibleForTest) return "«التالي/السابق» ظاهر بعد الإتمام";
                    if (page.CounterForTest != "↺ من البداية") return "زر الإتمام: " + page.CounterForTest;
                    Application.DoEvents();
                    SaveSmokeShot(this, "adhkar-done");
                    page.RestartForTest();
                    if (page.ProgressForTest is not { Done: false, Index: 0, Remaining: 3 } || !page.NextVisibleForTest || page.CounterForTest != "3")
                        return "«من البداية» لم يُعِد القسم";
                    for (int i = 0; i < 6 && page.ProgressForTest is { Done: false }; i++) page.TapForTest();
                    if (page.ProgressForTest is not { Done: true }) return "لم يتم القسم بعد الإعادة";
                    At(day.Fajr.AddDays(1).AddMinutes(30));
                    page.Open(AdhkarBook.Morning);
                    return page.ProgressForTest is { Done: false, Index: 0, Remaining: 3 } ? null : "لم يبدأ من جديد في اليوم التالي";
                }
                finally { HideIbadaView(); Application.DoEvents(); }
            });

            A("I-13", "تذكير الأذكار: الصباح بعد الفجر حتى الشروق، والمساء بعد العصر حتى المغرب، ولا تذكير بعد الإتمام أو عند تعطيله", () =>
            {
                _adhkarDoneToday.Clear(); _ibadaFired.Clear(); HideBanner();
                try { File.Delete(LocalIbadaLogPath); } catch { }
                _ibadaLog = null;
                At(day.Fajr.AddMinutes(_settings.Ibada.AdhkarAfter + 5));
                IbadaCheck(_settings.Ibada);
                if (!BannerNow().Contains("أذكار الصباح") || _bannerAction.Text != "اقرأها") return "الصباح: " + BannerNow();
                HideBanner();
                IbadaCheck(_settings.Ibada);
                if (BannerNow().Length > 0) return "تكرر";
                _ibadaFired.Clear();
                _adhkarDoneToday.Add($"{day.Date:yyyy-MM-dd}|{AdhkarBook.Evening}");
                At(day.Asr.AddMinutes(_settings.Ibada.AdhkarAfter + 5));
                IbadaCheck(_settings.Ibada);
                if (BannerNow().Length > 0) return "ذكّر بقسم أُتم";
                _adhkarDoneToday.Clear(); _ibadaFired.Clear();
                IbadaCheck(_settings.Ibada);
                if (!BannerNow().Contains("أذكار المساء")) return "المساء: " + BannerNow();
                HideBanner(); _ibadaFired.Clear();
                At(day.Maghrib.AddMinutes(5));
                IbadaCheck(_settings.Ibada);
                if (BannerNow().Length > 0) return "بعد المغرب: " + BannerNow();
                _settings.Ibada.RemindAdhkar = false; _ibadaFired.Clear();
                At(day.Asr.AddMinutes(_settings.Ibada.AdhkarAfter + 5));
                IbadaTick(); _dueIbada = 0; IbadaTick();
                return BannerNow().Length == 0 ? null : "ذكّر وهو معطّل";
            });
        }
        finally
        {
            AdhkarBook.ForTest = oldBook;
            _settings.Ibada = oldIbada;
            IbadaNowForTest = oldNow;
            _adhkarDoneToday.Clear(); _adhkarProgress.Clear(); _ibadaFired.Clear();
            HideBanner("ibada");
            HideIbadaView();
            _settings.Account = oldAcc;
            _ibadaLog = null;
            try { File.Delete(LocalIbadaLogPath); } catch { }
            if (File.Exists(logBackup)) File.Move(logBackup, LocalIbadaLogPath, overwrite: true);
        }
    }
}
