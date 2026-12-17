using Microsoft.Web.WebView2.Core;

namespace LecturePlayer.Data;

/// <summary>
/// «التنظيف والمساحة» (مساعدة ← التنظيف والمساحة…): قياس ما يشغله «مسار» على القرص، وتنظيف ما يختاره المستخدم.
/// ثلاث مجموعات: ملفات مؤقتة (آمنة تمامًا)، وبيانات التصفح (قد تحتاج الدخول مرة أخرى)، وملفات كبيرة يقرر المستخدم حذفها.
/// لا يلمس أبدًا: ملفات المكتبة، والدفاتر والسبورات والمخططات، والمواقع المحفوظة، وكلمات المرور المستوردة، والإعدادات، والتفريغات.
/// بيانات المتصفح الداخلي تُمسح بواجهة WebView2 نفسها (<see cref="CoreWebView2Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds)"/>)
/// والمتصفح مفتوح، وإن لم يكن مفتوحًا تُحذف ملفاتها مباشرة.
/// </summary>
internal static class Cleanup
{
    public static readonly string[] Safe = { "webcache", "sitescache", "temp", "logs", "backups", "updates" };
    public static readonly string[] Browse = { "history", "cookies", "platforms" };
    public static readonly string[] Big = { "whisper", "offline", "scipacks" };

    /// <summary>عدد النسخ الاحتياطية الباقية من كل مكتبة (مثل <see cref="Storage.BackupIfDue"/>).</summary>
    public const int KeepBackups = 10;
    /// <summary>السجلات الأحدث من هذا تبقى.</summary>
    public const int KeepLogDays = 30;

    public sealed class Result
    {
        public long Total, App, Data, Outside;
        public int Files;
        public readonly Dictionary<string, long> Size = new();
        public readonly Dictionary<string, int> Count = new();
        public string DiskName = "";
        public long DiskFree, DiskSize;
        public long Of(string id) => Size.TryGetValue(id, out long v) ? v : 0;
        public long Clean => Safe.Concat(Browse).Sum(Of);
        public long BigBytes => Big.Sum(Of);
        public long Mine => Math.Max(0, Total - App - Clean - BigBytes);
    }

    private static string D => Storage.AppDataDir;
    internal static string AppWebRoot => Path.Combine(D, "webview", "EBWebView");
    internal static string SitesWebRoot => Path.Combine(D, "webview-sites", "EBWebView");
    /// <summary>ملف المتصفح الداخلي (يوديمي والمنصات): البروفايل الافتراضي.</summary>
    internal static string AppProfile => Path.Combine(AppWebRoot, "Default");
    /// <summary>= SiteWeb.ProfileName</summary>
    internal static string SitesProfile => Path.Combine(SitesWebRoot, "sites");

    private static readonly string[] CacheNames = { "Cache", "Code Cache", "GPUCache", "DawnGraphiteCache", "DawnWebGPUCache" };
    private static readonly string[] RootCacheNames = { "GrShaderCache", "ShaderCache", "GraphiteDawnCache", "Crashpad" };
    internal static readonly string[] HistoryNames =
    {
        "History", "History-journal", "Visited Links", "Top Sites", "Top Sites-journal", "Shortcuts", "Shortcuts-journal",
        "Favicons", "Favicons-journal", "Network Action Predictor", "Network Action Predictor-journal"
    };
    internal static readonly string[] SiteDataNames =
    {
        Path.Combine("Network", "Cookies"), Path.Combine("Network", "Cookies-journal"), "Cookies", "Cookies-journal",
        "Local Storage", "Session Storage", "IndexedDB", "Service Worker", "databases", "File System", "WebStorage", "Shared Dictionary"
    };

    /// <summary>يُضبط من النافذة الرئيسية: تحديث جاهز للتثبيت بعد الإغلاق (ملفه في ‎%TEMP%\Masar-Update‎ لا يُحذف).</summary>
    internal static Func<bool> KeepUpdateFolder = () => false;

    internal static string UpdateTemp => Path.Combine(Path.GetTempPath(), "Masar-Update");

    // =====================================================================
    //  ما يتبع كل عنصر
    // =====================================================================

