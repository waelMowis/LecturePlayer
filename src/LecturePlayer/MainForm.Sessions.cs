using System.Globalization;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// الجلسات: مجموعة تبويبات محفوظة باسم (جلسة مذاكرة للطالب، أو حصة للمعلم) بمواضعها وخطتها وواجبها.
/// وللمعلم: مجموعات/صفوف لكل منها جدول أسبوعي وحصة حالية — الحصة التالية تبدأ من حيث توقفت المجموعة.
/// </summary>
internal partial class MainForm
{
    private string? _sessionId;

    internal StudySession? ActiveSession => _sessionId == null ? null : _library.Sessions.FirstOrDefault(s => s.Id == _sessionId);

    /// <summary>التسمية حسب الشيء نفسه (البرنامج واحد للجميع): «حصة» لشرح حصة أو حصة مجموعة أو حصة من معلم، و«جلسة» لجلسة المذاكرة.</summary>
    internal static string WordOf(StudySession s) => s.Lesson || s.ClassId != null ? "حصة" : "جلسة";

    private static readonly string[] DayNames = { "الأحد", "الاثنين", "الثلاثاء", "الأربعاء", "الخميس", "الجمعة", "السبت" };

    /// <summary>كل تغيير في التبويبات يُنسخ إلى الجلسة النشطة (بمواضعها).</summary>
    /// <summary>تبويبات الجلسة: الملفات فقط (البث المباشر مؤقت ولا يدخل الجلسة).</summary>
    private List<WorkTab> SessionTabs() => _tabs.Where(t => t.Kind != WorkTab.LiveKind).Select(t => t.Copy()).ToList();

    private void MirrorSession()
    {
        if (ActiveSession is not { } s) return;
        var tabs = SessionTabs();
        if (MirrorLessonItems(s, tabs)) { s.UpdatedUtc = DateTime.UtcNow; MarkPositionDirty(); }
        bool same = tabs.Count == s.Tabs.Count && tabs.Zip(s.Tabs).All(p => p.First.Same(p.Second) && p.First.Page == p.Second.Page
            && p.First.PositionMs == p.Second.PositionMs && p.First.ItemPath == p.Second.ItemPath);
        if (same) return;
        s.Tabs = tabs;
        s.UpdatedUtc = DateTime.UtcNow;
        MarkPositionDirty();
    }

    // ---------------- قائمة الجلسة ----------------

    internal ContextMenuStrip? LastSessionMenu;

    private void ShowSessionMenu(Point screen)
    {
        var m = new ContextMenuStrip { Renderer = new DarkRenderer(), RightToLeft = RightToLeft.Yes, ShowImageMargin = false };
        // المعلم: زر «👥 الحصة» = حصص اليوم والمجموعات (والجلسات المحفوظة داخلها)
        m.Items.AddRange(LessonsMenuItems().ToArray());   // نفس قائمة «الحصص»
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        m.Show(screen);
        LastSessionMenu = m;
    }

    // ---------------- إنشاء وفتح وإغلاق ----------------

    internal StudySession? NewSessionDialog(bool fromTabs, string? name = null, string? classId = null)
    {
        if (!EnsureOwnLibrary()) return null;   // لا جلسة جديدة داخل مكتبة حصة مستلَمة
        string w = classId != null ? "حصة" : "جلسة";
        string suggested = name ?? $"{(w == "حصة" ? "حصة" : "جلسة مذاكرة")} — {DateTime.Now.ToString("d MMMM", new CultureInfo("ar-EG"))}";
        if (name == null)
        {
            name = SmokeAskText != null ? SmokeAskText(suggested) : Dialogs.Input(this, $"{w} جديدة", $"اسم ال{w}:", suggested);
            if (string.IsNullOrWhiteSpace(name)) return null;
        }
        if (_activeTab >= 0) CaptureTab(_activeTab);
        var s = new StudySession { Name = name.Trim(), ClassId = classId, Tabs = fromTabs ? SessionTabs() : new() };
        _library.Sessions.Add(s);
        MarkDirty();
        if (fromTabs)
        {
            _sessionId = s.Id;
            TabsChanged();
            ShowStatus($"📚 حُفظت ال{w} «{s.Name}» — أي تبويب تفتحه أو تغلقه يُحفظ فيها", 5);
        }
        else OpenSession(s);
        return s;
    }

