using System.Text.Json.Nodes;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// مكان واحد للمكتبة مع حساب Google:
/// - مكتبة تُفتح من نسخة أخرى لمكتبة في الحساب (مجلد «مسار» في Google Drive للكمبيوتر G:، أو الأصل القديم على C:)
///   ← تُفتح نسخة الحساب نفسها، فلا يعمل على المكتبة نظاما مزامنة ولا تُعدَّل نسختان.
/// - «رتّب مكتباتي»: النسخ القديمة على هذا الجهاز تُنقل إلى مجلد أرشيف (لا حذف)، والسبورات الفارغة المكررة تُجمع.
///   لا يُنقل شيء من داخل Google Drive للكمبيوتر: هناك هي ملفات الحساب نفسها.
/// </summary>
internal sealed partial class MainForm
{
    internal const string ArchiveFolderName = "_أرشيف (قبل الحساب)";

    /// <summary>
    /// نسخة الحساب من مكتبة خارج مجلد الحساب: أقرب مجلد أعلى اسمه «مسار» وما بعده («مسار - X\X.lpl» أو «حصصي\حصصي.lpl») موجود في الحساب.
    /// </summary>
    internal string? AccountCopyOf(string path)
    {
        if (AccountRoot is not { } root || string.IsNullOrEmpty(path) || InAccount(path)) return null;
        try
        {
            string full = Path.GetFullPath(path);
            var dir = new DirectoryInfo(Path.GetDirectoryName(full)!);
            string rel = Path.GetFileName(full);
            while (dir != null)
            {
                if (dir.Name == DriveMirror.RootName || SamePath(dir.FullName, Storage.DocsRoot))   // «المستندات\مسار» أو مجلد «مسار» في Drive
                {
                    string first = rel.Split(Path.DirectorySeparatorChar)[0];
                    if (!first.StartsWith(LibraryPackage.Prefix, StringComparison.Ordinal) && first != TeachingName) return null;
                    string candidate = Path.Combine(root, rel);
                    return File.Exists(candidate) && SameLibrary(full, candidate) ? candidate : null;
                }
                rel = Path.Combine(dir.Name, rel);
                dir = dir.Parent;
            }
        }
        catch { }
        return null;
    }

    /// <summary>نسختان من المكتبة نفسها (لا مكتبتان بالاسم نفسه): تشتركان في دورة أو كتاب واحد على الأقل (المعرّفات فريدة)، أو كلتاهما فارغة.</summary>
    internal static bool SameLibrary(string a, string b)
    {
        try
        {
            var la = Storage.LoadLibrary(a); var lb = Storage.LoadLibrary(b);
            var ida = la.Courses.Select(c => c.Id).Concat(la.Books.Select(x => x.Id)).ToHashSet();
            var idb = lb.Courses.Select(c => c.Id).Concat(lb.Books.Select(x => x.Id)).ToList();
            return ida.Count == 0 && idb.Count == 0 || idb.Any(ida.Contains);
        }
        catch { return false; }
    }

    /// <summary>في Google Drive للكمبيوتر أو مجلد سحابي آخر: لا يُنقل منه شيء (نقله = حذفه من السحابة).</summary>
    internal static bool InCloudFolder(string path) => LibraryFiles.LocationLabel(path) is "Google Drive" or "OneDrive" or "Dropbox";

    /// <summary>من LoadLibrary: نسخة خارج الحساب ← نسخة الحساب (مع تنبيه).</summary>
    private string RedirectToAccountCopy(string path)
    {
        if (AccountCopyOf(path) is not { } copy) return path;
        Log.Info($"library redirected to account copy: {path} -> {copy}");
        _settings.RecentFiles.RemoveAll(f => SamePath(f, path));
        void Tell() => ShowBanner("فُتحت مكتبتك من حسابك (الملف الذي اخترته نسخة أخرى منها). كل تعديل يُحفظ في حسابك.", BannerKind.Info, seconds: 8, key: "account-redirect");
        if (IsHandleCreated) BeginInvoke(Tell); else Tell();
        return copy;
    }

    // ------------------------------------------------------------------ «رتّب مكتباتي»

    private bool _tidyOffered;

