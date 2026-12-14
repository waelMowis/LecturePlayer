using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// دفتر الدورة: دفتر واحد خاص بكل دورة (<see cref="Book.CourseId"/>)، فيه مقطع لكل محاضرة بترتيب المحاضرات
/// (المقطع يحمل رقم محاضرته ["lec"]، فيبقى لها حتى لو تغيّر اسمه أو اسمها).
/// يُفتح من قائمة الدورة، ومن قائمة المحاضرة على مقطعها، ومن قائمة «الدفاتر» على مقطع المحاضرة التي تُشغَّل الآن.
/// الدفتر نفسه دفتر عادي في رف «دفاتري» (نفس القارئ والشرح والتصدير والمزامنة).
/// </summary>
internal partial class MainForm
{
    /// <summary>للفحص: اختيارات «دفتر للدورة» من غير شباك (الاسم، الورق، مقطع لكل محاضرة).</summary>
    internal (string Name, int Paper, bool PerLecture)? SmokeCourseNotebookChoice;

    /// <summary>دفتر الدورة (لو موجود وملفه موجود).</summary>
    private Book? NotebookOf(Course c) =>
        _library.Books.FirstOrDefault(b => b.CourseId == c.Id && b.IsNotebook && File.Exists(b.LocalPath));

    /// <summary>الدورة اللي الدفتر خاص بيها (أو null).</summary>
    private Course? CourseOfNotebook(Book b) =>
        b.CourseId == null ? null : _library.Courses.FirstOrDefault(c => c.Id == b.CourseId);

    private static string NbShort(string s, int n = 30) => s.Length > n ? s[..n] + "…" : s;

    /// <summary>مكان مقطع محاضرة جديد: بعد آخر مقطع لمحاضرة قبلها، وإلا قبل أول مقطع لمحاضرة بعدها، وإلا في الآخر.</summary>
    private static int LectureSectionIndex(JsonArray sections, string? lec, IReadOnlyList<string>? order)
    {
        if (lec == null || order == null) return sections.Count;
        int me = IndexOf(order, lec);
        if (me < 0) return sections.Count;
        int after = -1, before = -1;
        for (int i = 0; i < sections.Count; i++)
        {
            if ((string?)sections[i]?["lec"] is not { } l) continue;
            int k = IndexOf(order, l);
            if (k < 0) continue;
            if (k < me) after = i;
            else if (k > me && before < 0) before = i;
        }
        return after >= 0 ? after + 1 : before >= 0 ? before : sections.Count;

        static int IndexOf(IReadOnlyList<string> list, string id) { for (int i = 0; i < list.Count; i++) if (list[i] == id) return i; return -1; }
    }

