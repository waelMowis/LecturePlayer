using System.Text.Json;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// «التنظيف والمساحة» (مساعدة ← التنظيف والمساحة…): نافذة <see cref="CleanupForm"/> بالتصميم المعتمد (designs/cleanup، 2026-12-17)،
/// والقياس والتنظيف في <see cref="Cleanup"/>. والتنظيف التلقائي الأسبوعي (اختياري) عند فتح البرنامج.
/// </summary>
internal sealed partial class MainForm
{
    private CleanupForm? _cleanupForm;
    private Cleanup.Result? _cleanScan;
    private readonly HashSet<string> _cleanSel = new(Cleanup.Safe);
    private string _cleanState = "main", _cleanDoneText = "", _cleanBusyText = "";
    private long _cleanFreed;
    private int _cleanProgress;
    private bool _cleanBusy;
    private DateTime _cleanScannedAt;
    private System.Windows.Forms.Timer? _cleanToastTimer;
    internal CleanupForm? CleanupFormForTest => _cleanupForm;
    internal Cleanup.Result? CleanupScanForTest => _cleanScan;
    internal bool CleanupBusyForTest => _cleanBusy;

    private static readonly Dictionary<string, string> CleanNames = new()
    {
        ["webcache"] = "كاش صفحات البرنامج", ["sitescache"] = "كاش متصفح «مواقعي»", ["temp"] = "ملفات مؤقتة وصور مصغّرة",
        ["logs"] = "سجلات الأخطاء القديمة", ["backups"] = "نسخ احتياطية قديمة للمكتبة", ["updates"] = "بقايا التحديثات والإصدارات القديمة",
        ["history"] = "سجل التصفح في «مواقعي»", ["cookies"] = "الكوكيز وتسجيلات الدخول في «مواقعي»", ["platforms"] = "تسجيل الدخول في المنصات",
        ["whisper"] = "نموذج تحويل الكلام إلى نص", ["offline"] = "الفيديوهات المنزّلة للمشاهدة دون إنترنت", ["scipacks"] = "رسوم السبورة العلمية",
    };

    internal void ShowCleanup()
    {
        if (_cleanupForm is { IsDisposed: false } open)
        {
            if (open.WindowState == FormWindowState.Minimized) open.WindowState = FormWindowState.Normal;
            open.Activate();
            return;
        }
        Cleanup.KeepUpdateFolder = () => _pendingInstaller != null;
        var f = new CleanupForm();
        f.PlaceOver(this);
        f.Command += m => { if (!f.IsDisposed) BeginInvoke(() => OnCleanupCommand(m)); };
        f.FormClosed += (_, _) =>
        {
            if (_cleanupForm == f) _cleanupForm = null;
            _cleanToastTimer?.Stop();
            if (!_cleanBusy) try { Directory.Delete(CleanupForm.PageDir, recursive: true); } catch { }
        };
        _cleanupForm = f;
        _cleanState = "main";
        f.Show(this);
        _ = RescanCleanupAsync();
    }

    private async Task RescanCleanupAsync()
    {
        try
        {
            var r = await Task.Run(Cleanup.Scan);
            _cleanScan = r;
            _cleanScannedAt = DateTime.Now;
            Log.Info($"cleanup scan: total {r.Total / 1048576} MB, cleanable {r.Clean / 1048576} MB, big {r.BigBytes / 1048576} MB, {r.Files} files");
            RenderCleanup();
        }
        catch (Exception ex) { Log.Error("cleanup scan", ex); }
    }

    private static string CountText(int n) => n == 1 ? "عنصر واحد" : n == 2 ? "عنصران" : n <= 10 ? n + " عناصر" : n + " عنصرًا";

