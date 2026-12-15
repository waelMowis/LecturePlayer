using System.Globalization;
using LecturePlayer.Data;
using LecturePlayer.UI;
using LibVLCSharp.Shared;

namespace LecturePlayer;

/// <summary>التشغيل: تشغيل فيديو، التالي/السابق داخل المحاضرة، الاستكمال، السرعة والصوت.</summary>
internal sealed partial class MainForm
{
    private LectureGroup? _currentGroup;
    private VideoItem? _currentVideo;
    private Media? _currentMedia;
    private bool _muted;

    private const int MaxVolume = 200;   // أكتر من 100 = تضخيم
    private float _activeRate = 1f;      // سرعة الفيديو الحالي (سرعة الكورس لو ليه سرعة خاصة)
    private bool _applyingRate;

    // =====================================================================
    //  أحداث VLC (بتيجي من Thread تاني ← لازم نرجع للواجهة بـ BeginInvoke
    //  وممنوع ننده أي دالة من دوال المشغل جوه الحدث نفسه)
    // =====================================================================

    private void WirePlayerEvents()
    {
        _mp.Playing += (_, _) => Ui(() => { if (_currentLive != null) _liveEverPlayed = true; OnPlaying(); AdaptUiTimer(); PauseIfRestoredPlaying(); });
        _mp.Paused += (_, _) => Ui(UpdatePlayButton);
        _mp.Stopped += (_, _) => Ui(UpdatePlayButton);
        // كل حدث يحمل رقم الوسائط التي أصدرته: حدث متأخر من فيديو سابق لا يُطبَّق على الفيديو الحالي
        _mp.EndReached += (_, _) => { int gen = Volatile.Read(ref _mediaGen); Ui(() => { if (gen == _mediaGen) OnEndReached(); }); };
        _mp.EncounteredError += (_, _) => { int gen = Volatile.Read(ref _mediaGen); Ui(() =>
        {
            if (gen != _mediaGen) return;
            DumpVlcLog("error");
            // فيديو من النت: نجرّب رابط جديد بطريقة تانية قبل ما نقول إنه فشل
            if (TryRecoverLive()) return;
            if (TryExplainDriveError()) return;   // من Google Drive: الرسالة مع «نزّله»
            if (!TryRecoverOnlineError()) ShowBanner("هذا الفيديو لا يعمل — قد يكون الملف تالفًا أو ناقصًا", BannerKind.Error, "الفيديو التالي", () => PlayNext(false), seconds: 12);
        }); };
        WireDriveStalls();
        _mp.LengthChanged += (_, e) =>
        {
            long length = e.Length;
            int gen = Volatile.Read(ref _mediaGen);
            Ui(() => { if (gen == _mediaGen) OnLengthChanged(length); });
        };
    }

    private void Ui(Action action)
    {
        if (_closing || IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(action); }
        catch (InvalidOperationException) { } // يشمل ObjectDisposedException (الفورم اتقفل)
    }

    private void OnPlaying()
    {
        _mp.SetRate(_activeRate);
        ApplyLectureVolume();
        _mp.Mute = _muted;
        UpdatePlayButton();
        AttachTranscriptSubtitle();
        PrepareSilence();
        ApplyFxResume();
        ApplyDeferredSeek();
    }

    /// <summary>رقم يتغيّر مع كل وسائط تُحمَّل في المشغّل (أو تُفرَّغ): به تُعرف الأحداث المتأخرة.</summary>
    private int _mediaGen;

    /// <summary>يحمّل وسائط جديدة ويشغّلها، ويتخلّص من السابقة.</summary>
    /// <summary>
    /// إيقاف VLC يتم على خيط في الخلفية، بالترتيب. كان على خيط الواجهة، وإيقاف فيديو على Google Drive
    /// (أو بث) ينتظر حتى يردّ مصدره، فتتجمد النافذة كلها حتى 7 ثوانٍ عند الانتقال لفيديو آخر.
    /// </summary>
    private Task _vlcStop = Task.CompletedTask;
    internal Task VlcStopForTest => _vlcStop;
    /// <summary>للفحص: إيقاف بطيء مصطنع (مثل ملف على Drive لا يرد).</summary>
    internal static int SlowStopForTestMs;

    /// <summary>
    /// VLC يُوقف الوسيط السابق في الخلفية الآن. أثناء ذلك أي سؤال للمشغّل يحتاج «الإدخال» (Time وLength وVideoTrackCount
    /// وSetPause…) ينتظر قفل VLC حتى ينتهي الإيقاف، وإيقاف بث HLS قد يأخذ 8-19 ثانية (روتانا من الدليل)، فكانت النافذة
    /// تتجمد «Not Responding» لأن المراقب الدوري يسأل عن الوقت. الأسئلة الدورية تتخطى المشغّل حتى ينتهي الإيقاف.
    /// (State وIsPlaying لا تحتاج قفل الإدخال.)
    /// </summary>
    internal bool VlcStopping => !_vlcStop.IsCompleted;

    private void StopVlcInBackground()
    {
        if (_vlcStop.IsCompleted && _mp.State is VLCState.NothingSpecial or VLCState.Stopped) return;
        // يسكت فورًا (الإيقاف المؤقت لا ينتظر المصدر)، ثم يُوقف في الخلفية
        try { if (_mp.State == VLCState.Playing) _mp.SetPause(true); } catch { }
        var mp = _mp;
        _vlcStop = _vlcStop.ContinueWith(_ =>
        {
            try
            {
                if (SlowStopForTestMs > 0) Thread.Sleep(SlowStopForTestMs);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                if (mp.State is not (VLCState.NothingSpecial or VLCState.Stopped)) mp.Stop();
                if (sw.ElapsedMilliseconds >= Data.Perf.LogAboveMs) Log.Info($"perf vlc stop (background): {sw.ElapsedMilliseconds} ms");
            }
            catch (Exception ex) { Log.Error("vlc stop", ex); }
        }, TaskScheduler.Default);
    }