    /// <summary>يفتح جلسة: تبويباتها بدل المفتوحة الآن، ويفتح أولها من موضعه في الجلسة.</summary>
    /// <param name="activate">رقم التبويب اللي يتفتح (null = أول ملف).</param>
    internal void OpenSession(StudySession s, int? activate = null)
    {
        using var __perf = Data.Perf.Step("open session");
        if (_activeTab >= 0) CaptureTab(_activeTab);
        MirrorSession();
        _tabsBusy = true;
        try
        {
            if (PresentationShown) EndPresentation(showHome: false);
            FinishSuspendedPresentation();
            StopPlaybackCore(clearCurrent: true);
        }
        finally { _tabsBusy = false; }
        _tabs.Clear();
        // حصة أُغلقت كل تبويباتها: تُفتح بسبورتها ودفترها وملفاتها من «محتويات الحصة» (لا فارغة)
        if ((s.Lesson || s.ImportedFrom != null) && s.Tabs.Count == 0)
        {
            var back = (s.Items ?? new()).Where(t => t.Kind == WorkTab.BookKind && _library.Books.Any(b => b.Id == t.Ref)).Select(t => t.Copy()).ToList();
            foreach (var id in new[] { s.BoardId, s.NotebookId })
                if (id != null && back.All(t => t.Ref != id) && _library.Books.FirstOrDefault(b => b.Id == id) is { } own) back.Add(BookTab(own));
            s.Tabs = back.OrderByDescending(t => t.Ref == s.BoardId).ThenByDescending(t => t.Ref == s.NotebookId).Take(MaxTabs - 2).ToList();
        }
        foreach (var t in s.Tabs) if (!_tabs.Any(x => x.Same(t))) _tabs.Add(t.Copy());
        _sessionId = s.Id;
        _activeTab = -1;
        s.LastOpenedUtc = DateTime.UtcNow;
        MarkPositionDirty();
        TabsChanged();
        RefreshHome();
        // الجلسة تُفتح على أول ملف (لا على بث مباشر)
        if (_tabs.Count > 0) ActivateTab(activate is int a && a >= 0 && a < _tabs.Count ? a : Math.Max(0, _tabs.FindIndex(x => x.Kind != WorkTab.LiveKind)));
        else ShowStatus($"📚 «{s.Name}»: افتح ملفاتها (كتاب، عرض، سبورة، فيديو) وستُحفظ فيها", 6);
        if (!string.IsNullOrWhiteSpace(s.Plan) || !string.IsNullOrWhiteSpace(s.Homework))
            ShowBanner($"📚 {s.Name}" + (string.IsNullOrWhiteSpace(s.Plan) ? "" : "  ·  الخطة: " + FirstLine(s.Plan)) +
                       (string.IsNullOrWhiteSpace(s.Homework) ? "" : "  ·  الواجب: " + FirstLine(s.Homework)),
                BannerKind.Info, "الخطة والواجب", () => SessionNotesDialog(s), seconds: 12, key: "session");
    }

    private static string FirstLine(string? text)
    {
        string t = (text ?? "").Trim().Split('\n')[0].Trim();
        return t.Length > 70 ? t[..70] + "…" : t;
    }

    /// <summary>
    /// إغلاق الجلسة (من غير تنظيف): التبويبات تبقى دون جلسة — والإغلاق من القوائم يمر بـ <see cref="CloseSessionCleanAsync"/>
    /// فتُغلق الملفات أيضًا. حصة المجموعة تُعلَّم منتهية (التالية تبدأ من مواضعها).
    /// </summary>
    internal void EndSession(bool markDone)
    {
        if (ActiveSession is not { } s) return;
        if (_activeTab >= 0) CaptureTab(_activeTab);
        MirrorSession();
        if (markDone) { s.Done = true; s.UpdatedUtc = DateTime.UtcNow; MarkDirty(); }
        _sessionId = null;
        TabsChanged();
        ShowStatus(markDone && s.ClassId != null ? $"✓ انتهت «{s.Name}» — الحصة القادمة تبدأ من حيث توقفتم"
            : markDone ? $"✓ انتهت «{s.Name}»" : $"أُغلقت «{s.Name}» — محفوظة في «الحصص ← الحصص المحفوظة والجلسات»", 5);
        RefreshHome();
    }

