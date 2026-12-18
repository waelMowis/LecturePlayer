using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// «حدّث المفضلات من المتصفح» (ملاحظات المستخدمين 2026-12-18): بعد استيراد المفضلات من متصفح، يتذكّر «مسار» المصدر
/// وما اختير منه، ويمكن لاحقًا جلب آخر ما في المتصفح بضغطة:
///   ما أُضيف في المتصفح يُضاف، وما غيّرت اسمه أو نقلته لمجلد آخر يتغيّر، وما حذفته من المتصفح يُحذف (بعد تأكيد).
/// موقع عدّلته داخل «مسار» بعد الاستيراد (اسم أو مجموعة أو مفضلة) لا يُمس، وموقع حذفته من «مسار» لا يرجع.
/// الذاكرة على هذا الجهاز فقط (ملفات المتصفح محلية)، والتحديث كله يُتراجع عنه بـ Ctrl+Z.
/// </summary>
internal sealed partial class MainForm
{
    private const string TopPath = "\u0001top";

    /// <summary>يحفظ مصدر الاستيراد وما اختير منه (مسارات المجلدات المستبعدة، لأن أرقام العقد تتغيّر بين قراءة وأخرى).</summary>
    private void RememberImport(BrowserImport.Source src, BrowserImport.Node root, ISet<string> offIds, bool keep, List<string> before)
    {
        var offPaths = new List<string>();
        if (offIds.Contains(root.Id + BrowserImport.TopSuffix)) offPaths.Add(TopPath);
        void Walk(BrowserImport.Node n, string path)
        {
            foreach (var k in n.Kids)
            {
                string p = path + "/" + k.Name.Trim();
                if (offIds.Contains(k.Id)) offPaths.Add(p);
                Walk(k, p);
            }
        }
        Walk(root, "");
        var urls = BrowserImport.Flatten(root, offIds, keep).Select(x => SiteTools.Normalize(x.Url) ?? x.Url)
            .Where(u => !before.Any(b => SiteTools.SameUrl(b, u))).Distinct(StringComparer.Ordinal).ToList();
        var stamp = _library.Sites.Select(s => s.InfoUpdatedUtc).DefaultIfEmpty(DateTime.MinValue).Max();
        _settings.SitesImports.RemoveAll(x => x.SourceId == src.Id);
        _settings.SitesImports.Insert(0, new SiteImportMemory
        {
            SourceId = src.Id, Browser = src.Browser, Profile = src.Profile, Kind = src.Kind, Path = src.Path,
            Off = offPaths, Keep = keep, Urls = urls, LastUtc = stamp > DateTime.UtcNow ? stamp : DateTime.UtcNow
        });
        SaveSettings();
    }

    private static HashSet<string> OffIdsFor(BrowserImport.Node root, SiteImportMemory mem)
    {
        var off = new HashSet<string>(StringComparer.Ordinal);
        var paths = new HashSet<string>(mem.Off, StringComparer.Ordinal);
        if (paths.Contains(TopPath)) off.Add(root.Id + BrowserImport.TopSuffix);
        void Walk(BrowserImport.Node n, string path)
        {
            foreach (var k in n.Kids)
            {
                string p = path + "/" + k.Name.Trim();
                if (paths.Contains(p)) off.Add(k.Id);
                Walk(k, p);
            }
        }
        Walk(root, "");
        return off;
    }

    internal static string ImportSourceLabel(SiteImportMemory m) =>
        m.Kind == "html" ? "ملف " + System.IO.Path.GetFileName(m.Path) : m.Profile.Length > 0 ? $"{m.Browser} ({m.Profile})" : m.Browser;

    /// <summary>للفحص: آخر نتيجة تحديث (مضاف، متغيّر، محذوف).</summary>
    internal (int Added, int Changed, int Removed) LastImportUpdateForTest;

