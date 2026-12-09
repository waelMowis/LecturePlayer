using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// الربط العام من جهاز عليه برنامج Google Drive: اختيار مجلد في نافذة Google لا يسمح لـ«مسار» بما داخله (صلاحية drive.file)،
/// فبدل المجلد يقرأ «مسار» رقم كل فيديو ومرفق في الدورة من برنامج Google Drive على الجهاز (<see cref="DriveFsIndex"/>)،
/// ويفتح نافذة Google وفيها هذه الملفات وحدها (file_ids): Ctrl+A ثم «اختيار» يسمح بها كلها مرة واحدة.
/// الربط بالمسار نفسه لا بالاسم، فلا تشابه أسماء ولا تخمين، ويُعرض ما أضافه المحاضر في المجلدات ولم يُضف للمكتبة بعد.
/// </summary>
internal sealed partial class MainForm
{
    /// <summary>للفحص الآلي: فهرس Google Drive بدل قراءة قاعدة البرنامج.</summary>
    internal static DriveFsIndex? DriveFsIndexForTest;
    /// <summary>للفحص الآلي: نافذة Google بملفات بعينها ← ما «اختاره» المستخدم منها.</summary>
    internal static Func<IReadOnlyList<string>, GoogleAuth.PickResult>? PickDriveBatchForTest;
    private static bool PickerFaked => PickDriveForTest != null || PickDriveBatchForTest != null;

    /// <summary>عدد الملفات في نافذة واحدة (رابط Google يحمل أرقامها كلها).</summary>
    internal const int DrivePickBatch = 80;

