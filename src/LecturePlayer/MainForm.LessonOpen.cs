using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// «📂 افتح حصة»: يختار ملف الحصة المضغوط (من الشريط أو القائمة أو الرئيسية، أو يسحبه على البرنامج)، فيرى ما فيها،
/// ثم تُفتح في مكتبة خاصة بها (لا في مكتبتك): رف واحد باسمها فيه الكتب والسبورات والدفتر والعروض، ومحاضرة فيها الفيديوهات
/// والروابط والتسجيلات — انظر <see cref="MainForm.EnterLessonLibraryAsync"/>.
/// ملف الحصة نفسه مرة ثانية (تحديث من المعلم): تحديث في «حصص فتحتها» أو نسخة جديدة. والحزم القديمة (جلسة v1) تُفتح بالطريقة نفسها.
/// </summary>
internal partial class MainForm
{
    internal const string LessonsInbox = "حصص";
    /// <summary>للفحص: «حدّث الموجودة» (true) أو «نسخة جديدة» (false) من غير شباك.</summary>
    /// <summary>للفحص: نسخة جديدة من حصة فتحتها — true «حدّث إلى النسخة الجديدة»، false «افتح نسختي السابقة» (null = الشباك).</summary>
    internal bool? SmokeLessonUpdate;

    /// <summary>manifest الحصة أو الجلسة من ملف ZIP (من غير فك) — null لو مش حصة.</summary>
    internal static JsonObject? PeekSessionManifest(string zip)
    {
        try
        {
            using var z = ZipFile.OpenRead(zip);
            var e = z.GetEntry(SessionManifest);
            if (e == null) return null;
            using var r = new StreamReader(e.Open(), Encoding.UTF8);
            return JsonNode.Parse(r.ReadToEnd()) as JsonObject;
        }
        catch { return null; }
    }

    internal static bool IsLessonZip(string path) =>
        File.Exists(path) && path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && PeekSessionManifest(path) != null;

    internal void OpenLessonFileDialog()
    {
        string? zip = SmokeOpenPath;
        if (zip == null)
        {
            using var dlg = new OpenFileDialog { Title = "اختر ملف الحصة (ملف مضغوط من «مسار» أرسله معلمك)", Filter = "حصة من «مسار» (ZIP)|*.zip", RestoreDirectory = true };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            zip = dlg.FileName;
        }
        _ = RunExclusiveAsync("فتح الحصة", () => OpenLessonFileAsync(zip));
    }

