using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// «أضف هذا الفيديو إلى دورة أو محاضرة» من قائمة ⋯ في شريط المتصفح (ملاحظات المستخدمين 2026-12-18):
/// فيديو يوتيوب (أو قائمة تشغيل، أو صفحة فيها فيديو) مفتوح في المتصفح يُضاف إلى المكتبة بقواعد «إضافة رابط» نفسها:
/// محاضرة ← فيها، دورة ← محاضرة «الفيديوهات» فيها، موضوع أو مصدر ← دورة جديدة فيه، المكتبة ← دورة جديدة.
/// </summary>
internal sealed partial class MainForm
{
    /// <summary>رابط صفحة يوتيوب يُضاف كفيديو أو قائمة (لا الصفحة الرئيسية ولا البحث).</summary>
    internal static bool IsYouTubeVideoPage(string url) =>
        MediaFiles.IsUrl(url) && (Moodle.YouTubeIdIn(url) != null ||
            (url.Contains("youtube.com/playlist", StringComparison.OrdinalIgnoreCase) && url.Contains("list=", StringComparison.OrdinalIgnoreCase)));

    /// <summary>للفحص: آخر مكان اختير من القائمة ورابطه (بدل الإضافة الفعلية التي تحتاج الإنترنت).</summary>
    internal Action<string, object?>? SiteToCourseSeamForTest;

    private void AddSitePageToLibrary(string url, object? dest)
    {
        if (!EnsureOwnLibrary()) return;
        if (SiteToCourseSeamForTest != null) { SiteToCourseSeamForTest(url, dest); return; }
        _ = AddUrlsAsync(new[] { url }, dest, playFirst: false);
    }

    /// <summary>القائمة الفرعية: المحدد في الشجرة أولًا، ثم المكتبة كلها (موضوعات ← مصادر ← دورات ← محاضرات).</summary>
    private ToolStripMenuItem SiteToCourseMenu(string url, bool playlist)
    {
        var root = new ToolStripMenuItem(playlist ? "➕  أضف قائمة التشغيل إلى دورة أو محاضرة" : "➕  أضف هذا الفيديو إلى دورة أو محاضرة") { ForeColor = Theme.Text };
        ToolStripMenuItem Pick(string text, object? dest) => MenuItem(text, () => AddSitePageToLibrary(url, dest));

        // المحدد الآن في الشجرة: أسرع اختيار
        var sel = _tree.SelectedNode?.Tag switch { VideoItem v => (object?)_library.FindGroupOf(v), var x => x };
        string? selText = sel switch
        {
            LectureGroup g => $"محاضرة «{g.Name}»" + (_library.FindCourseOf(g) is { } gc ? $" · {gc.Name}" : ""),
            Course c => $"دورة «{c.Name}»",
            _ => null
        };
        if (selText != null) { root.DropDownItems.Add(Pick("★  " + Modern.Bidi(selText), sel)); root.DropDownItems.Add(new ToolStripSeparator()); }

        ToolStripMenuItem CourseMenu(Course c)
        {
            var sub = new ToolStripMenuItem("🎬  " + Modern.Bidi(c.Name)) { ForeColor = Theme.Text };
            sub.DropDownItems.Add(Pick(playlist ? "الدورة نفسها (محاضرة جديدة باسم القائمة)" : $"الدورة نفسها (محاضرة «{UrlTarget.SinglesLecture}»)", c));
            if (c.Groups.Count > 0) sub.DropDownItems.Add(new ToolStripSeparator());
            foreach (var g in c.Groups) sub.DropDownItems.Add(Pick("📂  " + Modern.Bidi(g.Name), g));
            return sub;
        }
        ToolStripMenuItem PlaceMenu(Place p)
        {
            var sub = new ToolStripMenuItem("🏫  " + Modern.Bidi(p.Name)) { ForeColor = Theme.Text };
            sub.DropDownItems.Add(Pick($"«{p.Name}» نفسه (دورة جديدة فيه)", p));
            var courses = _library.CoursesInPlace(p).ToList();
            var kids = _library.ChildrenOf(p).ToList();
            if (courses.Count + kids.Count > 0) sub.DropDownItems.Add(new ToolStripSeparator());
            foreach (var k in kids) sub.DropDownItems.Add(PlaceMenu(k));
            foreach (var c in courses) sub.DropDownItems.Add(CourseMenu(c));
            return sub;
        }
        root.DropDownItems.Add(Pick("📚  المكتبة (دورة جديدة)", null));
        foreach (var t in _library.Topics)
        {
            var sub = new ToolStripMenuItem("📚  " + Modern.Bidi(t.Name)) { ForeColor = Theme.Text };
            sub.DropDownItems.Add(Pick($"«{t.Name}» نفسه (دورة جديدة فيه)", t));
            var places = _library.TopPlacesOf(t).ToList();
            var direct = _library.DirectCoursesOf(t).ToList();
            if (places.Count + direct.Count > 0) sub.DropDownItems.Add(new ToolStripSeparator());
            foreach (var p in places) sub.DropDownItems.Add(PlaceMenu(p));
            foreach (var c in direct) sub.DropDownItems.Add(CourseMenu(c));
            root.DropDownItems.Add(sub);
        }
        var loose = _library.Courses.Where(c => _library.TopicOf(c) == null && _library.PlaceOf(c) == null).ToList();
        if (loose.Count > 0)
        {
            root.DropDownItems.Add(new ToolStripSeparator());
            foreach (var c in loose) root.DropDownItems.Add(CourseMenu(c));
        }
        return root;
    }
}
