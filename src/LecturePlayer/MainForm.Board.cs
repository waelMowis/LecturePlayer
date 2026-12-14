using System.Drawing.Imaging;
using System.Text;
using System.Text.Json.Nodes;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// السبورة البيضاء: كشكول صفحات في «سبوراتي» (أو مربوط بمحاضرة) — بتتفتح في القارئ والأقلام جاهزة.
/// ملف السبورة = الصفحات (مقاس/خلفية/اسم)، والرسم في فولدر الشرح زي الكتب (فبيتزامن ويتدمج بين الأجهزة).
/// </summary>
internal partial class MainForm
{
    private const string BoardsShelfKind = "boards";
    private const string BoardsFolderName = "سبوراتي";
    private string BoardsDir => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_libraryPath)) ?? ".", BoardsFolderName);
    private string? _lastPickSave;

    private static readonly (string Key, int W, int H, string Name)[] BoardSizes =
        { ("wide", 960, 540, "شاشة عريضة 16:9"), ("a4l", 842, 595, "A4 عرضي"), ("a4p", 595, 842, "A4 طولي"), ("long", 595, 2520, "صفحة طويلة") };
    private static readonly (string Key, string Name)[] BoardBgs = { ("white", "أبيض"), ("cream", "ورق"), ("black", "أسود"), ("green", "أخضر (طباشير)") };
    private static readonly (string Key, string Name)[] BoardPats = { ("grid", "مربعات"), ("none", "فارغة"), ("lines", "سطور"), ("dots", "نقاط") };

    private Shelf BoardsShelf()
    {
        var s = _library.Shelves.FirstOrDefault(x => x.Kind == BoardsShelfKind);
        if (s != null) return s;
        s = AddShelf(BoardsFolderName, null, checkpoint: false);
        s.Kind = BoardsShelfKind;
        s.IconKey = "whiteboard";
        s.TouchInfo();
        return s;
    }

    /// <summary>للفحص: اختيارات السبورة الجديدة من غير شباك.</summary>
    internal (string Name, int Size, int Bg, int Pat)? SmokeBoardChoice;

    /// <summary>سبورة جديدة (من «إضافة» أو من محاضرة).</summary>
    internal Book? NewBoardDialog(LectureGroup? lecture = null, Shelf? shelf = null)
    {
        if (!EnsureOwnLibrary()) return null;
        string name = lecture != null ? "سبورة — " + lecture.Name : "سبورة " + DateTime.Now.ToString("d MMMM");
        int size = 0, bg = 0, pat = 0;
        if (SmokeBoardChoice is { } sc) (name, size, bg, pat) = sc;
        else
        {
            using var kit = new FormKit(lecture != null ? "سبورة للمحاضرة" : "سبورة جديدة", 520);
            var nameBox = kit.Row("الاسم", FormKit.Style(new TextBox { Text = name, RightToLeft = RightToLeft.Yes }));
            var sizeBox = kit.Row("المقاس", FormKit.Style(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }));
            foreach (var x in BoardSizes) sizeBox.Items.Add($"{x.Name}");
            sizeBox.SelectedIndex = 0;
            var bgBox = kit.Row("الخلفية", FormKit.Style(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }));
            foreach (var x in BoardBgs) bgBox.Items.Add(x.Name);
            bgBox.SelectedIndex = 0;
            var patBox = kit.Row("النقشة", FormKit.Style(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }));
            foreach (var x in BoardPats) patBox.Items.Add(x.Name);
            patBox.SelectedIndex = 0;
            kit.Note("يمكنك تغيير المقاس والخلفية لكل صفحة لاحقًا، وإضافة صفحات وقوالب وصفحات PDF ولقطات شاشة.", 40, Theme.Muted);
            kit.Buttons("افتح السبورة");
            if (SmokeShowDialog(kit, "board-new")) return null;
            if (kit.Show(this) != DialogResult.OK) return null;
            name = string.IsNullOrWhiteSpace(nameBox.Text) ? name : nameBox.Text.Trim();
            size = sizeBox.SelectedIndex; bg = bgBox.SelectedIndex; pat = patBox.SelectedIndex;
        }
        var b = CreateBoardBook(name, size, bg, pat, lecture, shelf);
        OpenBook(b);
        return b;
    }

    /// <summary>ملف سبورة جديد في «سبوراتي» وعنصره في الرف (من غير ما يتفتح).</summary>
    private Book CreateBoardBook(string name, int size, int bg, int pat, LectureGroup? lecture, Shelf? shelf)
    {
        var (_, w, h, _) = BoardSizes[Math.Clamp(size, 0, BoardSizes.Length - 1)];
        var meta = new JsonObject
        {
            ["v"] = 1, ["title"] = name, ["u"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            ["pages"] = new JsonArray(new JsonObject
            {
                ["id"] = "p" + Guid.NewGuid().ToString("N")[..10], ["w"] = w, ["h"] = h,
                ["bg"] = BoardBgs[Math.Clamp(bg, 0, BoardBgs.Length - 1)].Key, ["pat"] = BoardPats[Math.Clamp(pat, 0, BoardPats.Length - 1)].Key, ["name"] = ""
            })
        };
        if (lecture != null) meta["lecture"] = lecture.Id;
        string safe = NotesExporter.SafeFileName(name, "سبورة");
        Directory.CreateDirectory(BoardsDir);
        string file = Path.Combine(BoardsDir, safe + BookFiles.BoardExtension);
        for (int i = 2; File.Exists(file); i++) file = Path.Combine(BoardsDir, $"{safe} ({i}){BookFiles.BoardExtension}");
        File.WriteAllText(file, meta.ToJsonString(), new UTF8Encoding(false));
        Checkpoint("سبورة جديدة");
        var b = new Book { Title = name, Path = file, LocalPath = file, ShelfId = (shelf ?? BoardsShelf()).Id, IconKey = "whiteboard", PageCount = 1, LectureId = lecture?.Id };
        b.TouchInfo();
        _library.Books.Add(b);
        MarkDirty();
        RebuildShelf();
        if (lecture != null && _groupNodes.TryGetValue(lecture, out var gn)) UpdateGroupNode(gn, lecture);
        return b;
    }

    private Book? BoardOf(LectureGroup g) => _library.Books.FirstOrDefault(b => b.LectureId == g.Id && b.IsBoard);

    /// <summary>من قائمة المحاضرة: سبورتها (أو سبورة جديدة ليها).</summary>
    internal void OpenLectureBoard(LectureGroup g)
    {
        if (BoardOf(g) is { } b && File.Exists(b.LocalPath)) { OpenBook(b); return; }
        NewBoardDialog(g);
    }

    /// <summary>الصفحات اتغيرت: الملف بيتكتب (آمن) وعدد الصفحات بيتحدّث.</summary>
    private void OnBoardChanged(int gen, string json)
    {
        var b = _inkByGen.TryGetValue(gen, out var s) ? s.Book : (gen == _readerGen ? _currentBook : null);
        if (b == null || !b.IsBoard) return;
        try
        {
            var meta = JsonNode.Parse(json) as JsonObject;
            if (meta?["pages"] is not JsonArray pages || pages.Count == 0) return;
            string file = b.LocalPath, tmp = file + ".tmp";
            File.WriteAllText(tmp, meta.ToJsonString(), new UTF8Encoding(false));
            if (File.Exists(file)) File.Replace(tmp, file, null, ignoreMetadataErrors: true); else File.Move(tmp, file);
            if (b.PageCount != pages.Count) { b.PageCount = pages.Count; b.TouchInfo(); MarkPositionDirty(); if (_shelfMode) RefreshBookRows(b); }
        }
        catch (Exception ex) { Log.Error("board save", ex); ShowBanner("تعذّر حفظ صفحات السبورة: " + ex.Message, BannerKind.Warning, seconds: 8); }
    }

    /// <summary>لقطة شاشة ← صفحة جديدة في السبورة («مسار» بيستخبى ثانية عشان مايطلعش في الصورة).</summary>
    private async void BoardScreenshot()
    {
        if (!(ReaderShown && _currentBook is { IsBoard: true }) || _reader == null) return;
        var screen = Screen.FromControl(this);
        var prev = Opacity;
        try
        {
            if (!SmokeTest.Active) { Opacity = 0; await Task.Delay(250); }
            using var bmp = new Bitmap(screen.Bounds.Width, screen.Bounds.Height);
            using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(screen.Bounds.Location, Point.Empty, screen.Bounds.Size);
            using var ms = new MemoryStream();
            // صورة كبيرة: JPEG (الحجم في ملف الشرح)
            var enc = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            using var ps = new EncoderParameters(1) { Param = { [0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 85L) } };
            using var scaled = bmp.Width > 2200 ? new Bitmap(bmp, 2200, bmp.Height * 2200 / bmp.Width) : (Bitmap)bmp.Clone();
            scaled.Save(ms, enc, ps);
            await _reader.BoardImageAsync("data:image/jpeg;base64," + Convert.ToBase64String(ms.ToArray()), "لقطة " + DateTime.Now.ToString("HH:mm"));
        }
        catch (Exception ex) { Log.Error("board shot", ex); ShowStatus("تعذّر التقاط الشاشة", 4); }
        finally { Opacity = prev; Activate(); }
    }

    /// <summary>أوامر السبورة من القارئ.</summary>
    private void OnBoardCommand(string name)
    {
        switch (name)
        {
            case "board-shot": BoardScreenshot(); break;
            case "board-busy": ShowStatus("📤 جارٍ تصدير السبورة…", 20); break;
            case "board-exported":
                if (_lastPickSave is { } p) ShowBanner("📤 صُدِّرت: " + Path.GetFileName(p), BannerKind.Success, "افتح مكانه", () => OpenInExplorer(p), seconds: 10);
                break;
            case "board-send":
                if (_lastPickSave is { } f && File.Exists(f))
                {
                    try { var list = new System.Collections.Specialized.StringCollection { f }; Clipboard.SetFileDropList(list); } catch (Exception ex) { Log.Info("clipboard: " + ex.Message); }
                    ShowBanner("📨 ملف السبورة جاهز ونُسخ — الصقه (Ctrl+V) في واتساب أو تيمز أو البريد للطلاب", BannerKind.Success, "افتح مكانه", () => OpenInExplorer(f), seconds: 15);
                }
                break;
            case "board-failed": ShowStatus("فشل التصدير", 4); break;
        }
    }

    /// <summary>قائمة السبورة (بدل قائمة الكتاب).</summary>
    private void BuildBoardMenu(Book b, ToolStripItemCollection items)
    {
        items.Add(MenuItem("▶  افتح السبورة", () => OpenBook(b), "Enter"));
        items.Add(MenuItem("🖊  افتح والأقلام جاهزة", () => OpenBook(b)));
        if (b.LectureId != null && _library.AllGroups.FirstOrDefault(g => g.Id == b.LectureId) is { } lec)
            items.Add(MenuItem($"▶  شغّل المحاضرة «{lec.Name}»", () => PlayGroup(lec)));
        AddNotebookCourseItems(b, items);
        items.Add(Sep());
        items.Add(MenuItem("➕  سبورة جديدة…", () => NewBoardDialog(null, _library.ShelfOf(b))));
        items.Add(Sep());
        items.Add(MenuItem("✏  إعادة تسمية…", () => RenameShelfItem(b), "F2"));
        items.Add(AppearanceMenuItem(b));
        AddNotebookUnlinkItem(b, items);
        items.Add(Sep());
        items.Add(ShelfMoveMenu(b));
        if (b.InkCount > 0) items.Add(SubMenuOf("↺  نسخ الشرح (حفظ/رجوع)", InkVersionItems(b)));
        items.Add(SubMenuOf("📤  صدّر",
            MenuItem("📤  كل الصفحات PDF…", () => BoardExportFromMenu(b, "all", false)),
            MenuItem("📨  أرسل إلى الطلاب (PDF جاهز للصق في المحادثة)…", () => BoardExportFromMenu(b, "all", true))));
        items.Add(MenuItem("📂  افتح مجلد السبورات", () => OpenInExplorer(b.LocalPath)));
        items.Add(Sep());
        items.Add(MenuItem("🗑  أزل السبورة من الرف (لا يُحذف الملف)", () => DeleteShelfItem(b), "Delete"));
    }

    private Book? _boardExportOnOpen;
    private (string Which, bool Send) _boardExportArgs;

    private void BoardExportFromMenu(Book b, string which, bool send)
    {
        if (ReaderShown && _currentBook == b) { _ = _reader?.BoardExportAsync(which, send); return; }
        _boardExportOnOpen = b; _boardExportArgs = (which, send);
        OpenBook(b);
    }
}

