using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace LecturePlayer.Data;

/// <summary>درجة الحرارة الآن في مدينة المواقيت.</summary>
public sealed class WeatherNow
{
    public double Temp { get; set; }
    public double? Max { get; set; }
    public double? Min { get; set; }
    /// <summary>رمز الحالة بترميز WMO (0 صافٍ، 3 غائم، 61 مطر…).</summary>
    public int Code { get; set; }
    public bool IsDay { get; set; } = true;
    public DateTime AtUtc { get; set; }
    /// <summary>المدينة التي قيست لها (خط العرض والطول مقرّبان)، كي لا تظهر حرارة مدينة سابقة.</summary>
    public string PlaceKey { get; set; } = "";

    /// <summary>«24°» مقرّبة.</summary>
    public string Short => Deg(Temp);
    public static string Deg(double t) => Math.Round(t).ToString("0", CultureInfo.InvariantCulture) + "°";
    public string Text => Weather.Describe(Code, IsDay);
    /// <summary>اسم الأيقونة: sun، moon، partly، partlyNight، cloud، fog، drizzle، rain، snow، storm.</summary>
    public string Icon => Weather.IconOf(Code, IsDay);
    /// <summary>رمز نصي للشريط العلوي (خط Segoe UI Symbol).</summary>
    public string Symbol => Icon switch
    {
        "sun" => "☀", "moon" => "☾", "partly" or "partlyNight" => "⛅", "cloud" or "fog" => "☁",
        "drizzle" or "rain" => "☂", "snow" => "❄", "storm" => "⚡", _ => "☀",
    };
}

/// <summary>
/// الطقس من Open-Meteo (مجاني بلا مفتاح، الخدمة نفسها التي يبحث بها البرنامج عن المدن) لإحداثيات مدينة المواقيت.
/// يُسأل كل 30 دقيقة على الأكثر، وآخر قراءة تُحفظ في الإعدادات فتظهر فورًا عند الفتح وبلا إنترنت (حتى 3 ساعات).
/// </summary>
public static class Weather
{
    public const string Attribution = "بيانات الطقس: Open-Meteo.com (CC BY 4.0)";
    private const string Endpoint = "https://api.open-meteo.com/v1/forecast";
    public static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(3);

    /// <summary>للفحص: بديل للشبكة.</summary>
    internal static HttpMessageHandler? HandlerForTest;
    private static readonly bool InSmoke = Environment.GetCommandLineArgs().Contains("--smoke-test");
    private static readonly HttpClient Shared = new(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(10), PooledConnectionLifetime = TimeSpan.FromMinutes(10) }) { Timeout = TimeSpan.FromSeconds(20) };

    public static string KeyOf(IbadaPlace p) =>
        p.Latitude.ToString("0.00", CultureInfo.InvariantCulture) + "," + p.Longitude.ToString("0.00", CultureInfo.InvariantCulture);

    public static string UrlFor(IbadaPlace p) =>
        $"{Endpoint}?latitude={p.Latitude.ToString("0.####", CultureInfo.InvariantCulture)}&longitude={p.Longitude.ToString("0.####", CultureInfo.InvariantCulture)}" +
        "&current=temperature_2m,weather_code,is_day&daily=temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=1";

    /// <summary>صالحة للعرض: للمدينة نفسها وعمرها أقل من 3 ساعات.</summary>
    public static bool Usable(WeatherNow? w, IbadaPlace? p, DateTime nowUtc) =>
        w != null && p != null && w.PlaceKey == KeyOf(p) && nowUtc - w.AtUtc < StaleAfter && nowUtc - w.AtUtc > TimeSpan.FromMinutes(-5);

    /// <summary>تحتاج تحديثًا: لا قراءة، أو لمدينة أخرى، أو مرّ نصف ساعة.</summary>
    public static bool Due(WeatherNow? w, IbadaPlace p, DateTime nowUtc) =>
        w == null || w.PlaceKey != KeyOf(p) || nowUtc - w.AtUtc >= RefreshEvery || nowUtc < w.AtUtc;

    /// <returns>القراءة، أو null إن تعذّر الاتصال (يبقى الشريط على آخر قراءة صالحة).</returns>
    public static async Task<WeatherNow?> FetchAsync(IbadaPlace p, DateTime nowUtc, CancellationToken ct = default)
    {
        if (HandlerForTest == null && InSmoke) return null;   // الفحص الآلي لا يسأل الخدمة الحقيقية (قراءة تتغيّر بين فحص وآخر)
        using var http = HandlerForTest != null ? new HttpClient(HandlerForTest, disposeHandler: false) : null;
        var client = http ?? Shared;
        try
        {
            using var resp = await client.GetAsync(UrlFor(p), ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) { Log.Info($"weather: http {(int)resp.StatusCode}"); return null; }
            var w = Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            if (w == null) return null;
            w.AtUtc = nowUtc;
            w.PlaceKey = KeyOf(p);
            return w;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            Log.Info("weather: " + ex.Message);
            return null;
        }
    }

    public static WeatherNow? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("current", out var cur) || !cur.TryGetProperty("temperature_2m", out var t) || t.ValueKind != JsonValueKind.Number) return null;
        var w = new WeatherNow
        {
            Temp = t.GetDouble(),
            Code = cur.TryGetProperty("weather_code", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetInt32() : 0,
            IsDay = !cur.TryGetProperty("is_day", out var d) || d.ValueKind != JsonValueKind.Number || d.GetInt32() != 0,
        };
        if (doc.RootElement.TryGetProperty("daily", out var daily))
        {
            w.Max = First(daily, "temperature_2m_max");
            w.Min = First(daily, "temperature_2m_min");
        }
        return w;
    }

    private static double? First(JsonElement daily, string name) =>
        daily.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array && a.GetArrayLength() > 0 && a[0].ValueKind == JsonValueKind.Number ? a[0].GetDouble() : null;

    public static string Describe(int code, bool day) => code switch
    {
        0 => day ? "مشمس" : "صافٍ",
        1 => day ? "مشمس غالبًا" : "صافٍ غالبًا",
        2 => "غائم جزئيًا",
        3 => "غائم",
        45 or 48 => "ضباب",
        51 or 53 or 55 or 56 or 57 => "رذاذ",
        61 or 63 or 65 or 66 or 67 => "مطر",
        71 or 73 or 75 or 77 => "ثلج",
        80 or 81 or 82 => "زخات مطر",
        85 or 86 => "زخات ثلج",
        95 or 96 or 99 => "عاصفة رعدية",
        _ => "",
    };

    public static string IconOf(int code, bool day) => code switch
    {
        0 or 1 => day ? "sun" : "moon",
        2 => day ? "partly" : "partlyNight",
        3 => "cloud",
        45 or 48 => "fog",
        51 or 53 or 55 or 56 or 57 => "drizzle",
        61 or 63 or 65 or 66 or 67 or 80 or 81 or 82 => "rain",
        71 or 73 or 75 or 77 or 85 or 86 => "snow",
        95 or 96 or 99 => "storm",
        _ => day ? "sun" : "moon",
    };
}
