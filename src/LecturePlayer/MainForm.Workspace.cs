using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// «كمّل من مكان ما وقفت»: آخر تبويبات المكتبة تُحفظ في المكتبة نفسها (<see cref="CourseLibrary.Workspace"/>) فتنتقل مع المزامنة.
/// عند الفتح: التبويب الأخير يُفتح على صفحته أو ثانيته (والفيديو متوقف)، والباقي في الشريط.
/// آخر عمل على جهاز آخر: يعود وحده إن لم يكن هنا شيء مفتوح، وإلا شريط «كمّل من هناك».
/// </summary>
internal sealed partial class MainForm
{
    /// <summary>عند تشغيل البرنامج: آخر مكتبة تُفتح إن طُلب ذلك، أو كان داخلًا بحسابه على جهاز شخصي (والخيار مفعّل).</summary>
    internal static bool ShouldOpenLastOnStart(AppSettings s) =>
        s.OpenLastLibraryOnStart || s.OpenLastWhenSignedIn && s.Account is { SharedDevice: false };

    /// <summary>الفحوص: فتح التبويب الأخير تلقائيًا معطّل فيها إلا حيث يطلبه الفحص.</summary>
    internal static bool? ActivateTabsForTest;
    private static bool AllowActivateTabs => Storage.SmokeDataDir == null || ActivateTabsForTest == true;
    private bool _restoringTabs;
    private DateTime _pauseOnPlayingUntilUtc;
    /// <summary>فيديو التبويب المستعاد: الإيقاف له وحده (لا لفيديو يشغّله المستخدم بعده إن لم يعمل المستعاد).</summary>
    private string? _pauseOnPlayingPath;

    /// <summary>بعد كل تغيير في التبويبات: مساحة العمل في المكتبة (وتُحفظ مع حفظ المواضع، لا فورًا).</summary>
    private void RecordWorkspace()
    {
        if (!HasLibrary || _library.LessonOf != null || _restoringTabs) return;
        var ws = _library.Workspace;
        int active = ActiveForSave();
        if (ws != null && ws.Device == Storage.DeviceName && ws.Active == active && ws.SessionId == _sessionId
            && ws.Tabs.Count == _tabs.Count && ws.Tabs.Zip(_tabs).All(p => p.First.SameItem(p.Second))) return;
        _library.Workspace = new LibraryWorkspace
        {
            Tabs = _tabs.Select(t => t.Copy()).ToList(), Active = active, SessionId = _sessionId,
            Device = Storage.DeviceName, UpdatedUtc = DateTime.UtcNow,
        };
        MarkPositionDirty();
    }

    private bool TabStillExists(WorkTab t) =>
        t.Kind == WorkTab.LiveKind ? !string.IsNullOrWhiteSpace(t.ItemPath)
        : t.Kind == WorkTab.BookKind ? _library.Books.Any(b => b.Id == t.Ref)
        : _library.Courses.Any(c => c.Id == t.Ref) || (t.ItemPath != null && _library.AllVideos.Any(v => v.Path == t.ItemPath));

    /// <summary>القائمة بعد إسقاط ما لم يعد موجودًا، ومكان التبويب النشط فيها.</summary>
    private (List<WorkTab> Tabs, int Active) Usable(IEnumerable<WorkTab> tabs, int active)
    {
        var list = new List<WorkTab>();
        int newActive = -1, i = 0;
        foreach (var t in tabs)
        {
            if (t != null && !string.IsNullOrEmpty(t.Ref) && TabStillExists(t) && !list.Any(x => x.Same(t)))
            {
                if (i == active) newActive = list.Count;
                list.Add(t.Copy());
            }
            i++;
        }
        return (list, newActive);
    }

    /// <summary>يضع قائمة تبويبات (بلا فتح)، ويعيد التبويب الذي يُفتح.</summary>
    private int PutTabs(List<WorkTab> tabs, int active, string? sessionId)
    {
        _tabs.Clear();
        _tabs.AddRange(tabs);
        _activeTab = -1;
        _lastActiveRef = active >= 0 && active < tabs.Count ? tabs[active] : null;
        _sessionId = sessionId != null && _library.Sessions.Any(s => s.Id == sessionId) ? sessionId : null;
        RefreshTabStrip();
        return active;
    }

    /// <summary>يفتح التبويب الأخير بعد الاستعادة: الكتاب والدفتر على صفحته، والفيديو على ثانيته متوقفًا، والبث لا يُشغَّل وحده.</summary>
    private void OpenRestoredTab(int active)
    {
        if (!AllowActivateTabs || active < 0 || active >= _tabs.Count) return;
        var t = _tabs[active];
        if (t.Kind == WorkTab.LiveKind) return;
        void Go()
        {
            if (active >= _tabs.Count || !ReferenceEquals(_tabs[active], t)) return;
            if (t.Kind == WorkTab.CourseKind) { _pauseOnPlayingUntilUtc = DateTime.UtcNow.AddSeconds(15); _pauseOnPlayingPath = t.ItemPath; }
            try { ActivateTab(active); } catch (Exception ex) { Log.Error("open restored tab", ex); }
        }
        // عند بدء البرنامج تُفتح المكتبة قبل أن توجد النافذة (BeginInvoke يرمي استثناءً): يُؤجَّل إلى ظهورها
        if (IsHandleCreated) BeginInvoke(new Action(Go));
        else _openRestoredOnShown = Go;
    }

