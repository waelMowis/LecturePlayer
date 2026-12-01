using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// «ابحث عن الملفات غير الموجودة»: فيديوهات وكتب مسجّلة بمسار من جهاز آخر (أو نُقلت): يُبحث عنها باسم الملف داخل مجلد يختاره المستخدم.
/// اسم واحد = يُعتمد؛ أكثر من ملف بالاسم نفسه = يُختار الذي تتطابق أسماء مجلداته الأخيرة مع المسار القديم، وإن تساوى اثنان لا يُختار أيٌّ منهما
/// (يُذكر للمستخدم) — لا تخمين. المسار المكتوب في المكتبة لا يتغير (للأجهزة الأخرى): يُسجَّل تحويل خاص بهذا الجهاز كما في «حدّد مكانه الجديد».
/// </summary>
internal sealed partial class MainForm
{
    internal sealed record MissingResult(int Missing, int Found, List<string> Ambiguous, List<string> NotFound);

    /// <summary>مجلدات لا يُبحث فيها (النظام والبرامج والسلة).</summary>
    private static readonly string[] SkipDirs = { "$Recycle.Bin", "System Volume Information", "Windows", "Program Files", "Program Files (x86)", "ProgramData", "node_modules", ".git", "AppData" };

    /// <summary>فهرس «اسم الملف ← مساراته» داخل المجلد (بلا مجلدات النظام ولا الروابط الرمزية).</summary>
    internal static Dictionary<string, List<string>> IndexFiles(string root, HashSet<string> names, CancellationToken ct)
    {
        var index = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var stack = new Stack<string>(); stack.Push(root);
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            string d = stack.Pop();
            try
            {
                foreach (string f in Directory.EnumerateFiles(d))
                {
                    string n = Path.GetFileName(f);
                    if (!names.Contains(n)) continue;
                    if (!index.TryGetValue(n, out var l)) index[n] = l = new();
                    l.Add(f);
                }
                foreach (string sub in Directory.EnumerateDirectories(d))
                {
                    var info = new DirectoryInfo(sub);
                    if (info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.Attributes.HasFlag(FileAttributes.System)) continue;
                    if (SkipDirs.Contains(info.Name, StringComparer.OrdinalIgnoreCase)) continue;
                    stack.Push(sub);
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
        }
        return index;
    }

    /// <summary>أفضل مرشّح لمسار قديم: الوحيد بالاسم، أو صاحب أكثر أسماء مجلدات أخيرة متطابقة (بلا تعادل). null = لا يوجد أو غير محسوم.</summary>
    internal static string? PickCandidate(string oldPath, List<string>? candidates, out bool ambiguous)
    {
        ambiguous = false;
        if (candidates == null || candidates.Count == 0) return null;
        if (candidates.Count == 1) return candidates[0];
        static string[] Dirs(string p) => (Path.GetDirectoryName(p) ?? "").Split('\\', '/').Where(s => s.Length > 0).Reverse().ToArray();
        var old = Dirs(oldPath);
        int Score(string c) { var cd = Dirs(c); int s = 0; while (s < old.Length && s < cd.Length && string.Equals(old[s], cd[s], StringComparison.OrdinalIgnoreCase)) s++; return s; }
        var scored = candidates.Select(c => (c, s: Score(c))).OrderByDescending(x => x.s).ToList();
        if (scored[0].s > 0 && scored[0].s > scored[1].s) return scored[0].c;
        ambiguous = true;
        return null;
    }

    /// <summary>البحث والتطبيق على المكتبة المفتوحة. folder = مكان البحث.</summary>
    internal async Task<MissingResult> FindMissingFilesAsync(string folder, CancellationToken ct = default)
    {
        string libDir = Path.GetDirectoryName(_libraryPath) ?? "";
        var videos = _library.AllVideos.Where(v => !v.IsOnline && !v.IsWebLesson && !v.IsLegacyPage && !FileCache.Exists(v.LocalPath)
            && !(SignedIn && _mirror != null && _mirror.RemoteOnly.ContainsKey(_mirror.RelativeOf(v.LocalPath) ?? "\0"))).ToList();
        var books = _library.Books.Where(b => !b.IsOnline && b.Path.Length > 0 && !FileCache.Exists(b.LocalPath)).ToList();
        int missing = videos.Count + books.Count;
        if (missing == 0) return new(0, 0, new(), new());

        var names = new HashSet<string>(videos.Select(v => Path.GetFileName(v.Path)).Concat(books.Select(b => Path.GetFileName(b.Path))).Where(n => n.Length > 0), StringComparer.OrdinalIgnoreCase);
        var index = await Task.Run(() => IndexFiles(folder, names, ct), ct);

        var found = new List<(string Old, string New)>();
        var ambiguous = new List<string>(); var notFound = new List<string>();
        void Try(string oldPath, string label, Action<string> apply)
        {
            string? c = PickCandidate(oldPath, index.GetValueOrDefault(Path.GetFileName(oldPath)), out bool amb);
            if (c != null) { apply(c); found.Add((oldPath, c)); }
            else (amb ? ambiguous : notFound).Add(label);
        }
        foreach (var v in videos) Try(v.Path, v.Title.Length > 0 ? v.Title : Path.GetFileName(v.Path), c => v.LocalPath = c);
        foreach (var b in books) Try(b.Path, b.Title.Length > 0 ? b.Title : Path.GetFileName(b.Path), c => b.LocalPath = c);

        // تحويل لكل مجلد قديم ← جديد: يبقى بعد إعادة الفتح، ويُصلح ما في المجلد نفسه لو أُضيف لاحقًا
        foreach (var pair in found.Select(f => (From: Path.GetDirectoryName(f.Old) ?? "", To: Path.GetDirectoryName(f.New) ?? ""))
                     .Where(p => p.From.Length > 0 && !string.Equals(p.From, p.To, StringComparison.OrdinalIgnoreCase)).Distinct())
        {
            _settings.PathMappings.RemoveAll(m => string.Equals(m.From, pair.From, StringComparison.OrdinalIgnoreCase));
            _settings.PathMappings.Insert(0, new PathMapping { From = pair.From, To = pair.To });
        }
        if (found.Count > 0)
        {
            FileCache.Clear();
            SaveSettings();
            RebuildTree();
            RebuildShelf();
            Log.Info($"missing files: {found.Count}/{missing} found under {folder}");
        }
        return new(missing, found.Count, ambiguous, notFound);
    }

    private async void FindMissingFilesDialog()
    {
        string? folder = PickFolder(this, "أين تبحث عن الملفات غير الموجودة؟ (مثل القرص D أو مجلد «المستندات» أو قرص خارجي)");
        if (folder == null) return;
        ShowStatus("يُبحث عن الملفات غير الموجودة في " + folder + "…", 120);
        MissingResult r;
        try { r = await FindMissingFilesAsync(folder); }
        catch (Exception ex) { Dialogs.Error(this, "تعذّر البحث: " + ex.Message); return; }
        ShowStatus("", 0);
        if (r.Missing == 0) { Dialogs.Info(this, "كل ملفات هذه المكتبة موجودة على هذا الجهاز."); return; }
        var lines = new List<string> { $"وُجد {r.Found} من {r.Missing} ملف غير موجود." };
        if (r.Ambiguous.Count > 0) lines.Add($"\nلم يُحسم ({r.Ambiguous.Count}) — أكثر من ملف بالاسم نفسه؛ حدّد مكان كل منها يدويًا:\n• " + string.Join("\n• ", r.Ambiguous.Take(8)) + (r.Ambiguous.Count > 8 ? "\n…" : ""));
        if (r.NotFound.Count > 0) lines.Add($"\nلم يوجد ({r.NotFound.Count}):\n• " + string.Join("\n• ", r.NotFound.Take(8)) + (r.NotFound.Count > 8 ? "\n…" : ""));
        Dialogs.Info(this, string.Join("\n", lines));
    }
}
