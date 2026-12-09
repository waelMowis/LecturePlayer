using System.Diagnostics;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// محاضرات من Google Drive بلا برنامج Google Drive على الجهاز: المحاضر يرفع المحاضرات إلى Drive ويشاركها، والمستخدم أضافها
/// إلى المكتبة من مجلد Google Drive على جهازه (G:\…). على جهاز آخر بلا Google Drive كانت تظهر «غير موجودة».
/// الحل: المستخدم يختار الملفات (أو مجلداتها) مرة واحدة في نافذة اختيار ملفات Google من جهازه، فيُحفظ معرّف كل ملف مع فيديوه
/// (<see cref="VideoItem.DriveId"/>) ويصل مع المكتبة إلى أجهزته. جهاز عليه الملف يشغّله من مساره كالعادة، وجهاز بلا الملف يشغّله
/// من Drive مباشرة بحساب «مسار» (عبر الوسيط المحلي: تقديم ورجوع، وتجديد الرمز وحده)، أو من نسخة منزّلة على هذا الجهاز.
/// صلاحية drive.file وحدها تكفي: ما يختاره المستخدم في نافذة Google يُسمح لـ«مسار» بقراءته على كل أجهزته، حتى الداخلة بالكود (QR).
/// </summary>
internal sealed partial class MainForm
{
    /// <summary>للفحص الآلي: بدل فتح نافذة Google يُرجع «المختار» والحساب الذي اختار به.</summary>
    internal static Func<GoogleAuth.PickResult>? PickDriveForTest;
    /// <summary>للفحص الآلي: جواب أسئلة الربط (نص السؤال ← نعم/لا).</summary>
    internal static Func<string, bool>? DriveConfirmForTest;
    /// <summary>للفحص الآلي: آخر تقرير أو رسالة من الربط.</summary>
    internal static string? LastDriveMessageForTest;

    /// <summary>ملفات قال Drive إنها لم تعد تُفتح (أُلغيت المشاركة أو حُذفت) في هذه الجلسة.</summary>
    private readonly HashSet<string> _driveGone = new(StringComparer.Ordinal);
    private bool _driveBusy;
    /// <summary>الفيديو الذي يعمل الآن من Drive (لرسائل الخطأ والتقطيع).</summary>
    private VideoItem? _driveStreaming;
    private int _driveStalls;
    private float _driveLastCache = 100;
    private bool _driveStallOffered;

    internal const string DrivePseudoPrefix = @"gdrive:\";
    private static string DriveOfflineDir => Path.Combine(Storage.AppDataDir, "offline", "drive");

    /// <summary>نسخة منزّلة على هذا الجهاز من ملف Drive (أو null).</summary>
    private string? DriveOfflineFile(VideoItem v) =>
        !v.IsOnline && _settings.OfflineFiles.TryGetValue(v.Path, out var f) && FileCache.Exists(f) ? f : null;

    /// <summary>يُشغَّل من Drive: مربوط، والملف ليس على هذا الجهاز ولا نسخة منه، وفيه حساب، وDrive لم يرفضه.</summary>
    private bool PlaysFromDrive(VideoItem v) => v.HasDrive && !v.IsOnline && Account != null && !FileCache.Exists(v.LocalPath)
                                                && DriveOfflineFile(v) == null && !_driveGone.Contains(v.DriveId!);

    private bool DriveConfirm(string text, string title = "Google Drive") =>
        DriveConfirmForTest != null ? DriveConfirmForTest(text) : Dialogs.Confirm(this, text, title);

    private void ShowDriveReport(string text, string title = "محاضرات من Google Drive")
    {
        LastDriveMessageForTest = text;
        Dialogs.Info(this, text, title);
    }

    /// <summary>فيديو أُضيف من Drive مباشرة (ليس على أي جهاز): مساره اسم يدل عليه لا ملف.</summary>
    internal static string DrivePseudoPath(GoogleDrive.RemoteFile f) => DrivePseudoPrefix + f.Id + @"\" + f.Name;
    internal static bool IsDrivePseudoPath(string? p) => p != null && p.StartsWith(DrivePseudoPrefix, StringComparison.OrdinalIgnoreCase);

    // =====================================================================
    //  الربط
    // =====================================================================