    private long _dueFileWarm;
    private Task _fileWarm = Task.CompletedTask;
    internal Task FileWarmForTest => _fileWarm;

    /// <summary>
    /// حفظ المكتبة يفحص وجود كل فيديو وملف (ليحسب المسار النسبي)، وبعد 5 دقائق ينتهي حفظ الفحص في الذاكرة،
    /// فكان الحفظ يفحص 1,700 ملف على Google Drive على خيط الواجهة (ثلث ثانية على الكمبيوتر، وثانية ونصف على اللاب).
    /// الفحص يُجدَّد هنا في الخلفية قبل أن ينتهي.
    /// </summary>
    internal void WarmFileCache()
    {
        if (!HasLibrary || !_fileWarm.IsCompleted) return;
        var paths = new List<string>();
        foreach (var v in _library.AllVideos) if (!v.IsOnline && !string.IsNullOrEmpty(v.LocalPath)) paths.Add(v.LocalPath);
        foreach (var g in _library.AllGroups) foreach (var a in g.Attachments) if (!a.IsLink && !string.IsNullOrEmpty(a.Target)) paths.Add(a.Target);
        foreach (var b in _library.Books) { string l = string.IsNullOrEmpty(b.LocalPath) ? b.Path : b.LocalPath; if (!b.IsOnline && !string.IsNullOrEmpty(l)) paths.Add(l); }
        _fileWarm = Task.Run(() => FileCache.Refresh(paths));
    }

    /// <summary>
    /// خيارات VLC الثابتة لكل تشغيل (المحاضرات، يوتيوب، Drive، البث، المعاينة).
    /// التغبيش الرمادي بعد التقديم والتأخير كان من VLC نفسه:
    /// بعد القفز يفك الإطارات من أقرب إطار كامل حتى الموضع المطلوب، فيتأخر، ولما يتأخر أكثر من 11 إطارًا
    /// يرمي حزمًا كاملة منها إطارات تعتمد عليها التالية («يكسر الصورة حتى إطار كامل جديد» كما في كوده)،
    /// ثم يعرض الإطارات الناقصة كما هي (مربعات رمادية ممسوحة) حتى يأتي إطار كامل بعد ثوانٍ.
    /// --no-avcodec-hurry-up: لا يرمي إطارات يعتمد عليها غيرها (عارض الصورة ما زال يتخطى المتأخر عند العرض فقط).
    /// --no-avcodec-corrupted: إطار ناقص المرجع لا يُعرض، فيبقى آخر إطار سليم ظاهرًا حتى يكتمل الفك.
    /// </summary>
    internal static readonly string[] VlcCoreOptions = { "--no-video-title-show", "--no-avcodec-hurry-up", "--no-avcodec-corrupted" };

    /// <summary>للفحص: آخر وسيط شُغِّل بالفك بالمعالج.</summary>
    internal bool LastMediaSoftwareDecode;

    private void PlayMedia(Media media)
    {
        // الفك بالمعالج (افتراضيًا): الفك بكارت الشاشة كان يشوّه الإطار المتوقف واللقطة على بعض الأجهزة
        LastMediaSoftwareDecode = !_settings.HardwareDecoding;
        if (LastMediaSoftwareDecode) media.AddOption(":avcodec-hw=none");
        var old = _currentMedia;
        _currentMedia = media;
        int gen = Interlocked.Increment(ref _mediaGen);
        bool busy = !_vlcStop.IsCompleted || _mp.State is not (VLCState.NothingSpecial or VLCState.Stopped or VLCState.Ended or VLCState.Error);
        if (!busy)
        {
            _mp.Play(media);
            old?.Dispose();
            return;
        }
        // فيديو شغال أو متوقف: يُوقف في الخلفية، ثم يُشغَّل الجديد على الواجهة (إن لم يُطلب غيره في الأثناء)
        StopVlcInBackground();
        _vlcStop.ContinueWith(_ =>
        {
            try
            {
                BeginInvoke(() =>
                {
                    if (IsDisposed) return;
                    if (gen == Volatile.Read(ref _mediaGen) && ReferenceEquals(_currentMedia, media)) _mp.Play(media);
                    old?.Dispose();
                });
            }
            catch (InvalidOperationException) { }
        }, TaskScheduler.Default);
    }

    private void OnLengthChanged(long length)
    {
        var v = _currentVideo;
        if (v == null || length <= 0 || Math.Abs(v.DurationMs - length) < 1000) return;
        // المدة تُكتب على الفيديو الذي يحمله المشغّل الآن فقط (لا مدة فيديو سابق على الحالي)
        if (_currentMedia == null || UdemyActive || Math.Abs(_mp.Length - length) > 1000) return;
        v.DurationMs = length;
        MarkDirtyFor(v);
        RefreshVideo(v);
        RefreshGroup(_currentGroup);
        UpdateSeekMarkers();
    }

    private void OnEndReached()
    {
        // البث المباشر مالوش آخر: لو «خلص» يبقى الاتصال وقع
        if (_currentLive != null) { TryRecoverLive(); return; }
        // ممكن يكون المستخدم شغّل فيديو تاني قبل ما الحدث يوصل
        if (_mp.State != VLCState.Ended || _currentVideo == null) return;

        var v = _currentVideo;
        if (!v.Watched) LogWatched(v);
        v.SetWatched(true);
        v.LastPositionMs = 0;
        v.Touch();
        MarkDirtyFor(v);
        RefreshVideo(v);
        RefreshGroup(_currentGroup);
        _seekBar.Value = 1;

        if (SleptJustNow) { UpdatePlayButton(); return; }   // مؤقت النوم عمل للتو: لا تكرار ولا انتقال
        if (TryRepeatAfterEnd(v)) return;
        if (_settings.AutoPlayNext) PlayNext(auto: true);
        else UpdatePlayButton();
    }

    // =====================================================================
    //  تشغيل
    // =====================================================================

