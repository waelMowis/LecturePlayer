using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LecturePlayer.Data;

/// <summary>
/// أدوات «🌐 مواقعي»: تصحيح الرابط، واسم النطاق، وجلب اسم الموقع وأيقونته عند الإضافة،
/// واستيراد مفضلات Edge وChrome من الجهاز نفسه (بلا إنترنت)، وتصدير المواقع إلى ملف مفضلات يفتحه أي متصفح.
/// </summary>
public static class SiteTools
{
    private static readonly HttpClient Http = CreateHttp();
    private const int MaxPage = 512 * 1024;

    /// <summary>ألوان المجموعات الجديدة بالترتيب (نفس ألوان التصميم المعتمد).</summary>
    public static readonly string[] GroupColors = { "#2f7de1", "#1a8a4a", "#8a52c8", "#d0701c", "#c0306b", "#0f7f86", "#94650f", "#3a5a8a" };

    private static HttpClient CreateHttp()
    {
        var h = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All, AllowAutoRedirect = true }) { Timeout = TimeSpan.FromSeconds(10) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36");
        h.DefaultRequestHeaders.AcceptLanguage.ParseAdd("ar,en;q=0.8");
        return h;
    }

    /// <summary>
    /// الرابط كما كتبه المستخدم ← رابط صالح للفتح، أو null. «dorar.net» تصبح «https://dorar.net/».
    /// لا يُقبل إلا http وhttps (لا ملفات الجهاز ولا برامج).
    /// </summary>
    public static string? Normalize(string? input)
    {
        string s = (input ?? "").Trim();
        if (s.Length == 0 || s.Contains(' ')) return null;
        if (!s.Contains("://", StringComparison.Ordinal))
        {
            if (s.StartsWith("//", StringComparison.Ordinal)) s = s[2..];
            s = "https://" + s;
        }
        if (!Uri.TryCreate(s, UriKind.Absolute, out var u)) return null;
        if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps) return null;
        if (string.IsNullOrWhiteSpace(u.Host)) return null;
        // اسم نطاق بلا نقطة (كلمة عادية) ليس موقعًا، إلا localhost وعناوين الأرقام
        if (!u.Host.Contains('.') && u.Host != "localhost" && u.HostNameType != UriHostNameType.IPv6) return null;
        return u.AbsoluteUri;
    }

    /// <summary>ما يُفتح داخل «مسار»: http وhttps فقط (وصفحة فارغة).</summary>
    public static bool IsAllowed(string? url)
    {
        if (string.IsNullOrEmpty(url)) return false;
        if (url.Equals("about:blank", StringComparison.OrdinalIgnoreCase)) return true;
        return Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);
    }

    /// <summary>اسم النطاق بلا www (مثل dorar.net).</summary>
    public static string HostOf(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return url ?? "";
        string h = u.IsDefaultPort ? u.Host : u.Host + ":" + u.Port;
        return h.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? h[4..] : h;
    }

    /// <summary>النطاق مع المسار القصير (للبطاقة: github.com/waelmowis)، بلا https ولا / في آخره.</summary>
    public static string ShortOf(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return url ?? "";
        string path = u.AbsolutePath.TrimEnd('/');
        if (path.Length > 0 && path.Count(c => c == '/') <= 1 && path.Length <= 24 && u.Query.Length == 0) return HostOf(url) + Uri.UnescapeDataString(path);
        return HostOf(url);
    }

    /// <summary>نفس الموقع؟ (بلا اعتبار لـ www ولا / في آخر الرابط ولا http/https).</summary>
    public static bool SameUrl(string? a, string? b)
    {
        static string K(string? x)
        {
            if (!Uri.TryCreate(x, UriKind.Absolute, out var u)) return (x ?? "").Trim().TrimEnd('/').ToLowerInvariant();
            string h = u.Host.ToLowerInvariant();
            if (h.StartsWith("www.", StringComparison.Ordinal)) h = h[4..];
            return h + (u.IsDefaultPort ? "" : ":" + u.Port) + u.PathAndQuery.TrimEnd('/') + u.Fragment;
        }
        return K(a) == K(b);
    }

    public sealed record Meta(string? Title, string? Icon);

    /// <summary>يجلب عنوان الصفحة وأيقونة الموقع (للإضافة). لا يرمي أخطاء: الفشل = (null، null).</summary>
    public static async Task<Meta> FetchMetaAsync(string url, CancellationToken ct)
    {
        if (SmokeMeta != null) return SmokeMeta(url);
        try
        {
            using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            var final = resp.RequestMessage?.RequestUri ?? new Uri(url);
            string? type = resp.Content.Headers.ContentType?.MediaType;
            if (!resp.IsSuccessStatusCode || (type != null && !type.Contains("html", StringComparison.OrdinalIgnoreCase)))
                return new Meta(null, new Uri(final, "/favicon.ico").AbsoluteUri);
            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            var buf = new byte[MaxPage];
            int n = 0, r;
            while (n < buf.Length && (r = await stream.ReadAsync(buf.AsMemory(n, buf.Length - n), ct)) > 0) n += r;
            var enc = Encoding.UTF8;
            try { if (resp.Content.Headers.ContentType?.CharSet is { Length: > 0 } cs) enc = Encoding.GetEncoding(cs.Trim('"')); } catch { }
            string html = enc.GetString(buf, 0, n);
            return ParseMeta(html, final);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Log.Info("site meta: " + ex.Message);
            return new Meta(null, null);
        }
    }

    /// <summary>للفحص: بلا إنترنت.</summary>
    internal static Func<string, Meta>? SmokeMeta;

    /// <summary>عنوان الصفحة وأيقونتها من نص HTML.</summary>
    public static Meta ParseMeta(string html, Uri baseUri)
    {
        string? title = null;
        var m = Regex.Match(html, @"<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (m.Success) title = Clean(m.Groups[1].Value);
        if (string.IsNullOrWhiteSpace(title))
        {
            var og = Regex.Match(html, @"<meta[^>]+property=[""']og:(?:site_name|title)[""'][^>]*content=[""']([^""']+)", RegexOptions.IgnoreCase);
            if (og.Success) title = Clean(og.Groups[1].Value);
        }
        string? icon = null;
        int best = -1;
        foreach (Match l in Regex.Matches(html, @"<link\b[^>]*>", RegexOptions.IgnoreCase))
        {
            string tag = l.Value;
            var rel = Regex.Match(tag, @"rel\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase);
            var href = Regex.Match(tag, @"href\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase);
            if (!rel.Success || !href.Success) continue;
            string rv = rel.Groups[1].Value.ToLowerInvariant();
            // الأفضل: أيقونة apple-touch (كبيرة وواضحة)، ثم icon، ثم shortcut icon
            int score = rv.Contains("apple-touch-icon") ? 3 : rv.Split(' ').Contains("icon") ? 2 : rv.Contains("icon") && !rv.Contains("mask") ? 1 : -1;
            if (score <= best) continue;
            if (Uri.TryCreate(baseUri, WebUtility.HtmlDecode(href.Groups[1].Value.Trim()), out var abs) && (abs.Scheme == Uri.UriSchemeHttp || abs.Scheme == Uri.UriSchemeHttps))
            { icon = abs.AbsoluteUri; best = score; }
        }
        icon ??= new Uri(baseUri, "/favicon.ico").AbsoluteUri;
        if (title is { Length: > 120 }) title = title[..120].Trim();
        return new Meta(string.IsNullOrWhiteSpace(title) ? null : title, icon);
    }

    private static string Clean(string s) => Regex.Replace(WebUtility.HtmlDecode(s), @"\s+", " ").Trim();

    // =====================================================================
    //  استيراد مفضلات Edge وChrome (ملف Bookmarks على الجهاز نفسه)
    // =====================================================================

    public sealed record Imported(string Browser, string Folder, string Name, string Url);

    /// <summary>ملفات المفضلات الموجودة على الجهاز: (اسم المتصفح، المسار).</summary>
    public static List<(string Browser, string Path)> BrowserBookmarkFiles()
    {
        var list = new List<(string, string)>();
        if (SmokeBookmarkFile != null) { list.Add(("Edge", SmokeBookmarkFile)); return list; }
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var (name, dir) in new[] { ("Edge", Path.Combine(local, "Microsoft", "Edge", "User Data")), ("Chrome", Path.Combine(local, "Google", "Chrome", "User Data")) })
        {
            try
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var prof in Directory.GetDirectories(dir).Where(d => Path.GetFileName(d) is "Default" || Path.GetFileName(d).StartsWith("Profile ", StringComparison.Ordinal)))
                {
                    string f = Path.Combine(prof, "Bookmarks");
                    if (File.Exists(f)) list.Add((name, f));
                }
            }
            catch (Exception ex) { Log.Info("bookmarks find: " + ex.Message); }
        }
        return list;
    }

    internal static string? SmokeBookmarkFile;

    /// <summary>كل الروابط في ملف مفضلات Chromium: اسم المجلد الذي هي فيه (المجلد = مجموعة)، والاسم، والرابط.</summary>
    public static List<Imported> ReadBrowserBookmarks(string browser, string file)
    {
        var list = new List<Imported>();
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        if (!doc.RootElement.TryGetProperty("roots", out var roots)) return list;
        void Walk(JsonElement node, string folder)
        {
            string type = node.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
            string name = node.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            if (type == "url")
            {
                string url = node.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
                if (IsAllowed(url) && !url.Equals("about:blank", StringComparison.OrdinalIgnoreCase)) list.Add(new Imported(browser, folder, name.Trim(), url));
                return;
            }
            if (!node.TryGetProperty("children", out var kids) || kids.ValueKind != JsonValueKind.Array) return;
            foreach (var k in kids.EnumerateArray()) Walk(k, type == "folder" && !string.IsNullOrWhiteSpace(name) ? name.Trim() : folder);
        }
        // الجذور («شريط المفضلات»، «مفضلات أخرى»…) ليست مجموعات: ما فيها مباشرةً يبقى «بلا مجموعة»
        foreach (var root in roots.EnumerateObject())
            if (root.Value.ValueKind == JsonValueKind.Object && root.Value.TryGetProperty("children", out var top) && top.ValueKind == JsonValueKind.Array)
                foreach (var k in top.EnumerateArray()) Walk(k, "");
        return list;
    }

    // =====================================================================
    //  التصدير: ملف مفضلات (Netscape HTML) يستورده أي متصفح
    // =====================================================================

    public static string ExportHtml(IEnumerable<SiteGroup> groups, IEnumerable<SiteLink> sites)
    {
        static string E(string s) => WebUtility.HtmlEncode(s);
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE NETSCAPE-Bookmark-file-1>");
        sb.AppendLine("<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">");
        sb.AppendLine("<TITLE>Bookmarks</TITLE>");
        sb.AppendLine("<H1>مواقعي</H1>");
        sb.AppendLine("<DL><p>");
        var all = sites.ToList();
        void Links(IEnumerable<SiteLink> xs, string indent)
        {
            foreach (var x in xs) sb.AppendLine($"{indent}<DT><A HREF=\"{E(x.Url)}\">{E(x.DisplayName)}</A>");
        }
        // المجموعات الفرعية داخل أمها (شجرة كما في «مواقعي»)
        var gl = groups.ToList();
        var gids = new HashSet<string>(gl.Select(g => g.Id));
        string? Parent(SiteGroup g) => g.ParentId != null && g.ParentId != g.Id && gids.Contains(g.ParentId) ? g.ParentId : null;
        var seen = new HashSet<string>();
        void Group(SiteGroup g, string indent)
        {
            if (!seen.Add(g.Id)) return;
            sb.AppendLine($"{indent}<DT><H3>{E(g.Name)}</H3>");
            sb.AppendLine($"{indent}<DL><p>");
            foreach (var c in gl.Where(c => Parent(c) == g.Id)) Group(c, indent + "    ");
            Links(all.Where(x => x.GroupId == g.Id), indent + "    ");
            sb.AppendLine($"{indent}</DL><p>");
        }
        foreach (var g in gl.Where(g => Parent(g) == null)) Group(g, "    ");
        foreach (var g in gl) Group(g, "    ");   // دورة في الآباء: تُصدَّر في الأعلى
        var ids = new HashSet<string>(groups.Select(g => g.Id));
        Links(all.Where(x => x.GroupId == null || !ids.Contains(x.GroupId)), "    ");
        sb.AppendLine("</DL><p>");
        return sb.ToString();
    }
}
