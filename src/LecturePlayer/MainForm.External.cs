using LecturePlayer.Data;
using LecturePlayer.UI;
using LibVLCSharp.Shared;

namespace LecturePlayer;

/// <summary>
/// «فتح باستخدام ← مسار» على ملف فيديو أو صوت:
/// الملف الموجود في المكتبة المفتوحة يعمل من مكانه فيها (ويكمل من آخر موضع).
/// وغير الموجود فيها يعمل مؤقتًا من قائمة خارج المكتبة: لا مكتبة تُطلب ولا تُنشأ،
/// ولا يُضاف إلى أي مكتبة شيء، ولا يُكتب عنه شيء في ملف المكتبة ولا في سجل المذاكرة.
/// </summary>
internal sealed partial class MainForm
{
    private IReadOnlyList<string>? _pendingExternal;

    internal const string TempGroupName = "تشغيل مؤقت";

    /// <summary>قائمة التشغيل المؤقت (خارج المكتبة): تُستبدل مع كل فتح جديد، وتزول بإغلاق البرنامج.</summary>
    private readonly LectureGroup _tempGroup = new() { Name = TempGroupName };

    /// <summary>كل ما فُتح مؤقتًا منذ تشغيل البرنامج (ملف يُفتح ثانية يكمل من موضعه) — في الذاكرة فقط.</summary>
    private readonly List<VideoItem> _tempItems = new();
    private long _tempOpenedTick = -100_000;

    /// <summary>مقطع يعمل مؤقتًا (ليس من المكتبة): ما يتغيّر فيه لا يُحفظ ولا يُسجَّل.</summary>
    private bool IsTemp(VideoItem? v) => v != null && _tempItems.Count > 0 && _tempItems.Contains(v);
    private bool TempPlaying => IsTemp(_currentVideo);

    /// <summary>تغيير في حالة فيديو: يُحفظ إن كان من المكتبة فقط.</summary>
    private void MarkDirtyFor(VideoItem? v) { if (!IsTemp(v)) MarkDirty(); }

    /// <summary>أين تُحفظ ملفات الفيديو المساعدة (نصه وفترات صمته): بجوار المكتبة لفيديوهاتها، وفي بيانات البرنامج للمقطع المؤقت.</summary>
    private string StoreRootFor(VideoItem v) => IsTemp(v) ? "" : _libraryPath;

    /// <summary>ملف مكتبة فُتح من ويندوز والبرنامج يعمل: يُفتح هنا بطريق التبديل الآمن نفسه.</summary>
    internal void OpenLibraryFromOutside(string path)
    {
        if (!File.Exists(path)) return;
        RestoreFromTray();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        SwitchLibrary(path);
    }

    internal void OpenExternalFiles(IReadOnlyList<string> paths)
    {
        var files = paths
            .Where(p => File.Exists(p) && MediaFiles.IsMedia(p))
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (files.Count == 0) return;

        RestoreFromTray();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();

        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        VideoItem? InLibrary(string f) => _library.AllGroups.SelectMany(g => g.Videos).FirstOrDefault(v => Same(v.Path, f));

        // الملف من المكتبة المفتوحة: يعمل من مكانه فيها بتقدّمه وعلاماته، ولا يُضاف شيء
        if (InLibrary(files[0]) is { } known && _library.FindGroupOf(known) is { } group)
        {
            SelectItem(known);
            PlayVideo(group, known);
            return;
        }

        var fresh = files.Where(f => InLibrary(f) == null).ToList();
        VideoItem TempFor(string f)
        {
            var item = _tempItems.FirstOrDefault(v => Same(v.Path, f));
            if (item == null)
            {
                item = VideoItem.FromFile(f);
                _tempItems.Add(item);
                // سجل الجلسة في الذاكرة فقط، وبحد: الأقدم الذي لم يعد في القائمة ولا يعمل يُنسى
                if (_tempItems.Count > 300 && _tempItems.FirstOrDefault(v => v != _currentVideo && !_tempGroup.Videos.Contains(v)) is { } oldest) _tempItems.Remove(oldest);
            }
            return item;
        }

        // الملف نفسه يعمل الآن مؤقتًا (فُتح مرة ثانية): يبقى كما هو بلا إعادة تحميل، وإن كان متوقفًا مؤقتًا يكمل
        if (fresh.Count == 1 && _currentVideo is { } cur && IsTemp(cur) && Same(cur.Path, fresh[0]) && IsActive)
        {
            if (_mp.State == VLCState.Paused) _mp.SetPause(false);
            return;
        }

        // تحديد عدة ملفات في ويندوز يصل ملفًا ملفًا في لحظات: ما يصل والقائمة المؤقتة تعمل للتو يلحق بها ولا يقطع ما يعمل
        long now = Environment.TickCount64;
        bool burst = TempPlaying && now - _tempOpenedTick < 2500 && DateTime.Now.Year < 1;
        _tempOpenedTick = now;
        if (burst)
        {
            int added = 0;
            foreach (string f in fresh)
                if (!_tempGroup.Videos.Any(v => Same(v.Path, f))) { _tempGroup.Videos.Add(TempFor(f)); added++; }
            if (added > 0)
            {
                _tempGroup.Videos.Sort((a, b) => NaturalComparer.Instance.Compare(a.Path, b.Path));
                UpdateStatusBar();
                ShowStatus($"تشغيل مؤقت — عدد الملفات في القائمة: {_tempGroup.Videos.Count} (PageDown للتالي)", 5);
            }
            return;
        }

        var list = fresh.Select(TempFor).ToList();
        _tempGroup.Videos.Clear();
        _tempGroup.Videos.AddRange(list);
        // ملف فُتح مؤقتًا من قبل ولم يُغلق البرنامج: يكمل من موضعه (إن كان «المتابعة من آخر موضع» مفعّلًا)، ويُذكر ذلك
        long from = _settings.ResumePosition && !list[0].Watched && list[0].LastPositionMs > 3000 ? list[0].LastPositionMs : 0;
        PlayVideo(_tempGroup, list[0]);
        if (_currentVideo == list[0])
            ShowStatus(list.Count > 1 ? $"تشغيل مؤقت — عدد الملفات: {list.Count} — لم تُضف إلى المكتبة"
                : from > 0 ? $"تشغيل مؤقت — المتابعة من {TimeFormat.Format(from)}" : "تشغيل مؤقت — لم يُضف الملف إلى المكتبة", 6);
    }

