using LecturePlayer.Data;
using LecturePlayer.UI;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace LecturePlayer;

/// <summary>
/// فحص متصفح «مواقعي» (BR-..): بيئة مستقلة، ومانع الإعلانات (uBlock Origin Lite) يحجب طلبات الإعلانات ويُعدّها،
/// والاستثناء لكل موقع، والـVPN/البروكسي للمواقع وحدها.
/// </summary>
internal sealed partial class MainForm
{
    private void RunBrowserChecks()
    {
        static void Check(bool ok, string what) { if (!ok) throw new Exception("browser: " + what); }
        static bool Until(Func<bool> c, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (c()) return true; Application.DoEvents(); Thread.Sleep(15); } return c(); }
        static void Pump(int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { Application.DoEvents(); Thread.Sleep(15); } }
        static T? Wait<T>(Task<T> t, int ms) => Until(() => t.IsCompleted, ms) && t.IsCompletedSuccessfully ? t.Result : default;
        static string Eval(CoreWebView2 core, string js) => Wait(core.ExecuteScriptAsync(js), 8_000) ?? "";

        // ---------------- BR-01: الإعدادات → وسائط المتصفح ----------------
        Check(SiteWeb.NormalizeProxy("127.0.0.1:8080") == "http://127.0.0.1:8080" && SiteWeb.NormalizeProxy("socks5://Proxy.Example.com:1080/") == "socks5://proxy.example.com:1080"
              && SiteWeb.NormalizeProxy("socks://h:1") == "socks5://h:1", "BR-01 proxy normalize: " + SiteWeb.NormalizeProxy("127.0.0.1:8080"));
        Check(SiteWeb.NormalizeProxy("h") == null && SiteWeb.NormalizeProxy("ftp://h:21") == null && SiteWeb.NormalizeProxy("h:99999") == null
              && SiteWeb.NormalizeProxy("http://h:80 --no-sandbox") == null && SiteWeb.NormalizeProxy("http://u:p@h:80") == null, "BR-01 bad proxies refused");
        var st = new AppSettings();
        Check(!SiteWeb.BuildArgs(st).Contains("--proxy-server", StringComparison.Ordinal), "BR-01 no proxy by default");
        st.SitesVpn = "warp";
        Check(SiteWeb.BuildArgs(st).Contains("--proxy-server=socks5://127.0.0.1:40000", StringComparison.Ordinal), "BR-01 warp: " + SiteWeb.BuildArgs(st));
        st.SitesVpn = "custom"; st.SitesProxy = "10.0.0.5:3128";
        Check(SiteWeb.BuildArgs(st).Contains("--proxy-server=http://10.0.0.5:3128", StringComparison.Ordinal), "BR-01 custom: " + SiteWeb.BuildArgs(st));

        // ---------------- BR-02: مانع الإعلانات يُحمَّل ويحجب ويُعدّ ----------------
        string dir = Path.Combine(Path.GetTempPath(), "masar-browser-check");
        Directory.CreateDirectory(dir);
        using var http = new TestHttpServer();
        string page = Path.Combine(dir, "ads.html");
        File.WriteAllText(page, """
            <!DOCTYPE html><html lang="ar" dir="rtl"><head><meta charset="utf-8"><title>صفحة إعلانات</title>
            <script async src="https://pagead2.googlesyndication.com/pagead/js/adsbygoogle.js"></script>
            <script async src="https://securepubads.g.doubleclick.net/tag/js/gpt.js"></script>
            <script async src="https://www.googletagmanager.com/gtag/js?id=G-TEST"></script>
            </head><body style="font:16px Tahoma;margin:40px">
            <h1>صفحة فيها إعلانات</h1>
            <img src="https://www.google-analytics.com/collect?v=1&t=pageview" width="1" height="1">
            <div class="adsbygoogle" style="display:block;width:300px;height:250px;background:#fc0">إعلان</div>
            </body></html>
            """, new System.Text.UTF8Encoding(false));
        http.Serve("ads.html", page, "text/html; charset=utf-8");
        string url = http.Url("ads.html");

