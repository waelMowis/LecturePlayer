using LecturePlayer.Data;

namespace LecturePlayer.UI;

/// <summary>
/// صفحة «الأذكار» في «عبادتي» (UI/Web/adhkar.html): الأقسام على الجانب، وأذكار القسم بطاقات لكل منها عدّاده.
/// الصفحة تعدّ وترسل ما بقي من كل ذكر، والتقدّم في كل قسم يبقى ما دام اليوم نفسه. عند إتمام القسم يُستدعى <see cref="Completed"/>.
/// </summary>
internal sealed class AdhkarPage : IbadaWebPage
{
    private readonly Func<AdhkarBook> _book;
    private readonly Func<DateOnly> _today;
    private readonly Dictionary<string, (DateOnly Day, AdhkarProgress P)> _progress;
    private string? _category;

    public event Action<string>? Completed;
    internal AdhkarProgress? ProgressForTest => _category != null && _progress.TryGetValue(_category, out var e) ? e.P : null;

    /// <param name="progress">التقدّم محفوظ خارج الصفحة: يبقى بعد إغلاق النافذة وفتحها في اليوم نفسه.</param>
    public AdhkarPage(Func<AdhkarBook> book, Func<DateOnly> today, Dictionary<string, (DateOnly Day, AdhkarProgress P)> progress)
        : base("adhkar", "masarAdhkar", "تحتاج الأذكار مكوّن WebView2 من Microsoft.")
    {
        _book = book;
        _today = today;
        _progress = progress;
        Command += OnCommand;
        Reloading += RenderAll;
    }

    /// <summary>يفتح قسمًا (ويكمل من حيث توقفت فيه اليوم).</summary>
    public void Open(string categoryId)
    {
        if (_book()[categoryId] == null) return;
        _category = categoryId;
        RenderAll();
    }

    /// <summary>عند ظهور الصفحة: قسم الوقت (الصباح قبل الظهر، والمساء بعده) إن لم يُفتح قسم.</summary>
    public void OnShown(bool morning)
    {
        if (_category == null || _book()[_category] == null) _category = morning ? AdhkarBook.Morning : AdhkarBook.Evening;
        RenderAll();
        OnShown();
    }

    /// <summary>تقدّم القسم اليوم (يبدأ من جديد في يوم جديد).</summary>
    private AdhkarProgress Today(AdhkarCategory cat)
    {
        var today = _today();
        if (!_progress.TryGetValue(cat.Id, out var e) || e.Day != today || e.P.Total != cat.Items.Count) _progress[cat.Id] = e = (today, new AdhkarProgress(cat));
        return e.P;
    }

    private void RenderAll()
    {
        var cats = _book().Categories;
        Render(new
        {
            cur = _category,
            cats = cats.Select(c => new { id = c.Id, title = c.Title, items = c.Items.Select(ItemModel) }),
            left = cats.ToDictionary(c => c.Id, c => Today(c).Left),
        });
    }

    /// <summary>سورة تبدأ بالبسملة: البسملة وحدها في سطر فوقها (احترامًا لكلام الله)، كما في المصحف.</summary>
    private static object ItemModel(Dhikr d)
    {
        var (has, rest) = Quran.SplitBasmala(d.Text);
        return new { head = has ? Quran.Basmala : null, text = WithAyahNumbers(rest), count = Math.Max(1, d.Count), virtue = d.Virtue, reference = d.Reference };
    }

    /// <summary>ما في الأذكار من القرآن: الإخلاص والمعوّذتان وآية الكرسي وآخر البقرة.</summary>
    private static readonly (int Sura, int From, int To)[] Verses = { (112, 1, 4), (113, 1, 5), (114, 1, 6), (2, 255, 255), (2, 285, 286) };

    /// <summary>الآيات تُفصل بأرقامها كما في المصحف، فلا تتصل آية بآية، ورقم الآية لا ينفصل عنها في سطر. وما ليس قرآنًا يبقى كما هو.</summary>
    internal static string WithAyahNumbers(string text)
    {
        if (Quran.Current is not { } q) return text;
        foreach (var (sura, from, to) in Verses)
        {
            var ayas = Enumerable.Range(from, to - from + 1).Select(a =>
            {
                string t = q.Page(q.PageOf(sura, a)).First(x => x.Sura == sura && x.Aya == a).Text;
                return (No: a, Text: a == 1 ? Quran.SplitBasmala(t).Remainder : t);
            }).ToList();
            if (string.Join(" ", ayas.Select(a => a.Text)) == text)
                return string.Join(" ", ayas.Select(a => $"{a.Text}\u00A0﴿{QuranPage.ArabicDigits(a.No)}﴾"));
        }
        return text;
    }

    private void OnCommand(System.Text.Json.JsonElement m)
    {
        if (_book()[m.GetProperty("cat").GetString() ?? ""] is not { } cat) return;
        // الصفحة مفتوحة من أمس: تكمل ما بدأته حتى تُفتح من جديد
        var p = _progress.TryGetValue(cat.Id, out var e) ? e.P : Today(cat);
        switch (m.GetProperty("a").GetString())
        {
            case "open": _category = cat.Id; break;
            case "again": p.Restart(); break;
            case "left":
                if (p.Set(m.GetProperty("i").GetInt32(), m.GetProperty("n").GetInt32())) Completed?.Invoke(cat.Id);
                break;
            case "copy":
                int i = m.GetProperty("i").GetInt32();
                if (i < 0 || i >= cat.Items.Count) break;
                try { Clipboard.SetText(CopyText(cat.Items[i])); } catch (Exception ex) { Log.Error("adhkar copy", ex); }
                break;
        }
    }

    /// <summary>الذكر ومرجعه كما يُنسخان: البسملة في سطرها، والآيات بأرقامها.</summary>
    internal static string CopyText(Dhikr d)
    {
        var (has, rest) = Quran.SplitBasmala(d.Text);
        string text = (has ? Quran.Basmala + "\r\n" : "") + WithAyahNumbers(rest);
        return string.IsNullOrWhiteSpace(d.Reference) ? text : text + "\r\n" + d.Reference;
    }
}