    /// <param name="startAtMs">null = استكمال من آخر مكان (لو مفعّل)، 0 = من البداية</param>
    private void PlayVideo(LectureGroup g, VideoItem v, long? startAtMs = null)
    {
        _sleptAtTick = -100_000;   // تشغيل جديد بعد مؤقت النوم: حماية «لا تكرار ولا انتقال» تخص ما كان يعمل لحظة النوم فقط (B-214)
        if (v.IsMoodlePage && !string.IsNullOrEmpty(v.FileUrl) && ReaderPane.Available)
        {
            // مورد PDF على Moodle: بيتنزل بحسابك ويتفتح في قارئ الكتب
            OpenCoursePdf(v.FileUrl, v.Title.Replace("📎", "").Trim());
            return;
        }
        if (v.IsBrowserPage) // قبل أي حاجة: اللي شغال يفضل شغال
        {
            // نشاط Moodle مش فيديو (اختبار/استبيان/ملف…)، أو درس منصة أُزيل دعمها: بيتفتح في متصفحك اللي إنت داخل بيه على الموقع
            OpenInBrowser(v.Path);
            ShowStatus("فُتح «" + v.Title + "» في المتصفح — عند إكماله اوسمه «شوهد» (W)" + (v.IsMoodlePage ? " أو حدّث الدورة من المنصة" : ""), 6);
            return;
        }
        if (!IsAvailable(v))
        {
            // مقطع مؤقت حُذف ملفه أو نُقل: لا «مكان جديد» يُحفظ له (ليس من المكتبة)
            if (IsTemp(v)) { ShowStatus("الملف لم يعد موجودًا: " + Path.GetFileName(v.Path), 5); return; }
            if (FetchFromAccount(g, v, startAtMs)) return;   // دورة مرفوعة إلى الحساب: ينزل الفيديو ثم يعمل
            if (OfferSignInForDrive(v)) return;              // مربوط بـ Google Drive: يكفي الدخول بالحساب
            if (Dialogs.Confirm(this, $"الملف غير موجود:\n{v.Path}\n\nهل تريد تحديد مكانه الجديد؟"))
            {
                RelocateMissing(v);
                if (IsAvailable(v)) PlayVideo(g, v, startAtMs);
            }
            return;
        }

        // رجوع إلى فيديو كان يعمل قبل فتح كتاب/سبورة: يكمل من اللقطة نفسها بلا إعادة تحميل
        if (ResumeSuspendedVideo(g, v, startAtMs)) return;
        _videoSuspended = null; // فيديو آخر يأخذ المشغّل

        // فيديو أثناء عرض PowerPoint: العرض يُعلَّق (يختفي ويعود فورًا من الشريحة نفسها) — وإلا يبقى فوق الفيديو
        if (PresentationShown) SuspendPresentation();
        CloseReader(showHome: false); // فيديو بعد كتاب: القارئ يتقفل ومكانك محفوظ
        // تشغيل جديد من المستخدم: محاولات الإنقاذ بتاعة فيديوهات النت تبدأ من الأول
        _onlineRetryFor = null;
        _seekAfterPlayingMs = -1;
        try { StreamProxy.Shared.StopPipes(); } catch { }
        _currentLive = null; // لو كان فيه بث مباشر شغال
        UpdateBookmarkButton();
        HideBanner("live");
        HideBanner("resume");
        _ytPreview?.Close();   // تشغيل في المشغّل الرئيسي: معاينة يوتيوب تُغلق (لا صوتان معًا)
        _liveNowPlaying = null;
        _directTriedFor = null;

        SaveCurrentPosition();
        CommitNotes();
        ClearAbLoop();
        var previousVideo = _currentVideo;
        var previousGroup = _currentGroup;
        _currentGroup = g;
        _currentVideo = v;
        if (v.IsNew) { v.IsNew = false; v.Touch(); MarkDirtyFor(v); }
        _subtitleAttachedFor = null;
        _silenceFor = null;

        // سرعة الكورس (كل كورس بيفتكر سرعته)
        ApplyRateSilently(_library.FindCourseOf(g)?.Rate ?? _settings.Rate);
        // مؤثر الصوت الخاص بالدورة (أو العام): الفيديو الجديد يُفتح بعدها فلا حاجة لإعادة فتح
        ApplyFx(restart: false);
        _fxForm?.RefreshAll();

        long start = startAtMs ?? (
            _settings.ResumePosition && !v.Watched && v.LastPositionMs > 3000 &&
            (v.DurationMs <= 0 || v.LastPositionMs < v.DurationMs - 5000)
                ? v.LastPositionMs
                : 0);

        _welcome.Visible = false; HideIbadaView();
        int request = ++_playRequest;

        string? localFile = v.IsWebLesson ? null : PlayableLocalFile(v); // فيديو نت متنزّل = يتشغل من الجهاز
        if (!v.IsWebLesson) HideUdemyPane(); // من درس منصة لفيديو عادي: نرجّع شاشة VLC
        if (v.IsWebLesson)
        {
            // درس يوديمي: صفحة يوديمي نفسها جوه مساحة الفيديو، و«مسار» بيتحكم فيها
            _resolveCts?.Cancel();
            StopVlcInBackground();
            _ = PlayUdemyAsync(request, v, start);
        }
        else if (localFile == null && PlaysFromDrive(v))
        {
            // محاضرة مربوطة بملفها في Google Drive وليست على هذا الجهاز: تعمل من Drive مباشرة
            StopVlcInBackground();
            _ = PlayFromDriveAsync(request, v, start);
        }
        else if (v.IsOnline && localFile == null)
        {
            // فيديو من النت: نوقف اللي شغال ونجيب رابط التشغيل في الخلفية
            StopVlcInBackground();
            _ = PlayOnlineAsync(request, v, start);
        }
        else
        {
            _resolveCts?.Cancel();
            string[] options = start > 0
                ? new[] { ":start-time=" + (start / 1000.0).ToString("0.###", CultureInfo.InvariantCulture) }
                : Array.Empty<string>();

            PlayMedia(new Media(_libVLC, localFile ?? v.LocalPath, FromType.FromPath, options));

            if (start > 0) ShowStatus($"المتابعة من {TimeFormat.Format(start)}");
        }

        // المقطع المؤقت ليس من المكتبة: «آخر ما كان يعمل» يبقى فيديو المكتبة، ولا يُكتب في ملفها شيء
        if (!IsTemp(v))
        {
            _library.LastGroupId = g.Id;
            _library.LastVideoPath = v.Path;
            MarkDirty();
        }

        long len = v.DurationMs;
        _seekBar.Value = len > 0 ? (double)start / len : 0;
        _timeLabel.Set(start, len);

        RefreshVideo(previousVideo);
        if (previousGroup != g) RefreshGroup(previousGroup);
        RefreshVideo(v);
        RefreshGroup(g);

        if (_groupNodes.TryGetValue(g, out var gn) && !gn.IsExpanded) gn.Expand();
        if (_videoNodes.TryGetValue(v, out var vn))
        {
            _tree.SelectedNode = vn;
            vn.EnsureVisible();
        }

        UpdateNowPlaying();
        UpdateTitle();
        RefreshNotesPane();
    }

