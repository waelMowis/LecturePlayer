using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// تبويب «الحصص» في لوحة المكتبة (بجانب «الدورات» و«الكتب»): كل الحصص في مكان واحد —
/// المجموعة ← الحصة ← كل محتواها من كل الأنواع (السبورات والدفتر والعروض والكتب بمواضعها، والفيديوهات والروابط والتسجيلات)،
/// ثم الحصص بلا مجموعة، ثم جلسات المذاكرة. النقر المزدوج يفتح الحصة أو الملف داخلها.
/// </summary>
internal sealed partial class MainForm
{
    private readonly Card _lessonsCard = new();
    private readonly LectureTreeView _lessonsTree = new();
    private readonly Label _lessonsEmpty = new();
    private bool _lessonsMode;
    private PillButton? _segLessons;
    private readonly HashSet<string> _lessonsExpanded = new();

    /// <summary>ملف داخل حصة في تبويب «الحصص» (كتاب أو سبورة أو دفتر أو عرض، أو فيديو أو رابط أو تسجيل).</summary>
    internal sealed record SessionItem(StudySession Session, Book? Book, VideoItem? Video, WorkTab? Tab, bool Recording);

    /// <summary>عنوان فرع في التبويب: الحصص بلا مجموعة، أو جلسات المذاكرة، أو مكتبة الحصص، أو حصص فتحتها.</summary>
    internal sealed record LessonsBranch(string Name, bool Sessions);

    /// <summary>حصة في «مكتبة الحصص» وأنت في مكتبة أخرى: تُفتح داخل مكتبة الحصص.</summary>
    internal sealed record TeachingLesson(StudySession Session);

