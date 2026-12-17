using LecturePlayer.Data;

namespace LecturePlayer;

/// <summary>
/// السبورة والدفتر (والمخطط في MainForm.Diagrams): القوائم الجانبية (المكتبة/مواقعي/القنوات) تنطوي
/// لتوفير مساحة عمل أكبر، وترجع كما كانت عند فتح محتوى آخر — إلا لو المستخدم غيّرها بنفسه.
/// </summary>
internal sealed partial class MainForm
{
    private bool _boardPanelCollapsed;

    internal bool BoardPanelCollapsedForTest => _boardPanelCollapsed;

    /// <summary>طيّ مؤجَّل لم يُنفَّذ بعد: يُلغى إن أظهر المستخدم القائمة أو أُغلقت السبورة قبله.</summary>
    private int _boardFoldGen;

    /// <summary>السبورة/الدفتر هي الظاهرة فعلًا (لا شاشة أخرى فوقها).</summary>
    private bool BoardOnTop => ReaderShown && _currentBook is { IsBoard: true } && !DiagramShown
        && !IbadaShown && !PlanShown && !YtSearchShown && !PvTabShown && !SiteShown;

    /// <summary>
    /// بيتنده كل مرة القارئ يعرض كتابًا: سبورة/دفتر → تنطوي، كتاب عادي → ترجع.
    /// الطيّ بعد أن تظهر السبورة (الرسالة التالية): ضغطة «ابدأ الحصة» أو فتح السبورة تعود فورًا،
    /// ثم يُعاد ترتيب مساحة العرض (فيها صفحات WebView2 كثيرة) مرة واحدة.
    /// </summary>
    private void ApplyBoardWorkspace(Book b)
    {
        if (!b.IsBoard) { RestoreBoardWorkspace(); return; }
        if (_split.Panel2Collapsed || _fullscreen) return;
        int gen = ++_boardFoldGen;
        BeginInvoke(() =>
        {
            if (gen != _boardFoldGen || IsDisposed || _currentBook != b || !ReaderShown) return;
            if (BoardOnTop) FoldForBoard();
            else _boardPanelSuspended = true;   // غطّتها شاشة أخرى قبل الطيّ: تنطوي عند الرجوع إليها
        });
    }

    private void FoldForBoard()
    {
        if (_split.Panel2Collapsed || _fullscreen) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        _split.Panel2Collapsed = true;
        if (_split.Panel1.Size != _split.ClientSize) FixSplitPanelSize();
        UpdateActivityIndicators();
        _boardPanelCollapsed = true;
        if (sw.ElapsedMilliseconds >= Data.Perf.LogAboveMs) Log.Info($"perf board workspace: {sw.ElapsedMilliseconds} ms");
    }

    /// <summary>السبورة ما زالت مفتوحة خلف شاشة أخرى («عبادتي»، «خطتي»، موقع…): القائمة رجعت، وتنطوي ثانية عند الرجوع إليها.</summary>
    private bool _boardPanelSuspended;

    /// <summary>
    /// بيتنده مع كل تحديث لشريط التبويبات (أي فتح أو إخفاء لشاشة): القائمة مطوية ما دامت السبورة/الدفتر
    /// هي الظاهرة فعلًا، وترجع لو غطّتها شاشة أخرى. المخطط له منطقه الخاص (MainForm.Diagrams).
    /// </summary>
    private void SyncBoardWorkspace()
    {
        if (DiagramShown || _fullscreen) return;
        bool board = ReaderShown && _currentBook is { IsBoard: true };
        if (BoardOnTop)
        {
            if (!_boardPanelSuspended) return;
            _boardPanelSuspended = false;
            if (_split.Panel2Collapsed) { _boardPanelCollapsed = true; return; }
            FoldForBoard();
        }
        else if (_boardPanelCollapsed)
        {
            RestoreBoardWorkspace();
            _boardPanelSuspended = board;
        }
    }

    /// <summary>السبورة/الدفتر اتقفلت أو اتبدلت: القائمة ترجع لو كانت ظاهرة قبلها.</summary>
    private void RestoreBoardWorkspace()
    {
        _boardFoldGen++;   // طيّ مؤجَّل لم يُنفَّذ: لا يُنفَّذ
        _boardPanelSuspended = false;
        if (!_boardPanelCollapsed) return;
        _boardPanelCollapsed = false;
        if (_split.Panel2Collapsed && _settings.SidePanelVisible && !_fullscreen && _dgView is not { Visible: true })
        {
            _split.Panel2Collapsed = false;
            ApplySidePanelWidth();
            UpdateActivityIndicators();
        }
    }
}
