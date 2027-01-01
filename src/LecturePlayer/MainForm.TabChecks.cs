using LecturePlayer.Data;
using LecturePlayer.UI;
using LibVLCSharp.Shared;

namespace LecturePlayer;

internal sealed partial class MainForm
{
    /// <summary>التبويبات والجلسات والمجموعات: فتح وتبديل وإغلاق وحفظ واستعادة، وموضع كل مجموعة في حصتها.</summary>
    internal void RunTabChecks()
    {
        static void Check(bool ok, string what) { if (!ok) Console.WriteLine("SOFTFAIL " + "tabs: " + what); }
        // المكتبة المفتوحة الآن هي «مكتبة الحصص» لهذا الفحص (المجموعات والحصص فيها مباشرة) — RunTeachingChecks تفحص الانتقال
        SmokeTeachingLibraryPath = _libraryPath;
        _teachCache = null;
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(20); } return cond(); }
        if (!HasLibrary) { Console.WriteLine("SMOKE tabs: no library — skipped"); return; }

        // ---------- البيانات: الدمج والحفظ ----------
        var a = new CourseLibrary(); var b = new CourseLibrary();
        var s1 = new StudySession { Name = "قديمة", Tabs = { new WorkTab { Kind = WorkTab.BookKind, Ref = "x", Page = 3 } }, UpdatedUtc = DateTime.UtcNow.AddHours(-1) };
        a.Sessions.Add(s1);
        b.Sessions.Add(new StudySession { Id = s1.Id, Name = "أحدث", Tabs = { new WorkTab { Kind = WorkTab.BookKind, Ref = "x", Page = 9 } }, UpdatedUtc = DateTime.UtcNow });
        b.Classes.Add(new ClassGroup { Name = "مجموعة", Schedule = { new ClassSlot { Day = 2, Start = "09:30", Minutes = 50 } } });
        LibrarySync.Merge(a, b);
        Check(a.Sessions.Count == 1 && a.Sessions[0].Name == "أحدث" && a.Sessions[0].Tabs[0].Page == 9 && a.Classes.Count == 1, "merge sessions/classes");
        var back = Storage.FromJson(Storage.Serialize(a), Path.Combine(Path.GetTempPath(), "t.lpl"));
        Check(back.Sessions[0].Tabs[0].Page == 9 && back.Classes[0].Schedule[0].StartTime == new TimeSpan(9, 30, 0), "serialize sessions/classes");
        var c2 = new CourseLibrary();
        LibrarySync.Merge(c2, a, new HashSet<string> { LibrarySync.SessionKey(a.Sessions[0]) });
        Check(c2.Sessions.Count == 0, "deleted session does not come back");

        if (!ReaderPane.Available) { Console.WriteLine("SMOKE tabs: reader not available — UI flow skipped"); return; }

        string dir = Path.Combine(Path.GetTempPath(), "masar-tabs-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        string pdf1 = Path.Combine(dir, "Tab Book.pdf"), pdf2 = Path.Combine(dir, "Class Book.pdf"), wav = Path.Combine(dir, "tab tone.wav");
        TestPdf.Write(pdf1, 12, "Tab Book");
        TestPdf.Write(pdf2, 20, "Class Book");
        WriteToneWav(wav, seconds: 30);

        var keepTabs = _tabs.Select(t => t.Copy()).ToList();
        string? keepSession = _sessionId;
        var course = new Course { Name = "Tabs Course" };
        var group = new LectureGroup { Name = "Tabs Lecture" };
        var tone = new VideoItem { Path = wav, Title = "Tab tone", DurationMs = 30_000 };
        group.Videos.Add(tone);
        course.Groups.Add(group);
        Shelf? shelf = null;
        var sessionsBefore = _library.Sessions.ToList();
        var booksBefore = _library.Books.ToList();
        var shelvesBefore = _library.Shelves.ToList();
        var coursesBefore = _library.Courses.ToList();
        T WaitT<T>(Task<T> t) { Until(() => t.IsCompleted, 30_000); if (!t.IsCompleted) throw new Exception("tabs: timed out"); return t.Result; }
        var classesBefore = _library.Classes.ToList();
        try
        {
            SmokeAskText = s => s;
            CloseAllTabs();
            _sessionId = null;
            _library.Courses.Add(course);
            RebuildTree();
            shelf = AddShelf("تبويبات الفحص", null);
            var books = AddBooks(new[] { pdf1, pdf2 }, shelf);
            var book = books.First(x => x.LocalPath == Path.GetFullPath(pdf1));
            var classBook = books.First(x => x.LocalPath == Path.GetFullPath(pdf2));

            // كتاب ← تبويب
            OpenBook(book);
            Check(Until(() => ReaderShown && _currentBook == book && _reader!.Info?.Pages == 12, 20_000), "book opens");
            Check(_tabs.Count == 1 && _activeTab == 0 && _tabs[0].Kind == WorkTab.BookKind && _tabs[0].Ref == book.Id && _tabStrip!.Visible, "book tab added and strip shown");

            // فيديو ← تبويب ثانٍ، والكتاب يبقى تبويبًا
            PlayVideo(group, tone, 0);
            Check(Until(() => _mp.State == VLCState.Playing && _mp.Time > 800, 20_000), "video plays");
            Check(_tabs.Count == 2 && _activeTab == 1 && _tabs[1].Kind == WorkTab.CourseKind && _tabs[1].Ref == course.Id && _tabs[1].ItemPath == tone.Path && !ReaderShown, "video tab added");
            Check(_tabStrip!.Items.Count == 2 && _tabStrip.Items[1].Active && _tabStrip.Items[1].Glyph == "▶", "strip items");

            // التبديل: الفيديو يتوقف مؤقتًا (يبقى محمّلًا) ويُحفظ موضعه، والكتاب يعود
            var toneMedia = _currentMedia;
            ActivateTab(0);
            Check(Until(() => ReaderShown && _currentBook == book, 20_000), "switch back to the book");
            Check(_currentVideo == null && _activeTab == 0 && tone.LastPositionMs > 500 && _tabs[1].PositionMs > 500, $"video left and its place saved ({tone.LastPositionMs})");
            Check(Until(() => _mp.State == VLCState.Paused, 5000) && _videoSuspended?.Video == tone && !PlayingNow, "video paused (not closed) behind the book: " + _mp.State);
            long pausedAt = _mp.Time;
            // Ctrl+2 = التبويب الثاني: يكمل من اللقطة نفسها، بنفس الملف المحمّل (بلا إعادة فتح ولا بحث)
            Check(HandleTabKeys(Keys.Control | Keys.D2) && Until(() => _currentVideo == tone && _mp.State == VLCState.Playing, 20_000) && _activeTab == 1, "Ctrl+2 switches tab");
            Check(ReferenceEquals(_currentMedia, toneMedia) && _videoSuspended == null && Math.Abs(_mp.Time - pausedAt) < 3000 && _videoView.Visible && !ReaderShown,
                $"video resumed from the same frame without reloading ({pausedAt} → {_mp.Time})");
            Check(HandleTabKeys(Keys.Control | Keys.Tab) && Until(() => ReaderShown && _currentBook == book, 20_000), "Ctrl+Tab cycles");

            // بث مباشر أثناء العمل: تبويب جديد، والكتاب والفيديو يبقيان في تبويبيهما بمواضعهما
            int bookPage = book.LastPage;
            M3u.SmokeLocalFile = wav; // الفحص يشغّل ملفًا محليًا بدل محطة حقيقية
            var radio1 = new LiveChannel { Name = "Tab Radio", Url = wav, Kind = LiveKind.Radio };
            var radio2 = new LiveChannel { Name = "Tab Radio 2", Url = wav, Kind = LiveKind.Radio };
            PlayLive(radio1);
            Check(_currentLive == radio1 && !ReaderShown && _tabs.Count == 3 && _activeTab == 2 && _tabs[2].Kind == WorkTab.LiveKind && _tabs[2].Ref == radio1.Id
                && _tabs[0].Ref == book.Id && _tabs[1].ItemPath == tone.Path && _tabs[1].PositionMs > 500 && book.LastPage == bookPage, "live opens in a new tab, other tabs kept");
            Check(_tabStrip.Items.Count == 3 && _tabStrip.Items[2].Active && _tabStrip.Items[2].Glyph == "📻", "live tab glyph");
            // تغيير القناة: نفس تبويب البث (لا تبويب لكل قناة)
            PlayLive(radio2);
            Check(_currentLive == radio2 && _tabs.Count == 3 && _activeTab == 2 && _tabs[2].Ref == radio2.Id && _tabs[2].Title == radio2.Name, "changing channel reuses the live tab");
            // الرجوع إلى الفيديو ثم إلى البث
            ActivateTab(1);
            Check(Until(() => _currentVideo == tone && _mp.State == VLCState.Playing, 20_000) && _currentLive == null && _tabs.Count == 3 && _activeTab == 1, "back to the video from live");
            ActivateTab(2);
            Check(_currentLive?.Url == wav && _activeTab == 2 && _tabs.Count == 3 && tone.LastPositionMs > 500, "back to the live tab");
            // إغلاق تبويب البث يعيد الرئيسية والتبويبات الأخرى كما هي
            CloseTab(2);
            Check(_currentLive == null && _tabs.Count == 2 && _activeTab == -1, "closing the live tab keeps the others");
            ActivateTab(0);
            Check(Until(() => ReaderShown && _currentBook == book, 20_000) && _activeTab == 0, "book back after live");

            // الراديو في الخلفية (ملاحظة مستخدم): «عبادتي» والكتاب لا يوقفانه، وزره في الشريط يرجع إليه ويوقفه
            // هنا يلزم أن يعمل الصوت فعلًا: المشغّل يفتح البث كعنوان، فالملف المحلي يُعطى بصيغة file://
            string wavUrl = new Uri(wav).AbsoluteUri;
            M3u.SmokeLocalFile = wavUrl;
            radio1 = new LiveChannel { Name = "Tab Radio", Url = wavUrl, Kind = LiveKind.Radio };
            PlayLive(radio1);
            Check(Until(() => _currentLive == radio1 && _mp.State == VLCState.Playing, 20_000) && _tabs.Count == 3, $"radio for the background checks ({_mp.State}, {_tabs.Count} tabs)");
            Check(!RadioInBackground && _tabStrip.RadioText.Length == 0, "no radio chip while the radio itself is shown");
            ShowIbada("adhkar");
            Until(() => _mp.State != VLCState.Playing, 800);
            Check(IbadaShown && _currentLive == radio1 && _mp.State == VLCState.Playing, "radio keeps playing under «عبادتي»: " + _mp.State);
            Check(RadioInBackground && _tabStrip.RadioText.Contains(radio1.Name) && !_tabStrip.RadioRectForTest.IsEmpty, "radio chip shown over «عبادتي»");
            Check(_tabStrip.Items.Count == 2 && !_tabStrip.Items.Any(it => it.Glyph == "📻"), "radio tab hidden while its chip is shown (no duplicate): " + string.Join(" | ", _tabStrip.Items.Select(it => it.Glyph + it.Title)));
            HideIbadaView();
            Check(!RadioInBackground && _tabStrip.RadioText.Length == 0 && _mp.State == VLCState.Playing, "chip gone when back to the radio");
            Check(_tabStrip.Items.Count == 3 && _tabStrip.Items.Any(it => it.Glyph == "📻" && it.Active), "radio tab back when the radio is shown");
            var radioMedia = _currentMedia;
            ActivateTab(0);
            Check(Until(() => ReaderShown && _currentBook == book, 20_000), "book over the radio");
            Until(() => _mp.State != VLCState.Playing, 800);
            Check(_currentLive == radio1 && _mp.State == VLCState.Playing && _tabs.Count == 3 && _activeTab == 0, "radio keeps playing under the book: " + _mp.State);
            Check(Until(() => RadioInBackground && _tabStrip.RadioText.Contains(radio1.Name), 2000), "radio chip over the book");
            SaveSmokeShot(this, "radio-background");
            ToggleBackgroundRadio();
            Check(Until(() => _mp.State == VLCState.Paused, 5000) && Until(() => _tabStrip.RadioPaused, 2000), "⏸ on the chip pauses the radio");
            ToggleBackgroundRadio();
            Check(Until(() => _mp.State == VLCState.Playing, 5000), "▶ on the chip resumes the radio");
            ShowRadioAgain();
            Check(!ReaderShown && _currentLive == radio1 && ReferenceEquals(_currentMedia, radioMedia) && _mp.State == VLCState.Playing && !RadioInBackground,
                "chip click returns to the same radio without reconnecting");
            Check(_tabs[_activeTab].Kind == WorkTab.LiveKind, "radio tab active again");
            ActivateTab(0);
            Check(Until(() => ReaderShown && _currentBook == book, 20_000) && RadioInBackground, "book over the radio again");
            int radioIdx = _tabs.FindIndex(t => t.Kind == WorkTab.LiveKind);
            ActivateTab(radioIdx);
            Check(!ReaderShown && ReferenceEquals(_currentMedia, radioMedia) && _currentLive == radio1, "radio tab returns without reconnecting");
            ActivateTab(0);
            Check(Until(() => ReaderShown && _currentBook == book, 20_000), "book over the radio a third time");
            StopBackgroundRadio();
            Check(_currentLive == null && ReaderShown && _currentBook == book && _tabs.Count == 2 && _tabs.All(t => t.Kind != WorkTab.LiveKind) && _activeTab == 0
                && _tabStrip.RadioText.Length == 0, "✕ on the chip stops the radio and keeps the book");
            Check(Until(() => _mp.State != VLCState.Playing, 5000), "radio silent after ✕");
            SaveSmokeShot(this, "tabs-strip");
            // الفأرة فوق الشريط بعد إغلاق تبويب وقبل إعادة الرسم (كان يرمي Index out of range عند إغلاق سبورة)
            var move = typeof(Control).GetMethod("OnMouseMove", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            _tabStrip.SetItems(new() { new TabStrip.Item("📖", "a", "", true), new TabStrip.Item("▶", "b", "", false), new TabStrip.Item("🧑‍🏫", "c", "", false) });
            _tabStrip.SetItems(new() { new TabStrip.Item("📖", "a", "", true) });
            for (int x = 0; x < _tabStrip.Width; x += 8) move.Invoke(_tabStrip, new object[] { new MouseEventArgs(MouseButtons.None, 0, x, _tabStrip.Height / 2, 0) });
            RefreshTabStrip();

            // جلسة من التبويبات المفتوحة
            var session = NewSessionDialog(fromTabs: true, name: "جلسة الفحص");
            Check(session != null && ActiveSession == session && session.Tabs.Count == 2 && _tabStrip.SessionActive && _tabStrip.SessionText.Contains("جلسة الفحص"), "session from open tabs");
            // إغلاق التبويب المعروض (Ctrl+W): يعود إلى الرئيسية، والجلسة تتبعه
            Check(HandleTabKeys(Keys.Control | Keys.W), "Ctrl+W handled");
            Check(!ReaderShown && _tabs.Count == 1 && _activeTab == -1 && _welcome.Visible && session!.Tabs.Count == 1 && session.Tabs[0].Ref == course.Id, "close shown tab → home, session mirrored");
            // الحفظ والاستعادة
            Check(_settings.OpenTabs.TryGetValue(_tabsKey, out var st) && st.Tabs.Count == 1 && st.SessionId == session.Id, "tabs state saved in settings");
            RestoreTabs();
            Check(_tabs.Count == 1 && _activeTab == -1 && _sessionId == session.Id && _tabStrip.Visible, "tabs restored");
            EndSession(markDone: false);
            Check(_sessionId == null && _tabs.Count == 1 && !session.Done, "session closed, tabs stay");
            CloseAllTabs();
            Check(_tabs.Count == 0 && _tabStrip.Items.Count == 0 && _tabStrip.Visible && _currentVideo == null, "all tabs closed (the 📚 button stays reachable)");
            OpenSession(session);
            Check(Until(() => _currentVideo == tone, 20_000) && _tabs.Count == 1 && _activeTab == 0 && ActiveSession == session, "session reopens its tabs");
            ShowSessionMenu(PointToScreen(Point.Empty));
            Check(LastSessionMenu?.Items.Count > 4, "session menu");
            LastSessionMenu?.Close();
            ShowTabMenu(0, PointToScreen(Point.Empty));
            Check(LastTabMenu?.Items.Count >= 6, "tab menu");
            LastTabMenu?.Close();
            EndSession(markDone: false);
            CloseAllTabs();

            // البرنامج واحد للجميع: الشريط الجانبي ثابت، والرئيسية حسب ما عندك (لا حسب دور)
            string RoleText() => string.Join("|", _homeRole.Controls.Cast<Control>().SelectMany(c => new[] { c }.Concat(c.Controls.Cast<Control>()).Concat(c.Controls.Cast<Control>().SelectMany(x => x.Controls.Cast<Control>())))
                .Select(c => c is ActionTile at ? at.Title + " " + at.Subtitle : c.Text + " " + c.AccessibleDescription));
            static IEnumerable<ToolStripMenuItem> All(ToolStripItemCollection c) => c.OfType<ToolStripMenuItem>().SelectMany(i => new[] { i }.Concat(All(i.DropDownItems)));
            int Heads() => _homeRole.Controls.OfType<Label>().Count(l => l.Tag as string == "head");
            IEnumerable<ActionTile> Tiles() => _homeRole.Controls.Cast<Control>().SelectMany(c => c is ActionTile t ? new[] { t } : c.Controls.OfType<ActionTile>());
            var savedSessions = _library.Sessions.ToList(); var savedClasses = _library.Classes.ToList();
            _library.Sessions.Clear(); _library.Classes.Clear();
            GoHome();
            RefreshHome();
            var rail = new[] { _activityHome, _activityExplorer, _activityClasses, _activityBoard, _activityDiagram, _activityNotebook, _activityPlan!, _activityReview, _activityLive, _activitySites, _activityIbada, _activityTools };
            Check(rail.All(b => b.Visible) && _activityExplorer.Parent!.Controls.OfType<GlyphButton>().Count(b => b.Visible) == rail.Length, "one rail for everyone: home, library, lessons, board, diagrams, notebooks, plan, review, live, sites, ibada, tools");
            // الشريط بمجموعات بارزة: عبادتي أولًا، ثم [الرئيسية المكتبة خطتي المراجعة] [سبورة دفاتر مخططات الحصص] [بث] [الأدوات]
            var order = new[] { _activityIbada, _activityHome, _activityExplorer, _activityPlan!, _activityReview, _activityBoard, _activityNotebook, _activityDiagram, _activityClasses, _activityLive, _activitySites, _activityTools };
            Check(order.Zip(order.Skip(1)).All(pr => pr.First.Top < pr.Second.Top), "rail order: " + string.Join(" ", order.OrderBy(rb => rb.Top).Select(rb => rb.Caption ?? "?")));
            Check(_activityHome.Top - _activityIbada.Bottom >= LogicalToDeviceUnits(8) && _activityBoard.Top - _activityReview.Bottom >= LogicalToDeviceUnits(8)
                && _activityLive.Top - _activityClasses.Bottom >= LogicalToDeviceUnits(8) && _activitySites.Top == _activityLive.Bottom && _activityTools.Top - _activitySites.Bottom >= LogicalToDeviceUnits(8)
                && _activityExplorer.Top == _activityHome.Bottom, "rail groups separated by a gap, buttons inside a group touch");
            Check(_boardQuick.Available && _notebookQuick.Available && _diagramQuick.Available && _lessonQuick.Available && _lessonQuick.Text!.Contains("شرح حصة"), "quick buttons «سبورة» «دفتر» and «شرح حصة» for everyone");
            // لا مجموعات ولا جلسات: عنوان واحد وأزرار صغيرة — ومن غير زر «المجموعات» (مكانها قائمة «الحصص»)
            // منذ 4.3.137: لا شيء يُعرض = لا قسم (كان ثلاثة أزرار عامة تزحم الرئيسية)، وأوامرها في «الحصص»
            var lm = LessonsMenuItems().OfType<ToolStripMenuItem>().Select(i => i.Text ?? "").ToList();
            Check(!_homeRole.Visible && lm.Any(t => t.Contains("شرح حصة")) && lm.Any(t => t.Contains("جلسة مذاكرة")),
                  "empty home: no generic lessons section, its commands in «الحصص»: " + string.Join(" | ", lm));
            Check(Tiles().All(t => t.Height <= LogicalToDeviceUnits(70)), "home action tiles are compact");
            // لا حصة ولا جلسة مفتوحة: لا زر «الحصص» في شريط التبويبات (يزاحم التبويبات وشريط المتصفح)، والقائمة نفسها في الشريط الجانبي وشريط القوائم
            Check(_tabStrip!.SessionText.Length == 0 && _tabStrip.SessionRectForTest.IsEmpty, "no «الحصص» button in the tab strip when nothing is open: " + _tabStrip.SessionText);
            ShowToolsMenu(_activityTools);
            var heads = LastToolsMenu!.Items.OfType<ToolStripLabel>().Select(x => x.Text).ToList();
            LastToolsMenu.Close();
            Check(heads.Contains("المذاكرة") && heads.Contains("الشرح") && heads.Contains("الحصص والجلسات"), "tools menu: " + string.Join("|", heads));
            Check(!All(_menu.Items).Any(i => (i.Text ?? "").Contains("أستخدم البرنامج")), "no role switch anywhere");
            var tmenu = LessonsMenuItems();
            Check(tmenu.OfType<ToolStripMenuItem>().Any(i => i.Text!.Contains("المجموعات والجدول")) && tmenu.OfType<ToolStripMenuItem>().Any(i => i.Text!.Contains("جلسة مذاكرة"))
                  && tmenu.OfType<ToolStripMenuItem>().Any(i => i.Text!.Contains("الحصص المحفوظة")) && tmenu.OfType<ToolStripMenuItem>().Any(i => i.ShortcutKeys == (Keys.Control | Keys.Alt | Keys.O)),
                "«الحصص» menu: groups, study sessions, saved lessons, open from file");
            ShowClassesActivityMenu(_activityClasses);
            Check(LastClassesMenu?.Visible == true, "rail «الحصص» opens the lessons menu");
            LastClassesMenu?.Close();
            // جلسة مذاكرة فقط: «جلساتك»
            var onlySes = new StudySession { Name = "جلسة فقط" };
            _library.Sessions.Add(onlySes);
            RefreshHome();
            Check(Heads() == 1 && RoleText().Contains("جلساتك") && RoleText().Contains("جلسة فقط"), "sessions home: " + RoleText());
            _library.Sessions.Remove(onlySes);
            // ومعها حصة اليوم وجلسة: البطاقات في صف، والأزرار الصغيرة اتنين فوق بعض جنبها (بعرض شاشة واسعة)
            var bothCls = new ClassGroup { Name = "فصل الفحص", Schedule = { new ClassSlot { Day = (int)DateTime.Now.DayOfWeek, Start = "23:50", Minutes = 5 } } };
            var bothSes = new StudySession { Name = "جلسة الفحص" };
            _library.Classes.Add(bothCls); _library.Sessions.Add(bothSes);
            RefreshHome();
            int keepW = _welcome.Width, keepH = _welcome.Height;
            var keepDock = _welcome.Dock;
            _welcome.Dock = DockStyle.None; _welcome.Size = new Size(LogicalToDeviceUnits(1380), LogicalToDeviceUnits(520));
            _welcome.PerformLayout();
            Check(_homeRole.Controls.OfType<FlowLayoutPanel>().Count(f => f.Controls.OfType<ActionTile>().Count() == 2) == 2 && RoleText().Contains("المجموعات والجدول")
                  && Heads() == 1 && RoleText().Contains("حصص اليوم") && RoleText().Contains("جلسة الفحص"), "home with cards: " + RoleText());
            Check(_homeRole.Height <= LogicalToDeviceUnits(240), $"home in one row on a wide screen: {_homeRole.Height}px");
            SaveSmokeShot(_welcome, "home-both");
            _welcome.Size = new Size(keepW, keepH); _welcome.Dock = keepDock;
            _library.Classes.Remove(bothCls); _library.Sessions.Remove(bothSes);
            var probe = new ClassGroup { Name = "مجموعة الغد", Schedule = { new ClassSlot { Day = ((int)DateTime.Now.DayOfWeek + 1) % 7, Start = "09:15", Minutes = 45 } } };
            _library.Classes.Add(probe);
            RefreshHome();
            Check(RoleText().Contains("لا حصص اليوم") && RoleText().Contains("09:15") && RoleText().Contains("مجموعة الغد"), "home shows the classes and the next one: " + RoleText());
            _library.Classes.Clear();
            _library.Sessions.AddRange(savedSessions); _library.Classes.AddRange(savedClasses);

            // جدول المجموعات: الوقت بالأرقام العربية، وإعادة التسمية بالمعرّف، والحذف بالغياب
            Check(TryParseTime("٨:٣٠", out var t1) && t1 == new TimeSpan(8, 30, 0) && TryParseTime("9.15", out var t2) && t2 == new TimeSpan(9, 15, 0) && !TryParseTime("25:00", out _), "time parsing");
            var keepCls = _library.Classes.Select(c => (c.Name, Day: -1, Start: "", Minutes: 45, Id: (string?)c.Id)).ToList();
            int today0 = (int)DateTime.Now.DayOfWeek;
            var rows = keepCls.Concat(new (string, int, string, int, string?)[]
            {
                ("فحص ٣/أ", today0, "08:00", 45, null), ("فحص ٣/أ", (today0 + 2) % 7, "10:00", 45, null),
                ("فحص ٣/ب", today0, "08:50", 45, null), ("فحص ٤/أ", today0, "09:40", 45, null),
                ("فحص ٤/ب", today0, "10:30", 45, null), ("فحص ٥/أ", today0, "11:20", 45, null)
            }).ToList();
            ApplyClassRows(rows);
            var a3 = _library.Classes.FirstOrDefault(c => c.Name == "فحص ٣/أ");
            Check(a3 != null && a3.Schedule.Count == 2 && _library.Classes.Count(c => c.Name.StartsWith("فحص")) == 5, "classes table creates 5 classes (one with 2 slots)");
            Check(TodaysClasses().Count(x => x.Class.Name.StartsWith("فحص")) == 5, "5 classes today");
            rows = rows.Where(r => r.Item1 != "فحص ٥/أ").Select(r => r.Item1 == "فحص ٣/أ" ? ("فحص ٣/أ (معدّل)", r.Item2, r.Item3, r.Item4, (string?)a3!.Id) : r).ToList();
            ApplyClassRows(rows);
            Check(a3!.Name == "فحص ٣/أ (معدّل)" && _library.Classes.Contains(a3) && a3.Schedule.Count == 2 && !_library.Classes.Any(c => c.Name == "فحص ٥/أ"), "rename keeps the class; a missing class is removed");
            GoHome();
            RefreshHome();
            Check(RoleText().Contains("حصص اليوم") && RoleText().Contains("فحص ٤/ب") && RoleText().Contains("ابدأ الحصة"), "teacher home: today's class cards");
            SaveSmokeShot(_welcome, "teacher-home");
            SmokeDialogShots = true;
            try { ClassesManagerDialog(); } finally { SmokeDialogShots = false; }
            _library.Classes.RemoveAll(c => c.Name.StartsWith("فحص"));

            // مجموعة بجدول، والحصة التالية تبدأ من حيث توقفت المجموعة
            RefreshTabStrip();
            var cls = NewClassDialog("الصف الأول — أ")!;
            cls.Schedule.Add(new ClassSlot { Day = (int)DateTime.Now.DayOfWeek, Start = "00:00", Minutes = 1439 });
            Check(TodaysClasses().Any(x => x.Class == cls), "today's classes");
            var lesson1 = WaitT(StartClassAsync(cls))!;
            Check(ActiveSession == lesson1 && lesson1.Lesson && lesson1.ClassId == cls.Id && cls.CurrentSessionId == lesson1.Id && _tabs.Count == 2 && lesson1.BoardId != null && lesson1.NotebookId == cls.NotebookId,
                "class session started = «شرح حصة» of the class (board + class notebook)");
            Check(_tabStrip.ActionText.Contains("إنهاء الحصة") && _tabStrip.SessionText.Contains("👥") && (_tabStrip.SessionText.Contains("متبقٍ") || DateTime.Now.TimeOfDay > new TimeSpan(23, 58, 0)), "lesson strip: name, time left, «إنهاء الحصة»: " + _tabStrip.SessionText);
            OpenBook(classBook);
            Check(Until(() => ReaderShown && _currentBook == classBook && _reader!.Info != null, 20_000), "class book opens");
            _ = _reader!.GoToAsync(7);
            Check(Until(() => classBook.LastPage == 7, 10_000), "class book page 7");
            lesson1.Plan = "المتغيرات"; lesson1.Homework = "حل تمارين الصفحة 7";
            EndSession(markDone: true);
            Check(lesson1.Done && lesson1.Tabs.Count == 3 && lesson1.Tabs.First(t => t.Ref == classBook.Id).Page == 7 && _tabStrip.ActionText == "", "lesson ends with its place");
            CloseAllTabs();
            // مجموعة أخرى قرأت الكتاب نفسه إلى صفحة 3 (الموضع العام يتغيّر)
            OpenBook(classBook, 3);
            Check(Until(() => ReaderShown && classBook.LastPage == 3, 20_000), "global place moved to 3");
            CloseAllTabs();
            var lesson2 = WaitT(StartClassAsync(cls))!;
            Check(lesson2 != lesson1 && lesson2.Name.EndsWith("2") && lesson2.Tabs.Count == 3 && lesson2.Tabs[0].Ref == classBook.Id && lesson2.BoardId != lesson1.BoardId
                  && lesson2.NotebookId == lesson1.NotebookId && lesson2.NotebookSection != lesson1.NotebookSection && cls.CurrentSessionId == lesson2.Id && lesson2.StartTabs?.Count == 1 && lesson2.StartTabs[0].Page == 7,
                "next lesson continues the class book (not the old board), new board + new notebook section");
            // الحصة تُفتح للشرح على سبورتها (والأدوات جاهزة)، والكتاب في تبويبه من موضع المجموعة
            Check(Until(() => ReaderShown && _currentBook?.Id == lesson2.BoardId, 20_000), "lesson 2 opens on its board");
            ActivateTab(_tabs.FindIndex(t => t.Ref == classBook.Id));
            Check(Until(() => ReaderShown && _currentBook == classBook && classBook.LastPage == 7, 20_000), $"class continues from its own page (7), not the global one ({classBook.LastPage})");
            GoHome();
            Check(Until(() => _welcome.Visible, 5000), "home");
            RefreshHome();
            Check(RoleText().Contains("الصف الأول — أ") && RoleText().Contains("جارية الآن") && RoleText().Contains("إنهاء الحصة"), "home card shows the running lesson: " + RoleText());
            SmokeDialogShots = true;
            try { SessionNotesDialog(lesson1); ClassScheduleDialog(cls); EndLessonDialog(lesson2); } finally { SmokeDialogShots = false; }
            ActivateTab(0);
            Check(Until(() => ReaderShown && _currentBook == classBook && _reader!.Info != null && classBook.LastPage == 7, 20_000), "back to the class book (page 7)");
            Thread.Sleep(400); Application.DoEvents();
            _ = _reader!.GoToAsync(9);
            Check(Until(() => classBook.LastPage == 9, 10_000), "lesson 2 reaches page 9");
            EndLesson(lesson2, "  تمارين الصفحة 9  ");
            Check(lesson2.Done && lesson2.Homework == "تمارين الصفحة 9" && lesson2.Tabs[0].Page == 9 && _sessionId == null && _tabs.Count == 3, "end lesson: homework + place, tabs stay open");

            // فصل آخر يأخذ الدرس نفسه لأول مرة: يبدأ من حيث بدأت الحصة السابقة (7)، لا من حيث انتهت (9)
            var clsB = NewClassDialog("الصف الأول — ب")!;
            var lessonB = WaitT(StartClassAsync(clsB))!;
            Check(lessonB.ClassId == clsB.Id && lessonB.Tabs.Count == 3 && lessonB.Tabs[0].Page == 7 && lessonB.NotebookId != lesson2.NotebookId, $"first lesson of another class starts where the lesson started (7): {lessonB.Tabs.FirstOrDefault()?.Page}");
            Check(Until(() => ReaderShown && _currentBook?.Id == lessonB.BoardId, 20_000), "class B lesson opens on its board");
            ActivateTab(_tabs.FindIndex(t => t.Ref == classBook.Id));
            Check(Until(() => ReaderShown && _currentBook == classBook && classBook.LastPage == 7, 20_000), "class B book at page 7");
            // الانتقال لفصل آخر ينهي الحصة المفتوحة ويحفظ موضعها
            var lesson3 = WaitT(StartClassAsync(cls))!;
            Check(lessonB.Done && lesson3.ClassId == cls.Id && lesson3.Tabs[0].Page == 9 && ActiveSession == lesson3, "switching class ends the open lesson; class A continues from 9");
            Check(Until(() => ReaderShown && _currentBook?.Id == lesson3.BoardId, 20_000), "class A lesson opens on its board");
            ActivateTab(_tabs.FindIndex(t => t.Ref == classBook.Id));
            Check(Until(() => ReaderShown && _currentBook == classBook && classBook.LastPage == 9, 20_000), "class A book at page 9");
            SmokeDialogShots = true;
            try { PrepareClass(clsB); } finally { SmokeDialogShots = false; }
            var prepared = _library.Sessions.FirstOrDefault(x => x.Id == clsB.CurrentSessionId);
            Check(prepared != null && prepared != lessonB && !prepared.Done && prepared.Tabs.Count == 1 && prepared.Tabs[0].Page == 7 && ActiveSession == lesson3, "«حضّر» creates the next lesson of class B without opening it");
            EndSession(markDone: false);
            CloseAllTabs();
            Console.WriteLine("SMOKE tabs: ok");
        }
        finally
        {
            SmokeAskText = null;
            CloseAllTabs();
            _sessionId = null;
            _library.Sessions.RemoveAll(s => !sessionsBefore.Contains(s));
            foreach (var x in _library.Books.Where(x => !booksBefore.Contains(x) && x.IsBoard).ToList())
            {
                try { File.Delete(x.LocalPath); File.Delete(InkStore.FileFor(_libraryPath, x.Id)); } catch { }
                _library.Books.Remove(x);
            }
            _library.Courses.RemoveAll(c => !coursesBefore.Contains(c) && c != course);
            _library.Classes.RemoveAll(c => !classesBefore.Contains(c));
            _library.Courses.Remove(course);
            if (shelf != null)
            {
                _library.Books.RemoveAll(x => x.ShelfId == shelf.Id);
                _library.Shelves.Remove(shelf);
            }
            _library.Shelves.RemoveAll(x => !shelvesBefore.Contains(x) && !_library.Books.Any(b => b.ShelfId == x.Id));
            foreach (var t in keepTabs) _tabs.Add(t);
            _sessionId = keepSession;
            TabsChanged();
            RebuildTree();
            if (_shelfMode) RebuildShelf();
        }
    }
}
