using System.Globalization;
using System.Text.Json;

namespace LecturePlayer.Data;

/// <summary>نتيجة بحث في يوتيوب: فيديو أو قائمة تشغيل.</summary>
/// <param name="Views">عدد المشاهدات (null = غير معروف).</param>
/// <param name="Uploaded">تاريخ الرفع التقريبي بالتوقيت العالمي (null = غير معروف).</param>
public sealed record YtHit(bool IsPlaylist, string Id, string Url, string Title, string? Channel, long DurationMs,
    long? Views, DateTime? Uploaded, string? Thumb);

/// <summary>
/// البحث في يوتيوب بأداة يوتيوب نفسها (yt-dlp): بلا مفتاح ولا حساب ولا حد يومي مشترك بين المستخدمين.
/// صفحة نتائج يوتيوب بمرشّحاتها (sp) تُقرأ قائمةً مسطّحة: العنوان والقناة والمدة والمشاهدات، بلا روابط تشغيل (سريع).
/// </summary>
public static partial class YtDlp
{
    public enum SearchSort { Relevance = 0, Date = 2, Views = 3 }
    public enum SearchDuration { Any = 0, Short = 1, Long = 2, Medium = 3 }

    public const int SearchPageSize = 20;

    /// <summary>للفحوص الآلية فقط: نتائج جاهزة بدل تشغيل الأداة (الرابط المطلوب، من، إلى).</summary>
    internal static Func<string, int, int, Task<List<YtHit>>>? SmokeSearch;

    /// <summary>
    /// مرشّح يوتيوب (sp) كما يكتبه الموقع: protobuf صغير بـ base64.
    /// الحقل 1 = الترتيب، والحقل 2 = المرشّحات (2 = النوع: 1 فيديو، 3 قائمة تشغيل؛ 3 = المدة).
    /// </summary>
    public static string SearchFilter(bool playlists, SearchSort sort, SearchDuration duration)
    {
        var inner = new List<byte> { 0x10, (byte)(playlists ? 3 : 1) };
        if (!playlists && duration != SearchDuration.Any) { inner.Add(0x18); inner.Add((byte)duration); }
        var b = new List<byte>();
        if (sort != SearchSort.Relevance) { b.Add(0x08); b.Add((byte)sort); }
        b.Add(0x12); b.Add((byte)inner.Count); b.AddRange(inner);
        return Convert.ToBase64String(b.ToArray());
    }

    public static string SearchUrl(string query, bool playlists, SearchSort sort, SearchDuration duration) =>
        "https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(query.Trim()) +
        "&sp=" + Uri.EscapeDataString(SearchFilter(playlists, sort, duration));

    /// <param name="skip">عدد النتائج السابقة (لـ «تحميل المزيد»).</param>
    public static async Task<List<YtHit>> SearchAsync(string query, bool playlists, SearchSort sort, SearchDuration duration,
        int skip, CancellationToken ct)
    {
        string url = SearchUrl(query, playlists, sort, duration);
        int first = skip + 1, last = skip + SearchPageSize;
        if (SmokeSearch != null) return await SmokeSearch(url, first, last);

        var args = new List<string> { "--flat-playlist", "-J", "--playlist-items", $"{first}:{last}",
                                      "--extractor-args", "youtubetab:approximate_date" };
        args.AddRange(CommonArgs());
        AddTarget(args, url);
        var (code, stdout, stderr) = await RunAsync(args, ct, TimeSpan.FromMinutes(2));
        if (string.IsNullOrWhiteSpace(stdout) || !stdout.TrimStart().StartsWith('{'))
            throw new InvalidOperationException(ErrorFrom(stderr, code == 0 ? "لم يرجع يوتيوب نتائج" : "تعذّر البحث"));
        var hits = ParseSearch(stdout);
        // الأداة تكتب ما قرأته حتى لو تعثّرت صفحة لاحقة: النتائج تكفي، والخطأ يُذكر فقط إن لم يرجع شيء
        if (hits.Count == 0 && code != 0) throw new InvalidOperationException(ErrorFrom(stderr, "تعذّر البحث"));
        return hits;
    }