    private void PlayNode(TreeNode node, bool fromStart)
    {
        if (node.Tag is not VideoItem v) return;
        var g = _library.FindGroupOf(v);
        if (g != null) PlayVideo(g, v, fromStart ? 0 : null);
    }

    /// <summary>تشغيل محاضرة: من أول فيديو لسه متشافش (أو من الأول لو كلها اتشافت).</summary>
    private void PlayGroup(LectureGroup g)
    {
        var v = g.Videos.FirstOrDefault(x => !x.Watched && IsAvailable(x))
                ?? g.Videos.FirstOrDefault(IsAvailable);
        if (v == null)
        {
            ShowStatus(g.Videos.Count == 0 ? "هذه المحاضرة فارغة — أضف إليها فيديوهات" : "ملفات هذه المحاضرة غير موجودة");
            return;
        }
        PlayVideo(g, v, g.IsCompleted ? 0 : null);
    }

    /// <summary>تشغيل كورس: يكمّل من المحاضرة اللي فيها فيديوهات لسه متشافتش.</summary>
    private void PlayCourse(Course c)
    {
        MaybeShowRecap(c);
        // لو آخر فيديو اتشغل من الكورس ده ولسه مخلصش ← كمّل منه
        var lastGroup = c.Groups.FirstOrDefault(x => x.Id == _library.LastGroupId);
        var lastVideo = lastGroup?.Videos.FirstOrDefault(x =>
            string.Equals(x.Path, _library.LastVideoPath, StringComparison.OrdinalIgnoreCase));
        if (lastGroup != null && lastVideo != null && !lastVideo.Watched && IsAvailable(lastVideo))
        {
            PlayVideo(lastGroup, lastVideo);
            return;
        }

        var g = c.Groups.FirstOrDefault(x => !x.IsCompleted && x.Videos.Any(IsAvailable))
                ?? c.Groups.FirstOrDefault(x => x.Videos.Count > 0);
        if (g == null) { ShowStatus("هذه الدورة فارغة — أضف إليها محاضرات"); return; }
        PlayGroup(g);
    }

    /// <summary>Enter / Space من غير ما يكون في حاجة شغالة.</summary>
    private void PlaySelected()
    {
        switch (_tree.SelectedNode?.Tag)
        {
            case VideoItem:
                PlayNode(_tree.SelectedNode, fromStart: false);
                return;
            case LectureGroup g:
                PlayGroup(g);
                return;
            case Course c:
                PlayCourse(c);
                return;
            case Topic t:
                PlayTopic(t);
                return;
        }

        var lastGroup = _library.AllGroups.FirstOrDefault(x => x.Id == _library.LastGroupId);
        var lastVideo = lastGroup?.Videos.FirstOrDefault(x => string.Equals(x.Path, _library.LastVideoPath, StringComparison.OrdinalIgnoreCase));
        if (lastGroup != null && lastVideo != null) { PlayVideo(lastGroup, lastVideo); return; }

        var first = _library.AllGroups.FirstOrDefault(x => x.Videos.Count > 0);
        if (first != null) PlayGroup(first);
        else ShowBanner("المكتبة فارغة — أضف مجلد فيديوهات، أو اسحبه وأفلته هنا", BannerKind.Info, "📁  أضف مجلدًا", ImportCourseDialog, seconds: 10);
    }

    private void TogglePlay()
    {
        if (_currentLive != null) { ToggleLive(); return; }
        if (_resolvingVideo != null) { ShowStatus("ما زال الفيديو يُجهَّز من الإنترنت…"); return; }
        if (UdemyActive) { UdemyToggle(); return; }
        if (_currentVideo == null || _currentMedia == null) { PlaySelected(); return; }

        switch (_mp.State)
        {
            case VLCState.Playing:
                _mp.SetPause(true);
                break;
            case VLCState.Paused:
                _mp.SetPause(false);
                break;
            case VLCState.Opening:
            case VLCState.Buffering:
                break;
            default: // Stopped / Ended / Error
                var g = _currentGroup ?? _library.FindGroupOf(_currentVideo);
                if (g != null) PlayVideo(g, _currentVideo, _mp.State == VLCState.Ended ? 0 : null);
                break;
        }
        UpdatePlayButton();
    }

    private void StopPlayback() => StopPlaybackCore(clearCurrent: false);

    /// <summary>فيديو متوقف مؤقتًا لأنك فتحت كتابًا أو سبورة أو عرضًا فوقه: يبقى محمّلًا، والرجوع إليه فوري من اللقطة نفسها.</summary>
    private sealed record SuspendedVideo(LectureGroup Group, VideoItem Video, bool WasPlaying);
    private SuspendedVideo? _videoSuspended;

