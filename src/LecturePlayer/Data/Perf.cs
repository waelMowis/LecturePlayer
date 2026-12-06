using System.Diagnostics;

namespace LecturePlayer.Data;

/// <summary>
/// قياس الأداء ومراقبة التعليق — للسجل فقط (لا شيء يظهر للمستخدم):
/// <list type="bullet">
/// <item><see cref="Step"/>: وقت كل عملية مهمة (فتح مكتبة، حفظها، بناء الشجرة، فتح حصة…) يُسجَّل إذا طال، واسمها هو «العملية الجارية».</item>
/// <item><see cref="StartWatchdog"/>: خيط في الخلفية يطرق الواجهة كل ربع ثانية؛ إذا لم تردّ خلال نصف ثانية يُسجَّل التعليق ومدته واسم العملية التي وقف عندها.</item>
/// </list>
/// </summary>
public static class Perf
{
    /// <summary>العمليات الأطول من هذا تُسجَّل.</summary>
    public const int LogAboveMs = 150;
    /// <summary>الواجهة لا تردّ أطول من هذا = تعليق يُسجَّل.</summary>
    public const int FreezeMs = 500;

    [ThreadStatic] private static List<string>? _stack;
    private static volatile string _current = "idle";
    private static readonly Stopwatch Clock = Stopwatch.StartNew();

    /// <summary>آخر القياسات (للفحص التلقائي): اسم العملية ← آخر مدة بالمللي ثانية.</summary>
    public static readonly Dictionary<string, long> Last = new();
    /// <summary>أطول مدة لكل عملية (منذ بدء البرنامج).</summary>
    public static readonly Dictionary<string, long> Max = new();
    /// <summary>عدد مرات التعليق ومجموعها وأطولها (منذ بدء البرنامج).</summary>
    public static int Freezes { get; private set; }
    public static long LongestFreezeMs { get; private set; }
    public static string? LongestFreezeAt { get; private set; }

    /// <summary>عملية طويلة (async) جارية الآن — مثل «فتح الحصة» — تظهر في سجل التعليق إن لم تكن هناك خطوة أدق.</summary>
    public static volatile string? Busy;

    /// <summary>العملية الجارية الآن على خيط الواجهة.</summary>
    public static string Current => _current == "idle" && Busy != null ? "op " + Busy : Busy != null ? $"op {Busy} › {_current}" : _current;

    public static IDisposable Step(string name)
    {
        var stack = _stack ??= new List<string>();
        stack.Add(name);
        _current = string.Join(" › ", stack);
        long start = Clock.ElapsedMilliseconds;
        return new Scope(() =>
        {
            long ms = Clock.ElapsedMilliseconds - start;
            lock (Last) { Last[name] = ms; Max[name] = Math.Max(ms, Max.GetValueOrDefault(name)); }
            if (ms >= LogAboveMs) Log.Info($"perf {_current}: {ms} ms");
            if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
            _current = stack.Count > 0 ? string.Join(" › ", stack) : "idle";
        });
    }

    /// <summary>ملخص للسجل: أطول العمليات.</summary>
    public static string Summary(int top = 25)
    {
        lock (Last) return string.Join(", ", Max.OrderByDescending(kv => kv.Value).Take(top).Select(kv => $"{kv.Key} {kv.Value} ms"));
    }

    /// <summary>مدة آخر مرة لعملية (أو -1).</summary>
    public static long LastMs(string name) { lock (Last) return Last.TryGetValue(name, out var v) ? v : -1; }

    private static Thread? _dog;

    /// <summary>يبدأ مراقب التعليق (مرة واحدة). <paramref name="ui"/>: الشباك الرئيسي.</summary>
    public static void StartWatchdog(Control ui)
    {
        if (_dog != null) return;
        _dog = new Thread(() =>
        {
            while (true)
            {
                Thread.Sleep(250);
                if (ui.IsDisposed || !ui.IsHandleCreated) { if (ui.IsDisposed) return; continue; }
                using var answered = new ManualResetEventSlim();
                try { ui.BeginInvoke(new Action(answered.Set)); }
                catch { return; }
                if (answered.Wait(FreezeMs)) continue;
                long t0 = Clock.ElapsedMilliseconds - FreezeMs;
                string at = Current;
                bool reported = false;
                // تعليق طويل: يُسجَّل فورًا بعد 5 ثوانٍ (حتى لو أُغلق البرنامج قبل أن يردّ)
                while (!answered.Wait(1000))
                {
                    if (ui.IsDisposed) return;
                    long sofar = Clock.ElapsedMilliseconds - t0;
                    if (!reported && sofar >= 5000) { Log.Info($"ui freeze still going: {sofar} ms at «{at}» (now «{Current}»)"); reported = true; }
                }
                long ms = Clock.ElapsedMilliseconds - t0;
                Freezes++;
                if (ms > LongestFreezeMs) { LongestFreezeMs = ms; LongestFreezeAt = at; }
                Log.Info($"ui freeze: {ms} ms at «{at}»");
            }
        })
        { IsBackground = true, Name = "masar-watchdog", Priority = ThreadPriority.BelowNormal };
        _dog.Start();
    }

    private sealed class Scope(Action done) : IDisposable
    {
        private Action? _done = done;
        public void Dispose() { _done?.Invoke(); _done = null; }
    }
}
