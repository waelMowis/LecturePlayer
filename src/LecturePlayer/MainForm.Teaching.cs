using System.Text.Json;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// «مكتبة الحصص» للمعلم (المستندات\مسار\حصصي\حصصي.lpl): المجموعات وجداولها، والحصص بسبوراتها ودفاترها وعروضها وكتبها
/// وفيديوهاتها، وكتب الشرح. «شرح حصة» و«ابدأ الحصة» من أي مكان تحفظ مكتبتك وتغلقها وتفتح مكتبة الحصص (بلا وميض)،
/// و«إنهاء الحصة» يعيدك إلى مكتبتك نظيفة — كما تُفتح حصة الطالب في مكتبتها وتُغلق.
/// <list type="bullet">
/// <item>المجموعات وحصص اليوم تظهر في الرئيسية وقائمة «الحصص» وتبويب «الحصص» من أي مكتبة (قراءة من ملف مكتبة الحصص).</item>
/// <item>الملفات المفتوحة عند بدء أول حصة لمجموعة تدخل مكتبة الحصص (على الملف نفسه بلا نسخة، والشرح عليها يُنسخ).</item>
/// <item>حصص الإصدارات السابقة (في مكتبتك) تُنقل إليها مرة واحدة تلقائيًا، بعد نسخة احتياطية من المكتبتين.</item>
/// </list>
/// </summary>
internal sealed partial class MainForm
{
    private const string TeachingName = "حصصي";
    private const string TeachingBooksName = "كتب الشرح";
    private const string TeachingVideosName = "فيديوهات الشرح";

    /// <summary>للفحص: مكان مكتبة الحصص بدل «المستندات».</summary>
    internal string? SmokeTeachingLibraryPath;

    internal string TeachingLibraryPath => SmokeTeachingLibraryPath
        ?? Path.Combine(AccountRoot ?? Storage.DocsRoot, TeachingName, TeachingName + Storage.LibraryExtension);   // مع حساب Google: داخل مجلد الحساب فتُزامَن

    /// <summary>المفتوح الآن «مكتبة الحصص».</summary>
    internal bool IsTeachingLibrary => HasLibrary && SamePath(_libraryPath, TeachingLibraryPath);

    private static bool SamePath(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    private CourseLibrary? _teachCache;
    private DateTime _teachCacheStamp;
    private static readonly CourseLibrary EmptyTeaching = new() { Name = TeachingName };

    /// <summary>
    /// المجموعات والحصص للعرض: مكتبة الحصص نفسها لو مفتوحة، وإلا نسخة للقراءة من ملفها (تُقرأ من جديد لو تغيّر الملف).
    /// الأوامر عليها تمر بـ <see cref="InTeaching"/> فتُنفَّذ داخل مكتبة الحصص.
    /// </summary>
    internal CourseLibrary TeachingView
    {
        get
        {
            if (IsTeachingLibrary) return _library;
            string p = TeachingLibraryPath;
            if (!File.Exists(p)) return EmptyTeaching;
            var stamp = File.GetLastWriteTimeUtc(p);
            if (_teachCache == null || stamp != _teachCacheStamp)
            {
                try { _teachCache = Storage.LoadLibrary(p, _settings.PathMappings); }
                catch (Exception ex) { Log.Error("teaching view", ex); _teachCache = new CourseLibrary { Name = TeachingName }; }
                _teachCacheStamp = stamp;
            }
            return _teachCache;
        }
    }

    // ---------------- الدخول والخروج ----------------

    /// <summary>ملفات مفتوحة في مكتبة أخرى عند الدخول إلى مكتبة الحصص — تدخلها لو بدأت بها أول حصة لمجموعة.</summary>
    private sealed record CarryItem(WorkTab Tab, Book? Book, string? InkFile, VideoItem? Video, string? CourseName);
    private List<CarryItem>? _carry;

    private static T Clone<T>(T x) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(x, Storage.JsonOptions), Storage.JsonOptions)!;

