using System.Globalization;
using System.Text.Json;

namespace LecturePlayer.Data;

/// <summary>
/// أسعار الصرف بلا مفتاح ولا حساب، فتعمل عند كل من يثبّت البرنامج.
/// المصدر الأول: أسعار Coinbase العامة (تتغيّر كل دقيقة تقريبًا). البديل: currency-api المفتوح (مرة في اليوم) من خادمين.
/// كل سعر = كم وحدة من العملة لكل دولار. وآخر أسعار وصلت تُحفظ على الجهاز فتظهر دون إنترنت.
/// </summary>
internal static class ExchangeRates
{
    /// <param name="Code">رمز العملة (ISO 4217).</param>
    /// <param name="Name">اسمها.</param>
    /// <param name="Keys">كلمات إضافية للبحث.</param>
    /// <param name="Official">سعرها الرسمي قد يبعد كثيرًا عن سعر السوق.</param>
    internal sealed record Currency(string Code, string Name, string Keys = "", bool Official = false);

    internal enum Source { Live, Daily }

    /// <param name="AtUtc">وقت وصول الأسعار إلى الجهاز.</param>
    /// <param name="Day">يوم الأسعار في المصدر اليومي.</param>
    internal sealed record Snapshot(Dictionary<string, double> Rates, DateTime AtUtc, Source From, string Day = "");

    internal static readonly Currency[] All =
    {
        new("USD", "دولار أمريكي", "أمريكا الولايات المتحدة"), new("EUR", "يورو", "أوروبا ألمانيا فرنسا إيطاليا إسبانيا"), new("GBP", "جنيه إسترليني", "بريطانيا إنجلترا"),
        new("SAR", "ريال سعودي", "السعودية"), new("EGP", "جنيه مصري", "مصر"), new("AED", "درهم إماراتي", "الإمارات"),
        new("KWD", "دينار كويتي", "الكويت"), new("QAR", "ريال قطري", "قطر"), new("BHD", "دينار بحريني", "البحرين"),
        new("OMR", "ريال عماني", "عمان"), new("JOD", "دينار أردني", "الأردن"), new("IQD", "دينار عراقي", "العراق"),
        new("LBP", "ليرة لبنانية", "لبنان"), new("YER", "ريال يمني", "اليمن", true), new("SDG", "جنيه سوداني", "السودان", true),
        new("LYD", "دينار ليبي", "ليبيا", true), new("TND", "دينار تونسي", "تونس"), new("DZD", "دينار جزائري", "الجزائر", true),
        new("MAD", "درهم مغربي", "المغرب"), new("MRU", "أوقية موريتانية", "موريتانيا"), new("SOS", "شلن صومالي", "الصومال"),
        new("DJF", "فرنك جيبوتي", "جيبوتي"), new("KMF", "فرنك قمري", "جزر القمر"), new("ILS", "شيكل", "فلسطين"),
        new("TRY", "ليرة تركية", "تركيا"), new("CHF", "فرنك سويسري", "سويسرا"), new("CAD", "دولار كندي", "كندا"),
        new("AUD", "دولار أسترالي", "أستراليا"), new("NZD", "دولار نيوزيلندي", "نيوزيلندا"), new("CNY", "يوان صيني", "الصين"),
        new("JPY", "ين ياباني", "اليابان"), new("KRW", "وون كوري", "كوريا الجنوبية"), new("INR", "روبية هندية", "الهند"),
        new("PKR", "روبية باكستانية", "باكستان"), new("BDT", "تاكا بنغلاديشية", "بنغلاديش"), new("IDR", "روبية إندونيسية", "إندونيسيا"),
        new("MYR", "رينغيت ماليزي", "ماليزيا"), new("SGD", "دولار سنغافوري", "سنغافورة"), new("THB", "بات تايلاندي", "تايلاند"),
        new("PHP", "بيزو فلبيني", "الفلبين"), new("RUB", "روبل روسي", "روسيا"), new("SEK", "كرونة سويدية", "السويد"),
        new("NOK", "كرونة نرويجية", "النرويج"), new("DKK", "كرونة دنماركية", "الدنمارك"), new("PLN", "زلوتي بولندي", "بولندا"),
        new("BRL", "ريال برازيلي", "البرازيل"), new("MXN", "بيزو مكسيكي", "المكسيك"), new("ZAR", "راند جنوب أفريقي", "جنوب أفريقيا"),
        new("NGN", "نايرا نيجيرية", "نيجيريا"),
    };

    internal static bool Known(string? code) => code != null && All.Any(c => c.Code == code);

    internal const string LiveUrl = "https://api.coinbase.com/v2/exchange-rates?currency=USD";
    internal static readonly string[] DailyUrls =
    {
        "https://cdn.jsdelivr.net/npm/@fawazahmed0/currency-api@latest/v1/currencies/usd.min.json",
        "https://latest.currency-api.pages.dev/v1/currencies/usd.min.json",
    };

