using System.Diagnostics;
using System.Globalization;
using LecturePlayer.Data;
using LecturePlayer.UI;
using LibVLCSharp.Shared;

namespace LecturePlayer;

/// <summary>
/// فيديوهات من النت (يوتيوب وغيره) عن طريق yt-dlp:
/// إضافة رابط فيديو أو قائمة تشغيل، وتشغيلها جوه المشغل زي أي فيديو.
/// </summary>
internal sealed partial class MainForm
{
    private static readonly (int Height, string Label)[] OnlineQualities =
    {
        (480, "480p (إنترنت ضعيف)"), (720, "720p"), (1080, "1080p"), (0, "أعلى جودة متاحة")
    };

    private bool _importingUrls;
    private bool _downloadingTools;
    private int _playRequest;
    private CancellationTokenSource? _resolveCts;
    private VideoItem? _resolvingVideo;

    /// <summary>يعمل على هذا الجهاز: من النت، أو ملفه موجود، أو مربوط بملفه في Google Drive وفيه حساب.</summary>
    private bool IsAvailable(VideoItem v) => v.IsOnline || FileCache.Exists(v.LocalPath) || DriveOfflineFile(v) != null || PlaysFromDrive(v);

    // =====================================================================
    //  المنيو
    // =====================================================================

    private ToolStripMenuItem BuildOnlineMenu()
    {
        var quality = SubMenu("جودة فيديوهات الإنترنت");
        foreach (var (height, label) in OnlineQualities)
        {
            int h = height;
            var item = Item(label, () => SetOnlineQuality(h));
            quality.DropDownItems.Add(item);
        }
        quality.DropDownOpening += (_, _) =>
        {
            for (int i = 0; i < OnlineQualities.Length; i++)
                ((ToolStripMenuItem)quality.DropDownItems[i]).Checked = OnlineQualities[i].Height == _settings.OnlineMaxHeight;
        };

        var whole = Item("إن كان الرابط فيه فيديو وقائمة تشغيل: اجلب القائمة كلها", () => { });
        whole.Click += (_, _) => { _settings.WholePlaylist = !_settings.WholePlaylist; whole.Checked = _settings.WholePlaylist; };
        whole.Checked = _settings.WholePlaylist;

        var platforms = SubMenu("🎓  دوراتي على المنصات",
            Item("يوديمي — استيراد بحسابك…", () => UdemyImport()),
            Item("مهارة تك أو أي موقع Moodle…", () => MoodleImport()),
            Item("منصة الإبداع (كلاسيرا)…", () => ClasseraImport()),
            new ToolStripSeparator(),
            Item("الخروج من حساب يوديمي", UdemySignOut),
            Item("إزالة دخول Moodle المحفوظ", MoodleSignOut));
        return SubMenu("إنترنت",
            Item("🔎  بحث في يوتيوب…", () => ShowYtSearch(), Keys.Control | Keys.Shift | Keys.Y),
            Item("إضافة رابط فيديو أو قائمة تشغيل…", () => AddUrlsDialog(null), Keys.Control | Keys.U),
            Item("لصق رابط من الحافظة", PasteUrls, display: "Ctrl+V"),
            new ToolStripSeparator(),
            platforms,
            new ToolStripSeparator(),
            Item("⬇  تنزيل من يوتيوب (فيديو MP4 أو صوت MP3)…", () => OpenDownloadDialog(null), Keys.Control | Keys.D),
            Item("التنزيلات…", ShowDownloadsPanel),
            new ToolStripSeparator(),
            BuildLiveMenu(),
            new ToolStripSeparator(),
            quality,
            whole,
            SubMenu("أدوات يوتيوب والفيديو",
                Item("تحديث أداة يوتيوب (إن توقف يوتيوب عن العمل)", () => _ = UpdateYtDlpAsync()),
                Item("تنزيل أدوات يوتيوب…", () => _ = DownloadToolsAsync(askFirst: true, includeDeno: true)),
                Item("تنزيل أداة الفيديو (للمعاينة والتنزيل وتحويل الكلام إلى نص)…", () => _ = EnsureFfmpegAsync("معاينة الشريط وتنزيل يوتيوب وتحويل الكلام إلى نص")),
                new ToolStripSeparator(),
                Item("فتح مجلد الأدوات", () =>
                {
                    Directory.CreateDirectory(YtDlp.ToolsDir);
                    try { Process.Start("explorer.exe", $"\"{YtDlp.ToolsDir}\"")?.Dispose(); } catch { }
                })));
    }

    private void SetOnlineQuality(int height)
    {
        _settings.OnlineMaxHeight = height;
        string label = OnlineQualities.First(q => q.Height == height).Label;
        ShowStatus($"جودة فيديوهات الإنترنت: {label} (تُطبَّق من الفيديو القادم)", 4);
    }