    /// <summary>
    /// نسخة من كتاب تدخل مكتبة أخرى ومعها مكان ملفه على هذا الجهاز: المسار المحلي لا يُكتب في JSON فيضيع في النسخ العادي،
    /// فيدخل الكتاب المكتبة الأخرى «ملفه غير موجود» حتى تُعاد قراءتها. وإن كان مساره المسجَّل لا يعمل هنا والمحلي يعمل
    /// (مكتبة منقولة بين جهازين) فالمكتبة الأخرى تأخذ المسار الذي يعمل.
    /// </summary>
    private static Book CloneBook(Book b)
    {
        var c = Clone(b);
        c.LocalPath = string.IsNullOrEmpty(b.LocalPath) ? b.Path : b.LocalPath;
        if (!b.IsOnline && !string.Equals(c.Path, c.LocalPath, StringComparison.OrdinalIgnoreCase) && File.Exists(c.LocalPath) && !File.Exists(c.Path))
        { c.Path = c.LocalPath; c.RelativePath = null; }
        return c;
    }

    /// <summary>مثل <see cref="CloneBook"/> للفيديو. keepPath: المسار المسجَّل يبقى كما هو (تبويبات تشير إليه به).</summary>
    private static VideoItem CloneVideo(VideoItem v, bool keepPath = false)
    {
        var c = Clone(v);
        if (v.IsOnline) return c;
        string local = v.LocalPath;
        if (!keepPath && !string.IsNullOrEmpty(local) && !string.Equals(c.Path, local, StringComparison.OrdinalIgnoreCase) && File.Exists(local) && !File.Exists(c.Path))
        { c.Path = local; c.RelativePath = null; }
        c.LocalPath = string.IsNullOrEmpty(local) ? c.Path : local;
        return c;
    }

    private List<CarryItem> CaptureCarry()
    {
        var list = new List<CarryItem>();
        if (!HasLibrary) return list;
        if (_activeTab >= 0) CaptureTab(_activeTab);
        foreach (var t in SessionTabs())
        {
            if (t.Kind == WorkTab.BookKind && _library.Books.FirstOrDefault(b => b.Id == t.Ref) is { IsBoard: false } b)
                list.Add(new CarryItem(t, CloneBook(b), InkStore.FileFor(_libraryPath, b.Id), null, null));
            else if (t.Kind == WorkTab.CourseKind && t.ItemPath != null && _library.AllVideos.FirstOrDefault(v => string.Equals(v.Path, t.ItemPath, StringComparison.OrdinalIgnoreCase)) is { } v)
                list.Add(new CarryItem(t, null, null, CloneVideo(v), _library.FindCourseOf(v)?.Name ?? TeachingVideosName));
        }
        return list;
    }

    /// <summary>رف «كتب الشرح» في مكتبة الحصص (الكتب التي تشرح منها من مكتباتك).</summary>
    private Shelf TeachingBooksShelf(CourseLibrary lib)
    {
        var s = lib.Shelves.FirstOrDefault(x => x.ParentId == null && x.Name == TeachingBooksName && x.Kind == null);
        if (s != null) return s;
        s = new Shelf { Name = TeachingBooksName, IconKey = "book_open" };
        lib.Shelves.Add(s);
        return s;
    }

    /// <summary>دورة «فيديوهات الشرح» في مكتبة الحصص: محاضرة لكل دورة جاءت منها الفيديوهات.</summary>
    private static LectureGroup TeachingVideosGroup(CourseLibrary lib, string from)
    {
        var c = lib.Courses.FirstOrDefault(x => x.Name == TeachingVideosName);
        if (c == null) { c = new Course { Name = TeachingVideosName }; lib.Courses.Add(c); }
        var g = c.Groups.FirstOrDefault(x => x.Name == from);
        if (g == null) { g = new LectureGroup { Name = from }; c.Groups.Add(g); }
        return g;
    }