    /// <summary>يجلب آخر ما في المتصفح لمصدر استُورد من قبل.</summary>
    internal void UpdateImportedBookmarks(SiteImportMemory mem)
    {
        LastImportUpdateForTest = (0, 0, 0);
        var src = new BrowserImport.Source(mem.SourceId, mem.Browser, mem.Profile, mem.Kind, mem.Path, 0);
        if (!File.Exists(src.Path))
        {
            // المتصفح نُقل أو أعيد تثبيته: نبحث عن المصدر نفسه من جديد
            try { if (BrowserImport.Detect().FirstOrDefault(x => x.Id == mem.SourceId) is { } again) src = again; } catch (Exception ex) { Log.Info("import update detect: " + ex.Message); }
        }
        BrowserImport.Node root;
        try { root = BrowserImport.Read(src); }
        catch (Exception ex)
        {
            Log.Info("import update read: " + ex.Message);
            Dialogs.Error(this, $"تعذّر قراءة مفضلات {ImportSourceLabel(mem)}.\nإن كان المتصفح مفتوحًا جرّب بعد إغلاقه، أو استورد من جديد.");
            return;
        }
        var list = BrowserImport.Flatten(root, OffIdsFor(root, mem), mem.Keep);
        var cur = new List<(string Path, string Name, string Url)>();
        foreach (var b in list)
        {
            string url = SiteTools.Normalize(b.Url) ?? b.Url;
            if (!cur.Any(c => SiteTools.SameUrl(c.Url, url))) cur.Add((b.Path, b.Name, url));
        }
        bool WasImported(string url) => mem.Urls.Any(u => SiteTools.SameUrl(u, url));
        // لم يُعدَّل داخل «مسار» منذ آخر استيراد (ولا وصله تعديل من جهاز آخر)
        bool Untouched(SiteLink s) => s.InfoUpdatedUtc <= mem.LastUtc && !s.Favorite && string.IsNullOrWhiteSpace(s.Title);

        var toAdd = cur.Where(c => !WasImported(c.Url) && !_library.Sites.Any(s => SiteTools.SameUrl(s.Url, c.Url))).ToList();
        var toChange = new List<(SiteLink Site, string Path, string Name)>();
        foreach (var c in cur.Where(c => WasImported(c.Url)))
        {
            var s = _library.Sites.FirstOrDefault(x => SiteTools.SameUrl(x.Url, c.Url));
            if (s == null || !Untouched(s)) continue;
            string name = c.Name.Trim().Length > 0 ? c.Name.Trim() : SiteTools.HostOf(c.Url);
            var g = SiteGroupByName(c.Path, create: false);
            bool moved = c.Path.Trim().Length == 0 ? s.GroupId != null : g == null || g.Id != s.GroupId;
            if (name != s.Name.Trim() || moved) toChange.Add((s, c.Path, name));
        }
        var toRemove = _library.Sites.Where(s => WasImported(s.Url) && !cur.Any(c => SiteTools.SameUrl(c.Url, s.Url)) && Untouched(s)).ToList();

        string label = ImportSourceLabel(mem);
        if (toAdd.Count == 0 && toChange.Count == 0 && toRemove.Count == 0)
        {
            _sitesToast = $"مواقعك محدَّثة: لا جديد في مفضلات {label}";
            mem.Urls = cur.Select(c => c.Url).ToList();
            SaveSettings();
            SitesChanged();
            return;
        }
        if (toRemove.Count > 0 && !(SmokeImportUpdateConfirm ?? (() => Dialogs.Confirm(this,
                $"حذفت {toRemove.Count} موقعًا من مفضلات {label} منذ آخر استيراد:\n" +
                string.Join("\n", toRemove.Take(6).Select(s => "• " + s.DisplayName)) + (toRemove.Count > 6 ? "\n…" : "") +
                "\n\nهل أحذفها من «مواقعي» أيضًا؟ (يمكنك التراجع بـ Ctrl+Z)", "تحديث المفضلات")))())
            toRemove.Clear();

        Checkpoint("تحديث المفضلات من " + label);
        foreach (var c in toAdd)
        {
            var s = new SiteLink
            {
                Name = c.Name.Trim().Length > 0 ? c.Name.Trim() : SiteTools.HostOf(c.Url),
                Url = c.Url,
                GroupId = SiteGroupByName(c.Path, create: true)?.Id,
                Icon = DefaultFavicon(c.Url)
            };
            s.TouchInfo();
            _library.Sites.Add(s);
        }
        foreach (var (s, path, name) in toChange)
        {
            s.Name = name;
            s.GroupId = SiteGroupByName(path, create: true)?.Id;
            s.TouchInfo();
        }
        RemoveSitesTracked(toRemove);

        mem.Urls = cur.Select(c => c.Url).ToList();
        var stamp = _library.Sites.Select(s => s.InfoUpdatedUtc).DefaultIfEmpty(DateTime.MinValue).Max();
        mem.LastUtc = stamp > DateTime.UtcNow ? stamp : DateTime.UtcNow;
        SaveSettings();
        LastImportUpdateForTest = (toAdd.Count, toChange.Count, toRemove.Count);
        var parts = new List<string>();
        if (toAdd.Count > 0) parts.Add($"أُضيف {toAdd.Count}");
        if (toChange.Count > 0) parts.Add($"تغيّر {toChange.Count}");
        if (toRemove.Count > 0) parts.Add($"حُذف {toRemove.Count}");
        _sitesToast = $"حُدّثت المفضلات من {label}: " + (parts.Count > 0 ? string.Join("، ", parts) : "لا تغيير");
        Log.Info($"sites import update {mem.SourceId}: +{toAdd.Count} ~{toChange.Count} -{toRemove.Count}");
        SitesChanged();
    }

    /// <summary>للفحص: جواب تأكيد الحذف بدل النافذة.</summary>
    internal Func<bool>? SmokeImportUpdateConfirm;
}
