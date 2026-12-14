using System.Text.Json.Nodes;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// فحوص «دفتر الدورة» (CN-01..06): الربط يُحفظ ويُدمج بين الأجهزة، دفتر جديد بمقطع لكل محاضرة بترتيبها،
/// أوامر الدورة والمحاضرة وقائمة «الدفاتر»، الفتح على مقطع محاضرة والدفتر مفتوح (ومحاضرة جديدة يتضاف مقطعها في مكانها)،
/// والفتح والدفتر مقفول، والربط بدفتر موجود وفك الربط.
/// </summary>
internal sealed partial class MainForm
{
    private void RunCourseNotebookChecks(Action<string, string, Func<string?>> A, string dir)
    {
        static bool Until(Func<bool> c, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (c()) return true; Application.DoEvents(); Thread.Sleep(15); } return c(); }
        static List<string> Texts(Action<ToolStripItemCollection> build)
        {
            using var m = new ContextMenuStrip();
            build(m.Items);
            var all = new List<string>();
            void Walk(ToolStripItemCollection items) { foreach (ToolStripItem i in items) { all.Add(i.Text ?? ""); if (i is ToolStripMenuItem mi) Walk(mi.DropDownItems); } }
            Walk(m.Items);
            return all;
        }
        string? Js(string script)
        {
            if (_reader?.Web.CoreWebView2 == null) return null;
            var t = _reader.Web.CoreWebView2.ExecuteScriptAsync(script);
            return Until(() => t.IsCompleted, 10_000) && !t.IsFaulted ? UdemyWeb.Unwrap(t.Result) ?? t.Result : null;
        }
        static JsonArray? SectionsIn(Book b) { try { return (JsonNode.Parse(File.ReadAllText(b.LocalPath)) as JsonObject)?["sections"] as JsonArray; } catch { return null; } }
        static string Lecs(JsonArray? secs) => secs == null ? "؟" : string.Join(",", secs.Select(x => (string?)x?["lec"] ?? "-"));
        string? Run(Func<Task<string?>> f) { var t = f(); return Until(() => t.IsCompleted, 40_000) && !t.IsFaulted ? t.Result : null; }

