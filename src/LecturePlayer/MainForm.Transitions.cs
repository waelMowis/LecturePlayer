using System.Runtime.InteropServices;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// الانتقالات بلا وميض: فتح الحصة وإغلاقها وتبديل المكتبة تمر كلها بـ:
/// <list type="bullet">
/// <item><see cref="FreezeRedraw"/>: الشباك لا يُرسم أثناء الانتقال، ثم يُرسم مرة واحدة على الحالة النهائية.</item>
/// <item><see cref="UiBatch"/>: الرئيسية وتبويب «الحصص» وشريط التبويبات تُبنى مرة واحدة في آخر الانتقال (لا مع كل خطوة).</item>
/// <item><see cref="RunExclusiveAsync"/>: عملية واحدة في المرة (الضغطة الثانية تُتجاهل حتى تنتهي الأولى)، وأي خطأ يظهر برسالة.</item>
/// </list>
/// </summary>
internal sealed partial class MainForm
{
    private int _uiBatch;
    private bool _pendingHome, _pendingLessons, _pendingStrip;
    private int _freeze;
    private string? _busyOp;
    private DateTime _busySinceUtc;
    /// <summary>
    /// شبكة أمان: إن بقي الرسم موقوفًا أو الدفعة مفتوحة والواجهة تعمل (رسالة أو انتظار داخل الانتقال) أكثر من 4 ثوانٍ،
    /// يعود الرسم ويُبنى كل شيء — فلا يبدو البرنامج معلّقًا أبدًا. الجيل يمنع نطاقًا قديمًا من التأثير بعد ذلك.
    /// </summary>
    private System.Windows.Forms.Timer? _freezeGuard;
    private int _freezeGen;
    internal int StatFreezeGuardReleases;

    /// <summary>للفحص: عدد مرات بناء كل جزء (لا بد أن يكون مرة واحدة في كل انتقال).</summary>
    internal int StatHomeBuilds, StatLessonsBuilds, StatStripBuilds, StatTreeBuilds;

    /// <summary>للفحص: أي عملية شغالة الآن (فتح أو إغلاق أو إنهاء حصة).</summary>
    internal string? BusyOperation => _busyOp;

    internal bool InUiBatch => _uiBatch > 0;

    private sealed class Scope(Action end) : IDisposable
    {
        private Action? _end = end;
        public void Dispose() { _end?.Invoke(); _end = null; }
    }

    /// <summary>الرئيسية وتبويب «الحصص» وشريط التبويبات: تُؤجَّل حتى نهاية الدفعة، ثم تُبنى مرة واحدة.</summary>
    internal IDisposable UiBatch()
    {
        int gen = _freezeGen;
        if (_uiBatch++ == 0) ArmFreezeGuard();
        return new Scope(() =>
        {
            if (gen != _freezeGen || _uiBatch == 0) return;
            if (--_uiBatch > 0) return;
            DisarmFreezeGuard();
            bool strip = _pendingStrip, home = _pendingHome, lessons = _pendingLessons;
            _pendingStrip = _pendingHome = _pendingLessons = false;
            if (strip) RefreshTabStrip();
            if (home) RefreshHome();               // تبني تبويب «الحصص» أيضًا
            else if (lessons) RefreshLessonsView();
        });
    }

    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool RedrawWindow(IntPtr hWnd, IntPtr rect, IntPtr rgn, uint flags);
    private const int WM_SETREDRAW = 0x000B;
    private const uint RDW_INVALIDATE = 0x1, RDW_ERASE = 0x4, RDW_ALLCHILDREN = 0x80, RDW_UPDATENOW = 0x100, RDW_FRAME = 0x400;

    /// <summary>يوقف رسم الشباك كله أثناء الانتقال، ويرسمه مرة واحدة في النهاية.</summary>
    internal IDisposable FreezeRedraw()
    {
        if (!IsHandleCreated || !Visible) return new Scope(() => { });
        int gen = _freezeGen;
        if (_freeze++ == 0) { SendMessage(Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero); ArmFreezeGuard(); }
        return new Scope(() =>
        {
            if (gen != _freezeGen || _freeze == 0) return;
            if (--_freeze > 0 || IsDisposed || !IsHandleCreated) return;
            DisarmFreezeGuard();
            SendMessage(Handle, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
            RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, RDW_ERASE | RDW_FRAME | RDW_INVALIDATE | RDW_ALLCHILDREN | RDW_UPDATENOW);
        });
    }

    private void ArmFreezeGuard()
    {
        if (_freezeGuard == null)
        {
            _freezeGuard = new System.Windows.Forms.Timer { Interval = 4000 };
            _freezeGuard.Tick += (_, _) => ReleaseFreeze("held 4 s while the UI was running");
        }
        _freezeGuard.Stop();
        _freezeGuard.Start();
    }

    private void DisarmFreezeGuard()
    {
        if (_freeze == 0 && _uiBatch == 0) _freezeGuard?.Stop();
    }

    /// <summary>يعيد الرسم ويبني الأجزاء المؤجلة فورًا (شبكة الأمان، وقبل أي رسالة تظهر أثناء انتقال).</summary>
    internal void ReleaseFreeze(string why)
    {
        _freezeGuard?.Stop();
        if (_freeze == 0 && _uiBatch == 0) return;
        Log.Info($"safety: redraw released ({why}) — freeze {_freeze}, batch {_uiBatch}, at «{Perf.Current}»");
        StatFreezeGuardReleases++;
        _freezeGen++;
        bool wasFrozen = _freeze > 0;
        _freeze = 0;
        _uiBatch = 0;
        _pendingStrip = _pendingHome = _pendingLessons = false;
        if (IsDisposed || !IsHandleCreated) return;
        if (wasFrozen)
        {
            SendMessage(Handle, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
            RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, RDW_ERASE | RDW_FRAME | RDW_INVALIDATE | RDW_ALLCHILDREN | RDW_UPDATENOW);
        }
        RefreshTabStrip();
        RefreshHome();
    }

