using LecturePlayer.Data;
using LecturePlayer.UI;
using LibVLCSharp.Shared;

namespace LecturePlayer;

/// <summary>
/// البث المباشر (راديو وتليفزيون) جوه نفس المشغل:
/// مالوش تقدم ولا «اتشاف» ولا بيتحسب في وقت المذاكرة، وبيعيد الاتصال لوحده لو النت قطع.
/// </summary>
internal sealed partial class MainForm
{
    private LiveChannel? _currentLive;
    private string? _liveNowPlaying;
    private int _liveRetries;
    private bool _liveTriedResolver;
    private DateTime? _sleepAtUtc;
    private readonly RadioVisual _radioVisual = new();
    private bool _liveReconnecting;
    /// <summary>عملت القناة الحالية ولو مرة منذ تشغيلها (فانقطاعها يستحق محاولات أكثر).</summary>
    private bool _liveEverPlayed;
    /// <summary>روابط البث المستخرجة من يوتيوب وصفحات البث (نصف ساعة).</summary>
    private static readonly Dictionary<string, (DateTime At, OnlineStream Stream)> ResolvedLive = new();

    private static void ForgetResolved(LiveChannel ch)
    {
        foreach (var k in ResolvedLive.Keys.Where(k => k.StartsWith(ch.Url + "|", StringComparison.Ordinal)).ToList()) ResolvedLive.Remove(k);
    }
    private static readonly HttpClient LogoHttp = new() { Timeout = TimeSpan.FromSeconds(8) };

    /// <summary>
    /// شاشة الراديو مكان الفيديو: دايمًا للراديو، وللتليفزيون وهو بيتصل أو لو البث مفيهوش صورة.
    /// بتتنادى من التايمر (4 مرات في الثانية).
    /// </summary>
    private const int MaxLiveRetries = 5;
    /// <summary>مخزون الراديو قبل أن يبدأ الصوت (بالمللي ثانية).</summary>
    internal const int LiveRadioCachingMs = 2500;

    /// <summary>البث المباشر: 720 بحد أقصى (أثبت كتير من 1080 في البث، والفرق في الشكل بسيط).</summary>
    private int LiveMaxHeight => _settings.OnlineMaxHeight is > 0 and < 720 ? _settings.OnlineMaxHeight : 720;
    private int _liveLastPictures = -1;
    private DateTime _liveLastPictureUtc = DateTime.UtcNow;
    private long _liveLastTime = -1;
    private DateTime _liveLastProgressUtc = DateTime.UtcNow;
    private DateTime? _livePlayingSinceUtc;

    private void ResetLiveWatchdog()
    {
        _liveLastPictures = -1;
        _liveLastPictureUtc = DateTime.UtcNow;
        _liveLastTime = -1;
        _liveLastProgressUtc = DateTime.UtcNow;
        _livePlayingSinceUtc = null;
    }