        var oldTabs = _settings.SiteTabs.ToList();
        try
        {
            Console.WriteLine("SMOKE browser: extension bundled=" + SiteWeb.ExtensionBundled + " at " + SiteWeb.ExtensionDir);
            OpenUrlInSiteTab(url, "صفحة إعلانات");
            Check(Until(() => SiteShown && ActiveSiteTab?.View is { Ready: true }, 30_000), "BR-02 site tab opened");
            var b = ActiveSiteTab!.View!;
            var core = b.WebForTest.CoreWebView2;
            Check(Until(() => b.Extension != null || SiteWeb.ExtensionError != null, 20_000), "BR-02 extension load finished");
            var exts = Wait(core.Profile.GetBrowserExtensionsAsync(), 8_000);
            Console.WriteLine("SMOKE browser: extensions = " + (exts == null ? "?" : string.Join(" | ", exts.Select(e => $"{e.Name} [{e.Id}] enabled={e.IsEnabled}"))) + " error=" + SiteWeb.ExtensionError);
            Check(b.Extension != null, "BR-02 uBlock Origin Lite loaded: " + SiteWeb.ExtensionError);

            // أول تثبيت: الإضافة تجهّز قواعدها في الخلفية؛ نعيد التحميل حتى يبدأ الحجب
            bool blocked = Until(() =>
            {
                if (b.Blocked >= 2) return true;
                if (!b.Loading) { b.Reload(); Pump(1500); }
                return b.Blocked >= 2;
            }, 45_000);
            string perf = Eval(core, "JSON.stringify(performance.getEntriesByType('resource').map(e=>e.name.split('?')[0]))");
            Console.WriteLine($"SMOKE browser: blocked={b.Blocked} loaded resources={perf}");
            SaveSmokeShot(this, "browser-ads");
            Check(blocked, $"BR-02 ad requests blocked and counted: {b.Blocked} ({perf})");

            // ---------------- BR-03 (تجربة): الاستثناء لكل موقع عبر صفحة الإضافة ----------------
            var ext = b.Extension!;
            using var hidden = new WebView2 { Size = new Size(400, 300), Location = new Point(-2000, -2000) };
            Controls.Add(hidden);
            try
            {
                var env = Wait(SiteWeb.EnvironmentAsync(), 10_000)!;
                var opts = env.CreateCoreWebView2ControllerOptions();
                opts.ProfileName = SiteWeb.ProfileName;
                var init = hidden.EnsureCoreWebView2Async(env, opts);
                Check(Until(() => init.IsCompleted, 20_000) && init.IsCompletedSuccessfully, "BR-03 hidden extension page view");
                bool navDone = false, navOk = false; string navErr = "";
                hidden.CoreWebView2.NavigationCompleted += (_, e) => { navDone = true; navOk = e.IsSuccess; navErr = e.WebErrorStatus.ToString(); };
                hidden.CoreWebView2.Navigate($"chrome-extension://{ext.Id}/popup.html");
                Until(() => navDone, 15_000);
                string src = hidden.CoreWebView2.Source ?? "";
                string api = Eval(hidden.CoreWebView2, "typeof chrome !== 'undefined' && chrome.runtime ? 'runtime' : 'none'");
                Console.WriteLine($"SMOKE browser: extension page nav done={navDone} ok={navOk} err={navErr} src={src} api={api}");
                string Ask(string msg)
                {
                    Eval(hidden.CoreWebView2, "window.__r=undefined; try{chrome.runtime.sendMessage(" + msg + ",x=>window.__r=JSON.stringify(x===undefined?null:x))}catch(e){window.__r='error '+e.message}; 'sent'");
                    Until(() => Eval(hidden.CoreWebView2, "String(window.__r)") != "\"undefined\"", 8_000);
                    return Eval(hidden.CoreWebView2, "String(window.__r)");
                }
                string mode = Ask("{what:'setFilteringMode',hostname:'127.0.0.1',level:0}");
                Console.WriteLine("SMOKE browser: setFilteringMode none → " + mode);
                Pump(800);
                b.Reload();
                Pump(4000);
                Console.WriteLine("SMOKE browser: after allow blocked=" + b.Blocked);
                string back = Ask("{what:'setFilteringMode',hostname:'127.0.0.1',level:2}");
                Console.WriteLine("SMOKE browser: setFilteringMode optimal → " + back);
            }
            finally { Controls.Remove(hidden); }
        }
        finally
        {
            while (_siteTabs.Count > 0) CloseSiteTab(0);
            _settings.SiteTabs = oldTabs;
        }
        Console.WriteLine("SMOKE browser: ok");
    }
}