    /// <summary>
    /// «دفتر خاص بهذه الدورة»: اسمه وورقه، ومقطع لكل محاضرة (اختياري) — ثم يُفتح.
    /// لو للدورة دفتر بالفعل يُفتح هو. <paramref name="at"/> = المحاضرة اللي يُفتح على مقطعها.
    /// </summary>
    internal Book? NewCourseNotebookDialog(Course c, LectureGroup? at = null)
    {
        if (!EnsureOwnLibrary()) return null;
        if (NotebookOf(c) is { } have) { OpenCourseNotebook(c, at); return have; }
        string name = "دفتر — " + c.Name;
        int paper = 0;
        bool perLecture = c.Groups.Count > 0;
        if (SmokeCourseNotebookChoice is { } sc) (name, paper, perLecture) = sc;
        else
        {
            using var kit = new FormKit("دفتر خاص بالدورة", 560);
            kit.Note($"دفتر لدورة «{NbShort(c.Name, 40)}» وحدها: يُفتح من قائمة الدورة ومن كل محاضرة فيها، ومن قائمة «الدفاتر» أثناء المشاهدة.", 44, Theme.Muted);
            var nameBox = kit.Row("اسم الدفتر", FormKit.Style(new TextBox { Text = name, RightToLeft = RightToLeft.Yes }));
            var paperBox = kit.Row("الورق", FormKit.Style(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }));
            foreach (var x in NotebookPapers) paperBox.Items.Add(x.Name);
            paperBox.SelectedIndex = 0;
            var per = kit.Row("المقاطع", new ToggleSwitch { Text = $"مقطع لكل محاضرة ({c.Groups.Count})", Checked = perLecture });
            per.Enabled = c.Groups.Count > 0;
            kit.Note("بدونها يبدأ الدفتر بمقطع «ملاحظات الدورة»، ويُضاف مقطع كل محاضرة أول مرة تفتح الدفتر منها.", 44, Theme.Muted);
            kit.Buttons("أنشئ الدفتر وافتحه");
            if (SmokeShowDialog(kit, "course-notebook-new")) return null;
            if (kit.Show(this) != DialogResult.OK) return null;
            name = string.IsNullOrWhiteSpace(nameBox.Text) ? name : nameBox.Text.Trim();
            paper = paperBox.SelectedIndex;
            perLecture = per.Checked && c.Groups.Count > 0;
        }
        var sections = perLecture
            ? c.Groups.Select(g => (g.Name.Trim().Length > 0 ? g.Name.Trim() : "محاضرة", (string?)g.Id)).ToList()
            : new List<(string, string?)> { ("ملاحظات الدورة", null) };
        var b = CreateNotebookBook(name, sections, paper);
        b.CourseId = c.Id;
        b.TouchInfo();
        MarkDirty();
        Log.Info($"course notebook: new for course {c.Id} ({sections.Count} sections)");
        OpenCourseNotebook(c, at);
        return b;
    }

    /// <summary>يفتح دفتر الدورة — على مقطع <paramref name="lec"/> لو محددة (ويُضاف مقطعها لو مش موجود). مفيش دفتر = شباك «دفتر للدورة».</summary>
    internal async void OpenCourseNotebook(Course c, LectureGroup? lec = null)
    {
        try { await OpenCourseNotebookAsync(c, lec); }
        catch (Exception ex) { Log.Error("course notebook", ex); ShowStatus("تعذّر فتح دفتر الدورة", 4); }
    }

    internal async Task<string?> OpenCourseNotebookAsync(Course c, LectureGroup? lec = null)
    {
        if (!EnsureLibrary()) return null;
        var nb = NotebookOf(c);
        if (nb == null) { NewCourseNotebookDialog(c, lec); return null; }
        string? section = null;
        bool shown = ReaderShown && _currentBook == nb && _reader != null;
        if (lec != null)
        {
            var order = c.Groups.Select(g => g.Id).ToList();
            if (shown)
            {
                var r = await _reader!.EvalAsync($"masar.nbLectureSection({JsonSerializer.Serialize(lec.Id)}, {JsonSerializer.Serialize(lec.Name)}, {JsonSerializer.Serialize(order)})");
                try { section = r == null ? null : JsonSerializer.Deserialize<string>(r) is { Length: > 0 } id ? id : null; } catch { section = null; }
            }
            else section = SelectLectureSectionInFile(nb, lec, order);
            if (section == null) Log.Info("course notebook: lecture section not set");
        }
        if (!shown)
        {
            if (lec != null) nb.LastPage = 1;
            OpenBook(nb);
        }
        ShowStatus(lec != null ? $"📓 دفتر الدورة — مقطع «{NbShort(lec.Name, 40)}»" : $"📓 دفتر الدورة «{NbShort(c.Name, 40)}»", 4);
        return section;
    }

    /// <summary>الدفتر مقفول: مقطع المحاضرة يصير المفتوح في الملف نفسه (ويُضاف لو مش موجود) — يرجّع رقمه.</summary>
    private string? SelectLectureSectionInFile(Book nb, LectureGroup lec, IReadOnlyList<string> order)
    {
        try
        {
            if (JsonNode.Parse(File.ReadAllText(nb.LocalPath)) is not JsonObject meta) return null;
            if (meta["sections"] is JsonArray sections
                && sections.OfType<JsonObject>().FirstOrDefault(s => (string?)s["lec"] == lec.Id) is { } sec && (string?)sec["id"] is { } sid)
            {
                if ((string?)meta["sec"] != sid)
                {
                    meta["sec"] = sid;
                    meta["u"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    string tmp = nb.LocalPath + ".tmp";
                    File.WriteAllText(tmp, meta.ToJsonString(), new UTF8Encoding(false));
                    File.Replace(tmp, nb.LocalPath, null, ignoreMetadataErrors: true);
                }
                return sid;
            }
            return AddNotebookSectionToFile(nb, lec.Name.Trim().Length > 0 ? lec.Name.Trim() : "محاضرة", lec.Id, order);
        }
        catch (Exception ex) { Log.Error("course notebook section", ex); return null; }
    }

    /// <summary>يربط دفترًا موجودًا بالدورة (أو يفك الربط لو <paramref name="c"/> = null). الدفتر القديم للدورة يتفك ربطه.</summary>
    private void LinkNotebookToCourse(Book nb, Course? c)
    {
        Checkpoint(c != null ? "اربط الدفتر بالدورة" : "فكّ ربط دفتر الدورة");
        if (c != null)
            foreach (var old in _library.Books.Where(b => b != nb && b.CourseId == c.Id).ToList()) { old.CourseId = null; old.TouchInfo(); }
        nb.CourseId = c?.Id;
        nb.TouchInfo();
        MarkDirty();
        if (_shelfMode) RefreshBookRows(nb);
        ShowStatus(c != null ? $"🔗 «{NbShort(nb.Title)}» صار دفتر دورة «{NbShort(c.Name)}»" : $"فُكّ ربط «{NbShort(nb.Title)}» بدورته (الدفتر باقٍ في «دفاتري»)", 5);
    }

    // =====================================================================
    //  القوائم
    // =====================================================================

    /// <summary>في قائمة الدورة (مع التشغيل): دفترها لو موجود.</summary>
    private ToolStripMenuItem? CourseNotebookOpenItem(Course c) =>
        NotebookOf(c) is { } nb ? MenuItem($"📓  دفتر الدورة «{NbShort(nb.Title)}»", () => OpenCourseNotebook(c)) : null;

    /// <summary>في قسم الإضافة بقائمة الدورة: دفتر جديد لها (لو ملهاش).</summary>
    private ToolStripMenuItem? CourseNotebookAddItem(Course c) =>
        NotebookOf(c) == null ? MenuItem("➕  دفتر خاص بهذه الدورة (مقطع لكل محاضرة)…", () => NewCourseNotebookDialog(c)) : null;

    /// <summary>«📓 دفتر الدورة ▸»: ربط دفتر موجود / فك الربط (في قسم إعدادات الدورة).</summary>
    private ToolStripMenuItem? CourseNotebookLinkMenu(Course c)
    {
        var nb = NotebookOf(c);
        var others = _library.Books.Where(b => b.IsNotebook && b != nb && File.Exists(b.LocalPath))
            .OrderByDescending(b => b.LastOpenedUtc ?? b.AddedUtc).Take(15).ToList();
        if (nb == null && others.Count == 0) return null;
        var list = new List<ToolStripItem>();
        if (others.Count > 0)
        {
            var link = SubMenuOf(nb != null ? "🔁  بدّله بدفتر آخر" : "🔗  اربط بها دفترًا موجودًا");
            foreach (var o in others)
            {
                var oo = o;
                string tail = CourseOfNotebook(o) is { } oc && oc != c ? $"  (دفتر «{NbShort(oc.Name, 20)}»)" : "";
                link.DropDownItems.Add(MenuItem("📓  " + NbShort(o.Title, 40) + tail, () => LinkNotebookToCourse(oo, c)));
            }
            list.Add(link);
        }
        if (nb != null) list.Add(MenuItem("✂  فك ربط الدفتر بالدورة (يبقى في «دفاتري»)", () => LinkNotebookToCourse(nb, null)));
        return SubMenuOf("🔗  دفتر الدورة (ربط أو فك ربط)", list.ToArray());
    }

    /// <summary>في قائمة المحاضرة (مع التشغيل): مقطعها في دفتر الدورة لو للدورة دفتر.</summary>
    private ToolStripMenuItem? LectureNotebookOpenItem(LectureGroup g) =>
        _library.FindCourseOf(g) is { } c && NotebookOf(c) != null ? MenuItem("📓  مقطعها في دفتر الدورة", () => OpenCourseNotebook(c, g)) : null;

    /// <summary>في قسم الإضافة بقائمة المحاضرة: دفتر للدورة يفتح على مقطعها (لو الدورة ملهاش دفتر).</summary>
    private ToolStripMenuItem? LectureNotebookAddItem(LectureGroup g) =>
        _library.FindCourseOf(g) is { } c && NotebookOf(c) == null ? MenuItem("➕  دفتر للدورة (مقطع لكل محاضرة)…", () => NewCourseNotebookDialog(c, g)) : null;

    /// <summary>في قائمة «الدفاتر»: دفتر الدورة اللي بتتشغّل الآن، على مقطع المحاضرة.</summary>
    private ToolStripMenuItem CurrentCourseNotebookItem()
    {
        var g = HasLibrary ? CurrentLibraryGroup() ?? SelectedGroup() : null;
        var c = g != null ? _library.FindCourseOf(g) : HasLibrary ? SelectedCourse() : null;
        if (c == null)
        {
            var off = new ToolStripMenuItem("📓  دفتر الدورة الحالية") { ForeColor = Theme.Text, Enabled = false, ToolTipText = "شغّل محاضرة من دورة (أو حدّدها) أولًا" };
            return off;
        }
        var nb = NotebookOf(c);
        string text = nb != null
            ? (g != null ? $"📓  دفتر الدورة — مقطع «{NbShort(g.Name, 28)}»" : $"📓  دفتر الدورة «{NbShort(c.Name, 28)}»")
            : $"📓  دفتر خاص بدورة «{NbShort(c.Name, 28)}»…";
        return MenuItem(text, () => { if (NotebookOf(c) != null) OpenCourseNotebook(c, g); else NewCourseNotebookDialog(c, g); });
    }

    /// <summary>في قائمة الدفتر على الرف (مع الفتح): تشغيل دورته.</summary>
    private void AddNotebookCourseItems(Book b, ToolStripItemCollection items)
    {
        if (b.IsNotebook && CourseOfNotebook(b) is { } c) items.Add(MenuItem($"▶  شغّل دورته «{NbShort(c.Name)}»", () => PlayCourse(c)));
    }

    /// <summary>في قائمة الدفتر على الرف (مع إعادة التسمية): فك ربطه بدورته.</summary>
    private void AddNotebookUnlinkItem(Book b, ToolStripItemCollection items)
    {
        if (b.IsNotebook && CourseOfNotebook(b) != null) items.Add(MenuItem("✂  فك ربطه بالدورة (يبقى الدفتر)", () => LinkNotebookToCourse(b, null)));
    }
}
