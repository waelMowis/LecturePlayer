using System.Text.Json.Serialization;

namespace LecturePlayer.Data.AudioFx;

/// <summary>
/// إعدادات سلسلة المؤثرات كلها (قيمة واحدة تُحفظ وتُنسخ). الترتيب في المعالجة:
/// أحادي/توازن ← قطع المنخفض ← إزالة الطنين ← بوابة الضوضاء ← المعادل ← الضاغط ← وضوح الكلام ← تخفيف الصفير
/// ← سماعة الأذن ← توحيد المستوى ← مستوى الصوت ← المحدد.
/// </summary>
public sealed class FxParams
{
    /// <summary>ترددات المعادل: نفس نطاقات معادل VLC (لكي يطابقه الرجوع التلقائي حرفيًا).</summary>
    public static readonly float[] EqFreqs = { 60, 170, 310, 600, 1000, 3000, 6000, 12000, 14000, 16000 };
    public const int EqBands = 10;

    /// <summary>دمج القناتين في قناة واحدة تُسمع في الأذنين (تسجيل صوته في جهة واحدة).</summary>
    public bool Mono { get; set; }
    /// <summary>التوازن: -1 يسار فقط … 0 الوسط … 1 يمين فقط.</summary>
    public float Balance { get; set; }
    /// <summary>قطع الترددات المنخفضة (هرتز، 0 = معطل).</summary>
    public float HighPassHz { get; set; }
    /// <summary>إزالة الطنين الكهربائي: 0 معطل، 50 أو 60 هرتز (مع توافقياته).</summary>
    public int HumHz { get; set; }
    /// <summary>بوابة الضوضاء: الحد بالديسيبل (0 = معطلة). تحت الحد يُخفض الصوت حتى GateRangeDb.</summary>
    public float GateDb { get; set; }
    public float GateRangeDb { get; set; } = 12;
    /// <summary>كسب كل نطاق في المعادل (ديسيبل، ±12).</summary>
    public float[] Eq { get; set; } = new float[EqBands];
    public float PreampDb { get; set; }
    public bool Compressor { get; set; }
    public float CompThresholdDb { get; set; } = -24;
    public float CompRatio { get; set; } = 3;
    public float CompAttackMs { get; set; } = 8;
    public float CompReleaseMs { get; set; } = 180;
    public float CompMakeupDb { get; set; }
    /// <summary>وضوح الكلام: إبراز 2–4 كيلوهرتز (ديسيبل، 0 = معطل).</summary>
    public float PresenceDb { get; set; }
    /// <summary>تخفيف صفير حرف السين.</summary>
    public bool DeEss { get; set; }
    /// <summary>سماعة الأذن (crossfeed): 0 معطل … 1 أقصى.</summary>
    public float Crossfeed { get; set; }
    /// <summary>توحيد تلقائي بطيء لمستوى الصوت (بديل normvol).</summary>
    public bool Leveler { get; set; }
    /// <summary>محدد الذروة النهائي: لا يتجاوز الصوت −1 ديسيبل (التضخيم حتى 200٪ بلا تشويش).</summary>
    public bool Limiter { get; set; } = true;

    public FxParams Clone()
    {
        var c = (FxParams)MemberwiseClone();
        c.Eq = (float[])Fix(Eq).Clone();
        return c;
    }

    /// <summary>مصفوفة المعادل دائمًا 10 قيم (ملف إعدادات تالف أو قديم).</summary>
    internal static float[] Fix(float[]? eq)
    {
        var r = new float[EqBands];
        if (eq != null) for (int i = 0; i < Math.Min(EqBands, eq.Length); i++) r[i] = float.IsFinite(eq[i]) ? Math.Clamp(eq[i], -12, 12) : 0;
        return r;
    }