    /// <summary>
    /// «اربط بـ Google Drive»: نافذة Google لاختيار المحاضرات المشاركة، ثم ربطها بفيديوهات الدورة أو المحاضرة أو الفيديو الذي فُتح منه الأمر
    /// (أو المكتبة كلها من قائمة الحساب).
    /// </summary>
    internal async Task LinkDriveLecturesAsync(Course? course = null, LectureGroup? group = null, VideoItem? single = null, bool again = false)
    {
        if (_driveBusy) { ShowStatus("الربط بـ Google Drive يعمل بالفعل…", 4); return; }
        if (!HasLibrary) { Dialogs.Info(this, "افتح مكتبتك أولًا: المحاضرات تُربط بفيديوهاتها فيها."); return; }
        if (Account is null)
        {
            if (!DriveConfirm("تشغيل المحاضرات من Google Drive يحتاج الدخول بحساب Google في «مسار» أولًا (الحساب الذي شاركه المحاضر معه). هل تريد الدخول الآن؟", "محاضرات من Google Drive")) return;
            if (!await SignInAsync(device: false, sharedChoice: false) || Account is null) return;
        }
        var a = Account!;
        if (a.SharedDevice && !PickerFaked)
        {
            Dialogs.Info(this, "اختر المحاضرات من جهازك الشخصي (نافذة اختيار الملفات تفتح في المتصفح بحسابك).\n\nبعدها تعمل المحاضرات على هذا الجهاز أيضًا مع مكتبتك.", "محاضرات من Google Drive");
            return;
        }
        if (!PickerFaked && !GoogleAuth.DesktopConfigured) { Dialogs.Error(this, "تسجيل الدخول بـ Google غير مُعدّ في هذه النسخة من البرنامج."); return; }
        // جهاز عليه برنامج Google Drive: أرقام الملفات من الجهاز نفسه، ونافذة Google تعرض ملفات الدورة وحدها (Ctrl+A)
        if (!again && await TryLinkFromLocalDriveAsync(course, group, single, a)) return;
        string what = single != null ? $"ملف الفيديو «{single.Title}» نفسه (ولو كان اسمه في Drive مختلفًا)"
            : group != null ? $"مجلد المحاضرة «{group.Name}» أو ملفاتها"
            : course != null ? $"مجلد الدورة «{course.Name}» (أو ملفاتها)"
            : "ملفات الفيديو نفسها (يمكنك تحديد عدة ملفات معًا)، أو مجلد المحاضرات كله";
        if (PickDriveForTest == null && !again && !Dialogs.Confirm(this,
                "ستفتح صفحة Google لاختيار المحاضرات من Google Drive (من «مشاركة معي» أو من مجلداتك).\n\n" +
                $"• اختر {what}.\n" +
                "• «مسار» يربط كل ملف بالفيديو الذي يحمل اسمه، فيعمل من Drive على أي جهاز ليس عليه الملف.\n" +
                "• «مسار» يقرأ ما تختاره فقط، ولا يغيّر شيئًا في Drive.\n\nمتابعة؟", "محاضرات من Google Drive")) return;

        _driveBusy = true;
        try
        {
            GoogleAuth.PickResult pick;
            using (var pickCts = new CancellationTokenSource(TimeSpan.FromMinutes(15)))
            {
                ShowBanner("اختر المحاضرات في صفحة Google التي فُتحت، ثم عد إلى «مسار».", BannerKind.Info, "إلغاء", () => pickCts.Cancel(), seconds: 0, key: "drive-pick");
                try
                {
                    pick = PickDriveForTest != null ? PickDriveForTest()
                        : await GoogleAuth.PickDesktopAsync(url => { if (OpenBrowserForTest != null) OpenBrowserForTest(url); else OpenInBrowser(url); }, pickCts.Token, a.Email);
                }
                catch (OperationCanceledException) { ShowStatus("أُلغي اختيار المحاضرات", 4); return; }
                catch (Exception ex) { Log.Error("drive picker", ex); Dialogs.Error(this, ex is GoogleAuth.AuthException ? ex.Message : "تعذّر فتح نافذة Google:\n" + ex.Message); return; }
                finally { HideBanner("drive-pick"); }
            }
            if (pick.Ids.Count == 0) { ShowStatus("لم تختر أي ملف", 4); return; }
            // اختار بحساب غير حساب «مسار»: حساب «مسار» لن يُسمح له بالملفات، فلا ربط يفشل لاحقًا على الأجهزة الأخرى
            if (pick.Email is { Length: > 0 } picker && !string.Equals(picker, a.Email, StringComparison.OrdinalIgnoreCase))
            {
                LastDriveMessageForTest = $"اخترت الملفات بحساب {picker}، و«مسار» مسجَّل بحساب {a.Email}.";
                Dialogs.Error(this, LastDriveMessageForTest + "\n\nلم يُربط شيء: الملفات تُفتح للحساب الذي اختارها فقط. " +
                                    $"أعد الاختيار بحساب {a.Email} (من زر الحساب في صفحة Google)، أو ادخل في «مسار» بحساب {picker}.", "حساب مختلف");
                return;
            }

            DriveCollect found;
            using (var readCts = new CancellationTokenSource())
            {
                ShowBanner("جارٍ قراءة المحاضرات المختارة من Google Drive…", BannerKind.Info, "إلغاء", () => readCts.Cancel(), seconds: 0, key: "drive-read");
                try
                {
                    found = await CollectDriveMediaAsync(new GoogleDrive(DriveHttp, AccessTokenAsync), pick.Ids, readCts.Token,
                        n => ShowStatus($"جارٍ قراءة المحاضرات من Google Drive… ({n} ملف)", 30));
                }
                catch (OperationCanceledException) { ShowStatus("أُلغيت قراءة المحاضرات — لم يتغير شيء", 4); return; }
                catch (GoogleAuth.AuthException) { ShowStatus("", 1); return; }   // انتهى الدخول: شريط الحساب يقول ذلك
                catch (HttpRequestException ex) { Log.Error("drive collect", ex); ShowStatus("", 1); Dialogs.Error(this, "لا يوجد اتصال بالإنترنت، أو تعذّر الوصول إلى Google Drive. جرّب مرة أخرى بعد عودة الإنترنت."); return; }
                catch (Exception ex) { Log.Error("drive collect", ex); ShowStatus("", 1); Dialogs.Error(this, "تعذّرت قراءة الملفات من Google Drive:\n" + ex.Message); return; }
                finally { HideBanner("drive-read"); }
            }
            ShowStatus("", 1);
            ApplyDriveLinks(found, course, group, single);
        }
        finally { _driveBusy = false; }
    }

