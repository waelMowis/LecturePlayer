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

    /// <summary>زمن تهيئة VLC في هذا التشغيل (تحميل المكتبة وفحص الإضافات).</summary>
    internal static long VlcMs { get { lock (Marks) return Marks.Where(m => m.What is "vlc core" or "libvlc").Sum(m => m.Ms); } }

    internal static IReadOnlyList<(string What, long Ms)> Phases { get { lock (Marks) return Marks.ToList(); } }

    internal static string Summary()
    {
        lock (Marks)
            return $"before main {_sinceProcessStart} ms" + string.Concat(Marks.Where(m => m.What != "main").Select(m => $", {m.What} {m.Ms} ms"));
    }

    private static bool _reported;

    internal static void Report()
    {
        if (_reported) return;   // شباك ثانٍ (الفحص الآلي) لا يكرر
        _reported = true;
        Mark("ready");
        Log.Info("perf boot: " + Summary());
    }

    // ---------- الإغلاق: من ضغط ✕ إلى خروج العملية ----------
    private static readonly Stopwatch CloseClock = new();
    private static readonly List<(string What, long Ms)> CloseMarks = new();
    private static long _closeLast;

    internal static bool Closing => CloseClock.IsRunning;
    internal static long CloseElapsedMs => CloseClock.ElapsedMilliseconds;

    internal static void CloseMark(string what)
    {
        lock (CloseMarks)
        {
            if (!CloseClock.IsRunning) { CloseClock.Restart(); _closeLast = 0; }
            long now = CloseClock.ElapsedMilliseconds;
            CloseMarks.Add((what, now - _closeLast));
            _closeLast = now;
        }
    }

    internal static IReadOnlyList<(string What, long Ms)> ClosePhases { get { lock (CloseMarks) return CloseMarks.ToList(); } }

    internal static string CloseSummary()
    {
        lock (CloseMarks)
            return $"total {CloseClock.ElapsedMilliseconds} ms" + string.Concat(CloseMarks.Skip(1).Select(m => $", {m.What} {m.Ms} ms"));
    }

    internal static void CloseReport()
    {
        if (!CloseClock.IsRunning) return;
        CloseMark("process exit");
        Log.Info("perf close: " + CloseSummary());
    }
}

/// <summary>فهرس إضافات VLC: يُبنى مرة عند تجهيز المثبّت فلا يفحص VLC كل إضافاته في كل تشغيل.</summary>
internal static class VlcPluginCache
{
    internal static string PluginsDir => Path.Combine(AppContext.BaseDirectory, "libvlc", Environment.Is64BitProcess ? "win-x64" : "win-x86", "plugins");
    internal static string CacheFile => Path.Combine(PluginsDir, "plugins.dat");

    /// <summary>
    /// الفهرس غائب أو لا يطابق الإضافات (تهيئة VLC أبطأ من الحد): يُبنى في عملية منفصلة في الخلفية، مرة لكل إصدار.
    /// true = بدأ البناء.
    /// </summary>
    internal static bool RebuildIfSlow(long vlcMs, string version, string? builtFor, Action<string> remember, Func<string, Process?>? start = null)
    {
        if (vlcMs < SlowMs || builtFor == version) return false;
        remember(version);
        start ??= exe =>
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            psi.ArgumentList.Add("--vlc-cache");
            return Process.Start(psi);
        };
        Task.Run(() =>
        {
            try
            {
                using var p = start(Environment.ProcessPath ?? Application.ExecutablePath);
                if (p == null) return;
                string outText = p.StartInfo.RedirectStandardOutput ? p.StandardOutput.ReadToEnd() : "";
                p.WaitForExit(120_000);
                Log.Info($"vlc plugins cache rebuilt (init was {vlcMs} ms): exit {(p.HasExited ? p.ExitCode : -1)} {outText.Trim()}");
            }
            catch (Exception ex) { Log.Error("vlc plugins cache", ex); }
        });
        return true;
    }

    /// <summary>تهيئة VLC أبطأ من هذا = الفهرس لا يعمل.</summary>
    internal const long SlowMs = 1500;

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
