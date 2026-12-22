using System.Globalization;
using LecturePlayer.Data;
using LecturePlayer.UI;
using LibVLCSharp.Shared;

namespace LecturePlayer;

/// <summary>
/// «عبادتي»: مواقيت الصلاة والتذكير بها (والأذكار والمتابعة والمصحف في صفحات النافذة).
/// التذكير: قبل الوقت بدقائق، وعند دخوله شريط وتنبيه وصوت، ويقف الفيديو على ثانيته إن شاء المستخدم.
/// على شاشة الفصل (جهاز مشترك) وأثناء التسجيل: شريط صامت فقط، لا صوت ولا إيقاف.
/// </summary>
internal sealed partial class MainForm
{
    private IbadaView? _ibadaView;
    private bool _ibadaChromeWas;
    private long _dueIbada;
    /// <summary>ما نُبِّه به: «التاريخ|الصلاة|قبل أو عند».</summary>
    private readonly HashSet<string> _ibadaFired = new();
    private bool _ibadaPausedVideo;
    private MediaPlayer? _ibadaSound;
    /// <summary>صلاة دخل وقتها ولم يُلتفت إليها بعد: التبويب يومض حتى يُفتح أو تُعلَّم أو تمضي مدة الإشعار.</summary>
    private (Prayer P, DateTime At)? _ibadaAlert;
    internal (Prayer P, DateTime At)? IbadaAlertForTest => _ibadaAlert;

    /// <summary>للفحص: الوقت الحالي (عالمي).</summary>
    internal static Func<DateTime>? IbadaNowForTest;
    /// <summary>للفحص: يُستدعى بدل تشغيل الصوت.</summary>
    internal static Action<string>? IbadaSoundForTest;
    /// <summary>للفحص: المدينة بدل نافذة الاختيار (null = أُلغي).</summary>
    internal static Func<IbadaPlace?>? SmokeIbadaCity;
    internal IbadaView? IbadaViewForTest => _ibadaView;
    /// <summary>شاشة «عبادتي» ظاهرة الآن في مساحة العرض.</summary>
    internal bool IbadaShown => _ibadaView is { Visible: true };

    private static DateTime IbadaUtcNow() => IbadaNowForTest?.Invoke() ?? DateTime.UtcNow;

    /// <summary>مدة الإشعار عند دخول الوقت: بعدها لا يُنبَّه (فتح البرنامج بعد الصلاة بساعة لا يُطلق أذانًا).</summary>
    private const int AdhanWindowMinutes = 15;
    /// <summary>الأذان بصوته ونافذته فقط إن رأى البرنامج دخول الوقت خلال هذه الثواني؛ بعدها (فُتح البرنامج أو استيقظ الجهاز متأخرًا) تنبيه صامت.</summary>
    private const int AdhanLateSeconds = 90;

    // =====================================================================
    //  النافذة
    // =====================================================================

    /// <summary>
    /// يفتح شاشة «عبادتي» الكاملة في مساحة العرض (التبويب المثبّت). الفيديو الشغّال يقف على ثانيته،
    /// وأي فيديو أو كتاب أو بث يُفتح بعدها يعيد مساحة العرض له.
    /// </summary>
    internal void ShowIbada(string? page = null)
    {
        _ibadaAlert = null;   // فُتحت «عبادتي»: انتهى الوميض
        HidePlanView();       // التقويم يختفي (وتبويبه يبقى)
        var v = EnsureIbadaView();
        if (!v.Visible)
        {
            if (_fullscreen) ToggleFullscreen();
            PauseUnlessRadio();   // الراديو يكمل في الخلفية
            _ibadaChromeWas = ControlChromeVisible;
            ControlChromeVisible = false;
            v.Visible = true;
            v.BringToFront();
            _radioVisual.SendToBack();
        }
        v.ShowPage(page ?? v.CurrentPage ?? "prayer");
        if (page is null or "prayer") v.RefreshPrayer();
        RefreshTabStrip();
        // المدينة تُطلب عند فتح المواقيت فقط (من يفتح المصحف أو الأذكار لا يُسأل)
        if (_settings.Ibada.Place == null && v.CurrentPage == "prayer" && ChooseIbadaCity(this)) v.RefreshPrayer();
    }

