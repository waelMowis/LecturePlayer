using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// قوايم الشجرة (كليك يمين، «＋ إضافة»، المساحة الفاضية، Insert) — كلها من مكان واحد وبقاعدة واحدة:
///  • الشجرة: المكتبة ← موضوع ← مصدر ← كورس ← محاضرة ← فيديو. لما تقف على مستوى، أول إضافة هي المستوى اللي تحته على طول.
///  • نفس ترتيب المجموعات في كل قايمة: ▶ تشغيل ← ➕ إضافة ← 🔄 هات الجديد ← ✏ تعديل وشكل ← ↔ نقل وترتيب ← ✔ التقدّم ← 📤 حفظ ومشاركة ← 🗑 حذف (دايمًا الآخر).
///  • «➕ كورس هنا» واحد في كل مكان وجواه كل المصادر (فولدر، يوتيوب، يوديمي، مهارة تك/Moodle، فاضي).
///  • القوايم دي واحدة في الوضع البسيط والمتقدم.
/// </summary>
internal sealed partial class MainForm
{
    // =====================================================================
    //  نقطة الدخول
    // =====================================================================

    private void ShowNodeMenu(TreeNode node, Point location)
    {
        ClearNodeMenu();
        BuildNodeMenu(node.Tag, _nodeMenu.Items);
        _nodeMenu.Show(_tree, location);
    }

    private void ShowEmptyAreaMenu(Point location)
    {
        ClearNodeMenu();
        BuildEmptyAreaMenu(_nodeMenu.Items);
        _nodeMenu.Show(_tree, location);
    }

    /// <summary>Insert: قايمة «إضافة» للحاجة المحددة، جنبها في الشجرة.</summary>
    private void ShowAddMenuAtSelection()
    {
        ClearNodeMenu();
        BuildAddMenu(_tree.SelectedNode?.Tag, _nodeMenu.Items);
        var b = _tree.SelectedNode?.Bounds ?? Rectangle.Empty;
        _nodeMenu.Show(_tree, new Point(Math.Max(0, b.Left), b.Bottom));
    }

    internal void BuildNodeMenu(object? tag, ToolStripItemCollection items)
    {
        switch (tag)
        {
            case TopicDivider d: BuildDividerMenu(d.Topic, items); break;
            case Topic t: BuildTopicMenu(t, items); break;
            case Place p: BuildPlaceMenu(p, items); break;
            case Course c: BuildCourseMenu(c, items); break;
            case LectureGroup g: BuildGroupMenu(g, items); break;
            case VideoItem v: BuildVideoMenu(v, items); break;
        }
    }

    // =====================================================================
    //  حتت مشتركة
    // =====================================================================

    private static ToolStripSeparator Sep() => new();

    /// <summary>الأمر موجود في القايمة أو في أي قايمة فرعية جواها.</summary>
    internal static bool MenuHas(ToolStripItemCollection items, string text) =>
        items.OfType<ToolStripItem>().Any(i => i.Text?.Contains(text) == true ||
            (i is ToolStripDropDownItem dd && MenuHas(dd.DropDownItems, text)));

    /// <summary>«➕ كورس هنا ▸»: كل طرق إضافة كورس، والكورس بيتحط في الموضوع/المصدر ده على طول.</summary>
    private ToolStripMenuItem CourseSourcesMenu(string text, Topic? topic, Place? place)
    {
        var target = new ImportTarget(place != null ? _library.TopicOf(place) : topic, place);
        object? where = (object?)place ?? topic;
        return SubMenuOf(text,
            MenuItem("📁  من مجلد على الجهاز أو Drive…", () =>
            {
                if (!EnsureOwnLibrary()) return;
                string? path = PickFolder(this, "اختر مجلد الدورة (أو المجلد الذي يحتوي على عدة دورات)" + (where != null ? " — سيوضع في " + target.Label : ""));
                if (path != null) ShowAddFolderDialog(path, place == null ? topic : null, place, useSelection: false);
            }, where == null ? "Ctrl+I" : null),
            MenuItem("🔎  بحث في يوتيوب…", () => ShowYtSearch(where), where == null ? "Ctrl+Shift+Y" : null),
            MenuItem("🔗  من يوتيوب (فيديو أو قائمة تشغيل)…", () => AddUrlsDialog(null, where), where == null ? "Ctrl+U" : null),
            Sep(),
            MenuItem("🎓  من يوديمي (بحسابك)…", () => UdemyImport(null, target)),
            MenuItem("🎓  من مهارة تك أو أي موقع Moodle…", () => MoodleImport(target: target)),
            MenuItem("🎓  من منصة الإبداع (كلاسيرا)…", () => ClasseraImport(null, target)),
            Sep(),
            MenuItem("📄  دورة فارغة (تملؤها يدويًا)…", () =>
            {
                if (place != null) AddCourse(placeFor: place);
                else if (topic != null) AddCourse(topicFor: topic);
                else AddCourse(atRoot: true);
            }));
    }