    /// <summary>
    /// كتاب/سبورة/عرض يُفتح والفيديو يعمل: الفيديو يتوقف مؤقتًا (لا يُغلق) ويُحفظ مكانه، فإذا رجعت إليه
    /// (تبويبه، أو الشجرة، أو Ctrl+رقم) يكمل فورًا من اللقطة نفسها — بلا إعادة تحميل ولا بحث في الملف
    /// (إعادة الفتح من منتصف تسجيلات الشاشة كانت تُظهر صورة مشوّهة حتى أول إطار كامل).
    /// </summary>
    private void LeaveVideoForPage()
    {
        if (RadioLive) return;   // الراديو يكمل في الخلفية تحت الكتاب أو السبورة أو العرض (زره في شريط التبويبات)
        var v = _currentVideo;
        var g = _currentGroup;
        // المقطع المؤقت لا تبويب له يعود منه: يُغلق بدل أن يبقى معلّقًا في المشغّل
        if (v != null && g != null && _currentLive == null && !v.IsWebLesson && !UdemyActive && _currentMedia != null && !IsTemp(v)
            && _mp.State is VLCState.Playing or VLCState.Paused)
        {
            bool wasPlaying = _mp.State == VLCState.Playing;
            SaveCurrentPosition();
            if (wasPlaying) _mp.SetPause(true);
            ClearAbLoop();
            _videoSuspended = new SuspendedVideo(g, v, wasPlaying);
            _currentVideo = null;
            _currentGroup = null;
            _seekBar.Value = 0;
            _timeLabel.Reset();
            RefreshVideo(v);
            RefreshGroup(g);
            _nowPlayingLabel.Text = "";
            RefreshNotesPane();
            UpdatePlayButton();
            UpdateTitle();
            return;
        }
        StopPlaybackCore(clearCurrent: true);
    }

    /// <summary>الرجوع إلى الفيديو المتوقف مؤقتًا: من اللقطة نفسها (ويكمل التشغيل إن كان يعمل).</summary>
    private bool ResumeSuspendedVideo(LectureGroup g, VideoItem v, long? startAtMs)
    {
        if (_videoSuspended is not { } s || s.Video != v || _currentMedia == null || _mp.State is not (VLCState.Paused or VLCState.Playing)) return false;
        _videoSuspended = null;
        if (PresentationShown) SuspendPresentation();
        CloseReader(showHome: false);
        HideUdemyPane();
        _welcome.Visible = false; HideIbadaView();
        _videoView.Visible = true;
        _currentGroup = g;
        _currentVideo = v;
        if (startAtMs is long ms && Math.Abs(ms - _mp.Time) > 2000) _mp.Time = ms;
        if (s.WasPlaying) _mp.SetPause(false);
        _library.LastGroupId = g.Id;
        _library.LastVideoPath = v.Path;
        MarkDirty();
        long len = _mp.Length > 0 ? _mp.Length : v.DurationMs, t = Math.Max(0, _mp.Time);
        _seekBar.Value = len > 0 ? (double)t / len : 0;
        _timeLabel.Set(t, len);
        RefreshVideo(v);
        RefreshGroup(g);
        if (_videoNodes.TryGetValue(v, out var vn)) { _tree.SelectedNode = vn; vn.EnsureVisible(); }
        UpdateNowPlaying();
        UpdateTitle();
        RefreshNotesPane();
        UpdatePlayButton();
        ShowStatus(s.WasPlaying ? "▶ يكمل الفيديو من حيث توقف" : "الفيديو متوقف عند " + TimeFormat.Format(t), 3);
        return true;
    }

    /// <summary>الفيديو المتوقف مؤقتًا لم يعد مطلوبًا (أُغلق تبويبه مثلًا): يُفرَّغ المشغّل.</summary>
    private void DropSuspendedVideo()
    {
        if (_videoSuspended == null) return;
        _videoSuspended = null;
        if (_currentVideo != null) return;
        StopVlcInBackground();
        var m = _currentMedia;   // يُتخلّص منه بعد أن يتوقف المشغّل فعلًا (الإيقاف في الخلفية)
        _currentMedia = null;
        if (m != null) _vlcStop = _vlcStop.ContinueWith(_ => { try { m.Dispose(); } catch { } }, TaskScheduler.Default);
        Interlocked.Increment(ref _mediaGen);
    }

    private void StopPlaybackCore(bool clearCurrent)
    {
        _videoSuspended = null;
        if (PresentationShown) SuspendPresentation();   // بيستخبى بس — الرجوع له فوري ومن نفس الشريحة
        if (clearCurrent) CloseReader(showHome: false);
        SaveCurrentPosition();
        _playRequest++;            // يلغي أي فيديو نت لسه بيتجهّز
        HideUdemyPane();
        _resolveCts?.Cancel();
        StopVlcInBackground();

        _seekBar.Value = 0;
        _timeLabel.Reset();
        ClearAbLoop();

        if (clearCurrent)
        {
            _currentLive = null;
            UpdateBookmarkButton();
            _liveNowPlaying = null;
            var previousVideo = _currentVideo;
            var previousGroup = _currentGroup;
            _currentVideo = null;
            _currentGroup = null;
            var m = _currentMedia;   // بعد أن يتوقف المشغّل فعلًا (الإيقاف في الخلفية)
            _currentMedia = null;
            if (m != null) _vlcStop = _vlcStop.ContinueWith(_ => { try { m.Dispose(); } catch { } }, TaskScheduler.Default);
            Interlocked.Increment(ref _mediaGen);
            RefreshVideo(previousVideo);
            RefreshGroup(previousGroup);
            _nowPlayingLabel.Text = "";
            _welcome.Visible = true;
            RefreshNotesPane();
            RefreshHome();
        }

        UpdatePlayButton();
        UpdateTitle();
    }

