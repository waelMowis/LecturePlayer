using System.Text.Json;
using System.Text.Json.Nodes;

namespace LecturePlayer.Data;

/// <summary>
/// «المكتبة في مجلد واحد»: ملف المكتبة وكل ما يحفظه «مسار» لها (سجل المذاكرة لكل جهاز، والشرح على الكتب،
/// والسبورات والدفاتر والكتب المشروحة والتسجيلات وفيديوهات العروض ونصوص الفيديوهات) داخل مجلد واحد
/// «مسار - ‹اسم ملف المكتبة›» — بدل أن تختلط بمجلدات المستخدم بجوار المكتبة.
///
/// كل ما يحفظه «مسار» يُكتب بجوار ملف المكتبة، فالمكتبة داخل مجلدها تعني تلقائيًا أن كل جديد يُكتب داخله.
/// والمكتبات القديمة تُنقل مرة واحدة (بموافقة المستخدم): نقل لا نسخ، ولا يُحذف شيء ولا يُكتب فوق ملف،
/// وإن تعذّر نقل أي عنصر يعود كل ما نُقل إلى مكانه.
/// </summary>
public static class LibraryPackage
{
    public const string Prefix = "مسار - ";

    /// <summary>مجلدات «مسار» التي تُنشأ بجوار المكتبة (وقد تشترك فيها مكتبتان في المجلد نفسه).</summary>
    public static readonly string[] SharedFolders = { "transcripts", "سبوراتي", "دفاتري", "شروحاتي", "تسجيلاتي", "فيديوهات العروض" };

    public static string FolderName(string libraryPath) => Prefix + Path.GetFileNameWithoutExtension(libraryPath);