    private static bool IsDriveMediaOrDoc(DriveFsIndex.Node n) =>
        MediaFiles.IsMedia(n.Title) || n.Title.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// true = تولّى الربط (ولو أُلغي)؛ false = لا ملفات هنا من برنامج Google Drive على هذا الجهاز، فيكمل الربط القديم بالاسم.
    /// </summary>
    internal async Task<bool> TryLinkFromLocalDriveAsync(Course? course, LectureGroup? group, VideoItem? single, GoogleAccountInfo a)
    {
        var singleGroup = single != null ? _library.FindGroupOf(single) : null;
        List<LectureGroup> groups = single != null ? (singleGroup != null ? new List<LectureGroup> { singleGroup } : new List<LectureGroup>())
            : group != null ? new List<LectureGroup> { group }
            : course != null ? course.Groups.ToList()
            : _library.AllGroups.ToList();
        var videos = (single != null ? new List<VideoItem> { single } : groups.SelectMany(g => g.Videos).ToList())
            .Where(v => !v.IsOnline && v.Path.Length > 0 && !IsDrivePseudoPath(v.Path) && DriveFsIndex.IsDriveFsPath(v.LocalPath)).ToList();
        var atts = single != null ? new List<(LectureGroup G, Attachment A, string Path)>()
            : groups.SelectMany(g => g.Attachments.Where(x => !x.IsLink).Select(x => (G: g, A: x, Path: Storage.ResolveAttachment(x, _libraryPath))))
                .Where(x => DriveFsIndex.IsDriveFsPath(x.Path)).ToList();
        if (videos.Count == 0 && atts.Count == 0) return false;

        if (_driveBusy) { ShowStatus("الربط بـ Google Drive يعمل بالفعل…", 4); return true; }
        _driveBusy = true;
        try
        {
            ShowStatus("جارٍ قراءة أرقام الملفات من برنامج Google Drive على هذا الجهاز…", 30);
            var index = DriveFsIndexForTest ?? await Task.Run(() => DriveFsIndex.TryLoad());
            ShowStatus("", 1);
            if (index == null) { Log.Info("drivefs: no index"); return false; }

            var vid = new Dictionary<VideoItem, string>();
            var unresolved = new List<VideoItem>();
            foreach (var v in videos)
                if (index.Resolve(v.LocalPath) is { } id) vid[v] = id; else unresolved.Add(v);
            var aid = new Dictionary<Attachment, (LectureGroup G, string Id)>();
            foreach (var (g, x, path) in atts)
                if (index.Resolve(path) is { } id) aid[x] = (g, id);
            if (vid.Count == 0 && aid.Count == 0) { Log.Info($"drivefs: nothing resolved of {videos.Count} videos"); return false; }

            // ما أضافه المحاضر في مجلدات الدورة ولم يُضف إلى المكتبة: يُعرض للإضافة (بمساره على الجهاز)
            var known = new HashSet<string>(vid.Values.Concat(aid.Values.Select(x => x.Id)), StringComparer.Ordinal);
            foreach (var v in _library.AllVideos) if (v.HasDrive) known.Add(v.DriveId!);
            var extras = new List<(LectureGroup G, DriveFsIndex.Node N, string LocalPath)>();
            if (single == null)
            {
                var seenFolders = new HashSet<string>(StringComparer.Ordinal);
                foreach (var (v, id) in vid)
                {
                    if (index.ParentOf(id) is not { } folder || !seenFolders.Add(folder.Id)) continue;
                    var g = _library.FindGroupOf(v);
                    string? dir = Path.GetDirectoryName(v.LocalPath);
                    if (g == null || dir == null) continue;
                    foreach (var n in index.FilesIn(folder.Id).Where(IsDriveMediaOrDoc))
                    {
                        string local = Path.Combine(dir, n.Title);
                        if (known.Contains(n.Id) || g.Videos.Any(x => string.Equals(x.LocalPath, local, StringComparison.OrdinalIgnoreCase))
                            || g.Attachments.Any(x => string.Equals(x.Target, local, StringComparison.OrdinalIgnoreCase))) continue;
                        known.Add(n.Id);
                        extras.Add((g, n, local));
                    }
                }
            }
            bool addExtras = false;
            if (extras.Count > 0)
            {
                string names = string.Join("، ", extras.Take(5).Select(x => x.N.Title)) + (extras.Count > 5 ? "…" : "");
                addExtras = DriveConfirm($"في مجلدات Google Drive {extras.Count} ملف ليس في المكتبة (أضافه المحاضر غالبًا): {names}\n\nأضفها إلى محاضراتها مع الربط؟", "ملفات جديدة في Drive");
            }

            var ids = vid.Values.Concat(aid.Values.Select(x => x.Id)).Concat(addExtras ? extras.Select(x => x.N.Id) : Enumerable.Empty<string>())
                .Distinct(StringComparer.Ordinal).ToList();
            var batches = ids.Chunk(DrivePickBatch).Select(b => (IReadOnlyList<string>)b).ToList();
            string label = single != null ? $"«{single.Title}»" : group != null ? $"المحاضرة «{group.Name}»" : course != null ? $"الدورة «{course.Name}»" : "المكتبة";
            if (!PickerFaked && !Dialogs.Confirm(this,
                    $"ستفتح صفحة Google وفيها ملفات {label} فقط ({ids.Count} ملف" + (batches.Count > 1 ? $"، على {batches.Count} مرات" : "") + ").\n\n" +
                    "• اضغط Ctrl+A لتحديدها كلها، ثم «اختيار».\n" +
                    "• «مسار» يقرأ ما تختاره فقط، ولا يغيّر شيئًا في Drive.\n\nمتابعة؟", "اربط بـ Google Drive"))
                return true;

            var granted = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < batches.Count; i++)
            {
                var batch = batches[i];
                GoogleAuth.PickResult pick;
                using (var cts = new CancellationTokenSource(TimeSpan.FromMinutes(15)))
                {
                    string step = batches.Count > 1 ? $" ({i + 1} من {batches.Count})" : "";
                    ShowBanner($"في صفحة Google: اضغط Ctrl+A ثم «اختيار»{step}، ثم عد إلى «مسار».", BannerKind.Info, "إلغاء", () => cts.Cancel(), seconds: 0, key: "drive-pick");
                    try
                    {
                        pick = PickDriveBatchForTest != null ? PickDriveBatchForTest(batch)
                            : await GoogleAuth.PickDesktopAsync(url => { if (OpenBrowserForTest != null) OpenBrowserForTest(url); else OpenInBrowser(url); }, cts.Token, a.Email, batch);
                    }
                    catch (OperationCanceledException) { ShowStatus("أُلغي الاختيار", 4); break; }
                    catch (Exception ex) { Log.Error("drive picker (ids)", ex); Dialogs.Error(this, ex is GoogleAuth.AuthException ? ex.Message : "تعذّر فتح نافذة Google:\n" + ex.Message); break; }
                    finally { HideBanner("drive-pick"); }
                }
                if (pick.Email is { Length: > 0 } picker && !string.Equals(picker, a.Email, StringComparison.OrdinalIgnoreCase))
                {
                    LastDriveMessageForTest = $"اخترت الملفات بحساب {picker}، و«مسار» مسجَّل بحساب {a.Email}.";
                    Dialogs.Error(this, LastDriveMessageForTest + "\n\nلم يُربط شيء من هذا الاختيار: الملفات تُفتح للحساب الذي اختارها فقط. " +
                                        $"أعد الاختيار بحساب {a.Email} (من زر الحساب في صفحة Google).", "حساب مختلف");
                    break;
                }
                if (pick.Ids.Count == 0) { ShowStatus("لم تختر أي ملف", 4); break; }
                granted.UnionWith(pick.Ids.Where(batch.Contains));
            }
            if (granted.Count == 0) return true;

            // التطبيق: تراجع واحد (Ctrl+Z) للربط كله
            CommitNotes();
            string before = Storage.Serialize(_library);
            int linked = 0, already = 0, attLinked = 0, added = 0;
            foreach (var (v, id) in vid)
            {
                if (!granted.Contains(id)) continue;
                if (v.DriveId == id) { already++; continue; }
                v.DriveId = id; v.Touch(); linked++;
                _driveGone.Remove(id);
            }
            foreach (var kv in aid)
            {
                var x = kv.Key; var (g, id) = kv.Value;
                if (!granted.Contains(id) || x.DriveId == id) continue;
                x.DriveId = id; g.InfoUpdatedUtc = DateTime.UtcNow; attLinked++;
            }
            if (addExtras)
                foreach (var (g, n, local) in extras.Where(x => granted.Contains(x.N.Id)))
                {
                    if (MediaFiles.IsMedia(n.Title))
                    {
                        var v = new VideoItem { Path = local, Title = Path.GetFileNameWithoutExtension(n.Title), DriveId = n.Id, IsNew = true };
                        v.Touch();
                        g.Videos.Add(v);
                    }
                    else
                    {
                        g.Attachments.Add(new Attachment { Name = Path.GetFileNameWithoutExtension(n.Title), Target = local, DriveId = n.Id });
                        g.InfoUpdatedUtc = DateTime.UtcNow;
                    }
                    added++;
                }
            var notPicked = vid.Where(x => !granted.Contains(x.Value) && !x.Key.HasDrive).Select(x => x.Key).ToList();
            Log.Info($"drivefs link: scope={label} videos={videos.Count} resolved={vid.Count} atts={aid.Count} extras={extras.Count} ids={ids.Count} granted={granted.Count} linked={linked} already={already} attLinked={attLinked} added={added} unresolved={unresolved.Count}");
            if (linked + attLinked + added > 0)
            {
                _undo.Push("ربط بـ Google Drive", before);
                MarkDirty(); SaveLibrary(); RebuildTree();
                ScheduleSync(TimeSpan.FromSeconds(3));
            }
            ShowStatus(linked + added > 0 ? $"رُبطت {linked + added} محاضرة بـ Google Drive ✓" : "", 6);

            static string Few(IEnumerable<string> names, int count) => string.Join("، ", names.Take(5)) + (count > 5 ? "…" : "");
            var lines = new List<string>();
            if (linked > 0) lines.Add($"✓ رُبطت {linked} محاضرة: تعمل الآن من Google Drive على أي جهاز ليس عليه الملف (بعد الدخول بحسابك في «مسار»).");
            if (added > 0) lines.Add($"✓ أُضيف {added} ملف جديد من مجلدات Drive (عليه علامة «جديد»).");
            if (attLinked > 0) lines.Add($"✓ رُبط {attLinked} مرفق (PDF وغيره): يُفتح من Drive على الجهاز الذي ليس عليه.");
            if (already > 0) lines.Add($"• {already} مربوطة من قبل.");
            if (notPicked.Count > 0) lines.Add($"• لم تُحدَّد في نافذة Google {notPicked.Count}: " + Few(notPicked.Select(v => v.Title), notPicked.Count) + "\n  اربطها مرة أخرى واضغط Ctrl+A قبل «اختيار».");
            if (unresolved.Count > 0) lines.Add($"• {unresolved.Count} فيديو لم يجده برنامج Google Drive على هذا الجهاز: " + Few(unresolved.Select(v => v.Title), unresolved.Count));
            if (lines.Count == 0) lines.Add("لم يُربط شيء.");
            ShowDriveReport(string.Join("\n\n", lines));
            return true;
        }
        finally { _driveBusy = false; }
    }
}