    /// <summary>هل تمر الإشارة كما هي (لا مرحلة فعالة)؟</summary>
    [JsonIgnore]
    public bool IsNeutral =>
        !Mono && Math.Abs(Balance) < 0.001f && HighPassHz <= 0 && HumHz == 0 && GateDb >= 0 && Fix(Eq).All(g => Math.Abs(g) < 0.01f)
        && Math.Abs(PreampDb) < 0.01f && !Compressor && Math.Abs(PresenceDb) < 0.01f && !DeEss && Crossfeed <= 0 && !Leveler;

    public bool SameAs(FxParams o) =>
        Mono == o.Mono && Balance == o.Balance && HighPassHz == o.HighPassHz && HumHz == o.HumHz && GateDb == o.GateDb && GateRangeDb == o.GateRangeDb
        && Fix(Eq).SequenceEqual(Fix(o.Eq)) && PreampDb == o.PreampDb && Compressor == o.Compressor && CompThresholdDb == o.CompThresholdDb
        && CompRatio == o.CompRatio && CompAttackMs == o.CompAttackMs && CompReleaseMs == o.CompReleaseMs && CompMakeupDb == o.CompMakeupDb
        && PresenceDb == o.PresenceDb && DeEss == o.DeEss && Crossfeed == o.Crossfeed && Leveler == o.Leveler && Limiter == o.Limiter;

    /// <summary>قيم سليمة دائمًا (ملف مستورد أو تالف لا يكسر المعالجة).</summary>
    public FxParams Sanitized()
    {
        static float C(float v, float lo, float hi, float def) => float.IsFinite(v) ? Math.Clamp(v, lo, hi) : def;
        var c = Clone();
        c.Balance = C(Balance, -1, 1, 0);
        c.HighPassHz = HighPassHz <= 0 || !float.IsFinite(HighPassHz) ? 0 : Math.Clamp(HighPassHz, 20, 400);
        c.HumHz = HumHz is 50 or 60 ? HumHz : 0;
        c.GateDb = GateDb >= 0 || !float.IsFinite(GateDb) ? 0 : Math.Clamp(GateDb, -80, -20);
        c.GateRangeDb = C(GateRangeDb, 3, 40, 12);
        c.PreampDb = C(PreampDb, -12, 12, 0);
        c.CompThresholdDb = C(CompThresholdDb, -50, 0, -24);
        c.CompRatio = C(CompRatio, 1, 20, 3);
        c.CompAttackMs = C(CompAttackMs, 0.5f, 100, 8);
        c.CompReleaseMs = C(CompReleaseMs, 20, 2000, 180);
        c.CompMakeupDb = C(CompMakeupDb, 0, 18, 0);
        c.PresenceDb = C(PresenceDb, 0, 9, 0);
        c.Crossfeed = C(Crossfeed, 0, 1, 0);
        return c;
    }
}

/// <summary>مؤثر جاهز أو محفوظ: اسم + إعدادات.</summary>
public sealed class FxPreset
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>متى يُستخدم (يظهر تحت الاسم).</summary>
    public string Hint { get; set; } = "";
    public FxParams Params { get; set; } = new();
    [JsonIgnore] public bool BuiltIn { get; init; }
    public override string ToString() => Name;
}

/// <summary>إعدادات الصوت والمؤثرات والميكسر (على هذا الجهاز).</summary>
public sealed class AudioFxSettings
{
    /// <summary>المؤثر المختار: «original» = الصوت الأصلي (المسار القديم لـ VLC حرفيًا)، «custom» = تعديل غير محفوظ.</summary>
    public string PresetId { get; set; } = FxPresets.OriginalId;
    /// <summary>آخر مؤثر استُخدم (Shift+E يعود إليه).</summary>
    public string LastEffectId { get; set; } = "speech";
    /// <summary>الإعدادات بعد تعديل يدوي (PresetId = custom).</summary>
    public FxParams? Custom { get; set; }
    public List<FxPreset> UserPresets { get; set; } = new();
    /// <summary>جهاز الإخراج (null = الجهاز الافتراضي في ويندوز ويتبعه إذا تغيّر).</summary>
    public string? OutputDeviceId { get; set; }
    /// <summary>تعويض تأخير السماعة (بلوتوث مثلًا) بالمللي ثانية: الصوت يُقدَّم بهذا القدر.</summary>
    public int SyncMs { get; set; }