    /// <summary>يطبّق ما قُرئ من Drive على النطاق (فيديو، محاضرة، دورة، أو المكتبة)، ثم يعرض التقرير.</summary>
    internal void ApplyDriveLinks(DriveCollect found, Course? course, LectureGroup? group, VideoItem? single)
    {
        var singleGroup = single != null ? _library.FindGroupOf(single) : null;
        List<LectureGroup> groups = single != null ? (singleGroup != null ? new List<LectureGroup> { singleGroup } : new List<LectureGroup>())
            : group != null ? new List<LectureGroup> { group }
            : course != null ? course.Groups.ToList()
            : _library.AllGroups.ToList();
        List<VideoItem> scope = single != null && singleGroup == null ? new List<VideoItem> { single } : groups.SelectMany(g => g.Videos).ToList();
        var media = found.Files.Where(DriveLinks.IsMediaFile).ToList();

        CommitNotes();
        string before = Storage.Serialize(_library);
        DriveLinks.Result r;
        if (single != null && media.Count > 0 && (media.Count == 1 || DriveConfirm(
                $"اخترت {media.Count} ملفات من قائمة فيديو واحد.\n\nنعم = اربط الأول («{media[0].Name}») بـ«{single.Title}» فقط.\nلا = طابقها كلها بالاسم في المحاضرة.", "ربط فيديو")))
        {
            // من قائمة فيديو واحد: الملف المختار هو ملفه، ولو اختلف الاسم (ويستبدل الربط القديم)
            r = new DriveLinks.Result();
            var f = media[0];
            if (single.DriveId == f.Id) r.AlreadyLinked++;
            else { single.DriveId = f.Id; single.Touch(); r.Linked++; r.LinkedVideos.Add(single); }
        }
        else r = DriveLinks.Apply(scope, found.Files, id => id != null && found.FolderNames.TryGetValue(id, out var n) ? n : null);
        foreach (var v in r.LinkedVideos) _driveGone.Remove(v.DriveId!);

        int attachments = 0;
        foreach (var g in groups)
        {
            int n = DriveLinks.ApplyAttachments(g.Attachments, found.Files);
            if (n > 0) { attachments += n; g.InfoUpdatedUtc = DateTime.UtcNow; }
        }
        r.LinkedAttachments = attachments;

        // ملفات في Drive ليست في الدورة (المحاضر أضاف فيديو جديدًا): تُعرض للإضافة
        int added = 0;
        bool offered = false;
        var target = course ?? (group != null ? _library.FindCourseOf(group) : null);
        if (single == null && target != null && r.Unmatched.Count > 0)
        {
            offered = true;
            string names = string.Join("، ", r.Unmatched.Take(5).Select(f => f.Name)) + (r.Unmatched.Count > 5 ? "…" : "");
            string into = group != null ? $"المحاضرة «{group.Name}»" : $"الدورة «{target.Name}» (كل مجلد في محاضرة باسمه)";
            if (DriveConfirm($"في Google Drive {r.Unmatched.Count} فيديو ليس في {(group != null ? "المحاضرة" : "الدورة")}: {names}\n\nأضفها إلى {into}؟ تعمل من Drive مباشرة.", "فيديوهات جديدة في Drive"))
                added = AddDriveFiles(target, group, r.Unmatched, found.FolderNames);
        }

        bool changed = r.Linked > 0 || attachments > 0 || added > 0;
        Log.Info($"drive link: scope={(single != null ? "video" : group != null ? "group" : course != null ? "course" : "library")} files={found.Files.Count} media={media.Count} linked={r.Linked} already={r.AlreadyLinked} unmatched={r.Unmatched.Count} ambiguous={r.Ambiguous.Count} attachments={attachments} added={added} unreadable={found.UnreadableFolders.Count}");
        if (changed)
        {
            _undo.Push("ربط بـ Google Drive", before);
            MarkDirty(); SaveLibrary(); RebuildTree();
            ScheduleSync(TimeSpan.FromSeconds(3));
        }
        ShowStatus(r.Linked + added > 0 ? $"رُبطت {r.Linked + added} محاضرة بـ Google Drive ✓" : "", 6);
        var notLinked = single != null ? new List<VideoItem>()
            : scope.Where(v => !v.IsOnline && v.Path.Length > 0 && !v.HasDrive).ToList();
        ShowDriveReport(DriveLinkReport(r, found, added, offered, notLinked));
        // مجلد لم يسمح Google بقراءة ما فيه: خطوة موجّهة لاختيار ملفاته نفسها
        if (found.UnreadableFolders.Count > 0 && DriveConfirm(
                $"افتح نافذة Google مرة أخرى، وادخل المجلد «{found.UnreadableFolders[0]}»، واضغط Ctrl+A لتحديد كل ما فيه ثم «اختيار». متابعة؟", "اختر ملفات المجلد"))
            BeginInvoke(() => _ = LinkDriveLecturesAsync(course, group, single, again: true));
    }

    /// <summary>يضيف ملفات Drive إلى الدورة: في المحاضرة نفسها، أو في محاضرة باسم مجلدها (تُنشأ إن لم توجد).</summary>
    private int AddDriveFiles(Course course, LectureGroup? into, IEnumerable<GoogleDrive.RemoteFile> files, IReadOnlyDictionary<string, string> folders)
    {
        int n = 0;
        foreach (var f in files)
        {
            var g = into;
            if (g == null)
            {
                string name = f.Parent != null && folders.TryGetValue(f.Parent, out var fn) ? fn : course.Name;
                g = course.Groups.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                if (g == null)
                {
                    g = new LectureGroup { Name = name, InfoUpdatedUtc = DateTime.UtcNow };
                    course.Groups.Add(g);
                }
            }
            var v = new VideoItem { Path = DrivePseudoPath(f), Title = Path.GetFileNameWithoutExtension(f.Name), DriveId = f.Id, IsNew = true };
            v.Touch();
            g.Videos.Add(v);
            n++;
        }
        return n;
    }

    internal sealed record DriveCollect(List<GoogleDrive.RemoteFile> Files, Dictionary<string, string> FolderNames, List<string> UnreadableFolders);