    private static readonly HttpClient Http = CreateHttp();
    private static HttpClient CreateHttp()
    {
        var h = new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(8), PooledConnectionLifetime = TimeSpan.FromMinutes(10), AutomaticDecompression = System.Net.DecompressionMethods.All })
        { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 4 * 1024 * 1024 };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Masar/4");
        return h;
    }

    /// <summary>للفحص: بدل الشبكة (الرابط ← النص، أو استثناء).</summary>
    internal static Func<string, Task<string>>? FetchForTest;
    private static Task<string> GetAsync(string url) => FetchForTest is { } f ? f(url) : Http.GetStringAsync(url);

    /// <summary>الأسعار اللحظية، وإن تعذّرت فاليومية. null = لا إنترنت أو لا مصدر يرد.</summary>
    public static async Task<Snapshot?> FetchAsync()
    {
        try { return ParseLive(await GetAsync(LiveUrl).ConfigureAwait(false)); }
        catch (Exception ex) { Log.Info("exchange rates live: " + ex.Message); }
        foreach (string url in DailyUrls)
            try { return ParseDaily(await GetAsync(url).ConfigureAwait(false)); }
            catch (Exception ex) { Log.Info("exchange rates daily: " + ex.Message); }
        return null;
    }

    internal static Snapshot ParseLive(string json)
    {
        using var d = JsonDocument.Parse(json);
        var rates = new Dictionary<string, double>();
        foreach (var p in d.RootElement.GetProperty("data").GetProperty("rates").EnumerateObject())
            if (Known(p.Name) && p.Value.ValueKind == JsonValueKind.String && double.TryParse(p.Value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                Add(rates, p.Name, v);
        return new Snapshot(Checked(rates), DateTime.UtcNow, Source.Live);
    }

    internal static Snapshot ParseDaily(string json)
    {
        using var d = JsonDocument.Parse(json);
        var rates = new Dictionary<string, double>();
        foreach (var p in d.RootElement.GetProperty("usd").EnumerateObject())
        {
            string code = p.Name.ToUpperInvariant();
            if (Known(code) && p.Value.ValueKind == JsonValueKind.Number) Add(rates, code, p.Value.GetDouble());
        }
        return new Snapshot(Checked(rates), DateTime.UtcNow, Source.Daily, d.RootElement.TryGetProperty("date", out var day) ? day.GetString() ?? "" : "");
    }

    private static void Add(Dictionary<string, double> to, string code, double v)
    {
        if (double.IsFinite(v) && v > 0) to[code] = v;
    }

    /// <summary>رد ناقص أو غير معقول لا يُعرض: يُجرَّب المصدر التالي.</summary>
    private static Dictionary<string, double> Checked(Dictionary<string, double> r)
    {
        r["USD"] = 1;
        // الريال السعودي والدرهم الإماراتي مربوطان بالدولار: ميزان لصحة الرد كله
        bool ok = r.Count >= 20 && r.GetValueOrDefault("SAR") is > 3.5 and < 4 && r.GetValueOrDefault("AED") is > 3.5 and < 3.9 && r.ContainsKey("EUR");
        return ok ? r : throw new InvalidDataException($"unexpected rates ({r.Count} currencies)");
    }

    /// <summary>سوق العملات العالمي مغلق من مساء الجمعة إلى مساء الأحد (نحو 21:00 بتوقيت غرينتش).</summary>
    internal static bool MarketClosed(DateTime utc) => utc.DayOfWeek switch
    {
        DayOfWeek.Saturday => true,
        DayOfWeek.Friday => utc.Hour >= 22,
        DayOfWeek.Sunday => utc.Hour < 21,
        _ => false,
    };

    // ---------------- آخر أسعار محفوظة على الجهاز ----------------
    internal static string CachePath => Path.Combine(Storage.AppDataDir, "exchange-rates.json");

    public static void Save(Snapshot s)
    {
        try { Storage.WriteFileAtomic(CachePath, JsonSerializer.Serialize(s), bom: false); }
        catch (Exception ex) { Log.Info("exchange rates save: " + ex.Message); }
    }

    public static Snapshot? Load()
    {
        try
        {
            if (!File.Exists(CachePath)) return null;
            var s = JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(CachePath));
            return s?.Rates == null ? null : s with { Rates = Checked(s.Rates) };
        }
        catch (Exception ex) { Log.Info("exchange rates load: " + ex.Message); return null; }
    }

    /// <summary>عملة بلد المستخدم من إعدادات Windows، وإلا الدولار.</summary>
    internal static string RegionCurrency()
    {
        try { string c = RegionInfo.CurrentRegion.ISOCurrencySymbol; return Known(c) ? c : "USD"; }
        catch { return "USD"; }
    }
}
