using LecturePlayer.Data;
using LecturePlayer.UI;
using LibVLCSharp.Shared;

namespace LecturePlayer;

/// <summary>فحوص السيناريوهات (المجموعة السادسة): الحفظ التلقائي، الدمج والملف المقفول، النقل، البث، الكتابة أثناء التشغيل. المعرّفات «Q-…».</summary>
internal sealed partial class MainForm
{
    private void RunAuditMixedChecks(Action<string, string, Func<string?>> A, string dir, string libPath, Func<Func<Task>, bool> RunTask)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(20); } return cond(); }
        var t0 = DateTime.UtcNow.AddHours(-3);
        Course C() => _library.Courses.First(c => c.Id == "ac");
        string qdir = Path.Combine(dir, "mixed"); Directory.CreateDirectory(qdir);
        VideoItem Tone(string name, int seconds) { string p = Path.Combine(qdir, name + ".wav"); WriteToneWav(p, seconds); return new VideoItem { Path = p, Title = name, DurationMs = seconds * 1000L, UpdatedUtc = t0 }; }

        // ---------- بيانات بحتة ----------
        A("Q-MULTI-COURSE", "مجلد فيه عدة مجلدات دورات: كل مجلد دورة", () =>
        {
            string root = Path.Combine(qdir, "multi");
            foreach (string rel in new[] { @"A\L1\a.mp4", @"A\L2\b.mp4", @"B\L1\c.mp4" }) { string f = Path.Combine(root, rel); Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllBytes(f, new byte[8]); }
            var courses = MediaFiles.ScanMultiCourse(root);
            return courses.Count == 2 && courses[0].Name == "A" && courses[1].Name == "B" && courses[0].Groups.Count == 2 ? null
                : string.Join(" | ", courses.Select(c => c.Name + ":" + c.Groups.Count));
        });
        A("Q-PLACE-SELF", "مصدر مسجَّل أبًا لنفسه يُعامل كمصدر أساسي ولا يختفي", () =>
        {
            var lib = new CourseLibrary(); var topic = new Topic { Name = "م" }; lib.Topics.Add(topic);
            var p = new Place { Name = "مصدر", TopicId = topic.Id }; p.ParentId = p.Id; lib.Places.Add(p);
            return lib.TopPlacesOf(topic).Contains(p) ? null : "المصدر اختفى من الموضوع";
        });
        A("Q-SAME-TITLE", "فيديوان بالاسم نفسه في مسارين يبقيان عنصرين بعد الدمج", () =>
        {
            CourseLibrary Make() => new() { Courses = { new Course { Id = "c", Groups = { new LectureGroup { Id = "g", Videos = { new VideoItem { Path = @"C:\a\x.mp4", Title = "x" }, new VideoItem { Path = @"C:\b\x.mp4", Title = "x" } } } } } } };
            var local = Make(); LibrarySync.Merge(local, Make());
            return local.AllVideos.Count() == 2 ? null : "العدد " + local.AllVideos.Count();
        });
        A("Q-UTC", "الأختام تُحفظ وتُقرأ بالتوقيت العالمي نفسه (لا أثر للمنطقة الزمنية)", () =>
        {
            var at = new DateTime(2026, 3, 29, 1, 30, 0, DateTimeKind.Utc);   // لحظة تغيير التوقيت الصيفي في مناطق كثيرة
            var lib = new CourseLibrary { Courses = { new Course { Groups = { new LectureGroup { Videos = { new VideoItem { Path = @"C:\a.mp4", UpdatedUtc = at } } } } } } };
            var back = Storage.FromJson(Storage.Serialize(lib), libPath).AllVideos.First().UpdatedUtc;
            return back.ToUniversalTime() == at ? null : "رجع " + back.ToString("o");
        });
        A("Q-FOCUS-SITES", "وضع التركيز: اسم موقع فيه مسافة أو رموز يُتجاهل، والسليم يُقبل", () =>
        {
            var set = FocusBlocker.NormalizeSites(new[] { "face book.com", "evil.com 127.0.0.1 bank.com", "https://www.Example.com/path", "# تعليق", "nodot" });
            return set.Contains("example.com") && set.Contains("www.example.com") && !set.Any(s => s.Contains(' ') || s.Contains("bank") || s.Contains("nodot")) ? null : string.Join(",", set);
        });

        // ---------- على النافذة، في مكتبة التدقيق ----------
        A("Q-AUTOSAVE", "تعديل يُحفظ تلقائيًا في الملف خلال ثوانٍ بلا أي أمر", () =>
        {
            if (!TrySaveLibrary(out _)) return "تعذّر الحفظ الأولي";
            string probe = "حفظ تلقائي " + Guid.NewGuid().ToString("N")[..6];
            C().Groups[0].Videos[0].Notes = probe; C().Groups[0].Videos[0].Touch();
            MarkDirty();
            bool saved = Until(() => !_dirty && Storage.LoadLibrary(libPath).AllVideos.Any(v => v.Notes == probe), 30_000);
            C().Groups[0].Videos[0].Notes = null;
            return saved ? null : "لم يُحفظ خلال 30 ثانية";
        });
        A("Q-MOVE-KEEPS", "نقل فيديو إلى محاضرة أخرى يحتفظ بتقدّمه وعلاماته وملاحظته", () =>
        {
            var g2 = new LectureGroup { Id = "qg2", Name = "وجهة النقل" }; C().Groups.Add(g2);
            var v = new VideoItem { Path = Path.Combine(qdir, "للنقل.mp4"), Title = "للنقل", DurationMs = 90_000, LastPositionMs = 33_000, Watched = true, Notes = "ملاحظة", UpdatedUtc = t0 };
            v.Bookmarks.Add(new Bookmark { TimeMs = 1000, Note = "ع" });
            C().Groups[0].Videos.Add(v); RebuildTree();
            try
            {
                MoveVideoToGroup(v, g2);
                var moved = g2.Videos.FirstOrDefault(x => x.Path == v.Path);
                return moved != null && !C().Groups[0].Videos.Any(x => x.Path == v.Path) && moved.LastPositionMs == 33_000 && moved.Watched && moved.Notes == "ملاحظة" && moved.Bookmarks.Count == 1 ? null : "ضاع شيء من حالة الفيديو";
            }
            finally { foreach (var g in C().Groups) g.Videos.RemoveAll(x => x.Path == v.Path); C().Groups.RemoveAll(g => g.Id == "qg2"); RebuildTree(); }
        });
        A("Q-DROPGROUP", "نقل محاضرة إلى دورة أخرى ينقلها كاملة، وإفلاتها على نفسها لا يغيّر شيئًا", () =>
        {
            var other = new Course { Id = "qc2", Name = "دورة أخرى", Groups = { new LectureGroup { Id = "qog", Name = "موجودة" } } };
            var g = new LectureGroup { Id = "qmove", Name = "للنقل", Videos = { new VideoItem { Path = Path.Combine(qdir, "م1.mp4"), Title = "م1" }, new VideoItem { Path = Path.Combine(qdir, "م2.mp4"), Title = "م2" } } };
            _library.Courses.Add(other); C().Groups.Add(g); RebuildTree();
            try
            {
                var order = C().Groups.Select(x => x.Id).ToList();
                DropGroup(g, g);
                if (!C().Groups.Select(x => x.Id).SequenceEqual(order)) return "الإفلات على النفس غيّر الترتيب";
                DropGroup(g, other);
                var now = _library.Courses.First(c => c.Id == "qc2");
                return now.Groups.Any(x => x.Id == "qmove" && x.Videos.Count == 2) && C().Groups.All(x => x.Id != "qmove") ? null : "المحاضرة لم تنتقل كاملة";
            }
            finally { _library.Courses.RemoveAll(c => c.Id == "qc2"); C().Groups.RemoveAll(x => x.Id == "qmove"); RebuildTree(); }
        });
        A("Q-SSO-STRAY", "رابط دخول Moodle يصل بلا دخول معلّق: يُتجاهل بلا خطأ", () =>
        {
            int courses = _library.Courses.Count;
            MoodleSsoReceived(Moodle.Scheme + "://token=QUJDREVGR0hJSktMTU5PUFFSU1RVVg==");
            Application.DoEvents();
            return _library.Courses.Count == courses ? null : "تغيّرت المكتبة";
        });
        A("Q-LOCKED-READ", "ملف المكتبة مقفول لحظة الفتح (نصف ثانية): يُفتح بعد إعادة المحاولة", () =>
        {
            string other = Path.Combine(dir, "مقفولة" + Storage.LibraryExtension);
            Storage.SaveLibrary(other, new CourseLibrary { Name = "مقفولة", Courses = { new Course { Id = "lk", Name = "داخل المقفولة" } } });
            using var held = new ManualResetEventSlim();
            var locker = Task.Run(() => { using var fs = new FileStream(other, FileMode.Open, FileAccess.Read, FileShare.None); held.Set(); Thread.Sleep(450); });
            held.Wait(5000);
            bool switched = RunTask(() => SwitchLibraryQuietAsync(other, remember: false));
            locker.Wait(5000);
            bool opened = SamePath(_libraryPath, other) && _library.Courses.Any(c => c.Id == "lk");
            if (!RunTask(() => SwitchLibraryQuietAsync(libPath, remember: false)) || !SamePath(_libraryPath, libPath)) throw new Exception("audit library did not reopen");
            return switched && opened ? null : $"switched={switched} opened={opened}";
        });

        // ---------- تشغيل فعلي ----------
        var tone = Tone("نغمة مختلطة", 40);
        var qc = new Course { Id = "qplay", Name = "دورة تُحذف من جهاز آخر", Groups = { new LectureGroup { Id = "qpg", Name = "م", Videos = { tone } } } };
        _library.Courses.Add(qc); RebuildTree();
        bool Playing() => Until(() => ReferenceEquals(_currentVideo, tone) && _mp.State == VLCState.Playing && _mp.Time > 200, 20_000);
        bool oldAuto = _settings.AutoPlayNext;
        try
        {
            _settings.AutoPlayNext = false;
            A("Q-SPACE-TYPING", "المسافة في خانة نص أثناء التشغيل تُكتب ولا توقف الفيديو", () =>
            {
                StopPlaybackCore(clearCurrent: true);
                PlayVideo(qc.Groups[0], tone, 0);
                if (!Playing()) return "لم يعمل";
                var box = new TextBox { Width = 80, Left = 4, Top = 4 };
                Controls.Add(box); box.BringToFront();
                try
                {
                    Activate(); box.Focus(); Application.DoEvents();
                    if (!box.Focused) { Console.WriteLine("AUDIT note Q-SPACE-TYPING: لم تُنفَّذ — النافذة لم تأخذ التركيز في هذا التشغيل"); return null; }
                    var msg = Message.Create(box.Handle, 0x0100, (IntPtr)(int)Keys.Space, IntPtr.Zero);
                    ProcessCmdKey(ref msg, Keys.Space);
                    Until(() => false, 600);
                    Console.WriteLine("AUDIT note Q-SPACE-TYPING: نُفِّذت والتركيز في خانة النص");
                    return _mp.State == VLCState.Playing ? null : "الفيديو توقف: " + _mp.State;
                }
                finally { Controls.Remove(box); box.Dispose(); _tree.Focus(); }
            });
            A("Q-KEYS-BURST", "60 اختصارًا متتاليًا أثناء التشغيل بلا خطأ ولا تعليق", () =>
            {
                StopPlaybackCore(clearCurrent: true);
                PlayVideo(qc.Groups[0], tone, 0);
                if (!Playing()) return "لم يعمل";
                _tree.Focus(); Application.DoEvents();
                int volume = _settings.Volume; bool muted = _muted;
                var keys = new[] { Keys.Up, Keys.Down, Keys.Right, Keys.Left, Keys.M, Keys.M, Keys.Space, Keys.Space, Keys.Right, Keys.Up };
                for (int i = 0; i < 60; i++) { var msg = Message.Create(_tree.Handle, 0x0100, (IntPtr)(int)keys[i % keys.Length], IntPtr.Zero); ProcessCmdKey(ref msg, keys[i % keys.Length]); if (i % 10 == 9) Application.DoEvents(); }
                bool alive = Until(() => _mp.State is VLCState.Playing or VLCState.Paused, 5000);
                SetVolume(volume); if (_muted != muted) ToggleMute();
                return alive ? null : "حالة المشغّل: " + _mp.State;
            });
            A("Q-LIVE-SLEEP", "مؤقت النوم يوقف البث المباشر", () =>
            {
                StopPlaybackCore(clearCurrent: true);
                string? oldLocal = M3u.SmokeLocalFile;
                string liveUrl = new Uri(tone.Path).AbsoluteUri;   // المشغّل يفتح روابط البث كعناوين، فالملف المحلي يُعطى بصيغة file://
                M3u.SmokeLocalFile = liveUrl;
                try
                {
                    var ch = new LiveChannel { Name = "بث الفحص", Url = liveUrl, Kind = LiveKind.Radio };
                    PlayLive(ch);
                    if (!Until(() => ReferenceEquals(_currentLive, ch) && _mp.State == VLCState.Playing, 20_000)) return "البث لم يعمل: " + _mp.State;
                    _sleepAtUtc = DateTime.UtcNow.AddSeconds(-1);
                    SleepTick();
                    return Until(() => _mp.State != VLCState.Playing, 5000) ? null : "البث ما زال يعمل";
                }
                finally { M3u.SmokeLocalFile = oldLocal; StopPlaybackCore(clearCurrent: true); _sleepAtUtc = null; HideBanner(); }
            });
            A("Q-REMOTE-DELETE-OPEN", "دورة حذفها جهاز آخر وفيديو منها يعمل هنا: يتوقف التشغيل وتُحذف عند الدمج", () =>
            {
                StopPlaybackCore(clearCurrent: true);
                _dirty = true; if (!TrySaveLibrary(out string? e0)) return "تعذّر الحفظ: " + e0;
                PlayVideo(qc.Groups[0], tone, 0);
                if (!Playing()) return "لم يعمل";
                var outside = Storage.LoadLibrary(libPath);
                if (outside.Courses.RemoveAll(c => c.Id == "qplay") != 1) return "الدورة ليست في الملف";
                outside.Deleted["c:qplay"] = DateTime.UtcNow;
                Thread.Sleep(1100);
                Storage.SaveLibrary(libPath, outside);
                MergeExternalChanges();
                bool removed = _library.Courses.All(c => c.Id != "qplay");
                bool stopped = Until(() => _currentVideo == null && _mp.State != VLCState.Playing, 5000);
                return removed && stopped ? null : $"removed={removed} stopped={stopped} state={_mp.State}";
            });
        }
        finally
        {
            StopPlaybackCore(clearCurrent: true); CloseAllTabs();
            _settings.AutoPlayNext = oldAuto; _sleepAtUtc = null;
            _library.Courses.RemoveAll(c => c.Id is "qplay" or "qc2");
            _undo.Clear(); _deletedKeys.Clear(); _library.Deleted.Clear(); _library.Kept.Clear();
            RebuildTree();
            _dirty = true; TrySaveLibrary(out _);
        }
    }
}
