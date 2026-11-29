using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// إلغاء الحصة وحذفها — أمر واحد نظيف: تُغلق ملفاتها، وتُحذف هي، وسبورتها (وما أُنشئ لها من سبورات ودفتر خاص بها)
/// تُنقل إلى سلة المحذوفات، ورفها ومحاضرتها يُزالان، ومجموعتها ترجع إلى حصتها السابقة — ثم العودة إلى مكتبتك.
/// الكتب والعروض والفيديوهات لا تُمس (تبقى في المكتبة وعلى الجهاز)، ودفتر المجموعة يبقى بمقاطعه.
/// </summary>
internal sealed partial class MainForm
{
    /// <summary>حصة أنشأها المعلم هنا (لا حصة مستلَمة من ملف، ولا جلسة مذاكرة).</summary>
    internal static bool IsOwnLesson(StudySession s) => s.ImportedFrom == null && (s.Lesson || s.ClassId != null);

    /// <summary>ما أُنشئ للحصة وحدها: سبوراتها ودفترها الخاص (في رفها) — لا ما تستعمله حصة أخرى أو مجموعة.</summary>
    internal List<Book> LessonOwnFiles(StudySession s)
    {
        var own = new List<Book>();
        if (s.ShelfId != null) own.AddRange(_library.Books.Where(b => b.ShelfId == s.ShelfId && b.IsBoard));
        if (s.BoardId != null && _library.Books.FirstOrDefault(b => b.Id == s.BoardId) is { IsBoard: true } board && IsLessonBook(board) && !own.Contains(board)) own.Add(board);
        bool Used(Book b) =>
            _library.Classes.Any(c => c.NotebookId == b.Id)
            || _library.Sessions.Any(x => x != s && (x.BoardId == b.Id || x.NotebookId == b.Id
                || x.Tabs.Concat(x.Items ?? new()).Any(t => t.Kind == WorkTab.BookKind && t.Ref == b.Id)));
        own.RemoveAll(Used);
        return own;
    }

    /// <summary>للفحص: آخر إلغاء أو حذف.</summary>
    internal Task? LastLessonRemove;

    internal void RemoveLesson(StudySession s, bool cancel) =>
        LastLessonRemove = RunExclusiveAsync(cancel ? "إلغاء الحصة" : "حذف الحصة", async () => { await RemoveLessonAsync(s, cancel); });

