using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// فحص «🌐 مواقعي» (ST-01..14): التزامن ومسح المحذوف، وتجهيز الروابط والاسم والأيقونة، واستيراد المفضلات وتصديرها،
/// واللوحة مكان المكتبة (فارغة ثم بمجموعات ومفضلة وبحث)، ونافذة الإضافة، وفتح الموقع تبويبًا بشريط التصفح ومنع ملفات الجهاز،
/// والقائمة والشريط الجانبي والاختصار، وصورة كل شاشة في الثيمات الأربعة وتباين نصوصها.
/// </summary>
internal sealed partial class MainForm
{
    private void RunSitesChecks()
    {
        static void Check(bool ok, string what) { if (!ok) Console.WriteLine("SOFTFAIL " + "sites: " + what); }
        static bool Until(Func<bool> c, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (c()) return true; Application.DoEvents(); Thread.Sleep(15); } return c(); }
        static void Pump(int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { Application.DoEvents(); Thread.Sleep(15); } }
        static string EvalOn(SitesWebView? v, string js)
        {
            if (v == null) return "";
            var t = v.EvalForTestAsync(js);
            return Until(() => t.IsCompleted, 8_000) && !t.IsFaulted ? t.Result : "";
        }
        string Eval(string js) => EvalOn(_sitesPanel, js);
        CourseLibrary Clone(CourseLibrary lib) => Storage.FromJson(Storage.Serialize(lib), _libraryPath, _settings.PathMappings, resolve: false);

        // ---------------- ST-01: التزامن ----------------
        {
            var a = new CourseLibrary();
            var g = new SiteGroup { Name = "برمجة", Color = "#1a8a4a" }; g.TouchInfo();
            var s = new SiteLink { Name = "Microsoft Learn", Url = "https://learn.microsoft.com/", GroupId = g.Id, Favorite = true }; s.TouchInfo();
            a.SiteGroups.Add(g); a.Sites.Add(s);
            var json = Storage.Serialize(a);
            Check(!json.Contains("\"Title\":null", StringComparison.Ordinal), "ST-01 empty display name not written");
            var b = new CourseLibrary();
            LibrarySync.Merge(b, Clone(a));
            Check(b.Sites.Count == 1 && b.SiteGroups.Count == 1 && b.Sites[0].GroupId == g.Id && b.Sites[0].Favorite, "ST-01 new site and group arrive on the other device");
            var older = Clone(a);
            Thread.Sleep(5);
            b.Sites[0].Title = "مرجع C# الرسمي"; b.Sites[0].TouchInfo();
            LibrarySync.Merge(a, Clone(b));
            Check(a.Sites[0].Title == "مرجع C# الرسمي", "ST-01 newest edit wins");
            LibrarySync.Merge(a, older);
            Check(a.Sites[0].Title == "مرجع C# الرسمي", "ST-01 an older copy does not undo the edit");
            // المحذوف لا يرجع، وحذف مجموعة يترك مواقعها «بلا مجموعة»
            var del = Clone(a);
            del.Sites.Clear();
            del.Deleted[LibrarySync.SiteKey(s)] = DateTime.UtcNow.AddSeconds(1);
            var other = Clone(a);
            LibrarySync.Merge(other, del);
            Check(other.Sites.Count == 0, "ST-01 deleted site removed on the other device");
            var delG = Clone(a);
            delG.SiteGroups.Clear();
            delG.Deleted[LibrarySync.SiteGroupKey(g)] = DateTime.UtcNow.AddSeconds(1);
            var other2 = Clone(a);
            LibrarySync.Merge(other2, delG);
            Check(other2.SiteGroups.Count == 0 && other2.Sites.Count == 1 && other2.Sites[0].GroupId == null, "ST-01 deleted group leaves its sites ungrouped");
            Check(LibrarySync.AllKeys(a).Contains(LibrarySync.SiteKey(s)) && LibrarySync.AllKeys(a).Contains(LibrarySync.SiteGroupKey(g)), "ST-01 undo keys");
        }