    // =====================================================================
    //  الأدوات (yt-dlp + Deno)
    // =====================================================================

    /// <summary>بيتأكد إن yt-dlp موجود، ولو مش موجود يعرض تنزيله.</summary>
    private async Task<bool> EnsureYtDlpAsync()
    {
        if (YtDlp.FindYtDlp() != null) return true;
        return await DownloadToolsAsync(askFirst: true, includeDeno: YtDlp.FindDeno() == null);
    }

    private async Task<bool> DownloadToolsAsync(bool askFirst, bool includeDeno)
    {
        if (_downloadingTools) { ShowStatus("التنزيل يعمل بالفعل…"); return false; }

        if (askFirst && !Dialogs.Confirm(this,
                "تشغيل فيديوهات يوتيوب يحتاج إلى أدوات مجانية تُنزَّل مرة واحدة:\n\n" +
                "• أداة يوتيوب  (نحو 18 ميجابايت) ← تجلب الفيديو من يوتيوب\n" +
                (includeDeno ? "• أداة مساعدة  (نحو 40 ميجابايت) ← أصبح يوتيوب يحتاج إليها ليعمل التشغيل بشكل صحيح\n" : "") +
                "\nستُنزَّل من مصدرها الرسمي. هل أنزّلها الآن؟",
                "أدوات اليوتيوب"))
            return false;

        _downloadingTools = true;
        UseWaitCursor = true;
        try
        {
            var progress = new Progress<string>(m => ShowStatus(m, 30));
            await YtDlp.DownloadToolsAsync(includeDeno, progress, CancellationToken.None);
            HideBanner("tools");
            ShowStatus("أدوات اليوتيوب جاهزة ✓", 5);
            return true;
        }
        catch (Exception ex)
        {
            Dialogs.Error(this, "تعذّر تنزيل الأدوات:\n" + ex.Message +
                                "\n\nيمكنك تنزيلها يدويًا ووضعها في:\n" + YtDlp.ToolsDir +
                                "\n\n" + YtDlp.YtDlpDownloadUrl + "\n" + YtDlp.DenoDownloadUrl);
            return YtDlp.FindYtDlp() != null;
        }
        finally
        {
            _downloadingTools = false;
            UseWaitCursor = false;
        }
    }

    private async Task UpdateYtDlpAsync()
    {
        if (YtDlp.FindYtDlp() == null) { await EnsureYtDlpAsync(); return; }
        ShowStatus("جارٍ تحديث أداة يوتيوب…", 60);
        UseWaitCursor = true;
        try
        {
            string result = await YtDlp.UpdateAsync(CancellationToken.None);
            if (YtDlp.FindDeno() == null &&
                Dialogs.Confirm(this, result + "\n\nالأداة المساعدة غير موجودة، وبدونها قد لا يعمل يوتيوب جيدًا. هل أنزّلها؟"))
            {
                await DownloadToolsAsync(askFirst: false, includeDeno: true);
                return;
            }
            Dialogs.Info(this, result, "تحديث أداة يوتيوب");
        }
        catch (Exception ex) { Dialogs.Error(this, ex.Message); }
        finally
        {
            UseWaitCursor = false;
            ShowStatus("");
        }
    }

    // =====================================================================
    //  إضافة روابط
    // =====================================================================

    /// <param name="target">فين يتحط (موضوع/مصدر/كورس/محاضرة). null = المحدد في الشجرة.</param>
    private void AddUrlsDialog(string? prefill, object? target = null)
    {
        if (!EnsureOwnLibrary()) return;
        target ??= _tree.SelectedNode?.Tag;
        if (prefill == null)
        {
            try
            {
                if (Clipboard.ContainsText() && MediaFiles.ExtractUrls(Clipboard.GetText()).Count > 0)
                    prefill = Clipboard.GetText();
            }
            catch { /* الحافظة مشغولة */ }
        }

        // المكان اللي الكورس الجديد هيتعمل فيه، والكورسات اللي فيه عشان تختار منها
        var lecture = target switch { LectureGroup g => g, VideoItem v => _library.FindGroupOf(v), _ => null };
        var selCourse = target switch { Course c => c, LectureGroup g => _library.FindCourseOf(g), VideoItem v => _library.FindCourseOf(v), _ => null };
        var place = target as Place ?? (selCourse != null ? _library.PlaceOf(selCourse) : null);
        var topic = target as Topic ?? (place != null ? _library.TopicOf(place) : selCourse != null ? _library.TopicOf(selCourse) : null);
        var courses = (place != null ? _library.CoursesInPlace(place) : _library.DirectCoursesOf(topic)).ToList();
        string where = place != null ? $"«{place.Name}»" : topic != null ? $"«{topic.Name}»" : "المكتبة";

        var result = UrlForm.Show(this, prefill ?? "", where, courses, selCourse, lecture);
        if (result == null) return;
        // كورس اتختار من القايمة ← جواه. كورس جديد ← في نفس المكان (الموضوع/المصدر) باسمه
        object? dest = lecture != null ? lecture : result.Course != null ? result.Course : (object?)place ?? topic;
        _ = AddUrlsAsync(result.Urls, dest, result.PlayFirst, result.NewCourseName);
    }