    private void SaveCurrentPosition()
    {
        var v = _currentVideo;
        if (UdemyActive) { SaveUdemyPosition(); return; }
        if (v == null || _currentMedia == null) return;
        if (_mp.State is not (VLCState.Playing or VLCState.Paused)) return;

        long t = _mp.Time;
        if (t <= 0) return;
        if (KeepsPipeResume(v, t)) return;   // «الطريقة المضمونة» بدأت من الصفر: لا نكتب فوق موضع المتابعة قبل تجاوزه
        if (Math.Abs(v.LastPositionMs - t) > 1000) v.Touch();
        v.LastPositionMs = t;
        // قاعدة 92% نفسها عند الإيقاف والتبديل والإغلاق (لا عند الدقّة الدورية فقط)
        long whole = _mp.Length;
        if (!v.Watched && whole > 0 && t >= whole * 0.92) { v.SetWatched(true); v.Touch(); LogWatched(v); RefreshGroup(_currentGroup); }
        MarkDirtyFor(v);   // موضع المقطع المؤقت يبقى في الذاكرة (يكمل منه إن فُتح ثانية قبل إغلاق البرنامج) ولا يُكتب
        RefreshVideo(v);
    }

    // =====================================================================
    //  التالي / السابق (جوه المحاضرة)
    // =====================================================================

    private void PlayNext(bool auto)
    {
        // أثناء البث: ⏭ وPageDown = القناة التالية
        if (_currentLive != null && _currentVideo == null) { if (!auto) StepLive(1); return; }
        if (_currentVideo == null || _currentGroup == null)
        {
            if (!auto) PlaySelected();
            return;
        }

        var g = _currentGroup;
        int i = g.Videos.IndexOf(_currentVideo);
        var nextInGroup = g.Videos.Skip(i + 1).FirstOrDefault(IsAvailable);
        if (nextInGroup != null)
        {
            PlayVideo(g, nextInGroup);
            return;
        }

        // قائمة التشغيل المؤقت تنتهي عند آخر ملف فيها (لا دورة لها ولا محاضرة تالية)
        if (ReferenceEquals(g, _tempGroup))
        {
            if (!auto) ShowStatus("هذا آخر ملف في قائمة التشغيل المؤقت");
            UpdatePlayButton();
            return;
        }

        // خلصت المحاضرة ← المحاضرة اللي بعدها في نفس الكورس (مش بنعدّي لكورس تاني)
        var course = _library.FindCourseOf(g);
        var courseGroups = course?.Groups ?? new List<LectureGroup> { g };
        int gi = courseGroups.IndexOf(g);
        var nextGroup = courseGroups.Skip(gi + 1).FirstOrDefault(x => x.Videos.Any(IsAvailable));

        if (nextGroup != null && (!auto || _settings.ContinueToNextGroup))
        {
            nextGroup.Expanded = true;
            PlayVideo(nextGroup, nextGroup.Videos.First(IsAvailable));
            ShowStatus($"المحاضرة التالية: {nextGroup.Name}", 5);
            return;
        }

        if (auto)
        {
            ShowStatus(nextGroup != null
                ? $"أكملت «{g.Name}» ✓  —  PageDown لبدء «{nextGroup.Name}»"
                : $"أكملت «{g.Name}» ✓  —  هذه آخر محاضرة في دورة «{course?.Name}» 🎉", 15);
            UpdatePlayButton();
        }
        else
        {
            ShowStatus($"هذا آخر فيديو في دورة «{course?.Name}»");
        }
    }

    private void PlayPrevious()
    {
        if (_currentLive != null && _currentVideo == null) { StepLive(-1); return; }   // ⏮ وPageUp = القناة السابقة
        if (_currentVideo == null || _currentGroup == null) { PlaySelected(); return; }

        // لو عدّى أكتر من 5 ثواني ← يرجع لأول الفيديو (زي أي مشغل)
        if (_mp.State is (VLCState.Playing or VLCState.Paused) && _mp.Time > 5000)
        {
            _mp.Time = 0;
            return;
        }

        var g = _currentGroup;
        int i = g.Videos.IndexOf(_currentVideo);
        if (i > 0)
        {
            PlayVideo(g, g.Videos[i - 1], 0);
            return;
        }

        var courseGroups = _library.FindCourseOf(g)?.Groups ?? new List<LectureGroup> { g };
        int gi = courseGroups.IndexOf(g);
        var previousGroup = courseGroups.Take(Math.Max(gi, 0)).LastOrDefault(x => x.Videos.Count > 0);
        if (previousGroup != null) PlayVideo(previousGroup, previousGroup.Videos[^1], 0);
        else ShowStatus(ReferenceEquals(g, _tempGroup) ? "هذا أول ملف في قائمة التشغيل المؤقت" : "هذا أول فيديو في الدورة");
    }

    // =====================================================================
    //  التقديم والصوت والسرعة
    // =====================================================================

    private bool IsActive => _currentMedia != null && _mp.State is (VLCState.Playing or VLCState.Paused);

    private long CurrentLength()
    {
        long len = IsActive ? _mp.Length : 0;
        return len > 0 ? len : _currentVideo?.DurationMs ?? 0;
    }

    private void SeekBy(long deltaMs)
    {
        if (UdemyActive)
        {
            _udemyPane!.SeekBy(deltaMs);
            ShowStatus((deltaMs > 0 ? "⏩ +" : "⏪ −") + (Math.Abs(deltaMs) / 1000) + " ثانية", 1);
            return;
        }
        if (!IsActive || !_mp.IsSeekable) return;
        long len = _mp.Length;
        long t = SeekTarget(_mp.Time, deltaMs, len);
        NoteSeek(_mp.Time, t);
        _mp.Time = t;
        if (len > 0) _seekBar.Value = (double)t / len;
        ShowStatus((deltaMs > 0 ? "⏩ +" : "⏪ −") + (Math.Abs(deltaMs) / 1000) + " ثانية", 1);
    }

    /// <summary>موضع التقديم أو الترجيع: داخل المدة دائمًا، ولا يكون سالبًا حتى في مقطع أقصر من نصف ثانية (B-207).</summary>
    internal static long SeekTarget(long timeMs, long deltaMs, long lengthMs)
    {
        long t = Math.Max(0, timeMs + deltaMs);
        if (lengthMs > 0) t = Math.Max(0, Math.Min(t, lengthMs - 500));
        return t;
    }

