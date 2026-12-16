using LecturePlayer.Data;
using LibVLCSharp.Shared;

namespace LecturePlayer;

/// <summary>
/// الراديو في الخلفية (ملاحظة مستخدم): فتح «عبادتي» أو «خطتي» أو بحث يوتيوب أو كتاب أو سبورة أو عرض لا يوقف الراديو.
/// يظهر في شريط التبويبات زر «📻 المحطة ⏸ ✕» للرجوع إليه وإيقافه. يقف فقط عند تشغيل محاضرة، أو الأذان، أو بدء المصحف المعلم.
/// التليفزيون كما كان: يتوقف عند الخروج منه.
/// </summary>
internal sealed partial class MainForm
{
    /// <summary>بث راديو (لا تليفزيون) هو الحالي.</summary>
    private bool RadioLive => _currentLive is { Kind: LiveKind.Radio };

    /// <summary>الراديو يعمل والمعروض شيء آخر فوقه.</summary>
    internal bool RadioInBackground => RadioLive && (IbadaShown || PlanShown || YtSearchShown || PvTabShown || DiagramShown || SiteShown || ReaderShown || PresentationShown);

    private void WireRadioChip()
    {
        if (_tabStrip == null) return;
        _tabStrip.RadioClicked += ShowRadioAgain;
        _tabStrip.RadioPauseClicked += ToggleBackgroundRadio;
        _tabStrip.RadioClosed += StopBackgroundRadio;
    }

    /// <summary>نص الزر وحالته (من تحديث الشريط ومن مؤقت الراديو): يُعاد الرسم فقط إن تغيّر شيء.</summary>
    private void UpdateRadioChip()
    {
        if (_tabStrip == null) return;
        // ظهر الزر أو اختفى من غير إعادة بناء الشريط: يُبنى ليختفي تبويب الراديو أو يرجع
        if (_stripRadioHidden != RadioInBackground && _uiBatch == 0) { RefreshTabStrip(); return; }
        string text = RadioInBackground ? "📻  " + _currentLive!.Name : "";
        bool paused = text.Length > 0 && _mp.State == VLCState.Paused;
        if (_tabStrip.RadioText == text && _tabStrip.RadioPaused == paused) return;
        _tabStrip.RadioText = text;
        _tabStrip.RadioPaused = paused;
        _tabStrip.Invalidate();
    }

    /// <summary>الضغط على الزر: يرجع إلى شاشة الراديو بلا إعادة اتصال (الكتاب يُغلق ومكانه محفوظ، والعرض يُعلَّق).</summary>
    internal void ShowRadioAgain()
    {
        if (!RadioLive) return;
        HideIbadaView();
        if (PresentationShown) SuspendPresentation();
        CloseReader(showHome: false);
        _welcome.Visible = false;
        _videoView.Visible = true;
        if (!_fullscreen) ControlChromeVisible = true;
        _radioVisual.Visible = true;
        _radioVisual.BringToFront();
        UpdateTitle();
        RefreshTabStrip();
    }

    /// <summary>⏸ / ▶ في الزر.</summary>
    internal void ToggleBackgroundRadio()
    {
        if (!RadioLive) return;
        ToggleLive();
        UpdateRadioChip();
    }

    /// <summary>✕ في الزر: يوقف الراديو ويغلق تبويبه، والمعروض (كتاب أو «عبادتي»…) يبقى كما هو.</summary>
    internal void StopBackgroundRadio()
    {
        if (_currentLive is not { } ch) return;
        Log.Info("radio stopped from background chip: " + ch.Name);
        _playRequest++;
        _resolveCts?.Cancel();
        try { StreamProxy.Shared.StopPipes(); } catch { }
        StopVlcInBackground();
        _currentLive = null;
        _liveNowPlaying = null;
        _liveReconnecting = false;
        UpdateBookmarkButton();
        HideBanner("live");
        _radioVisual.Visible = false;
        int i = _tabs.FindIndex(t => t.Kind == WorkTab.LiveKind);
        if (i >= 0)
        {
            _tabs.RemoveAt(i);
            if (_activeTab == i) _activeTab = -1; else if (_activeTab > i) _activeTab--;
            TabsChanged();
        }
        // لا شيء معروض فوقه: الرئيسية
        if (!IbadaShown && !PlanShown && !YtSearchShown && !PvTabShown && !DiagramShown && !SiteShown && !ReaderShown && !PresentationShown) { _welcome.Visible = true; RefreshHome(); }
        UpdatePlayButton();
        UpdateTitle();
        RefreshTabStrip();
    }

    /// <summary>
    /// عند فتح شاشة فوق المشغّل: المحاضرة تتوقف مؤقتًا كما كانت، أما الراديو فيكمل.
    /// </summary>
    private void PauseUnlessRadio()
    {
        if (RadioLive) return;
        if (PlayingNow) PausePlayback();
    }
}