    /// <summary>
    /// مراقب البث: لو الصورة/الصوت وقفوا من غير ما VLC يقول إن فيه خطأ (البث «اتجمّد»)، نعيد الاتصال برابط جديد.
    /// ولو البث فضل شغال كويس دقيقة ونص، عدّاد المحاولات بيرجع صفر (القطع اللي بعد كده يتعامل كأول مرة).
    /// </summary>
    private void LiveWatchdog()
    {
        // إيقاف القناة السابقة جارٍ في الخلفية: سؤال المشغّل عن الوقت ينتظره ويجمّد النافذة، ولا مراقبة قبل أن تبدأ الجديدة
        if (_currentLive == null || _liveReconnecting || VlcStopping) { _liveLastProgressUtc = DateTime.UtcNow; return; }
        var state = _mp.State;
        var now = DateTime.UtcNow;
        if (state is not (VLCState.Playing or VLCState.Buffering or VLCState.Opening))
        {
            // واقف بإرادة المستخدم أو لسه بيجهّز الرابط: مفيش مراقبة
            _liveLastProgressUtc = now;
            _livePlayingSinceUtc = null;
            return;
        }

        long t = _mp.Time;
        if (t != _liveLastTime)
        {
            _liveLastTime = t;
            _liveLastProgressUtc = now;
            if (state == VLCState.Playing) _livePlayingSinceUtc ??= now;
            if (_livePlayingSinceUtc is { } since && now - since > TimeSpan.FromSeconds(90)) _liveRetries = 0;

            // الصورة اتجمّدت والصوت شغال: الوقت ماشي (بيمشي مع الصوت) بس مفيش صور جديدة بتتعرض
            if (state == VLCState.Playing && _currentLive.Kind == LiveKind.Tv && _mp.VideoTrackCount > 0 && _currentMedia != null)
            {
                int pictures;
                try { pictures = _currentMedia.Statistics.DisplayedPictures; } catch { return; }
                if (pictures != _liveLastPictures) { _liveLastPictures = pictures; _liveLastPictureUtc = now; }
                else if (now - _liveLastPictureUtc > TimeSpan.FromSeconds(8))
                {
                    Log.Info($"live video frozen (audio still playing): {_currentLive.Url}");
                    ResetLiveWatchdog();
                    TryRecoverLive();
                }
            }
            return;
        }

        var limit = state == VLCState.Opening ? TimeSpan.FromSeconds(45) : TimeSpan.FromSeconds(20);
        if (now - _liveLastProgressUtc > limit)
        {
            Log.Info($"live stalled ({state}) for {(now - _liveLastProgressUtc).TotalSeconds:0}s: {_currentLive.Url}");
            ResetLiveWatchdog();
            TryRecoverLive();
        }
    }

    // تشخيص البث: كل دقيقة بنسجّل إحصائيات المشغل (صور اتعرضت/ضاعت، بيانات بايظة…) عشان أي تقطيع يبان سببه
    private DateTime _liveStatsUtc = DateTime.MinValue;
    private int _liveLostPicturesSeen;

    private void LogLiveStats()
    {
        if (_currentLive == null || _currentMedia == null || _mp.State != VLCState.Playing) return;
        if (DateTime.UtcNow - _liveStatsUtc < TimeSpan.FromSeconds(60)) return;
        _liveStatsUtc = DateTime.UtcNow;
        try
        {
            var st = _currentMedia.Statistics;
            Log.Info($"live stats: shown {st.DisplayedPictures}, lost pictures {st.LostPictures}, decoded video {st.DecodedVideo}, " +
                     $"corrupted {st.DemuxCorrupted}, discontinuity {st.DemuxDiscontinuity}, " +
                     $"bitrate {st.InputBitrate * 8000:0} kbps");
            if (st.LostPictures > _liveLostPicturesSeen) DumpVlcLog("live: pictures lost");
            _liveLostPicturesSeen = st.LostPictures;
        }
        catch { }
    }

    private void UpdateRadioVisual()
    {
        LiveWatchdog();
        LogLiveStats();
        var ch = _currentLive;
        bool show = false;
        if (ch != null)
        {
            var state = _mp.State;
            bool playing = state == VLCState.Playing;
            show = ch.Kind == LiveKind.Radio || !playing || VlcStopping || _mp.VideoTrackCount <= 0;
            _radioVisual.SetStatus(_liveReconnecting ? RadioVisual.Status.Reconnecting
                : playing ? RadioVisual.Status.Playing
                : state == VLCState.Paused ? RadioVisual.Status.Paused
                : RadioVisual.Status.Connecting);
            if (playing)
            {
                _liveReconnecting = false;
                _liveEverPlayed = true;
                if (IsLiveBroken(ch)) MarkLiveBroken(ch, false);   // عادت تعمل: تزول العلامة
            }
        }
        if (_radioVisual.Visible != show) _radioVisual.Visible = show;
        UpdateRadioChip();   // ⏸/▶ في زر الراديو يتبع الحالة (المسافة، الأذان، المصحف المعلم)
        SyncLivePanel();     // القنوات مكان المكتبة أثناء البث، والمكتبة ترجع بعده
    }