        var made = new List<Book>();
        var topic = new Topic { Name = "فحص دفتر الدورة" };
        var course = new Course { Name = "C# Advanced — Eng. Doaa Amin", TopicId = topic.Id };
        var l1 = new LectureGroup { Name = "01 Generics" };
        var l2 = new LectureGroup { Name = "02 Delegates" };
        var l3 = new LectureGroup { Name = "03 LINQ" };
        course.Groups.AddRange(new[] { l1, l2, l3 });
        _library.Topics.Add(topic);
        _library.Courses.Add(course);
        Book? nb = null;
        bool panelWas = !_split.Panel2Collapsed, shelfWas = _shelfMode;
        string sideViewWas = _settings.SideView;
        bool hadShelf = _library.Shelves.Any(s => s.Kind == NotebooksShelfKind);
        try
        {
            A("CN-01", "ربط الدفتر بالدورة يُحفظ في ملف المكتبة ويصل للجهاز الآخر بالدمج (ومعه ربط المخطط/السبورة بالمحاضرة)", () =>
            {
                var lib = new CourseLibrary();
                var b = new Book { Title = "دفتر", Path = @"C:\x\a.mpnb", CourseId = "c1", LectureId = "g1" };
                lib.Books.Add(b);
                var back = Storage.FromJson(Storage.Serialize(lib), Path.Combine(dir, "cn" + Storage.LibraryExtension));
                if (back.Books.FirstOrDefault()?.CourseId != "c1") return "لم يُحفظ في الملف";
                var local = new Book { Id = b.Id, Title = "دفتر", Path = b.Path };
                var remote = new Book { Id = b.Id, Title = "دفتر", Path = b.Path, CourseId = "c1", LectureId = "g1", InfoUpdatedUtc = DateTime.UtcNow.AddMinutes(1) };
                LibrarySync.MergeBook(local, remote);
                if (local.CourseId != "c1" || local.LectureId != "g1") return $"الدمج: course={local.CourseId ?? "null"} lecture={local.LectureId ?? "null"}";
                return null;
            });

            A("CN-02", "«➕ دفتر خاص بهذه الدورة»: الشباك، ثم دفتر في «دفاتري» بمقطع لكل محاضرة بأسمائها وترتيبها، ويُفتح", () =>
            {
                if (Texts(i => BuildCourseMenu(course, i)) is var cm && !cm.Any(t => t.StartsWith("➕  دفتر خاص بهذه الدورة"))) return "قائمة الدورة بدون «دفتر خاص»: " + string.Join(" | ", cm);
                if (!Texts(i => BuildGroupMenu(l2, i)).Any(t => t.StartsWith("➕  دفتر للدورة"))) return "قائمة المحاضرة بدون «دفتر للدورة»";
                SmokeDialogShots = true;
                try { NewCourseNotebookDialog(course); } finally { SmokeDialogShots = false; }
                if (NotebookOf(course) != null) return "الشباك وحده أنشأ دفترًا";
                SmokeCourseNotebookChoice = ("دفتر — C# Advanced", 0, true);
                try { nb = NewCourseNotebookDialog(course); } finally { SmokeCourseNotebookChoice = null; }
                if (nb == null) return "لم يُنشأ";
                made.Add(nb);
                if (NotebookOf(course) != nb || nb.CourseId != course.Id || !nb.IsNotebook) return "الربط";
                if (_shelfMode != shelfWas) return "اللوحة الجانبية انقلبت لـ«الكتب»";
                if (_library.ShelfOf(nb)?.Kind != NotebooksShelfKind) return "ليس في «دفاتري»";
                var secs = SectionsIn(nb);
                if (Lecs(secs) != $"{l1.Id},{l2.Id},{l3.Id}") return "المقاطع: " + Lecs(secs);
                if (secs!.Select(x => (string?)x?["name"]).SequenceEqual(new[] { "01 Generics", "02 Delegates", "03 LINQ" }) is false) return "أسماء المقاطع";
                if (nb.PageCount != 3) return "الصفحات " + nb.PageCount;
                if (ReaderPane.Available && !Until(() => ReaderShown && _currentBook == nb, 20_000)) return "لم يُفتح";
                return null;
            });

            A("CN-03", "القوائم: «📓 دفتر الدورة» مع تشغيل الدورة، «📓 مقطعها في دفتر الدورة» في المحاضرة، وربط/فك ربط، وقائمة «الدفاتر» فيها دفتر الدورة الحالية", () =>
            {
                if (nb == null) return "لا دفتر";
                var cm = Texts(i => BuildCourseMenu(course, i));
                if (cm.Count < 2 || !cm[1].StartsWith("📓  دفتر الدورة")) return "قائمة الدورة: " + string.Join(" | ", cm.Take(3));
                if (cm.Any(t => t.StartsWith("➕  دفتر خاص"))) return "«دفتر خاص» بقي بعد الإنشاء";
                if (!cm.Any(t => t.StartsWith("🔗  دفتر الدورة")) || !cm.Any(t => t.StartsWith("✂  فك ربط الدفتر"))) return "قائمة الربط";
                var gm = Texts(i => BuildGroupMenu(l2, i));
                if (!gm.Any(t => t.StartsWith("📓  مقطعها في دفتر الدورة")) || gm.Any(t => t.StartsWith("➕  دفتر للدورة"))) return "قائمة المحاضرة: " + string.Join(" | ", gm);
                var nm = Texts(i => BuildBoardMenu(nb, i));
                if (!nm.Any(t => t.StartsWith("▶  شغّل دورته")) || !nm.Any(t => t.StartsWith("✂  فك ربطه بالدورة"))) return "قائمة الدفتر على الرف";
                RebuildTree();
                if (NodeOf(l2) is { } n) _tree.SelectedNode = n;
                var top = NotebookMenuItems().OfType<ToolStripMenuItem>().Select(i => i.Text ?? "").ToList();
                if (!top.Any(t => t.Contains("دفتر الدورة") && t.Contains("02 Delegates"))) return "قائمة «الدفاتر»: " + string.Join(" | ", top);
                return null;
            });

            A("CN-04", "والدفتر مفتوح: «مقطعها في دفتر الدورة» يفتح مقطع المحاضرة، ومحاضرة جديدة يتضاف مقطعها في مكانها بين المقاطع ويُحفظ", () =>
            {
                if (nb == null) return "لا دفتر";
                if (!ReaderPane.Available) return null;   // القارئ غير موجود في هذه النسخة
                if (!Until(() => ReaderShown && _currentBook == nb && Js("String(!!masar.boardTest().nb())") == "true", 20_000)) return "الدفتر غير مفتوح";
                string? sec = Run(() => OpenCourseNotebookAsync(course, l2));
                if (sec == null) return "لا مقطع";
                if (!Until(() => Js("masar.boardTest().section().lec") == l2.Id, 5_000)) return "المقطع المفتوح: " + Js("masar.boardTest().section().name");
                var l15 = new LectureGroup { Name = "01b Constraints" };
                course.Groups.Insert(1, l15);
                sec = Run(() => OpenCourseNotebookAsync(course, l15));
                if (sec == null) return "لم يُضف مقطع المحاضرة الجديدة";
                string order = Js("masar.boardTest().meta.sections.map(s=>s.lec).join(',')") ?? "";
                if (order != $"{l1.Id},{l15.Id},{l2.Id},{l3.Id}") return "الترتيب في الدفتر: " + order;
                if (Js("masar.boardTest().section().name") != "01b Constraints") return "المقطع الجديد غير مفتوح";
                if (!Until(() => Lecs(SectionsIn(nb)) == $"{l1.Id},{l15.Id},{l2.Id},{l3.Id}", 10_000)) return "لم يُحفظ في الملف: " + Lecs(SectionsIn(nb));
                // نفس المحاضرة مرة ثانية: نفس المقطع (لا يتكرر)
                if (Run(() => OpenCourseNotebookAsync(course, l15)) != sec || Js("String(masar.boardTest().meta.sections.length)") != "4") return "تكرر المقطع";
                Until(() => false, 800);
                SaveSmokeShot(this, "course-notebook");
                return null;
            });

            A("CN-05", "والدفتر مقفول: الفتح من المحاضرة يكتب مقطعها في الملف ثم يفتحه عليه", () =>
            {
                if (nb == null) return "لا دفتر";
                GoHome();
                if (!Until(() => !ReaderShown, 10_000)) return "لم يُقفل";
                Until(() => false, 800);   // آخر حفظ للدفتر من القارئ
                string? sec = Run(() => OpenCourseNotebookAsync(course, l3));
                if (sec == null) return "لا مقطع";
                if ((string?)(JsonNode.Parse(File.ReadAllText(nb.LocalPath)) as JsonObject)?["sec"] != sec) return "لم يُكتب في الملف";
                if (!ReaderPane.Available) return null;
                if (!Until(() => ReaderShown && _currentBook == nb && Js("masar.boardTest().section().lec") == l3.Id, 20_000)) return "فُتح على: " + Js("masar.boardTest().section().name");
                return null;
            });

            A("CN-06", "ربط دفتر موجود بالدورة يفك ربط القديم، وفك الربط يرجّع «➕ دفتر خاص» ويبقي الدفتر في «دفاتري»", () =>
            {
                if (nb == null) return "لا دفتر";
                GoHome();
                var other = CreateNotebookBook("دفتر قديم للفحص", "المقطع الأول", 0);
                made.Add(other);
                LinkNotebookToCourse(other, course);
                if (NotebookOf(course) != other || nb.CourseId != null) return "الربط بدفتر موجود";
                LinkNotebookToCourse(other, null);
                if (NotebookOf(course) != null || other.CourseId != null) return "فك الربط";
                if (!_library.Books.Contains(other) || !File.Exists(other.LocalPath)) return "الدفتر اختفى";
                if (!Texts(i => BuildCourseMenu(course, i)).Any(t => t.StartsWith("➕  دفتر خاص"))) return "«دفتر خاص» لم يرجع";
                return null;
            });
        }
        finally
        {
            SmokeCourseNotebookChoice = null;
            SmokeDialogShots = false;
            if (_currentBook is { } cb && made.Contains(cb)) GoHome();
            foreach (var x in made)
            {
                _library.Books.Remove(x);
                try { if (File.Exists(x.LocalPath)) File.Delete(x.LocalPath); } catch { }
            }
            if (!hadShelf) _library.Shelves.RemoveAll(s => s.Kind == NotebooksShelfKind && !_library.Books.Any(x => x.ShelfId == s.Id));
            _library.Courses.Remove(course);
            _library.Topics.Remove(topic);
            RebuildTree();
            if (panelWas == _split.Panel2Collapsed) ToggleSidePanel();
            RebuildShelf();
            if (_shelfMode != shelfWas && !IsLessonLibrary) ShowShelf(shelfWas);
            _settings.SideView = sideViewWas;
        }
    }
}
