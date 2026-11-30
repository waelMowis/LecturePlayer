using LecturePlayer.Data;
using LecturePlayer.UI;
using LibVLCSharp.Shared;

namespace LecturePlayer;

/// <summary>فحوص السيناريوهات (المجموعة السابعة): السرعة، تكرار جزء، 92% الدوري، النوم مع التكرار، إعادة اتصال البث، وغيرها. المعرّفات «R-…».</summary>
internal sealed partial class MainForm
{
    private void RunAuditMoreChecks(Action<string, string, Func<string?>> A, string dir, string libPath)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(20); } return cond(); }
        string rdir = Path.Combine(dir, "more"); Directory.CreateDirectory(rdir);
        VideoItem Tone(string name, int seconds) { string p = Path.Combine(rdir, name + ".wav"); WriteToneWav(p, seconds); return new VideoItem { Path = p, Title = name, DurationMs = seconds * 1000L }; }

        // ---------- بيانات بحتة ----------
        A("R-VIDEOS-SUB", "مجلد «Videos» داخل محاضرة: فيديوهاته تتبع المحاضرة وليس محاضرة مستقلة", () =>
        {
            string root = Path.Combine(rdir, "link"); string f = Path.Combine(root, "دورة", "محاضرة 1", "Videos", "a.mp4");
            Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllBytes(f, new byte[8]);
            var snap = FolderLink.Scan(root);
            if (snap == null) return "المسح لم يُرجع شيئًا";
            var sessions = snap.Courses.SelectMany(c => c.Sessions).ToList();
            return sessions.Sum(x => x.Videos.Count) == 1 && sessions.All(x => !FolderLink.IsVideosFolderName(x.Name)) ? null : string.Join(" | ", sessions.Select(x => x.Name + ":" + x.Videos.Count));
        });
        A("R-PLAYLIST-NEW", "تحديث قائمة تشغيل: الجديد يُضاف معلَّمًا «جديد» وتقدّم القديم يبقى", () =>
        {
            var g = new LectureGroup { Name = "قائمة", SourceUrl = "https://www.youtube.com/playlist?list=PLy" };
            var first = new OnlineEntry("https://www.youtube.com/watch?v=CCCCCCCCCCC", "ج", 1000);
            PlaylistSync.Apply(g, new OnlineListing("قائمة", true, new List<OnlineEntry> { first }), DateTime.UtcNow.AddDays(-1));
            if (g.Videos.Count != 1) return "التحديث الأول أضاف " + g.Videos.Count;
            g.Videos[0].LastPositionMs = 700; g.Videos[0].IsNew = false;
            PlaylistSync.Apply(g, new OnlineListing("قائمة", true, new List<OnlineEntry> { first, new("https://www.youtube.com/watch?v=DDDDDDDDDDD", "د", 1000) }), DateTime.UtcNow);
            return g.Videos.Count == 2 && g.Videos[0].LastPositionMs == 700 && !g.Videos[0].IsNew && g.Videos[1].IsNew ? null
                : $"count={g.Videos.Count} pos={g.Videos[0].LastPositionMs} new={string.Join(",", g.Videos.Select(v => v.IsNew))}";
        });
        A("R-DPAPI", "مفتاح محفوظ: ليس نصًّا صريحًا، ويُستعاد كما هو، والنص التالف لا يسبب خطأ", () =>
        {
            const string secret = "sk-audit-0123456789";
            string stored = SecretStore.Protect(secret);
            if (!stored.StartsWith("dpapi:", StringComparison.Ordinal)) return "المفتاح لم يُحفظ بحماية ويندوز (DPAPI)";
            return !stored.Contains(secret) && SecretStore.Unprotect(stored) == secret && SecretStore.Unprotect("ليس مفتاحًا محميًّا") != secret ? null : "الحماية أو الاستعادة خاطئة";
        });
        A("R-SETTINGS", "الإعدادات تُحفظ وتُقرأ كما هي", () =>
        {
            Storage.SaveSettings(_settings);
            var back = Storage.LoadSettings();
            return back.Volume == _settings.Volume && back.RepeatMode == _settings.RepeatMode && back.AutoPlayNext == _settings.AutoPlayNext && back.ContinueToNextGroup == _settings.ContinueToNextGroup ? null : "قيمة اختلفت بعد القراءة";
        });
        A("R-REPEAT-BROWSER", "«كرّر المحاضرة» يتخطّى عنصرًا يُفتح في المتصفح", () =>
        {
            var real = Tone("حقيقي", 2);
            var page = new VideoItem { Path = "https://example.com/lesson", Title = "صفحة", SourceRef = VideoItem.LegacyPageRef + "1" };
            var g = new LectureGroup { Name = "م", Videos = { page, real } };
            if (!page.IsBrowserPage) return "العنصر لم يُعدّ صفحة متصفح";
            return ReferenceEquals(NextInRepeat(g, real), real) ? null : "اختيرت صفحة المتصفح";
        });

        // ---------- تشغيل فعلي ----------
        var a = Tone("سرعة أ", 40); var b = Tone("سرعة ب", 40); var longTone = Tone("طويل", 120); var shortTone = Tone("قصير", 3); var live = Tone("بث قصير", 1);
        var ca = new Course { Id = "ra", Name = "دورة أ", Groups = { new LectureGroup { Id = "rga", Name = "م", Videos = { a, longTone, shortTone } } } };
        var cb = new Course { Id = "rb", Name = "دورة ب", Rate = 2f, Groups = { new LectureGroup { Id = "rgb", Name = "م", Videos = { b } } } };
        _library.Courses.Add(ca); _library.Courses.Add(cb); RebuildTree();
        bool oldAuto = _settings.AutoPlayNext; int oldRepeat = _settings.RepeatMode; float oldRate = _settings.Rate;
        bool Playing(VideoItem v, int ms = 20_000) => Until(() => ReferenceEquals(_currentVideo, v) && _mp.State == VLCState.Playing && _mp.Time > 200, ms);
        void Reset() { StopPlaybackCore(clearCurrent: true); _sleepAtUtc = null; foreach (var v in new[] { a, b, longTone, shortTone }) { v.Watched = false; v.LastPositionMs = 0; } Application.DoEvents(); }
        try
        {
            _settings.AutoPlayNext = false; SetRepeatMode(0, announce: false);
            A("R-RATE", "السرعة تُحفظ لكل دورة: تغييرها في دورة لا يغيّر دورة أخرى", () =>
            {
                Reset();
                PlayVideo(ca.Groups[0], a, 0);
                if (!Playing(a)) return "لم يعمل";
                SetRate(1.5f);
                if (ca.Rate is not float r || Math.Abs(r - 1.5f) > 0.01f) return "لم تُحفظ سرعة الدورة أ";
                PlayVideo(cb.Groups[0], b, 0);
                if (!Playing(b)) return "الدورة ب لم تعمل";
                if (Math.Abs(_activeRate - 2f) > 0.01f) return "الدورة ب بسرعة " + _activeRate;
                PlayVideo(ca.Groups[0], a, 0);
                if (!Playing(a)) return "الرجوع إلى أ لم يعمل";
                bool ok = Math.Abs(_activeRate - 1.5f) < 0.01f;
                SetRate(1f);
                return ok && ca.Rate == null ? null : $"سرعة أ بعد الرجوع {_activeRate}، وبعد إعادتها إلى 1: {ca.Rate}";
            });
            A("R-AB", "تكرار جزء A-B: يبدأ، يعيد التشغيل داخل الجزء، ثم يُلغى", () =>
            {
                Reset();
                PlayVideo(ca.Groups[0], a, 0);
                if (!Playing(a) || !Until(() => _mp.Time > 1500, 8000)) return "لم يعمل";
                CycleAbLoop();
                if (_loopA < 0) return "لم تُسجَّل البداية";
                long start = _loopA;
                if (!Until(() => _mp.Time > start + 2500, 10_000)) return "الوقت لم يتقدّم";
                CycleAbLoop();
                if (!(_loopB > _loopA)) return "لم تُسجَّل النهاية";
                long end = _loopB, max = 0; var until = DateTime.UtcNow.AddSeconds(7);
                while (DateTime.UtcNow < until) { max = Math.Max(max, _mp.Time); Application.DoEvents(); Thread.Sleep(40); }
                CycleAbLoop();
                return max <= end + 1500 && _loopA < 0 ? null : $"أقصى وقت {max} والنهاية {end}، البداية بعد الإلغاء {_loopA}";
            });
            A("R-92-PERIODIC", "تجاوز 92% أثناء التشغيل يعلّم الفيديو «شوهد» من غير إيقاف", () =>
            {
                Reset();
                PlayVideo(ca.Groups[0], longTone, 112_500);
                if (!Until(() => ReferenceEquals(_currentVideo, longTone) && _mp.State == VLCState.Playing && _mp.Time > 112_000, 20_000)) return $"لم يبدأ من الموضع: {_mp.State} {_mp.Time}";
                bool marked = Until(() => longTone.Watched, 6500);
                return marked && _mp.State == VLCState.Playing ? null : $"watched={longTone.Watched} state={_mp.State} time={_mp.Time}";
            });
            A("R-SLEEP-REPEAT-ONE", "مؤقت النوم مع «كرّر هذا الفيديو»: لا يُعاد التشغيل بعد النوم", () =>
            {
                Reset(); SetRepeatMode(1, announce: false);
                try
                {
                    PlayVideo(ca.Groups[0], shortTone, 0);
                    if (!Playing(shortTone)) return "لم يعمل";
                    _sleepAtUtc = DateTime.UtcNow.AddSeconds(-1);
                    SleepTick();
                    Until(() => false, 6000);
                    return _mp.State != VLCState.Playing ? null : "عاد التشغيل بعد النوم";
                }
                finally { SetRepeatMode(0, announce: false); HideBanner(); }
            });
            A("R-EXT-NEW", "«فتح باستخدام» لملف ليس في مكتبتك يشغّله مؤقتًا ولا يضيفه إليها", () =>
            {
                Reset();
                string f = Path.Combine(rdir, "خارجي جديد", "ملف جديد.wav"); Directory.CreateDirectory(Path.GetDirectoryName(f)!); WriteToneWav(f, 4);
                int courses = _library.Courses.Count;
                try
                {
                    OpenExternalFiles(new[] { f });
                    if (_library.AllVideos.Any(v => SamePath(v.Path, f)) || _library.Courses.Count != courses) return "أُضيف إلى المكتبة";
                    return Until(() => _currentVideo is { } v && SamePath(v.Path, f) && IsTemp(v) && _mp.State == VLCState.Playing, 20_000) ? null : "لم يعمل مؤقتًا: " + _mp.State;
                }
                finally
                {
                    StopPlaybackCore(clearCurrent: true);
                    foreach (var c in _library.Courses.ToList()) { foreach (var g in c.Groups) g.Videos.RemoveAll(v => SamePath(v.Path, f)); c.Groups.RemoveAll(g => g.Videos.Count == 0 && c.Id is not ("ac" or "ra" or "rb")); }
                    _library.Courses.RemoveAll(c => c.Groups.Count == 0 && c.Id is not ("ac" or "ra" or "rb"));
                    RebuildTree();
                }
            });
            A("R-LIVE-RETRY", "البث ينقطع: تبدأ محاولات إعادة الاتصال تلقائيًا", () =>
            {
                Reset();
                string? oldLocal = M3u.SmokeLocalFile;
                string liveUrl = new Uri(live.Path).AbsoluteUri;
                M3u.SmokeLocalFile = liveUrl;
                try
                {
                    var ch = new LiveChannel { Name = "بث ينقطع", Url = liveUrl, Kind = LiveKind.Radio };
                    PlayLive(ch);
                    if (!Until(() => ReferenceEquals(_currentLive, ch), 5000)) return "البث لم يبدأ";
                    return Until(() => _liveRetries >= 2, 25_000) && _liveRetries <= MaxLiveRetries ? null : "عدد المحاولات " + _liveRetries;
                }
                finally { M3u.SmokeLocalFile = oldLocal; StopPlaybackCore(clearCurrent: true); HideBanner("live"); }
            });
            A("R-BOOK-TWO-PATHS", "الكتاب نفسه من مسارين مختلفين: كتابان مستقلان", () =>
            {
                string p1 = Path.Combine(rdir, "نسخة 1.pdf"), p2 = Path.Combine(rdir, "نسخة 2.pdf");
                TestPdf.Write(p1, 3, "Copy"); File.Copy(p1, p2, true);
                bool oldShelf = _shelfMode; int before = _library.Books.Count;
                try { return AddBooks(new[] { p1, p2 }, null).Count == 2 && _library.Books.Count == before + 2 ? null : "عدد الكتب المضافة ليس 2"; }
                finally
                {
                    _library.Books.RemoveAll(x => SamePath(x.LocalPath, p1) || SamePath(x.LocalPath, p2));
                    if (_shelfMode != oldShelf) ShowShelf(oldShelf);
                    if (_shelfMode) RebuildShelf();
                }
            });
        }
        finally
        {
            StopPlaybackCore(clearCurrent: true); CloseAllTabs();
            _settings.AutoPlayNext = oldAuto; SetRepeatMode(oldRepeat, announce: false); _settings.Rate = oldRate; _sleepAtUtc = null;
            _library.Courses.RemoveAll(c => c.Id is "ra" or "rb");
            _undo.Clear(); _deletedKeys.Clear(); _library.Deleted.Clear(); _library.Kept.Clear();
            RebuildTree();
            _dirty = true; TrySaveLibrary(out _);
        }
    }
}