    /// <summary>🔄 تحت موضوع/مصدر: الفولدرات المتابَعة وقوايم يوتيوب المربوطة (لو فيه).</summary>
    private ToolStripMenuItem? RefreshUnderItem(object item)
    {
        int links = LinksFor(item).Count;
        var lists = CoursesUnder(item).SelectMany(c => c.Groups).Where(g => g.IsPlaylist).ToList();
        if (links == 0 && lists.Count == 0) return null;
        string what = links > 0 && lists.Count > 0 ? $"المجلدات وقوائم يوتيوب" : links > 0 ? (links == 1 ? "المجلد" : $"المجلدات ({links})") : $"قوائم يوتيوب ({lists.Count})";
        return MenuItem("🔄  اجلب الجديد من " + what, () =>
        {
            if (links > 0) _ = SyncLinkedFoldersAsync(item, manual: true);
            if (lists.Count > 0) _ = SyncPlaylistsAsync(lists, quiet: false);
        });
    }

    /// <summary>🔄 للكورس: بيعرف مصدره لوحده (يوديمي، مهارة تك/Moodle، فولدر، يوتيوب).</summary>
    private ToolStripMenuItem? CourseRefreshItem(Course c)
    {
        if (c.UdemyId != null) return MenuItem("🔄  اجلب الجديد من يوديمي (والدروس التي أكملتها)", () => UdemyImport(c));
        if (Classera.CourseLectureOf(c.SourceUrl) != null) return MenuItem($"🔄  اجلب الجديد من {Classera.Platform} (وما أكملته: فيديوهات وملفات واختبارات)", () => ClasseraImport(c));
        if (Moodle.ParseCourseUrl(c.SourceUrl) is { } m)
        {
            string site = SiteLabel(MoodleAccountFor(m.Site), m.Site);
            return MenuItem($"🔄  اجلب الجديد من {site} (والأنشطة التي أكملتها)", () => MoodleImport(c));
        }
        return RefreshUnderItem(c);
    }

    private IEnumerable<Course> CoursesUnder(object item) => item switch
    {
        Topic t => _library.CoursesOf(t),
        Place p => _library.AllCoursesUnder(p),
        Course c => new[] { c },
        _ => Enumerable.Empty<Course>()
    };

    private void SortCoursesByName(IEnumerable<Course> scope, string label)
    {
        Checkpoint(label);
        var mine = scope.OrderBy(c => c.Name, NaturalComparer.Instance).ToList();
        var slots = _library.Courses.Select((c, i) => (c, i)).Where(x => mine.Contains(x.c)).Select(x => x.i).ToList();
        for (int k = 0; k < slots.Count; k++) _library.Courses[slots[k]] = mine[k];
        MarkDirty();
        RebuildTree();
    }

    private static ToolStripMenuItem WithText(ToolStripMenuItem item, string text) { item.Text = text; return item; }

    private ToolStripMenuItem MoveUpDown(string? extraTitle = null) => SubMenuOf("↕  ترتيب",
        MenuItem("تحريك لأعلى", () => MoveSelected(-1), "Alt+↑"),
        MenuItem("تحريك لأسفل", () => MoveSelected(+1), "Alt+↓"));

