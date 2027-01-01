using LecturePlayer.Data;

namespace LecturePlayer;

internal sealed partial class MainForm
{
    /// <summary>«ℹ الخصائص»: المدة الكلية ومدة كل محاضرة، والمكتمل والمتبقي، والمدة غير المعروفة، والملفات وحجمها.</summary>
    internal void RunPropertiesChecks()
    {
        static void Check(bool ok, string what) { if (!ok) Console.WriteLine("SOFTFAIL " + "properties: " + what); }
        Check(DurationText(4 * 3_600_000L + 20 * 60_000) == "4:20:00  (4 س و20 د)" && DurationText(0) == "—", "duration text: " + DurationText(4 * 3_600_000L + 20 * 60_000));
        string dir = Path.Combine(Path.GetTempPath(), "masar-props-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        string F(string name, int kb) { string p = Path.Combine(dir, name); File.WriteAllBytes(p, new byte[kb * 1024]); return p; }
        var g1 = new LectureGroup { Name = "المحاضرة الأولى" };
        g1.Videos.Add(new VideoItem { Path = F("a.mp4", 100), Title = "أ", DurationMs = 600_000, Watched = true, LastPositionMs = 600_000 });
        g1.Videos.Add(new VideoItem { Path = F("b.mp4", 50), Title = "ب", DurationMs = 1_200_000, LastPositionMs = 200_000 });
        var g2 = new LectureGroup { Name = "المحاضرة الثانية" };
        g2.Videos.Add(new VideoItem { Path = F("c.mkv", 30), Title = "ج", DurationMs = 1_800_000 });
        g2.Videos.Add(new VideoItem { Path = Path.Combine(dir, "مفقود.mp4"), Title = "د" });                       // مدة غير معروفة + ملف مفقود
        g2.Videos.Add(new VideoItem { Path = "https://www.youtube.com/watch?v=dQw4w9WgXcQ", Title = "هـ", DurationMs = 300_000 });
        var c = new Course { Name = "دورة الخصائص", Rate = 1.5f, Instructor = "م. فحص" };
        c.Groups.Add(g1); c.Groups.Add(g2);
        _library.Courses.Add(c);
        try
        {
            var st = StatsOf(c.AllVideos);
            Check(st.Videos == 5 && st.Known == 4 && st.Duration == 3_900_000 && st.WatchedCount == 1 && st.Started == 1, $"stats counts: {st}");
            Check(st.WatchedMs == 800_000 && st.Remaining == 1_000_000 + 1_800_000 + 300_000, $"watched/remaining: {st.WatchedMs} {st.Remaining}");
            Check(st.Local == 4 && st.Online == 1 && st.Missing == 1 && st.Bytes == 180 * 1024 && st.Formats.Count == 2 && st.Formats[0] == ("mp4", 2), $"files: {st.Local} {st.Online} {st.Missing} {st.Bytes}");
            SmokeDialogShots = true;
            try
            {
                ShowProperties(c);
                var r = LastPropertiesReport ?? "";
                Check(r.Contains("1:05:00") && r.Contains("1 فيديو مدتها غير معروفة") && r.Contains("1 من 5 فيديو (20%)") && r.Contains("بسرعة 1.5×")
                      && r.Contains("المحاضرات (2)") && r.Contains("المحاضرة الثانية — 35:00") && r.Contains("م. فحص") && r.Contains("MP4 ×2"), "course report:\n" + r);
                ShowProperties(g2);
                r = LastPropertiesReport ?? "";
                Check(r.Contains("الفيديوهات (3)") && r.Contains("35:00") && r.Contains("دورة الخصائص"), "lecture report:\n" + r);
                ShowProperties(g1.Videos[1]);
                r = LastPropertiesReport ?? "";
                Check(r.Contains("توقفت عند 03:20") && r.Contains("16:40"), "video report:\n" + r);
                ShowProperties(null);
                Check((LastPropertiesReport ?? "").Contains("الدورات ("), "library report");
            }
            finally { SmokeDialogShots = false; }
            Console.WriteLine("SMOKE properties: ok");
        }
        finally
        {
            _library.Courses.Remove(c);
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