    /// <summary>يخفي شاشة «عبادتي» (عند فتح أي محتوى أو الرجوع إلى الرئيسية).</summary>
    internal void HideIbadaView()
    {
        HidePlanView();   // «خطتي» مثل «عبادتي»: يختفي عند فتح أي محتوى
        if (_ibadaView is { Visible: true } v)
        {
            StopQuranAudio();
            FlushTasbih();
            v.Visible = false;
            ControlChromeVisible = _ibadaChromeWas;
            RefreshTabStrip();
        }
        // الراديو كمل في الخلفية: شاشته ترجع فوق المشغّل (فتح «عبادتي» يرسلها للخلف)
        if (RadioLive && !ReaderShown && !PresentationShown) _radioVisual.BringToFront();
    }

    private IbadaView EnsureIbadaView()
    {
        if (_ibadaView is { IsDisposed: false } existing) return existing;
        var v = new IbadaView(_settings, IbadaUtcNow);
        v.ChangeCityRequested += () => { if (ChooseIbadaCity(this)) { v.RefreshPrayer(); RefreshTabStrip(); } };
        v.PrefsRequested += () => { if (IbadaPrefsDialog(this)) { v.RefreshPrayer(); RefreshTabStrip(); } };
        v.StatusOf = (d, p) => IbadaLogNow() is { } log ? log.Status(d, p) : null;
        v.AdhkarDoneOf = (d, c) => AdhkarDone(d, c);
        v.Marked += (p, s) => IbadaMark(IbadaToday(), p, s);
        v.AdhkarRequested += c => ShowAdhkar(c);
        AddIbadaPages(v);
        _videoArea.Controls.Add(v);
        _ibadaView = v;
        return v;
    }

    /// <summary>تعليم صلاة في سجل المتابعة (من بطاقة المواقيت أو صفحة «متابعتي»).</summary>
    internal void IbadaMark(DateOnly day, Prayer p, PrayerStatus s)
    {
        if (IbadaLogNow() is not { } log) return;
        log.Mark(day, p, s, DateTime.UtcNow);
        SaveIbadaLog();
        if (s != PrayerStatus.None && _ibadaSound != null) StopIbadaSound();   // «صلّيت» توقف الأذان الجاري
        if (_ibadaAlert is { } a && a.P == p) { _ibadaAlert = null; RefreshTabStrip(); }
        _trackPage?.RefreshAll();
        RefreshHome();
    }

    /// <summary>
    /// نص التبويب المثبّت حسب طريقة عرضه: كامل «🌙 عبادتي · العصر بعد 23 د»، أو مصغّر «🌙 23 د»،
    /// أو مخفي (""). وقت الصلاة يظهر دائمًا حتى لو كان مخفيًا: «🌙 حان وقت العصر».
    /// </summary>
    private string IbadaPinText()
    {
        var s = _settings.Ibada;
        string mode = s.PinMode is "compact" or "hidden" ? s.PinMode : "full";
        if (IbadaAlerting && _ibadaAlert is { } a)
        {
            string pn = PrayerTimes.Names[(int)a.P];
            return mode == "full" ? $"🌙  حان وقت صلاة {pn}" : $"🌙  {pn}";
        }
        if (mode == "hidden") return "";
        if (s.Place == null) return mode == "full" ? "🌙  عبادتي" : "🌙";
        var now = TimeZoneInfo.ConvertTimeFromUtc(IbadaUtcNow(), s.Place.Zone());
        if (IbadaView.NextPrayer(s, now) is not { } n) return mode == "full" ? "🌙  عبادتي" : "🌙";
        var left = n.At - now;
        string l = left.TotalMinutes < 60 ? $"{Math.Ceiling(left.TotalMinutes):0} د" : $"{(int)left.TotalHours}:{left.Minutes:00}";
        return mode == "full" ? $"🌙  عبادتي  ·  {PrayerTimes.Names[(int)n.Prayer]} بعد {l}" : $"🌙  {l}";
    }

    /// <summary>الوميض قائم: دخل وقت صلاة ولم يُلتفت إليه، وما زلنا في مدة الإشعار.</summary>
    internal bool IbadaAlerting
    {
        get
        {
            if (_ibadaAlert is not { } a || _settings.Ibada.Place is not { } place) return false;
            var now = TimeZoneInfo.ConvertTimeFromUtc(IbadaUtcNow(), place.Zone());
            return now >= a.At && now < a.At.AddMinutes(AdhanWindowMinutes);
        }
    }

