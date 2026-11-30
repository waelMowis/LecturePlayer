using System.Globalization;
using System.Text;

namespace LecturePlayer.Data;

/// <summary>تصدير ملاحظات وعلامات كورس كامل لملف Markdown مرتب بالمحاضرات.</summary>
public static class NotesExporter
{
    public static string BuildMarkdown(Course course, bool includeEmptyVideos = false)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# {course.Name}");
        sb.AppendLine();
        int percent = course.VideoCount == 0 ? 0 : (int)Math.Round(course.WatchedCount * 100.0 / course.VideoCount);
        sb.AppendLine($"> شوهد {course.WatchedCount} من {course.VideoCount} فيديو ({percent}%) · صُدِّر من «مسار» يوم {DateTime.Now:yyyy-MM-dd}");
        sb.AppendLine();

        int written = 0;
        foreach (var g in course.Groups)
        {
            var videos = g.Videos.Where(v => includeEmptyVideos || HasContent(v)).ToList();
            if (videos.Count == 0) continue;

            sb.AppendLine($"## {g.Name}");
            sb.AppendLine();
            foreach (var v in videos)
            {
                sb.AppendLine($"### {v.Title}{(v.Watched ? " ✓" : "")}");
                sb.AppendLine();

                foreach (var b in v.Bookmarks.OrderBy(b => b.TimeMs))
                {
                    string time = TimeFormat.Format(b.TimeMs);
                    string stamp = v.IsOnline ? $"[{time}]({LinkAt(v.Path, b.TimeMs)})" : $"**{time}**";
                    sb.AppendLine(string.IsNullOrWhiteSpace(b.Note) ? $"- {stamp}" : $"- {stamp} — {b.Note.Trim()}");
                }
                if (v.Bookmarks.Count > 0) sb.AppendLine();

                if (!string.IsNullOrWhiteSpace(v.Notes))
                {
                    sb.AppendLine(v.Notes.Trim());
                    sb.AppendLine();
                }
                written++;
            }
        }

        if (written == 0)
        {
            sb.AppendLine("_لا توجد ملاحظات أو علامات في هذه الدورة بعد._");
            sb.AppendLine();
        }
        return sb.ToString();
    }

    public static bool HasContent(VideoItem v) => v.Bookmarks.Count > 0 || !string.IsNullOrWhiteSpace(v.Notes);

    /// <summary>رابط يوتيوب يفتح على الثانية دي (t=123s).</summary>
    public static string LinkAt(string url, long ms)
    {
        long seconds = Math.Max(0, ms / 1000);
        string sep = url.Contains('?') ? "&" : "?";
        return $"{url}{sep}t={seconds.ToString(CultureInfo.InvariantCulture)}s";
    }

    /// <summary>اسم ملف آمن من اسم فيديو أو كورس.</summary>
    public static string SafeFileName(string name) => SafeFileName(name, "file", 120);

    private static readonly HashSet<char> InvalidNameChars =
        Path.GetInvalidFileNameChars().Concat(new[] { ':', '*', '?', '"', '<', '>', '|', '/', '\\' }).ToHashSet();

    /// <summary>
    /// اسم ملف أو مجلد آمن من عنوان (قد يأتي من مصدر خارجي: عنوان قائمة يوتيوب، كتاب مشترك): المحارف الممنوعة تُبدَّل،
    /// والنقطة والمسافة الأخيرتان تُحذفان (ويندوز يحذفهما بصمت، و«..» مجلد أعلى)، والأسماء المحجوزة (CON, NUL, COM1…)
    /// تُسبَق بشرطة سفلية. اسم فارغ بعد التنظيف ← <paramref name="fallback"/>.
    /// </summary>
    public static string SafeFileName(string? name, string fallback, int max = 80)
    {
        string s = new string((name ?? "").Select(ch => InvalidNameChars.Contains(ch) || char.IsControl(ch) ? '-' : ch).ToArray()).Trim();
        if (s.Length > max) { s = s[..max]; if (char.IsHighSurrogate(s[^1])) s = s[..^1]; }
        s = s.TrimEnd(' ', '.');
        if (s.Length == 0) return fallback;
        return IsReservedName(s) ? "_" + s : s;
    }

    /// <summary>اسم جهاز محجوز في ويندوز (مع أي امتداد): CON, PRN, AUX, NUL, COM0-9, LPT0-9.</summary>
    public static bool IsReservedName(string fileName)
    {
        string stem = fileName.Split('.')[0].Trim().ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$"
            || (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) && (char.IsAsciiDigit(stem[3]) || stem[3] is '¹' or '²' or '³'));
    }
}