    /// <summary>
    /// عملية واحدة في المرة: لو فيه عملية شغالة (فتح حصة أو إغلاقها أو إنهاؤها أو تبديل مكتبة) تُتجاهل الثانية برسالة.
    /// وأي خطأ يظهر برسالة واضحة بدل أن يضيع.
    /// </summary>
    internal async Task<bool> RunExclusiveAsync(string what, Func<Task> op)
    {
        if (_busyOp != null)
        {
            double secs = (DateTime.UtcNow - _busySinceUtc).TotalSeconds;
            if (secs >= 15)
            {
                Log.Info($"busy: «{what}» refused — «{_busyOp}» still running after {secs:0} s");
                ShowBanner($"⏳ «{_busyOp}» ما زالت جارية منذ {secs:0} ثانية — انتظر قليلًا ثم أعد المحاولة", BannerKind.Warning, seconds: 8, key: "busy");
                return false;
            }
            // الضغطة نفسها مرتين: تُتجاهل الثانية
            if (what == _busyOp || _pendingOp?.What == what) { ShowStatus($"انتظر حتى ينتهي: {_busyOp}", 4); return false; }
            // غيرها (مثل «إنهاء الحصة» وبدؤها لم يكتمل): لا تضيع — تُنفَّذ فور انتهاء الجارية. والأحدث يحل محل ما ينتظر.
            if (DateTime.UtcNow.Year > 2000) { ShowStatus($"انتظر حتى ينتهي: {_busyOp}", 4); return false; }
            if (_pendingOp is { } older) { older.Done.TrySetResult(false); Log.Info($"busy: «{older.What}» superseded by «{what}»"); }
            var waiting = new PendingOp(what, op, new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously));
            _pendingOp = waiting;
            _whenIdle = null;   // ضغطة أحدث على عملية تلغي ما كان مؤجلًا قبلها
            ShowStatus($"⏳ «{what}» بعد أن تنتهي «{_busyOp}»", 4);
            Log.Info($"busy: «{what}» queued after «{_busyOp}»");
            return await waiting.Done.Task;
        }
        _busyOp = what;
        _busySinceUtc = DateTime.UtcNow;
        Perf.Busy = what;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            await op();
            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"{what} failed", ex);
            if (SmokeTest.Active) throw;
            Dialogs.Error(this, $"تعذّر إكمال: {what}\n\n{ex.Message}");
            return false;
        }
        finally
        {
            _busyOp = null;
            Perf.Busy = null;
            RunQueuedAfterBusy();
            if (sw.ElapsedMilliseconds >= Perf.LogAboveMs) Log.Info($"perf op «{what}»: {sw.ElapsedMilliseconds} ms");
            lock (Perf.Last) { Perf.Last["op " + what] = sw.ElapsedMilliseconds; Perf.Max["op " + what] = Math.Max(sw.ElapsedMilliseconds, Perf.Max.GetValueOrDefault("op " + what)); }
        }
    }

    private sealed record PendingOp(string What, Func<Task> Op, TaskCompletionSource<bool> Done);
    private PendingOp? _pendingOp;
    private Action? _whenIdle;

    /// <summary>للفحص: ما ينتظر انتهاء العملية الجارية.</summary>
    internal string? PendingOperation => _pendingOp?.What;
    internal bool HasDeferredAction => _whenIdle != null;

    /// <summary>
    /// أمر من المستخدم لا يجوز أن يقع في منتصف انتقال (تشغيل بث والحصة تُنهى ومكتبتك تُفتح): يُنفَّذ الآن إن لم يكن شيء جاريًا،
    /// وإلا فور انتهاء الانتقال — فلا يُلغيه الانتقال بعد أن بدأ. الأحدث يحل محل المؤجل قبله.
    /// </summary>
    internal void RunWhenIdle(string what, Action act)
    {
        if (_busyOp == null && _pendingOp == null) { act(); return; }
        _whenIdle = act;
        ShowStatus($"⏳ {what} بعد أن تنتهي «{_busyOp ?? _pendingOp?.What}»", 4);
        Log.Info($"busy: «{what}» deferred until «{_busyOp ?? _pendingOp?.What}» ends");
    }

    private void RunQueuedAfterBusy()
    {
        if (IsDisposed || _closing) { _pendingOp?.Done.TrySetResult(false); _pendingOp = null; _whenIdle = null; return; }
        if (_pendingOp is { } next)
        {
            _pendingOp = null;
            BeginInvoke(new Action(async () =>
            {
                bool ok = false;
                try { ok = await RunExclusiveAsync(next.What, next.Op); }
                finally { next.Done.TrySetResult(ok); }
            }));
            return;
        }
        if (_whenIdle is { } act)
        {
            _whenIdle = null;
            BeginInvoke(new Action(() => { try { act(); } catch (Exception ex) { Log.Error("deferred action", ex); if (SmokeTest.Active) throw; } }));
        }
    }

    /// <summary>نفسها لعملية ترجع قيمة.</summary>
    internal async Task<T?> RunExclusiveAsync<T>(string what, Func<Task<T?>> op) where T : class
    {
        T? result = null;
        await RunExclusiveAsync(what, async () => { result = await op(); });
        return result;
    }
}
