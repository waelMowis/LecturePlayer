using System.Net.Http;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// فحوص الرئيسية الجديدة (HN-01..HN-10): تظهر كاملة بلا وميض وبلا شريط تشغيل، وتتصرف أوامرها،
/// ولا تُرسم إلا ما تغيّر، وحركة الأذان، وصورة الفتح الفوري، والتباين وصور في كل ثيم (SMOKESHOT home-web-…)،
/// والرجوع للرئيسية القديمة عند الحاجة، وإصلاح «الرئيسية المبنية وهي مخفية».
/// </summary>
internal sealed partial class MainForm
{
    private void RunHomeWebChecks(Action<string, string, Func<string?>> A, string dir, Func<Func<Task>, bool> RunTask)
    {
        static bool Until(Func<bool> c, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (c()) return true; Application.DoEvents(); Thread.Sleep(15); } return c(); }
        static void Pump(int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { Application.DoEvents(); Thread.Sleep(15); } }
        string? Eval(string js)
        {
            var core = _homeWeb?.WebForTest.CoreWebView2;
            if (core == null) return null;
            var t = core.ExecuteScriptAsync(js);
            if (!Until(() => t.IsCompleted, 8_000) || t.IsFaulted) return null;
            return UdemyWeb.Unwrap(t.Result) ?? t.Result;
        }

        // صورة بعرض أكبر (المكتبة مطوية): شاشة CI عرضها 1024 فقط، فالرئيسية بجوار المكتبة عمود واحد
        void WideHomeShot(string name)
        {
            bool fold = !_split.Panel2Collapsed;
            if (fold) ToggleSidePanel();
            try { Pump(700); SaveSmokeShot(this, name); }
            finally { if (fold) ToggleSidePanel(); }
        }

