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
    /// <summary>المسبحة: ما سُبّح به من كل ذكر، لكل جهاز (معرّف الذكر ← الجهاز ← العدد)؛ تُجمع الأجهزة.</summary>
    public Dictionary<string, Dictionary<string, int>> Tasbih { get; set; } = new();
}

/// <summary>علامة توقف في المصحف: تتزامن بين الأجهزة، ويكسب الأحدث لكل علامة، والحذف علامة «محذوفة» تبقى حتى لا تعود من جهاز آخر.</summary>
public sealed class QuranBookmark
{
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
    public string Id { get; set; } = "";
    public int Sura { get; set; }
    public int Aya { get; set; }
    /// <summary>اسم يختاره المستخدم (فارغ = بلا اسم).</summary>
    public string Name { get; set; } = "";
    /// <summary>لون العلامة (#rrggbb).</summary>
    public string Color { get; set; } = "";
    /// <summary>الجهاز الذي وُضعت أو عُدّلت عليه.</summary>
    public string Device { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }
    public bool Deleted { get; set; }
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
    /// <summary>الجهاز الذي قُرئ عليه آخر مكان.</summary>
    public string QuranPageDevice { get; set; } = "";
    /// <summary>علامات التوقف (ومنها المحذوفة، لئلا تعود من جهاز آخر).</summary>
    public List<QuranBookmark> Bookmarks { get; set; } = new();

    /// <summary>ألوان العلامات الجديدة بالتتابع.</summary>
    public static readonly string[] BookmarkColors = { "#3f9d5a", "#2a74c9", "#c9772a", "#8a5ad0", "#c94a6a" };
    /// <summary>معرّف العلامة المنقولة من «وقفت هنا» القديمة (ثابت: ينقلها أي جهاز إلى العلامة نفسها).</summary>
    public const string LegacyMarkId = "mark";

    /// <summary>العلامات الظاهرة، الأحدث أولًا.</summary>
    public IEnumerable<QuranBookmark> LiveBookmarks => Bookmarks.Where(b => !b.Deleted && b.Sura > 0 && b.Aya > 0).OrderByDescending(b => b.CreatedUtc).ThenBy(b => b.Id, StringComparer.Ordinal);

    public QuranBookmark AddBookmark(int sura, int aya, string device, DateTime nowUtc)
    {
        int n = Bookmarks.Count(b => !b.Deleted);
        var b = new QuranBookmark { Id = Guid.NewGuid().ToString("N"), Sura = sura, Aya = aya, Device = device, Color = BookmarkColors[n % BookmarkColors.Length], CreatedUtc = nowUtc, UpdatedUtc = nowUtc };
        Bookmarks.Add(b);
        return b;
    }

    public QuranBookmark? Bookmark(string id) => Bookmarks.FirstOrDefault(b => b.Id == id && !b.Deleted);

    public bool RenameBookmark(string id, string name, string device, DateTime nowUtc)
    {
        if (Bookmark(id) is not { } b) return false;
        b.Name = (name ?? "").Trim();
        if (b.Name.Length > 40) b.Name = b.Name[..40];
        b.Device = device;
        b.UpdatedUtc = Later(b.UpdatedUtc, nowUtc);
        return true;
    }

    public bool DeleteBookmark(string id, DateTime nowUtc)
    {
        if (Bookmark(id) is not { } b) return false;
        b.Deleted = true;
        b.UpdatedUtc = Later(b.UpdatedUtc, nowUtc);
        return true;
    }

    /// <summary>
    /// «وقفت هنا» من الإصدارات القديمة تصير علامة في القائمة باسمها (ومعرّف ثابت)، وتتبعها إن حرّكها إصدار قديم بعد ذلك.
    /// true = تغيّر السجل.
    /// </summary>
    public bool MigrateLegacyMark()
    {
        if (MarkSura <= 0 || MarkAya <= 0) return false;
        var b = Bookmarks.FirstOrDefault(x => x.Id == LegacyMarkId);
        if (b == null)
        {
            Bookmarks.Add(new QuranBookmark { Id = LegacyMarkId, Sura = MarkSura, Aya = MarkAya, Name = "وقفت هنا", Color = BookmarkColors[0], CreatedUtc = MarkUpdatedUtc, UpdatedUtc = MarkUpdatedUtc });
            return true;
        }
        if (b.Deleted || MarkUpdatedUtc <= b.UpdatedUtc || (b.Sura == MarkSura && b.Aya == MarkAya)) return false;
        b.Sura = MarkSura; b.Aya = MarkAya; b.UpdatedUtc = MarkUpdatedUtc;
        return true;
    }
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

    public void AddTasbih(DateOnly d, string dhikrId, string device, int n)
    {
        var map = Day(d).Tasbih;
        if (!map.TryGetValue(dhikrId, out var per)) map[dhikrId] = per = new();
        per[device] = Math.Max(0, per.GetValueOrDefault(device) + n);
    }
    public int Tasbih(DateOnly d, string dhikrId) => Find(d)?.Tasbih.GetValueOrDefault(dhikrId)?.Values.Sum() ?? 0;
    public int TasbihTotal(DateOnly d) => Find(d)?.Tasbih.Values.Sum(per => per.Values.Sum()) ?? 0;

    /// <summary>مكان القراءة: الصفحة، والآية الظاهرة أعلى الشاشة إن عُرفت.</summary>
    public void SetQuranPage(int page, DateTime nowUtc, int sura = 0, int aya = 0, string? device = null)
    {
        QuranPage = Math.Clamp(page, 1, 604);
        if (device != null) QuranPageDevice = device;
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
            MaxMerge(d.Tasbih, od.Tasbih);
        }
        MaxMerge(QadaAdded, other.QadaAdded);
        MaxMerge(QadaDone, other.QadaDone);
        if (other.QuranGoalUpdatedUtc > QuranGoalUpdatedUtc) { QuranGoal = other.QuranGoal; QuranGoalUpdatedUtc = other.QuranGoalUpdatedUtc; }
        if (other.QuranPageUpdatedUtc > QuranPageUpdatedUtc)
        { QuranPage = other.QuranPage; ReadSura = other.ReadSura; ReadAya = other.ReadAya; QuranPageDevice = other.QuranPageDevice; QuranPageUpdatedUtc = other.QuranPageUpdatedUtc; }
        foreach (var ob in other.Bookmarks)
        {
            int i = Bookmarks.FindIndex(b => b.Id == ob.Id);
            if (i < 0) Bookmarks.Add(CloneBookmark(ob));
            else if (ob.UpdatedUtc > Bookmarks[i].UpdatedUtc) Bookmarks[i] = CloneBookmark(ob);
        }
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

    private static QuranBookmark CloneBookmark(QuranBookmark b) => JsonSerializer.Deserialize<QuranBookmark>(JsonSerializer.Serialize(b, Options), Options)!;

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