    private async Task LoadLogoAsync(LiveChannel ch)
    {
        if (!LiveLogos.IsWebUrl(ch.Logo)) return;
        try
        {
            // من القرص إن حُفظ من قبل (فورًا)، وإلا يُنزّل ويُحفظ للمرة القادمة
            string? file = await LiveLogos.GetAsync(ch.Logo!);
            if (file == null || file.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) return;
            var bytes = await File.ReadAllBytesAsync(file);
            Image img;
            try { img = Image.FromStream(new MemoryStream(bytes)); } catch { return; } // svg أو صيغة مش مدعومة: نسيب الأيقونة
            if (_currentLive == ch && !_closing) _radioVisual.SetLogo(img); else img.Dispose();
        }
        catch { /* اللوجو مش مهم */ }
    }

    /// <summary>من المستخدم (قائمة القنوات أو لوحة البث): أثناء انتقال (إنهاء حصة، فتح مكتبة) يبدأ البث فور انتهائه، فلا يوقفه الانتقال.</summary>
    internal void PlayLiveFromUser(LiveChannel ch) => RunWhenIdle("تشغيل البث", () => PlayLive(ch));

    internal void PlayLive(LiveChannel ch)
    {
        if (FocusActive) { ShowStatus("وضع التركيز يعمل 🎯"); return; }
        // روابط البث من الشبكة فقط: قائمة قنوات من الإنترنت لا تفتح ملفًا محليًا ولا كاميرا ولا مشاركة شبكية
        if (!M3u.IsAllowedUrl(ch.Url) && !(M3u.SmokeLocalFile != null && ch.Url == M3u.SmokeLocalFile)) { ShowBanner("هذا ليس رابط بث من الإنترنت، لذا لن يُشغَّل: " + ch.Url, BannerKind.Warning, seconds: 10, key: "live"); return; }

        // تسجيل قناة أخرى يُحفظ قبل الانتقال
        if (_liveRec != null && _liveRec.Channel.Id != ch.Id) StopLiveRecording();
        // نقفل الفيديو الحالي (بعد ما نحفظ مكانه) ونشغّل البث مكانه
        StopPlaybackCore(clearCurrent: true);
        _welcome.Visible = false; HideIbadaView();
        _currentLive = ch;
        RememberRecentLive(ch);
        UpdateBookmarkButton();
        _liveNowPlaying = null;
        _liveRetries = 0;
        _liveTriedResolver = false;
        _liveReconnecting = false;
        _liveEverPlayed = false;
        ApplyRateSilently(1f);
        string subtitle = string.Join("  ·  ", new[] { ch.Group, FirstTags(ch.Tags) }.Where(s => !string.IsNullOrWhiteSpace(s)));
        _radioVisual.Start(ch.Name, subtitle, ch.Kind == LiveKind.Tv);
        _radioVisual.Visible = true;
        _ = LoadLogoAsync(ch);
        int request = ++_playRequest;
        _ = StartLiveAsync(ch, request, useResolver: NeedsResolver(ch));
        UpdateNowPlaying();
        UpdateTitle();
        if (ch.StationUuid != null) _ = RadioBrowser.ClickAsync(ch.StationUuid);
        SyncLivePanel();
        RenderLivePanel();   // «🕘 الأخيرة» تغيّرت
    }

    /// <summary>خيارات VLC لآخر قناة بدأ تشغيلها (للفحص LV-18).</summary>
    internal string[]? LastLiveOptions;

