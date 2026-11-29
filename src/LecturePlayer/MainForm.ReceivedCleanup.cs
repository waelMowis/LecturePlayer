using System.Runtime.InteropServices;
using System.Text.Json;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// سجل «حصص فتحتها»: إزالة حصة من القائمة (مجلدها يبقى)، أو حذفها من الجهاز إلى سلة المحذوفات بعد تأكيد،
/// وحذف النسخ الأقدم من الحصة نفسها (مجلدات الإصدارات السابقة). لا يُحذف إلا مجلد حصة أنشأه «مسار» نفسه
/// مباشرة داخل «المستندات\مسار\حصص»، ولا يُحذف أبدًا ما هو مفتوح الآن.
/// </summary>
internal sealed partial class MainForm
{
    private string LessonsInboxRoot =>
        SmokeLessonRoot ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "مسار", LessonsInbox);

    private static string Norm(string p) => Path.GetFullPath(p).TrimEnd('\\', '/');

    /// <summary>مجلد الحصة إن كان حذفه آمنًا: مجلد مباشر داخل «حصص»، وليس المكتبة المفتوحة الآن.</summary>
    private string? DeletableLessonFolder(string libPath, bool allowOpen = false)
    {
        try
        {
            string dir = Norm(Path.GetDirectoryName(Path.GetFullPath(libPath)) ?? "");
            if (dir.Length == 0 || !Directory.Exists(dir)) return null;
            if (!string.Equals(Norm(Path.GetDirectoryName(dir) ?? ""), Norm(LessonsInboxRoot), StringComparison.OrdinalIgnoreCase)) return null;
            if (!allowOpen && HasLibrary && Norm(_libraryPath).StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase)) return null;
            return dir;
        }
        catch { return null; }
    }

    /// <summary>«lessonOf» في ملف مكتبة حصة (قراءة سريعة).</summary>
    private static string? LessonOfFile(string lpl)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(lpl));
            foreach (var p in doc.RootElement.EnumerateObject())
                if (string.Equals(p.Name, "lessonOf", StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.String) return p.Value.GetString();
        }
        catch { }
        return null;
    }

    /// <summary>مجلدات النسخ الأقدم من حصة في «حصص فتحتها» (الحصة نفسها في مجلد آخر داخل «حصص»).</summary>
    internal List<string> OlderLessonCopies(ReceivedLesson r)
    {
        var list = new List<string>();
        if (r.LessonId == null) return list;
        try
        {
            if (!Directory.Exists(LessonsInboxRoot)) return list;
            string keep = Norm(Path.GetDirectoryName(Path.GetFullPath(r.Path)) ?? "");
            foreach (var d in Directory.EnumerateDirectories(LessonsInboxRoot))
            {
                if (string.Equals(Norm(d), keep, StringComparison.OrdinalIgnoreCase) || DeletableLessonFolder(Path.Combine(d, "x")) == null) continue;
                if (Directory.EnumerateFiles(d, "*" + Storage.LibraryExtension).Any(f => LessonOfFile(f) == r.LessonId)) list.Add(Norm(d));
            }
        }
        catch (Exception ex) { Log.Error("older lesson copies", ex); }
        return list;
    }

    /// <summary>كل النسخ الأقدم لكل الحصص في القائمة.</summary>
    internal List<string> AllOlderLessonCopies() => ReceivedLessons(40).SelectMany(OlderLessonCopies).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    // ---------------- سلة المحذوفات ----------------
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOp
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHFileOperation(ref ShFileOp op);
    private const uint FO_DELETE = 3;
    private const ushort FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOERRORUI = 0x400;

    /// <summary>ينقل المجلد إلى سلة المحذوفات (يُسترجع منها). بلا رسائل من النظام.</summary>
    private static bool RecycleFolder(string dir, out string? error) => RecyclePath(dir, out error);

    /// <summary>ملف أو مجلد إلى سلة المحذوفات.</summary>
    private static bool RecyclePath(string dir, out string? error)
    {
        error = null;
        try
        {
            var op = new ShFileOp { wFunc = FO_DELETE, pFrom = dir + "\0\0", fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI };
            int rc = SHFileOperation(ref op);
            if (rc == 0 && op.fAnyOperationsAborted == 0 && !Directory.Exists(dir) && !File.Exists(dir)) { Log.Info("recycled: " + dir); return true; }
            error = Directory.Exists(dir) || File.Exists(dir) ? $"لم يُنقل المجلد (الرمز {rc}) — ربما ملف منه مفتوح في برنامج آخر" : null;
            return error == null;
        }
        catch (Exception ex) { error = ex.Message; return false; }
    }

    // ---------------- الأوامر ----------------

    /// <summary>«✖ أزلها من «حصص فتحتها»»: من القائمة فقط، ومجلدها يبقى على الجهاز.</summary>
    internal void ForgetReceivedLesson(ReceivedLesson r)
    {
        _settings.ReceivedLessons.RemoveAll(x => string.Equals(x.Path, r.Path, StringComparison.OrdinalIgnoreCase));
        try { Storage.SaveSettings(_settings); } catch { }
        RefreshHome();
        ShowStatus($"أُزيلت «{r.Name}» من «حصص فتحتها» — مجلدها باقٍ على جهازك", 6);
    }

    /// <summary>«🗑 احذفها من الجهاز»: بعد تأكيد، إلى سلة المحذوفات (وإن كانت مفتوحة تُغلق أولًا).</summary>
    internal async Task<bool> DeleteReceivedLessonAsync(ReceivedLesson r, bool ask = true)
    {
        string? dir = DeletableLessonFolder(r.Path, allowOpen: true);
        if (dir == null)
        {
            if (!SmokeTest.Active) Dialogs.Error(this, $"لا يحذف «مسار» إلا مجلدات الحصص التي أنشأها في:\n{LessonsInboxRoot}\n\nوهذه الحصة في:\n{Path.GetDirectoryName(r.Path)}");
            return false;
        }
        if (ask && !Dialogs.Confirm(this, $"تُنقل «{r.Name}» بشرحك عليها إلى سلة المحذوفات، وتُزال من «حصص فتحتها»:\n{dir}\n\nويمكنك استرجاعها من سلة المحذوفات.", "حذف الحصة من الجهاز"))
            return false;
        if (IsLessonLibrary && Norm(_libraryPath).StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase)) await CloseReceivedLessonAsync();
        if (!RecycleFolder(dir, out string? error))
        {
            if (!SmokeTest.Active) Dialogs.Error(this, $"تعذّر حذف «{r.Name}»:\n{error}");
            return false;
        }
        _settings.ReceivedLessons.RemoveAll(x => string.Equals(x.Path, r.Path, StringComparison.OrdinalIgnoreCase));
        try { Storage.SaveSettings(_settings); } catch { }
        RefreshHome();
        ShowStatus($"🗑 نُقلت «{r.Name}» إلى سلة المحذوفات", 6);
        return true;
    }

    /// <summary>يحذف النسخ الأقدم (إلى سلة المحذوفات) بعد تأكيد. يرجّع عدد ما حُذف.</summary>
    internal int DeleteOlderLessonCopies(List<string> dirs, bool ask = true)
    {
        if (dirs.Count == 0) return 0;
        if (ask && !Dialogs.Confirm(this, $"تُنقل {dirs.Count} نسخة أقدم من حصص فتحتها إلى سلة المحذوفات (نسختك الأحدث من كل حصة تبقى):\n\n"
                + string.Join("\n", dirs.Take(8).Select(Path.GetFileName)) + (dirs.Count > 8 ? "\n…" : "") + "\n\nويمكنك استرجاعها من سلة المحذوفات.", "حذف النسخ الأقدم"))
            return 0;
        int done = 0;
        var failed = new List<string>();
        foreach (var d in dirs)
        {
            if (DeletableLessonFolder(Path.Combine(d, "x")) == null) { failed.Add(Path.GetFileName(d)); continue; }
            if (RecycleFolder(d, out _)) done++; else failed.Add(Path.GetFileName(d));
        }
        RefreshHome();
        if (failed.Count > 0 && !SmokeTest.Active) Dialogs.Error(this, $"حُذفت {done} نسخة، وتعذّر حذف:\n" + string.Join("\n", failed));
        else ShowStatus($"🗑 نُقلت {done} نسخة أقدم إلى سلة المحذوفات", 6);
        return done;
    }

    /// <summary>بعد التشغيل (مرة واحدة): إن وُجدت نسخ أقدم من حصص فتحتها، شريط يعرض حذفها (بتأكيد).</summary>
    private void OfferOlderLessonCopies()
    {
        if (SmokeTest.Active) return;
        try
        {
            var dirs = AllOlderLessonCopies();
            if (dirs.Count == 0) return;
            ShowBanner($"على جهازك {dirs.Count} نسخة أقدم من حصص فتحتها (من الإصدارات السابقة) — نسختك الأحدث من كل حصة في «حصص فتحتها»",
                BannerKind.Info, "احذف النسخ الأقدم…", () => DeleteOlderLessonCopies(AllOlderLessonCopies()), seconds: 25, key: "old-lesson-copies");
        }
        catch (Exception ex) { Log.Error("offer older copies", ex); }
    }
}
