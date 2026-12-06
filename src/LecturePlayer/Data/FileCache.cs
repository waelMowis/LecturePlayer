using System.Collections.Concurrent;

namespace LecturePlayer.Data;

/// <summary>
/// «الملف موجود؟» بذاكرة قصيرة. على Google Drive / OneDrive كل سؤال للديسك ممكن ياخد وقت،
/// والشجرة والحفظ كانوا بيسألوا عن كل فيديو في كل مرة (آلاف المرات على الواجهة).
/// الموجود بيتفتكر 5 دقايق، والمش موجود 20 ثانية (عشان لو الدرايف لسه بينزّل يبان بسرعة).
/// </summary>
public static class FileCache
{
    private static readonly ConcurrentDictionary<string, (bool Exists, long Ticks)> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly long FoundTtl = TimeSpan.FromMinutes(5).Ticks, MissingTtl = TimeSpan.FromSeconds(20).Ticks;

    public static bool Exists(string? path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        long now = DateTime.UtcNow.Ticks;
        if (Cache.TryGetValue(path, out var hit) && now - hit.Ticks < (hit.Exists ? FoundTtl : MissingTtl)) return hit.Exists;
        bool exists;
        try { exists = File.Exists(path); } catch { exists = false; }
        Cache[path] = (exists, now);
        return exists;
    }

    /// <summary>
    /// يجدّد في الخلفية ما سينتهي حفظه خلال دقيقتين (أو لم يُفحص بعد)، فيجده الحفظ وبناء الشجرة جاهزًا.
    /// </summary>
    public static int Refresh(IEnumerable<string> paths)
    {
        int n = 0;
        foreach (string path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            long now = DateTime.UtcNow.Ticks;
            if (Cache.TryGetValue(path, out var hit) && now - hit.Ticks < (hit.Exists ? FoundTtl - TimeSpan.FromMinutes(2).Ticks : MissingTtl)) continue;
            bool exists;
            try { exists = File.Exists(path); } catch { exists = false; }
            Cache[path] = (exists, DateTime.UtcNow.Ticks);
            n++;
        }
        return n;
    }

    /// <summary>عمر الفحص المحفوظ لملف (للفحص الآلي): -1 = غير محفوظ.</summary>
    public static double AgeSeconds(string path) => Cache.TryGetValue(path, out var hit) ? TimeSpan.FromTicks(DateTime.UtcNow.Ticks - hit.Ticks).TotalSeconds : -1;

    /// <summary>بعد ما ملف اتنقل أو اتحدد مكانه الجديد.</summary>
    public static void Forget(string? path) { if (!string.IsNullOrEmpty(path)) Cache.TryRemove(path, out _); }

    public static void Clear() => Cache.Clear();
}
