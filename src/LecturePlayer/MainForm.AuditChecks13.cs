using LecturePlayer.Data;
using LecturePlayer.UI;
using LibVLCSharp.Shared;

namespace LecturePlayer;

/// <summary>
/// فحوص «فتح باستخدام ← مسار» (المعرّف X-): الملف غير الموجود في المكتبة يعمل مؤقتًا — لا مكتبة تُطلب ولا تُنشأ،
/// ولا يُضاف إلى المكتبة شيء، ولا يُكتب في ملفها ولا في تبويباتها ولا في سجل المذاكرة. كلها على مكتبة التدقيق المؤقتة وملفات نغمة مولَّدة.
/// </summary>
internal sealed partial class MainForm
{
    private void RunTempPlayChecks(Action<string, string, Func<string?>> A, string dir, string libPath, Func<Func<Task>, bool> RunTask)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(20); } return cond(); }
        string xdir = Path.Combine(dir, "مجلد خارجي"); Directory.CreateDirectory(xdir);
        string Tone(string name, int seconds) { string p = Path.Combine(xdir, name + ".wav"); WriteToneWav(p, seconds); return p; }
        bool PlayingTemp(string f, int ms = 20_000) => Until(() => _currentVideo is { } v && SamePath(v.Path, f) && IsTemp(v) && _mp.State == VLCState.Playing && _mp.Time > 200, ms);
        bool InLibrary(string f) => _library.AllVideos.Any(v => SamePath(v.Path, f));
        void Reset() { StopPlaybackCore(clearCurrent: true); CloseAllTabs(); _tempGroup.Videos.Clear(); _tempItems.Clear(); _tempOpenedTick = -100_000; HideBanner(); Application.DoEvents(); }
        // دورة المقارنة كما هي في المكتبة الآن (التراجع يستبدل كائنات المكتبة)
        Course LibC() => _library.Courses.First(c => c.Id == "xc");

        if (!SamePath(_libraryPath, libPath) && !RunTask(() => SwitchLibraryQuietAsync(libPath, remember: false))) throw new Exception("audit library did not reopen");
        bool oldAuto = _settings.AutoPlayNext; int oldRepeat = _settings.RepeatMode;
        // دورة من المكتبة للمقارنة: ملفها يعمل من المكتبة لا مؤقتًا
        string libFile = Path.Combine(dir, "مجلد المكتبة", "من المكتبة.wav"); Directory.CreateDirectory(Path.GetDirectoryName(libFile)!); WriteToneWav(libFile, 20);
        var libCourse = new Course { Id = "xc", Name = "دورة فحص الفتح", Groups = { new LectureGroup { Id = "xg", Name = "م", Videos = { new VideoItem { Path = libFile, Title = "من المكتبة", DurationMs = 20_000 } } } } };
        try
        {
            _settings.AutoPlayNext = false; SetRepeatMode(0, announce: false);
            _library.Courses.Add(libCourse); RebuildTree();

            A("X-01", "«فتح باستخدام» لملف ليس في المكتبة: يعمل مؤقتًا، ولا يُضاف، ولا يُكتب عنه شيء في المكتبة ولا في تبويباتها", () =>
            {
                Reset();
                string f = Tone("masar-temp-x01", 20);
                _dirty = true; if (!TrySaveLibrary(out string? e0)) return "تعذّر الحفظ: " + e0;
                string? lastVideo = _library.LastVideoPath, lastGroup = _library.LastGroupId;
                int courses = _library.Courses.Count, videos = _library.AllVideos.Count(), tabs = _tabs.Count, asked = ChooserRequests;
                DateTime stamp = File.GetLastWriteTimeUtc(libPath);
                _dirty = false; _positionDirty = false;
                OpenExternalFiles(new[] { f });
                if (_dirty) return "بدء التشغيل المؤقت علّم المكتبة «تغيّرت»";
                if (!PlayingTemp(f)) return "لم يعمل مؤقتًا: " + _mp.State;
                var v = _currentVideo!;
                if (!ReferenceEquals(_currentGroup, _tempGroup)) return "يعمل من مجموعة غير قائمة التشغيل المؤقت";
                // الموضع الدوري (كل 5 ثوانٍ) والموضع عند الإيقاف وتغيّر المدة: في الذاكرة فقط
                if (!Until(() => v.LastPositionMs > 0, 9000)) return "الموضع لم يُسجَّل في الذاكرة";
                if (_positionDirty) return "الموضع الدوري علّم المكتبة للحفظ";
                _dirty = false; SaveCurrentPosition();
                if (_dirty) return "حفظ الموضع علّم المكتبة «تغيّرت»";
                v.DurationMs = 0; OnLengthChanged(_mp.Length);
                if (_dirty) return "تغيّر المدة علّم المكتبة «تغيّرت»";
                if (InLibrary(f) || _library.Courses.Count != courses || _library.AllVideos.Count() != videos) return "أُضيف الملف إلى المكتبة";
                if (_library.LastVideoPath != lastVideo || _library.LastGroupId != lastGroup) return "«آخر ما كان يعمل» في المكتبة تغيّر إلى المقطع المؤقت";
                if (Storage.Serialize(_library).Contains("masar-temp-x01")) return "اسم المقطع ظهر في بيانات المكتبة";
                if (CurrentItemTab() != null || _tabs.Count != tabs) return "فُتح للمقطع المؤقت تبويب (التبويبات تُحفظ مع المكتبة)";
                if (ChooserRequests != asked) return "طُلب فتح مكتبة أو إنشاؤها";
                if (File.GetLastWriteTimeUtc(libPath) != stamp) return "ملف المكتبة كُتب أثناء التشغيل المؤقت";
                if (!Text.Contains(TempGroupName)) return "العنوان لا يبيّن أن التشغيل مؤقت: " + Text;
                if (_notesBox.Enabled) return "خانة الملاحظات مفعّلة لمقطع لا تُحفظ ملاحظاته";
                // فتح الملف نفسه مرة ثانية وهو يعمل: لا إعادة تحميل
                var media = _currentMedia; _tempOpenedTick = -100_000;
                OpenExternalFiles(new[] { f });
                return ReferenceEquals(_currentMedia, media) && ReferenceEquals(_currentVideo, v) ? null : "فتح الملف نفسه ثانية أعاد تحميله";
            });

            A("X-02", "الملف الموجود في المكتبة يعمل منها بعلاماته وتقدّمه، لا مؤقتًا", () =>
            {
                Reset();
                var libVideo = LibC().Groups[0].Videos[0];
                libVideo.LastPositionMs = 0; libVideo.Watched = false;
                OpenExternalFiles(new[] { libFile });
                if (!Until(() => ReferenceEquals(_currentVideo, libVideo) && _mp.State == VLCState.Playing && _mp.Time > 200, 20_000)) return "لم يعمل من المكتبة";
                return !IsTemp(libVideo) && ReferenceEquals(_currentGroup, LibC().Groups[0]) && _tempGroup.Videos.Count == 0 && _library.LastVideoPath == libVideo.Path ? null : "عومل ملف المكتبة مقطعًا مؤقتًا";
            });

            A("X-03", "عدة ملفات معًا: قائمة تشغيل مؤقتة، و«التالي» و«السابق» داخلها، وآخرها لا ينتقل إلى المكتبة", () =>
            {
                Reset();
                string f1 = Tone("قائمة 1", 20), f2 = Tone("قائمة 2", 20);
                int videos = _library.AllVideos.Count();
                OpenExternalFiles(new[] { f1, f2 });
                if (!PlayingTemp(f1)) return "الأول لم يعمل";
                if (_tempGroup.Videos.Count != 2) return "القائمة المؤقتة فيها " + _tempGroup.Videos.Count;
                PlayNext(auto: false);
                if (!PlayingTemp(f2)) return "«التالي» لم ينتقل إلى الثاني";
                PlayNext(auto: false);
                Until(() => false, 300);
                if (_currentVideo == null || !SamePath(_currentVideo.Path, f2)) return "«التالي» بعد آخر ملف خرج من القائمة المؤقتة";
                PlayPrevious();                                   // بعد 5 ثوانٍ من المقطع «السابق» يعيده من أوله أولًا
                if (!PlayingTemp(f1, 3000)) PlayPrevious();
                if (!PlayingTemp(f1)) return "«السابق» لم يعد إلى الأول";
                return _library.AllVideos.Count() == videos ? null : "أُضيف إلى المكتبة";
            });

            A("X-04", "ملفات تصل متتابعة في لحظات (تحديد عدة ملفات في ويندوز) تلحق بالقائمة ولا تقطع ما يعمل؛ وفتح لاحق يبدأ قائمة جديدة", () =>
            {
                Reset();
                string f1 = Tone("دفعة 1", 20), f2 = Tone("دفعة 2", 20), f3 = Tone("لاحق", 20);
                OpenExternalFiles(new[] { f1 });
                var first = _currentVideo;
                OpenExternalFiles(new[] { f2 });   // خلال لحظات
                if (!ReferenceEquals(_currentVideo, first) || first == null || !SamePath(first.Path, f1)) return "الملف الثاني قطع الأول";
                if (_tempGroup.Videos.Count != 2) return "القائمة فيها " + _tempGroup.Videos.Count + " بدل 2";
                if (!PlayingTemp(f1)) return "الأول لم يعمل";
                _tempOpenedTick = -100_000;        // فتح بعد مدة
                OpenExternalFiles(new[] { f3 });
                if (!PlayingTemp(f3)) return "الفتح اللاحق لم يعمل";
                return _tempGroup.Videos.Count == 1 ? null : "الفتح اللاحق لم يبدأ قائمة جديدة: " + _tempGroup.Videos.Count;
            });

            A("X-05", "علامة على مقطع مؤقت: الرفض لا يضيف شيئًا، والموافقة تضيفه إلى المكتبة والتشغيل مستمر والعلامة عليه", () =>
            {
                Reset();
                string f = Tone("للعلامة", 20);
                int courses = _library.Courses.Count;
                try
                {
                    OpenExternalFiles(new[] { f });
                    if (!PlayingTemp(f)) return "لم يعمل";
                    var v = _currentVideo!; var media = _currentMedia;
                    Dialogs.SmokeAnswer = false;
                    AddBookmark(false);
                    if (v.Bookmarks.Count != 0 || !IsTemp(v) || InLibrary(f) || _library.Courses.Count != courses) return "أُضيف شيء بلا موافقة";
                    AddReviewBookmark();
                    if (v.Bookmarks.Count != 0 || InLibrary(f)) return "علامة المراجعة أضافت شيئًا بلا موافقة";
                    Dialogs.SmokeAnswer = true;
                    AddBookmark(false);
                    if (IsTemp(v) || !ReferenceEquals(_currentVideo, v)) return "بعد الموافقة ما زال مؤقتًا أو تغيّر المعروض";
                    var g = _library.FindGroupOf(v);
                    if (g == null || !ReferenceEquals(_currentGroup, g)) return "لم يُضف إلى المكتبة";
                    if (_library.FindCourseOf(g)?.Name != "مجلد خارجي") return "أُضيف في مكان غير متوقع: " + _library.FindCourseOf(g)?.Name;
                    if (v.Bookmarks.Count != 1) return "العلامة لم توضع: " + v.Bookmarks.Count;
                    if (!ReferenceEquals(_currentMedia, media) || _mp.State != VLCState.Playing) return "التشغيل انقطع عند الإضافة";
                    return _library.LastVideoPath == v.Path && _tempGroup.Videos.Count == 0 ? null : "حالة المكتبة بعد الإضافة غير مكتملة";
                }
                finally
                {
                    Dialogs.SmokeAnswer = null;
                    StopPlaybackCore(clearCurrent: true);
                    foreach (var c in _library.Courses) foreach (var g in c.Groups) g.Videos.RemoveAll(x => SamePath(x.Path, f));
                    _library.Courses.RemoveAll(c => c.Name == "مجلد خارجي");
                    _undo.Clear(); RebuildTree();
                }
            });

            A("X-06", "دمج تغييرات جهاز آخر، والتراجع، لا يغلقان المقطع المؤقت", () =>
            {
                Reset();
                string f = Tone("أثناء الدمج", 20);
                OpenExternalFiles(new[] { f });
                if (!PlayingTemp(f)) return "لم يعمل";
                var v = _currentVideo;
                _dirty = true; if (!TrySaveLibrary(out string? e0)) return "تعذّر الحفظ: " + e0;
                _libraryStampUtc = DateTime.MinValue;   // كأن الملف تغيّر من جهاز آخر
                MergeExternalChanges();
                if (!ReferenceEquals(_currentVideo, v) || _mp.State != VLCState.Playing) return "الدمج أغلق المقطع المؤقت";
                Checkpoint("فحص");
                UndoLast();
                Until(() => false, 200);
                return ReferenceEquals(_currentVideo, v) && IsTemp(v) && _mp.State == VLCState.Playing ? null : "التراجع أغلق المقطع المؤقت";
            });

            A("X-07", "سجل المذاكرة: فيديو المكتبة يُحسب، والمقطع المؤقت لا يُحسب ولا تُكتب مشاهدته", () =>
            {
                Reset();
                if (_journal == null) return "لا سجل لمكتبة التدقيق";
                string f = Tone("masar-temp-journal", 2);
                var libVideo = LibC().Groups[0].Videos[0];
                PlayVideo(LibC().Groups[0], libVideo, 0);
                if (!Until(() => _session.Current?.VideoPath == libVideo.Path, 20_000)) return "فيديو المكتبة لم يدخل جلسة المذاكرة (الفحص لا يقيس)";
                OpenExternalFiles(new[] { f });
                if (!Until(() => _currentVideo is { } t && SamePath(t.Path, f) && t.Watched, 25_000)) return "المقطع المؤقت لم يكتمل";
                Until(() => false, 600);
                if (_session.Current?.VideoPath is { } p && SamePath(p, f)) return "المقطع المؤقت دخل جلسة المذاكرة";
                FlushSession();
                foreach (string file in _journal.AllFiles.Where(File.Exists))
                    if (File.ReadAllText(file).Contains("masar-temp-journal")) return "المقطع المؤقت كُتب في سجل المذاكرة";
                return null;
            });

            A("X-08", "المقطع المؤقت: مكانه ظاهر (زر باسم مجلده والمسار كاملًا في تلميحه)، والشجرة لا تبقى مضاءة على فيديو من المكتبة؛ ومع فيديو المكتبة يختفي الزر", () =>
            {
                Reset();
                var libVideo = LibC().Groups[0].Videos[0];
                SelectItem(libVideo);
                if (_tree.SelectedNode == null) return "لم يُحدَّد فيديو المكتبة في الشجرة (الفحص لا يقيس)";
                string f = Tone("masar-temp-where", 20);
                OpenExternalFiles(new[] { f });
                if (!PlayingTemp(f)) return "لم يعمل مؤقتًا";
                if (_tree.SelectedNode != null) return "الشجرة ما زالت مضاءة على: " + _tree.SelectedNode.Text;
                if (!TempWhereShown) return "زر المكان لا يظهر";
                if (!_btnTempWhere.Text.Contains("مجلد خارجي")) return "نص الزر: " + _btnTempWhere.Text;
                string tip = _toolTip.GetToolTip(_btnTempWhere);
                if (!tip.Contains(f)) return "المسار الكامل ليس في التلميح: " + tip;
                if (!_toolTip.GetToolTip(_nowPlayingLabel).Contains(f)) return "المسار ليس في تلميح اسم المقطع";
                PlayVideo(LibC().Groups[0], libVideo, 0);
                if (!Until(() => ReferenceEquals(_currentVideo, libVideo), 10_000)) return "فيديو المكتبة لم يعمل";
                return TempWhereShown ? "الزر بقي مع فيديو المكتبة" : null;
            });
        }
        finally
        {
            Dialogs.SmokeAnswer = null;
            Reset();
            _settings.AutoPlayNext = oldAuto; SetRepeatMode(oldRepeat, announce: false);
            _library.Courses.RemoveAll(c => c.Id == "xc" || c.Name == "مجلد خارجي");
            _undo.Clear(); _deletedKeys.Clear();
            RebuildTree();
            _dirty = true; TrySaveLibrary(out _);
        }
    }
}
