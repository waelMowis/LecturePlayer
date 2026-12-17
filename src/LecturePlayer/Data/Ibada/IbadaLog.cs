using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LecturePlayer.Data;

/// <summary>حال الصلاة في يومها.</summary>
public enum PrayerStatus { None = 0, OnTime = 1, Jamaah = 2, Late = 3, Missed = 4 }

/// <summary>علامة بتاريخ تعديلها: في الدمج يكسب الأحدث.</summary>
public sealed class PrayerMark
{
    public PrayerStatus Status { get; set; }
    public DateTime UpdatedUtc { get; set; }
}

/// <summary>يوم في سجل العبادة.</summary>
public sealed class IbadaDayLog
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
    /// <summary>المفتاح اسم الصلاة (Fajr…Isha).</summary>
    public Dictionary<string, PrayerMark> Prayers { get; set; } = new();
    /// <summary>أقسام الأذكار التي أُتمّت (المعرّف ← وقت الإتمام).</summary>
    public Dictionary<string, DateTime> Adhkar { get; set; } = new();
    /// <summary>صفحات المصحف المقروءة لكل جهاز (تُجمع، فلا يضيع ما قُرئ على جهازين في اليوم نفسه).</summary>
    public Dictionary<string, int> QuranPages { get; set; } = new();
}

/// <summary>
/// سجل «عبادتي»: الصلوات، والأذكار، وورد القرآن، والقضاء. ملف واحد يُزامَن مع حساب Google (عبادتي.ibada)
/// ويُدمج عند التعديل على جهازين: علامة الصلاة الأحدث تكسب، والأذكار تُجمع، وعدّادات كل جهاز (القضاء والصفحات) تؤخذ بأكبرها.
/// </summary>
public sealed class IbadaLog
{
    public const string FileName = "عبادتي" + Extension;
    public const string Extension = ".ibada";

    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
    public int Version { get; set; } = 1;
    /// <summary>المفتاح «yyyy-MM-dd» بتاريخ مدينة المواقيت.</summary>
    public SortedDictionary<string, IbadaDayLog> Days { get; set; } = new(StringComparer.Ordinal);
    /// <summary>صلوات فائتة أُضيفت يدويًا، لكل صلاة ولكل جهاز.</summary>
    public Dictionary<string, Dictionary<string, int>> QadaAdded { get; set; } = new();
    /// <summary>صلوات قُضيت، لكل صلاة ولكل جهاز.</summary>
    public Dictionary<string, Dictionary<string, int>> QadaDone { get; set; } = new();
    /// <summary>هدف الورد اليومي بالصفحات (0 = بلا هدف).</summary>
    public int QuranGoal { get; set; }
    public DateTime QuranGoalUpdatedUtc { get; set; }
    /// <summary>آخر صفحة وصلت إليها في المصحف (1..604).</summary>
    public int QuranPage { get; set; }
    public DateTime QuranPageUpdatedUtc { get; set; }
    /// <summary>
    /// مكان القراءة بالآية: أول آية ظاهرة أعلى الشاشة لما وقفت (0 = غير معروف، فتُفتح أول الصفحة).
    /// يُحفظ مع <see cref="QuranPage"/> بالوقت نفسه ويُدمج معه، فالصفحة والآية لا يفترقان.
    /// </summary>
    public int ReadSura { get; set; }
    public int ReadAya { get; set; }
    /// <summary>علامة «وقفت هنا» على آية بعينها (0 = لا علامة)، وتُفتح عليها على أي جهاز.</summary>
    public int MarkSura { get; set; }
    public int MarkAya { get; set; }
    public DateTime MarkUpdatedUtc { get; set; }

    public void SetMark(int sura, int aya, DateTime nowUtc) { MarkSura = sura; MarkAya = aya; MarkUpdatedUtc = Later(MarkUpdatedUtc, nowUtc); }

    public static readonly Prayer[] FivePrayers = { Prayer.Fajr, Prayer.Dhuhr, Prayer.Asr, Prayer.Maghrib, Prayer.Isha };

