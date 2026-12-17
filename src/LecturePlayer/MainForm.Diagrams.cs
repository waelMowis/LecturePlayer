using System.Text;
using System.Text.Json;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// «◆ المخططات»: محرر مخططات كامل (drawio مفتوح المصدر، Apache 2.0) داخل «مسار» وبدون إنترنت.
/// له مكانه المستقل: قائمة «المخططات» في شريط القوائم، وزرار «◆ مخطط» السريع، وأيقونة «مخططات» في الشريط الجانبي، والاختصار Ctrl+Alt+D.
/// كل مخطط ملف .drawio في «مخططاتي» جنب ملف المكتبة (فيتزامن مع الأجهزة الأخرى زي السبورات)، وعنصر في رف «مخططاتي»،
/// ويتربط بمحاضرة. بيتفتح في تبويب «◆ المخططات» (يتقفل بـ ✕)، والحفظ تلقائي مع كل تعديل.
/// </summary>
internal sealed partial class MainForm
{
    private const string DiagramsShelfKind = "diagrams";
    private const string DiagramsFolderName = "مخططاتي";
    private const string DiagramIcon = "shapes";
    private string DiagramsDir => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_libraryPath)) ?? ".", DiagramsFolderName);

    private DiagramView? _dgView;
    private Book? _dgBook;
    /// <summary>تبويب «المخططات» ظاهر في شريط التبويبات (من الفتح حتى ✕).</summary>
    private bool _dgOpen;
    private bool _dgChromeWas, _dgPanelCollapsed;
    /// <summary>فتح مخطط وهو ظاهر: إخفاء الشاشات الأخرى مايخفيهوش هو.</summary>
    private bool _dgKeep;
    private ToolStripMenuItem _diagramMenu = null!, _diagramQuick = null!;
    private GlyphButton _activityDiagram = null!;
    private readonly Dictionary<string, TaskCompletionSource<string>> _dgExports = new();
    private int _dgExportSeq;

    internal bool DiagramShown => _dgView is { Visible: true };
    internal bool DiagramOpenForTest => _dgOpen;
    internal DiagramView? DiagramViewForTest => _dgView;
    internal Book? DiagramBookForTest => _dgBook;
    internal ContextMenuStrip? LastDiagramMenu;
    /// <summary>للفحص: اسم المخطط الجديد من غير شباك.</summary>
    internal string? SmokeDiagramName;
    /// <summary>للفحص: آخر حفظ وصل من الصفحة (رقمه).</summary>
    internal int DiagramSavesForTest;

    // =====================================================================
    //  الرف والملفات
    // =====================================================================

    private Shelf DiagramsShelf()
    {
        var s = _library.Shelves.FirstOrDefault(x => x.Kind == DiagramsShelfKind);
        if (s != null) return s;
        // من غير AddShelf: إنشاء أول مخطط مايقلبش اللوحة الجانبية على «الكتب»
        s = new Shelf { Name = DiagramsFolderName, Kind = DiagramsShelfKind, IconKey = DiagramIcon };
        s.TouchInfo();
        _library.Shelves.Add(s);
        MarkDirty();
        RebuildShelf();
        return s;
    }

    /// <summary>مخطط فاضي (صفحة واحدة بشبكة).</summary>
    internal static string EmptyDiagramXml() =>
        "<mxfile host=\"Masar\"><diagram id=\"" + Guid.NewGuid().ToString("N")[..12] + "\" name=\"الصفحة 1\">" +
        "<mxGraphModel grid=\"1\" gridSize=\"10\" guides=\"1\" tooltips=\"1\" connect=\"1\" arrows=\"1\" fold=\"1\" page=\"0\" pageScale=\"1\" math=\"0\" shadow=\"0\">" +
        "<root><mxCell id=\"0\"/><mxCell id=\"1\" parent=\"0\"/></root></mxGraphModel></diagram></mxfile>";

    private IEnumerable<Book> RecentDiagrams(int n = 8) =>
        _library.Books.Where(b => b.IsDiagram && File.Exists(b.LocalPath))
            .OrderByDescending(b => b.LastOpenedUtc ?? b.AddedUtc).Take(n);

    private Book? DiagramOf(LectureGroup g) => _library.Books.FirstOrDefault(b => b.LectureId == g.Id && b.IsDiagram);

    /// <summary>مخطط جديد (من القائمة أو من محاضرة).</summary>
    internal Book? NewDiagramDialog(LectureGroup? lecture = null, Shelf? shelf = null)
    {
        if (!EnsureOwnLibrary()) return null;
        string name = lecture != null ? "مخطط — " + lecture.Name : "مخطط " + DateTime.Now.ToString("d MMMM");
        if (SmokeDiagramName is { } sn) name = sn;
        else
        {
            using var kit = new FormKit(lecture != null ? "مخطط للمحاضرة" : "مخطط جديد", 480);
            var nameBox = kit.Row("الاسم", FormKit.Style(new TextBox { Text = name, RightToLeft = RightToLeft.Yes }));
            kit.Note("مخططات انسيابية وخرائط ذهنية وقواعد بيانات وشبكات وغيرها. يُحفظ تلقائيًا في «مخططاتي» بجانب مكتبتك.", 40, Theme.Muted);
            kit.Buttons("افتح المخطط");
            if (SmokeShowDialog(kit, "diagram-new")) return null;
            if (kit.Show(this) != DialogResult.OK) return null;
            name = string.IsNullOrWhiteSpace(nameBox.Text) ? name : nameBox.Text.Trim();
        }
        var b = CreateDiagramBook(name, EmptyDiagramXml(), lecture, shelf);
        OpenDiagram(b);
        return b;
    }

    /// <summary>ملف مخطط جديد في «مخططاتي» وعنصره في الرف.</summary>
    private Book CreateDiagramBook(string name, string xml, LectureGroup? lecture, Shelf? shelf)
    {
        string safe = NotesExporter.SafeFileName(name, "مخطط");
        Directory.CreateDirectory(DiagramsDir);
        string file = Path.Combine(DiagramsDir, safe + BookFiles.DiagramExtension);
        for (int i = 2; File.Exists(file); i++) file = Path.Combine(DiagramsDir, $"{safe} ({i}){BookFiles.DiagramExtension}");
        File.WriteAllText(file, xml, new UTF8Encoding(false));
        Checkpoint("مخطط جديد");
        var b = new Book { Title = name, Path = file, LocalPath = file, ShelfId = (shelf ?? DiagramsShelf()).Id, IconKey = DiagramIcon, PageCount = 1, LectureId = lecture?.Id };
        b.TouchInfo();
        _library.Books.Add(b);
        MarkDirty();
        RebuildShelf();
        return b;
    }

    /// <summary>من قائمة المحاضرة: مخططها (أو مخطط جديد ليها).</summary>
    internal void OpenLectureDiagram(LectureGroup g)
    {
        if (DiagramOf(g) is { } b && File.Exists(b.LocalPath)) { OpenDiagram(b); return; }
        NewDiagramDialog(g);
    }

    /// <summary>زرار «◆ مخطط» و Ctrl+Alt+D: آخر مخطط، أو مخطط جديد لو مفيش.</summary>
    internal void OpenLastDiagramOrNew()
    {
        if (!EnsureLibrary()) return;
        if (_dgOpen && _dgBook != null && File.Exists(_dgBook.LocalPath)) { OpenDiagram(_dgBook); return; }
        if (RecentDiagrams(1).FirstOrDefault() is { } b) OpenDiagram(b); else NewDiagramDialog(SelectedGroup());
    }

    /// <summary>ملف .drawio من الجهاز (أو من «فتح بواسطة»): لو في المكتبة يتفتح، وإلا يتضاف لرف «مخططاتي» من مكانه.</summary>
    internal void OpenDiagramFile(string path)
    {
        if (!EnsureOwnLibrary() || !File.Exists(path)) return;
        path = Path.GetFullPath(path);
        var b = _library.Books.FirstOrDefault(x => x.IsDiagram && string.Equals(Path.GetFullPath(x.LocalPath), path, StringComparison.OrdinalIgnoreCase));
        if (b == null)
        {
            Checkpoint("أضف مخططًا");
            b = new Book { Title = BookFiles.TitleFromFile(path), Path = path, LocalPath = path, ShelfId = DiagramsShelf().Id, IconKey = DiagramIcon, PageCount = 1 };
            b.TouchInfo();
            _library.Books.Add(b);
            MarkDirty();
            RebuildShelf();
        }
        OpenDiagram(b);
    }

    private void OpenDiagramFileDialog()
    {
        if (!EnsureOwnLibrary()) return;
        using var dlg = new OpenFileDialog { Title = "افتح ملف مخطط", Filter = "مخططات (*.drawio)|*.drawio|كل الملفات|*.*", RestoreDirectory = true };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        OpenDiagramFile(dlg.FileName);
    }

    // =====================================================================
    //  الفتح والإخفاء
    // =====================================================================

    internal void OpenDiagram(Book b)
    {
        if (!EnsureLibrary()) return;
        if (!File.Exists(b.LocalPath))
        {
            FileCache.Forget(b.LocalPath);
            if (!File.Exists(b.LocalPath))
            {
                ShowBanner($"ملف المخطط غير موجود: {b.Path}\nإن كان على Google Drive أو OneDrive فتأكد من أن برنامجهما يعمل.", BannerKind.Warning, seconds: 10);
                return;
            }
        }
        string xml;
        try { xml = File.ReadAllText(b.LocalPath); }
        catch (Exception ex) { Log.Error("diagram read", ex); ShowBanner("تعذّر فتح المخطط: " + ex.Message, BannerKind.Warning, seconds: 8); return; }
        if (string.IsNullOrWhiteSpace(xml)) xml = EmptyDiagramXml();
        var v = ShowDiagramView();
        if (_dgBook != b) _ = FlushDiagramAsync();
        _dgBook = b;
        b.LastOpenedUtc = DateTime.UtcNow;
        MarkPositionDirty();
        v.Call("open", new { id = b.Id, xml, title = b.Title, link = DiagramLinkText(b), canPlay = DiagramLecture(b) != null });
        if (_shelfMode) RefreshBookRows(b);
        RefreshTabStrip();
    }

    private DiagramView ShowDiagramView()
    {
        _dgKeep = true;
        try { HideIbadaView(); }   // «عبادتي» و«خطتي» و«يوتيوب» تختفي (وتبقى تبويباتها)
        finally { _dgKeep = false; }
        _dgOpen = true;
        var v = EnsureDiagramView();
        if (!v.Visible)
        {
            if (_fullscreen) ToggleFullscreen();
            PauseUnlessRadio();   // الراديو يكمل في الخلفية
            _dgChromeWas = ControlChromeVisible;
            ControlChromeVisible = false;
            v.Visible = true;
            v.BringToFront();
            // مساحة أكبر للرسم: المكتبة تنطوي، وترجع لما المخطط يختفي (لو المستخدم ماغيّرهاش)
            if (!_split.Panel2Collapsed && !_fullscreen)
            {
                _split.Panel2Collapsed = true;
                FixSplitPanelSize();
                UpdateActivityIndicators();
                _dgPanelCollapsed = true;
            }
        }
        _ = v.EnsureAsync();
        RefreshTabStrip();
        return v;
    }

    /// <summary>الرجوع لتبويب «المخططات» (من الشريط).</summary>
    internal void ShowDiagrams()
    {
        if (_dgBook != null && _library.Books.Contains(_dgBook)) OpenDiagram(_dgBook);
        else OpenLastDiagramOrNew();
    }

    /// <summary>يخفي المخطط (فتح محتوى آخر). تبويبه يبقى في الشريط للرجوع إليه، وآخر تعديل يتحفظ.</summary>
    /// <param name="toBoard">الرجوع إلى السبورة/الدفتر الذي خلف المخطط (✕ أو «أرسل صورة إلى» سبورة): القائمة تبقى مطوية لهما.</param>
    internal void HideDiagramView(bool toBoard = false)
    {
        if (_dgKeep || _dgView is not { Visible: true } v) return;
        _ = FlushDiagramAsync();
        v.Visible = false;
        ControlChromeVisible = _dgChromeWas;
        if (_dgPanelCollapsed)
        {
            _dgPanelCollapsed = false;
            // الرجوع إلى سبورة أو دفتر ما زال مفتوحًا: القائمة تبقى مطوية لهما، وترجع عند الخروج منهما
            if (toBoard && ReaderShown && _currentBook is { IsBoard: true } && _split.Panel2Collapsed) _boardPanelCollapsed = true;
            else if (_split.Panel2Collapsed && _settings.SidePanelVisible && !_fullscreen)
            {
                _split.Panel2Collapsed = false;
                ApplySidePanelWidth();
                UpdateActivityIndicators();
            }
        }
        if (_shelfMode && _dgBook != null) RefreshBookRows(_dgBook);
        RefreshTabStrip();
    }

    /// <summary>✕ على تبويب «المخططات»: يتحفظ آخر تعديل ويتقفل المحرر.</summary>
    internal async void CloseDiagrams()
    {
        bool was = DiagramShown;
        await FlushDiagramAsync();
        _dgOpen = false;
        HideDiagramView(toBoard: true);
        var b = _dgBook;
        _dgBook = null;
        foreach (var w in _dgExports.Values) w.TrySetResult("");
        _dgExports.Clear();
        if (_dgView is { } v)
        {
            _dgView = null;
            _videoArea.Controls.Remove(v);
            try { v.Dispose(); } catch (Exception ex) { Log.Info("diagram dispose: " + ex.Message); }
        }
        if (_shelfMode && b != null) RefreshBookRows(b);
        RefreshTabStrip();
        if (was && !IsActive && !ReaderShown && !PresentationShown) GoHome();
    }

    private DiagramView EnsureDiagramView()
    {
        if (_dgView is { IsDisposed: false } existing) return existing;
        var v = new DiagramView { Visible = false };
        v.Message += m => { if (!IsDisposed) BeginInvoke(() => OnDiagramMessage(m)); };
        _videoArea.Controls.Add(v);
        _dgView = v;
        return v;
    }

    /// <summary>آخر تعديل في الصفحة (لو لسه ماوصلش) يتبعت ويتحفظ دلوقتي.</summary>
    private async Task FlushDiagramAsync()
    {
        if (_dgView is not { PageReady: true } v) return;
        await v.EvalAsync("window.masar ? masar.flush() : 0");
        // رسالة الحفظ بتوصل قبل رد الاستدعاء؛ معالجتها بعد BeginInvoke: ننتظرها لحظة
        await Task.Delay(50);
    }

    // =====================================================================
    //  رسائل الصفحة
    // =====================================================================

    private void OnDiagramMessage(JsonElement m)
    {
        string t = m.TryGetProperty("t", out var tt) ? tt.GetString() ?? "" : "";
        switch (t)
        {
            case "save":
                SaveDiagram(m.GetProperty("id").GetString(), m.GetProperty("xml").GetString() ?? "", m.TryGetProperty("seq", out var sq) ? sq.GetInt32() : 0);
                break;
            case "menu":
                ShowDiagramMenu(m.GetProperty("which").GetString() ?? "", m);
                break;
            case "rename":
                if (_dgBook is { } rb) { RenameShelfItem(rb); PushDiagramInfo(); }
                break;
            case "play":
                if (_dgBook is { } pb && DiagramLecture(pb) is { } lec) PlayGroup(lec);
                break;
            case "export":
                string id = m.GetProperty("id").GetString() ?? "";
                if (_dgExports.Remove(id, out var w)) w.TrySetResult(m.GetProperty("data").GetString() ?? "");
                break;
        }
    }

    /// <summary>حفظ آمن (ملف مؤقت ثم استبدال): لو الكتابة وقفت في النص، النسخة القديمة سليمة.</summary>
    private void SaveDiagram(string? id, string xml, int seq)
    {
        var b = _library.Books.FirstOrDefault(x => x.Id == id && x.IsDiagram);
        if (b == null || string.IsNullOrWhiteSpace(xml)) return;
        try
        {
            string file = b.LocalPath, tmp = file + ".tmp";
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(tmp, xml, new UTF8Encoding(false));
            if (File.Exists(file)) File.Replace(tmp, file, null, ignoreMetadataErrors: true); else File.Move(tmp, file);
            DiagramSavesForTest = seq;
            if (_dgBook == b) _dgView?.Call("saved", true, seq);
        }
        catch (Exception ex)
        {
            Log.Error("diagram save", ex);
            if (_dgBook == b) _dgView?.Call("saved", false, seq);
            ShowBanner("تعذّر حفظ المخطط: " + ex.Message, BannerKind.Warning, seconds: 8);
        }
    }

    /// <summary>المحاضرة الشغّالة (أو آخر واحدة) لو من المكتبة (مش ملف مؤقت).</summary>
    private LectureGroup? CurrentLibraryGroup() =>
        _currentGroup is { } g && g != _tempGroup && _library.AllGroups.Contains(g) ? g : null;

    private LectureGroup? DiagramLecture(Book b) =>
        b.LectureId == null ? null : _library.AllGroups.FirstOrDefault(g => g.Id == b.LectureId);

    private string DiagramLinkText(Book b)
    {
        if (DiagramLecture(b) is not { } g) return "";
        var c = _library.FindCourseOf(g);
        return c != null ? $"{g.Name} — {c.Name}" : g.Name;
    }

    private void PushDiagramInfo()
    {
        if (_dgBook is not { } b || _dgView == null) return;
        _dgView.Call("info", new { title = b.Title, link = DiagramLinkText(b), canPlay = DiagramLecture(b) != null });
    }

    private void LinkDiagram(Book b, LectureGroup? g)
    {
        Checkpoint(g != null ? "اربط المخطط بمحاضرة" : "فكّ ربط المخطط");
        b.LectureId = g?.Id;
        b.TouchInfo();
        MarkDirty();
        PushDiagramInfo();
        if (_shelfMode) RefreshBookRows(b);
        ShowStatus(g != null ? $"🔗 رُبط المخطط بـ «{g.Name}»" : "فُكّ ربط المخطط", 4);
    }

    // =====================================================================
    //  قوائم الشريط (أرسل صورة · صدّر · مخططاتي · الربط)
    // =====================================================================

    private void ShowDiagramMenu(string which, JsonElement m)
    {
        if (_dgView == null) return;
        var items = which switch
        {
            "send" => DiagramSendItems(),
            "export" => DiagramExportItems(),
            "files" => DiagramFilesItems(),
            "link" => DiagramLinkItems(),
            _ => new List<ToolStripItem>()
        };
        if (items.Count == 0) return;
        double dpr = m.TryGetProperty("dpr", out var d) ? d.GetDouble() : 1;
        double x = m.GetProperty("x").GetDouble(), y = m.GetProperty("y").GetDouble(), w = m.GetProperty("w").GetDouble(), h = m.GetProperty("h").GetDouble();
        var menu = new ContextMenuStrip { Renderer = new DarkRenderer(), RightToLeft = RightToLeft.Yes, ShowImageMargin = false };
        menu.Items.AddRange(items.ToArray());
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        var pt = _dgView.Web.PointToScreen(new Point((int)Math.Round((x + w) * dpr), (int)Math.Round((y + h) * dpr) + 2));
        menu.Show(pt, ToolStripDropDownDirection.BelowLeft);
        LastDiagramMenu = menu;
    }

    private static ToolStripMenuItem Disabled(string text) => new(text) { Enabled = false, ForeColor = Theme.Muted };

    private static string DgShort(string s, int n = 40) => s.Length > n ? s[..n] + "…" : s;

    internal List<ToolStripItem> DiagramSendItems()
    {
        var items = new List<ToolStripItem>();
        var b = _dgBook;
        if (b == null) return items;
        if (DiagramLecture(b) is { } lec)
        {
            var board = BoardOf(lec);
            items.Add(MenuItem(board != null ? $"🧑‍🏫  سبورة المحاضرة «{DgShort(lec.Name)}» (صفحة جديدة)" : $"🧑‍🏫  سبورة جديدة للمحاضرة «{DgShort(lec.Name)}»",
                () => _ = SendDiagramToBoardAsync(board ?? CreateBoardBook("سبورة — " + lec.Name, 0, 0, 0, lec, null))));
        }
        var lastBoard = RecentBoards(false, 1).FirstOrDefault();
        if (lastBoard != null && (DiagramLecture(b) == null || lastBoard.LectureId != b.LectureId))
            items.Add(MenuItem($"🧑‍🏫  آخر سبورة «{DgShort(lastBoard.Title)}» (صفحة جديدة)", () => _ = SendDiagramToBoardAsync(lastBoard)));
        var lastNotebook = RecentBoards(true, 1).FirstOrDefault();
        items.Add(lastNotebook != null
            ? MenuItem($"📓  آخر دفتر «{DgShort(lastNotebook.Title)}» (صفحة جديدة)", () => _ = SendDiagramToBoardAsync(lastNotebook))
            : Disabled("📓  دفتر (لا يوجد دفتر بعد)"));
        items.Add(Sep());
        items.Add(MenuItem("📋  الحافظة (الصقها في أي مكان بـ Ctrl+V)", () => _ = CopyDiagramImageAsync()));
        return items;
    }

    internal List<ToolStripItem> DiagramExportItems() => new()
    {
        MenuItem("🖼  صورة PNG…", () => _ = ExportDiagramAsync("png")),
        MenuItem("✏  صورة SVG (تُكبَّر دون أن تتشوّش)…", () => _ = ExportDiagramAsync("svg")),
        MenuItem("📄  PDF…", () => _ = ExportDiagramAsync("pdf")),
        Sep(),
        MenuItem("◆  نسخة من ملف المخطط (.drawio)…", () => _ = ExportDiagramAsync("drawio")),
    };

    internal List<ToolStripItem> DiagramFilesItems()
    {
        var items = new List<ToolStripItem>
        {
            MenuItem("➕  مخطط جديد…", () => NewDiagramDialog()),
            MenuItem("📂  افتح ملف مخطط من جهازك…", OpenDiagramFileDialog),
            Sep()
        };
        var recent = HasLibrary ? RecentDiagrams().ToList() : new List<Book>();
        if (recent.Count == 0) items.Add(Disabled("(لا توجد مخططات بعد)"));
        foreach (var r in recent)
        {
            var rr = r;
            var it = MenuItem((r == _dgBook ? "✓  " : "◆  ") + DgShort(r.Title, 45), () => OpenDiagram(rr));
            items.Add(it);
        }
        items.Add(Sep());
        items.Add(MenuItem("📚  كل المخططات (رف «مخططاتي»)", ShowDiagramsShelf));
        items.Add(MenuItem("📁  افتح مجلد المخططات", () => { Directory.CreateDirectory(DiagramsDir); OpenFolder(DiagramsDir); }));
        return items;
    }

    internal List<ToolStripItem> DiagramLinkItems()
    {
        var items = new List<ToolStripItem>();
        if (_dgBook is not { } b) return items;
        var linked = DiagramLecture(b);
        var candidates = new List<LectureGroup>();
        if (CurrentLibraryGroup() is { } cg) candidates.Add(cg);
        if (HasLibrary && SelectedGroup() is { } sg && !candidates.Contains(sg)) candidates.Add(sg);
        foreach (var g in candidates.Where(g => g != linked))
        {
            var gg = g;
            items.Add(MenuItem($"🔗  اربطه بـ «{DgShort(g.Name)}»" + (_library.FindCourseOf(g) is { } c ? $" — {DgShort(c.Name, 30)}" : ""), () => LinkDiagram(b, gg)));
        }
        if (candidates.All(g => g == linked))
            items.Add(Disabled("🔗  شغّل محاضرة أو حدّدها في المكتبة لتربطه بها"));
        items.Add(MenuItem("📚  أظهر المكتبة لتحديد محاضرة", () => { if (_split.Panel2Collapsed) ToggleSidePanel(); _dgPanelCollapsed = false; }));
        if (linked != null)
        {
            items.Add(Sep());
            items.Add(MenuItem($"▶  شغّل المحاضرة «{DgShort(linked.Name)}»", () => PlayGroup(linked)));
            items.Add(MenuItem("✂  فكّ الربط", () => LinkDiagram(b, null)));
        }
        return items;
    }

    private void ShowDiagramsShelf()
    {
        if (!EnsureLibrary()) return;
        var shelf = DiagramsShelf();
        RebuildTree();
        if (_split.Panel2Collapsed) ToggleSidePanel();
        _dgPanelCollapsed = false;
        ShowShelf(true);
        if (ShelfNodeOf(shelf) is { } n) { n.Expand(); SelectShelfItem(shelf); }
    }

    // =====================================================================
    //  الصور والتصدير
    // =====================================================================

    /// <summary>صورة المخطط من الصفحة: data URL (png أو svg)، أو "" لو فشل.</summary>
    internal async Task<string> DiagramImageAsync(string format)
    {
        if (_dgView is not { EditorReady: true } v) return "";
        string id = "x" + (++_dgExportSeq);
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _dgExports[id] = tcs;
        v.Call("exportImage", id, format);
        var done = await Task.WhenAny(tcs.Task, Task.Delay(30_000));
        _dgExports.Remove(id);
        return done == tcs.Task ? tcs.Task.Result : "";
    }

    private static byte[]? DataUrlBytes(string dataUrl)
    {
        int comma = dataUrl.IndexOf(',');
        if (!dataUrl.StartsWith("data:", StringComparison.Ordinal) || comma < 0) return null;
        string head = dataUrl[..comma], body = dataUrl[(comma + 1)..];
        try { return head.EndsWith(";base64", StringComparison.Ordinal) ? Convert.FromBase64String(body) : Encoding.UTF8.GetBytes(Uri.UnescapeDataString(body)); }
        catch { return null; }
    }

    private async Task SendDiagramToBoardAsync(Book board)
    {
        if (_dgBook is not { } b) return;
        ShowStatus("🖼 جارٍ تجهيز صورة المخطط…", 10);
        string png = await DiagramImageAsync("png");
        if (png.Length == 0) { ShowStatus("تعذّر تجهيز صورة المخطط", 4); return; }
        string name = "◆ " + b.Title;
        if (ReaderShown && _currentBook == board && _reader != null)
        {
            HideDiagramView(toBoard: true);
            await _reader.BoardImageAsync(png, name);
        }
        else
        {
            _boardImageOnOpen = (board, png, name);
            OpenBook(board);
        }
        ShowStatus($"🖼 أُضيف المخطط صفحةً جديدة في «{board.Title}» — وتبويب «المخططات» باقٍ للرجوع إليه", 6);
    }

    /// <summary>صورة تنتظر فتح السبورة أو الدفتر (تتضاف صفحة جديدة لما القارئ يحمّله).</summary>
    private (Book Board, string DataUrl, string Name)? _boardImageOnOpen;

    private void ApplyBoardImageOnOpen(Book b)
    {
        if (_boardImageOnOpen is not { } p || p.Board != b) return;
        _boardImageOnOpen = null;
        _ = _reader?.BoardImageAsync(p.DataUrl, p.Name);
    }

    private async Task CopyDiagramImageAsync()
    {
        string png = await DiagramImageAsync("png");
        if (DataUrlBytes(png) is not { Length: > 0 } bytes) { ShowStatus("تعذّر تجهيز صورة المخطط", 4); return; }
        try
        {
            using var ms = new MemoryStream(bytes);
            using var img = Image.FromStream(ms);
            Clipboard.SetImage(img);
            ShowStatus("📋 نُسخت صورة المخطط — الصقها بـ Ctrl+V في أي مكان", 5);
        }
        catch (Exception ex) { Log.Error("diagram clipboard", ex); ShowStatus("تعذّر النسخ إلى الحافظة", 4); }
    }

    internal async Task<string?> ExportDiagramAsync(string format)
    {
        if (_dgBook is not { } b || _dgView == null) return null;
        string ext = format switch { "svg" => ".svg", "pdf" => ".pdf", "drawio" => ".drawio", _ => ".png" };
        string? path = SmokeSavePath;
        if (path == null)
        {
            string filter = format switch { "svg" => "صورة SVG|*.svg", "pdf" => "ملف PDF|*.pdf", "drawio" => "مخطط|*.drawio", _ => "صورة PNG|*.png" };
            using var dlg = new SaveFileDialog { Title = "تصدير المخطط", Filter = filter, FileName = NotesExporter.SafeFileName(b.Title, "مخطط") + ext, RestoreDirectory = true };
            if (dlg.ShowDialog(this) != DialogResult.OK) return null;
            path = dlg.FileName;
        }
        try
        {
            await FlushDiagramAsync();
            if (format == "drawio") File.Copy(b.LocalPath, path, overwrite: true);
            else
            {
                ShowStatus("📤 جارٍ تصدير المخطط…", 20);
                string data = await DiagramImageAsync(format == "svg" ? "svg" : "png");
                if (DataUrlBytes(data) is not { Length: > 0 } bytes) throw new InvalidOperationException("لم تصل صورة المخطط");
                if (format != "pdf") await File.WriteAllBytesAsync(path, bytes);
                else
                {
                    // PDF بمقاس المخطط نفسه: الصورة لوحدها في الصفحة، وطباعة WebView2 إلى PDF
                    double wIn = 8.27, hIn = 11.69;
                    using (var ms = new MemoryStream(bytes))
                    using (var img = Image.FromStream(ms))
                    {
                        // الصورة بمقياس 2: كل بكسلين من المخطط = نقطة (1/96 بوصة)
                        wIn = img.Width / 2.0 / 96.0;
                        hIn = img.Height / 2.0 / 96.0;
                    }
                    await _dgView.EvalAsync($"masar.preparePrint({JsonSerializer.Serialize(data)})");
                    await Task.Delay(150);
                    bool ok = await _dgView.PrintToPdfAsync(path, wIn, hIn + 0.02);
                    await _dgView.EvalAsync("masar.endPrint()");
                    if (!ok) throw new InvalidOperationException("فشلت الطباعة إلى PDF");
                }
            }
            _lastPickSave = path;
            ShowBanner("📤 صُدِّر المخطط: " + Path.GetFileName(path), BannerKind.Success, "افتح مكانه", () => OpenInExplorer(path), seconds: 10);
            return path;
        }
        catch (Exception ex)
        {
            Log.Error("diagram export", ex);
            ShowBanner("تعذّر تصدير المخطط: " + ex.Message, BannerKind.Warning, seconds: 8);
            return null;
        }
    }

    // =====================================================================
    //  القائمة المستقلة «المخططات» + الزرار السريع + الشريط الجانبي + رف «مخططاتي»
    // =====================================================================

    internal List<ToolStripItem> DiagramMenuItems()
    {
        var items = new List<ToolStripItem>();
        void Head(string text) => items.Add(new ToolStripLabel(text) { ForeColor = Theme.Muted, Font = new Font(SystemFonts.MenuFont ?? Font, FontStyle.Bold) });
        var g = HasLibrary ? SelectedGroup() ?? CurrentLibraryGroup() : null;
        Head("المخططات");
        items.Add(Item("◆  افتح المخططات (آخر مخطط)", OpenLastDiagramOrNew, Keys.Control | Keys.Alt | Keys.D));
        items.Add(Item("➕  مخطط جديد…", () => NewDiagramDialog()));
        var lecture = Item(g != null ? $"➕  مخطط للمحاضرة «{DgShort(g.Name, 30)}»…" : "➕  مخطط للمحاضرة المحددة… (اختر محاضرة أولًا)",
            () => { if (g != null) OpenLectureDiagram(g); });
        lecture.Enabled = g != null;
        items.Add(lecture);
        items.Add(Item("📂  افتح ملف مخطط من جهازك (.drawio)…", OpenDiagramFileDialog));
        var recent = SubMenu("🕘  آخر المخططات");
        var list = HasLibrary ? RecentDiagrams().ToList() : new List<Book>();
        if (list.Count == 0) recent.DropDownItems.Add(Disabled("(لا يوجد بعد)"));
        foreach (var b in list) { var bb = b; recent.DropDownItems.Add(Item("◆  " + DgShort(b.Title, 45), () => OpenDiagram(bb))); }
        items.Add(recent);
        items.Add(Item("📚  كل المخططات (رف «مخططاتي»)", ShowDiagramsShelf));
        items.Add(new ToolStripSeparator());
        bool open = _dgOpen && _dgBook != null;
        Head(open ? $"هذا المخطط: «{DgShort(_dgBook!.Title, 30)}»" : "هذا المخطط");
        ToolStripMenuItem Cmd(string text, Action a)
        {
            var i = Item(text, a);
            i.Enabled = open;
            if (!open) i.ToolTipText = "افتح مخططًا أولًا";
            return i;
        }
        var send = SubMenu("🖼  أرسل صورة إلى");
        if (open) send.DropDownItems.AddRange(DiagramSendItems().ToArray()); else send.Enabled = false;
        items.Add(send);
        var export = SubMenu("📤  صدّر");
        if (open) export.DropDownItems.AddRange(DiagramExportItems().ToArray()); else export.Enabled = false;
        items.Add(export);
        var link = SubMenu("🔗  الربط بمحاضرة");
        if (open) link.DropDownItems.AddRange(DiagramLinkItems().ToArray()); else link.Enabled = false;
        items.Add(link);
        items.Add(Cmd("✏  إعادة تسمية…", () => { if (_dgBook is { } rb) { RenameShelfItem(rb); PushDiagramInfo(); } }));
        items.Add(Cmd("✕  أغلق المخططات", CloseDiagrams));
        return items;
    }

    private ToolStripMenuItem BuildDiagramMenu()
    {
        var m = new ToolStripMenuItem("المخططات") { ForeColor = Theme.Text };
        m.DropDownItems.AddRange(DiagramMenuItems().ToArray());
        m.DropDownOpening += (_, _) =>
        {
            var old = m.DropDownItems.Cast<ToolStripItem>().ToList();
            m.DropDownItems.Clear();
            m.DropDownItems.AddRange(DiagramMenuItems().ToArray());
            foreach (var o in old) o.Dispose();
        };
        return m;
    }

    private void ShowDiagramActivityMenu(Control anchor)
    {
        if (!EnsureLibrary()) return;
        var m = new ContextMenuStrip { Renderer = new DarkRenderer(), RightToLeft = RightToLeft.Yes, ShowImageMargin = false };
        m.Items.AddRange(DiagramMenuItems().ToArray());   // نفس قائمة «المخططات»
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        m.Show(anchor, new Point(-4, 0), ToolStripDropDownDirection.Left);
        LastDiagramMenu = m;
    }

    /// <summary>صف المخطط في رف الكتب.</summary>
    private void UpdateDiagramNode(TreeNode n, Book b)
    {
        bool current = b == _dgBook && DiagramShown;
        bool missing = !FileCache.Exists(b.LocalPath);
        string meta = DiagramLecture(b) != null ? "🔗" : "";
        _shelfTree.SetRow(n, new LectureTreeView.RowInfo(meta, null, false, current, -1));
        n.ImageKey = n.SelectedImageKey = missing ? "missing" : ShelfImageKey("book", DiagramIcon, b.IconKey, b.ColorHex, Theme.PlaceColor, false);
        n.ForeColor = current ? Theme.Accent : missing ? Theme.Muted : CustomNameColor(b.ColorHex) ?? Theme.Text;
        n.NodeFont = null;
        n.Text = Modern.Bidi(b.Title);
        n.ToolTipText = $"{b.Title}\nمخطط" + (DiagramLinkText(b) is { Length: > 0 } l ? " · مربوط بـ " + l : "");
    }

    /// <summary>قائمة المخطط في رف الكتب.</summary>
    private void BuildDiagramRowMenu(Book b, ToolStripItemCollection items)
    {
        items.Add(MenuItem("▶  افتح المخطط", () => OpenDiagram(b), "Enter"));
        if (DiagramLecture(b) is { } lec) items.Add(MenuItem($"▶  شغّل المحاضرة «{DgShort(lec.Name)}»", () => PlayGroup(lec)));
        items.Add(Sep());
        items.Add(MenuItem("➕  مخطط جديد…", () => NewDiagramDialog(null, _library.ShelfOf(b))));
        items.Add(Sep());
        items.Add(MenuItem("✏  إعادة تسمية…", () => { RenameShelfItem(b); if (b == _dgBook) PushDiagramInfo(); }, "F2"));
        items.Add(AppearanceMenuItem(b));
        items.Add(Sep());
        items.Add(ShelfMoveMenu(b));
        items.Add(MenuItem("📂  افتح مكان الملف", () => OpenInExplorer(b.LocalPath)));
        items.Add(Sep());
        items.Add(MenuItem("🗑  أزل المخطط من الرف (لا يُحذف الملف)", () => { DeleteShelfItem(b); if (b == _dgBook && !_library.Books.Contains(b)) CloseDiagrams(); }, "Delete"));
    }
}
