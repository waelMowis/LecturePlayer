using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// فحوص 4.3.150 (RD-01..RD-06): الأذكار تظهر كاملة بلا قصّ على أي حجم، وزر «فاتح/غامق» للأذكار والمصحف،
/// و«المصحف المعلم» (ترتيب التكرار، وحفظ الآيات على الجهاز، والتشغيل والتظليل والتوقف).
/// </summary>
internal sealed partial class MainForm
{
    private sealed class FakeQuranAudio : IQuranAudio
    {
        public readonly List<string> Played = new();
        public int Stops;
        public Action<bool>? Ended;
        public double Rate = 1;
        public void Play(string file, double rate, Action<bool> ended) { Played.Add(Path.GetFileName(file)); Rate = rate; Ended = ended; }
        public void Stop() => Stops++;
        public int Volume = -1;
        public void SetVolume(int percent) => Volume = percent;
    }

    private void RunReaderChecks(Action<string, string, Func<string?>> A)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(15); } return cond(); }

        A("RD-01", "كل الأذكار تظهر كاملة بلا قصّ في كل الأقسام، والتباين سليم في الثيمات الأربعة", () =>
        {
            var book = AdhkarBook.Current;
            if (book.Categories.Count == 0) return "لا أذكار مضمّنة";
            string oldTheme = ThemeManager.Choice;
            bool fold = false;   // اللوحة الجانبية تُطوى لصور الشاشة العريضة
            try
            {
                ShowAdhkar(AdhkarBook.Morning);
                if (_adhkarPage is not { } page) return "لم تُفتح";
                string E(string js) { var t = page.EvalForTestAsync(js); return Until(() => t.IsCompleted, 8_000) && !t.IsFaulted ? t.Result : ""; }
                if (!Until(() => page.PageReady, 20_000) || !Until(() => E("document.body.className").Contains("ready"), 8_000)) return "الصفحة لم تجهز";
                foreach (var c in book.Categories)
                {
                    page.Open(c.Id);
                    if (!Until(() => E("document.getElementById('title').textContent") == c.Title, 5_000)) return "لم يُفتح: " + c.Title;
                    if (E("String(document.querySelectorAll('.card').length)") != c.Items.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)) return "عدد البطاقات في " + c.Title;
                    string cut = E("[...document.querySelectorAll('.card')].filter(k=>k.scrollHeight>k.clientHeight+1||[...k.querySelectorAll('p')].some(p=>p.scrollWidth>p.clientWidth+1)).map(k=>+k.dataset.i+1).join(',')");
                    if (cut.Length > 0) return $"نص مقصوص في {c.Title}: {cut}";
                }
                SaveSmokeShot(this, "adhkar-narrow");
                fold = !_split.Panel2Collapsed;
                if (fold) ToggleSidePanel();
                page.Open(AdhkarBook.Morning);
                foreach (var pal in Palette.All)
                {
                    ThemeManager.Apply(pal.Key);
                    if (!Until(() => E("document.documentElement.dataset.theme") == pal.Key, 5_000)) return "الثيم " + pal.Key;
                    Until(() => false, 350);
                    SaveSmokeShot(this, "adhkar-" + pal.Key);
                    var bad = WebContrastProblems().Where(x => x.StartsWith("adhkar.html", StringComparison.Ordinal)).ToList();
                    if (bad.Count > 0) return "التباين في " + pal.Key + ": " + string.Join("؛ ", bad.Take(6));
                }
                return null;
            }
            finally { if (fold) ToggleSidePanel(); ThemeManager.Apply(oldTheme); HideIbadaView(); }
        });

        A("RD-02", "زر «فاتح/غامق» في المصحف: ألوان الصفحة تتبع الاختيار المحفوظ (والأذكار تتبع ثيم البرنامج)", () =>
        {
            bool old = _settings.Ibada.ReaderLight;
            try
            {
                _settings.Ibada.ReaderLight = true;
                var q = Quran.Current;
                if (q == null) return "لا مصحف مضمّن";
                string light = QuranPage.BuildHtml(q, q.Page(1), 1, 0, 0, null, null, light: true);
                string dark = QuranPage.BuildHtml(q, q.Page(1), 1, 0, 0, null, null);
                if (!light.Contains("<html lang=\"ar\" dir=\"rtl\" class=\"light\">") || dark.Contains("class=\"light\"")) return "صنف الصفحة الفاتحة";
                if (!dark.Contains("html.light{--bg:" + ReaderTheme.Css(ReaderTheme.Light.Card))) return "ألوان الفاتح في CSS";
                if (_quranPage is { } qp && qp.LightForTest != _settings.Ibada.ReaderLight) return "المصحف لا يقرأ الاختيار نفسه";
                return null;
            }
            finally { _settings.Ibada.ReaderLight = old; }
        });

        A("RD-03", "المصحف المعلم: تكرار كل آية ثم التالية، وتكرار المقطع، و«بلا توقف» يعود لأوله، والربط التراكمي، وتغيير التكرار أثناء التلاوة", () =>
        {
            var ayahs = new List<(int, int)> { (1, 1), (1, 2) };
            var p = new MuallimPlan(ayahs, repeat: 3, loop: 1);
            var seq = new List<string> { $"{p.Current.Aya}" };
            while (p.Advance()) seq.Add($"{p.Current.Aya}");
            if (string.Join(",", seq) != "1,1,1,2,2,2") return "التكرار: " + string.Join(",", seq);
            p = new MuallimPlan(ayahs, 1, 2);
            seq = new() { $"{p.Current.Aya}" };
            while (p.Advance()) seq.Add($"{p.Current.Aya}");
            if (string.Join(",", seq) != "1,2,1,2") return "تكرار المقطع: " + string.Join(",", seq);
            p = new MuallimPlan(ayahs, 1, 0);
            for (int i = 0; i < 50; i++) if (!p.Advance()) return "«بلا توقف» توقف";
            p.JumpTo(1);
            if (!(p.Current == (1, 2) && p.RepeatDone == 0 && p.IndexOf(1, 2) == 1 && p.IndexOf(2, 1) == -1)) return "الانتقال إلى آية";
            // الربط التراكمي: كل آية مرتين، ثم من أول المقطع حتى هي
            p = new MuallimPlan(new List<(int, int)> { (1, 1), (1, 2), (1, 3) }, 2, 1, cumulative: true);
            seq = new() { $"{p.Current.Aya}" };
            while (p.Advance()) seq.Add($"{p.Current.Aya}");
            if (string.Join(",", seq) != "1,1,2,2,1,2,3,3,1,2,3") return "الربط التراكمي: " + string.Join(",", seq);
            // تغيير التكرار أثناء التلاوة: الآية الجارية تُعاد فورًا
            p = new MuallimPlan(ayahs, 1, 1);
            p.SetRepeat(3);
            seq = new() { $"{p.Current.Aya}" };
            while (p.Advance()) seq.Add($"{p.Current.Aya}");
            if (string.Join(",", seq) != "1,1,1,2,2,2") return "تغيير التكرار أثناء التلاوة: " + string.Join(",", seq);
            p = new MuallimPlan(ayahs, 3, 1);
            p.Advance(); p.SetRepeat(1);   // في المرة الثانية، ثم صار «مرة»: ينتقل للتالية
            p.Advance();
            return p.Current == (1, 2) ? null : "تقليل التكرار: " + p.Current;
        });

        string dir = Path.Combine(Path.GetTempPath(), "masar-muallim-" + Guid.NewGuid().ToString("N"));
        var oldDir = MuallimAudio.CacheDirForTest; var oldFetch = MuallimAudio.FetchForTest;
        int fetches = 0;
        var mp3 = new byte[2048]; mp3[0] = (byte)'I'; mp3[1] = (byte)'D'; mp3[2] = (byte)'3';
        try
        {
            MuallimAudio.CacheDirForTest = dir;
            MuallimAudio.FetchForTest = async (s, a, ct) => { Interlocked.Increment(ref fetches); await Task.Delay(5, ct); return s == 99 ? "<html>not found</html>"u8.ToArray() : mp3; };

            A("RD-04", "صوت الآية: رابط EveryAyah للحصري المعلم، ويُحفظ على الجهاز فلا يُنزَّل مرتين، ويُرفض ما ليس ملف صوت", () =>
            {
                if (MuallimAudio.Url(2, 255) != "https://everyayah.com/data/Husary_Muallim_128kbps/002255.mp3") return "الرابط: " + MuallimAudio.Url(2, 255);
                var t = MuallimAudio.GetAsync(1, 3);
                if (!Until(() => t.IsCompleted, 5000) || t.IsFaulted) return "لم يُنزَّل: " + t.Exception?.InnerException?.Message;
                if (!MuallimAudio.Has(1, 3) || File.Exists(MuallimAudio.PathOf(1, 3) + ".part")) return "لم يُحفظ";
                int before = fetches;
                var again = MuallimAudio.GetAsync(1, 3);
                if (!again.IsCompleted || fetches != before) return "نُزّل مرة ثانية";
                var bad = MuallimAudio.GetAsync(99, 1);
                Until(() => bad.IsCompleted, 5000);
                if (!bad.IsFaulted || MuallimAudio.Has(99, 1)) return "حُفظت صفحة خطأ على أنها صوت";
                return MuallimAudio.LooksLikeMp3(new byte[] { 0xFF, 0xFB }.Concat(new byte[1000]).ToArray()) ? null : "إطار MP3 بلا ID3";
            });

            var oldAudio = QuranAudioForTest;
            var oldIb = (_settings.Ibada.MuallimRepeat, _settings.Ibada.MuallimPause, _settings.Ibada.MuallimLoop, _settings.Ibada.QuranMode);
            var oldIb2 = (_settings.Ibada.MuallimCumulative, _settings.Ibada.MuallimRate, _settings.Ibada.MuallimHide);
            var oldVol = (_settings.Ibada.MuallimVolume, _settings.Ibada.MuallimMute);
            var fake = new FakeQuranAudio();
            try
            {
                QuranAudioForTest = fake;
                A("RD-05", "المصحف المعلم: يبدأ من أول الصفحة، والآية الجارية مظلّلة، ثم التالية، والضغط على آية يبدأ منها", () =>
                {
                    if (Quran.Current == null) return "لا مصحف مضمّن";
                    _settings.Ibada.QuranMode = "page";
                    _settings.Ibada.MuallimRepeat = 1; _settings.Ibada.MuallimPause = 0; _settings.Ibada.MuallimLoop = 1;
                    ShowIbada("quran");
                    var page = _quranPage;
                    if (page == null || !IbadaShown) return "لم تُفتح";
                    page.Go(1);
                    page.ShowMuallimBarForTest(true);
                    if (!page.MuallimBarVisibleForTest) return "المشغّل لم يظهر";
                    if (!page.HtmlForTest.Contains("/*player*/masarPlayer({")) return "المشغّل ليس في الصفحة";
                    if (page.MuallimRangeForTest != (1, 1, 7)) return "المقطع الافتراضي: " + page.MuallimRangeForTest;
                    page.StartMuallim();
                    if (!Until(() => fake.Played.Count == 1, 5000)) return "لم تبدأ التلاوة";
                    if (fake.Played[0] != "001001.mp3") return "أول آية: " + fake.Played[0];
                    if (!page.HtmlForTest.Contains("class=\"a play\" id=\"a1_1\"") && !page.HtmlForTest.Contains("class=\"a bm play\" id=\"a1_1\"")) return "الآية الجارية غير مظلّلة";
                    page.AyahEndedForTest(true);
                    page.AfterPauseForTest();
                    if (!Until(() => fake.Played.Count == 2, 5000) || fake.Played[1] != "001002.mp3") return "لم تنتقل للتالية: " + string.Join(",", fake.Played);
                    page.MuallimStartAtForTest(1, 5);
                    if (!Until(() => fake.Played.Count == 3, 5000) || fake.Played[2] != "001005.mp3") return "الضغط على آية: " + string.Join(",", fake.Played);
                    if (page.PlayingForTest != (1, 5)) return "الآية الجارية: " + page.PlayingForTest;
                    return null;
                });

                A("RD-08", "شريط المصحف الجديد داخل الصفحة: السورة والصفحة والعرض والفاتح/الغامق تعمل منه، واللوحة الجانبية تُفتح وتُغلق، و«من/إلى» تقبلان رقمًا مكتوبًا", () =>
                {
                    var page = _quranPage;
                    if (page == null) return "لا صفحة";
                    _settings.Ibada.QuranMode = "page";
                    ShowIbada("quran");
                    page.Go(1);
                    if (!page.HtmlForTest.Contains("/*bar*/masarBar({") || !page.HtmlForTest.Contains("<body class=\"hasbar\">")) return "الشريط ليس في الصفحة";
                    if (page.HtmlForTest.Contains("<b>")) return "وسم <b> في الصفحة";
                    page.NavForTest("next");
                    if (page.PageForTest != 2) return "التالية: " + page.PageForTest;
                    page.NavForTest("page:5");
                    if (page.PageForTest != 5 || !page.BarJsonForTest.Contains("\"page\":5")) return "رقم الصفحة المكتوب: " + page.PageForTest;
                    page.NavForTest("sura:2");
                    if (page.SuraForTest != 2) return "اختيار السورة: " + page.SuraForTest;
                    page.NavForTest("mode:sura");
                    if (_settings.Ibada.QuranMode != "sura" || !page.BarJsonForTest.Contains("\"mode\":\"sura\"")) return "العرض";
                    page.NavForTest("mode:page");
                    bool light = page.LightForTest;
                    page.NavForTest("theme");
                    if (page.LightForTest == light || !page.BarJsonForTest.Contains("\"light\":" + (!light ? "true" : "false"))) return "الفاتح/الغامق من الشريط";
                    page.NavForTest("theme");
                    page.ShowMuallimBarForTest(false);   // الفحص السابق تركها مفتوحة: الزر يبدّل
                    page.NavForTest("muallim");
                    if (!page.MuallimBarVisibleForTest || !page.BarJsonForTest.Contains("\"muallim\":true") || !page.HtmlForTest.Contains("/*player*/masarPlayer({")) return "اللوحة الجانبية لم تُفتح";
                    page.Go(1);
                    page.MuallimMessageForTest("m:to:4");
                    page.MuallimMessageForTest("m:from:3");
                    if (page.MuallimRangeForTest != (1, 3, 4)) return "من/إلى المكتوبة: " + page.MuallimRangeForTest;
                    page.MuallimMessageForTest("m:to:99");
                    if (page.MuallimRangeForTest != (1, 3, 7)) return "«إلى» أكبر من آيات السورة: " + page.MuallimRangeForTest;
                    page.MuallimMessageForTest("m:close");
                    if (page.MuallimBarVisibleForTest || !page.HtmlForTest.Contains("/*player*/masarPlayer(null);")) return "اللوحة لم تُغلق";
                    return null;
                });

                A("RD-07", "المصحف المعلم: تغيير «كرّر كل آية» أثناء التشغيل يُطبَّق فورًا (الآية تُعاد)", () =>
                {
                    var page = _quranPage;
                    if (page == null) return "لا صفحة";
                    ShowIbada("quran");
                    page.Go(1);
                    page.ShowMuallimBarForTest(true);
                    page.MuallimStartAtForTest(1, 2);
                    int n = fake.Played.Count;
                    if (!Until(() => fake.Played.Count == n + 1 || fake.Played.LastOrDefault() == "001002.mp3", 5000)) return "لم تبدأ";
                    n = fake.Played.Count;
                    page.MuallimMessageForTest("m:repeat:3");
                    if (_settings.Ibada.MuallimRepeat != 3) return "لم يُحفظ الاختيار";
                    if (!page.PlayerJsonForTest.Contains("\"repeat\":3")) return "المشغّل لا يعرض الاختيار";
                    page.AyahEndedForTest(true); page.AfterPauseForTest();
                    if (!Until(() => fake.Played.Count == n + 1, 5000) || fake.Played[^1] != "001002.mp3") return "الآية لم تُعد بعد تغيير التكرار: " + string.Join(",", fake.Played.Skip(n));
                    if (page.RepeatDoneForTest != 1) return "رقم المرة: " + page.RepeatDoneForTest;
                    page.MuallimMessageForTest("m:repeat:1");
                    page.AyahEndedForTest(true); page.AfterPauseForTest();
                    if (!Until(() => fake.Played.Count == n + 2, 5000) || fake.Played[^1] != "001003.mp3") return "لم تنتقل بعد التكرار: " + string.Join(",", fake.Played.Skip(n));
                    page.MuallimMessageForTest("m:rate:75");
                    page.AyahEndedForTest(true); page.AfterPauseForTest();
                    if (!Until(() => fake.Played.Count == n + 3, 5000) || Math.Abs(fake.Rate - 0.75) > 0.01) return "السرعة: " + fake.Rate;
                    page.MuallimMessageForTest("m:hide:1");
                    if (!page.HtmlForTest.Contains("\"hide\":1")) return "اختبر حفظك";
                    page.MuallimMessageForTest("m:mode:1");
                    if (!_settings.Ibada.MuallimCumulative) return "الطريقة لم تُحفظ";
                    page.MuallimMessageForTest("m:mode:0"); page.MuallimMessageForTest("m:hide:0"); page.MuallimMessageForTest("m:rate:100");
                    page.MuallimMessageForTest("m:play");
                    return page.MuallimActiveForTest ? "▶/⏸ لم يوقف" : null;
                });

                A("RD-09", "المصحف المعلم: شريط مستوى الصوت وزر الكتم في اللوحة، يُطبَّقان فورًا على الآية الجارية ويُحفظان (ملاحظة مستخدم)", () =>
                {
                    var page = _quranPage;
                    if (page == null) return "لا صفحة";
                    ShowIbada("quran");
                    page.Go(1);
                    page.ShowMuallimBarForTest(true);
                    if (!page.PlayerJsonForTest.Contains("\"vol\":100") || !page.PlayerJsonForTest.Contains("\"mute\":0")) return "المستوى الافتراضي: " + page.PlayerJsonForTest;
                    page.MuallimStartAtForTest(1, 2);
                    if (!Until(() => fake.Volume == 100, 3000)) return "لم يُضبط المستوى عند البدء: " + fake.Volume;
                    page.MuallimMessageForTest("m:vol:40:live");
                    if (fake.Volume != 40) return "أثناء السحب: " + fake.Volume;
                    page.MuallimMessageForTest("m:vol:40");
                    if (_settings.Ibada.MuallimVolume != 40 || !page.HtmlForTest.Contains("\"vol\":40")) return "لم يُحفظ المستوى";
                    Until(() => false, 1500);   // اللوحة داخل WebView2: تُرسم قبل التصوير
                    SaveSmokeShot(this, "muallim-volume");
                    page.MuallimMessageForTest("m:mute");
                    if (!_settings.Ibada.MuallimMute || fake.Volume != 0 || !page.HtmlForTest.Contains("\"mute\":1")) return "الكتم: " + fake.Volume;
                    page.MuallimMessageForTest("m:mute");
                    if (_settings.Ibada.MuallimMute || fake.Volume != 40) return "إلغاء الكتم: " + fake.Volume;
                    page.MuallimMessageForTest("m:vol:0");
                    page.MuallimMessageForTest("m:mute");   // كتم
                    page.MuallimMessageForTest("m:mute");   // إلغاء الكتم على صفر: يرجع مستوى مسموع
                    if (fake.Volume <= 0) return "إلغاء الكتم على صفر بقي صامتًا";
                    page.MuallimMessageForTest("m:vol:999");
                    if (_settings.Ibada.MuallimVolume > 100) return "قيمة خارج المدى قُبلت";
                    if (page.HtmlForTest.Contains("<b>")) return "وسم <b> في الصفحة";
                    page.MuallimMessageForTest("m:vol:100");
                    page.MuallimMessageForTest("m:play");
                    return null;
                });

                A("RD-06", "المصحف المعلم يقف عند إخفاء «عبادتي» وعند الأذان، وعند آخر المقطع", () =>
                {
                    var page = _quranPage;
                    if (page == null) return "لا صفحة";
                    if (!page.MuallimActiveForTest) { ShowIbada("quran"); page.MuallimStartAtForTest(1, 6); Until(() => page.MuallimActiveForTest, 2000); }
                    int stops = fake.Stops;
                    HideIbadaView();
                    if (page.MuallimActiveForTest || fake.Stops <= stops) return "لم تقف عند الإخفاء";
                    ShowIbada("quran");
                    page.MuallimStartAtForTest(1, 7);
                    if (!Until(() => fake.Played.LastOrDefault() == "001007.mp3", 5000)) return "لم تبدأ من الآية 7";
                    page.AyahEndedForTest(true);
                    page.AfterPauseForTest();
                    if (page.MuallimActiveForTest) return "لم تقف عند آخر المقطع";
                    if (!page.MuallimStatusForTest.Contains("انتهى")) return "رسالة النهاية: " + page.MuallimStatusForTest;
                    page.MuallimStartAtForTest(1, 1);
                    StopQuranAudio();
                    return page.MuallimActiveForTest ? "لم تقف عند الأذان" : null;
                });
            }
            finally
            {
                _quranPage?.ShowMuallimBarForTest(false);
                HideIbadaView(); Application.DoEvents();
                QuranAudioForTest = oldAudio;
                (_settings.Ibada.MuallimRepeat, _settings.Ibada.MuallimPause, _settings.Ibada.MuallimLoop, _settings.Ibada.QuranMode) = oldIb;
                (_settings.Ibada.MuallimCumulative, _settings.Ibada.MuallimRate, _settings.Ibada.MuallimHide) = oldIb2;
                (_settings.Ibada.MuallimVolume, _settings.Ibada.MuallimMute) = oldVol;
            }
        }
        finally
        {
            MuallimAudio.CacheDirForTest = oldDir; MuallimAudio.FetchForTest = oldFetch;
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
