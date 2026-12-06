using LecturePlayer.Data;
using LecturePlayer.UI;
using LibVLCSharp.Shared;

namespace LecturePlayer;

/// <summary>فحوص السيناريوهات (المجموعة الثامنة): وقت المذاكرة أثناء التشغيل، بلا مكتبة، تبويب فيديو معلَّق، تحويل المسارات، وغيرها. المعرّفات «T-…».</summary>
internal sealed partial class MainForm
{
    private void RunAuditLastChecks(Action<string, string, Func<string?>> A, string dir, string libPath, Func<Func<Task>, bool> RunTask)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(20); } return cond(); }
        string tdir = Path.Combine(dir, "last"); Directory.CreateDirectory(tdir);
        VideoItem Tone(string name, int seconds) { string p = Path.Combine(tdir, name + ".wav"); WriteToneWav(p, seconds); return new VideoItem { Path = p, Title = name, DurationMs = seconds * 1000L }; }

        // ---------- بيانات بحتة ----------
        A("T-PATHMAP", "تغيّر حرف القرص: تحويل المسار يجد الملف في مكانه الجديد، وبلا تحويل يبقى المسار كما هو", () =>
        {
            string real = Path.Combine(tdir, "قرص جديد", "دورة", "a.mp4"); Directory.CreateDirectory(Path.GetDirectoryName(real)!); File.WriteAllBytes(real, new byte[8]);
            const string old = @"Q:\قرص قديم\دورة\a.mp4";
            var map = new List<PathMapping> { new() { From = @"Q:\قرص قديم\", To = Path.Combine(tdir, "قرص جديد") + Path.DirectorySeparatorChar } };
            string mapped = Storage.ResolveLocal(old, null, tdir, map), plain = Storage.ResolveLocal(old, null, tdir, null);
            return SamePath(mapped, real) && plain == old ? null : $"mapped={mapped} plain={plain}";
        });
        A("T-LIVE-TITLE", "اسم «ما يُذاع الآن» من المحطة: الفارغ والرموز تُتجاهل، والطويل يُقصّ", () =>
            Clean(null) == null && Clean("  -  ") == null && Clean(" | . ") == null && Clean("  أغنية | ") == "أغنية" && Clean(new string('ن', 300)) is { Length: 121 } ? null : "تنظيف خاطئ");

        // ---------- تشغيل فعلي ----------
        var a = Tone("مذاكرة", 60); var b = Tone("ثانٍ", 20);
        var course = new Course { Id = "tc", Name = "دورة الفحص الأخير", Groups = { new LectureGroup { Id = "tg", Name = "م", Videos = { a, b } } } };
        _library.Courses.Add(course); RebuildTree();
        bool oldAuto = _settings.AutoPlayNext; bool oldCancel = ChooserAutoCancelForSmoke; bool oldShelf = _shelfMode; var oldAsk = SmokeAskText;
        bool PlayerHoldsCurrent() { using var m = _mp.Media; return m != null && _currentMedia != null && m.NativeReference == _currentMedia.NativeReference; }
        bool Playing(VideoItem v) => Until(() => ReferenceEquals(_currentVideo, v) && _mp.State == VLCState.Playing && _mp.Time > 200, 20_000);
        try
        {
            _settings.AutoPlayNext = false; SetRepeatMode(0, announce: false);
            A("T-GEN", "كل تشغيل جديد يأخذ رقم وسائط جديدًا (به تُهمل أحداث الفيديو السابق المتأخرة)", () =>
            {
                StopPlaybackCore(clearCurrent: true);
                int g0 = _mediaGen;
                PlayVideo(course.Groups[0], b, 0);
                if (!Playing(b)) return "لم يعمل";
                int g1 = _mediaGen;
                PlayVideo(course.Groups[0], a, 0);
                if (!Playing(a)) return "الثاني لم يعمل";
                int g2 = _mediaGen;
                StopPlaybackCore(clearCurrent: true);
                return g1 > g0 && g2 > g1 && _mediaGen > g2 ? null : $"{g0} {g1} {g2} {_mediaGen}";
            });
            A("T-STOP-BG", "الانتقال لفيديو آخر وإيقاف السابق بطيء (ملف Drive لا يرد 2.5 ث): الواجهة لا تنتظر، والجديد يعمل بعده، وطلبان متتاليان يبقى الأخير", () =>
            {
                StopPlaybackCore(clearCurrent: true);
                PlayVideo(course.Groups[0], b, 0);
                if (!Playing(b)) return "لم يعمل الأول";
                SlowStopForTestMs = 2500;
                try
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    PlayVideo(course.Groups[0], a, 0);
                    long call = sw.ElapsedMilliseconds;
                    if (call > 1000) return $"الواجهة انتظرت الإيقاف {call} ms";
                    if (VlcStopForTest.IsCompleted) return "الإيقاف لم يكن في الخلفية";
                    if (!Until(() => VlcStopForTest.IsCompleted, 15_000)) return "الإيقاف لم ينته";
                    if (!Playing(a)) return "الثاني لم يعمل بعد الإيقاف";
                    if (!PlayerHoldsCurrent()) return "المشغّل لا يحمل وسائط الفيديو الحالي";
                    PlayVideo(course.Groups[0], b, 0);
                    PlayVideo(course.Groups[0], a, 0);
                    if (!Until(() => VlcStopForTest.IsCompleted, 15_000)) return "الإيقاف لم ينته";
                    if (!Playing(a)) return "الأخير لم يعمل";
                    return PlayerHoldsCurrent() ? null : "بقي الطلب الأوسط في المشغّل";
                }
                finally { SlowStopForTestMs = 0; StopPlaybackCore(clearCurrent: true); Until(() => VlcStopForTest.IsCompleted, 10_000); }
            });
            A("T-STUDY-TIME", "تشغيل 33 ثانية يُسجَّل في سجل المذاكرة بثوانيه الفعلية", () =>
            {
                StopPlaybackCore(clearCurrent: true);
                PlayVideo(course.Groups[0], a, 0);
                if (!Playing(a)) return "لم يعمل";
                Until(() => _mp.Time > 33_000, 45_000);
                StopPlaybackCore(clearCurrent: true);
                bool logged = Until(() => JournalEntries.Any(e => e.Kind == JournalEntry.Study && e.VideoPath == a.Path && e.Seconds is >= 28 and <= 45), 8000);
                return logged ? null : "لا قيد مذاكرة: " + string.Join(",", JournalEntries.Where(e => e.VideoPath == a.Path).Select(e => e.Kind + ":" + e.Seconds));
            });
            if (ReaderPane.Available)
                A("T-TAB-SUSPENDED", "إغلاق تبويب فيديو معلَّق خلف كتاب: المشغّل يُفرَّغ والكتاب يبقى", () =>
                {
                    StopPlaybackCore(clearCurrent: true); CloseAllTabs();
                    string pdf = Path.Combine(tdir, "كتاب التبويب.pdf"); TestPdf.Write(pdf, 6, "Tab");
                    SmokeAskText = s => s;
                    var book = AddBooks(new[] { pdf }, null).First();
                    try
                    {
                        PlayVideo(course.Groups[0], a, 0);
                        if (!Playing(a)) return "لم يعمل";
                        OpenBook(book);
                        if (!Until(() => ReaderShown && ReferenceEquals(_currentBook, book) && _reader!.Info?.Pages == 6, 40_000)) return "الكتاب لم يُفتح";
                        if (!Until(() => _videoSuspended?.Video == a, 8000)) return "الفيديو لم يُعلَّق خلف الكتاب";
                        int i = _tabs.FindIndex(t => t.Ref == course.Id);
                        if (i < 0) return "لا تبويب للفيديو";
                        CloseTab(i);
                        bool cleared = Until(() => _videoSuspended == null, 5000);
                        return cleared && ReaderShown && ReferenceEquals(_currentBook, book) && _tabs.All(t => t.Ref != course.Id) ? null : $"cleared={cleared} reader={ReaderShown} tabs={_tabs.Count}";
                    }
                    finally
                    {
                        if (ReaderShown) CloseReader(showHome: true);
                        Until(() => !ReaderShown, 5000);
                        _library.Books.RemoveAll(x => x.Id == book.Id);
                        SmokeAskText = oldAsk;
                        if (_shelfMode != oldShelf) ShowShelf(oldShelf);
                        if (_shelfMode) RebuildShelf();
                    }
                });
            else Console.WriteLine("AUDIT note T-TAB-SUSPENDED: لم تُنفَّذ — WebView2 غير متاح في هذا التشغيل");

            A("T-NOLIB", "بلا مكتبة: «فتح باستخدام» يشغّل الملف مؤقتًا بلا طلب مكتبة ولا إنشائها، والبث يعمل", () =>
            {
                StopPlaybackCore(clearCurrent: true); CloseAllTabs();
                _dirty = true; if (!TrySaveLibrary(out string? e0)) return "تعذّر الحفظ: " + e0;
                string liveUrl = new Uri(b.Path).AbsoluteUri; string? oldLocal = M3u.SmokeLocalFile;
                string ext = Path.Combine(tdir, "خارج المكتبة.wav"); WriteToneWav(ext, 2);
                try
                {
                    ChooserAutoCancelForSmoke = true;
                    StartWithoutLibrary();
                    if (HasLibrary) return "المكتبة لم تُغلق";
                    int asked = ChooserRequests;
                    OpenExternalFiles(new[] { ext });
                    if (!Until(() => _currentVideo is { } tv && SamePath(tv.Path, ext) && IsTemp(tv) && _mp.State == VLCState.Playing, 20_000)) return "الملف لم يعمل بلا مكتبة: " + _mp.State;
                    if (HasLibrary || _library.Courses.Count != 0 || _dirty) return "فُتحت مكتبة أو أُضيف إليها ملف";
                    if (ChooserRequests != asked) return "طُلب من المستخدم فتح مكتبة أو إنشاؤها";
                    StopPlaybackCore(clearCurrent: true);
                    if (HasLibrary || _currentVideo != null) return "إيقاف المقطع المؤقت بلا مكتبة ترك حالة خاطئة";
                    M3u.SmokeLocalFile = liveUrl;
                    var ch = new LiveChannel { Name = "بث بلا مكتبة", Url = liveUrl, Kind = LiveKind.Radio };
                    PlayLive(ch);
                    bool live = Until(() => ReferenceEquals(_currentLive, ch) && _mp.State == VLCState.Playing, 20_000);
                    return live ? null : "البث لم يعمل بلا مكتبة: " + _mp.State;
                }
                finally
                {
                    M3u.SmokeLocalFile = oldLocal; ChooserAutoCancelForSmoke = oldCancel;
                    StopPlaybackCore(clearCurrent: true); HideBanner();
                    if (!RunTask(() => SwitchLibraryQuietAsync(libPath, remember: false)) || !SamePath(_libraryPath, libPath)) throw new Exception("audit library did not reopen");
                }
            });
        }
        finally
        {
            StopPlaybackCore(clearCurrent: true); CloseAllTabs();
            _settings.AutoPlayNext = oldAuto;
            _library.Courses.RemoveAll(c => c.Id == "tc");
            _undo.Clear(); _deletedKeys.Clear(); _library.Deleted.Clear(); _library.Kept.Clear();
            RebuildTree();
            _dirty = true; TrySaveLibrary(out _);
        }
    }
}
