using LecturePlayer.Data;

namespace LecturePlayer;

/// <summary>
/// فحص قوايم الشجرة: نفس الهيكل في كل نوع (تشغيل ← إضافة ← هات الجديد ← تعديل ← نقل وترتيب ← تقدّم ← مشاركة ← حذف)،
/// أول إضافة هي المستوى اللي تحت، الحذف دايمًا الآخر، مفيش تكرار، والقوايم واحدة في الوضع البسيط والمتقدم،
/// و«＋ إضافة» ماشي بترتيب الشجرة، والكورس المستورد من كليك يمين بيتحط في مكانه.
/// </summary>
internal sealed partial class MainForm
{
    /// <summary>ترتيب المجموعات حسب أيقونة أول الأمر.</summary>
    private static int MenuSection(string text) => text.TrimStart() switch
    {
        var t when t.StartsWith("▶") || t.StartsWith("⏮") || t.StartsWith("⚠") || t.StartsWith("📎") || t.StartsWith("🖊") || t.StartsWith("📓") => 0,
        var t when t.StartsWith("➕") => 1,
        var t when t.StartsWith("🔄") => 2,
        var t when t.StartsWith("✏") || t.StartsWith("🎨") || t.StartsWith("➖") || t.StartsWith("📋") || t.StartsWith("🔗") || t.StartsWith("✂") || t.StartsWith("📑") => 3,
        var t when t.StartsWith("↔") || t.StartsWith("↕") => 4,
        var t when t.StartsWith("✔") || t.StartsWith("↺") || t.StartsWith("✨") || t.StartsWith("📅") => 5,   // التقدّم والخطة
        var t when t.StartsWith("📤") || t.StartsWith("📝") || t.StartsWith("⬇") || t.StartsWith("📂") || t.StartsWith("🌐") || t.StartsWith("ℹ") => 6,
        var t when t.StartsWith("🗑") => 7,
        _ => -1
    };