    // ---- الميكسر: مستوى كل قناة 0..200٪ ----
    public int LectureLevel { get; set; } = 100;
    public bool LectureMuted { get; set; }
    public int WebLevel { get; set; } = 100;
    public bool WebMuted { get; set; }
    public int IbadaLevel { get; set; } = 100;
    public bool IbadaMuted { get; set; }
    public int MicLevel { get; set; } = 100;
    public bool MicMuted { get; set; }
    /// <summary>تنظيف صوت الميكروفون في تسجيل الشرح (قطع المنخفض + تقليل الضوضاء + ضاغط).</summary>
    public bool MicClean { get; set; }
    public int SystemLevel { get; set; } = 100;
    public bool SystemMuted { get; set; }

    /// <summary>نُقل إعداد «توحيد مستوى الصوت» القديم مرة واحدة.</summary>
    public bool MigratedNormalize { get; set; }
    /// <summary>وقت آخر نسخة مشتركة طُبِّقت أو أُرسلت (مزامنة الإعدادات بين الأجهزة عبر المكتبة).</summary>
    public DateTime SharedUpdatedUtc { get; set; }

    internal static int Level(int v) => Math.Clamp(v, 0, 200);
}

/// <summary>
/// إعدادات المؤثرات التي تنتقل بين أجهزة الحساب مع المكتبة: المؤثر المختار ومؤثراتي ومستويات الميكسر.
/// لا تنتقل إعدادات الجهاز نفسه: السماعة المختارة وتأخيرها. الأحدث يغلب.
/// </summary>
public sealed class SharedAudioFx
{
    public DateTime UpdatedUtc { get; set; }
    public string PresetId { get; set; } = FxPresets.OriginalId;
    public string LastEffectId { get; set; } = "speech";
    public FxParams? Custom { get; set; }
    public List<FxPreset> UserPresets { get; set; } = new();
    public int LectureLevel { get; set; } = 100;
    public bool LectureMuted { get; set; }
    public int WebLevel { get; set; } = 100;
    public bool WebMuted { get; set; }
    public int IbadaLevel { get; set; } = 100;
    public bool IbadaMuted { get; set; }
    public int MicLevel { get; set; } = 100;
    public bool MicMuted { get; set; }
    public bool MicClean { get; set; }
    public int SystemLevel { get; set; } = 100;
    public bool SystemMuted { get; set; }

    public static SharedAudioFx From(AudioFxSettings a, DateTime stamp) => new()
    {
        UpdatedUtc = stamp, PresetId = a.PresetId, LastEffectId = a.LastEffectId, Custom = a.Custom?.Clone(),
        UserPresets = (a.UserPresets ?? new()).Select(p => new FxPreset { Id = p.Id, Name = p.Name, Hint = p.Hint, Params = p.Params.Clone() }).ToList(),
        LectureLevel = a.LectureLevel, LectureMuted = a.LectureMuted, WebLevel = a.WebLevel, WebMuted = a.WebMuted,
        IbadaLevel = a.IbadaLevel, IbadaMuted = a.IbadaMuted, MicLevel = a.MicLevel, MicMuted = a.MicMuted, MicClean = a.MicClean,
        SystemLevel = a.SystemLevel, SystemMuted = a.SystemMuted,
    };

