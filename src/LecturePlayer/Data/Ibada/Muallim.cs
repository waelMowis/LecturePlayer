using System.Collections.Concurrent;

namespace LecturePlayer.Data;

/// <summary>
/// «المصحف المعلم»: تلاوة الشيخ محمود خليل الحصري (المعلم) آيةً آية من EveryAyah.com.
/// لا تُضمَّن الملفات في المثبّت (مئات الميجابايت): تُحمَّل كل آية عند الحاجة وتُحفظ على الجهاز، فما سُمع مرة يعمل بلا إنترنت.
/// الملفات مجانية للاستخدام الشخصي والتعليمي، وحق التلاوة للقارئ؛ لذلك يُذكر القارئ والمصدر تحت الشريط.
/// </summary>
public static class MuallimAudio
{
    public const string Folder = "Husary_Muallim_128kbps";
    public const string Credit = "التلاوة: الشيخ محمود خليل الحصري (المصحف المعلم)، والملفات من EveryAyah.com.";
    public const string SiteUrl = "https://everyayah.com";

    public static string Url(int sura, int aya) => $"https://everyayah.com/data/{Folder}/{sura:000}{aya:000}.mp3";

    /// <summary>للفحص: مكان الملفات وطريقة التنزيل بلا شبكة.</summary>
    internal static string? CacheDirForTest;
    internal static Func<int, int, CancellationToken, Task<byte[]>>? FetchForTest;

    public static string CacheDir => CacheDirForTest ?? Path.Combine(Storage.AppDataDir, "offline", "quran-audio", Folder);
    public static string PathOf(int sura, int aya) => Path.Combine(CacheDir, $"{sura:000}{aya:000}.mp3");

    public static bool Has(int sura, int aya)
    {
        try { var f = new FileInfo(PathOf(sura, aya)); return f.Exists && f.Length > 512; } catch { return false; }
    }

    private static readonly HttpClient Http = CreateHttp();
    private static HttpClient CreateHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Masar-LecturePlayer");
        return h;
    }

    private static readonly ConcurrentDictionary<string, Task<string>> InFlight = new();

    /// <summary>مسار ملف الآية على الجهاز، ويُنزَّل أولًا إن لم يكن محفوظًا. التنزيل نفسه لا يتكرر إن طُلب مرتين معًا.</summary>
    public static Task<string> GetAsync(int sura, int aya, CancellationToken ct = default)
    {
        if (Has(sura, aya)) return Task.FromResult(PathOf(sura, aya));
        string key = $"{sura}:{aya}";
        var t = InFlight.GetOrAdd(key, _ => DownloadAsync(sura, aya));
        return ct.CanBeCanceled ? t.WaitAsync(ct) : t;
    }

    private static async Task<string> DownloadAsync(int sura, int aya)
    {
        try
        {
            byte[] data = FetchForTest != null
                ? await FetchForTest(sura, aya, CancellationToken.None).ConfigureAwait(false)
                : await Http.GetByteArrayAsync(Url(sura, aya)).ConfigureAwait(false);
            if (!LooksLikeMp3(data)) throw new InvalidDataException("ليس ملف صوت");
            string path = PathOf(sura, aya);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string part = path + ".part";
            await File.WriteAllBytesAsync(part, data).ConfigureAwait(false);
            File.Move(part, path, overwrite: true);
            return path;
        }
        finally { InFlight.TryRemove($"{sura}:{aya}", out _); }
    }

    /// <summary>ملف MP3: يبدأ بوسم ID3 أو بإطار صوت (0xFFEx)، لا صفحة خطأ HTML.</summary>
    internal static bool LooksLikeMp3(byte[] d) =>
        d.Length > 512 && ((d[0] == 'I' && d[1] == 'D' && d[2] == '3') || (d[0] == 0xFF && (d[1] & 0xE0) == 0xE0));
}