        var riyadh = new IbadaPlace { Name = "الرياض", CountryCode = "SA", Latitude = 24.68773, Longitude = 46.72185, TimeZone = "Asia/Riyadh" };
        var oldIbada = _settings.Ibada; var oldNow = IbadaNowForTest; string oldFilter = _settings.HomeTopicFilter; string oldTheme = ThemeManager.Choice;
        try
        {
            string hdir = Path.Combine(dir, "الرئيسية-الجديدة");
            Directory.CreateDirectory(hdir);
            string tone = Path.Combine(hdir, "نغمة.wav");
            WriteToneWav(tone, 20);
            var topic = new Topic { Name = "برمجة" };
            var lib = new CourseLibrary { Name = "رئيسية" };
            lib.Topics.Add(topic);
            var recent = new Course { Name = "03 C# Advanced", TopicId = topic.Id };
            var w1 = new LectureGroup { Name = "الأسبوع 1" }; var w2 = new LectureGroup { Name = "الأسبوع 2" };
            recent.Groups.Add(w1); recent.Groups.Add(w2);
            for (int i = 1; i <= 4; i++)
                (i <= 2 ? w1 : w2).Videos.Add(new VideoItem { Path = tone, Title = $"0{i} - Lesson {i}", DurationMs = 20_000, Watched = i == 1, UpdatedUtc = i == 1 ? DateTime.UtcNow.AddHours(-3) : default });
            var other = new Course { Name = "سورة البقرة", Groups = { new LectureGroup { Name = "تلاوة", Videos = { new VideoItem { Path = tone, Title = "الجزء الأول", DurationMs = 20_000 } } } } };
            lib.Courses.Add(other);
            lib.Courses.Add(recent);
            string lf = Path.Combine(hdir, "رئيسية" + Storage.LibraryExtension);
            Storage.SaveLibrary(lf, lib);
            string empty = Path.Combine(hdir, "فارغة" + Storage.LibraryExtension);
            Storage.SaveLibrary(empty, new CourseLibrary { Name = "فارغة" });
            _settings.Ibada = new IbadaSettings { Place = riyadh, Remind = false, RemindAdhkar = false };

            A("HN-01", "الرئيسية الجديدة تظهر كاملة: «تابع من حيث توقفت» لآخر دورة، والدورات، و«يومك»، بلا الرئيسية القديمة ولا شريط التشغيل", () =>
            {
                if (!RunTask(() => SwitchLibraryQuietAsync(lf, remember: false)) || !SamePath(_libraryPath, lf)) return "فتح المكتبة";
                GoHome();
                if (!Until(() => _homeWeb is { PageReady: true }, 25_000)) return "الصفحة لم تجهز" + (_homeWeb?.Failed == true ? " (WebView2 فشل)" : "");
                Pump(300);
                if (!_homeWebMode || _homeWeb is not { Visible: true }) return "الرئيسية الجديدة ليست ظاهرة";
                if (!Until(() => !_homeWeb.ShotCoveringForTest, 2_000)) return "صورة الفتح ما زالت تغطي الصفحة (الرئيسية تظهر فارغة)";
                if (_homeCards.Visible || _homeTop.Visible || _homeSummary.Visible) return "الرئيسية القديمة ظاهرة تحتها";
                if (_controlCard.Visible) return "شريط التشغيل ظاهر في الرئيسية";
                if (Eval("document.querySelector('.hero h2') && document.querySelector('.hero h2').textContent") != recent.Name) return "«تابع من حيث توقفت» ليست آخر دورة: " + Eval("document.querySelector('.hero h2')?.textContent");
                if (Eval("document.querySelector('.hero .lec.cur .x').textContent") != "02 - Lesson 2") return "المحاضرة التالية: " + Eval("document.querySelector('.hero .lec.cur .x')?.textContent");
                if (Eval("String(document.querySelectorAll('.hero .lec').length)") != "4") return "محاضرات «تابع»: " + Eval("String(document.querySelectorAll('.hero .lec').length)");
                if (Eval("String(document.querySelectorAll('.cards .cc').length)") != "1") return "بطاقات الدورات: " + Eval("String(document.querySelectorAll('.cards .cc').length)");
                if (Eval("String(!!document.querySelector('.pray') && !!document.querySelector('.study .ring'))") != "true") return "«يومك» ناقص";
                if (Eval("String(document.querySelectorAll('.seg button').length)") is not ("2" or "3")) return "فلتر الموضوعات";
                // على الشاشة فعلًا (لا يكفي أن الصفحة فيها النص): ألوان كثيرة في مكان الرئيسية، لا لون خلفية واحد
                Pump(300);
                var r = _homeWeb.RectangleToScreen(_homeWeb.ClientRectangle);
                using (var bmp = new Bitmap(Math.Max(1, r.Width), Math.Max(1, r.Height)))
                {
                    using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(r.Location, Point.Empty, r.Size);
                    var colors = new HashSet<int>();
                    for (int y = 0; y < bmp.Height; y += 4) for (int x = 0; x < bmp.Width; x += 4) colors.Add(bmp.GetPixel(x, y).ToArgb());
                    if (colors.Count < 12) return $"الرئيسية فارغة على الشاشة ({colors.Count} ألوان)";
                }
                SaveSmokeShot(this, "home-web");
                return null;
            });

            A("HN-02", "شريط التشغيل يعود مع الفيديو ويختفي في الرئيسية، ولا يضيع بعد «عبادتي»", () =>
            {
                if (!_homeWebMode) return "ليست الرئيسية الجديدة";
                var g = recent.Groups[0];
                PlayVideo(g, g.Videos[1]);
                if (!Until(() => _controlCard.Visible, 5_000)) return "لم يظهر مع الفيديو";
                GoHome();
                if (_controlCard.Visible) return "ظاهر بعد الرجوع للرئيسية";
                ShowIbada();
                GoHome();
                PlayVideo(g, g.Videos[1]);
                if (!Until(() => _controlCard.Visible, 5_000)) return "ضاع بعد «عبادتي» من الرئيسية";
                GoHome();
                return null;
            });

            A("HN-03", "أوامر الصفحة: فلتر الموضوع، و«أضف»، و«المحاضرات» تفتح الدورة في المكتبة", () =>
            {
                OnHomeCommand("topic", topic.Id, Cursor.Position, Array.Empty<string>());
                if (_settings.HomeTopicFilter != topic.Id) return "الفلتر لم يتغير";
                if (!Until(() => Eval("document.querySelector('.seg button.on')?.textContent") == topic.Name, 5_000)) return "زر الموضوع ليس مختارًا";
                OnHomeCommand("topic", "", Cursor.Position, Array.Empty<string>());
                LastHomeAddMenu = null;
                OnHomeCommand("add", "", Cursor.Position, Array.Empty<string>());
                var items = LastHomeAddMenu?.Items.OfType<ToolStripMenuItem>().Select(i => i.Text ?? "").ToList() ?? new();
                LastHomeAddMenu?.Close();
                if (!items.Any(t => t.Contains("مجلد")) || !items.Any(t => t.Contains("يوتيوب"))) return "قائمة «أضف»: " + string.Join(" | ", items);
                OnHomeCommand("lectures", recent.Id, Cursor.Position, Array.Empty<string>());
                Pump(200);
                return _split.Panel2Collapsed ? "المكتبة مطوية" : null;
            });

            A("HN-04", "التحديث الدوري لا يعيد رسم الصفحة إن لم يتغير شيء (لا وميض)", () =>
            {
                if (_homeWeb == null) return "لا صفحة";
                RenderWebHome();
                int n = _homeWeb.RendersForTest;
                RenderWebHome(); RenderWebHome();
                return _homeWeb.RendersForTest == n ? null : $"أُعيد الرسم {_homeWeb.RendersForTest - n} مرة";
            });

            A("HN-05", "وقت الأذان: جزء الصلاة يتحرك ويكتب «أذان المغرب» أول 10 دقائق، ثم يعود كما كان", () =>
            {
                var day = _settings.Ibada.For(new DateOnly(2026, 12, 14))!;
                void At(DateTime local) => IbadaNowForTest = () => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), riyadh.Zone());
                At(day.Maghrib.AddMinutes(2));
                RenderWebHome();
                if (!Until(() => Eval("String(!!document.querySelector('.pray.adhan'))") == "true", 5_000)) return "لا حركة عند الأذان";
                if (Eval("document.querySelector('.adhanTop .nm').textContent") != "أذان المغرب") return "النص: " + Eval("document.querySelector('.adhanTop .nm')?.textContent");
                // «تقليل الحركة» في ويندوز (كما في أجهزة CI): تبقى العلامة ثابتة بلا حركة، وهذا مقصود
                if (Eval("String(matchMedia('(prefers-reduced-motion: reduce)').matches || document.getAnimations().length > 0)") != "true") return "لا حركة فعلية";
                WideHomeShot("home-adhan");
                At(day.Maghrib.AddMinutes(12));
                RenderWebHome();
                if (!Until(() => Eval("String(!!document.querySelector('.pray.adhan'))") == "false", 5_000)) return "الحركة لم تنتهِ بعد 10 دقائق";
                return null;
            });

            A("HN-06", "صورة الفتح الفوري تُحفظ بعد ظهور الرئيسية (للتشغيل التالي)", () =>
            {
                string shot = Path.Combine(HomeWebView.PageDir, "shot.png");
                var since = DateTime.UtcNow.AddSeconds(-1);
                RenderWebHome();
                if (!Until(() => File.Exists(shot) && File.GetLastWriteTimeUtc(shot) >= since, 10_000)) return "لم تُحفظ";
                var probe = new HomeWebView();
                probe.LoadShot();
                bool ok = probe.ShotShownForTest;
                probe.Dispose();
                return ok ? null : "الصورة المحفوظة لا تُقرأ";
            });

            foreach (var p in Palette.All)
                A("HN-07-" + p.Key, $"الرئيسية الجديدة مقروءة في «{p.Name}» (تباين كل نص) ومصوّرة", () =>
                {
                    ThemeManager.Apply(p.Key);
                    GoHome();
                    Pump(500);
                    if (Eval("document.documentElement.dataset.theme") != p.Key) return "الصفحة لم تأخذ الثيم";
                    WideHomeShot("home-web-" + p.Key);
                    var bad = WebContrastProblems().Where(x => x.StartsWith("home.html", StringComparison.Ordinal)).ToList();
                    return bad.Count == 0 ? null : string.Join("؛ ", bad.Take(12));
                });

            A("HN-08", "مكتبة فارغة: الرئيسية الجديدة تبدأ بـ«ابدأ بأول دورة» وثلاث طرق للإضافة", () =>
            {
                if (!RunTask(() => SwitchLibraryQuietAsync(empty, remember: false))) return "فتح المكتبة";
                GoHome();
                if (!Until(() => Eval("String(document.querySelectorAll('.welcome .start').length)") == "3", 8_000)) return "لا ترحيب: " + Eval("document.getElementById('s-hero').textContent");
                SaveSmokeShot(this, "home-web-empty");
                return null;
            });

            A("HN-09", "إن تعطلت الرئيسية الجديدة تعود القديمة كاملة (لا شاشة فارغة)", () =>
            {
                if (!RunTask(() => SwitchLibraryQuietAsync(lf, remember: false))) return "فتح المكتبة";
                HomeWebDisabledForTest = true;
                try
                {
                    GoHome();
                    Pump(200);
                    if (_homeWebMode || _homeWeb!.Visible) return "الجديدة ما زالت ظاهرة";
                    if (!_homeTop.Visible || _homeCards.Controls.Count == 0) return "القديمة فارغة";
                }
                finally { HomeWebDisabledForTest = false; GoHome(); }
                return _homeWebMode ? null : "لم تعد الجديدة";
            });

            A("HN-11", "الساعة والتقويم ومسار اليوم: العقارب تمشي، واليوم معلَّم في التقويم بالهجري، والمواقيت الخمس والشروق على المسار، و«افتح بسرعة» 8 أزرار، والتنقل بين الشهور", () =>
            {
                if (!_homeWebMode) return "ليست الرئيسية الجديدة";
                IbadaNowForTest = oldNow;
                RenderWebHome();
                string? Rot() => Eval("document.getElementById('sh')?.getAttribute('transform') || ''");
                var r1 = Rot();
                if (string.IsNullOrEmpty(r1)) return "لا عقرب ثوانٍ";
                if (!Until(() => Rot() != r1, 3_000)) return "الساعة واقفة";
                if (Eval("document.getElementById('dg-h')?.textContent") is not { Length: >= 4 } dg) return "لا وقت بالأرقام";
                if (Eval("document.querySelector('.dy.today b')?.textContent") != DateTime.Now.Day.ToString()) return "اليوم في التقويم: " + Eval("document.querySelector('.dy.today b')?.textContent");
                if (Eval("document.querySelector('.dy.today i')?.textContent") is not { Length: > 0 }) return "لا يوم هجري تحت اليوم";
                if (Eval("String(document.querySelectorAll('.tl .pr').length)") != "6") return "المسار: " + Eval("String(document.querySelectorAll('.tl .pr').length)") + " مواقيت";
                if (Eval("String(document.querySelectorAll('.tiles .tile').length)") != "8") return "أزرار «افتح بسرعة»";
                string? Month() => Eval("document.querySelector('.cal .mn b')?.textContent");
                var m0 = Month();
                Eval("document.querySelector('.cal .nav[data-nav=\"1\"]').click()");
                if (Month() == m0) return "«الشهر التالي» لم يتغير";
                Eval("document.querySelector('.cal [data-nav=\"0\"]').click()");
                if (Month() != m0) return "«اليوم» لم يرجع للشهر الحالي";
                // محاضرة من قائمة «تابع» تُشغَّل بضغطها
                OnHomeCommand("lec", recent.Id + "|3", Cursor.Position, Array.Empty<string>());
                if (!Until(() => _controlCard.Visible, 5_000)) return "المحاضرة لم تعمل";
                GoHome();
                return null;
            });

            A("HN-10", "الرئيسية التي طُلب بناؤها وهي مخفية تُبنى عند ظهورها (لا بطاقات فارغة عند التشغيل)", () =>
            {
                _welcome.Visible = false;
                RefreshHome();
                if (!_homeStale) return "لم تُعلَّم";
                int builds = StatHomeBuilds;
                _welcome.Visible = true;
                Until(() => !_homeStale, 3_000);
                return !_homeStale && StatHomeBuilds == builds + 1 ? null : $"stale={_homeStale} builds={StatHomeBuilds - builds}";
            });

            A("HN-12", "زر × يُبقي «مسار» بجوار الساعة (لا إغلاق)، ونافذة الأذان تظهر والنافذة مخفية (فوق كل شيء، بلا نافذة صاحبة)، والأيقونة تعيده؛ والإغلاق من داخل البرنامج يبقى إغلاقًا", () =>
            {
                if (_tray == null) return "لا أيقونة بجوار الساعة";
                bool oldTray = _settings.CloseToTray, oldPopup = AdhanPopupForTest;
                _settings.CloseToTray = true;
                int hides = TrayHidesForTest;
                try
                {
                    _sysClose = true;   // كما يصل من زر × (WM_SYSCOMMAND/SC_CLOSE)
                    Close();
                    Pump(300);
                    if (_closing) return "أُغلق البرنامج بدل إخفائه";
                    if (Visible || !HiddenInTray || TrayHidesForTest != hides + 1) return $"النافذة لم تُخفَ (ظاهرة={Visible})";
                    AdhanPopupForTest = true;
                    ShowAdhanPopup(Prayer.Asr, DateTime.Now);
                    Pump(400);
                    var f = _adhanForm;
                    if (f is not { Visible: true }) return "نافذة الأذان لم تظهر والبرنامج مخفي";
                    if (!f.TopMost || f.Owner != null) return "نافذة الأذان ليست فوق كل شيء أو تابعة لنافذة مخفية";
                    CloseAdhanPopup();
                }
                finally
                {
                    AdhanPopupForTest = oldPopup;
                    RestoreFromTray();
                    _settings.CloseToTray = oldTray;
                    Pump(300);
                }
                if (!Visible || HiddenInTray) return "الأيقونة لم تُعد النافذة";
                // _sysClose يُمسح بعد كل إغلاق: Close() من الكود لا يُخفى (يُختبر الشرط وحده بلا إغلاق فعلي)
                return _sysClose ? "علامة × بقيت بعد الإغلاق" : null;
            });

            A("HN-13", "درجة الحرارة لمدينة المواقيت: في أعلى الشريط وفي الرئيسية بجوار التاريخين، وتُحفظ، وتختفي بلا مدينة أو لمدينة أخرى", () =>
            {
                const string json = """{"current":{"time":"2026-12-22T15:00","temperature_2m":23.6,"weather_code":0,"is_day":1},"daily":{"time":["2026-12-22"],"temperature_2m_max":[27.2],"temperature_2m_min":[14.8]}}""";
                var fake = new CityFake { Reply = () => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(json) } };
                var oldW = _settings.Weather; var oldPlace = _settings.Ibada.Place; bool oldShow = _settings.ShowWeather;
                Weather.HandlerForTest = fake;
                try
                {
                    _settings.ShowWeather = true;
                    _settings.Ibada.Place = riyadh;
                    _settings.Weather = null;
                    GoHome();
                    WeatherTick(force: true);
                    if (!Until(() => WeatherTaskForTest is { IsCompleted: true } && _settings.Weather != null, 8_000)) return "لم تُجلب";
                    Pump(300);
                    if (fake.LastUrl is not { } u || !u.Contains("latitude=24.6877") || !u.Contains("current=temperature_2m")) return "الرابط: " + fake.LastUrl;
                    var got = _settings.Weather!;
                    if (got.Short != "24°" || got.Text != "مشمس" || got.Max != 27.2) return "القراءة: " + got.Short + " " + got.Text;
                    if (Storage.LoadSettings().Weather?.Short != "24°") return "لم تُحفظ";
                    // الشريط: الزر جاهز (وقد يُخفى في نافذة CI الضيقة 1024 ليبقى الجرس والمتصفح، فيُختبر بعرض أكبر)
                    if (_weatherItem is not { } wi || wi.Temp != "24°" || wi.Symbol != "☀" || !(wi.ToolTipText ?? "").Contains("العظمى 27°")) return $"الشريط: {_weatherItem?.Temp} {_weatherItem?.ToolTipText}";
                    var oldWs = WindowState; var oldB = Bounds;
                    WindowState = FormWindowState.Normal;
                    Bounds = new Rectangle(oldB.X, oldB.Y, Math.Max(oldB.Width, Screen.FromControl(this).WorkingArea.Width), oldB.Height);
                    Pump(400); FitMenuDividers(); Pump(200);
                    bool shown = wi.Available;
                    SaveSmokeShot(_menu, "weather-bar");
                    Bounds = oldB; WindowState = oldWs; Pump(300);
                    if (!shown) Console.WriteLine($"SMOKE home: HN-13 weather hidden in a {_menu.Width}px menu bar (no room)");
                    if (_homeWebMode)
                    {
                        if (!Until(() => Eval("(function(){var w=document.querySelector('.dates .wx');return w?w.textContent:'';})()") is { } t && t.Contains("24°") && t.Contains("مشمس"), 5_000))
                            return "الرئيسية: " + Eval("document.querySelector('.dates')?document.querySelector('.dates').textContent:''");
                        if (Eval("document.documentElement.scrollHeight<=innerHeight+1&&document.documentElement.scrollWidth<=innerWidth+1") != "true") return "الرئيسية صار فيها تمرير";
                        WideHomeShot("home-weather");
                    }
                    _settings.Ibada.Place = new IbadaPlace { Name = "القاهرة", CountryCode = "EG", Latitude = 30.0444, Longitude = 31.2357, TimeZone = "Africa/Cairo" };
                    ApplyWeather();
                    if (wi.Available || WeatherShown != null) return "ظهرت حرارة الرياض للقاهرة";
                    return null;
                }
                finally
                {
                    Weather.HandlerForTest = null;
                    _settings.Weather = oldW; _settings.Ibada.Place = oldPlace; _settings.ShowWeather = oldShow;
                    ApplyWeather();
                }
            });
        }
        finally
        {
            _settings.Ibada = oldIbada; IbadaNowForTest = oldNow; _settings.HomeTopicFilter = oldFilter; HomeWebDisabledForTest = false;
            if (ThemeManager.Choice != oldTheme) ThemeManager.Apply(oldTheme);
        }
    }
}