    /// <summary>قائمة الزر الأيمن على «عبادتي»: كامل، مصغّر، مخفي — والإعدادات.</summary>
    private void ShowIbadaPinMenu(Point screen)
    {
        var s = _settings.Ibada;
        var m = new ContextMenuStrip { Renderer = new DarkRenderer(), RightToLeft = RightToLeft.Yes, ShowImageMargin = true };
        void Mode(string text, string mode)
        {
            var it = Item(text, () => SetIbadaPinMode(mode));
            it.Checked = (s.PinMode is "compact" or "hidden" ? s.PinMode : "full") == mode;
            m.Items.Add(it);
        }
        Mode("تبويب كامل (مع وقت الصلاة القادمة)", "full");
        Mode("تبويب مصغّر", "compact");
        Mode("إخفاء التبويب (يظهر عند دخول وقت الصلاة فقط)", "hidden");
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(Item("🌙  افتح عبادتي", () => ShowIbada()));
        m.Items.Add(Item("📿  المسبحة", () => ShowIbada("tasbih")));
        m.Items.Add(Item("⚙  إعدادات المواقيت والتذكير…", () => { if (IbadaPrefsDialog(this)) { _ibadaView?.RefreshPrayer(); RefreshTabStrip(); } }));
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        m.Show(screen);
        LastIbadaPinMenu = m;
    }
    internal ContextMenuStrip? LastIbadaPinMenu;

    /// <summary>الزر الأيمن على فراغ الشريط: يُظهر «عبادتي» إن كان مخفيًا.</summary>
    private void ShowStripMenu(Point screen)
    {
        if (_settings.Ibada.PinMode != "hidden") return;
        var m = new ContextMenuStrip { Renderer = new DarkRenderer(), RightToLeft = RightToLeft.Yes, ShowImageMargin = false };
        m.Items.Add(Item("🌙  أظهر تبويب عبادتي", () => SetIbadaPinMode("full")));
        m.Items.Add(Item("🌙  أظهره مصغّرًا", () => SetIbadaPinMode("compact")));
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        m.Show(screen);
    }

    internal void SetIbadaPinMode(string mode)
    {
        _settings.Ibada.PinMode = mode is "compact" or "hidden" ? mode : "full";
        SaveSettings();
        RefreshTabStrip();
        if (mode == "hidden")
            ShowBanner("أُخفي تبويب «عبادتي»، ويظهر وحده عند دخول وقت الصلاة. تجده دائمًا في الشريط الجانبي، ولإظهاره: زر الفأرة الأيمن على شريط التبويبات.", BannerKind.Info, seconds: 12, key: "ibada-pin");
    }

    /// <summary>صفحات «عبادتي» الأخرى (الأذكار، المصحف، المتابعة).</summary>
    partial void AddIbadaPages(IbadaView f);

    // =====================================================================
    //  اختيار المدينة
    // =====================================================================

    private bool ChooseIbadaCity(IWin32Window owner)
    {
        IbadaPlace? chosen;
        if (SmokeIbadaCity != null) chosen = SmokeIbadaCity();
        else chosen = CityDialog(owner);
        if (chosen == null) return false;
        ApplyIbadaPlace(chosen);
        return true;
    }

    /// <summary>يحفظ المدينة، ويضبط طريقة الحساب والمذهب على المعتاد في بلدها إن تغيّر البلد.</summary>
    internal void ApplyIbadaPlace(IbadaPlace place)
    {
        var s = _settings.Ibada;
        bool newCountry = s.Place == null || !string.Equals(s.Place.CountryCode, place.CountryCode, StringComparison.OrdinalIgnoreCase);
        s.Place = place;
        if (newCountry && place.CountryCode.Length == 2)
            (s.Method, s.HanafiAsr) = PrayerTimes.DefaultFor(place.CountryCode);
        _ibadaFired.Clear();
        SaveSettings();
        Log.Info($"ibada place: {place.CountryCode} {place.TimeZone}, method {s.Method}");
    }