    private void RenderCleanup()
    {
        if (_cleanupForm is not { IsDisposed: false } f || _cleanScan is not { } r) return;
        object It(string id, string icon, string desc, bool warn = false, string? action = null, string? name = null) =>
            new { id, icon, name = name ?? CleanNames[id], desc, size = r.Of(id), sel = _cleanSel.Contains(id), warn, action };
        var models = Cleanup.WhisperModels().Select(p => Path.GetFileNameWithoutExtension(p).Replace("ggml-", "")).ToList();
        int videos = r.Count.GetValueOrDefault("offline");
        var groups = new object[]
        {
            new { kind = "safe", icon = "check", title = "ملفات مؤقتة", note = "آمنة تمامًا، ولن تلاحظ أي فرق", items = new[]
            {
                It("webcache", "app", "صفحات يوديمي والقنوات والرئيسية، ويُعاد إنشاؤه عند الحاجة"),
                It("sitescache", "web", "صور وملفات المواقع المؤقتة، وتسجيل دخولك يبقى"),
                It("temp", "temp", "كاش الصور المصغّرة والنصوص وملفات الترجمة المؤقتة"),
                It("logs", "log", $"أقدم من {Cleanup.KeepLogDays} يومًا، ويبقى سجل الشهر الحالي"),
                It("backups", "backup", $"تبقى أحدث {Cleanup.KeepBackups} نسخ من كل مكتبة"),
                It("updates", "update", "ملفات التثبيت المؤقتة ونسخ الأدوات المكررة"),
            } },
            new { kind = "browse", icon = "cookie", title = "بيانات التصفح", note = "قد تحتاج تسجيل الدخول في بعض المواقع مرة أخرى", items = new[]
            {
                It("history", "history", "الصفحات التي زرتها، ومواقعك المحفوظة تبقى"),
                It("cookies", "cookie", "ستخرج من كل المواقع داخل المتصفح", warn: true),
                It("platforms", "key", "يوديمي وكلاسيرا والمنصات الأخرى: ستسجّل الدخول مرة أخرى", warn: true),
            } },
            new { kind = "big", icon = "box", title = "ملفات كبيرة باختيارك", note = "لا تُحذف إلا إذا طلبت أنت ذلك", items = new[]
            {
                It("whisper", "mic", models.Count > 0 ? "يُنزَّل مرة أخرى تلقائيًا إذا استخدمت التفريغ" : "لم يُنزَّل (يُنزَّل عند أول تفريغ)",
                    name: CleanNames["whisper"] + (models.Count > 0 ? " (" + string.Join("، ", models) + ")" : "")),
                It("offline", "video", videos > 0 ? $"{videos} فيديو، اختر منها ما تريد حذفه" : "لا توجد فيديوهات منزّلة", action: "open"),
                It("scipacks", "flask", "تُنزَّل مرة أخرى عند استخدامها على السبورة"),
            } },
        };
        int mins = (int)(DateTime.Now - _cleanScannedAt).TotalMinutes;
        f.Render(new
        {
            state = _cleanState,
            scanned = mins < 1 ? "آخر فحص: الآن" : $"آخر فحص: منذ {mins} دقيقة",
            auto = _settings.CleanupAuto,
            space = new { app = r.App, clean = r.Clean, mine = r.Mine, big = r.BigBytes, files = r.Files },
            disk = new { name = r.DiskName, free = r.DiskFree, size = Math.Max(1, r.DiskSize) },
            stats = new
            {
                version = UpdateChecker.CurrentVersion.ToString(3),
                courses = _library.Courses.Count,
                lectures = _library.AllVideos.Count(),
                downloads = videos,
                sites = _library.Sites.Count,
                freedTotal = _settings.CleanupFreedTotal,
            },
            groups,
            freed = _cleanFreed,
            doneText = _cleanDoneText,
            busyText = _cleanBusyText,
            progress = _cleanProgress,
        });
    }