    private void SelectThen(object item, Action action)
    {
        if (NodeOf(item) is { } n) _tree.SelectedNode = n;
        action();
    }

    // =====================================================================
    //  موضوع
    // =====================================================================

    private void BuildTopicMenu(Topic t, ToolStripItemCollection items)
    {
        items.Add(MenuItem("▶  تابع الموضوع (آخر دورة كنت فيها)", () => PlayTopic(t)));
        items.Add(Sep());
        // ➕ اللي تحت الموضوع على طول: مصدر، وبعده كورس
        items.Add(MenuItem("➕  مصدر جديد هنا (منصة، أكاديمية، قناة…)…", () => AddPlace(t)));
        items.Add(CourseSourcesMenu("➕  دورة هنا", t, null));
        items.Add(MenuItem("➕  موضوع جديد بعده…", () => SelectThen(t, () => AddTopic())));
        if (RefreshUnderItem(t) is { } r) items.Add(r);
        items.Add(Sep());
        items.Add(MenuItem("✏  إعادة تسمية…", RenameSelected, "F2"));
        items.Add(AppearanceMenuItem(t));
        if (!t.SeparatorBefore)
            items.Add(MenuItem("➖  فاصل فوقه (بعنوان أو خط)…", () => EditTopicSeparator(t)));
        else
            items.Add(SubMenuOf("➖  الفاصل الذي فوقه",
                MenuItem("✏  تعديل…", () => EditTopicSeparator(t)),
                MenuItem("✕  أزل الفاصل", () => RemoveTopicSeparator(t))));
        items.Add(Sep());
        items.Add(SubMenuOf("↕  ترتيب وعرض",
            MenuItem("تحريك لأعلى", () => MoveSelected(-1), "Alt+↑"),
            MenuItem("تحريك لأسفل", () => MoveSelected(+1), "Alt+↓"),
            Sep(),
            MenuItem("ترتيب الدورات بالاسم", () => SortCoursesByName(_library.DirectCoursesOf(t), "ترتيب الدورات")),
            Sep(),
            FoldMenu(t)));
        items.Add(SubMenuOf("✔  التقدّم",
            MenuItem("وسم كل فيديوهات الموضوع كمُشاهَدة", ToggleWatchedSelected, "W"),
            MenuItem("↺  تصفير التقدّم في الموضوع كله…", () => ResetWatched(_library.CoursesOf(t).SelectMany(c => c.AllVideos), $"موضوع «{t.Name}»"))));
        items.Add(MenuItem("📅  افتح «خطتي» لإضافة دورات الموضوع إلى التقويم", () => ShowPlan()));
        items.Add(ExportMenuItem(t));
        items.Add(MenuItem("ℹ  الخصائص (المدة والتقدّم والملفات)…", () => ShowProperties(t), "Alt+Enter"));
        items.Add(Sep());
        items.Add(MenuItem("🗑  حذف الموضوع… (وحده أو بكل ما فيه)", DeleteSelected, "Delete"));
    }

    private void BuildDividerMenu(Topic t, ToolStripItemCollection items)
    {
        items.Add(MenuItem("✏  تعديل عنوان الفاصل…", () => EditTopicSeparator(t), "F2"));
        items.Add(MenuItem("➖  اجعله خطًا بلا عنوان", () => SetTopicSeparator(t, "")));
        items.Add(Sep());
        items.Add(MenuItem("🗑  أزل الفاصل", () => RemoveTopicSeparator(t), "Delete"));
    }

    // =====================================================================
    //  مصدر
    // =====================================================================

