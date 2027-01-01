using LecturePlayer.Data;
using LecturePlayer.UI;
using Microsoft.Web.WebView2.Core;

namespace LecturePlayer;

/// <summary>
/// فحص متصفح «مواقعي» (BR-..): بيئة مستقلة، ومانع الإعلانات (uBlock Origin Lite) يحجب طلبات الإعلانات ويُعدّها،
/// والاستثناء لكل موقع، والـVPN/البروكسي للمواقع وحدها.
/// </summary>
internal sealed partial class MainForm
{
    private void RunBrowserChecks()
    {
        static void Check(bool ok, string what) { if (!ok) Console.WriteLine("SOFTFAIL " + "browser: " + what); }
        static bool Until(Func<bool> c, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (c()) return true; Application.DoEvents(); Thread.Sleep(15); } return c(); }
        static void Pump(int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { Application.DoEvents(); Thread.Sleep(15); } }
        static T? Wait<T>(Task<T> t, int ms) => Until(() => t.IsCompleted, ms) && t.IsCompletedSuccessfully ? t.Result : default;
        static string Eval(CoreWebView2 core, string js) => Wait(core.ExecuteScriptAsync(js), 8_000) ?? "";
        static string EvalOn(SitesWebView? v, string js)
        {
            if (v == null) return "";
            var t = v.EvalForTestAsync(js);
            return Until(() => t.IsCompleted, 8_000) && !t.IsFaulted ? t.Result : "";
        }

        // ---------------- BR-01: الإعدادات → وسائط المتصفح ----------------
        Check(SiteWeb.NormalizeProxy("127.0.0.1:8080") == "http://127.0.0.1:8080" && SiteWeb.NormalizeProxy("socks5://Proxy.Example.com:1080/") == "socks5://proxy.example.com:1080"
              && SiteWeb.NormalizeProxy("socks://h:1") == "socks5://h:1", "BR-01 proxy normalize: " + SiteWeb.NormalizeProxy("127.0.0.1:8080"));
        Check(SiteWeb.NormalizeProxy("h") == null && SiteWeb.NormalizeProxy("ftp://h:21") == null && SiteWeb.NormalizeProxy("h:99999") == null
              && SiteWeb.NormalizeProxy("http://h:80 --no-sandbox") == null && SiteWeb.NormalizeProxy("http://u:p@h:80") == null, "BR-01 bad proxies refused");
        var st = new AppSettings();
        Check(!SiteWeb.BuildArgs(st).Contains("--proxy-server", StringComparison.Ordinal), "BR-01 no proxy by default");
        st.SitesVpn = "warp";
        Check(SiteWeb.BuildArgs(st).Contains("--proxy-server=socks5://127.0.0.1:40000", StringComparison.Ordinal), "BR-01 warp: " + SiteWeb.BuildArgs(st));
        st.SitesVpn = "builtin"; st.SitesVpnPort = 40811;
        Check(SiteWeb.BuildArgs(st).Contains("--proxy-server=socks5://127.0.0.1:40811", StringComparison.Ordinal), "BR-01 built-in VPN: " + SiteWeb.BuildArgs(st));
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
            <script async src="https://static.doubleclick.net/instream/ad_status.js"></script>
            <script async src="https://ads.pubmatic.com/AdServer/js/pwt.js"></script>
            <script async src="https://c.amazon-adsystem.com/aax2/apstag.js"></script>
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
            Console.WriteLine($"SMOKE browser: blocked={b.Blocked} ({string.Join(",", b.BlockedLog)}) loaded resources={perf}");
            Console.WriteLine("SMOKE browser: uncounted network = " + string.Join(" || ", b.NetLog));
            Console.WriteLine($"SMOKE browser: source={core.Source} title={Eval(core, "document.title")} url={b.Url} loading={b.Loading} newtab={b.IsNewTab} webVisible={b.WebForTest.Visible} log={string.Join(" || ", b.NavLog)}");
            SaveSmokeShot(this, "browser-ads");
            Check(blocked, $"BR-02 ad requests blocked and counted: {b.Blocked} ({perf})");