        // ---------------- ST-02: الروابط والاسم والأيقونة ----------------
        Check(SiteTools.Normalize("learn.microsoft.com") == "https://learn.microsoft.com/", "ST-02 bare domain → https: " + SiteTools.Normalize("learn.microsoft.com"));
        Check(SiteTools.Normalize("file:///C:/Windows/win.ini") == null && SiteTools.Normalize("javascript:alert(1)") == null && SiteTools.Normalize("كلمة") == null
              && SiteTools.Normalize("ms-settings:privacy") == null, "ST-02 only http/https");
        Check(SiteTools.SameUrl("https://www.dorar.net/", "http://dorar.net") && !SiteTools.SameUrl("https://dorar.net/a", "https://dorar.net/b"), "ST-02 same site");
        var meta = SiteTools.ParseMeta("<html><head><title>\n  الدرر السنية &amp; المزيد </title><link rel=\"icon\" href=\"img/i.png\"><link rel=\"apple-touch-icon\" href=\"/t.png\"><link rel=\"mask-icon\" href=\"/m.svg\"></head></html>", new Uri("https://dorar.net/a/b"));
        Check(meta.Title == "الدرر السنية & المزيد" && meta.Icon == "https://dorar.net/t.png", $"ST-02 title/icon: {meta.Title} {meta.Icon}");
        Check(SiteTools.ParseMeta("<p>x</p>", new Uri("https://a.example.com/x")).Icon == "https://a.example.com/favicon.ico", "ST-02 default favicon");
        Check(SiteLetter("مرجع C# الرسمي", "learn.microsoft.com") == "L" && SiteLetter("المكتبة الشاملة", "shamela.ws") == "م" && SiteLetter("موقع الدرر السنية", "dorar.net") == "د",
            "ST-02 letters: " + SiteLetter("مرجع C# الرسمي", "learn.microsoft.com") + SiteLetter("المكتبة الشاملة", "shamela.ws") + SiteLetter("موقع الدرر السنية", "dorar.net"));

        // ---------------- ST-03: استيراد المفضلات وتصديرها ----------------
        string dir = Path.Combine(Path.GetTempPath(), "masar-sites-check");
        Directory.CreateDirectory(dir);
        string bmFile = Path.Combine(dir, "Bookmarks");
        File.WriteAllText(bmFile, """
            {"roots":{"bookmark_bar":{"type":"folder","name":"شريط المفضلات","children":[
              {"type":"url","name":"المكتبة الشاملة","url":"https://shamela.ws/"},
              {"type":"folder","name":"برمجة","children":[{"type":"url","name":"Stack Overflow","url":"https://stackoverflow.com/"},{"type":"url","name":"ملف","url":"file:///C:/x.txt"}]}]},
             "other":{"type":"folder","name":"مفضلات أخرى","children":[{"type":"url","name":"Stack Overflow","url":"https://stackoverflow.com"}]}}}
            """);
        var read = SiteTools.ReadBrowserBookmarks("Edge", bmFile);
        Check(read.Count == 3 && read.Any(x => x.Folder == "" && x.Name == "المكتبة الشاملة") && read.Any(x => x.Folder == "برمجة" && x.Url.Contains("stackoverflow")),
            "ST-03 read bookmarks: " + string.Join(" | ", read.Select(x => x.Folder + "/" + x.Name)));

