using LecturePlayer.Data;
using LecturePlayer.UI;
using Microsoft.Web.WebView2.Core;

namespace LecturePlayer;

/// <summary>
/// فحص المتصفح الجديد (BR-09..): المجموعات الشجرية، والصفحة الجديدة (زر + وCtrl+T)، وكلمات المرور والملء التلقائي،
/// والاستيراد من أي متصفح بشجرة مجلداته، والـVPN المدمج الحقيقي (WARP ثم Tor بدولة، والرجوع إلى Tor إن تعذّر WARP).
/// الصور بالأسماء نفسها في التصميم المعتمد: tree و newtab و import و vpn-off و vpn-on لكل ثيم.
/// </summary>
internal sealed partial class MainForm
{
    private void RunBrowserNewTabChecks()
    {
        static void Check(bool ok, string what) { if (!ok) Console.WriteLine("SOFTFAIL " + "browser2: " + what); }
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
        static string Unq(string json) => json.Length >= 2 && json[0] == '"' ? System.Text.Json.JsonSerializer.Deserialize<string>(json) ?? "" : json;

        string dir = Path.Combine(Path.GetTempPath(), "masar-browser2-check");
        if (Directory.Exists(dir)) try { Directory.Delete(dir, true); } catch { }
        Directory.CreateDirectory(dir);
        using var http = new TestHttpServer();
        string login = Path.Combine(dir, "login.html");
        File.WriteAllText(login, """
            <!DOCTYPE html><html lang="ar" dir="rtl"><head><meta charset="utf-8"><title>دخول</title></head>
            <body style="font:16px Tahoma;margin:40px"><h1>تسجيل الدخول</h1>
            <form onsubmit="return false"><input id="u" name="username" autocomplete="username"><input id="p" type="password" name="password"><button>دخول</button></form></body></html>
            """, new System.Text.UTF8Encoding(false));
        http.Serve("login.html", login, "text/html; charset=utf-8");
        string dict = Path.Combine(dir, "dict.html");
        File.WriteAllText(dict, """
            <!DOCTYPE html><html lang="ar" dir="rtl"><head><meta charset="utf-8"><title>معجم المعاني الجامع</title></head>
            <body style="font:15px Tahoma;color:#222;background:#fff;padding:28px 40px;line-height:1.9"><div style="font:bold 22px Tahoma;color:#0f5f66">معجم المعاني الجامع</div>
            <h2 style="color:#0f5f66">تعريف و معنى «مسار» في معجم المعاني الجامع</h2><p>مَسار: ( اسم ) الجمع: مسارات. مَسار: اسم مكان من سارَ. المسارُ: الطريقُ والمسلكُ الذي يُسلكُ للوصول إلى غاية…</p></body></html>
            """, new System.Text.UTF8Encoding(false));
        http.Serve("dict.html", dict, "text/html; charset=utf-8");

        var oldSites = _library.Sites.ToList();
        var oldGroups = _library.SiteGroups.ToList();
        var oldRecent = _settings.SitesRecent.ToList();
        var oldCollapsed = _settings.SitesCollapsed.ToList();
        var oldTabs = _settings.SiteTabs.ToList();
        string oldTab = _settings.SitesTab;
        string oldTheme = ThemeManager.Choice;
        var oldVpn = (_settings.SitesVpn, _settings.SitesVpnCountry, _settings.SitesVpnConsent, _settings.SitesProxy);
        bool oldVpnButton = _settings.SitesVpnButton;
        bool? oldAnswer = Dialogs.SmokeAnswer;
        PasswordVault.FileOverride = Path.Combine(dir, "vault.dat");
        PasswordVault.Clear();
        try
        {
            // ---------------- BR-09: المجموعات الشجرية: المسار يُنشئ ما ينقص، والترتيب شجري، والتزامن يحمل الأم ----------------
            _library.Sites.Clear();
            _library.SiteGroups.Clear();
            _settings.SitesRecent.Clear();
            _settings.SitesCollapsed.Clear();
            var ef = SiteGroupByName("برمجة › .NET › EF Core", create: true)!;
            var dotnet = SiteGroupByName("برمجة › .NET", create: false)!;
            var dev = SiteGroupByName("برمجة", create: false)!;
            var web = SiteGroupByName("برمجة › الويب", create: true)!;
            var islam = SiteGroupByName("علوم شرعية", create: true)!;
            var hadith = SiteGroupByName("علوم شرعية › الحديث", create: true)!;
            Check(dev != null && dotnet != null && ef.ParentId == dotnet.Id && dotnet.ParentId == dev.Id && dev.ParentId == null && hadith.ParentId == islam.Id,
                "BR-09 path creates nested groups: " + string.Join(" | ", _library.SiteGroups.Select(g => g.Name + "←" + g.ParentId)));
            Check(SiteGroupPath(ef) == "برمجة › .NET › EF Core" && SiteGroupDepth(ef) == 2 && SiteGroupByName(".NET", create: false) == dotnet, "BR-09 path/depth/lookup: " + SiteGroupPath(ef));
            Check(_library.SiteGroups.Count == 6, "BR-09 no duplicate groups: " + _library.SiteGroups.Count);
            string order = string.Join(",", OrderedSiteGroups().Select(g => g.Name));
            Check(order == "برمجة,.NET,EF Core,الويب,علوم شرعية,الحديث", "BR-09 tree order: " + order);
            SiteLink Add(string name, string url, SiteGroup? g, bool fav)
            {
                var s = new SiteLink { Name = name, Url = url, GroupId = g?.Id, Favorite = fav };
                s.TouchInfo();
                _library.Sites.Add(s);
                return s;
            }
            Add("Microsoft Learn", "https://learn.microsoft.com/", dotnet, true);
            Add("C# documentation", "https://learn.microsoft.com/dotnet/csharp/", dotnet, false);
            Add("EF Core Tutorial", "https://www.entityframeworktutorial.net/", ef, false);
            Add("MDN Web Docs", "https://developer.mozilla.org/", web, true);
            Add("GitHub", "https://github.com/", dev, true);
            Add("الدرر السنية", "https://dorar.net/", hadith, true);
            Add("المكتبة الشاملة", "https://shamela.ws/", islam, true);
            Add("معجم المعاني", "https://www.almaany.com/", null, false);
            // التزامن: نقل مجموعة داخل أخرى على جهاز آخر (الأحدث) يصل
            var la = new CourseLibrary(); var lb = new CourseLibrary();
            var g1 = new SiteGroup { Name = "الويب", Color = "#b45f14" }; g1.TouchInfo();
            la.SiteGroups.Add(g1);
            var g2 = new SiteGroup { Id = g1.Id, Name = "الويب", Color = "#b45f14", ParentId = "dev-x" };
            Pump(20);
            g2.TouchInfo();
            lb.SiteGroups.Add(g2);
            lb.SiteGroups.Add(new SiteGroup { Id = "dev-x", Name = "برمجة" });
            LibrarySync.Merge(la, Storage.FromJson(Storage.Serialize(lb), _libraryPath, _settings.PathMappings, resolve: false));
            Check(la.SiteGroups.FirstOrDefault(g => g.Id == g1.Id)?.ParentId == "dev-x", "BR-09 parent syncs newest-wins: " + la.SiteGroups.FirstOrDefault(g => g.Id == g1.Id)?.ParentId);

            if (_split.Panel2Collapsed) ToggleSidePanel();
            ShowSitesPanel();
            _settings.SitesTab = "all";
            RenderSitesPanel(reset: true);
            Check(Until(() => _sitesPanel is { PageReady: true }, 25_000), "BR-09 panel ready");
            Check(Until(() => Unq(EvalOn(_sitesPanel, "String(document.querySelectorAll('.grp.sub').length)")) == "4", 5_000),
                "BR-09 4 sub-groups in the panel: " + EvalOn(_sitesPanel, "String(document.querySelectorAll('.grp.sub').length)"));

            // ---------------- BR-10: الصفحة الجديدة: زر + وCtrl+T، والمفضلة، وكتابة رابط تفتحه ----------------
            OpenNewSiteTab();
            Check(Until(() => SiteShown && ActiveSiteTab?.View is { IsNewTab: true } v && v.NewTabForTest.PageReady, 30_000), "BR-10 new tab page shown");
            var nb = ActiveSiteTab!.View!;
            var ntp = nb.NewTabForTest;
            Check(Until(() => Unq(EvalOn(ntp, "String(document.querySelectorAll('.tiles .tile').length)")) == "5", 8_000),
                "BR-10 favourite tiles: " + EvalOn(ntp, "document.body.innerHTML.slice(0,400)"));
            Check(Until(() => Unq(EvalOn(ntp, "document.activeElement ? document.activeElement.id : ''")) == "ntpq", 5_000), "BR-10 the box has focus: " + EvalOn(ntp, "document.activeElement ? document.activeElement.tagName + '#' + document.activeElement.id : '-'"));
            Check(Until(() => { _tabStrip.Refresh(); return _tabStrip.HasSitePlusForTest; }, 3_000), "BR-10 + button in the tab strip");
            int before = _siteTabs.Count;
            Check(HandleSiteKeys(Keys.Control | Keys.T) && Until(() => _siteTabs.Count == before + 1 && ActiveSiteTab?.View is { IsNewTab: true }, 10_000), "BR-10 Ctrl+T opens a new tab");
            CloseSiteTab(_siteActive);
            Check(Until(() => _siteTabs.Count == before && SiteShown, 5_000), "BR-10 closed the extra tab");
            nb = ActiveSiteTab!.View!;
            ntp = nb.NewTabForTest;
            nb.RenderBar();
            foreach (var p in Palette.All)
            {
                ThemeManager.Apply(p.Key);
                Check(Until(() => Unq(EvalOn(ntp, "document.documentElement.dataset.theme")) == p.Key && Unq(EvalOn(_sitesPanel, "document.documentElement.dataset.theme")) == p.Key, 5_000), "BR-10 theme " + p.Key);
                Pump(350);
                SaveSmokeShot(this, "tree-" + p.Key);
                var bad = WebContrastProblems().Where(x => x.StartsWith("sites.html", StringComparison.Ordinal)).ToList();
                Check(bad.Count == 0, "BR-10 contrast (tree) in " + p.Key + ": " + string.Join("؛ ", bad.Take(8)));
            }
            SitesF6();   // لوحة «مواقعي» تُخفى: الصفحة الجديدة بعرض النافذة كما في التصميم
            Pump(300);
            foreach (var p in Palette.All)
            {
                ThemeManager.Apply(p.Key);
                Until(() => Unq(EvalOn(ntp, "document.documentElement.dataset.theme")) == p.Key, 5_000);
                Pump(350);
                SaveSmokeShot(this, "newtab-" + p.Key);
            }
            ThemeManager.Apply(oldTheme);
            if (_split.Panel2Collapsed) ToggleSidePanel();

            // ---------------- BR-11: كلمات المرور من CSV: مشفّرة على الجهاز، وتُملأ عند فتح صفحة الدخول ----------------
            string csv = Path.Combine(dir, "passwords.csv");
            File.WriteAllText(csv, $"name,url,username,password,note\n127.0.0.1,http://127.0.0.1:{http.Port}/login.html,wael,\"s3cr,et\"\"x\",\nبلا كلمة,https://a.example.com/,u,,\n", new System.Text.UTF8Encoding(true));
            Check(PasswordVault.ImportCsv(File.ReadAllText(csv)) == 1 && PasswordVault.Count == 1, "BR-11 CSV imported: " + PasswordVault.Count);
            Check(!File.ReadAllText(PasswordVault.FileOverride!).Contains("s3cr", StringComparison.Ordinal), "BR-11 vault is encrypted");
            Check(PasswordVault.For(http.Url("other")).Count == 1 && PasswordVault.For("https://127.0.0.1/").Count == 0, "BR-11 match by scheme + host");
            bool badCsv = false;
            try { PasswordVault.ImportCsv("a,b\n1,2\n"); } catch (FormatException) { badCsv = true; }
            Check(badCsv, "BR-11 a non-password CSV is refused");

            // اكتب الرابط في خانة الصفحة الجديدة واضغط Enter
            EvalOn(ntp, $"var q=document.getElementById('ntpq'); q.value='{http.Url("login.html")}'; q.dispatchEvent(new KeyboardEvent('keydown',{{key:'Enter',bubbles:true}})); 'ok'");
            Check(Until(() => !nb.IsNewTab && nb.Title == "دخول", 20_000), "BR-10 typed address opened: " + nb.Title + " " + nb.Url);
            var core = nb.WebForTest.CoreWebView2;
            Check(Until(() => Unq(Eval(core, "document.getElementById('p').value")) == "s3cr,et\"x" && Unq(Eval(core, "document.getElementById('u').value")) == "wael", 15_000),
                $"BR-11 autofill: user={Eval(core, "document.getElementById('u').value")} filled={nb.Autofilled}");

            // ---------------- BR-12: الاستيراد من أي متصفح بشجرة المجلدات ----------------
            string local = Path.Combine(dir, "local"), roaming = Path.Combine(dir, "roaming");
            string chromeProfile = Path.Combine(local, "Google", "Chrome", "User Data", "Default");
            Directory.CreateDirectory(chromeProfile);
            File.WriteAllText(Path.Combine(chromeProfile, "Bookmarks"), """
                {"roots":{"bookmark_bar":{"type":"folder","name":"Bookmarks bar","children":[
                  {"type":"url","name":"GitHub","url":"https://github.com/"},
                  {"type":"folder","name":"برمجة","children":[{"type":"folder","name":".NET","children":[{"type":"url","name":"NuGet Gallery","url":"https://www.nuget.org/"}]}]}]},
                 "other":{"type":"folder","name":"Other","children":[]}}}
                """);
            File.WriteAllText(Path.Combine(local, "Google", "Chrome", "User Data", "Local State"), """{"profile":{"info_cache":{"Default":{"name":"الملف الشخصي 1"}}}}""");
            string ffRoot = Path.Combine(roaming, "Mozilla", "Firefox");
            string ffProf = Path.Combine(ffRoot, "Profiles", "abcd.default-release");
            Directory.CreateDirectory(ffProf);
            File.WriteAllText(Path.Combine(ffRoot, "profiles.ini"), "[General]\nStartWithLastProfile=1\n\n[Profile0]\nName=default-release\nIsRelative=1\nPath=Profiles/abcd.default-release\nDefault=1\n");
            using (var sq = DriveFsIndex.Sqlite.Open(Path.Combine(ffProf, "places.sqlite")))
            {
                sq.Exec("CREATE TABLE moz_places (id INTEGER PRIMARY KEY, url TEXT)");
                sq.Exec("CREATE TABLE moz_bookmarks (id INTEGER PRIMARY KEY, type INTEGER, fk INTEGER, parent INTEGER, position INTEGER, title TEXT, guid TEXT)");
                int pid = 0, bid = 10;
                void Root(int id, string guid) => sq.Exec($"INSERT INTO moz_bookmarks VALUES ({id},2,NULL,1,0,'','{guid}')");
                sq.Exec("INSERT INTO moz_bookmarks VALUES (1,2,NULL,0,0,'','root________')");
                Root(2, "menu________"); Root(3, "toolbar_____"); Root(4, "unfiled_____");
                int Folder(int parent, int pos, string title) { int id = ++bid; sq.Exec($"INSERT INTO moz_bookmarks VALUES ({id},2,NULL,{parent},{pos},'{title.Replace("'", "''")}','f{id}')"); return id; }
                void Url(int parent, int pos, string title, string url)
                {
                    int p = ++pid, id = ++bid;
                    sq.Exec($"INSERT INTO moz_places VALUES ({p},'{url}')");
                    sq.Exec($"INSERT INTO moz_bookmarks VALUES ({id},1,{p},{parent},{pos},'{title.Replace("'", "''")}','b{id}')");
                }
                Url(3, 0, "GitHub", "https://github.com/");
                int fDev = Folder(3, 1, "برمجة");
                int fNet = Folder(fDev, 0, ".NET");
                Url(fNet, 0, "Microsoft Learn", "https://learn.microsoft.com/");
                Url(fNet, 1, "NuGet Gallery", "https://www.nuget.org/");
                int fEf = Folder(fNet, 2, "EF Core");
                Url(fEf, 0, "EF Core Tutorial", "https://www.entityframeworktutorial.net/");
                int fWeb = Folder(fDev, 1, "الويب");
                Url(fWeb, 0, "MDN", "https://developer.mozilla.org/");
                Url(fWeb, 1, "CSS Tricks", "https://css-tricks.com/");
                int fIs = Folder(3, 2, "علوم شرعية");
                Url(fIs, 0, "المكتبة الشاملة", "https://shamela.ws/");
                Url(fIs, 1, "الدرر السنية", "https://dorar.net/");
                int fShop = Folder(3, 3, "تسوق");
                Url(fShop, 0, "Amazon", "https://amazon.eg/");
                Url(4, 0, "ملف محلي", "file:///C:/x.txt");
            }
            BrowserImport.SmokeLocal = local;
            BrowserImport.SmokeRoaming = roaming;
            var found = BrowserImport.Detect();
            Check(found.Any(s => s.Browser == "Chrome" && s.Profile == "الملف الشخصي 1" && s.Count == 2) && found.Any(s => s.Browser == "Firefox" && s.Count == 9),
                "BR-12 detected: " + string.Join(" | ", found.Select(s => $"{s.Browser}/{s.Profile}/{s.Count}")));
            var ffSrc = found.First(s => s.Browser == "Firefox");
            Check(found[0] == ffSrc, "BR-12 the biggest source first");
            var ffTree = BrowserImport.Read(ffSrc);
            var flat = BrowserImport.Flatten(ffTree, new HashSet<string>(), keepTree: true);
            Check(flat.Any(x => x.Path == "برمجة › .NET › EF Core" && x.Url.Contains("entityframework")) && flat.Any(x => x.Path == "" && x.Name == "GitHub") && !flat.Any(x => x.Url.StartsWith("file:")),
                "BR-12 Firefox tree: " + string.Join(" | ", flat.Select(x => x.Path + "/" + x.Name)));
            var flatFlat = BrowserImport.Flatten(ffTree, new HashSet<string>(), keepTree: false);
            Check(flatFlat.Any(x => x.Path == "EF Core") && !flatFlat.Any(x => x.Path.Contains('›')), "BR-12 «keep nested folders» off = one level");
            var html = BrowserImport.ReadHtml(SiteTools.ExportHtml(OrderedSiteGroups(), OrderedSites()));
            var hflat = BrowserImport.Flatten(html, new HashSet<string>(), keepTree: true);
            Check(hflat.Any(x => x.Path.EndsWith("برمجة › .NET › EF Core", StringComparison.Ordinal)) && hflat.Any(x => x.Path == "" && x.Name == "معجم المعاني"),
                "BR-12 HTML file keeps the tree: " + string.Join(" | ", hflat.Select(x => x.Path + "/" + x.Name)));

            // النافذة: شجرة بمربعات اختيار، طي «الويب» واستبعاد «تسوق»، وكلمات المرور، ثم الاستيراد
            string impErr = "", impBtn = "";
            SiteDialog.SmokeHook = d =>
            {
                try
                {
                    string E(string js) => Unq(EvalOn(d.PageForTest, js));
                    Check(Until(() => E("String(document.querySelectorAll('.tn').length)") is { Length: > 0 } n && n != "0", 8_000), "BR-12 tree rendered");
                    E("(function(){var f=[...document.querySelectorAll('.tn')]; var w=f.find(x=>x.querySelector('b')&&x.querySelector('b').textContent==='الويب'); w.querySelector('[data-a=fold]').click(); return 'ok';})()");
                    E("(function(){var f=[...document.querySelectorAll('.tn')]; var w=f.find(x=>x.querySelector('b')&&x.querySelector('b').textContent==='تسوق'); w.querySelector('[data-a=chk]').click(); return 'ok';})()");
                    E("(function(){var f=[...document.querySelectorAll('.tn')]; var w=f.find(x=>x.querySelector('b')&&x.querySelector('b').textContent==='تسوق'); w.querySelector('[data-a=fold]').click(); return 'ok';})()");
                    SmokeImportFile = csv;
                    E("document.querySelector('[data-a=pw]').click(); 'ok'");
                    Check(Until(() => E("document.querySelector('.pw .ok') ? document.querySelector('.pw .ok').textContent : ''").Contains("كلمة مرور"), 8_000), "BR-12 passwords line");
                    SmokeImportFile = null;
                    impBtn = E("document.querySelector('.dact .pri').textContent");
                    foreach (var p in Palette.All)
                    {
                        ThemeManager.Apply(p.Key);
                        Until(() => E("document.documentElement.dataset.theme") == p.Key, 5_000);
                        Pump(300);
                        SaveSmokeShot(this, "import-" + p.Key);
                        var bad = WebContrastProblems().Where(x => x.StartsWith("sites.html", StringComparison.Ordinal)).ToList();
                        if (bad.Count > 0) impErr = p.Key + ": " + string.Join("؛ ", bad.Take(8));
                    }
                    ThemeManager.Apply(oldTheme);
                    E("document.querySelector('.dact .pri').click(); 'ok'");
                    Until(() => d.DialogResult != DialogResult.None, 8_000);
                }
                catch (Exception ex) { impErr = ex.Message; }
                finally { if (!d.IsDisposed && d.DialogResult == DialogResult.None) d.DialogResult = DialogResult.Cancel; }
            };
            int sitesBefore = _library.Sites.Count;
            ImportBrowserBookmarks();
            SiteDialog.SmokeHook = null;
            Check(impErr.Length == 0, "BR-12 import dialog: " + impErr);
            Check(impBtn.Contains("8"), "BR-12 button counts the chosen sites: " + impBtn);
            var nuget = _library.Sites.FirstOrDefault(s => s.Url.Contains("nuget.org"));
            Check(LastImportCountForTest == 2 && _library.Sites.Count == sitesBefore + 2, $"BR-12 added only the new ones: {LastImportCountForTest} ({string.Join(" | ", _library.Sites.Skip(sitesBefore).Select(s => s.Name))})");
            Check(nuget != null && nuget.GroupId == dotnet.Id, "BR-12 a nested folder lands in the same nested group: " + (nuget == null ? "-" : SiteGroupPath(_library.SiteGroups.First(g => g.Id == nuget.GroupId))));
            Check(!_library.Sites.Any(s => s.Url.Contains("amazon")) && _library.Sites.Any(s => s.Url.Contains("css-tricks")), "BR-12 unchecked folder skipped, collapsed folder still imported");
            Check(_library.Sites.Count(s => s.Url.Contains("entityframework")) == 1, "BR-12 duplicates skipped");

            // ---------------- BR-17: «حدّث المفضلات من المتصفح» (ملاحظات المستخدمين 2026-12-18) ----------------
            var mem17 = _settings.SitesImports.FirstOrDefault(x => x.SourceId == ffSrc.Id);
            Check(mem17 != null && mem17.Off.Any(o => o.EndsWith("/تسوق", StringComparison.Ordinal)),
                "BR-17 import source remembered with the unchecked folder: " + string.Join(" | ", mem17?.Off ?? new()));
            Check(mem17 != null && !mem17.Urls.Any(u => u.Contains("shamela")) && mem17.Urls.Any(u => u.Contains("css-tricks")), "BR-17 only links that came from the browser are tracked");
            Pump(50);
            using (var sq = DriveFsIndex.Sqlite.Open(Path.Combine(ffProf, "places.sqlite")))
            {
                sq.Exec("INSERT INTO moz_places VALUES (900,'https://example.org/new-page')");
                sq.Exec("INSERT INTO moz_bookmarks VALUES (900,1,900,(SELECT id FROM moz_bookmarks WHERE title='الويب'),5,'صفحة جديدة','b900')");
                sq.Exec("UPDATE moz_bookmarks SET title='CSS-Tricks الجديد' WHERE fk=(SELECT id FROM moz_places WHERE url='https://css-tricks.com/')");
                sq.Exec("INSERT INTO moz_places VALUES (901,'https://amazon.eg/deals')");
                sq.Exec("INSERT INTO moz_bookmarks VALUES (901,1,901,(SELECT id FROM moz_bookmarks WHERE title='تسوق'),5,'عروض','b901')");
            }
            if (_library.Sites.FirstOrDefault(x => x.Url.Contains("shamela")) is { } sh17) sh17.Name = "اسم اختاره المستخدم";
            SmokeImportUpdateConfirm = () => true;
            UpdateImportedBookmarks(mem17!);
            var css17 = _library.Sites.FirstOrDefault(x => x.Url.Contains("css-tricks"));
            Check(LastImportUpdateForTest == (1, 1, 0), "BR-17 update: added/changed/removed = " + LastImportUpdateForTest);
            Check(_library.Sites.Any(x => x.Url.Contains("example.org/new-page")) && !_library.Sites.Any(x => x.Url.Contains("amazon")), "BR-17 new link added, unchecked folder still skipped");
            Check(css17?.Name == "CSS-Tricks الجديد", "BR-17 renamed in the browser = renamed here: " + css17?.Name);
            Check(_library.Sites.Any(x => x.Name == "اسم اختاره المستخدم"), "BR-17 a site that was not imported is never touched");
            using (var sq = DriveFsIndex.Sqlite.Open(Path.Combine(ffProf, "places.sqlite")))
                sq.Exec("DELETE FROM moz_bookmarks WHERE id=900");
            int n17 = _library.Sites.Count;
            UpdateImportedBookmarks(mem17!);
            Check(LastImportUpdateForTest == (0, 0, 1) && _library.Sites.Count == n17 - 1 && !_library.Sites.Any(x => x.Url.Contains("example.org/new-page")), "BR-17 deleted in the browser = deleted here: " + LastImportUpdateForTest);
            if (css17 != null) { css17.Favorite = true; css17.TouchInfo(); }
            using (var sq = DriveFsIndex.Sqlite.Open(Path.Combine(ffProf, "places.sqlite")))
                sq.Exec("DELETE FROM moz_bookmarks WHERE fk=(SELECT id FROM moz_places WHERE url='https://css-tricks.com/')");
            UpdateImportedBookmarks(mem17!);
            Check(_library.Sites.Any(x => x.Url.Contains("css-tricks")), "BR-17 a site you starred in «مسار» is kept");
            SmokeImportUpdateConfirm = null;

            // ---------------- BR-18: «أضف هذا الفيديو إلى دورة أو محاضرة» من قائمة ⋯ (ملاحظات المستخدمين 2026-12-18) ----------------
            Check(IsYouTubeVideoPage("https://www.youtube.com/watch?v=dQw4w9WgXcQ") && IsYouTubeVideoPage("https://youtu.be/dQw4w9WgXcQ")
                && IsYouTubeVideoPage("https://www.youtube.com/playlist?list=PL0123456789") && !IsYouTubeVideoPage("https://www.youtube.com/")
                && !IsYouTubeVideoPage("https://www.youtube.com/results?search_query=x"), "BR-18 YouTube video pages detected");
            var lec18 = _library.Courses.SelectMany(c => c.Groups).FirstOrDefault();
            if (lec18 != null)
            {
                string ytUrl = "https://www.youtube.com/watch?v=dQw4w9WgXcQ";
                var m18 = SiteToCourseMenu(ytUrl, false);
                IEnumerable<ToolStripMenuItem> All(ToolStripMenuItem it) => new[] { it }.Concat(it.DropDownItems.OfType<ToolStripMenuItem>().SelectMany(All));
                var leaf = All(m18).FirstOrDefault(x => x.DropDownItems.Count == 0 && x.Text?.Contains(lec18.Name) == true && x.Text.StartsWith("📂", StringComparison.Ordinal));
                (string Url, object? Dest)? got = null;
                SiteToCourseSeamForTest = (u, d) => got = (u, d);
                leaf?.PerformClick();
                SiteToCourseSeamForTest = null;
                Check(leaf != null && got is { } g18 && g18.Url == ytUrl && ReferenceEquals(g18.Dest, lec18), "BR-18 picking a lecture adds the video there: " + (leaf?.Text ?? "no item"));
                Check(All(m18).Any(x => x.Text?.StartsWith("📚  المكتبة", StringComparison.Ordinal) == true), "BR-18 library (new course) offered");
                m18.Dispose();
            }

            // ---------------- BR-13: لوحة الـVPN وهو متوقف (أول مرة: الشروط ظاهرة) ----------------
            Check(VpnEngine.Bundled, "BR-13 VPN engines bundled at " + VpnEngine.Dir);
            nb.Navigate(http.Url("dict.html"));
            Check(Until(() => nb.Title == "معجم المعاني الجامع", 15_000), "BR-13 site page loaded");
            _settings.SitesVpn = "off";
            _settings.SitesVpnConsent = false;
            _settings.SitesVpnCountry = "";
            // ملاحظة المستخدمين 2: زر VPN مخفي افتراضيًا (شريط المتصفح والصفحة الجديدة)
            _settings.SitesVpnButton = false;
            nb.RenderBar();
            Check(Until(() => Unq(EvalOn(nb.BarForTest, "document.querySelector('.ib.shield') && !document.querySelector('.ib.vpnb') ? 'y' : ''")) == "y", 8_000), "BR-13 VPN button hidden by default");
            Check(new AppSettings().SitesVpnButton == false, "BR-13 fresh install: VPN button off");
            _settings.SitesVpnButton = true;   // المستخدم أظهره من «إعدادات المتصفح»
            nb.RenderBar();
            bool OpenVpnPop()
            {
                ShieldPopup.Last?.Close();
                var bar = ActiveSiteTab?.View?.BarForTest;
                if (!Until(() => Unq(EvalOn(bar, "document.querySelector('.ib.vpnb') ? 'y' : ''")) == "y", 8_000)) return false;
                EvalOn(bar, "document.querySelector('.ib.vpnb').click(); 'ok'");
                return Until(() => ShieldPopup.Last is { Visible: true, Mode: "vpn" } sp && sp.PageForTest.PageReady && sp.SizedForTest, 15_000);
            }
            Check(OpenVpnPop(), "BR-13 VPN popup opened from the bar");
            var vp = ShieldPopup.Last!;
            Check(Unq(EvalOn(vp.PageForTest, "document.querySelector('[data-a=tos]') ? 'y' : ''")) == "y", "BR-13 WARP terms shown before the first use");
            foreach (var p in Palette.All)
            {
                ThemeManager.Apply(p.Key);
                Until(() => Unq(EvalOn(vp.PageForTest, "document.documentElement.dataset.theme")) == p.Key, 5_000);
                Pump(300);
                SaveSmokeShot(this, "vpn-off-" + p.Key);
                var bad = WebContrastProblems().Where(x => x.StartsWith("sites.html", StringComparison.Ordinal)).ToList();
                Check(bad.Count == 0, "BR-13 contrast in " + p.Key + ": " + string.Join("؛ ", bad.Take(8)));
            }
            ThemeManager.Apply(oldTheme);

            // ---------------- BR-14: تشغيله من اللوحة: WARP حقيقي، والمواقع تمر عبره ----------------
            EvalOn(vp.PageForTest, "document.querySelector('[data-a=toggle]').click(); 'ok'");
            Check(Until(() => VpnEngine.Current is VpnEngine.State.On or VpnEngine.State.Down, 90_000), "BR-14 engine settled: " + VpnEngine.Current);
            Console.WriteLine("SMOKE vpn: " + string.Join(" || ", VpnEngine.SmokeLog.TakeLast(12)));
            Check(VpnEngine.Current == VpnEngine.State.On && VpnEngine.Engine == "warp" && VpnEngine.Ip.Length > 0, $"BR-14 WARP on: {VpnEngine.Current} {VpnEngine.Engine} {VpnEngine.Ip} {VpnEngine.Error}");
            Check(_settings.SitesVpn == "builtin" && _settings.SitesVpnConsent, "BR-14 setting saved + consent");
            Check(Until(() => SiteShown && ActiveSiteTab?.View is { Ready: true } v14 && SiteWeb.ActiveArgs?.Contains("--proxy-server=socks5://127.0.0.1:", StringComparison.Ordinal) == true, 30_000), "BR-14 browser restarted with the VPN: " + SiteWeb.ActiveArgs);
            Pump(1500);   // التبويب يُعاد فتحه برابطه بعد إعادة التشغيل: ننتظره ثم نفتح صفحة الفحص
            var b14 = ActiveSiteTab!.View!;
            Until(() => !b14.Loading, 15_000);
            b14.Navigate(SiteVpn.TraceUrl);
            var nextTry = DateTime.UtcNow.AddSeconds(4);
            Check(Until(() => { if (DateTime.UtcNow > nextTry && !b14.Loading && !(b14.Url ?? "").Contains("cdn-cgi/trace")) { b14.Navigate(SiteVpn.TraceUrl); nextTry = DateTime.UtcNow.AddSeconds(4); } return !b14.Loading && Unq(Eval(b14.WebForTest.CoreWebView2, "document.body ? document.body.innerText : ''")).Contains("warp=on"); }, 40_000),
                "BR-14 the page itself goes through WARP: " + Eval(b14.WebForTest.CoreWebView2, "document.body ? document.body.innerText.slice(0,300) : ''"));
            Check(Until(() => Unq(EvalOn(b14.BarForTest, "document.querySelector('.ib.vpnb.on') ? 'y' : ''")) == "y", 5_000), "BR-14 VPN button green");
            b14.Navigate(http.Url("dict.html"));
            Until(() => b14.Title == "معجم المعاني الجامع", 15_000);
            Check(OpenVpnPop(), "BR-14 popup reopened");
            vp = ShieldPopup.Last!;
            Check(Until(() => Unq(EvalOn(vp.PageForTest, "document.querySelector('.vst.on') ? document.querySelector('.vst.on').textContent : ''")).Contains(VpnEngine.Ip), 5_000), "BR-14 popup shows the IP");
            foreach (var p in Palette.All)
            {
                ThemeManager.Apply(p.Key);
                Until(() => Unq(EvalOn(vp.PageForTest, "document.documentElement.dataset.theme")) == p.Key, 5_000);
                Pump(300);
                SaveSmokeShot(this, "vpn-on-" + p.Key);
            }
            ThemeManager.Apply(oldTheme);

            // ---------------- BR-15: اختيار دولة يمر عبر Tor (دون إعادة فتح المتصفح) ----------------
            string argsBefore = SiteWeb.ActiveArgs ?? "";
            EvalOn(vp.PageForTest, "document.querySelector('[data-a=country][data-k=de]').click(); 'ok'");
            Check(Until(() => VpnEngine.Country == "de" && VpnEngine.Current is VpnEngine.State.On or VpnEngine.State.Down, 150_000), "BR-15 Tor settled: " + VpnEngine.Current);
            Console.WriteLine("SMOKE vpn tor: " + string.Join(" || ", VpnEngine.SmokeLog.TakeLast(12)));
            Check(VpnEngine.Current == VpnEngine.State.On && VpnEngine.Engine == "tor" && VpnEngine.Cc == "de", $"BR-15 Tor in DE: {VpnEngine.Current} {VpnEngine.Engine} {VpnEngine.Cc} {VpnEngine.Error}");
            Check(SiteWeb.ActiveArgs == argsBefore && ActiveSiteTab?.View == b14, "BR-15 same port, the browser was not restarted");
            b14.Navigate(SiteVpn.TraceUrl);
            Check(Until(() => !b14.Loading && Unq(Eval(b14.WebForTest.CoreWebView2, "document.body ? document.body.innerText : ''")).Contains("ip="), 60_000),
                "BR-15 page through Tor: " + Eval(b14.WebForTest.CoreWebView2, "document.body ? document.body.innerText.slice(0,300) : ''"));
            ShieldPopup.Last?.Close();

            // ---------------- BR-16: إن تعذّر WARP يعمل Tor وحده، والإيقاف يرجع الاتصال المباشر ----------------
            VpnEngine.SmokeFailWarp = true;
            var t16 = SetBuiltinVpnAsync(true, "");
            Check(Until(() => t16.IsCompleted, 150_000) && VpnEngine.Current == VpnEngine.State.On && VpnEngine.Engine == "tor", $"BR-16 fallback to Tor: {VpnEngine.Current} {VpnEngine.Engine} {VpnEngine.Error}");
            VpnEngine.SmokeFailWarp = false;
            var t16b = SetBuiltinVpnAsync(false, "");
            Check(Until(() => t16b.IsCompleted, 30_000) && VpnEngine.Current == VpnEngine.State.Off && _settings.SitesVpn == "off", "BR-16 off: " + VpnEngine.Current);
            Check(Until(() => SiteShown && ActiveSiteTab?.View is { Ready: true }, 30_000) && !(SiteWeb.ActiveArgs ?? "").Contains("--proxy-server", StringComparison.Ordinal), "BR-16 direct again: " + SiteWeb.ActiveArgs);
        }
        finally
        {
            SiteDialog.SmokeHook = null;
            SmokeImportFile = null;
            SmokeImportUpdateConfirm = null;
            _settings.SitesImports.RemoveAll(x => x.SourceId.StartsWith("Firefox:", StringComparison.Ordinal) || x.SourceId.StartsWith("Chrome:", StringComparison.Ordinal));
            VpnEngine.SmokeFailWarp = false;
            VpnEngine.Stop();
            ShieldPopup.Last?.Close();
            BrowserImport.SmokeLocal = null;
            BrowserImport.SmokeRoaming = null;
            PasswordVault.Clear();
            PasswordVault.FileOverride = null;
            Dialogs.SmokeAnswer = oldAnswer;
            ThemeManager.Apply(oldTheme);
            while (_siteTabs.Count > 0) CloseSiteTab(0);
            (_settings.SitesVpn, _settings.SitesVpnCountry, _settings.SitesVpnConsent, _settings.SitesProxy) = oldVpn;
            _settings.SitesVpnButton = oldVpnButton;
            _library.Sites.Clear(); _library.Sites.AddRange(oldSites);
            _library.SiteGroups.Clear(); _library.SiteGroups.AddRange(oldGroups);
            _settings.SitesRecent.Clear(); _settings.SitesRecent.AddRange(oldRecent);
            _settings.SitesCollapsed.Clear(); _settings.SitesCollapsed.AddRange(oldCollapsed);
            _settings.SiteTabs = oldTabs;
            _settings.SitesTab = oldTab;
            _undo.Clear();
            if (SitesPanelShown) OnExplorerActivity();
            if (_split.Panel2Collapsed) ToggleSidePanel();
            if (SiteWeb.NeedsRestart(_settings)) { var r = RestartSitesBrowserAsync(); Until(() => r.IsCompleted, 10_000); }
        }
        Console.WriteLine("SMOKE browser2: ok");
    }
}
