using System.Net.Http;
using System.Text.Json;

namespace LecturePlayer.Data;

/// <summary>
/// البحث عن مدينة بالاسم (أي مدينة في العالم) عبر خدمة Open-Meteo للبحث الجغرافي (مجانية بلا مفتاح؛ البيانات من GeoNames برخصة CC BY 4.0).
/// يُسأل مرة واحدة عند اختيار المدينة؛ المواقيت بعدها تُحسب على الجهاز بلا إنترنت.
/// </summary>
public static class CitySearch
{
    public const string Attribution = "بيانات المدن: Open-Meteo وGeoNames (CC BY 4.0)";
    private const string Endpoint = "https://geocoding-api.open-meteo.com/v1/search";

    /// <summary>للفحص: بديل للشبكة.</summary>
    internal static HttpMessageHandler? HandlerForTest;
    private static readonly HttpClient Shared = new(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(10), PooledConnectionLifetime = TimeSpan.FromMinutes(10) }) { Timeout = TimeSpan.FromSeconds(20) };

    public static string UrlFor(string query) =>
        $"{Endpoint}?name={Uri.EscapeDataString(query.Trim())}&count=10&language=ar&format=json";

    /// <exception cref="InvalidOperationException">رسالة عربية مفهومة عند تعذّر البحث.</exception>
    public static async Task<List<IbadaPlace>> SearchAsync(string query, CancellationToken ct = default)
    {
        if (query.Trim().Length < 2) return new();
        using var http = HandlerForTest != null ? new HttpClient(HandlerForTest, disposeHandler: false) : null;
        var client = http ?? Shared;
        string json;
        try
        {
            using var resp = await client.GetAsync(UrlFor(query), ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) throw new InvalidOperationException($"خدمة البحث عن المدن ردّت بخطأ ({(int)resp.StatusCode}). حاول بعد قليل، أو أدخل الإحداثيات بنفسك.");
            json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch (HttpRequestException) { throw new InvalidOperationException("تعذّر الاتصال بخدمة البحث عن المدن. تأكد من الإنترنت، أو أدخل الإحداثيات بنفسك."); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new InvalidOperationException("انتهت مهلة البحث عن المدينة. حاول مرة أخرى."); }
        return Parse(json);
    }

    public static List<IbadaPlace> Parse(string json)
    {
        var list = new List<IbadaPlace>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array) return list;
        foreach (var r in results.EnumerateArray())
        {
            if (!r.TryGetProperty("latitude", out var lat) || !r.TryGetProperty("longitude", out var lng)) continue;
            list.Add(new IbadaPlace
            {
                Name = Clean(Str(r, "name")),
                Country = Clean(Str(r, "country")),
                CountryCode = Str(r, "country_code").ToUpperInvariant(),
                Region = Clean(Str(r, "admin1")),
                Latitude = lat.GetDouble(),
                Longitude = lng.GetDouble(),
                TimeZone = Str(r, "timezone"),
            });
        }
        return list;
    }

    private static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    /// <summary>بعض الأسماء تأتي بعلامات اتجاه غير مرئية (U+200E…) فتُزال.</summary>
    private static string Clean(string s) => new string(s.Where(c => c is not ('‎' or '‏' or '‪' or '‫' or '‬' or '‭' or '‮')).ToArray()).Trim();
}
