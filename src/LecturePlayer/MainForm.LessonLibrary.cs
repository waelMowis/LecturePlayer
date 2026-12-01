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
    /// <summary>المكتبة التي كانت مفتوحة قبل فتح الحصة (يعود إليها البرنامج عند إغلاقها) — محفوظة في الإعدادات.</summary>
    private string? LessonReturnLibrary
    {
        get => _settings.LessonReturnLibrary;
        set
        {
            if (_settings.LessonReturnLibrary == value) return;
            _settings.LessonReturnLibrary = value;
            try { Storage.SaveSettings(_settings); } catch { }
        }
    }

    /// <summary>المفتوح الآن مكتبة حصة مستلَمة (لا مكتبتك).</summary>
    internal bool IsLessonLibrary => HasLibrary && _library.LessonOf != null;

    /// <summary>الحصص المستلَمة الموجودة على هذا الجهاز (الأحدث أولًا) — والتي حُذفت من الجهاز تُزال من القائمة.</summary>
    internal List<ReceivedLesson> ReceivedLessons(int max = 8)
    {
        int removed = _settings.ReceivedLessons.RemoveAll(x => !File.Exists(x.Path));
        // سطر واحد لكل حصة (الأحدث فتحًا) — النسخ الأقدم تبقى في مجلداتها على الجهاز («احذف النسخ الأقدم»)
        var dups = _settings.ReceivedLessons.Where(x => x.LessonId != null).GroupBy(x => x.LessonId)
            .SelectMany(g => g.OrderByDescending(x => x.OpenedUtc).Skip(1)).ToList();
        foreach (var d in dups) _settings.ReceivedLessons.Remove(d);
        if (removed + dups.Count > 0)
            try { Storage.SaveSettings(_settings); } catch { }
        return _settings.ReceivedLessons.OrderByDescending(x => x.OpenedUtc).Take(max).ToList();
    }

    /// <summary>
    /// تبديل المكتبة في خطوة واحدة بلا وميض: الشرح يُحفظ، والجلسة المفتوحة تُغلق (محفوظة)، والمعروض يُغلق مرة واحدة،
    /// والمكتبة تُحفظ (وقائمة تبويباتها)، ثم تُفتح الأخرى نظيفة — والشباك يُرسم مرة واحدة على الحالة النهائية.
    /// </summary>
    /// <param name="beforeLoad">بعد حفظ المفتوحة وإغلاق ما فيها، وقبل الفتح: يعيد المسار الذي يُفتح (جمع المكتبة في مجلدها).</param>
    internal async Task<bool> SwitchLibraryQuietAsync(string? path, bool remember, bool restoreTabs = false, Func<string, string>? beforeLoad = null)
    {
        // تبديل واحد في المرة، ولا تبديل أثناء تصدير يقرأ من المكتبة المفتوحة
        if (_switching) { Log.Info("library switch ignored: another switch is running"); return false; }
        if (_exporting)
        {
            ShowBanner("⏳ تصدير يعمل الآن من هذه المكتبة — انتظر حتى ينتهي ثم أعد المحاولة", BannerKind.Warning, seconds: 8, key: "busy");
            return false;
        }
        _switching = true;
        try
        {
        // تسجيل الشاشة يُحفظ أولًا في مكتبته (وإلا ضاع مكانه بعد التبديل)
        if (Recording) { try { await StopRecordingAsync(save: true, quick: true); } catch (Exception ex) { Log.Error("recording before switch", ex); } }
        await FlushInkForCloseAsync();
        using var freeze = FreezeRedraw();
        using var batch = UiBatch();
        if (_fullscreen) ToggleFullscreen();
        // الحصة المفتوحة تُغلق (محفوظة). وجلسة المذاكرة تبقى جلسة تبويبات مكتبتها عند تبديل عادي (ترجع معها)
        if (HasLibrary && _sessionId != null && !(restoreTabs && ActiveSession is { Lesson: false, ClassId: null })) EndSession(markDone: false);
        if (_activeTab >= 0) CaptureTab(_activeTab);
        HideShownItem(stopRadio: false);
        if (HasLibrary)
        {
            SaveTabsForClose();
            SaveCurrentPosition();
            CommitNotes();
            FlushSession();
            SaveLibrary();
        }
        if (path != null && beforeLoad != null) path = beforeLoad(path);
        if (path != null) path = ResolveMovedLibrary(path);
        if (path != null) LoadLibrary(path, remember, restoreTabs);
        else StartWithoutLibrary();
        ShowHomeIfIdle();
        ActionTile.ArmGuard();
        return path == null ? !HasLibrary : HasLibrary && SamePath(_libraryPath, path);
        }
        finally { _switching = false; }
    }
    private bool _switching;

    /// <summary>
    /// تبديل المكتبة بأمر المستخدم (بطاقة مكتبة، «فتح مكتبة»، «مكتبة جديدة»، «إغلاق المكتبة»): يمر بالتبديل الآمن نفسه —
    /// الشرح يُحفظ، والحصة المفتوحة تُغلق محفوظة، ولا يبقى «مكان العودة» من حصة سابقة.
    /// </summary>
    private void SwitchLibraryByUser(string? path)
    {
        LessonReturnLibrary = null;
        _carry = null;
        _ = SwitchLibraryQuietAsync(path, remember: true, restoreTabs: true);
    }

    /// <summary>ينتقل إلى مكتبة حصة (جديدة أو موجودة): مكتبتك تُحفظ أولًا ويُتذكَّر مكانها للعودة.</summary>
    private async Task EnterLessonLibraryAsync(string path)
    {
        // من حصة إلى حصة: العودة إلى مكتبتك كما هي
        // ومن مكتبة الحصص (دخلتها من مكتبتك): العودة إلى مكتبتك أنت
        string? before = LessonReturnLibrary;
        if (!IsLessonLibrary && !(IsTeachingLibrary && LessonReturnLibrary != null)) LessonReturnLibrary = HasLibrary ? _libraryPath : "";
        if (!await SwitchLibraryQuietAsync(path, remember: false))
        {
            LessonReturnLibrary = before;
            throw new InvalidOperationException("تعذّر فتح مكتبة الحصة الآن — أعد المحاولة بعد لحظات.");
        }
    }

    /// <summary>«⏹ إغلاق الحصة» المستلَمة: تُحفظ بشرحك وتقدّمك، وتُغلق ملفاتها، ويعود البرنامج إلى مكتبتك — بلا وميض.</summary>
    internal async Task CloseReceivedLessonAsync()
    {
        if (!IsLessonLibrary)
        {
            // حصة مستلَمة نُقلت من إصدار سابق إلى مكتبة الحصص: تُغلق، ثم العودة إلى مكتبتك
            await CloseSessionCleanAsync(markDone: false);
            await LeaveTeachingAsync();
            return;
        }
        string name = _library.Name;
        string? back = LessonReturnLibrary;
        if (!await SwitchLibraryQuietAsync(back is { Length: > 0 } && File.Exists(back) ? back : null, remember: !(back != null && SamePath(back, TeachingLibraryPath)))) return;
        LessonReturnLibrary = null;
        ShowStatus($"✓ أُغلقت «{name}» — تجدها في «الحصص ← حصص فتحتها»", 6);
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
        // حصة هذه المكتبة (لا أي جلسة أخرى أُنشئت فيها بالخطأ)
        var s = _library.Sessions.OrderByDescending(x => x.ImportedFrom != null).ThenByDescending(x => x.Lesson).ThenByDescending(x => x.LastOpenedUtc).FirstOrDefault();
        if (s != null && ActiveSession != s)
        {
            // على سبورتها (لا على عرض PowerPoint أو فيديو)
            int at = s.BoardId == null ? -1 : s.Tabs.FindIndex(t => t.Kind == WorkTab.BookKind && t.Ref == s.BoardId);
            OpenSession(s, at >= 0 ? at : null);
        }
        return s;
    }

    /// <summary>
    /// إصلاح مرة واحدة عند التشغيل: الإصدارات السابقة كانت تتذكر مكتبة الحصة كأنها مكتبتك
    /// (آخر مكتبة، والمكتبات الأخيرة، والفتح بعد التحديث) — فتُزال من هناك (الحصص نفسها تبقى في «حصص فتحتها»).
    /// </summary>
    private void HealLessonLibrarySettings()
    {
        try
        {
            string inbox = LessonsInboxRoot.TrimEnd('\\') + "\\";
            bool IsLessonPath(string? p) => !string.IsNullOrEmpty(p)
                && (p.StartsWith(inbox, StringComparison.OrdinalIgnoreCase) || _settings.ReceivedLessons.Any(r => string.Equals(r.Path, p, StringComparison.OrdinalIgnoreCase)));
            var fixedWhat = new List<string>();
            if (IsLessonPath(_settings.LastLibraryPath)) { _settings.LastLibraryPath = null; fixedWhat.Add("last library"); }
            int n = _settings.RecentFiles.RemoveAll(IsLessonPath);
            if (n > 0) fixedWhat.Add($"{n} recent");
            if (IsLessonPath(_settings.ReopenAfterUpdate))
            {
                _settings.ReopenAfterUpdate = _settings.LessonReturnLibrary is { Length: > 0 } back && File.Exists(back) && !IsLessonPath(back) ? back : null;
                fixedWhat.Add("reopen after update");
            }
            if (fixedWhat.Count == 0) return;
            Storage.SaveSettings(_settings);
            Log.Info("settings healed: lesson libraries are not your library (" + string.Join(", ", fixedWhat) + ")");
        }
        catch (Exception ex) { Log.Error("settings heal", ex); }
    }

    /// <summary>يسجّل الحصة في «حصص فتحتها» (والتحديث يحل محل القديمة في القائمة فقط — مجلدها يبقى على الجهاز).</summary>
    private void RememberReceivedLesson(StudySession s, string path, ReceivedLesson? replaces, string? created = null, string? cls = null)
    {
        if (replaces != null) _settings.ReceivedLessons.Remove(replaces);
        _settings.ReceivedLessons.RemoveAll(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase)
            || s.LessonId != null && x.LessonId == s.LessonId);
        _settings.ReceivedLessons.Insert(0, new ReceivedLesson
        {
            Name = s.Name, LessonId = s.LessonId, Path = path, From = s.ImportedFrom, Homework = s.Homework, Created = created, Class = cls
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
            var item = SubMenu($"{(open ? "✓" : "📘")}  {e.Name}  ·  {RelativeDay(e.OpenedUtc)}");
            item.ToolTipText = e.Path + (string.IsNullOrWhiteSpace(e.Homework) ? "" : "\nالواجب: " + FirstLine(e.Homework));
            item.DropDownItems.Add(Item("▶  افتحها", () => _ = RunExclusiveAsync("فتح الحصة", () => OpenReceivedLessonAsync(e))));
            item.DropDownItems.Add(new ToolStripSeparator());
            item.DropDownItems.Add(Item("✖  أزلها من «حصص فتحتها» (مجلدها يبقى)", () => ForgetReceivedLesson(e)));
            item.DropDownItems.Add(Item("🗑  احذفها من الجهاز…", () => _ = RunExclusiveAsync("حذف الحصة", () => DeleteReceivedLessonAsync(e))));
            yield return item;
        }
    }
}
