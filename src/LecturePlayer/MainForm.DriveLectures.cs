using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// محاضرات من Google Drive بلا برنامج Google Drive على الجهاز: المحاضر يرفع المحاضرات إلى Drive ويشاركها، والمستخدم أضافها
/// إلى المكتبة من مجلد Google Drive على جهازه (G:\…). على جهاز آخر بلا Google Drive كانت تظهر «غير موجودة».
/// الحل: المستخدم يختار الملفات (أو مجلداتها) مرة واحدة في نافذة اختيار ملفات Google من جهازه، فيُحفظ معرّف كل ملف مع فيديوه
/// (<see cref="VideoItem.DriveId"/>) ويصل مع المكتبة إلى أجهزته. جهاز عليه الملف يشغّله من مساره كالعادة، وجهاز بلا الملف يشغّله
/// من Drive مباشرة بحساب «مسار» (عبر الوسيط المحلي: تقديم ورجوع، وتجديد الرمز وحده).
/// صلاحية drive.file وحدها تكفي: ما يختاره المستخدم في نافذة Google يُسمح لـ«مسار» بقراءته على كل أجهزته، حتى الداخلة بالكود (QR).
/// </summary>
internal sealed partial class MainForm
{
    /// <summary>للفحص الآلي: بدل فتح نافذة Google يُرجع المعرّفات «المختارة».</summary>
    internal static Func<List<string>>? PickDriveForTest;

    /// <summary>يُشغَّل من Drive: مربوط، والملف ليس على هذا الجهاز، وفيه حساب مسجَّل.</summary>
    private bool PlaysFromDrive(VideoItem v) => v.DriveId != null && !v.IsOnline && Account != null && !FileCache.Exists(v.LocalPath);

    /// <summary>«محاضرات من Google Drive…»: نافذة Google لاختيار المحاضرات المشاركة، ثم ربطها بفيديوهات المكتبة.</summary>
    internal async Task LinkDriveLecturesAsync()
    {
        if (!HasLibrary) { Dialogs.Info(this, "افتح مكتبتك أولًا: المحاضرات تُربط بفيديوهاتها فيها."); return; }
        if (Account is null)
        {
            if (!Dialogs.Confirm(this, "تشغيل المحاضرات من Google Drive يحتاج الدخول بحساب Google في «مسار» أولًا (الحساب الذي شاركه المحاضر معه). هل تريد الدخول الآن؟", "محاضرات من Google Drive")) return;
            if (!await SignInAsync(device: false, sharedChoice: false) || Account is null) return;
        }
        var a = Account!;
        if (a.SharedDevice)
        {
            Dialogs.Info(this, "اختر المحاضرات من جهازك الشخصي (نافذة اختيار الملفات تفتح في المتصفح بحسابك).\n\nبعدها تعمل المحاضرات على هذا الجهاز أيضًا مع مكتبتك.", "محاضرات من Google Drive");
            return;
        }
        if (PickDriveForTest == null && !GoogleAuth.DesktopConfigured) { Dialogs.Error(this, "تسجيل الدخول بـ Google غير مُعدّ في هذه النسخة من البرنامج."); return; }
        if (PickDriveForTest == null && !Dialogs.Confirm(this,
                "ستفتح صفحة Google لاختيار ملفات المحاضرات من Google Drive (من «مشاركة معي» أو من مجلداتك).\n\n" +
                "• اختر ملفات الفيديو نفسها (يمكنك تحديد عدة ملفات معًا)، أو مجلد المحاضرات كله.\n" +
                "• «مسار» يربط كل ملف بالفيديو الذي يحمل اسمه في مكتبتك، فيعمل من Drive على أي جهاز ليس عليه الملف.\n" +
                "• «مسار» يقرأ ما تختاره فقط، لا باقي ملفاتك.\n\nمتابعة؟", "محاضرات من Google Drive")) return;

        List<string> picked;
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(15));
        ShowBanner("اختر المحاضرات في صفحة Google التي فُتحت، ثم عد إلى «مسار».", BannerKind.Info, "إلغاء", () => cts.Cancel(), seconds: 0, key: "drive-pick");
        try
        {
            picked = PickDriveForTest != null ? PickDriveForTest()
                : await GoogleAuth.PickDesktopAsync(url => { if (OpenBrowserForTest != null) OpenBrowserForTest(url); else OpenInBrowser(url); }, cts.Token, a.Email);
        }
        catch (OperationCanceledException) { ShowStatus("أُلغي اختيار المحاضرات", 4); return; }
        catch (Exception ex) { Log.Error("drive picker", ex); Dialogs.Error(this, ex is GoogleAuth.AuthException ? ex.Message : "تعذّر فتح نافذة Google:\n" + ex.Message); return; }
        finally { HideBanner("drive-pick"); }
        if (picked.Count == 0) { ShowStatus("لم تختر أي ملف", 4); return; }

