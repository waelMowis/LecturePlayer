using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// «المكتبة في مجلد واحد» (مسار - ‹الاسم›): كل مكتبة جديدة تُنشأ داخل مجلدها، والمكتبات القديمة تُجمع فيه مرة واحدة بموافقة المستخدم.
/// </summary>
internal sealed partial class MainForm
{
    /// <summary>
    /// مكتبة لم تعد في مكانها لأنها جُمعت في مجلدها (هنا أو على جهاز آخر عبر المزامنة): المكان الجديد يحل محل القديم
    /// في «آخر مكتبة» و«المكتبات الأخيرة» وتبويباتها. يعيد المسار الصحيح (أو نفسه).
    /// </summary>
    private string ResolveMovedLibrary(string path)
    {
        if (LibraryPackage.FindMoved(path) is not { } moved) return path;
        Log.Info($"library found in its folder: {path} -> {moved}");
        ReplaceLibraryPathInSettings(path, moved);
        return moved;
    }

    private void ReplaceLibraryPathInSettings(string oldPath, string newPath)
    {
        static bool Same(string? a, string b) => a != null && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        try
        {
            if (Same(_settings.LastLibraryPath, oldPath)) _settings.LastLibraryPath = newPath;
            if (Same(_settings.ReopenAfterUpdate, oldPath)) _settings.ReopenAfterUpdate = newPath;
            if (Same(_settings.LessonReturnLibrary, oldPath)) _settings.LessonReturnLibrary = newPath;
            for (int i = 0; i < _settings.RecentFiles.Count; i++)
                if (Same(_settings.RecentFiles[i], oldPath)) _settings.RecentFiles[i] = newPath;
            _settings.RecentFiles = _settings.RecentFiles.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            string oldKey = TabsKeyFor(oldPath), newKey = TabsKeyFor(newPath);
            if (_settings.OpenTabs.Remove(oldKey, out var tabs) && !_settings.OpenTabs.ContainsKey(newKey)) _settings.OpenTabs[newKey] = tabs;
            _settings.PackageDeclined.RemoveAll(p => Same(p, oldPath));
            Storage.SaveSettings(_settings);
        }
        catch (Exception ex) { Log.Error("library moved: settings", ex); }
    }

