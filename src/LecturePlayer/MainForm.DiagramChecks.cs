using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// فحوص «المخططات» (DG-01..DG-10): ملفات المحرر جنب البرنامج، القائمة المستقلة والزرار والاختصار والشريط الجانبي،
/// مخطط جديد في تبويبه، الحفظ التلقائي، التصدير (PNG و SVG و PDF والملف)، إرسال صورة لسبورة، الربط بمحاضرة،
/// الاختفاء والرجوع والإغلاق، فتح ملف .drawio من الويندوز، وإنه مايطلبش أي حاجة من النت.
/// </summary>
internal sealed partial class MainForm
{
    private void RunDiagramChecks(Action<string, string, Func<string?>> A, string dir)
    {
        static bool Until(Func<bool> c, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (c()) return true; Application.DoEvents(); Thread.Sleep(15); } return c(); }
        string? Eval(string js, int ms = 10_000)
        {
            if (_dgView?.Web.CoreWebView2 == null) return null;
            var t = _dgView.EvalForTest(js);
            return Until(() => t.IsCompleted, ms) && !t.IsFaulted ? UdemyWeb.Unwrap(t.Result) ?? t.Result : null;
        }
        void Shot(string name)
        {
            if (_dgView == null) return;
            try
            {
                string d = Path.Combine(Environment.CurrentDirectory, "smoke-shots");
                Directory.CreateDirectory(d);
                string file = Path.Combine(d, name + ".png");
                var t = _dgView.CaptureForTest(file);
                if (Until(() => t.IsCompleted, 8_000) && !t.IsFaulted && File.Exists(file))
                {
                    string b64 = Convert.ToBase64String(File.ReadAllBytes(file));
                    for (int i = 0, k = 0; i < b64.Length; i += 3000, k++)
                        Console.WriteLine($"SMOKESHOT {name}.png {k} {b64.Substring(i, Math.Min(3000, b64.Length - i))}");
                }
                // الشباك كله (التبويب والشريط الجانبي حوالين المخطط)
                var r = RectangleToScreen(ClientRectangle);
                using var screen = new Bitmap(r.Width, r.Height);
                using (var g = Graphics.FromImage(screen)) g.CopyFromScreen(r.Location, Point.Empty, r.Size);
                string wfile = Path.Combine(d, name + "-window.png");
                screen.Save(wfile, System.Drawing.Imaging.ImageFormat.Png);
                string wb64 = Convert.ToBase64String(File.ReadAllBytes(wfile));
                for (int i = 0, k = 0; i < wb64.Length; i += 3000, k++)
                    Console.WriteLine($"SMOKESHOT {name}-window.png {k} {wb64.Substring(i, Math.Min(3000, wb64.Length - i))}");
            }
            catch (Exception ex) { Console.WriteLine("SMOKE diagram shot: " + ex.Message); }
        }

