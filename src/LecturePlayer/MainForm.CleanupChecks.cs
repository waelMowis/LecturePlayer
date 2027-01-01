using LecturePlayer.Data;
using LecturePlayer.UI;
using Microsoft.Web.WebView2.Core;

namespace LecturePlayer;

/// <summary>
/// فحص «التنظيف والمساحة» (CL-01..): الزر في «مساعدة»، والقياس، والصفحة بالتصميم المعتمد في الثيمات الأربعة (تباين ولقطات cleanup-…)،
/// والتنظيف السريع وما يحذفه بالضبط، وما لا يُلمس أبدًا، والسؤال قبل الملفات الكبيرة وبيانات التصفح، ومسح ملف المتصفح بواجهة WebView2.
/// </summary>
internal sealed partial class MainForm
{
    private void RunCleanupChecks()
    {
        static void Check(bool ok, string what) { if (!ok) Console.WriteLine("SOFTFAIL " + "cleanup: " + what); }
        static bool Until(Func<bool> c, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (c()) return true; Application.DoEvents(); Thread.Sleep(15); } return c(); }
        static void Pump(int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { Application.DoEvents(); Thread.Sleep(15); } }
        static string Unq(string json) => json.Length >= 2 && json[0] == '"' ? System.Text.Json.JsonSerializer.Deserialize<string>(json) ?? "" : json;
        string Eval(string js)
        {
            if (_cleanupForm is not { } f) return "";
            var t = f.EvalForTestAsync(js);
            return Until(() => t.IsCompleted, 8_000) && !t.IsFaulted ? Unq(t.Result) : "";
        }
        void Command(string json) { using var d = System.Text.Json.JsonDocument.Parse(json); OnCleanupCommand(d.RootElement.Clone()); }
        static void Plant(string path, int kb, DateTime? when = null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, new byte[kb * 1024]);
            if (when is { } w) File.SetLastWriteTime(path, w);
        }

        string d = Storage.AppDataDir;
        string oldTheme = ThemeManager.Choice;
        bool? oldAnswer = Dialogs.SmokeAnswer;
        bool oldAuto = _settings.CleanupAuto;
        var oldSitesStarted = CleanupForm.SitesStarted;
        try
        {
            // ---------------- CL-01: «التنظيف والمساحة…» في قائمة «مساعدة» ----------------
            var help = _menu.Items.OfType<ToolStripMenuItem>().FirstOrDefault(x => x.Text == "مساعدة");
            Check(help != null && help.DropDownItems.OfType<ToolStripMenuItem>().Any(x => x.Text == "التنظيف والمساحة…"), "CL-01 help menu item");

            // ---------------- ملفات للفحص: ما يُنظَّف وما لا يُلمس ----------------
            Plant(Path.Combine(d, "cache", "thumbs", "x", "1.jpg"), 900);
            Plant(Path.Combine(d, "cache", "ocr", "p.txt"), 200);
            string oldLog = Path.Combine(d, "logs", "2020-01.log"), curLog = Path.Combine(d, "logs", DateTime.Now.ToString("yyyy-MM") + ".log");
            Plant(oldLog, 300, DateTime.Now.AddDays(-200));
            if (!File.Exists(curLog)) Plant(curLog, 1);
            string bdir = Path.Combine(d, "backups", "فحص-التنظيف-0000aaaa");
            for (int i = 0; i < 12; i++) Plant(Path.Combine(bdir, $"2026-01-{i + 1:00}_00-00-00{Storage.LibraryExtension}"), 50, DateTime.Now.AddDays(-30 + i));
            string model = Path.Combine(Tools.ModelsDir, "ggml-tiny.bin");
            Plant(model, 2048);
            Plant(Path.Combine(SciPacks.CacheDir, "gh", "a", "b", "c", "x.svg"), 64);
            string video = Path.Combine(d, "offline", "درس.mp4");
            Plant(video, 512);
            string hist = Path.Combine(Cleanup.SitesProfile, "History"), cookies = Path.Combine(Cleanup.SitesProfile, "Network", "Cookies");
            Plant(hist, 128); Plant(cookies, 64);
            // لا يُلمس أبدًا
            string vault = Path.Combine(d, "sites-passwords.dat"), lib = Path.Combine(d, "فحص-التنظيف" + Storage.LibraryExtension);
            string savedSites = Path.Combine(d, "sites", "keep.txt"), transcript = Path.Combine(d, "transcripts", "keep.txt"), snap = Path.Combine(d, "snapshots", "keep.png");
            bool vaultExisted = File.Exists(vault);
            if (!vaultExisted) Plant(vault, 1);
            Plant(lib, 4); Plant(savedSites, 1); Plant(transcript, 1); Plant(snap, 1);
            var keep = new[] { vault, lib, savedSites, transcript, snap, Storage.SettingsPath, curLog };
            SaveSettings();
            Log.Info("cleanup checks: planted");

            // ---------------- CL-02: الحارس الأخير يرفض ما لا يُحذف ----------------
            Check(!Cleanup.IsAllowed(Storage.SettingsPath) && !Cleanup.IsAllowed(vault) && !Cleanup.IsAllowed(lib) && !Cleanup.IsAllowed(d) &&
                  !Cleanup.IsAllowed(Path.Combine(d, "sites")) && !Cleanup.IsAllowed(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) &&
                  !Cleanup.IsAllowed(Path.Combine(Path.GetTempPath(), "other-app")) && Cleanup.IsAllowed(Path.Combine(d, "cache")) && Cleanup.IsAllowed(Path.Combine(Path.GetTempPath(), "LecturePlayer-subs")) &&
                  Cleanup.IsAllowed(Path.Combine(bdir, "old" + Storage.LibraryExtension)), "CL-02 guard refuses protected paths");

            // ---------------- CL-03: النافذة تفتح وتقيس ----------------
            CleanupForm.SitesStarted = () => false;   // متصفح «مواقعي» لم يُفتح: ملفاته تُحذف مباشرة
            ShowCleanup();
            Check(Until(() => _cleanupForm is { PageReady: true } && _cleanScan != null, 30_000), "CL-03 page ready + scan");
            Check(Until(() => Eval("String(document.querySelectorAll('.list .row').length)") == "12", 8_000), "CL-03 twelve rows: " + Eval("String(document.querySelectorAll('.list .row').length)"));
            var r = _cleanScan!;
            Check(r.Of("temp") >= 1100 * 1024 && r.Of("logs") >= 300 * 1024 && r.Of("logs") < 2048 * 1024 && r.Of("backups") >= 2 * 50 * 1024 &&
                  r.Of("whisper") >= 2048 * 1024 && r.Of("scipacks") >= 64 * 1024 && r.Count.GetValueOrDefault("offline") >= 1 && r.Of("history") >= 128 * 1024 && r.Of("cookies") >= 64 * 1024,
                $"CL-03 sizes temp={r.Of("temp")} logs={r.Of("logs")} backups={r.Of("backups")} whisper={r.Of("whisper")} sci={r.Of("scipacks")} videos={r.Count.GetValueOrDefault("offline")} hist={r.Of("history")} cookies={r.Of("cookies")}");
            Check(r.Total > 0 && r.App > 0 && r.Total == r.App + r.Data + r.Outside && r.Mine >= 0 && r.DiskSize > 0, $"CL-03 totals {r.Total} app {r.App} data {r.Data} disk {r.DiskSize}");
            string body = Eval("document.body.innerText");
            Check(body.Contains("التنظيف والمساحة") && body.Contains("تنظيف سريع آمن") && body.Contains("لا يُلمس أبدًا") && body.Contains("tiny"), "CL-03 page text");

            // ---------------- CL-04: التصميم في الثيمات الأربعة: تباين ولقطة ----------------
            foreach (var p in Palette.All)
            {
                ThemeManager.Apply(p.Key);
                Check(Until(() => Eval("document.documentElement.dataset.theme") == p.Key, 5_000), "CL-04 theme " + p.Key);
                Pump(400);
                var bad = WebContrastProblems().Where(x => x.StartsWith("cleanup.html", StringComparison.Ordinal)).ToList();
                Check(bad.Count == 0, $"CL-04 contrast in {p.Key}: " + string.Join("؛ ", bad.Take(8)));
                SaveSmokeShot(_cleanupForm!, "cleanup-" + p.Key);
            }
            ThemeManager.Apply(oldTheme);

            // ---------------- CL-05: «تنظيف شامل…» يسأل داخل الصفحة أولًا ----------------
            Eval("document.querySelector('[data-a=full]').click(); 'ok'");
            Check(Until(() => Eval("document.querySelector('.dlg') ? 'y' : ''") == "y", 3_000), "CL-05 full cleanup asks first");
            Pump(200);
            SaveSmokeShot(_cleanupForm!, "cleanup-confirm");
            Eval("document.querySelector('[data-a=cancel]').click(); 'ok'");
            Check(Until(() => Eval("document.querySelector('.dlg') ? 'y' : ''") == "", 3_000), "CL-05 cancel closes the question");

            // ---------------- CL-06: التنظيف السريع: المؤقتة فقط، والباقي كما هو ----------------
            long freedBefore = _settings.CleanupFreedTotal;
            Command("{\"a\":\"quick\"}");
            Check(Until(() => !_cleanBusy && _cleanState == "done", 60_000), "CL-06 quick cleanup finished: " + _cleanState);
            Check(!Directory.Exists(Path.Combine(d, "cache", "thumbs")) && !File.Exists(oldLog) && Directory.GetFiles(bdir).Length == 10, "CL-06 temp/logs/backups cleaned");
            Check(File.Exists(model) && File.Exists(video) && File.Exists(hist) && File.Exists(cookies) && File.Exists(Path.Combine(SciPacks.CacheDir, "gh", "a", "b", "c", "x.svg")), "CL-06 quick leaves big files and browsing data");
            Check(keep.All(File.Exists), "CL-06 protected files kept: " + string.Join(", ", keep.Where(x => !File.Exists(x))));
            Check(_settings.CleanupFreedTotal - freedBefore >= 1400 * 1024 && _cleanFreed >= 1400 * 1024, $"CL-06 freed {_cleanFreed}");
            Check(Until(() => Eval("document.querySelector('.toast') ? document.querySelector('.toast').innerText : ''").Contains("تم!"), 5_000), "CL-06 toast");
            Pump(200);
            SaveSmokeShot(_cleanupForm!, "cleanup-done");

            // ---------------- CL-07: الملفات الكبيرة تُسأل أولًا («لا» = لا شيء) ----------------
            Dialogs.SmokeAnswer = false;
            Command("{\"a\":\"one\",\"id\":\"whisper\"}");
            Pump(300);
            Check(File.Exists(model) && !_cleanBusy, "CL-07 «no» keeps the model");
            Dialogs.SmokeAnswer = true;
            Command("{\"a\":\"one\",\"id\":\"whisper\"}");
            Check(Until(() => !_cleanBusy && _cleanState == "done", 30_000) && !File.Exists(model), "CL-07 «yes» deletes the model");

            // ---------------- CL-08: بيانات التصفح والمتصفح مغلق: ملفاتها فقط، والمواقع المحفوظة وكلمات المرور تبقى ----------------
            Command("{\"a\":\"sel\",\"ids\":[\"history\",\"cookies\"]}");
            Command("{\"a\":\"clean\",\"ids\":[\"history\",\"cookies\"]}");
            Check(Until(() => !_cleanBusy && _cleanState == "done", 30_000), "CL-08 finished");
            Check(!File.Exists(hist) && !File.Exists(cookies) && keep.All(File.Exists), "CL-08 history+cookies gone, protected kept");

            // ---------------- CL-09: المتصفح الداخلي مفتوح: المسح بواجهة WebView2 نفسها ----------------
            var clear = _cleanupForm!.ClearProfileAsync("app", CoreWebView2BrowsingDataKinds.DiskCache);
            Check(Until(() => clear.IsCompleted, 20_000) && !clear.IsFaulted && clear.Result, "CL-09 app profile cleared via WebView2");
            Check(File.Exists(video), "CL-09 downloaded videos are only opened, never bulk-deleted");

            // ---------------- CL-10: التنظيف التلقائي (اختياري) يُحفظ، ويشمل المؤقتة وحدها ----------------
            Eval("document.querySelector('[data-a=auto]').click(); 'ok'");
            Check(Until(() => _settings.CleanupAuto != oldAuto, 3_000), "CL-10 auto toggle saved");
            Check(AutoCleanIds.All(Cleanup.Safe.Contains) && !AutoCleanIds.Contains("webcache") && !AutoCleanIds.Any(Cleanup.Browse.Contains), "CL-10 auto = safe temp only");
        }
        finally
        {
            Dialogs.SmokeAnswer = oldAnswer;
            CleanupForm.SitesStarted = oldSitesStarted;
            _settings.CleanupAuto = oldAuto;
            if (ThemeManager.Choice != oldTheme) ThemeManager.Apply(oldTheme);
            if (_cleanupForm is { } f) { f.Close(); Pump(200); }
            try { File.Delete(Path.Combine(d, "offline", "درس.mp4")); } catch { }
        }
    }
}
