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
        A("I-11", "عدّاد الأذكار: لكل ذكر عدّه، والقسم يتم حين تكتمل كلها بأي ترتيب، وإعادة ذكر أو القسم كله", () =>
        {
            var p = new AdhkarProgress(TestAdhkarBook()[AdhkarBook.Morning]!);
            if (p.Current != 0 || p.Total != 3 || !p.Left.SequenceEqual(new[] { 3, 1, 2 })) return "البداية: " + string.Join(",", p.Left);
            if (p.Set(2, 0) || p.Set(0, 1) || p.Current != 0) return "اكتمل ذكر فتغيّر غيره";
            if (p.Set(0, 0) || p.Current != 1 || p.Done) return $"الحالي بعد الأول: {p.Current}";
            if (!p.Set(1, 0) || !p.Done || p.Current != -1) return "لم يتم القسم";
            if (p.Set(1, 0)) return "أُبلغ بالإتمام مرتين";
            if (p.Set(9, 0) || p.Set(-1, 0)) return "رقم خارج القسم";
            p.Set(0, 99);
            if (p.Done || p.Left[0] != 3) return "إعادة عدّاد ذكر: " + p.Left[0];
            p.Restart();
            return p.Left.SequenceEqual(new[] { 3, 1, 2 }) ? null : "«من البداية»: " + string.Join(",", p.Left);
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

            A("I-12", "صفحة الأذكار: بطاقة لكل ذكر بعدّادها، والإتمام يُسجَّل، والتقدّم يبقى في اليوم نفسه ويبدأ من جديد غدًا", () =>
            {
                static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(15); } return cond(); }
                At(day.Fajr.AddMinutes(30));
                ShowAdhkar(AdhkarBook.Morning);
                if (_adhkarPage == null || !IbadaShown) return "لم تُفتح الصفحة";
                string E(string js) { var t = _adhkarPage!.EvalForTestAsync(js); return Until(() => t.IsCompleted, 8_000) && !t.IsFaulted ? t.Result : ""; }
                bool Ready() => Until(() => _adhkarPage!.PageReady, 20_000) && Until(() => E("document.body.className").Contains("ready"), 8_000);
                string Count(int i) => E($"document.querySelectorAll('.card')[{i}].querySelector('.ct').firstChild.textContent");
                void Tap(int i, int n) => E($"for(let k=0;k<{n};k++)document.querySelectorAll('.card')[{i}].querySelector('.ct').click();'ok'");
                string Left() => string.Join(",", _adhkarPage!.ProgressForTest?.Left ?? Array.Empty<int>());
                try
                {
                    if (_ibadaView!.CurrentPage != "adhkar") return "الصفحة: " + _ibadaView!.CurrentPage;
                    if (!Ready()) return "الصفحة لم تجهز";
                    if (E("document.querySelectorAll('.card').length+'|'+document.querySelector('.tx').textContent") != "3|نص تجريبي أول" || Count(0) != "3") return "البداية: " + Count(0);
                    Tap(0, 2);
                    if (Count(0) != "1") return "العدّ: " + Count(0);
                    Tap(0, 1);
                    if (E("document.querySelector('.card.cur').dataset.i") != "1") return "لم ينتقل إلى الذكر الثاني";
                    if (!Until(() => Left() == "0,1,2", 5_000)) return "لم يصل العدّ إلى البرنامج: " + Left();
                    // إغلاق وفتح في اليوم نفسه: يكمل
                    HideIbadaView(); Application.DoEvents();
                    ShowAdhkar(AdhkarBook.Morning);
                    if (!Ready() || !Until(() => E("document.querySelector('.card.cur')?.dataset.i") == "1", 5_000)) return "لم يكمل بعد إعادة الفتح";
                    Tap(1, 1); Tap(2, 2);
                    if (!Until(() => _adhkarDoneToday.Contains($"{day.Date:yyyy-MM-dd}|{AdhkarBook.Morning}"), 5_000)) return "لم يُسجَّل الإتمام: " + Left();
                    if (!E("document.querySelector('.fin')?.textContent").Contains("أتممت")) return "رسالة الإتمام";
                    SaveSmokeShot(this, "adhkar-done");
                    E("document.getElementById('again').click();'ok'");
                    if (!Until(() => Left() == "3,1,2", 5_000) || Count(0) != "3") return "«من البداية» لم يُعِد القسم: " + Left();
                    E("document.querySelector('[data-id=" + AdhkarBook.Evening + "]').click();'ok'");
                    if (!Until(() => Left() == "1", 5_000)) return "لم يفتح قسم المساء: " + Left();
                    _adhkarPage!.Open(AdhkarBook.Morning);
                    Tap(0, 1);
                    if (!Until(() => Left() == "2,1,2", 5_000)) return "العدّ بعد الإعادة: " + Left();
                    At(day.Fajr.AddDays(1).AddMinutes(30));
                    _adhkarPage!.Open(AdhkarBook.Morning);
                    return Left() == "3,1,2" && Until(() => Count(0) == "3", 5_000) ? null : "لم يبدأ من جديد في اليوم التالي: " + Left();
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
