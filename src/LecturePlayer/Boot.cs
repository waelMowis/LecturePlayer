using System.Diagnostics;
using LecturePlayer.Data;

namespace LecturePlayer;

/// <summary>
/// مراحل فتح البرنامج بالمللي ثانية، من بدء العملية في ويندوز إلى أن يصير جاهزًا (تُكتب في السجل «perf boot»).
/// الغرض: معرفة أين يذهب الوقت فعلًا قبل أي إصلاح.
/// </summary>
internal static class Boot
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static readonly List<(string What, long Ms)> Marks = new();
    private static long _sinceProcessStart = -1;
    private static long _last;

    /// <summary>زمن ما قبل أول سطر من «مسار» (تحميل .NET والبرنامج، وفحص مكافح الفيروسات للملفات).</summary>
    internal static long BeforeMainMs => _sinceProcessStart;

    internal static void Mark(string what)
    {
        lock (Marks)
        {
            if (_sinceProcessStart < 0)
            {
                try { _sinceProcessStart = (long)(DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds; } catch { _sinceProcessStart = 0; }
                Clock.Restart();
                _last = 0;
            }
            long now = Clock.ElapsedMilliseconds;
            Marks.Add((what, now - _last));
            _last = now;
        }
    }

    internal static IReadOnlyList<(string What, long Ms)> Phases { get { lock (Marks) return Marks.ToList(); } }

    internal static string Summary()
    {
        lock (Marks)
            return $"before main {_sinceProcessStart} ms" + string.Concat(Marks.Where(m => m.What != "main").Select(m => $", {m.What} {m.Ms} ms"));
    }

    internal static void Report()
    {
        Mark("ready");
        Log.Info("perf boot: " + Summary());
    }
}

/// <summary>فهرس إضافات VLC: يُبنى مرة عند تجهيز المثبّت فلا يفحص VLC كل إضافاته في كل تشغيل.</summary>
internal static class VlcPluginCache
{
    internal static string PluginsDir => Path.Combine(AppContext.BaseDirectory, "libvlc", Environment.Is64BitProcess ? "win-x64" : "win-x86", "plugins");
    internal static string CacheFile => Path.Combine(PluginsDir, "plugins.dat");

    internal static int Run(bool build)
    {
        try
        {
            LibVLCSharp.Shared.Core.Initialize();
            bool before = File.Exists(CacheFile);
            var sw = Stopwatch.StartNew();
            using (new LibVLCSharp.Shared.LibVLC(build ? new[] { "--reset-plugins-cache" } : Array.Empty<string>())) { }
            long ms = sw.ElapsedMilliseconds;
            bool after = File.Exists(CacheFile);
            Console.WriteLine($"VLC {(build ? "cache" : "probe")}: init {ms} ms; plugins.dat before {before}, after {after}" +
                (after ? $" ({new FileInfo(CacheFile).Length} bytes)" : "") + $"; dir {PluginsDir}");
            return build && !after ? 2 : 0;
        }
        catch (Exception ex) { Console.WriteLine("VLC cache: " + ex); return 3; }
    }
}
