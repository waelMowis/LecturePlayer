using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// فحوص «عبادتي» — المصحف (I-19..): قراءة ملفي Tanzil وحدود الصفحات، وبناء الصفحة دون تعديل النص، وحساب الورد ومكان القراءة.
/// النص هنا تجريبي (ليس قرآنًا) بصيغة ملف Tanzil نفسها.
/// </summary>
internal sealed partial class MainForm
{
    private const string TestQuranText = "# إشعار تجريبي\n1|1|نص تجريبي أ\n1|2|نص تجريبي ب\n1|3|نص تجريبي ج\n2|1|نص تجريبي د <b>\n2|2|نص تجريبي هـ\n3|1|نص تجريبي و\n";
    private const string TestQuranData = """
        <quran><suras alias="chapters">
        <sura index="1" ayas="3" start="0" name="الأولى" />
        <sura index="2" ayas="2" start="3" name="الثانية" />
        <sura index="3" ayas="1" start="5" name="الثالثة" />
        </suras><pages>
        <page index="1" sura="1" aya="1" /><page index="2" sura="1" aya="3" /><page index="3" sura="2" aya="2" /><page index="4" sura="3" aya="1" />
        </pages></quran>
        """;

    private void RunQuranChecks(Action<string, string, Func<string?>> A)
    {
        var q = new Quran(TestQuranText, TestQuranData);

        A("I-19", "ملف Tanzil: الآيات والإشعار والسور وحدود صفحات المصحف، وصفحة الآية", () =>
        {
            if (q.AyahCount != 6 || q.Suras.Count != 3 || q.PageCount != 4) return $"العدد {q.AyahCount}/{q.Suras.Count}/{q.PageCount}";
            if (q.Notice is not ["# إشعار تجريبي"]) return "الإشعار";
            string P(int n) => string.Join(",", q.Page(n).Select(a => $"{a.Sura}:{a.Aya}"));
            if (P(1) != "1:1,1:2" || P(2) != "1:3,2:1" || P(3) != "2:2" || P(4) != "3:1") return $"الصفحات {P(1)} | {P(2)} | {P(3)} | {P(4)}";
            if (q.PageOf(2, 1) != 2 || q.PageOf(3, 1) != 4 || q.PageOf(1, 1) != 1) return "صفحة الآية";
            return q.SuraName(2) == "الثانية" ? null : "اسم السورة";
        });

        A("I-20", "الصفحة المعروضة: النص كما هو (مع ترميز HTML فقط)، ورقم كل آية بعدها، وعنوان السورة عند بدايتها، والخط المضمّن", () =>
        {
            string html = QuranPage.BuildHtml(q, q.Page(2), 2, 0, 0, null, null);
            if (!html.Contains("نص تجريبي ج</span> <span class=\"n\">﴿٣﴾")) return "الآية ورقمها";
            if (!html.Contains("سورة الثانية")) return "عنوان السورة";
            if (html.Contains("<b>") || !html.Contains("نص تجريبي د &lt;b&gt;")) return "الترميز";
            if (!html.Contains("@font-face{font-family:'AmiriQuranMasar'")) return "الخط غير مضمّن";
            return QuranPage.ArabicDigits(286) == "٢٨٦" ? null : "الأرقام";
        });

        A("I-22", "النصوص المضمّنة كما اعتُمدت: المصحف (Tanzil) 6236 آية و114 سورة و604 صفحات، والأذكار بأعدادها ومراجعها، وآياتها مطابقة لنص المصحف", () =>
        {
            const string QuranTextHash = "bf4f57b968d03f4131c070b1e285da9be0e0a108a21c910e872801ca273312c8";
            const string QuranDataHash = "6d2d0357a378be2ad523aa779b41b0fed864b37c163269d308036f07cfcb821d";
            const string AdhkarHash = "9c9cbe74cc78b0a33dc0ff017cf6f74a0f6adde60ddd9b059947a50bc3369355";
            if (Quran.Hash(Quran.TextResource) != QuranTextHash) return "نص المصحف تغيّر أو لم يُضمَّن: " + Quran.Hash(Quran.TextResource);
            if (Quran.Hash(Quran.DataResource) != QuranDataHash) return "بيانات الصفحات: " + Quran.Hash(Quran.DataResource);
            if (AdhkarBook.EmbeddedHash() != AdhkarHash) return "ملف الأذكار تغيّر أو لم يُضمَّن: " + AdhkarBook.EmbeddedHash();
            var old = Quran.ForTest; Quran.ForTest = null;
            try
            {
                var real = Quran.Current;
                if (real == null) return "المصحف لم يُقرأ";
                if (real.AyahCount != 6236 || real.Suras.Count != 114 || real.PageCount != 604) return $"العدد {real.AyahCount}/{real.Suras.Count}/{real.PageCount}";
                if (!real.Notice.Any(l => l.Contains("Tanzil Project"))) return "إشعار Tanzil";
                if (real.Page(1).Count != 7 || real.PageOf(2, 255) != 42 || real.Page(604).First().Sura != 112 || real.SuraName(36) != "يس") return "حدود الصفحات";
                var book = AdhkarBook.Current;
                var ids = book.Categories.Select(c => c.Id).ToList();
                if (!ids.SequenceEqual(new[] { AdhkarBook.Morning, AdhkarBook.Evening, "after-prayer", "sleep", "waking" })) return "الأقسام: " + string.Join(",", ids);
                var bad = book.Categories.SelectMany(c => c.Items).FirstOrDefault(d => string.IsNullOrWhiteSpace(d.Text) || d.Count < 1 || string.IsNullOrWhiteSpace(d.Reference));
                if (bad != null) return "ذكر ناقص: " + bad.Text;
                string Sura(int n) => string.Join(" ", Enumerable.Range(1, real.Suras[n - 1].Ayas).Select(a => real.Page(real.PageOf(n, a)).First(x => x.Sura == n && x.Aya == a).Text));
                var m = book[AdhkarBook.Morning]!;
                foreach (var (item, ayas) in new[] { (m.Items[0], 1), (m.Items[1], 4), (m.Items[2], 5), (m.Items[3], 6), (book[AdhkarBook.Evening]!.Items[4], 2) })
                    if (AdhkarPage.WithAyahNumbers(Quran.SplitBasmala(item.Text).Remainder).Count(ch => ch == '﴾') != ayas) return "الآيات بلا أرقامها: " + item.Text;
                if (m.Items[1].Text != Sura(112) || m.Items[3].Text != Sura(114) || m.Items[1].Count != 3) return "المعوّذات في أذكار الصباح لا تطابق نص المصحف";
                var kursi = book["sleep"]!.Items.First(d => d.Virtue == "آية الكرسي");
                if (new[] { AdhkarBook.Morning, AdhkarBook.Evening, "after-prayer" }.Any(id => book[id]!.Items.FirstOrDefault(d => d.Virtue == "آية الكرسي")?.Text != kursi.Text)) return "آية الكرسي ليست في الصباح والمساء وبعد الصلاة";
                return kursi.Text == real.Page(42).First(x => x.Sura == 2 && x.Aya == 255).Text ? null : "آية الكرسي لا تطابق نص المصحف";
            }
            finally { Quran.ForTest = old; }
        });

        var oldQ = Quran.ForTest; var oldAcc = _settings.Account; var oldNow = QuranPage.NowForTest;
        string logBackup = LocalIbadaLogPath + ".before-quran-test";
        try
        {
            Quran.ForTest = q;
            _settings.Account = null;
            if (File.Exists(LocalIbadaLogPath)) File.Move(LocalIbadaLogPath, logBackup, overwrite: true);
            _ibadaLog = null;

            A("I-21", "المصحف: يفتح على آخر صفحة وصلت إليها، والانتقال بعد مدة القراءة يُحسب صفحة، والتقليب السريع لا يُحسب", () =>
            {
                var log = IbadaLogNow()!;
                log.SetQuranPage(2, DateTime.UtcNow); SaveIbadaLog();
                ShowIbada("quran");
                var page = _quranPage;
                if (page == null || !IbadaShown) return "لم تُفتح";
                try
                {
                    Application.DoEvents();
                    if (page.PageForTest != 2) return "لم يفتح على الصفحة المحفوظة: " + page.PageForTest;
                    var t = DateTime.UtcNow;
                    QuranPage.NowForTest = () => t;
                    page.Go(1); page.Go(2);   // رجوع ثم تقدّم فوري: لا يُحسب
                    if (IbadaLogNow()!.Pages(IbadaToday()) != 0) return "حُسب التقليب السريع";
                    QuranPage.NowForTest = () => t.AddSeconds(page.ReadSeconds + 1);
                    page.Go(3);
                    var l = IbadaLog.Load(LocalIbadaLogPath);
                    if (l.Pages(IbadaToday()) != 1) return "لم تُحسب الصفحة: " + l.Pages(IbadaToday());
                    if (l.QuranPage != 3) return "المكان: " + l.QuranPage;
                    page.Go(99);
                    return page.PageForTest == 4 ? null : "تجاوز آخر صفحة: " + page.PageForTest;
                }
                finally { HideIbadaView(); Application.DoEvents(); }
            });
        }
        finally
        {
            Quran.ForTest = oldQ; _settings.Account = oldAcc; QuranPage.NowForTest = oldNow;
            _ibadaLog = null;
            try { File.Delete(LocalIbadaLogPath); } catch { }
            if (File.Exists(logBackup)) File.Move(logBackup, LocalIbadaLogPath, overwrite: true);
        }
    }
}