/// <summary>
/// الدفاتر وقائمة «السبورة»: الدفتر سبورة بمقاطع ملونة وصفحات A4 (نفس القارئ والشرح والتصدير والمزامنة)
/// في رف «دفاتري». وقائمة «السبورة» في الشريط العلوي هي المكان الوحيد لأوامر السبورات والدفاتر فيه.
/// </summary>
internal partial class MainForm
{
    private const string NotebooksShelfKind = "notebooks";
    private const string NotebooksFolderName = "دفاتري";
    private string NotebooksDir => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_libraryPath)) ?? ".", NotebooksFolderName);
    private ToolStripMenuItem _boardMenu = null!, _boardQuick = null!;
    private static readonly string[] SectionColors = { "#1971c2", "#e03131", "#2f9e44", "#f08c00", "#7048e8", "#0c8599", "#d6336c", "#5c940d" };

    private Shelf NotebooksShelf()
    {
        var s = _library.Shelves.FirstOrDefault(x => x.Kind == NotebooksShelfKind);
        if (s != null) return s;
        // مباشرةً (مش AddShelf): AddShelf بيقلب اللوحة الجانبية لـ«الكتب» — ودفتر الدورة بيتعمل من شجرة الدورات
        s = new Shelf { Name = NotebooksFolderName, Kind = NotebooksShelfKind, IconKey = "notebook" };
        s.TouchInfo();
        _library.Shelves.Add(s);
        MarkDirty();
        if (_shelfMode) RebuildShelf();
        return s;
    }

    /// <summary>للفحص: اسم الدفتر وخلفيته من غير شباك.</summary>
    internal (string Name, int Paper)? SmokeNotebookChoice;
    private static readonly (string Bg, string Pat, string Name)[] NotebookPapers =
        { ("white", "lines", "أبيض بسطور"), ("cream", "lines", "ورق كريمي بسطور"), ("white", "grid", "مربعات (رياضيات)"), ("white", "none", "أبيض فارغ") };

    /// <summary>دفتر جديد: مقطع أول وصفحة A4 أولى.</summary>
    internal Book? NewNotebookDialog()
    {
        if (!EnsureOwnLibrary()) return null;
        string name = "دفتر " + DateTime.Now.ToString("d MMMM");
        int paper = 0;
        string section = "المقطع الأول";
        if (SmokeNotebookChoice is { } sc) (name, paper) = sc;
        else
        {
            using var kit = new FormKit("دفتر جديد", 520);
            var nameBox = kit.Row("اسم الدفتر", FormKit.Style(new TextBox { Text = name, RightToLeft = RightToLeft.Yes }));
            var secBox = kit.Row("أول مقطع", FormKit.Style(new TextBox { Text = section, RightToLeft = RightToLeft.Yes }));
            var paperBox = kit.Row("الورق", FormKit.Style(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }));
            foreach (var x in NotebookPapers) paperBox.Items.Add(x.Name);
            paperBox.SelectedIndex = 0;
            kit.Note("الدفتر صفحات A4 مثل الكراسة، مقسّمة إلى مقاطع (مادة أو فصل أو وحدة). تضيف المقاطع والصفحات وتسمّيها وترتّبها من العمود الجانبي.", 40, Theme.Muted);
            kit.Buttons("افتح الدفتر");
            if (SmokeShowDialog(kit, "notebook-new")) return null;
            if (kit.Show(this) != DialogResult.OK) return null;
            name = string.IsNullOrWhiteSpace(nameBox.Text) ? name : nameBox.Text.Trim();
            if (!string.IsNullOrWhiteSpace(secBox.Text)) section = secBox.Text.Trim();
            paper = paperBox.SelectedIndex;
        }
        var b = CreateNotebookBook(name, section, paper);
        OpenBook(b);
        return b;
    }

    /// <summary>ملف دفتر جديد (مقطع أول وصفحة A4) في «دفاتري» وعنصره في الرف (من غير ما يتفتح).</summary>
    private Book CreateNotebookBook(string name, string section, int paper, Shelf? shelf = null) =>
        CreateNotebookBook(name, new[] { (section, (string?)null) }, paper, shelf);

    /// <summary>
    /// دفتر جديد بمقاطعه (لكل مقطع صفحة A4 أولى). <c>Lec</c> = رقم المحاضرة لمقطع محاضرة في دفتر دورة
    /// (يُكتب في المقطع نفسه ["lec"] فيعرف «مسار» مقطع كل محاضرة حتى لو غيّرت اسمه).
    /// </summary>
    private Book CreateNotebookBook(string name, IReadOnlyList<(string Name, string? Lec)> sectionList, int paper, Shelf? shelf = null)
    {
        var (bg, pat, _) = NotebookPapers[Math.Clamp(paper, 0, NotebookPapers.Length - 1)];
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var sections = new JsonArray();
        var pageList = new JsonArray();
        if (sectionList.Count == 0) sectionList = new[] { ("المقطع الأول", (string?)null) };
        string first = "";
        for (int i = 0; i < sectionList.Count; i++)
        {
            string sid = "s" + Guid.NewGuid().ToString("N")[..8];
            if (i == 0) first = sid;
            var sec = new JsonObject { ["id"] = sid, ["name"] = sectionList[i].Name, ["color"] = SectionColors[i % SectionColors.Length] };
            if (sectionList[i].Lec is { } lec) sec["lec"] = lec;
            sections.Add(sec);
            pageList.Add(new JsonObject
            {
                ["id"] = "p" + Guid.NewGuid().ToString("N")[..10], ["w"] = 595, ["h"] = 842, ["bg"] = bg, ["pat"] = pat, ["name"] = "", ["sec"] = sid, ["d"] = now
            });
        }
        var meta = new JsonObject
        {
            ["v"] = 1, ["kind"] = "notebook", ["title"] = name, ["u"] = now, ["sec"] = first,
            ["sections"] = sections,
            ["pages"] = pageList
        };
        string safe = NotesExporter.SafeFileName(name, "دفتر");
        Directory.CreateDirectory(NotebooksDir);
        string file = Path.Combine(NotebooksDir, safe + BookFiles.NotebookExtension);
        for (int i = 2; File.Exists(file); i++) file = Path.Combine(NotebooksDir, $"{safe} ({i}){BookFiles.NotebookExtension}");
        File.WriteAllText(file, meta.ToJsonString(), new UTF8Encoding(false));
        Checkpoint("دفتر جديد");
        var b = new Book { Title = name, Path = file, LocalPath = file, ShelfId = (shelf ?? NotebooksShelf()).Id, IconKey = "notebook", PageCount = pageList.Count };
        b.TouchInfo();
        _library.Books.Add(b);
        MarkDirty();
        RebuildShelf();
        return b;
    }

    /// <summary>
    /// مقطع جديد في دفتر موجود (بصفحته الأولى، بنفس ورق آخر صفحة) ويصير المقطع المفتوح — يرجّع رقمه.
    /// الدفتر مقفول هنا (الملف نفسه)؛ لو مفتوح في القارئ يتضاف من جوّه (عشان ما يكتبش القارئ فوقه).
    /// </summary>
    private string? AddNotebookSectionToFile(Book nb, string name, string? lec = null, IReadOnlyList<string>? lectureOrder = null)
    {
        try
        {
            if (JsonNode.Parse(File.ReadAllText(nb.LocalPath)) is not JsonObject meta || meta["pages"] is not JsonArray pages) return null;
            if (meta["sections"] is not JsonArray sections) { sections = new JsonArray(); meta["sections"] = sections; }
            var last = pages.OfType<JsonObject>().LastOrDefault();
            string sid = "s" + Guid.NewGuid().ToString("N")[..8];
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var sec = new JsonObject { ["id"] = sid, ["name"] = name, ["color"] = SectionColors[sections.Count % SectionColors.Length] };
            if (lec != null) sec["lec"] = lec;
            sections.Insert(Math.Clamp(LectureSectionIndex(sections, lec, lectureOrder), 0, sections.Count), sec);
            pages.Add(new JsonObject
            {
                ["id"] = "p" + Guid.NewGuid().ToString("N")[..10], ["w"] = last?["w"]?.DeepClone() ?? 595, ["h"] = last?["h"]?.DeepClone() ?? 842,
                ["bg"] = last?["bg"]?.DeepClone() ?? "white", ["pat"] = last?["pat"]?.DeepClone() ?? "lines", ["name"] = "", ["sec"] = sid, ["d"] = now
            });
            meta["sec"] = sid;
            meta["u"] = now;
            string tmp = nb.LocalPath + ".tmp";
            File.WriteAllText(tmp, meta.ToJsonString(), new UTF8Encoding(false));
            File.Replace(tmp, nb.LocalPath, null, ignoreMetadataErrors: true);
            nb.PageCount = pages.Count;
            nb.LastPage = 1;
            nb.TouchInfo();
            MarkPositionDirty();
            return sid;
        }
        catch (Exception ex) { Log.Error("notebook section", ex); return null; }
    }

    private IEnumerable<Book> RecentBoards(bool notebooks, int n = 8) =>
        _library.Books.Where(b => b.IsBoard && b.IsNotebook == notebooks && File.Exists(b.LocalPath))
            .OrderByDescending(b => b.LastOpenedUtc ?? b.AddedUtc).Take(n);

    /// <summary>زرار «سبورة» في الشريط العلوي: آخر سبورة، أو سبورة جديدة لو مفيش.</summary>
    internal void OpenLastBoardOrNew()
    {
        if (!EnsureLibrary()) return;
        if (RecentBoards(false, 1).FirstOrDefault() is { } b) OpenBook(b); else NewBoardDialog(SelectedGroup());
    }

    private void ShowNotebooksShelf()
    {
        var shelf = NotebooksShelf();
        RebuildTree();
        if (_split.Panel2Collapsed) ToggleSidePanel();
        ShowShelf(true);
        if (ShelfNodeOf(shelf) is { } n) { n.Expand(); SelectShelfItem(shelf); }
    }

    /// <summary>
    /// قائمة «السبورة» (هي نفسها من زر «سبورة» في الشريط الجانبي): مجموعات بعناوين —
    /// السبورات · الدفاتر · أدوات الشرح (العرض والأقلام والتسجيل ومعمل الكود). وآخر السبورات والدفاتر بتتحدّث كل ما تتفتح.
    /// </summary>
    private ToolStripMenuItem RecentBoardsMenu(string text, bool notebooks)
    {
        var host = SubMenu(text);
        var list = HasLibrary ? RecentBoards(notebooks).ToList() : new List<Book>();
        if (list.Count == 0) host.DropDownItems.Add(new ToolStripMenuItem("(لا يوجد بعد)") { Enabled = false, ForeColor = Theme.Muted });
        foreach (var b in list) { var bb = b; host.DropDownItems.Add(Item((notebooks ? "📓  " : "🧑‍🏫  ") + (b.Title.Length > 45 ? b.Title[..45] + "…" : b.Title), () => OpenBook(bb))); }
        return host;
    }

    internal List<ToolStripItem> BoardMenuItems()
    {
        var items = new List<ToolStripItem>();
        void Head(string text) => items.Add(new ToolStripLabel(text) { ForeColor = Theme.Muted, Font = new Font(SystemFonts.MenuFont ?? Font, FontStyle.Bold) });
        ToolStripMenuItem Recent(string text, bool notebooks) => RecentBoardsMenu(text, notebooks);
        var g = HasLibrary ? SelectedGroup() : null;
        var lecture = Item(g != null ? $"➕  سبورة للمحاضرة «{(g.Name.Length > 30 ? g.Name[..30] + "…" : g.Name)}»…" : "➕  سبورة للمحاضرة المحددة… (اختر محاضرة أولًا)",
            () => { if (SelectedGroup() is { } sg) OpenLectureBoard(sg); });
        lecture.Enabled = g != null;

        Head("السبورات");
        items.Add(Item("➕  سبورة جديدة…", () => NewBoardDialog(SelectedGroup()), Keys.Control | Keys.Alt | Keys.B));
        items.Add(lecture);
        items.Add(Recent("🕘  آخر السبورات", false));
        items.Add(Item("📂  كل السبورات (رف «سبوراتي»)", () => { if (EnsureLibrary()) ShowBoardsShelf(); }));
        items.Add(new ToolStripSeparator());   // الدفاتر لها قائمتها «الدفاتر» وزرارها في الشريط الجانبي
        Head("أدوات الشرح");
        items.Add(Item("📽  عرض PowerPoint…", () => AddPresentationsDialog(SelectedShelfContext()), display: "Ctrl+Shift+P"));
        items.Add(Item("🖊  أقلام على الشاشة (فوق أي برنامج)", ToggleScreenInk, display: "Ctrl+Shift+F8"));
        items.Add(Item(Recording ? "⏹  أوقف التسجيل واحفظه" : "⏺  سجّل شرح (الشاشة والكاميرا والصوت)…",
            () => { if (Recording) _ = StopRecordingAsync(save: true); else StartRecordingDialog(SelectedGroup()); }, display: "Ctrl+Shift+F9"));
        items.Add(Item("💻  معمل الكود…", () => OpenCodeLab(""), Keys.Control | Keys.L));
        return items;
    }

    private ToolStripMenuItem BuildBoardMenu()
    {
        var m = new ToolStripMenuItem("السبورة") { ForeColor = Theme.Text };
        m.DropDownItems.AddRange(BoardMenuItems().ToArray());
        m.DropDownOpening += (_, _) =>
        {
            var old = m.DropDownItems.Cast<ToolStripItem>().ToList();
            m.DropDownItems.Clear();
            m.DropDownItems.AddRange(BoardMenuItems().ToArray());
            foreach (var o in old) o.Dispose();
        };
        return m;
    }
}
