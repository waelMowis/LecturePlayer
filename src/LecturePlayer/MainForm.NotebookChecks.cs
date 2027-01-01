using System.Text.Json.Nodes;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

internal partial class MainForm
{
    /// <summary>
    /// قائمة «السبورة» والدفاتر: القائمة هي الوحيدة لأوامر السبورات في الشريط العلوي، والزرار السريع،
    /// ودفتر جديد ← مقاطع وصفحات A4 ← نقل صفحة بين المقاطع ← حفظ ← تصدير المقطع PDF ← إعادة فتح.
    /// </summary>
    internal void RunNotebookChecks()
    {
        static void Check(bool ok, string what) { if (!ok) Console.WriteLine("SOFTFAIL " + "notebook: " + what); }
        bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(20); } return cond(); }
        static IEnumerable<ToolStripMenuItem> All(ToolStripItemCollection c) =>
            c.OfType<ToolStripMenuItem>().SelectMany(i => new[] { i }.Concat(All(i.DropDownItems)));

        // ---------- القوائم ----------
        // خمس مجموعات تبدأ كل واحدة بأيقونتها على اليمين (التصميم المعتمد 2026-12-15)، وكل قائمة بجانب زرها السريع
        var bar = _menu.Items.Cast<ToolStripItem>().Where(i => i is not TopBarItem and not WeatherBarItem).ToList();   // الحساب والجرس على الطرف الآخر
        string Name(ToolStripItem i) => i is MenuBarDivider ? "|" : i is MenuGroupHead h ? "[" + h.Name + "]" : i == _boardQuick ? "+سبورة" : i == _notebookQuick ? "+دفتر" : i == _diagramQuick ? "+مخطط" : i == _lessonQuick ? "+شرح حصة" : i == _ytQuick ? "+يوتيوب" : i == _sitesQuick ? "+مواقعي" : i.Text ?? "";
        string layout = string.Join(" ", bar.Select(Name));
        Check(layout == "[ملف] ملف تحرير عرض | [مشاهدة] المكتبة +يوتيوب التشغيل المواقع +مواقعي | [شرح] السبورة +سبورة الدفاتر +دفتر المخططات +مخطط | [حصص] الحصص +شرح حصة | [أدوات] الأدوات مساعدة", "menu bar groups: " + layout);
        // كل مجموعة: أيقونة موجودة، ولون مختلف، وإطار يبدأ من خلية الأيقونة (أقصى اليمين) ويحتوي كل عناصرها
        var heads0 = _menu.Items.OfType<MenuGroupHead>().ToList();
        Check(heads0.Count == 5 && heads0.All(h => IconGlyphs.Exists(h.Icon) && !h.Enabled) && heads0.Select(h => h.Color).Distinct().Count() == 5, "group heads: icons/colors");
        _menu.PerformLayout();
        Until(() => false, 100);
        var rects = DarkRenderer.MenuGroupRects(_menu);
        Check(rects.Count == 5, "group frames: " + rects.Count);
        foreach (var (r, h) in rects)
            Check(r.Right == h.Bounds.Right && h.Bounds.Width >= LogicalToDeviceUnits(MenuQuickCompact ? 26 : 30) && r.Left >= 0, $"group «{h.Name}» frame {r} head {h.Bounds}");
        for (int gi = 1; gi < rects.Count; gi++) Check(rects[gi].Rect.Right < rects[gi - 1].Rect.Left, "groups overlap / order right-to-left");
        var cut = _menu.Items.Cast<ToolStripItem>().Where(i => i.Available && i.Placement != ToolStripItemPlacement.Main).Select(i => i is MenuGroupHead h ? h.Name : i.Text).ToList();
        Check(cut.Count == 0, $"every menu fits in {_menu.Width}px: " + string.Join(" | ", cut) + " ⏎ " + string.Join(" ", _menu.Items.Cast<ToolStripItem>()
            .Select(i => $"[{i.GetType().Name}:{(i is MenuGroupHead hh ? hh.Name : i.Text)} {i.Placement} {i.Bounds.X}+{i.Bounds.Width} pref {i.GetPreferredSize(Size.Empty).Width} auto {i.AutoSize}]")));
        // التصميم كاملًا بعرض شاشة عادية (شاشة CI عرضها 1024 فقط فالأزرار السريعة هنا رمزها فقط): الشريط وحده بعرض 1400
        // بلا ضغط، والإطارات داخله، وصورته بالثيمات الأربعة (menu-groups-<ثيم>.png من DrawToBitmap)
        string oldTheme = ThemeManager.Choice;
        var oldDock = _menu.Dock;
        try
        {
            _menu.Dock = DockStyle.None;
            _menu.Width = LogicalToDeviceUnits(1400);
            FitMenuDividers();
            Until(() => false, 150);
            Check(!MenuQuickCompact, "wide menu still compact");
            var wr = DarkRenderer.MenuGroupRects(_menu);
            Check(wr.Count == 5 && wr.All(x => x.Rect.Left >= 0), "wide menu frames");
            foreach (var pal in Palette.All)
            {
                ThemeManager.Apply(pal.Key);
                Until(() => false, 150);
                using var bmp = new Bitmap(_menu.Width, _menu.Height);
                _menu.DrawToBitmap(bmp, new Rectangle(Point.Empty, _menu.Size));
                using var ms = new MemoryStream();
                bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                string b64 = Convert.ToBase64String(ms.ToArray()), file = "menu-groups-" + pal.Key + ".png";
                for (int i = 0, k = 0; i < b64.Length; i += 3000, k++) Console.WriteLine($"SMOKESHOT {file} {k} {b64.Substring(i, Math.Min(3000, b64.Length - i))}");
            }
        }
        finally
        {
            ThemeManager.Apply(oldTheme);
            _menu.Dock = oldDock;
            FitMenuDividers();
        }
        Check(_boardQuick.Text!.Contains("سبورة") && _notebookQuick.Text!.Contains("دفتر"), "quick board and notebook buttons");
        // «شرح حصة» فيها «سبورة أخرى للحصة» (أمر حصة لا أمر سبورات)
        var others = _menu.Items.OfType<ToolStripMenuItem>().Where(i => i != _boardMenu && i != _boardQuick && i != _notebookMenu && i != _notebookQuick && i != _diagramMenu && i != _diagramQuick && i != _lessonMenu && i != _lessonQuick && i != _ytQuick && i != _sitesQuick).ToList();
        foreach (var m in others) m.ShowDropDown();
        foreach (var m in others) m.HideDropDown();
        var stray = others.SelectMany(m => All(m.DropDownItems)).Where(i => (i.Text!.Contains("سبورة") || i.Text.Contains("دفتر")) && !i.Text.StartsWith("تراجع") && !i.Text.StartsWith("إعادة")).Select(i => i.Text).ToList();
        Check(stray.Count == 0, "board commands only in «السبورة», notebook commands only in «الدفاتر»: " + string.Join(" | ", stray));
        _boardMenu.ShowDropDown();
        Until(() => false, 200);
        var bm = All(_boardMenu.DropDownItems).Select(i => i.Text ?? "").ToList();
        Check(bm.Any(t => t.Contains("سبورة جديدة")) && !bm.Any(t => t.Contains("دفتر")) && bm.Any(t => t.Contains("سبوراتي")) && bm.Any(t => t.Contains("آخر السبورات")),
            "board menu items (no notebooks): " + string.Join(" | ", bm));
        Check(All(_boardMenu.DropDownItems).Any(i => i.ShortcutKeys == (Keys.Control | Keys.Alt | Keys.B)) && All(_boardMenu.DropDownItems).Any(i => i.ShortcutKeys == (Keys.Control | Keys.L)), "board/code-lab shortcuts");
        var heads = _boardMenu.DropDownItems.OfType<ToolStripLabel>().Select(l => l.Text).ToList();
        Check(heads.SequenceEqual(new[] { "السبورات", "أدوات الشرح" }) && bm.Any(t => t.Contains("PowerPoint")) && bm.Any(t => t.Contains("سجّل شرح") || t.Contains("أوقف التسجيل")) && bm.Any(t => t.Contains("معمل الكود")),
            "board menu groups: " + string.Join(" | ", heads));
        _boardMenu.HideDropDown();
        // قائمة «الدفاتر»: مستقلة، وأوامر الدفتر المفتوح فيها (معطّلة من غير دفتر — مش مستخبية)
        _notebookMenu.ShowDropDown();
        Until(() => false, 200);
        var nm = All(_notebookMenu.DropDownItems).ToList();
        var nheads = _notebookMenu.DropDownItems.OfType<ToolStripLabel>().Select(l => l.Text ?? "").ToList();
        Check(nm.Any(i => i.Text!.Contains("دفتر جديد") && i.ShortcutKeys == (Keys.Control | Keys.Alt | Keys.N)) && nm.Any(i => i.Text!.Contains("دفاتري")) && nm.Any(i => i.Text!.Contains("آخر الدفاتر"))
              && nheads.Count == 4 && nheads[0] == "الدفاتر" && nheads[1].StartsWith("هذا الدفتر") && nheads[2] == "الكتابة" && nheads[3] == "التصدير",
            "notebook menu: " + string.Join(" | ", nheads) + " — " + string.Join(" | ", nm.Select(i => i.Text)));
        foreach (var want in new[] { "صفحة جديدة", "مقطع جديد", "القلم", "اكتب بلوحة المفاتيح", "حدّد جملة وانقلها", "أدرج صورة", "حوّل الكتابة بخط اليد إلى نص", "الدفتر كله PDF" })
            Check(nm.Any(i => i.Text!.Contains(want) && !i.Enabled), "notebook command disabled with no notebook open: " + want);
        SaveSmokeShot(this, "menu-notebooks");
        _notebookMenu.HideDropDown();
        ShowNotebookActivityMenu(_activityNotebook);
        Until(() => false, 200);
        Check((_activityNotebook.Caption ?? _railCaptions.GetValueOrDefault(_activityNotebook)) == "دفاتر" && LastNotebookMenu is { Visible: true } lnm && lnm.Items.OfType<ToolStripMenuItem>().Any(i => i.Text!.Contains("دفتر جديد")), "rail notebook icon opens the same menu");
        LastNotebookMenu?.Close();
        var toolsTop = _menu.Items.OfType<ToolStripMenuItem>().First(i => i.Text == "الأدوات");
        Check(!All(toolsTop.DropDownItems).Any(i => (i.Text ?? "").Contains("PowerPoint") || (i.Text ?? "").Contains("معمل الكود") || (i.Text ?? "").Contains("الجلسات والحصص")),
            "teaching tools and lessons are not repeated in «الأدوات»");
        SaveSmokeShot(this, "menu-board");
        _boardMenu.HideDropDown();
        if (!ReaderPane.Available || !HasLibrary) { Console.WriteLine("SMOKE notebook: menus ok, reader not available — skipped"); return; }

        Book? nb = null;
        bool hadShelf = _library.Shelves.Any(s => s.Kind == NotebooksShelfKind);
        string dir = Path.Combine(Path.GetTempPath(), "masar-nb-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            SmokeDialogShots = true;
            try { NewNotebookDialog(); } finally { SmokeDialogShots = false; }
            SmokeNotebookChoice = ("دفتر الفحص", 0);
            nb = NewNotebookDialog();
            Check(nb != null && nb.IsNotebook && nb.IsBoard && nb.LocalPath.Contains(NotebooksFolderName), "notebook file in «دفاتري»: " + nb?.LocalPath);
            Check(_library.Shelves.First(s => s.Id == nb!.ShelfId).Kind == NotebooksShelfKind, "notebooks shelf");
            Check(Until(() => ReaderShown && _currentBook == nb && _reader!.Info?.Pages == 1, 20_000), "notebook opened");
            string Js(string script)
            {
                var t = _reader!.Web.CoreWebView2.ExecuteScriptAsync(script);
                Check(Until(() => t.IsCompleted, 10_000) && !t.IsFaulted, "js timed out");
                return UdemyWeb.Unwrap(t.Result) ?? "";
            }
            Check(Until(() => Js("String(document.querySelectorAll('.nb-sec').length===1 && document.querySelectorAll('.bd-page.nb').length===1 && masar.boardTest().curPage().w===595)") == "true", 10_000), "A4 page + section column");
            // كتابة، صفحة، مقطع تاني، نقل صفحة، عنوان
            string r = Js("""
                (()=>{const B=masar.boardTest(),I=masar.inkTest().Ink;const L=document.querySelector('.bd-page .ink-layer');const R=L.getBoundingClientRect();const k=R.width/1000;
                const ev=(t,x,y,b)=>L.dispatchEvent(new PointerEvent(t,{bubbles:true,cancelable:true,pointerId:1,pointerType:'mouse',button:0,buttons:b,clientX:R.left+x*k,clientY:R.top+y*k}));
                I.setTool('pen','pen');ev('pointerdown',150,200,1);for(let i=1;i<=10;i++)ev('pointermove',150+i*40,200+Math.sin(i)*20,1);ev('pointerup',560,200,0);
                B.curPage().name='الدرس الأول';B.addPage();B.addSection('الكهرباء');B.addPage();
                const sec2=B.meta.sec;B.selectSection(B.meta.sections[0].id);B.movePageToSection(B.vis()[1].id,sec2);
                return [B.meta.sections.length,B.total,B.meta.pages.length,B.meta.pages.filter(p=>p.sec===sec2).length,I.count()].join(',')})()
                """);
            Check(r == "2,1,4,3,1", "sections/pages: " + r);
            Check(Until(() => nb!.PageCount == 4 && JsonNode.Parse(File.ReadAllText(nb.LocalPath)) is JsonObject m && m["kind"]?.GetValue<string>() == "notebook" && (m["sections"] as JsonArray)?.Count == 2, 8000), "notebook saved with its sections");
            Js("masar.inkFlush()");
            Check(Until(() => InkStore.Count(InkStore.Load(InkStore.FileFor(_libraryPath, nb!.Id))) == 1, 8000), "notebook ink saved");
            Until(() => false, 600);
            SaveSmokeShot(this, "notebook");
            // «حوّل الكتابة إلى نص»: الصورة تروح لـ«مسار» والنص يرجع ويحل محل الخط (رد جاهز بدل الذكاء الاصطناعي)
            int pngBytes = 0;
            SmokeAiInk = png => { pngBytes = png.Length; return "```\nالدرس الأول\n```"; };
            try
            {
                Js("masar.boardTest().selectSection(masar.boardTest().meta.sections[0].id)");
                Check(Until(() => Js("String(masar.inkTest().Ink.doc.items(masar.boardTest().vis()[0].id).filter(i=>i.t==='stroke').length)") == "1", 5000), "stroke on page 1");
                Js("(()=>{const B=masar.boardTest();B.goTo(1,true);B.cmd('convert');})()");
                Check(Until(() => Js("String((document.querySelector('.ink-ai-dlg textarea')||{}).value)") == "الدرس الأول", 10_000) && pngBytes > 500, "AI result dialog with the cleaned text (png " + pngBytes + ")");
                SaveSmokeShot(this, "notebook-ai");
                Js("document.querySelector('.ink-ai-dlg button.primary').click()");
                Check(Until(() => Js("(()=>{const it=masar.inkTest().Ink.doc.items(masar.boardTest().vis()[0].id);return it.filter(i=>i.t==='stroke').length+','+it.filter(i=>i.t==='text').map(i=>i.text).join('|')})()") == "0,الدرس الأول", 5000), "handwriting replaced by text");
            }
            finally { SmokeAiInk = null; }
            // أوامر الدفتر من قائمة «الدفاتر» بتوصل للقارئ
            Check(OpenNotebook == nb, "open notebook known");
            NotebookCommand("pen");
            Check(Until(() => Js("masar.inkTest().Ink.on+','+masar.inkTest().Ink.tool") == "true,pen", 5000), "menu → pen");
            _notebookMenu.ShowDropDown(); Until(() => false, 200);
            Check(All(_notebookMenu.DropDownItems).Where(i => i.Text!.Contains("صفحة جديدة") || i.Text.Contains("حوّل الكتابة")).All(i => i.Enabled), "notebook commands enabled with the notebook open");
            _notebookMenu.HideDropDown();
            // تصدير المقطع
            SmokeSavePath = Path.Combine(dir, "section.pdf");
            BoardExportFromMenu(nb!, "sec", false);
            Check(Until(() => File.Exists(SmokeSavePath) && new FileInfo(SmokeSavePath).Length > 1000, 30_000), "section pdf exported");
            // إعادة الفتح على نفس المقطع
            GoHome();
            OpenBook(nb!);
            Check(Until(() => ReaderShown && _currentBook == nb && Js("String(document.querySelectorAll('.nb-sec').length===2 && masar.boardTest().section().name)") == "المقطع الأول", 20_000), "notebook reopens on its section");
            Check(Until(() => Js("String(masar.inkTest().Ink.count())") == "1", 8000), "notebook ink back");
            // النقر على صفحة في عمود الدفتر: تُحدَّد هي (لا تبقى الأولى محددة)
            Js("masar.boardTest().selectSection(masar.boardTest().meta.sections[1].id)");
            Check(Until(() => Js("String(document.querySelectorAll('.nb-page').length)") == "3", 5000), "second section with 3 pages in the column");
            Js("document.querySelectorAll('.nb-page')[2].click()");
            Until(() => false, 1500);
            string mark = Js("String((document.querySelector('.nb-page.on')||{dataset:{}}).dataset.n)+','+masar.boardTest().cur");
            Check(mark == "3,3", "clicking page 3 in the column selects page 3 (marked, current): " + mark);
            SaveSmokeShot(this, "notebook-page3");
            // Ctrl+Z داخل القارئ (أو والقارئ ظاهر) لا يتراجع أبدًا عن تعديلات المكتبة — كان يُغلق الحصة
            Checkpoint("فحص التراجع");
            Js("window.dispatchEvent(new KeyboardEvent('keydown',{key:'z',code:'KeyZ',ctrlKey:true,bubbles:true,cancelable:true}))");
            Until(() => false, 800);
            Check(_undo.CanUndo && _undo.UndoLabel == "فحص التراجع", "Ctrl+Z inside the reader does not undo library changes");
            ActiveControl = null;
            var keyMsg = new Message();
            ProcessCmdKey(ref keyMsg, Keys.Control | Keys.Z);
            Until(() => false, 300);
            Check(_undo.CanUndo && _undo.UndoLabel == "فحص التراجع", "Ctrl+Z with the reader shown goes to the reader, not the library");
            _undo.Undo(Storage.Serialize(_library));   // نُزيل نقطة الفحص من غير تطبيقها
            // رف الدفاتر وآخر الدفاتر في القائمة
            _notebookMenu.ShowDropDown(); Until(() => false, 200);
            var openItems = All(_notebookMenu.DropDownItems).ToList();
            Check(openItems.Any(i => (i.Text ?? "").StartsWith("📓") && i.Text!.Contains("دفتر الفحص")), "recent notebooks list");
            Check(openItems.Any(i => (i.Text ?? "").Contains("صفحة جديدة") && i.Enabled), "notebook commands enabled while a notebook is open");
            _notebookMenu.HideDropDown();
            Console.WriteLine("SMOKE notebook: ok");
        }
        finally
        {
            SmokeNotebookChoice = null;
            SmokeSavePath = null;
            if (ReaderShown) CloseReader(showHome: true);
            if (nb != null)
            {
                try { File.Delete(nb.LocalPath); } catch { }
                try { File.Delete(InkStore.FileFor(_libraryPath, nb.Id)); } catch { }
                _library.Books.Remove(nb);
            }
            if (!hadShelf) _library.Shelves.RemoveAll(s => s.Kind == NotebooksShelfKind && !_library.Books.Any(x => x.ShelfId == s.Id));
            RebuildTree();
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
