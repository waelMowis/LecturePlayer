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

/// <summary>التقدّم في قراءة قسم اليوم: الذكر الحالي وما بقي من عدّه.</summary>
public sealed class AdhkarProgress
{
    public string CategoryId { get; }
    public int Index { get; private set; }
    public int Remaining { get; private set; }
    public bool Done { get; private set; }
    private readonly AdhkarCategory _cat;

    public AdhkarProgress(AdhkarCategory cat)
    {
        _cat = cat;
        CategoryId = cat.Id;
        Go(0);
    }

    public Dhikr? Current => Index < _cat.Items.Count ? _cat.Items[Index] : null;
    public int Total => _cat.Items.Count;

    /// <summary>ضغطة العدّاد: ينقص واحدًا؛ عند الصفر ينتقل إلى التالي (true = انتقل أو انتهى القسم).</summary>
    public bool Tap()
    {
        if (Done || Current == null) return false;
        if (Remaining > 1) { Remaining--; return false; }
        if (Index + 1 >= _cat.Items.Count) { Remaining = 0; Done = true; return true; }
        Go(Index + 1);
        return true;
    }

    public void Next() { if (Index + 1 < _cat.Items.Count) Go(Index + 1); }
    public void Previous() { if (Index > 0) Go(Index - 1); }
    /// <summary>«↺ من البداية» بعد الإتمام: القسم يبدأ من أول ذكر.</summary>
    public void Restart() => Go(0);

    private void Go(int i)
    {
        Index = Math.Clamp(i, 0, Math.Max(0, _cat.Items.Count - 1));
        Remaining = Math.Max(1, Current?.Count ?? 1);
        Done = _cat.Items.Count == 0;
    }
}
