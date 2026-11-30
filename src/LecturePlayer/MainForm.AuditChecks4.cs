using LecturePlayer.Data;
using LecturePlayer.UI;
using LibVLCSharp.Shared;

namespace LecturePlayer;

/// <summary>
/// فحوص السيناريوهات (المجموعة الرابعة): تشغيل فعلي بمكتبة VLC وتبويبات حقيقية، بملفات نغمة مولَّدة في مجلد مؤقت.
/// المعرّفات «P-…» تقابل سيناريوهات المشغّل والتبويبات في Audit/14–16.
/// </summary>
internal sealed partial class MainForm
{
    private void RunAuditPlayerChecks(Action<string, string, Func<string?>> A, string dir)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(20); } return cond(); }
        string pdir = Path.Combine(dir, "player"); Directory.CreateDirectory(pdir);
        VideoItem Tone(string name, int seconds) { string p = Path.Combine(pdir, name + ".wav"); WriteToneWav(p, seconds); return new VideoItem { Path = p, Title = name, DurationMs = seconds * 1000L }; }

        var t1 = Tone("نغمة 1", 3); var t2 = Tone("نغمة 2", 3); var t3 = Tone("نغمة 3", 60); var t4 = Tone("نغمة 4", 20);
        var missing = new VideoItem { Path = Path.Combine(pdir, "غير موجود.wav"), Title = "مفقود", DurationMs = 3000 };
        var g1 = new LectureGroup { Id = "pg1", Name = "محاضرة 1", Videos = { t1, t2, missing } };
        var g2 = new LectureGroup { Id = "pg2", Name = "محاضرة 2", Videos = { t3 } };
        var course = new Course { Id = "pc", Name = "دورة المشغّل", Groups = { g1, g2 } };
        var course2 = new Course { Id = "pc2", Name = "دورة للحذف", Groups = { new LectureGroup { Id = "pg3", Name = "م", Videos = { t4 } } } };
        _library.Courses.Add(course); _library.Courses.Add(course2); RebuildTree();

        bool oldAuto = _settings.AutoPlayNext, oldCont = _settings.ContinueToNextGroup; int oldRepeat = _settings.RepeatMode, oldVolume = _settings.Volume; bool oldMuted = _muted;
        void Reset() { StopPlaybackCore(clearCurrent: true); foreach (var v in new[] { t1, t2, t3, t4 }) { v.Watched = false; v.LastPositionMs = 0; } _sleepAtUtc = null; Application.DoEvents(); }
        bool Playing(VideoItem v, int ms = 20_000) => Until(() => ReferenceEquals(_currentVideo, v) && _mp.State == VLCState.Playing && _mp.Time > 200, ms);
        try
        {
            CloseAllTabs();
            SetRepeatMode(0, announce: false);

            A("P-NEXT-AUTO", "انتهاء فيديو يبدأ التالي في المحاضرة، والمنتهي يُعلَّم «شوهد» وموضعه صفر", () =>
            {
                Reset(); _settings.AutoPlayNext = true; _settings.ContinueToNextGroup = false;
                PlayVideo(g1, t1, 0);
                if (!Playing(t1)) return "الفيديو الأول لم يعمل: " + _mp.State;
                if (!Playing(t2, 25_000)) return "التالي لم يبدأ: " + (_currentVideo?.Title ?? "لا شيء") + " " + _mp.State;
                return t1.Watched && t1.LastPositionMs == 0 ? null : $"watched={t1.Watched} pos={t1.LastPositionMs}";
            });
            A("B-214", "فيديو يبدؤه المستخدم بعد مؤقت النوم مباشرة ثم ينتهي: ينتقل إلى التالي", () =>
            {
                Reset(); _settings.AutoPlayNext = true; _settings.ContinueToNextGroup = false;
                _sleepAtUtc = DateTime.UtcNow.AddSeconds(-1); SleepTick();   // المؤقت يعمل الآن ولا شيء يُشغَّل
                PlayVideo(g1, t1, 0);
                if (!Playing(t1)) return "لم يعمل: " + _mp.State;
                return Playing(t2, 25_000) ? null : "التالي لم يبدأ: " + (_currentVideo?.Title ?? "لا شيء") + " " + _mp.State;
            });
            A("P-NEXT-GROUP-OFF", "آخر فيديو متاح في المحاضرة والخيار مغلق: لا انتقال إلى المحاضرة التالية", () =>
            {
                Reset(); _settings.AutoPlayNext = true; _settings.ContinueToNextGroup = false;
                PlayVideo(g1, t2, 0);
                if (!Playing(t2)) return "لم يعمل: " + _mp.State;
                Until(() => t2.Watched, 15_000);
                Until(() => false, 1500);
                return t2.Watched && !ReferenceEquals(_currentVideo, t3) ? null : $"watched={t2.Watched} current={_currentVideo?.Title}";
            });
            A("P-NEXT-GROUP-ON", "الخيار مفعّل: بعد آخر فيديو متاح (والمفقود يُتخطّى) يبدأ أول فيديو في المحاضرة التالية", () =>
            {
                Reset(); _settings.AutoPlayNext = true; _settings.ContinueToNextGroup = true;
                PlayVideo(g1, t2, 0);
                if (!Playing(t2)) return "لم يعمل: " + _mp.State;
                return Playing(t3, 25_000) && ReferenceEquals(_currentGroup, g2) ? null : "لم ينتقل: " + (_currentVideo?.Title ?? "لا شيء");
            });
            A("P-REPEAT-LECTURE", "«كرّر المحاضرة»: بعد آخر فيديو متاح يعود إلى أولها ويتخطّى المفقود", () =>
            {
                Reset(); _settings.AutoPlayNext = false; SetRepeatMode(2, announce: false);
                try
                {
                    PlayVideo(g1, t2, 0);
                    if (!Playing(t2)) return "لم يعمل: " + _mp.State;
                    return Playing(t1, 25_000) ? null : "لم يعد إلى الأول: " + (_currentVideo?.Title ?? "لا شيء");
                }
                finally { SetRepeatMode(0, announce: false); }
            });
            A("P-SEEK", "التقديم والترجيع داخل حدود المدة (ولا وقت سالبًا)", () =>
            {
                Reset(); _settings.AutoPlayNext = false;
                PlayVideo(g2, t3, 0);
                if (!Playing(t3) || !Until(() => _mp.IsSeekable && _mp.Length > 0, 5000)) return "لم يعمل أو لا يقبل التقديم";
                SeekBy(30_000);
                if (!Until(() => _mp.Time > 25_000, 5000)) return "التقديم 30 ثانية لم يُنفَّذ: " + _mp.Time;
                SeekBy(-5000); SeekBy(-120_000);
                if (!Until(() => _mp.Time < 5000, 5000) || _mp.Time < 0) return "الترجيع تجاوز البداية: " + _mp.Time;
                SeekBy(600_000);
                Until(() => _mp.Time > 50_000, 3000);
                return _mp.Time <= _mp.Length ? null : $"time={_mp.Time} len={_mp.Length} state={_mp.State}";
            });
            A("P-VOLUME", "الصوت يتوقف عند 200%، ورفع الصوت يلغي الكتم", () =>
            {
                SetVolume(500);
                if (_settings.Volume != MaxVolume) return "الصوت " + _settings.Volume;
                if (!_muted) ToggleMute();
                SetVolume(50);
                return !_muted && _settings.Volume == 50 ? null : $"muted={_muted} volume={_settings.Volume}";
            });
            A("P-STOP-92", "الإيقاف بعد 92% من الفيديو يعلّمه «شوهد»", () =>
            {
                Reset(); _settings.AutoPlayNext = false;
                PlayVideo(g2, t3, 56_500);
                if (!Until(() => ReferenceEquals(_currentVideo, t3) && _mp.State == VLCState.Playing && _mp.Time > 56_000, 20_000)) return $"لم يبدأ من 56 ثانية: {_mp.State} {_mp.Time}";
                StopPlayback();
                return t3.Watched ? null : $"لم يُعلَّم: pos={t3.LastPositionMs}";
            });
            A("P-PAUSE-SPAM", "تشغيل وإيقاف 40 مرة متتالية بلا تعليق", () =>
            {
                Reset();
                PlayVideo(g2, t3, 0);
                if (!Playing(t3)) return "لم يعمل";
                for (int i = 0; i < 40; i++) { TogglePlay(); Application.DoEvents(); }
                if (!Until(() => _mp.State is VLCState.Playing or VLCState.Paused, 5000)) return "حالة غير مستقرة: " + _mp.State;
                // بعد 40 ضغطة متلاحقة قد يستقر المشغّل على التشغيل أو على الإيقاف المؤقت (الحالة تتغيّر بلا تزامن): المطلوب أنه غير عالق — ضغطة تعيده للتشغيل
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    Until(() => false, 400);
                    if (_mp.State == VLCState.Paused) TogglePlay();
                    long at = _mp.Time;
                    if (Until(() => _mp.State == VLCState.Playing && _mp.Time > at + 300, 4000)) return null;
                }
                return $"لم يكمل التشغيل: {_mp.State} {_mp.Time}";
            });
            A("P-SLEEP-PLAYING", "مؤقت النوم يوقف التشغيل عند موعده", () =>
            {
                Reset();
                PlayVideo(g2, t3, 0);
                if (!Playing(t3)) return "لم يعمل";
                _sleepAtUtc = DateTime.UtcNow.AddSeconds(-1);
                SleepTick();
                return Until(() => _mp.State != VLCState.Playing, 5000) && _sleepAtUtc == null ? null : $"ما زال يعمل: {_mp.State}";
            });
            A("P-BOOKMARK", "علامة أثناء التشغيل تُحفظ بموضعها", () =>
            {
                Reset();
                PlayVideo(g2, t3, 0);
                if (!Playing(t3) || !Until(() => _mp.Time > 1000, 5000)) return "لم يعمل";
                int before = t3.Bookmarks.Count;
                AddBookmark(false);
                bool ok = t3.Bookmarks.Count == before + 1 && t3.Bookmarks[^1].TimeMs > 500;
                t3.Bookmarks.Clear();
                return ok ? null : "العلامة لم تُضف";
            });
            A("P-MOVE-PLAYING", "نقل الفيديو الشغال إلى محاضرة أخرى: «التالي» يتبع محاضرته الجديدة", () =>
            {
                Reset();
                PlayVideo(g1, t1, 0);
                if (!Playing(t1)) return "لم يعمل";
                MoveVideoToGroup(t1, g2);
                bool ok = ReferenceEquals(_currentGroup, g2) && g2.Videos.Contains(t1) && !g1.Videos.Contains(t1);
                StopPlaybackCore(clearCurrent: true);
                g2.Videos.Remove(t1); g1.Videos.Insert(0, t1); RebuildTree();
                return ok ? null : "المحاضرة الحالية لم تتحدّث";
            });
            A("P-TAB-SAME", "تشغيل المحتوى نفسه مرتين: تبويب واحد", () =>
            {
                Reset(); CloseAllTabs();
                PlayVideo(g2, t3, 0);
                if (!Playing(t3)) return "لم يعمل";
                int n = _tabs.Count;
                PlayVideo(g2, t3, 0);
                Until(() => _mp.State == VLCState.Playing, 10_000);
                return n == 1 && _tabs.Count == 1 ? null : $"التبويبات {n} ثم {_tabs.Count}";
            });
            A("P-TAB-MISSING", "تبويب لدورة حُذفت: النقر عليه يغلقه", () =>
            {
                Reset(); CloseAllTabs();
                PlayVideo(course2.Groups[0], t4, 0);
                if (!Playing(t4)) return "لم يعمل";
                PlayVideo(g2, t3, 0);
                if (!Playing(t3) || _tabs.Count != 2) return "لم يُفتح تبويبان: " + _tabs.Count;
                int i = _tabs.FindIndex(t => t.Ref == course2.Id);
                _library.Courses.Remove(course2); RebuildTree();
                ActivateTab(i);
                bool closed = Until(() => _tabs.All(t => t.Ref != course2.Id), 5000);
                _library.Courses.Add(course2); RebuildTree();
                return closed ? null : "التبويب بقي";
            });
            A("P-TAB-CTRLW-EMPTY", "Ctrl+W بلا تبويبات لا يسبب خطأ", () =>
            {
                Reset(); CloseAllTabs();
                HandleTabKeys(Keys.Control | Keys.W);
                return _tabs.Count == 0 ? null : "ظهر تبويب";
            });
            A("P-TAB-LIMIT", "التبويب الثالث عشر يغلق أول تبويب ويبقى العدد 12", () =>
            {
                Reset(); CloseAllTabs(); _settings.AutoPlayNext = false;
                var extra = new List<Course>();
                try
                {
                    for (int i = 0; i < 13; i++)
                    {
                        var v = Tone("حد " + i, 2);
                        var c = new Course { Id = "lim" + i, Name = "حد " + i, Groups = { new LectureGroup { Id = "limg" + i, Name = "م", Videos = { v } } } };
                        extra.Add(c); _library.Courses.Add(c);
                    }
                    RebuildTree();
                    for (int i = 0; i < 13; i++)
                    {
                        PlayVideo(extra[i].Groups[0], extra[i].Groups[0].Videos[0], 0);
                        if (!Until(() => _tabs.Any(t => t.Ref == extra[i].Id), 8000)) return "لم يُفتح تبويب للعنصر " + i;
                        if (i == 11 && _tabs.Count != 12) return "عند 12 عنصرًا: " + _tabs.Count;
                    }
                    return _tabs.Count == 12 && _tabs.All(t => t.Ref != extra[0].Id) && _tabs.Any(t => t.Ref == extra[12].Id) ? null : $"العدد {_tabs.Count}، الأول باقٍ={_tabs.Any(t => t.Ref == extra[0].Id)}";
                }
                finally
                {
                    StopPlaybackCore(clearCurrent: true); CloseAllTabs();
                    foreach (var c in extra) _library.Courses.Remove(c);
                    RebuildTree();
                }
            });
            A("P-DELETE-PLAYING", "حذف الفيديو وهو يعمل: يتوقف التشغيل ثم يُحذف", () =>
            {
                Reset(); CloseAllTabs();
                PlayVideo(course2.Groups[0], t4, 0);
                if (!Playing(t4)) return "لم يعمل";
                SelectItem(t4);
                Dialogs.SmokeAnswer = true;
                try { DeleteSelected(); } finally { Dialogs.SmokeAnswer = null; }
                bool stopped = Until(() => _currentVideo == null && _mp.State != VLCState.Playing, 5000);
                bool gone = !_library.AllVideos.Contains(t4);
                return stopped && gone ? null : $"stopped={stopped} gone={gone} state={_mp.State}";
            });
            A("P-DELETE-COURSE-PLAYING", "حذف الدورة وفيديو منها يعمل: يتوقف ثم تُحذف", () =>
            {
                Reset(); CloseAllTabs();
                PlayVideo(g2, t3, 0);
                if (!Playing(t3)) return "لم يعمل";
                SelectItem(course);
                Dialogs.SmokeAnswer = true;
                try { DeleteSelected(); } finally { Dialogs.SmokeAnswer = null; }
                bool stopped = Until(() => _currentVideo == null && _mp.State != VLCState.Playing, 5000);
                bool gone = _library.Courses.All(c => c.Id != "pc");
                return stopped && gone ? null : $"stopped={stopped} gone={gone} state={_mp.State}";
            });
        }
        finally
        {
            StopPlaybackCore(clearCurrent: true); CloseAllTabs();
            _settings.AutoPlayNext = oldAuto; _settings.ContinueToNextGroup = oldCont; SetRepeatMode(oldRepeat, announce: false);
            SetVolume(oldVolume); if (_muted != oldMuted) ToggleMute();
            _sleepAtUtc = null;
            _library.Courses.RemoveAll(c => c.Id is "pc" or "pc2" || c.Id.StartsWith("lim"));
            _undo.Clear(); _deletedKeys.Clear(); _library.Deleted.Clear(); _library.Kept.Clear();
            RebuildTree();
        }
    }
}
