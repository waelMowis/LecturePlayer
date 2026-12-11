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
/// ترتيب التشغيل في «المصحف المعلم» (بلا صوت ولا واجهة، فيُفحص وحده): آيات المقطع بالترتيب،
/// وكل آية تُكرَّر <see cref="Repeat"/> مرة، والمقطع كله <see cref="Loop"/> مرة (0 = بلا حد).
/// </summary>
public sealed class MuallimPlan
{
    public IReadOnlyList<(int Sura, int Aya)> Ayahs { get; }
    public int Repeat { get; private set; }
    public int Loop { get; private set; }

    /// <summary>تغيير التكرار أثناء التشغيل: يُطبَّق على الآية الجارية فورًا.</summary>
    public void SetRepeat(int repeat) => Repeat = Math.Max(1, repeat);
    public void SetLoop(int loop) => Loop = Math.Max(0, loop);
    public int Index { get; private set; }
    public int RepeatDone { get; private set; }
    public int LoopDone { get; private set; }

    public MuallimPlan(IReadOnlyList<(int Sura, int Aya)> ayahs, int repeat, int loop)
    {
        if (ayahs.Count == 0) throw new ArgumentException("مقطع فارغ", nameof(ayahs));
        Ayahs = ayahs;
        Repeat = Math.Max(1, repeat);
        Loop = Math.Max(0, loop);
    }

    public (int Sura, int Aya) Current => Ayahs[Index];

    /// <summary>بعد انتهاء الآية (ووقت ترديدها): التكرار التالي، أو الآية التالية، أو أول المقطع من جديد. false = انتهى.</summary>
    public bool Advance()
    {
        if (++RepeatDone < Repeat) return true;
        RepeatDone = 0;
        if (++Index < Ayahs.Count) return true;
        LoopDone++;
        if (Loop == 0 || LoopDone < Loop) { Index = 0; return true; }
        Index = Ayahs.Count - 1;
        return false;
    }

    public void JumpTo(int index)
    {
        Index = Math.Clamp(index, 0, Ayahs.Count - 1);
        RepeatDone = 0;
    }

    public int IndexOf(int sura, int aya)
    {
        for (int i = 0; i < Ayahs.Count; i++) if (Ayahs[i].Sura == sura && Ayahs[i].Aya == aya) return i;
        return -1;
    }
}