    /// <summary>وصف مكان الإضافة اللي بيظهر في شاشة الروابط.</summary>
    private string UrlTargetText(object? target) => target switch
    {
        LectureGroup g => $"محاضرة «{g.Name}»",
        VideoItem v when _library.FindGroupOf(v) is { } g => $"محاضرة «{g.Name}»",
        Course c => $"دورة «{c.Name}»",
        Place p => $"دورة جديدة داخل «{p.Name}»",
        Topic t => $"دورة جديدة داخل «{t.Name}»",
        _ => "دورة جديدة"
    };

    private void PasteUrls()
    {
        List<string> urls;
        try { urls = Clipboard.ContainsText() ? MediaFiles.ExtractUrls(Clipboard.GetText()) : new List<string>(); }
        catch { urls = new List<string>(); }

        if (urls.Count == 0) { AddUrlsDialog(null); return; }
        if (!EnsureOwnLibrary()) return;
        _ = AddUrlsAsync(urls, _tree.SelectedNode?.Tag, playFirst: false);
    }

    /// <summary>
    /// قائمة تشغيل ← محاضرة جديدة باسمها في الكورس المحدد.
    /// فيديو لوحده ← المحاضرة المحددة (أو محاضرة «فيديوهات من النت»).
    /// </summary>
    /// <param name="newCourseName">اسم كورس جديد تتحط فيه كل الروابط (null = تلقائي).</param>
    private async Task AddUrlsAsync(IReadOnlyList<string> urls, object? targetTag, bool playFirst, string? newCourseName = null)
    {
        if (!EnsureOwnLibrary()) return;
        if (urls.Count == 0) return;
        if (_importingUrls) { ShowStatus("انتظر، ما زلت أجلب الروابط السابقة…"); return; }
        if (!await EnsureYtDlpAsync()) return;

        _importingUrls = true;
        UseWaitCursor = true;

        var st = new UrlTarget(this, targetTag, newCourseName);

        Checkpoint("إضافة روابط");
        var errors = new List<string>();
        int addedVideos = 0, addedPlaylists = 0;
        LectureGroup? firstGroup = null;
        VideoItem? firstVideo = null;

        try
        {
            for (int i = 0; i < urls.Count; i++)
            {
                ShowStatus(urls.Count > 1 ? $"جارٍ جلب بيانات الروابط… ({i + 1} من {urls.Count})" : "جارٍ جلب بيانات الرابط…", 120);

                OnlineListing listing;
                YtDlp.CookiesBrowser = _settings.OnlineCookiesBrowser;
                try { listing = await YtDlp.ListAsync(urls[i], _settings.WholePlaylist, CancellationToken.None); }
                catch (Exception ex) when (!_ytdlpAutoUpdated && YtDlp.MightBeFixedByUpdate(ex.Message))
                {
                    // يوتيوب غيّر حاجة: نحدّث yt-dlp مرة ونجرّب تاني
                    _ytdlpAutoUpdated = true;
                    Log.Error("list (هيتحدّث yt-dlp ويتجرّب تاني)", ex);
                    ShowStatus("جارٍ تحديث أداة يوتيوب وإعادة المحاولة…", 120);
                    try { Log.Info("yt-dlp auto-update: " + await YtDlp.UpdateAsync(CancellationToken.None)); } catch (Exception uex) { Log.Error("yt-dlp auto-update", uex); }
                    try { listing = await YtDlp.ListAsync(urls[i], _settings.WholePlaylist, CancellationToken.None); }
                    catch (Exception ex2)
                    {
                        Log.Error($"list {urls[i]}", ex2);
                        errors.Add(urls[i] + "\n   " + YtDlp.Explain(ex2.Message).Message.Replace("\n", "\n   "));
                        continue;
                    }
                }
                catch (Exception ex)
                {
                    Log.Error($"list {urls[i]}", ex);
                    errors.Add(urls[i] + "\n   " + YtDlp.Explain(ex.Message).Message.Replace("\n", "\n   "));
                    continue;
                }
                if (_closing) return;
                if (listing.Entries.Count == 0) { errors.Add(urls[i] + "\n   لا توجد فيديوهات متاحة"); continue; }

                var (course_, destination) = st.Place(listing, urls[i]);
                if (listing.IsPlaylist) addedPlaylists++;

                var existing = new HashSet<string>(destination.Videos.Select(v => v.Path), StringComparer.OrdinalIgnoreCase);
                foreach (var entry in listing.Entries)
                {
                    if (!existing.Add(entry.Url)) continue;
                    var video = VideoItem.FromUrl(entry);
                    destination.Videos.Add(video);
                    addedVideos++;
                    if (firstVideo == null) { firstVideo = video; firstGroup = destination; }
                }
                destination.Expanded = true;
                course_.Expanded = true;
            }
        }
        finally
        {
            _importingUrls = false;
            UseWaitCursor = false;
        }

        if (addedVideos > 0)
        {
            MarkDirty();
            RebuildTree();
            if (firstVideo != null) SelectItem(firstVideo);
            ShowStatus(addedPlaylists > 0
                ? $"أُضيف {addedVideos} فيديو ({addedPlaylists} قائمة تشغيل) ✓"
                : $"أُضيف {addedVideos} فيديو ✓", 5);
        }
        else if (errors.Count == 0)
        {
            ShowStatus("هذه الفيديوهات موجودة في المكتبة بالفعل");
        }
        else ShowStatus("");

        if (errors.Count > 0)
            Dialogs.Error(this, "تعذّرت إضافة هذه الروابط:\n\n" + string.Join("\n\n", errors.Take(8)) +
                                "\n\nإن توقف يوتيوب كله فجأة: الأدوات ← الإنترنت والمنصات ← تحديث أداة يوتيوب");

        if (playFirst && firstGroup != null && firstVideo != null) PlayVideo(firstGroup, firstVideo);
    }

