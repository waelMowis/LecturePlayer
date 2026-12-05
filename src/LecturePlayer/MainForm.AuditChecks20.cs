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
            string html = QuranPage.BuildHtml(q, q.Page(2), 2);
            if (!html.Contains("نص تجريبي ج</span> <span class=\"n\">﴿٣﴾")) return "الآية ورقمها";
            if (!html.Contains("سورة الثانية")) return "عنوان السورة";
            if (html.Contains("<b>") || !html.Contains("نص تجريبي د &lt;b&gt;")) return "الترميز";
            if (!html.Contains("@font-face{font-family:'AmiriQuranMasar'")) return "الخط غير مضمّن";
            return QuranPage.ArabicDigits(286) == "٢٨٦" ? null : "الأرقام";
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
                if (page == null || _ibadaForm == null) return "لم تُفتح";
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
                finally { _ibadaForm?.Close(); Application.DoEvents(); }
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