            // ---------------- BR-03: الاستثناء لكل موقع (يُحفظ في المكتبة ويُطبَّق على المانع) ----------------
            var oldAllow = _library.AdAllow.ToDictionary(kv => kv.Key, kv => kv.Value);
            try
            {
                var t3 = SetSiteAdBlockAsync("127.0.0.1", block: false);
                Check(Until(() => t3.IsCompleted, 30_000), "BR-03 allow applied");
                Console.WriteLine("SMOKE browser: allow applied, extension reply ok=" + t3.IsCompletedSuccessfully);
                Check(_library.AdAllow.TryGetValue("127.0.0.1", out var ae) && ae.Allow, "BR-03 exception saved in the library");
                Pump(1500);
                if (!b.Loading) b.Reload();
                Until(() => !b.Loading, 10_000);
                Pump(2500);
                Console.WriteLine("SMOKE browser: after allow blocked=" + b.Blocked);
                Check(b.Blocked == 0, "BR-03 no blocking on an allowed site: " + b.Blocked);
                Check(EvalOn(b.BarForTest, "document.querySelector('.ib.shield.off') ? 'y' : ''") == "y", "BR-03 shield shows «off for this site»");
                var t3b = SetSiteAdBlockAsync("127.0.0.1", block: true);
                Check(Until(() => t3b.IsCompleted, 30_000), "BR-03 block again applied");
                Check(Until(() => { if (!b.Loading && b.Blocked == 0) { b.Reload(); Pump(1500); } return b.Blocked >= 2; }, 20_000), "BR-03 blocking back: " + b.Blocked);
                // التزامن: الأحدث يغلب لكل نطاق
                var la = new CourseLibrary(); var lb = new CourseLibrary();
                la.AdAllow["dorar.net"] = new AdAllowEntry { Allow = true, UpdatedUtc = DateTime.UtcNow.AddMinutes(-5) };
                lb.AdAllow["dorar.net"] = new AdAllowEntry { Allow = false, UpdatedUtc = DateTime.UtcNow };
                lb.AdAllow["shamela.ws"] = new AdAllowEntry { Allow = true, UpdatedUtc = DateTime.UtcNow };
                LibrarySync.Merge(la, Storage.FromJson(Storage.Serialize(lb), _libraryPath, _settings.PathMappings, resolve: false));
                Check(!la.AdAllow["dorar.net"].Allow && la.AdAllow["shamela.ws"].Allow, "BR-03 exceptions merge newest-wins");
            }
            finally
            {
                _library.AdAllow.Clear();
                foreach (var kv in oldAllow) _library.AdAllow[kv.Key] = kv.Value;
            }

            // ---------------- BR-04: لوحة الدرع: العدد والاستثناء، في الثيمات الأربعة ----------------
            string oldTheme = ThemeManager.Choice;
            Check(Until(() => b.Blocked >= 2, 10_000), "BR-04 count before popup");
            var bar = b.BarForTest;
            Check(Until(() => EvalOn(bar, "document.querySelector('.ib.shield .n') ? document.querySelector('.ib.shield .n').textContent : ''") is { Length: > 0 }, 5_000), "BR-04 count badge on the shield");
            EvalOn(bar, "document.querySelector('.ib.shield').click(); 'ok'");
            Check(Until(() => ShieldPopup.Last is { Visible: true } sp && sp.PageForTest.PageReady, 15_000), "BR-04 shield popup opened");
            var pop = ShieldPopup.Last!;
            Check(Until(() => pop.SizedForTest, 5_000), "BR-04 popup fits its content");
            string big = EvalOn(pop.PageForTest, "document.querySelector('.big strong') ? document.querySelector('.big strong').textContent : ''");
            Check(big == b.Blocked.ToString(System.Globalization.CultureInfo.InvariantCulture) || int.TryParse(big, out int bn) && bn >= 2, "BR-04 popup shows the count: " + big);
            foreach (var p in Palette.All)
            {
                ThemeManager.Apply(p.Key);
                Until(() => EvalOn(pop.PageForTest, "document.documentElement.dataset.theme") == p.Key, 5_000);
                Pump(300);
                SaveSmokeShot(this, "browser-shield-" + p.Key);
                var bad = WebContrastProblems().Where(x => x.StartsWith("sites.html", StringComparison.Ordinal)).ToList();
                Check(bad.Count == 0, "BR-04 contrast in " + p.Key + ": " + string.Join("؛ ", bad.Take(8)));
            }
            ThemeManager.Apply(oldTheme);
            pop.Close();

