using LecturePlayer.Data;
using LecturePlayer.UI;
using LibVLCSharp.Shared;

namespace LecturePlayer;

/// <summary>
/// فحوص 4.3.137 (IP-01..IP-07، HW-01، SP-01): تبويب «عبادتي» في أقصى اليسار بلون أخضر خفيف، ويومض وقت الصلاة
/// حتى يُفتح أو تمضي مدة الإشعار، ويُصغَّر أو يُخفى (ويظهر وحده وقت الصلاة)؛ والفك بالمعالج افتراضيًا
/// (تشوّه الإطار المتوقف مع كارت الشاشة)؛ وشاشة البداية.
/// </summary>
internal sealed partial class MainForm
{
    private void RunIbadaPinChecks(Action<string, string, Func<string?>> A, string dir)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(15); } return cond(); }
        var riyadh = new IbadaPlace { Name = "الرياض", CountryCode = "SA", Latitude = 24.68773, Longitude = 46.72185, TimeZone = "Asia/Riyadh" };
        var oldIbada = _settings.Ibada; var oldNow = IbadaNowForTest; var oldSound = IbadaSoundForTest; var oldAcc = _settings.Account;
        var sounds = new List<string>();
        try
        {
            _settings.Account = null;
            _settings.Ibada = new IbadaSettings { Place = riyadh, Remind = true, RemindBefore = 10, PauseAtAdhan = false, RemindAdhkar = false };
            IbadaSoundForTest = f => sounds.Add(f);
            var day = _settings.Ibada.For(new DateOnly(2026, 12, 7))!;
            void At(DateTime local) => IbadaNowForTest = () => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), riyadh.Zone());
            At(day.Asr.AddMinutes(-40));
            _ibadaAlert = null; _ibadaFired.Clear();
            if (IbadaShown) HideIbadaView();
            RefreshTabStrip();

            A("IP-01", "«عبادتي» في أقصى يسار الشريط، وزر الحصص بجواره، والتبويبات بعدهما", () =>
            {
                if (_tabStrip is not { Visible: true } ts) return "الشريط غير ظاهر";
                var pin = ts.PinRectForTest;
                if (pin.IsEmpty) return "التبويب غير ظاهر";
                if (pin.Left > ts.LogicalToDeviceUnits(8)) return $"ليس في أقصى اليسار: {pin.Left}";
                if (pin.Right > ts.Width / 2) return "يمتد إلى اليمين";
                if (!ts.SessionRectForTest.IsEmpty && ts.SessionRectForTest.Left < pin.Right) return "زر الحصص فوق «عبادتي»";
                var first = ts.FirstTabRectForTest;
                return first.IsEmpty || first.Left > pin.Right ? null : "تبويب فوق «عبادتي»";
            });

            A("IP-02", "لون «عبادتي» أخضر خفيف (لا أزرق التحديد ولا رمادي التبويبات)", () =>
            {
                foreach (var c in new[] { TabStrip.PinBack, TabStrip.PinBackHover, TabStrip.PinBackActive, TabStrip.PinBackFlash, TabStrip.PinText2 })
                    if (!(c.G > c.R + 15 && c.G > c.B + 15)) return "ليس أخضر: " + c;
                return TabStrip.PinBack.GetBrightness() < 0.3f ? null : "ساطع على الخلفية الداكنة";
            });

            A("IP-03", "عند دخول الوقت: يومض التبويب وينبّه بالصوت والشريط، ويتوقف الوميض بفتح «عبادتي»", () =>
            {
                sounds.Clear(); _ibadaFired.Clear(); HideBanner();
                At(day.Asr.AddMinutes(1));
                IbadaCheck(_settings.Ibada);
                if (_tabStrip!.PinFlash != true) return "لم يومض";
                if (!_tabStrip.PinText.Contains("العصر")) return "النص: " + _tabStrip.PinText;
                if (sounds.Count != 1) return "صوت التنبيه: " + sounds.Count;
                if (!(BannerActive && _bannerKey == "ibada")) return "لا شريط";
                bool p0 = _tabStrip.PinFlashPhaseForTest;
                if (!Until(() => _tabStrip.PinFlashPhaseForTest != p0, 2_000)) return "لا يتبدّل (وميض ثابت)";
                ShowIbada();
                bool ok = !_tabStrip.PinFlash && _ibadaAlert == null;
                HideIbadaView();
                HideBanner();
                return ok ? null : "ما زال يومض بعد فتح «عبادتي»";
            });

            A("IP-04", "الوميض يتوقف وحده بعد مدة الإشعار إن لم يُلتفت إليه، و«أكمل الفيديو» يوقفه أيضًا", () =>
            {
                _ibadaFired.Clear();
                At(day.Maghrib.AddMinutes(2));
                IbadaCheck(_settings.Ibada);
                if (!_tabStrip!.PinFlash) return "لم يومض";
                At(day.Maghrib.AddMinutes(AdhanWindowMinutes + 1));
                IbadaAlertExpire();
                if (_tabStrip.PinFlash || _ibadaAlert != null) return "ما زال يومض بعد مدة الإشعار";
                _ibadaFired.Clear();
                At(day.Isha.AddMinutes(1));
                IbadaCheck(_settings.Ibada);
                if (!_tabStrip.PinFlash) return "العشاء لم يومض";
                ResumeAfterIbada();
                HideBanner();
                return _tabStrip.PinFlash ? "«أكمل» لم يوقف الوميض" : null;
            });

            A("IP-05", "إيقاف الوميض من الإعدادات يُبقي التنبيه بالصوت دون وميض", () =>
            {
                _settings.Ibada.FlashAtAdhan = false;
                try
                {
                    sounds.Clear(); _ibadaFired.Clear();
                    At(day.Dhuhr.AddMinutes(1));
                    IbadaCheck(_settings.Ibada);
                    HideBanner();
                    return !_tabStrip!.PinFlash && sounds.Count == 1 ? null : $"وميض {_tabStrip!.PinFlash}، صوت {sounds.Count}";
                }
                finally { _settings.Ibada.FlashAtAdhan = true; }
            });

            A("IP-06", "تصغير «عبادتي» وإخفاؤه: المصغّر أضيق بلا كلمة «عبادتي»، والمخفي يختفي ويظهر وحده وقت الصلاة", () =>
            {
                _ibadaAlert = null; _ibadaFired.Clear();
                At(day.Asr.AddMinutes(-40));
                SetIbadaPinMode("full");
                int full = _tabStrip!.PinRectForTest.Width;
                SetIbadaPinMode("compact");
                var c = _tabStrip.PinRectForTest;
                if (c.IsEmpty || c.Width >= full || _tabStrip.PinText.Contains("عبادتي")) return $"المصغّر: {_tabStrip.PinText} ({c.Width} من {full})";
                if (c.Left > _tabStrip.LogicalToDeviceUnits(8)) return "المصغّر ليس في اليسار";
                SetIbadaPinMode("hidden");
                HideBanner();
                if (!_tabStrip.PinRectForTest.IsEmpty || _tabStrip.PinText.Length > 0) return "المخفي ظاهر: " + _tabStrip.PinText;
                if (_tabStrip.SessionRectForTest is { IsEmpty: false } sr && sr.Left > _tabStrip.LogicalToDeviceUnits(8)) return "بقي فراغ مكان المخفي";
                At(day.Asr.AddMinutes(1));
                IbadaCheck(_settings.Ibada);
                HideBanner();
                if (_tabStrip.PinRectForTest.IsEmpty || !_tabStrip.PinFlash) return "لم يظهر وقت الصلاة وهو مخفي";
                ShowIbada();
                HideIbadaView();
                if (!_tabStrip.PinRectForTest.IsEmpty) return "لم يعد مخفيًا بعد الالتفات";
                if (Storage.LoadSettings().Ibada.PinMode != "hidden") return "الاختيار لم يُحفظ";
                SetIbadaPinMode("full");
                HideBanner();
                return _tabStrip.PinText.Contains("عبادتي") ? null : "لم يعد كاملًا";
            });

            A("IP-07", "زر الفأرة الأيمن على «عبادتي»: كامل ومصغّر ومخفي، والمختار عليه علامة", () =>
            {
                SetIbadaPinMode("compact");
                try
                {
                    ShowIbadaPinMenu(_tabStrip!.PointToScreen(new Point(10, 10)));
                    var m = LastIbadaPinMenu;
                    if (m == null) return "لا قائمة";
                    var items = m.Items.OfType<ToolStripMenuItem>().ToList();
                    m.Close();
                    if (items.Count < 3 || !items[0].Text!.Contains("كامل") || !items[1].Text!.Contains("مصغّر") || !items[2].Text!.Contains("إخفاء")) return "العناصر: " + string.Join(" | ", items.Select(i => i.Text));
                    return !items[0].Checked && items[1].Checked && !items[2].Checked ? null : "العلامة على غير المختار";
                }
                finally { SetIbadaPinMode("full"); HideBanner(); }
            });
        }
        finally
        {
            _ibadaAlert = null;
            _settings.Ibada = oldIbada; IbadaNowForTest = oldNow; IbadaSoundForTest = oldSound; _settings.Account = oldAcc;
            _ibadaFired.Clear();
            RefreshTabStrip();
        }

        A("HW-01", "الفيديو يُفك بالمعالج افتراضيًا (كارت الشاشة كان يشوّه الإطار المتوقف واللقطة)، وكارت الشاشة باختيار المستخدم", () =>
        {
            if (new AppSettings().HardwareDecoding) return "الافتراضي: كارت الشاشة";
            if (_mp.EnableHardwareDecoding != _settings.HardwareDecoding) return "المشغّل لا يتبع الإعداد";
            string tdir = Path.Combine(dir, "فك-الفيديو");
            Directory.CreateDirectory(tdir);
            string tone = Path.Combine(tdir, "نغمة.wav");
            WriteToneWav(tone, 5);
            bool old = _settings.HardwareDecoding;
            try
            {
                _settings.HardwareDecoding = false;
                PlayMedia(new Media(_libVLC, tone, FromType.FromPath));
                if (!LastMediaSoftwareDecode) return "لم يُطلب الفك بالمعالج";
                if (!Until(() => _mp.State is VLCState.Playing or VLCState.Ended, 10_000)) return "لم يعمل بالفك بالمعالج: " + _mp.State;
                StopPlaybackCore(clearCurrent: true);
                _settings.HardwareDecoding = true;
                PlayMedia(new Media(_libVLC, tone, FromType.FromPath));
                bool hw = !LastMediaSoftwareDecode;
                StopPlaybackCore(clearCurrent: true);
                return hw ? null : "اختيار كارت الشاشة لم يُحترم";
            }
            finally { _settings.HardwareDecoding = old; _mp.EnableHardwareDecoding = old; }
        });

        A("HW-02", "لا تغبيش بعد التقديم والتأخير: VLC لا يرمي إطارات مرجعية حين يتأخر ولا يعرض الإطارات الناقصة", () =>
        {
            foreach (string o in new[] { "--no-avcodec-hurry-up", "--no-avcodec-corrupted" })
                if (!VlcCoreOptions.Contains(o)) return "ينقص خيار " + o;
            // الخيارات يجب أن يقبلها VLC نفسه (خيار غير معروف يُفشل إنشاء المكتبة كلها)
            try { using var probe = new LibVLC(VlcCoreOptions.Append("--vout=dummy").Append("--aout=adummy").ToArray()); }
            catch (Exception ex) { return "VLC رفض الخيارات: " + ex.Message; }
            return null;
        });

        A("HM-01", "الرئيسية الجديدة: ترويسة بـ «＋ أضف» و«خطتي»، وبطاقات ملخّص متساوية من اليمين، ولا أزرار إضافة فوق الدورات، والموضوعات بجوار العنوان من اليمين", () =>
        {
            if (!HasLibrary) return null;
            // الرئيسية القديمة (تبقى بلا مكتبة، ومع الحصص، وإن تعطل WebView2): الجديدة في HN-01..HN-10
            HomeWebDisabledForTest = true;
            try { return HomeLegacyLayoutProblem(); }
            finally { HomeWebDisabledForTest = false; RefreshHome(); }
        });

        string? HomeLegacyLayoutProblem()
        {
            GoHome();
            RefreshHome();
            Application.DoEvents();
            if (!_welcome.Visible || !_homeTop.Visible || _homeAddButton is not { Visible: true }) return "لا ترويسة";
            if (_homeGreet.Text is not ("صباح الخير" or "مساء الخير") || _homeDate.Text.Length < 8) return "التحية: " + _homeGreet.Text + " " + _homeDate.Text;
            bool emptyLib = _library.Courses.Count == 0 && _library.Books.Count == 0;
            if (!emptyLib && _homeActions.Visible) return "أزرار الإضافة ما زالت فوق الدورات";
            var cards = new[] { _homeCardIbada, _homeCardPlan, _homeCardStudy }.Where(c => c.Visible).ToList();
            if (cards.Count < 2) return "بطاقات الملخّص: " + cards.Count;
            int right = _homeSummary.DisplayRectangle.Right;
            if (Math.Abs(cards[0].Right - right) > 2) return $"البطاقة الأولى ليست على اليمين: {cards[0].Right} من {right}";
            if (cards.Select(c => c.Width).Distinct().Count() != 1) return "البطاقات غير متساوية";
            if (cards.Zip(cards.Skip(1)).Any(p => p.Second.Top == p.First.Top && p.Second.Right > p.First.Left)) return "البطاقات متداخلة أو غير مرتبة من اليمين";
            if (cards.Any(c => c.Width < LogicalToDeviceUnits(240) && cards.Count > 1 && cards.Select(x => x.Top).Distinct().Count() == 1)) return "بطاقات ضيقة في صف واحد (تُقص نصوصها)";
            if (!HomeSummaryTextForTest.Contains("⏱") || !HomeSummaryTextForTest.Contains("📅")) return "نص الملخّص: " + HomeSummaryTextForTest;
            if (_homeTitle.Parent != _homeSection || _homeTitle.Right < _homeSection.ClientSize.Width - LogicalToDeviceUnits(4)) return "العنوان ليس على اليمين";
            if (_homeTopics.Visible && _homeTopics.Controls.Count > 0)
            {
                var first = _homeTopics.Controls[0];
                var firstScreen = _homeTopics.RectangleToScreen(first.Bounds);
                var titleScreen = _homeSection.RectangleToScreen(_homeTitle.Bounds);
                if (firstScreen.Right > titleScreen.Left + 2 || firstScreen.Right < titleScreen.Left - LogicalToDeviceUnits(60)) return $"الموضوعات لا تبدأ بجوار العنوان: {firstScreen.Right} و{titleScreen.Left}";
            }
            ShowHomeAddMenu(_homeAddButton);
            var items = LastHomeAddMenu?.Items.OfType<ToolStripMenuItem>().Select(i => i.Text ?? "").ToList() ?? new();
            LastHomeAddMenu?.Close();
            if (items.Count < 7 || !items.Any(t => t.Contains("مجلد")) || !items.Any(t => t.Contains("يوتيوب")) || !items.Any(t => t.Contains("خطتي"))) return "قائمة «أضف»: " + string.Join(" | ", items);
            SaveSmokeShot(this, "home-redesign");
            return null;
        }

        A("SP-01", "شاشة البداية: تظهر وتُرسم فورًا بلا سرقة التركيز، وخفيفة (أقل من 150 مللي ثانية)", () =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            using var sp = new Splash(CrashReport.Version);
            sp.ShowNow();
            long ms = sw.ElapsedMilliseconds;
            try
            {
                if (!sp.Visible) return "لم تظهر";
                if (sp.ShowInTaskbar || sp.FormBorderStyle != FormBorderStyle.None) return "ليست شاشة بداية";
                if (Form.ActiveForm == sp) return "سرقت التركيز";
                var scr = Screen.FromControl(sp).WorkingArea;
                if (Math.Abs(sp.Left + sp.Width / 2 - (scr.Left + scr.Width / 2)) > 4) return "ليست في الوسط";
                return ms < 150 ? null : $"بطيئة: {ms} مللي ثانية";
            }
            finally { sp.Close(); }
        });
    }

    /// <summary>
    /// فحوص إزالة نوشن (4.3.138، NT-01..04): لا قائمة ولا إعداد ولا كود اتصال ولا مزامنة في الخلفية،
    /// ومفتاحه القديم يُمسح من ملف الإعدادات، ومعرّفاته في ملف المكتبة تبقى مخفية (لا يضيع شيء عند الدمج).
    /// </summary>
    private void RunRemovedSyncChecks(Action<string, string, Func<string?>> A, string dir)
    {
        static IEnumerable<string> Texts(ToolStripItemCollection items)
        {
            foreach (ToolStripItem it in items)
            {
                yield return it.Text ?? "";
                if (it is ToolStripMenuItem mi) foreach (var x in Texts(mi.DropDownItems)) yield return x;
            }
        }
        static bool HasOldSync(string t) => t.Contains("نوشن") || t.Contains("Notion", StringComparison.OrdinalIgnoreCase);

        A("NT-01", "لا «نوشن» في أي قائمة: الموضوع والدورة والمحاضرة والفيديو (ولو كان مربوطًا بنوشن من قبل)", () =>
        {
            var t = new Topic { Name = "موضوع قديم", Notion = new NotionTopicLink { Layout = 2, PageId = "tp", CoursesDbId = "cdb", CoursesDsId = "cds" } };
            var c = new Course { Name = "دورة", TopicId = t.Id, NotionPageId = "cp", NotionDsId = "cds" };
            var g = new LectureGroup { Name = "محاضرة", NotionPageId = "gp", NotionDsId = "lds" };
            var v = new VideoItem { Path = @"C:
t.mp4", Title = "v", NotionBlockId = "vb" };
            g.Videos.Add(v); c.Groups.Add(g);
            _library.Topics.Add(t); _library.Courses.Add(c);
            try
            {
                var bad = new List<string>();
                void Scan(string what, Action<ToolStripItemCollection> build)
                {
                    using var m = new ContextMenuStrip();
                    build(m.Items);
                    bad.AddRange(Texts(m.Items).Where(HasOldSync).Select(x => what + ": " + x));
                }
                Scan("الموضوع", items => BuildTopicMenu(t, items));
                Scan("الدورة", items => BuildCourseMenu(c, items));
                Scan("المحاضرة", items => BuildGroupMenu(g, items));
                Scan("الفيديو", items => BuildVideoMenu(v, items));
                return bad.Count == 0 ? null : string.Join(" | ", bad);
            }
            finally { _library.Courses.Remove(c); _library.Topics.Remove(t); }
        });

        A("NT-02", "لا كود لنوشن في البرنامج: لا عميل اتصال ولا مزامنة ولا أوامر (يبقى نوع المعرّفات القديمة وحده)", () =>
        {
            var asm = typeof(MainForm).Assembly;
            var types = asm.GetTypes().Where(x => x.Name.Contains("Notion", StringComparison.OrdinalIgnoreCase) && !x.Name.StartsWith("<")).Select(x => x.Name).Distinct().ToList();
            if (types.Any(x => x != nameof(NotionTopicLink))) return "أنواع: " + string.Join("، ", types);
            var members = typeof(MainForm).GetMembers(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                .Where(m => m.Name.Contains("Notion", StringComparison.OrdinalIgnoreCase)).Select(m => m.Name).Distinct().ToList();
            if (members.Count > 0) return "في MainForm: " + string.Join("، ", members);
            return typeof(AppSettings).GetProperties().Any(p => p.Name.Contains("Notion")) ? "إعدادات نوشن في AppSettings" : null;
        });

        A("NT-03", "مفتاح نوشن القديم وصفحته يُمسحان من ملف الإعدادات (ومن نسخته السليمة) عند الفتح، وباقي الإعدادات كما هي", () =>
        {
            string d = Path.Combine(dir, "إعدادات-نوشن");
            Directory.CreateDirectory(d);
            string path = Path.Combine(d, "settings.json");
            File.WriteAllText(path, "{\"DailyGoalMinutes\": 75, \"NotionTokenProtected\": \"AQAAAsecret\", \"NotionParentPage\": \"https://www.notion.so/x\", \"NotionAutoSync\": true}");
            var s = Storage.LoadSettingsFrom(path);
            if (s.DailyGoalMinutes != 75) return "ضاع إعداد آخر";
            string now = File.ReadAllText(path), bak = Path.Combine(d, "settings.bak.json");
            if (Storage.LegacyNotionKeys.Any(k => now.Contains(k))) return "المفتاح بقي في الملف";
            return File.Exists(bak) && Storage.LegacyNotionKeys.Any(k => File.ReadAllText(bak).Contains(k)) ? "المفتاح بقي في النسخة السليمة" : null;
        });

        A("NT-04", "معرّفات نوشن القديمة في ملف المكتبة تبقى بعد الحفظ والفتح (لا يضيع شيء عند الدمج مع جهاز عليه إصدار أقدم)", () =>
        {
            var lib = new CourseLibrary();
            var t = new Topic { Name = "م", Notion = new NotionTopicLink { Layout = 2, PageId = "tp" } };
            var c = new Course { Name = "د", TopicId = t.Id, NotionPageId = "cp" };
            var g = new LectureGroup { Name = "ح", NotionPageId = "gp", Plan = new LecturePlan { Date = new DateTime(2026, 12, 1) } };
            c.Groups.Add(g); lib.Topics.Add(t); lib.Courses.Add(c);
            var back = System.Text.Json.JsonSerializer.Deserialize<CourseLibrary>(Storage.Serialize(lib), Storage.JsonOptions)!;
            return back.Topics[0].Notion?.PageId == "tp" && back.Courses[0].NotionPageId == "cp" && back.Courses[0].Groups[0].NotionPageId == "gp"
                   && back.Courses[0].Groups[0].Plan?.Date == g.Plan.Date ? null : "ضاعت معرّفات أو خطة قديمة";
        });
    }
}
