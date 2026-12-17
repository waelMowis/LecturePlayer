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

    /// <summary>بيتنده كل مرة القارئ يعرض كتابًا: سبورة/دفتر → تنطوي، كتاب عادي → ترجع.</summary>
    private void ApplyBoardWorkspace(Book b)
    {
        if (!b.IsBoard) { RestoreBoardWorkspace(); return; }
        if (_split.Panel2Collapsed || _fullscreen) return;
        _split.Panel2Collapsed = true;
        FixSplitPanelSize();
        UpdateActivityIndicators();
        _boardPanelCollapsed = true;
    }

    /// <summary>السبورة/الدفتر اتقفلت أو اتبدلت: القائمة ترجع لو كانت ظاهرة قبلها.</summary>
    private void RestoreBoardWorkspace()
    {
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