    private IbadaPlace? CityDialog(IWin32Window owner)
    {
        using var kit = new FormKit("اختر مدينتك", 560);
        kit.Header("ابحث عن مدينتك");
        var row = new Panel();
        var box = new TextBox { Dock = DockStyle.Fill };
        var go = new PillButton("ابحث", PillStyle.Primary) { Dock = DockStyle.Left };
        row.Controls.Add(box);
        row.Controls.Add(go);
        kit.Row("اسم المدينة", row);
        var results = kit.Full(new ListBox { IntegralHeight = false, BorderStyle = BorderStyle.None, BackColor = Theme.Input, ForeColor = Theme.Text, Font = new Font("Segoe UI", 10.5f) }, 200);
        var status = kit.Note("اكتب اسم المدينة بالعربية أو الإنجليزية ثم اضغط «ابحث».", 22);
        kit.Note(CitySearch.Attribution + ". يُستخدم الإنترنت هنا فقط؛ المواقيت تُحسب بعدها على جهازك.", 22);

        kit.Header("أو أدخل الموقع بنفسك");
        var lat = kit.Row("خط العرض", new TextBox { RightToLeft = RightToLeft.No, PlaceholderText = "مثال: 24.6877" });
        var lng = kit.Row("خط الطول", new TextBox { RightToLeft = RightToLeft.No, PlaceholderText = "مثال: 46.7219" });
        var zones = TimeZoneInfo.GetSystemTimeZones();
        var zone = kit.Row("المنطقة الزمنية", new SelectBox { RightToLeft = RightToLeft.No });
        foreach (var z in zones) zone.Items.Add(z.DisplayName);
        zone.SelectedIndex = Math.Max(0, zones.ToList().FindIndex(z => z.Id == TimeZoneInfo.Local.Id));

        var found = new List<IbadaPlace>();
        async void Search()
        {
            string q = box.Text.Trim();
            if (q.Length < 2) { status.Text = "اكتب حرفين على الأقل."; return; }
            go.Enabled = false; status.Text = "جارٍ البحث…";
            try
            {
                var list = await CitySearch.SearchAsync(q);
                found.Clear(); found.AddRange(list);
                results.Items.Clear();
                foreach (var p in list) results.Items.Add(p.Label);
                if (list.Count > 0) results.SelectedIndex = 0;
                status.Text = list.Count == 0 ? "لم تُعثر على مدينة بهذا الاسم. جرّب كتابته بالإنجليزية." : "اختر مدينتك ثم اضغط «حفظ».";
            }
            catch (InvalidOperationException ex) { status.Text = ex.Message; }
            catch (Exception ex) { status.Text = "تعذّر البحث."; Log.Error("city search", ex); }
            finally { if (!go.IsDisposed) go.Enabled = true; }
        }
        go.Click += (_, _) => Search();
        box.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Search(); } };
        results.DoubleClick += (_, _) => { if (results.SelectedIndex >= 0) kit.Ok?.PerformClick(); };

        kit.Buttons();
        IbadaPlace? result = null;
        kit.Form.FormClosing += (_, e) =>
        {
            if (kit.Form.DialogResult != DialogResult.OK) return;
            if (results.SelectedIndex >= 0 && results.SelectedIndex < found.Count) { result = found[results.SelectedIndex]; return; }
            if (TryCoord(lat.Text, 90, out double la) && TryCoord(lng.Text, 180, out double lo))
            {
                var z = zones[Math.Max(0, zone.SelectedIndex)];
                result = new IbadaPlace { Name = $"{la:0.####}، {lo:0.####}", Latitude = la, Longitude = lo, TimeZone = z.Id };
                return;
            }
            Dialogs.Error(kit.Form, "اختر مدينة من نتائج البحث، أو أدخل خط العرض وخط الطول بالأرقام.");
            e.Cancel = true;
        };
        return kit.Show(owner) == DialogResult.OK ? result : null;
    }

    private static bool TryCoord(string text, double max, out double v)
    {
        string t = new string(text.Trim().Select(ch => ch is >= '٠' and <= '٩' ? (char)('0' + (ch - '٠')) : ch == '٫' ? '.' : ch).ToArray());
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && Math.Abs(v) <= max;
    }

    // =====================================================================
    //  إعدادات المواقيت
    // =====================================================================

    private bool IbadaPrefsDialog(IWin32Window owner)
    {
        var s = _settings.Ibada;
        using var kit = new FormKit("إعدادات المواقيت", 600);
        kit.Header("طريقة الحساب");
        var methods = PrayerTimes.Methods.Keys.ToList();
        var method = kit.Row("الطريقة", new SelectBox());
        foreach (var m in methods) method.Items.Add(PrayerTimes.Methods[m].Name);
        method.SelectedIndex = Math.Max(0, methods.IndexOf(s.Method));
        var asr = kit.Row("العصر", new SelectBox());
        asr.Items.Add("الجمهور (ظل المثل)");
        asr.Items.Add("الحنفي (ظل المثلين)");
        asr.SelectedIndex = s.HanafiAsr ? 1 : 0;
        kit.Note("في أم القرى يكون العشاء بعد المغرب بـ 90 دقيقة، وفي رمضان بـ 120 دقيقة.");

        kit.Header("تعديل يدوي (بالدقائق)");
        kit.Note("إن خالف مسجدك الحساب بدقيقة أو اثنتين فعدّل هنا.");
        var offs = new NumberBox[6];
        for (int i = 0; i < 6; i++)
            offs[i] = kit.Row(PrayerTimes.Names[i], new NumberBox { Minimum = -30, Maximum = 30, Value = s.Offset(i) });
        var hijri = kit.Row("التاريخ الهجري (يوم)", new NumberBox { Minimum = -2, Maximum = 2, Value = Math.Clamp(s.HijriAdjust, -2, 2) });

        kit.Header("التذكير");
        var remind = kit.Row("التذكير بالصلاة", new ToggleSwitch { Text = "ذكّرني بالصلاة", Checked = s.Remind });
        var before = kit.Row("قبل الوقت (دقيقة)", new NumberBox { Minimum = 0, Maximum = 60, Value = Math.Clamp(s.RemindBefore, 0, 60) });
        var pause = kit.Row("الفيديو", new ToggleSwitch { Text = "أوقف الفيديو عند دخول الوقت", Checked = s.PauseAtAdhan });
        // أصوات الأذان (مكة والمدينة ومصر) تُنزَّل مرة عند اختيارها، والفجر بأذانه
        var sounds = new[] { ("none", "بلا صوت"), ("tone", "نغمة هادئة") }
            .Concat(AdhanVoices.All.Select(v => (AdhanVoices.Prefix + v.Key, v.Label)))
            .Append(("file", "ملف صوت من جهازي…")).ToArray();
        var sound = kit.Row("الصوت", new SelectBox());
        foreach (var (_, l) in sounds) sound.Items.Add(l);
        sound.SelectedIndex = Math.Max(0, Array.FindIndex(sounds, x => x.Item1 == s.Sound));
        string? file = s.SoundFile;
        string NoteFor(string key) => AdhanVoices.Of(key) is { } av
            ? AdhanVoices.Downloaded(av) ? "✓ الأذان على جهازك، وأذان الفجر بـ«الصلاة خير من النوم»" : $"يُنزَّل مرة واحدة ({AdhanVoices.DownloadSize(av) / 1024.0 / 1024:0.#} ميجابايت) ويعمل بعدها بلا إنترنت"
            : key == "file" && file != null ? "الملف: " + Path.GetFileName(file) : "";
        var fileNote = kit.Note(NoteFor(s.Sound), 22);
        CancellationTokenSource? dlCts = null;
        kit.Form.FormClosed += (_, _) => dlCts?.Cancel();
        sound.SelectedIndexChanged += async (_, _) =>
        {
            string key = sounds[Math.Max(0, sound.SelectedIndex)].Item1;
            fileNote.Text = NoteFor(key);
            if (AdhanVoices.Of(key) is { } av)
            {
                if (AdhanVoices.Downloaded(av)) return;
                dlCts?.Cancel();
                var cts = dlCts = new CancellationTokenSource();
                try
                {
                    await AdhanVoices.DownloadAsync(av, new Progress<int>(pc => { if (!cts.IsCancellationRequested) fileNote.Text = $"جارٍ تنزيل الأذان… {pc}٪"; }), cts.Token);
                    if (!cts.IsCancellationRequested) fileNote.Text = NoteFor(key);
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    Log.Error("adhan download", ex);
                    if (!cts.IsCancellationRequested && !fileNote.IsDisposed)
                        fileNote.Text = "تعذّر التنزيل الآن (الإنترنت؟): سيُعاد تلقائيًا، وحتى ذلك تعمل النغمة الهادئة";
                }
                return;
            }
            if (key != "file") return;
            using var d = new OpenFileDialog { Title = "اختر صوت التنبيه", Filter = "ملفات صوت|*.mp3;*.wav;*.m4a;*.ogg;*.opus;*.aac;*.wma|كل الملفات|*.*" };
            if (d.ShowDialog(kit.Form) == DialogResult.OK) { file = d.FileName; fileNote.Text = "الملف: " + Path.GetFileName(file); }
            else if (file == null) sound.SelectedIndex = 1;
        };
        var flash = kit.Row("الوميض", new ToggleSwitch { Text = "يومض تبويب «عبادتي» عند دخول الوقت حتى أفتحه", Checked = s.FlashAtAdhan });
        var popup = kit.Row("نافذة الأذان", new ToggleSwitch { Text = "أظهر نافذة الأذان: الصلاة وسننها الرواتب والدعاء بعد الأذان", Checked = s.AdhanPopup });
        kit.Note("على شاشة الفصل وأثناء التسجيل: شريط صامت فقط، فلا صوت ولا إيقاف للعرض.");

        kit.Header("تنبيه على البريد");
        string mail = Account?.Email is { Length: > 0 } em ? em : "بريد حسابك في Google";
        var email = kit.Row("البريد", new ToggleSwitch { Text = "أرسل تنبيه كل صلاة إلى بريدي", Checked = s.EmailReminder });
        var emailBefore = kit.Row("قبل الوقت (دقيقة)", new NumberBox { Minimum = 0, Maximum = 120, Increment = 5, Value = Math.Clamp(s.EmailBefore, 0, 120) });
        kit.Note($"يصل إلى {mail} حتى والبرنامج مغلق أو الجهاز مطفأ: «مسار» يضع المواقيت في تقويم مستقل «مواقيت الصلاة — مسار» في تقويم Google، وGoogle يرسل البريد. يحتاج الدخول بحساب Google وموافقة على التقويم مرة واحدة.", 56);

        kit.Header("التبويب");
        var pins = new[] { ("full", "كامل (مع وقت الصلاة القادمة)"), ("compact", "مصغّر"), ("hidden", "مخفي (يظهر عند دخول الوقت فقط)") };
        var pin = kit.Row("تبويب عبادتي", new SelectBox());
        foreach (var (_, l) in pins) pin.Items.Add(l);
        pin.SelectedIndex = Math.Max(0, Array.FindIndex(pins, x => x.Item1 == s.PinMode));

        kit.Header("الأذكار");
        var adhkar = kit.Row("التذكير", new ToggleSwitch { Text = "ذكّرني بأذكار الصباح بعد الفجر، وبأذكار المساء بعد العصر", Checked = s.RemindAdhkar });
        var after = kit.Row("بعد الصلاة (دقيقة)", new NumberBox { Minimum = 0, Maximum = 120, Increment = 5, Value = Math.Clamp(s.AdhkarAfter, 0, 120) });

        kit.Buttons();
        if (kit.Show(owner) != DialogResult.OK) return false;
        s.Method = methods[Math.Max(0, method.SelectedIndex)];
        s.HanafiAsr = asr.SelectedIndex == 1;
        s.Offsets = offs.Select(o => (int)o.Value).ToArray();
        s.HijriAdjust = (int)hijri.Value;
        s.Remind = remind.Checked;
        s.RemindBefore = (int)before.Value;
        s.PauseAtAdhan = pause.Checked;
        s.FlashAtAdhan = flash.Checked;
        s.AdhanPopup = popup.Checked;
        s.PinMode = pins[Math.Max(0, pin.SelectedIndex)].Item1;
        s.Sound = sounds[Math.Max(0, sound.SelectedIndex)].Item1;
        if (s.Sound == "file" && file == null) s.Sound = "tone";
        s.SoundFile = file;
        if (AdhanVoices.Of(s.Sound) is { } chosen && !AdhanVoices.Downloaded(chosen)) _ = EnsureAdhanAsync(chosen);   // لم يكتمل تنزيله: يُكمل في الخلفية
        s.RemindAdhkar = adhkar.Checked;
        s.AdhkarAfter = (int)after.Value;
        s.EmailBefore = (int)emailBefore.Value;
        _ibadaFired.Clear();
        SaveSettings();
        if (email.Checked != s.EmailReminder) _ = ApplyPrayerEmailAsync(email.Checked);   // تغيّر شيء آخر (الدقائق، الطريقة): يُرفع من جديد تلقائيًا
        return true;
    }

    // =====================================================================
    //  التذكير (من مؤقت الواجهة)
    // =====================================================================

    private long _dueIbadaPin;

    private void IbadaTick()
    {
        if (Due(ref _dueIbadaPin, 20_000))
        {
            if (_tabStrip != null && _tabStrip.PinText != IbadaPinText()) RefreshTabStrip();
            if (_welcome.Visible) { RefreshHomeIbada(); if (_homeWebMode) RenderWebHome(); }   // العدّ للصلاة وحركة الأذان
            UpdateTrayText();
            PrayerEmailTick();
            WeatherTick();
        }
        if (!Due(ref _dueIbada, 1000)) return;
        IbadaAlertExpire();
        var s = _settings.Ibada;
        if (s.Place == null || !(s.Remind || s.RemindAdhkar)) return;
        try { IbadaCheck(s); }
        catch (Exception ex) { Log.Error("ibada tick", ex); _dueIbada = Environment.TickCount64 + 60_000; }
    }

    internal void IbadaCheck(IbadaSettings s)
    {
        var tz = s.Place!.Zone();
        var now = TimeZoneInfo.ConvertTimeFromUtc(IbadaUtcNow(), tz);
        var day = s.For(DateOnly.FromDateTime(now))!;
        foreach (var p in s.Remind ? new[] { Prayer.Fajr, Prayer.Dhuhr, Prayer.Asr, Prayer.Maghrib, Prayer.Isha } : Array.Empty<Prayer>())
        {
            var at = day[p];
            string name = PrayerTimes.Names[(int)p];
            string k = $"{day.Date:yyyy-MM-dd}|{p}";
            if (now >= at && now < at.AddMinutes(AdhanWindowMinutes))
            {
                if (_ibadaFired.Add(k + "|at"))
                {
                    _ibadaFired.Add(k + "|pre");
                    if ((now - at).TotalSeconds <= AdhanLateSeconds) IbadaAdhan(p, at);
                    else IbadaAdhanMissed(p, at, now);
                }
            }
            else if (s.RemindBefore > 0 && now >= at.AddMinutes(-s.RemindBefore) && now < at)
            {
                if (_ibadaFired.Add(k + "|pre"))
                    ShowBanner($"بقي {IbadaView.Span(at - now)} على صلاة {name} ({IbadaView.Clock(at)})", BannerKind.Info, seconds: 30, key: "ibada");
            }
        }
        IbadaAdhkarCheck(s, day, now);
        if (_ibadaFired.Count > 200) _ibadaFired.Clear();
    }

    /// <summary>انتهت مدة الإشعار ولم يُلتفت إلى التبويب: يتوقف الوميض (ويعود مخفيًا إن كان كذلك).</summary>
    internal void IbadaAlertExpire()
    {
        if (_ibadaAlert != null && !IbadaAlerting) { _ibadaAlert = null; RefreshTabStrip(); }
    }

    /// <summary>هل التنبيه صامت (شاشة الفصل أو تسجيل جارٍ)؟</summary>
    private bool IbadaQuiet => _settings.Account is { SharedDevice: true } || Recording;

    /// <summary>دخل الوقت والبرنامج مغلق أو الجهاز نائم: لا أذان متأخر ولا نافذة ولا إيقاف للفيديو، بل تذكير صامت بالوقت.</summary>
    private void IbadaAdhanMissed(Prayer p, DateTime at, DateTime now)
    {
        var s = _settings.Ibada;
        string name = PrayerTimes.Names[(int)p];
        if (s.FlashAtAdhan) { _ibadaAlert = (p, at); RefreshTabStrip(); }
        ShowBanner($"دخل وقت صلاة {name} ({IbadaView.Clock(at)}) منذ {IbadaView.Span(now - at)}", BannerKind.Info, seconds: 120, key: "ibada");
        Log.Info($"ibada adhan missed: {p} ({(int)(now - at).TotalMinutes} min late, silent)");
    }

    private void IbadaAdhan(Prayer p, DateTime at)
    {
        var s = _settings.Ibada;
        string name = PrayerTimes.Names[(int)p];
        bool quiet = IbadaQuiet;
        _ibadaPausedVideo = false;
        StopQuranAudio();   // تلاوة المصحف المعلم تقف عند الأذان
        // التبويب يومض حتى يُلتفت إليه (حتى على شاشة الفصل: الوميض بصري صامت)
        if (s.FlashAtAdhan) { _ibadaAlert = (p, at); RefreshTabStrip(); }
        if (!quiet && s.PauseAtAdhan && PlayingNow)
        {
            PausePlayback();
            _ibadaPausedVideo = true;
        }
        string text = $"حان الآن وقت صلاة {name} ({IbadaView.Clock(at)})" + (_ibadaPausedVideo ? " — أوقفنا الفيديو، وتكمل من حيث توقفت" : "");
        bool adhanVoice = !quiet && AdhanVoices.Of(s.Sound) != null;
        if (_ibadaPausedVideo)
            ShowBanner(text, BannerKind.Success, "أكمل الفيديو", ResumeAfterIbada, seconds: 0, key: "ibada");
        else if (adhanVoice)
            ShowBanner(text, BannerKind.Success, "أوقف الأذان", StopIbadaSound, seconds: 300, key: "ibada");
        else
            ShowBanner(text, BannerKind.Success, seconds: 120, key: "ibada");
        if (!quiet)
        {
            Notify("عبادتي", $"حان وقت صلاة {name}");
            IbadaPlaySound(s, p == Prayer.Fajr);
            if (s.AdhanPopup) ShowAdhanPopup(p, at);
        }
        Log.Info($"ibada adhan: {p}{(quiet ? " (quiet)" : "")}{(_ibadaPausedVideo ? ", paused video" : "")}");
    }

    private void ResumeAfterIbada()
    {
        StopIbadaSound();
        if (_ibadaAlert != null) { _ibadaAlert = null; RefreshTabStrip(); }
        if (_ibadaPausedVideo && !PlayingNow) TogglePlay();
        _ibadaPausedVideo = false;
    }

    private void IbadaPlaySound(IbadaSettings s, bool fajr = false)
    {
        if (s.Sound == "none") return;
        string? file = s.Sound == "file" && s.SoundFile != null && File.Exists(s.SoundFile) ? s.SoundFile : null;
        if (AdhanVoices.Of(s.Sound) is { } voice)
        {
            file = AdhanVoices.FileFor(voice, fajr);
            if (file == null || !AdhanVoices.Downloaded(voice)) _ = EnsureAdhanAsync(voice);   // لم يُنزَّل بعد: النغمة الآن، والأذان من المرة القادمة
        }
        if (IbadaSoundForTest != null) { IbadaSoundForTest(file ?? "tone"); return; }
        try
        {
            if (file == null)
            {
                if (IbadaVolume() == 0) return;   // قناة العبادة مكتومة في الميكسر
                using var ms = new MemoryStream(ChimeWav(IbadaVolume() / 100.0));
                using var sp = new System.Media.SoundPlayer(ms);
                sp.Play();
                return;
            }
            StopIbadaSound();
            _ibadaSound = new MediaPlayer(_libVLC) { Volume = IbadaVolume() };
            using var media = new Media(_libVLC, file, FromType.FromPath);
            _ibadaSound.Play(media);
        }
        catch (Exception ex) { Log.Error("ibada sound", ex); }
    }

    private Task? _adhanDownload;

    /// <summary>ينزّل صوت الأذان المختار في الخلفية (مرة واحدة في الوقت نفسه).</summary>
    private Task EnsureAdhanAsync(AdhanVoices.Voice v)
    {
        if (_adhanDownload is { IsCompleted: false } running) return running;
        return _adhanDownload = Task.Run(async () =>
        {
            try { await AdhanVoices.DownloadAsync(v, null, CancellationToken.None); }
            catch (Exception ex) { Log.Info("adhan background download: " + ex.Message); }
        });
    }

    /// <summary>للفحص: كم مرة طُلب إيقاف صوت الأذان.</summary>
    internal int IbadaSoundStopsForTest;

    private void StopIbadaSound()
    {
        IbadaSoundStopsForTest++;
        var mp = _ibadaSound;
        _ibadaSound = null;
        if (mp == null) return;
        try { mp.Stop(); mp.Dispose(); } catch { }
    }

    /// <summary>نغمة هادئة من نغمتين تتلاشيان (تُولَّد في الذاكرة، بلا ملفات).</summary>
    /// <summary>نغمة التذكير؛ gain = مستوى قناة العبادة في الميكسر (0..2، والتضخيم محدود كي لا يتشوه).</summary>
    internal static byte[] ChimeWav(double gain = 1)
    {
        double amp = 9000 * Math.Clamp(gain, 0, 3.6);
        const int rate = 22050;
        double[] freqs = { 659.25, 880.0 };
        int per = (int)(rate * 0.9);
        int samples = per * freqs.Length;
        using var ms = new MemoryStream();
        using (var bw = new BinaryWriter(ms, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            bw.Write("RIFF"u8.ToArray()); bw.Write(36 + samples * 2); bw.Write("WAVE"u8.ToArray());
            bw.Write("fmt "u8.ToArray()); bw.Write(16); bw.Write((short)1); bw.Write((short)1); bw.Write(rate); bw.Write(rate * 2); bw.Write((short)2); bw.Write((short)16);
            bw.Write("data"u8.ToArray()); bw.Write(samples * 2);
            for (int n = 0; n < freqs.Length; n++)
                for (int i = 0; i < per; i++)
                {
                    double t = (double)i / rate;
                    double env = Math.Min(1, t * 40) * Math.Exp(-3.2 * t);
                    bw.Write((short)Math.Clamp(Math.Sin(2 * Math.PI * freqs[n] * t) * amp * env, short.MinValue, short.MaxValue));
                }
        }
        return ms.ToArray();
    }
}
