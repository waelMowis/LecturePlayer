using LecturePlayer.Data;

namespace LecturePlayer;

/// <summary>
/// فحوص الأداء (P-01..P-02): وجود ملفات المكتبة يُفحص في الخلفية قبل أن ينتهي حفظه، فلا يفحصه الحفظ على الواجهة؛
/// ودمج من جهاز آخر فيه تقدّم فيديوهات فقط لا يعيد بناء الشجرة كلها.
/// </summary>
internal sealed partial class MainForm
{
    private void RunPerfChecks(Action<string, string, Func<string?>> A)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(15); } return cond(); }

        A("P-01", "وجود ملفات المكتبة يُفحص في الخلفية (للحفظ وبناء الشجرة)، ولا يُعاد فحص ما فُحص حديثًا", () =>
        {
            var v = _library.AllVideos.FirstOrDefault(x => !x.IsOnline && File.Exists(x.LocalPath));
            if (v == null) return "لا فيديو محلي في مكتبة الفحص";
            FileCache.Clear();
            WarmFileCache();
            if (!Until(() => FileWarmForTest.IsCompleted, 10_000)) return "الفحص في الخلفية لم ينته";
            double age = FileCache.AgeSeconds(v.LocalPath);
            if (age < 0 || age > 30) return $"الفيديو لم يُفحص في الخلفية (العمر {age})";
            int again = FileCache.Refresh(new[] { v.LocalPath });
            return again == 0 ? null : "أُعيد فحص ملف فُحص للتو";
        });

        A("P-02", "دمج من جهاز آخر فيه تقدّم فيديو فقط: تُحدَّث العقد بلا إعادة بناء الشجرة؛ وتغيير اسم دورة يعيد بناءها", () =>
        {
            if (string.IsNullOrEmpty(_libraryPath)) return "لا مكتبة مفتوحة";
            string oldFilter = _settings.CourseFilter, oldSearch = _searchBox.Text;
            var c = _library.Courses.FirstOrDefault(x => x.Groups.Any(g => g.Videos.Count > 0));
            if (c == null) return "لا دورة فيها فيديو";
            string oldName = c.Name;
            try
            {
                _settings.CourseFilter = "all"; _searchBox.Text = "";
                SaveLibrary();
                var v = c.Groups.First(g => g.Videos.Count > 0).Videos[0];
                var other = Storage.LoadLibrary(_libraryPath);
                var ov = other.AllVideos.First(x => LibrarySync.VideoKey(x) == LibrarySync.VideoKey(v));
                ov.LastPositionMs = v.LastPositionMs + 4321; ov.UpdatedUtc = DateTime.UtcNow.AddMinutes(1);
                Thread.Sleep(50);
                Storage.SaveLibrary(_libraryPath, other);
                int builds = StatTreeBuilds;
                if (!MergeExternalChanges()) return "لم يُدمج التغيير";
                if (v.LastPositionMs != ov.LastPositionMs) return "موضع الفيديو لم يُؤخذ من الجهاز الآخر";
                if (StatTreeBuilds != builds) return "أُعيد بناء الشجرة لتقدّم فيديو فقط";
                other = Storage.LoadLibrary(_libraryPath);
                var oc = other.Courses.First(x => x.Id == c.Id);
                oc.Name = oldName + " (من جهاز آخر)"; oc.InfoUpdatedUtc = DateTime.UtcNow.AddMinutes(2); oc.NameUpdatedUtc = oc.InfoUpdatedUtc;
                Thread.Sleep(50);
                Storage.SaveLibrary(_libraryPath, other);
                if (!MergeExternalChanges()) return "لم يُدمج تغيير الاسم";
                return StatTreeBuilds > builds ? null : "تغيير اسم الدورة لم يُعد بناء الشجرة";
            }
            finally
            {
                c.Name = oldName; c.NameUpdatedUtc = DateTime.UtcNow.AddMinutes(3); c.InfoUpdatedUtc = c.NameUpdatedUtc;
                _settings.CourseFilter = oldFilter; _searchBox.Text = oldSearch;
                MarkDirty(); SaveLibrary(); RebuildTree();
            }
        });
    }
}