    /// <summary>يطبّقها على إعدادات هذا الجهاز (بقيم سليمة).</summary>
    public void ApplyTo(AudioFxSettings a)
    {
        a.UserPresets = (UserPresets ?? new()).Where(p => p?.Params != null && !string.IsNullOrEmpty(p.Id))
            .Select(p => new FxPreset { Id = p.Id, Name = p.Name, Hint = p.Hint, Params = p.Params.Sanitized() }).ToList();
        a.Custom = Custom?.Sanitized();
        bool known = PresetId == FxPresets.CustomId ? a.Custom != null : FxPresets.Find(PresetId, a.UserPresets) != null;
        a.PresetId = known ? PresetId : FxPresets.OriginalId;
        a.LastEffectId = string.IsNullOrEmpty(LastEffectId) ? "speech" : LastEffectId;
        a.LectureLevel = AudioFxSettings.Level(LectureLevel); a.LectureMuted = LectureMuted;
        a.WebLevel = AudioFxSettings.Level(WebLevel); a.WebMuted = WebMuted;
        a.IbadaLevel = AudioFxSettings.Level(IbadaLevel); a.IbadaMuted = IbadaMuted;
        a.MicLevel = AudioFxSettings.Level(MicLevel); a.MicMuted = MicMuted; a.MicClean = MicClean;
        a.SystemLevel = AudioFxSettings.Level(SystemLevel); a.SystemMuted = SystemMuted;
        a.SharedUpdatedUtc = UpdatedUtc;
    }

    /// <summary>نفس الإعدادات (بغض النظر عن الوقت).</summary>
    public bool SameAs(SharedAudioFx? o)
    {
        if (o == null) return false;
        static string J(SharedAudioFx x)
        {
            var t = x.UpdatedUtc;
            try { x.UpdatedUtc = default; return System.Text.Json.JsonSerializer.Serialize(x); }
            finally { x.UpdatedUtc = t; }
        }
        return J(this) == J(o);
    }
}

public static class FxPresets
{
    public const string OriginalId = "original";
    public const string CustomId = "custom";

    private static FxParams P(Action<FxParams> set) { var p = new FxParams(); set(p); return p; }
    private static float[] Eq(params float[] g) => FxParams.Fix(g);

