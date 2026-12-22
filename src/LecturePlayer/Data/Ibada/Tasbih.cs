using System.Security.Cryptography;
using System.Text.Json;

namespace LecturePlayer.Data;

/// <summary>خطوة في ذكر من أكثر من لفظ (تسبيح ما بعد الصلاة: 33 ثم 33 ثم 33 ثم تمام المائة).</summary>
public sealed class TasbihStep
{
    public string Text { get; set; } = "";
    public int Count { get; set; } = 1;
}

/// <summary>ذكر في المسبحة: لفظه كما في المصدر حرفًا بحرف، وعدده ومرجعه.</summary>
public sealed class TasbihItem
{
    /// <summary>معرّف ثابت (يُحفظ به العدّ في السجل).</summary>
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public int Count { get; set; } = 33;
    /// <summary>العدد وارد في الحديث (وإلا فالعدد 0: بلا حد، ولا يقترح البرنامج عددًا لم يرد).</summary>
    public bool FromHadith { get; set; }
    public string Reference { get; set; } = "";
    public string? Virtue { get; set; }
    /// <summary>مرجع الفضل إن كان في حديث غير حديث اللفظ.</summary>
    public string? VirtueReference { get; set; }
    public List<TasbihStep>? Steps { get; set; }
}

public sealed class TasbihGroup
{
    public string Title { get; set; } = "";
    public List<TasbihItem> Items { get; set; } = new();
}

/// <summary>أذكار المسبحة المضمّنة في البرنامج (Ibada/tasbih.json).</summary>
public sealed class TasbihBook
{
    public string Source { get; set; } = "";
    public string SourceUrl { get; set; } = "";
    public string Retrieved { get; set; } = "";
    public List<TasbihGroup> Groups { get; set; } = new();

    public IEnumerable<TasbihItem> Items => Groups.SelectMany(g => g.Items);
    public TasbihItem? this[string? id] => Items.FirstOrDefault(i => i.Id == id);

    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };
    private static TasbihBook? _loaded;
    public static TasbihBook Current => _loaded ??= Load();

    private static byte[] Bytes()
    {
        using var s = typeof(TasbihBook).Assembly.GetManifestResourceStream("tasbih.json") ?? throw new FileNotFoundException("tasbih.json");
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    /// <summary>بصمة الملف المضمّن (للتحقق من أن النصوص لم تتغير بعد المراجعة).</summary>
    public static string EmbeddedHash() => Convert.ToHexString(SHA256.HashData(Bytes())).ToLowerInvariant();

    private static TasbihBook Load()
    {
        try { return JsonSerializer.Deserialize<TasbihBook>(Bytes(), Options) ?? new TasbihBook(); }
        catch (Exception ex) { Log.Error("tasbih load", ex); return new TasbihBook(); }
    }
}

/// <summary>مكان العدّ في ذكر: العدد في الخطوة الحالية، والخطوة، وكم مرة اكتمل.</summary>
public sealed class TasbihCount
{
    public int N { get; set; }
    public int Step { get; set; }
    public int Rounds { get; set; }
}

/// <summary>حال المسبحة على هذا الجهاز.</summary>
public sealed class TasbihState
{
    public string Selected { get; set; } = "";
    /// <summary>العدد الذي اختاره المستخدم لذكر (0 = بلا حد)؛ وما لم يختر له فعدده الافتراضي.</summary>
    public Dictionary<string, int> Targets { get; set; } = new();
    public Dictionary<string, TasbihCount> Counts { get; set; } = new();
    /// <summary>صوت خفيف مع كل حبة ونغمة عند اكتمال العدد (متوقف افتراضيًا).</summary>
    public bool Sound { get; set; }
}
