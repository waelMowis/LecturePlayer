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

    /// <summary>
    /// الملف موجود؟ ما سُئل عنه من قبل يُجاب من الذاكرة فورًا حتى لو انتهى عمره، ويُعاد فحصه في الخلفية
    /// (سجل جهاز 2026-12-10: الحفظ وبناء الشجرة كانا يعيدان فحص كل ملف غير موجود كل 20 ثانية على خيط الواجهة،
    /// وفحص مسار على Google Drive أو قرص غير موجود قد يأخذ ثواني، فتعلّق البرنامج حتى 11 ثانية).
    /// لا يُفحص على القرص مباشرة إلا ملف لم يُسأل عنه قط.
    /// </summary>
    public static bool Exists(string? path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        long now = DateTime.UtcNow.Ticks;
        if (Cache.TryGetValue(path, out var hit))
        {
            if (now - hit.Ticks >= (hit.Exists ? FoundTtl : MissingTtl)) Revalidate(path);
            return hit.Exists;
        }
        bool exists;
        try { exists = File.Exists(path); } catch { exists = false; }
        Cache[path] = (exists, now);
        return exists;
    }

    /// <summary>
    /// ما في الذاكرة فقط، بلا أي سؤال للقرص: null = لم يُفحص بعد (ويُطلب فحصه في الخلفية).
    /// للحفظ: لا يحتاج الجواب الآن، فيكفيه ما عُرف ولا ينتظر القرص أبدًا.
    /// </summary>
    public static bool? Known(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (Cache.TryGetValue(path, out var hit))
        {
            if (DateTime.UtcNow.Ticks - hit.Ticks >= (hit.Exists ? FoundTtl : MissingTtl)) Revalidate(path);
            return hit.Exists;
        }
        Revalidate(path);
        return null;
    }

    private static readonly ConcurrentDictionary<string, byte> Pending = new(StringComparer.OrdinalIgnoreCase);
    private static int _revalidating;

    /// <summary>للفحص الآلي: ينتهي حين تفرغ طلبات الفحص في الخلفية.</summary>
    internal static bool Idle => Pending.IsEmpty && Volatile.Read(ref _revalidating) == 0;

    /// <summary>يطلب فحص ملف في الخلفية (خيط واحد لكل الطلبات، والطلب المكرر لا يُفحص مرتين).</summary>
    private static void Revalidate(string path)
    {
        Pending.TryAdd(path, 0);
        if (Interlocked.CompareExchange(ref _revalidating, 1, 0) != 0) return;
        Task.Run(() =>
        {
            while (true)
            {
                foreach (string p in Pending.Keys)
                {
                    Pending.TryRemove(p, out _);
                    bool exists;
                    try { exists = File.Exists(p); } catch { exists = false; }
                    Cache[p] = (exists, DateTime.UtcNow.Ticks);
                }
                Volatile.Write(ref _revalidating, 0);
                // طلب وصل بعد آخر دورة ولم يجد من يفحصه: نكمل
                if (Pending.IsEmpty || Interlocked.CompareExchange(ref _revalidating, 1, 0) != 0) return;
            }
        });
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
