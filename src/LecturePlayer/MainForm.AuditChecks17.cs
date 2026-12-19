using System.Net;
using System.Net.Http;
using System.Text.Json;
using LecturePlayer.Data;
using LecturePlayer.UI;
using LibVLCSharp.Shared;

namespace LecturePlayer;

/// <summary>
/// فحوص «عبادتي» (المعرّف I-). المرحلة أ: المواقيت مقابل مواقيت مرجعية من AlAdhan (بفرق دقيقة على الأكثر)،
/// والتاريخ الهجري، والقبلة، والبحث عن المدن (بديل للشبكة)، والتذكير قبل الوقت وعنده، وإيقاف الفيديو، والصمت على شاشة الفصل.
/// </summary>
internal sealed partial class MainForm
{
    /// <summary>مواقيت مرجعية من api.aladhan.com (5/12/2026): المدينة، الإحداثيات، المنطقة، الطريقة، الحنفي، التاريخ، الفجر..العشاء.</summary>
    internal static readonly (string City, double Lat, double Lng, string Tz, PrayerMethod Method, bool Hanafi, string Date, string Times)[] IbadaReference =
    {
        ("مكة", 21.4225, 39.8262, "Asia/Riyadh", PrayerMethod.UmmAlQura, false, "2026-12-05", "05:23 06:44 12:11 15:17 17:38 19:08"),
        ("مكة", 21.4225, 39.8262, "Asia/Riyadh", PrayerMethod.UmmAlQura, false, "2026-12-31", "05:37 06:58 12:24 15:28 17:49 19:19"),
        ("الرياض", 24.68773, 46.72185, "Asia/Riyadh", PrayerMethod.UmmAlQura, false, "2027-02-01", "05:15 06:35 12:07 15:15 17:38 19:08"),
        ("الرياض (رمضان)", 24.68773, 46.72185, "Asia/Riyadh", PrayerMethod.UmmAlQura, false, "2027-02-10", "05:11 06:30 12:07 15:20 17:45 19:45"),
        ("الرياض (رمضان)", 24.68773, 46.72185, "Asia/Riyadh", PrayerMethod.UmmAlQura, false, "2027-02-28", "04:59 06:17 12:06 15:25 17:55 19:55"),
        ("القاهرة (صيفي)", 30.0444, 31.2357, "Africa/Cairo", PrayerMethod.Egypt, false, "2027-06-01", "04:11 05:54 12:53 16:29 19:51 21:23"),
        ("القاهرة (صيفي)", 30.0444, 31.2357, "Africa/Cairo", PrayerMethod.Egypt, false, "2027-06-30", "04:11 05:57 12:59 16:34 20:00 21:34"),
        ("لندن", 51.5074, -0.1278, "Europe/London", PrayerMethod.Mwl, false, "2027-06-15", "02:30 04:43 13:01 17:23 21:19 23:25"),
        ("نيويورك (قبل التغيير)", 40.7128, -74.0060, "America/New_York", PrayerMethod.Isna, false, "2027-03-13", "04:56 06:11 12:05 15:24 18:00 19:15"),
        ("نيويورك (بعده)", 40.7128, -74.0060, "America/New_York", PrayerMethod.Isna, false, "2027-03-15", "05:53 07:08 13:05 16:26 19:04 20:19"),
        ("كراتشي (حنفي)", 24.8607, 67.0011, "Asia/Karachi", PrayerMethod.Karachi, true, "2026-12-15", "05:48 07:09 12:28 16:10 17:46 19:07"),
        ("جاكرتا", -6.2088, 106.8456, "Asia/Jakarta", PrayerMethod.UmmAlQura, false, "2026-12-15", "04:15 05:34 11:48 15:15 18:03 19:33"),
        ("أوسلو", 59.9139, 10.7522, "Europe/Oslo", PrayerMethod.Mwl, false, "2027-06-21", "02:21 03:54 13:19 18:01 22:44 00:12"),
        ("أوسلو", 59.9139, 10.7522, "Europe/Oslo", PrayerMethod.Mwl, false, "2027-06-01", "02:24 04:07 13:15 17:51 22:23 00:01"),
    };

