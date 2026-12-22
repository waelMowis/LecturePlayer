using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LecturePlayer.Data;

/// <summary>ذكر: النص كما في المصدر حرفًا بحرف، وعدد مرات قوله، وفضله ومرجعه إن ذكرهما المصدر.</summary>
public sealed class Dhikr
{
    public string Text { get; set; } = "";
    public int Count { get; set; } = 1;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Virtue { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Reference { get; set; }
}

public sealed class AdhkarCategory
{
    /// <summary>معرّف ثابت: morning، evening، after-prayer، sleep، waking…</summary>
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public List<Dhikr> Items { get; set; } = new();
}

/// <summary>ملف الأذكار المضمّن في البرنامج (Ibada/adhkar.json): المصدر وتاريخ نقله والأقسام.</summary>
public sealed class AdhkarBook
{
    public string Source { get; set; } = "";
    public string SourceUrl { get; set; } = "";
    public string Retrieved { get; set; } = "";
    public List<AdhkarCategory> Categories { get; set; } = new();

    public const string Morning = "morning", Evening = "evening";

    public AdhkarCategory? this[string id] => Categories.FirstOrDefault(c => c.Id == id);

    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

    /// <summary>للفحص: كتاب بديل (نصوص تجريبية).</summary>
    internal static AdhkarBook? ForTest;
    private static AdhkarBook? _loaded;

    /// <summary>الكتاب المضمّن (فارغ إن لم يُضمَّن ملف).</summary>
    public static AdhkarBook Current => ForTest ?? (_loaded ??= LoadEmbedded());

    public static AdhkarBook Parse(string json) => JsonSerializer.Deserialize<AdhkarBook>(json, Options) ?? new AdhkarBook();

    /// <summary>بصمة SHA-256 للملف المضمّن كما هو (للتحقق من أنه لم يتغير بعد المراجعة).</summary>
    public static string? EmbeddedHash()
    {
        using var s = typeof(AdhkarBook).Assembly.GetManifestResourceStream("adhkar.json");
        if (s == null) return null;
        return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }

    private static AdhkarBook LoadEmbedded()
    {
        try
        {
            using var s = typeof(AdhkarBook).Assembly.GetManifestResourceStream("adhkar.json");
            if (s == null) return new AdhkarBook();
            using var r = new StreamReader(s);
            return Parse(r.ReadToEnd());
        }
        catch (Exception ex) { Log.Error("adhkar load", ex); return new AdhkarBook(); }
    }
}

/// <summary>التقدّم في قراءة قسم اليوم: ما بقي من عدّ كل ذكر فيه.</summary>
public sealed class AdhkarProgress
{
    public string CategoryId { get; }
    private readonly int[] _counts, _left;

    public AdhkarProgress(AdhkarCategory cat)
    {
        CategoryId = cat.Id;
        _counts = cat.Items.Select(d => Math.Max(1, d.Count)).ToArray();
        _left = (int[])_counts.Clone();
    }

    public IReadOnlyList<int> Left => _left;
    public int Total => _left.Length;
    public bool Done => _left.All(n => n == 0);
    /// <summary>أول ذكر لم يكتمل (-1 = تم القسم).</summary>
    public int Current => Array.FindIndex(_left, n => n > 0);

    /// <summary>ما بقي من ذكر بعد ضغطة أو إعادة لعدّاده. true = تم القسم بهذه الضغطة.</summary>
    public bool Set(int index, int left)
    {
        if (index < 0 || index >= _left.Length) return false;
        bool was = Done;
        _left[index] = Math.Clamp(left, 0, _counts[index]);
        return !was && Done;
    }

    /// <summary>«من البداية»: كل أذكار القسم بأعدادها.</summary>
    public void Restart() => _counts.CopyTo(_left, 0);
}