/// <summary>
/// ترتيب التشغيل في «المصحف المعلم» (بلا صوت ولا واجهة، فيُفحص وحده): قائمة خطوات تُبنى من المقطع.
/// - «آية آية»: كل آية تُكرَّر <see cref="Repeat"/> مرة متتالية ثم التي بعدها.
/// - «ربط تراكمي»: كل آية جديدة تُكرَّر، ثم يُقرأ من أول المقطع حتى هذه الآية مرة واحدة لربطها بما قبلها.
/// والمقطع كله يُعاد <see cref="Loop"/> مرة (0 = بلا حد). تغيير التكرار أو الطريقة أثناء التلاوة يُطبَّق من الآية الجارية.
/// </summary>
public sealed class MuallimPlan
{
    /// <summary>خطوة: رقم الآية في المقطع، ورقم المرة من عددها، ورقم «الربط» (0 = آية جديدة).</summary>
    public readonly record struct Step(int Index, int Rep, int Of, int Link);

    public IReadOnlyList<(int Sura, int Aya)> Ayahs { get; }
    public int Repeat { get; private set; }
    public int Loop { get; private set; }
    public bool Cumulative { get; private set; }
    public int LoopDone { get; private set; }
    private List<Step> _steps = new();
    private int _pos;

    public MuallimPlan(IReadOnlyList<(int Sura, int Aya)> ayahs, int repeat, int loop, bool cumulative = false)
    {
        if (ayahs.Count == 0) throw new ArgumentException("مقطع فارغ", nameof(ayahs));
        Ayahs = ayahs;
        Repeat = Math.Max(1, repeat);
        Loop = Math.Max(0, loop);
        Cumulative = cumulative;
        Build();
    }

    private void Build()
    {
        _steps = new List<Step>();
        for (int k = 0; k < Ayahs.Count; k++)
        {
            for (int r = 0; r < Repeat; r++) _steps.Add(new Step(k, r, Repeat, 0));
            // الربط: من أول المقطع حتى الآية الجديدة (بعد الآية الثانية فأكثر)
            if (Cumulative && k > 0)
                for (int j = 0; j <= k; j++) _steps.Add(new Step(j, 0, 1, k));
        }
    }

    public IReadOnlyList<Step> Steps => _steps;
    public Step CurrentStep => _steps[_pos];
    public int Index => CurrentStep.Index;
    public int RepeatDone => CurrentStep.Rep;
    /// <summary>في خطوة ربط: آخر آية يُربط حتى هي (رقمها في المقطع)، وإلا -1.</summary>
    public int LinkUntil => CurrentStep.Link > 0 ? CurrentStep.Link : -1;
    public (int Sura, int Aya) Current => Ayahs[Index];

    /// <summary>بعد انتهاء الآية (ووقت ترديدها): الخطوة التالية، أو أول المقطع من جديد. false = انتهى.</summary>
    public bool Advance()
    {
        if (++_pos < _steps.Count) return true;
        LoopDone++;
        if (Loop == 0 || LoopDone < Loop) { _pos = 0; return true; }
        _pos = _steps.Count - 1;
        return false;
    }

    /// <summary>ينتقل إلى أول قراءة لآية (لا إلى خطوة ربط).</summary>
    public void JumpTo(int index)
    {
        index = Math.Clamp(index, 0, Ayahs.Count - 1);
        _pos = Math.Max(0, _steps.FindIndex(s => s.Index == index && s.Link == 0));
    }

    /// <summary>تغيير التكرار أثناء التشغيل: يُطبَّق على الآية الجارية فورًا (تكمل عدّها بالعدد الجديد).</summary>
    public void SetRepeat(int repeat)
    {
        var cur = CurrentStep;
        Repeat = Math.Max(1, repeat);
        Rebuild(cur);
    }

    public void SetLoop(int loop) => Loop = Math.Max(0, loop);

    public void SetCumulative(bool on)
    {
        if (on == Cumulative) return;
        var cur = CurrentStep;
        Cumulative = on;
        Rebuild(cur with { Link = 0 });
    }

    private void Rebuild(Step cur)
    {
        Build();
        int i = _steps.FindIndex(s => s.Index == cur.Index && s.Link == cur.Link && s.Rep == Math.Min(cur.Rep, s.Of - 1));
        if (i < 0) i = _steps.FindIndex(s => s.Index == cur.Index && s.Link == 0);
        _pos = Math.Max(0, i);
    }

    public int IndexOf(int sura, int aya)
    {
        for (int i = 0; i < Ayahs.Count; i++) if (Ayahs[i].Sura == sura && Ayahs[i].Aya == aya) return i;
        return -1;
    }
}
