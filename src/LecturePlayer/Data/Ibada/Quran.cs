using System.Security.Cryptography;
using System.Xml.Linq;

namespace LecturePlayer.Data;

/// <summary>
/// نص المصحف من مشروع Tanzil (الرسم العثماني، رواية حفص) كما هو حرفًا بحرف، وبيانات السور وصفحات مصحف المدينة (604) من quran-data.xml.
/// لا يُعدَّل النص: يُعرض كما في الملف، وتُضاف أرقام الآيات عند العرض فقط. الرخصة: CC BY 3.0 مع الإشارة إلى tanzil.net.
/// </summary>
public sealed class Quran
{
    public sealed record Sura(int Index, string Name, int Ayas, int Start);
    public sealed record Ayah(int Sura, int Aya, string Text);

    /// <summary>البسملة كما في نص Tanzil (الآية الأولى من الفاتحة).</summary>
    public const string Basmala = "بِسْمِ ٱللَّهِ ٱلرَّحْمَٰنِ ٱلرَّحِيمِ";

    /// <summary>
    /// نص Tanzil يضع البسملة في أول الآية الأولى من كل سورة (عدا الفاتحة، فهي آيتها الأولى، والتوبة بلا بسملة).
    /// تُفصل لتُكتب وحدها في سطر فوق السورة كما في المصحف، احترامًا لكلام الله، وكذلك في الأذكار.
    /// </summary>
    public static (bool HasBasmala, string Remainder) SplitBasmala(string text)
    {
        foreach (string b in BasmalaForms)
            if (text.StartsWith(b + " ", StringComparison.Ordinal)) return (true, text[(b.Length + 1)..].TrimStart());
        return (false, text);
    }

    /// <summary>
    /// صور البسملة في أول السور كما في نص Tanzil: المعتادة، وفي التين (95) والقدر (97) بشدّة على الباء («بِّسْمِ»)
    /// لأن Tanzil يكتب إدغام ما قبلها. تُكتب فوق السورة بالصورة المعتادة كما في مصحف المدينة.
    /// </summary>
    internal static readonly string[] BasmalaForms = { Basmala, "\u0628\u0651\u0650" + Basmala[2..] };

    public const string TextResource = "quran-uthmani.txt", DataResource = "quran-data.xml";
    public const string Attribution = "نص المصحف من مشروع Tanzil (tanzil.net) برخصة CC BY 3.0، كما هو دون تعديل.";
    public const string TanzilUrl = "https://tanzil.net";

    public IReadOnlyList<Sura> Suras { get; }
    /// <summary>بداية كل صفحة (سورة، آية)، بالترتيب: العنصر 0 = الصفحة 1.</summary>
    public IReadOnlyList<(int Sura, int Aya)> PageStarts { get; }
    private readonly List<Ayah> _ayahs;
    private readonly Dictionary<(int, int), int> _index = new();
    /// <summary>أسطر الإشعار في رأس ملف النص (تبدأ بـ #) كما هي.</summary>
    public IReadOnlyList<string> Notice { get; }

    public int PageCount => PageStarts.Count;
    public int AyahCount => _ayahs.Count;

    public Quran(string text, string dataXml)
    {
        _ayahs = new List<Ayah>();
        var notice = new List<string>();
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.Length == 0) continue;
            if (line.StartsWith('#')) { notice.Add(line); continue; }
            var parts = line.Split('|', 3);
            if (parts.Length != 3 || !int.TryParse(parts[0], out int s) || !int.TryParse(parts[1], out int a)) continue;
            _index[(s, a)] = _ayahs.Count;
            _ayahs.Add(new Ayah(s, a, parts[2]));
        }
        Notice = notice;
        var x = XDocument.Parse(dataXml);
        Suras = x.Descendants("sura").Select(e => new Sura((int)e.Attribute("index")!, (string)e.Attribute("name")!, (int)e.Attribute("ayas")!, (int?)e.Attribute("start") ?? 0)).OrderBy(s => s.Index).ToList();
        PageStarts = x.Descendants("page").OrderBy(e => (int)e.Attribute("index")!).Select(e => ((int)e.Attribute("sura")!, (int)e.Attribute("aya")!)).ToList();
    }

    /// <summary>آيات الصفحة (1..عدد الصفحات).</summary>
    public IReadOnlyList<Ayah> Page(int page)
    {
        page = Math.Clamp(page, 1, Math.Max(1, PageCount));
        if (PageCount == 0) return Array.Empty<Ayah>();
        int from = _index.GetValueOrDefault(PageStarts[page - 1], -1);
        int to = page < PageCount ? _index.GetValueOrDefault(PageStarts[page], _ayahs.Count) : _ayahs.Count;
        return from < 0 ? Array.Empty<Ayah>() : _ayahs.GetRange(from, Math.Max(0, to - from));
    }

    /// <summary>صفحة الآية.</summary>
    public int PageOf(int sura, int aya)
    {
        if (!_index.TryGetValue((sura, aya), out int i)) return 1;
        int page = 1;
        for (int p = 0; p < PageCount; p++)
            if (_index.TryGetValue(PageStarts[p], out int start) && start <= i) page = p + 1; else if (start > i) break;
        return page;
    }

    public string SuraName(int index) => index >= 1 && index <= Suras.Count ? Suras[index - 1].Name : "";

    // ---- المضمَّن ----

    /// <summary>للفحص: مصحف بديل (نص تجريبي).</summary>
    internal static Quran? ForTest;
    private static Quran? _loaded;
    private static bool _tried;

    /// <summary>المصحف إن كان قد حُمّل (بلا تحميله): للرئيسية تكتب اسم السورة دون أن تبطئ الفتح.</summary>
    public static Quran? Loaded => ForTest ?? _loaded;

    /// <summary>المصحف المضمّن، أو null إن لم يُضمَّن ملفا Tanzil.</summary>
    public static Quran? Current
    {
        get
        {
            if (ForTest != null) return ForTest;
            if (_tried) return _loaded;
            _tried = true;
            try
            {
                string? t = Read(TextResource), d = Read(DataResource);
                if (t != null && d != null) _loaded = new Quran(t, d);
            }
            catch (Exception ex) { Log.Error("quran load", ex); }
            return _loaded;
        }
    }

    private static string? Read(string name)
    {
        using var s = typeof(Quran).Assembly.GetManifestResourceStream(name);
        if (s == null) return null;
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    /// <summary>بصمة SHA-256 لملف مضمَّن كما هو.</summary>
    public static string? Hash(string resource)
    {
        using var s = typeof(Quran).Assembly.GetManifestResourceStream(resource);
        return s == null ? null : Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }

    /// <summary>رابط السورة على surahquran.com (للقراءة والمراجعة هناك).</summary>
    public static string SurahQuranUrl(int sura) => $"https://surahquran.com/{sura}.html";
}