    /// <summary>الملفات المختارة، وما داخل المجلدات المختارة (حتى ستة مستويات)، وأسماء مجلداتها (لحسم الأسماء المكررة).</summary>
    internal static async Task<DriveCollect> CollectDriveMediaAsync(GoogleDrive drive, IEnumerable<string> ids, CancellationToken ct, Action<int>? progress = null)
    {
        var files = new List<GoogleDrive.RemoteFile>();
        var folders = new Dictionary<string, string>(StringComparer.Ordinal);
        var unreadable = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        async Task Visit(GoogleDrive.RemoteFile f, int depth)
        {
            ct.ThrowIfCancellationRequested();
            if (!seen.Add(f.Id)) return;
            if (!f.IsFolder)
            {
                files.Add(f);
                if (files.Count % 20 == 0) progress?.Invoke(files.Count);
                return;
            }
            folders[f.Id] = f.Name;
            if (depth > 6) return;
            var children = await drive.ListChildrenAsync(f.Id, ct);
            if (children.Count == 0) { unreadable.Add(f.Name); return; }
            foreach (var c in children) await Visit(c, depth + 1);
        }

        foreach (string id in ids)
            if (await drive.GetAsync(id, ct) is { } f) await Visit(f, 0);
        // مجلد كل ملف مختار وحده (لحسم الأسماء المكررة) — إن كان «مسار» يراه
        foreach (string? parent in files.Select(f => f.Parent).Distinct().ToList())
            if (parent != null && !folders.ContainsKey(parent) && await drive.GetAsync(parent, ct) is { IsFolder: true } p)
                folders[parent] = p.Name;
        progress?.Invoke(files.Count);
        return new DriveCollect(files, folders, unreadable);
    }

    private static string DriveLinkReport(DriveLinks.Result r, DriveCollect found, int added, bool addOffered, List<VideoItem> notLinked)
    {
        static string Few(IEnumerable<string> names, int count) => string.Join("، ", names.Take(5)) + (count > 5 ? "…" : "");
        var lines = new List<string>();
        if (r.Linked > 0) lines.Add($"✓ رُبطت {r.Linked} محاضرة: تعمل الآن من Google Drive على أي جهاز ليس عليه الملف (بعد الدخول بحسابك في «مسار»).");
        if (added > 0) lines.Add($"✓ أُضيف {added} فيديو جديد من Drive (عليه علامة «جديد»).");
        if (r.LinkedAttachments > 0) lines.Add($"✓ رُبط {r.LinkedAttachments} مرفق (PDF وغيره): يُفتح من Drive على الجهاز الذي ليس عليه.");
        if (r.AlreadyLinked > 0) lines.Add($"• {r.AlreadyLinked} مربوطة من قبل.");
        if (r.Ambiguous.Count > 0)
            lines.Add($"• لم تُربط {r.Ambiguous.Count} لأن هنا أكثر من فيديو بالاسم نفسه: " + Few(r.Ambiguous, r.Ambiguous.Count)
                      + "\n  اربط كل واحد منها من قائمته (بالنقر بزر الفأرة الأيمن على الفيديو).");
        if (r.Unmatched.Count > 0 && added == 0)
            lines.Add($"• {r.Unmatched.Count} ملف ليس هنا فيديو باسمه: " + Few(r.Unmatched.Select(f => f.Name), r.Unmatched.Count)
                      + (addOffered ? "" : "\n  أضفها كعادتك، أو اربطها من قائمة الدورة لتُعرض عليك إضافتها."));
        if (notLinked.Count > 0)
            lines.Add($"• ما زال {notLinked.Count} فيديو هنا بلا ربط: " + Few(notLinked.Select(v => v.Title), notLinked.Count));
        if (found.UnreadableFolders.Count > 0)
            lines.Add("• لم يسمح Google بقراءة ما داخل المجلد «" + string.Join("»، «", found.UnreadableFolders.Take(3)) + "». افتح المجلد في النافذة واختر ملفات الفيديو نفسها (Ctrl+A).");
        if (!found.Files.Any(DriveLinks.IsMediaFile) && found.UnreadableFolders.Count == 0) lines.Add("لم يكن فيما اخترته ملفات فيديو أو صوت.");
        if (lines.Count == 0) lines.Add("لم يُربط شيء.");
        return string.Join("\n\n", lines);
    }

    // =====================================================================
    //  فك الربط
    // =====================================================================

    /// <summary>فك الربط: يرجع الفيديو لملفه على الجهاز فقط. «""» تصل إلى كل الأجهزة ولا تعيد نسخة قديمة الربط.</summary>
    internal void UnlinkDrive(IReadOnlyCollection<VideoItem> videos, IEnumerable<Attachment> attachments, string label)
    {
        var linked = videos.Where(v => v.HasDrive).ToList();
        var atts = attachments.Where(x => !string.IsNullOrEmpty(x.DriveId)).ToList();
        if (linked.Count == 0 && atts.Count == 0) { ShowStatus("لا شيء مربوط هنا", 3); return; }
        if (linked.Count > 1 || atts.Count > 0)
        {
            string what = linked.Count > 0 ? $"{linked.Count} فيديو" + (atts.Count > 0 ? $" و{atts.Count} مرفق" : "") : $"{atts.Count} مرفق";
            if (!DriveConfirm($"فك ربط {what} في {label} بـ Google Drive؟\n\nتعمل من ملفاتها على هذا الجهاز فقط، وعلى أجهزتك الأخرى تظهر «غير موجودة». (Ctrl+Z يرجّعه)", "فك الربط")) return;
        }
        Checkpoint("فك الربط بـ Google Drive");
        foreach (var v in linked) { v.DriveId = ""; v.Touch(); }
        foreach (var g in _library.AllGroups.Where(g => g.Attachments.Any(atts.Contains)).ToList())
        {
            foreach (var x in g.Attachments.Where(atts.Contains)) x.DriveId = "";
            g.InfoUpdatedUtc = DateTime.UtcNow;
        }
        MarkDirty(); SaveLibrary(); RebuildTree();
        ScheduleSync(TimeSpan.FromSeconds(3));
        ShowStatus($"فُكّ ربط {linked.Count + atts.Count} بـ Google Drive", 5);
    }