        var made = new List<Book>();
        var topic = new Topic { Name = "فحص المخططات" };
        var course = new Course { Name = "ASP.NET Workshops — فحص", TopicId = topic.Id };
        var lec = new LectureGroup { Name = "المحاضرة 3" };
        course.Groups.Add(lec);
        string? oldSave = SmokeSavePath;
        var oldSize = Size;
        bool panelWas = !_split.Panel2Collapsed;
        bool shelfWas = _shelfMode;
        string sideViewWas = _settings.SideView;
        Book? b = null;
        try
        {
            A("DG-01", "ملفات «المخططات» جنب البرنامج (الصفحة والخط والمحرر والعربية)، وملف .drawio نوعه «مخطط» مش كتاب", () =>
            {
                foreach (string f in new[] { "diagrams.html", "ReadexPro.ttf", @"drawio\index.html", @"drawio\js\app.min.js", @"drawio\resources\dia_ar.txt", @"drawio\LICENSE.txt" })
                    if (!File.Exists(Path.Combine(DiagramView.Dir, f))) return "ملف ناقص: " + f;
                if (BookFiles.FormatOf(@"C:\x\a.drawio") != "diagram" || BookFiles.IsBookFile(@"C:\x\a.drawio") || !BookFiles.IsDiagramFile(@"C:\x\A.DRAWIO")) return "نوع الملف";
                if (!new Book { Path = @"C:\x\a.drawio" }.IsDiagram || new Book { Path = @"C:\x\a.drawio" }.IsBoard) return "IsDiagram";
                return null;
            });

            A("DG-02", "قائمة «المخططات» مستقلة بعد «الدفاتر»، وزرار «◆ مخطط» بعد «📓 دفتر»، وأيقونة «مخططات» في الشريط الجانبي، والاختصار Ctrl+Alt+D", () =>
            {
                var tops = _menu.Items.OfType<ToolStripMenuItem>().Select(i => i.Text).ToList();
                int nb = tops.IndexOf("الدفاتر"), dg = tops.IndexOf("المخططات");
                if (nb < 0 || dg != nb + 1) return "ترتيب القوائم: " + string.Join(" | ", tops);
                var bar = _menu.Items.Cast<ToolStripItem>().ToList();
                if (bar.IndexOf(_diagramQuick) != bar.IndexOf(_notebookQuick) + 1 || !_diagramQuick.Text!.Contains("مخطط") || !_diagramQuick.Available) return "الزرار السريع";
                var shortcut = _diagramMenu.DropDownItems.OfType<ToolStripMenuItem>().FirstOrDefault(i => i.ShortcutKeys == (Keys.Control | Keys.Alt | Keys.D));
                if (shortcut == null) return "لا اختصار Ctrl+Alt+D في القائمة";
                if (_activityDiagram is not { Caption: "مخططات", PathIcon: DiagramIcon } || !IconGlyphs.Exists(DiagramIcon)) return "أيقونة الشريط الجانبي";
                var rail = _activityDiagram.Parent!.Controls.Cast<Control>().ToList();
                if (rail.IndexOf(_activityDiagram) != rail.IndexOf(_activityBoard) + 1) return "مكان الأيقونة (بعد «سبورة»)";
                var texts = DiagramMenuItems().Select(i => i.Text ?? "").ToList();
                foreach (string w in new[] { "مخطط جديد", "مخطط للمحاضرة", "افتح ملف مخطط", "آخر المخططات", "كل المخططات", "أرسل صورة إلى", "صدّر", "الربط بمحاضرة", "أغلق المخططات" })
                    if (!texts.Any(t => t.Contains(w))) return "القائمة بدون: " + w;
                return null;
            });

            A("DG-03", "مخطط جديد: ملف في «مخططاتي» وعنصر في رفها، ويُفتح في تبويب «◆ المخططات» والمكتبة تنطوي، والمحرر يجهز بالعربي بدون نت", () =>
            {
                if (_split.Panel2Collapsed) ToggleSidePanel();
                if (WindowState == FormWindowState.Normal) Size = new Size(Math.Max(Width, 1366), Math.Max(Height, 820));
                SmokeDiagramName = "رحلة الطلب في ASP.NET Core";
                b = NewDiagramDialog();
                SmokeDiagramName = null;
                if (b == null) return "لم يُنشأ";
                made.Add(b);
                if (!File.Exists(b.LocalPath) || !b.LocalPath.Contains(Path.Combine(DiagramsFolderName, ""), StringComparison.Ordinal) || !b.LocalPath.EndsWith(".drawio", StringComparison.Ordinal)) return "الملف: " + b.LocalPath;
                if (_library.ShelfOf(b) is not { Kind: DiagramsShelfKind, Name: DiagramsFolderName }) return "الرف";
                if (!DiagramShown || !_dgOpen || _dgBook != b) return "لم يظهر";
                if (_tabStrip is not { DgActive: true } ts || !ts.DgText.Contains("المخططات")) return "التبويب";
                if (!_split.Panel2Collapsed) return "المكتبة لم تنطوِ";
                if (!Until(() => _dgView is { EditorReady: true }, 90_000)) return "المحرر لم يجهز: " + (_dgView?.EmptyText ?? "");
                if (!Until(() => Eval("masar.loadedId()") == b.Id, 15_000)) return "المخطط لم يُحمَّل";
                if (Eval("document.getElementById('name').textContent") != b.Title) return "الاسم في الشريط";
                string lang = Eval("document.getElementById('f').contentWindow.document.querySelector('.geMenubar') ? document.getElementById('f').contentWindow.document.querySelector('.geMenubar').innerText : ''") ?? "";
                if (!lang.Contains("ملف") || !lang.Contains("تعديل")) return "قوائم المحرر ليست عربية: " + lang;
                return null;
            });

            A("DG-04", "الحفظ التلقائي: أي تعديل يُكتب في الملف وحده (بأمان)، والشريط يقول «حُفظ تلقائيًا»", () =>
            {
                if (b == null || !DiagramShown) return "لا مخطط مفتوح";
                const string add = "<mxfile><diagram id=\"p1\" name=\"الصفحة 1\"><mxGraphModel><root><mxCell id=\"0\"/><mxCell id=\"1\" parent=\"0\"/>" +
                    "<mxCell id=\"dg-a\" value=\"المتصفح يرسل الطلب\" style=\"rounded=1;whiteSpace=wrap;html=1;fillColor=#dae8fc;strokeColor=#6c8ebf;\" vertex=\"1\" parent=\"1\"><mxGeometry x=\"200\" y=\"40\" width=\"180\" height=\"50\" as=\"geometry\"/></mxCell>" +
                    "<mxCell id=\"dg-b\" value=\"Middleware\" style=\"rounded=1;whiteSpace=wrap;html=1;fillColor=#e1d5e7;strokeColor=#9673a6;\" vertex=\"1\" parent=\"1\"><mxGeometry x=\"200\" y=\"140\" width=\"180\" height=\"50\" as=\"geometry\"/></mxCell>" +
                    "<mxCell id=\"dg-e\" edge=\"1\" parent=\"1\" source=\"dg-a\" target=\"dg-b\" style=\"edgeStyle=orthogonalEdgeStyle;html=1;\"><mxGeometry relative=\"1\" as=\"geometry\"/></mxCell>" +
                    "</root></mxGraphModel></diagram></mxfile>";
                Eval("document.getElementById('f').contentWindow.postMessage(JSON.stringify({action:'merge', xml:" + System.Text.Json.JsonSerializer.Serialize(add) + "}),'*'); 'ok'");
                if (!Until(() => File.ReadAllText(b.LocalPath).Contains("المتصفح يرسل الطلب"), 15_000)) return "لم يُحفظ في الملف";
                if (File.Exists(b.LocalPath + ".tmp")) return "بقي ملف مؤقت";
                if (!Until(() => (Eval("document.getElementById('state').textContent") ?? "").Contains("حُفظ"), 5_000)) return "حالة الحفظ: " + Eval("document.getElementById('state').textContent");
                Shot("diagram-open");
                return null;
            });

            A("DG-05", "التصدير: PNG و SVG و PDF (بمقاس المخطط) ونسخة من ملف المخطط", () =>
            {
                if (b == null || !DiagramShown) return "لا مخطط مفتوح";
                foreach (var (fmt, magic) in new[] { ("png", "\u0089PNG"), ("svg", "<svg"), ("pdf", "%PDF"), ("drawio", "<mxfile") })
                {
                    SmokeSavePath = Path.Combine(dir, "diagram-export." + fmt);
                    if (File.Exists(SmokeSavePath)) File.Delete(SmokeSavePath);
                    var t = ExportDiagramAsync(fmt);
                    if (!Until(() => t.IsCompleted, 40_000) || t.Result != SmokeSavePath) return fmt + ": لم يكتمل";
                    var bytes = File.ReadAllBytes(SmokeSavePath);
                    string head = System.Text.Encoding.Latin1.GetString(bytes, 0, Math.Min(bytes.Length, 400));
                    if (bytes.Length < 200 || !head.Contains(magic, StringComparison.Ordinal)) return fmt + ": محتوى غير متوقع (" + bytes.Length + ")";
                }
                if (!File.ReadAllText(Path.Combine(dir, "diagram-export.drawio")).Contains("Middleware")) return "ملف المخطط المصدّر";
                return null;
            });

            A("DG-11", "زرار «☀ فاتح / ☾ غامق»: المحرر والشريط يتحولوا بنفس المخطط من غير ما يضيع تعديل، والاختيار يتحفظ", () =>
            {
                if (b == null || !DiagramShown || _dgView == null) return "لا مخطط مفتوح";
                bool was = _settings.DiagramLight;
                try
                {
                    if (Eval("document.getElementById('theme').textContent") is not { } t0 || !t0.Contains(was ? "غامق" : "فاتح")) return "الزرار: " + Eval("document.getElementById('theme').textContent");
                    foreach (bool light in new[] { !was, was })
                    {
                        Eval("document.getElementById('theme').click(); 'ok'");
                        if (!Until(() => _settings.DiagramLight == light, 5_000)) return "الاختيار لم يتحفظ";
                        if (!Until(() => Eval("masar.ready() && masar.loadedId() === " + System.Text.Json.JsonSerializer.Serialize(b.Id)) == "true", 60_000)) return "المحرر لم يرجع بالمخطط";
                        string dark = Eval("(() => { const w = document.getElementById('f').contentWindow; return String(!!(w.Editor && w.Editor.isDarkMode && w.Editor.isDarkMode())); })()") ?? "";
                        if (dark != (light ? "false" : "true")) return "نمط المحرر: " + dark;
                        if (!Until(() => (Eval("document.getElementById('f').contentWindow.document.body.innerText") ?? "").Contains("المتصفح يرسل الطلب"), 10_000)) return "المخطط اختفى بعد التبديل";
                        if (Eval("document.body.classList.contains('light')") != (light ? "true" : "false")) return "الشريط";
                        if (light) Shot("diagram-light");
                    }
                    return File.ReadAllText(b.LocalPath).Contains("المتصفح يرسل الطلب") ? null : "الملف";
                }
                finally { _settings.DiagramLight = was; }
            });

            A("DG-06", "«أرسل صورة إلى» سبورة: المخطط يصير صفحة جديدة فيها، وتبويب «المخططات» يبقى للرجوع", () =>
            {
                if (b == null) return "لا مخطط";
                if (!ReaderPane.Available) return null;   // القارئ غير موجود في هذه النسخة
                var board = CreateBoardBook("سبورة فحص المخطط", 0, 0, 0, null, null);
                made.Add(board);
                int pagesBefore = Math.Max(1, board.PageCount);
                var t = SendDiagramToBoardAsync(board);
                if (!Until(() => t.IsCompleted, 40_000)) return "لم يكتمل";
                if (!Until(() => ReaderShown && _currentBook == board && board.PageCount == pagesBefore + 1, 40_000)) return $"لم تُضف الصفحة (الصفحات {board.PageCount})";
                if (DiagramShown || !_dgOpen || _tabStrip is not { DgActive: false } ts || ts.DgText.Length == 0) return "التبويب لم يبقَ";
                ShowDiagrams();
                if (!Until(() => DiagramShown && _dgBook == b, 10_000)) return "الرجوع للمخطط";
                return null;
            });

            A("DG-07", "الربط بمحاضرة: الشريط يعرضها وزرار «شغّل المحاضرة» يظهر، وقائمة المحاضرة فيها «مخطط المحاضرة»", () =>
            {
                if (b == null) return "لا مخطط";
                _library.Topics.Add(topic);
                _library.Courses.Add(course);
                LinkDiagram(b, lec);
                if (b.LectureId != lec.Id || DiagramOf(lec) != b) return "الربط";
                if (!Until(() => (Eval("document.getElementById('link').textContent") ?? "").Contains("المحاضرة 3"), 5_000)) return "الشريط: " + Eval("document.getElementById('link').textContent");
                if (Eval("document.getElementById('play').hidden") != "false") return "زرار التشغيل لم يظهر";
                var menu = new ContextMenuStrip();
                BuildGroupMenu(lec, menu.Items);
                bool has = menu.Items.OfType<ToolStripMenuItem>().Any(i => i.Text!.Contains("مخطط المحاضرة"));
                menu.Dispose();
                if (!has) return "قائمة المحاضرة";
                if (!DiagramSendItems().Any(i => i.Text!.Contains("سبورة") && i.Text.Contains("المحاضرة 3"))) return "«أرسل صورة إلى» بدون سبورة المحاضرة";
                LinkDiagram(b, null);
                if (b.LectureId != null || Eval("document.getElementById('play').hidden") != "true") return "فكّ الربط";
                return null;
            });

            A("DG-08", "المخطط يختفي عند فتح «عبادتي» (يتحفظ والتبويب يبقى والمكتبة ترجع)، ويرجع بنفس المخطط، و✕ يقفله", () =>
            {
                if (b == null || !DiagramShown) return "لا مخطط مفتوح";
                ShowIbada();
                if (DiagramShown || !_dgOpen || _tabStrip!.DgText.Length == 0 || _tabStrip.DgActive) return "لم يختفِ والتبويب باقٍ";
                if (panelWas && _split.Panel2Collapsed) return "المكتبة لم ترجع";
                HideIbadaView();
                ShowDiagrams();
                if (!Until(() => DiagramShown && _dgBook == b && _split.Panel2Collapsed, 10_000)) return "الرجوع";
                var path = b.LocalPath;
                CloseDiagrams();
                if (!Until(() => !_dgOpen && _dgView == null && _tabStrip!.DgText.Length == 0, 10_000)) return "الإغلاق";
                if (!File.Exists(path)) return "الملف اختفى";
                if (panelWas && _split.Panel2Collapsed) return "المكتبة لم ترجع بعد الإغلاق";
                return null;
            });

            A("DG-09", "ملف .drawio من الويندوز («فتح بواسطة»): يتضاف لرف «مخططاتي» من مكانه ويتفتح، ومرة تانية مايتكررش", () =>
            {
                string outside = Path.Combine(dir, "مخطط من الخارج.drawio");
                File.WriteAllText(outside, EmptyDiagramXml());
                int before = _library.Books.Count(x => x.IsDiagram);
                OpenExternalFiles(new[] { outside });
                var added = _library.Books.FirstOrDefault(x => x.IsDiagram && string.Equals(x.LocalPath, outside, StringComparison.OrdinalIgnoreCase));
                if (added == null) return "لم يُضف";
                made.Add(added);
                if (added.Title != "مخطط من الخارج" || _library.ShelfOf(added)?.Kind != DiagramsShelfKind) return "الاسم/الرف";
                if (!DiagramShown || _dgBook != added) return "لم يُفتح";
                OpenExternalFiles(new[] { outside });
                if (_library.Books.Count(x => x.IsDiagram) != before + 1) return "تكرر";
                return null;
            });

            A("DG-10", "بدون نت: الصفحة والمحرر مابيطلبوش أي ملف من بره فولدر البرنامج", () =>
            {
                if (!Until(() => _dgView is { EditorReady: true }, 60_000)) return "المحرر لم يجهز";
                string js = "(() => { const own = n => n.startsWith('https://" + DiagramView.Host + "/'); " +
                            "const f = document.getElementById('f').contentWindow; " +
                            "return JSON.stringify(performance.getEntriesByType('resource').concat(f.performance.getEntriesByType('resource')).map(e => e.name).filter(n => !own(n) && !n.startsWith('data:') && !n.startsWith('blob:'))); })()";
                string ext = Eval(js) ?? "?";
                return ext == "[]" ? null : "طلبات من بره: " + ext;
            });
        }
        finally
        {
            SmokeSavePath = oldSave;
            SmokeDiagramName = null;
            if (_dgOpen) CloseDiagrams();
            Until(() => !_dgOpen, 5_000);
            if (_currentBook is { } cb && made.Contains(cb)) GoHome();
            foreach (var x in made)
            {
                _library.Books.Remove(x);
                try { if (File.Exists(x.LocalPath)) File.Delete(x.LocalPath); } catch { }
            }
            _library.Courses.Remove(course);
            _library.Topics.Remove(topic);
            if (WindowState == FormWindowState.Normal) Size = oldSize;
            if (panelWas == _split.Panel2Collapsed) ToggleSidePanel();
            RebuildShelf();
            if (_shelfMode != shelfWas && !IsLessonLibrary) ShowShelf(shelfWas);
            _settings.SideView = sideViewWas;
            if (_tree.CanFocus) _tree.Focus();
        }
    }
}
