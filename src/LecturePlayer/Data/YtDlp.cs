using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace LecturePlayer.Data;

/// <summary>فيديو واحد من رابط (من غير ما نجيب رابط التشغيل نفسه).</summary>
public sealed record OnlineEntry(string Url, string Title, long DurationMs);

/// <summary>نتيجة قراءة رابط: فيديو واحد أو قائمة تشغيل.</summary>
public sealed record OnlineListing(string? Title, bool IsPlaylist, List<OnlineEntry> Entries);

/// <summary>روابط التشغيل الفعلية (بتنتهي صلاحيتها بعد ساعات، فبنجيبها وقت التشغيل بس).</summary>
/// <param name="IsLive">بث مباشر (يوتيوب لايف…).</param>
/// <param name="ManifestUrl">قايمة البث الرئيسية (HLS master) بكل الجودات، عشان VLC يغيّر الجودة لوحده حسب النت.</param>
public sealed record OnlineStream(string VideoUrl, string? AudioUrl, string? UserAgent, string? Referer, long DurationMs,
    bool IsLive = false, string? ManifestUrl = null, IReadOnlyList<StreamPart>? Parts = null, DateTimeOffset? AvailableAt = null);

/// <summary>جزء من التشغيل (الصورة أو الصوت أو الاتنين) بالصيغة والهيدرز اللي yt-dlp استخدمها بالظبط.</summary>
public sealed record StreamPart(string FormatId, string Url, string Protocol, bool HasVideo, bool HasAudio,
    IReadOnlyDictionary<string, string> Headers, string Description);

/// <summary>
/// التعامل مع yt-dlp (نفس الأداة اللي PotPlayer بيستخدمها لليوتيوب).
/// يوتيوب محتاج كمان Deno (JavaScript runtime) عشان yt-dlp يشتغل كويس.
/// الأدوات بتتحط في %AppData%\LecturePlayer\tools
/// </summary>
public static partial class YtDlp
{
    public const string YtDlpDownloadUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe";
    public const string DenoDownloadUrl = "https://github.com/denoland/deno/releases/latest/download/deno-x86_64-pc-windows-msvc.zip";
    /// <summary>ملف البصمات الرسمي لإصدار yt-dlp نفسه (سطر لكل ملف: «بصمة  اسم»).</summary>
    public const string YtDlpSumsUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/SHA2-256SUMS";

    public static string ToolsDir => Path.Combine(Storage.AppDataDir, "tools");

    /// <summary>
    /// كوكيز المتصفح (firefox / chrome / edge / brave / opera) — بتحل «Sign in to confirm you're not a bot»
    /// والفيديوهات اللي محتاجة تسجيل دخول. فاضي = من غير.
    /// </summary>
    public static string? CookiesBrowser { get; set; }

    /// <summary>طريقة اختيار الصيغة: Best = صورة وصوت منفصلين بأعلى جودة، Muxed = ملف واحد فيه الاتنين (أضمن مع VLC).</summary>
    public enum StreamMode { Best, Muxed }

    /// <summary>إعدادات ثابتة لكل أوامر yt-dlp: إعادة المحاولة، مهلة الاتصال، والكوكيز.</summary>
    private static IEnumerable<string> CommonArgs()
    {
        yield return "--no-warnings";
        yield return "--encoding"; yield return "utf-8";
        yield return "--extractor-retries"; yield return "3";
        yield return "--socket-timeout"; yield return "20";
        if (!string.IsNullOrWhiteSpace(CookiesBrowser))
        {
            yield return "--cookies-from-browser";
            yield return CookiesBrowser.Trim();
        }
    }

    // =====================================================================
    //  تنضيف الروابط
    // =====================================================================

    /// <summary>
    /// بينضّف الرابط قبل ما يروح لـ yt-dlp: مسافات وعلامات تنصيص، ومن غير بروتوكول (www.youtube.com/...)،
    /// وقوائم «Mix» بتاعة يوتيوب (list=RD...) اللي مالهاش آخر ← فيديو لوحده.
    /// </summary>
    /// <summary>
    /// الرابط آخر الأوامر، بعد «--»: نص يبدأ بشرطة لا يُفسَّر خيارًا للأداة (مثل ‎--exec‎ أو ‎--config-locations‎)،
    /// وغير روابط الويب (http/https) يُرفض قبل تشغيلها.
    /// </summary>
    internal static void AddTarget(List<string> args, string url)
    {
        string u = NormalizeUrl(url);
        if (!MediaFiles.IsUrl(u)) throw new InvalidOperationException("رابط غير صالح: يجب أن يبدأ بـ http أو https");
        args.Add("--");
        args.Add(u);
    }

