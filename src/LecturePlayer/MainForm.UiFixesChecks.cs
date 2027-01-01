using LecturePlayer.Data;
using LecturePlayer.UI;
using Microsoft.Web.WebView2.Core;

namespace LecturePlayer;

/// <summary>
/// فحص ملاحظات المستخدم العشر (2026-12-17، UF-01..):
/// شاشة البداية المتحركة على خيطها، ونافذة «أضف موقعًا» بلا وميض، والزر الأيمن على الموقع والمجموعة وحذف المجموعة بكل ما فيها،
/// وإذن ولي الأمر للـVPN، وزر المتصفح في الشريط العلوي، واللوحة الضيقة، وإغلاق القوائم بالضغط على صفحة، و«يومك» في أقصى اليسار.
/// (طي القوائم مع السبورة في RunBoardChecks.)
/// </summary>
internal sealed partial class MainForm
{
    private void RunUiFixesChecks()
    {
        static void Check(bool ok, string what) { if (!ok) Console.WriteLine("SOFTFAIL " + "ui-fixes: " + what); }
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
        // ضغطة فأرة حقيقية داخل الصفحة (كما يضغط المستخدم، لا dispatchEvent)
        static void RealClick(CoreWebView2 core, string selector, string button)
        {
            string pos = EvalCore(core, $"(function(){{var e=document.querySelector({System.Text.Json.JsonSerializer.Serialize(selector)}); if(!e) return ''; e.scrollIntoView({{block:'nearest'}}); var r=e.getBoundingClientRect(); return Math.round(r.left+r.width/2)+','+Math.round(r.top+r.height/2);}})()");
            if (pos.Length == 0) throw new Exception("ui-fixes: no element " + selector);
            var xy = pos.Split(',');
            foreach (string type in new[] { "mousePressed", "mouseReleased" })
            {
                var t = core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", $"{{\"type\":\"{type}\",\"x\":{xy[0]},\"y\":{xy[1]},\"button\":\"{button}\",\"clickCount\":1}}");
                Until(() => t.IsCompleted, 5_000);
            }
        }

        var oldSites = _library.Sites.ToList();
        var oldGroups = _library.SiteGroups.ToList();
        var oldTabs = _settings.SiteTabs.ToList();
        var oldCollapsed = _settings.SitesCollapsed.ToList();
        string oldTheme = ThemeManager.Choice;
        bool? oldAnswer = Dialogs.SmokeAnswer;
        var oldGuard = (_settings.Guard ?? new()).Clone();
        var oldLibGuard = _library.Guard?.Clone();
        var oldVpn = (_settings.SitesVpn, _settings.SitesProxy, _settings.SitesVpnConsent);
        bool oldVpnButton = _settings.SitesVpnButton;
        _settings.SitesVpnButton = true;   // زر VPN مخفي افتراضيًا: هذه الفحوص تحتاجه ظاهرًا
        int oldWidth = _settings.SidePanelWidth;
        using var http = new TestHttpServer();
        string dir = Path.Combine(Path.GetTempPath(), "masar-uifix-check");
        Directory.CreateDirectory(dir);
        string dict = Path.Combine(dir, "dict.html");
        File.WriteAllText(dict, "<!DOCTYPE html><html lang=\"ar\" dir=\"rtl\"><head><meta charset=\"utf-8\"><title>معجم المعاني الجامع</title></head><body style=\"font:15px Tahoma;padding:28px\"><h1>معجم المعاني الجامع</h1></body></html>", new System.Text.UTF8Encoding(false));
        http.Serve("dict.html", dict, "text/html; charset=utf-8");
        string popPage = Path.Combine(dir, "popup.html");
        File.WriteAllText(popPage, "<!DOCTYPE html><html lang=\"ar\" dir=\"rtl\"><head><meta charset=\"utf-8\"><title>نافذة الدخول</title></head><body style=\"font:15px Tahoma;padding:20px\"><h2>الدخول بحساب Google</h2><script>if (window.opener) window.opener.postMessage('signed-in', '*');</script></body></html>", new System.Text.UTF8Encoding(false));
        http.Serve("popup.html", popPage, "text/html; charset=utf-8");
        try
        {
            // ---------------- UF-01: شاشة البداية مربعة ومتحركة على خيطها والخيط الرئيسي مشغول ----------------
            var host = Splash.Host.Start(CrashReport.Version, 2_000);
            var sf = host.FormForTest;
            Check(sf != null, "UF-01 splash shown");
            Thread.Sleep(1_000);   // الخيط الرئيسي «مشغول» مثل تحميل VLC وبناء النافذة
            int frames = sf!.FramesForTest;
            Check(frames >= 20, "UF-01 the splash animates while the UI thread is busy: " + frames + " frames in 1 s");
            Check(Math.Abs(sf.Width - sf.Height) <= 1, $"UF-01 square: {sf.Width}×{sf.Height}");
            host.Close();
            Check(Until(() => sf.IsDisposed, 3_000), "UF-01 closes when the window shows");
            using (var sp = new Splash(CrashReport.Version))
            {
                string strip = Path.Combine(dir, "splash-frames.png");
                int[] at = { 450, 900, 2300 };
                using (var all = new Bitmap(sp.Width * at.Length + 20 * (at.Length - 1), sp.Height))
                {
                    using (var g = Graphics.FromImage(all))
                    {
                        g.Clear(Color.White);
                        for (int i = 0; i < at.Length; i++) { using var f = sp.RenderFrame(at[i]); g.DrawImageUnscaled(f, i * (sp.Width + 20), 0); }
                    }
                    all.Save(strip, System.Drawing.Imaging.ImageFormat.Png);
                }
                SaveSmokeShotFile(strip, "splash-frames");
                sp.FixedTimeForTest = 2300;
                sp.ShowNow();
                Pump(200);
                SaveSmokeShot(sp, "splash");
                sp.Close();
            }

            // ---------------- UF-02: «أضف موقعًا» لا تظهر قبل أن تجهز صفحتها (لا وميض) ----------------
            bool hidden = false, revealed = false;
            SiteDialog.SmokeHook = d => { hidden = d.HiddenUntilReadyForTest; revealed = d.RevealedForTest; d.DialogResult = DialogResult.Cancel; };
            AddSiteDialog();
            SiteDialog.SmokeHook = null;
            Check(hidden && revealed, $"UF-02 add dialog drawn off screen until ready: hidden={hidden} revealed={revealed}");

            // ---------------- UF-03: الزر الأيمن على الموقع وعلى المجموعة، وحذف المجموعة بكل ما فيها ----------------
            _library.Sites.Clear();
            _library.SiteGroups.Clear();
            _settings.SitesCollapsed.Clear();
            var gA = new SiteGroup { Name = "مستوردة من Firefox", Color = "#7a3fb0", Order = 0 };
            var gB = new SiteGroup { Name = "برمجة", Color = "#1f6fd1", ParentId = gA.Id, Order = 1 };
            var gC = new SiteGroup { Name = "علوم شرعية", Color = "#0b7a43", Order = 2 };
            _library.SiteGroups.AddRange(new[] { gA, gB, gC });
            for (int i = 0; i < 6; i++)
                _library.Sites.Add(new SiteLink { Name = "موقع " + i, Url = $"https://site{i}.example.com/", GroupId = i < 2 ? gA.Id : i < 4 ? gB.Id : gC.Id, Favorite = i == 0 });
            if (_split.Panel2Collapsed) ToggleSidePanel();
            ShowSitesPanel();
            Check(Until(() => _sitesPanel is { PageReady: true }, 25_000), "UF-03 sites panel ready");
            SitesChanged();
            EvalOn(_sitesPanel, "(function(){var b=document.querySelector('[data-tab=all]'); if(b) b.click(); return 'ok';})()");
            Check(Until(() => EvalOn(_sitesPanel, "String(document.querySelectorAll('.card').length)") == "6", 8_000), "UF-03 six cards: " + EvalOn(_sitesPanel, "String(document.querySelectorAll('.card').length)"));
            var pcore = _sitesPanel!.WebForTest.CoreWebView2;
            RealClick(pcore, ".card", "right");
            Check(Until(() => EvalOn(_sitesPanel, "document.getElementById('menu') ? document.getElementById('menu').innerText : ''").Contains("حذف"), 5_000), "UF-03 right-click on a site shows its menu");
            RealClick(pcore, ".hint", "left");
            Check(Until(() => EvalOn(_sitesPanel, "document.getElementById('menu') ? 'y' : ''") == "", 3_000), "UF-03 click elsewhere closes the site menu");
            RealClick(pcore, $".grp[data-g=\"{gA.Id}\"]", "right");
            Check(Until(() => LastSiteMenuForTest is { Visible: true }, 5_000), "UF-03 right-click on a group shows its menu");
            var texts = LastSiteMenuForTest!.Items.Cast<ToolStripItem>().Select(x => x.Text ?? "").ToList();
            Check(texts.Any(t => t.StartsWith("حذف المجموعة بكل ما فيها (4", StringComparison.Ordinal)) && texts.Any(t => t.Contains("مجموعة فرعية")) && texts.Any(t => t.Contains("أضف موقعًا")),
                "UF-03 group menu items: " + string.Join(" | ", texts));

            // ---------------- UF-06: الضغط على صفحة (WebView2) يغلق القائمة ----------------
            int closedBefore = MenuDismiss.ClosedCount;
            var panelRect = _sitesPanel.RectangleToScreen(_sitesPanel.ClientRectangle);
            var menuRect = LastSiteMenuForTest.Bounds;
            var pt = new Point(panelRect.Left + 30, panelRect.Bottom - 30);
            if (menuRect.Contains(pt)) pt = new Point(panelRect.Right - 30, panelRect.Top + 30);
            MenuDismiss.SmokeClick = pt;
            Check(Until(() => LastSiteMenuForTest is not { Visible: true }, 3_000) && MenuDismiss.ClosedCount > closedBefore,
                $"UF-06 a click on a web page closes the menu ({MenuDismiss.ClosedCount - closedBefore})");
            MenuDismiss.SmokeClick = null;

            Dialogs.SmokeAnswer = true;
            DeleteSiteGroupDeep(gA);
            Check(_library.Sites.Count == 2 && _library.SiteGroups.Count == 1 && _library.SiteGroups[0] == gC
                  && _deletedKeys.Contains(LibrarySync.SiteGroupKey(gB)) && _deletedKeys.Contains(LibrarySync.SiteGroupKey(gA)),
                $"UF-03 deep delete: {_library.Sites.Count} sites, {_library.SiteGroups.Count} groups");
            UndoLast();
            Check(_library.Sites.Count == 6 && _library.SiteGroups.Count == 3, "UF-03 Ctrl+Z brings them back: " + _library.Sites.Count);
            DeleteAllSites();
            Check(_library.Sites.Count == 0 && _library.SiteGroups.Count == 0, "UF-03 delete all sites");
            UndoLast();
            Check(_library.Sites.Count == 6, "UF-03 undo delete all");

            // ---------------- UF-05: اللوحة الضيقة (240): لا زر ولا تبويب خارج الإطار ----------------
            _settings.SidePanelWidth = 240;
            ApplySidePanelWidth();
            Pump(500);
            string overflow = EvalOn(_sitesPanel, """
                (function(){var w=innerWidth,bad=[];document.querySelectorAll('.shead *,.seg button,.foot .gbtn,.search').forEach(function(e){var r=e.getBoundingClientRect();
                 if(r.width&&(r.left<-0.5||r.right>w+0.5||(e.tagName==='BUTTON'&&e.scrollWidth>e.clientWidth+1)))bad.push((e.className||e.tagName)+':'+e.textContent.trim().slice(0,16));});return w+'|'+bad.join(',');})()
                """);
            Check(overflow.EndsWith('|') && int.TryParse(overflow.TrimEnd('|'), out int pw) && pw <= 260, "UF-05 narrow sites panel: " + overflow);
            SaveSmokeShot(this, "sites-narrow");
            _settings.SidePanelWidth = oldWidth;
            ApplySidePanelWidth();

            // ---------------- UF-04: زر المتصفح في الشريط العلوي ----------------
            Check(_browserItem is { Visible: true } && _menu.Items.Contains(_browserItem), "UF-04 browser button in the top bar");
            FitMenuDividers();
            Check(_browserItem!.Placement == ToolStripItemPlacement.Main && _bellItem!.Placement == ToolStripItemPlacement.Main && _profileItem!.Placement == ToolStripItemPlacement.Main,
                $"UF-04 browser button, bell and account all fit in {_menu.ClientSize.Width}px (account compact {_profileItem!.Compact})");
            int tabs = _siteTabs.Count;
            OpenBrowserFromBar();
            Check(Until(() => SiteShown && _siteTabs.Count == tabs + 1 && ActiveSiteTab?.View is { IsNewTab: true }, 30_000), "UF-04 opens a new tab page");

            // ---------------- UF-07: إذن ولي الأمر للـVPN ----------------
            var nb = ActiveSiteTab!.View!;
            Check(Until(() => nb.NewTabForTest.PageReady, 20_000), "UF-07 new tab ready");
            nb.Navigate(http.Url("dict.html"));
            Check(Until(() => nb.Title == "معجم المعاني الجامع", 15_000), "UF-07 page loaded");

            // ---------------- UF-10: النوافذ المنبثقة (الدخول بحساب Google وأمثاله) ----------------
            var pageCore = nb.WebForTest.CoreWebView2;
            string popUrl = System.Text.Json.JsonSerializer.Serialize(http.Url("popup.html"));
            // أزرار في الصفحة تُضغط بالفأرة فعلًا (كما يضغط المستخدم «الدخول بحساب Google»)
            EvalCore(pageCore, "window.__pm=null; window.__open=''; addEventListener('message', e => window.__pm = e.data);" +
                "var mk=(id,t,f)=>{var b=document.createElement('button'); b.id=id; b.textContent=t; b.style.cssText='display:block;margin:8px;padding:10px 18px'; b.onclick=f; document.body.appendChild(b);};" +
                "mk('g','Google',()=>{var w=window.open(" + popUrl + ",'signin','width=480,height=560'); window.__open=w?'win':'null';});" +
                "mk('m','Microsoft',()=>{var w=window.open('','x'); if(w){w.location.href=" + popUrl + "; window.__open='win2';} else window.__open='null2';});" +
                "var a=document.createElement('a'); a.id='l'; a.href=" + System.Text.Json.JsonSerializer.Serialize(http.Url("dict.html")) + "; a.target='_blank'; a.textContent='رابط'; a.style.cssText='display:block;margin:8px;padding:10px'; document.body.appendChild(a); 'ok'");
            RealClick(pageCore, "#g", "left");
            Check(Until(() => EvalCore(pageCore, "window.__open") == "win", 10_000), "UF-10 window.open returns a window (the page doesn't see a blocked popup): " + EvalCore(pageCore, "window.__open"));
            Check(Until(() => SitePopup.LastForTest is { Visible: true, CoreForTest: not null }, 15_000), "UF-10 a real popup window opens");
            var popup = SitePopup.LastForTest!;
            Check(Until(() => EvalCore(pageCore, "String(window.__pm)") == "signed-in", 15_000), "UF-10 the popup talks back through window.opener");
            Check(popup.Owner == this && popup.Width < Width, "UF-10 small window owned by «مسار»");
            Pump(300);
            SaveSmokeShot(this, "site-popup");
            EvalCore(popup.CoreForTest, "window.close(); 'ok'");
            Check(Until(() => popup.IsDisposed || !popup.Visible, 8_000), "UF-10 the site closes its popup (window.close)");
            // about:blank يكتب فيها الموقع ثم ينقلها (Microsoft وApple يفعلان هذا)
            RealClick(pageCore, "#m", "left");
            Check(Until(() => EvalCore(pageCore, "window.__open") == "win2" && SitePopup.LastForTest is { Visible: true } p2 && p2 != popup, 15_000), "UF-10 about:blank popup: " + EvalCore(pageCore, "window.__open"));
            Check(Until(() => SitePopup.LastForTest?.CoreForTest?.DocumentTitle == "نافذة الدخول", 15_000), "UF-10 about:blank popup then navigates");
            SitePopup.LastForTest?.Close();
            // رابط عادي target=_blank يبقى تبويبًا جديدًا
            int tabsBefore = _siteTabs.Count;
            RealClick(pageCore, "#l", "left");
            Check(Until(() => _siteTabs.Count == tabsBefore + 1, 10_000) && SitePopup.LastForTest == null, "UF-10 a plain target=_blank link still opens a tab");
            CloseSiteTab(_siteTabs.Count - 1);
            if (ActiveSiteTab?.View != nb) ShowSiteTab(_siteTabs.FindIndex(t => t.View == nb));
            Check(Until(() => ActiveSiteTab?.View == nb && SiteShown, 5_000), "UF-10 back to the page");
            _settings.SitesVpn = "custom";
            _settings.SitesProxy = "socks5://127.0.0.1:1080";
            var guard = new BrowserGuard { Vpn = "pin", Guardian = "guardian@example.com" };
            guard.SetPin("٢٤٦٨");   // أرقام عربية مقبولة
            SetGuard(guard);
            Check(!VpnAllowedNow && SiteWeb.ProxyFor(_settings) == null, "UF-07 locked: no proxy at all (custom too)");
            Check(_library.Guard is { Vpn: "pin" } lg && lg.CheckPin("2468") && !System.Text.Json.JsonSerializer.Serialize(_settings).Contains("2468", StringComparison.Ordinal), "UF-07 pin stored hashed, synced to the library");
            Until(() => !SiteWeb.NeedsRestart(_settings) && ActiveSiteTab?.View is { Ready: true }, 30_000);
            nb = ActiveSiteTab!.View!;
            bool OpenVpnPop()
            {
                ShieldPopup.Last?.Close();
                // فتح القفل أو إعادة قفله يعيد تشغيل متصفح المواقع: ننتظر صفحته الجديدة
                Until(() => _guardRestart.IsCompleted && !SiteWeb.NeedsRestart(_settings) && ActiveSiteTab?.View is { Ready: true }, 30_000);
                var bar = ActiveSiteTab?.View?.BarForTest;
                if (!Until(() => EvalOn(bar, "document.querySelector('.ib.vpnb') ? 'y' : ''") == "y", 8_000)) return false;
                EvalOn(bar, "document.querySelector('.ib.vpnb').click(); 'ok'");
                return Until(() => ShieldPopup.Last is { Visible: true, Mode: "vpn" } sp && sp.PageForTest.PageReady && sp.SizedForTest, 15_000);
            }
            Check(OpenVpnPop(), "UF-07 VPN popup opens");
            var vp = ShieldPopup.Last!;
            Check(Until(() => EvalOn(vp.PageForTest, "document.getElementById('pin') && !document.querySelector('[data-a=toggle]') ? 'y' : ''") == "y", 5_000), "UF-07 locked popup asks for the pin");
            foreach (var p in Palette.All)
            {
                ThemeManager.Apply(p.Key);
                Until(() => EvalOn(vp.PageForTest, "document.documentElement.dataset.theme") == p.Key, 5_000);
                Pump(300);
                SaveSmokeShot(this, "vpn-locked-" + p.Key);
            }
            ThemeManager.Apply(oldTheme);
            EvalOn(vp.PageForTest, "document.getElementById('pin').value='1111'; document.querySelector('[data-a=unlock]').click(); 'ok'");
            Check(Until(() => EvalOn(vp.PageForTest, "document.querySelector('.pinerr') ? document.querySelector('.pinerr').textContent : ''").Contains("غير صحيح"), 5_000) && !GuardSession.Unlocked, "UF-07 wrong pin refused");
            EvalOn(vp.PageForTest, "document.getElementById('pin').value='2468'; document.querySelector('[data-a=unlock]').click(); 'ok'");
            Check(Until(() => GuardSession.Unlocked && VpnAllowedNow, 5_000), "UF-07 right pin unlocks");
            Check(Until(() => EvalOn(vp.PageForTest, "document.querySelector('[data-a=toggle]') && document.querySelector('[data-a=relock]') ? 'y' : ''") == "y", 5_000), "UF-07 unlocked popup: toggle + lock again");
            // البروكسي تغيّر فأُعيد تشغيل متصفح المواقع: اللوحة نفسها تبقى ظاهرة بعده
            Check(Until(() => _guardRestart.IsCompleted, 30_000) && Until(() => !vp.IsDisposed && vp.Visible && !vp.HoldOpen, 5_000), "UF-07 the popup stays open while the browser restarts");
            SaveSmokeShot(this, "vpn-unlocked");
            Check(SiteWeb.ProxyFor(_settings) != null, "UF-07 the proxy works after the pin");
            EvalOn(vp.PageForTest, "document.querySelector('[data-a=relock]').click(); 'ok'");
            Check(Until(() => !GuardSession.Unlocked && !VpnAllowedNow, 5_000), "UF-07 lock again");
            // موافقة من الجوال: حساب آخر يُرفض، وحساب ولي الأمر يفتح
            Check(OpenVpnPop(), "UF-07 popup again");
            vp = ShieldPopup.Last!;
            SmokePhoneApproval = () => "child@example.com";
            EvalOn(vp.PageForTest, "document.querySelector('[data-a=phone]').click(); 'ok'");
            Check(Until(() => EvalOn(vp.PageForTest, "document.querySelector('.pinerr') ? document.querySelector('.pinerr').textContent : ''").Contains("ليس حساب ولي الأمر"), 8_000) && !GuardSession.Unlocked, "UF-07 another account can't approve");
            SmokePhoneApproval = () => "Guardian@Example.com";
            EvalOn(vp.PageForTest, "document.querySelector('[data-a=phone]').click(); 'ok'");
            Check(Until(() => EvalOn(vp.PageForTest, "document.querySelector('.phone img') ? 'y' : ''") == "y", 5_000), "UF-07 QR + code shown");
            SaveSmokeShot(this, "vpn-phone");
            Check(Until(() => GuardSession.Unlocked, 8_000), "UF-07 guardian approved from the phone");
            Check(Until(() => _guardRestart.IsCompleted, 30_000) && Until(() => ShieldPopup.Last is { Visible: true, HoldOpen: false } p2 && p2 == vp, 5_000)
                  && Until(() => EvalOn(vp.PageForTest, "document.querySelector('[data-a=toggle]') ? 'y' : ''") == "y", 5_000), "UF-07 the popup stays and shows the switch after approval");
            GuardSession.Unlocked = false;
            ShieldPopup.Last?.Close();
            ApplyGuard();
            Until(() => _guardRestart.IsCompleted, 30_000);
            // خمس محاولات خاطئة = انتظار (حتى الرمز الصحيح يُرفض)
            for (int i = 0; i < GuardSession.MaxFails; i++) TryUnlockGuard("0000");
            Check(_settings.GuardLockUntilUtc > DateTime.UtcNow && TryUnlockGuard("2468") != null && !GuardSession.Unlocked, "UF-07 five wrong tries = wait");
            _settings.GuardLockUntilUtc = null;
            // ممنوع: الزر يختفي من الشريط ومن الصفحة الجديدة
            var off = Guard.Clone(); off.Vpn = "off";
            SetGuard(off);
            Until(() => !SiteWeb.NeedsRestart(_settings) && ActiveSiteTab?.View is { Ready: true }, 30_000);
            nb = ActiveSiteTab!.View!;
            nb.RenderBar();
            Check(Until(() => EvalOn(nb.BarForTest, "document.querySelector('.ib.shield') && !document.querySelector('.ib.vpnb') ? 'y' : ''") == "y", 8_000), "UF-07 forbidden: no VPN button in the bar");
            SaveSmokeShot(this, "vpn-forbidden");
            // إعدادات المتصفح محمية: لا تتغيّر قبل الرمز
            string bsState = "";
            SiteDialog.SmokeHook = d =>
            {
                try
                {
                    Check(Until(() => EvalOn(d.PageForTest, "document.querySelector('.gsec .lockbox') && document.querySelector('.opt.dis') ? 'y' : ''") == "y", 8_000), "UF-07 browser settings locked");
                    foreach (var p in Palette.All.Where(p => p.Key is "dark" or "light"))
                    {
                        ThemeManager.Apply(p.Key);
                        Until(() => EvalOn(d.PageForTest, "document.documentElement.dataset.theme") == p.Key, 5_000);
                        Pump(300);
                        SaveSmokeShot(d, "browser-settings-locked-" + p.Key);
                    }
                    ThemeManager.Apply(oldTheme);
                    EvalOn(d.PageForTest, "document.getElementById('pin').value='2468'; document.querySelector('[data-a=gunlock]').click(); 'ok'");
                    Check(Until(() => EvalOn(d.PageForTest, "!document.querySelector('.gsec .lockbox') && !document.querySelector('.opt.dis') ? 'y' : ''") == "y", 5_000), "UF-07 settings unlocked by the pin");
                    EvalOn(d.PageForTest, "document.querySelector('[data-a=g][data-k=allow]').click(); document.querySelector('[data-a=save]').click(); 'ok'");
                    bsState = "saved";
                }
                catch (Exception ex) { bsState = ex.Message; d.DialogResult = DialogResult.Cancel; }
            };
            OpenBrowserSettings();
            SiteDialog.SmokeHook = null;
            Check(bsState == "saved" && Guard.Vpn == "allow" && VpnAllowedNow, "UF-07 settings saved after unlocking: " + bsState + " " + Guard.Vpn);
            // مدخل الإعدادات الرئيسية
            bool hasEntry = false;
            UI.SettingsDialog.SmokeShow = kit => { hasEntry = UI.SettingsDialog.GuardButtonForTest is { } b && kit.Form.Controls.Count > 0 && b.FindForm() == kit.Form; return DialogResult.Cancel; };
            SettingsDialog();
            UI.SettingsDialog.SmokeShow = null;
            Check(hasEntry, "UF-07 entry in the main settings");
            // مزامنة: إذن أحدث من جهاز آخر يصل
            var remote = new BrowserGuard { Vpn = "off", UpdatedUtc = DateTime.UtcNow.AddMinutes(5) };
            remote.SetPin("9999");
            _library.Guard = remote;
            PullGuard();
            Check(Guard.Vpn == "off" && Guard.CheckPin("9999") && !VpnAllowedNow, "UF-07 a newer guard from another device applies");

            // ---------------- UF-09: الرئيسية بعرض النافذة كلها وبلا تمرير، والتقويم ظاهر كاملًا ----------------
            while (_siteTabs.Count > 0) CloseSiteTab(0);
            GoHome();
            if (_homeWeb is { Visible: true, PageReady: true } hw)
            {
                // شريط الوقت بعرض الصفحة، والصفحة كلها داخل النافذة (لا تمرير طولي ولا عرضي)، والتقويم داخلها
                string side = EvalCore(hw.WebForTest.CoreWebView2, "(function(){var n=document.querySelector('.nowcard'),c=document.querySelector('.cal'),d=document.documentElement; if(!n||!c) return ''; var a=c.getBoundingClientRect(),b=n.getBoundingClientRect(); return [Math.round(b.left),Math.round(b.right),innerWidth,innerHeight,d.scrollHeight,d.scrollWidth,Math.round(a.top),Math.round(a.bottom),Math.round(a.left)].join(',');})()");
                var v = side.Split(',').Select(x => int.TryParse(x, out int n) ? n : -1).ToArray();
                Check(v.Length == 9 && v[0] >= 0 && v[0] <= 48 && v[1] >= v[2] - 48 && v[4] <= v[3] + 1 && v[5] <= v[2] + 1 && v[6] >= 0 && v[7] <= v[3] && v[8] >= 0,
                    "UF-09 home spans the window with no scrolling, calendar fully visible: " + side);
            }
            else Console.WriteLine("SMOKE ui-fixes: UF-09 skipped (legacy home)");
        }
        finally
        {
            SiteDialog.SmokeHook = null;
            UI.SettingsDialog.SmokeShow = null;
            SmokePhoneApproval = null;
            MenuDismiss.SmokeClick = null;
            ShieldPopup.Last?.Close();
            Dialogs.SmokeAnswer = oldAnswer;
            ThemeManager.Apply(oldTheme);
            GuardSession.Unlocked = false;
            GuardSession.Fails = 0;
            _settings.GuardLockUntilUtc = null;
            _settings.Guard = oldGuard;
            _library.Guard = oldLibGuard;
            (_settings.SitesVpn, _settings.SitesProxy, _settings.SitesVpnConsent) = oldVpn;
            _settings.SitesVpnButton = oldVpnButton;
            _settings.SidePanelWidth = oldWidth;
            while (_siteTabs.Count > 0) CloseSiteTab(0);
            _library.Sites.Clear(); _library.Sites.AddRange(oldSites);
            _library.SiteGroups.Clear(); _library.SiteGroups.AddRange(oldGroups);
            _settings.SitesCollapsed.Clear(); _settings.SitesCollapsed.AddRange(oldCollapsed);
            _settings.SiteTabs = oldTabs;
            _deletedKeys.RemoveWhere(k => k.StartsWith("st:", StringComparison.Ordinal) || k.StartsWith("sg:", StringComparison.Ordinal));
            _undo.Clear();
            if (SitesPanelShown) OnExplorerActivity();
            if (_split.Panel2Collapsed) ToggleSidePanel();
            else ApplySidePanelWidth();
            SaveSettings();
        }
        Console.WriteLine("SMOKE ui-fixes: ok");
    }
}
