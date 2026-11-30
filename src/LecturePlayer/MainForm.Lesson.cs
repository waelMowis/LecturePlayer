using System.Globalization;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// «📘 شرح حصة»: حزمة جاهزة من الأدوات الموجودة — سبورة باسم الحصة، ودفتر (مقطع جديد في دفتر المجموعة،
/// أو دفتر جديد للحصة)، وكتب وعروض وفيديوهات وروابط يوتيوب وتسجيلات الشاشة.
/// كل ما يُفتح أو يُضاف أثناء الحصة يدخل «محتويات الحصة» ويبقى فيها حتى لو أُغلق تبويبه، ويُصدَّر كله في النهاية.
/// </summary>
internal partial class MainForm
{
    private const string LessonsShelfKind = "lessons";
    private const string LessonsName = "حصصي";
    private ToolStripMenuItem _lessonMenu = null!, _lessonQuick = null!;

    /// <summary>للفحص: اختيارات «شرح حصة» من غير شباك (الاسم، المجموعة، مقاس وخلفية السبورة).</summary>
    internal (string Name, string? ClassId, int Size, int Bg)? SmokeLessonChoice;
    /// <summary>للفحص: الملفات اللي «أضف إلى الحصة» تختارها من غير شباك.</summary>
    internal string[]? SmokeLessonFiles;

    private Shelf LessonsShelf()
    {
        var s = _library.Shelves.FirstOrDefault(x => x.Kind == LessonsShelfKind);
        if (s != null) return s;
        s = AddShelf(LessonsName, null, checkpoint: false);
        s.Kind = LessonsShelfKind;
        s.IconKey = "whiteboard";
        s.TouchInfo();
        return s;
    }

    /// <summary>رف المجموعة داخل «حصصي» (دفترها ورفوف حصصها).</summary>
    private Shelf ClassShelf(ClassGroup c)
    {
        if (c.ShelfId != null && _library.Shelves.FirstOrDefault(x => x.Id == c.ShelfId) is { } found) return found;
        var s = AddShelf(c.Name, LessonsShelf(), checkpoint: false);
        s.IconKey = "people_team";
        s.TouchInfo();
        c.ShelfId = s.Id;
        c.UpdatedUtc = DateTime.UtcNow;
        MarkDirty();
        return s;
    }

    /// <summary>رف الحصة الواحد: «حصصي ← المجموعة ← الحصة» (أو «حصصي ← الحصة» بلا مجموعة) — فيه كل ما يُنشأ أو يُضاف لها.</summary>
    private Shelf LessonShelf(StudySession s)
    {
        if (s.ShelfId != null && _library.Shelves.FirstOrDefault(x => x.Id == s.ShelfId) is { } found) return found;
        var cls = s.ClassId == null ? null : _library.Classes.FirstOrDefault(c => c.Id == s.ClassId);
        var shelf = AddShelf(s.Name, cls != null ? ClassShelf(cls) : LessonsShelf(), checkpoint: false);
        shelf.IconKey = "whiteboard";
        shelf.TouchInfo();
        s.ShelfId = shelf.Id;
        s.UpdatedUtc = DateTime.UtcNow;
        MarkDirty();
        return shelf;
    }

    /// <summary>محاضرة الحصة في دورة «حصصي» (فيها فيديوهاتها وروابطها وتسجيلاتها).</summary>
    private LectureGroup? LessonGroup(StudySession s, bool create)
    {
        if (s.GroupId != null && _library.AllGroups.FirstOrDefault(g => g.Id == s.GroupId) is { } found) return found;
        if (!create) return null;
        var course = _library.Courses.FirstOrDefault(c => c.Name == LessonsName);
        if (course == null) { course = new Course { Name = LessonsName }; _library.Courses.Add(course); }
        var g = new LectureGroup { Name = s.Name };
        course.Groups.Add(g);
        course.Expanded = true;
        s.GroupId = g.Id;
        s.UpdatedUtc = DateTime.UtcNow;
        MarkDirty();
        RebuildTree();
        return g;
    }

    private static WorkTab BookTab(Book b) => new() { Kind = WorkTab.BookKind, Ref = b.Id, Title = b.Title, Page = Math.Max(1, b.LastPage) };

    /// <summary>يضيف عنصرًا لمحتويات الحصة (لو مش موجود) — يرجّع true لو اتضاف.</summary>
    private bool AddLessonItem(StudySession s, WorkTab t)
    {
        s.Items ??= new();
        if (s.Items.Any(x => x.SameItem(t))) return false;
        s.Items.Add(t.Copy());
        s.UpdatedUtc = DateTime.UtcNow;
        MarkPositionDirty();
        return true;
    }

    /// <summary>كل تبويب مفتوح في الحصة يُسجَّل في محتوياتها (بموضعه) — ولا يُشال منها لو اتقفل.</summary>
    private bool MirrorLessonItems(StudySession s, List<WorkTab> tabs)
    {
        if (!s.Lesson) return false;
        s.Items ??= new();
        var lg = LessonGroup(s, create: false);
        bool changed = false;
        foreach (var t in tabs)
        {
            // فيديوهات محاضرة الحصة نفسها جزء منها أصلًا
            if (t.Kind == WorkTab.CourseKind && (t.ItemPath == null || lg?.Videos.Any(v => string.Equals(v.Path, t.ItemPath, StringComparison.OrdinalIgnoreCase)) == true)) continue;
            var hit = s.Items.FirstOrDefault(x => x.SameItem(t));
            if (hit == null) { s.Items.Add(t.Copy()); changed = true; continue; }
            if (hit.Page != t.Page || hit.PositionMs != t.PositionMs || hit.Title != t.Title || hit.GroupId != t.GroupId)
            {
                hit.Page = t.Page; hit.PositionMs = t.PositionMs; hit.Title = t.Title; hit.GroupId = t.GroupId;
                changed = true;
            }
        }
        return changed;
    }

    // ---------------- إنشاء الحصة ----------------

    /// <summary>المجموعة اللي موعدها الآن (أو مجموعة الحصة المفتوحة).</summary>
    private ClassGroup? ClassNow()
    {
        var now = DateTime.Now;
        foreach (var (c, slot) in TodaysClasses(now))
        {
            var start = now.Date + slot.StartTime;
            if (now >= start.AddMinutes(-10) && now <= start.AddMinutes(slot.Minutes)) return c;
        }
        return ActiveSession?.ClassId is { } id ? TeachingView.Classes.FirstOrDefault(c => c.Id == id) : null;
    }

    private string DefaultLessonName(ClassGroup? c)
    {
        if (c == null) return UniqueDayLessonName();
        // رقم لا يتكرر حتى بعد حذف حصة سابقة
        var names = TeachingView.Sessions.Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        int n = TeachingView.Sessions.Count(s => s.ClassId == c.Id) + 1;
        while (names.Contains($"{c.Name} — حصة {n}")) n++;
        return $"{c.Name} — حصة {n}";
    }