    /// <summary>
    /// فين تتحط الروابط: كورس/محاضرة/فيديو محدد ← جوه الكورس ده (القائمة محاضرة جديدة، والفيديو في المحاضرة).
    /// موضوع/مصدر/مفيش ← القائمة كورس جديد باسمها هناك، والفيديوهات لوحدها في كورس «فيديوهات من يوتيوب» هناك.
    /// منفصلة عن يوتيوب عشان تتفحص في الفحص التلقائي.
    /// </summary>
    internal sealed class UrlTarget
    {
        private readonly MainForm _f;
        private readonly Course? _course;
        private readonly Place? _place;
        private readonly Topic? _topic;
        private readonly string? _newName;
        private Course? _named;
        private Course? _singlesCourse;
        private LectureGroup? _singlesGroup;

        /// <summary>اسم محاضرة الفيديوهات اللي اتضافت لوحدها (مش من قائمة تشغيل).</summary>
        internal const string SinglesLecture = "الفيديوهات";

        /// <param name="newCourseName">كورس جديد بالاسم ده تتحط فيه كل الروابط (قائمة التشغيل محاضرة جواه).</param>
        public UrlTarget(MainForm f, object? targetTag, string? newCourseName = null)
        {
            _f = f;
            var lib = f._library;
            _course = targetTag switch
            {
                Course c => c,
                LectureGroup g => lib.FindCourseOf(g),
                VideoItem v => lib.FindCourseOf(v),
                _ => null
            };
            _place = targetTag as Place;
            _topic = targetTag is Topic t ? t : _place != null ? lib.TopicOf(_place) : null;
            _newName = string.IsNullOrWhiteSpace(newCourseName) ? null : newCourseName.Trim();
            _singlesCourse = _course;
            _singlesGroup = targetTag switch
            {
                LectureGroup g => g,
                VideoItem v => lib.FindGroupOf(v),
                _ => null
            };
        }

        private Course NewCourse(string name)
        {
            var c = new Course { Name = name };
            c.TouchInfo();
            _f.PlaceCourseAtEnd(c, _topic, _place);
            return c;
        }

        public (Course Course, LectureGroup Group) Place(OnlineListing listing, string? url)
        {
            Course course;
            if (_course != null) course = _course;
            else if (_newName != null) course = _named ??= NewCourse(_newName);   // كل الروابط في كورس واحد بالاسم اللي اتكتب
            else if (listing.IsPlaylist) course = NewCourse(listing.Title ?? "قائمة تشغيل"); // القائمة كورس باسمها
            else
            {
                // فيديو لوحده من غير اسم (مثلًا اتسحب على موضوع): الكورس بياخد اسم الفيديو
                course = _singlesCourse ??= NewCourse(listing.Entries.FirstOrDefault()?.Title is { Length: > 0 } title ? title : "فيديو من يوتيوب");
            }

            LectureGroup group;
            if (listing.IsPlaylist)
            {
                group = new LectureGroup
                {
                    Name = listing.Title ?? "قائمة تشغيل",
                    SourceUrl = url,                 // عشان «تحديث» يجيب الجديد بعدين
                    LastSyncedUtc = DateTime.UtcNow,
                    InfoUpdatedUtc = DateTime.UtcNow
                };
                course.Groups.Add(group);
            }
            else
            {
                if (_singlesGroup == null || !course.Groups.Contains(_singlesGroup))
                {
                    // محاضرة «الفيديوهات» (أو «فيديوهات من النت» من النسخ القديمة) — مش أي محاضرة في الكورس
                    _singlesGroup = course.Groups.FirstOrDefault(g => g.SourceUrl == null && g.Name is SinglesLecture or "فيديوهات من النت");
                    if (_singlesGroup == null)
                    {
                        _singlesGroup = new LectureGroup { Name = SinglesLecture };
                        course.Groups.Add(_singlesGroup);
                    }
                }
                group = _singlesGroup;
            }
            return (course, group);
        }
    }