    /// <summary>يعرض ما في الحصة، ثم يفتحها في مكتبة خاصة بها. يرجّع الحصة (أو null لو اتلغت أو فشلت).</summary>
    internal async Task<StudySession?> OpenLessonFileAsync(string zip)
    {
        var m = PeekSessionManifest(zip);
        if (m == null)
        {
            // رف متشارك عادي (من غير حصة): يدخل مكتبتك
            if (ShelfShare.PeekName(zip) != null)
            {
                if (!EnsureLibraryForLesson("الرف المشترك يُضاف إلى مكتبة على جهازك.")) return null;
                await ReceiveSharedShelfAsync(zip, null);
                return null;
            }
            Dialogs.Error(this, "هذا الملف ليس حصة من «مسار».\nاطلب من معلمك ملف «… — مسار.zip» الذي يحفظه عند «إنهاء الحصة».");
            return null;
        }
        string name = (string?)m["name"] ?? Path.GetFileNameWithoutExtension(zip);
        string? lessonId = (string?)m["lessonId"];
        string? created = (string?)m["created"];
        var existing = lessonId == null ? null : ReceivedLessons(40).FirstOrDefault(x => x.LessonId == lessonId);
        // الملف نفسه مرة ثانية (نفس وقت التصدير): نسختك تُفتح مباشرة بشرحك — بلا سؤال
        if (existing != null && created != null && existing.Created == created) return await OpenReceivedLessonAsync(existing);
        // «افتح نسختي السابقة» لنسخة من إصدار سابق (بلا وقت تصدير محفوظ): يُحفظ وقت هذا الملف، فيفتح مباشرة في المرة القادمة
        async Task<StudySession?> OpenPrevious()
        {
            if (existing!.Created == null && created != null) { existing.Created = created; try { Storage.SaveSettings(_settings); } catch { } }
            return await OpenReceivedLessonAsync(existing);
        }
        if (existing != null && SmokeLessonUpdate is bool forced)
        {
            // للفحص بدل الزرّين: false = «افتح نسختي السابقة»
            if (!forced) return await OpenPrevious();
        }
        else if (!SmokeTest.Active || SmokeDialogShots)
        {
            var items = (m["items"] as JsonArray ?? m["tabs"] as JsonArray ?? new()).OfType<JsonObject>().ToList();
            var videos = (m["videos"] as JsonArray ?? new()).OfType<JsonObject>().ToList();
            using var kit = new FormKit("📂 افتح حصة", 560);
            kit.Header(name);
            string? cls = (string?)m["class"];
            var info = new List<string>();
            if (cls != null) info.Add("المجموعة: " + cls);
            info.Add($"{items.Count} ملف (كتب وسبورات ودفتر وعروض)");
            int files = videos.Count(v => v["file"] != null), links = videos.Count(v => v["url"] != null);
            if (files > 0) info.Add($"{files} فيديو");
            if (links > 0) info.Add($"{links} رابط يوتيوب");
            kit.Note(string.Join("  ·  ", info) + $"\nحجم الملف {YtDlp.FormatSize(new FileInfo(zip).Length)}", 40, Theme.Text);
            if ((string?)m["homework"] is { Length: > 0 } hw) kit.Note("الواجب: " + FirstLine(hw), 22, Theme.Text);
            if (existing != null)
            {
                // نسخة جديدة من المعلم: زرّان واضحان
                kit.Header("نسخة جديدة من حصة فتحتها");
                kit.Note($"فتحت «{existing.Name}» من قبل ({RelativeDay(existing.OpenedUtc)}). وهذا الملف نسخة أحدث منها من معلمك.", 22, Theme.Text);
                kit.Note("«حدّث» يفتح النسخة الجديدة ويضعها مكان القديمة في «حصص فتحتها». والنسخة القديمة وشرحك عليها يبقيان في مجلدها على جهازك.");
                kit.Buttons("حدّث إلى النسخة الجديدة", "إلغاء", ("افتح نسختي السابقة", () => kit.Form.DialogResult = DialogResult.Retry));
            }
            else
            {
                kit.Note("تُفتح الحصة في مكتبة خاصة بها: لا يدخل شيء منها مكتبتك" + (HasLibrary && !IsLessonLibrary ? $" «{_library.Name}»، وتعود إليها عند «إغلاق الحصة»." : "، ويعود البرنامج كما كان عند «إغلاق الحصة»."), 40);
                kit.Buttons("📂  افتح الحصة");
            }
            if (SmokeShowDialog(kit, existing != null ? "lesson-open-update" : "lesson-open")) return null;
            var answer = kit.Show(this);
            if (answer == DialogResult.Retry && existing != null) return await OpenPrevious();
            if (answer != DialogResult.OK) return null;
        }
        // مكان الحصة: مجلد باسمها (جديد وفارغ) فيه مكتبتها وملفاتها
        string root = SmokeLessonRoot ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "مسار", LessonsInbox);
        string safe = SafeFileName(name, "حصة");
        if (string.Equals(safe + Storage.LibraryExtension, ShelfShare.LibName, StringComparison.OrdinalIgnoreCase)) safe += " (حصة)";
        string dest = Path.Combine(root, safe);
        for (int i = 2; Directory.Exists(dest) && Directory.EnumerateFileSystemEntries(dest).Any(); i++) dest = Path.Combine(root, $"{safe} ({i})");
        string lib = Path.Combine(dest, safe + Storage.LibraryExtension);
        try
        {
            Directory.CreateDirectory(dest);
            Storage.SaveLibrary(lib, new CourseLibrary { Name = name, LessonOf = lessonId ?? "lesson" });
        }
        catch (Exception ex) { Dialogs.Error(this, "تعذّر تجهيز مكان الحصة:\n" + dest + "\n\n" + ex.Message); return null; }
        await EnterLessonLibraryAsync(lib);
        var r = await ReceiveSharedShelfAsync(zip, null, dest, openSession: true, exactFolder: true);
        var s = r != null ? LastImportedSession : null;
        if (s == null || !_library.Sessions.Contains(s))
        {
            // فشل الفك: نعود إلى مكتبتك، ومجلد الحصة الذي أنشأناه للتو يُزال (لا تتراكم مجلدات فارغة)
            await CloseReceivedLessonAsync();
            try { if (Directory.Exists(dest)) Directory.Delete(dest, recursive: true); } catch (Exception ex) { Log.Error("lesson folder cleanup", ex); }
            return null;
        }
        SaveLibrary();
        RememberReceivedLesson(s, lib, existing, created, (string?)m["class"]);
        if (_split.Panel2Collapsed) ToggleSidePanel();
        ShowLessonsView();
        return s;
    }

    /// <summary>للفحص: مكان فك الحصص بدل «المستندات».</summary>
    internal string? SmokeLessonRoot;

    /// <summary>
    /// بعد فك الحزمة: الحصة (v2) بمحتوياتها وسبورتها ودفترها وفيديوهاتها وروابطها، أو الجلسة القديمة (v1) بتبويبات كتبها.
    /// </summary>
    private StudySession? ImportSessionFromZip(string zipPath, ShelfShare.ImportResult r)
    {
        try
        {
            var m = PeekSessionManifest(zipPath);
            if (m == null) return null;
            bool lesson = (string?)m["kind"] == "lesson";
            var s = new StudySession
            {
                Name = (string?)m["name"] ?? r.Name,
                Plan = (string?)m["plan"],
                Homework = (string?)m["homework"]
            };
            string? Map(string? old) => old != null && r.IdMap.TryGetValue(old, out var id) && r.Books.Any(b => b.Id == id) ? id : null;
            foreach (var t in (m["items"] as JsonArray ?? m["tabs"] as JsonArray ?? new()).OfType<JsonObject>())
            {
                if ((string?)t["kind"] != WorkTab.BookKind || Map((string?)t["ref"]) is not { } id) continue;
                var tab = new WorkTab { Kind = WorkTab.BookKind, Ref = id, Title = (string?)t["title"], Page = (int?)t["page"] };
                if (s.Tabs.All(x => x.Ref != id)) s.Tabs.Add(tab);
            }
            if (lesson)
            {
                s.Lesson = true;
                s.LessonId = (string?)m["lessonId"];
                s.ImportedFrom = Path.GetFileName(zipPath);
                s.Items = s.Tabs.Select(t => t.Copy()).ToList();
                s.BoardId = Map((string?)m["board"]);
                s.NotebookId = Map((string?)m["notebook"]);
                if (s.NotebookId != null && r.Books.FirstOrDefault(b => b.Id == s.NotebookId) is { } nb) s.NotebookSection = NotebookFirstSection(nb);
                // الفيديوهات (فُكّت جنب الكتب في «videos/») والروابط والتسجيلات بعلاماتها
                string root = Path.GetFullPath(r.Folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                var added = new List<VideoItem>();
                foreach (var v in (m["videos"] as JsonArray ?? new()).OfType<JsonObject>())
                {
                    string? path = null;
                    if ((string?)v["file"] is { Length: > 0 } f)
                    {
                        string full = Path.GetFullPath(Path.Combine(root, f.Replace('/', Path.DirectorySeparatorChar)));
                        if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(full)) path = full;
                    }
                    else if ((string?)v["url"] is { } u && MediaFiles.IsUrl(u) && (u.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("http://", StringComparison.OrdinalIgnoreCase))) path = u;
                    if (path == null) continue;
                    var item = new VideoItem { Path = path, Title = (string?)v["title"] ?? Path.GetFileNameWithoutExtension(path), DurationMs = (long?)v["durationMs"] ?? 0 };
                    foreach (var bm in (v["bookmarks"] as JsonArray ?? new()).OfType<JsonObject>())
                        item.Bookmarks.Add(new Bookmark { TimeMs = (long?)bm["ms"] ?? 0, Note = (string?)bm["note"] ?? "" });
                    LessonGroup(s, create: true)!.Videos.Add(item);
                    if ((bool?)v["recording"] == true) s.Recordings.Add(path);
                    if (!item.IsOnline) added.Add(item);
                }
                if (added.Count > 0) QueueProbe(added);
            }
            try { File.Delete(Path.Combine(r.Folder, SessionManifest)); } catch { }
            _library.Sessions.Add(s);
            MarkDirty();
            return s;
        }
        catch (Exception ex) { Log.Error("import session", ex); return null; }
    }
}