    /// <summary>مرة في كل تشغيل بعد أول مزامنة ناجحة: إن وُجد ما يُرتّب يظهر شريط بزر (لا نافذة تقاطع العمل).</summary>
    private void OfferTidyOnce()
    {
        if (_tidyOffered || Account == null) return;
        _tidyOffered = true;
        var plan = BuildTidyPlan();
        int n = plan.OldFolders.Count + plan.EmptyDuplicateBoards.Count;
        if (n == 0) return;
        ShowBanner(plan.OldFolders.Count > 0
                ? $"على هذا الجهاز نسخ قديمة من مكتبات موجودة في حسابك ({plan.OldFolders.Count}). رتّبها لتبقى لكل مكتبة نسخة واحدة."
                : $"في مكتبتك {plan.EmptyDuplicateBoards.Count} سبورة فارغة مكررة.",
            BannerKind.Info, "رتّب مكتباتي", () => TidyLibrariesDialog(), seconds: 0, key: "account-tidy");
    }

    internal sealed record TidyPlan(List<string> OldFolders, List<Book> EmptyDuplicateBoards);

    /// <summary>ما يمكن ترتيبه الآن (بلا تنفيذ).</summary>
    internal TidyPlan BuildTidyPlan()
    {
        var folders = new List<string>();
        if (AccountRoot != null)
        {
            var candidates = new List<string>(_settings.RecentFiles);
            candidates.Add(Path.Combine(Storage.DocsRoot, TeachingName, TeachingName + Storage.LibraryExtension));   // «حصصي» قبل الحساب
            foreach (string lib in candidates)
            {
                if (!File.Exists(lib) || AccountCopyOf(lib) == null || InCloudFolder(lib)) continue;
                string folder = Path.GetDirectoryName(Path.GetFullPath(lib))!;
                string name = Path.GetFileName(folder);
                if (!name.StartsWith(LibraryPackage.Prefix, StringComparison.Ordinal) && name != TeachingName) continue;   // مجلد مكتبة فقط
                if (!folders.Any(f => SamePath(f, folder))) folders.Add(folder);
            }
        }
        return new TidyPlan(folders, HasLibrary ? EmptyDuplicateBoards() : new());
    }

    /// <summary>سبورات بنفس العنوان (ونفس الحصة) فارغة تمامًا: تبقى واحدة (المكتوب فيها إن وُجدت).</summary>
    internal List<Book> EmptyDuplicateBoards()
    {
        var remove = new List<Book>();
        // سبورة مذكورة في أي مكان آخر (حصة، تبويب، جلسة): لا تُمس
        string json = Storage.Serialize(_library);
        bool Referenced(Book b) => json.Split(b.Id).Length - 1 > 1;
        foreach (var g in _library.Books.Where(b => b.IsBoard && !b.IsNotebook).GroupBy(b => (b.Title.Trim(), b.LectureId ?? "")))
        {
            var list = g.ToList();
            if (list.Count < 2) continue;
            var empty = list.Where(b => IsEmptyBoard(b) && !Referenced(b)).ToList();
            int keepFromEmpty = empty.Count == list.Count ? 1 : 0;   // كلها فارغة: تبقى أقدمها
            remove.AddRange(empty.OrderBy(b => list.IndexOf(b)).Skip(keepFromEmpty));
        }
        return remove;
    }

    /// <summary>سبورة لم يُكتب فيها شيء: ملفها بالصفحات الأولى فقط، ولا حبر محفوظ لها.</summary>
    internal bool IsEmptyBoard(Book b)
    {
        try
        {
            if (!File.Exists(b.LocalPath)) return false;
            var meta = JsonNode.Parse(File.ReadAllText(b.LocalPath)) as JsonObject;
            if (meta == null || meta.Any(kv => kv.Key is not ("v" or "title" or "u" or "pages" or "lecture"))) return false;
            if (meta["pages"] is not JsonArray pages || pages.Count != 1) return false;
            if (pages[0] is not JsonObject p || p.Any(kv => kv.Key is not ("id" or "w" or "h" or "bg" or "pat" or "name"))) return false;
            string ink = InkStore.FileFor(_libraryPath, b.Id);
            if (File.Exists(ink) && InkStore.Pages(InkStore.Load(ink)).Any(kv => kv.Value is JsonArray a ? a.Count > 0 : kv.Value is JsonObject o && o.Count > 0)) return false;
            return true;
        }
        catch { return false; }
    }