    public static string NormalizeUrl(string url)
    {
        string u = (url ?? "").Trim().Trim('"', '\'', '<', '>', ' ');
        if (u.Length > 0 && !u.Contains("://", StringComparison.Ordinal) &&
            (u.StartsWith("www.", StringComparison.OrdinalIgnoreCase) || u.Contains("youtu", StringComparison.OrdinalIgnoreCase)))
            u = "https://" + u;
        if (!Uri.TryCreate(u, UriKind.Absolute, out var uri)) return u;

        if (uri.Host.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) || uri.Host.Contains("youtu.be", StringComparison.OrdinalIgnoreCase))
        {
            var query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).ToList();
            bool hasVideo = query.Any(q => q.StartsWith("v=", StringComparison.Ordinal)) || uri.Host.Contains("youtu.be", StringComparison.OrdinalIgnoreCase);
            string? list = query.FirstOrDefault(q => q.StartsWith("list=", StringComparison.Ordinal))?[5..];
            // Mix / Radio (RD...) قوايم أوتوماتيك مالهاش آخر: ناخد الفيديو بس
            bool mix = list != null && list.StartsWith("RD", StringComparison.Ordinal);
            query.RemoveAll(q => q.StartsWith("si=", StringComparison.Ordinal) || q.StartsWith("pp=", StringComparison.Ordinal) ||
                                 q.StartsWith("feature=", StringComparison.Ordinal) || q.StartsWith("start_radio=", StringComparison.Ordinal) ||
                                 (mix && hasVideo && (q.StartsWith("list=", StringComparison.Ordinal) || q.StartsWith("index=", StringComparison.Ordinal))));
            var b = new UriBuilder(uri) { Query = string.Join("&", query) };
            u = b.Uri.AbsoluteUri;
        }
        return u;
    }

    // =====================================================================
    //  رسائل الأخطاء بالعربي
    // =====================================================================

    /// <summary>رسالة خطأ yt-dlp ← شرح بالعربي + هل ينفع ينزّل أو لأ.</summary>
    public static (string Message, bool Recoverable) Explain(string raw)
    {
        string r = raw ?? "";
        bool Has(params string[] keys) => keys.Any(k => r.Contains(k, StringComparison.OrdinalIgnoreCase));

        if (Has("confirm your age", "age-restricted", "Sign in to confirm your age"))
            return ("هذا الفيديو يحتاج إلى تسجيل الدخول (للكبار فقط).\nالحل: الإعدادات ← يوتيوب والإنترنت ← «تسجيل الدخول من المتصفح».", false);
        if (Has("Sign in to confirm", "not a bot"))
            return ("يطلب يوتيوب التأكد من أنك لست روبوتًا (يحدث في بعض الشبكات مثل شبكات العمل والمدارس).\n" +
                    "جرّب البرنامج تلقائيًا عدة طرق بديلة ولم تنجح.\n" +
                    "الحل: افتح يوتيوب في Firefox وسجّل الدخول، ثم: الإعدادات ← يوتيوب والإنترنت ← «تسجيل الدخول من المتصفح» ← Firefox.\n" +
                    "(متصفحا Chrome وEdge الحديثان يمنعان البرامج من قراءة تسجيل الدخول، لذا فإن Firefox هو الأضمن.)", false);
        if (Has("Private video"))
            return ("هذا الفيديو خاص (Private) ومتاح لصاحبه فقط.", false);
        if (Has("members-only", "Join this channel", "available to this channel's members"))
            return ("هذا الفيديو لأعضاء القناة المشتركين فقط.", false);
        if (Has("Video unavailable", "has been removed", "no longer available", "This video has been", "account associated with this video has been terminated"))
            return ("حُذف هذا الفيديو أو أنه غير متاح على يوتيوب.", false);
        if (Has("not available in your country", "geo restrict", "geo-restrict"))
            return ("هذا الفيديو غير متاح في بلدك.", false);
        if (Has("not currently live", "is not live", "no live"))
            return ("القناة لا تبث مباشرة الآن. حاول بعد قليل.", true);
        if (Has("live event will begin", "Premieres in", "This live event"))
            return ("هذا البث لم يبدأ بعد.", false);
        if (Has("Unsupported URL"))
            return ("هذا الرابط ليس لصفحة فيها فيديو يعرفه البرنامج.\nإن كانت صفحة فيها فيديو، فافتح الفيديو نفسه وانسخ رابطه.", false);
        if (Has("Unable to download webpage", "getaddrinfo", "timed out", "Connection reset", "Temporary failure in name resolution", "No route to host"))
            return ("مشكلة في الاتصال بالإنترنت. تأكد من أن الإنترنت يعمل وحاول مرة أخرى.", true);
        if (Has("HTTP Error 403", "Forbidden"))
            return ("رفض الموقع الطلب (403). غالبًا تحتاج أداة يوتيوب إلى تحديث: الأدوات ← الإنترنت والمنصات ← تحديث أداة يوتيوب.", true);
        if (Has("Requested format is not available"))
            return ("لا توجد جودة مناسبة لهذا الفيديو. جرّب تغيير الجودة من الأدوات ← الإنترنت والمنصات ← جودة فيديوهات الإنترنت.", true);
        return (r.Length > 0 ? r : "خطأ غير معروف", true);
    }

    /// <summary>أخطاء غالبًا بتتحل بتحديث yt-dlp (يوتيوب غيّر حاجة في الموقع).</summary>
    public static bool MightBeFixedByUpdate(string raw) =>
        new[] { "HTTP Error 403", "HTTP Error 400", "Unable to extract", "nsig", "signature", "Requested format is not available",
                "Precondition check failed", "player", "Failed to extract", "Some formats may be missing", "JavaScript" }
            .Any(k => (raw ?? "").Contains(k, StringComparison.OrdinalIgnoreCase));

    public static bool IsUnsupportedUrl(string raw) => (raw ?? "").Contains("Unsupported URL", StringComparison.OrdinalIgnoreCase);

    public static string? FindYtDlp() => FindTool("yt-dlp.exe");
    public static string? FindDeno() => FindTool("deno.exe");

    private static string? FindTool(string exe)
    {
        var dirs = new List<string> { ToolsDir, AppContext.BaseDirectory };
        dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));
        foreach (string dir in dirs)
        {
            try
            {
                string candidate = Path.Combine(dir.Trim('"'), exe);
                if (File.Exists(candidate)) return candidate;
            }
            catch { /* مسار غلط في PATH */ }
        }
        return null;
    }

    // =====================================================================
    //  قراءة رابط (فيديو أو قائمة تشغيل)
    // =====================================================================

    /// <summary>للفحوص الآلية فقط: قائمة جاهزة بدل تشغيل الأداة (لا يُضبط في التشغيل العادي).</summary>
    internal static Func<string, Task<OnlineListing>>? SmokeListing;

    public static async Task<OnlineListing> ListAsync(string url, bool wholePlaylist, CancellationToken ct)
    {
        if (SmokeListing != null) return await SmokeListing(url);
        var args = new List<string> { "--flat-playlist", "-J" };
        args.AddRange(CommonArgs());
        args.Add(wholePlaylist ? "--yes-playlist" : "--no-playlist");
        AddTarget(args, url);

        var (code, stdout, stderr) = await RunAsync(args, ct, TimeSpan.FromMinutes(3));
        if (code != 0 || string.IsNullOrWhiteSpace(stdout))
        {
            // فيديو واحد ويوتيوب رافض الأداة: نجيب اسمه من يوتيوب مباشرة (oEmbed) ونضيفه — المدة بتتعرف وقت التشغيل
            if (IsBotCheck(stderr) && await OEmbedTitleAsync(url, ct) is { } title)
            {
                Log.Info("added via oEmbed (bot check): " + url);
                return new OnlineListing(null, false, new List<OnlineEntry> { new(NormalizeUrl(url), title, 0) });
            }
            throw new InvalidOperationException(ErrorFrom(stderr, "تعذّرت قراءة الرابط"));
        }

        return ParseListing(stdout, url);
    }

    /// <summary>اسم فيديو يوتيوب من غير أداة يوتيوب (خدمة oEmbed الرسمية). null لو مش فيديو واحد أو فشل.</summary>
    public static async Task<string?> OEmbedTitleAsync(string url, CancellationToken ct)
    {
        string u = NormalizeUrl(url);
        bool single = u.Contains("youtube.com/watch", StringComparison.OrdinalIgnoreCase) && !u.Contains("list=", StringComparison.OrdinalIgnoreCase)
                      || u.Contains("youtu.be/", StringComparison.OrdinalIgnoreCase) || u.Contains("/shorts/", StringComparison.OrdinalIgnoreCase);
        if (!single) return null;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            string json = await http.GetStringAsync("https://www.youtube.com/oembed?format=json&url=" + Uri.EscapeDataString(u), ct);
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("title", out var t) && t.GetString() is { Length: > 0 } title ? title : null;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { Log.Info("oEmbed failed: " + ex.Message); return null; }
    }

    /// <summary>تحليل ناتج yt-dlp -J (public عشان يتجرّب لوحده).</summary>
    public static OnlineListing ParseListing(string json, string originalUrl)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string type = Str(root, "_type") ?? "video";

        if (type == "playlist" && root.TryGetProperty("entries", out var entries) && entries.ValueKind == JsonValueKind.Array)
        {
            var list = new List<OnlineEntry>();
            foreach (var e in entries.EnumerateArray())
            {
                if (e.ValueKind != JsonValueKind.Object) continue;
                if (Str(e, "_type") == "playlist") continue; // تابات القناة وغيرها
                string? title = Str(e, "title");
                if (title is "[Private video]" or "[Deleted video]") continue;

                string? entryUrl = Str(e, "url") ?? Str(e, "webpage_url");
                string? id = Str(e, "id");
                if (string.IsNullOrEmpty(entryUrl) || !MediaFiles.IsUrl(entryUrl))
                    entryUrl = id != null ? "https://www.youtube.com/watch?v=" + id : null;
                if (entryUrl == null) continue;

                list.Add(new OnlineEntry(entryUrl, title ?? id ?? entryUrl, Seconds(e, "duration")));
            }
            return new OnlineListing(Str(root, "title"), true, list);
        }

        // رابط الصفحة يُحفظ في المكتبة ويُسلَّم للأداة لاحقًا: روابط الويب فقط
        string single = new[] { Str(root, "webpage_url"), Str(root, "original_url") }.FirstOrDefault(MediaFiles.IsUrl) ?? originalUrl;
        return new OnlineListing(null, false, new List<OnlineEntry>
        {
            new(single, Str(root, "title") ?? single, Seconds(root, "duration"))
        });
    }

    // =====================================================================
    //  روابط التشغيل
    // =====================================================================

    /// <param name="maxHeight">أعلى جودة (720 / 1080 ...)، 0 = أعلى جودة متاحة</param>
    public static async Task<OnlineStream> ResolveAsync(string url, int maxHeight, CancellationToken ct, StreamMode mode = StreamMode.Best)
    {
        // proto: يفضّل https العادي على m3u8 (VLC بيشغّله أسهل)، وh264/m4a لأنهم أضمن مع VLC
        // الصوت: من غير تفضيل m4a — yt-dlp بيختار أحسن صوت متاح (غالبًا opus زي PotPlayer)، وVLC بيشغّله عادي
        string sort = (maxHeight > 0 ? $"res:{maxHeight}," : "") + "proto,vcodec:h264" + (mode == StreamMode.Muxed ? ",acodec:m4a" : "");
        return await ResolveFormatAsync(url, mode == StreamMode.Muxed ? "b/bv*+ba" : "bv*+ba/b", sort, ct);
    }

    /// <summary>
    /// بث مباشر: ملف واحد (صورة وصوت مع بعض) بحد أقصى 30 صورة في الثانية.
    /// بث الحرم على يوتيوب بييجي 60 صورة في الثانية، وده بيتقل على فك الفيديو فالصورة تقف والصوت يكمّل.
    /// </summary>
    public static Task<OnlineStream> ResolveLiveAsync(string url, int maxHeight, CancellationToken ct)
    {
        // بث يوتيوب بييجي صورة لوحدها وصوت لوحده. الصيغة دي موجودة دايمًا (مفيش «جودة مش متاحة»)،
        // والتشغيل نفسه بيبقى من «القايمة الرئيسية» للبث (manifest) عشان المشغل يزامن الصورة والصوت.
        int h = maxHeight > 0 ? maxHeight : 720;
        return ResolveFormatAsync(url, "bv*+ba/b", $"res:{h},fps:30,vcodec:h264", ct);
    }

    /// <summary>رابط جديد لنفس الصيغة بالظبط (بيستخدمه الوسيط لما يوتيوب يرفض الرابط القديم في النص).</summary>
    public static async Task<OnlineStream> ResolveFormatAsync(string url, string format, string? sort, CancellationToken ct, bool forceIpv4 = false)
    {
        var args = new List<string> { "-j", "--no-playlist", "-f", format };
        if (forceIpv4) args.Add("--force-ipv4"); // الرابط يتربط بعنوان IPv4 (والوسيط بيتصل بـ IPv4)
        if (!string.IsNullOrEmpty(sort)) { args.Add("-S"); args.Add(sort); }
        args.AddRange(CommonArgs().Where(a => a != "--no-warnings")); // تحذيرات يوتيوب مهمة هنا (بتتسجل)
        AddTarget(args, url);

        var (code, stdout, stderr) = await RunAsync(args, ct, TimeSpan.FromSeconds(90));
        var warnings = stderr.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("WARNING", StringComparison.Ordinal)).Take(6).ToList();
        if (warnings.Count > 0) Log.Info("yt-dlp warnings:\n    " + string.Join("\n    ", warnings));
        if (code != 0 || string.IsNullOrWhiteSpace(stdout))
            throw new InvalidOperationException(ErrorFrom(stderr, "تعذّر جلب الفيديو"));

        return ParseStream(stdout);
    }

    /// <summary>تحليل ناتج yt-dlp -j (public عشان يتجرّب لوحده).</summary>
    public static OnlineStream ParseStream(string json)
    {
        using var doc = ParseFirstJson(json);
        var root = doc.RootElement;

        string? videoUrl = null, audioUrl = null;
        var parts = new List<StreamPart>();
        if (root.TryGetProperty("requested_formats", out var formats) && formats.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in formats.EnumerateArray())
            {
                string? u = StreamUrl(f, "url");
                if (u == null) continue;
                bool hasVideo = Str(f, "vcodec") is { } vc && vc != "none";
                if (hasVideo && videoUrl == null) videoUrl = u;
                else if (!hasVideo && audioUrl == null) audioUrl = u;
                parts.Add(PartFrom(f, root, u));
            }
        }
        if (videoUrl == null && StreamUrl(root, "url") is { } single)
        {
            videoUrl = single;
            parts.Add(PartFrom(root, root, single));
        }
        if (videoUrl == null) throw new InvalidOperationException("لم تُرجع أداة يوتيوب رابط تشغيل");

        string? userAgent = null, referer = null;
        if (root.TryGetProperty("http_headers", out var headers) && headers.ValueKind == JsonValueKind.Object)
        {
            userAgent = Str(headers, "User-Agent");
            referer = Str(headers, "Referer");
        }
        bool isLive = root.TryGetProperty("is_live", out var live) && live.ValueKind == JsonValueKind.True;
        string? manifest = StreamUrl(root, "manifest_url");
        if (manifest == null && formats.ValueKind == JsonValueKind.Array)
            foreach (var f in formats.EnumerateArray())
                if (StreamUrl(f, "manifest_url") is { } m) { manifest = m; break; }
        // يوتيوب بقى بيفرض انتظار مدة الإعلان قبل ما الرابط يشتغل (available_at)؛ قبلها أي طلب بيترفض 403
        long availableAt = 0;
        foreach (var src in new[] { root }.Concat(formats.ValueKind == JsonValueKind.Array ? formats.EnumerateArray() : Enumerable.Empty<JsonElement>()))
            if (src.TryGetProperty("available_at", out var at) && at.ValueKind == JsonValueKind.Number && at.TryGetInt64(out var t))
                availableAt = Math.Max(availableAt, t);
        DateTimeOffset? available = availableAt > 0 ? DateTimeOffset.FromUnixTimeSeconds(availableAt) : null;
        return new OnlineStream(videoUrl, audioUrl, userAgent, referer, Seconds(root, "duration"), isLive, manifest, parts, available);
    }

    /// <summary>
    /// رابط تشغيل من ناتج الأداة: بث شبكة فقط (http/https/rtmp…). مستخرِج عام قد يُرجع ما في الصفحة كما هو
    /// (file:// أو smb:// أو مسار شبكي)، وتسليمه للمشغّل يقرأ ملفات الجهاز أو يتصل بمشاركة ويندوز ببيانات الدخول.
    /// </summary>
    private static string? StreamUrl(JsonElement e, string name)
    {
        string? u = Str(e, name);
        if (u == null) return null;
        if (M3u.IsAllowedUrl(u)) return u;
        Log.Info("yt-dlp: ignored a non-network stream url (" + (Uri.TryCreate(u, UriKind.Absolute, out var x) ? x.Scheme : "?") + ")");
        return null;
    }

    private static StreamPart PartFrom(JsonElement f, JsonElement root, string url)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var src in new[] { root, f }) // هيدرز الصيغة نفسها بتكسب
        {
            if (src.TryGetProperty("http_headers", out var h) && h.ValueKind == JsonValueKind.Object)
                foreach (var p in h.EnumerateObject())
                    if (p.Value.ValueKind == JsonValueKind.String) headers[p.Name] = p.Value.GetString()!;
        }
        string vcodec = Str(f, "vcodec") ?? "", acodec = Str(f, "acodec") ?? "";
        bool hasVideo = vcodec != "none" && vcodec != "";
        bool hasAudio = acodec != "none" && acodec != "";
        if (!hasVideo && !hasAudio) { hasVideo = true; hasAudio = true; } // صيغة من غير بيانات: نعتبرها كاملة
        string desc = $"{Str(f, "format_id")} {Str(f, "protocol")} {vcodec}/{acodec} {(f.TryGetProperty("height", out var hh) && hh.ValueKind == JsonValueKind.Number ? hh.GetInt32() + "p" : "")}";
        return new StreamPart(Str(f, "format_id") ?? "", url, Str(f, "protocol") ?? "", hasVideo, hasAudio, headers, desc.Trim());
    }

    // =====================================================================
    //  تنزيل وتحديث الأدوات
    // =====================================================================

    public static async Task DownloadToolsAsync(bool includeDeno, IProgress<string> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(ToolsDir);
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("LecturePlayer/1.2");

        await DownloadFileAsync(http, YtDlpDownloadUrl, Path.Combine(ToolsDir, "yt-dlp.exe"), "yt-dlp", progress, ct,
            new Checksum(YtDlpSumsUrl, "yt-dlp.exe"));

        if (includeDeno)
        {
            string zip = Path.Combine(ToolsDir, "deno.zip");
            await DownloadFileAsync(http, DenoDownloadUrl, zip, "الأداة المساعدة", progress, ct, new Checksum(DenoDownloadUrl + ".sha256sum", null));
            progress.Report("جارٍ تجهيز الأداة المساعدة…");
            using (var archive = ZipFile.OpenRead(zip))
            {
                var entry = archive.Entries.FirstOrDefault(e => e.Name.Equals("deno.exe", StringComparison.OrdinalIgnoreCase))
                            ?? throw new InvalidOperationException("ملف Deno المضغوط لا يحتوي على deno.exe");
                entry.ExtractToFile(Path.Combine(ToolsDir, "deno.exe"), overwrite: true);
            }
            File.Delete(zip);
        }
        progress.Report("الأدوات جاهزة ✓");
    }

    /// <summary>
    /// بصمة SHA-256 المنتظرة لملف يُنزَّل: ثابتة (<paramref name="Sha256"/>)، أو تُقرأ من ملف بصمات رسمي
    /// (<paramref name="SumsUrl"/>: سطر فيه <paramref name="FileName"/>، أو ملف فيه بصمة واحدة حين يكون الاسم null).
    /// </summary>
    internal sealed record Checksum(string? SumsUrl, string? FileName, string? Sha256 = null);

    /// <summary>البصمة (64 رقمًا ست عشريًّا) من نص ملف بصمات: سطر الملف المطلوب، أو البصمة الوحيدة في النص. null إن لم توجد بلا لبس.</summary>
    internal static string? HashFromSums(string text, string? fileName)
    {
        var rx = new System.Text.RegularExpressions.Regex(@"(?<![0-9A-Fa-f])[0-9A-Fa-f]{64}(?![0-9A-Fa-f])");
        if (fileName != null)
        {
            foreach (string line in text.Split('\n'))
            {
                var m = rx.Match(line);
                if (!m.Success) continue;
                // «بصمة  اسم» أو «بصمة *اسم»: الاسم كاملًا لا جزءًا من اسم آخر (yt-dlp.exe لا yt-dlp_x86.exe)
                string name = line[(m.Index + m.Length)..].Trim().TrimStart('*').Trim();
                if (string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase)) return m.Value.ToLowerInvariant();
            }
            return null;
        }
        var all = rx.Matches(text).Select(m => m.Value.ToLowerInvariant()).Distinct().ToList();
        return all.Count == 1 ? all[0] : null;
    }

    private static async Task<string?> ExpectedHashAsync(HttpClient http, Checksum sum, string label, CancellationToken ct)
    {
        if (sum.Sha256 != null) return sum.Sha256.ToLowerInvariant();
        if (sum.SumsUrl == null) return null;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(30));
            using var r = await http.GetAsync(sum.SumsUrl, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            r.EnsureSuccessStatusCode();
            if (r.Content.Headers.ContentLength is > 1_000_000) return null;
            string text = await r.Content.ReadAsStringAsync(cts.Token);
            string? hash = HashFromSums(text, sum.FileName);
            if (hash == null) Log.Info($"download {label}: no checksum for it in the official list — not verified");
            return hash;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            // ملف البصمات غير متاح الآن: التنزيل يكمل بلا مطابقة (يُسجَّل) — انقطاعه لا يعطّل الأداة
            Log.Info($"download {label}: checksum list unavailable ({ex.Message}) — not verified");
            return null;
        }
    }

    internal static async Task<string> Sha256OfFileAsync(string file, CancellationToken ct)
    {
        await using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true);
        return Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(fs, ct)).ToLowerInvariant();
    }

    /// <param name="sum">
    /// بصمة رسمية يُطابَق بها الملف قبل اعتماده: عدم التطابق ← إعادة التنزيل مرة، ثم رفض الملف (لا يُشغَّل برنامج منزَّل
    /// لا يطابق ما نشره صاحبه: تنزيل مبتور أو معدَّل في الطريق).
    /// </param>
    internal static async Task DownloadFileAsync(HttpClient http, string url, string target, string label,
        IProgress<string> progress, CancellationToken ct, Checksum? sum = null)
    {
        string? expected = sum == null ? null : await ExpectedHashAsync(http, sum, label, ct);
        for (int attempt = 1; ; attempt++)
        {
            string tmp = await DownloadToTempAsync(http, url, target, label, progress, ct);
            try
            {
                if (expected != null)
                {
                    string actual = await Sha256OfFileAsync(tmp, ct);
                    if (actual != expected)
                    {
                        Log.Info($"download {label}: sha256 mismatch (attempt {attempt}) expected {expected[..12]}… got {actual[..12]}…");
                        if (attempt < 2) continue;
                        throw new InvalidDataException($"الملف المنزَّل ({label}) لا يطابق بصمته الرسمية، فلم يُستعمل. حاول مرة أخرى لاحقًا.");
                    }
                }
                File.Move(tmp, target, overwrite: true);
                return;
            }
            finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
        }
    }

    private static async Task<string> DownloadToTempAsync(HttpClient http, string url, string target, string label,
        IProgress<string> progress, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        long? total = response.Content.Headers.ContentLength;

        // اسم مؤقت فريد: تنزيلان لنفس الملف لا يتصادمان، وبقايا تنزيل منقطع لا تمنع التالي
        string tmp = $"{target}.{Guid.NewGuid():N}.download";
        bool ok = false;
        try
        {
            await using (var input = await response.Content.ReadAsStreamAsync(ct))
            await using (var output = File.Create(tmp))
            {
                var buffer = new byte[81920];
                long done = 0;
                int lastPercent = -1, read;
                while ((read = await input.ReadAsync(buffer, ct)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), ct);
                    done += read;
                    int percent = total > 0 ? (int)(done * 100 / total.Value) : -1;
                    if (percent != lastPercent)
                    {
                        lastPercent = percent;
                        progress.Report(percent >= 0 ? $"جارٍ تنزيل {label}… {percent}%" : $"جارٍ تنزيل {label}… {done / 1_048_576} ميجابايت");
                    }
                }
            }
            ok = true;
            return tmp;
        }
        finally { if (!ok) try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
    }

    // =====================================================================
    //  تنزيل للمشاهدة من غير نت
    // =====================================================================

    /// <summary>
    /// بينزّل الفيديو في outDir ويرجّع مسار الملف النهائي.
    /// الصورة والصوت بيتنزلوا منفصلين وffmpeg بيدمجهم (عشان كده محتاجين ffmpeg).
    /// </summary>
    public static async Task<string> DownloadVideoAsync(string url, string outDir, int maxHeight,
        IProgress<int> percent, CancellationToken ct)
    {
        string exe = FindYtDlp() ?? throw new FileNotFoundException("أداة يوتيوب غير موجودة");
        Directory.CreateDirectory(outDir);
        string sort = maxHeight > 0 ? $"res:{maxHeight},vcodec:h264,acodec:m4a" : "vcodec:h264,acodec:m4a";
        var args = new List<string>
        {
            "--no-playlist", "--newline",
            "-f", "bv*+ba/b", "-S", sort, "--merge-output-format", "mp4",
            "-o", Path.Combine(outDir, "%(title).120B [%(id)s].%(ext)s"),
            "--print", "after_move:filepath"
        };
        args.AddRange(CommonArgs());
        if (Directory.Exists(Tools.FfmpegDir)) { args.Add("--ffmpeg-location"); args.Add(Tools.FfmpegDir); }
        AddTarget(args, url);

        var r = await ProcessRunner.RunAsync(exe, args, TimeSpan.FromHours(3), ct, line =>
        {
            int? p = ParseDownloadPercent(line);
            if (p.HasValue) percent.Report(p.Value);
        });
        string? file = r.StdOut.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0 && File.Exists(l));
        if (r.ExitCode != 0 || file == null)
            throw new InvalidOperationException(ErrorFrom(r.StdErr, "تعذّر تنزيل الفيديو"));
        return file;
    }

    /// <summary>«[download]  45.3% of 120MiB» ← 45.</summary>
    public static int? ParseDownloadPercent(string line)
    {
        if (!line.StartsWith("[download]", StringComparison.Ordinal)) return null;
        int pct = line.IndexOf('%');
        if (pct < 0) return null;
        int start = pct - 1;
        while (start >= 0 && (char.IsDigit(line[start]) || line[start] == '.')) start--;
        string num = line.Substring(start + 1, pct - start - 1);
        return double.TryParse(num, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v)
            ? (int)Math.Clamp(v, 0, 100) : null;
    }

    /// <summary>yt-dlp -U (يوتيوب بيغيّر حاجات كتير، فالتحديث بيحل أغلب المشاكل).</summary>
    public static async Task<string> UpdateAsync(CancellationToken ct)
    {
        var (_, stdout, stderr) = await RunAsync(new[] { "-U", "--encoding", "utf-8" }, ct, TimeSpan.FromMinutes(3));
        string text = (stdout + "\n" + stderr).Trim();
        return text.Length > 0 ? text : "تم";
    }

    // =====================================================================
    //  تشغيل yt-dlp
    // =====================================================================

    /// <summary>
    /// أداة يوتيوب نفسها بتسحب الفيديو وتكتبه على stdout (نفس طريقة التنزيل بالظبط: بتستنى وقت الإتاحة،
    /// وبتتعامل مع أي حماية جديدة من يوتيوب). الوسيط بيمرره للمشغل وهو بيتسحب، من غير ما يتحفظ على الجهاز.
    /// </summary>
    public static Process StartPipe(string url, string format)
    {
        string exe = FindYtDlp() ?? throw new FileNotFoundException("أداة يوتيوب غير موجودة");
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (string a in new[] { "-f", format, "-o", "-", "--no-part", "--no-playlist", "--quiet", "--no-progress" }) psi.ArgumentList.Add(a);
        foreach (string a in CommonArgs()) psi.ArgumentList.Add(a);
        if (_botWorkaround is { } w) foreach (string a in w) psi.ArgumentList.Add(a);
        psi.ArgumentList.Add(NormalizeUrl(url));
        string path = Environment.GetEnvironmentVariable("PATH") ?? "";
        psi.Environment["PATH"] = ToolsDir + Path.PathSeparator + AppContext.BaseDirectory + Path.PathSeparator + path;
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        var process = new Process { StartInfo = psi };
        process.Start();
        _ = Task.Run(async () =>
        {
            try
            {
                string err = await process.StandardError.ReadToEndAsync();
                if (!string.IsNullOrWhiteSpace(err)) Log.Info("yt-dlp pipe: " + err.Trim()[..Math.Min(err.Trim().Length, 600)]);
            }
            catch { }
        });
        return process;
    }

    // =====================================================================
    //  «Sign in to confirm you're not a bot»
    // =====================================================================

    /// <summary>يوتيوب طالب يتأكد إن الطلب مش من روبوت (بيحصل على شبكات المدارس والشركات وبعض الـ IPs).</summary>
    public static bool IsBotCheck(string stderr) =>
        stderr.Contains("Sign in to confirm", StringComparison.OrdinalIgnoreCase) && stderr.Contains("bot", StringComparison.OrdinalIgnoreCase);

    /// <summary>الطريقة اللي نجحت مع فحص الروبوت في الجلسة دي (بتتجرّب الأول المرة الجاية).</summary>
    private static string[]? _botWorkaround;

    /// <summary>لما البرنامج يلاقي المتصفح اللي تسجيل الدخول منه حل المشكلة (عشان يتحفظ في الإعدادات).</summary>
    public static event Action<string>? CookiesBrowserFound;

    /// <summary>
    /// الطرق البديلة بالترتيب: «عملاء» تانيين من يوتيوب (تطبيق النظارة، التليفزيون، الموبايل) غالبًا مش بيطلبوا الفحص ده،
    /// وبعدين تسجيل دخولك من المتصفحات اللي على الجهاز (Firefox الأول لأنه الأضمن على ويندوز).
    /// </summary>
    private static IEnumerable<(string Name, string[] Args)> BotWorkarounds()
    {
        yield return ("android_vr", new[] { "--extractor-args", "youtube:player_client=android_vr" });
        yield return ("tv_simply", new[] { "--extractor-args", "youtube:player_client=tv_simply" });
        yield return ("mweb", new[] { "--extractor-args", "youtube:player_client=mweb" });
        if (!string.IsNullOrWhiteSpace(CookiesBrowser)) yield break; // المستخدم مختار متصفح بالفعل
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var browsers = new (string Name, string Profile)[]
        {
            ("firefox", Path.Combine(appData, "Mozilla", "Firefox", "Profiles")),
            ("edge", Path.Combine(local, "Microsoft", "Edge", "User Data")),
            ("chrome", Path.Combine(local, "Google", "Chrome", "User Data")),
            ("brave", Path.Combine(local, "BraveSoftware", "Brave-Browser", "User Data")),
        };
        foreach (var (name, profile) in browsers)
            if (Directory.Exists(profile))
                yield return ("cookies:" + name, new[] { "--cookies-from-browser", name });
    }

    /// <summary>
    /// بيشغّل الأداة، ولو يوتيوب طلب «أكّد إنك مش روبوت» بيجرّب الطرق البديلة لوحده (من غير ما يسأل المستخدم)
    /// ويفتكر اللي نجحت.
    /// </summary>
    private static async Task<(int Code, string StdOut, string StdErr)> RunAsync(
        IEnumerable<string> args, CancellationToken ct, TimeSpan timeout)
    {
        var list = args.ToList();
        if (list.Contains("-U")) return await RunOnceAsync(list, ct, timeout);

        if (_botWorkaround is { } known)
        {
            var r = await RunOnceAsync(WithExtra(list, known), ct, timeout);
            if (!IsBotCheck(r.StdErr)) return r;
            _botWorkaround = null;
        }
        var first = await RunOnceAsync(list, ct, timeout);
        if (!IsBotCheck(first.StdErr)) return first;

        Log.Info("youtube bot check — trying workarounds");
        foreach (var (name, extra) in BotWorkarounds())
        {
            ct.ThrowIfCancellationRequested();
            var r = await RunOnceAsync(WithExtra(list, extra), ct, timeout);
            if (r.Code == 0 && !IsBotCheck(r.StdErr))
            {
                Log.Info("youtube bot check passed with: " + name);
                _botWorkaround = extra;
                if (name.StartsWith("cookies:", StringComparison.Ordinal))
                {
                    CookiesBrowser = name[8..];
                    CookiesBrowserFound?.Invoke(CookiesBrowser);
                }
                return r;
            }
            Log.Info($"youtube bot workaround {name} failed: {FirstErrorLine(r.StdErr)}");
        }
        return first;
    }

    private static string FirstErrorLine(string stderr) =>
        stderr.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("ERROR", StringComparison.Ordinal)) is { } e
            ? e[..Math.Min(e.Length, 200)] : "";

    private static List<string> WithExtra(List<string> args, string[] extra)
    {
        // الإضافات قبل الرابط (آخر حاجة في الأوامر)
        // قبل «--» إن وُجد: ما بعده يُقرأ روابط لا خيارات (كانت الإضافات تقع بعده فتُعامَل روابط وتفشل الطرق البديلة كلها)
        var r = new List<string>(args);
        int at = r.LastIndexOf("--");
        r.InsertRange(at >= 0 ? at : Math.Max(0, r.Count - 1), extra);
        return r;
    }

    private static async Task<(int Code, string StdOut, string StdErr)> RunOnceAsync(
        IEnumerable<string> args, CancellationToken ct, TimeSpan timeout)
    {
        string exe = FindYtDlp() ?? throw new FileNotFoundException("أداة يوتيوب غير موجودة");

        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (string a in args) psi.ArgumentList.Add(a);

        // عشان yt-dlp يلاقي deno.exe اللي في فولدر الأدوات
        string path = Environment.GetEnvironmentVariable("PATH") ?? "";
        psi.Environment["PATH"] = ToolsDir + Path.PathSeparator + AppContext.BaseDirectory + Path.PathSeparator + path;
        psi.Environment["PYTHONIOENCODING"] = "utf-8";

        using var process = new Process { StartInfo = psi };
        process.Start();
        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            if (ct.IsCancellationRequested) throw;
            throw new TimeoutException("استغرقت أداة يوتيوب وقتًا طويلًا ولم تستجب — حاول مرة أخرى أو حدّث الأداة");
        }

        return (process.ExitCode, await stdoutTask, await stderrTask);
    }

    /// <summary>yt-dlp -j بيطلع JSON في سطر لكل فيديو؛ لو جه أكتر من سطر ناخد أول واحد.</summary>
    private static JsonDocument ParseFirstJson(string json)
    {
        string text = json.Trim();
        try { return JsonDocument.Parse(text); }
        catch (JsonException)
        {
            string first = text.Split('\n', StringSplitOptions.RemoveEmptyEntries)[0];
            return JsonDocument.Parse(first);
        }
    }

    private static string ErrorFrom(string stderr, string fallback)
    {
        var line = stderr.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("ERROR", StringComparison.OrdinalIgnoreCase));
        return line ?? (string.IsNullOrWhiteSpace(stderr) ? fallback : stderr.Trim().Split('\n')[^1].Trim());
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long Seconds(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? (long)(v.GetDouble() * 1000) : 0;
}
