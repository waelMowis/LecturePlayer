using System.Text.Encodings.Web;
using System.Text.Json;

namespace LecturePlayer.Data;

/// <summary>حفظ وتحميل ملفات القوائم والإعدادات (JSON).</summary>
public static class Storage
{
    public const string LibraryExtension = ".lpl";
    public const string LibraryFilter = "مكتبة «مسار» (*.lpl)|*.lpl|كل الملفات|*.*";

    internal static JsonSerializerOptions JsonOptions => Options;

    /// <summary>
    /// قفل كتابة ملفات المكتبة: حفظ البرنامج (دمج ما على القرص ثم الكتابة) ودمج مزامنة الحساب في الخلفية لا يتداخلان،
    /// فلا يكتب أحدهما فوق ما كتبه الآخر بين قراءته وكتابته.
    /// </summary>
    public static readonly object LibraryWriteLock = new();
    /// <summary>سطر JSON واحد (سجل المذاكرة) بلا مسافات، والعربي مقروء.</summary>
    internal static readonly JsonSerializerOptions JsonLineOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping // عشان العربي يتكتب مقروء في الملف
    };

    /// <summary>المكان القديم (قبل النسخة المحمولة): %AppData%\LecturePlayer</summary>
    public static string LegacyDataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LecturePlayer");

    /// <summary>فولدر Data جنب البرنامج نفسه (LecturePlayer.exe).</summary>
    public static string PortableDataDir => Path.Combine(AppContext.BaseDirectory, "Data");

    private static readonly Lazy<string> DataDir = new(ResolveDataDir);

    /// <summary>
    /// الفحص الآلي (‎--smoke-test‎): مجلد بيانات خاص به، يُضبط قبل أي وصول إلى البيانات — فلا تُقرأ إعدادات المستخدم
    /// ولا تُنقل مكتباته من ‎%AppData%‎ ولا تُفتح مكتبته الأخيرة (قد تكون على Drive) لتجري عليها الفحوص.
    /// </summary>
    internal static string? SmokeDataDir;
    internal const string SmokeMarker = ".masar-smoke";

    /// <summary>
    /// «المستندات\مسار»: مكان مكتبة الحصص، والحصص المستلمة، والتصدير، والرفوف المشتركة، و«مكتبتي» الأولى.
    /// في الفحص الآلي: مجلد داخل مجلد بيانات الفحص — فلا يقرأ الفحص مكتبة حصص المستخدم ولا يكتب في «المستندات».
    /// </summary>
    internal static string DocsRoot => SmokeDataDir != null
        ? Path.Combine(SmokeDataDir, "مستندات الفحص")
        : _docsRoot.Value;

    private static readonly Lazy<string> _docsRoot = new(() => ResolveDocsRoot(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "مسار"),
        Path.Combine(AppDataDir, "مستنداتي")));

    /// <summary>سبب ترك «المستندات\مسار» إلى البديل (null = «المستندات» تعمل).</summary>
    internal static string? DocsRootFallbackReason { get; private set; }

    /// <summary>
    /// «المستندات\مسار» إن أمكن الكتابة فيه، وإلا مجلد «مستنداتي» داخل مجلد بيانات البرنامج.
    /// حماية المجلدات في ويندوز (Controlled folder access) أو مجلد مستندات معطوب يمنعان الإنشاء فيه
    /// (يظهر الخطأ «Could not find file»)، فكان الحساب كله يتوقف: لا مزامنة، ولا مكتبات، ولا سجل عبادتي.
    /// البديل يبقى ثابتًا ما دام فيه شيء، فلا تتنقل الملفات بين مكانين.
    /// </summary>
    internal static string ResolveDocsRoot(string preferred, string fallback)
    {
        DocsRootFallbackReason = null;
        try
        {
            if (Directory.Exists(fallback) && Directory.EnumerateFileSystemEntries(fallback).Any())
            {
                DocsRootFallbackReason = "يُستعمل المجلد البديل من قبل";
                return fallback;
            }
        }
        catch { }
        try
        {
            Directory.CreateDirectory(preferred);
            string probe = Path.Combine(preferred, ".masar-probe-" + Environment.ProcessId);
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return preferred;
        }
        catch (Exception ex)
        {
            DocsRootFallbackReason = ex.Message;
            Log.Info($"documents folder not writable ({ex.GetType().Name}: {ex.Message}) — using {fallback}");
            Directory.CreateDirectory(fallback);
            return fallback;
        }
    }

    /// <summary>
    /// فين بتتحفظ القوائم والإعدادات والأدوات:
    /// فولدر Data جنب البرنامج، ولو مفيش صلاحية كتابة هناك (زي Program Files) ← %AppData%.
    /// </summary>
    public static string AppDataDir => DataDir.Value;

    public static bool IsPortable =>
        !string.Equals(Path.GetFullPath(AppDataDir), Path.GetFullPath(LegacyDataDir), StringComparison.OrdinalIgnoreCase);

    private static string ResolveDataDir()
    {
        if (SmokeDataDir != null) { Directory.CreateDirectory(SmokeDataDir); return SmokeDataDir; }
        string portable = PortableDataDir;
        if (!CanWriteTo(portable)) return LegacyDataDir;
        try { MigrateFromLegacy(portable); } catch { /* النقل مش حرج، البرنامج يشتغل عادي */ }
        return portable;
    }

    private static bool CanWriteTo(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            string probe = Path.Combine(dir, ".write-test-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// أول تشغيل للنسخة المحمولة: ننقل (نسخ) القوائم والإعدادات والأدوات من %AppData%
    /// لفولدر Data، ونعدّل المسارات اللي في الإعدادات عشان تشاور على المكان الجديد.
    /// الملفات القديمة بتفضل زي ما هي كنسخة احتياطية.
    /// </summary>
    private static void MigrateFromLegacy(string portable)
    {
        string legacy = LegacyDataDir;
        if (!Directory.Exists(legacy)) return;
        if (string.Equals(Path.GetFullPath(legacy), Path.GetFullPath(portable), StringComparison.OrdinalIgnoreCase)) return;

        // لو فولدر Data فيه بيانات بالفعل يبقى اتنقل قبل كده
        if (File.Exists(Path.Combine(portable, "settings.json")) ||
            Directory.EnumerateFiles(portable, "*" + LibraryExtension).Any())
            return;

        foreach (string file in Directory.EnumerateFiles(legacy, "*" + LibraryExtension))
            File.Copy(file, Path.Combine(portable, Path.GetFileName(file)), overwrite: false);

        string legacyTools = Path.Combine(legacy, "tools");
        if (Directory.Exists(legacyTools))
        {
            string tools = Path.Combine(portable, "tools");
            Directory.CreateDirectory(tools);
            foreach (string file in Directory.EnumerateFiles(legacyTools, "*.exe"))
                File.Copy(file, Path.Combine(tools, Path.GetFileName(file)), overwrite: false);
        }

        string legacySettings = Path.Combine(legacy, "settings.json");
        if (File.Exists(legacySettings))
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(legacySettings), Options) ?? new AppSettings();
            settings.LastLibraryPath = Remap(settings.LastLibraryPath, legacy, portable);
            settings.RecentFiles = settings.RecentFiles.Select(f => Remap(f, legacy, portable)!).ToList();
            WriteAtomic(Path.Combine(portable, "settings.json"), JsonSerializer.Serialize(settings, Options));
        }
    }

    /// <summary>قائمة كانت في %AppData% ← نفس الاسم في فولدر Data (لو اتنسخت).</summary>
    private static string? Remap(string? path, string fromDir, string toDir)
    {
        if (string.IsNullOrEmpty(path)) return path;
        string full = Path.GetFullPath(path);
        string from = Path.GetFullPath(fromDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(from, StringComparison.OrdinalIgnoreCase)) return path;
        string candidate = Path.Combine(toDir, full.Substring(from.Length));
        return File.Exists(candidate) ? candidate : path;
    }

    public static string DefaultLibraryPath => Path.Combine(AppDataDir, "مكتبتي" + LibraryExtension);
    internal static string SettingsPath => Path.Combine(AppDataDir, "settings.json");

    // ---------------- Library ----------------

    /// <summary>أقصى عدد صفحات يُقبل من ملف مكتبة (رقم أكبر = ملف تالف أو معدَّل؛ كان يدور حلقة تقسيم الكتاب بلا نهاية).</summary>
    public const int MaxBookPages = 1_000_000;

    public static CourseLibrary LoadLibrary(string path, IReadOnlyList<PathMapping>? mappings = null) =>
        FromJson(File.ReadAllText(path), path, mappings);

    /// <summary>القائمة كنص JSON (للتراجع).</summary>
    public static string Serialize(CourseLibrary lib) => JsonSerializer.Serialize(lib, Options);

    /// <summary>القائمة من نص JSON، مع ترقية الملفات القديمة وحساب المسارات على الجهاز ده.</summary>
    /// <param name="resolve">
    /// false لمكتبة من مصدر غير موثوق (داخل رف أو حصة مشتركة): المسارات لا تُفحص على القرص — فحص مسار شبكي
    /// (‎\\خادم\مجلد) يجعل ويندوز يتصل به ويرسل بيانات الدخول.
    /// </param>
    public static CourseLibrary FromJson(string json, string libraryPath, IReadOnlyList<PathMapping>? mappings = null, bool resolve = true)
    {
        var lib = JsonSerializer.Deserialize<CourseLibrary>(json, Options) ?? new CourseLibrary();
        string baseDir = Path.GetDirectoryName(Path.GetFullPath(libraryPath)) ?? "";

        // ترقية ملفات النسخة الأولى: المحاضرات القديمة تبقى كورس واحد
        lib.Courses ??= new List<Course>();
        lib.Topics ??= new List<Topic>();
        lib.Live ??= new List<LiveChannel>();
        lib.Sites ??= new List<SiteLink>();
        lib.SiteGroups ??= new List<SiteGroup>();
        lib.Places ??= new List<Place>();
        lib.Links ??= new List<LinkedFolder>();
        lib.Shelves ??= new List<Shelf>();
        lib.Books ??= new List<Book>();
        lib.Sessions ??= new List<StudySession>();
        lib.Classes ??= new List<ClassGroup>();
        lib.Calendar ??= new List<CalendarEvent>();
        lib.Deleted ??= new();
        lib.Kept ??= new();
        lib.Name ??= "";
        // ملف تالف جزئيًّا أو معدَّل باليد: العنصر الفارغ يُسقَط وما لا مسار له، والقيم الخارجة عن المدى تُصحَّح —
        // فلا يسقط فتح المكتبة كلها بسبب عنصر واحد
        static string NewId() => Guid.NewGuid().ToString("N");
        lib.Courses.RemoveAll(x => x == null);
        lib.Topics.RemoveAll(x => x == null);
        lib.Live.RemoveAll(x => x == null);
        lib.Sites.RemoveAll(x => x == null || string.IsNullOrWhiteSpace(x.Url));
        lib.SiteGroups.RemoveAll(x => x == null);
        lib.Places.RemoveAll(x => x == null);
        lib.Links.RemoveAll(x => x == null);
        lib.Shelves.RemoveAll(x => x == null);
        lib.Books.RemoveAll(x => x == null || string.IsNullOrWhiteSpace(x.Path));
        lib.Sessions.RemoveAll(x => x == null);
        lib.Classes.RemoveAll(x => x == null);
        lib.Groups?.RemoveAll(x => x == null);
        foreach (var x in lib.Topics) { if (string.IsNullOrEmpty(x.Id)) x.Id = NewId(); x.Name ??= ""; }
        foreach (var x in lib.Places) { if (string.IsNullOrEmpty(x.Id)) x.Id = NewId(); x.Name ??= ""; }
        foreach (var x in lib.Links) { if (string.IsNullOrEmpty(x.Id)) x.Id = NewId(); x.Path ??= ""; }
        foreach (var x in lib.Shelves) { if (string.IsNullOrEmpty(x.Id)) x.Id = NewId(); x.Name ??= ""; }
        foreach (var x in lib.Live) { if (string.IsNullOrEmpty(x.Id)) x.Id = NewId(); x.Name ??= ""; x.Url ??= ""; }
        foreach (var x in lib.Sites) { if (string.IsNullOrEmpty(x.Id)) x.Id = NewId(); x.Name ??= ""; }
        foreach (var x in lib.SiteGroups) { if (string.IsNullOrEmpty(x.Id)) x.Id = NewId(); x.Name ??= ""; x.Color ??= "#2f7de1"; }
        LibrarySync.BreakShelfCycles(lib);
        foreach (var x in lib.Sessions)
        {
            if (string.IsNullOrEmpty(x.Id)) x.Id = NewId();
            x.Name ??= "";
            x.Recordings ??= new List<string>(); x.Tabs ??= new List<WorkTab>(); x.Tabs.RemoveAll(t => t == null || string.IsNullOrEmpty(t.Ref)); x.Items?.RemoveAll(t => t == null || string.IsNullOrEmpty(t.Ref));
            x.StartTabs?.RemoveAll(t => t == null || string.IsNullOrEmpty(t.Ref));
            x.Recordings.RemoveAll(string.IsNullOrWhiteSpace);
        }
        foreach (var x in lib.Classes)
        {
            if (string.IsNullOrEmpty(x.Id)) x.Id = NewId();
            x.Name ??= "";
            x.Schedule ??= new List<ClassSlot>();
            x.Schedule.RemoveAll(s => s == null);
            foreach (var s in x.Schedule) { s.Day = Math.Clamp(s.Day, 0, 6); s.Start ??= "08:00"; s.Minutes = Math.Clamp(s.Minutes, 1, 24 * 60); }
        }
        foreach (var b in lib.Books)
        {
            if (string.IsNullOrEmpty(b.Id)) b.Id = NewId();
            b.Chapters ??= new List<BookChapter>();
            b.Marks ??= new List<PageMark>();
            b.Highlights ??= new List<Highlight>();
            b.Chapters.RemoveAll(x => x == null);
            b.Marks.RemoveAll(x => x == null);
            b.Highlights.RemoveAll(x => x == null);
            b.PageCount = Math.Clamp(b.PageCount, 0, MaxBookPages);
            b.LastPage = Math.Clamp(b.LastPage, 0, MaxBookPages);
            b.ReadPages ??= "";
            if (string.IsNullOrWhiteSpace(b.Title)) b.Title = BookFiles.TitleFromFile(b.Path);
            b.LocalPath = resolve ? ResolveLocal(b.Path, b.RelativePath, baseDir, mappings) : b.Path;
        }
        foreach (var l in lib.Links) l.Ignored ??= new List<string>();
        lib.MigrateLinks();
        if (lib.Groups is { Count: > 0 })
            lib.Courses.Insert(0, new Course { Name = lib.Name, Groups = lib.Groups });
        lib.Groups = null;
        lib.Version = 2;

        foreach (var c in lib.Courses)
        {
            if (string.IsNullOrEmpty(c.Id)) c.Id = NewId();
            c.Name ??= "";
            c.Groups ??= new List<LectureGroup>();
            c.Tags ??= new List<string>();
            c.StudyDays ??= new List<DayOfWeek>();
            c.Groups.RemoveAll(g => g == null);
            c.Tags.RemoveAll(string.IsNullOrWhiteSpace);
            c.StudyDays.RemoveAll(d => !Enum.IsDefined(d));
            if (!Enum.IsDefined(c.Status)) c.Status = CourseStatus.Active;
            foreach (var g in c.Groups)
            {
                if (string.IsNullOrEmpty(g.Id)) g.Id = NewId();
                g.Name ??= "";
                g.Videos ??= new List<VideoItem>();
                g.Attachments ??= new List<Attachment>();
                g.Videos.RemoveAll(v => v == null || string.IsNullOrWhiteSpace(v.Path));
                g.Attachments.RemoveAll(a => a == null);
                foreach (var a in g.Attachments) { if (string.IsNullOrEmpty(a.Id)) a.Id = NewId(); a.Name ??= ""; a.Target ??= ""; }
            }
        }

        foreach (var g in lib.AllGroups)
        {
            foreach (var v in g.Videos)
            {
                if (string.IsNullOrWhiteSpace(v.Title))
                    v.Title = Path.GetFileNameWithoutExtension(v.Path);

                v.Bookmarks ??= new List<Bookmark>();
                v.Bookmarks.RemoveAll(b => b == null);
                foreach (var b in v.Bookmarks) { if (string.IsNullOrEmpty(b.Id)) b.Id = NewId(); b.Note ??= ""; }
                if (resolve) ResolveLocalPath(v, baseDir, mappings); else v.LocalPath = v.Path;
            }
        }
        return lib;
    }

    /// <summary>نفس ResolveLocalPath لأي ملف (الكتب): المسار ← التحويلات ← النسبي. لو مالقاهوش بيرجّع المسار زي ما هو.</summary>
    public static string ResolveLocal(string path, string? relativePath, string baseDir, IReadOnlyList<PathMapping>? mappings)
    {
        if (MediaFiles.IsUrl(path) || FileCache.Exists(path)) return path;
        if (mappings != null)
            foreach (var m in mappings)
            {
                if (string.IsNullOrEmpty(m.From) || !path.StartsWith(m.From, StringComparison.OrdinalIgnoreCase)) continue;
                string candidate = m.To + path.Substring(m.From.Length);
                if (FileCache.Exists(candidate)) return candidate;
            }
        if (!string.IsNullOrEmpty(relativePath))
        {
            try
            {
                string candidate = Path.GetFullPath(Path.Combine(baseDir, relativePath));
                if (FileCache.Exists(candidate)) return candidate;
            }
            catch { /* مسار نسبي غلط */ }
        }
        return path;
    }

    /// <summary>
    /// المسار الفعلي على الجهاز ده: المسار المكتوب ← تحويلات الجهاز ده ← المسار النسبي لملف القائمة.
    /// Path نفسه مش بيتغير (عشان الأجهزة التانية).
    /// </summary>
    public static void ResolveLocalPath(VideoItem v, string baseDir, IReadOnlyList<PathMapping>? mappings)
    {
        if (v.IsOnline || FileCache.Exists(v.Path)) { v.LocalPath = v.Path; return; }

        if (mappings != null)
        {
            foreach (var m in mappings)
            {
                if (string.IsNullOrEmpty(m.From) || !v.Path.StartsWith(m.From, StringComparison.OrdinalIgnoreCase)) continue;
                string candidate = m.To + v.Path.Substring(m.From.Length);
                if (FileCache.Exists(candidate)) { v.LocalPath = candidate; return; }
            }
        }

        if (!string.IsNullOrEmpty(v.RelativePath))
        {
            try
            {
                string candidate = Path.GetFullPath(Path.Combine(baseDir, v.RelativePath));
                if (FileCache.Exists(candidate)) v.LocalPath = candidate;
            }
            catch { /* مسار نسبي غلط */ }
        }
    }

    /// <summary>المكان الفعلي للمرفق على الجهاز ده (رابط، أو ملف بالمسار الكامل أو النسبي).</summary>
    public static string ResolveAttachment(Attachment a, string libraryPath)
    {
        if (a.IsLink || File.Exists(a.Target) || Directory.Exists(a.Target)) return a.Target;
        if (!string.IsNullOrEmpty(a.RelativePath))
        {
            try
            {
                string baseDir = Path.GetDirectoryName(Path.GetFullPath(libraryPath)) ?? "";
                string candidate = Path.GetFullPath(Path.Combine(baseDir, a.RelativePath));
                if (File.Exists(candidate) || Directory.Exists(candidate)) return candidate;
            }
            catch { }
        }
        return a.Target;
    }

    public static void SaveLibrary(string path, CourseLibrary lib)
    {
        string baseDir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
        foreach (var a in lib.AllGroups.SelectMany(g => g.Attachments))
        {
            if (a.IsLink || FileCache.Known(a.Target) != true) continue;
            string rel = Path.GetRelativePath(baseDir, a.Target);
            a.RelativePath = Path.IsPathRooted(rel) ? null : rel;
        }
        foreach (var v in lib.AllVideos)
        {
            if (v.IsOnline) { v.RelativePath = null; continue; }
            if (FileCache.Known(v.LocalPath) != true) continue; // ملف مش موجود على الجهاز ده (أو لم يُفحص بعد): نسيب المسار النسبي زي ما هو، بلا انتظار القرص
            string rel = Path.GetRelativePath(baseDir, v.LocalPath);
            // المسار النسبي مفيد بس لو الفيديو جنب ملف القائمة (مش في درايف تاني)
            v.RelativePath = Path.IsPathRooted(rel) ? null : rel;
        }
        foreach (var b in lib.Books)
        {
            if (b.IsOnline) { b.RelativePath = null; continue; }
            string local = string.IsNullOrEmpty(b.LocalPath) ? b.Path : b.LocalPath;
            if (FileCache.Known(local) != true) continue;
            string rel = Path.GetRelativePath(baseDir, local);
            b.RelativePath = Path.IsPathRooted(rel) ? null : rel;
        }
        WriteAtomic(path, JsonSerializer.Serialize(lib, Options));
    }

    // ---------------- Backups ----------------

    /// <summary>
    /// فولدر النسخ الاحتياطية للمكتبة: الاسم + بصمة المسار الكامل، عشان مكتبتين بنفس اسم الملف في مكانين مختلفين
    /// (مثلًا WAEL.lpl على الجهاز وعلى الدرايف) نسخهم متتخلطش.
    /// </summary>
    public static string BackupDir(string libraryPath) =>
        Path.Combine(AppDataDir, "backups",
            Path.GetFileNameWithoutExtension(libraryPath) + "-" + TranscriptStore.Hash(Path.GetFullPath(libraryPath).ToUpperInvariant())[..8]);

    /// <summary>الفولدر القديم (قبل 4.1.37): باسم الملف بس. بيتقري في «استرجاع نسخة احتياطية» عشان النسخ القديمة متضيعش.</summary>
    public static string LegacyBackupDir(string libraryPath) =>
        Path.Combine(AppDataDir, "backups", Path.GetFileNameWithoutExtension(libraryPath));

    /// <summary>نسخة احتياطية من ملف القائمة لو آخر نسخة أقدم من 6 ساعات. بنحتفظ بآخر 10 نسخ.</summary>
    public static void BackupIfDue(string libraryPath, int keep = 10, bool force = false)
    {
        try
        {
            if (!File.Exists(libraryPath)) return;
            string dir = BackupDir(libraryPath);
            Directory.CreateDirectory(dir);
            var existing = new DirectoryInfo(dir).GetFiles("*" + LibraryExtension)
                .OrderByDescending(f => f.LastWriteTimeUtc).ToList();
            // نسخة مختومة بوقت في المستقبل (ساعة الجهاز كانت متقدمة): تُعاد إلى الآن، وإلا منعت النسخ وحُذف الأحدث بدلها (B-411)
            bool future = false;
            foreach (var f in existing.Where(f => f.LastWriteTimeUtc > DateTime.UtcNow.AddMinutes(10)))
                try { File.SetLastWriteTimeUtc(f.FullName, DateTime.UtcNow.AddHours(-7)); future = true; } catch { }
            if (future) existing = new DirectoryInfo(dir).GetFiles("*" + LibraryExtension).OrderByDescending(f => f.LastWriteTimeUtc).ToList();
            if (!force && existing.Count > 0 && DateTime.UtcNow - existing[0].LastWriteTimeUtc < TimeSpan.FromHours(6)) return;

            string target = Path.Combine(dir, DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + LibraryExtension);
            File.Copy(libraryPath, target, overwrite: true);
            File.SetLastWriteTimeUtc(target, DateTime.UtcNow);

            foreach (var old in new DirectoryInfo(dir).GetFiles("*" + LibraryExtension)
                         .OrderByDescending(f => f.LastWriteTimeUtc).Skip(keep))
                old.Delete();
        }
        catch (Exception ex) { Log.Error("backup", ex); }
    }

    /// <summary>أحدث نسخة احتياطية تُقرأ فعلًا (لا يكفي وجود الملف)، أو null.</summary>
    public static (string File, CourseLibrary Library)? LatestGoodBackup(string libraryPath)
    {
        foreach (string dir in new[] { BackupDir(libraryPath), LegacyBackupDir(libraryPath) })
        {
            try
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var f in new DirectoryInfo(dir).GetFiles("*" + LibraryExtension).OrderByDescending(f => f.LastWriteTimeUtc))
                {
                    try { return (f.FullName, LoadLibrary(f.FullName)); }
                    catch { /* نسخة لا تُقرأ: التي قبلها */ }
                }
            }
            catch { }
        }
        return null;
    }

    /// <summary>ينسخ ملفًا فوق ملف المكتبة بأمان: إلى ملف مؤقت بجواره ثم استبدال.</summary>
    public static void ReplaceLibraryFile(string source, string libraryPath)
    {
        string tmp = libraryPath + "." + Environment.MachineName + ".restore.tmp";
        File.Copy(source, tmp, overwrite: true);
        File.Move(tmp, libraryPath, overwrite: true);
    }

    // ---------------- Settings ----------------

    /// <summary>إعدادات نوشن القديمة (أُزيل في 4.3.138) التي تُمسح من ملف الإعدادات.</summary>
    internal static readonly string[] LegacyNotionKeys = { "NotionTokenProtected", "NotionParentPage", "NotionAutoSync" };

    public static AppSettings LoadSettings()
    {
        return LoadSettingsFrom(SettingsPath);
    }

    /// <summary>
    /// يقرأ الإعدادات. الملف التالف لا يضيع: يُحفظ جانبًا باسم «settings.corrupt-…»، وتُقرأ آخر نسخة سليمة («settings.bak.json»)
    /// إن وُجدت — فلا تُفقد قائمة المكتبات ومكان مكتبة الحصص والمفاتيح المحمية بسبب ملف ناقص.
    /// </summary>
    public static AppSettings LoadSettingsFrom(string path)
    {
        string bak = Path.Combine(Path.GetDirectoryName(path) ?? ".", "settings.bak.json");
        try
        {
            if (!File.Exists(path)) return new AppSettings();
            string text = File.ReadAllText(path);
            var s = JsonSerializer.Deserialize<AppSettings>(text, Options);
            if (s != null)
            {
                // 4.3.138: نوشن أُزيل — مفتاحه المشفّر وصفحته يُمسحان من الملف (والنسخة السليمة بعده) فورًا، لا عند أول حفظ
                if (LegacyNotionKeys.Any(k => text.Contains("\"" + k + "\"", StringComparison.Ordinal)))
                {
                    try { WriteAtomic(path, JsonSerializer.Serialize(s, Options)); Log.Info("settings: removed the old Notion key"); } catch { }
                }
                try { File.Copy(path, bak, overwrite: true); } catch { }
                return s;
            }
        }
        catch (Exception ex)
        {
            Log.Error("settings unreadable", ex);
            try { File.Copy(path, Path.Combine(Path.GetDirectoryName(path) ?? ".", "settings.corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json"), overwrite: true); } catch { }
            try
            {
                if (File.Exists(bak) && JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(bak), Options) is { } old)
                {
                    Log.Info("settings restored from the last good copy");
                    return old;
                }
            }
            catch { }
        }
        return new AppSettings();
    }

    public static void SaveSettings(AppSettings settings)
    {
        try { WriteAtomic(SettingsPath, JsonSerializer.Serialize(settings, Options)); }
        catch { /* الإعدادات مش حاجة حرجة */ }
    }

    /// <summary>للفحص الآلي: «جهاز آخر» على الجهاز نفسه.</summary>
    internal static string? DeviceNameForTest;
    public static string DeviceName => DeviceNameForTest ?? Environment.MachineName;

    /// <summary>بنكتب في ملف مؤقت وبعدين نبدّل، عشان لو الجهاز فصل وقت الحفظ الملف الأصلي ميبوظش.</summary>
    internal static void WriteFileAtomic(string path, string content, bool bom = true) => WriteAtomic(path, content, bom);

    /// <summary>كاتب واحد لكل ملف داخل البرنامج: الحفظ من الواجهة ودمج المزامنة في الخلفية لا يتسابقان على الملف نفسه.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> WriteLocks = new(StringComparer.OrdinalIgnoreCase);
    private static long _tmpSeq;

    /// <summary>للفحص الآلي: عدد مرات إعادة المحاولة لأن الملف كان مشغولًا.</summary>
    internal static int WriteRetries;

    private static void WriteAtomic(string path, string content, bool bom = true)
    {
        string full = Path.GetFullPath(path);
        string? dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        lock (WriteLocks.GetOrAdd(full, _ => new object()))
        {
            // اسم مختلف لكل جهاز (OneDrive) ولكل نسخة تعمل ولكل حفظ
            string tmp = path + "." + Environment.MachineName + "." + Environment.ProcessId + "." + Interlocked.Increment(ref _tmpSeq) + ".tmp";
            try
            {
                // المحتوى يصل إلى القرص فعلًا قبل الاستبدال: لو انقطعت الكهرباء بينهما يبقى الملف الأصلي سليمًا، لا ملف ناقص باسمه
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024))
                {
                    if (bom) { var pre = System.Text.Encoding.UTF8.GetPreamble(); fs.Write(pre, 0, pre.Length); }
                    byte[] bytes = System.Text.Encoding.UTF8.GetBytes(content);
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush(flushToDisk: true);
                }
                // الملف مفتوح للحظة عند غيرنا (مزامنة Drive أو OneDrive، أو مكافح الفيروسات): نعيد بدل أن يفشل الحفظ
                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        File.Move(tmp, path, overwrite: true);
                        if (attempt > 0) Log.Info($"write: {Path.GetFileName(path)} was busy (OneDrive or Drive sync), saved after {attempt} retries");
                        return;
                    }
                    catch (Exception ex) when (attempt < 24 && ex is IOException or UnauthorizedAccessException && File.Exists(tmp))
                    {
                        Interlocked.Increment(ref WriteRetries);
                        // انتظار متزايد (سقفه 200 مللي) بتذبذب عشوائي (حتى ~4 ث كلها): لا يقع كل مرة في اللحظة نفسها التي يفتح فيها البرنامج الآخر الملف
                        Thread.Sleep(Math.Min(20 * (attempt + 1), 200) + Random.Shared.Next(0, 40));
                    }
                }
            }
            finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
        }
    }
}