    private sealed class CityFake : HttpMessageHandler
    {
        public string? LastUrl; public Func<HttpResponseMessage>? Reply;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastUrl = request.RequestUri!.AbsoluteUri;
            return Task.FromResult(Reply!());
        }
    }

    internal const string CitySample = """
        {"results":[{"id":108410,"name":"الرياض","latitude":24.68773,"longitude":46.72185,"elevation":612.0,"feature_code":"PPLC","country_code":"SA","admin1_id":108411,"timezone":"Asia/Riyadh","population":4205961,"country_id":102358,"country":"المملكة العربية السعودية","admin1":"منطقة الرياض‎"},
        {"id":12324108,"name":"الرياض","latitude":15.5834,"longitude":32.5677,"elevation":387.0,"feature_code":"PPLA3","country_code":"SD","admin1_id":379253,"timezone":"Africa/Khartoum","country_id":366755,"country":"السودان","admin1":"الخرطوم"}],"generationtime_ms":0.13}
        """;

    private void RunIbadaChecks(Action<string, string, Func<string?>> A, string dir, string libPath, Func<Func<Task>, bool> RunTask)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(15); } return cond(); }
        static string Hm(DateTime t) => t.ToString("HH:mm");

        A("I-01", "المواقيت مقابل AlAdhan: 14 حالة (رمضان، التوقيت الصيفي، خطوط العرض العالية، الحنفي، جنوب الاستواء) بفرق دقيقة على الأكثر", () =>
        {
            var bad = new List<string>();
            foreach (var c in IbadaReference)
            {
                var d = PrayerTimes.Compute(DateOnly.Parse(c.Date), c.Lat, c.Lng, TimeZoneInfo.FindSystemTimeZoneById(c.Tz), c.Method, c.Hanafi);
                var exp = c.Times.Split(' ');
                for (int i = 0; i < 6; i++)
                {
                    var got = d[(Prayer)i];
                    int diff = (int)Math.Round((TimeOnly.FromDateTime(got) - TimeOnly.Parse(exp[i])).TotalMinutes);
                    if (diff > 720) diff -= 1440;
                    if (Math.Abs(diff) > 1) bad.Add($"{c.City} {c.Date} {PrayerTimes.Names[i]}: {Hm(got)} بدل {exp[i]}");
                }
            }
            return bad.Count == 0 ? null : string.Join("؛ ", bad.Take(6));
        });

        A("I-02", "التاريخ الهجري بتقويم أم القرى، ورمضان، والتعديل اليدوي", () =>
        {
            (int, int, int) H(int y, int m, int d, int adj = 0) => PrayerTimes.ToHijri(new DateOnly(y, m, d), adj);
            if (H(2026, 12, 5) != (1448, 6, 25)) return "5/12/2026: " + H(2026, 12, 5);
            if (H(2027, 2, 8) != (1448, 9, 1)) return "8/2/2027: " + H(2027, 2, 8);
            if (H(2027, 6, 15) != (1449, 1, 10)) return "15/6/2027: " + H(2027, 6, 15);
            if (!PrayerTimes.IsRamadan(new DateOnly(2027, 2, 7), 1)) return "التعديل +1 لم يُدخل رمضان";
            if (PrayerTimes.IsRamadan(new DateOnly(2027, 2, 7))) return "7/2 ليس من رمضان";
            return PrayerTimes.HijriText(new DateOnly(2027, 2, 8)) == "1 رمضان 1448 هـ" ? null : "النص: " + PrayerTimes.HijriText(new DateOnly(2027, 2, 8));
        });

        A("I-03", "اتجاه القبلة", () =>
        {
            double r = PrayerTimes.Qibla(24.68773, 46.72185), l = PrayerTimes.Qibla(51.5074, -0.1278), j = PrayerTimes.Qibla(-6.2088, 106.8456);
            return Math.Abs(r - 244.2) < 0.5 && Math.Abs(l - 119.0) < 0.5 && Math.Abs(j - 295.1) < 0.5 ? null : $"الرياض {r:0.0} لندن {l:0.0} جاكرتا {j:0.0}";
        });

        A("I-04", "البحث عن المدن: الرابط، والقراءة (المنطقة الزمنية، وإزالة علامات الاتجاه)، ورسائل الخطأ", () =>
        {
            var fake = new CityFake { Reply = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(CitySample) } };
            var old = CitySearch.HandlerForTest;
            CitySearch.HandlerForTest = fake;
            try
            {
                List<IbadaPlace>? r = null;
                if (!RunTask(async () => r = await CitySearch.SearchAsync(" الرياض "))) return "البحث";
                if (fake.LastUrl == null || !fake.LastUrl.Contains("name=%D8%A7%D9%84%D8%B1%D9%8A%D8%A7%D8%B6&") || !fake.LastUrl.Contains("language=ar")) return "الرابط: " + fake.LastUrl;
                if (r is not { Count: 2 }) return "عدد النتائج: " + r?.Count;
                var p = r[0];
                if (p.TimeZone != "Asia/Riyadh" || p.CountryCode != "SA" || p.Region != "منطقة الرياض" || Math.Abs(p.Latitude - 24.68773) > 1e-6) return $"القراءة: {p.TimeZone} {p.CountryCode} «{p.Region}»";
                if (p.Label != "الرياض، منطقة الرياض، المملكة العربية السعودية") return "الاسم: " + p.Label;
                fake.Reply = () => new HttpResponseMessage(HttpStatusCode.InternalServerError);
                string? msg = null;
                RunTask(async () => { try { await CitySearch.SearchAsync("x y"); } catch (InvalidOperationException ex) { msg = ex.Message; } });
                if (msg == null || !msg.Contains("500")) return "خطأ الخدمة: " + msg;
                fake.Reply = () => throw new HttpRequestException("down");
                msg = null;
                RunTask(async () => { try { await CitySearch.SearchAsync("x y"); } catch (InvalidOperationException ex) { msg = ex.Message; } });
                return msg != null && msg.Contains("الإنترنت") ? null : "انقطاع الشبكة: " + msg;
            }
            finally { CitySearch.HandlerForTest = old; }
        });

        var oldIbada = _settings.Ibada;
        var oldNow = IbadaNowForTest;
        var oldSound = IbadaSoundForTest;
        var oldCity = SmokeIbadaCity;
        var sounds = new List<string>();
        var riyadh = new IbadaPlace { Name = "الرياض", Country = "المملكة العربية السعودية", CountryCode = "SA", Latitude = 24.68773, Longitude = 46.72185, TimeZone = "Asia/Riyadh" };
        try
        {
            _settings.Ibada = new IbadaSettings();
            IbadaSoundForTest = f => sounds.Add(f);

            A("I-AD", "أصوات الأذان (مكة والمدينة ومصر): الفجر بأذانه، وقبل التنزيل نغمة ويبدأ التنزيل", () =>
            {
                string oldDir = AdhanVoices.DirOverride ?? "";
                string dir = Path.Combine(Path.GetTempPath(), "masar-adhan-" + Guid.NewGuid().ToString("N"));
                AdhanVoices.DirOverride = dir;
                AdhanVoices.BaseOverride = "http://127.0.0.1:9/";   // لا تنزيل حقيقي في الفحص
                try
                {
                    if (AdhanVoices.All.Select(v => v.Key).Distinct().Count() != AdhanVoices.All.Length || AdhanVoices.All.Length < 3) return "القائمة";
                    var mk = AdhanVoices.Of("adhan:makkah");
                    if (mk == null || AdhanVoices.Of("tone") != null || AdhanVoices.Of("adhan:x") != null) return "Of";
                    _settings.Ibada.Sound = "adhan:makkah";
                    sounds.Clear();
                    IbadaPlaySound(_settings.Ibada, fajr: true);
                    if (sounds.LastOrDefault() != "tone") return "قبل التنزيل يجب النغمة: " + sounds.LastOrDefault();
                    Directory.CreateDirectory(dir);
                    foreach (var f in new[] { mk.Adhan, mk.Fajr })
                        File.WriteAllBytes(Path.Combine(dir, f.Sha256[..16] + ".mp3"), new byte[f.Size]);
                    if (!AdhanVoices.Downloaded(mk)) return "Downloaded";
                    sounds.Clear();
                    IbadaPlaySound(_settings.Ibada, fajr: true);
                    string fajrFile = sounds.LastOrDefault() ?? "";
                    IbadaPlaySound(_settings.Ibada, fajr: false);
                    string dhuhrFile = sounds.LastOrDefault() ?? "";
                    if (!fajrFile.EndsWith(mk.Fajr.Sha256[..16] + ".mp3", StringComparison.Ordinal)) return "الفجر: " + fajrFile;
                    if (!dhuhrFile.EndsWith(mk.Adhan.Sha256[..16] + ".mp3", StringComparison.Ordinal)) return "الظهر: " + dhuhrFile;
                    var fresh = new IbadaSettings();
                    return fresh.Sound == "tone" ? null : "الافتراضي تغيّر: " + fresh.Sound;
                }
                finally
                {
                    AdhanVoices.DirOverride = oldDir.Length > 0 ? oldDir : null;
                    AdhanVoices.BaseOverride = null;
                    _settings.Ibada.Sound = "tone";
                    try { Directory.Delete(dir, true); } catch { }
                }
            });

            A("I-AP", "نافذة الأذان: الصلاة وسننها الرواتب والدعاء، و«صلّيتها» تُسجَّل، بالثيمات الأربعة", () =>
            {
                string oldTheme = ThemeManager.Choice;
                AdhanPopupForTest = true;
                var apNow = IbadaNowForTest;
                try
                {
                    _settings.Ibada.Place ??= riyadh;
                    // ساعة ثابتة بعد الظهر بساعة ونصف: لا يحين أذان حقيقي أثناء الفحص فيستبدل النافذة (حدث مع العصر في CI)
                    var apZone = _settings.Ibada.Place.Zone();
                    var apDay = _settings.Ibada.For(DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, apZone)))!;
                    var apFixed = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(apDay.Dhuhr.AddMinutes(90), DateTimeKind.Unspecified), apZone);
                    IbadaNowForTest = () => apFixed;
                    ShowAdhanPopup(Prayer.Maghrib, DateTime.Now);
                    if (AdhanFormForTest is not { } f) return "لم تظهر";
                    if (!Until(() => f.PageReady, 20_000)) return "الصفحة لم تجهز";
                    string E(string js) { var t = f.EvalForTestAsync(js); return Until(() => t.IsCompleted, 8_000) && !t.IsFaulted ? (t.Result.Length >= 2 && t.Result[0] == '"' ? JsonSerializer.Deserialize<string>(t.Result) ?? "" : t.Result) : ""; }
                    if (!Until(() => E("document.querySelector('h1') ? document.querySelector('h1').textContent : ''") == "أذان المغرب", 8_000)) return "العنوان: " + E("document.body.innerText.slice(0,80)");
                    string tiles = E("[...document.querySelectorAll('.rak .r b')].map(x=>x.textContent).join('|')");
                    if (tiles != "2|3|2") return "الركعات: " + tiles;
                    if (!E("document.querySelector('.dua') ? document.querySelector('.dua').textContent : ''").Contains("الوسيلة والفضيلة")) return "الدعاء";
                    if (f.Height < LogicalToDeviceUnits(380) || f.Height > Screen.FromControl(this).WorkingArea.Height) return "الارتفاع " + f.Height;
                    foreach (var pal in Palette.All)
                    {
                        ThemeManager.Apply(pal.Key);
                        Until(() => E("document.documentElement.dataset.theme") == pal.Key, 5_000);
                        Thread.Sleep(250); Application.DoEvents();
                        SaveSmokeShot(f, "adhan-" + pal.Key);
                        var bad = WebContrastProblems().Where(x => x.StartsWith("adhan.html", StringComparison.Ordinal)).ToList();
                        if (bad.Count > 0) return "التباين في " + pal.Key + ": " + string.Join("؛ ", bad.Take(6));
                    }
                    ThemeManager.Apply(oldTheme);
                    E("document.querySelector('[data-a=prayed]').click(); 'ok'");
                    if (!Until(() => IbadaLogNow()?.Status(IbadaToday(), Prayer.Maghrib) == PrayerStatus.OnTime, 5_000)) return "«صلّيتها» لم تُسجَّل";
                    if (!Until(() => E("document.querySelector('.btn.done') ? 'y' : ''") == "y", 5_000)) return "الزر لم يتغيّر بعد التسجيل";
                    int stops = IbadaSoundStopsForTest;
                    E("document.querySelector('[data-a=close]').click(); 'ok'");
                    if (!Until(() => AdhanFormForTest == null && f.IsDisposed, 5_000)) return "الإغلاق";
                    if (IbadaSoundStopsForTest == stops) return "إغلاق النافذة لم يوقف الأذان";
                    return null;
                }
                finally
                {
                    AdhanPopupForTest = false;
                    CloseAdhanPopup();
                    if (IbadaLogNow() is { } lg0) { lg0.Mark(IbadaToday(), Prayer.Maghrib, PrayerStatus.None, DateTime.UtcNow); SaveIbadaLog(); }
                    IbadaNowForTest = apNow;
                    ThemeManager.Apply(oldTheme);
                    if (IbadaLogNow() is { } lg) { lg.Mark(IbadaToday(), Prayer.Maghrib, PrayerStatus.None, DateTime.UtcNow); SaveIbadaLog(); }
                }
            });

            A("I-05", "اختيار المدينة يضبط طريقة البلد، ولا يغيّر اختيارك في البلد نفسه", () =>
            {
                ApplyIbadaPlace(new IbadaPlace { Name = "القاهرة", CountryCode = "EG", Latitude = 30.0444, Longitude = 31.2357, TimeZone = "Africa/Cairo" });
                if (_settings.Ibada.Method != PrayerMethod.Egypt) return "القاهرة: " + _settings.Ibada.Method;
                ApplyIbadaPlace(new IbadaPlace { Name = "كراتشي", CountryCode = "PK", Latitude = 24.86, Longitude = 67.0, TimeZone = "Asia/Karachi" });
                if (_settings.Ibada.Method != PrayerMethod.Karachi || !_settings.Ibada.HanafiAsr) return "كراتشي: " + _settings.Ibada.Method;
                ApplyIbadaPlace(riyadh);
                if (_settings.Ibada.Method != PrayerMethod.UmmAlQura || _settings.Ibada.HanafiAsr) return "الرياض: " + _settings.Ibada.Method;
                _settings.Ibada.Method = PrayerMethod.Mwl;
                ApplyIbadaPlace(new IbadaPlace { Name = "جدة", CountryCode = "SA", Latitude = 21.54, Longitude = 39.17, TimeZone = "Asia/Riyadh" });
                bool kept = _settings.Ibada.Method == PrayerMethod.Mwl;
                _settings.Ibada.Method = PrayerMethod.UmmAlQura;
                ApplyIbadaPlace(riyadh);
                return kept ? null : "غُيّرت الطريقة في البلد نفسه";
            });

            var day = _settings.Ibada.For(new DateOnly(2026, 12, 5))!;
            DateTime Utc(DateTime local) => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), riyadh.Zone());
            void At(DateTime local) => IbadaNowForTest = () => Utc(local);
            string BannerNow() => BannerActive && _bannerKey == "ibada" ? _bannerText.Text : "";

            A("I-06", "التذكير قبل الوقت: شريط مرة واحدة، والبرنامج المفتوح بعد الصلاة بنصف ساعة لا يُنبّه", () =>
            {
                _ibadaFired.Clear(); HideBanner(); sounds.Clear();
                At(day.Asr.AddMinutes(-10));
                IbadaCheck(_settings.Ibada);
                string b = BannerNow();
                if (!b.Contains("العصر") || !b.Contains("10 دقائق")) return "الشريط: " + b;
                HideBanner();
                IbadaCheck(_settings.Ibada);
                if (BannerNow().Length > 0) return "تكرر التذكير";
                if (sounds.Count > 0) return "صوت قبل الوقت";
                _ibadaFired.Clear();
                At(day.Maghrib.AddMinutes(30));
                IbadaCheck(_settings.Ibada);
                return BannerNow().Length == 0 && sounds.Count == 0 ? null : "نبّه بعد فوات الوقت: " + BannerNow();
            });

            A("I-LT", "فتح البرنامج بعد دخول الوقت بدقائق: تذكير صامت بلا أذان ولا نافذة ولا إيقاف، ودخول الوقت والبرنامج مفتوح يؤذّن", () =>
            {
                _ibadaFired.Clear(); HideBanner(); sounds.Clear();
                At(day.Asr.AddMinutes(6));
                IbadaCheck(_settings.Ibada);
                string b = BannerNow();
                if (!b.Contains("دخل وقت صلاة العصر") || !b.Contains("منذ")) return "الشريط: " + b;
                if (sounds.Count > 0) return "أذّن متأخرًا: " + string.Join(",", sounds);
                if (AdhanFormForTest != null) return "ظهرت نافذة الأذان";
                IbadaCheck(_settings.Ibada);
                if (sounds.Count > 0) return "أذّن في الفحص التالي";
                HideBanner(); _ibadaAlert = null; RefreshTabStrip();
                _ibadaFired.Clear();
                At(day.Asr.AddSeconds(20));
                IbadaCheck(_settings.Ibada);
                bool ok = sounds is ["tone"];
                HideBanner(); _ibadaAlert = null; RefreshTabStrip(); _ibadaFired.Clear(); sounds.Clear();
                return ok ? null : "لم يؤذّن عند دخول الوقت";
            });

            // فيديو يعمل (نغمة) لفحص الإيقاف
            string idir = Path.Combine(dir, "عبادتي");
            Directory.CreateDirectory(idir);
            string tone = Path.Combine(idir, "نغمة.wav");
            WriteToneWav(tone, 30);
            var lib = new CourseLibrary { Name = "عبادتي" };
            var course = new Course { Name = "د", Groups = { new LectureGroup { Name = "م", Videos = { new VideoItem { Path = tone, Title = "نغمة" } } } } };
            lib.Courses.Add(course);
            string lf = Path.Combine(idir, "عبادتي" + Storage.LibraryExtension);
            Storage.SaveLibrary(lf, lib);

            A("I-07", "عند دخول الوقت: يقف الفيديو، وشريط «أكمل الفيديو» يكمله، وصوت التنبيه", () =>
            {
                if (!RunTask(() => SwitchLibraryQuietAsync(lf, remember: false)) || !SamePath(_libraryPath, lf)) return "فتح المكتبة";
                var g = _library.Courses[0].Groups[0];
                PlayVideo(g, g.Videos[0]);
                if (!Until(() => _mp.IsPlaying, 20_000)) return "التشغيل";
                _ibadaFired.Clear(); HideBanner(); sounds.Clear();
                At(day.Asr.AddSeconds(5));
                IbadaCheck(_settings.Ibada);
                if (!Until(() => _mp.State == VLCState.Paused, 5_000)) return "لم يقف الفيديو: " + _mp.State;
                if (!BannerNow().Contains("حان الآن وقت صلاة العصر")) return "الشريط: " + BannerNow();
                if (sounds is not ["tone"]) return "الصوت: " + string.Join(",", sounds);
                if (!BannerHasAction || _bannerAction.Text != "أكمل الفيديو") return "زر الإكمال";
                _bannerAction.PerformClick();
                if (!Until(() => _mp.IsPlaying, 5_000)) return "لم يكمل الفيديو";
                StopPlaybackCore(clearCurrent: true);
                return null;
            });

            A("I-08", "شاشة الفصل: شريط صامت بلا صوت ولا إيقاف للعرض", () =>
            {
                var g = _library.Courses[0].Groups[0];
                PlayVideo(g, g.Videos[0]);
                if (!Until(() => _mp.IsPlaying, 20_000)) return "التشغيل";
                _ibadaFired.Clear(); HideBanner(); sounds.Clear();
                var oldAcc = _settings.Account;
                try
                {
                    _settings.Account = new GoogleAccountInfo { Email = "class@example.com", SharedDevice = true };
                    At(day.Maghrib.AddSeconds(5));
                    IbadaCheck(_settings.Ibada);
                }
                finally { _settings.Account = oldAcc; }
                Thread.Sleep(400); Application.DoEvents();
                string? r = !BannerNow().Contains("المغرب") ? "الشريط: " + BannerNow()
                    : sounds.Count > 0 ? "صوت على شاشة الفصل"
                    : !_mp.IsPlaying ? "أُوقف العرض على شاشة الفصل" : null;
                StopPlaybackCore(clearCurrent: true);
                return r;
            });

            A("I-09", "شاشة «عبادتي»: بلا مدينة تطلبها، ثم الأوقات والصلاة القادمة", () =>
            {
                _settings.Ibada = new IbadaSettings();
                SmokeIbadaCity = () => riyadh;
                At(day.Dhuhr.AddMinutes(30));
                ShowIbada();
                var f = _ibadaView;
                if (f == null || !IbadaShown) return "لم تُفتح";
                try
                {
                    Application.DoEvents();
                    if (_settings.Ibada.Place?.Name != "الرياض") return "لم تُطلب المدينة";
                    if (f.HighlightedForTest != Prayer.Asr) return "القادمة: " + f.HighlightedForTest;
                    if (f.TimeTextForTest(Prayer.Asr) != UI.IbadaView.Clock(day.Asr)) return "وقت العصر: " + f.TimeTextForTest(Prayer.Asr);
                    if (!f.NextTextForTest.Contains("العصر")) return "النص: " + f.NextTextForTest;
                    At(day.Isha.AddMinutes(20));
                    f.RefreshPrayer();
                    return f.NextTextForTest.Contains("الفجر (غدًا)") && f.HighlightedForTest == null ? null : "بعد العشاء: " + f.NextTextForTest;
                }
                finally { HideIbadaView(); }
            });

            A("I-10", "الإعدادات تُحفظ وتُقرأ، والإعدادات القديمة بلا «عبادتي» تُقرأ بالافتراضي", () =>
            {
                var s = new AppSettings();
                s.Ibada.Place = riyadh; s.Ibada.Method = PrayerMethod.Egypt; s.Ibada.HanafiAsr = true; s.Ibada.Offsets = new[] { 1, 0, 2, 0, -1, 3 }; s.Ibada.RemindBefore = 7; s.Ibada.Sound = "none";
                var back = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(s, Storage.JsonOptions), Storage.JsonOptions)!;
                var b = back.Ibada;
                if (b.Place?.TimeZone != "Asia/Riyadh" || b.Method != PrayerMethod.Egypt || !b.HanafiAsr || b.Offset(5) != 3 || b.RemindBefore != 7 || b.Sound != "none") return "القراءة";
                var old = JsonSerializer.Deserialize<AppSettings>("{\"dailyGoalMinutes\":30}", Storage.JsonOptions)!;
                return old.Ibada is { Remind: true, Method: PrayerMethod.UmmAlQura, Place: null } ? null : "الافتراضي";
            });
        }
        finally
        {
            _settings.Ibada = oldIbada;
            IbadaNowForTest = oldNow;
            IbadaSoundForTest = oldSound;
            SmokeIbadaCity = oldCity;
            _ibadaFired.Clear();
            HideBanner("ibada");
            try { StopPlaybackCore(clearCurrent: true); } catch { }
            if (!SamePath(_libraryPath, libPath)) RunTask(() => SwitchLibraryQuietAsync(libPath, remember: false));
        }
    }
}
