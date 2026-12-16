using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LecturePlayer.Data;

/// <summary>
/// استيراد المفضلات من أي متصفح على الجهاز، بمجلداتها المتداخلة كما هي (شجرة):
///   متصفحات Chromium (Edge وChrome وBrave وVivaldi وOpera وYandex…) بكل ملفاتها الشخصية: ملف Bookmarks (JSON).
///   Firefox بكل ملفاته الشخصية: places.sqlite (تُنسخ أولًا لأن Firefox يقفلها وهو مفتوح).
///   ملف مفضلات HTML (التصدير القياسي لأي متصفح، ومنها Safari).
/// لا شيء يخرج من الجهاز. كلمات المرور لا تُقرأ من المتصفحات (انظر <see cref="PasswordVault"/>).
/// </summary>
internal static class BrowserImport
{
    public sealed record Source(string Id, string Browser, string Profile, string Kind, string Path, int Count);

    public sealed class Node
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public List<Node> Kids { get; } = new();
        public List<(string Name, string Url)> Sites { get; } = new();
        /// <summary>جذر من جذور المتصفح («شريط المفضلة»، «مفضلات أخرى»…): يظهر في الشجرة ولا يصبح مجموعة.</summary>
        public bool IsRoot { get; set; }
        public int Total => Sites.Count + Kids.Sum(k => k.Total);
    }

    /// <summary>للفحص: مجلدات بديلة عن LocalAppData وAppData.</summary>
    internal static string? SmokeLocal, SmokeRoaming;

    private static string Local => SmokeLocal ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static string Roaming => SmokeRoaming ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    private static readonly (string Name, string Dir, bool Roam)[] Chromium =
    {
        ("Edge", @"Microsoft\Edge\User Data", false),
        ("Chrome", @"Google\Chrome\User Data", false),
        ("Brave", @"BraveSoftware\Brave-Browser\User Data", false),
        ("Vivaldi", @"Vivaldi\User Data", false),
        ("Yandex", @"Yandex\YandexBrowser\User Data", false),
        ("Chromium", @"Chromium\User Data", false),
        ("Opera", @"Opera Software\Opera Stable", true),
        ("Opera GX", @"Opera Software\Opera GX Stable", true),
    };

    /// <summary>كل مصادر المفضلات على الجهاز (المتصفح والملف الشخصي وعدد الروابط).</summary>
    public static List<Source> Detect()
    {
        var list = new List<Source>();
        foreach (var (name, dir, roam) in Chromium)
        {
            string root = Path.Combine(roam ? Roaming : Local, dir);
            if (!Directory.Exists(root)) continue;
            var names = ProfileNames(root);
            var files = new List<(string Prof, string File)>();
            if (File.Exists(Path.Combine(root, "Bookmarks"))) files.Add(("", Path.Combine(root, "Bookmarks")));   // Opera
            try
            {
                foreach (string d in Directory.GetDirectories(root))
                {
                    string f = Path.Combine(d, "Bookmarks");
                    string dn = Path.GetFileName(d);
                    if ((dn == "Default" || dn.StartsWith("Profile ", StringComparison.Ordinal)) && File.Exists(f)) files.Add((dn, f));
                }
            }
            catch (Exception ex) { Log.Info("import detect " + name + ": " + ex.Message); }
            foreach (var (prof, file) in files)
            {
                int n;
                try { n = ReadChromium(file).Total; } catch { continue; }
                string label = names.TryGetValue(prof, out var pn) && pn.Length > 0 ? pn : prof.Length == 0 ? "الملف الرئيسي" : prof;
                list.Add(new Source(name + ":" + prof, name, label, "chromium", file, n));
            }
        }
        foreach (var (prof, places) in FirefoxProfiles())
        {
            int n;
            try { n = ReadFirefox(places).Total; } catch (Exception ex) { Log.Info("import firefox: " + ex.Message); continue; }
            list.Add(new Source("Firefox:" + prof, "Firefox", prof, "firefox", places, n));
        }
        return list.Where(s => s.Count > 0).OrderByDescending(s => s.Count).ToList();
    }

    public static Node Read(Source s) => s.Kind switch
    {
        "firefox" => ReadFirefox(s.Path),
        "html" => ReadHtml(File.ReadAllText(s.Path)),
        _ => ReadChromium(s.Path),
    };

    private static Dictionary<string, string> ProfileNames(string root)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            string ls = Path.Combine(root, "Local State");
            if (!File.Exists(ls)) return d;
            using var doc = JsonDocument.Parse(File.ReadAllText(ls));
            if (doc.RootElement.TryGetProperty("profile", out var p) && p.TryGetProperty("info_cache", out var ic) && ic.ValueKind == JsonValueKind.Object)
                foreach (var kv in ic.EnumerateObject())
                    if (kv.Value.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String) d[kv.Name] = n.GetString() ?? "";
        }
        catch { }
        return d;
    }

    private static int _ids;
    private static string NextId() => "n" + Interlocked.Increment(ref _ids).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static bool Usable(string url) => SiteTools.IsAllowed(url) && !url.Equals("about:blank", StringComparison.OrdinalIgnoreCase);

    // ---------------- Chromium ----------------

    public static Node ReadChromium(string file)
    {
        var root = new Node { Id = NextId(), Name = "" };
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        if (!doc.RootElement.TryGetProperty("roots", out var roots) || roots.ValueKind != JsonValueKind.Object) return root;
        foreach (var (key, title) in new[] { ("bookmark_bar", "شريط المفضلة"), ("other", "مفضلات أخرى"), ("synced", "مفضلات الجوال") })
        {
            if (!roots.TryGetProperty(key, out var r) || r.ValueKind != JsonValueKind.Object) continue;
            var n = ChromiumFolder(r, title);
            n.IsRoot = true;
            if (n.Total > 0) root.Kids.Add(n);
        }
        return root;
    }

    private static Node ChromiumFolder(JsonElement el, string? name = null)
    {
        var node = new Node { Id = NextId(), Name = name ?? (el.TryGetProperty("name", out var nm) ? nm.GetString() ?? "" : "") };
        if (!el.TryGetProperty("children", out var kids) || kids.ValueKind != JsonValueKind.Array) return node;
        foreach (var k in kids.EnumerateArray())
        {
            string type = k.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
            if (type == "folder") { var f = ChromiumFolder(k); if (f.Total > 0) node.Kids.Add(f); }
            else if (type == "url")
            {
                string url = k.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
                string n = k.TryGetProperty("name", out var nn) ? nn.GetString() ?? "" : "";
                if (Usable(url)) node.Sites.Add((n.Trim(), url));
            }
        }
        return node;
    }

    // ---------------- Firefox ----------------

    private static IEnumerable<(string Profile, string Places)> FirefoxProfiles()
    {
        string root = Path.Combine(Roaming, "Mozilla", "Firefox");
        string ini = Path.Combine(root, "profiles.ini");
        if (!File.Exists(ini)) yield break;
        string? name = null, path = null; bool rel = true;
        var found = new List<(string, string)>();
        void Flush()
        {
            if (path != null)
            {
                string full = rel ? Path.Combine(root, path.Replace('/', '\\')) : path;
                string places = Path.Combine(full, "places.sqlite");
                if (File.Exists(places) && !found.Any(f => f.Item2 == places)) found.Add((name ?? Path.GetFileName(full), places));
            }
            name = null; path = null; rel = true;
        }
        foreach (string raw in File.ReadAllLines(ini))
        {
            string line = raw.Trim();
            if (line.StartsWith('[')) { Flush(); continue; }
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string k = line[..eq].Trim(), v = line[(eq + 1)..].Trim();
            if (k == "Name") name = v; else if (k == "Path") path = v; else if (k == "IsRelative") rel = v != "0";
        }
        Flush();
        foreach (var f in found) yield return f;
    }

    public static Node ReadFirefox(string places)
    {
        // Firefox يقفل القاعدة وهو مفتوح: نقرأ نسخة (مع ملف -wal إن وُجد لأحدث التعديلات)
        string tmp = Path.Combine(Path.GetTempPath(), "masar-ff-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            string db = Path.Combine(tmp, "places.sqlite");
            CopyShared(places, db);
            if (File.Exists(places + "-wal")) CopyShared(places + "-wal", db + "-wal");
            List<object?[]> rows;
            using (var sq = DriveFsIndex.Sqlite.Open(db))
                rows = sq.Query("SELECT b.id, b.type, b.parent, b.title, p.url, b.guid FROM moz_bookmarks b LEFT JOIN moz_places p ON b.fk = p.id ORDER BY b.parent, b.position", 6);
            var byParent = rows.GroupBy(r => (long)(r[2] ?? 0L)).ToDictionary(g => g.Key, g => g.ToList());
            var root = new Node { Id = NextId() };
            var names = new Dictionary<string, string> { ["toolbar_____"] = "شريط المفضلة", ["menu________"] = "قائمة المفضلات", ["unfiled_____"] = "مفضلات أخرى", ["mobile______"] = "مفضلات الجوال" };
            Node Folder(long id, string name, int depth)
            {
                var n = new Node { Id = NextId(), Name = name };
                if (depth > 40 || !byParent.TryGetValue(id, out var kids)) return n;
                foreach (var r in kids)
                {
                    long type = (long)(r[1] ?? 0L);
                    string title = (r[3] as string ?? "").Trim();
                    if (type == 2) { var f = Folder((long)r[0]!, title, depth + 1); if (f.Total > 0) n.Kids.Add(f); }
                    else if (type == 1 && r[4] is string url && Usable(url)) n.Sites.Add((title, url));
                }
                return n;
            }
            foreach (var r in rows.Where(r => r[5] is string g && names.ContainsKey(g)))
            {
                var f = Folder((long)r[0]!, names[(string)r[5]!], 0);
                f.IsRoot = true;
                if (f.Total > 0) root.Kids.Add(f);
            }
            return root;
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    private static void CopyShared(string from, string to)
    {
        using var src = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var dst = File.Create(to);
        src.CopyTo(dst);
    }

    // ---------------- ملف HTML (Netscape Bookmark File) ----------------

    private static readonly Regex HtmlToken = new(@"<H3\b[^>]*>(?<h>.*?)</H3>|<A\b(?<a>[^>]*)>(?<t>.*?)</A>|<DL\b[^>]*>|</DL>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex Href = new(@"\bHREF\s*=\s*""(?<u>[^""]*)""", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static Node ReadHtml(string html)
    {
        var root = new Node { Id = NextId() };
        var stack = new Stack<Node>();
        stack.Push(root);
        Node? pending = null;
        bool first = true;
        foreach (Match m in HtmlToken.Matches(html))
        {
            string v = m.Value;
            if (m.Groups["h"].Success)
            {
                pending = new Node { Id = NextId(), Name = WebUtility.HtmlDecode(Regex.Replace(m.Groups["h"].Value, "<[^>]+>", "")).Trim() };
                stack.Peek().Kids.Add(pending);
            }
            else if (m.Groups["a"].Success)
            {
                var hm = Href.Match(m.Groups["a"].Value);
                string url = hm.Success ? WebUtility.HtmlDecode(hm.Groups["u"].Value) : "";
                if (Usable(url)) stack.Peek().Sites.Add((WebUtility.HtmlDecode(Regex.Replace(m.Groups["t"].Value, "<[^>]+>", "")).Trim(), url));
            }
            else if (v.StartsWith("</", StringComparison.Ordinal)) { if (stack.Count > 1) stack.Pop(); }
            else
            {
                if (pending != null) { stack.Push(pending); pending = null; }
                else if (!first) stack.Push(stack.Peek());   // قائمة بلا عنوان: تبقى في المجلد نفسه
                first = false;
            }
        }
        Prune(root);
        return root;
    }

    private static void Prune(Node n)
    {
        foreach (var k in n.Kids) Prune(k);
        n.Kids.RemoveAll(k => k.Total == 0);
    }

    /// <summary>معرّف عقدة «بلا مجلد» (روابط الجذر) = معرّف الجذر + هذا.</summary>
    public const string TopSuffix = ":top";

    /// <summary>كل الروابط مع مسار مجلدها («شريط المفضلة › برمجة › .NET»)، دون المجلدات المستبعدة.</summary>
    public static List<(string Path, string Name, string Url)> Flatten(Node root, ISet<string> off, bool keepTree)
    {
        var list = new List<(string, string, string)>();
        void Walk(Node n, string path)
        {
            if (off.Contains(n.Id)) return;
            if (n != root || !off.Contains(root.Id + TopSuffix))
                foreach (var s in n.Sites) list.Add((path, s.Name, s.Url));
            foreach (var k in n.Kids)
            {
                string kn = k.Name.Replace("›", "-").Trim();
                if (k.IsRoot || kn.Length == 0) Walk(k, path);   // روابط «شريط المفضلة» نفسه بلا مجموعة، ومجلداته مجموعات
                else Walk(k, keepTree ? (path.Length == 0 ? kn : path + " › " + kn) : kn);
            }
        }
        Walk(root, "");
        return list;
    }
}
