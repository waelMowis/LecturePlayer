using System.Text.Json;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// «🌐 مواقعي» (طلب المستخدم 2026-12-16): مكتبة روابط مواقع في مجموعات (موضوعات) مع مفضلة، تتزامن مع المكتبة.
/// اللوحة (UI/Web/sites.html) تأخذ مكان المكتبة مثل قائمة القنوات، والموقع يُفتح تبويبًا داخل «مسار» بشريط تصفح،
/// أو في نافذة مستقلة، أو في متصفح الجهاز. المستخدم يرى الاسم الظاهر فقط، والرابط يبقى رابطًا.
/// </summary>
internal sealed partial class MainForm
{
    private SitesWebView? _sitesPanel;
    private ToolStripMenuItem _sitesMenu = null!, _sitesQuick = null!;
    private bool _sitesPanelOpen;
    /// <summary>فتحت «مواقعي» اللوحة الجانبية وهي مطوية: تُطوى ثانية عند الإغلاق.</summary>
    private bool _sitesExpanded;
    private string? _sitesToast;

    internal bool SitesPanelShown => _sitesPanelOpen && _sitesPanel is { Visible: true } && !_split.Panel2Collapsed;
    internal SitesWebView? SitesPanelForTest => _sitesPanel;

    private const int MaxSiteTabs = 10;
    private const int MaxSitesRecent = 12;

    // =====================================================================
    //  اللوحة: مكان المكتبة
    // =====================================================================

    /// <summary>«مواقع» في الشريط الجانبي، وCtrl+Shift+W، والقائمة: تظهر «مواقعي» مكان المكتبة (ومرة ثانية ترجع المكتبة).</summary>
    internal void ShowSitesPanel()
    {
        if (_fullscreen) return;
        if (SitesPanelShown) { CloseSitesPanel(); return; }
        _sitesPanelOpen = true;
        if (_split.Panel2Collapsed)
        {
            _sitesExpanded = true;
            _split.Panel2Collapsed = false;
            ApplySidePanelWidth();
        }
        EnsureSitesPanel();
        if (_livePanel != null) _livePanel.Visible = false;
        _sitesPanel!.Visible = true;
        _sitesPanel.BringToFront();
        _sidePanel.Visible = false;
        if (_settings.SitesTab.Length == 0) _settings.SitesTab = _library.Sites.Any(s => s.Favorite) ? "fav" : "all";
        RenderSitesPanel(reset: true);
        UpdateActivityIndicators();
        _sitesPanel.FocusPage();
    }

    /// <summary>ترجع المكتبة (أو قائمة القنوات أثناء البث). <paramref name="collapse"/>: «إخفاء ›» تطوي اللوحة كلها.</summary>
    internal void CloseSitesPanel(bool collapse = false)
    {
        if (!_sitesPanelOpen) return;
        _sitesPanelOpen = false;
        if (_sitesPanel != null) _sitesPanel.Visible = false;
        _sidePanel.Visible = true;
        SyncLivePanel();
        bool fold = collapse || (_sitesExpanded && !_settings.SidePanelVisible && !LivePanelShown);
        _sitesExpanded = false;
        if (fold && !_split.Panel2Collapsed) { _split.Panel2Collapsed = true; FixSplitPanelSize(); }
        UpdateActivityIndicators();
    }

    private void EnsureSitesPanel()
    {
        if (_sitesPanel != null) return;
        _sitesPanel = new SitesWebView("panel") { Dock = DockStyle.Fill, Visible = false };
        _sitesPanel.MessageReceived += msg => Ui(() => OnSitesPanelMessage(msg));
        _split.Panel2.Controls.Add(_sitesPanel);
        _ = _sitesPanel.EnsureAsync();
    }

    /// <summary>F6 و«المكتبة» و«إخفاء ›»: true = كانت «مواقعي» ظاهرة وأُغلقت.</summary>
    private bool SitesF6()
    {
        if (!SitesPanelShown) return false;
        CloseSitesPanel(collapse: true);
        return true;
    }

    /// <summary>المواقع بترتيبها: ترتيب السحب داخل كل مجموعة، ثم ترتيب الإضافة.</summary>
    private List<SiteLink> OrderedSites() =>
        _library.Sites.Select((s, i) => (s, i)).OrderBy(x => x.s.Order == 0 ? int.MaxValue / 2 + x.i : x.s.Order).ThenBy(x => x.i).Select(x => x.s).ToList();

    /// <summary>المجموعات بترتيب الشجرة: كل مجموعة ثم ما بداخلها (بترتيبها)، ثم التالية.</summary>
    private List<SiteGroup> OrderedSiteGroups()
    {
        var flat = _library.SiteGroups.Select((g, i) => (g, i)).OrderBy(x => x.g.Order).ThenBy(x => x.i).Select(x => x.g).ToList();
        var ids = flat.Select(g => g.Id).ToHashSet();
        string? P(SiteGroup g) => g.ParentId != null && ids.Contains(g.ParentId) && g.ParentId != g.Id ? g.ParentId : null;
        var outList = new List<SiteGroup>();
        var seen = new HashSet<string>();
        void Walk(string? parent)
        {
            foreach (var g in flat.Where(g => P(g) == parent))
                if (seen.Add(g.Id)) { outList.Add(g); Walk(g.Id); }
        }
        Walk(null);
        outList.AddRange(flat.Where(g => seen.Add(g.Id)));   // حلقة بالخطأ (أ داخل ب داخل أ): تظهر في الأعلى
        return outList;
    }

    private void RenderSitesPanel(bool reset = false)
    {
        if (_sitesPanel is not { Visible: true } p) return;
        var groups = OrderedSiteGroups();
        var ids = groups.Select(g => g.Id).ToHashSet();
        string? cur = ActiveSiteTab is { } at ? SiteOfTab(at)?.Id : null;
        var state = new
        {
            tab = _settings.SitesTab is "fav" or "recent" or "all" ? _settings.SitesTab : "all",
            cur,
            groups = groups.Select(g => new { id = g.Id, n = g.Name, c = g.Color, p = SiteGroupParent(g) }),
            sites = OrderedSites().Select(x => new
            {
                k = x.Id,
                n = x.DisplayName,
                s = SiteTools.HostOf(x.Url),
                u = SiteTools.HostOf(x.Url),
                logo = SiteLogoSrc(x),
                fav = x.Favorite,
                g = x.GroupId != null && ids.Contains(x.GroupId) ? x.GroupId : null
            }),
            recent = _settings.SitesRecent.Where(id => _library.Sites.Any(s => s.Id == id)).ToList(),
            collapsed = _settings.SitesCollapsed,
            toast = _sitesToast ?? "",
            reset
        };
        _sitesToast = null;
        p.Render(state, force: reset);
    }

    /// <summary>أيقونة الموقع للصفحة: الملف المحفوظ (مسار نسبي من صفحة «مواقعي»)، وإلا الرابط ويُحفظ في الخلفية.</summary>
    private string? SiteLogoSrc(SiteLink x)
    {
        string? icon = x.Icon;
        if (!LiveLogos.IsWebUrl(icon)) return null;
        if (LiveLogos.Cached(icon) is { } file) return "../live/logos/" + Path.GetFileName(file);
        LiveLogos.Fetch(icon!, () => Ui(() => { RenderSitesPanel(); RefreshTabStrip(); }));
        return icon;
    }

    /// <summary>صورة الأيقونة لتبويب الموقع (محفوظة على الجهاز)، أو null فيُرسم حرف ملوّن.</summary>
    private readonly Dictionary<string, Image?> _siteIconImages = new();

