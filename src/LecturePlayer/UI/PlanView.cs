using System.Globalization;
using LecturePlayer.Data;

namespace LecturePlayer.UI;

/// <summary>
/// «خطتي ← الخطة الدراسية»: جدول المحاضرات بديلًا عن جدول نوشن — صف لكل محاضرة:
/// التاريخ، والحضور، والمشاهدة (من التشغيل نفسه)، والتدوين، والمهمة والبحث والملخص، والوقت الفعلي.
/// التعديل في الجدول نفسه: نقرة على التاريخ تفتح تقويمًا، وعلى الحضور تبدّله، وعلى ✓ تعكسها. نقرتان على المحاضرة تشغّلها.
/// </summary>
internal sealed class PlanView : Panel
{
    // الأعمدة
    internal const int ColNum = 0, ColName = 1, ColCourse = 2, ColDate = 3, ColAttend = 4, ColWatch = 5, ColPercent = 6, ColNotes = 7, ColTask = 8, ColSearch = 9, ColSummary = 10, ColMinutes = 11;

    private readonly Func<CourseLibrary> _library;
    private readonly Func<IReadOnlyList<JournalEntry>> _entries;
    private readonly Func<DateOnly> _today;

    private readonly Panel _header = new() { Dock = DockStyle.Top, BackColor = Theme.Panel, Padding = new Padding(18, 10, 18, 8) };
    private readonly Label _title = new() { Text = "📅  خطتي — الخطة الدراسية", AutoSize = true, ForeColor = Theme.Text };
    private readonly Label _summary = new() { AutoSize = true, ForeColor = Theme.Muted };
    private readonly ComboBox _scope = FormKit.Style(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList });
    private readonly ComboBox _filter = FormKit.Style(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList });
    private readonly TextBox _search = new() { PlaceholderText = "ابحث في المحاضرات…", BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.Input, ForeColor = Theme.Text };
    private readonly PillButton _distribute = new("📅  وزّع على الأيام…", PillStyle.Primary);
    private readonly PillButton _export = new("⬇  تصدير Excel…");
    private readonly DataGridView _grid = new();

    private List<PlanRow> _all = new();
    private List<PlanRow> _view = new();
    private readonly List<object?> _scopeKeys = new();   // null = الكل، Topic، Course
    private int _sortCol = -1;
    private bool _sortDesc;
    private bool _filling;

    /// <summary>تغيّرت خطة محاضرة (تاريخ، حضور، مهمة…): تُحفظ المكتبة وتُحدَّث الشجرة.</summary>
    public event Action<LectureGroup>? PlanChanged;
    public event Action<Course, LectureGroup>? PlayRequested;
    public event Action<LectureGroup>? RevealRequested;
    /// <summary>وزّع هذه المحاضرات (بترتيبها) — العنوان للنافذة.</summary>
    public event Action<List<LectureGroup>, string>? DistributeRequested;
    /// <summary>صدّر الصفوف الظاهرة (MainForm يسأل عن مكان الملف).</summary>
    public event Action<IReadOnlyList<PlanRow>>? ExportRequested;

    internal IReadOnlyList<PlanRow> RowsForTest => _view;
    internal DataGridView GridForTest => _grid;
    internal string SummaryForTest => _summary.Text;

    public PlanView(Func<CourseLibrary> library, Func<IReadOnlyList<JournalEntry>> entries, Func<DateOnly> today)
    {
        _library = library; _entries = entries; _today = today;
        Dock = DockStyle.Fill;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        RightToLeft = RightToLeft.Yes;
        Font = new Font("Segoe UI", 10f);
        Visible = false;
        DoubleBuffered = true;

        BuildHeader();
        BuildGrid();
        Controls.Add(_grid);
        Controls.Add(_header);
    }

    // =====================================================================
    //  الشريط العلوي
    // =====================================================================

    private void BuildHeader()
    {
        _title.Font = new Font("Segoe UI Semibold", 15f);
        _header.Height = LogicalToDeviceUnits(104);
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = LogicalToDeviceUnits(40), FlowDirection = FlowDirection.RightToLeft, WrapContents = false, BackColor = Theme.Panel };
        _summary.Margin = new Padding(18, 12, 0, 0);
        top.Controls.Add(_title);
        top.Controls.Add(_summary);
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = LogicalToDeviceUnits(44), FlowDirection = FlowDirection.RightToLeft, WrapContents = false, BackColor = Theme.Panel, Padding = new Padding(0, 6, 0, 0) };
        _scope.Width = LogicalToDeviceUnits(280);
        _filter.Width = LogicalToDeviceUnits(170);
        _search.Width = LogicalToDeviceUnits(220);
        _search.Margin = new Padding(8, 4, 0, 0);
        _scope.Margin = new Padding(8, 2, 0, 0);
        _filter.Margin = new Padding(8, 2, 0, 0);
        foreach (var b in new[] { _distribute, _export }) { b.Height = LogicalToDeviceUnits(32); b.Width = LogicalToDeviceUnits(b == _distribute ? 170 : 130); b.Margin = new Padding(8, 0, 0, 0); }
        _filter.Items.AddRange(new object[] { "كل المحاضرات", "المتأخرة", "اليوم", "هذا الأسبوع", "بلا موعد", "لم تبدأ", "جارية", "اكتملت" });
        _filter.SelectedIndex = 0;
        bar.Controls.AddRange(new Control[] { _scope, _filter, _search, _distribute, _export });
        _header.Controls.Add(bar);
        _header.Controls.Add(top);

        _scope.SelectedIndexChanged += (_, _) => { if (!_filling) ApplyFilter(); };
        _filter.SelectedIndexChanged += (_, _) => { if (!_filling) ApplyFilter(); };
        _search.TextChanged += (_, _) => ApplyFilter();
        _distribute.Click += (_, _) => DistributeCurrent();
        _export.Click += (_, _) => ExportRequested?.Invoke(_view);
    }

    /// <summary>النطاق: الكل، أو موضوع، أو دورة (الدورات بأسماء مواضيعها).</summary>
    private void FillScopes()
    {
        var lib = _library();
        object? keep = _scope.SelectedIndex >= 0 && _scope.SelectedIndex < _scopeKeys.Count ? _scopeKeys[_scope.SelectedIndex] : null;
        _filling = true;
        try
        {
            _scope.BeginUpdate();
            _scope.Items.Clear(); _scopeKeys.Clear();
            _scope.Items.Add("كل الدورات"); _scopeKeys.Add(null);
            foreach (var t in lib.Topics) { _scope.Items.Add("📚  " + t.Name); _scopeKeys.Add(t); }
            foreach (var c in lib.Courses.Where(c => c.Groups.Count > 0)) { _scope.Items.Add("    " + c.Name); _scopeKeys.Add(c); }
            int i = keep == null ? 0 : _scopeKeys.IndexOf(keep);
            _scope.SelectedIndex = i < 0 ? 0 : i;
        }
        finally { _scope.EndUpdate(); _filling = false; }
    }

    /// <summary>يعرض دورة بعينها (من قائمة الشجرة).</summary>
    public void ShowCourse(Course c, LectureGroup? select = null)
    {
        Reload();
        int i = _scopeKeys.IndexOf(c);
        if (i >= 0) { _filling = true; _scope.SelectedIndex = i; _filter.SelectedIndex = 0; _filling = false; }
        _search.Text = "";
        ApplyFilter();
        if (select != null && _view.FindIndex(r => r.Lecture == select) is >= 0 and var row)
        {
            _grid.ClearSelection();
            _grid.CurrentCell = _grid.Rows[row].Cells[ColName];
            _grid.Rows[row].Selected = true;
        }
    }

    // =====================================================================
    //  الجدول
    // =====================================================================

    private void BuildGrid()
    {
        var g = _grid;
        g.Dock = DockStyle.Fill;
        g.VirtualMode = true;
        g.ReadOnly = true;
        g.AllowUserToAddRows = false; g.AllowUserToDeleteRows = false; g.AllowUserToResizeRows = false; g.AllowUserToOrderColumns = false;
        g.RowHeadersVisible = false;
        g.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        g.MultiSelect = true;
        g.BackgroundColor = Theme.Window; g.BorderStyle = BorderStyle.None; g.GridColor = Theme.Border;
        g.EnableHeadersVisualStyles = false;
        g.RightToLeft = RightToLeft.Yes;
        g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        g.ColumnHeadersHeight = LogicalToDeviceUnits(34);
        g.RowTemplate.Height = LogicalToDeviceUnits(30);
        g.DefaultCellStyle.BackColor = Theme.Window;
        g.DefaultCellStyle.ForeColor = Theme.Text;
        g.DefaultCellStyle.SelectionBackColor = Theme.AccentDark;
        g.DefaultCellStyle.SelectionForeColor = Color.White;
        g.AlternatingRowsDefaultCellStyle.BackColor = Theme.Panel;
        g.ColumnHeadersDefaultCellStyle.BackColor = Theme.Panel;
        g.ColumnHeadersDefaultCellStyle.ForeColor = Theme.Muted;
        g.ColumnHeadersDefaultCellStyle.SelectionBackColor = Theme.Panel;
        g.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
        g.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;

        void Col(string head, float weight, bool center = true)
        {
            var c = new DataGridViewTextBoxColumn { HeaderText = head, FillWeight = weight, SortMode = DataGridViewColumnSortMode.Programmatic };
            if (center) c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            g.Columns.Add(c);
        }
        Col("#", 4); Col("المحاضرة", 30, center: false); Col("الدورة", 18, center: false); Col("التاريخ", 12); Col("الحضور", 7);
        Col("المشاهدة", 8); Col("%", 5); Col("التدوين", 6); Col("مهمة", 5); Col("بحث", 5); Col("ملخص", 5); Col("الوقت الفعلي", 9);

        g.CellValueNeeded += (_, e) => { if (e.RowIndex >= 0 && e.RowIndex < _view.Count) e.Value = Text(_view[e.RowIndex], e.ColumnIndex); };
        g.CellFormatting += OnFormat;
        g.CellClick += OnCellClick;
        g.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0 && e.RowIndex < _view.Count && e.ColumnIndex is ColNum or ColName or ColCourse or ColWatch or ColPercent) PlayRequested?.Invoke(_view[e.RowIndex].Course, _view[e.RowIndex].Lecture); };
        g.ColumnHeaderMouseClick += (_, e) => SortBy(e.ColumnIndex);
        g.CellMouseUp += (_, e) =>
        {
            if (e.Button != MouseButtons.Right || e.RowIndex < 0 || e.RowIndex >= _view.Count) return;
            if (!g.Rows[e.RowIndex].Selected) { g.ClearSelection(); g.Rows[e.RowIndex].Selected = true; }
            ShowRowMenu(e.RowIndex);
        };
        g.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && g.CurrentRow is { Index: var i } && i < _view.Count) { PlayRequested?.Invoke(_view[i].Course, _view[i].Lecture); e.Handled = true; }
        };
    }

    private string Text(PlanRow r, int col) => col switch
    {
        ColNum => r.Number.ToString(CultureInfo.InvariantCulture),
        ColName => r.Lecture.Name,
        ColCourse => r.Course.Name,
        ColDate => r.Date is { } d ? $"{DayName(d)} {d.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture)}" : "—",
        ColAttend => r.Attendance ?? "",
        ColWatch => StudyPlanTable.WatchText(r.Watch),
        ColPercent => r.Percent.ToString(CultureInfo.InvariantCulture),
        ColNotes => r.HasNotes ? "📝" : "",
        ColTask => r.Task ? "✓" : "",
        ColSearch => r.Search ? "✓" : "",
        ColSummary => r.Summary ? "✓" : "",
        ColMinutes => r.ActualMinutes >= 1 ? StudyStats.FormatMinutes(r.ActualMinutes) : "",
        _ => ""
    };

    private static string DayName(DateTime d) => CultureInfo.GetCultureInfo("ar-EG").DateTimeFormat.GetAbbreviatedDayName(d.DayOfWeek);

    private void OnFormat(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= _view.Count || e.CellStyle == null) return;
        var r = _view[e.RowIndex];
        var today = _today();
        switch (e.ColumnIndex)
        {
            case ColDate:
                if (r.IsOverdue(today)) e.CellStyle.ForeColor = Theme.Danger;
                else if (r.Date is { } d && DateOnly.FromDateTime(d) == today) e.CellStyle.ForeColor = Theme.Accent;
                else if (r.Date == null) e.CellStyle.ForeColor = Theme.Muted;
                break;
            case ColAttend:
                e.CellStyle.ForeColor = r.Attendance == StudyPlanTable.Attended ? Theme.Success : r.Attendance == StudyPlanTable.Absent ? Theme.Danger : Theme.Muted;
                break;
            case ColWatch:
                e.CellStyle.ForeColor = r.Watch switch { WatchState.Done => Theme.Success, WatchState.InProgress => Theme.Accent, _ => Theme.Muted };
                break;
            case ColTask or ColSearch or ColSummary or ColNotes:
                e.CellStyle.ForeColor = Theme.Success;
                break;
        }
        if (r.Watch == WatchState.Done && e.ColumnIndex is ColName or ColCourse or ColNum) e.CellStyle.ForeColor = Theme.Muted;
    }

    // =====================================================================
    //  التعديل
    // =====================================================================

    private void OnCellClick(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= _view.Count) return;
        var r = _view[e.RowIndex];
        switch (e.ColumnIndex)
        {
            case ColDate: PickDate(e.RowIndex); break;
            case ColAttend: SetAttendance(r.Lecture, r.Attendance switch { null => StudyPlanTable.Attended, StudyPlanTable.Attended => StudyPlanTable.Absent, _ => null }); break;
            case ColTask: Change(r.Lecture, p => p.Task = !p.Task); break;
            case ColSearch: Change(r.Lecture, p => p.Search = !p.Search); break;
            case ColSummary: Change(r.Lecture, p => p.Summary = !p.Summary); break;
        }
    }

    /// <summary>تعديل خطة محاضرة: المكان الوحيد الذي يغيّرها من هذا الجدول.</summary>
    internal void Change(LectureGroup g, Action<LecturePlan> change)
    {
        g.Plan ??= new LecturePlan();
        change(g.Plan);
        g.Plan.UpdatedUtc = DateTime.UtcNow;
        if (g.Plan.IsEmpty) g.Plan = null;
        PlanChanged?.Invoke(g);
        RefreshRowOf(g);
    }

    internal void SetDate(LectureGroup g, DateTime? date) => Change(g, p => p.Date = date?.Date);
    internal void SetAttendance(LectureGroup g, string? value) => Change(g, p => p.Attendance = value);

    private void RefreshRowOf(LectureGroup g)
    {
        int i = _view.FindIndex(x => x.Lecture == g);
        UpdateSummary();
        if (i >= 0) _grid.InvalidateRow(i);
    }

    private void PickDate(int row)
    {
        var r = _view[row];
        var cal = new MonthCalendar { MaxSelectionCount = 1, FirstDayOfWeek = Day.Saturday, ShowTodayCircle = true, RightToLeftLayout = true, RightToLeft = RightToLeft.Yes };
        if (r.Date is { } d) cal.SetDate(d);
        var panel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, BackColor = Theme.Panel, Padding = new Padding(6), RightToLeft = RightToLeft.Yes };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, BackColor = Theme.Panel, WrapContents = false };
        var today = new PillButton("اليوم") { Width = 80, Height = 30 };
        var none = new PillButton("بلا موعد") { Width = 90, Height = 30 };
        buttons.Controls.AddRange(new Control[] { today, none });
        panel.Controls.Add(cal); panel.Controls.Add(buttons);
        var host = new ToolStripControlHost(panel) { Padding = Padding.Empty, Margin = Padding.Empty, AutoSize = false, Size = panel.PreferredSize };
        var drop = new ToolStripDropDown { Padding = Padding.Empty, RightToLeft = RightToLeft.Yes };
        drop.Items.Add(host);
        void Done(DateTime? v) { drop.Close(); SetDate(r.Lecture, v); }
        cal.DateSelected += (_, ev) => Done(ev.Start);
        today.Click += (_, _) => Done(_today().ToDateTime(TimeOnly.MinValue));
        none.Click += (_, _) => Done(null);
        drop.Closed += (_, _) => BeginInvoke(drop.Dispose);
        var rect = _grid.GetCellDisplayRectangle(ColDate, row, false);
        drop.Show(_grid, new Point(rect.Left, rect.Bottom));
    }

    private List<PlanRow> SelectedRows() =>
        _grid.SelectedRows.Cast<DataGridViewRow>().Select(x => x.Index).Where(i => i >= 0 && i < _view.Count).OrderBy(i => i).Select(i => _view[i]).ToList();

    private void ShowRowMenu(int row)
    {
        var sel = SelectedRows();
        if (sel.Count == 0) return;
        var r = _view[row];
        var menu = new ContextMenuStrip { Renderer = new DarkRenderer(), RightToLeft = RightToLeft.Yes, ShowImageMargin = false };
        menu.Items.Add(new ToolStripMenuItem("▶  شغّل المحاضرة", null, (_, _) => PlayRequested?.Invoke(r.Course, r.Lecture)));
        menu.Items.Add(new ToolStripMenuItem("📂  اذهب إليها في المكتبة", null, (_, _) => RevealRequested?.Invoke(r.Lecture)));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem(sel.Count > 1 ? $"📅  وزّع المحددة ({sel.Count}) على الأيام…" : "📅  وزّع من هنا إلى آخر الدورة…", null, (_, _) =>
        {
            var list = sel.Count > 1 ? sel.Select(x => x.Lecture).ToList() : r.Course.Groups.SkipWhile(g => g != r.Lecture).ToList();
            DistributeRequested?.Invoke(list, sel.Count > 1 ? $"{sel.Count} محاضرة" : $"من «{r.Lecture.Name}»");
        }));
        menu.Items.Add(new ToolStripMenuItem("🗓  اجعل موعدها اليوم", null, (_, _) => { foreach (var x in sel) SetDate(x.Lecture, _today().ToDateTime(TimeOnly.MinValue)); }));
        menu.Items.Add(new ToolStripMenuItem("✖  أزل الموعد", null, (_, _) => { foreach (var x in sel) SetDate(x.Lecture, null); }));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("✅  حضرت", null, (_, _) => { foreach (var x in sel) SetAttendance(x.Lecture, StudyPlanTable.Attended); }));
        menu.Items.Add(new ToolStripMenuItem("⛔  غبت", null, (_, _) => { foreach (var x in sel) SetAttendance(x.Lecture, StudyPlanTable.Absent); }));
        menu.Items.Add(new ToolStripMenuItem("بلا حضور", null, (_, _) => { foreach (var x in sel) SetAttendance(x.Lecture, null); }));
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        menu.Show(Cursor.Position);
    }

    private void DistributeCurrent()
    {
        var sel = SelectedRows();
        if (sel.Count > 1) { DistributeRequested?.Invoke(sel.Select(x => x.Lecture).ToList(), $"{sel.Count} محاضرة"); return; }
        object? key = _scope.SelectedIndex >= 0 && _scope.SelectedIndex < _scopeKeys.Count ? _scopeKeys[_scope.SelectedIndex] : null;
        var lib = _library();
        switch (key)
        {
            case Course c: DistributeRequested?.Invoke(c.Groups.ToList(), $"«{c.Name}»"); break;
            case Topic t: DistributeRequested?.Invoke(lib.CoursesOf(t).SelectMany(c => c.Groups).ToList(), $"موضوع «{t.Name}»"); break;
            default:
                // الكل: الدورات الجارية فقط، لا كل ما في المكتبة
                DistributeRequested?.Invoke(lib.Courses.Where(c => c.Status == CourseStatus.Active && !c.IsCompleted).SelectMany(c => c.Groups).ToList(), "كل الدورات الجارية");
                break;
        }
    }

    // =====================================================================
    //  التحميل والتصفية والترتيب
    // =====================================================================

    /// <summary>يعيد قراءة المكتبة والسجل (عند الإظهار، وبعد التوزيع والتشغيل).</summary>
    public void Reload()
    {
        _all = StudyPlanTable.Build(_library(), _entries());
        FillScopes();
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var today = _today();
        object? key = _scope.SelectedIndex >= 0 && _scope.SelectedIndex < _scopeKeys.Count ? _scopeKeys[_scope.SelectedIndex] : null;
        var lib = _library();
        var f = (PlanFilter)Math.Max(0, _filter.SelectedIndex);
        string text = _search.Text;
        IEnumerable<PlanRow> q = _all.Where(r => StudyPlanTable.Matches(r, f, today) && StudyPlanTable.MatchesText(r, text));
        q = key switch
        {
            Course c => q.Where(r => r.Course == c),
            Topic t => q.Where(r => r.Course.TopicId == t.Id || lib.CoursesOf(t).Contains(r.Course)),
            _ => q
        };
        // إعادة البناء (مزامنة، تعديل) لا تُضيّع مكان المستخدم: أول صف ظاهر والمحاضرة المحددة
        int first = _grid.RowCount > 0 ? Math.Max(0, _grid.FirstDisplayedScrollingRowIndex) : 0;
        var current = _grid.CurrentRow is { Index: var ci } && ci < _view.Count ? _view[ci].Lecture : null;
        _view = Sort(q).ToList();
        _grid.RowCount = 0;
        _grid.RowCount = _view.Count;
        if (_view.Count > 0)
        {
            try { _grid.FirstDisplayedScrollingRowIndex = Math.Min(first, _view.Count - 1); } catch (InvalidOperationException) { }
            int at = current == null ? -1 : _view.FindIndex(r => r.Lecture == current);
            _grid.ClearSelection();
            if (at >= 0) { _grid.CurrentCell = _grid.Rows[at].Cells[ColName]; _grid.Rows[at].Selected = true; }
        }
        _grid.Invalidate();
        UpdateSummary();
    }

    private IEnumerable<PlanRow> Sort(IEnumerable<PlanRow> q)
    {
        if (_sortCol < 0) return q;
        Func<PlanRow, object> key = _sortCol switch
        {
            ColDate => r => r.Date ?? DateTime.MaxValue,
            ColCourse => r => r.Course.Name,
            ColName => r => r.Lecture.Name,
            ColWatch => r => (int)r.Watch,
            ColPercent => r => r.Percent,
            ColMinutes => r => r.ActualMinutes,
            ColAttend => r => r.Attendance ?? "",
            _ => r => 0
        };
        return _sortDesc ? q.OrderByDescending(key) : q.OrderBy(key);
    }

    private void SortBy(int col)
    {
        if (col is not (ColDate or ColCourse or ColName or ColWatch or ColPercent or ColMinutes or ColAttend)) { _sortCol = -1; ApplyFilter(); return; }
        _sortDesc = _sortCol == col && !_sortDesc;
        _sortCol = col;
        foreach (DataGridViewColumn c in _grid.Columns) c.HeaderCell.SortGlyphDirection = SortOrder.None;
        _grid.Columns[col].HeaderCell.SortGlyphDirection = _sortDesc ? SortOrder.Descending : SortOrder.Ascending;
        ApplyFilter();
    }

    private void UpdateSummary()
    {
        var today = _today();
        int done = _view.Count(r => r.Watch == WatchState.Done);
        int late = _view.Count(r => r.IsOverdue(today));
        int now = _view.Count(r => r.Date is { } d && DateOnly.FromDateTime(d) == today);
        int attended = _view.Count(r => r.Attendance == StudyPlanTable.Attended), absent = _view.Count(r => r.Attendance == StudyPlanTable.Absent);
        string att = attended + absent > 0 ? $"  ·  الحضور {Math.Round(100.0 * attended / (attended + absent))}%" : "";
        _summary.Text = $"{_view.Count} محاضرة  ·  اكتمل {done}  ·  اليوم {now}  ·  متأخرة {late}{att}";
        _summary.ForeColor = late > 0 ? Theme.Danger : Theme.Muted;
    }
}
