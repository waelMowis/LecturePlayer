using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace LecturePlayer.Data;

/// <summary>
/// دليل التلفزيون المفتوح حسب البلد من مشروع iptv-org (قنوات مجانية متاحة للعامة، بلا قنوات البالغين):
/// قائمة البلد تُجلب مرة كل 6 ساعات (ومحفوظة على القرص يومًا)، ثم فحص سريع لكل رابط يرتّب ما يستجيب أولًا.
/// </summary>
public static class IptvOrg
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly HttpClient Probe = new() { Timeout = TimeSpan.FromSeconds(6) };
    private static readonly Dictionary<string, (DateTime At, List<LiveChannel> Items)> Cache = new();
    private static readonly Regex Attr = new("([\\w-]+)=\"([^\"]*)\"", RegexOptions.Compiled);
    private static readonly Regex Noise = new(@"\s*(\(\d{3,4}[pi]\)|\[[^\]]*\])", RegexOptions.Compiled);

    public static string Dir { get; set; } = Path.Combine(Storage.AppDataDir, "live", "iptv");

    /// <summary>للفحص: نص قائمة بدل الإنترنت.</summary>
    internal static string? SmokeText;

    /// <summary>تصنيفات iptv-org بأسماء تصنيفات «مسار» (ليعمل فلتر التصنيف على التلفزيون كالراديو).</summary>
    private static readonly Dictionary<string, string> Categories = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Religious"] = "قرآن، إسلامي", ["News"] = "أخبار", ["Sports"] = "رياضة", ["Music"] = "موسيقى",
        ["General"] = "برامج", ["Entertainment"] = "برامج", ["Culture"] = "برامج", ["Documentary"] = "برامج",
        ["Education"] = "برامج", ["Kids"] = "أطفال", ["Business"] = "أخبار، اقتصاد", ["Series"] = "مسلسلات", ["Movies"] = "أفلام",
        ["Cooking"] = "طبخ", ["Lifestyle"] = "منوعات", ["Travel"] = "منوعات", ["Science"] = "برامج", ["Weather"] = "أخبار"
    };

    public static async Task<List<LiveChannel>> CountryAsync(string code, string countryName, CancellationToken ct)
    {
        code = code.Trim().ToLowerInvariant();
        if (code.Length != 2) return new();
        if (Cache.TryGetValue(code, out var hit) && DateTime.UtcNow - hit.At < TimeSpan.FromHours(6)) return hit.Items;
        string file = Path.Combine(Dir, code + ".m3u");
        string? text = SmokeText;
        if (text == null && File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromDays(1))
            text = await File.ReadAllTextAsync(file, ct);
        if (text == null)
        {
            text = await Http.GetStringAsync($"https://iptv-org.github.io/iptv/countries/{code}.m3u", ct);
            try { Directory.CreateDirectory(Dir); await File.WriteAllTextAsync(file, text, ct); } catch { }
        }
        var list = Parse(text, countryName);
        if (SmokeText == null) Cache[code] = (DateTime.UtcNow, list);
        return list;
    }

    /// <summary>
    /// قائمة البلد: القنوات التي تحتاج Referer أو User-Agent (EXTVLCOPT) تُعرض وتُشغَّل بهما (مثل قنوات rotana.net)،
    /// وما يحتاج خيارات أخرى أو للبالغين لا يُعرض. «المحجوبة جغرافيًا» تُعرض: كثير منها يعمل داخل المنطقة،
    /// وفحص الرابط من جهاز المستخدم يضع ما لا يستجيب آخرًا بعلامة ⚠. والاسم بلا «(1080p)» و«[Not 24/7]» و«[Geo-blocked]».
    /// </summary>
    internal static List<LiveChannel> Parse(string text, string countryName)
    {
        var list = new List<LiveChannel>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? name = null, logo = null, group = null, referrer = null, userAgent = null;
        bool skip = false;
        var quality = new Dictionary<string, string>();
        foreach (string raw in text.Replace("\r", "").Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("#EXTINF", StringComparison.OrdinalIgnoreCase))
            {
                logo = group = null;
                foreach (Match m in Attr.Matches(line))
                {
                    string key = m.Groups[1].Value.ToLowerInvariant();
                    if (key == "tvg-logo") logo = m.Groups[2].Value;
                    else if (key == "group-title") group = m.Groups[2].Value;
                }
                int q = line.LastIndexOf('"');
                int comma = line.IndexOf(',', q >= 0 ? q : 0);
                name = comma >= 0 ? line[(comma + 1)..].Trim() : null;
                skip = name == null
                    || (group ?? "").Contains("XXX", StringComparison.OrdinalIgnoreCase) || (group ?? "").Contains("Adult", StringComparison.OrdinalIgnoreCase);
                referrer = userAgent = null;
                continue;
            }
            if (line.StartsWith("#EXTVLCOPT", StringComparison.OrdinalIgnoreCase) || line.StartsWith("#KODIPROP", StringComparison.OrdinalIgnoreCase))
            {
                if (!M3u.TakeOption(line, ref referrer, ref userAgent)) skip = true;
                continue;
            }
            if (line.StartsWith('#')) continue;
            if (!skip && name != null && M3u.IsAllowedUrl(line) && seen.Add(line))
            {
                var cats = (group ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(c => !c.Equals("Undefined", StringComparison.OrdinalIgnoreCase)).ToList();
                var ar = cats.Select(c => Categories.TryGetValue(c, out var a) ? a : null).Where(a => a != null).Distinct().ToList();
                string clean = Noise.Replace(name, "").Trim();
                var res = Regex.Match(name, @"\((\d{3,4}[pi])\)");
                if (res.Success) quality[line] = res.Groups[1].Value;
                list.Add(new LiveChannel
                {
                    Id = "iptv:" + Hash(line),
                    Name = clean.Length > 0 ? clean : name,
                    Url = line,
                    Kind = LiveKind.Tv,
                    Group = ar.Count > 0 ? $"{countryName} · {ar[0]!.Split('،')[0].Trim()}" : countryName,
                    Tags = string.Join("، ", ar.Concat(cats)),
                    Logo = string.IsNullOrWhiteSpace(logo) ? null : logo,
                    Referrer = referrer, UserAgent = userAgent,
                    InfoUpdatedUtc = DateTime.UtcNow
                });
            }
            name = logo = group = referrer = userAgent = null;
            skip = false;
        }
        // نفس القناة بأكثر من رابط (روتانا: 540p عام و1080p من موقعها): الجودة بجانب الاسم ليفرّق بينهما
        foreach (var same in list.GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            foreach (var c in same)
                if (quality.TryGetValue(c.Url, out var q)) c.Name += " · " + q;
        return list;
    }

    /// <summary>ترويسات القناة (Referer و User-Agent) على طلب HTTP: فحص الرابط والتسجيل كما يرسلها VLC.</summary>
    internal static void AddHeaders(HttpRequestMessage req, LiveChannel c)
    {
        if (c.Referrer is { Length: > 0 } r) req.Headers.TryAddWithoutValidation("Referer", r);
        if (c.UserAgent is { Length: > 0 } ua) { req.Headers.UserAgent.Clear(); req.Headers.TryAddWithoutValidation("User-Agent", ua); }
    }

    private static string Hash(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s)), 0, 8).ToLowerInvariant();

    /// <summary>فحص سريع: هل يستجيب رابط البث الآن؟ (ست ثوانٍ، بلا تنزيل البث)</summary>
    public static async Task<bool> AliveAsync(LiveChannel c, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, c.Url);
            AddHeaders(req, c);
            using var resp = await Probe.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            return (int)resp.StatusCode < 400;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { return false; }
    }
}