    /// <summary>المؤثرات الجاهزة (13). المعرّفات ثابتة: تُحفظ في الإعدادات وفي الدورات.</summary>
    public static readonly IReadOnlyList<FxPreset> BuiltIn = new List<FxPreset>
    {
        new() { BuiltIn = true, Id = OriginalId, Name = "الصوت الأصلي", Hint = "بلا أي معالجة", Params = new FxParams { Limiter = false } },
        new() { BuiltIn = true, Id = "speech", Name = "وضوح الكلام", Hint = "الاختيار المقترح للمحاضرات", Params = P(p =>
            { p.HighPassHz = 80; p.Eq = Eq(-2, -1, 0, 0, 1, 2, 1, 0, 0, 0); p.Compressor = true; p.CompThresholdDb = -22; p.CompRatio = 2.5f; p.CompMakeupDb = 3; p.PresenceDb = 3; p.DeEss = true; }) },
        new() { BuiltIn = true, Id = "quiet", Name = "محاضرة بصوت خافت", Hint = "يرفع الخافت دون أن يعلو المرتفع", Params = P(p =>
            { p.HighPassHz = 80; p.Compressor = true; p.CompThresholdDb = -32; p.CompRatio = 4; p.CompAttackMs = 5; p.CompReleaseMs = 250; p.CompMakeupDb = 10; p.PresenceDb = 2; p.Leveler = true; }) },
        new() { BuiltIn = true, Id = "hall", Name = "قاعة أو مسجد", Hint = "تخفيف الطنين والصدى الظاهر وإبراز الكلام", Params = P(p =>
            { p.HighPassHz = 120; p.HumHz = 50; p.GateDb = -45; p.GateRangeDb = 8; p.Eq = Eq(-4, -3, -2, -1, 0, 3, 2, 0, -1, -2); p.Compressor = true; p.CompThresholdDb = -24; p.CompRatio = 3; p.CompMakeupDb = 4; p.PresenceDb = 4; }) },
        new() { BuiltIn = true, Id = "phone", Name = "تسجيل جوال", Hint = "قطع الهمهمة وإبراز الصوت", Params = P(p =>
            { p.HighPassHz = 120; p.GateDb = -50; p.GateRangeDb = 10; p.Eq = Eq(-3, -2, 0, 1, 2, 3, 1, -1, -2, -3); p.Compressor = true; p.CompThresholdDb = -26; p.CompRatio = 3; p.CompMakeupDb = 5; p.PresenceDb = 2; p.DeEss = true; }) },
        new() { BuiltIn = true, Id = "hum", Name = "إزالة الطنين الكهربائي", Hint = "صوت «ززز» ثابت في الخلفية", Params = P(p => { p.HighPassHz = 70; p.HumHz = 50; }) },
        new() { BuiltIn = true, Id = "fast", Name = "سرعة عالية", Hint = "للتشغيل بسرعة 1.5× فأكثر: وضوح الحروف", Params = P(p =>
            { p.HighPassHz = 100; p.Eq = Eq(-3, -2, -1, 0, 1, 3, 3, 1, 0, 0); p.Compressor = true; p.CompThresholdDb = -22; p.CompRatio = 2.5f; p.CompMakeupDb = 3; p.PresenceDb = 5; p.DeEss = true; }) },
        new() { BuiltIn = true, Id = "night", Name = "وضع ليلي", Hint = "ضغط قوي: لا مفاجآت في الصوت", Params = P(p =>
            { p.HighPassHz = 90; p.Eq = Eq(-4, -2, 0, 0, 0, 1, 0, -1, -2, -2); p.Compressor = true; p.CompThresholdDb = -34; p.CompRatio = 6; p.CompAttackMs = 3; p.CompReleaseMs = 300; p.CompMakeupDb = 8; p.Leveler = true; }) },
        new() { BuiltIn = true, Id = "earbuds", Name = "سماعة أذن", Hint = "راحة الأذن في الجلسات الطويلة", Params = P(p =>
            { p.Eq = Eq(1, 0, 0, 0, 0, -1, -2, -2, -2, -2); p.Crossfeed = 0.45f; p.DeEss = true; }) },
        new() { BuiltIn = true, Id = "laptop", Name = "سماعات اللابتوب", Hint = "خفض الباص الذي يشوّش وإبراز الكلام", Params = P(p =>
            { p.HighPassHz = 150; p.Eq = Eq(-6, -3, 0, 1, 2, 3, 2, 0, 0, 0); p.Compressor = true; p.CompThresholdDb = -24; p.CompRatio = 3; p.CompMakeupDb = 5; p.PresenceDb = 2; }) },
        new() { BuiltIn = true, Id = "mono", Name = "صوت في جهة واحدة", Hint = "يُسمع الصوت في الأذنين", Params = P(p => { p.Mono = true; }) },
        new() { BuiltIn = true, Id = "quran", Name = "التلاوة والقرآن", Hint = "دفء وضغط خفيف", Params = P(p =>
            { p.HighPassHz = 60; p.Eq = Eq(1, 2, 1, 0, 0, 1, 1, 0, 0, 0); p.Compressor = true; p.CompThresholdDb = -20; p.CompRatio = 2; p.CompAttackMs = 15; p.CompReleaseMs = 300; p.CompMakeupDb = 2; }) },
        new() { BuiltIn = true, Id = "general", Name = "فيديو عام أو موسيقى", Hint = "توحيد المستوى مع المحدد فقط", Params = P(p => { p.Leveler = true; }) },
    };

    public static FxPreset? Find(string? id, IEnumerable<FxPreset>? user = null)
    {
        if (string.IsNullOrEmpty(id)) return null;
        return BuiltIn.FirstOrDefault(p => p.Id == id) ?? user?.FirstOrDefault(p => p.Id == id);
    }
}