    private void BuildLessonsPanel()
    {
        _lessonsCard.Dock = DockStyle.Fill;
        _lessonsCard.Visible = false;

        var titleRow = new Panel { Dock = DockStyle.Top, Height = LogicalToDeviceUnits(35), BackColor = Theme.Panel, Padding = new Padding(8, 6, 14, 4) };
        titleRow.Controls.Add(new Label
        {
            Dock = DockStyle.Fill, Text = "الحصص", ForeColor = Theme.Text, RightToLeft = RightToLeft.Yes,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight
        });
        var addMenu = new ContextMenuStrip { Renderer = new DarkRenderer(), RightToLeft = RightToLeft.Yes, ShowImageMargin = false };
        addMenu.Opening += (_, e) =>
        {
            foreach (var old in addMenu.Items.Cast<ToolStripItem>().ToList()) old.Dispose();
            addMenu.Items.Clear();
            addMenu.Items.AddRange(LessonsMenuItems().ToArray());
            e.Cancel = false;
        };
        addMenu.Items.Add(new ToolStripMenuItem("…"));
        var addButton = new PillButton("＋  حصة", PillStyle.Ghost) { Dock = DockStyle.Left, Width = LogicalToDeviceUnits(82), Margin = Padding.Empty, TabStop = false };
        addButton.Click += (_, _) => addMenu.Show(addButton, new Point(0, addButton.Height + 2));
        _toolTip.SetToolTip(addButton, "شرح حصة جديدة، أو حصة من ملف أرسله معلمك، أو مجموعة جديدة");
        titleRow.Controls.Add(addButton);

        _lessonsEmpty.Dock = DockStyle.Fill;
        _lessonsEmpty.Visible = false;
        _lessonsEmpty.ForeColor = Theme.Muted;
        _lessonsEmpty.BackColor = Theme.Panel;
        _lessonsEmpty.TextAlign = ContentAlignment.MiddleCenter;
        _lessonsEmpty.RightToLeft = RightToLeft.Yes;
        _lessonsEmpty.Cursor = Cursors.Hand;
        _lessonsEmpty.Text = "لا توجد حصص بعد\n\nاضغط هنا لشرح حصة جديدة،\nأو لفتح حصة من ملف أرسله معلمك";
        _lessonsEmpty.Click += (_, _) => addMenu.Show(_lessonsEmpty, new Point(_lessonsEmpty.Width / 2, _lessonsEmpty.Height / 2));

        _lessonsTree.Dock = DockStyle.Fill;
        _lessonsTree.BorderStyle = BorderStyle.None;
        _lessonsTree.BackColor = Theme.Panel;
        _lessonsTree.ForeColor = Theme.Text;
        _lessonsTree.Font = _boldNodeFont;
        _lessonsTree.FullRowSelect = true;
        _lessonsTree.HideSelection = false;
        _lessonsTree.ShowLines = false;
        _lessonsTree.ShowRootLines = true;
        _lessonsTree.ShowPlusMinus = true;
        _lessonsTree.ShowNodeToolTips = true;
        _lessonsTree.Indent = LogicalToDeviceUnits(18);
        _lessonsTree.ItemHeight = LogicalToDeviceUnits(26);
        _lessonsTree.ImageList = Theme.CreateTreeIcons(LogicalToDeviceUnits(16));
        _lessonsTree.HandleCreated += (_, _) => NativeMethods.UseDarkExplorerTheme(_lessonsTree);
        var menu = new ContextMenuStrip { Renderer = new DarkRenderer(), RightToLeft = RightToLeft.Yes, ShowImageMargin = false };
        void ShowMenu(object? tag, Point at)
        {
            foreach (var old in menu.Items.Cast<ToolStripItem>().ToList()) old.Dispose();
            menu.Items.Clear();
            BuildLessonsNodeMenu(tag, menu.Items);
            if (menu.Items.Count > 0) menu.Show(_lessonsTree, at);
        }
        _lessonsTree.NodeMouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Right) return;
            _lessonsTree.SelectedNode = e.Node;
            ShowMenu(e.Node.Tag, e.Location);
        };
        _lessonsTree.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Right && _lessonsTree.GetNodeAt(e.Location) == null) ShowMenu(null, e.Location);
        };
        _lessonsTree.NodeMouseDoubleClick += (_, e) => { if (e.Button == MouseButtons.Left) OpenLessonsNode(e.Node); };
        _lessonsTree.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && _lessonsTree.SelectedNode is { } n) { OpenLessonsNode(n); e.Handled = true; }
        };
        _lessonsTree.AfterExpand += (_, e) => { if (LessonsNodeKey(e.Node!.Tag) is { } k) _lessonsExpanded.Add(k); };
        _lessonsTree.AfterCollapse += (_, e) => { if (LessonsNodeKey(e.Node!.Tag) is { } k) _lessonsExpanded.Remove(k); };

        _lessonsCard.Controls.Add(_lessonsTree);
        _lessonsCard.Controls.Add(_lessonsEmpty);
        _lessonsCard.Controls.Add(titleRow);
        _sidePanel.Controls.Add(_lessonsCard);
    }

    /// <summary>كتاب في رف «حصصي» (أو تحته): لا يظهر في «الكتب» — مكانه تبويب «الحصص».</summary>
    internal bool IsLessonBook(Book b)
    {
        for (var s = _library.ShelfOf(b); s != null; s = _library.ParentOf(s))
            if (s.Kind == LessonsShelfKind) return true;
        return false;
    }

    /// <summary>دورة «حصصي» (محاضرة لكل حصة بفيديوهاتها وروابطها وتسجيلاتها): لا تظهر في «الدورات» — مكانها تبويب «الحصص».</summary>
    internal bool IsLessonCourse(Course c) =>
        c.Name == LessonsName && c.Groups.Count > 0 && c.Groups.All(g => _library.Sessions.Any(s => s.GroupId == g.Id));

    /// <summary>يحدد الملف في تبويب «الحصص» (داخل حصته).</summary>
    private void SelectInLessons(object item)
    {
        IEnumerable<TreeNode> All(TreeNodeCollection c) => c.Cast<TreeNode>().SelectMany(x => All(x.Nodes).Prepend(x));
        var n = All(_lessonsTree.Nodes).FirstOrDefault(x => x.Tag is SessionItem e && (e.Book == item || e.Video == item));
        if (n == null) return;
        _lessonsTree.SelectedNode = n;
        n.EnsureVisible();
    }

    /// <summary>«انقله إلى الكتب»: كتاب أُضيف للحصة من ملف يصير في رف من رفوفك (ويبقى في الحصة).</summary>
    private ToolStripMenuItem MoveToBooksMenu(Book b)
    {
        var list = new List<ToolStripItem> { MenuItem("خارج الرفوف", () => { MoveToShelf(b, null); ShowMovedBook(b); }) };
        foreach (var sh in _library.Shelves)
        {
            bool lessons = false;
            for (var x = sh; x != null; x = _library.ParentOf(x)) if (x.Kind == LessonsShelfKind) { lessons = true; break; }
            if (lessons) continue;
            var path = new List<string> { sh.Name };
            for (var p = _library.ParentOf(sh); p != null && path.Count < 6; p = _library.ParentOf(p)) path.Insert(0, p.Name);
            var target = sh;
            list.Add(MenuItem(string.Join(" › ", path), () => { MoveToShelf(b, target); ShowMovedBook(b); }));
        }
        return SubMenuOf("📚  انقله إلى «الكتب»", list.ToArray());
    }

    private void ShowMovedBook(Book b)
    {
        ShowStatus($"📚 «{b.Title}» في «الكتب» الآن — ويبقى في الحصة", 5);
        RefreshLessonsView();
    }

    private static string? LessonsNodeKey(object? tag) => tag switch
    {
        ClassGroup c => "c:" + c.Id,
        StudySession s => "s:" + s.Id,
        LessonsBranch b => "b:" + b.Name,
        _ => null
    };

    /// <summary>يعرض تبويب «الحصص» في لوحة المكتبة.</summary>
    internal void ShowLessonsView()
    {
        _shelfMode = false;
        _lessonsMode = true;
        _settings.SideView = "lessons";
        _shelfCard.Visible = false;
        _treeCard.Visible = false;
        _notesPanel.Visible = false;
        _notesSplitter.Visible = false;
        _lessonsCard.Visible = true;
        _lessonsCard.BringToFront();
        RebuildLessonsTree();
        UpdateActivityIndicators();
    }

    /// <summary>بعد أي تغيير في الحصص أو التبويبات: يُعاد بناء التبويب إن كان معروضًا.</summary>
    private string? _lessonsSignature;

    /// <summary>
    /// بعد أي تغيير: لو تغيّر شكل الشجرة (حصة أو ملف أُضيف أو حُذف، أو اسم، أو الحصة المفتوحة) تُبنى مرة واحدة،
    /// وإلا تُحدَّث المواضع (الصفحة والوقت) في مكانها من غير إعادة بناء — فلا وميض مع التنقل بين التبويبات.
    /// </summary>
    private void RefreshLessonsView()
    {
        using var __perf = Data.Perf.Step("lessons view");
        if (!_lessonsMode || _lessonsTree.IsDisposed) return;
        if (_uiBatch > 0) { _pendingLessons = true; return; }
        if (LessonsSignature() == _lessonsSignature) UpdateLessonsInPlace();
        else RebuildLessonsTree();
    }

    /// <summary>شكل الشجرة: المكتبة والحصة المفتوحة والمجموعات والحصص وملفات كل حصة (بلا المواضع).</summary>
    private string LessonsSignature()
    {
        var sb = new System.Text.StringBuilder(_libraryPath).Append('|').Append(_sessionId);
        foreach (var c in _library.Classes) sb.Append("|c").Append(c.Id).Append(c.Name);
        if (!IsTeachingLibrary && !IsLessonLibrary)
        {
            var T = TeachingView;
            sb.Append("|T").Append(_teachCacheStamp.Ticks);
            foreach (var c in T.Classes) sb.Append("|tc").Append(c.Id).Append(c.Name);
            foreach (var x in T.Sessions) sb.Append("|ts").Append(x.Id).Append(x.Name).Append(x.Done ? '1' : '0');
        }
        if (!IsLessonLibrary) foreach (var r in ReceivedLessons(40)) sb.Append("|r").Append(r.Path).Append(r.Name).Append(r.Class);
        foreach (var s in _library.Sessions)
        {
            sb.Append("|s").Append(s.Id).Append(s.Name).Append(s.Done ? '1' : '0').Append(s.ClassId);
            foreach (var e in SessionItems(s)) sb.Append(',').Append(e.Book?.Id ?? e.Video?.Path).Append(e.Book?.Title ?? e.Video?.Title);
        }
        return sb.ToString();
    }

    /// <summary>المواضع فقط (الصفحة والوقت والمشاهدة) — نفس العُقد بلا إعادة بناء.</summary>
    private void UpdateLessonsInPlace()
    {
        void Walk(TreeNodeCollection nodes)
        {
            foreach (TreeNode n in nodes)
            {
                if (n.Tag is StudySession s)
                {
                    var fresh = SessionItems(s);
                    for (int i = 0; i < n.Nodes.Count && i < fresh.Count; i++)
                    {
                        n.Nodes[i].Tag = fresh[i];
                        UpdateLessonEntryNode(n.Nodes[i], fresh[i]);
                    }
                }
                else if (n.Nodes.Count > 0) Walk(n.Nodes);
            }
        }
        Walk(_lessonsTree.Nodes);
    }

    private string LessonImageKey(string glyph, Color color, bool done)
    {
        string key = $"l|{glyph}|{IconGlyphs.ToHex(color)}|{(done ? 1 : 0)}";
        var il = _lessonsTree.ImageList;
        if (il != null && !il.Images.ContainsKey(key)) il.Images.Add(key, Theme.NodeIcon(il.ImageSize.Width, "book", glyph, color, done));
        return key;
    }

    /// <summary>محتوى الحصة أو الجلسة بالترتيب: الملفات (بمواضعها) ثم الفيديوهات والروابط والتسجيلات.</summary>
    internal List<SessionItem> SessionItems(StudySession s)
    {
        var list = new List<SessionItem>();
        var live = ActiveSession == s && _sessionId == s.Id ? _tabs : s.Tabs;
        WorkTab? Pos(WorkTab t) => live.FirstOrDefault(x => x.SameItem(t)) ?? s.Tabs.FirstOrDefault(x => x.SameItem(t)) ?? t;
        var items = s.Lesson ? s.Items ?? s.Tabs : s.Tabs;
        if (s.Lesson)
        {
            foreach (var (tab, book) in LessonBooks(s)) list.Add(new SessionItem(s, book, null, Pos(tab), false));
        }
        else
        {
            foreach (var t in items.Where(t => t.Kind == WorkTab.BookKind))
                if (_library.Books.FirstOrDefault(b => b.Id == t.Ref) is { } b && list.All(x => x.Book != b)) list.Add(new SessionItem(s, b, null, Pos(t), false));
        }
        void AddVideo(VideoItem? v, WorkTab? tab)
        {
            if (v == null || list.Any(x => x.Video == v)) return;
            list.Add(new SessionItem(s, null, v, tab, s.Recordings.Contains(v.Path)));
        }
        WorkTab? VideoTab(VideoItem v) => live.FirstOrDefault(t => t.Kind == WorkTab.CourseKind && string.Equals(t.ItemPath, v.Path, StringComparison.OrdinalIgnoreCase))
                                          ?? items.FirstOrDefault(t => t.Kind == WorkTab.CourseKind && string.Equals(t.ItemPath, v.Path, StringComparison.OrdinalIgnoreCase));
        if (s.Lesson) foreach (var lv in LessonVideos(s)) AddVideo(lv.Video, VideoTab(lv.Video));
        else
        {
            foreach (var t in items.Where(t => t.Kind == WorkTab.CourseKind && t.ItemPath != null))
                AddVideo(_library.AllVideos.FirstOrDefault(x => string.Equals(x.Path, t.ItemPath, StringComparison.OrdinalIgnoreCase)), Pos(t));
            foreach (var r in s.Recordings) { var v = _library.AllVideos.FirstOrDefault(x => x.Path == r); if (v != null) AddVideo(v, VideoTab(v)); }
        }
        return list;
    }

    private void RebuildLessonsTree()
    {
        if (_lessonsTree.IsDisposed) return;
        StatLessonsBuilds++;
        _lessonsSignature = LessonsSignature();
        object? selected = _lessonsTree.SelectedNode?.Tag;
        string? selectedKey = LessonsNodeKey(selected) ?? (selected is SessionItem se ? "e:" + se.Session.Id + ":" + (se.Book?.Id ?? se.Video?.Path) : null);
        _lessonsTree.BeginUpdate();
        try
        {
            _lessonsTree.Nodes.Clear();
            _lessonsTree.ClearRows();
            var active = ActiveSession;
            var sessions = HasLibrary ? _library.Sessions.OrderByDescending(x => x.CreatedUtc).ToList() : new List<StudySession>();
            TreeNode? reselect = null;

            TreeNode SessionNode(StudySession s)
            {
                bool now = s == active;
                var entries = SessionItems(s);
                var n = new TreeNode { Tag = s, Text = Modern.Bidi(s.Name) };
                string when = s.CreatedUtc.ToLocalTime().ToString("d/M");
                _lessonsTree.SetRow(n, new LectureTreeView.RowInfo(now ? "مفتوحة الآن" : when, entries.Count > 0 ? entries.Count.ToString() : null, s.Done, now));
                n.ImageKey = n.SelectedImageKey = LessonImageKey(s.Lesson ? "whiteboard" : "clipboard_task", now ? Theme.Accent : Theme.CourseColor, s.Done);
                n.ForeColor = now ? Theme.Accent : s.Done ? Theme.Muted : Theme.Text;
                n.ToolTipText = s.Name + (s.ImportedFrom != null ? "\nمن ملف: " + s.ImportedFrom : "") + (string.IsNullOrWhiteSpace(s.Homework) ? "" : "\nالواجب: " + FirstLine(s.Homework))
                                + $"\n{entries.Count} ملف · " + (s.Done ? "انتهت" : now ? "مفتوحة الآن" : "لم تنتهِ") + "\nانقر نقرًا مزدوجًا لفتحها";
                foreach (var e in entries)
                {
                    var c = new TreeNode { Tag = e };
                    UpdateLessonEntryNode(c, e);
                    n.Nodes.Add(c);
                    if (selectedKey == "e:" + s.Id + ":" + (e.Book?.Id ?? e.Video?.Path)) reselect = c;
                }
                if (now || _lessonsExpanded.Contains("s:" + s.Id)) n.Expand();
                if (selectedKey == "s:" + s.Id) reselect = n;
                return n;
            }

            foreach (var c in _library.Classes)
            {
                var mine = sessions.Where(s => s.ClassId == c.Id).ToList();
                var cn = new TreeNode { Tag = c, Text = Modern.Bidi(c.Name), NodeFont = _topicNodeFont };
                _lessonsTree.SetRow(cn, new LectureTreeView.RowInfo(ScheduleText(c), mine.Count > 0 ? mine.Count.ToString() : null));
                cn.ImageKey = cn.SelectedImageKey = LessonImageKey("people_team", Theme.PlaceColor, false);
                cn.ToolTipText = $"{c.Name}\n{mine.Count} حصة · {ScheduleText(c)}\nانقر بالزر الأيمن ← «ابدأ الحصة»";
                foreach (var s in mine) cn.Nodes.Add(SessionNode(s));
                if (mine.Contains(active!) || _lessonsExpanded.Contains("c:" + c.Id) || !_lessonsExpanded.Contains("c-seen:" + c.Id)) cn.Expand();
                _lessonsExpanded.Add("c-seen:" + c.Id);
                if (selectedKey == "c:" + c.Id) reselect = cn;
                _lessonsTree.Nodes.Add(cn);
            }
            void Branch(string name, bool study, List<StudySession> list)
            {
                if (list.Count == 0) return;
                var tag = new LessonsBranch(name, study);
                var bn = new TreeNode { Tag = tag, Text = name, NodeFont = _topicNodeFont };
                _lessonsTree.SetRow(bn, new LectureTreeView.RowInfo("", list.Count.ToString()));
                bn.ImageKey = bn.SelectedImageKey = LessonImageKey(study ? "clipboard_task" : "whiteboard", Theme.PlaceColor, false);
                foreach (var s in list) bn.Nodes.Add(SessionNode(s));
                if (list.Contains(active!) || !_lessonsExpanded.Contains("b-seen:" + name) || _lessonsExpanded.Contains("b:" + name)) bn.Expand();
                _lessonsExpanded.Add("b-seen:" + name);
                _lessonsTree.Nodes.Add(bn);
            }
            var classIds = _library.Classes.Select(c => c.Id).ToHashSet();
            Branch("حصص بلا مجموعة", false, sessions.Where(s => s.Lesson && (s.ClassId == null || !classIds.Contains(s.ClassId))).ToList());
            Branch("جلسات المذاكرة", true, sessions.Where(s => !s.Lesson && (s.ClassId == null || !classIds.Contains(s.ClassId))).ToList());

            // من مكتبتك: مجموعاتك وحصصك في «مكتبة الحصص» (تُفتح داخلها) — لا داخل حصة مستلَمة
            if (!IsTeachingLibrary && !IsLessonLibrary)
            {
                var T = TeachingView;
                if (T.Classes.Count > 0 || T.Sessions.Any(x => x.Lesson))
                {
                    const string name = "مكتبة الحصص";
                    var root = new TreeNode { Tag = new LessonsBranch(name, false), Text = name, NodeFont = _topicNodeFont };
                    root.ImageKey = root.SelectedImageKey = LessonImageKey("whiteboard", Theme.Accent, false);
                    root.ToolTipText = "مجموعاتك وحصصك — تُفتح في «مكتبة الحصص» (ومكتبتك تُحفظ وتُغلق، وتعود إليها بعد إنهاء الحصة)";
                    TreeNode LessonNode(StudySession x)
                    {
                        var n = new TreeNode { Tag = new TeachingLesson(x), Text = Modern.Bidi(x.Name) };
                        _lessonsTree.SetRow(n, new LectureTreeView.RowInfo(x.CreatedUtc.ToLocalTime().ToString("d/M"), null, x.Done));
                        n.ImageKey = n.SelectedImageKey = LessonImageKey("whiteboard", Theme.CourseColor, x.Done);
                        n.ForeColor = x.Done ? Theme.Muted : Theme.Text;
                        n.ToolTipText = x.Name + "\nانقر نقرًا مزدوجًا لفتحها في مكتبة الحصص";
                        return n;
                    }
                    var lessons = T.Sessions.Where(x => x.Lesson || x.ClassId != null).OrderByDescending(x => x.CreatedUtc).ToList();
                    foreach (var c in T.Classes)
                    {
                        var mine = lessons.Where(x => x.ClassId == c.Id).ToList();
                        var cn = new TreeNode { Tag = c, Text = Modern.Bidi(c.Name) };
                        _lessonsTree.SetRow(cn, new LectureTreeView.RowInfo(ScheduleText(c), mine.Count > 0 ? mine.Count.ToString() : null));
                        cn.ImageKey = cn.SelectedImageKey = LessonImageKey("people_team", Theme.PlaceColor, false);
                        foreach (var x in mine) cn.Nodes.Add(LessonNode(x));
                        root.Nodes.Add(cn);
                    }
                    var tIds = T.Classes.Select(c => c.Id).ToHashSet();
                    foreach (var x in lessons.Where(x => x.ClassId == null || !tIds.Contains(x.ClassId))) root.Nodes.Add(LessonNode(x));
                    _lessonsTree.SetRow(root, new LectureTreeView.RowInfo("", lessons.Count.ToString()));
                    if (!_lessonsExpanded.Contains("b-seen:" + name) || _lessonsExpanded.Contains("b:" + name)) root.Expand();
                    _lessonsExpanded.Add("b-seen:" + name);
                    _lessonsTree.Nodes.Add(root);
                }
            }
            // الحصص التي فتحتها من ملفات (كل حصة في مكتبتها)
            if (!IsLessonLibrary && ReceivedLessons(40) is { Count: > 0 } received)
            {
                const string name = "حصص فتحتها";
                var root = new TreeNode { Tag = new LessonsBranch(name, false), Text = name, NodeFont = _topicNodeFont };
                root.ImageKey = root.SelectedImageKey = LessonImageKey("whiteboard", Theme.Folder, false);
                foreach (var r in received)
                {
                    var n = new TreeNode { Tag = r, Text = Modern.Bidi(r.Name) };
                    _lessonsTree.SetRow(n, new LectureTreeView.RowInfo((r.Class is { Length: > 0 } c ? c + "  ·  " : "") + RelativeDay(r.OpenedUtc), null));
                    n.ImageKey = n.SelectedImageKey = LessonImageKey("whiteboard", Theme.Folder, false);
                    n.ToolTipText = r.Name + (r.Class is { Length: > 0 } cl ? "\nالمجموعة: " + cl : "")
                        + (DateTime.TryParse(r.Created, null, System.Globalization.DateTimeStyles.RoundtripKind, out var made) ? "\nصدّرها المعلم: " + made.ToLocalTime().ToString("d MMMM HH:mm", new System.Globalization.CultureInfo("ar-EG")) : "")
                        + "\nفتحتها: " + RelativeDay(r.OpenedUtc)
                        + (string.IsNullOrWhiteSpace(r.Homework) ? "" : "\nالواجب: " + FirstLine(r.Homework)) + "\nانقر نقرًا مزدوجًا لفتحها في مكتبتها، وبالزر الأيمن لإزالتها أو حذفها";
                    root.Nodes.Add(n);
                }
                _lessonsTree.SetRow(root, new LectureTreeView.RowInfo("", received.Count.ToString()));
                if (!_lessonsExpanded.Contains("b-seen:" + name) || _lessonsExpanded.Contains("b:" + name)) root.Expand();
                _lessonsExpanded.Add("b-seen:" + name);
                _lessonsTree.Nodes.Add(root);
            }

            bool empty = _lessonsTree.Nodes.Count == 0;
            _lessonsEmpty.Visible = empty;
            _lessonsTree.Visible = !empty;
            if (reselect != null) _lessonsTree.SelectedNode = reselect;
        }
        finally { _lessonsTree.EndUpdate(); }
    }

    private void UpdateLessonEntryNode(TreeNode n, SessionItem e)
    {
        if (e.Book is { } b)
        {
            int page = e.Tab?.Page is int p and > 0 ? p : Math.Max(1, b.LastPage);
            string meta = b.IsNotebook ? (b.Id == e.Session.NotebookId ? "دفتر · مقطع الحصة" : "دفتر")
                : b.IsBoard ? (b.Id == e.Session.BoardId ? "سبورة الحصة" : "سبورة")
                : b.IsPresentation ? $"شريحة {page}" : $"ص {page}";
            bool missing = !b.IsOnline && !FileCache.Exists(b.LocalPath);
            n.Text = Modern.Bidi(b.Title);
            _lessonsTree.SetRow(n, new LectureTreeView.RowInfo(meta + InkMeta(b)));
            string glyph = b.IsNotebook ? "notebook" : b.IsBoard ? "whiteboard" : b.IsPresentation ? "slide_text" : "book_open";
            n.ImageKey = n.SelectedImageKey = missing ? "missing" : LessonImageKey(glyph, Theme.CourseColor, false);
            n.ForeColor = missing ? Theme.Muted : Theme.Text;
            n.ToolTipText = b.Title + "\n" + meta + (missing ? "\n⚠ الملف غير موجود على هذا الجهاز" : "");
            return;
        }
        var v = e.Video!;
        long pos = e.Tab?.PositionMs ?? v.LastPositionMs;
        string vm = e.Recording ? "تسجيل" : v.IsOnline ? "رابط" : "";
        if (pos > 0) vm += (vm.Length > 0 ? " · " : "") + TimeFormat.Format(pos);
        else if (v.DurationMs > 0) vm += (vm.Length > 0 ? " · " : "") + TimeFormat.Format(v.DurationMs);
        n.Text = Modern.Bidi(v.Title);
        _lessonsTree.SetRow(n, new LectureTreeView.RowInfo(vm, null, v.Watched));
        n.ImageKey = n.SelectedImageKey = v.IsOnline ? "online" : v.Watched ? "watched" : "video";
        n.ForeColor = v.Watched ? Theme.Success : Theme.Text;
        n.ToolTipText = v.Title + (vm.Length > 0 ? "\n" + vm : "");
    }

    /// <summary>النقر المزدوج: الحصة تُفتح، والملف يُفتح داخل حصته (تُفتح الحصة أولًا إن لم تكن مفتوحة).</summary>
    internal void OpenLessonsNode(TreeNode n)
    {
        switch (n.Tag)
        {
            case StudySession s:
                if (ActiveSession != s) OpenSessionProperly(s);
                break;
            case TeachingLesson tl:
                OpenSessionAnywhere(tl.Session);
                break;
            case ReceivedLesson r:
                _ = RunExclusiveAsync("فتح الحصة", () => OpenReceivedLessonAsync(r));
                break;
            case SessionItem e:
                if (ActiveSession != e.Session) OpenSessionProperly(e.Session);
                if (e.Book is { } b)
                {
                    int i = _tabs.FindIndex(t => t.Kind == WorkTab.BookKind && t.Ref == b.Id);
                    if (i >= 0) ActivateTab(i); else OpenBook(b);
                }
                else if (e.Video is { } v && _library.FindGroupOf(v) is { } g)
                {
                    int i = _tabs.FindIndex(t => t.Kind == WorkTab.CourseKind && string.Equals(t.ItemPath, v.Path, StringComparison.OrdinalIgnoreCase));
                    if (i >= 0) ActivateTab(i); else PlayVideo(g, v);
                }
                break;
            default:
                if (n.IsExpanded) n.Collapse(); else n.Expand();
                break;
        }
    }

    private void BuildLessonsNodeMenu(object? tag, ToolStripItemCollection items)
    {
        switch (tag)
        {
            case StudySession s:
            {
                string w = WordOf(s);
                bool open = ActiveSession == s;
                var openItem = Item(open ? $"✓  ال{w} مفتوحة الآن" : $"▶  افتح ال{w}", () => { if (ActiveSession != s) OpenSessionProperly(s); });
                openItem.Enabled = !open;
                items.Add(openItem);
                if (s.Lesson) items.Add(Item("📋  محتويات الحصة…", () => { if (ActiveSession != s) OpenSessionProperly(s); LessonContentsDialog(s); }));
                items.Add(Item("📝  الخطة والواجب…", () => SessionNotesDialog(s)));
                items.Add(Item($"📤  تصدير ال{w}…", () => ExportSessionDialog(s)));
                items.Add(Item("✏  إعادة التسمية…", () => RenameSession(s)));
                if (open) items.Add(Item(s.Lesson && s.ImportedFrom == null ? "⏹  إنهاء الحصة…" : $"⏹  إغلاق ال{w}",
                    () => { if (s.Lesson && s.ImportedFrom == null) EndLessonDialog(s); else if (s.ImportedFrom != null && IsLessonLibrary) _ = RunExclusiveAsync("إغلاق الحصة", CloseReceivedLessonAsync); else _ = RunExclusiveAsync("إغلاق الجلسة", () => CloseSessionCleanAsync(markDone: false)); }));
                items.Add(new ToolStripSeparator());
                if (open && IsOwnLesson(s) && s.Lesson) items.Add(Item("✖  إلغاء الحصة (كأنها لم تبدأ)…", () => RemoveLesson(s, cancel: true)));
                items.Add(Item(IsLessonLibrary ? "🗑  احذف الحصة من الجهاز…" : $"🗑  احذف ال{w}…", () => DeleteSession(s)));
                break;
            }
            case SessionItem e:
                items.Add(Item("▶  افتح", () => { if (_lessonsTree.SelectedNode is { Tag: SessionItem } n) OpenLessonsNode(n); }));
                if (e.Book is { } b && IsLessonBook(b))
                {
                    if (!IsLessonLibrary) items.Add(MoveToBooksMenu(b));
                }
                else if (e.Book is { } b2)
                    items.Add(Item("📚  أظهره في «الكتب»", () => { ShowShelf(true); SelectShelfItem(b2); }));
                else if (e.Video is { } v && !(_library.FindCourseOf(v) is { } vc && IsLessonCourse(vc)) && !IsLessonLibrary)
                    items.Add(Item("🎬  أظهره في «الفيديوهات»", () => { ShowShelf(false); SelectItem(v); }));
                break;
            case TeachingLesson tl:
                items.Add(Item("▶  افتحها في مكتبة الحصص", () => OpenSessionAnywhere(tl.Session)));
                break;
            case ReceivedLesson r:
                items.Add(Item("▶  افتحها", () => _ = RunExclusiveAsync("فتح الحصة", () => OpenReceivedLessonAsync(r))));
                items.Add(new ToolStripSeparator());
                items.Add(Item("✖  أزلها من «حصص فتحتها» (مجلدها يبقى)", () => ForgetReceivedLesson(r)));
                var older = OlderLessonCopies(r);
                if (older.Count > 0) items.Add(Item($"🧹  احذف النسخ الأقدم منها ({older.Count})…", () => DeleteOlderLessonCopies(OlderLessonCopies(r))));
                items.Add(Item("🗑  احذفها من الجهاز…", () => _ = RunExclusiveAsync("حذف الحصة", () => DeleteReceivedLessonAsync(r))));
                break;
            case ClassGroup c:
                items.Add(Item("▶  ابدأ الحصة (تكمل من حيث توقفتم)", () => StartClass(c)));
                items.Add(Item("📅  الجدول…", () => ClassScheduleDialog(c)));
                items.Add(Item("✏  إعادة التسمية…", () => RenameClass(c)));
                items.Add(new ToolStripSeparator());
                items.Add(Item("🗑  احذف المجموعة…", () => DeleteClass(c)));
                break;
            case LessonsBranch { Name: "حصص فتحتها" }:
            {
                var all = ReceivedLessons(40);
                var olderAll = AllOlderLessonCopies();
                items.Add(new ToolStripLabel($"حصص فتحتها ({all.Count}) — انقر بالزر الأيمن على حصة لإزالتها أو حذفها") { ForeColor = Theme.Muted });
                if (olderAll.Count > 0) items.Add(Item($"🧹  احذف النسخ الأقدم من الجهاز ({olderAll.Count})…", () => DeleteOlderLessonCopies(AllOlderLessonCopies())));
                items.Add(Item("✖  أزل الكل من القائمة (مجلداتها تبقى)…", () =>
                {
                    if (!Dialogs.Confirm(this, $"إزالة {all.Count} حصة من «حصص فتحتها»؟\nمجلداتها وشرحك عليها تبقى على جهازك، وتفتحها مرة أخرى من ملفها المضغوط.", "حصص فتحتها")) return;
                    // الحصة المفتوحة الآن تبقى في القائمة (وإلا ضاع طريق العودة إليها)
                    _settings.ReceivedLessons.RemoveAll(x => !(IsLessonLibrary && SamePath(x.Path, _libraryPath)));
                    try { Storage.SaveSettings(_settings); } catch { }
                    RefreshHome();
                }));
                items.Add(new ToolStripSeparator());
                items.Add(Item("📂  افتح حصة من ملف (من معلمك)…", () => OpenLessonFileDialog()));
                break;
            }
            default:
                items.AddRange(LessonsMenuItems().ToArray());
                break;
        }
    }
}