    private void BuildPlaceMenu(Place p, ToolStripItemCollection items)
    {
        bool top = _library.ParentOf(p) == null;
        items.Add(MenuItem("▶  تابع آخر دورة في هذا المصدر", () => PlayPlace(p)));
        items.Add(Sep());
        if (top) items.Add(MenuItem("➕  مصدر فرعي هنا (مدرّس، قناة…)…", () => AddPlace(null, parent: p)));
        items.Add(CourseSourcesMenu("➕  دورة هنا", null, p));
        items.Add(MenuItem("➕  مصدر جديد بعده…", () => AddPlace(_library.TopicOf(p), parent: _library.ParentOf(p))));
        if (RefreshUnderItem(p) is { } r) items.Add(r);
        items.Add(Sep());
        items.Add(MenuItem("✏  إعادة تسمية…", RenameSelected, "F2"));
        items.Add(AppearanceMenuItem(p));
        items.Add(Sep());
        items.Add(WithText(MovePlaceToTopicMenu(p), "↔  انقل إلى…"));
        items.Add(SubMenuOf("↕  ترتيب وعرض",
            MenuItem("تحريك لأعلى", () => MoveSelected(-1), "Alt+↑"),
            MenuItem("تحريك لأسفل", () => MoveSelected(+1), "Alt+↓"),
            Sep(),
            MenuItem("ترتيب الدورات بالاسم", () => SortCoursesByName(_library.CoursesInPlace(p), "ترتيب الدورات")),
            Sep(),
            FoldMenu(p)));
        items.Add(SubMenuOf("✔  التقدّم",
            MenuItem("وسم كل فيديوهات المصدر كمُشاهَدة", ToggleWatchedSelected, "W"),
            MenuItem("↺  تصفير التقدّم في المصدر كله…", () => ResetWatched(_library.AllCoursesUnder(p).SelectMany(c => c.AllVideos), $"«{p.Name}»"))));
        items.Add(ExportMenuItem(p));
        items.Add(MenuItem("ℹ  الخصائص (المدة والتقدّم والملفات)…", () => ShowProperties(p), "Alt+Enter"));
        items.Add(Sep());
        items.Add(MenuItem("🗑  حذف المصدر… (وحده أو بكل ما فيه)", DeleteSelected, "Delete"));
    }

    // =====================================================================
    //  كورس
    // =====================================================================