        ShowStatus("جارٍ قراءة المحاضرات المختارة من Google Drive…", 0);
        DriveCollect found;
        try { found = await CollectDriveMediaAsync(new GoogleDrive(DriveHttp, AccessTokenAsync), picked, CancellationToken.None); }
        catch (GoogleAuth.AuthException) { ShowStatus("", 1); return; }   // انتهى الدخول: شريط الحساب يقول ذلك
        catch (Exception ex) { Log.Error("drive collect", ex); ShowStatus("", 1); Dialogs.Error(this, "تعذّرت قراءة الملفات من Google Drive:\n" + ex.Message); return; }

        var r = DriveLinks.Apply(_library.AllVideos, found.Files, id => id != null && found.FolderNames.TryGetValue(id, out var n) ? n : null);
        Log.Info($"drive link: picked={picked.Count} media={found.Files.Count} linked={r.Linked} already={r.AlreadyLinked} unmatched={r.Unmatched.Count} ambiguous={r.Ambiguous.Count} unreadableFolders={found.UnreadableFolders.Count}");
        if (r.Linked > 0)
        {
            MarkDirty(); SaveLibrary(); RebuildTree();
            ScheduleSync(TimeSpan.FromSeconds(3));
        }
        ShowStatus(r.Linked > 0 ? $"رُبطت {r.Linked} محاضرة بـ Google Drive ✓" : "", 6);
        Dialogs.Info(this, DriveLinkReport(r, found), "محاضرات من Google Drive");
    }

    internal sealed record DriveCollect(List<GoogleDrive.RemoteFile> Files, Dictionary<string, string> FolderNames, List<string> UnreadableFolders);

    /// <summary>الملفات المختارة، وما داخل المجلدات المختارة (حتى ستة مستويات)، وأسماء مجلداتها (لحسم الأسماء المكررة).</summary>
    internal static async Task<DriveCollect> CollectDriveMediaAsync(GoogleDrive drive, IEnumerable<string> ids, CancellationToken ct)
    {
        var files = new List<GoogleDrive.RemoteFile>();
        var folders = new Dictionary<string, string>(StringComparer.Ordinal);
        var unreadable = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        async Task Visit(GoogleDrive.RemoteFile f, int depth)
        {
            if (!seen.Add(f.Id)) return;
            if (!f.IsFolder) { if (DriveLinks.IsMediaFile(f)) files.Add(f); return; }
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
        return new DriveCollect(files, folders, unreadable);
    }

    private static string DriveLinkReport(DriveLinks.Result r, DriveCollect found)
    {
        var lines = new List<string>();
        if (r.Linked > 0) lines.Add($"✓ رُبطت {r.Linked} محاضرة: تعمل الآن من Google Drive على أي جهاز ليس عليه الملف (بعد الدخول بحسابك في «مسار»).");
        if (r.AlreadyLinked > 0) lines.Add($"• {r.AlreadyLinked} مربوطة من قبل.");
        if (r.Ambiguous.Count > 0)
            lines.Add($"• لم تُربط {r.Ambiguous.Count} لأن في مكتبتك أكثر من فيديو بالاسم نفسه: " + string.Join("، ", r.Ambiguous.Take(5)) + (r.Ambiguous.Count > 5 ? "…" : ""));
        if (r.Unmatched.Count > 0)
            lines.Add($"• {r.Unmatched.Count} ملف ليس في مكتبتك فيديو باسمه: " + string.Join("، ", r.Unmatched.Take(5).Select(f => f.Name)) + (r.Unmatched.Count > 5 ? "…" : "")
                      + "\n  أضفها إلى المكتبة كعادتك من مجلد Google Drive على جهازك، ثم اخترها هنا مرة أخرى.");
        if (found.UnreadableFolders.Count > 0)
            lines.Add("• لم يسمح Google بقراءة ما داخل المجلد «" + string.Join("»، «", found.UnreadableFolders.Take(3)) + "». افتح المجلد في النافذة واختر ملفات الفيديو نفسها (يمكنك تحديدها كلها معًا).");
        if (found.Files.Count == 0 && found.UnreadableFolders.Count == 0) lines.Add("لم يكن فيما اخترته ملفات فيديو أو صوت.");
        if (r.Linked == 0 && lines.Count == 0) lines.Add("لم يُربط شيء.");
        return string.Join("\n\n", lines);
    }

    /// <summary>تشغيل فيديو مربوط من Google Drive: الوسيط المحلي يطلبه برمز الحساب (والرمز يتجدد وحده)، وVLC يقدّم ويرجع كالملف.</summary>
    private async Task PlayFromDriveAsync(int request, VideoItem v, long startMs)
    {
        _resolveCts?.Cancel();
        var cts = _resolveCts = new CancellationTokenSource();
        string id = v.DriveId!;
        ShowStatus($"يعمل «{v.Title}» من Google Drive…", 10);
        try
        {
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

    /// <summary>فيديو مربوط بـ Drive على جهاز بلا الملف ولا حساب: يُعرض الدخول بدل «حدّد مكانه».</summary>
    private bool OfferSignInForDrive(VideoItem v)
    {
        if (v.DriveId == null || Account != null) return false;
        if (Dialogs.Confirm(this, $"«{v.Title}» ليس على هذا الجهاز، لكنه مربوط بملفه في Google Drive.\n\nادخل بحساب Google في «مسار» ليعمل من Drive مباشرة. الدخول الآن؟", "محاضرات من Google Drive"))
            _ = SignInChooserAsync();
        return true;
    }

    /// <summary>مسار من مجلد Google Drive على الجهاز (برنامج Google Drive): «My Drive» أو «Shared drives» أو اختصارات المجلدات المشاركة.</summary>
    internal static bool LooksLikeGoogleDrivePath(string path) =>
        path.Contains(@"\My Drive\", StringComparison.OrdinalIgnoreCase) || path.Contains(@"\Shared drives\", StringComparison.OrdinalIgnoreCase)
        || path.Contains(@"\.shortcut-targets-by-id\", StringComparison.OrdinalIgnoreCase) || path.Contains(@"\Other computers\", StringComparison.OrdinalIgnoreCase)
        || path.Contains(@"\Google Drive\", StringComparison.OrdinalIgnoreCase) || path.Contains("\\ملفاتي\\", StringComparison.Ordinal)
        || path.Contains("\\الأقراص المشتركة\\", StringComparison.Ordinal);

    /// <summary>
    /// «اربط بـ Google Drive» في قائمة الدورة والمحاضرة: يظهر ما دام فيها فيديو من الجهاز، ويقول كم منها مربوط.
    /// الربط نفسه يطابق ما تختاره في نافذة Google بفيديوهات المكتبة كلها، فاختر ملفات هذه الدورة أو مجلدها.
    /// </summary>
    private ToolStripMenuItem? DriveLinkItem(IEnumerable<VideoItem> videos)
    {
        var local = videos.Where(v => !v.IsOnline && v.Path.Length > 0).ToList();
        if (local.Count == 0) return null;
        int linked = local.Count(v => v.DriveId != null);
        string text = linked == 0 ? "☁  اربط بـ Google Drive (لتعمل على كل أجهزتك)…"
            : linked == local.Count ? $"☁  مربوطة بـ Google Drive ✓ ({linked}) — أعد الربط…"
            : $"☁  Google Drive: {linked} من {local.Count} مربوطة — اربط الباقي…";
        return MenuItem(text, () => _ = LinkDriveLecturesAsync());
    }
}