    /// <summary>المكتبة المفتوحة يُعرض جمعها في مجلد واحد؟ (مكتبتك فقط، لا مكتبة حصة ولا مكتبة الحصص ولا مكتبة البرنامج الداخلية)</summary>
    private bool CanPackageLibrary(string path) =>
        HasLibrary && _library.LessonOf == null && !IsTeachingLibrary && File.Exists(path) && !LibraryPackage.IsPackaged(path)
        && !string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(Storage.AppDataDir).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>بعد فتح مكتبة: عرض الجمع مرة واحدة لكل مكتبة (من رفض لا يُسأل ثانية — الأمر في «ملف»)، وتنبيه بنسخة قديمة ظهرت بجوار المجلد.</summary>
    private void AfterLibraryOpenedPackaging()
    {
        string path = _libraryPath;
        if (LibraryPackage.StrayOldCopy(path) is { } stray)
            ShowBanner($"ظهر ملف مكتبة قديم بجوار مجلد «{Path.GetFileName(Path.GetDirectoryName(path))}»: {Path.GetFileName(stray)}. " +
                       "غالبًا حفظه جهاز آخر لم يُحدَّث بعد. حدّث «مسار» على الجهاز الآخر؛ وما حفظه هناك لم يُدمج هنا.",
                BannerKind.Warning, "افتح مكانه", () => OpenInExplorer(stray), seconds: 0, key: "stray-library");
        else HideBanner("stray-library");

        if (Storage.SmokeDataDir != null || !CanPackageLibrary(path)) return;
        if (_settings.PackageDeclined.Any(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase))) return;
        BeginInvoke(() => { if (string.Equals(_libraryPath, path, StringComparison.OrdinalIgnoreCase)) _ = PackageCurrentLibraryAsync(offer: true); });
    }

    /// <summary>
    /// يجمع المكتبة المفتوحة وكل ملفاتها في مجلد واحد بجوارها. offer = عرض تلقائي بعد الفتح (الرفض يُتذكَّر).
    /// يعيد true إن نُقلت.
    /// </summary>
    internal async Task<bool> PackageCurrentLibraryAsync(bool offer)
    {
        if (!HasLibrary) return false;
        string path = _libraryPath;
        if (LibraryPackage.IsPackaged(path)) { if (!offer) Dialogs.Info(this, "المكتبة في مجلدها بالفعل:\n" + Path.GetDirectoryName(path)); return false; }
        if (!CanPackageLibrary(path)) { if (!offer) Dialogs.Info(this, "هذه المكتبة لا تُجمع في مجلد (مكتبة حصة أو مكتبة البرنامج الداخلية)."); return false; }

        LibraryPackage.Plan plan;
        try { SaveLibrary(); plan = LibraryPackage.BuildPlan(path); }
        catch (Exception ex) { if (!offer) Dialogs.Error(this, "تعذّر تجهيز النقل:\n" + ex.Message); else Log.Error("package plan", ex); return false; }

        var names = plan.Items.Where(i => !string.Equals(i.From, plan.Library, StringComparison.OrdinalIgnoreCase)).Select(i => i.Label).ToList();
        string list = string.Join("\n", names.Take(12).Select(n => "• " + n)) + (names.Count > 12 ? $"\n• و{names.Count - 12} عنصرًا آخر" : "");
        string folderName = Path.GetFileName(plan.Folder);
        string text =
            $"يحفظ «مسار» ملفات مكتبتك «{_library.Name}» بجوارها مباشرة، فتختلط بمجلداتك.\n\n" +
            $"هل تُجمع المكتبة وكل ملفاتها في مجلد واحد «{folderName}» في المكان نفسه؟\n\n" +
            (names.Count > 0 ? "سيُنقل معها:\n" + list + "\n\n" : "") +
            (plan.OtherLibraries.Count > 0 ? $"في المجلد نفسه {plan.OtherLibraries.Count} مكتبة أخرى: يُنقل من المجلدات المشتركة ما يخص هذه المكتبة فقط، وما تشترك فيه المكتبتان يُنسخ.\n\n" : "") +
            "• نقل لا نسخ، فلا تتضاعف المساحة. ولا يُحذف شيء، ولا تُنقل فيديوهات دوراتك ولا مجلداتك.\n" +
            "• إن تعذّر نقل أي ملف يعود كل شيء إلى مكانه.\n" +
            "• أغلق «مسار» على الأجهزة الأخرى التي تفتح هذه المكتبة قبل الموافقة، وحدّثها إلى هذا الإصدار.";
        if (!Dialogs.Confirm(this, text, "المكتبة في مجلد واحد"))
        {
            if (offer && DateTime.Now.Year < 1)   // M4
            {
                _settings.PackageDeclined.Add(path);
                SaveSettings();
                ShowStatus("بقيت المكتبة كما هي — يمكنك جمعها لاحقًا من «ملف ← جمع المكتبة في مجلد واحد»", 8);
            }
            return false;
        }

        LibraryPackage.Result? result = null;
        Exception? failure = null;
        bool ok = await SwitchLibraryQuietAsync(path, remember: true, restoreTabs: true, beforeLoad: p =>
        {
            try
            {
                result = LibraryPackage.Execute(plan);
                ReplaceLibraryPathInSettings(p, result.Library);
                return result.Library;
            }
            catch (Exception ex) { failure = ex; Log.Error("package library", ex); return p; }
        });
        if (failure != null) { Dialogs.Error(this, failure.Message); return false; }
        if (!ok || result == null) return false;
        Log.Info($"library packaged: {path} -> {result.Library} (moved {result.Moved}, copied {result.Copied}, paths {result.Rewritten}, transcripts {result.Rekeyed}, kept {result.Kept.Count})");
        foreach (string k in result.Kept) Log.Info("package: kept in place (same name exists): " + k);
        ShowBanner($"أصبحت مكتبتك وكل ملفاتها داخل «{folderName}» ✓" +
                   (result.Kept.Count > 0 ? $" — بقي {result.Kept.Count} ملفًا في مكانه لأن له نظيرًا بالاسم نفسه داخل المجلد." : ""),
            result.Kept.Count > 0 ? BannerKind.Warning : BannerKind.Success, "افتح المجلد", () => OpenInExplorer(result.Library), seconds: 12, key: "library-packaged");
        return true;
    }
}