    /// <summary>رابط اتسحب من المتصفح (من شريط العنوان أو لينك في صفحة).</summary>
    private static List<string> TryGetDroppedUrls(IDataObject? data)
    {
        if (data == null || data.GetDataPresent(DataFormats.FileDrop)) return new List<string>();
        try
        {
            foreach (string format in new[] { "UniformResourceLocatorW", DataFormats.UnicodeText, DataFormats.Text })
            {
                if (!data.GetDataPresent(format)) continue;
                object? raw = data.GetData(format);
                string? text = raw switch
                {
                    string s => s,
                    MemoryStream ms => System.Text.Encoding.Unicode.GetString(ms.ToArray()).TrimEnd('\0'),
                    _ => null
                };
                var urls = MediaFiles.ExtractUrls(text);
                if (urls.Count > 0) return urls;
            }
        }
        catch { }
        return new List<string>();
    }

    private static void OpenInBrowser(string url)
    {
        if (!MediaFiles.IsUrl(url)) return;   // روابط الويب فقط: نص آخر من ملف المكتبة (مسار برنامج مثلًا) لا يُشغَّل
        try { Process.Start(new ProcessStartInfo(url.Trim()) { UseShellExecute = true })?.Dispose(); } catch { }
    }

    // =====================================================================
    //  تشغيل فيديو من النت
    // =====================================================================

    /// <summary>بنجيب رابط التشغيل وقت التشغيل بس (روابط اليوتيوب بتنتهي صلاحيتها بعد ساعات).</summary>
    private async Task PlayOnlineAsync(int request, VideoItem v, long startMs, YtDlp.StreamMode mode = YtDlp.StreamMode.Best)
    {
        _resolveCts?.Cancel();
        var cts = _resolveCts = new CancellationTokenSource();

        if (!await EnsureYtDlpAsync())
        {
            if (request == _playRequest) ShowBanner("فيديوهات الإنترنت تحتاج إلى «أدوات يوتيوب» (تُنزَّل مرة واحدة)", BannerKind.Warning, "نزّلها",
                () => _ = DownloadToolsAsync(askFirst: false, includeDeno: true), seconds: 0, key: "tools");
            return;
        }

        _resolvingVideo = v;
        ShowStatus(mode == YtDlp.StreamMode.Muxed ? "جارٍ تجربة تشغيل الفيديو بطريقة أخرى…" : "جارٍ تجهيز الفيديو من الإنترنت…", 90);
        try
        {
            var stream = await ResolveWithAutoUpdateAsync(v.Path, mode, cts.Token, () => request == _playRequest && !_closing);
            if (stream == null || request != _playRequest || _closing) return; // المستخدم اختار فيديو تاني في الوقت ده

            if (stream.DurationMs > 0 && Math.Abs(v.DurationMs - stream.DurationMs) > 1000)
            {
                v.DurationMs = stream.DurationMs;
                MarkDirty();
            }
            // يوتيوب بيفرض انتظار مدة الإعلان قبل ما الرابط يشتغل — نستنى زي ما أداة يوتيوب وPotPlayer بيعملوا
            if (!await WaitUntilAvailableAsync(stream.AvailableAt, () => request == _playRequest && !_closing, cts.Token)) return;

            if (!stream.IsLive && ProxyUrls(v, stream) is { } proxied)
                PlayStream(proxied.Video, proxied.Audio, null, null, startMs);
            else
            {
                Log.Info("online stream (direct): " + string.Join(" + ", (stream.Parts ?? Array.Empty<StreamPart>()).Select(p => p.Description)));
                PlayStream(stream.VideoUrl, stream.AudioUrl, stream.UserAgent, stream.Referer, startMs);
            }
            RefreshVideo(v);
            RefreshGroup(_currentGroup);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (request != _playRequest || _closing) return;
            Log.Error($"online-play {v.Path}", ex);

            // صفحة yt-dlp مش عارفها: يمكن رابط مباشر لملف فيديو، نسيبه لـ VLC يجرّب
            if (YtDlp.IsUnsupportedUrl(ex.Message) && _directTriedFor != v)
            {
                _directTriedFor = v;
                ShowStatus("جارٍ تجربة تشغيل الرابط مباشرة…", 15);
                PlayStream(YtDlp.NormalizeUrl(v.Path), null, null, null, startMs);
                return;
            }
            ShowOnlineFailure(v, ex.Message);
        }
        finally
        {
            if (_resolvingVideo == v) _resolvingVideo = null;
        }
    }

