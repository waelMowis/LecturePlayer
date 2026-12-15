using System.Security.Cryptography;
using System.Text;

namespace LecturePlayer.Data;

/// <summary>
/// شعارات القنوات محفوظة على القرص (AppData/live/logos): تظهر فورًا في المرة التالية بلا انتظار الإنترنت،
/// ولا تُجلب ثانية مع كل فتح (صفحة القنوات InPrivate بلا ذاكرة). أربعة تنزيلات معًا على الأكثر، والملف حتى 512 ك.ب.
/// </summary>
public static class LiveLogos
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private static readonly SemaphoreSlim Gate = new(4);
    private static readonly HashSet<string> Pending = new();
    /// <summary>روابط فشلت في هذه الجلسة: لا تُطلب ثانية.</summary>
    private static readonly HashSet<string> Failed = new();
    private static readonly string[] Exts = { ".png", ".jpg", ".gif", ".webp", ".ico", ".svg" };
    private const int MaxBytes = 512 * 1024;

    public static string Dir { get; set; } = Path.Combine(Storage.AppDataDir, "live", "logos");

    private static string Key(string url)
    {
        var h = SHA1.HashData(Encoding.UTF8.GetBytes(url.Trim()));
        return Convert.ToHexString(h, 0, 10).ToLowerInvariant();
    }

    /// <summary>الملف المحفوظ لهذا الرابط إن وُجد.</summary>
    public static string? Cached(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        string k = Key(url);
        foreach (var e in Exts)
        {
            string p = Path.Combine(Dir, k + e);
            if (File.Exists(p)) return p;
        }
        return null;
    }

    public static bool IsWebUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);

    /// <summary>ينزّل الشعار في الخلفية (مرة واحدة)، و<paramref name="done"/> بعد حفظه.</summary>
    public static void Fetch(string url, Action? done)
    {
        if (!IsWebUrl(url)) return;
        lock (Pending) { if (Failed.Contains(url) || !Pending.Add(url)) return; }
        _ = Task.Run(async () =>
        {
            bool ok = false;
            await Gate.WaitAsync();
            try { ok = await DownloadAsync(url) != null; }
            catch (Exception ex) { Log.Info("live logo: " + ex.Message); }
            finally
            {
                Gate.Release();
                lock (Pending) { Pending.Remove(url); if (!ok) Failed.Add(url); }
            }
            if (ok) done?.Invoke();
        });
    }

    /// <summary>الملف من القرص، وإلا ينزّله الآن ويحفظه.</summary>
    public static async Task<string?> GetAsync(string url)
    {
        if (Cached(url) is { } hit) return hit;
        if (!IsWebUrl(url)) return null;
        lock (Pending) if (Failed.Contains(url)) return null;
        try { return await DownloadAsync(url); }
        catch { lock (Pending) Failed.Add(url); return null; }
    }

    private static async Task<string?> DownloadAsync(string url)
    {
        if (Cached(url) is { } hit) return hit;
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        if (!resp.IsSuccessStatusCode || resp.Content.Headers.ContentLength > MaxBytes) return null;
        var bytes = await resp.Content.ReadAsByteArrayAsync();
        if (bytes.Length == 0 || bytes.Length > MaxBytes) return null;
        string? ext = Sniff(bytes, resp.Content.Headers.ContentType?.MediaType);
        if (ext == null) return null;
        Directory.CreateDirectory(Dir);
        string path = Path.Combine(Dir, Key(url) + ext);
        string tmp = path + ".tmp";
        await File.WriteAllBytesAsync(tmp, bytes);
        File.Move(tmp, path, overwrite: true);
        return path;
    }

    /// <summary>نوع الصورة من أول بايتات الملف (لا نثق بالرابط)؛ غير الصور تُرفض.</summary>
    internal static string? Sniff(byte[] b, string? mediaType)
    {
        bool Starts(params byte[] sig) => b.Length >= sig.Length && sig.Select((x, i) => b[i] == x).All(x => x);
        if (Starts(0x89, 0x50, 0x4E, 0x47)) return ".png";
        if (Starts(0xFF, 0xD8, 0xFF)) return ".jpg";
        if (Starts(0x47, 0x49, 0x46, 0x38)) return ".gif";
        if (b.Length > 12 && Starts(0x52, 0x49, 0x46, 0x46) && b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50) return ".webp";
        if (Starts(0x00, 0x00, 0x01, 0x00)) return ".ico";
        if (mediaType == "image/svg+xml" || Encoding.UTF8.GetString(b, 0, Math.Min(b.Length, 512)).Contains("<svg", StringComparison.OrdinalIgnoreCase)) return ".svg";
        return null;
    }
}