    /// <summary>المكتبة داخل مجلدها «مسار - ‹الاسم›» بالفعل.</summary>
    public static bool IsPackaged(string libraryPath)
    {
        try
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(libraryPath)) ?? "";
            return string.Equals(Path.GetFileName(dir.TrimEnd('\\', '/')), FolderName(libraryPath), StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>مكان المكتبة داخل مجلدها، بجوار مكانها الحالي.</summary>
    public static string PackagedPathFor(string libraryPath)
    {
        string full = Path.GetFullPath(libraryPath);
        return Path.Combine(Path.GetDirectoryName(full) ?? ".", FolderName(full), Path.GetFileName(full));
    }

    /// <summary>مكتبة جديدة أو «حفظ باسم» أو «نقل»: المكان المختار يصير مجلدها (إلا إن كان مجلدها بالفعل).</summary>
    public static string PathForNew(string chosenPath) => IsPackaged(chosenPath) ? Path.GetFullPath(chosenPath) : PackagedPathFor(chosenPath);

    /// <summary>
    /// المكتبة لم تعد في مكانها القديم لأنها جُمعت في مجلدها (من هذا الجهاز أو من جهاز آخر عبر المزامنة):
    /// المكان الجديد، أو null.
    /// </summary>
    public static string? FindMoved(string? oldPath)
    {
        if (string.IsNullOrWhiteSpace(oldPath)) return null;
        try
        {
            if (File.Exists(oldPath) || IsPackaged(oldPath)) return null;
            string moved = PackagedPathFor(oldPath);
            return File.Exists(moved) ? moved : null;
        }
        catch { return null; }
    }

    /// <summary>مكتبة مجموعة في مجلدها ظهر ملفها القديم بجوار المجلد (غالبًا جهاز آخر لم يُحدَّث ما زال يحفظ هناك).</summary>
    public static string? StrayOldCopy(string packagedPath)
    {
        try
        {
            if (!IsPackaged(packagedPath)) return null;
            string folder = Path.GetDirectoryName(Path.GetFullPath(packagedPath))!;
            string old = Path.Combine(Path.GetDirectoryName(folder) ?? ".", Path.GetFileName(packagedPath));
            return File.Exists(old) ? old : null;
        }
        catch { return null; }
    }

    // ---------------------------------------------------------------- الخطة

    public sealed record Item(string From, string To, bool IsDir, bool Copy, string Label);

    public sealed class Plan
    {
        public required string Library { get; init; }
        public required string Target { get; init; }
        public required string Folder { get; init; }
        public List<Item> Items { get; } = new();
        /// <summary>مكتبات أخرى في المجلد نفسه (المجلدات المشتركة يُنقل منها ما يخص هذه المكتبة فقط).</summary>
        public List<string> OtherLibraries { get; } = new();
        public long Count => Items.Count;
    }

    /// <summary>ما سيُنقل (لا يُغيّر شيئًا).</summary>
    public static Plan BuildPlan(string libraryPath)
    {
        string lib = Path.GetFullPath(libraryPath);
        if (!File.Exists(lib)) throw new FileNotFoundException("ملف المكتبة غير موجود", lib);
        if (IsPackaged(lib)) throw new InvalidOperationException("المكتبة في مجلدها بالفعل.");
        string dir = Path.GetDirectoryName(lib) ?? ".";
        string baseName = Path.GetFileNameWithoutExtension(lib);
        string folder = Path.Combine(dir, FolderName(lib));
        string target = Path.Combine(folder, Path.GetFileName(lib));
        if (File.Exists(target)) throw new IOException("يوجد بالفعل ملف مكتبة بالاسم نفسه داخل «" + FolderName(lib) + "».");
        var plan = new Plan { Library = lib, Target = target, Folder = folder };

        foreach (string other in Directory.EnumerateFiles(dir, "*" + Storage.LibraryExtension))
            if (!string.Equals(Path.GetFullPath(other), lib, StringComparison.OrdinalIgnoreCase)) plan.OtherLibraries.Add(other);

        // ما يخص هذه المكتبة وحدها: سجل المذاكرة لكل جهاز، ومجلد الشرح على الكتب
        foreach (string f in Directory.EnumerateFiles(dir, baseName + ".sessions.*.jsonl"))
            plan.Items.Add(new Item(f, Path.Combine(folder, Path.GetFileName(f)), false, false, Path.GetFileName(f)));
        string ink = Path.Combine(dir, baseName + InkStore.FolderSuffix);
        if (Directory.Exists(ink)) plan.Items.Add(new Item(ink, Path.Combine(folder, Path.GetFileName(ink)), true, false, Path.GetFileName(ink)));

        var ours = plan.OtherLibraries.Count == 0 ? null : Strings(File.ReadAllText(lib));
        var theirs = plan.OtherLibraries.Count == 0 ? null : plan.OtherLibraries.SelectMany(o => { try { return Strings(File.ReadAllText(o)); } catch { return new HashSet<string>(); } })
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ourKeys = ours?.Select(s => TranscriptStore.Hash(s.ToUpperInvariant())).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (string name in SharedFolders)
        {
            string from = Path.Combine(dir, name);
            if (!Directory.Exists(from)) continue;
            string to = Path.Combine(folder, name);
            if (ours == null) { plan.Items.Add(new Item(from, to, true, false, name)); continue; }
            // مكتبة أخرى في المجلد نفسه: ما تشير إليه هذه المكتبة فقط — يُنسخ إن كانت الأخرى تشير إليه أيضًا
            foreach (string f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                bool mine, shared;
                if (name == "transcripts")
                {
                    string file = Path.GetFileName(f);
                    int dot = file.IndexOf('.');
                    mine = dot > 0 && ourKeys!.Contains(file[..dot]);
                    shared = true;   // نص الفيديو يخص الفيديو لا المكتبة: نسخة لكل مكتبة
                }
                else
                {
                    mine = ours.Contains(f);
                    shared = theirs!.Contains(f);
                }
                if (mine) plan.Items.Add(new Item(f, Path.Combine(to, Path.GetRelativePath(from, f)), false, shared, Path.Combine(name, Path.GetRelativePath(from, f))));
            }
        }
        plan.Items.Add(new Item(lib, target, false, false, Path.GetFileName(lib)));   // ملف المكتبة آخرًا
        return plan;
    }

    // ---------------------------------------------------------------- التنفيذ

    public sealed record Result(string Library, int Moved, int Copied, int Rewritten, int Rekeyed, List<string> Kept);

    /// <summary>للفحص الآلي: يُستدعى قبل نقل كل عنصر (رمي استثناء فيه = عنصر تعذّر نقله).</summary>
    internal static Action<Item>? BeforeEachForTest;

    /// <summary>
    /// ينقل حسب الخطة، ثم يصحّح المسارات التي تشير إلى ما نُقل (في ملف المكتبة وسجل المذاكرة)، ويعيد تسمية نصوص
    /// الفيديوهات التي تغيّر مسارها. إن تعذّر أي نقل: يعود كل شيء إلى مكانه، ويُرمى الخطأ.
    /// </summary>
    public static Result Execute(Plan plan)
    {
        var done = new List<(string From, string To, bool IsDir, bool Copy)>();
        bool createdFolder = !Directory.Exists(plan.Folder);
        var kept = new List<string>();
        int moved = 0, copied = 0;
        try
        {
            Directory.CreateDirectory(plan.Folder);
            foreach (var it in plan.Items)
            {
                try { MoveOne(it); }
                catch (Exception ex) { throw new PackItemException(it.Label, ex); }
            }

            void MoveOne(Item it)
            {
                BeforeEachForTest?.Invoke(it);
                if (it.IsDir)
                {
                    if (!Directory.Exists(it.To)) { Retry(() => Directory.Move(it.From, it.To)); done.Add((it.From, it.To, true, false)); moved++; return; }
                    // مجلد بالاسم نفسه موجود في الهدف: ملفًا ملفًا، وما له نظير يبقى في مكانه
                    foreach (string f in Directory.EnumerateFiles(it.From, "*", SearchOption.AllDirectories).ToList())
                    {
                        string dest = Path.Combine(it.To, Path.GetRelativePath(it.From, f));
                        if (File.Exists(dest)) { kept.Add(f); continue; }
                        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                        Retry(() => File.Move(f, dest));
                        done.Add((f, dest, false, false)); moved++;
                    }
                    return;
                }
                if (File.Exists(it.To)) { kept.Add(it.From); if (string.Equals(it.From, plan.Library, StringComparison.OrdinalIgnoreCase)) throw new IOException("ملف المكتبة موجود في الهدف"); return; }
                Directory.CreateDirectory(Path.GetDirectoryName(it.To)!);
                if (it.Copy) { Retry(() => File.Copy(it.From, it.To)); done.Add((it.From, it.To, false, true)); copied++; }
                else { Retry(() => File.Move(it.From, it.To)); done.Add((it.From, it.To, false, false)); moved++; }
            }
        }
        catch (Exception ex)
        {
            string failed = ex is PackItemException pe ? pe.Item : "";
            Rollback(done, plan.Folder, createdFolder);
            throw new IOException("تعذّر نقل " + (failed.Length > 0 ? "«" + failed + "»" : "أحد الملفات") + " (قد يكون مفتوحًا في برنامج آخر أو يُزامَن الآن). أُعيد كل شيء إلى مكانه.\n\n" + ex.Message, ex);
        }

        // المسارات التي تشير إلى ما نُقل (كتب الدفاتر والسبورات والمشروحة، والتسجيلات، وفيديوهات العروض)
        // (والمنسوخ لأن مكتبة أخرى تشير إليه أيضًا: هذه المكتبة تشير إلى نسختها داخل مجلدها)
        var maps = done.Where(d => !string.Equals(d.From, plan.Library, StringComparison.OrdinalIgnoreCase)).Select(d => (d.From, d.To)).ToList();
        var (rewritten, rekeyed) = FixPaths(plan.Target, plan.Folder, maps);
        return new Result(plan.Target, moved, copied, rewritten, rekeyed, kept);
    }

    /// <summary>
    /// بعد نقل أو نسخ ملفات مكتبة: يصحّح المسارات التي تشير إلى ما انتقل (ملف المكتبة وسجل المذاكرة في مجلدها)،
    /// ويعيد تسمية نصوص الفيديوهات التي تغيّر مسارها. لا يرمي.
    /// </summary>
    internal static (int Rewritten, int Rekeyed) FixPaths(string libraryFile, string folder, IReadOnlyList<(string From, string To)> maps)
    {
        int rewritten = 0, rekeyed = 0;
        var changed = new List<(string Old, string New)>();
        try
        {
            rewritten += RewriteFile(libraryFile, maps, changed, jsonLines: false);
            foreach (string s in Directory.EnumerateFiles(folder, Path.GetFileNameWithoutExtension(libraryFile) + ".sessions.*.jsonl"))
                rewritten += RewriteFile(s, maps, null, jsonLines: true);
            string transcripts = Path.Combine(folder, "transcripts");
            if (Directory.Exists(transcripts))
                foreach (var (oldP, newP) in changed.DistinctBy(c => c.Old.ToUpperInvariant()))
                {
                    string ok = TranscriptStore.Hash(oldP.ToUpperInvariant()), nk = TranscriptStore.Hash(newP.ToUpperInvariant());
                    foreach (string f in Directory.EnumerateFiles(transcripts, ok + ".*").ToList())
                    {
                        string dest = Path.Combine(transcripts, nk + Path.GetFileName(f)[ok.Length..]);
                        if (File.Exists(dest)) continue;
                        File.Move(f, dest); rekeyed++;
                    }
                }
        }
        catch (Exception ex) { Log.Error("library paths rewrite", ex); }
        return (rewritten, rekeyed);
    }

    /// <summary>
    /// ينسخ مجلد مكتبة كاملًا إلى مكان جديد (لا يُكتب فوق ملف موجود، والأصل يبقى كما هو)، ثم يصحّح مسارات النسخة.
    /// يعيد مسار ملف المكتبة في المكان الجديد.
    /// </summary>
    public static string CopyLibraryFolder(string libraryFile, string toFolder)
    {
        string from = Path.GetDirectoryName(Path.GetFullPath(libraryFile))!;
        string to = Path.GetFullPath(toFolder);
        foreach (string f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            string dest = Path.Combine(to, Path.GetRelativePath(from, f));
            if (File.Exists(dest)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(f, dest);
        }
        string target = Path.Combine(to, Path.GetFileName(libraryFile));
        FixPaths(target, to, new[] { (from, to) });
        return target;
    }

    private sealed class PackItemException : IOException
    {
        public string Item { get; }
        public PackItemException(string item, Exception inner) : base(inner.Message, inner) => Item = item;
    }

    private static void Retry(Action action)
    {
        for (int attempt = 1; ; attempt++)
        {
            try { action(); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 3) { Thread.Sleep(400 * attempt); }
        }
    }

    private static void Rollback(List<(string From, string To, bool IsDir, bool Copy)> done, string folder, bool createdFolder)
    {
        for (int i = done.Count - 1; i >= 0; i--)
        {
            var (from, to, isDir, copy) = done[i];
            try
            {
                if (copy) { File.Delete(to); continue; }
                if (isDir) Directory.Move(to, from);
                else { Directory.CreateDirectory(Path.GetDirectoryName(from)!); File.Move(to, from); }
            }
            catch (Exception ex) { Log.Error($"package rollback {to} -> {from}", ex); }
        }
        // مجلدات فارغة تركها الإرجاع (أنشأها النقل) — لا يُمسّ مجلد فيه شيء
        try
        {
            if (Directory.Exists(folder))
            {
                foreach (string d in Directory.EnumerateDirectories(folder, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
                    if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);
                if (createdFolder && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
            }
        }
        catch (Exception ex) { Log.Error("package rollback cleanup", ex); }
    }

    // ---------------------------------------------------------------- تصحيح المسارات

    /// <summary>كل النصوص في ملف JSON (المسارات منها).</summary>
    public static HashSet<string> Strings(string json)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Walk(JsonNode? n)
        {
            switch (n)
            {
                case JsonObject o: foreach (var kv in o) Walk(kv.Value); break;
                case JsonArray a: foreach (var x in a) Walk(x); break;
                case JsonValue v when v.TryGetValue(out string? s) && s != null: set.Add(s); break;
            }
        }
        try { Walk(JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true })); } catch (JsonException) { }
        return set;
    }

    /// <summary>يستبدل بداية كل نص يشير إلى مكان نُقل (المكان نفسه أو ما بداخله). يعيد عدد التغييرات.</summary>
    public static int Rewrite(JsonNode? node, IReadOnlyList<(string From, string To)> maps, List<(string Old, string New)>? changed)
    {
        int n = 0;
        string? Map(string s)
        {
            foreach (var (from, to) in maps)
            {
                if (string.Equals(s, from, StringComparison.OrdinalIgnoreCase)) return to;
                if (s.Length > from.Length && s.StartsWith(from, StringComparison.OrdinalIgnoreCase) && s[from.Length] is '\\' or '/')
                    return to + s[from.Length..];
            }
            return null;
        }
        void Walk(JsonNode? x)
        {
            switch (x)
            {
                case JsonObject o:
                    foreach (var key in o.Select(kv => kv.Key).ToList())
                    {
                        var child = o[key];
                        if (child is JsonValue v && v.TryGetValue(out string? s) && s != null && Map(s) is { } m) { o[key] = m; changed?.Add((s, m)); n++; }
                        else Walk(child);
                    }
                    break;
                case JsonArray a:
                    for (int i = 0; i < a.Count; i++)
                    {
                        if (a[i] is JsonValue v && v.TryGetValue(out string? s) && s != null && Map(s) is { } m) { a[i] = m; changed?.Add((s, m)); n++; }
                        else Walk(a[i]);
                    }
                    break;
            }
        }
        Walk(node);
        return n;
    }

    private static int RewriteFile(string file, IReadOnlyList<(string From, string To)> maps, List<(string Old, string New)>? changed, bool jsonLines)
    {
        if (maps.Count == 0 || !File.Exists(file)) return 0;
        string text = File.ReadAllText(file);
        int n = 0;
        string output;
        if (jsonLines)
        {
            var lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].TrimEnd('\r');
                if (line.Length == 0) continue;
                JsonNode? node;
                try { node = JsonNode.Parse(line); } catch (JsonException) { continue; }
                int c = Rewrite(node, maps, changed);
                if (c > 0) { lines[i] = node!.ToJsonString(Storage.JsonLineOptions) + (lines[i].EndsWith('\r') ? "\r" : ""); n += c; }
            }
            output = string.Join('\n', lines);
        }
        else
        {
            var node = JsonNode.Parse(text);
            n = Rewrite(node, maps, changed);
            output = node!.ToJsonString(Storage.JsonOptions);
        }
        if (n > 0) Storage.WriteFileAtomic(file, output, bom: !jsonLines);
        return n;
    }
}