    private void RenameSession(StudySession s)
    {
        string? name = SmokeAskText != null ? SmokeAskText(s.Name) : Dialogs.Input(this, "إعادة التسمية", $"اسم ال{WordOf(s)}:", s.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        string old = s.Name;
        s.Name = name.Trim();
        s.UpdatedUtc = DateTime.UtcNow;
        // سبورتها ودفترها الخاص يتبعان اسمها («‹الحصة› — سبورة»)
        foreach (var b in _library.Books.Where(b => b.IsBoard && (b.Id == s.BoardId || b.Id == s.NotebookId || b.ShelfId != null && b.ShelfId == s.ShelfId) && b.Title.StartsWith(old + " — ", StringComparison.Ordinal)))
        {
            b.Title = s.Name + b.Title[old.Length..];
            foreach (var t in _tabs.Concat(s.Tabs).Concat(s.Items ?? new()).Where(t => t.Kind == WorkTab.BookKind && t.Ref == b.Id)) t.Title = b.Title;
        }
        if (s.ShelfId != null && _library.Shelves.FirstOrDefault(x => x.Id == s.ShelfId) is { } sh) { sh.Name = s.Name; sh.TouchInfo(); RebuildShelf(); }
        if (LessonGroup(s, create: false) is { } g) g.Name = s.Name;
        MarkDirty();
        RefreshTabStrip();
        RefreshLessonsView();
    }

    private void DeleteSession(StudySession s)
    {
        // حصة المعلم أو حصة مستلَمة: حذف نظيف (ملفاتها الخاصة وتبويباتها) — وجلسة المذاكرة: قائمتها فقط
        if (IsLessonLibrary || IsOwnLesson(s) && s.Lesson) { RemoveLesson(s, cancel: false); return; }
        if (SmokeAskText == null && !Dialogs.Confirm(this, $"هل تريد حذف «{s.Name}»؟\nلا تُحذف الملفات ولا التقدّم — فقط قائمة التبويبات والخطة والواجب.")) return;
        Checkpoint("حذف جلسة");   // الخطة والواجب وقائمة التبويبات تعود بـ Ctrl+Z
        if (_sessionId == s.Id) _sessionId = null;
        _library.Sessions.Remove(s);
        _deletedKeys.Add(LibrarySync.SessionKey(s));
        foreach (var c in _library.Classes.Where(c => c.CurrentSessionId == s.Id)) { c.CurrentSessionId = null; c.UpdatedUtc = DateTime.UtcNow; }
        MarkDirty();
        TabsChanged();
        RefreshHome();
    }

    /// <summary>خطة الجلسة وواجبها (تظهر عند فتحها وفي الرئيسية، وتدخل في التصدير).</summary>
    internal void SessionNotesDialog(StudySession s)
    {
        using var kit = new FormKit($"الخطة والواجب — {s.Name}", 560);
        kit.Header("الخطة");
        var plan = kit.Full(new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, Text = s.Plan ?? "" }, 120);
        kit.Note("ما ستشرحه أو تذاكره في هذه ال" + WordOf(s) + "، نقطة في كل سطر.");
        kit.Header("الواجب");
        var hw = kit.Full(new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, Text = s.Homework ?? "" }, 90);
        kit.Buttons("حفظ");
        if (SmokeShowDialog(kit, "session-notes")) return;
        if (kit.Show(this) != DialogResult.OK) return;
        s.Plan = string.IsNullOrWhiteSpace(plan.Text) ? null : plan.Text.Trim();
        s.Homework = string.IsNullOrWhiteSpace(hw.Text) ? null : hw.Text.Trim();
        s.UpdatedUtc = DateTime.UtcNow;
        MarkDirty();
        RefreshHome();
    }

    // ---------------- المجموعات (للمعلم) ----------------

    private ToolStripMenuItem ClassesMenu()
    {
        var menu = SubMenu("👥  مجموعاتك");
        var classes = TeachingView.Classes;
        foreach (var c in classes)
        {
            var cls = c;
            var sub = SubMenu($"{c.Name}  ·  {ScheduleText(c)}");
            sub.DropDownItems.Add(Item("▶  ابدأ الحصة (شرح حصة تكمل من حيث توقفتم)", () => StartClass(cls)));
            sub.DropDownItems.Add(Item("📅  الجدول…", () => ClassScheduleDialog(cls)));
            sub.DropDownItems.Add(Item("✏  إعادة التسمية…", () => RenameClass(cls)));
            sub.DropDownItems.Add(new ToolStripSeparator());
            sub.DropDownItems.Add(Item("🗑  احذف المجموعة…", () => DeleteClass(cls)));
            menu.DropDownItems.Add(sub);
        }
        if (classes.Count > 0) menu.DropDownItems.Add(new ToolStripSeparator());
        menu.DropDownItems.Add(Item("➕  مجموعة أو صف جديد…", () => NewClassDialog()));
        return menu;
    }

    private static string ScheduleText(ClassGroup c) =>
        c.Schedule.Count == 0 ? "بلا جدول" : string.Join("، ", c.Schedule.OrderBy(x => x.Day).ThenBy(x => x.StartTime).Take(3).Select(x => $"{DayNames[Math.Clamp(x.Day, 0, 6)]} {x.Start}"))
                                              + (c.Schedule.Count > 3 ? "…" : "");

    internal ClassGroup? NewClassDialog(string? name = null)
    {
        // المجموعات في «مكتبة الحصص»
        if (!IsTeachingLibrary) { InTeaching("مجموعة جديدة", () => NewClassDialog(name)); return null; }
        name ??= SmokeAskText != null ? SmokeAskText("الصف الأول — أ") : Dialogs.Input(this, "مجموعة جديدة", "اسم المجموعة أو الصف (مثل «الصف الثالث — أ» أو «مجموعة السبت»):", "");
        if (string.IsNullOrWhiteSpace(name)) return null;
        var c = new ClassGroup { Name = name.Trim() };
        _library.Classes.Add(c);
        MarkDirty();
        if (SmokeAskText == null || SmokeDialogShots) ClassScheduleDialog(c);
        RefreshHome();
        return c;
    }

    private void RenameClass(ClassGroup c)
    {
        if (!IsTeachingLibrary) { string id = c.Id; InTeaching("إعادة التسمية", () => { if (ClassById(id) is { } x) RenameClass(x); }); return; }
        string? name = Dialogs.Input(this, "إعادة التسمية", "اسم المجموعة:", c.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        c.Name = name.Trim();
        c.UpdatedUtc = DateTime.UtcNow;
        if (c.ShelfId != null && _library.Shelves.FirstOrDefault(x => x.Id == c.ShelfId) is { } sh) { sh.Name = c.Name; sh.TouchInfo(); RebuildShelf(); }
        MarkDirty();
        RefreshHome();
        RefreshLessonsView();
    }

    private void DeleteClass(ClassGroup c)
    {
        if (!IsTeachingLibrary) { string id = c.Id; InTeaching("حذف المجموعة", () => { if (ClassById(id) is { } x) DeleteClass(x); }); return; }
        if (ActiveSession is { } running && running.ClassId == c.Id) { Dialogs.Info(this, $"حصة «{running.Name}» لهذه المجموعة مفتوحة الآن.\nأنهِها أو ألغِها أولًا، ثم احذف المجموعة."); return; }
        if (!Dialogs.Confirm(this, $"هل تريد حذف المجموعة «{c.Name}»؟\nتبقى حصصها السابقة في تبويب «الحصص» (تحت «حصص بلا مجموعة»).")) return;
        Checkpoint("حذف مجموعة");   // الجدول والدفتر والرف تعود بـ Ctrl+Z
        _library.Classes.Remove(c);
        _deletedKeys.Add(LibrarySync.ClassKey(c));
        MarkDirty();
        RefreshHome();
    }

    /// <summary>الجدول الأسبوعي: لكل يوم موعد (الساعة والمدة) أو لا شيء.</summary>
    internal void ClassScheduleDialog(ClassGroup c)
    {
        if (!IsTeachingLibrary) { string id = c.Id; InTeaching("الجدول", () => { if (ClassById(id) is { } x) ClassScheduleDialog(x); }); return; }
        using var kit = new FormKit($"جدول «{c.Name}»", 560);
        kit.Header("المواعيد الأسبوعية");
        kit.Note("اكتب ساعة البداية (مثل 08:30) والمدة بالدقائق لكل يوم فيه حصة، واترك الأيام الأخرى فارغة.");
        var rows = new List<(int Day, TextBox Time, NumberBox Minutes)>();
        for (int d = 0; d < 7; d++)
        {
            var slot = c.Schedule.FirstOrDefault(x => x.Day == d);
            var panel = new Panel { BackColor = Theme.Panel };
            var time = FormKit.Style(new TextBox { Text = slot?.Start ?? "", PlaceholderText = "—", RightToLeft = RightToLeft.No, TextAlign = HorizontalAlignment.Center });
            var minutes = new NumberBox { Minimum = 10, Maximum = 240, Increment = 5, Value = Math.Clamp(slot?.Minutes ?? 45, 10, 240) };
            var lbl = new Label { Text = "دقيقة", ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleRight, RightToLeft = RightToLeft.Yes };
            panel.Controls.Add(time); panel.Controls.Add(minutes); panel.Controls.Add(lbl);
            panel.Layout += (_, _) =>
            {
                int h = panel.Height, x = panel.Width;
                time.SetBounds(x - 90, (h - time.PreferredHeight) / 2, 90, time.PreferredHeight); x -= 100;
                minutes.SetBounds(x - 90, 0, 90, h); x -= 96;
                lbl.SetBounds(x - 60, 0, 60, h);
            };
            kit.Row(DayNames[d], panel, 30);
            rows.Add((d, time, minutes));
        }
        kit.Buttons("حفظ");
        if (SmokeShowDialog(kit, "class-schedule")) return;
        if (kit.Show(this) != DialogResult.OK) return;
        var list = new List<ClassSlot>();
        foreach (var (d, time, minutes) in rows)
        {
            string t = time.Text.Trim();
            if (t.Length == 0) continue;
            if (!TryParseTime(t, out var ts))
            {
                Dialogs.Error(this, $"وقت غير صحيح ليوم {DayNames[d]}: «{time.Text}». اكتبه مثل 08:30.");
                return;
            }
            list.Add(new ClassSlot { Day = d, Start = ts.ToString(@"hh\:mm"), Minutes = (int)minutes.Value });
        }
        Checkpoint("جدول المجموعة");
        c.Schedule = MergeScheduleEdits(c.Schedule, list);
        c.UpdatedUtc = DateTime.UtcNow;
        MarkDirty();
        RefreshHome();
    }

    /// <summary>جدول المجموعة بعد «حفظ» نافذة الجدول: edited = ما في خانات الأيام (موعد واحد لكل يوم مكتوب).</summary>
    /// <remarks>
    /// النافذة تعرض أول موعد لكل يوم فقط، فتعديل خانة اليوم (أو مسحها) يخص ذلك الموعد وحده: موعد آخر في اليوم نفسه
    /// (يُضاف من «المجموعات والجدول») يبقى ولا يُمحى بصمت عند «حفظ».
    /// </remarks>
    internal static List<ClassSlot> MergeScheduleEdits(List<ClassSlot> current, List<ClassSlot> edited)
    {
        var shown = new HashSet<ClassSlot>();
        for (int d = 0; d < 7; d++) if (current.FirstOrDefault(x => x.Day == d) is { } first) shown.Add(first);
        var result = edited.ToList();
        result.AddRange(current.Where(s => !shown.Contains(s) && s.Day is >= 0 and <= 6));
        return result.OrderBy(x => x.Day).ThenBy(x => x.StartTime).ToList();
    }

    /// <summary>حصص اليوم (بالترتيب) من جداول المجموعات.</summary>
    internal List<(ClassGroup Class, ClassSlot Slot)> TodaysClasses(DateTime? now = null)
    {
        var day = (int)(now ?? DateTime.Now).DayOfWeek;
        return TeachingView.Classes.SelectMany(c => c.Schedule.Where(s => s.Day == day).Select(s => (c, s)))
            .OrderBy(x => x.s.StartTime).ToList();
    }

    // ---------------- الرئيسية ----------------

    /// <summary>أقرب حصة قادمة بعد اليوم (خلال أسبوع).</summary>
    private (ClassGroup? Class, ClassSlot? Slot, int Day) NextClass(DateTime now)
    {
        for (int d = 1; d <= 7; d++)
        {
            int day = ((int)now.DayOfWeek + d) % 7;
            var hit = TeachingView.Classes.SelectMany(c => c.Schedule.Where(s => s.Day == day).Select(s => (c, s))).OrderBy(x => x.s.StartTime).FirstOrDefault();
            if (hit.c != null) return (hit.c, hit.s, day);
        }
        return (null, null, 0);
    }
}