    private void OnCleanupCommand(JsonElement m)
    {
        string a = m.TryGetProperty("a", out var av) ? av.GetString() ?? "" : "";
        string id = m.TryGetProperty("id", out var iv) && iv.ValueKind == JsonValueKind.String ? iv.GetString() ?? "" : "";
        var ids = m.TryGetProperty("ids", out var arr) && arr.ValueKind == JsonValueKind.Array
            ? arr.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => CleanNames.ContainsKey(x)).ToList() : new List<string>();
        var f = _cleanupForm;
        if (f == null) return;
        switch (a)
        {
            case "ready": RenderCleanup(); break;
            case "sel":
                _cleanSel.Clear();
                foreach (string x in ids) _cleanSel.Add(x);
                break;
            case "auto":
                _settings.CleanupAuto = m.TryGetProperty("auto", out var au) && au.ValueKind == JsonValueKind.True;
                SaveSettings();
                break;
            case "rescan":
                if (_cleanBusy) break;
                _cleanState = "main";
                _ = RescanCleanupAsync();
                break;
            case "quick":
                _ = RunCleanupAsync(Cleanup.Safe);
                break;
            case "fullok":
                _ = RunCleanupAsync(Cleanup.Safe.Concat(Cleanup.Browse));
                break;
            case "clean":
                if (ids.Count == 0) break;
                if (!ConfirmCleanup(f, ids)) { _cleanState = "main"; RenderCleanup(); break; }
                _ = RunCleanupAsync(ids);
                break;
            case "one":
                if (!CleanNames.ContainsKey(id) || id == "offline") break;
                if (!ConfirmCleanup(f, new List<string> { id })) break;
                _ = RunCleanupAsync(new[] { id });
                break;
            case "open":
                if (id == "offline") OpenDataFolder("offline");
                break;
        }
    }

    /// <summary>بيانات التصفح والملفات الكبيرة تُسأل أولًا؛ الملفات المؤقتة لا.</summary>
    private bool ConfirmCleanup(IWin32Window owner, List<string> ids)
    {
        var big = ids.Where(x => Cleanup.Big.Contains(x)).ToList();
        var browse = ids.Where(x => Cleanup.Browse.Contains(x)).ToList();
        if (big.Count == 0 && browse.Count == 0) return true;
        string Line(string x) => "• " + CleanNames[x] + (_cleanScan is { } r ? $" ({FormatBytes(r.Of(x))})" : "");
        var lines = new List<string>();
        if (big.Count > 0) lines.Add("سيُحذف:\n" + string.Join("\n", big.Select(Line)) + "\nويُنزَّل مرة أخرى تلقائيًا عند الحاجة إليه.");
        if (browse.Count > 0) lines.Add("سيُمسح:\n" + string.Join("\n", browse.Select(Line)) +
            (browse.Any(x => x != "history") ? "\nستحتاج تسجيل الدخول في المواقع والمنصات مرة أخرى." : ""));
        lines.Add("مكتبتك وتقدّمك ودفاترك ومواقعك المحفوظة وكلمات المرور وإعداداتك تبقى كما هي.");
        return Dialogs.Confirm(owner, string.Join("\n\n", lines), "التنظيف والمساحة");
    }

    private static string FormatBytes(long b)
    {
        double mb = b / 1048576.0;
        if (mb >= 1024) return (mb / 1024).ToString(mb >= 10240 ? "0" : "0.##", System.Globalization.CultureInfo.InvariantCulture) + " جيجا";
        if (mb >= 100) return Math.Round(mb).ToString(System.Globalization.CultureInfo.InvariantCulture) + " ميجا";
        if (mb >= 1) return mb.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " ميجا";
        return Math.Max(b > 0 ? 1 : 0, (long)Math.Round(b / 1024.0)) + " ك.ب";
    }

    internal async Task RunCleanupAsync(IEnumerable<string> what)
    {
        if (_cleanBusy || _cleanupForm is not { IsDisposed: false } f) return;
        var r0 = _cleanScan;
        var list = what.Distinct().Where(x => x != "offline" && (r0 == null || r0.Of(x) > 0)).ToList();
        if (list.Count == 0) { _cleanState = "main"; RenderCleanup(); return; }
        _cleanBusy = true;
        _cleanToastTimer?.Stop();
        _cleanState = "busy";
        long freed = 0;
        try
        {
            freed = await Cleanup.CleanAsync(list, (which, kinds) => f.IsDisposed ? Task.FromResult(true) : f.ClearProfileAsync(which, kinds), (x, i) =>
            {
                _cleanBusyText = $"{CleanNames[x]} ({i + 1} من {list.Count})";
                _cleanProgress = (int)Math.Round(100.0 * i / list.Count);
                RenderCleanup();
            });
        }
        catch (Exception ex) { Log.Error("cleanup run", ex); }
        _cleanProgress = 100;
        _settings.CleanupFreedTotal += freed;
        _settings.CleanupLastUtc = DateTime.UtcNow;
        SaveSettings();
        _cleanScan = await Task.Run(Cleanup.Scan);
        _cleanScannedAt = DateTime.Now;
        _cleanBusy = false;
        bool left = list.Any(x => Cleanup.Safe.Contains(x) && _cleanScan.Of(x) > 256 * 1024);
        _cleanFreed = freed;
        _cleanDoneText = "نُظّف " + CountText(list.Count) + "، ولم يُلمس شيء من بياناتك" +
            (left ? ". بعض الملفات مستخدمة الآن فبقيت، وتُنظَّف بعد إعادة فتح البرنامج" : "");
        _cleanState = "done";
        Log.Info($"cleanup: {string.Join(",", list)} freed {freed / 1024} KB");
        RenderCleanup();
        if (_cleanupForm is { IsDisposed: false })
        {
            _cleanToastTimer ??= new System.Windows.Forms.Timer { Interval = 7_000 };
            _cleanToastTimer.Tick -= CleanToastTick;
            _cleanToastTimer.Tick += CleanToastTick;
            _cleanToastTimer.Start();
        }
        else try { Directory.Delete(CleanupForm.PageDir, recursive: true); } catch { }
    }

    private void CleanToastTick(object? sender, EventArgs e)
    {
        _cleanToastTimer?.Stop();
        if (_cleanState == "done") { _cleanState = "main"; RenderCleanup(); }
    }

    // =====================================================================
    //  التنظيف التلقائي الأسبوعي
    // =====================================================================

    /// <summary>المؤقتة التي لا تمس متصفحًا مفتوحًا (كاش المتصفحين محدود الحجم أصلًا ويُقلَّم عند الفتح).</summary>
    internal static readonly string[] AutoCleanIds = { "temp", "logs", "backups", "updates" };

    private void ScheduleAutoCleanup()
    {
        if (SmokeTest.Active || !_settings.CleanupAuto) return;
        if (_settings.CleanupLastUtc is { } last && DateTime.UtcNow - last < TimeSpan.FromDays(7)) return;
        var t = new System.Windows.Forms.Timer { Interval = 90_000 };   // بعد أن يستقر البرنامج
        t.Tick += async (_, _) =>
        {
            t.Stop(); t.Dispose();
            if (_closing) return;
            Cleanup.KeepUpdateFolder = () => _pendingInstaller != null;
            try
            {
                long freed = await Cleanup.CleanAsync(AutoCleanIds, null);
                _settings.CleanupFreedTotal += freed;
                _settings.CleanupLastUtc = DateTime.UtcNow;
                SaveSettings();
                Log.Info($"auto cleanup: freed {freed / 1024} KB");
            }
            catch (Exception ex) { Log.Error("auto cleanup", ex); }
        };
        t.Start();
    }
}