    /// <param name="cancel">«إلغاء الحصة» (المفتوحة الآن) — وإلا «حذف الحصة».</param>
    internal async Task<bool> RemoveLessonAsync(StudySession s, bool cancel, bool ask = true)
    {
        if (!HasLibrary || !_library.Sessions.Contains(s)) return false;
        if (IsLessonLibrary)
        {
            // حصة مستلَمة في مكتبتها: حذفها = حذف مكتبتها من الجهاز (إلى سلة المحذوفات)
            var entry = _settings.ReceivedLessons.FirstOrDefault(x => string.Equals(x.Path, _libraryPath, StringComparison.OrdinalIgnoreCase))
                        ?? new ReceivedLesson { Name = s.Name, LessonId = s.LessonId, Path = _libraryPath };
            return await DeleteReceivedLessonAsync(entry, ask);
        }
        if (_exporting) { ShowBanner("⏳ تصدير يعمل الآن — انتظر حتى ينتهي ثم أعد المحاولة", BannerKind.Warning, seconds: 8, key: "busy"); return false; }
        var own = LessonOwnFiles(s);
        var group = LessonGroup(s, create: false);
        if (ask)
        {
            string what = cancel ? $"إلغاء «{s.Name}»؟ كأنها لم تبدأ:" : $"حذف «{s.Name}»؟";
            var lines = new List<string> { what };
            if (own.Count > 0) lines.Add($"• {(own.Count == 1 ? "سبورتها" : $"سبوراتها ودفترها الخاص ({own.Count})")} بما كُتب فيها: إلى سلة المحذوفات (تُسترجع منها).");
            if (s.NotebookId != null && own.All(b => b.Id != s.NotebookId)) lines.Add("• دفتر المجموعة يبقى (ومقطع هذه الحصة فيه).");
            lines.Add("• الكتب والعروض والفيديوهات والتسجيلات: تبقى ملفاتها كما هي.");
            if (s.ClassId != null) lines.Add("• حصة المجموعة القادمة تبدأ من حيث انتهت الحصة التي قبلها.");
            if (!Dialogs.Confirm(this, string.Join("\n", lines), cancel ? "إلغاء الحصة" : "حذف الحصة")) return false;
        }
        bool wasActive = _sessionId == s.Id;
        if (Recording) { try { await StopRecordingAsync(save: true, quick: true); } catch (Exception ex) { Log.Error("recording before lesson remove", ex); } }
        await FlushInkForCloseAsync();
        var failed = new List<string>();
        using (FreezeRedraw())
        using (UiBatch())
        {
            if (wasActive) { EndSession(markDone: false); CleanWorkspace(); }
            else
            {
                // سبورة منها مفتوحة في تبويب (من غير الحصة): تُغلق أولًا
                foreach (var t in _tabs.Where(t => t.Kind == WorkTab.BookKind && own.Any(b => b.Id == t.Ref)).ToList()) CloseTab(t);
            }
            _undo.Clear();   // الملفات تذهب إلى سلة المحذوفات: لا تراجع يعيد حصة بلا ملفاتها
            _library.Sessions.Remove(s);
            _deletedKeys.Add(LibrarySync.SessionKey(s));
            // المجموعة ترجع إلى حصتها السابقة (الحصة القادمة تبدأ من حيث انتهت)
            foreach (var c in _library.Classes.Where(c => c.CurrentSessionId == s.Id))
            {
                c.CurrentSessionId = _library.Sessions.Where(x => x.ClassId == c.Id).OrderByDescending(x => x.CreatedUtc).FirstOrDefault()?.Id;
                c.UpdatedUtc = DateTime.UtcNow;
            }
            foreach (var b in own)
            {
                _library.Books.Remove(b);
                _deletedKeys.Add(LibrarySync.BookKey(b));
                try
                {
                    string ink = InkStore.FileFor(_libraryPath, b.Id);
                    if (File.Exists(ink)) RecyclePath(ink, out _);
                    if (!b.IsOnline && b.LocalPath.Length > 0 && File.Exists(b.LocalPath) && !RecyclePath(b.LocalPath, out _)) failed.Add(b.Title);
                }
                catch (Exception ex) { Log.Error("lesson file remove", ex); failed.Add(b.Title); }
            }
            // رف الحصة (إن فرغ) ومحاضرتها (الفيديوهات تبقى ملفاتها على الجهاز)
            if (s.ShelfId != null && _library.Shelves.FirstOrDefault(x => x.Id == s.ShelfId) is { } shelf
                && !_library.Books.Any(b => b.ShelfId == shelf.Id) && !_library.Shelves.Any(x => x.ParentId == shelf.Id))
            {
                _library.Shelves.Remove(shelf);
                _deletedKeys.Add(LibrarySync.ShelfKey(shelf));
            }
            if (group != null && _library.FindCourseOf(group) is { } course)
            {
                if (_currentGroup == group) StopPlaybackCore(clearCurrent: true);
                course.Groups.Remove(group);
                _deletedKeys.Add(LibrarySync.GroupKey(group));
                if (course.Groups.Count == 0 && course.Name == LessonsName) { _library.Courses.Remove(course); _deletedKeys.Add(LibrarySync.CourseKey(course)); }
            }
            MarkDirty();
            SaveLibrary();
            RebuildShelf();
            RebuildTree();
            TabsChanged();
            RefreshHome();
        }
        Log.Info($"lesson {(cancel ? "cancelled" : "deleted")}: «{s.Name}», {own.Count} own files" + (failed.Count > 0 ? $", {failed.Count} not removed" : ""));
        // المعلم دخل مكتبة الحصص من مكتبته لأجل هذه الحصة: يعود إليها
        if (wasActive) await LeaveTeachingAsync();
        string done = cancel ? $"✖ أُلغيت «{s.Name}»" : $"🗑 حُذفت «{s.Name}»";
        if (failed.Count > 0) ShowBanner(done + " — وتعذّر نقل إلى سلة المحذوفات: " + string.Join("، ", failed.Take(3)), BannerKind.Warning, seconds: 12, key: "lesson-removed");
        else ShowStatus(done + (own.Count > 0 ? " — وسبورتها في سلة المحذوفات" : ""), 7);
        return true;
    }
}