    private void BuildCourseMenu(Course c, ToolStripItemCollection items)
    {
        var link = _library.LinkOf(c);
        items.Add(MenuItem("▶  تشغيل / متابعة الدورة", () => PlayCourse(c)));
        if (CourseNotebookOpenItem(c) is { } cno) items.Add(cno);
        items.Add(Sep());
        items.Add(MenuItem("➕  محاضرة جديدة فارغة…", () => AddGroup(course: c)));
        items.Add(SubMenuOf("➕  إضافة إلى الدورة",
            MenuItem("📁  مجلد محاضرات من الجهاز…", () => ImportIntoCourseDialog(c)),
            MenuItem("🔎  ابحث في يوتيوب وأضف هنا…", () => ShowYtSearch(c)),
            MenuItem("🔗  فيديوهات أو قائمة من يوتيوب…", () => AddUrlsDialog(null, c))));
        if (CourseNotebookAddItem(c) is { } cna) items.Add(cna);
        items.Add(MenuItem("➕  دورة جديدة بعدها…", () => AddCourse(after: c)));
        if (CourseRefreshItem(c) is { } r) items.Add(r);
        if (DriveLinkItem(c.AllVideos, c, null) is { } dl) items.Add(dl);
        items.Add(Sep());
        items.Add(MenuItem("✏  إعادة تسمية…", RenameSelected, "F2"));
        items.Add(AppearanceMenuItem(c));
        items.Add(MenuItem("📋  بيانات الدورة (الحالة، الموعد، الوسوم)…", () => EditCourseInfo(c), "F4"));
        if (CourseNotebookLinkMenu(c) is { } cnl) items.Add(cnl);
        items.Add(Sep());
        items.Add(WithText(MoveCourseMenu(c), "↔  انقل إلى…"));
        items.Add(SubMenuOf("↕  ترتيب وعرض",
            MenuItem("تحريك لأعلى", () => MoveSelected(-1), "Alt+↑"),
            MenuItem("تحريك لأسفل", () => MoveSelected(+1), "Alt+↓"),
            Sep(),
            MenuItem("ترتيب المحاضرات بالاسم", () => SortGroups(c)),
            Sep(),
            FoldMenu(c)));
        items.Add(SubMenuOf("✔  التقدّم",
            MenuItem(c.IsCompleted ? "إلغاء علامة المشاهدة للدورة كلها" : "وسم الدورة كلها كمُشاهَدة", ToggleWatchedSelected, "W"),
            MenuItem("↺  تصفير التقدّم في الدورة…", () => ResetWatched(c.AllVideos, $"دورة «{c.Name}»"))));
        items.Add(SubMenuOf("📅  خطتي",
            MenuItem("📅  وزّع الدورة على التقويم…", () => DistributeCourseOnCalendar(c)),
            MenuItem("🗂  افتح «خطتي»", () => ShowPlan())));
        var share = new List<ToolStripItem>
        {
            ExportMenuItem(c),
            MenuItem("📝  حفظ ملاحظات الدورة في ملف…", () => ExportNotesDialog(c), "Ctrl+E")
        };
        if (c.AllVideos.Any(v => v.IsDownloadable))
            share.Add(MenuItem("⬇  تنزيل الدورة كلها (فيديو أو MP3)…", () => DownloadCourse(c)));
        if (BackToOnlineItem(c.AllVideos, $"الدورة «{c.Name}»") is { } bo) share.Add(bo);
        if (SignedIn && c.AllVideos.Any(v => !v.IsOnline))
            share.Add(MenuItem("☁  ارفع الدورة إلى حسابي (لتعمل على أجهزتك الأخرى)…", () => _ = UploadCourseToAccountAsync(c)));
        items.Add(SubMenuOf("📤  حفظ ومشاركة", share.ToArray()));
        // المصدر: الفولدر على الجهاز أو صفحة الكورس على المنصة
        var source = new List<ToolStripItem>();
        if (link != null)
        {
            source.Add(MenuItem("📂  فتح المجلد", () => OpenFolder(c.SourceFolder ?? link.Path)));
            source.Add(MenuItem("أوقف متابعة المجلد (تبقى الدورة)", () => StopFollowing(link)));
        }
        if (c.SourceUrl != null && MediaFiles.IsUrl(c.SourceUrl))
            source.Add(MenuItem("🌐  فتح صفحة الدورة في المتصفح", () => OpenInBrowser(c.SourceUrl)));
        if (source.Count > 0) items.Add(SubMenuOf("📂  المصدر", source.ToArray()));
        items.Add(MenuItem("ℹ  الخصائص (المدة والتقدّم والملفات)…", () => ShowProperties(c), "Alt+Enter"));
        items.Add(Sep());
        items.Add(MenuItem("🗑  حذف الدورة من المكتبة", DeleteSelected, "Delete"));
    }

    // =====================================================================
    //  محاضرة
    // =====================================================================