    /// <summary>ينفّذ الترتيب: المجلدات القديمة ← أرشيف (نقل لا حذف)، والسبورات الفارغة المكررة ← تُزال من الرف وملفاتها إلى الأرشيف.</summary>
    internal (int Folders, int Boards, List<string> Failed) ApplyTidy(TidyPlan plan)
    {
        string archive = Path.Combine(Storage.DocsRoot, ArchiveFolderName, DateTime.Now.ToString("yyyy-MM-dd HH.mm"));
        var failed = new List<string>();
        int folders = 0, boards = 0;
        foreach (string f in plan.OldFolders)
        {
            if (HasLibrary && _libraryPath.StartsWith(f + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) { failed.Add(f + " (مفتوحة الآن)"); continue; }
            try
            {
                Directory.CreateDirectory(archive);
                string to = Path.Combine(archive, Path.GetFileName(f));
                Directory.Move(f, to);
                _settings.RecentFiles.RemoveAll(r => r.StartsWith(f + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
                folders++;
                Log.Info($"tidy: archived {f} -> {to}");
            }
            catch (Exception ex) { failed.Add(f + " — " + ex.Message); Log.Error("tidy archive", ex); }
        }
        if (plan.EmptyDuplicateBoards.Count > 0)
        {
            string boardsArchive = Path.Combine(archive, "سبورات فارغة مكررة");
            foreach (var b in plan.EmptyDuplicateBoards)
            {
                try
                {
                    Directory.CreateDirectory(boardsArchive);
                    string to = Path.Combine(boardsArchive, Path.GetFileName(b.LocalPath));
                    for (int i = 2; File.Exists(to); i++) to = Path.Combine(boardsArchive, $"{Path.GetFileNameWithoutExtension(b.LocalPath)} ({i}){Path.GetExtension(b.LocalPath)}");
                    if (File.Exists(b.LocalPath)) File.Move(b.LocalPath, to);
                    _library.Books.Remove(b);
                    boards++;
                }
                catch (Exception ex) { failed.Add(b.Title + " — " + ex.Message); }
            }
            if (boards > 0) { Checkpoint("ترتيب السبورات"); MarkDirty(); RebuildShelf(); SaveLibrary(); }
        }
        SaveSettings();
        return (folders, boards, failed);
    }

    /// <summary>«رتّب مكتباتي…»: يعرض ما سيُنقل ويسأل، ثم ينفّذ. quietIfNothing: بعد الدخول لا رسالة إن لم يوجد ما يُرتّب.</summary>
    internal void TidyLibrariesDialog(bool quietIfNothing = false)
    {
        var plan = BuildTidyPlan();
        if (plan.OldFolders.Count == 0 && plan.EmptyDuplicateBoards.Count == 0)
        {
            if (!quietIfNothing) Dialogs.Info(this, "لا يوجد ما يُرتّب: مكتباتك في حسابك فقط، ولا سبورات فارغة مكررة.");
            return;
        }
        var lines = new List<string>();
        if (plan.OldFolders.Count > 0)
            lines.Add("نسخ قديمة على هذا الجهاز من مكتبات موجودة في حسابك (تُنقل إلى مجلد أرشيف، لا تُحذف):\n• " + string.Join("\n• ", plan.OldFolders));
        if (plan.EmptyDuplicateBoards.Count > 0)
            lines.Add($"سبورات فارغة مكررة في «{_library.Name}» ({plan.EmptyDuplicateBoards.Count}): تبقى سبورة واحدة من كل اسم، وتُنقل الفارغة إلى الأرشيف:\n• " +
                      string.Join("\n• ", plan.EmptyDuplicateBoards.Select(b => Path.GetFileName(b.LocalPath)).Take(10)) + (plan.EmptyDuplicateBoards.Count > 10 ? "\n…" : ""));
        lines.Add("مكان الأرشيف: " + Path.Combine(Storage.DocsRoot, ArchiveFolderName));
        if (!Dialogs.Confirm(this, "رتّب مكتباتي\n\n" + string.Join("\n\n", lines) + "\n\nهل تنفّذ الترتيب؟", "رتّب مكتباتي")) return;
        var (folders, boards, failed) = ApplyTidy(plan);
        string msg = $"نُقل إلى الأرشيف: {folders} مجلد مكتبة قديم، و{boards} سبورة فارغة مكررة.";
        if (failed.Count > 0) msg += "\n\nلم يُنقل:\n• " + string.Join("\n• ", failed);
        Dialogs.Info(this, msg);
        RefreshHome();
    }
}