    /// <summary>
    /// علامة أو ملاحظة على مقطع مؤقت: تُحفظ لملفات المكتبة فقط، فيُعرض إضافته إليها (بموافقة المستخدم لا تلقائيًا).
    /// true = المعروض الآن من المكتبة ويمكن إكمال ما طُلب.
    /// </summary>
    private bool KeepTempInLibrary()
    {
        var v = _currentVideo;
        if (v == null || !IsTemp(v)) return v != null;
        if (!Dialogs.Confirm(this,
                "هذا المقطع يعمل مؤقتًا وليس في مكتبتك، والعلامات والملاحظات تُحفظ لملفات المكتبة فقط.\n\nهل تريد إضافته إلى المكتبة؟", "تشغيل مؤقت"))
            return false;
        long at = IsActive ? Math.Max(0, _mp.Time) : v.LastPositionMs;
        if (!EnsureOwnLibrary()) return false;   // بلا مكتبة: يختار المستخدم مكتبته (فيتوقف التشغيل ويعود من موضعه)

        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        _tempItems.Remove(v);
        _tempGroup.Videos.Remove(v);

        // المكتبة التي فُتحت للتو قد تحوي الملف نفسه: يعمل منها
        if (_library.AllVideos.FirstOrDefault(x => Same(x.Path, v.Path)) is { } known && _library.FindGroupOf(known) is { } kg)
        {
            SelectItem(known);
            if (_currentVideo != known) PlayVideo(kg, known, at);
            return _currentVideo == known;
        }

        string dir = Path.GetDirectoryName(v.Path) ?? "";
        Checkpoint("إضافة فيديوهات");
        // محاضرة فيها ملفات من المجلد نفسه؟ يُضاف بجوارها، وإلا دورة جديدة باسم المجلد
        LectureGroup? target = _library.AllGroups.FirstOrDefault(g => g.Videos.Any(x => Same(Path.GetDirectoryName(x.Path) ?? "", dir)));
        if (target == null)
        {
            string name = new DirectoryInfo(dir).Name.TrimEnd('\\', ':');
            if (string.IsNullOrWhiteSpace(name)) name = "فيديوهات";
            var course = new Course { Name = name, Expanded = true };
            _library.Courses.Add(course);
            target = new LectureGroup { Name = name, Expanded = true };
            course.Groups.Add(target);
        }
        target.Videos.Add(v);
        target.Expanded = true;
        if (_library.FindCourseOf(target) is { } c) c.Expanded = true;
        bool playing = _currentVideo == v;
        if (playing)
        {
            _currentGroup = target;
            _library.LastGroupId = target.Id;
            _library.LastVideoPath = v.Path;
        }
        MarkDirty();
        RebuildTree();
        SelectItem(v);
        QueueProbe(new List<VideoItem> { v });
        if (playing) { UpdateNowPlaying(); UpdateTitle(); RefreshNotesPane(); UpdateStatusBar(); }
        else PlayVideo(target, v, at);
        SaveLibrary();
        ShowStatus($"أُضيف «{v.Title}» إلى المكتبة ✓", 4);
        return _currentVideo == v;
    }
}
