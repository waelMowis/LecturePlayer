using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// الحصة المستلَمة من ملف تُفتح في مكتبة خاصة بها (Documents\مسار\حصص\‹الحصة›\‹الحصة›.lpl): رف واحد باسم الحصة،
/// ومحاضرة فيها الفيديوهات والروابط، والحصة نفسها. مكتبتك (إن كانت مفتوحة) تُحفظ وتُغلق، ولا يدخلها شيء من الحصة.
/// وعند «إغلاق الحصة»: تُحفظ مكتبة الحصة بشرحك وتقدّمك، وتُغلق ملفاتها، ويعود البرنامج إلى مكتبتك (أو بلا مكتبة إن لم تكن مفتوحة).
/// «حصص فتحتها» (في الرئيسية وقائمة «الحصص») تعيد فتح الحصة من غير الملف المضغوط، ولا تظهر في «مكتباتك».
/// </summary>
internal sealed partial class MainForm
{
    /// <summary>المكتبة التي كانت مفتوحة قبل فتح الحصة (يعود إليها البرنامج عند إغلاقها).</summary>
    private string? _lessonReturnLibrary;

    /// <summary>المفتوح الآن مكتبة حصة مستلَمة (لا مكتبتك).</summary>
    internal bool IsLessonLibrary => HasLibrary && _library.LessonOf != null;

    /// <summary>الحصص المستلَمة الموجودة على هذا الجهاز (الأحدث أولًا).</summary>
    internal List<ReceivedLesson> ReceivedLessons(int max = 8) =>
        _settings.ReceivedLessons.Where(x => File.Exists(x.Path)).OrderByDescending(x => x.OpenedUtc).Take(max).ToList();

    /// <summary>ينتقل إلى مكتبة حصة (جديدة أو موجودة): مكتبتك تُحفظ أولًا ويُتذكَّر مكانها للعودة.</summary>
    private async Task EnterLessonLibraryAsync(string path)
    {
        await FlushInkForCloseAsync();
        if (IsLessonLibrary)
        {
            // من حصة إلى حصة: الأولى تُغلق، والعودة إلى مكتبتك كما هي
            if (_sessionId != null) EndSession(markDone: false);
            CleanWorkspace();
        }
        else
        {
            _lessonReturnLibrary = HasLibrary ? _libraryPath : null;
            // حصتك أو جلستك المفتوحة تُغلق (محفوظة بمواضعها) — تجدها في تبويب «الحصص»
            if (HasLibrary && _sessionId != null) EndSession(markDone: false);
        }
        if (HasLibrary)
        {
            SaveCurrentPosition();
            CommitNotes();
            FlushSession();
            SaveLibrary();
        }
        if (ReaderShown) CloseReader(showHome: false);
        LoadLibrary(path, remember: false);
    }

    /// <summary>«⏹ إغلاق الحصة» المستلَمة: تُحفظ بشرحك وتقدّمك، وتُغلق ملفاتها، ويعود البرنامج إلى مكتبتك.</summary>
    internal async Task CloseReceivedLessonAsync()
    {
        if (!IsLessonLibrary) { await CloseSessionCleanAsync(markDone: false); return; }
        string name = _library.Name;
        await FlushInkForCloseAsync();
        if (_sessionId != null) EndSession(markDone: false);
        CleanWorkspace();
        SaveCurrentPosition();
        SaveLibrary();
        string? back = _lessonReturnLibrary;
        _lessonReturnLibrary = null;
        if (back != null && File.Exists(back))
        {
            LoadLibrary(back);
            // العودة نظيفة: من غير تبويبات (الحصص والجلسات محفوظة كما هي)
            _sessionId = null;
            _tabs.Clear();
            _activeTab = -1;
            TabsChanged();
            ShowHomeIfIdle();
        }
        else StartWithoutLibrary();
        ShowStatus($"✓ أُغلقت «{name}» — تجدها في «الحصص ← حصص فتحتها»", 6);
        RefreshHome();
    }

    /// <summary>يعيد فتح حصة مستلَمة من «حصص فتحتها».</summary>
    internal async Task<StudySession?> OpenReceivedLessonAsync(ReceivedLesson e)
    {
        if (!File.Exists(e.Path))
        {
            _settings.ReceivedLessons.Remove(e);
            try { Storage.SaveSettings(_settings); } catch { }
            Dialogs.Error(this, $"لم تعد «{e.Name}» موجودة على هذا الجهاز:\n{e.Path}\n\nافتحها مرة أخرى من ملفها المضغوط.");
            return null;
        }
        if (!(IsLessonLibrary && string.Equals(_libraryPath, e.Path, StringComparison.OrdinalIgnoreCase))) await EnterLessonLibraryAsync(e.Path);
        e.OpenedUtc = DateTime.UtcNow;
        try { Storage.SaveSettings(_settings); } catch { }
        var s = _library.Sessions.OrderByDescending(x => x.LastOpenedUtc).FirstOrDefault();
        if (s != null && ActiveSession != s) OpenSession(s);
        return s;
    }

    /// <summary>يسجّل الحصة في «حصص فتحتها» (والتحديث يحل محل القديمة في القائمة فقط — مجلدها يبقى على الجهاز).</summary>
    private void RememberReceivedLesson(StudySession s, string path, ReceivedLesson? replaces)
    {
        if (replaces != null) _settings.ReceivedLessons.Remove(replaces);
        _settings.ReceivedLessons.RemoveAll(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase));
        _settings.ReceivedLessons.Insert(0, new ReceivedLesson
        {
            Name = s.Name, LessonId = s.LessonId, Path = path, From = s.ImportedFrom, Homework = s.Homework
        });
        if (_settings.ReceivedLessons.Count > 40) _settings.ReceivedLessons.RemoveRange(40, _settings.ReceivedLessons.Count - 40);
        try { Storage.SaveSettings(_settings); } catch { }
    }

    /// <summary>بنود «حصص فتحتها» في قائمة «الحصص».</summary>
    private IEnumerable<ToolStripItem> ReceivedLessonItems()
    {
        foreach (var e in ReceivedLessons())
        {
            bool open = IsLessonLibrary && string.Equals(_libraryPath, e.Path, StringComparison.OrdinalIgnoreCase);
            var item = Item($"{(open ? "✓" : "📘")}  {e.Name}  ·  {RelativeDay(e.OpenedUtc)}", () => _ = OpenReceivedLessonAsync(e));
            item.ToolTipText = e.Path + (string.IsNullOrWhiteSpace(e.Homework) ? "" : "\nالواجب: " + FirstLine(e.Homework));
            yield return item;
        }
    }
}