        var oldSites = _library.Sites.ToList();
        var oldGroups = _library.SiteGroups.ToList();
        var oldRecent = _settings.SitesRecent.ToList();
        var oldCollapsed = _settings.SitesCollapsed.ToList();
        var oldTabs = _settings.SiteTabs.ToList();
        string oldTab = _settings.SitesTab;
        string oldTheme = ThemeManager.Choice;
        bool? oldAnswer = Dialogs.SmokeAnswer;
        var oldInput = Dialogs.SmokeInput;
        using var http = new TestHttpServer();
        _library.Sites.Clear();
        _library.SiteGroups.Clear();
        _settings.SitesRecent.Clear();
        _settings.SitesCollapsed.Clear();
        _settings.SitesTab = "";
        try
        {
            // ST-04: تثبيت جديد: «مواقع» في الشريط الجانبي تُظهر «مواقعي» فارغة مكان المكتبة، مع الإضافة والاستيراد
            Check(_activitySites.Caption == "مواقع" || _railCaptions.GetValueOrDefault(_activitySites) == "مواقع", "ST-04 rail button «مواقع»");
            if (_split.Panel2Collapsed) ToggleSidePanel();
            ShowSitesPanel();   // ما يفعله زر «مواقع» في الشريط الجانبي
            Check(Until(() => _sitesPanel is { PageReady: true }, 25_000), "ST-04 the page never got ready" + (_sitesPanel?.Failed == true ? " (WebView2 failed)" : ""));
            Check(SitesPanelShown && !_sidePanel.Visible && _activitySites.Active && !_activityExplorer.Active, "ST-04 sites take the library's place");
            Check(Until(() => Eval("document.querySelector('.empty h3') ? document.querySelector('.empty h3').textContent : ''") == "مكتبة مواقعك فارغة", 5_000), "ST-04 empty state");
            Check(Eval("String(document.querySelectorAll('.empty [data-a=add], .empty [data-a=import]').length)") == "2", "ST-04 add + import buttons");
            foreach (var p in Palette.All.Where(p => p.Key is "light" or "dark"))
            {
                ThemeManager.Apply(p.Key);
                Check(Until(() => Eval("document.documentElement.dataset.theme") == p.Key, 5_000), "ST-04 theme " + p.Key);
                Pump(300);
                SaveSmokeShot(this, "sites-empty-" + p.Key);
            }
            ThemeManager.Apply(oldTheme);

            // ST-05: الاستيراد من ملف المفضلات: المجلد مجموعة، والمكرر مرة واحدة، وملفات الجهاز لا
            Dialogs.SmokeAnswer = true;
            var bmTree = BrowserImport.ReadChromium(bmFile);
            var empty = new HashSet<string>();
            ImportFlat(BrowserImport.Flatten(bmTree, empty, keepTree: true), skipDup: true);
            Check(_library.Sites.Count == 2 && _library.SiteGroups.Count == 1 && _library.SiteGroups[0].Name == "برمجة"
                  && _library.Sites.Single(x => x.Url.Contains("stackoverflow")).GroupId == _library.SiteGroups[0].Id,
                "ST-05 import: " + string.Join(" | ", _library.Sites.Select(x => x.Name + "@" + x.GroupId)));
            Check(ImportFlat(BrowserImport.Flatten(bmTree, empty, keepTree: true), skipDup: true) == 0 && _library.Sites.Count == 2, "ST-05 importing twice adds nothing");
            UndoLast();
            Check(_library.Sites.Count == 0 && _library.SiteGroups.Count == 0, "ST-05 undo import: " + _library.Sites.Count);
            _undo.Clear();

            // ST-06: بيانات مثل التصميم المعتمد: مجموعات ملونة، ومفضلة، وبحث
            SiteGroup G(string n, string c) { var g = new SiteGroup { Name = n, Color = c, Order = (_library.SiteGroups.Count + 1) * 10 }; g.TouchInfo(); _library.SiteGroups.Add(g); return g; }
            SiteLink Add(string name, string url, SiteGroup? g, bool fav, string? title = null)
            {
                var s = new SiteLink { Name = name, Title = title, Url = url, GroupId = g?.Id, Favorite = fav };
                s.TouchInfo();
                _library.Sites.Add(s);
                return s;
            }
            var prog = G("برمجة", "#2f7de1");
            var shar = G("علوم شرعية", "#1a8a4a");
            var lang = G("لغة عربية", "#8a52c8");
            var ms = Add("Microsoft Learn", "https://learn.microsoft.com/dotnet/csharp/", prog, true, "مرجع C# الرسمي");
            Add("Stack Overflow", "https://stackoverflow.com/", prog, true, "أسئلة البرمجة");
            Add("GitHub", "https://github.com/", prog, false);
            Add("W3Schools", "https://www.w3schools.com/", prog, false);
            Add("المكتبة الشاملة", "https://shamela.ws/", shar, true);
            Add("الدرر السنية", "https://dorar.net/", shar, true);
            Add("موقع إسلام ويب", "https://www.islamweb.net/", shar, false);
            Add("معجم المعاني", "https://www.almaany.com/", lang, false);
            Add("الباحث العربي", "https://baheth.ksaa.gov.sa/", lang, false);
            Add("مجمع اللغة العربية", "https://www.arabicacademy.gov.eg/", lang, false);
            Add("ويكيبيديا", "https://ar.wikipedia.org/", null, false);
            Add("ترجمة Google", "https://translate.google.com/", null, false);
            _settings.SitesTab = "all";
            RenderSitesPanel(reset: true);
            Check(Until(() => Eval("String(document.querySelectorAll('.card').length)") == "12", 5_000), "ST-06 all sites: " + Eval("String(document.querySelectorAll('.card').length)"));
            Check(Eval("String(document.querySelectorAll('.grp').length)") == "4", "ST-06 groups + «بلا مجموعة»: " + Eval("String(document.querySelectorAll('.grp').length)"));
            // الاسم الظاهر هو ما يُرى، والرابط لا يظهر إلا اسم النطاق
            string first = Eval("document.querySelector('.card .n').textContent + '|' + document.querySelector('.card .s').textContent");
            Check(first == "مرجع C# الرسمي|learn.microsoft.com", "ST-06 card shows display name + domain only: " + first);
            // ضغطة واحدة؛ وإن سبقها عرضٌ متأخر من «مسار» بالتبويب القديم تُعاد (مثل مستخدم يضغط مرة ثانية)
            Eval("document.querySelector('[data-tab=fav]').click(); 'ok'");
            Check(Until(() => { if (_settings.SitesTab != "fav") { Pump(400); if (_settings.SitesTab != "fav") Eval("document.querySelector('[data-tab=fav]').click(); 'ok'"); } return _settings.SitesTab == "fav" && Eval("String(document.querySelectorAll('.card').length)") == "4"; }, 8_000), "ST-06 favorites tab: " + Eval("String(document.querySelectorAll('.card').length)"));
            Eval("var q=document.getElementById('q'); q.value='الدرر'; q.dispatchEvent(new Event('input',{bubbles:true})); 'ok'");
            Check(Until(() => Eval("String(document.querySelectorAll('.card').length)") == "1", 3_000), "ST-06 search");
            Eval("var q=document.getElementById('q'); q.value=''; q.dispatchEvent(new Event('input',{bubbles:true})); 'ok'");

            // ST-07: النجمة تُضيف إلى المفضلة وتزيل، والتراجع يرجعها
            _settings.SitesTab = "all";
            RenderSitesPanel(reset: true);
            Until(() => Eval("String(document.querySelectorAll('.card').length)") == "12", 3_000);
            var gh = _library.Sites.Single(x => x.Name == "GitHub");
            Eval($"document.querySelector('.card[data-k=\"{gh.Id}\"] .st').click(); 'ok'");
            Check(Until(() => gh.Favorite, 3_000), "ST-07 star adds to favorites");
            UndoLast();
            Check(!_library.Sites.Single(x => x.Name == "GitHub").Favorite, "ST-07 undo favorite");
            gh = _library.Sites.Single(x => x.Name == "GitHub");
            // طيّ مجموعة يُحفظ
            Eval($"document.querySelector('.grp[data-g=\"{lang.Id}\"]').click(); 'ok'");
            Check(Until(() => _settings.SitesCollapsed.Contains(lang.Id), 3_000), "ST-07 fold group remembered");
            Eval($"document.querySelector('.grp[data-g=\"{lang.Id}\"]').click(); 'ok'");
            Until(() => !_settings.SitesCollapsed.Contains(lang.Id), 3_000);
            // النقل إلى مجموعة بالقائمة، والسحب قبل موقع آخر
            var wiki = _library.Sites.Single(x => x.Name == "ويكيبيديا");
            OnSitesPanelMessage($"{{\"t\":\"moveto\",\"k\":\"{wiki.Id}\",\"g\":\"{lang.Id}\"}}");
            Check(wiki.GroupId == lang.Id, "ST-07 move to group");
            OnSitesPanelMessage($"{{\"t\":\"move\",\"k\":\"{gh.Id}\",\"to\":\"{ms.Id}\"}}");
            Check(OrderedSites().First(x => x.GroupId == prog.Id) == gh, "ST-07 drag before another site");
            UndoLast(); UndoLast();
            Check(_library.Sites.Single(x => x.Name == "ويكيبيديا").GroupId == null, "ST-07 undo move");

            // ST-08: نافذة الإضافة: الرابط ← الاسم والأيقونة تلقائيًا، والاسم الظاهر، ومجموعة جديدة بالاسم، والمكرر يُرفض
            http.Serve("page.html", WriteSitePage(dir), "text/html; charset=utf-8");
            http.Serve("two.html", WriteSitePage(dir, "two.html", "الصفحة الثانية"), "text/html; charset=utf-8");
            string pageUrl = http.Url("page.html");
            SiteTools.SmokeMeta = u => new SiteTools.Meta(u.Contains("127.0.0.1") ? "صفحة الفحص" : null, null);
            string dlgShot = "", dlgErr = "", dlgName = "";
            SiteDialog.SmokeHook = d =>
            {
                try
                {
                    string E(string js) => EvalOn(d.PageForTest, js);
                    Until(() => E("document.getElementById('url') ? 'y' : ''") == "y", 5_000);
                    E($"var u=document.getElementById('url'); u.value='{ms.Url}'; u.dispatchEvent(new Event('input',{{bubbles:true}})); 'ok'");
                    E("document.querySelector('[data-a=save]').click(); 'ok'");
                    Until(() => E("document.getElementById('meta').textContent").Contains("محفوظ من قبل"), 5_000);
                    dlgErr = E("document.getElementById('meta').textContent");
                    E($"var u=document.getElementById('url'); u.value='{pageUrl}'; u.dispatchEvent(new Event('input',{{bubbles:true}})); 'ok'");
                    Until(() => E("document.getElementById('name').value") == "صفحة الفحص", 6_000);
                    dlgName = E("document.getElementById('name').value");
                    E("var t=document.getElementById('title'); t.value='مرجع الفحص'; t.dispatchEvent(new Event('input',{bubbles:true}));"
                      + "var g=document.getElementById('group'); g.value='مراجع'; g.dispatchEvent(new Event('input',{bubbles:true})); document.body.click(); 'ok'");
                    Pump(300);
                    foreach (var p in Palette.All)
                    {
                        ThemeManager.Apply(p.Key);
                        Until(() => E("document.documentElement.dataset.theme") == p.Key, 5_000);
                        Pump(250);
                        SaveSmokeShot(this, "sites-add-" + p.Key);
                    }
                    ThemeManager.Apply(oldTheme);
                    Pump(200);
                    dlgShot = "ok";
                    E("document.querySelector('[data-a=save]').click(); 'ok'");
                    Until(() => d.DialogResult != DialogResult.None, 5_000);
                }
                finally { if (!d.IsDisposed && d.DialogResult == DialogResult.None) d.DialogResult = DialogResult.Cancel; }
            };
            AddSiteDialog();
            SiteDialog.SmokeHook = null;
            Check(dlgErr.Contains("محفوظ من قبل"), "ST-08 duplicate refused: " + dlgErr);
            Check(dlgName == "صفحة الفحص" && dlgShot == "ok", "ST-08 name fetched automatically: " + dlgName);
            var added = _library.Sites.FirstOrDefault(x => SiteTools.SameUrl(x.Url, pageUrl));
            var refs = _library.SiteGroups.FirstOrDefault(x => x.Name == "مراجع");
            Check(added != null && added.Name == "صفحة الفحص" && added.Title == "مرجع الفحص" && added.DisplayName == "مرجع الفحص" && refs != null && added.GroupId == refs.Id && added.Favorite,
                $"ST-08 saved: {added?.Name} / {added?.Title} / {added?.GroupId}");
            Check(refs!.Color != prog.Color && refs.Color != shar.Color && refs.Color != lang.Color, "ST-08 new group gets a new color");

            // ST-09: ضغطة على موقع تفتحه تبويبًا داخل «مسار» بشريط التصفح، والموقع المفتوح مميّز في اللوحة
            Eval($"document.querySelector('.card[data-k=\"{added.Id}\"]').click(); 'ok'");
            Check(Until(() => SiteShown && ActiveSiteTab?.View is { Ready: true } b && b.Title == "صفحة الفحص", 20_000), $"ST-09 site opened in a tab ({SiteShown}, {ActiveSiteTab?.View?.Title})");
            var browser = ActiveSiteTab!.View!;
            Check(Until(() => browser.BarForTest.PageReady, 10_000), "ST-09 browser bar ready");
            Check(_tabStrip!.SiteItems.Count == 1 && _tabStrip.SiteItems[0].Active && _tabStrip.SiteItems[0].Title.Contains("مرجع الفحص"), "ST-09 tab in the strip: " + string.Join(" | ", _tabStrip.SiteItems.Select(x => x.Title)));
            Check(Until(() => EvalOn(browser.BarForTest, "document.querySelector('.addr .nm') ? document.querySelector('.addr .nm').textContent : ''").Contains("في مواقعي"), 5_000), "ST-09 bar shows «في مواقعي»");
            Check(Until(() => Eval("document.querySelector('.card.on') ? document.querySelector('.card.on').dataset.k : ''") == added.Id, 5_000), "ST-09 open site marked in the panel");
            Check(_settings.SitesRecent.FirstOrDefault() == added.Id && _settings.SiteTabs.Count == 1, "ST-09 recent + tabs remembered");
            Check(!ControlChromeVisible, "ST-09 player controls hidden under the site");

            // ST-10: ملفات الجهاز والبرامج لا تُفتح من داخل موقع، والنافذة الجديدة تصير تبويبًا
            var core = browser.WebForTest.CoreWebView2;
            core.Navigate("file:///C:/Windows/win.ini");
            Pump(800);
            Check(!(core.Source ?? "").StartsWith("file:", StringComparison.OrdinalIgnoreCase), "ST-10 file: blocked: " + core.Source);
            _ = core.ExecuteScriptAsync("document.getElementById('nw').click()");
            Check(Until(() => _siteTabs.Count == 2 && SiteShown && ActiveSiteTab?.View is { Title: "الصفحة الثانية" }, 15_000), "ST-10 new window → new tab: " + _siteTabs.Count);
            Check(Until(() => _siteTabs[0].View is { } v0 && !v0.Visible, 2_000), "ST-10 previous tab hidden");

            // ST-11: Ctrl+W يغلق تبويب الموقع الظاهر، فيظهر المجاور
            Check(HandleSiteKeys(Keys.Control | Keys.W), "ST-11 Ctrl+W handled");
            Check(Until(() => _siteTabs.Count == 1 && SiteShown, 5_000), "ST-11 neighbour tab shown after Ctrl+W");

            // ST-12: الصورة في الثيمات الأربعة كما في التصميم: اللوحة والموقع المفتوح، وقائمة الزر الأيمن، والتباين
            _settings.SitesTab = "fav";
            RenderSitesPanel(reset: true);
            foreach (var p in Palette.All)
            {
                ThemeManager.Apply(p.Key);
                Check(Until(() => Eval("document.documentElement.dataset.theme") == p.Key, 5_000), "ST-12 theme on the page: " + p.Key);
                Pump(400);
                SaveSmokeShot(this, "sites-main-" + p.Key);
                var bad = WebContrastProblems().Where(x => x.StartsWith("sites.html", StringComparison.Ordinal)).ToList();
                Check(bad.Count == 0, "ST-12 contrast in " + p.Key + ": " + string.Join("؛ ", bad.Take(8)));
                Eval($"(function(){{var c=document.querySelector('.card[data-k=\"{ms.Id}\"]').getBoundingClientRect(); openMenu('{ms.Id}', c.right - 40, c.bottom - 6); return 'ok';}})()");
                Pump(250);
                SaveSmokeShot(this, "sites-ctx-" + p.Key);
                var badMenu = WebContrastProblems().Where(x => x.StartsWith("sites.html", StringComparison.Ordinal)).ToList();
                Check(badMenu.Count == 0, "ST-12 menu contrast in " + p.Key + ": " + string.Join("؛ ", badMenu.Take(8)));
                Eval("closeMenu(); 'ok'");
            }
            ThemeManager.Apply(oldTheme);

            // ST-13: القائمة «المواقع» وزرها، والاختصار، و«المكتبة» ترجع المكتبة
            BuildSitesMenu(_sitesMenu);
            var items = _sitesMenu.DropDownItems.OfType<ToolStripMenuItem>().Select(i => i.Text ?? "").ToList();
            Check(items.Contains("مكتبة مواقعي") && items.Contains("أضف موقعًا…") && items.Contains("مرجع الفحص") && items.Contains("استورد مفضلاتك من أي متصفح…") && items.Contains("صدّر مواقعي إلى ملف…"),
                "ST-13 menu items: " + string.Join(" | ", items));
            Check(_sitesMenu.DropDownItems.OfType<ToolStripMenuItem>().First().ShortcutKeyDisplayString == "Ctrl+Shift+W", "ST-13 shortcut shown");
            Check(_sitesQuick.Available && _sitesQuick.Text!.Contains("مواقعي"), "ST-13 quick button «🌐 مواقعي»");
            OnExplorerActivity();   // زر «المكتبة»
            Check(Until(() => !SitesPanelShown && _sidePanel.Visible && _activityExplorer.Active && !_activitySites.Active, 3_000), "ST-13 «المكتبة» brings the library back");
            Check(HandleSiteKeys(Keys.Control | Keys.Shift | Keys.W) && SitesPanelShown, "ST-13 Ctrl+Shift+W opens «مواقعي»");
            Check(SitesF6() && !SitesPanelShown, "ST-13 F6 hides «مواقعي»");
            if (_split.Panel2Collapsed) ToggleSidePanel();

            // ST-14: التصدير ملف مفضلات يستورده أي متصفح، والحذف يُسجَّل للتزامن، وإغلاق آخر تبويب يرجع إلى الرئيسية
            string html = SiteTools.ExportHtml(OrderedSiteGroups(), OrderedSites());
            Check(html.StartsWith("<!DOCTYPE NETSCAPE-Bookmark-file-1>", StringComparison.Ordinal) && html.Contains("HREF=\"https://dorar.net/\"") && html.Contains(">علوم شرعية<"), "ST-14 export");
            var dorar = _library.Sites.Single(x => x.Url == "https://dorar.net/");
            DeleteSite(dorar);
            Check(!_library.Sites.Contains(dorar) && _deletedKeys.Contains(LibrarySync.SiteKey(dorar)), "ST-14 delete leaves a tombstone");
            CloseSiteTab(0);
            Check(_siteTabs.Count == 0 && !SiteShown && _settings.SiteTabs.Count == 0, "ST-14 last tab closed");
        }
        finally
        {
            SiteDialog.SmokeHook = null;
            SiteTools.SmokeMeta = null;
            SiteTools.SmokeBookmarkFile = null;
            Dialogs.SmokeAnswer = oldAnswer;
            Dialogs.SmokeInput = oldInput;
            ThemeManager.Apply(oldTheme);
            while (_siteTabs.Count > 0) CloseSiteTab(0);
            CloseSitesPanel();
            foreach (var s in _library.Sites) _deletedKeys.Remove(LibrarySync.SiteKey(s));
            foreach (var g in _library.SiteGroups) _deletedKeys.Remove(LibrarySync.SiteGroupKey(g));
            _deletedKeys.RemoveWhere(k => k.StartsWith("st:", StringComparison.Ordinal) || k.StartsWith("sg:", StringComparison.Ordinal));
            _library.Sites.Clear(); _library.Sites.AddRange(oldSites);
            _library.SiteGroups.Clear(); _library.SiteGroups.AddRange(oldGroups);
            _settings.SitesRecent.Clear(); _settings.SitesRecent.AddRange(oldRecent);
            _settings.SitesCollapsed.Clear(); _settings.SitesCollapsed.AddRange(oldCollapsed);
            _settings.SiteTabs = oldTabs;
            _settings.SitesTab = oldTab;
            _undo.Clear();
            if (_split.Panel2Collapsed) ToggleSidePanel();
        }
        Console.WriteLine("SMOKE sites: ok");
    }

    private static string WriteSitePage(string dir, string name = "page.html", string title = "صفحة الفحص")
    {
        string f = Path.Combine(dir, name);
        File.WriteAllText(f, $$"""
            <!DOCTYPE html><html lang="ar" dir="rtl"><head><meta charset="utf-8"><title>{{title}}</title>
            <style>body{font:16px Tahoma;margin:40px;background:#fff;color:#222} h1{color:#2b6fd6}</style></head>
            <body><h1>{{title}}</h1><p>صفحة محلية لفحص «مواقعي»: تُفتح داخل «مسار» بشريط التصفح.</p>
            <a id="nw" href="two.html" target="_blank">افتح في نافذة جديدة</a></body></html>
            """, new System.Text.UTF8Encoding(false));
        return f;
    }
}