    private async Task StartLiveAsync(LiveChannel ch, int request, bool useResolver)
    {
        string url = ch.Url;
        // ترويسات القناة نفسها (قنوات rotana.net مثلًا)؛ رابط يوتيوب المستخرج بـ yt-dlp يأتي بترويساته هو
        string? userAgent = ch.UserAgent, referer = ch.Referrer, audio = null;
        bool manifest = false;
        try
        {
            if (useResolver)
            {
                // يوتيوب لايف وصفحات البث: yt-dlp بيجيب رابط البث نفسه
                _liveTriedResolver = true;
                if (!await EnsureYtDlpAsync()) return;
                ShowStatus("جارٍ تجهيز البث…", 60);
                YtDlp.CookiesBrowser = _settings.OnlineCookiesBrowser;
                // رابط البث المستخرج يبقى صالحًا ساعات: نحفظه نصف ساعة فيفتح التلفزيون فورًا عند الرجوع إليه
                string key = url + "|" + LiveMaxHeight;
                OnlineStream? stream;
                if (_liveRetries == 0 && ResolvedLive.TryGetValue(key, out var hit) && DateTime.UtcNow - hit.At < TimeSpan.FromMinutes(30))
                {
                    stream = hit.Stream;
                    Log.Info("live: resolved stream from cache");
                }
                else
                {
                    stream = await YtDlp.ResolveLiveAsync(url, LiveMaxHeight, CancellationToken.None);
                    if (stream != null) ResolvedLive[key] = (DateTime.UtcNow, stream);
                }
                if (stream == null || request != _playRequest || _closing || _currentLive != ch) return;
                Log.Info($"live stream: {string.Join(" + ", (stream.Parts ?? Array.Empty<StreamPart>()).Select(p => p.Description))}");
                userAgent = stream.UserAgent; referer = stream.Referer;
                if (stream.ManifestUrl != null && stream.AudioUrl != null)
                {
                    // الصورة والصوت في رابطين: نشغّل القايمة الرئيسية للبث، فالمشغل يقراهم مع بعض متزامنين
                    // (لو اتشغلوا كبثين منفصلين بيفقدوا التزامن: الصورة تقف والصوت يكمّل)
                    url = stream.ManifestUrl;
                    manifest = true;
                    Log.Info("live: playing the stream manifest (video + audio in sync), max height " + LiveMaxHeight);
                }
                else { url = stream.VideoUrl; audio = stream.AudioUrl; }
                // جودة واحدة ثابتة (مش القايمة الرئيسية): تبديل الجودة في نص البث كان بيجمّد الصورة والصوت شغال
            }
            if (request != _playRequest || _closing || _currentLive != ch) return;

            // الراديو: مخزون ثانيتين ونصف يكفي للصوت وحده، فيبدأ بسرعة عند التنقل بين المحطات
            // (8 ثوانٍ كانت انتظارًا مع كل محطة). التلفزيون كما كان: الصورة تحتاج مخزونًا أكبر.
            bool radioOnly = ch.Kind == LiveKind.Radio && !useResolver;
            var options = new List<string>
            {
                ":network-caching=" + (radioOnly ? LiveRadioCachingMs : 8000), ":http-reconnect",
                // بث HLS: مخزون أكبر وتأخير أكبر شوية عن اللحظة الحالية = تقطيع أقل
                ":adaptive-livedelay=20000", ":adaptive-maxbuffer=60000",
                // فك الفيديو بالمعالج بدل كارت الشاشة: فك كارت الشاشة مع البث المباشر بيعلّق الصورة والصوت كمّل
                ":avcodec-hw=none"
            };
            if (manifest)
            {
                // جودة واحدة ثابتة (أعلى جودة لحد الحد المسموح) من غير تبديل في نص البث
                options.Add(":adaptive-logic=highest");
                options.Add($":adaptive-maxheight={LiveMaxHeight}");
            }
            if (audio != null) options.Add(":input-slave=" + audio);
            if (userAgent != null) options.Add(":http-user-agent=" + userAgent);
            if (referer != null) options.Add(":http-referrer=" + referer);

            LastLiveOptions = options.ToArray();
            var media = new Media(_libVLC, url, FromType.FromLocation, LastLiveOptions);
            media.MetaChanged += (_, e) =>
            {
                if (e.MetadataType is not (MetadataType.NowPlaying or MetadataType.Title)) return;
                string? now = null;
                try { now = media.Meta(MetadataType.NowPlaying); } catch { }
                Ui(() =>
                {
                    if (_currentLive != ch || _currentMedia != media) return;
                    _liveNowPlaying = Clean(now);
                    _radioVisual.SetNowPlaying(_liveNowPlaying);
                    UpdateNowPlaying();
                });
            };
            PlayMedia(media);

            _timeLabel.SetLive();
            ResetLiveWatchdog();
            _liveReconnecting = false; // من هنا المراقب بيتابع المحاولة دي كمان (لو علّقت وهي بتفتح)
            _seekBar.Value = 0;
            ShowStatus(ch.Kind == LiveKind.Radio ? $"📻 {ch.Name}" : $"📺 {ch.Name}", 4);
            HideBanner("live");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (request != _playRequest || _closing) return;
            Log.Error($"live {ch.Url}", ex);
            ForgetResolved(ch);
            MarkLiveBroken(ch, true);
            // شريط لا نافذة: من يتنقل بين القنوات لا يُوقفه خطأ قناة واحدة
            ShowBanner($"⚠ تعذّر تشغيل «{ch.Name}»: {YtDlp.Explain(ex.Message).Message} — PageDown للقناة التالية", BannerKind.Warning, seconds: 15, key: "live");
        }
    }