    /// <summary>
    /// يوتيوب بقى بيحط «وقت إتاحة» للرابط = بعد مدة الإعلان اللي قبل الفيديو. أي طلب قبله بيترفض (403).
    /// بنعرض عدّاد واضح ونبدأ لوحدنا أول ما الوقت ييجي.
    /// </summary>
    private async Task<bool> WaitUntilAvailableAsync(DateTimeOffset? availableAt, Func<bool> stillWanted, CancellationToken ct)
    {
        if (availableAt is not { } at) return true;
        var wait = at - DateTimeOffset.UtcNow + TimeSpan.FromSeconds(1);
        if (wait <= TimeSpan.Zero) return true;
        Log.Info($"youtube requires waiting {wait.TotalSeconds:0}s before the stream is available");
        if (wait > TimeSpan.FromMinutes(3)) wait = TimeSpan.FromMinutes(3);
        var end = DateTime.UtcNow + wait;
        try
        {
            while (DateTime.UtcNow < end)
            {
                if (!stillWanted()) return false;
                int left = (int)Math.Ceiling((end - DateTime.UtcNow).TotalSeconds);
                ShowBanner($"جارٍ تجهيز الاتصال بيوتيوب… سيبدأ الفيديو تلقائيًا خلال {left} ثانية",
                    BannerKind.Info, seconds: 0, key: "yt-wait");
                await Task.Delay(1000, ct);
            }
        }
        finally { HideBanner("yt-wait"); }
        return stillWanted();
    }

    /// <summary>
    /// روابط يوتيوب العادية (https) بتعدّي على الوسيط المحلي: نفس هيدرز أداة يوتيوب، وأجزاء صغيرة،
    /// ولو الرابط اترفض في النص بيتجدد لوحده. البث (m3u8) بيروح لـ VLC مباشرة.
    /// </summary>
    private (string Video, string? Audio)? ProxyUrls(VideoItem v, OnlineStream stream)
    {
        var parts = stream.Parts;
        if (parts == null || parts.Count == 0 || parts.Count > 2) return null;
        if (parts.Any(p => !p.Protocol.StartsWith("http", StringComparison.OrdinalIgnoreCase))) return null;
        try
        {
            var proxy = StreamProxy.Shared;
            string pageUrl = v.Path;
            string Register(StreamPart part)
            {
                string fmt = part.FormatId;
                return proxy.Register(part.Url, part.Headers, async ct =>
                {
                    if (string.IsNullOrEmpty(fmt)) return null;
                    var fresh = await YtDlp.ResolveFormatAsync(pageUrl, fmt, null, ct);
                    // الرابط الجديد كمان ليه وقت إتاحة: نستنى قبل ما الوسيط يستخدمه
                    if (fresh.AvailableAt is { } at && at > DateTimeOffset.UtcNow)
                    {
                        var wait = at - DateTimeOffset.UtcNow + TimeSpan.FromSeconds(1);
                        Log.Info($"proxy: refreshed url available in {wait.TotalSeconds:0}s");
                        await Task.Delay(wait < TimeSpan.FromMinutes(3) ? wait : TimeSpan.FromMinutes(3), ct);
                    }
                    var p = fresh.Parts?.FirstOrDefault(x => x.FormatId == fmt) ?? fresh.Parts?.FirstOrDefault();
                    return p == null ? null : (p.Url, p.Headers);
                }, out _);
            }
            var videoPart = parts.FirstOrDefault(p => p.HasVideo) ?? parts[0];
            var audioPart = parts.FirstOrDefault(p => p != videoPart);
            Log.Info("online stream (proxy): " + string.Join(" + ", parts.Select(p => p.Description)));
            return (Register(videoPart), audioPart == null ? null : Register(audioPart));
        }
        catch (Exception ex)
        {
            Log.Error("stream proxy", ex);
            return null;
        }
    }

    private bool _ytdlpAutoUpdated;      // مرة واحدة بس في كل تشغيل للبرنامج
    private VideoItem? _onlineRetryFor;  // الفيديو اللي جربناله الطريقة التانية (ملف واحد)
    private VideoItem? _directTriedFor;  // الفيديو اللي جربناه مباشرة في VLC