    private void SeekToFraction(double fraction)
    {
        if (UdemyActive)
        {
            long d = _udemyPane!.State?.DurationMs ?? 0;
            if (d <= 0) d = _currentVideo?.DurationMs ?? 0;
            if (d > 0) _udemyPane.SeekTo((long)(fraction * d));
            return;
        }
        if (IsActive && _mp.Length > 0)
        {
            long target = (long)(fraction * _mp.Length);
            NoteSeek(_mp.Time, target);
            _mp.Time = target;
            return;
        }

        // المشغل واقف ← نشغّل الفيديو الحالي من المكان ده
        if (_currentVideo != null)
        {
            var g = _currentGroup ?? _library.FindGroupOf(_currentVideo);
            long dur = _currentVideo.DurationMs;
            if (g != null) PlayVideo(g, _currentVideo, dur > 0 ? (long)(fraction * dur) : 0);
        }
    }

    private void SetVolume(int volume)
    {
        volume = Math.Clamp(volume, 0, MaxVolume);
        _settings.Volume = volume;
        ApplyLectureVolume();
        if (_muted && volume > 0) { _muted = false; _mp.Mute = false; _udemyPane?.SetMuted(false); }
        _udemyPane?.SetVolume(volume);
        if (!_volumeBar.IsDragging) _volumeBar.Value = volume / (double)MaxVolume;
        _volumeBar.FillColor = volume > 100 ? Theme.Folder : Theme.Accent; // لون مختلف للتضخيم
        UpdateMuteButton();
        ShowStatus(volume > 100 ? $"الصوت {volume}% (تضخيم)" : $"الصوت {volume}%", 1.5);
    }

    private void ToggleMute()
    {
        _muted = !_muted;
        _mp.Mute = _muted;
        _udemyPane?.SetMuted(_muted);
        UpdateMuteButton();
        ShowStatus(_muted ? "الصوت مكتوم" : $"الصوت {_settings.Volume}%", 1.5);
    }

    private void UpdateMuteButton()
    {
        string s = _muted || _settings.Volume == 0 ? Glyphs.Mute : Glyphs.Volume;
        if (_btnMute.Text != s) _btnMute.Text = s;
    }

    /// <summary>
    /// تغيير السرعة من المستخدم: لو فيه كورس شغال بتتحفظ للكورس ده بس،
    /// ولو مفيش بتبقى السرعة العامة.
    /// </summary>
    private void SetRate(float rate)
    {
        if (_applyingRate) return;
        _activeRate = rate;
        _mp.SetRate(rate);
        if (UdemyActive) _udemyPane!.SetRate(rate);

        var course = _currentGroup != null ? _library.FindCourseOf(_currentGroup) : null;
        if (course != null)
        {
            float? newRate = Math.Abs(rate - 1f) < 0.01f ? null : rate;
            // تُختم بيانات الدورة: بلا ختم لا تصل السرعة الجديدة إلى الجهاز الآخر (الدمج يأخذ الأحدث ختمًا)
            if (course.Rate != newRate) { course.Rate = newRate; course.TouchInfo(); }
            MarkDirty();
        }
        else _settings.Rate = rate;

        SelectRateInCombo(rate);
        ShowStatus(course != null ? $"السرعة {RateText(rate)} (لدورة «{course.Name}»)" : $"السرعة {RateText(rate)}", 2);
    }

    /// <summary>تحديد السرعة من غير ما تتسجل كاختيار جديد (وقت فتح فيديو).</summary>
    private void ApplyRateSilently(float rate)
    {
        _activeRate = rate;
        SelectRateInCombo(rate);
    }

    private void SelectRateInCombo(float rate)
    {
        int index = Array.FindIndex(Rates, r => Math.Abs(r - rate) < 0.01f);
        if (index < 0 || _speedCombo.SelectedIndex == index) return;
        _applyingRate = true;
        try { _speedCombo.SelectedIndex = index; }
        finally { _applyingRate = false; }
    }

    private void ChangeRate(int step)
    {
        int index = Array.FindIndex(Rates, r => Math.Abs(r - _activeRate) < 0.01f);
        if (index < 0) index = Array.IndexOf(Rates, 1f);
        SetRate(Rates[Math.Clamp(index + step, 0, Rates.Length - 1)]);
    }

    private void UpdatePlayButton()
    {
        string s = PlayingNow ? Glyphs.Pause : Glyphs.Play;
        if (_btnPlay.Text != s) _btnPlay.Text = s;
    }

    // =====================================================================
    //  التايمر (4 مرات في الثانية)
    // =====================================================================