    /// <summary>
    /// رابط صفحة (يوتيوب، أو صفحة بث) يحتاج أداة يوتيوب لاستخراج البث. أما الراديو فرابطه بث مباشرة دائمًا
    /// (حتى لو انتهى بـ .php أو .aspx)، فلا يطلب تنزيل أداة ولا ينتظرها.
    /// </summary>
    private static bool NeedsResolver(LiveChannel ch) =>
        ch.Kind == LiveKind.Radio ? M3u.IsVideoSite(ch.Url) : !M3u.IsDirectStream(ch.Url);

    private static string? FirstTags(string? tags)
    {
        if (string.IsNullOrWhiteSpace(tags)) return null;
        var parts = tags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(3);
        return string.Join("، ", parts);
    }

    /// <summary>اللي المحطة بتبعته كاسم «اللي بيتذاع» — نتجاهل الفاضي والعلامات لوحدها زي «-».</summary>
    private static string? Clean(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim().Trim('-', '|', '.', ' ');
        if (!s.Any(char.IsLetterOrDigit)) return null;
        return s.Length > 120 ? s[..120] + "…" : s;
    }

    /// <summary>البث وقف (النت قطع، أو السيرفر قفل): نحاول تاني كذا مرة، وبعدين نجرّب yt-dlp لو مجرّبناهوش.</summary>
    private bool TryRecoverLive()
    {
        var ch = _currentLive;
        if (ch == null) return false;
        ForgetResolved(ch);   // الرابط المستخرج ربما انتهى: المحاولة التالية تستخرجه من جديد

        // لم تعمل أصلًا (رابط ميت): محاولة واحدة تكفي قبل الحكم، بدل نصف دقيقة انتظار
        int max = _liveEverPlayed ? MaxLiveRetries : 1;
        if (_liveRetries < max)
        {
            _liveRetries++;
            _liveReconnecting = true;
            int attempt = _liveRetries;
            ShowBanner($"توقف البث… جارٍ إعادته ({attempt} من {max})", BannerKind.Warning, seconds: 0, key: "live");
            int request = ++_playRequest;
            _ = Task.Delay(TimeSpan.FromSeconds(2 * attempt)).ContinueWith(_ => Ui(() =>
            {
                if (_currentLive == ch && request == _playRequest)
                    _ = StartLiveAsync(ch, request, useResolver: NeedsResolver(ch));
            }));
            return true;
        }
        if (!_liveTriedResolver)
        {
            // رابط صفحة مش رابط بث: yt-dlp يمكن يعرف يطلّع البث منها
            _liveTriedResolver = true;
            _ = StartLiveAsync(ch, ++_playRequest, useResolver: true);
            return true;
        }
        MarkLiveBroken(ch, true);
        ShowBanner($"⚠ «{ch.Name}» غير متاح الآن: ربما أوقفت البث أو تغيّر رابطها أو الإنترنت غير مستقر — PageDown للقناة التالية", BannerKind.Warning, seconds: 15, key: "live");
        return true;
    }

    private void ToggleLive()
    {
        var ch = _currentLive!;
        switch (_mp.State)
        {
            case VLCState.Playing: _mp.SetPause(true); break;
            case VLCState.Paused: _mp.SetPause(false); break;
            case VLCState.Opening:
            case VLCState.Buffering: break;
            default:
                _liveRetries = 0;
                _ = StartLiveAsync(ch, ++_playRequest, useResolver: NeedsResolver(ch));
                break;
        }
        UpdatePlayButton();
    }

