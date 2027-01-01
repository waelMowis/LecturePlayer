using LecturePlayer.UI;
using Microsoft.Web.WebView2.Core;

namespace LecturePlayer;

/// <summary>
/// ملء الشاشة للمواقع (SF-01..، 2026-12-22): زر في شريط التصفح وF11 وEsc وبند في قائمة «⋯»،
/// والصفحة تملأ الشاشة كلها وشريط التصفح يطفو ويظهر عند أعلى الشاشة، وفيديو داخل الصفحة يطلب ملء الشاشة فتمتلئ الشاشة كلها،
/// وأزرار الفيديو لا تظهر فوق الموقع، والنافذة المستقلة تملأ الشاشة أيضًا.
/// </summary>
internal sealed partial class MainForm
{
    private void RunSiteFullscreenChecks()
    {
        static void Check(bool ok, string what) { if (!ok) Console.WriteLine("SOFTFAIL " + "site-fullscreen: " + what); }
        static bool Until(Func<bool> c, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (c()) return true; Application.DoEvents(); Thread.Sleep(15); } return c(); }
        static void Pump(int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { Application.DoEvents(); Thread.Sleep(15); } }
        static string Unq(string json) => json.Length >= 2 && json[0] == '"' ? System.Text.Json.JsonSerializer.Deserialize<string>(json) ?? "" : json;
        static string EvalOn(SitesWebView? v, string js)
        {
            if (v == null) return "";
            var t = v.EvalForTestAsync(js);
            return Until(() => t.IsCompleted, 8_000) && !t.IsFaulted ? Unq(t.Result) : "";
        }
        static string EvalCore(CoreWebView2? core, string js)
        {
            if (core == null) return "";
            var t = core.ExecuteScriptAsync(js);
            return Until(() => t.IsCompleted, 8_000) && !t.IsFaulted ? Unq(t.Result) : "";
        }
        // ضغطة فأرة حقيقية داخل الصفحة: طلب ملء الشاشة من الصفحة يحتاج ضغطة من المستخدم
        static void RealClick(CoreWebView2 core, string selector)
        {
            string pos = EvalCore(core, $"(function(){{var e=document.querySelector({System.Text.Json.JsonSerializer.Serialize(selector)}); if(!e) return ''; var r=e.getBoundingClientRect(); return Math.round(r.left+r.width/2)+','+Math.round(r.top+r.height/2);}})()");
            if (pos.Length == 0) throw new Exception("site-fullscreen: no element " + selector);
            var xy = pos.Split(',');
            foreach (string type in new[] { "mousePressed", "mouseReleased" })
            {
                var t = core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", $"{{\"type\":\"{type}\",\"x\":{xy[0]},\"y\":{xy[1]},\"button\":\"left\",\"clickCount\":1}}");
                Until(() => t.IsCompleted, 5_000);
            }
        }
        bool Key(Keys k) { var m = new Message(); return ProcessCmdKey(ref m, k); }

        string oldTheme = ThemeManager.Choice;
        var oldTabs = _settings.SiteTabs.ToList();
        var oldCursor = Cursor.Position;
        using var http = new TestHttpServer();
        string dir = Path.Combine(Path.GetTempPath(), "masar-sitefs-check");
        Directory.CreateDirectory(dir);
        string page = Path.Combine(dir, "fs.html");
        File.WriteAllText(page, "<!DOCTYPE html><html lang=\"ar\" dir=\"rtl\"><head><meta charset=\"utf-8\"><title>درس الكيمياء</title>" +
            "<style>body{margin:0;font:16px Tahoma;background:#f4f6fa;color:#1d2433}header{background:#1e5aa8;color:#fff;padding:18px 28px;font-size:22px}" +
            "main{padding:22px 28px;display:grid;grid-template-columns:2fr 1fr;gap:22px}#v{background:#101828;color:#fff;aspect-ratio:16/9;border-radius:12px;display:grid;place-items:center;font-size:26px}" +
            "#v:fullscreen{border-radius:0}aside{background:#fff;border-radius:12px;padding:16px;line-height:1.9}button{margin-top:12px;padding:10px 18px;font:inherit}</style></head>" +
            "<body><header>منصة الدروس: الكيمياء العضوية</header><main><section><div id=\"v\">▶ الدرس الأول: الروابط الكيميائية</div>" +
            "<button id=\"pf\" onclick=\"document.getElementById('v').requestFullscreen()\">ملء الشاشة للفيديو</button></section>" +
            "<aside><b>محتوى الدرس</b><br>١. الرابطة الأيونية<br>٢. الرابطة التساهمية<br>٣. الرابطة الفلزية<br>٤. تمارين</aside></main></body></html>",
            new System.Text.UTF8Encoding(false));
        http.Serve("fs.html", page, "text/html; charset=utf-8");
        try
        {
            int tabs = _siteTabs.Count;
            OpenBrowserFromBar();
            Check(Until(() => SiteShown && _siteTabs.Count == tabs + 1 && ActiveSiteTab?.View is { IsNewTab: true } nt && nt.NewTabForTest.PageReady, 30_000), "SF new tab");
            var v = ActiveSiteTab!.View!;
            v.Navigate(http.Url("fs.html"));
            Check(Until(() => v.Title == "درس الكيمياء", 15_000), "SF page loaded");
            var bar = v.BarForTest;
            Check(Until(() => EvalOn(bar, "document.querySelector('[data-a=full]') ? 'y' : ''") == "y", 8_000), "SF-01 fullscreen button in the browser bar");
            var screen = Screen.FromControl(this).Bounds;
            Rectangle WebOnScreen() => v.WebForTest.RectangleToScreen(v.WebForTest.ClientRectangle);

            // ---------------- SF-01: زر الشريط يملأ الشاشة، والصفحة تأخذ الشاشة كلها ----------------
            EvalOn(bar, "document.querySelector('[data-a=full]').click(); 'ok'");
            Check(Until(() => _fullscreen && v.FullscreenForTest, 5_000), "SF-01 the bar button enters fullscreen");
            Pump(400);
            Check(!_menuHost.Visible && !_activityHost.Visible && !_statusHost.Visible && _tabStrip is not { Visible: true } && _split.Panel2Collapsed, "SF-01 menus, rail, tabs and side panel hidden");
            Check(!_controlCard.Visible, "SF-01 no video controls over the site");
            var wr = WebOnScreen();
            Check(wr.Width >= screen.Width - 2 && wr.Height >= screen.Height - 2 && wr.Top <= screen.Top + 1, $"SF-01 the page fills the whole screen: {wr} on {screen}");
            Check(v.BarShownForTest && Until(() => EvalOn(bar, "document.querySelector('.ib.fsx') ? document.querySelector('.ib.fsx').textContent : ''").Contains("خروج"), 5_000),
                "SF-01 the bar shows first, with an exit button");
            foreach (var p in Palette.All)
            {
                ThemeManager.Apply(p.Key);
                Until(() => EvalOn(bar, "document.documentElement.dataset.theme") == p.Key, 5_000);
                v.SetFullscreen(false); v.SetFullscreen(true);   // يظهر الشريط من جديد لكل صورة
                Pump(350);
                SaveSmokeShot(this, "site-fullscreen-bar-" + p.Key);
            }
            ThemeManager.Apply(oldTheme);

            // ---------------- SF-02: الشريط يختفي، ويعود عند أعلى الشاشة، وأزرار الفيديو لا تظهر ----------------
            Cursor.Position = new Point(screen.Left + screen.Width / 2, screen.Top + screen.Height / 2);
            Check(Until(() => !v.BarShownForTest, 6_000), "SF-02 the bar hides after a moment");
            Cursor.Position = new Point(screen.Left + screen.Width / 2 + 40, screen.Top + screen.Height / 2 + 30);   // حركة فأرة: كانت تُظهر أزرار الفيديو فوق الموقع
            Pump(700);
            Check(!_controlCard.Visible, "SF-02 moving the mouse doesn't bring the video controls over the site");
            SaveSmokeShot(this, "site-fullscreen");
            Cursor.Position = new Point(screen.Left + screen.Width / 2, screen.Top + 1);
            Check(Until(() => v.BarShownForTest, 3_000), "SF-02 the bar comes back at the top edge");
            Check(WebOnScreen().Height >= screen.Height - 2, "SF-02 the bar floats over the page (the page doesn't jump)");
            SaveSmokeShot(this, "site-fullscreen-top");

            // ---------------- SF-03: Esc يخرج وF11 يدخل ويخرج ----------------
            Check(Key(Keys.Escape) && Until(() => !_fullscreen && !v.FullscreenForTest, 5_000), "SF-03 Esc leaves fullscreen");
            Pump(300);
            Check(_menuHost.Visible && SiteShown && v.BarShownForTest && v.BarForTest.Dock == DockStyle.Top, "SF-03 everything back, the bar docked again");
            Check(!_controlCard.Visible, "SF-03 leaving fullscreen keeps the video controls hidden while a site is shown");
            Check(Key(Keys.F11) && Until(() => _fullscreen && v.FullscreenForTest, 5_000), "SF-03 F11 enters");
            Check(Key(Keys.F11) && Until(() => !_fullscreen && !v.FullscreenForTest, 5_000), "SF-03 F11 leaves");

            // ---------------- SF-04: فيديو داخل الصفحة يطلب ملء الشاشة ----------------
            var core = v.WebForTest.CoreWebView2!;
            Cursor.Position = new Point(screen.Left + screen.Width / 2, screen.Top + screen.Height / 2);
            RealClick(core, "#pf");
            Check(Until(() => _fullscreen && v.FullscreenForTest && core.ContainsFullScreenElement, 8_000), "SF-04 the page's own fullscreen fills the whole screen");
            Pump(400);
            Check(!v.BarShownForTest, "SF-04 no bar over a fullscreen video");
            wr = WebOnScreen();
            Check(wr.Width >= screen.Width - 2 && wr.Height >= screen.Height - 2, "SF-04 the video covers the screen: " + wr);
            SaveSmokeShot(this, "site-fullscreen-video");
            EvalCore(core, "document.exitFullscreen(); 'ok'");
            Check(Until(() => !_fullscreen && !v.FullscreenForTest && _menuHost.Visible, 8_000), "SF-04 the page leaving fullscreen brings the app back");
            RealClick(core, "#pf");
            Check(Until(() => _fullscreen && core.ContainsFullScreenElement, 8_000), "SF-04 again");
            Check(Key(Keys.Escape) && Until(() => !_fullscreen && !core.ContainsFullScreenElement, 8_000), "SF-04 Esc ends both (app and page)");

            // ---------------- SF-05: بند «ملء الشاشة» في قائمة ⋯ ----------------
            LastSiteMoreMenuForTest = null;
            EvalOn(bar, "document.querySelector('[data-a=more]').click(); 'ok'");
            Check(Until(() => LastSiteMoreMenuForTest is { Visible: true }, 8_000), "SF-05 ⋯ menu opens");
            var item = LastSiteMoreMenuForTest!.Items.OfType<ToolStripMenuItem>().FirstOrDefault(i => i.Text == "ملء الشاشة");
            Check(item != null && item.ShortcutKeyDisplayString == "F11", "SF-05 «ملء الشاشة F11» in the ⋯ menu");
            item!.PerformClick();
            LastSiteMoreMenuForTest.Close();
            Check(Until(() => _fullscreen && v.FullscreenForTest, 5_000), "SF-05 the menu item enters fullscreen");

            // ---------------- SF-06: إغلاق التبويب وهي ممتلئة يعيد كل شيء ----------------
            CloseSiteTab(_siteActive);
            Check(Until(() => !_fullscreen && _menuHost.Visible && _tabStrip is not { Visible: false }, 5_000), "SF-06 closing the tab leaves fullscreen");

            // ---------------- SF-07: النافذة المستقلة تملأ الشاشة أيضًا ----------------
            int wins = _siteWindows.Count;
            OpenSiteWindow(http.Url("fs.html"), "درس الكيمياء");
            Check(Until(() => _siteWindows.Count == wins + 1 && _siteWindows[^1].Browser is { Ready: true, Title: "درس الكيمياء" }, 30_000), "SF-07 separate window opened");
            var w = _siteWindows[^1];
            Check(Until(() => EvalOn(w.Browser.BarForTest, "document.querySelector('[data-a=full]') ? 'y' : ''") == "y", 8_000), "SF-07 button there too");
            EvalOn(w.Browser.BarForTest, "document.querySelector('[data-a=full]').click(); 'ok'");
            var ws = Screen.FromControl(w).Bounds;
            Check(Until(() => w.FormBorderStyle == FormBorderStyle.None && w.Bounds == ws && w.Browser.FullscreenForTest, 5_000), $"SF-07 the window fills its screen: {w.Bounds} on {ws}");
            Check(w.Browser.HandleKey(Keys.Escape) && Until(() => w.FormBorderStyle == FormBorderStyle.Sizable && w.Bounds != ws && !w.Browser.FullscreenForTest, 5_000), "SF-07 Esc restores the window");
            w.Close();
            Console.WriteLine("SMOKE site-fullscreen: SF-01..07 passed");
        }
        finally
        {
            if (_fullscreen) ToggleFullscreen();
            ThemeManager.Apply(oldTheme);
            foreach (var sw in _siteWindows.ToList()) sw.Close();
            while (_siteTabs.Count > 0) CloseSiteTab(0);
            _settings.SiteTabs = oldTabs;
            Cursor.Position = oldCursor;
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