    private void OnUiTick()
    {
        _tick++;
        _uiTicksWindow++;
        UpdateRadioVisual();
        if (Due(ref _dueWaitingLibrary, 2000)) CheckWaitingLibrary();
        var v = _currentVideo;

        if (v != null && UdemyActive) UdemyTick(v);
        else if (v != null && IsActive && !VlcStopping)
        {
            long len = _mp.Length, t = _mp.Time;
            if (len > 0 && t >= 0)
            {
                CheckAbLoop(t);
                if (!_seekBar.IsDragging)
                {
                    _seekBar.Value = (double)t / len;
                    _timeLabel.Set(t, len); // بيترسم بس لما الثانية تتغير
                }

                // كل 5 ثواني: نحفظ مكانك، ولو عدّيت 92% من الفيديو يتعلّم إنه اتشاف
                if (_mp.State == VLCState.Playing && Due(ref _duePosition, 5000) && !KeepsPipeResume(v, t))
                {
                    v.LastPositionMs = t;
                    v.Touch();
                    if (!v.Watched && t >= len * 0.92)
                    {
                        v.SetWatched(true);
                        LogWatched(v);
                        RefreshGroup(_currentGroup);
                    }
                    if (!IsTemp(v)) MarkPositionDirty();
                    RefreshVideo(v);
                }
            }
        }

        UpdatePlayButton();
        TrackTick();
        IbadaTick();
        CalendarTick();

        // شباك الصورة دايمًا جوه مساحة الفيديو (مالوش لازمة والشباك متصغّر). ولا يُشترط أن يكون البرنامج في المقدمة:
        // الفتح بـ «فتح بواسطة» قد يُبقي المستكشف في المقدمة، فكانت صورة الفيديو تبقى خارج مكانها فوق المكتبة
        if (Visible && WindowState != FormWindowState.Minimized && Due(ref _dueHeal, 1000)) HealVideoFit();
        UpdateTempWhere();
        if (Due(ref _dueResources, 10_000)) SampleResources(); // استهلاك المعالج والذاكرة (بيتسجل كل 5 دقايق)
        // الفولدرات المربوطة: أول 3 ثواني وبعدين كل دقيقتين (على البطارية كل 10 دقايق: كل مزامنة بتصحّي الديسك/Google Drive)
        if (Due(ref _dueFolderSync, OnBattery ? 600_000 : 120_000)) _ = SyncLinkedFoldersAsync();
        InkTick();
        AnnotatedTick();
        PresentationTick();
        // نسخة احتياطية كل 6 ساعات والبرنامج مفتوح أيضًا (لا عند فتح المكتبة فقط) — من الملف المحفوظ
        // وجود ملفات المكتبة يُفحص في الخلفية قبل أن ينتهي حفظه في الذاكرة (5 دقائق)، فلا يفحصه الحفظ أو بناء الشجرة على الواجهة
        if (Due(ref _dueFileWarm, 120_000)) WarmFileCache();
        RefreshTopBar();
        if (Due(ref _dueBackup, 30 * 60_000) && HasLibrary && !_dirty && _library.LessonOf == null) Storage.BackupIfDue(_libraryPath);
        if (_dirty && Due(ref _dueSave, 10_000)) SaveLibrary(); // حفظ تلقائي كل 10 ثواني لو في تغيير
        else if (_positionDirty && Due(ref _duePositionSave, 60_000)) SaveLibrary(); // مكان التشغيل بس: كل دقيقة
        else if (Due(ref _dueMerge, OnBattery ? 120_000 : 30_000)) MergeExternalChanges(); // هل جهاز تاني عدّل القائمة؟ (وبتتشيك كمان أول ما ترجع للبرنامج)

        if (_statusMessage.Text.Length > 0 && DateTime.Now > _statusMessageUntil) _statusMessage.Text = "";
        ExpireToast();

        if (_fullscreen) UpdateFullscreenChrome();
        if (_activityHome.Active != _welcome.Visible) _activityHome.Active = _welcome.Visible; // الأيقونة منورة وإنت في الرئيسية
        AdaptUiTimer();
    }

    // =====================================================================
    //  توفير البطارية: التايمر بيصحّي المعالج على قد الحاجة
    // =====================================================================

    // مواعيد الشغل الدوري (بالوقت مش بعدد الدقات، عشان تفضل صح أيًا كانت سرعة التايمر)
    private long _dueWaitingLibrary, _duePosition, _dueHeal, _dueSave, _duePositionSave, _dueMerge, _dueStudyStatus, _dueSecond, _dueMinute;
    private long _dueBackup = Environment.TickCount64 + 30 * 60_000;
    private long _dueResources = Environment.TickCount64 + 1750;   // أول عينة بعد ~ثانيتين
    private long _dueFolderSync = Environment.TickCount64 + 3000;  // أول مزامنة بعد 3 ثواني
    private int _uiTicksWindow;

    /// <summary>true لو الميعاد جه (وبيحدد الميعاد الجاي).</summary>
    private static bool Due(ref long due, int periodMs)
    {
        long now = Environment.TickCount64;
        if (now < due) return false;
        due = now + periodMs;
        return true;
    }

    internal const int UiFastMs = 250, UiIdleMs = 1000, UiBackgroundMs = 2000;

    /// <summary>
    /// السرعة اللي الواجهة محتاجاها دلوقتي:
    /// 250ms لما فيه حاجة بتتحرك قدامك (فيديو شغال والشباك ظاهر، ملء الشاشة، سحب شريط الوقت، تقطيع A-B، تخطي الصمت)،
    /// ثانية لما البرنامج واقف أو شغال صوت والشباك متصغّر (حفظ المكان ومؤقت النوم والبومودورو كفاية عليهم ثانية)،
    /// وثانيتين لما مفيش تشغيل والشباك متصغّر.
    /// كل صحيان للمعالج بيمنعه ينزل لحالة التوفير العميقة، فده أكبر فرق في البطارية والبرنامج واقف.
    /// </summary>
    internal int DesiredUiInterval()
    {
        bool minimized = WindowState == FormWindowState.Minimized || !Visible;
        bool playing = PlayingNow;
        if (playing && !minimized) return UiFastMs;
        if (_fullscreen || _seekBar.IsDragging || (_loopA >= 0 && _loopB > _loopA)) return UiFastMs;
        if (playing && _silence != null) return UiFastMs;   // تخطي الصمت محتاج دقة
        if (playing || _currentLive != null) return UiIdleMs;
        return minimized ? UiBackgroundMs : UiIdleMs;
    }

    private bool _onBattery;
    private long _duePower;

    /// <summary>الجهاز شغال على البطارية (بيتقرا كل 30 ثانية).</summary>
    internal bool OnBattery
    {
        get
        {
            if (Due(ref _duePower, 30_000))
            {
                try { _onBattery = SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline; }
                catch { _onBattery = false; }
            }
            return _onBattery;
        }
    }

    private void AdaptUiTimer()
    {
        if (_closing || IsDisposed || _mp == null || _seekBar == null) return; // أثناء البناء أو القفل
        int want = DesiredUiInterval();
        if (_uiTimer.Interval != want) _uiTimer.Interval = want;
    }
}