    /// <summary>حصة بلا مجموعة: «حصة 1 — 29 نوفمبر»، «حصة 2 — 29 نوفمبر»… (لا اسمان متماثلان في اليوم).</summary>
    private string UniqueDayLessonName()
    {
        string day = DateTime.Now.ToString("d MMMM", new CultureInfo("ar-EG"));
        var names = TeachingView.Sessions.Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        int n = 1;
        while (names.Contains($"حصة {n} — {day}") || n == 1 && names.Contains($"حصة — {day}")) n++;
        return $"حصة {n} — {day}";
    }

    /// <summary>«📘 شرح حصة»: اسم الحصة (ومجموعتها وسبورتها) — وبعدها تبدأ على السبورة.</summary>
    internal void NewLessonDialog()
    {
        // الحصة تُنشأ في «مكتبة الحصص» (تُفتح عند البدء) — والمجموعات منها
        var now = ClassNow();
        string name = DefaultLessonName(now);
        string? classId = now?.Id;
        int size = 0, bg = 0;
        bool addBook = false, addPres = false;
        if (SmokeLessonChoice is { } sc) (name, classId, size, bg) = sc;
        else
        {
            using var kit = new FormKit("شرح حصة جديدة", 560);
            kit.Header("الحصة");
            var nameBox = kit.Row("اسم الحصة", FormKit.Style(new TextBox { Text = name, RightToLeft = RightToLeft.Yes }));
            ComboBox? clsBox = null;
            var classes = TeachingView.Classes.ToList();
            if (classes.Count > 0)
            {
                clsBox = kit.Row("المجموعة", FormKit.Style(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }));
                clsBox.Items.Add("بدون مجموعة");
                foreach (var c in classes) clsBox.Items.Add(c.Name);
                clsBox.SelectedIndex = now != null ? classes.IndexOf(now) + 1 : 0;
                string auto = name;
                clsBox.SelectedIndexChanged += (_, _) =>
                {
                    // الاسم المقترح يتبع المجموعة (إلا لو المعلم كتب اسمًا بنفسه)
                    if (nameBox.Text.Trim() != auto) return;
                    auto = DefaultLessonName(clsBox.SelectedIndex > 0 ? classes[clsBox.SelectedIndex - 1] : null);
                    nameBox.Text = auto;
                };
                kit.Note("مع مجموعة: مقطع جديد باسم الحصة في دفتر المجموعة، والحصة تظهر في حصصها. بدون مجموعة: دفتر جديد للحصة.");
            }
            else kit.Note("ستُنشأ سبورة باسم الحصة ودفتر لها. ولو أضفت مجموعاتك (قائمة الحصص) يصير لكل مجموعة دفتر واحد بمقطع لكل حصة.");
            kit.Header("السبورة");
            var sizeBox = kit.Row("المقاس", FormKit.Style(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }));
            foreach (var x in BoardSizes) sizeBox.Items.Add(x.Name);
            sizeBox.SelectedIndex = 0;
            var bgBox = kit.Row("الخلفية", FormKit.Style(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }));
            foreach (var x in BoardBgs) bgBox.Items.Add(x.Name);
            bgBox.SelectedIndex = 0;
            kit.Header("أضف الآن (اختياري)");
            var book = kit.Full(new ToggleSwitch { Text = "📚 كتاب أو ملف PDF للشرح (نسخة كاملة منه تدخل الحصة)" }, 30);
            var pres = kit.Full(new ToggleSwitch { Text = "📽 عرض تقديمي PowerPoint" }, 30);
            kit.Note("وأثناء الحصة يدخلها تلقائيًا كل ملف تفتحه، وتضيف إليها كتبًا وعروضًا وسبورات وفيديوهات وروابط يوتيوب وتسجيل الشاشة من أمر «أضف إلى الحصة» في قائمة «شرح حصة».");
            kit.Buttons("📘  ابدأ الحصة");
            if (SmokeShowDialog(kit, "lesson-new")) return;
            if (kit.Show(this) != DialogResult.OK) return;
            if (!string.IsNullOrWhiteSpace(nameBox.Text)) name = nameBox.Text.Trim();
            classId = clsBox is { SelectedIndex: > 0 } ? classes[clsBox.SelectedIndex - 1].Id : null;
            size = sizeBox.SelectedIndex; bg = bgBox.SelectedIndex;
            addBook = book.Checked; addPres = pres.Checked;
        }
        _ = StartNewLessonAsync(name, classId, size, bg, addBook, addPres);
    }

    /// <summary>ينشئ الحصة (عملية واحدة في المرة، وأي خطأ برسالة)، ثم يضيف الكتاب أو العرض لو اختيرا.</summary>
    private async Task StartNewLessonAsync(string name, string? classId, int size, int bg, bool addBook, bool addPres)
    {
        var s = await RunExclusiveAsync("شرح حصة", () => CreateLessonAsync(name, classId, size, bg));
        if (s == null) return;
        if (addBook) AddLessonFilesDialog(s, presentations: false);
        if (addPres) AddLessonFilesDialog(s, presentations: true);
    }

    /// <summary>
    /// ينشئ الحصة: سبورة «X — سبورة» في رف «حصصي»، ودفتر (مقطع باسم الحصة في دفتر المجموعة، أو دفتر جديد).
    /// ومع مجموعة: كتب الحصة السابقة وعروضها وفيديوهاتها تدخل الحصة الجديدة من حيث توقفتم.
    /// <paramref name="from"/>: حصة محضّرة للمجموعة («📝 حضّر») تصير هي الحصة (بخطتها وملفاتها).
    /// تُفتح للشرح على السبورة وأدوات الشرح جاهزة (<see cref="OpenLessonForTeaching"/>) — والملفات المحمولة في تبويباتها بمواضعها.
    /// </summary>
    internal async Task<StudySession?> CreateLessonAsync(string name, string? classId, int size = 0, int bg = 0, bool onBoard = true, StudySession? from = null)
    {
        // الحصة في «مكتبة الحصص»: مكتبتك تُحفظ وتُغلق، والملفات المفتوحة فيها تُحمل لأول حصة لمجموعة
        await EnterTeachingAsync();
        if (from != null) from = _library.Sessions.FirstOrDefault(x => x.Id == from.Id);
        name = string.IsNullOrWhiteSpace(name) ? DefaultLessonName(null) : name.Trim();
        var cls = classId == null ? null : _library.Classes.FirstOrDefault(c => c.Id == classId);
        if (_activeTab >= 0) CaptureTab(_activeTab);
        MirrorSession();
        Checkpoint("شرح حصة");
        // الحصة السابقة للمجموعة: منها نكمل. وحصة محضّرة (خطة أو ملفات من «حضّر») تصير هي الحصة الجديدة
        var prev = cls?.CurrentSessionId is { } pid ? _library.Sessions.FirstOrDefault(x => x.Id == pid) : null;
        if (from == null && prev is { Done: false, Lesson: false }) from = prev;
        List<WorkTab> carry = from != null ? CarryTabs(from.Tabs, from) : cls == null ? new() : prev != null ? CarryTabs(prev.Tabs, prev) : FirstLessonTabs();
        var s = from ?? new StudySession { ClassId = cls?.Id };
        s.Name = name;
        s.ClassId = cls?.Id;
        // الدفتر: مقطع جديد في دفتر المجموعة (لو مفتوح في القارئ يتضاف من جوّه)
        Book? nb = cls?.NotebookId is { } nid ? _library.Books.FirstOrDefault(b => b.Id == nid && b.IsNotebook && File.Exists(b.LocalPath)) : null;
        string? section = null;
        if (nb != null)
        {
            if (ReaderShown && _currentBook == nb && _reader != null) section = await _reader.BoardSectionAsync(name);
            section ??= AddNotebookSectionToFile(nb, name);
            if (section != null) { nb.LastPage = 1; } else nb = null;
        }
        if (nb == null)
        {
            nb = CreateNotebookBook(cls != null ? "دفتر — " + cls.Name : name + " — دفتر", name, 0, cls != null ? ClassShelf(cls) : LessonShelf(s));
            section = NotebookFirstSection(nb);
            if (cls != null) { cls.NotebookId = nb.Id; cls.UpdatedUtc = DateTime.UtcNow; }
        }
        var board = CreateBoardBook(name + " — سبورة", size, bg, 0, null, LessonShelf(s));
        var nbTab = BookTab(nb);
        nbTab.Page = 1;
        s.Lesson = true;
        s.BoardId = board.Id; s.NotebookId = nb.Id; s.NotebookSection = section;
        s.Tabs = carry.Select(t => t.Copy()).Append(BookTab(board)).Append(nbTab).ToList();
        s.StartTabs ??= carry.Select(t => t.Copy()).ToList();
        s.Items = s.Tabs.Where(t => t.Kind != WorkTab.LiveKind).Select(t => t.Copy()).ToList();
        s.UpdatedUtc = DateTime.UtcNow;
        if (cls != null)
        {
            if (prev != null && prev != s && !prev.Done && _sessionId != prev.Id) { prev.Done = true; prev.UpdatedUtc = DateTime.UtcNow; }
            cls.CurrentSessionId = s.Id;
            cls.UpdatedUtc = DateTime.UtcNow;
        }
        // حصة مجموعة مفتوحة (أو الحصة السابقة لنفس المجموعة)؟ تنتهي أولًا (موضعها يُحفظ لها)
        if (ActiveSession is { ClassId: not null } open && open != s) EndSession(markDone: true);
        if (!_library.Sessions.Contains(s)) _library.Sessions.Add(s);
        MarkDirty();
        RebuildShelf();
        OpenLessonForTeaching(s);
        ShowStatus(carry.Count > 0 && !onBoard
            ? $"📘 بدأت «{s.Name}» من حيث توقفتم — وسبورتها ومقطعها في الدفتر جاهزان"
            : $"📘 بدأت «{s.Name}»: السبورة والدفتر جاهزان — وكل ما تفتحه أو تضيفه يدخل الحصة", 7);
        return s;
    }

    /// <summary>
    /// ما يكمل من حصة إلى التالية: الكتب والعروض والفيديوهات بمواضعها — لا السبورات والدفاتر (لكل حصة سبورتها ومقطعها)
    /// ولا فيديوهات الحصة نفسها ولا البث.
    /// </summary>
    internal List<WorkTab> CarryTabs(IEnumerable<WorkTab> tabs, StudySession? owner)
    {
        var own = owner != null ? LessonGroup(owner, create: false) : null;
        var list = new List<WorkTab>();
        foreach (var t in tabs)
        {
            if (t.Kind == WorkTab.LiveKind) continue;
            if (t.Kind == WorkTab.BookKind && _library.Books.FirstOrDefault(b => b.Id == t.Ref) is not { IsBoard: false }) continue;
            if (t.Kind == WorkTab.CourseKind && own != null && own.Videos.Any(v => string.Equals(v.Path, t.ItemPath, StringComparison.OrdinalIgnoreCase))) continue;
            if (!list.Any(x => x.Same(t))) list.Add(t.Copy());
        }
        return list;
    }

    /// <summary>«▶ ابدأ حصة المجموعة»: هي نفسها «شرح حصة» والمجموعة مختارة — أو الحصة الجارية لو لم تنتهِ.</summary>
    internal async Task<StudySession?> StartClassAsync(ClassGroup c)
    {
        await EnterTeachingAsync();
        if (ClassById(c.Id) is not { } here) return null;
        c = here;
        // حصة مجموعة أخرى مفتوحة؟ تُنهى أولًا (موضعها يُحفظ لها) — فالمعلم ينتقل من فصل لفصل بضغطة
        if (ActiveSession is { ClassId: not null } other && other.ClassId != c.Id)
        {
            EndSession(markDone: true);
            ShowStatus($"✓ انتهت «{other.Name}» وحُفظ موضعها", 5);
        }
        var cur = c.CurrentSessionId == null ? null : _library.Sessions.FirstOrDefault(s => s.Id == c.CurrentSessionId);
        if (cur is { Done: false, Lesson: true })
        {
            if (cur.Id != _sessionId) OpenLessonForTeaching(cur);
            return cur;
        }
        if (cur is { Done: false } prep)
        {
            // حصة حُضّرت بلا ملفات، والمعلم فتح ملفاته قبل «ابدأ»: تأخذها
            if (prep.Tabs.Count == 0 && _tabs.Count > 0 && prep.Id != _sessionId)
            {
                prep.Tabs = FirstLessonTabs();
                prep.StartTabs = prep.Tabs.Select(t => t.Copy()).ToList();
            }
            return await CreateLessonAsync(prep.Name, c.Id, onBoard: false, from: prep);
        }
        return await CreateLessonAsync(DefaultLessonName(c), c.Id, onBoard: false);
    }

    /// <summary>
    /// تفتح الحصة للشرح: على سبورتها وأدوات الشرح ظاهرة والقلم جاهز — والكتب والعروض والفيديوهات في تبويباتها بمواضعها.
    /// </summary>
    internal void OpenLessonForTeaching(StudySession s)
    {
        var board = s.BoardId == null ? null : _library.Books.FirstOrDefault(b => b.Id == s.BoardId && b.IsBoard);
        int at = board == null ? -1 : s.Tabs.FindIndex(t => t.Kind == WorkTab.BookKind && t.Ref == board.Id);
        if (board != null && at < 0)
        {
            s.Tabs.Add(BookTab(board));
            at = s.Tabs.Count - 1;
        }
        if (board != null) _inkOnOpen = board;
        OpenSession(s, at >= 0 ? at : null);
    }

    /// <summary>للفحص: هل أدوات الشرح ظاهرة في القارئ الآن.</summary>
    internal async Task<bool> InkToolsOnAsync() => _reader != null && (await _reader.EvalAsync("JSON.parse(masar.inkState()).on ? 1 : 0"))?.Trim('"') == "1";

    internal void StartClass(ClassGroup c) => _ = RunExclusiveAsync("بدء الحصة", () => StartClassAsync(c));

    // ---------------- المكتبة ----------------

    /// <summary>للفحص: مكان «مكتبتي» بدل «المستندات».</summary>
    internal string? SmokeDefaultLibraryPath;

    /// <summary>
    /// الحصص محتاجة مكتبة تتحفظ فيها. لو مفيش مكتبة خالص (أول استعمال، أو طالب كل اللي عايزه يفتح حصة):
    /// «مكتبتي» في «المستندات\مسار» تتعمل وتتفتح لوحدها. ولو عنده مكتبات: يختار منها (برسالة الموقف ده).
    /// </summary>
    private bool EnsureLibraryForLesson(string why)
    {
        if (IsLessonLibrary)
        {
            // المفتوح حصة مستلَمة في مكتبتها: الحصة الجديدة تُحفظ في مكتبتك، فتُغلق المستلَمة أولًا
            if (!SmokeTest.Active)
                Dialogs.Info(this, $"المفتوح الآن «{_library.Name}» (حصة من ملف، في مكتبة خاصة بها).\nأغلقها أولًا من «⏹ إغلاق الحصة» فيعود البرنامج إلى مكتبتك، ثم ابدأ الحصة الجديدة.");
            return false;
        }
        if (HasLibrary) return true;
        if (RecentLibraries(10).Any(x => x.Exists))
        {
            ShowLibraryChooser(why + " افتح مكتبة من مكتباتك، أو أنشئ مكتبة جديدة:");
            return HasLibrary;
        }
        if (ChooserAutoCancelForSmoke && SmokeDefaultLibraryPath == null) return false;
        string path = SmokeDefaultLibraryPath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "مسار", "مكتبتي" + Storage.LibraryExtension);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (!File.Exists(path))
            {
                _library.Name = "مكتبتي";
                Storage.SaveLibrary(path, _library);   // وما أُضيف قبلها من غير مكتبة (قناة بث مثلًا) لا يضيع
            }
            LoadLibrary(path);
        }
        catch (Exception ex)
        {
            Log.Error("default library", ex);
            ShowLibraryChooser(why + " افتح مكتبة، أو أنشئ مكتبة جديدة:");
            return HasLibrary;
        }
        if (HasLibrary)
        {
            HideBanner("unsaved-no-library");
            ShowBanner($"📚 أُنشئت مكتبتك «مكتبتي» في «المستندات\\مسار» — فيها حصصك وكل ما تضيفه، وتفتحها تلقائيًا", BannerKind.Info, seconds: 12, key: "default-library");
        }
        return HasLibrary;
    }

    private static string? NotebookFirstSection(Book nb)
    {
        try { return System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(nb.LocalPath))?["sec"]?.GetValue<string>(); }
        catch { return null; }
    }

    // ---------------- الإضافة إلى الحصة ----------------

    /// <summary>الحصة المفتوحة — أو رسالة إن لم توجد.</summary>
    private StudySession? LessonOrSay()
    {
        if (ActiveSession is { Lesson: true } s) return s;
        ShowBanner("ابدأ «📘 شرح حصة» أولًا — ثم أضف إليها ما تريد", BannerKind.Info, "شرح حصة جديدة", () => NewLessonDialog(), seconds: 10, key: "lesson-none");
        return null;
    }

    /// <summary>ملفات من الجهاز: كتب PDF/EPUB (رف «حصصي»)، وعروض PowerPoint (رف «عروضي»)، وفيديوهات (محاضرة الحصة).</summary>
    internal void AddLessonFilesDialog(StudySession s, bool presentations = false, bool videos = false)
    {
        string[]? files = SmokeLessonFiles;
        if (files == null)
        {
            using var dlg = new OpenFileDialog
            {
                Title = videos ? "اختر فيديو أو أكثر للحصة" : presentations ? "اختر عرض PowerPoint للحصة" : "اختر كتابًا أو ملفًا للحصة (تدخل نسخة كاملة منه في ملف الحصة)",
                Filter = videos ? MediaFiles.DialogFilter
                    : presentations ? "عروض PowerPoint|*.pptx;*.ppsx;*.pptm;*.ppt;*.pps|كل الملفات|*.*"
                    : "كتب وملفات (PDF و EPUB و PowerPoint)|*.pdf;*.epub;*.pptx;*.ppsx;*.pptm;*.ppt;*.pps|كل الملفات|*.*",
                Multiselect = true, RestoreDirectory = true
            };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            files = dlg.FileNames;
        }
        AddFilesToLesson(s, files, openFirst: true);
    }

    /// <summary>يضيف ملفات للحصة حسب نوعها — يرجّع عدد ما أُضيف.</summary>
    internal int AddFilesToLesson(StudySession s, IEnumerable<string> files, bool openFirst)
    {
        int n = 0;
        Book? firstBook = null;
        (LectureGroup G, VideoItem V)? firstVideo = null;
        var list = files.Where(File.Exists).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var f in list.Where(BookFiles.IsBookFile))
        {
            var b = _library.Books.FirstOrDefault(x => string.Equals(x.LocalPath, f, StringComparison.OrdinalIgnoreCase) || string.Equals(x.Path, f, StringComparison.OrdinalIgnoreCase))
                    ?? AddBooks(new[] { f }, LessonShelf(s)).FirstOrDefault();
            if (b == null) continue;
            if (AddLessonItem(s, BookTab(b))) n++;
            firstBook ??= b;
        }
        var media = list.Where(f => MediaFiles.IsMedia(f) && !BookFiles.IsBookFile(f)).ToList();
        if (media.Count > 0)
        {
            var g = LessonGroup(s, create: true)!;
            var added = new List<VideoItem>();
            foreach (var f in media)
            {
                var v = g.Videos.FirstOrDefault(x => string.Equals(x.Path, f, StringComparison.OrdinalIgnoreCase));
                if (v == null) { v = VideoItem.FromFile(f); g.Videos.Add(v); added.Add(v); n++; }
                firstVideo ??= (g, v);
            }
            if (added.Count > 0) { MarkDirty(); RebuildTree(); QueueProbe(added); }
        }
        if (n > 0) RebuildShelf();
        if (n == 0 && list.Count > 0 && firstBook == null && firstVideo == null) ShowStatus("هذه الملفات ليست كتبًا ولا عروضًا ولا فيديوهات", 5);
        else ShowStatus(n > 0 ? $"📘 أُضيف {n} إلى «{s.Name}»" : "موجودة في الحصة بالفعل", 4);
        if (openFirst)
        {
            if (firstBook != null) OpenBook(firstBook);
            else if (firstVideo is { } fv) PlayVideo(fv.G, fv.V);
        }
        return n;
    }

    /// <summary>رابط يوتيوب (أو أي رابط فيديو): يدخل الحصة كرابط فقط.</summary>
    internal VideoItem? AddLessonLink(StudySession s, string url, string? title = null)
    {
        url = url.Trim();
        if (!MediaFiles.IsUrl(url)) return null;
        if (Moodle.YouTubeIdIn(url) is { } yt) url = "https://www.youtube.com/watch?v=" + yt;
        var g = LessonGroup(s, create: true)!;
        var v = g.Videos.FirstOrDefault(x => x.Path == url);
        if (v != null) return v;
        v = new VideoItem { Path = url, Title = string.IsNullOrWhiteSpace(title) ? "فيديو يوتيوب" : title.Trim() };
        g.Videos.Add(v);
        s.UpdatedUtc = DateTime.UtcNow;
        MarkDirty();
        RebuildTree();
        if (string.IsNullOrWhiteSpace(title)) _ = FillLinkTitleAsync(v);
        return v;
    }

    /// <summary>العنوان والمدة من يوتيوب (لو الأداة موجودة والنت شغال) — من غير ما يعطّل شيئًا.</summary>
    private async Task FillLinkTitleAsync(VideoItem v)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            string? title = await YtDlp.OEmbedTitleAsync(v.Path, cts.Token);
            if (YtDlp.FindYtDlp() != null && (await YtDlp.ListAsync(v.Path, false, cts.Token)).Entries.FirstOrDefault() is { } e)
            {
                title ??= e.Title;
                if (e.DurationMs > 0) v.DurationMs = e.DurationMs;
            }
            if (_closing) return;
            if (!string.IsNullOrWhiteSpace(title)) v.Title = title;
            MarkDirty();
            RebuildTree();
        }
        catch (Exception ex) { Log.Info("lesson link title: " + ex.Message); }
    }

    private void AddLessonLinkDialog(StudySession s)
    {
        string? pre = null;
        try { if (Clipboard.ContainsText() && MediaFiles.ExtractUrls(Clipboard.GetText()).FirstOrDefault() is { } u) pre = u; } catch { }
        string? url = SmokeAskText != null ? SmokeAskText("url") : Dialogs.Input(this, "🔗 رابط يوتيوب للحصة", "الصق رابط الفيديو (يدخل الحصة رابطًا فقط، ويفتحه الطالب من يوتيوب):", pre ?? "");
        if (string.IsNullOrWhiteSpace(url)) return;
        var v = AddLessonLink(s, url);
        if (v == null) { Dialogs.Error(this, "هذا ليس رابطًا صحيحًا. انسخ رابط الفيديو من المتصفح والصقه هنا."); return; }
        ShowStatus($"🔗 أُضيف الرابط إلى «{s.Name}»", 4);
    }

    private void AddLessonBoard(StudySession s)
    {
        int n = (s.Items ?? new()).Count(t => _library.Books.FirstOrDefault(b => b.Id == t.Ref) is { IsBoard: true, IsNotebook: false }) + 1;
        var b = CreateBoardBook($"{s.Name} — سبورة {n}", 0, 0, 0, null, LessonShelf(s));
        AddLessonItem(s, BookTab(b));
        OpenBook(b);
    }

    /// <summary>من مكتبتك: كتب وعروض وسبورات ودفاتر موجودة (اختيار متعدد).</summary>
    internal void AddLessonFromLibraryDialog(StudySession s)
    {
        var all = _library.Books.Where(b => b.AnnotatedOf == null && File.Exists(b.LocalPath))
            .OrderByDescending(b => b.LastOpenedUtc ?? b.AddedUtc).ToList();
        using var kit = new FormKit("📚 أضف من مكتبتك إلى الحصة", 600);
        var filter = kit.Row("بحث", FormKit.Style(new TextBox { RightToLeft = RightToLeft.Yes }));
        var list = kit.Full(new ListBox
        {
            SelectionMode = SelectionMode.MultiExtended, BackColor = Theme.Back, ForeColor = Theme.Text, BorderStyle = BorderStyle.None,
            RightToLeft = RightToLeft.Yes, IntegralHeight = false, Font = new Font("Segoe UI", 10f)
        }, 320);
        kit.Note("اختر ملفًا أو أكثر (Ctrl أو Shift للاختيار المتعدد). الكتب تدخل ملف الحصة كاملة، والسبورات والدفاتر بشرحها.");
        var shown = new List<Book>();
        void Fill()
        {
            string q = filter.Text.Trim();
            shown = all.Where(b => q.Length == 0 || b.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase)).Take(300).ToList();
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var b in shown)
                list.Items.Add($"{(b.IsPresentation ? "📽" : b.IsNotebook ? "📓" : b.IsBoard ? "🧑‍🏫" : "📖")}  {b.Title}" + (_library.ShelfOf(b) is { } sh ? $"   ·  {sh.Name}" : ""));
            list.EndUpdate();
        }
        filter.TextChanged += (_, _) => Fill();
        list.DoubleClick += (_, _) => { if (list.SelectedIndex >= 0) kit.Form.DialogResult = DialogResult.OK; };
        Fill();
        kit.Buttons("أضف إلى الحصة");
        if (SmokeShowDialog(kit, "lesson-library")) return;
        if (kit.Show(this) != DialogResult.OK) return;
        var picked = list.SelectedIndices.Cast<int>().Where(i => i < shown.Count).Select(i => shown[i]).ToList();
        int n = picked.Count(b => AddLessonItem(s, BookTab(b)));
        ShowStatus(n > 0 ? $"📘 أُضيف {n} إلى «{s.Name}»" : "موجودة في الحصة بالفعل", 4);
        if (picked.Count == 1) OpenBook(picked[0]);
    }

    // ---------------- محتويات الحصة ----------------

    internal sealed record LessonEntry(string Glyph, string Title, string Detail, WorkTab? Item, Book? Book, LectureGroup? Group, VideoItem? Video);

    /// <summary>كل محتويات الحصة: سبوراتها ودفترها وكتبها وعروضها، وفيديوهاتها وروابطها وتسجيلاتها.</summary>
    internal List<LessonEntry> LessonEntries(StudySession s)
    {
        var list = new List<LessonEntry>();
        foreach (var t in s.Items ?? s.Tabs)
        {
            if (t.Kind == WorkTab.BookKind)
            {
                var b = _library.Books.FirstOrDefault(x => x.Id == t.Ref);
                if (b == null) { list.Add(new LessonEntry("⚠", t.Title ?? "", "لم يعد في المكتبة", t, null, null, null)); continue; }
                string glyph = b.IsPresentation ? "📽" : b.IsNotebook ? "📓" : b.IsBoard ? "🧑‍🏫" : "📖";
                string detail = b.Id == s.BoardId ? "سبورة الحصة"
                    : b.Id == s.NotebookId ? "دفتر الحصة" + (s.NotebookSection != null ? " (مقطع الحصة)" : "")
                    : b.IsPresentation ? "عرض تقديمي" : b.IsNotebook ? "دفتر" : b.IsBoard ? "سبورة"
                    : (b.PageCount > 0 ? $"كتاب ({b.PageCount} صفحة)" : "كتاب") + " — يدخل الحصة كاملًا";
                if (t.Page is int p and > 1 && !b.IsBoard) detail += $" · وصلت {(b.IsPresentation ? "الشريحة" : "ص")} {p}";
                list.Add(new LessonEntry(glyph, b.Title, detail, t, b, null, null));
            }
            else if (t.Kind == WorkTab.CourseKind && t.ItemPath != null)
            {
                var v = _library.AllVideos.FirstOrDefault(x => string.Equals(x.Path, t.ItemPath, StringComparison.OrdinalIgnoreCase));
                var g = v != null ? _library.FindGroupOf(v) : null;
                bool url = MediaFiles.IsUrl(t.ItemPath);
                list.Add(new LessonEntry(url ? "🔗" : "🎬", v?.Title ?? t.Title ?? "", (url ? "رابط" : "فيديو") + (t.PositionMs is long ms and > 0 ? " · وصلت " + TimeFormat.Format(ms) : ""), t, null, g, v));
            }
        }
        if (LessonGroup(s, create: false) is { } lg)
            foreach (var v in lg.Videos)
            {
                bool url = MediaFiles.IsUrl(v.Path), rec = s.Recordings.Contains(v.Path);
                list.Add(new LessonEntry(rec ? "⏺" : url ? "🔗" : "🎬", v.Title, rec ? $"تسجيل الشاشة · {v.Bookmarks.Count} علامة" : url ? "رابط يوتيوب (رابط فقط)" : "فيديو من جهازك",
                    null, null, lg, v));
            }
        foreach (var r in s.Recordings.Where(r => list.All(e => e.Video?.Path != r)))
        {
            var v = _library.AllVideos.FirstOrDefault(x => x.Path == r);
            list.Add(new LessonEntry("⏺", v?.Title ?? Path.GetFileNameWithoutExtension(r), "تسجيل الشاشة", null, null, v != null ? _library.FindGroupOf(v) : null, v));
        }
        return list;
    }

    private void OpenLessonEntry(LessonEntry e)
    {
        if (e.Book != null) { OpenBook(e.Book); return; }
        if (e.Video != null && e.Group != null) { PlayVideo(e.Group, e.Video); return; }
        ShowStatus("هذا العنصر لم يعد موجودًا", 4);
    }

    /// <summary>«أزل من الحصة»: لا يُحذف أي ملف — الكتاب يبقى على رفه، والفيديو الخارجي في دورته.</summary>
    internal void RemoveLessonEntry(StudySession s, LessonEntry e)
    {
        // فيديو الحصة يُزال بعلاماته وملاحظاته، والسبورة والدفتر يُفصلان عن الحصة: كله يعود بـ Ctrl+Z
        Checkpoint("إزالة من الحصة");
        if (e.Item != null)
        {
            s.Items?.RemoveAll(x => x.SameItem(e.Item));
            // تبويبه لو مفتوح يتقفل (وإلا يرجع يتسجّل)
            var open = _tabs.FirstOrDefault(x => x.Same(e.Item) && (x.Kind != WorkTab.CourseKind || string.Equals(x.ItemPath, e.Item.ItemPath, StringComparison.OrdinalIgnoreCase)));
            if (open != null) CloseTab(open);
            if (e.Book?.Id == s.BoardId) s.BoardId = null;
            if (e.Book?.Id == s.NotebookId) { s.NotebookId = null; s.NotebookSection = null; }
        }
        else if (e.Video != null)
        {
            s.Recordings.Remove(e.Video.Path);
            if (e.Group != null && e.Group.Id == s.GroupId)
            {
                if (_currentVideo == e.Video) GoHome();
                e.Group.Videos.Remove(e.Video);
                RebuildTree();
            }
        }
        s.UpdatedUtc = DateTime.UtcNow;
        MarkDirty();
    }

    internal void LessonContentsDialog(StudySession s)
    {
        if (_activeTab >= 0) CaptureTab(_activeTab);
        MirrorSession();
        using var kit = new FormKit($"📋 محتويات الحصة — {s.Name}", 640);
        var lv = kit.Full(new ListView
        {
            View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.None, MultiSelect = false,
            RightToLeft = RightToLeft.Yes, RightToLeftLayout = true, Font = new Font("Segoe UI", 10f)
        }, 330);
        lv.Columns.Add("", 34);
        lv.Columns.Add("", 280);
        lv.Columns.Add("", 210);
        // العمود الأخير يملأ الباقي (من غير شريط تمرير أفقي)
        void FitColumns() => lv.Columns[2].Width = Math.Max(120, lv.ClientSize.Width - lv.Columns[0].Width - lv.Columns[1].Width - SystemInformation.VerticalScrollBarWidth - 2);
        lv.Resize += (_, _) => FitColumns();
        FitColumns();
        List<LessonEntry> entries = new();
        void Fill()
        {
            entries = LessonEntries(s);
            lv.BeginUpdate();
            lv.Items.Clear();
            foreach (var e in entries) lv.Items.Add(new ListViewItem(new[] { e.Glyph, e.Title, e.Detail }) { ForeColor = e.Glyph == "⚠" ? Theme.Muted : Theme.Text });
            lv.EndUpdate();
        }
        var count = kit.Note("");
        void Count() => count.Text = entries.Count == 0 ? "الحصة فارغة بعد." : $"{entries.Count} عنصرًا — كلها تُصدَّر في ملف الحصة (والكتب كاملة).";
        Fill(); Count();
        LessonEntry? Sel() => lv.SelectedIndices.Count > 0 && lv.SelectedIndices[0] < entries.Count ? entries[lv.SelectedIndices[0]] : null;
        lv.DoubleClick += (_, _) => { if (Sel() is { } e) { kit.Form.DialogResult = DialogResult.OK; BeginInvoke(() => OpenLessonEntry(e)); } };
        var addMenu = new ContextMenuStrip { Renderer = new DarkRenderer(), RightToLeft = RightToLeft.Yes, ShowImageMargin = false };
        kit.Form.Disposed += (_, _) => addMenu.Dispose();
        void Later(Action a) { kit.Form.DialogResult = DialogResult.OK; BeginInvoke(a); }
        addMenu.Items.AddRange(LessonAddItems(s, Later).ToArray());
        kit.Buttons("تم", null,
            ("▶  افتح", () => { if (Sel() is { } e) Later(() => OpenLessonEntry(e)); }),
            ("✖  أزل من الحصة", () =>
            {
                if (Sel() is not { } e) return;
                if (SmokeAskText == null && !Dialogs.Confirm(kit.Form, $"إزالة «{e.Title}» من الحصة؟\nلا يُحذف أي ملف — يبقى في مكتبتك.")) return;
                RemoveLessonEntry(s, e); Fill(); Count();
            }),
            ("➕  أضف إلى الحصة", () => addMenu.Show(Cursor.Position)));
        if (SmokeShowDialog(kit, "lesson-contents")) return;
        kit.Show(this);
    }

    /// <summary>أوامر «➕ أضف إلى الحصة» (في القائمة وفي شباك المحتويات).</summary>
    private List<ToolStripItem> LessonAddItems(StudySession s, Action<Action>? wrap = null)
    {
        ToolStripMenuItem It(string text, Action a) => Item(text, () => { if (wrap != null) wrap(a); else a(); });
        return new List<ToolStripItem>
        {
            It("📚  كتاب أو ملف من جهازك…", () => AddLessonFilesDialog(s)),
            It("📚  من مكتبتك (كتاب أو عرض أو سبورة أو دفتر)…", () => AddLessonFromLibraryDialog(s)),
            It("📽  عرض PowerPoint…", () => AddLessonFilesDialog(s, presentations: true)),
            It("🧑‍🏫  سبورة أخرى للحصة", () => AddLessonBoard(s)),
            new ToolStripSeparator(),
            It("🎬  فيديو من جهازك…", () => AddLessonFilesDialog(s, videos: true)),
            It("🔗  رابط يوتيوب…", () => AddLessonLinkDialog(s)),
            It(Recording ? "⏹  أوقف تسجيل الشاشة" : "⏺  سجّل الشاشة الآن…", () => { if (Recording) _ = StopRecordingAsync(save: true); else StartRecordingDialog(LessonGroup(s, create: true)); })
        };
    }

    // ---------------- القائمة والزرار ----------------

    /// <summary>أوامر الحصة المفتوحة (أول قائمة «شرح حصة»، وزر الحصة في شريط التبويبات).</summary>
    internal List<ToolStripItem> LessonLiveItems(StudySession s)
    {
        var add = SubMenu("➕  أضف إلى الحصة");
        add.DropDownItems.AddRange(LessonAddItems(s).ToArray());
        return new List<ToolStripItem>
        {
            new ToolStripLabel($"الحصة المفتوحة: {s.Name}{LessonRemainingText(s)}") { ForeColor = Theme.Success, Font = new Font(SystemFonts.MenuFont ?? Font, FontStyle.Bold) },
            Item("📋  محتويات الحصة…", () => LessonContentsDialog(s)),
            add,
            Item("📝  الخطة والواجب…", () => SessionNotesDialog(s)),
            Item("📤  تصدير الحصة (PDF كامل وملف «مسار» للطلاب)…", () => ExportSessionDialog(s)),
            Item("✏  إعادة التسمية…", () => RenameSession(s)),
            s.ImportedFrom != null ? Item("⏹  أغلق الحصة (تُحفظ في «حصص فتحتها» وتعود إلى مكتبتك)", () => _ = RunExclusiveAsync("إغلاق الحصة", CloseReceivedLessonAsync)) : Item("⏹  إنهاء الحصة…", () => EndLessonDialog(s)),
            s.ImportedFrom != null ? Item("🗑  احذف الحصة من الجهاز…", () => RemoveLesson(s, cancel: false)) : Item("✖  إلغاء الحصة (كأنها لم تبدأ)…", () => RemoveLesson(s, cancel: true)),
            new ToolStripSeparator()
        };
    }

    private IEnumerable<StudySession> RecentLessons(int n = 10) =>
        TeachingView.Sessions.Where(x => x.Lesson).OrderByDescending(x => x.LastOpenedUtc).Take(n);

    /// <summary>يفتح حصة أو جلسة من أي قائمة: حصة مكتبة الحصص تُفتح داخلها (تُفتح المكتبة أولًا)، والجلسة في مكتبتها.</summary>
    internal void OpenSessionAnywhere(StudySession s)
    {
        if (_library.Sessions.Contains(s)) { if (s.Id != _sessionId) OpenSessionProperly(s); return; }
        string id = s.Id;
        InTeaching("فتح الحصة", () => { if (_library.Sessions.FirstOrDefault(x => x.Id == id) is { } t && t.Id != _sessionId) OpenSessionProperly(t); });
    }

    /// <summary>حصة المعلم تُفتح للشرح على سبورتها، والحصة المستلَمة على سبورتها، والجلسة على أول ملفاتها.</summary>
    internal void OpenSessionProperly(StudySession s)
    {
        if (s.Lesson && s.ImportedFrom == null) { OpenLessonForTeaching(s); return; }
        int at = s.Lesson && s.BoardId != null ? s.Tabs.FindIndex(t => t.Kind == WorkTab.BookKind && t.Ref == s.BoardId) : -1;
        OpenSession(s, at >= 0 ? at : null);
    }

    /// <summary>«كل الحصص»: تبويب «الحصص» في لوحة المكتبة.</summary>
    private void ShowLessonsShelf()
    {
        if (_split.Panel2Collapsed) ToggleSidePanel();
        ShowLessonsView();
    }

    /// <summary>
    /// قائمة «الحصص» — هي نفسها من الشريط العلوي وزر الحصة في شريط التبويبات وزر «الحصص» في الشريط الجانبي.
    /// مجموعات بعناوين (واحدة للجميع): الحصة المفتوحة · حصة جديدة · حصصي وجلساتي · حصة من ملف · المجموعات.
    /// </summary>
    internal List<ToolStripItem> LessonsMenuItems()
    {
        var items = new List<ToolStripItem>();
        void Head(string text) => items.Add(new ToolStripLabel(text) { ForeColor = Theme.Muted, Font = new Font(SystemFonts.MenuFont ?? Font, FontStyle.Bold) });
        void Sep() { if (items.Count > 0 && items[^1] is not ToolStripSeparator) items.Add(new ToolStripSeparator()); }

        // الحصة (أو الجلسة) المفتوحة
        if (HasLibrary && ActiveSession is { } s)
        {
            string w = WordOf(s);
            if (s.Lesson) items.AddRange(LessonLiveItems(s));
            else
            {
                Head($"ال{w} المفتوحة: {s.Name}{LessonRemainingText(s)}");
                items.Add(Item("📝  الخطة والواجب…", () => SessionNotesDialog(s)));
                items.Add(Item($"📤  تصدير ال{w} (PDF وملف «مسار» والتسجيل بالفصول)…", () => ExportSessionDialog(s)));
                items.Add(Item("✏  إعادة التسمية…", () => RenameSession(s)));
                items.Add(Item(s.ClassId != null ? "⏹  إنهاء الحصة (الواجب والحفظ)…" : $"⏹  إغلاق ال{w} (تُغلق ملفاتها وتبقى محفوظة)",
                    () => { if (s.ClassId != null) EndLessonDialog(s); else _ = RunExclusiveAsync("إغلاق الجلسة", () => CloseSessionCleanAsync(markDone: false)); }));
                items.Add(Item(IsLessonLibrary ? "🗑  احذف الحصة من الجهاز…" : $"🗑  احذف ال{w}…", () => DeleteSession(s)));
            }
            Sep();
        }
        // حصة جديدة: «شرح حصة»، وحصص اليوم من الجدول (هي نفسها «شرح حصة» بالمجموعة)
        Head("حصة جديدة");
        items.Add(Item("📘  شرح حصة جديدة…", () => NewLessonDialog(), Keys.Control | Keys.Alt | Keys.L));
        var T = TeachingView;
        {
            var now = DateTime.Now;
            var today = TodaysClasses(now);
            foreach (var (c, slot) in today)
            {
                var cls = c;
                var (status, _) = ClassStatus(c, slot, now);
                items.Add(Item($"▶  {slot.Start}  {c.Name}  ·  {status}", () => StartClass(cls)));
            }
            var others = T.Classes.Where(c => today.All(t => t.Class != c)).ToList();
            if (others.Count > 0)
            {
                var sub = SubMenu(today.Count > 0 ? "▶  حصة لمجموعة أخرى" : "▶  ابدأ حصة مجموعة");
                foreach (var c in others) { var cls = c; sub.DropDownItems.Add(Item($"{c.Name}  ·  {ScheduleText(c)}", () => StartClass(cls))); }
                items.Add(sub);
            }
        }
        Sep();

        // المحفوظ: الحصص والجلسات
        Head("حصصي وجلساتي");
        var recent = SubMenu("🕘  آخر الحصص");
        var lessons = RecentLessons().ToList();
        if (lessons.Count == 0) recent.DropDownItems.Add(new ToolStripMenuItem("(لا يوجد بعد)") { Enabled = false, ForeColor = Theme.Muted });
        foreach (var x in lessons)
        {
            var target = x;
            string title = x.Name.Length > 45 ? x.Name[..45] + "…" : x.Name;
            recent.DropDownItems.Add(Item($"{(x.Id == _sessionId ? "● " : x.Done ? "✓ " : "")}{(x.ImportedFrom != null ? "📥 " : "📘 ")}{title}", () => OpenSessionAnywhere(target)));
        }
        items.Add(recent);
        var saved = SubMenu("📚  الحصص المحفوظة والجلسات");
        // حصص مكتبة الحصص + جلسات مكتبتك المفتوحة
        var all = T.Sessions.Concat(HasLibrary && !IsTeachingLibrary ? _library.Sessions : Enumerable.Empty<StudySession>())
            .Where(x => x.Id != _sessionId).OrderByDescending(x => x.LastOpenedUtc).Take(20).ToList();
        if (all.Count == 0) saved.DropDownItems.Add(new ToolStripMenuItem("(لا يوجد بعد)") { Enabled = false, ForeColor = Theme.Muted });
        foreach (var x in all)
        {
            var target = x;
            string cls = x.ClassId != null && T.Classes.FirstOrDefault(c => c.Id == x.ClassId) is { } cg ? $"  ·  {cg.Name}" : "";
            saved.DropDownItems.Add(Item($"{(x.Done ? "✓ " : "")}{(x.Lesson || x.ClassId != null ? "📘 " : "📚 ")}{x.Name}{cls}", () => OpenSessionAnywhere(target)));
        }
        items.Add(saved);
        items.Add(Item("➕  جلسة مذاكرة من التبويبات المفتوحة…", () => NewSessionDialog(fromTabs: true)));
        items.Add(Item("➕  جلسة مذاكرة فارغة…", () => NewSessionDialog(fromTabs: false)));
        items.Add(Item("📂  كل الحصص (تبويب «الحصص»)", ShowLessonsShelf));
        if (!IsTeachingLibrary) items.Add(Item("📚  مكتبة الحصص (مجموعاتك وحصصك)", OpenTeachingLibrary));
        else if (TeachingReturnName is { } back)
            items.Add(Item(back == "بلا مكتبة" ? "↩  اخرج من مكتبة الحصص" : $"↩  ارجع إلى مكتبتك «{back}»", () => _ = RunExclusiveAsync("الرجوع إلى مكتبتك", LeaveTeachingAsync)));
        Sep();

        // حصة من معلمك
        Head("حصة من ملف");
        items.Add(Item("📂  افتح حصة من ملف (من معلمك)…", () => OpenLessonFileDialog(), Keys.Control | Keys.Alt | Keys.O));
        var received = ReceivedLessonItems().ToList();
        if (received.Count > 0)
        {
            var sub = SubMenu($"📘  حصص فتحتها ({received.Count})");
            sub.DropDownItems.AddRange(received.ToArray());
            items.Add(sub);
        }
        Sep();

        // المجموعات والجدول
        Head("المجموعات");
        items.Add(Item("📅  المجموعات والجدول (كل المجموعات في جدول واحد)…", () => ClassesManagerDialog()));
        items.Add(Item("➕  مجموعة جديدة…", () => NewClassDialog()));
        if (T.Classes.Count > 0) items.Add(ClassesMenu());
        return items;
    }

    /// <summary>قائمة «الحصص» في الشريط العلوي: تتبني من جديد كل ما تتفتح (والاختصارات فيها دايمًا).</summary>
    private ToolStripMenuItem BuildLessonMenu()
    {
        var m = new ToolStripMenuItem("الحصص") { ForeColor = Theme.Text };
        m.DropDownItems.AddRange(LessonsMenuItems().ToArray());
        m.DropDownOpening += (_, _) => RefreshLessonMenu();
        return m;
    }

    private void RefreshLessonMenu()
    {
        if (_lessonMenu == null) return;
        var old = _lessonMenu.DropDownItems.Cast<ToolStripItem>().ToList();
        _lessonMenu.DropDownItems.Clear();
        _lessonMenu.DropDownItems.AddRange(LessonsMenuItems().ToArray());
        foreach (var o in old) o.Dispose();
    }

    /// <summary>الزرار السريع جنب «سبورة»: «📘 شرح حصة» (للجميع).</summary>
    private void ApplyLessonQuick()
    {
        if (_lessonQuick == null) return;
        RefreshLessonMenu();
        _lessonQuick.Text = "📘  شرح حصة";
        _lessonQuick.ToolTipText = "حصة جديدة جاهزة: سبورة ودفتر باسمها، وكل ما تفتحه أثناءها يدخل فيها — وفي النهاية تصدّرها PDF وملف «مسار» للطلاب. وحصة من معلمك: قائمة «الحصص» ← افتح حصة من ملف";
    }
}