    /// <summary>يضيف كتابًا من مكتبة أخرى إلى المكتبة (على الملف نفسه — والموجود بالملف نفسه يُستعمل)، وينسخ الشرح عليه.</summary>
    private static Book AdoptBook(CourseLibrary lib, string libPath, Book b, string? inkFile, string shelfId)
    {
        var have = lib.Books.FirstOrDefault(x => x.Id == b.Id)
                   ?? lib.Books.FirstOrDefault(x => !x.IsOnline && !b.IsOnline && x.LocalPath.Length > 0 && string.Equals(x.LocalPath, b.LocalPath, StringComparison.OrdinalIgnoreCase))
                   ?? lib.Books.FirstOrDefault(x => x.IsOnline && b.IsOnline && x.Path == b.Path);
        if (have == null)
        {
            have = CloneBook(b);
            have.ShelfId = shelfId;
            lib.Books.Add(have);
        }
        try
        {
            string to = InkStore.FileFor(libPath, have.Id);
            if (inkFile != null && File.Exists(inkFile) && !File.Exists(to))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(inkFile, to);
            }
        }
        catch (Exception ex) { Log.Error("adopt ink", ex); }
        return have;
    }

    /// <summary>الملفات المحمولة تدخل مكتبة الحصص المفتوحة الآن، وترجع تبويباتها فيها.</summary>
    private List<WorkTab> ImportCarry(List<CarryItem> carry)
    {
        var tabs = new List<WorkTab>();
        foreach (var c in carry)
        {
            if (c.Book != null)
            {
                var b = AdoptBook(_library, _libraryPath, c.Book, c.InkFile, TeachingBooksShelf(_library).Id);
                var t = BookTab(b);
                t.Page = c.Tab.Page ?? t.Page;
                if (!tabs.Any(x => x.Same(t))) tabs.Add(t);
            }
            else if (c.Video != null)
            {
                var v = _library.AllVideos.FirstOrDefault(x => string.Equals(x.Path, c.Video.Path, StringComparison.OrdinalIgnoreCase));
                if (v == null)
                {
                    v = c.Video;
                    TeachingVideosGroup(_library, c.CourseName ?? TeachingVideosName).Videos.Add(v);
                }
                var course = _library.FindCourseOf(v)!;
                tabs.Add(new WorkTab { Kind = WorkTab.CourseKind, Ref = course.Id, ItemPath = v.Path, PositionMs = c.Tab.PositionMs, Title = v.Title });
            }
        }
        if (tabs.Count > 0) { MarkDirty(); RebuildShelf(); RebuildTree(); }
        return tabs;
    }

    /// <summary>
    /// يفتح «مكتبة الحصص» (تُنشأ أول مرة): مكتبتك تُحفظ وتُغلق ويُتذكَّر مكانها للعودة، والملفات المفتوحة تُحمل
    /// لتدخل أول حصة لمجموعة لو بدأت بها. لا شيء لو كانت مفتوحة.
    /// </summary>
    internal async Task EnterTeachingAsync()
    {
        if (IsTeachingLibrary) return;
        _carry = CaptureCarry();
        // من حصة مستلَمة: العودة إلى مكتبتك (لا إلى الحصة)
        string ret = IsLessonLibrary ? LessonReturnLibrary ?? "" : HasLibrary ? _libraryPath : "";
        string path = TeachingLibraryPath;
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Storage.SaveLibrary(path, new CourseLibrary { Name = TeachingName });
        }
        if (!await SwitchLibraryQuietAsync(path, remember: false) || !IsTeachingLibrary)
        {
            _carry = null;
            throw new InvalidOperationException("تعذّر فتح «مكتبة الحصص» الآن — أعد المحاولة بعد لحظات.");
        }
        LessonReturnLibrary = ret;
    }

    /// <summary>
    /// يخرج من مكتبة الحصص إلى المكتبة التي كان فيها قبلها (أو بلا مكتبة) — إن كان دخلها من مكتبة أخرى.
    /// من فتح مكتبة الحصص بنفسه يبقى فيها.
    /// </summary>
    internal async Task LeaveTeachingAsync()
    {
        if (!IsTeachingLibrary || LessonReturnLibrary is not { } back) return;
        _carry = null;
        if (await SwitchLibraryQuietAsync(back.Length > 0 && File.Exists(back) ? back : null, remember: true)) LessonReturnLibrary = null;
    }

    /// <summary>أمر على المجموعات أو الحصص: يُنفَّذ داخل مكتبة الحصص (تُفتح أولًا إن لم تكن مفتوحة).</summary>
    private void InTeaching(string what, Action act)
    {
        if (IsTeachingLibrary) { act(); return; }
        _ = RunExclusiveAsync(what, async () => { await EnterTeachingAsync(); act(); });
    }

    private ClassGroup? ClassById(string id) => _library.Classes.FirstOrDefault(c => c.Id == id);

    /// <summary>«مكتبة الحصص» من القوائم: تُفتح (ومكتبتك تُحفظ للعودة).</summary>
    internal void OpenTeachingLibrary() => InTeaching("مكتبة الحصص", () =>
    {
        ShowLessonsView();
        ShowStatus("📚 مكتبة الحصص: مجموعاتك وحصصك — «↩ ارجع إلى مكتبتك» من قائمة «الحصص»", 6);
    });

    /// <summary>«↩ ارجع إلى مكتبتك» من مكتبة الحصص.</summary>
    internal string? TeachingReturnName =>
        IsTeachingLibrary && LessonReturnLibrary is { } r ? (r.Length == 0 ? "بلا مكتبة" : Path.GetFileNameWithoutExtension(r)) : null;

    // ---------------- نقل حصص الإصدارات السابقة ----------------

    /// <summary>للفحص: ملخص آخر نقل.</summary>
    internal string? LastLessonsMigration;

    /// <summary>
    /// حصص الإصدارات السابقة كانت في مكتبتك: تُنقل مرة واحدة إلى مكتبة الحصص — المجموعات، والحصص والجلسات المحضّرة،
    /// ورف «حصصي» بما فيه، ودورة «حصصي»، وسبورات الحصص ودفاترها. والكتب والفيديوهات التي تستعملها الحصص من مكتبتك تُسجَّل
    /// في مكتبة الحصص على الملف نفسه وتبقى في مكتبتك. الشرح يُنسخ، والملفات لا تُنقل ولا تُحذف، وقبلها نسخة احتياطية من المكتبتين.
    /// </summary>
    private void MigrateLessonsIfNeeded()
    {
        if (!HasLibrary || IsTeachingLibrary || IsLessonLibrary) return;
        var lessons = _library.Sessions.Where(s => s.Lesson || s.ClassId != null).ToList();
        if (_library.Classes.Count == 0 && lessons.Count == 0) return;
        string tp = TeachingLibraryPath;
        CourseLibrary t;
        try
        {
            t = File.Exists(tp) ? Storage.LoadLibrary(tp, _settings.PathMappings) : new CourseLibrary { Name = TeachingName };
            Directory.CreateDirectory(Path.GetDirectoryName(tp)!);
        }
        catch (Exception ex) { Log.Error("lessons migration: teaching library", ex); return; }
        Storage.BackupIfDue(_libraryPath, force: true);
        Storage.BackupIfDue(tp, force: true);
        // أي رف يُغيَّر أبوه أثناء النقل يُسجَّل أبوه الأصلي: إن تعذّر الحفظ تعود رفوف مكتبتك كما كانت
        var oldParents = new Dictionary<Shelf, string?>();
        try
        {
            // الرفوف: «حصصي» بكل ما تحته
            var moveShelves = new List<Shelf>();
            void Under(string? parent) { foreach (var sh in _library.Shelves.Where(x => x.ParentId == parent).ToList()) { moveShelves.Add(sh); Under(sh.Id); } }
            foreach (var root in _library.Shelves.Where(x => x.Kind == LessonsShelfKind).ToList()) { moveShelves.Add(root); Under(root.Id); }
            var shelfIds = moveShelves.Select(x => x.Id).ToHashSet();
            var tRoot = t.Shelves.FirstOrDefault(x => x.Kind == LessonsShelfKind);
            var mergedShelf = new Dictionary<string, string>();
            foreach (var sh in moveShelves)
            {
                if (t.Shelves.Any(x => x.Id == sh.Id)) continue;
                // رف «حصصي» واحد في مكتبة الحصص: ما تحت القديم يصير تحت الموجود
                if (sh.Kind == LessonsShelfKind && tRoot != null)
                {
                    foreach (var ch in moveShelves.Where(x => x.ParentId == sh.Id)) { oldParents.TryAdd(ch, ch.ParentId); ch.ParentId = tRoot.Id; }
                    mergedShelf[sh.Id] = tRoot.Id;
                    continue;
                }
                t.Shelves.Add(sh);
                if (sh.Kind == LessonsShelfKind) tRoot = sh;
            }
            if (tRoot == null) { tRoot = new Shelf { Name = LessonsName, Kind = LessonsShelfKind, IconKey = "whiteboard" }; t.Shelves.Add(tRoot); }

            // الكتب: سبورات الحصص ودفاترها وما في رف «حصصي» تُنقل، وما تستعمله الحصص من مكتبتك يُسجَّل هناك ويبقى هنا
            var own = new HashSet<string>(lessons.SelectMany(s => new[] { s.BoardId, s.NotebookId }).Concat(_library.Classes.Select(c => c.NotebookId)).OfType<string>());
            var moveBooks = _library.Books.Where(b => (b.ShelfId != null && shelfIds.Contains(b.ShelfId)) || own.Contains(b.Id)).ToList();
            IEnumerable<WorkTab> AllTabs(StudySession s) => s.Tabs.Concat(s.Items ?? new()).Concat(s.StartTabs ?? new());
            var refIds = lessons.SelectMany(AllTabs).Where(x => x.Kind == WorkTab.BookKind).Select(x => x.Ref).ToHashSet();
            var copyBooks = _library.Books.Where(b => refIds.Contains(b.Id) && !moveBooks.Contains(b)).ToList();
            var booksShelf = TeachingBooksShelf(t);
            int files = 0;
            foreach (var b in moveBooks)
            {
                string shelf = b.ShelfId != null && shelfIds.Contains(b.ShelfId) ? mergedShelf.GetValueOrDefault(b.ShelfId, b.ShelfId) : tRoot.Id;
                var nb = AdoptBook(t, tp, b, InkStore.FileFor(_libraryPath, b.Id), shelf);
                nb.ShelfId = shelf;
                files++;
            }
            var bookMap = new Dictionary<string, string>();
            foreach (var b in copyBooks)
            {
                var nb = AdoptBook(t, tp, b, InkStore.FileFor(_libraryPath, b.Id), booksShelf.Id);
                bookMap[b.Id] = nb.Id;
                files++;
            }

            // الدورات: دورة «حصصي» (فيديوهات الحصص) تُنقل، وفيديوهات تستعملها الحصص من دوراتك تُسجَّل في «فيديوهات الشرح»
            var groupIds = lessons.Select(s => s.GroupId).OfType<string>().ToHashSet();
            var moveCourses = _library.Courses.Where(c => c.Name == LessonsName || c.Groups.Any(g => groupIds.Contains(g.Id))).ToList();
            foreach (var c in moveCourses) if (!t.Courses.Any(x => x.Id == c.Id)) t.Courses.Add(c);
            var movedPaths = moveCourses.SelectMany(c => c.AllVideos).Select(v => v.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var courseMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // مسار الفيديو → دورته في مكتبة الحصص
            foreach (var tab in lessons.SelectMany(AllTabs).Where(x => x.Kind == WorkTab.CourseKind && x.ItemPath != null && !movedPaths.Contains(x.ItemPath)))
            {
                if (courseMap.ContainsKey(tab.ItemPath!)) continue;
                var v = _library.AllVideos.FirstOrDefault(x => string.Equals(x.Path, tab.ItemPath, StringComparison.OrdinalIgnoreCase));
                if (v == null) continue;
                var tv = t.AllVideos.FirstOrDefault(x => string.Equals(x.Path, v.Path, StringComparison.OrdinalIgnoreCase));
                if (tv == null) { tv = CloneVideo(v, keepPath: true); TeachingVideosGroup(t, _library.FindCourseOf(v)?.Name ?? TeachingVideosName).Videos.Add(tv); }
                courseMap[v.Path] = t.FindCourseOf(tv)!.Id;
                files++;
            }

            // المجموعات والحصص (تبويباتها تشير إلى ما في مكتبة الحصص)
            foreach (var c in _library.Classes) if (!t.Classes.Any(x => x.Id == c.Id)) t.Classes.Add(c);
            // نسخة من كل حصة: لو تعذّر الحفظ تبقى حصص مكتبتك كما هي
            foreach (var s0 in lessons)
            {
                if (t.Sessions.Any(x => x.Id == s0.Id)) continue;
                var s = Clone(s0);
                foreach (var tab in AllTabs(s))
                {
                    if (tab.Kind == WorkTab.BookKind && bookMap.TryGetValue(tab.Ref, out var nid)) tab.Ref = nid;
                    else if (tab.Kind == WorkTab.CourseKind && tab.ItemPath != null && courseMap.TryGetValue(tab.ItemPath, out var cid)) tab.Ref = cid;
                }
                t.Sessions.Add(s);
            }
            Storage.SaveLibrary(tp, t);

            // من مكتبتك: ما نُقل فقط (والمستعمل يبقى)
            foreach (var c in _library.Classes.ToList()) { _deletedKeys.Add(LibrarySync.ClassKey(c)); _library.Classes.Remove(c); }
            foreach (var s in lessons) { _deletedKeys.Add(LibrarySync.SessionKey(s)); _library.Sessions.Remove(s); }
            foreach (var b in moveBooks) { _deletedKeys.Add(LibrarySync.BookKey(b)); _library.Books.Remove(b); }
            foreach (var sh in moveShelves) { _deletedKeys.Add(LibrarySync.ShelfKey(sh)); _library.Shelves.Remove(sh); }
            foreach (var c in moveCourses) { _deletedKeys.Add(LibrarySync.CourseKey(c)); _library.Courses.Remove(c); }
            _dirty = true;
            _dirtyBy = "lessons migration";
            int classes = t.Classes.Count;
            LastLessonsMigration = $"{lessons.Count} حصة · {files} ملف";
            Log.Info($"lessons moved to the teaching library: {lessons.Count} sessions, {files} files -> {tp}");
            BeginInvoke(() => ShowBanner($"📦 نُقلت حصصك إلى «مكتبة الحصص»: {lessons.Count} حصة" + (classes > 0 ? $" و{classes} مجموعة" : "") + $" و{files} ملف — " +
                                          "والملفات في أماكنها، ونُسخت المكتبتان احتياطيًا قبل النقل", BannerKind.Success, "افتح مكتبة الحصص", OpenTeachingLibrary, seconds: 30, key: "lessons-moved"));
        }
        catch (Exception ex)
        {
            Log.Error("lessons migration", ex);
            // ما بقي في مكتبتك يعود إلى أبيه (الرف الذي ما زال فيها)
            foreach (var (sh, parent) in oldParents) if (_library.Shelves.Contains(sh)) sh.ParentId = parent;
            BeginInvoke(() => ShowBanner("تعذّر نقل الحصص إلى «مكتبة الحصص»: " + ex.Message + " — بقيت في مكتبتك كما هي", BannerKind.Warning, seconds: 20));
        }
    }
}