    private string LiveLabel()
    {
        var ch = _currentLive!;
        string icon = ch.Kind == LiveKind.Radio ? "📻" : "📺";
        return _liveNowPlaying != null ? $"{icon} {ch.Name}   ›   🎵 {_liveNowPlaying}" : $"{icon} {ch.Name}   ›   مباشر";
    }

    // =====================================================================
    //  مؤقت النوم
    // =====================================================================

    /// <summary>لحظة عمل مؤقت النوم: التكرار والانتقال التلقائي لا يبدآن بعدها مباشرة.</summary>
    private long _sleptAtTick = -100_000;
    private bool SleptJustNow => Environment.TickCount64 - _sleptAtTick < 10_000;

    private void SetSleepTimer(int minutes)
    {
        _sleepAtUtc = minutes > 0 ? DateTime.UtcNow.AddMinutes(minutes) : null;
        ShowStatus(minutes > 0 ? $"😴 سيُغلق بعد {minutes} دقيقة" : "أُلغي مؤقت النوم", 5);
    }

    private void SleepTick()
    {
        if (_sleepAtUtc is not { } at || DateTime.UtcNow < at) return;
        // فيديو يُجهَّز أو يُحمَّل الآن: المؤقت ينتظره (حتى دقيقة) ويوقفه أول ما يبدأ، بدل أن يُستهلك بلا إيقاف
        bool loading = _resolvingVideo != null || (_currentMedia != null && _mp.State is VLCState.Opening or VLCState.Buffering);
        if (loading && DateTime.UtcNow - at < TimeSpan.FromSeconds(60)) return;
        _sleepAtUtc = null;
        _sleptAtTick = Environment.TickCount64;
        _playRequest++;            // فيديو إنترنت ما زال يُجهَّز: لا يبدأ بعد النوم
        _resolveCts?.Cancel();
        PausePlayback();
        UpdatePlayButton();
        ShowBanner("😴 أوقف مؤقت النوم التشغيل", BannerKind.Info, seconds: 0);
    }

    /// <summary>«⭐ قنواتك المفضلة ▸» في «التشغيل» (تحت «📻 القنوات»): مفضّلاتك وإيقاف البث.</summary>
    private ToolStripMenuItem BuildLiveMenu()
    {
        var menu = SubMenu("⭐  قنواتك المفضلة");
        menu.DropDownOpening += (_, _) =>
        {
            menu.DropDownItems.Clear();
            var favs = _library.Live.Where(l => l.Favorite).Take(20).ToList();
            if (favs.Count == 0) menu.DropDownItems.Add(new ToolStripMenuItem("لا توجد مفضلة بعد: اضغط ☆ على أي قناة") { Enabled = false });
            if (favs.Count > 0)
            {
                foreach (var f in favs)
                {
                    var it = Item((f.Kind == LiveKind.Radio ? "📻 " : "📺 ") + f.Name, () => PlayLiveFromUser(f));
                    it.Checked = _currentLive == f;
                    menu.DropDownItems.Add(it);
                }
            }
            menu.DropDownItems.Add(new ToolStripSeparator());
            var stop = Item("إيقاف البث", GoHome);
            stop.Enabled = _currentLive != null;
            menu.DropDownItems.Add(stop);
        };
        menu.DropDownItems.Add(new ToolStripMenuItem("…")); // عشان السهم يظهر قبل أول فتح
        return menu;
    }

    /// <summary>«مؤقت النوم ▸» جوه «التشغيل» (بيوقف أي حاجة شغالة: فيديو أو بث).</summary>
    private ToolStripMenuItem BuildSleepMenu()
    {
        var sleep = SubMenu("مؤقت النوم");
        foreach (int m in new[] { 15, 30, 45, 60, 90 })
            sleep.DropDownItems.Add(Item($"بعد {m} دقيقة", () => SetSleepTimer(m)));
        sleep.DropDownItems.Add(new ToolStripSeparator());
        sleep.DropDownItems.Add(Item("إلغاء", () => SetSleepTimer(0)));
        return sleep;
    }
}