    private void BuildGroupMenu(LectureGroup g, ToolStripItemCollection items)
    {
        var course = _library.FindCourseOf(g);
        bool platform = g.IsUdemySection || g.IsMoodleSection || g.IsLegacyPageSection || g.IsClasseraSection;
        items.Add(MenuItem("▶  تشغيل المحاضرة", () => PlayGroup(g)));
        items.Add(MenuItem("⏮  تشغيل من أول فيديو", () => { if (g.Videos.Count > 0) PlayVideo(g, g.Videos[0], 0); }));
        if (g.Attachments.Count > 0) items.Add(AttachmentsMenu(g));
        if (BoardOf(g) != null) items.Add(MenuItem("▶  سبورة المحاضرة (ما رسمته أثناء المذاكرة)", () => OpenLectureBoard(g)));
        if (DiagramOf(g) != null) items.Add(MenuItem("◆  مخطط المحاضرة", () => OpenLectureDiagram(g)));
        if (LectureNotebookOpenItem(g) is { } lno) items.Add(lno);
        items.Add(Sep());
        items.Add(MenuItem("➕  فيديوهات من الجهاز…", () => AddVideosDialog(g)));
        items.Add(MenuItem("➕  فيديوهات من يوتيوب…", () => AddUrlsDialog(null, g)));
        items.Add(MenuItem("➕  فيديوهات من بحث يوتيوب…", () => ShowYtSearch(g)));
        items.Add(MenuItem("➕  مرفقات (PDF، شرائح، كود)…", () => AddAttachmentFiles(g)));
        items.Add(MenuItem("➕  محاضرة جديدة بعدها…", () => AddGroup(after: g)));
        if (BoardOf(g) == null) items.Add(MenuItem("➕  سبورة لهذه المحاضرة (اشرح/لخّص بالرسم)…", () => OpenLectureBoard(g)));
        if (DiagramOf(g) == null) items.Add(MenuItem("➕  مخطط لهذه المحاضرة (انسيابي، خريطة ذهنية…)…", () => OpenLectureDiagram(g)));
        if (LectureNotebookAddItem(g) is { } lna) items.Add(lna);
        if (_dgOpen && _dgBook is { } odb && odb.LectureId != g.Id) items.Add(MenuItem($"🔗  اربط المخطط المفتوح «{DgShort(odb.Title, 30)}» بهذه المحاضرة", () => LinkDiagram(odb, g)));
        if (g.IsPlaylist) items.Add(MenuItem("🔄  اجلب الجديد من يوتيوب", () => _ = SyncPlaylistsAsync(new[] { g }, quiet: false)));
        if (DriveLinkItem(g.Videos, null, g) is { } gdl) items.Add(gdl);
        if (BackToOnlineItem(g.Videos, $"«{g.Name}»") is { } gbo) items.Add(gbo);
        items.Add(Sep());
        items.Add(MenuItem("✏  إعادة تسمية…", RenameSelected, "F2"));
        if (!platform)
        {
            if (g.SourceUrl != null)
                items.Add(MenuItem("🔗  فك الربط بقائمة يوتيوب", () => { Checkpoint("فك الربط"); g.SourceUrl = null; g.InfoUpdatedUtc = DateTime.UtcNow; MarkDirty(); RefreshGroup(g); }));
            else items.Add(MenuItem("🔗  ربط بقائمة تشغيل يوتيوب (ليُضاف الجديد)…", () => LinkPlaylist(g)));
        }
        items.Add(Sep());

        var moveTo = SubMenuOf("↔  نقل إلى دورة أخرى");
        foreach (var target in _library.Courses.Where(x => x != course))
        {
            var t = target;
            moveTo.DropDownItems.Add(MenuItem(t.Name, () => MoveGroupToCourse(g, t)));
        }
        if (moveTo.DropDownItems.Count > 0) moveTo.DropDownItems.Add(Sep());
        moveTo.DropDownItems.Add(MenuItem("دورة جديدة…", () =>
        {
            var nc = AddCourse(after: course);
            if (nc != null) MoveGroupToCourse(g, nc);
        }));
        items.Add(moveTo);
        items.Add(SubMenuOf("↕  ترتيب",
            MenuItem("تحريك لأعلى", () => MoveSelected(-1), "Alt+↑"),
            MenuItem("تحريك لأسفل", () => MoveSelected(+1), "Alt+↓"),
            Sep(),
            MenuItem("ترتيب الفيديوهات بالاسم", () => SortGroupVideos(g)),
            MenuItem("تقسيم تلقائي (عند Part 01)…", () => AutoSplitDialog(g))));
        var progress = new List<ToolStripItem>
        {
            MenuItem(g.IsCompleted ? "إلغاء علامة المشاهدة للكل" : "وسم الكل كمُشاهَد", ToggleWatchedSelected, "W"),
            MenuItem("↺  تصفير التقدّم في المحاضرة…", () => ResetWatched(g.Videos, $"محاضرة «{g.Name}»"))
        };
        if (g.NewCount > 0) progress.Insert(0, MenuItem($"أزل علامة «جديد» ({g.NewCount})", () => ClearNew(g)));
        items.Add(SubMenuOf("✔  التقدّم", progress.ToArray()));
        items.Add(MenuItem("📅  أضفها إلى التقويم…", () => AddLectureToCalendar(g)));
        if (g.Videos.Any(x => x.IsDownloadable))
            items.Add(MenuItem("⬇  تنزيل فيديوهات يوتيوب (فيديو أو MP3)…", () => DownloadFromLibrary(g.Videos, g.Name)));
        items.Add(MenuItem("ℹ  الخصائص (المدة والتقدّم والملفات)…", () => ShowProperties(g), "Alt+Enter"));
        items.Add(Sep());
        items.Add(MenuItem("🗑  حذف المحاضرة من المكتبة", DeleteSelected, "Delete"));
    }