    private Image? SiteIconImage(string? iconUrl)
    {
        if (!LiveLogos.IsWebUrl(iconUrl)) return null;
        if (_siteIconImages.TryGetValue(iconUrl!, out var img)) return img;
        string? file = LiveLogos.Cached(iconUrl);
        if (file == null) { LiveLogos.Fetch(iconUrl!, () => Ui(RefreshTabStrip)); return null; }
        try
        {
            string ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext == ".ico") { using var ico = new Icon(file, 32, 32); img = ico.ToBitmap(); }
            else if (ext is ".png" or ".jpg" or ".gif")
            {
                using var fs = File.OpenRead(file);
                using var src = Image.FromStream(fs);
                img = new Bitmap(src, 32, 32);
            }
        }
        catch (Exception ex) { Log.Info("site icon: " + ex.Message); img = null; }
        return _siteIconImages[iconUrl!] = img;
    }

    private static readonly string[] LetterColors = { "#2b6fd6", "#178244", "#b45f14", "#7a4a1c", "#1f7a5c", "#8a52c8", "#c0306b", "#0f7f86", "#444c56", "#94650f" };

    /// <summary>لون حرف الموقع: نفس حساب الصفحة (colorOf) فيتطابق التبويب والبطاقة.</summary>
    internal static Color SiteLetterColor(string key)
    {
        int h = 0;
        foreach (char c in key) h = unchecked(h * 31 + c);
        return ColorTranslator.FromHtml(LetterColors[Math.Abs(h % LetterColors.Length)]);
    }

    /// <summary>حرف الموقع: نفس حساب الصفحة (letterOf).</summary>
    internal static string SiteLetter(string name, string host)
    {
        host = host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;
        if (name.Any(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z') && host.Length > 0 && char.IsAsciiLetterOrDigit(host[0]))
            return char.ToUpperInvariant(host[0]).ToString();
        var words = System.Text.RegularExpressions.Regex.Split(name ?? "", @"[^\p{L}\p{N}]+").Where(w => w.Length > 0).ToList();
        string w = words.FirstOrDefault(x => x.ToLowerInvariant() is not ("موقع" or "منصة" or "the" or "www")) ?? words.FirstOrDefault() ?? "";
        if (w.Length > 3 && w.StartsWith("ال", StringComparison.Ordinal)) w = w[2..];
        if (w.Length == 0) return "•";
        char ch = w[0] is 'أ' or 'إ' or 'آ' ? 'ا' : w[0];
        return char.ToUpperInvariant(ch).ToString();
    }

    // =====================================================================
    //  أوامر اللوحة
    // =====================================================================

    private void OnSitesPanelMessage(string msg)
    {
        JsonElement m;
        try { m = JsonDocument.Parse(msg).RootElement; } catch { return; }
        string S(string n) => m.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        SiteLink? Site() => _library.Sites.FirstOrDefault(s => s.Id == S("k"));
        switch (S("t"))
        {
            case "ready": RenderSitesPanel(reset: true); break;
            case "tab": _settings.SitesTab = S("v") is "fav" or "recent" ? S("v") : "all"; break;
            case "open": if (Site() is { } o) OpenSite(o); break;
            case "window": if (Site() is { } w) OpenSiteWindow(w.Url, w.DisplayName); break;
            case "browser": if (Site() is { } b) OpenInDeviceBrowser(b.Url); break;
            case "copy": if (Site() is { } c) CopySiteLink(c.Url); break;
            case "fav": if (Site() is { } f) ToggleSiteFavorite(f); break;
            case "edit": if (Site() is { } e) EditSite(e); break;
            case "del": if (Site() is { } d) DeleteSite(d); break;
            case "moveto": if (Site() is { } mv) MoveSiteToGroup(mv, S("g")); break;
            case "move":
                if (Site() is { } dragged)
                {
                    if (m.TryGetProperty("to", out _)) MoveSite(dragged, _library.Sites.FirstOrDefault(s => s.Id == S("to")), null);
                    else MoveSite(dragged, null, S("g"));
                }
                break;
            case "fold":
                {
                    string g = S("g").Length == 0 ? "-" : S("g");
                    if (!_settings.SitesCollapsed.Remove(g)) _settings.SitesCollapsed.Add(g);
                    break;
                }
            case "add": AddSiteDialog(); break;
            case "import": ImportBrowserBookmarks(); break;
            case "groups": ShowSiteGroupsMenu(Cursor.Position); break;
            case "gmenu": ShowSiteGroupMenu(S("g"), Cursor.Position); break;
            case "library":
                CloseSitesPanel();
                if (LivePanelShown) { _libraryPeek = true; SyncLivePanel(); }
                else if (_split.Panel2Collapsed) ToggleSidePanel();
                break;
            case "hide": CloseSitesPanel(collapse: true); break;
        }
    }

    private void SitesChanged()
    {
        MarkDirty();
        SaveLibrary();
        RenderSitesPanel();
        RefreshTabStrip();
        foreach (var t in _siteTabs) t.View?.RenderBar();
    }

    private void ToggleSiteFavorite(SiteLink s)
    {
        Checkpoint(s.Favorite ? "أزل من المفضلة" : "إضافة إلى المفضلة");
        s.Favorite = !s.Favorite;
        s.TouchInfo();
        SitesChanged();
    }

    private void DeleteSite(SiteLink s)
    {
        if (!_library.Sites.Contains(s)) return;
        if (!Dialogs.Confirm(this, $"هل تريد حذف «{s.DisplayName}» من مواقعك؟")) return;
        Checkpoint("حذف موقع");
        _library.Sites.Remove(s);
        _deletedKeys.Add(LibrarySync.SiteKey(s));
        _settings.SitesRecent.Remove(s.Id);
        SitesChanged();
    }

    private static void CopySiteLink(string url)
    {
        try { Clipboard.SetText(url); } catch (Exception ex) { Log.Info("copy link: " + ex.Message); }
    }

    private void OpenInDeviceBrowser(string url)
    {
        if (!SiteTools.IsAllowed(url) || url.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Log.Error("open in browser", ex); Dialogs.Error(this, "تعذّر فتح متصفح الجهاز."); }
    }

    /// <summary>سحب موقع وإفلاته قبل موقع آخر (فيأخذ مجموعته) أو على عنوان مجموعة ("" = بلا مجموعة).</summary>
    private void MoveSite(SiteLink s, SiteLink? before, string? group)
    {
        if (before == s) return;
        Checkpoint("ترتيب المواقع");
        var order = OrderedSites();
        order.Remove(s);
        if (before != null)
        {
            s.GroupId = before.GroupId;
            order.Insert(Math.Max(0, order.IndexOf(before)), s);
        }
        else
        {
            s.GroupId = string.IsNullOrEmpty(group) || group == "-" || !_library.SiteGroups.Any(g => g.Id == group) ? null : group;
            int last = order.FindLastIndex(x => x.GroupId == s.GroupId);
            order.Insert(last < 0 ? order.Count : last + 1, s);
        }
        for (int i = 0; i < order.Count; i++)
            if (order[i].Order != (i + 1) * 10 || order[i] == s) { order[i].Order = (i + 1) * 10; order[i].TouchInfo(); }
        SitesChanged();
    }

    /// <summary>«انقل إلى مجموعة ›»: مجموعة موجودة، أو "" بلا مجموعة، أو "+" مجموعة جديدة.</summary>
    private void MoveSiteToGroup(SiteLink s, string g)
    {
        if (g == "+")
        {
            var ng = NewSiteGroupDialog();
            if (ng == null) return;
            g = ng.Id;
        }
        if ((s.GroupId ?? "") == g) return;
        MoveSite(s, null, g);
    }

    // =====================================================================
    //  المجموعات
    // =====================================================================

    private static readonly (string Hex, string Name)[] GroupColorNames =
    {
        ("#2f7de1", "أزرق"), ("#1a8a4a", "أخضر"), ("#8a52c8", "بنفسجي"), ("#d0701c", "برتقالي"),
        ("#c0306b", "وردي"), ("#0f7f86", "فيروزي"), ("#94650f", "ذهبي"), ("#3a5a8a", "كحلي")
    };

    private string NextGroupColor()
    {
        var used = _library.SiteGroups.Select(g => g.Color).ToList();
        return SiteTools.GroupColors.FirstOrDefault(c => !used.Contains(c, StringComparer.OrdinalIgnoreCase))
            ?? SiteTools.GroupColors[_library.SiteGroups.Count % SiteTools.GroupColors.Length];
    }

    /// <summary>مجموعة بالاسم أو بالمسار «برمجة › .NET» (موجودة، أو تُنشأ بكل ما ينقص من المسار). فارغ = null (بلا مجموعة).</summary>
    private SiteGroup? SiteGroupByName(string name, bool create)
    {
        name = name.Trim();
        if (name.Length == 0 || name == "بلا مجموعة") return null;
        var parts = name.Split('›', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 1)
        {
            // اسم واحد: أي مجموعة بهذا الاسم (الأعلى أولًا)
            var any = OrderedSiteGroups().OrderBy(g => SiteGroupParent(g) == null ? 0 : 1)
                .FirstOrDefault(x => string.Equals(x.Name.Trim(), parts[0], StringComparison.OrdinalIgnoreCase));
            if (any != null || !create) return any;
        }
        SiteGroup? cur = null;
        foreach (string part in parts)
        {
            string? pid = cur?.Id;
            var g = _library.SiteGroups.FirstOrDefault(x => SiteGroupParent(x) == pid && string.Equals(x.Name.Trim(), part, StringComparison.OrdinalIgnoreCase));
            if (g == null)
            {
                if (!create) return null;
                g = new SiteGroup { Name = part, ParentId = pid, Color = NextGroupColor(), Order = (_library.SiteGroups.Count == 0 ? 0 : _library.SiteGroups.Max(x => x.Order)) + 10 };
                g.TouchInfo();
                _library.SiteGroups.Add(g);
            }
            cur = g;
        }
        return cur;
    }

    /// <summary>الأم الصالحة للمجموعة (موجودة وليست هي نفسها)، أو null.</summary>
    private string? SiteGroupParent(SiteGroup g) =>
        g.ParentId != null && g.ParentId != g.Id && _library.SiteGroups.Any(x => x.Id == g.ParentId) ? g.ParentId : null;

    /// <summary>«برمجة › .NET › EF Core».</summary>
    private string SiteGroupPath(SiteGroup g)
    {
        var names = new List<string>();
        var seen = new HashSet<string>();
        for (SiteGroup? x = g; x != null && seen.Add(x.Id); x = SiteGroupParent(x) is { } p ? _library.SiteGroups.FirstOrDefault(y => y.Id == p) : null)
            names.Insert(0, x.Name);
        return string.Join(" › ", names);
    }

    private int SiteGroupDepth(SiteGroup g) => SiteGroupPath(g).Count(c => c == '›');

    /// <summary>المجموعة وكل ما بداخلها.</summary>
    private HashSet<string> SiteGroupSubtree(SiteGroup g)
    {
        var set = new HashSet<string> { g.Id };
        bool grew = true;
        while (grew)
        {
            grew = false;
            foreach (var x in _library.SiteGroups)
                if (SiteGroupParent(x) is { } p && set.Contains(p) && set.Add(x.Id)) grew = true;
        }
        return set;
    }

    private void NewSubGroup(SiteGroup parent)
    {
        string? name = Dialogs.Input(this, "مجموعة فرعية", $"اسم المجموعة داخل «{parent.Name}»:");
        if (string.IsNullOrWhiteSpace(name)) return;
        Checkpoint("مجموعة مواقع فرعية");
        SiteGroupByName(SiteGroupPath(parent) + " › " + name.Trim(), create: true);
        _settings.SitesCollapsed.Remove(parent.Id);
        SitesChanged();
    }

    /// <summary>«انقل داخل ›»: المجموعة تصبح داخل أخرى، أو null = في الأعلى.</summary>
    private void MoveSiteGroupInto(SiteGroup g, SiteGroup? parent)
    {
        if (parent != null && SiteGroupSubtree(g).Contains(parent.Id)) return;   // لا تدخل المجموعة في نفسها
        if (SiteGroupParent(g) == parent?.Id) return;
        Checkpoint("نقل مجموعة");
        g.ParentId = parent?.Id;
        g.TouchInfo();
        if (parent != null) _settings.SitesCollapsed.Remove(parent.Id);
        SitesChanged();
    }

    private SiteGroup? NewSiteGroupDialog()
    {
        string? name = Dialogs.Input(this, "مجموعة جديدة", "اسم المجموعة (مثل: برمجة، لغة عربية، مراجع):");
        if (string.IsNullOrWhiteSpace(name)) return null;
        Checkpoint("مجموعة مواقع جديدة");
        var g = SiteGroupByName(name, create: true);
        SitesChanged();
        return g;
    }

    private void ShowSiteGroupsMenu(Point screen)
    {
        var menu = new ContextMenuStrip { Renderer = new DarkRenderer(), RightToLeft = RightToLeft.Yes, ShowImageMargin = false };
        menu.Items.Add(Item("+  مجموعة جديدة…", () => NewSiteGroupDialog()));
        var groups = OrderedSiteGroups();
        if (groups.Count > 0) menu.Items.Add(new ToolStripSeparator());
        for (int i = 0; i < groups.Count; i++)
        {
            var g = groups[i];
            int idx = i;
            var tree = SiteGroupSubtree(g);
            int count = _library.Sites.Count(s => s.GroupId != null && tree.Contains(s.GroupId));
            var sub = SubMenu(new string(' ', SiteGroupDepth(g) * 4) + $"●  {g.Name}  ({count})");
            sub.ForeColor = ColorTranslator.FromHtml(g.Color);
            foreach (var it in SiteGroupMenuItems(g, groups, idx)) sub.DropDownItems.Add(it);
            menu.Items.Add(sub);
        }
        menu.Closed += (_, _) => BeginInvoke(() => menu.Dispose());
        menu.Show(screen);
    }

    /// <summary>أوامر مجموعة واحدة: من «المجموعات» ومن الزر الأيمن على عنوانها في اللوحة.</summary>
    private List<ToolStripItem> SiteGroupMenuItems(SiteGroup g, List<SiteGroup> groups, int idx)
    {
        var list = new List<ToolStripItem>();
        var tree = SiteGroupSubtree(g);
        list.Add(Item("إعادة تسمية…", () => RenameSiteGroup(g)));
        list.Add(Item("+  مجموعة فرعية بداخلها…", () => NewSubGroup(g)));
        list.Add(Item("+  أضف موقعًا إليها…", () => AddSiteDialogInGroup(g)));
        var into = SubMenu("انقل داخل");
        var top = Item("(في الأعلى)", () => MoveSiteGroupInto(g, null));
        top.Checked = SiteGroupParent(g) == null;
        into.DropDownItems.Add(top);
        foreach (var other in groups.Where(o => !tree.Contains(o.Id)))
        {
            var o2 = other;
            var it = Item(SiteGroupPath(o2), () => MoveSiteGroupInto(g, o2));
            it.Checked = SiteGroupParent(g) == o2.Id;
            into.DropDownItems.Add(it);
        }
        list.Add(into);
        var colors = SubMenu("اللون");
        foreach (var (hex, cname) in GroupColorNames)
        {
            var ci = Item("●  " + cname, () => SetSiteGroupColor(g, hex));
            ci.ForeColor = ColorTranslator.FromHtml(hex);
            ci.Checked = string.Equals(g.Color, hex, StringComparison.OrdinalIgnoreCase);
            colors.DropDownItems.Add(ci);
        }
        list.Add(colors);
        var up = Item("انقل لأعلى", () => MoveSiteGroup(g, -1)); up.Enabled = idx > 0; list.Add(up);
        var down = Item("انقل لأسفل", () => MoveSiteGroup(g, 1)); down.Enabled = idx < groups.Count - 1; list.Add(down);
        list.Add(new ToolStripSeparator());
        list.Add(Item("حذف المجموعة فقط (تبقى مواقعها)…", () => DeleteSiteGroup(g)));
        int all = _library.Sites.Count(x => x.GroupId != null && tree.Contains(x.GroupId));
        var delAll = Item($"حذف المجموعة بكل ما فيها ({all} موقعًا)…", () => DeleteSiteGroupDeep(g));
        delAll.ForeColor = Theme.Danger;
        list.Add(delAll);
        return list;
    }

    /// <summary>الزر الأيمن على عنوان مجموعة في اللوحة («بلا مجموعة» = id فارغ).</summary>
    internal void ShowSiteGroupMenu(string id, Point screen)
    {
        var menu = new ContextMenuStrip { Renderer = new DarkRenderer(), RightToLeft = RightToLeft.Yes, ShowImageMargin = false };
        if (id.Length == 0)
        {
            int n = _library.Sites.Count(x => x.GroupId == null || !_library.SiteGroups.Any(g => g.Id == x.GroupId));
            menu.Items.Add(Item("+  أضف موقعًا…", () => AddSiteDialog()));
            menu.Items.Add(Item("+  مجموعة جديدة…", () => NewSiteGroupDialog()));
            menu.Items.Add(new ToolStripSeparator());
            var del = Item($"حذف كل المواقع بلا مجموعة ({n})…", DeleteLooseSites);
            del.ForeColor = Theme.Danger;
            del.Enabled = n > 0;
            menu.Items.Add(del);
        }
        else
        {
            var groups = OrderedSiteGroups();
            var g = groups.FirstOrDefault(x => x.Id == id);
            if (g == null) { menu.Dispose(); return; }
            var cap = new ToolStripLabel("●  " + SiteGroupPath(g)) { ForeColor = ColorTranslator.FromHtml(g.Color) };
            menu.Items.Add(cap);
            menu.Items.Add(new ToolStripSeparator());
            foreach (var it in SiteGroupMenuItems(g, groups, groups.IndexOf(g))) menu.Items.Add(it);
        }
        LastSiteMenuForTest = menu;
        menu.Closed += (_, _) => BeginInvoke(() => { menu.Dispose(); if (LastSiteMenuForTest == menu) LastSiteMenuForTest = null; });
        menu.Show(screen);
    }

    internal ContextMenuStrip? LastSiteMenuForTest;

    /// <summary>يحذف المواقع (مع تسجيل الحذف للمزامنة) — أساس كل حذف جماعي.</summary>
    private void RemoveSitesTracked(IEnumerable<SiteLink> sites)
    {
        foreach (var x in sites.ToList())
        {
            _library.Sites.Remove(x);
            _deletedKeys.Add(LibrarySync.SiteKey(x));
            _settings.SitesRecent.Remove(x.Id);
        }
    }

    /// <summary>حذف مجموعة بمجموعاتها الفرعية وكل مواقعها (يُتراجع عنه بـ Ctrl+Z).</summary>
    internal void DeleteSiteGroupDeep(SiteGroup g)
    {
        var tree = SiteGroupSubtree(g);
        var sites = _library.Sites.Where(x => x.GroupId != null && tree.Contains(x.GroupId)).ToList();
        int subs = tree.Count - 1;
        string text = $"هل تريد حذف «{g.Name}» بكل ما فيها؟\n{sites.Count} موقعًا" + (subs > 0 ? $" و{subs} مجموعة فرعية" : "") + " تُحذف من كل أجهزتك.\nيمكنك التراجع بـ Ctrl+Z.";
        if (!Dialogs.Confirm(this, text, "حذف المجموعة بكل ما فيها")) return;
        Checkpoint("حذف مجموعة بمواقعها");
        RemoveSitesTracked(sites);
        foreach (var x in _library.SiteGroups.Where(x => tree.Contains(x.Id)).ToList())
        {
            _library.SiteGroups.Remove(x);
            _deletedKeys.Add(LibrarySync.SiteGroupKey(x));
            _settings.SitesCollapsed.Remove(x.Id);
        }
        _sitesToast = $"حُذفت «{g.Name}» و{sites.Count} موقعًا";
        SitesChanged();
    }

    private void DeleteLooseSites()
    {
        var loose = _library.Sites.Where(x => x.GroupId == null || !_library.SiteGroups.Any(g => g.Id == x.GroupId)).ToList();
        if (loose.Count == 0) return;
        if (!Dialogs.Confirm(this, $"هل تريد حذف {loose.Count} موقعًا بلا مجموعة من كل أجهزتك؟\nيمكنك التراجع بـ Ctrl+Z.", "حذف المواقع بلا مجموعة")) return;
        Checkpoint("حذف المواقع بلا مجموعة");
        RemoveSitesTracked(loose);
        _sitesToast = $"حُذف {loose.Count} موقعًا";
        SitesChanged();
    }

    /// <summary>«احذف كل مواقعي…» من قائمة «المواقع»: كل المواقع والمجموعات (يُتراجع عنه بـ Ctrl+Z).</summary>
    internal void DeleteAllSites()
    {
        int n = _library.Sites.Count, gcount = _library.SiteGroups.Count;
        if (n == 0 && gcount == 0) { Dialogs.Info(this, "لا توجد مواقع لحذفها."); return; }
        if (!Dialogs.Confirm(this, $"هل تريد حذف كل مواقعك ({n} موقعًا و{gcount} مجموعة) من كل أجهزتك؟\nيمكنك التراجع بـ Ctrl+Z، أو صدّرها إلى ملف قبل الحذف.", "احذف كل مواقعي")) return;
        Checkpoint("حذف كل المواقع");
        RemoveSitesTracked(_library.Sites);
        foreach (var x in _library.SiteGroups.ToList()) { _library.SiteGroups.Remove(x); _deletedKeys.Add(LibrarySync.SiteGroupKey(x)); }
        _settings.SitesCollapsed.Clear();
        _sitesToast = $"حُذف {n} موقعًا";
        SitesChanged();
    }

    private void RenameSiteGroup(SiteGroup g)
    {
        string? name = Dialogs.Input(this, "إعادة تسمية المجموعة", "الاسم الجديد:", g.Name);
        if (string.IsNullOrWhiteSpace(name) || name.Trim() == g.Name) return;
        Checkpoint("إعادة تسمية مجموعة");
        g.Name = name.Trim();
        g.TouchInfo();
        SitesChanged();
    }

    private void SetSiteGroupColor(SiteGroup g, string hex)
    {
        if (string.Equals(g.Color, hex, StringComparison.OrdinalIgnoreCase)) return;
        Checkpoint("لون المجموعة");
        g.Color = hex;
        g.TouchInfo();
        SitesChanged();
    }

    private void MoveSiteGroup(SiteGroup g, int step)
    {
        var order = OrderedSiteGroups();
        int i = order.IndexOf(g), j = i + step;
        if (i < 0 || j < 0 || j >= order.Count) return;
        Checkpoint("ترتيب المجموعات");
        (order[i], order[j]) = (order[j], order[i]);
        for (int k = 0; k < order.Count; k++)
            if (order[k].Order != (k + 1) * 10) { order[k].Order = (k + 1) * 10; order[k].TouchInfo(); }
        SitesChanged();
    }

    private void DeleteSiteGroup(SiteGroup g)
    {
        int n = _library.Sites.Count(s => s.GroupId == g.Id);
        string text = n == 0 ? $"هل تريد حذف المجموعة «{g.Name}»؟"
            : $"هل تريد حذف المجموعة «{g.Name}»؟\nمواقعها ({n}) ومجموعاتها الفرعية لا تُحذف: تنتقل إلى المجموعة الأعلى منها.";
        if (!Dialogs.Confirm(this, text)) return;
        Checkpoint("حذف مجموعة مواقع");
        string? up = SiteGroupParent(g);
        foreach (var s in _library.Sites.Where(s => s.GroupId == g.Id)) { s.GroupId = up; s.TouchInfo(); }
        foreach (var c in _library.SiteGroups.Where(x => x.ParentId == g.Id)) { c.ParentId = up; c.TouchInfo(); }
        _library.SiteGroups.Remove(g);
        _deletedKeys.Add(LibrarySync.SiteGroupKey(g));
        _settings.SitesCollapsed.Remove(g.Id);
        SitesChanged();
    }

    // =====================================================================
    //  الإضافة والتعديل
    // =====================================================================

    private object SiteDialogGroups() => OrderedSiteGroups().Select(g => new { id = g.Id, n = SiteGroupPath(g), c = g.Color }).ToList();

    /// <summary>«أضف موقعًا»: فارغة، أو برابط الصفحة المفتوحة واسمها («احفظ الصفحة في مواقعي»).</summary>
    private void AddSiteDialogInGroup(SiteGroup g) => AddSiteDialog(groupName: SiteGroupPath(g), fav: false);

    internal void AddSiteDialog(string? url = null, string? name = null, string? icon = null, bool fav = true, string groupName = "")
    {
        var init = new
        {
            groups = SiteDialogGroups(),
            dlg = new { mode = "add", url = url ?? "", name = name ?? "", title = "", groupName, fav, meta = url != null && !string.IsNullOrWhiteSpace(name) ? "ok" : "", icon, key = (string?)null, err = "" }
        };
        using var dlg = new SiteDialog(init, icon);
        dlg.Validate = r => ValidateSite(r, null);
        if (dlg.ShowOver(this) != DialogResult.OK || dlg.Value is not { } v) return;
        Checkpoint("إضافة موقع");
        string norm = SiteTools.Normalize(v.Url)!;
        var s = new SiteLink
        {
            Name = v.Name.Length > 0 ? v.Name : SiteTools.HostOf(norm),
            Title = v.Title.Length > 0 && v.Title != v.Name ? v.Title : null,
            Url = norm,
            GroupId = SiteGroupByName(v.Group, create: true)?.Id,
            Favorite = v.Fav,
            Icon = LiveLogos.IsWebUrl(v.Icon) ? v.Icon : DefaultFavicon(norm)
        };
        s.TouchInfo();
        _library.Sites.Add(s);
        _sitesToast = $"أُضيف «{s.DisplayName}» إلى مواقعك";
        SitesChanged();
    }

    private void EditSite(SiteLink s)
    {
        var init = new
        {
            groups = SiteDialogGroups(),
            dlg = new
            {
                mode = "edit", url = s.Url, name = s.Name, title = s.Title ?? "",
                groupName = _library.SiteGroups.FirstOrDefault(g => g.Id == s.GroupId) is { } sg0 ? SiteGroupPath(sg0) : "",
                fav = s.Favorite, meta = "", icon = SiteLogoSrc(s), key = s.Id, err = ""
            }
        };
        using var dlg = new SiteDialog(init, s.Icon);
        dlg.Validate = r => ValidateSite(r, s);
        if (dlg.ShowOver(this) != DialogResult.OK || dlg.Value is not { } v) return;
        Checkpoint("تعديل موقع");
        string norm = SiteTools.Normalize(v.Url)!;
        bool urlChanged = !SiteTools.SameUrl(norm, s.Url);
        s.Url = norm;
        s.Name = v.Name.Length > 0 ? v.Name : SiteTools.HostOf(norm);
        s.Title = v.Title.Length > 0 && v.Title != s.Name ? v.Title : null;
        s.GroupId = SiteGroupByName(v.Group, create: true)?.Id;
        s.Favorite = v.Fav;
        if (urlChanged || LiveLogos.IsWebUrl(v.Icon) && v.Icon != s.Icon) s.Icon = LiveLogos.IsWebUrl(v.Icon) && !v.Icon!.StartsWith("../", StringComparison.Ordinal) ? v.Icon : DefaultFavicon(norm);
        s.TouchInfo();
        SitesChanged();
    }

    private string? ValidateSite(SiteDialog.Result r, SiteLink? editing)
    {
        string? url = SiteTools.Normalize(r.Url);
        if (url == null) return "الرابط غير صحيح: اكتب عنوانًا مثل learn.microsoft.com";
        var dup = _library.Sites.FirstOrDefault(x => x != editing && SiteTools.SameUrl(x.Url, url));
        if (dup != null) return $"هذا الموقع محفوظ من قبل باسم «{dup.DisplayName}»";
        return null;
    }

    private static string? DefaultFavicon(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? $"{u.Scheme}://{u.Authority}/favicon.ico" : null;

    // =====================================================================
    //  الاستيراد والتصدير
    // =====================================================================

    /// <summary>للفحص: آخر نتيجة استيراد (عدد المضاف).</summary>
    internal int LastImportCountForTest;

    /// <summary>
    /// «استيراد المفضلات»: من أي متصفح على الجهاز (Edge وChrome وFirefox وOpera وBrave وVivaldi…) أو من ملف HTML،
    /// بشجرة المجلدات كما هي (مع اختيار ما يُستورد)، وكلمات المرور من ملف CSV يصدّره المستخدم من متصفحه.
    /// </summary>
    internal void ImportBrowserBookmarks()
    {
        List<BrowserImport.Source> sources;
        try { sources = BrowserImport.Detect(); }
        catch (Exception ex) { Log.Error("import detect", ex); sources = new(); }
        var cache = new Dictionary<string, BrowserImport.Node>();
        string sel = sources.Count > 0 ? sources[0].Id : "";

        object SrcJson() => sources.Select(x => new { id = x.Id, b = x.Browser, prof = x.Profile, n = x.Count }).ToArray();
        object NodeJson(BrowserImport.Node n) => new
        {
            id = n.Id, n = n.Name,
            kids = n.Kids.Select(NodeJson).ToArray(),
            sites = n.Sites.Select(x => new { n = x.Name, u = x.Url }).ToArray()
        };
        BrowserImport.Node? Root(string id)
        {
            if (cache.TryGetValue(id, out var r)) return r;
            var src = sources.FirstOrDefault(x => x.Id == id);
            if (src == null) return null;
            try { r = BrowserImport.Read(src); }
            catch (Exception ex) { Log.Info("import read: " + ex.Message); return null; }
            return cache[id] = r;
        }
        int Dups(BrowserImport.Node? r)
        {
            if (r == null) return 0;
            int n = 0;
            void W(BrowserImport.Node x) { foreach (var st in x.Sites) if (_library.Sites.Any(s => SiteTools.SameUrl(s.Url, st.Url))) n++; foreach (var k in x.Kids) W(k); }
            W(r);
            return n;
        }
        object[] TreeOf(BrowserImport.Node? r)
        {
            if (r == null) return Array.Empty<object>();
            var list = new List<object>();
            // روابط خارج أي مجلد (ملف HTML): عقدة «بلا مجلد» تُستورد بلا مجموعة
            if (r.Sites.Count > 0)
                list.Add(new { id = r.Id + BrowserImport.TopSuffix, n = "بلا مجلد", kids = Array.Empty<object>(), sites = r.Sites.Select(x => new { n = x.Name, u = x.Url }).ToArray() });
            list.AddRange(r.Kids.Select(NodeJson));
            return list.ToArray();
        }
        object TreeModel(string id) { var r = Root(id); return new { sel = id, tree = TreeOf(r), dup = Dups(r) }; }

        var firstRoot = sel.Length > 0 ? Root(sel) : null;
        using var dlg = new SiteDialog(new { sources = SrcJson(), sel, tree = TreeOf(firstRoot), dup = Dups(firstRoot), pw = (object?)null }, null, "imp", 640, 700);
        _importDialogForTest = dlg;
        int added = 0;
        dlg.Command += (t, m) =>
        {
            string S(string n) => m.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            switch (t)
            {
                case "src":
                    sel = S("id");
                    dlg.Render(TreeModel(sel));
                    break;
                case "file":
                    {
                        string? path = SmokeImportFile ?? PickFile(dlg, "اختر ملف المفضلات", "ملف مفضلات (*.html;*.htm)|*.html;*.htm");
                        if (path == null) return;
                        var src = new BrowserImport.Source("file:" + path, "ملف", Path.GetFileName(path), "html", path, 0);
                        var r = Root2(src);
                        if (r == null || r.Total == 0) { Dialogs.Info(dlg, "لم أجد روابط في هذا الملف."); return; }
                        sources.RemoveAll(x => x.Id == src.Id);
                        sources.Insert(0, src with { Count = r.Total });
                        sel = src.Id;
                        dlg.Render(new { sources = SrcJson(), sel, tree = TreeOf(r), dup = Dups(r) });
                        break;
                    }
                case "pw":
                    {
                        string? path = SmokeImportFile ?? PickFile(dlg, "اختر ملف كلمات المرور (CSV)", "ملف كلمات المرور (*.csv)|*.csv");
                        if (path == null) return;
                        int n;
                        try { n = PasswordVault.ImportCsv(File.ReadAllText(path)); }
                        catch (FormatException ex) { Dialogs.Info(dlg, ex.Message); return; }
                        catch (Exception ex) { Log.Error("import passwords", ex); Dialogs.Error(dlg, "تعذّر قراءة ملف كلمات المرور."); return; }
                        dlg.Render(new { pw = new { st = "ok", txt = $"✓ استُورد {n} كلمة مرور من {Path.GetFileName(path)} · احذف ملف CSV الآن" } });
                        if (SmokeImportFile == null && Dialogs.Confirm(dlg, "حُفظت كلمات المرور مشفّرة على هذا الجهاز.\nملف CSV فيها مكشوفة لأي برنامج. هل أحذفه الآن؟", "احذف ملف كلمات المرور"))
                        {
                            try { File.Delete(path); dlg.Render(new { pw = new { st = "ok", txt = $"✓ استُورد {n} كلمة مرور وحُذف ملف CSV" } }); }
                            catch (Exception ex) { Log.Info("delete csv: " + ex.Message); Dialogs.Error(dlg, "تعذّر حذف الملف: احذفه بنفسك."); }
                        }
                        break;
                    }
                case "go":
                    {
                        var r = Root(S("id"));
                        if (r == null) return;
                        var off = new HashSet<string>(StringComparer.Ordinal);
                        if (m.TryGetProperty("off", out var o) && o.ValueKind == JsonValueKind.Array)
                            foreach (var x in o.EnumerateArray()) if (x.ValueKind == JsonValueKind.String) off.Add(x.GetString() ?? "");
                        bool keep = !m.TryGetProperty("keep", out var k) || k.ValueKind != JsonValueKind.False;
                        bool skip = !m.TryGetProperty("skipDup", out var d) || d.ValueKind != JsonValueKind.False;
                        var before = _library.Sites.Select(x => x.Url).ToList();   // ما كان عندك قبل الاستيراد لا يُنسب للمتصفح
                        added = ImportFlat(BrowserImport.Flatten(r, off, keep), skip);
                        if (sources.FirstOrDefault(x => x.Id == S("id")) is { } usedSrc) RememberImport(usedSrc, r, off, keep, before);
                        dlg.DialogResult = DialogResult.OK;
                        break;
                    }
            }
        };
        // ملف HTML المختار يدخل الذاكرة المؤقتة نفسها
        BrowserImport.Node? Root2(BrowserImport.Source src)
        {
            try { var r = BrowserImport.Read(src); cache[src.Id] = r; return r; }
            catch (Exception ex) { Log.Info("import html: " + ex.Message); return null; }
        }
        try { dlg.ShowOver(this); }
        finally { _importDialogForTest = null; }
        LastImportCountForTest = added;
    }

    internal SiteDialog? _importDialogForTest;
    /// <summary>للفحص: ملف يُختار بدل نافذة «فتح» (HTML أو CSV).</summary>
    internal string? SmokeImportFile;

    private static string? PickFile(IWin32Window owner, string title, string filter)
    {
        using var ofd = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true };
        return ofd.ShowDialog(owner) == DialogResult.OK ? ofd.FileName : null;
    }

    /// <summary>يضيف الروابط إلى «مواقعي» (المسار يصبح مجموعات متداخلة). يُرجع عدد المضاف.</summary>
    internal int ImportFlat(List<(string Path, string Name, string Url)> list, bool skipDup)
    {
        var fresh = new List<(string Path, string Name, string Url)>();
        foreach (var b in list)
        {
            string url = SiteTools.Normalize(b.Url) ?? b.Url;
            if (skipDup && _library.Sites.Any(s => SiteTools.SameUrl(s.Url, url))) continue;
            if (fresh.Any(f => SiteTools.SameUrl(f.Url, url))) continue;
            fresh.Add((b.Path, b.Name, url));
        }
        if (fresh.Count == 0) { _sitesToast = "لا جديد: كل ما اخترته موجود من قبل"; SitesChanged(); return 0; }
        Checkpoint("استيراد مفضلات المتصفح");
        foreach (var b in fresh)
        {
            var s = new SiteLink
            {
                Name = b.Name.Trim().Length > 0 ? b.Name.Trim() : SiteTools.HostOf(b.Url),
                Url = b.Url,
                GroupId = SiteGroupByName(b.Path, create: true)?.Id,
                Icon = DefaultFavicon(b.Url)
            };
            s.TouchInfo();
            _library.Sites.Add(s);
        }
        if (_settings.SitesTab == "fav" && !_library.Sites.Any(s => s.Favorite)) _settings.SitesTab = "all";
        _sitesToast = $"استُورد {fresh.Count} موقعًا";
        SitesChanged();
        return fresh.Count;
    }

    internal void ExportSites()
    {
        if (_library.Sites.Count == 0) { Dialogs.Info(this, "لا توجد مواقع لتصديرها بعد."); return; }
        using var sfd = new SaveFileDialog
        {
            Title = "صدّر مواقعي",
            Filter = "ملف مفضلات (*.html)|*.html",
            FileName = "مواقعي.html"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            File.WriteAllText(sfd.FileName, SiteTools.ExportHtml(OrderedSiteGroups(), OrderedSites()), new System.Text.UTF8Encoding(false));
            ShowStatus("صُدّرت مواقعك: يمكن استيراد الملف في أي متصفح", 4);
        }
        catch (Exception ex) { Log.Error("export sites", ex); Dialogs.Error(this, "تعذّر حفظ الملف."); }
    }

    // =====================================================================
    //  التبويبات: الموقع داخل «مسار»
    // =====================================================================

    private sealed class SiteTab
    {
        public string Url = "";
        public string Title = "";
        public string? SiteId;
        public SiteBrowser? View;
    }

    private readonly List<SiteTab> _siteTabs = new();
    private int _siteActive = -1;
    private bool _siteChromeWas, _siteTabsLoaded;
    /// <summary>ملء الشاشة طلبته الصفحة نفسها (فيديو داخلها): لا يظهر الشريط عند الدخول.</summary>
    private bool _fullscreenFromPage;

    internal bool SiteShown => ActiveSiteTab?.View is { Visible: true };
    private SiteTab? ActiveSiteTab => _siteActive >= 0 && _siteActive < _siteTabs.Count ? _siteTabs[_siteActive] : null;
    internal int SiteTabCountForTest => _siteTabs.Count;
    internal SiteBrowser? ActiveSiteBrowserForTest => ActiveSiteTab?.View;

    /// <summary>الموقع المحفوظ لهذا التبويب: الذي فُتح منه، وإلا المحفوظ بنفس الرابط الحالي.</summary>
    private SiteLink? SiteOfTab(SiteTab t)
    {
        string url = t.View?.Url is { Length: > 0 } u ? u : t.Url;
        return _library.Sites.FirstOrDefault(s => SiteTools.SameUrl(s.Url, url))
            ?? (t.SiteId != null ? _library.Sites.FirstOrDefault(s => s.Id == t.SiteId && SiteTools.HostOf(s.Url) == SiteTools.HostOf(url)) : null);
    }

    /// <summary>التبويبات المفتوحة في آخر تشغيل ترجع (بلا تحميل حتى تضغطها).</summary>
    private void EnsureSiteTabsLoaded()
    {
        if (_siteTabsLoaded) return;
        _siteTabsLoaded = true;
        foreach (var st in _settings.SiteTabs.Take(MaxSiteTabs))
            if (SiteTools.IsAllowed(st.Url) && !st.Url.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
                _siteTabs.Add(new SiteTab { Url = st.Url, Title = st.Title ?? "", SiteId = st.SiteId });
    }

    private void SaveSiteTabs()
    {
        _settings.SiteTabs = _siteTabs.Select(t => new SiteTabState { Url = t.View?.Url is { Length: > 0 } u ? u : t.Url, Title = t.View?.Title is { Length: > 0 } ti ? ti : t.Title, SiteId = t.SiteId }).ToList();
    }

    /// <summary>ضغطة على موقع في «مواقعي»: تبويبه إن كان مفتوحًا، وإلا تبويب جديد.</summary>
    internal void OpenSite(SiteLink s)
    {
        EnsureSiteTabsLoaded();
        _settings.SitesRecent.Remove(s.Id);
        _settings.SitesRecent.Insert(0, s.Id);
        if (_settings.SitesRecent.Count > MaxSitesRecent) _settings.SitesRecent.RemoveRange(MaxSitesRecent, _settings.SitesRecent.Count - MaxSitesRecent);
        int i = _siteTabs.FindIndex(t => t.SiteId == s.Id);
        if (i < 0) i = OpenSiteTabCore(s.Url, s.DisplayName, s.Id);
        ShowSiteTab(i);
    }

    /// <summary>تبويب جديد برابط (رابط فتحه موقع في نافذة جديدة مثلًا).</summary>
    internal void OpenUrlInSiteTab(string url, string title = "")
    {
        if (!SiteTools.IsAllowed(url)) return;
        EnsureSiteTabsLoaded();
        ShowSiteTab(OpenSiteTabCore(url, title, null));
    }

    private int OpenSiteTabCore(string url, string title, string? siteId)
    {
        if (_siteTabs.Count >= MaxSiteTabs)
        {
            // الأقدم غير الظاهر يُغلق (التبويبات الكثيرة تستهلك الذاكرة)
            int old = _siteTabs.FindIndex(t => t != ActiveSiteTab);
            if (old >= 0) RemoveSiteTab(old);
        }
        _siteTabs.Add(new SiteTab { Url = url, Title = title, SiteId = siteId });
        SaveSiteTabs();
        return _siteTabs.Count - 1;
    }

    private SiteBrowser EnsureSiteView(SiteTab t)
    {
        if (t.View is { IsDisposed: false } v) return v;
        v = new SiteBrowser { Dock = DockStyle.Fill, Visible = false };
        ConfigureSiteBrowser(v);
        v.SavedState = url =>
        {
            var s = _library.Sites.FirstOrDefault(x => SiteTools.SameUrl(x.Url, url));
            return s == null ? (false, false, (string?)null) : (true, s.Favorite, _library.SiteGroups.FirstOrDefault(g => g.Id == s.GroupId)?.Name);
        };
        v.StateChanged += () =>
        {
            if (v.Title.Length > 0 && t.SiteId == null) t.Title = v.Title;
            SaveSiteTabs();
            RefreshTabStrip();
            if (t == ActiveSiteTab) RenderSitesPanel();
        };
        v.NewWindow += url => BeginInvoke(() => OpenUrlInSiteTab(url));
        v.BarMessage += msg => OnSiteBarMessage(t, msg);
        // ملء الشاشة: زر الشريط وF11 وEsc، وفيديو داخل الصفحة يطلب ملء الشاشة (يوتيوب مثلًا)
        v.FullscreenToggle += () => { if (t == ActiveSiteTab && SiteShown) ToggleFullscreen(); };
        v.PageFullscreenChanged += fs => BeginInvoke(() =>
        {
            if (IsDisposed || t != ActiveSiteTab || !SiteShown || fs == _fullscreen) return;
            _fullscreenFromPage = fs;
            ToggleFullscreen();
            _fullscreenFromPage = false;
        });
        _videoArea.Controls.Add(v);
        t.View = v;
        v.Navigate(t.Url);
        return v;
    }

    internal void ShowSiteTab(int i)
    {
        if (i < 0 || i >= _siteTabs.Count) return;
        var t = _siteTabs[i];
        if (_siteActive == i && SiteShown) { t.View!.FocusSite(); return; }
        HideIbadaView();   // يخفي «عبادتي» و«خطتي» و«يوتيوب» و«المخططات» والموقع الظاهر (وتبقى تبويباتها)
        var v = EnsureSiteView(t);
        if (_fullscreen) ToggleFullscreen();
        PauseUnlessRadio();
        _siteChromeWas = ControlChromeVisible;
        ControlChromeVisible = false;
        _siteActive = i;
        v.Visible = true;
        v.BringToFront();
        v.Muted = false;
        _ = v.EnsureAsync();
        if (PlayingNow) PausePlayback();
        RefreshTabStrip();
        RenderSitesPanel();
        v.FocusSite();
    }

    /// <summary>فُتح محتوى أو شاشة أخرى: تبويب الموقع يبقى، وصوته يُكتم.</summary>
    internal void HideSiteView()
    {
        if (ActiveSiteTab?.View is not { Visible: true } v) return;
        if (_fullscreen && v.FullscreenForTest) ToggleFullscreen();   // يخرج وهو ظاهر، فتبقى أزرار الفيديو مخفية
        v.SetFullscreen(false);
        v.Muted = true;
        v.Visible = false;
        ControlChromeVisible = _siteChromeWas;
        RefreshTabStrip();
        RenderSitesPanel();
    }

    private void RemoveSiteTab(int i)
    {
        var t = _siteTabs[i];
        _siteTabs.RemoveAt(i);
        if (t.View is { } v)
        {
            t.View = null;
            _videoArea.Controls.Remove(v);
            try { v.Dispose(); } catch (Exception ex) { Log.Info("site tab dispose: " + ex.Message); }
        }
        if (_siteActive == i) _siteActive = -1;
        else if (_siteActive > i) _siteActive--;
        SaveSiteTabs();
    }

    /// <summary>✕ على تبويب موقع: يُغلق متصفحه كله. كان ظاهرًا: يظهر التبويب المجاور، وإلا ما كان خلفه.</summary>
    internal void CloseSiteTab(int i)
    {
        if (i < 0 || i >= _siteTabs.Count) return;
        bool was = SiteShown && i == _siteActive;
        if (was) HideSiteView();
        RemoveSiteTab(i);
        RefreshTabStrip();
        RenderSitesPanel();
        if (!was) return;
        if (_siteTabs.Count > 0) { ShowSiteTab(Math.Min(i, _siteTabs.Count - 1)); return; }
        if (!IsActive && !ReaderShown && !PresentationShown && !YtSearchShown && !PvTabShown) GoHome();
    }

    private List<TabStrip.SiteItem> SiteStripItems()
    {
        EnsureSiteTabsLoaded();
        var list = new List<TabStrip.SiteItem>();
        foreach (var t in _siteTabs)
        {
            var saved = t.SiteId != null ? _library.Sites.FirstOrDefault(s => s.Id == t.SiteId) : null;
            string url = t.View?.Url is { Length: > 0 } u ? u : t.Url;
            string title = saved != null && SiteTools.HostOf(saved.Url) == SiteTools.HostOf(url) ? saved.DisplayName
                : t.View?.Title is { Length: > 0 } vt ? vt : t.Title.Length > 0 ? t.Title : SiteTools.HostOf(url);
            string shown = title.Length > 28 ? title[..27].TrimEnd() + "…" : title;
            string key = saved?.Id ?? SiteTools.HostOf(url);
            string? iconUrl = saved?.Icon ?? DefaultFavicon(url);
            list.Add(new TabStrip.SiteItem(SiteLetter(title, SiteTools.HostOf(url)), SiteLetterColor(key), Modern.Bidi(shown),
                title + "  ›  " + SiteTools.HostOf(url), t == ActiveSiteTab && SiteShown, SiteIconImage(iconUrl)));
        }
        return list;
    }

    // =====================================================================
    //  شريط التصفح
    // =====================================================================

    private void OnSiteBarMessage(SiteTab t, string msg)
    {
        if (t.View is not { } v) return;
        JsonElement m;
        try { m = JsonDocument.Parse(msg).RootElement; } catch { return; }
        string kind = m.TryGetProperty("t", out var tv) ? tv.GetString() ?? "" : "";
        switch (kind)
        {
            case "star":
                {
                    var s = _library.Sites.FirstOrDefault(x => SiteTools.SameUrl(x.Url, v.Url));
                    if (s != null) ToggleSiteFavorite(s);
                    else SaveOpenPage(t);
                    break;
                }
            case "window":
                {
                    int i = _siteTabs.IndexOf(t);
                    string url = v.Url.Length > 0 ? v.Url : t.Url, title = v.Title;
                    OpenSiteWindow(url, title);
                    if (i >= 0) CloseSiteTab(i);
                    break;
                }
            case "more":
                {
                    int x = m.TryGetProperty("x", out var xv) ? xv.GetInt32() : 0, y = m.TryGetProperty("y", out var yv) ? yv.GetInt32() : 0;
                    var at = v.BarPointToScreen(x, y);
                    string url = v.Url;
                    if (IsYouTubeVideoPage(url) || !MediaFiles.IsUrl(url)) ShowSiteMoreMenu(t, v, at, false);
                    else _ = v.HasVideoAsync().ContinueWith(h => { try { BeginInvoke(() => { if (!IsDisposed && v.Url == url) ShowSiteMoreMenu(t, v, at, h.Result); }); } catch { } });
                    break;
                }
            case "shield":
                {
                    int x = m.TryGetProperty("x", out var xv) ? xv.GetInt32() : 0, y = m.TryGetProperty("y", out var yv) ? yv.GetInt32() : 0;
                    ShowShieldPopup(v, v.BarPointToScreen(x, y));
                    break;
                }
            case "settings": OpenBrowserSettings(); break;
            case "vpnpop": OnVpnPopMessage(v, m); break;
        }
    }

    internal ContextMenuStrip? LastSiteMoreMenuForTest;

    /// <param name="pageVideo">صفحة غير يوتيوب فيها فيديو: تُعرض «أضف هذا الفيديو إلى دورة» أيضًا.</param>
    private void ShowSiteMoreMenu(SiteTab t, SiteBrowser v, Point screen, bool pageVideo)
    {
        var saved = _library.Sites.FirstOrDefault(x => SiteTools.SameUrl(x.Url, v.Url));
        var menu = new ContextMenuStrip { Renderer = new DarkRenderer(), RightToLeft = RightToLeft.Yes, ShowImageMargin = false };
        LastSiteMoreMenuForTest = menu;
        // فيديو يوتيوب (أو صفحة فيها فيديو) مفتوح: يُضاف إلى دورة أو محاضرة في المكتبة
        if (IsYouTubeVideoPage(v.Url) || pageVideo)
        {
            bool pl = Moodle.YouTubeIdIn(v.Url) == null && v.Url.Contains("list=", StringComparison.OrdinalIgnoreCase);
            menu.Items.Add(SiteToCourseMenu(v.Url, pl));
            menu.Items.Add(new ToolStripSeparator());
        }
        menu.Items.Add(Item(saved != null ? "تعديل في مواقعي…" : "احفظ الصفحة في مواقعي…", () => { if (saved != null) EditSite(saved); else SaveOpenPage(t); }));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("افتح في متصفح الجهاز", () => OpenInDeviceBrowser(v.Url)));
        menu.Items.Add(Item("انسخ الرابط", () => CopySiteLink(v.Url)));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("تكبير", () => v.Zoom += 0.1, display: "Ctrl++"));
        menu.Items.Add(Item("تصغير", () => v.Zoom -= 0.1, display: "Ctrl+-"));
        menu.Items.Add(Item($"الحجم الأصلي ({Math.Round(v.Zoom * 100)}٪)", () => v.Zoom = 1, display: "Ctrl+0"));
        menu.Items.Add(Item("طباعة…", v.Print, display: "Ctrl+P"));
        menu.Items.Add(Item(_fullscreen ? "الخروج من ملء الشاشة" : "ملء الشاشة", ToggleFullscreen, display: _fullscreen ? "Esc" : "F11"));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("إعدادات المتصفح…", () => OpenBrowserSettings()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("إغلاق التبويب", () => CloseSiteTab(_siteTabs.IndexOf(t)), display: "Ctrl+W"));
        menu.Closed += (_, _) => BeginInvoke(() => menu.Dispose());
        menu.Show(screen, ToolStripDropDownDirection.BelowRight);
    }

    /// <summary>«☆» في الشريط على صفحة غير محفوظة: نافذة الإضافة برابطها واسمها، والمفضلة مختارة.</summary>
    private void SaveOpenPage(SiteTab t)
    {
        if (t.View is not { } v || v.Url.Length == 0) return;
        AddSiteDialog(v.Url, v.Title.Length > 0 ? v.Title : null, v.FaviconUri, fav: true);
        var s = _library.Sites.FirstOrDefault(x => SiteTools.SameUrl(x.Url, v.Url));
        if (s != null && t.SiteId == null) t.SiteId = s.Id;
        v.RenderBar();
        RefreshTabStrip();
    }

    /// <summary>القائمة «احفظ الصفحة المفتوحة في مواقعي».</summary>
    private void SaveActiveSitePage()
    {
        if (SiteShown && ActiveSiteTab is { } t) SaveOpenPage(t);
        else AddSiteDialog();
    }

    private readonly List<SiteWindow> _siteWindows = new();

    internal void OpenSiteWindow(string url, string title)
    {
        if (!SiteTools.IsAllowed(url)) return;
        var b = new SiteBrowser();
        ConfigureSiteBrowser(b);
        b.SavedState = u =>
        {
            var s = _library.Sites.FirstOrDefault(x => SiteTools.SameUrl(x.Url, u));
            return s == null ? (false, false, (string?)null) : (true, s.Favorite, _library.SiteGroups.FirstOrDefault(g => g.Id == s.GroupId)?.Name);
        };
        var w = new SiteWindow(b, (title.Length > 0 ? title + " — " : "") + "مسار");
        b.NewWindow += u => w.BeginInvoke(() => OpenSiteWindow(u, ""));
        b.BarMessage += msg =>
        {
            string kind = "";
            try { kind = JsonDocument.Parse(msg).RootElement.GetProperty("t").GetString() ?? ""; } catch { }
            if (kind == "star")
            {
                var s = _library.Sites.FirstOrDefault(x => SiteTools.SameUrl(x.Url, b.Url));
                if (s != null) ToggleSiteFavorite(s); else AddSiteDialog(b.Url, b.Title, b.FaviconUri, fav: true);
                b.RenderBar();
            }
            else if (kind == "window") { OpenUrlInSiteTab(b.Url, b.Title); w.Close(); Activate(); }
            else if (kind == "shield")
            {
                var root = JsonDocument.Parse(msg).RootElement;
                ShowShieldPopup(b, b.BarPointToScreen(root.GetProperty("x").GetInt32(), root.GetProperty("y").GetInt32()));
            }
            else if (kind == "settings") OpenBrowserSettings();
            else if (kind == "vpnpop") OnVpnPopMessage(b, JsonDocument.Parse(msg).RootElement);
            else if (kind == "more")
            {
                var menu = new ContextMenuStrip { Renderer = new DarkRenderer(), RightToLeft = RightToLeft.Yes, ShowImageMargin = false };
                menu.Items.Add(Item("افتح في متصفح الجهاز", () => OpenInDeviceBrowser(b.Url)));
                menu.Items.Add(Item("انسخ الرابط", () => CopySiteLink(b.Url)));
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(Item("تكبير", () => b.Zoom += 0.1, display: "Ctrl++"));
                menu.Items.Add(Item("تصغير", () => b.Zoom -= 0.1, display: "Ctrl+-"));
                menu.Items.Add(Item("الحجم الأصلي", () => b.Zoom = 1, display: "Ctrl+0"));
                menu.Items.Add(Item("طباعة…", b.Print, display: "Ctrl+P"));
                menu.Closed += (_, _) => w.BeginInvoke(() => menu.Dispose());
                var root = JsonDocument.Parse(msg).RootElement;
                menu.Show(b.BarPointToScreen(root.GetProperty("x").GetInt32(), root.GetProperty("y").GetInt32()), ToolStripDropDownDirection.BelowRight);
            }
        };
        w.FormClosed += (_, _) => { _siteWindows.Remove(w); w.Dispose(); };
        _siteWindows.Add(w);
        w.Show();
        _ = b.EnsureAsync();
        b.Navigate(url);
    }

    /// <summary>المفاتيح وموقع ظاهر: Ctrl+W يغلق تبويبه، ومفاتيح المتصفح (رجوع، تحديث، تكبير…). true = نُفّذ.</summary>
    private bool HandleSiteKeys(Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.Shift | Keys.W)) { ShowSitesPanel(); return true; }
        if (!SiteShown || ActiveSiteTab?.View is not { } v) return false;
        if (keyData == (Keys.Control | Keys.W)) { CloseSiteTab(_siteActive); return true; }
        if (keyData == (Keys.Control | Keys.T)) { OpenNewSiteTab(); return true; }
        return v.ContainsFocus && v.HandleKey(keyData);
    }

    /// <summary>قائمة «المواقع»: تُبنى عند فتحها (المفضلة تتغير). الأيقونات كما في التصميم المعتمد.</summary>
    private void BuildSitesMenu(ToolStripMenuItem menu)
    {
        foreach (var old in menu.DropDownItems.OfType<ToolStripMenuItem>()) old.Image?.Dispose();
        menu.DropDownItems.Clear();
        ToolStripMenuItem With(ToolStripMenuItem it, string icon) { it.Image = SiteMenuIcon(icon); return it; }
        menu.DropDownItems.Add(With(Item("مكتبة مواقعي", ShowSitesPanel, display: "Ctrl+Shift+W"), "globe"));
        menu.DropDownItems.Add(With(Item("صفحة جديدة في المتصفح", OpenNewSiteTab), "globe"));
        menu.DropDownItems.Add(With(Item("أضف موقعًا…", () => AddSiteDialog()), "plus"));
        var savePage = With(Item("احفظ الصفحة المفتوحة في مواقعي", SaveActiveSitePage), "star");
        savePage.Enabled = SiteShown;
        menu.DropDownItems.Add(savePage);
        menu.DropDownItems.Add(With(Item("المجموعات…", () => ShowSiteGroupsMenu(Cursor.Position)), "folder"));
        var favs = OrderedSites().Where(s => s.Favorite).Take(8).ToList();
        if (favs.Count > 0)
        {
            menu.DropDownItems.Add(new ToolStripSeparator());
            menu.DropDownItems.Add(new ToolStripLabel("⭐ المفضلة") { ForeColor = Theme.Muted });
            foreach (var s in favs)
            {
                var site = s;
                var it = Item(site.DisplayName, () => OpenSite(site));
                it.Image = SiteIconImage(site.Icon) is { } img ? new Bitmap(img, LogicalToDeviceUnits(16), LogicalToDeviceUnits(16))
                    : SiteLetterBitmap(SiteLetter(site.DisplayName, SiteTools.HostOf(site.Url)), SiteLetterColor(site.Id));
                menu.DropDownItems.Add(it);
            }
        }
        menu.DropDownItems.Add(new ToolStripSeparator());
        menu.DropDownItems.Add(With(Item("استورد مفضلاتك من أي متصفح…", ImportBrowserBookmarks), "import"));
        foreach (var mem in _settings.SitesImports.Take(4).ToList())
            menu.DropDownItems.Add(With(Item("حدّث المفضلات من " + ImportSourceLabel(mem), () => UpdateImportedBookmarks(mem)), "import"));
        menu.DropDownItems.Add(With(Item("صدّر مواقعي إلى ملف…", ExportSites), "export"));
        menu.DropDownItems.Add(With(Item("احذف كل مواقعي…", DeleteAllSites), "delete"));
        menu.DropDownItems.Add(new ToolStripSeparator());
        menu.DropDownItems.Add(With(Item("إعدادات المتصفح (مانع الإعلانات وVPN)…", () => OpenBrowserSettings()), "shield"));
    }

    private Bitmap SiteLetterBitmap(string letter, Color back)
    {
        int n = LogicalToDeviceUnits(16);
        var bmp = new Bitmap(n, n);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var path = new System.Drawing.Drawing2D.GraphicsPath();
        int d = Math.Max(2, n / 4) * 2;
        path.AddArc(0, 0, d, d, 180, 90); path.AddArc(n - d - 1, 0, d, d, 270, 90);
        path.AddArc(n - d - 1, n - d - 1, d, d, 0, 90); path.AddArc(0, n - d - 1, d, d, 90, 90); path.CloseFigure();
        using (var b = new SolidBrush(back)) g.FillPath(b, path);
        using var f = new Font("Segoe UI", n * 0.5f, FontStyle.Bold, GraphicsUnit.Pixel);
        TextRenderer.DrawText(g, letter, f, new Rectangle(0, 0, n, n), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        return bmp;
    }

    /// <summary>أيقونات خطية صغيرة لقائمة «المواقع» بلون النص الخافت (مثل أيقونات الصفحة).</summary>
    private Bitmap SiteMenuIcon(string kind)
    {
        int n = LogicalToDeviceUnits(16);
        var bmp = new Bitmap(n, n);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        float k = n / 24f;
        using var pen = new Pen(Theme.Muted, Math.Max(1.3f, 1.8f * k)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round, LineJoin = System.Drawing.Drawing2D.LineJoin.Round };
        PointF P(float x, float y) => new(x * k, y * k);
        switch (kind)
        {
            case "globe":
                g.DrawEllipse(pen, 3 * k, 3 * k, 18 * k, 18 * k);
                g.DrawLine(pen, P(3, 12), P(21, 12));
                g.DrawEllipse(pen, 8.2f * k, 3 * k, 7.6f * k, 18 * k);
                break;
            case "plus":
                g.DrawLine(pen, P(12, 5), P(12, 19));
                g.DrawLine(pen, P(5, 12), P(19, 12));
                break;
            case "star":
                g.DrawPolygon(pen, new[] { P(12, 3), P(14.7f, 8.6f), P(20.8f, 9.4f), P(16.3f, 13.6f), P(17.4f, 19.7f), P(12, 16.8f), P(6.6f, 19.7f), P(7.7f, 13.6f), P(3.2f, 9.4f), P(9.3f, 8.6f) });
                break;
            case "folder":
                g.DrawPolygon(pen, new[] { P(3, 6), P(9, 6), P(11, 8), P(21, 8), P(21, 19), P(3, 19) });
                break;
            case "import":
                g.DrawLine(pen, P(12, 4), P(12, 15)); g.DrawLines(pen, new[] { P(7, 10), P(12, 15), P(17, 10) }); g.DrawLine(pen, P(4, 20), P(20, 20));
                break;
            case "shield":
                g.DrawPolygon(pen, new[] { P(12, 3), P(19, 6), P(19, 11), P(16.5f, 17), P(12, 21), P(7.5f, 17), P(5, 11), P(5, 6) });
                g.DrawLines(pen, new[] { P(9, 12), P(11, 14), P(15, 10) });
                break;
            case "export":
                g.DrawLine(pen, P(12, 15), P(12, 4)); g.DrawLines(pen, new[] { P(7, 9), P(12, 4), P(17, 9) }); g.DrawLine(pen, P(4, 20), P(20, 20));
                break;
            case "delete":
                g.DrawLine(pen, P(4, 7), P(20, 7)); g.DrawLines(pen, new[] { P(9, 7), P(9, 4), P(15, 4), P(15, 7) });
                g.DrawPolygon(pen, new[] { P(6, 7), P(18, 7), P(17, 20), P(7, 20) });
                break;
        }
        return bmp;
    }
}
