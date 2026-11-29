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
        _uiBatch++;
        return new Scope(() =>
        {
            if (--_uiBatch > 0) return;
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
        if (_freeze++ == 0) SendMessage(Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
        return new Scope(() =>
        {
            if (--_freeze > 0 || IsDisposed || !IsHandleCreated) return;
            SendMessage(Handle, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
            RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, RDW_ERASE | RDW_FRAME | RDW_INVALIDATE | RDW_ALLCHILDREN | RDW_UPDATENOW);
        });
    }

    /// <summary>
    /// عملية واحدة في المرة: لو فيه عملية شغالة (فتح حصة أو إغلاقها أو إنهاؤها أو تبديل مكتبة) تُتجاهل الثانية برسالة.
    /// وأي خطأ يظهر برسالة واضحة بدل أن يضيع.
    /// </summary>
    internal async Task<bool> RunExclusiveAsync(string what, Func<Task> op)
    {
        if (_busyOp != null)
        {
            ShowStatus($"انتظر حتى ينتهي: {_busyOp}", 4);
            return false;
        }
        _busyOp = what;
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
            if (sw.ElapsedMilliseconds >= Perf.LogAboveMs) Log.Info($"perf op «{what}»: {sw.ElapsedMilliseconds} ms");
            lock (Perf.Last) { Perf.Last["op " + what] = sw.ElapsedMilliseconds; Perf.Max["op " + what] = Math.Max(sw.ElapsedMilliseconds, Perf.Max.GetValueOrDefault("op " + what)); }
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