    // =====================================================================
    //  فيديو
    // =====================================================================

    private void BuildVideoMenu(VideoItem v, ToolStripItemCollection items)
    {
        var owner = _library.FindGroupOf(v);
        var node = NodeOf(v);
        if (IsAvailable(v))
        {
            items.Add(MenuItem("▶  تشغيل", () => { if (node != null) PlayNode(node, fromStart: false); }, "Enter"));
            if (v.LastPositionMs > 0) items.Add(MenuItem("⏮  تشغيل من البداية", () => { if (node != null) PlayNode(node, fromStart: true); }));
        }
        else items.Add(MenuItem("⚠  الملف غير موجود — حدّد مكانه الجديد…", () => RelocateMissing(v)));
        if (DriveVideoItem(v) is { } dv) items.Add(dv);
        items.Add(MenuItem(v.Watched ? "✔  وسم كغير مُشاهَد" : "✔  وسم كمُشاهَد", () => SetWatched(v, !v.Watched), "W"));
        if (v.Watched || v.LastPositionMs > 0)
            items.Add(MenuItem("↺  تصفير التقدّم (يبدأ من البداية)", () => ResetWatched(new[] { v }, $"«{v.Title}»")));
        items.Add(Sep());
        items.Add(MenuItem("✏  إعادة تسمية…", RenameSelected, "F2"));
        items.Add(MenuItem("✂  ابدأ محاضرة جديدة من هنا…", () => SplitFromHere(v)));
        items.Add(Sep());
        items.Add(WithText(BuildMoveVideoMenu(v, owner), "↔  نقل إلى محاضرة"));
        items.Add(MoveUpDown());
        var file = new List<ToolStripItem>();
        if (v.IsOnline)
        {
            if (IsDownloaded(v)) file.Add(MenuItem("🌐  ارجع للإنترنت (النسخة المنزّلة)…", () => RemoveOfflineCopies(new[] { v }, v.Title, askKeep: true)));
            else if (v.IsDownloadable) file.Add(MenuItem("⬇  تنزيل (فيديو أو MP3)…", () => DownloadFromLibrary(new[] { v }, v.Title)));
            file.Add(MenuItem("🌐  فتح في المتصفح", () => OpenInBrowser(v.Path)));
            file.Add(MenuItem("📋  نسخ الرابط", () => { try { Clipboard.SetText(v.Path); } catch { } }));
        }
        else if (FileCache.Exists(v.LocalPath)) file.Add(MenuItem("📂  فتح مكان الملف", () => OpenInExplorer(v.LocalPath)));
        if (file.Count > 0) items.Add(SubMenuOf(v.IsOnline ? "🌐  الرابط والتنزيل" : "📂  الملف", file.ToArray()));
        items.Add(MenuItem("ℹ  الخصائص (المدة والتقدّم والملفات)…", () => ShowProperties(v), "Alt+Enter"));
        items.Add(Sep());
        items.Add(MenuItem("🗑  إزالة من المكتبة", DeleteSelected, "Delete"));
    }

    // =====================================================================
    //  المساحة الفاضية + «＋ إضافة»
    // =====================================================================