    internal static IEnumerable<string> CachePaths(string root)
    {
        if (!Directory.Exists(root)) yield break;
        string[] profiles;
        try { profiles = Directory.GetDirectories(root); } catch { yield break; }
        foreach (string p in profiles)
            foreach (string n in CacheNames)
                yield return Path.Combine(p, n);
        foreach (string n in RootCacheNames) yield return Path.Combine(root, n);
    }

    internal static IEnumerable<string> TempPaths()
    {
        yield return Path.Combine(D, "cache");
        yield return Path.Combine(Path.GetTempPath(), "LecturePlayer-subs");
        yield return Path.Combine(Path.GetTempPath(), "LecturePlayer-whisper");
    }

    internal static IEnumerable<string> OldLogs()
    {
        string dir = Path.Combine(D, "logs");
        if (!Directory.Exists(dir)) yield break;
        var limit = DateTime.Now.AddDays(-KeepLogDays);
        string current = DateTime.Now.ToString("yyyy-MM") + ".log";
        FileInfo[] files;
        try { files = new DirectoryInfo(dir).GetFiles(); } catch { yield break; }
        foreach (var f in files)
            if (!f.Name.Equals(current, StringComparison.OrdinalIgnoreCase) && f.LastWriteTime < limit) yield return f.FullName;
    }

    internal static IEnumerable<string> OldBackups()
    {
        string dir = Path.Combine(D, "backups");
        if (!Directory.Exists(dir)) yield break;
        DirectoryInfo[] subs;
        try { subs = new DirectoryInfo(dir).GetDirectories(); } catch { yield break; }
        foreach (var sub in subs)
        {
            FileInfo[] files;
            try { files = sub.GetFiles("*", SearchOption.TopDirectoryOnly); } catch { continue; }
            foreach (var f in files.OrderByDescending(x => x.LastWriteTimeUtc).Skip(KeepBackups)) yield return f.FullName;
        }
    }

    /// <summary>بقايا التحديثات: ملفات التثبيت المؤقتة، ونسخ الأدوات المكررة (لها نسخة جاهزة جنب البرنامج).</summary>
    internal static IEnumerable<string> UpdateLeftovers()
    {
        if (!KeepUpdateFolder()) yield return UpdateTemp;
        string bundledDir = AppContext.BaseDirectory;
        var dirs = new List<string> { Tools.ToolsDir };
        if (Storage.IsPortable) dirs.Add(Path.Combine(Storage.LegacyDataDir, "tools"));
        foreach (string toolsDir in dirs)
        {
            if (SamePath(toolsDir, bundledDir)) continue;
            foreach (string exe in DiskCleanup.BundledTools)
            {
                string bundled = Path.Combine(bundledDir, exe), copy = Path.Combine(toolsDir, exe);
                if (File.Exists(bundled) && File.Exists(copy) && SafeLength(bundled) > 0) yield return copy;
            }
        }
    }

    internal static IEnumerable<string> WhisperModels()
    {
        if (!Directory.Exists(Tools.ModelsDir)) yield break;
        string[] files;
        try { files = Directory.GetFiles(Tools.ModelsDir, "*.bin"); } catch { yield break; }
        foreach (string f in files) yield return f;
    }

    internal static IEnumerable<string> PathsOf(string id) => id switch
    {
        "webcache" => CachePaths(AppWebRoot),
        "sitescache" => CachePaths(SitesWebRoot),
        "temp" => TempPaths(),
        "logs" => OldLogs(),
        "backups" => OldBackups(),
        "updates" => UpdateLeftovers(),
        "history" => HistoryNames.Select(n => Path.Combine(SitesProfile, n)),
        "cookies" => SiteDataNames.Select(n => Path.Combine(SitesProfile, n)),
        "platforms" => SiteDataNames.Select(n => Path.Combine(AppProfile, n)),
        "whisper" => WhisperModels(),
        "offline" => new[] { Path.Combine(D, "offline") },
        "scipacks" => new[] { SciPacks.CacheDir },
        _ => Array.Empty<string>(),
    };

    // =====================================================================
    //  القياس
    // =====================================================================