    // =====================================================================
    //  المشاهدة بدون إنترنت
    // =====================================================================

    /// <summary>«⬇ نزّل للمشاهدة بدون إنترنت»: نسخة من ملف Drive في مجلد «مسار» على هذا الجهاز، والفيديو يعمل منها.</summary>
    internal async Task DownloadDriveOfflineAsync(IReadOnlyCollection<VideoItem> videos, string label)
    {
        var todo = videos.Where(v => v.HasDrive && !v.IsOnline && !FileCache.Exists(v.LocalPath) && DriveOfflineFile(v) == null).ToList();
        if (todo.Count == 0) { ShowStatus(videos.Any(v => v.HasDrive) ? $"«{label}» على هذا الجهاز بالفعل ✓" : "لا محاضرات مربوطة بـ Google Drive هنا", 4); return; }
        if (Account is null) { OfferSignInForDrive(todo[0]); return; }
        if (_driveBusy) { ShowStatus("عملية Google Drive أخرى تعمل…", 4); return; }
        _driveBusy = true;
        var drive = new GoogleDrive(DriveHttp, AccessTokenAsync);
        using var cts = new CancellationTokenSource();
        ShowBanner($"جارٍ تنزيل «{label}» من Google Drive للمشاهدة بدون إنترنت…", BannerKind.Info, "إيقاف", () => cts.Cancel(), seconds: 0, key: "drive-dl");
        int done = 0;
        var failed = new List<string>();
        try
        {
            for (int i = 0; i < todo.Count; i++)
            {
                var v = todo[i];
                string ext = Path.GetExtension(v.Path);
                if (ext.Length is 0 or > 6) ext = ".mp4";
                string dest = Path.Combine(DriveOfflineDir, v.DriveId + ext);
                long lastTick = 0;
                try
                {
                    await drive.DownloadAsync(v.DriveId!, dest, cts.Token, (got, total) =>
                    {
                        long now = Environment.TickCount64;
                        if (now - lastTick < 700) return;
                        lastTick = now;
                        string pct = total > 0 ? $" {got * 100 / total}%" : "";
                        Ui(() => ShowStatus($"⬇ ({i + 1} من {todo.Count}) {v.Title}{pct}", 5));
                    });
                    _settings.OfflineFiles[v.Path] = dest;
                    FileCache.Forget(dest);
                    done++;
                    RefreshVideo(v);
                }
                catch (GoogleDrive.DriveException ex) when (ex.Status is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Forbidden)
                {
                    _driveGone.Add(v.DriveId!);
                    failed.Add(v.Title + " (لم يعد Drive يسمح بفتحه)");
                    RefreshVideo(v);
                }
                catch (Exception ex) when (ex is not OperationCanceledException and not GoogleAuth.AuthException)
                {
                    Log.Error("drive offline " + v.DriveId, ex);
                    failed.Add(v.Title + (ex is HttpRequestException ? " (لا إنترنت)" : ""));
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (GoogleAuth.AuthException) { }
        finally
        {
            _driveBusy = false;
            HideBanner("drive-dl");
            if (done > 0) SaveSettings();
        }
        string msg = done > 0 ? $"⬇ نُزّل {done} من {todo.Count} للمشاهدة بدون إنترنت ✓" : "لم يُنزَّل شيء";
        if (failed.Count > 0) msg += " — تعذّر: " + string.Join("، ", failed.Take(3)) + (failed.Count > 3 ? "…" : "");
        LastDriveMessageForTest = msg;
        ShowStatus(msg, 8);
    }

    /// <summary>
    /// حذف النسخ المنزّلة (Drive أو يوتيوب). askKeep = «ارجع للإنترنت»: يسأل أتحذفها أم تبقى في مجلدها، وفي الحالتين يعمل الفيديو من الإنترنت.
    /// </summary>
    internal void RemoveOfflineCopies(IReadOnlyCollection<VideoItem> videos, string label, bool askKeep)
    {
        var copies = videos.Select(v => (V: v, F: _settings.OfflineFiles.TryGetValue(v.Path, out var f) ? f : null))
            .Where(x => x.F != null).Select(x => (x.V, F: x.F!)).ToList();
        if (copies.Count == 0) { ShowStatus("لا توجد نسخ منزّلة هنا", 3); return; }
        long bytes = copies.Sum(x => { try { return File.Exists(x.F) ? new FileInfo(x.F).Length : 0; } catch { return 0; } });
        var gone = copies.Where(x => x.V.IsOnline ? _settings.GoneOnline.Contains(PlaylistSync.Key(x.V.Path)) : !x.V.HasDrive && !FileCache.Exists(x.V.LocalPath)).ToList();
        string size = FormatBytes(bytes);
        string warn = gone.Count == 0 ? ""
            : $"\n\n⚠ {gone.Count} منها لم يعد موجودًا على {(gone[0].V.IsOnline ? "يوتيوب" : "Google Drive")} (" + string.Join("، ", gone.Take(3).Select(x => x.V.Title)) + "): الحذف نهائي، ولن تعمل بعده.";
        bool delete;
        if (askKeep)
        {
            string q = $"ارجع للإنترنت: «{label}» فيه {copies.Count} نسخة منزّلة ({size}).\n\nنعم = احذفها من الجهاز.\nلا = اتركها في مجلدها على الجهاز.\n\nفي الحالتين يعمل التشغيل من الإنترنت، وتقدّمك وملاحظاتك كما هي." + warn;
            delete = DriveConfirm(q, "ارجع للإنترنت");
        }
        else
        {
            if (!DriveConfirm($"حذف النسخة المنزّلة من «{label}» ({copies.Count} ملف، {size})؟\n\nيبقى في المكتبة ويعمل من الإنترنت." + warn, "حذف النسخة المنزّلة")) return;
            delete = true;
        }
        foreach (var (v, f) in copies)
        {
            if (delete)
                try { if (File.Exists(f) && v != _currentVideo) File.Delete(f); } catch (Exception ex) { Log.Error("offline-delete", ex); }
            _settings.OfflineFiles.Remove(v.Path);
            FileCache.Forget(f);
            RefreshVideo(v);
        }
        SaveSettings();
        ShowStatus(delete ? $"حُذفت {copies.Count} نسخة ({size}) — يعمل من الإنترنت" : $"«{label}» يعمل من الإنترنت، والنسخ باقية في مجلدها", 6);
    }

    private static string FormatBytes(long b) =>
        b >= 1L << 30 ? $"{b / (double)(1L << 30):0.#} جيجا" : b >= 1L << 20 ? $"{b / (double)(1L << 20):0} ميجا" : $"{Math.Max(1, b / 1024)} كيلو";

    // =====================================================================
    //  التشغيل
    // =====================================================================

    /// <summary>تشغيل فيديو مربوط من Google Drive: الوسيط المحلي يطلبه برمز الحساب (والرمز يتجدد وحده)، وVLC يقدّم ويرجع كالملف.</summary>
    private async Task PlayFromDriveAsync(int request, VideoItem v, long startMs)
    {
        _resolveCts?.Cancel();
        var cts = _resolveCts = new CancellationTokenSource();
        string id = v.DriveId!;
        _driveStreaming = v;
        _driveStalls = 0; _driveLastCache = 100; _driveStallOffered = false;
        ShowStatus($"يعمل «{v.Title}» من Google Drive…", 10);
        try
        {
            // قبل التشغيل: هل الملف ما زال يُفتح؟ وهل فيه إنترنت؟ (رسالة واضحة بدل «الفيديو لا يعمل»)
            GoogleDrive.RemoteFile? meta;
            try { meta = await new GoogleDrive(DriveHttp, AccessTokenAsync).GetAsync(id, cts.Token); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cts.IsCancellationRequested)
            {
                if (request != _playRequest || _closing) return;
                Log.Info("drive play offline: " + ex.Message);
                LastDriveMessageForTest = "offline";
                ShowBanner($"«{v.Title}» على Google Drive ويحتاج إنترنت.\nلما يرجع النت نزّله للمشاهدة بدون إنترنت (من قائمة الفيديو ← Google Drive).",
                    BannerKind.Warning, "أعد المحاولة", () => { if (_library.FindGroupOf(v) is { } g) PlayVideo(g, v, startMs); }, seconds: 15, key: "drive-net");
                return;
            }
            if (request != _playRequest || _closing) return;
            if (meta == null)
            {
                _driveGone.Add(id);
                RefreshVideo(v);
                LastDriveMessageForTest = "gone";
                ShowBanner($"لم يعد Google Drive يسمح بفتح «{v.Title}» (أُلغيت المشاركة أو حُذف الملف).", BannerKind.Error,
                    "أعد الربط…", () => _ = LinkDriveLecturesAsync(single: v), seconds: 20, key: "drive-gone");
                return;
            }
            string token = await AccessTokenAsync(false, cts.Token);
            if (request != _playRequest || _closing) return;
            static IReadOnlyDictionary<string, string> Auth(string t) => new Dictionary<string, string> { ["Authorization"] = "Bearer " + t };
            string local = StreamProxy.Shared.Register(GoogleDrive.MediaUrl(id), Auth(token), async ct =>
            {
                string fresh = await AccessTokenAsync(true, ct);
                return (GoogleDrive.MediaUrl(id), Auth(fresh));
            }, out _);
            Log.Info("drive stream: " + id);
            PlayStream(local, null, null, null, startMs);
        }
        catch (OperationCanceledException) { }
        catch (GoogleAuth.AuthException) { ShowStatus("انتهى تسجيل الدخول: سجّل الدخول مرة أخرى لتشغيل المحاضرة من Google Drive", 8); }
        catch (Exception ex)
        {
            if (request != _playRequest || _closing) return;
            Log.Error("drive play " + id, ex);
            ShowStatus("تعذّر تشغيل المحاضرة من Google Drive: " + ex.Message, 8);
        }
    }

    /// <summary>خطأ من المشغّل والفيديو يعمل من Drive: الرسالة نفسها مع اقتراح تنزيله وتجربته من الجهاز.</summary>
    private bool TryExplainDriveError()
    {
        var v = _currentVideo;
        if (v == null || v != _driveStreaming || !PlaysFromDrive(v)) return false;
        ShowBanner($"هذا الفيديو لا يعمل من Google Drive — قد تكون صيغته غير مدعومة في المشغّل أو الملف ناقصًا.\nنزّله على الجهاز وجرّبه منه.",
            BannerKind.Error, "⬇ نزّله", () => _ = DownloadDriveOfflineAsync(new[] { v }, v.Title), seconds: 15, key: "drive-error");
        return true;
    }

    /// <summary>النت ضعيف والمحاضرة من Drive تقطّع (توقفت للتحميل 3 مرات): يُقترح تنزيلها.</summary>
    private void WireDriveStalls()
    {
        _mp.Buffering += (_, e) =>
        {
            if (_driveStreaming == null) return;
            float cache = e.Cache;
            Ui(() =>
            {
                var v = _driveStreaming;
                if (v == null || v != _currentVideo || _driveStallOffered || !PlaysFromDrive(v)) return;
                if (cache < 100 && _driveLastCache >= 100 && _mp.Time > 3000) _driveStalls++;
                _driveLastCache = cache;
                if (_driveStalls < 3) return;
                _driveStallOffered = true;
                ShowBanner("النت ضعيف والمحاضرة بتقطّع. نزّلها على الجهاز وشغّلها بدون انتظار.", BannerKind.Warning,
                    "⬇ نزّلها", () => _ = DownloadDriveOfflineAsync(new[] { v }, v.Title), seconds: 20, key: "drive-slow");
            });
        };
    }

    /// <summary>فيديو مربوط بـ Drive وغير متاح: بلا حساب يُعرض الدخول، ومرفوض من Drive يُعرض إعادة الربط (بدل «حدّد مكانه»).</summary>
    private bool OfferSignInForDrive(VideoItem v)
    {
        if (!v.HasDrive) return false;
        if (Account != null)
        {
            if (!_driveGone.Contains(v.DriveId!)) return false;
            if (DriveConfirm($"لم يعد Google Drive يسمح بفتح «{v.Title}» (أُلغيت المشاركة أو حُذف الملف).\n\nأعد ربطه بملفه الآن؟", "محاضرات من Google Drive"))
                _ = LinkDriveLecturesAsync(single: v);
            return true;
        }
        if (DriveConfirm($"«{v.Title}» ليس على هذا الجهاز، لكنه مربوط بملفه في Google Drive.\n\nادخل بحساب Google في «مسار» ليعمل من Drive مباشرة. الدخول الآن؟", "محاضرات من Google Drive"))
            _ = SignInChooserAsync();
        return true;
    }

    /// <summary>مرفق ليس على هذا الجهاز ومربوط بملفه في Drive: يُنزَّل (مرة) ثم يُفتح (PDF في قارئ الكتب).</summary>
    private async Task FetchDriveAttachmentAsync(Attachment att)
    {
        if (Account is null)
        {
            if (DriveConfirm($"«{att.Name}» ليس على هذا الجهاز، لكنه مربوط بملفه في Google Drive.\n\nادخل بحساب Google في «مسار» ليُفتح من Drive. الدخول الآن؟", "مرفقات من Google Drive"))
                _ = SignInChooserAsync();
            return;
        }
        string ext = Path.GetExtension(att.Target);
        string dest = Path.Combine(DriveOfflineDir, "att-" + att.DriveId + (ext.Length is > 0 and <= 6 ? ext : ""));
        if (!File.Exists(dest))
        {
            ShowStatus($"جارٍ فتح «{att.Name}» من Google Drive…", 30);
            try { await new GoogleDrive(DriveHttp, AccessTokenAsync).DownloadAsync(att.DriveId!, dest, CancellationToken.None); }
            catch (GoogleDrive.DriveException ex) when (ex.Status is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Forbidden)
            { ShowStatus("", 1); Dialogs.Error(this, $"لم يعد Google Drive يسمح بفتح «{att.Name}» (أُلغيت المشاركة أو حُذف الملف)."); return; }
            catch (GoogleAuth.AuthException) { ShowStatus("", 1); return; }
            catch (Exception ex) { Log.Error("drive attachment", ex); ShowStatus("", 1); Dialogs.Error(this, "تعذّر فتح المرفق من Google Drive:\n" + ex.Message); return; }
            ShowStatus("", 1);
        }
        LastDriveMessageForTest = "attachment:" + dest;
        if (ReaderPane.Available && BookFiles.IsBookFile(dest)) { OpenCoursePdf(dest, att.Name); return; }
        if (MediaFiles.IsExecutableType(dest)) { Dialogs.Error(this, "هذا المرفق برنامج أو سكربت: لا يُفتح من Drive تلقائيًا."); return; }
        try { Process.Start(new ProcessStartInfo(dest) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Dialogs.Error(this, "تعذّر فتحه:\n" + ex.Message); }
    }

    /// <summary>مسار من مجلد Google Drive على الجهاز (برنامج Google Drive): «My Drive» أو «Shared drives» أو اختصارات المجلدات المشاركة.</summary>
    internal static bool LooksLikeGoogleDrivePath(string path) =>
        IsDrivePseudoPath(path)
        || path.Contains(@"\My Drive\", StringComparison.OrdinalIgnoreCase) || path.Contains(@"\Shared drives\", StringComparison.OrdinalIgnoreCase)
        || path.Contains(@"\.shortcut-targets-by-id\", StringComparison.OrdinalIgnoreCase) || path.Contains(@"\Other computers\", StringComparison.OrdinalIgnoreCase)
        || path.Contains(@"\Google Drive\", StringComparison.OrdinalIgnoreCase) || path.Contains("\\ملفاتي\\", StringComparison.Ordinal)
        || path.Contains("\\الأقراص المشتركة\\", StringComparison.Ordinal);

    // =====================================================================
    //  القوائم والعلامات
    // =====================================================================

    /// <summary>
    /// «☁ Google Drive» في قائمة الدورة والمحاضرة: يظهر ما دام فيها فيديو من الجهاز، ويقول كم منها مربوط،
    /// وفيه الربط (لهذه الدورة/المحاضرة فقط)، والتنزيل للمشاهدة بدون إنترنت، وحذف النسخ، وفك الربط.
    /// </summary>
    private ToolStripMenuItem? DriveLinkItem(IEnumerable<VideoItem> videos, Course? course, LectureGroup? group)
    {
        var local = videos.Where(v => !v.IsOnline && v.Path.Length > 0).ToList();
        if (local.Count == 0) return null;
        int linked = local.Count(v => v.HasDrive);
        string label = group != null ? group.Name : course?.Name ?? "";
        string text = linked == 0 ? "☁  اربط بـ Google Drive (لتعمل على كل أجهزتك)"
            : linked == local.Count ? $"☁  مربوطة بـ Google Drive ✓ ({linked})"
            : $"☁  Google Drive: {linked} من {local.Count} مربوطة";
        var items = new List<ToolStripItem>
        {
            MenuItem(linked == 0 ? "☁  اربط بـ Google Drive…" : linked == local.Count ? "☁  أعد الربط…" : "☁  اربط الباقي…",
                () => _ = LinkDriveLecturesAsync(course, group))
        };
        var linkedList = local.Where(v => v.HasDrive).ToList();
        int notHere = linkedList.Count(v => !FileCache.Exists(v.LocalPath) && DriveOfflineFile(v) == null);
        if (notHere > 0) items.Add(MenuItem($"⬇  نزّل للمشاهدة بدون إنترنت ({notHere})", () => _ = DownloadDriveOfflineAsync(linkedList, label)));
        int copies = local.Count(v => DriveOfflineFile(v) != null);
        if (copies > 0) items.Add(MenuItem($"🗑  احذف النسخ المنزّلة ({copies}) — تعمل من Drive", () => RemoveOfflineCopies(local, label, askKeep: false)));
        if (linked > 0)
        {
            items.Add(Sep());
            var atts = (group != null ? new List<LectureGroup> { group } : course?.Groups ?? new List<LectureGroup>()).SelectMany(g => g.Attachments).ToList();
            items.Add(MenuItem("✂  فك الربط بـ Google Drive…", () => UnlinkDrive(linkedList, atts, group != null ? $"المحاضرة «{label}»" : $"الدورة «{label}»")));
        }
        if (items.Count == 1) return MenuItem(text + (linked == 0 ? "…" : linked == local.Count ? " — أعد الربط…" : " — اربط الباقي…"), () => _ = LinkDriveLecturesAsync(course, group));
        return SubMenuOf(text, items.ToArray());
    }

    /// <summary>«☁ Google Drive» في قائمة فيديو من الجهاز.</summary>
    private ToolStripMenuItem? DriveVideoItem(VideoItem v)
    {
        if (v.IsOnline || v.Path.Length == 0) return null;
        if (!v.HasDrive)
            return !FileCache.Exists(v.LocalPath) || LooksLikeGoogleDrivePath(v.LocalPath) || DriveOfflineFile(v) != null
                ? MenuItem("☁  اربط بملفه في Google Drive (ليعمل على كل أجهزتك)…", () => _ = LinkDriveLecturesAsync(single: v))
                : null;
        string id = v.DriveId!;
        var items = new List<ToolStripItem>
        {
            MenuItem("🌐  افتح في Google Drive", () => OpenInBrowser("https://drive.google.com/file/d/" + Uri.EscapeDataString(id) + "/view")),
            MenuItem("☁  أعد الربط بملف آخر…", () => _ = LinkDriveLecturesAsync(single: v)),
        };
        if (DriveOfflineFile(v) != null) items.Add(MenuItem("🗑  احذف النسخة المنزّلة — يعمل من Drive", () => RemoveOfflineCopies(new[] { v }, v.Title, askKeep: false)));
        else if (!FileCache.Exists(v.LocalPath)) items.Add(MenuItem("⬇  نزّل للمشاهدة بدون إنترنت", () => _ = DownloadDriveOfflineAsync(new[] { v }, v.Title)));
        items.Add(Sep());
        items.Add(MenuItem("✂  فك الربط بـ Google Drive", () => UnlinkDrive(new[] { v }, Array.Empty<Attachment>(), $"«{v.Title}»")));
        return SubMenuOf(_driveGone.Contains(id) ? "⚠  مربوط بـ Google Drive (لم يعد يُفتح)" : "☁  مربوط بـ Google Drive", items.ToArray());
    }

    /// <summary>«🌐 ارجع للإنترنت» لقائمة يوتيوب (أو دورة) فيها نسخ منزّلة.</summary>
    private ToolStripMenuItem? BackToOnlineItem(IEnumerable<VideoItem> videos, string label)
    {
        var downloaded = videos.Where(IsDownloaded).ToList();
        return downloaded.Count == 0 ? null
            : MenuItem($"🌐  ارجع للإنترنت ({downloaded.Count} منزّل)…", () => RemoveOfflineCopies(downloaded, label, askKeep: true));
    }

    /// <summary>علامة ☁ بجانب اسم الدورة أو المحاضرة: كل فيديوهاتها من الجهاز مربوطة.</summary>
    private static string DriveMark(IEnumerable<VideoItem> videos)
    {
        bool any = false;
        foreach (var v in videos)
        {
            if (v.IsOnline || v.Path.Length == 0) continue;
            if (!v.HasDrive) return "";
            any = true;
        }
        return any ? "☁" : "";
    }

    /// <summary>من أين يعمل الفيديو على هذا الجهاز (للتلميح والخصائص).</summary>
    private string PlaySourceText(VideoItem v)
    {
        if (v.IsOnline) return IsDownloaded(v) ? "منزّل على هذا الجهاز (يعمل بدون إنترنت)" : "من الإنترنت";
        if (FileCache.Exists(v.LocalPath)) return v.HasDrive ? "من الجهاز (ومربوط بـ Google Drive لأجهزتك الأخرى)" : "من الجهاز";
        if (DriveOfflineFile(v) != null) return "منزّل من Google Drive على هذا الجهاز (يعمل بدون إنترنت)";
        if (v.HasDrive && _driveGone.Contains(v.DriveId!)) return "⚠ مربوط بـ Google Drive لكنه لم يعد يُفتح";
        if (PlaysFromDrive(v)) return "من Google Drive (ليس على هذا الجهاز)";
        if (v.HasDrive) return "مربوط بـ Google Drive: ادخل بحسابك ليعمل هنا";
        return "غير موجود على هذا الجهاز";
    }
}