    /// <summary>
    /// يجيب رابط التشغيل، ولو الخطأ شكله من النوع اللي بيتحل بتحديث yt-dlp (يوتيوب بيغيّر حاجات كتير)
    /// يحدّث الأداة لوحده ويجرّب تاني مرة واحدة.
    /// </summary>
    private async Task<OnlineStream?> ResolveWithAutoUpdateAsync(string url, YtDlp.StreamMode mode, CancellationToken ct, Func<bool> stillWanted, int? maxHeight = null)
    {
        YtDlp.CookiesBrowser = _settings.OnlineCookiesBrowser;
        try
        {
            return await YtDlp.ResolveAsync(url, maxHeight ?? _settings.OnlineMaxHeight, ct, mode);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !_ytdlpAutoUpdated && YtDlp.MightBeFixedByUpdate(ex.Message))
        {
            _ytdlpAutoUpdated = true;
            Log.Error("online-resolve (هيتحدّث yt-dlp ويتجرّب تاني)", ex);
            ShowStatus("غيّر يوتيوب شيئًا… جارٍ تحديث أداة يوتيوب وإعادة المحاولة", 120);
            try { Log.Info("yt-dlp auto-update: " + await YtDlp.UpdateAsync(ct)); }
            catch (Exception uex) when (uex is not OperationCanceledException) { Log.Error("yt-dlp auto-update", uex); }
            if (!stillWanted()) return null;
            return await YtDlp.ResolveAsync(url, maxHeight ?? _settings.OnlineMaxHeight, ct, mode);
        }
    }

    /// <summary>فيديو شُغِّل بالطريقة المضمونة من الصفر وموضع متابعته الأصلي (B-208).</summary>
    private VideoItem? _pipeKeepVideo; private long _pipeKeepMs;
    /// <summary>true = الموضع الحالي أقل من موضع المتابعة المحفوظ لفيديو بدأ من الصفر اضطرارًا، فلا يُحفظ.</summary>
    internal bool KeepsPipeResume(VideoItem v, long t) => ReferenceEquals(v, _pipeKeepVideo) && t < _pipeKeepMs;

    private void PlayStream(string videoUrl, string? audioUrl, string? userAgent, string? referer, long startMs)
    {
        _pipeKeepVideo = null;
        var options = new List<string> { ":network-caching=3000", ":http-reconnect" };
        if (startMs > 0) options.Add(":start-time=" + (startMs / 1000.0).ToString("0.###", CultureInfo.InvariantCulture));
        if (audioUrl != null) options.Add(":input-slave=" + audioUrl);
        if (userAgent != null) options.Add(":http-user-agent=" + userAgent);
        if (referer != null) options.Add(":http-referrer=" + referer);

        PlayMedia(new Media(_libVLC, videoUrl, FromType.FromLocation, options.ToArray()));
        ShowStatus(startMs > 0 ? $"المتابعة من {TimeFormat.Format(startMs)}" : "", 3);
    }

    /// <summary>
    /// VLC مقدرش يشغّل الرابط (صيغة مش مناسبة، أو الرابط انتهت صلاحيته بعد وقفة طويلة):
    /// نجيب رابط جديد بطريقة «ملف واحد» ونكمّل من نفس النقطة، ولو فشلت كمان نعرض الحلول.
    /// </summary>
    private bool TryRecoverOnlineError()
    {
        var v = _currentVideo;
        if (v == null || !v.IsOnline || PlayableLocalFile(v) != null) return false;

        // المحاولات بالترتيب (كل فيديو بيبدأ من الأول لما المستخدم يشغّله):
        // 1) ملف واحد (صورة وصوت مع بعض) من الأول، وبعد ما يشتغل نروح للنقطة
        // 2) الطريقة المضمونة: أداة يوتيوب نفسها بتسحب الفيديو والمشغل بيعرضه وهو بيتسحب
        if (_onlineRetryFor != v)
        {
            _onlineRetryFor = v;
            _onlineRetryStage = 0;
            _onlineRetryAtMs = v.DurationMs > 0 ? (long)(_seekBar.Value * v.DurationMs) : 0;
            if (_onlineRetryAtMs <= 0) _onlineRetryAtMs = Math.Max(0, v.LastPositionMs);
        }
        long at = _onlineRetryAtMs;
        _onlineRetryStage++;
        int request;
        switch (_onlineRetryStage)
        {
            case 1:
                Log.Info($"vlc error on online video, retrying muxed from start then seek to {at}ms: {v.Path}");
                _seekAfterPlayingMs = at;
                request = ++_playRequest;
                _ = PlayOnlineAsync(request, v, 0, YtDlp.StreamMode.Muxed);
                return true;
            case 2:
                // الطريقة المضمونة: أداة يوتيوب نفسها بتسحب الفيديو (زي التنزيل بالظبط) والمشغل بيعرضه وهو بيتسحب.
                // من غير تقديم، فبنبدأ من الأول ونقول للمستخدم.
                Log.Info($"vlc error again, playing through yt-dlp pipe: {v.Path}");
                PlayThroughYtDlpPipe(v, at);
                return true;
        }
        _seekAfterPlayingMs = -1;
        Log.Info($"online video failed after {_onlineRetryStage - 1} retries: {v.Path}");
        ShowOnlineFailure(v, "لم يستطع مشغل الفيديو فتح الرابط الذي أعاده الموقع.");
        return true;
    }

