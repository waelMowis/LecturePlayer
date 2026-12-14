using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// فحوص الثيمات (TH-01..TH-08): التباين، ما يفضلش لون من الثيم القديم بعد التبديل، الحفظ والرجوع،
/// صفحات WebView2، الاختيار الافتراضي (تثبيت جديد/قديم)، سرعة التبديل، تفرّد الألوان، وشاشة «المظهر».
/// وبتصوّر الشباك الرئيسي والإعدادات في كل ثيم (SMOKESHOT theme-…) عشان تتقارن بالمعاينة المعتمدة.
/// </summary>
internal sealed partial class MainForm
{
    private static double Contrast(Color a, Color b)
    {
        static double L(Color c)
        {
            static double ch(int v) { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
            return 0.2126 * ch(c.R) + 0.7152 * ch(c.G) + 0.0722 * ch(c.B);
        }
        double la = L(a), lb = L(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>أدوات ظاهرة لونها المحفوظ من ثيم تاني (مش الحالي).</summary>
    private static List<string> ThemeLeftovers()
    {
        var cur = Theme.Current;
        var mine = new HashSet<int>(cur.BackTokens().Concat(cur.ForeTokens()).Select(t => t.Color.ToArgb()));
        var others = new HashSet<int>(Palette.All.Where(p => p != cur).SelectMany(p => p.BackTokens().Concat(p.ForeTokens())).Select(t => t.Color.ToArgb()));
        others.ExceptWith(mine);
        var bad = new List<string>();
        void Walk(Control c, string path)
        {
            if (!c.Visible || bad.Count > 12) return;
            string here = path + "/" + (c.Name is { Length: > 0 } n ? n : c.GetType().Name);
            if (others.Contains(c.BackColor.ToArgb())) bad.Add(here + " back " + Theme.Hex(c.BackColor));
            if (others.Contains(c.ForeColor.ToArgb()) && c.Text.Length > 0) bad.Add(here + " fore " + Theme.Hex(c.ForeColor));
            foreach (Control ch in c.Controls) Walk(ch, here);
        }
        foreach (var f in Application.OpenForms.Cast<Form>().ToList())
            if (!f.IsDisposed && f.Visible) Walk(f, "");
        return bad;
    }

    private void RunThemeChecks(Action<string, string, Func<string?>> A, string dir)
    {
        static bool Until(Func<bool> c, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (c()) return true; Application.DoEvents(); Thread.Sleep(15); } return c(); }
        static void Pump(int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { Application.DoEvents(); Thread.Sleep(15); } }
        string before = ThemeManager.Choice;
        string? savedTheme = _settings.Theme;

        A("TH-07", "كل لون في الثيم الواحد قيمته مختلفة (التبديل يعرف كل لون كان أنهي واحد)", () =>
        {
            foreach (var p in Palette.All)
            {
                var all = p.BackTokens().Concat(p.ForeTokens()).GroupBy(t => t.Color.ToArgb())
                    .Where(g => g.Select(t => t.Name).Distinct().Count() > 1).ToList();
                if (all.Count > 0) return $"{p.Key}: " + string.Join("، ", all.Select(g => string.Join("=", g.Select(t => t.Name).Distinct())));
            }
            return Palette.Dark.Panel.ToArgb() == Color.FromArgb(32, 32, 34).ToArgb() && Palette.Dark.Text.ToArgb() == Color.FromArgb(204, 204, 204).ToArgb()
                ? null : "ألوان الغامق اتغيرت عن الأصل";
        });

        A("TH-01", "التباين: كل نص على خلفيته 4.5 أو أكتر في الفاتح والأزرق والورقي", () =>
        {
            var bad = new List<string>();
            foreach (var p in new[] { Palette.Light, Palette.Blue, Palette.Sepia })
            {
                void C(string what, Color fg, Color bg) { double r = Contrast(fg, bg); if (r < 4.5) bad.Add($"{p.Key} {what} {r:0.00}"); }
                C("Text/Panel", p.Text, p.Panel); C("Text/Back", p.Text, p.Back); C("Text/Window", p.Text, p.Window);
                C("Muted/Panel", p.Muted, p.Panel); C("Muted/PanelLight", p.Muted, p.PanelLight); C("Muted/Back", p.Muted, p.Back);
                C("Strong/Panel", p.Strong, p.Panel); C("SelText/AccentDark", p.SelText, p.AccentDark);
                C("White/Accent", Color.White, p.Accent);
                // لون الأزرار والتحديد (عنصر واجهة مش نص طويل): 3 أو أكتر زي الغامق الأصلي (3.59) — WCAG 1.4.11
                if (Contrast(p.Accent, p.Panel) < 3) bad.Add($"{p.Key} Accent/Panel {Contrast(p.Accent, p.Panel):0.00}");
                C("Success/Panel", p.Success, p.Panel); C("Danger/Panel", p.Danger, p.Panel); C("Warning/Panel", p.Warning, p.Panel);
                C("Text/Badge", p.Text, p.Badge); C("Text/Input", p.Text, p.Input); C("Text/Menu", p.Text, p.MenuBack);
                C("PinText/PinBack", p.PinText, p.PinBack);
            }
            return bad.Count == 0 ? null : string.Join("؛ ", bad);
        });

        A("TH-05", "الاختيار الافتراضي: تثبيت جديد «تلقائي»، ونسخة قديمة تفضل «غامق»، و«تلقائي» يتبع ويندوز", () =>
        {
            if (ThemeManager.DefaultChoice(settingsFileExisted: false) != ThemeManager.Auto) return "التثبيت الجديد مش تلقائي";
            if (ThemeManager.DefaultChoice(settingsFileExisted: true) != "dark") return "النسخة القديمة مش غامق";
            var o = ThemeManager.SystemLightOverride;
            try
            {
                ThemeManager.SystemLightOverride = true;
                if (ThemeManager.Resolve(ThemeManager.Auto) != Palette.Light) return "ويندوز فاتح ← المفروض فاتح";
                ThemeManager.SystemLightOverride = false;
                if (ThemeManager.Resolve(ThemeManager.Auto) != Palette.Dark) return "ويندوز غامق ← المفروض غامق";
            }
            finally { ThemeManager.SystemLightOverride = o; }
            return ThemeManager.Resolve("مش ثيم") == Palette.Dark ? null : "قيمة غلط المفروض ترجع غامق";
        });

        // ممكن تكون اتفتحت صفحات (القارئ/الخطة) في فحوص قبل كده؛ الخطة بنفتحها لو مقفولة عشان نجرب صفحة WebView2
        bool calWas = PlanShown;
        try { if (!calWas) ShowPlan(); } catch { }
        Until(() => _calView is { PageReady: true }, 20_000);
        Until(() => ThemeManager.WebCount > 0, 5_000);

        foreach (var p in new[] { Palette.Light, Palette.Blue, Palette.Sepia, Palette.Dark })
        {
            long ms = 0;
            A("TH-02-" + p.Key, $"بعد التبديل لـ«{p.Name}» ما يفضلش أي أداة ظاهرة بلون ثيم تاني", () =>
            {
                ms = ThemeManager.Apply(p.Key);
                Pump(400);
                if (Theme.Current != p) return "الثيم ما اتطبقش";
                var left = ThemeLeftovers();
                return left.Count == 0 ? null : string.Join("؛ ", left.Take(10));
            });
            A("TH-06-" + p.Key, $"التبديل لـ«{p.Name}» سريع (أقل من ثانية)", () => ms < 1000 ? null : $"{ms} ms");
            A("TH-04-" + p.Key, $"صفحات WebView2 بتاخد «{p.Name}»", () =>
            {
                if (ThemeManager.WebCount == 0) return "ما فيش صفحة مسجّلة";
                var cal = _calView is { PageReady: true } cv ? cv.EvalForTest("document.documentElement.dataset.theme + '|' + getComputedStyle(document.body).backgroundColor") : null;
                if (cal == null) return null;
                if (!Until(() => cal.IsCompleted, 8_000) || cal.IsFaulted) return "الصفحة ما ردّتش";
                string v = UdemyWeb.Unwrap(cal.Result) ?? cal.Result ?? "";
                if (!v.StartsWith(p.Key + "|", StringComparison.Ordinal)) return "data-theme = " + v;
                var w = p.Key == "dark" ? Color.FromArgb(17, 17, 18) : p.Window;
                return v.Contains($"rgb({w.R}, {w.G}, {w.B})", StringComparison.Ordinal) ? null : "خلفية الخطة " + v;
            });
            SaveSmokeShot(this, "theme-" + p.Key + "-main");
        }

        A("TH-08", "«المظهر» في الإعدادات: الضغط على بطاقة يطبّق فورًا، و«إلغاء» يرجّع الثيم اللي كان", () =>
        {
            if (Theme.Current != Palette.Dark) ThemeManager.Apply("dark");
            string? err = null;
            UI.SettingsDialog.SmokeShow = kit =>
            {
                kit.Prepare();
                kit.Form.StartPosition = FormStartPosition.CenterParent;
                kit.Form.Show(this);
                Pump(500);
                var picker = UI.SettingsDialog.ThemePickerForTest;
                if (picker == null) { err = "بطاقات الثيم مش موجودة"; kit.Form.Close(); return DialogResult.Cancel; }
                foreach (var (key, _) in ThemeManager.Choices)
                {
                    if (key == ThemeManager.Auto) continue;
                    picker.Value = key;
                    Pump(300);
                    if (Theme.Current.Key != key) err ??= $"«{key}» ما اتطبقش فورًا";
                    SaveSmokeShot(kit.Form, "theme-" + key + "-settings");
                }
                kit.Form.Close();
                return DialogResult.Cancel;
            };
            try { UI.SettingsDialog.Show(this, _settings); }
            finally { UI.SettingsDialog.SmokeShow = null; }
            Pump(300);
            if (err != null) return err;
            return Theme.Current == Palette.Dark ? null : "«إلغاء» ما رجّعش الغامق";
        });

        A("TH-03", "الاختيار يتحفظ في الإعدادات ويرجع بعد إعادة التشغيل", () =>
        {
            SetTheme("sepia");
            var s = Storage.LoadSettings();
            if (s.Theme != "sepia") return "المحفوظ: " + (s.Theme ?? "لا شيء");
            ThemeManager.Init(s.Theme);   // زي أول التشغيل
            return Theme.Current == Palette.Sepia ? null : "بعد التحميل: " + Theme.Current.Key;
        });

        // رجوع للغامق (باقي الفحوص بتفترض ألوانه)
        _settings.Theme = savedTheme;
        SaveSettings();
        ThemeManager.Apply(before == ThemeManager.Auto ? ThemeManager.Auto : before);
        if (Theme.Current != Palette.Dark) ThemeManager.Apply("dark");
        Pump(200);
        try { if (!calWas) ClosePlan(); } catch { }
    }
}