    public static string Key(DateOnly d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    public IbadaDayLog Day(DateOnly d)
    {
        if (!Days.TryGetValue(Key(d), out var day)) Days[Key(d)] = day = new IbadaDayLog();
        return day;
    }

    public IbadaDayLog? Find(DateOnly d) => Days.TryGetValue(Key(d), out var day) ? day : null;

    public PrayerStatus Status(DateOnly d, Prayer p) => Find(d)?.Prayers.GetValueOrDefault(p.ToString())?.Status ?? PrayerStatus.None;

    public void Mark(DateOnly d, Prayer p, PrayerStatus s, DateTime nowUtc)
    {
        var day = Day(d);
        day.Prayers[p.ToString()] = new PrayerMark { Status = s, UpdatedUtc = Later(day.Prayers.GetValueOrDefault(p.ToString())?.UpdatedUtc, nowUtc) };
    }

    public void AdhkarDone(DateOnly d, string categoryId, DateTime nowUtc) => Day(d).Adhkar.TryAdd(categoryId, nowUtc);
    public bool HasAdhkar(DateOnly d, string categoryId) => Find(d)?.Adhkar.ContainsKey(categoryId) == true;

    public void AddPages(DateOnly d, string device, int pages)
    {
        var day = Day(d);
        day.QuranPages[device] = Math.Max(0, day.QuranPages.GetValueOrDefault(device) + pages);
    }
    public int Pages(DateOnly d) => Find(d)?.QuranPages.Values.Sum() ?? 0;

    /// <summary>مكان القراءة: الصفحة، والآية الظاهرة أعلى الشاشة إن عُرفت.</summary>
    public void SetQuranPage(int page, DateTime nowUtc, int sura = 0, int aya = 0)
    {
        QuranPage = Math.Clamp(page, 1, 604);
        (ReadSura, ReadAya) = sura > 0 && aya > 0 ? (sura, aya) : (0, 0);
        QuranPageUpdatedUtc = Later(QuranPageUpdatedUtc, nowUtc);
    }
    public void SetGoal(int pages, DateTime nowUtc) { QuranGoal = Math.Max(0, pages); QuranGoalUpdatedUtc = Later(QuranGoalUpdatedUtc, nowUtc); }

    // ---- القضاء ----

    public void AddQada(Prayer p, string device, int n) => Bump(QadaAdded, p, device, n);
    public void DoneQada(Prayer p, string device, int n = 1) => Bump(QadaDone, p, device, n);

    /// <summary>الباقي = ما عُلِّم «فاتت» في السجل + ما أُضيف يدويًا − ما قُضي (لا يقل عن صفر).</summary>
    public int QadaRemaining(Prayer p)
    {
        string k = p.ToString();
        int missed = Days.Values.Count(d => d.Prayers.GetValueOrDefault(k)?.Status == PrayerStatus.Missed);
        int added = QadaAdded.GetValueOrDefault(k)?.Values.Sum() ?? 0;
        int done = QadaDone.GetValueOrDefault(k)?.Values.Sum() ?? 0;
        return Math.Max(0, missed + added - done);
    }

    private static void Bump(Dictionary<string, Dictionary<string, int>> map, Prayer p, string device, int n)
    {
        if (!map.TryGetValue(p.ToString(), out var per)) map[p.ToString()] = per = new();
        per[device] = Math.Max(0, per.GetValueOrDefault(device) + n);
    }

    /// <summary>وقت تعديل لا يرجع إلى الوراء (ساعة جهاز متأخرة لا تجعل التعديل الجديد «أقدم»).</summary>
    private static DateTime Later(DateTime? previous, DateTime now) => previous is { } p && p >= now ? p.AddTicks(1) : now;

    // ---- الدمج ----

    /// <summary>يدمج سجلًا من جهاز آخر في هذا السجل (لا يضيع شيء من أيهما).</summary>
    public void Merge(IbadaLog other)
    {
        foreach (var (key, od) in other.Days)
        {
            if (!Days.TryGetValue(key, out var d)) { Days[key] = Clone(od); continue; }
            foreach (var (p, om) in od.Prayers)
                if (!d.Prayers.TryGetValue(p, out var m) || om.UpdatedUtc > m.UpdatedUtc) d.Prayers[p] = new PrayerMark { Status = om.Status, UpdatedUtc = om.UpdatedUtc };
            foreach (var (c, t) in od.Adhkar)
                if (!d.Adhkar.TryGetValue(c, out var mine) || t < mine) d.Adhkar[c] = t;
            foreach (var (dev, n) in od.QuranPages)
                d.QuranPages[dev] = Math.Max(n, d.QuranPages.GetValueOrDefault(dev));
        }
        MaxMerge(QadaAdded, other.QadaAdded);
        MaxMerge(QadaDone, other.QadaDone);
        if (other.QuranGoalUpdatedUtc > QuranGoalUpdatedUtc) { QuranGoal = other.QuranGoal; QuranGoalUpdatedUtc = other.QuranGoalUpdatedUtc; }
        if (other.QuranPageUpdatedUtc > QuranPageUpdatedUtc)
        { QuranPage = other.QuranPage; ReadSura = other.ReadSura; ReadAya = other.ReadAya; QuranPageUpdatedUtc = other.QuranPageUpdatedUtc; }
        if (other.MarkUpdatedUtc > MarkUpdatedUtc) { MarkSura = other.MarkSura; MarkAya = other.MarkAya; MarkUpdatedUtc = other.MarkUpdatedUtc; }
    }

    private static void MaxMerge(Dictionary<string, Dictionary<string, int>> mine, Dictionary<string, Dictionary<string, int>> theirs)
    {
        foreach (var (p, per) in theirs)
        {
            if (!mine.TryGetValue(p, out var m)) mine[p] = m = new();
            foreach (var (dev, n) in per) m[dev] = Math.Max(n, m.GetValueOrDefault(dev));
        }
    }

    private static IbadaDayLog Clone(IbadaDayLog d) => JsonSerializer.Deserialize<IbadaDayLog>(JsonSerializer.Serialize(d, Options), Options)!;

    // ---- الملف ----

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Converters = { new JsonStringEnumConverter() },
    };

    public static IbadaLog Load(string path)
    {
        if (!File.Exists(path)) return new IbadaLog();
        return JsonSerializer.Deserialize<IbadaLog>(File.ReadAllText(path), Options) ?? new IbadaLog();
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Options));
        File.Move(tmp, path, overwrite: true);
    }

    public static string Serialize(IbadaLog log) => JsonSerializer.Serialize(log, Options);
    public static IbadaLog Deserialize(string json) => JsonSerializer.Deserialize<IbadaLog>(json, Options) ?? new IbadaLog();
}