            // ---------------- BR-05: إعدادات المتصفح: الحفظ والتحقق من البروكسي ----------------
            string err5 = "";
            bool shot5 = false;
            var oldVpn = (_settings.SitesVpn, _settings.SitesProxy, _settings.SitesSecureDns, _settings.SitesAdBlock);
            using var proxy = new FakeHttpProxy();
            SiteDialog.SmokeHook = d =>
            {
                try
                {
                    string E(string js) => EvalOn(d.PageForTest, js);
                    Until(() => E("document.querySelector('.bs') ? 'y' : ''") == "y", 5_000);
                    E("document.querySelector('[data-k=custom]').click(); 'ok'");
                    E("var x=document.getElementById('proxy'); x.value='127.0.0.1'; x.dispatchEvent(new Event('input',{bubbles:true})); document.querySelector('[data-a=save]').click(); 'ok'");
                    Until(() => E("document.querySelector('.ok.bad') ? document.querySelector('.ok.bad').textContent : ''").Length > 0, 5_000);
                    err5 = E("document.querySelector('.ok.bad') ? document.querySelector('.ok.bad').textContent : ''");
                    E($"var x=document.getElementById('proxy'); x.value='http://127.0.0.1:{proxy.Port}'; x.dispatchEvent(new Event('input',{{bubbles:true}})); 'ok'");
                    SiteVpn.TraceUrl = "http://masar-proxy-test.invalid/cdn-cgi/trace";
                    E("document.querySelector('[data-a=test]').click(); 'ok'");
                    Until(() => E("document.querySelector('.tst .ok') ? document.querySelector('.tst .ok').textContent : ''").Contains("متصل"), 15_000);
                    foreach (var p in Palette.All)
                    {
                        ThemeManager.Apply(p.Key);
                        Until(() => E("document.documentElement.dataset.theme") == p.Key, 5_000);
                        Pump(250);
                        SaveSmokeShot(this, "browser-settings-" + p.Key);
                    }
                    ThemeManager.Apply(oldTheme);
                    shot5 = E("document.querySelector('.tst .ok') ? document.querySelector('.tst .ok').textContent : ''").Contains("متصل");
                    E("document.querySelector('[data-a=save]').click(); 'ok'");
                    Until(() => d.DialogResult != DialogResult.None, 5_000);
                }
                finally { if (!d.IsDisposed && d.DialogResult == DialogResult.None) d.DialogResult = DialogResult.Cancel; }
            };
            try
            {
                OpenBrowserSettings();
                SiteDialog.SmokeHook = null;
                Check(err5.Contains("المنفذ"), "BR-05 proxy without port refused: " + err5);
                Check(shot5, "BR-05 «اختبر الاتصال» through the proxy");
                Check(_settings.SitesVpn == "custom" && _settings.SitesProxy == $"http://127.0.0.1:{proxy.Port}", $"BR-05 saved: {_settings.SitesVpn} {_settings.SitesProxy}");

                // ---------------- BR-06: الـVPN للمواقع وحدها: البيئة أُعيد إنشاؤها، والمواقع تمر عبر البروكسي ----------------
                Check(Until(() => SiteShown && ActiveSiteTab?.View is { Ready: true } v6 && v6 != b, 30_000), "BR-06 site tab reopened in the new browser");
                Check(SiteWeb.ActiveArgs?.Contains($"--proxy-server=http://127.0.0.1:{proxy.Port}", StringComparison.Ordinal) == true, "BR-06 proxy argument: " + SiteWeb.ActiveArgs);
                var b6 = ActiveSiteTab!.View!;
                b6.Navigate("http://masar-proxy-test.invalid/page");
                Check(Until(() => b6.Title == "عبر البروكسي", 20_000), "BR-06 page came through the proxy: " + b6.Title + " | " + string.Join(" | ", proxy.Requests));
                Check(proxy.Requests.Any(r => r.Contains("masar-proxy-test.invalid", StringComparison.Ordinal)), "BR-06 proxy saw the request");
                Check(Until(() => EvalOn(b6.BarForTest, "document.querySelector('.ib.vpnb.on') ? 'y' : ''") == "y", 5_000), "BR-06 VPN chip in the bar");
                Check(!(UdemyWeb.Args ?? "").Contains("--proxy-server", StringComparison.Ordinal), "BR-06 the app's own browser has no proxy");
                SaveSmokeShot(this, "browser-vpn");

                // ---------------- BR-07: البروكسي يتوقف: صفحة «الـVPN لا يستجيب» والشارة حمراء، ولا اتصال مباشر ----------------
                proxy.Dispose();
                Pump(300);
                b6.Navigate("http://masar-proxy-test.invalid/two");
                Check(Until(() => b6.VpnDown, 20_000), "BR-07 VPN marked down");
                Check(Until(() => b6.Title == "VPN لا يستجيب", 10_000), "BR-07 error page: " + b6.Title);
                Check(Until(() => EvalOn(b6.BarForTest, "document.querySelector('.ib.vpnb.down') ? 'y' : ''") == "y", 5_000), "BR-07 red VPN chip");
                Pump(1500);
                Check(b6.VpnDown && EvalOn(b6.BarForTest, "document.querySelector('.ib.vpnb.down') ? 'y' : ''") == "y", "BR-07 chip stays red after the error page finished loading");
                SaveSmokeShot(this, "browser-vpn-down");
            }
            finally
            {
                SiteDialog.SmokeHook = null;
                SiteVpn.TraceUrl = "https://www.cloudflare.com/cdn-cgi/trace";
                (_settings.SitesVpn, _settings.SitesProxy, _settings.SitesSecureDns, _settings.SitesAdBlock) = oldVpn;
                ThemeManager.Apply(oldTheme);
            }