    /// <summary>فحص كامل (على خيط خلفي): حجم البرنامج وبياناته وكل عنصر.</summary>
    public static Result Scan()
    {
        var r = new Result();
        string baseDir = AppContext.BaseDirectory;
        var (bs, bc) = Measure(baseDir);
        var (ds, dc) = Measure(D);
        bool dataInside = IsUnder(D, baseDir);
        r.Data = ds;
        r.App = dataInside ? Math.Max(0, bs - ds) : bs;
        r.Files = dataInside ? bc : bc + dc;
        foreach (string id in Safe.Concat(Browse).Concat(Big))
        {
            long size = 0; int count = 0;
            foreach (string p in PathsOf(id).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var (s, c) = Measure(p);
                size += s; count += c;
                if (!IsUnder(p, D) && !IsUnder(p, baseDir)) r.Outside += s;
            }
            r.Size[id] = size;
            r.Count[id] = id == "offline" ? CountVideos(Path.Combine(D, "offline")) : count;
        }
        r.Total = r.App + r.Data + r.Outside;
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(baseDir)) ?? baseDir);
            r.DiskName = drive.Name.TrimEnd('\\', '/');
            r.DiskFree = drive.AvailableFreeSpace;
            r.DiskSize = drive.TotalSize;
        }
        catch (Exception ex) { Log.Info("cleanup: drive info: " + ex.Message); }
        return r;
    }

    private static readonly HashSet<string> VideoExt = new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".mkv", ".webm", ".m4a", ".mp3", ".mov", ".avi", ".opus", ".ogg", ".wav", ".m4v", ".flv" };

    private static int CountVideos(string dir)
    {
        try { return Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Count(f => VideoExt.Contains(Path.GetExtension(f))) : 0; }
        catch { return 0; }
    }

    /// <summary>حجم ملف أو مجلد وعدد ملفاته (ما لا يُقرأ يُتجاوز).</summary>
    internal static (long Size, int Count) Measure(string path)
    {
        try
        {
            if (File.Exists(path)) return (SafeLength(path), 1);
            if (!Directory.Exists(path)) return (0, 0);
            long size = 0; int count = 0;
            var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var f in new DirectoryInfo(path).EnumerateFiles("*", opts))
            {
                try { size += f.Length; count++; } catch { }
            }
            return (size, count);
        }
        catch { return (0, 0); }
    }

    // =====================================================================
    //  التنظيف
    // =====================================================================

    /// <summary>
    /// ينظّف العناصر المطلوبة بالترتيب. <paramref name="clearProfile"/> (من الواجهة) يمسح بيانات ملف متصفح مفتوح
    /// ("app" أو "sites") ويرجّع false إن لم يكن مفتوحًا، فتُحذف ملفاته مباشرة. <paramref name="progress"/> = (العنصر، رقمه).
    /// يرجّع عدد البايتات التي حُذفت من القرص.
    /// </summary>
    public static async Task<long> CleanAsync(IEnumerable<string> ids, Func<string, CoreWebView2BrowsingDataKinds, Task<bool>>? clearProfile, Action<string, int>? progress = null)
    {
        long freed = 0;
        int i = 0;
        foreach (string id in ids.Distinct())
        {
            progress?.Invoke(id, i++);
            long before = PathsOf(id).Sum(p => Measure(p).Size);
            try
            {
                switch (id)
                {
                    case "webcache":
                        if (clearProfile != null) await clearProfile("app", CoreWebView2BrowsingDataKinds.DiskCache);
                        await Task.Run(() => DeletePaths(PathsOf(id)));
                        break;
                    case "sitescache":
                        if (clearProfile != null) await clearProfile("sites", CoreWebView2BrowsingDataKinds.DiskCache);
                        await Task.Run(() => DeletePaths(PathsOf(id)));
                        break;
                    case "history":
                        if (clearProfile == null || !await clearProfile("sites", CoreWebView2BrowsingDataKinds.BrowsingHistory | CoreWebView2BrowsingDataKinds.DownloadHistory))
                            await Task.Run(() => DeletePaths(PathsOf(id)));
                        break;
                    case "cookies":
                        if (clearProfile == null || !await clearProfile("sites", CoreWebView2BrowsingDataKinds.AllSite))
                            await Task.Run(() => DeletePaths(PathsOf(id)));
                        break;
                    case "platforms":
                        if (clearProfile == null || !await clearProfile("app", CoreWebView2BrowsingDataKinds.AllSite))
                            await Task.Run(() => DeletePaths(PathsOf(id)));
                        break;
                    case "offline":
                        break;   // تُختار من مجلدها (زر «افتح»)، لا تُحذف جملة
                    default:
                        if (Safe.Contains(id) || Big.Contains(id)) await Task.Run(() => DeletePaths(PathsOf(id)));
                        break;
                }
            }
            catch (Exception ex) { Log.Error("cleanup " + id, ex); }
            // المتصفح يحذف ملفاته بعد رجوع الأمر بقليل
            if (id is "webcache" or "sitescache" or "history" or "cookies" or "platforms") await Task.Delay(300);
            long after = PathsOf(id).Sum(p => Measure(p).Size);
            long d = Math.Max(0, before - after);
            freed += d;
            Log.Info($"cleanup {id}: {before / 1024} KB → {after / 1024} KB");
        }
        return freed;
    }

    /// <summary>حذف ملفات ومجلدات كل ملف على حدة: ما هو مفتوح الآن يبقى (للمرة القادمة). المجلدات الفارغة تُحذف.</summary>
    internal static long DeletePaths(IEnumerable<string> paths)
    {
        long freed = 0;
        foreach (string p in paths.ToList())
        {
            if (!IsAllowed(p)) { Log.Info("cleanup: refused " + p); continue; }
            try
            {
                if (File.Exists(p)) { long s = SafeLength(p); File.Delete(p); freed += s; continue; }
                if (!Directory.Exists(p)) continue;
                var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
                foreach (var f in new DirectoryInfo(p).EnumerateFiles("*", opts).ToList())
                {
                    try { long s = f.Length; f.Attributes = FileAttributes.Normal; f.Delete(); freed += s; } catch { /* مفتوح الآن */ }
                }
                foreach (string d in Directory.EnumerateDirectories(p, "*", opts).OrderByDescending(x => x.Length).ToList())
                    try { Directory.Delete(d); } catch { }
                try { Directory.Delete(p); } catch { }
            }
            catch (Exception ex) { Log.Info("cleanup delete " + p + ": " + ex.Message); }
        }
        return freed;
    }

    /// <summary>حارس أخير: لا يُحذف إلا ما هو داخل بيانات البرنامج أو مجلداته المؤقتة، وأبدًا ملفات المكتبة والإعدادات والدفاتر وكلمات المرور.</summary>
    internal static bool IsAllowed(string path)
    {
        string full;
        try { full = Path.GetFullPath(path); } catch { return false; }
        // مجلدات البرنامج المؤقتة نفسها (أو ما بداخلها)
        bool OwnTemp(string dir) => SamePath(full, dir) || IsUnder(full, dir);
        bool inside = IsUnder(full, D) || OwnTemp(Path.Combine(Path.GetTempPath(), "LecturePlayer-subs")) ||
            OwnTemp(Path.Combine(Path.GetTempPath(), "LecturePlayer-whisper")) || OwnTemp(UpdateTemp) ||
            (Storage.IsPortable && IsUnder(full, Path.Combine(Storage.LegacyDataDir, "tools")));
        if (!inside || SamePath(full, D)) return false;
        string ext = Path.GetExtension(full);
        if (ext.Equals(Storage.LibraryExtension, StringComparison.OrdinalIgnoreCase) && !IsUnder(full, Path.Combine(D, "backups"))) return false;
        foreach (string keep in Protected())
            if (SamePath(full, keep) || IsUnder(full, keep) || IsUnder(keep, full)) return false;
        return true;
    }

    /// <summary>ما لا يُلمس أبدًا (ولا أي مجلد يحويه).</summary>
    internal static IEnumerable<string> Protected()
    {
        yield return Storage.SettingsPath;
        yield return Path.Combine(D, "sites-passwords.dat");
        yield return Path.Combine(D, "accounts");
        yield return Path.Combine(D, "sites");
        yield return Path.Combine(D, "transcripts");
        yield return Path.Combine(D, "snapshots");
        yield return Path.Combine(D, "books");
        yield return Storage.DocsRoot;
        yield return Storage.DefaultLibraryPath;
    }

    internal static bool IsUnder(string path, string dir)
    {
        try
        {
            string p = Path.GetFullPath(path).TrimEnd('\\', '/'), d = Path.GetFullPath(dir).TrimEnd('\\', '/');
            return p.Length > d.Length && p.StartsWith(d, StringComparison.OrdinalIgnoreCase) && (p[d.Length] == '\\' || p[d.Length] == '/');
        }
        catch { return false; }
    }

    private static bool SamePath(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    private static long SafeLength(string f)
    {
        try { return new FileInfo(f).Length; } catch { return 0; }
    }
}
