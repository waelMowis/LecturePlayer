namespace LecturePlayer.Data;

/// <summary>
/// تنظيف مساحة القرص عند الفتح: نسخ مكررة من الأدوات بقيت من إصدارات قديمة.
/// قبل أن تأتي yt-dlp و Deno مع المثبّت كانت تُنزَّل في Data\tools (وفي ‎%AppData%\LecturePlayer\tools‎ قبل النسخة المحمولة)،
/// فبقيت عند المستخدمين القدامى ثلاث نسخ (نحو 230 ميجا) — والأقدم منها هي التي كانت تُستعمل أولًا.
/// لا يلمس: المكتبات، والإعدادات، والدفاتر، والتسجيلات، والفيديوهات المتنزلة، وملفات اللغة (whisper).
/// </summary>
public static class DiskCleanup
{
    /// <summary>الأدوات التي تأتي مع المثبّت جنب البرنامج.</summary>
    internal static readonly string[] BundledTools = { "yt-dlp.exe", "deno.exe" };

    public static void Run()
    {
        long freed = 0;
        try
        {
            freed += RemoveDuplicateTools(Tools.ToolsDir, AppContext.BaseDirectory);
            // ‎%AppData%\LecturePlayer‎ لا يُستعمل في النسخة المحمولة: نسخته من الأدوات نُقلت ولم تعد تلزم
            if (Storage.IsPortable)
                freed += RemoveDuplicateTools(Path.Combine(Storage.LegacyDataDir, "tools"), AppContext.BaseDirectory);
        }
        catch (Exception ex) { Log.Error("disk cleanup", ex); }
        if (freed > 0) Log.Info($"disk cleanup: freed {freed / (1024 * 1024)} MB of duplicate tools");
    }

    /// <summary>
    /// يحذف من <paramref name="toolsDir"/> كل أداة لها نسخة جاهزة في <paramref name="bundledDir"/> (جنب البرنامج).
    /// ما لا نسخة له جنب البرنامج (تثبيت يدوي بلا أدوات) يبقى كما هو. يرجّع عدد البايتات المحذوفة.
    /// </summary>
    internal static long RemoveDuplicateTools(string toolsDir, string bundledDir)
    {
        long freed = 0;
        if (!Directory.Exists(toolsDir)) return 0;
        if (string.Equals(Path.GetFullPath(toolsDir).TrimEnd('\\', '/'), Path.GetFullPath(bundledDir).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            return 0;
        foreach (string exe in BundledTools)
        {
            string bundled = Path.Combine(bundledDir, exe);
            string copy = Path.Combine(toolsDir, exe);
            try
            {
                if (!File.Exists(bundled) || !File.Exists(copy)) continue;
                if (new FileInfo(bundled).Length == 0) continue; // نسخة البرنامج تالفة: نترك الاحتياطية
                long size = new FileInfo(copy).Length;
                File.Delete(copy);
                freed += size;
            }
            catch (Exception ex) { Log.Error("disk cleanup " + copy, ex); }
        }
        return freed;
    }

    /// <summary>حد كاش المتصفح الداخلي (WebView2) على القرص.</summary>
    public const long WebCacheLimitBytes = 64L * 1024 * 1024;

    /// <summary>
    /// كاش المتصفح الداخلي (صفحات يوديمي ويوتيوب والقنوات…) كان يكبر بلا حد (وصل 375 ميجا).
    /// يُستدعى قبل فتح بيئة WebView2: لو الكاش أكبر من الحد يُحذف (الكاش فقط — تسجيل الدخول والكوكيز في ملفات أخرى لا تُلمس).
    /// ومع ‎--disk-cache-size‎ لا يكبر بعدها.
    /// </summary>
    public static void TrimWebCache(string profileDir)
    {
        try
        {
            string root = Path.Combine(profileDir, "EBWebView");
            if (!Directory.Exists(root)) return;
            var cacheDirs = new List<string>();
            foreach (string profile in Directory.EnumerateDirectories(root))
                foreach (string name in new[] { "Cache", "Code Cache", "GPUCache", "DawnGraphiteCache", "DawnWebGPUCache" })
                {
                    string d = Path.Combine(profile, name);
                    if (Directory.Exists(d)) cacheDirs.Add(d);
                }
            foreach (string name in new[] { "GrShaderCache", "ShaderCache", "GraphiteDawnCache" })
            {
                string d = Path.Combine(root, name);
                if (Directory.Exists(d)) cacheDirs.Add(d);
            }
            long total = cacheDirs.Sum(DirSize);
            if (total <= WebCacheLimitBytes * 2) return;
            foreach (string d in cacheDirs)
                try { Directory.Delete(d, recursive: true); } catch { /* ملف مفتوح: يبقى للمرة القادمة */ }
            Log.Info($"web cache trimmed: {total / (1024 * 1024)} MB");
        }
        catch (Exception ex) { Log.Error("web cache trim", ex); }
    }

    private static long DirSize(string dir)
    {
        try { return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Sum(f => { try { return new FileInfo(f).Length; } catch { return 0L; } }); }
        catch { return 0; }
    }
}