    private void BuildEmptyAreaMenu(ToolStripItemCollection items)
    {
        items.Add(MenuItem("➕  موضوع جديد…", () => { _tree.SelectedNode = null; AddTopic(); }, "Ctrl+Shift+N"));
        items.Add(CourseSourcesMenu("➕  دورة (بلا موضوع)", null, null));
        items.Add(Sep());
        var sepAll = MenuItem("➖  فواصل بين كل الموضوعات", ToggleAllTopicSeparators);
        sepAll.Checked = _settings.TopicSeparators;
        items.Add(sepAll);
        items.Add(MenuItem("⊞  فتح الكل", () => SetAllExpanded(true), "Ctrl+Shift+]"));
        items.Add(MenuItem("⊟  إغلاق الكل", () => SetAllExpanded(false), "Ctrl+Shift+["));
    }

    /// <summary>
    /// «＋ إضافة» (وInsert): أول حاجة دايمًا «موضوع جديد»، وبعدها المستويات اللي تحت الحاجة المحددة بالترتيب —
    /// موضوع ← مصدر ← كورس ← محاضرة ← فيديوهات.
    /// </summary>
    internal void BuildAddMenu(object? selection, ToolStripItemCollection items, bool boards = true)
    {
        // السياق: الموضوع والمصدر والكورس والمحاضرة اللي إنت جواهم
        var group = selection switch { LectureGroup g => g, VideoItem v => _library.FindGroupOf(v), _ => null };
        var course = selection switch { Course c => c, _ when group != null => _library.FindCourseOf(group), _ => null };
        var place = selection switch { Place p => p, _ when course != null => _library.PlaceOf(course), _ => null };
        var topic = selection switch
        {
            TopicDivider d => d.Topic,
            Topic t => t,
            _ when place != null => _library.TopicOf(place),
            _ when course != null => _library.TopicOf(course),
            _ => null
        };

        items.Add(MenuItem("➕  موضوع جديد…", () => { if (topic != null) SelectThen(topic, () => AddTopic()); else AddTopic(); }, "Ctrl+Shift+N"));
        if (topic == null)
        {
            items.Add(CourseSourcesMenu("➕  دورة (بلا موضوع)", null, null));
            AddShelfItems(items, boards);
            return;
        }
        items.Add(Sep());
        items.Add(MenuItem($"➕  مصدر جديد في «{topic.Name}»…", () => AddPlace(topic)));
        if (place != null && _library.ParentOf(place) == null)
            items.Add(MenuItem($"➕  مصدر فرعي في «{place.Name}»…", () => AddPlace(null, parent: place)));
        items.Add(place != null
            ? CourseSourcesMenu($"➕  دورة في «{place.Name}»", null, place)
            : CourseSourcesMenu($"➕  دورة في «{topic.Name}»", topic, null));
        if (course != null)
        {
            items.Add(Sep());
            items.Add(MenuItem($"➕  محاضرة في «{course.Name}»…", () => AddGroup(after: group, course: course)));
            items.Add(MenuItem($"➕  مجلد محاضرات في «{course.Name}»…", () => ImportIntoCourseDialog(course)));
        }
        if (group != null)
        {
            items.Add(Sep());
            items.Add(MenuItem($"➕  فيديوهات من الجهاز في «{group.Name}»…", () => AddVideosDialog(group)));
            items.Add(MenuItem($"➕  فيديوهات من يوتيوب في «{group.Name}»…", () => AddUrlsDialog(null, group)));
            items.Add(MenuItem($"➕  مرفقات في «{group.Name}»…", () => AddAttachmentFiles(group)));
        }
        AddShelfItems(items, boards);
    }

    /// <summary>كتاب واحد أو عرض أو سبورة من أي مكان (مش لازم فولدر كامل) — بيروحوا لرف الكتب.</summary>
    private void AddShelfItems(ToolStripItemCollection items, bool boards = true)
    {
        items.Add(Sep());
        items.Add(MenuItem("➕  كتاب (PDF / EPUB) — ملف واحد أو أكثر…", () => AddBooksDialog(SelectedShelfContext())));
        items.Add(MenuItem("➕  عرض PowerPoint…", () => AddPresentationsDialog(SelectedShelfContext()), "Ctrl+Shift+P"));
        if (boards) items.Add(MenuItem("➕  سبورة جديدة…", () => NewBoardDialog(SelectedGroup())));
    }
}
