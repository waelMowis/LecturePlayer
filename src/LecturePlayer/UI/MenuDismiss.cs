using System.Runtime.InteropServices;

namespace LecturePlayer.UI;

/// <summary>
/// القوائم المنسدلة (قوائم الشريط والزر الأيمن) تُغلق بالضغط في أي مكان.
/// ويندوز يغلقها وحده عند الضغط على عنصر من «مسار» أو برنامج آخر، لكن صفحات WebView2 (الرئيسية، و«مواقعي»، والقنوات،
/// والمتصفح…) نوافذ من عملية أخرى داخل «مسار» فلا تصل ضغطتها للقائمة فتبقى مفتوحة. هنا: ما دامت قائمة مفتوحة
/// نراقب زر الفأرة، والضغط خارج القوائم على نافذة من خيط آخر (صفحة WebView2، أو صورة الفيديو من VLC) يغلقها. بلا خطاف فأرة عام (لا يبطئ الجهاز).
/// </summary>
internal static class MenuDismiss
{
    private static System.Windows.Forms.Timer? _timer;
    private static bool _down;
    /// <summary>عدد القوائم التي أُغلقت بهذه الطريقة (للفحص).</summary>
    internal static int ClosedCount;
    /// <summary>للفحص: نقطة ضغط وهمية بدل الفأرة الحقيقية.</summary>
    internal static Point? SmokeClick;

    public static void Start()
    {
        if (_timer != null) return;
        _timer = new System.Windows.Forms.Timer { Interval = 200 };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    private static void Tick()
    {
        var open = OpenDropDowns();
        if (open.Count == 0) { _timer!.Interval = 200; _down = ButtonDown(); return; }
        _timer!.Interval = 40;
        bool down = SmokeClick != null || ButtonDown();
        bool pressed = down && !_down;
        _down = down;
        if (!pressed) return;
        var pt = SmokeClick ?? Cursor.Position;
        SmokeClick = null;
        if (open.Any(d => d.Bounds.Contains(pt))) return;
        IntPtr h = WindowFromPoint(pt);
        if (h == IntPtr.Zero) return;
        // نافذة من خيط الواجهة نفسه: ويندوز يتولى الإغلاق. غيرها (صفحات WebView2 من عملية أخرى، وصورة الفيديو التي يرسمها VLC
        // من خيطه) لا تصل ضغطتها للقائمة فنغلقها نحن.
        uint tid = GetWindowThreadProcessId(h, out _);
        if (tid == GetCurrentThreadId()) return;
        foreach (var d in open)
        {
            try { d.Close(ToolStripDropDownCloseReason.AppClicked); ClosedCount++; } catch { }
        }
    }

    /// <summary>القوائم الظاهرة الآن (نوافذ هذا الخيط).</summary>
    internal static List<ToolStripDropDown> OpenDropDowns()
    {
        var list = new List<ToolStripDropDown>();
        EnumThreadWindows(GetCurrentThreadId(), (h, _) =>
        {
            if (IsWindowVisible(h) && Control.FromHandle(h) is ToolStripDropDown d && d.Visible) list.Add(d);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    private static bool ButtonDown() =>
        (GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0 || (GetAsyncKeyState(0x04) & 0x8000) != 0;

    private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumThreadWindows(uint threadId, EnumProc fn, IntPtr lParam);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point pt);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
}