    /// <summary>تحليل ناتج البحث (public عشان يتجرّب لوحده): الفيديوهات وقوائم التشغيل فقط، بلا قنوات ولا بث قادم.</summary>
    public static List<YtHit> ParseSearch(string json)
    {
        var list = new List<YtHit>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array) return list;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in entries.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object) continue;
            string? id = Str(e, "id");
            string? url = Str(e, "url");
            string? title = Str(e, "title");
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(url) || !MediaFiles.IsUrl(url) || string.IsNullOrWhiteSpace(title)) continue;
            if (Str(e, "live_status") == "is_upcoming") continue;
            bool playlist = url.Contains("/playlist?", StringComparison.OrdinalIgnoreCase);
            bool video = url.Contains("/watch?", StringComparison.OrdinalIgnoreCase) || url.Contains("/shorts/", StringComparison.OrdinalIgnoreCase);
            if (!playlist && !video) continue;   // قنوات ووسوم
            if (!seen.Add(id)) continue;

            string? thumb = playlist ? LastThumb(e) : $"https://i.ytimg.com/vi/{id}/mqdefault.jpg";
            long? views = e.TryGetProperty("view_count", out var vc) && vc.ValueKind == JsonValueKind.Number ? vc.GetInt64() : null;
            DateTime? up = e.TryGetProperty("timestamp", out var ts) && ts.ValueKind == JsonValueKind.Number
                ? DateTimeOffset.FromUnixTimeSeconds((long)ts.GetDouble()).UtcDateTime : null;
            list.Add(new YtHit(playlist, id, url, title.Trim(), Str(e, "channel") ?? Str(e, "uploader"), Seconds(e, "duration"), views, up, thumb));
        }
        return list;
    }

    private static string? LastThumb(JsonElement e)
    {
        if (!e.TryGetProperty("thumbnails", out var th) || th.ValueKind != JsonValueKind.Array) return null;
        string? best = null;
        foreach (var t in th.EnumerateArray())
            if (t.ValueKind == JsonValueKind.Object && Str(t, "url") is { } u && u.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) best = u;
        return best;
    }

    // =====================================================================
    //  نصوص العرض
    // =====================================================================

    /// <summary>«120 ألف مشاهدة»، «1.1 مليون مشاهدة».</summary>
    public static string ViewsText(long? views)
    {
        if (views is not long v || v < 0) return "";
        if (v == 0) return "بلا مشاهدات";
        static string N(double x) => x.ToString(x < 10 ? "0.#" : "0", CultureInfo.InvariantCulture);
        if (v >= 1_000_000_000) return N(v / 1e9) + " مليار مشاهدة";
        if (v >= 1_000_000) return N(v / 1e6) + " مليون مشاهدة";
        if (v >= 1000) return N(v / 1e3) + " ألف مشاهدة";
        return v + " مشاهدة";
    }

    /// <summary>«منذ سنة»، «منذ 8 أشهر»، «منذ 3 أيام».</summary>
    public static string AgoText(DateTime? uploadedUtc, DateTime nowUtc)
    {
        if (uploadedUtc is not DateTime u) return "";
        var d = nowUtc - u;
        if (d.TotalDays < 1) return "اليوم";
        int days = (int)d.TotalDays;
        if (days < 7) return days == 1 ? "منذ يوم" : days == 2 ? "منذ يومين" : $"منذ {days} أيام";
        if (days < 30) { int w = days / 7; return w == 1 ? "منذ أسبوع" : w == 2 ? "منذ أسبوعين" : $"منذ {w} أسابيع"; }
        if (days < 365) { int m = Math.Max(1, days / 30); return m == 1 ? "منذ شهر" : m == 2 ? "منذ شهرين" : m <= 10 ? $"منذ {m} أشهر" : $"منذ {m} شهرًا"; }
        int y = days / 365;
        return y == 1 ? "منذ سنة" : y == 2 ? "منذ سنتين" : y <= 10 ? $"منذ {y} سنوات" : $"منذ {y} سنة";
    }
}
