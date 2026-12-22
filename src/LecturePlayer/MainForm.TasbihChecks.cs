using System.Text.Json;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>فحوص «عبادتي» — المسبحة (I-TS1..I-TS3): النصوص ببصمتها، والدمج بين جهازين، والصفحة نفسها بالثيمات الأربعة.</summary>
internal sealed partial class MainForm
{
    private void RunTasbihChecks(Action<string, string, Func<string?>> A)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(15); } return cond(); }

        A("I-TS1", "المسبحة: النصوص المراجَعة لم تتغير، ولكل ذكر لفظ وعدد ومرجع", () =>
        {
            const string hash = "7f1e6e9bb5c71a90236f70395ce7ec213c9c63c1444af1a8c2aeeddb90787ed3";
            if (TasbihBook.EmbeddedHash() != hash) return "الملف تغيّر: " + TasbihBook.EmbeddedHash();
            var b = TasbihBook.Current;
            if (!b.Items.Select(i => i.Id).SequenceEqual(new[] { "ibrahimi", "salawat", "taj", "hawqala", "after-prayer", "subhan", "bihamdih", "kalimatan", "nakhla", "adad-khalqih", "hamd", "tahlil", "takbir", "baqiyat", "baqiyat-hawqala", "istighfar", "istighfar-qayyum", "astaghfir" })) return "الأذكار: " + string.Join(",", b.Items.Select(i => i.Id));
            if (b.Items.FirstOrDefault(i => string.IsNullOrWhiteSpace(i.Text) || i.Count < 0 || (i.Count > 0) != i.FromHadith || string.IsNullOrWhiteSpace(i.Reference)) is { } bad) return "ناقص: " + bad.Id;
            if (b["after-prayer"]!.Steps!.Sum(s => s.Count) != 100) return "تسبيح ما بعد الصلاة ليس مائة";
            // «تاج الذكر» هو نفسه الذكر الموجود في أذكار الصباح من صحيح البخاري 6403
            return AdhkarBook.Current[AdhkarBook.Morning]!.Items.Any(d => d.Text == b["taj"]!.Text && d.Count == 100) ? null : "تاج الذكر لا يطابق أذكار الصباح";
        });

        A("I-TS2", "المسبحة في السجل: أعداد الأجهزة تُجمع، والدمج المتكرر لا يزيدها، والسجل القديم يُقرأ", () =>
        {
            var d = new DateOnly(2026, 12, 5);
            var a = new IbadaLog(); var b = new IbadaLog();
            a.AddTasbih(d, "taj", "أ", 60); a.AddTasbih(d, "taj", "أ", -10); b.AddTasbih(d, "taj", "ب", 40); b.AddTasbih(d, "hawqala", "ب", 7);
            a.Merge(b); a.Merge(b);
            var back = IbadaLog.Deserialize(IbadaLog.Serialize(a));
            if (back.Tasbih(d, "taj") != 90 || back.Tasbih(d, "hawqala") != 7 || back.TasbihTotal(d) != 97) return $"{back.Tasbih(d, "taj")}/{back.TasbihTotal(d)}";
            return IbadaLog.Deserialize("{\"days\":{\"2026-12-05\":{\"prayers\":{}}}}").TasbihTotal(d) == 0 ? null : "السجل القديم";
        });

        var oldState = _settings.Ibada.Tasbih;
        var oldAcc = _settings.Account;
        string oldTheme = ThemeManager.Choice;
        bool fold = false;   // اللوحة الجانبية تُطوى لصور الشاشة العريضة
        string backup = LocalIbadaLogPath + ".before-tasbih-test";
        try
        {
            _settings.Account = null;
            _settings.Ibada.Tasbih = new TasbihState { Selected = "after-prayer" };
            if (File.Exists(LocalIbadaLogPath)) File.Move(LocalIbadaLogPath, backup, overwrite: true);
            _ibadaLog = null; _tasbihPending.Clear();

            A("I-TS3", "صفحة المسبحة: العدّ والانتقال بين الخطوات والتراجع والعدد المختار، والحفظ في السجل، والتباين في الثيمات الأربعة", () =>
            {
                ShowIbada("tasbih");
                if (_tasbihPage is not { } page) return "لم تُفتح";
                string E(string js) { var t = page.EvalForTestAsync(js); return Until(() => t.IsCompleted, 8_000) && !t.IsFaulted ? t.Result : ""; }
                string N() => E("document.getElementById('n').textContent");
                void Tap(int n) => E($"for(let i=0;i<{n};i++)document.getElementById('ring').click();'ok'");
                if (!Until(() => page.PageReady, 20_000)) return "الصفحة لم تجهز";
                if (!Until(() => E("document.body.className").Contains("ready"), 8_000)) return "لم تُرسم";
                Tap(33);
                if (!E("document.getElementById('text').textContent").Contains("الْحَمْدُ") || N() != "0") return "لم ينتقل بعد 33: " + N();
                E("document.getElementById('undo').click();'ok'");
                if (N() != "32") return "التراجع إلى الخطوة السابقة: " + N();
                Tap(1 + 33 + 33 + 1);
                if (!E("document.getElementById('round').textContent").Contains("اكتملت")) return "لم تكتمل المائة: " + N();
                E("document.querySelector('[data-id=ibrahimi]').click();'ok'");
                E("document.querySelector('[data-t=\"0\"]').click();'ok'");
                Tap(12);
                if (N() != "12") return "بلا حد: " + N();
                var today = IbadaToday();
                if (!Until(() => _tasbihPending.GetValueOrDefault((today, "ibrahimi")) == 12, 5_000)) return "لم تصل الضغطات: " + _tasbihPending.GetValueOrDefault((today, "ibrahimi"));
                FlushTasbih();
                var saved = IbadaLog.Load(LocalIbadaLogPath);
                if (saved.Tasbih(today, "after-prayer") != 100 || saved.Tasbih(today, "ibrahimi") != 12) return $"السجل: {saved.Tasbih(today, "after-prayer")}/{saved.Tasbih(today, "ibrahimi")}";
                if (_settings.Ibada.Tasbih is not { Selected: "ibrahimi" } st || st.Targets.GetValueOrDefault("ibrahimi", -1) != 0 || st.Counts["ibrahimi"].N != 12) return "مكان العدّ لم يُحفظ";
                double Ring() => double.TryParse(E("String(Math.min(document.getElementById('ring').clientWidth,document.getElementById('ring').clientHeight))"), System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0;
                if (Ring() < 120) return "المسبحة أصغر من أن تُقرأ واللوحة الجانبية مفتوحة: " + Ring();
                SaveSmokeShot(this, "tasbih-narrow");
                fold = !_split.Panel2Collapsed;
                if (fold) ToggleSidePanel();
                foreach (var pal in Palette.All)
                {
                    ThemeManager.Apply(pal.Key);
                    if (!Until(() => E("document.documentElement.dataset.theme") == pal.Key, 5_000)) return "الثيم " + pal.Key;
                    Until(() => false, 350);
                    SaveSmokeShot(this, "tasbih-" + pal.Key);
                    var bad = WebContrastProblems().Where(x => x.StartsWith("tasbih.html", StringComparison.Ordinal)).ToList();
                    if (bad.Count > 0) return "التباين في " + pal.Key + ": " + string.Join("؛ ", bad.Take(6));
                }
                return E("String(document.documentElement.scrollHeight <= innerHeight)") == "true" ? null : "الصفحة أطول من مكانها";
            });
        }
        finally
        {
            if (fold) ToggleSidePanel();
            ThemeManager.Apply(oldTheme);
            HideIbadaView();
            _tasbihTimer?.Stop(); _tasbihPending.Clear();
            _settings.Ibada.Tasbih = oldState;
            _settings.Account = oldAcc;
            _ibadaLog = null;
            try { File.Delete(LocalIbadaLogPath); } catch { }
            if (File.Exists(backup)) File.Move(backup, LocalIbadaLogPath, overwrite: true);
        }
    }
}