    /// <summary>تبويب مستعاد ينتظر ظهور النافذة (المكتبة فُتحت أثناء بدء البرنامج).</summary>
    private Action? _openRestoredOnShown;

    /// <summary>للفحص: مسار الفيديو المفتوح الآن.</summary>
    internal string? CurrentVideoPathForTest => _currentVideo?.Path;

    /// <summary>أول «تشغيل» بعد فتح تبويب مستعاد: يتوقف (الفيديو جاهز على ثانيته ولا يبدأ بصوت).</summary>
    private void PauseIfRestoredPlaying()
    {
        if (_pauseOnPlayingUntilUtc == default) return;
        bool due = DateTime.UtcNow <= _pauseOnPlayingUntilUtc
                   && (_pauseOnPlayingPath == null || _currentVideo != null && SamePath(_currentVideo.Path, _pauseOnPlayingPath));
        _pauseOnPlayingUntilUtc = default;
        _pauseOnPlayingPath = null;
        if (!due) return;
        // الإيقاف بعد أن تكتمل القفزة إلى الثانية المحفوظة (الإيقاف الفوري يسبقها)، والصوت مكتوم في هذه اللحظة
        bool wasMuted = _mp.Mute;
        _mp.Mute = true;
        var t = new System.Windows.Forms.Timer { Interval = 400 };
        t.Tick += (_, _) =>
        {
            t.Stop(); t.Dispose();
            try { if (_mp.IsPlaying) _mp.SetPause(true); } finally { _mp.Mute = wasMuted; }
        };
        t.Start();
    }

    /// <summary>
    /// عند فتح المكتبة: تبويبات هذا الجهاز، أو مساحة العمل الأحدث من جهاز آخر (وحدها إن لم يكن هنا شيء، وإلا بشريط يسأل).
    /// </summary>
    private void RestoreWorkspace(bool activate)
    {
        _restoringTabs = true;
        try
        {
            _settings.OpenTabs.TryGetValue(_tabsKey, out var st);
            var local = st?.Tabs != null ? Usable(st.Tabs, st.Active) : (new List<WorkTab>(), -1);
            var ws = _library.Workspace;
            var remote = ws != null ? Usable(ws.Tabs, ws.Active) : (new List<WorkTab>(), -1);
            DateTime localUtc = st?.UpdatedUtc ?? DateTime.MinValue;
            bool fromOther = ws != null && ws.Device != Storage.DeviceName && remote.Item1.Count > 0 && ws.UpdatedUtc > localUtc;

            int open;
            if (fromOther && local.Item1.Count == 0)
            {
                open = PutTabs(remote.Item1, remote.Item2, ws!.SessionId);
                ShowBanner($"رجعت تبويباتك من «{ws.Device}» ({remote.Item1.Count}) ✓", BannerKind.Success, seconds: 6, key: "workspace");
            }
            else if (fromOther)
            {
                open = PutTabs(local.Item1, local.Item2, st!.SessionId);
                var other = ws!;
                string ago = Ago(other.UpdatedUtc);
                ShowBanner($"كنت تذاكر على «{other.Device}» {ago} ({remote.Item1.Count} تبويبات).", BannerKind.Info, "كمّل من هناك",
                    () => ContinueFromWorkspace(other), seconds: 0, key: "workspace");
            }
            else if (local.Item1.Count > 0 || st != null)
                open = PutTabs(local.Item1, local.Item2, st?.SessionId);
            else
                open = PutTabs(remote.Item1, remote.Item2, ws?.SessionId);   // لا شيء محفوظ هنا (مكتبة نُقلت مثلًا): مساحة المكتبة
            if (activate) OpenRestoredTab(open);
        }
        finally { _restoringTabs = false; }
    }

    private static string Ago(DateTime utc)
    {
        var d = DateTime.UtcNow - utc;
        return d.TotalMinutes < 2 ? "قبل قليل" : d.TotalMinutes < 60 ? $"قبل {(int)d.TotalMinutes} دقيقة" : d.TotalHours < 24 ? $"قبل {(int)d.TotalHours} ساعة" : $"يوم {utc.ToLocalTime():d MMMM}";
    }

    /// <summary>«كمّل من هناك»: تبويبات الجهاز الآخر مكان تبويبات هذا الجهاز، ويُفتح تبويبه الأخير.</summary>
    internal void ContinueFromWorkspace(LibraryWorkspace ws)
    {
        HideBanner("workspace");
        if (_activeTab >= 0) CaptureTab(_activeTab);
        var (tabs, active) = Usable(ws.Tabs, ws.Active);
        int open = PutTabs(tabs, active, ws.SessionId);
        TabsChanged();
        OpenRestoredTab(open);
    }
}