    private void PlayThroughYtDlpPipe(VideoItem v, long wantedMs)
    {
        try
        {
            string page = v.Path;
            int h = _settings.OnlineMaxHeight is > 0 ? Math.Min(_settings.OnlineMaxHeight, 720) : 720;
            // ملف واحد mp4 (صورة وصوت) عشان يتعرض وهو بيتسحب
            string format = $"b[ext=mp4][height<={h}]/b[ext=mp4]/18/b";
            string local = StreamProxy.Shared.RegisterPipe(() => YtDlp.StartPipe(page, format), "video/mp4");
            Log.Info("online stream (yt-dlp pipe): " + format);
            PlayStream(local, null, null, null, 0);
            if (wantedMs > 5000) { _pipeKeepVideo = v; _pipeKeepMs = wantedMs; }
            if (wantedMs > 5000)
                ShowBanner($"عمل الفيديو بالطريقة المضمونة (دون تقديم) فبدأ من البداية — موضعك {TimeFormat.Format(wantedMs)} محفوظ حتى تتجاوزه",
                    BannerKind.Warning, seconds: 15, key: "pipe");
        }
        catch (Exception ex)
        {
            Log.Error("yt-dlp pipe", ex);
            ShowOnlineFailure(v, ex.Message);
        }
    }

    private int _onlineRetryStage;
    private long _onlineRetryAtMs;
    /// <summary>نقطة نروحلها أول ما الفيديو يشتغل فعلًا (بدل :start-time اللي ساعات بيوقّع VLC مع روابط النت).</summary>
    private long _seekAfterPlayingMs = -1;

    /// <summary>بتتنده من OnPlaying.</summary>
    private void ApplyDeferredSeek()
    {
        if (_seekAfterPlayingMs <= 0) return;
        long t = _seekAfterPlayingMs;
        _seekAfterPlayingMs = -1;
        try { _mp.Time = t; ShowStatus($"المتابعة من {TimeFormat.Format(t)}", 3); } catch { }
    }

    private void ShowOnlineFailure(VideoItem v, string raw)
    {
        var (message, recoverable) = YtDlp.Explain(raw);
        ShowStatus("هذا الفيديو لا يعمل", 6);
        if (recoverable)
        {
            string size = EstimateDownloadSize(v);
            if (Dialogs.Confirm(this,
                    $"تعذّر تشغيل «{v.Title}» من الإنترنت بعد عدة محاولات:\n\n{message}\n\n" +
                    "• «نعم»: أنزّله على الجهاز وأشغّله منه (أضمن طريقة، ودون إنترنت بعد ذلك)." + size + "\n" +
                    "   يمكنك حذفه لاحقًا: انقر بالزر الأيمن على الفيديو ← حذف النسخة المنزّلة.\n" +
                    "• «لا»: أفتحه في المتصفح بدلًا من ذلك.", "فيديو من النت"))
                _ = DownloadThenPlayAsync(v);
            else
                OpenInBrowser(YtDlp.NormalizeUrl(v.Path));
        }
        else if (Dialogs.Confirm(this, $"تعذّر تشغيل «{v.Title}»:\n\n{message}\n\nهل تريد فتحه في المتصفح؟", "فيديو من النت"))
            OpenInBrowser(YtDlp.NormalizeUrl(v.Path));
    }

    /// <summary>حجم تقريبي للتنزيل حسب المدة والجودة (عشان المستخدم يعرف هياخد قد إيه من الجهاز).</summary>
    private string EstimateDownloadSize(VideoItem v)
    {
        if (v.DurationMs <= 0) return "";
        int h = _settings.OnlineMaxHeight;
        // ميجا في الساعة تقريبًا (فيديو + صوت) لفيديوهات المحاضرات/التلاوات
        double mbPerHour = h is > 0 and <= 360 ? 300 : h is > 0 and <= 480 ? 450 : h is > 0 and <= 720 ? 800 : 1500;
        double mb = mbPerHour * v.DurationMs / 3_600_000.0;
        string text = mb >= 1024 ? $"{mb / 1024:0.#} جيجابايت" : $"{Math.Max(1, mb):0} ميجابايت";
        return $"\n   الحجم التقريبي: {text} (يمكنك تقليله من الأدوات ← الإنترنت والمنصات ← الجودة).";
    }

}