    internal void RunMenuChecks()
    {
        static void Check(bool ok, string what) { if (!ok) Console.WriteLine("SOFTFAIL " + "menus: " + what); }

        var t = new Topic { Name = "Menu Topic" };
        var p = new Place { Name = "Menu Source", TopicId = t.Id };
        var c = new Course { Name = "Menu Course", TopicId = t.Id, PlaceId = p.Id };
        var g = new LectureGroup { Name = "Menu Lecture" };
        var v = new VideoItem { Path = "https://www.youtube.com/watch?v=menuvideo01", Title = "Menu Video" };
        g.Videos.Add(v);
        c.Groups.Add(g);
        _library.Topics.Add(t);
        _library.Places.Add(p);
        _library.Courses.Add(c);
        t.SeparatorBefore = true;
        t.SeparatorTitle = "قسم";
        bool advBefore = _settings.AdvancedMode == true;
        var cleanup = new List<Course>();
        try
        {
            RebuildTree();
            List<string> Texts(object tag)
            {
                using var m = new ContextMenuStrip();
                BuildNodeMenu(tag, m.Items);
                Check(m.Items.Count > 0 && m.Items[0] is not ToolStripSeparator && m.Items[^1] is not ToolStripSeparator, "no edge separators: " + tag);
                for (int i = 1; i < m.Items.Count; i++)
                    Check(!(m.Items[i] is ToolStripSeparator && m.Items[i - 1] is ToolStripSeparator), "no double separators: " + tag);
                return m.Items.OfType<ToolStripMenuItem>().Select(i => i.Text ?? "").ToList();
            }

            foreach (var (tag, name, firstAdd) in new (object, string, string)[]
            {
                (t, "topic", "مصدر جديد"), (p, "source", "مصدر فرعي"), (c, "course", "محاضرة"), (g, "lecture", "فيديوهات"), (v, "video", "")
            })
            {
                var items = Texts(tag);
                Check(items[0].StartsWith("▶"), $"{name}: play first ({items[0]})");
                Check(items[^1].StartsWith("🗑"), $"{name}: delete last ({items[^1]})");
                Check(items.Distinct().Count() == items.Count, $"{name}: no duplicates");
                Check(items.All(x => MenuSection(x) >= 0), $"{name}: every item has its group icon: " + string.Join(" | ", items.Where(x => MenuSection(x) < 0)));
                if (tag is not VideoItem) // الفيديو: «تعليم كمُشاهَد» جنب التشغيل عن قصد (أكتر حاجة بتتعمل)
                {
                    var sections = items.Select(MenuSection).ToList();
                    for (int i = 1; i < sections.Count; i++)
                        Check(sections[i] >= sections[i - 1], $"{name}: group order at «{items[i]}» after «{items[i - 1]}»");
                }
                if (firstAdd.Length > 0)
                    Check(items.First(x => x.StartsWith("➕")).Contains(firstAdd), $"{name}: first add is the level below ({items.First(x => x.StartsWith("➕"))})");
                // نفس القايمة في الوضعين
                _settings.AdvancedMode = !(_settings.AdvancedMode == true);
                Check(Texts(tag).SequenceEqual(items), $"{name}: same menu in simple and advanced mode");
                _settings.AdvancedMode = advBefore;
            }

            // «➕ كورس هنا» فيه كل المصادر
            using (var m = new ContextMenuStrip())
            {
                BuildNodeMenu(t, m.Items);
                var courseMenu = m.Items.OfType<ToolStripMenuItem>().First(i => i.Text!.StartsWith("➕  دورة"));
                var subs = courseMenu.DropDownItems.OfType<ToolStripMenuItem>().Select(i => i.Text).ToList();
                foreach (string src in new[] { "مجلد", "يوتيوب", "يوديمي", "مهارة تك", "دورة فارغة" })
                    Check(subs.Any(s => s!.Contains(src)), "course sources include " + src);
                Check(!subs.Any(s => s!.Contains("Legend", StringComparison.OrdinalIgnoreCase)), "removed platform is not a course source");
            }

            // الفاصل
            var div = Texts(new TopicDivider(t));
            Check(div[0].StartsWith("✏") && div[^1].StartsWith("🗑"), "divider menu");

            // «＋ إضافة»: موضوع جديد الأول، وبعدها بترتيب الشجرة
            List<string> Add(object? sel)
            {
                using var m = new ContextMenuStrip();
                BuildAddMenu(sel, m.Items);
                return m.Items.OfType<ToolStripMenuItem>().Select(i => i.Text ?? "").ToList();
            }
            var none = Add(null);
            Check(none.Count == 5 && none[0].Contains("موضوع جديد") && none[1].Contains("دورة") && none[2].Contains("كتاب") && none[3].Contains("PowerPoint") && none[4].Contains("سبورة"), "add: nothing selected: " + string.Join(" | ", none));
            var deep = Add(v);
            int Idx(string s) => deep.FindIndex(x => x.Contains(s));
            Check(deep[0].Contains("موضوع جديد") && Idx("مصدر جديد في") < Idx("مصدر فرعي في") && Idx("مصدر فرعي في") < Idx("دورة في «Menu Source»")
                  && Idx("دورة في") < Idx("محاضرة في «Menu Course»") && Idx("محاضرة في") < Idx("فيديوهات من الجهاز في «Menu Lecture»"),
                "add: hierarchy order: " + string.Join(" | ", deep));
            var onTopic = Add(t);
            Check(onTopic.Count == 6 && onTopic[1].Contains("مصدر جديد في «Menu Topic»") && onTopic[2].Contains("دورة في «Menu Topic»") && onTopic[3].Contains("كتاب"), "add on topic: " + string.Join(" | ", onTopic));

            // المساحة الفاضية
            using (var m = new ContextMenuStrip())
            {
                BuildEmptyAreaMenu(m.Items);
                Check(m.Items[0].Text!.Contains("موضوع جديد"), "empty area: topic first");
            }

            // المستورد من كليك يمين بيتحط في مكانه: من مصدر ← جواه، ومن موضوع ← الموضوع ← المنصة ← المدرّس
            var inPlace = new Course { Name = "Imported A" };
            PlaceImportedCourse(inPlace, new ImportTarget(t, p), null, null, "Udemy", "Teacher X");
            Check(inPlace.PlaceId == p.Id && inPlace.TopicId == t.Id, "import target: source");
            var inTopic = new Course { Name = "Imported B" };
            var used = PlaceImportedCourse(inTopic, new ImportTarget(t, null), null, null, "Udemy", "Teacher X");
            var ud = _library.Places.FirstOrDefault(x => x.Id == _library.Places.First(y => y.Id == inTopic.PlaceId).ParentId);
            Check(used == t && ud is { Name: "Udemy" } && ud.TopicId == t.Id, "import target: topic → platform → instructor");
            // دورة من منصة أُزيل دعمها (من إصدار سابق): تبقى بتقدّمها، والدرس يُفتح في المتصفح، ولا «اجلب الجديد»، ولا هي قائمة تشغيل
            var legacyVideo = new VideoItem { Path = "https://example.org/ar/learn-path/course-player/11111111-2222-3333-4444-555555555555#node=aaaa", Title = "intro", SourceRef = "itl-node:aaaa" };
            var legacyGroup = new LectureGroup { Name = "Mod", SourceUrl = "itl-module:m1" };
            Check(legacyVideo is { IsLegacyPage: true, IsBrowserPage: true, IsWebLesson: false, IsDownloadable: false } && legacyGroup is { IsLegacyPageSection: true, IsPlaylist: false },
                "legacy platform lesson opens in the browser and is not a playlist");
            var legacyCourse = new Course { Name = "Legacy course", SourceUrl = "https://example.org/ar/learn-path/course-player/11111111-2222-3333-4444-555555555555" };
            Check(CourseRefreshItem(legacyCourse) is not { } ri || !ri.Text!.Contains("Legend"), "legacy course has no platform refresh");

            // صور للقوايم (للمراجعة بالعين)
            foreach (var (tag, shot) in new (object, string)[] { (t, "menu-topic"), (c, "menu-course") })
            {
                ClearNodeMenu();
                BuildNodeMenu(tag, _nodeMenu.Items);
                _tree.SelectedNode = NodeOf(tag);
                var b = NodeOf(tag)?.Bounds ?? Rectangle.Empty;
                _nodeMenu.Show(_tree, new Point(b.Left + 20, b.Bottom));
                for (int i = 0; i < 20; i++) { Application.DoEvents(); Thread.Sleep(15); }
                SaveSmokeShot(this, shot);
                _nodeMenu.Close();
            }
            // «الأدوات» في الشريط الجانبي، و«ابحث عن أمر»
            ShowToolsMenu(_activityTools);
            for (int i = 0; i < 20; i++) { Application.DoEvents(); Thread.Sleep(15); }
            var tm = LastToolsMenu!;
            var tt = tm.Items.OfType<ToolStripMenuItem>().Select(i => i.Text ?? "").ToList();
            Check(tm.Visible && tt.Any(x => x.Contains("ابحث عن أمر")) && tt.Any(x => x.Contains("PowerPoint")) && tt.Any(x => x.Contains("مراجعة")) && tt.Any(x => x.Contains("بث مباشر")), "tools rail menu: " + string.Join(" | ", tt));
            SaveSmokeShot(this, "rail-tools-menu");
            tm.Close();
            var cmds = CollectCommands();
            Console.WriteLine($"SMOKE commands: {cmds.Count}");
            Check(cmds.Count > 80, "command list from the menus: " + cmds.Count);
            Check(RankCommands(cmds, "سبوره").FirstOrDefault()?.Title.Contains("سبورة") == true, "search «سبوره» finds the board (ة/ه): " + RankCommands(cmds, "سبوره").FirstOrDefault()?.Title);
            Check(RankCommands(cmds, "powerpoint").Any(), "search PowerPoint");
            Check(RankCommands(cmds, "مراجعه").FirstOrDefault()?.Title.Contains("مراجعة") == true, "search review");
            SmokeDialogShots = true;
            try
            {
                ShowCommandPalette();
                var pal = CommandPalette!;
                pal.Controls[0].Controls.OfType<TextBox>().First().Text = "سبورة";
                for (int i = 0; i < 30; i++) { Application.DoEvents(); Thread.Sleep(15); }
                Check(pal.Visible && pal.Controls[0].Controls.OfType<ListBox>().First().Items.Count > 0, "command palette shows results");
                SaveSmokeShot(pal, "command-palette");
                pal.Close();
            }
            finally { SmokeDialogShots = false; }
            Console.WriteLine("SMOKE menus: ok");
        }
        finally
        {
            _settings.AdvancedMode = advBefore;
            foreach (var x in cleanup) _library.Courses.Remove(x);
            _library.Courses.Remove(c);
            _library.Places.RemoveAll(x => x.TopicId == t.Id);
            _library.Topics.Remove(t);
            RebuildTree();
        }
    }
}