            // ---------------- BR-08: DNS الآمن يُكتب لمتصفح المواقع وحده ----------------
            string ddir = Path.Combine(dir, "dns");
            if (Directory.Exists(ddir)) Directory.Delete(ddir, true);
            SiteVpn.WriteSecureDns(ddir, true);
            string ls = File.ReadAllText(Path.Combine(ddir, "EBWebView", "Local State"));
            Check(ls.Contains("\"mode\":\"secure\"", StringComparison.Ordinal) && ls.Contains("cloudflare-dns.com", StringComparison.Ordinal), "BR-08 secure DNS written: " + ls);
            SiteVpn.WriteSecureDns(ddir, false);
            Check(File.ReadAllText(Path.Combine(ddir, "EBWebView", "Local State")).Contains("\"mode\":\"automatic\"", StringComparison.Ordinal), "BR-08 secure DNS off");
            Check(!File.Exists(Path.Combine(UdemyWeb.ProfileDir, "EBWebView", "Local State")) || !File.ReadAllText(Path.Combine(UdemyWeb.ProfileDir, "EBWebView", "Local State")).Contains("cloudflare-dns", StringComparison.Ordinal), "BR-08 app browser untouched");
        }
        finally
        {
            while (_siteTabs.Count > 0) CloseSiteTab(0);
            _settings.SiteTabs = oldTabs;
            if (SiteWeb.NeedsRestart(_settings)) { var r = RestartSitesBrowserAsync(); Until(() => r.IsCompleted, 10_000); }
        }
        Console.WriteLine("SMOKE browser: ok");
    }
}

/// <summary>بروكسي HTTP وهمي للفحص: يرد على أي طلب بصفحة «عبر البروكسي» ويسجل سطر الطلب (يثبت أن المواقع تمر عبره).</summary>
internal sealed class FakeHttpProxy : IDisposable
{
    private readonly System.Net.Sockets.TcpListener _l = new(System.Net.IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _cts = new();
    public System.Collections.Concurrent.ConcurrentQueue<string> Requests { get; } = new();
    public int Port => ((System.Net.IPEndPoint)_l.LocalEndpoint).Port;

    public FakeHttpProxy()
    {
        _l.Start();
        _ = Task.Run(LoopAsync);
    }

    private async Task LoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            System.Net.Sockets.TcpClient c;
            try { c = await _l.AcceptTcpClientAsync(_cts.Token); } catch { return; }
            _ = Task.Run(async () =>
            {
                using (c)
                {
                    try
                    {
                        var s = c.GetStream();
                        var buf = new byte[8192]; int n = 0;
                        while (n < buf.Length)
                        {
                            int r = await s.ReadAsync(buf.AsMemory(n), _cts.Token);
                            if (r == 0) break;
                            n += r;
                            if (System.Text.Encoding.ASCII.GetString(buf, 0, n).Contains("\r\n\r\n", StringComparison.Ordinal)) break;
                        }
                        string head = System.Text.Encoding.ASCII.GetString(buf, 0, n);
                        string first = head.Split("\r\n")[0];
                        Requests.Enqueue(first);
                        byte[] body = System.Text.Encoding.UTF8.GetBytes("<!DOCTYPE html><html lang=\"ar\" dir=\"rtl\"><head><meta charset=\"utf-8\"><title>عبر البروكسي</title></head><body><h1>هذه الصفحة جاءت عبر البروكسي</h1></body></html>");
                        string status = first.StartsWith("CONNECT", StringComparison.Ordinal) ? "403 Forbidden" : "200 OK";
                        byte[] h = System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
                        await s.WriteAsync(h, _cts.Token);
                        if (status == "200 OK") await s.WriteAsync(body, _cts.Token);
                    }
                    catch { }
                }
            });
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _l.Stop(); } catch { }
    }
}
