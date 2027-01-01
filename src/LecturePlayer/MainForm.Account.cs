using System.Runtime.InteropServices;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// حساب Google في «مسار»: المكتبات ومكتبة الحصص وكل ملفاتها في مجلد الحساب على الجهاز، ويُزامَن مع مجلد «مسار»
/// في Google Drive الخاص بالمستخدم (<see cref="DriveMirror"/>). يعمل «مسار» على الملفات المحلية كعادته (بلا إنترنت أيضًا)،
/// والمزامنة في الخلفية. على الجهاز المشترك (شاشة فصل، معمل): الخروج يمسح ملفات الحساب من الجهاز.
/// </summary>
internal sealed partial class MainForm
{
    internal GoogleAccountInfo? Account => _settings.Account;
    internal bool SignedIn => _settings.Account != null;

    /// <summary>مجلد الحساب على الجهاز: «المستندات\مسار\حساب Google - البريد».</summary>
    internal static string AccountRootFor(GoogleAccountInfo a) =>
        Path.Combine(Storage.DocsRoot, "حساب Google - " + NotesExporter.SafeFileName(a.Email.Length > 0 ? a.Email : a.Subject, "حساب"));

    internal string? AccountRoot => _settings.Account is { } a ? AccountRootFor(a) : null;
    private static string AccountStateFile(GoogleAccountInfo a) => Path.Combine(Storage.AppDataDir, "accounts", NotesExporter.SafeFileName(a.Subject, "account") + ".sync.json");

    /// <summary>للفحص الآلي: عميل HTTP لـ Drive (خادم وهمي).</summary>
    internal static HttpClient DriveHttp = new() { Timeout = TimeSpan.FromMinutes(10) };

    private string? _accessToken;
    private DateTime _accessExpiresUtc;
    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private DriveMirror? _mirror;
    private Task<DriveMirror.Report?>? _syncTask;
    private CancellationTokenSource? _syncCts;
    private System.Windows.Forms.Timer? _syncTimer;
    private DateTime _syncDueUtc = DateTime.MaxValue;
    /// <summary>رفض Google رمز التجديد: لا مزامنة تلقائية ولا رسالة متكررة حتى يدخل من جديد.</summary>
    private bool _authExpired;
    private bool _massDeleteAllowedOnce;
    internal DriveMirror.Report? LastSyncReport;
    internal string AccountStatus = "";

    // ------------------------------------------------------------------ التشغيل

    /// <summary>قبل بناء الواجهة: جلسات المنصات من حساب خرج من جهاز مشترك تُمسح قبل أن يبدأ المتصفح الداخلي.</summary>
    private void WipeWebViewIfPending()
    {
        if (!_settings.WipeWebViewOnStart) return;
        try { if (Directory.Exists(UdemyWeb.ProfileDir)) Directory.Delete(UdemyWeb.ProfileDir, recursive: true); _settings.WipeWebViewOnStart = false; Log.Info("webview profile wiped (shared device sign-out)"); }
        catch (Exception ex) { Log.Error("webview wipe", ex); }
    }

    /// <summary>بعد فتح البرنامج: حساب مسجَّل ← المزامنة تبدأ.</summary>
    private bool _recoverOnShown, _recovering;

    private void StartAccount()
    {
        if (Account == null) return;
        if (LeftoverSharedSession) { _recoverOnShown = true; return; }   // جلسة مشتركة لم تُغلق: تُعالج قبل أي استخدام
        try
        {
            _mirror = NewMirror(Account);
            Directory.CreateDirectory(_mirror.LocalRoot);
            ScheduleSync(TimeSpan.FromSeconds(3));
            ShowDocsFallbackNotice();
        }
        catch (Exception ex) { Log.Error("account start", ex); }
    }

    /// <summary>
    /// ويندوز منع الكتابة في «المستندات» لأول مرة على هذا الجهاز: يُقال للمستخدم أين حُفظت ملفاته ولماذا (مرة واحدة).
    /// </summary>
    private void ShowDocsFallbackNotice()
    {
        if (Storage.DocsRootFallbackReason is not { } why || why == "يُستعمل المجلد البديل من قبل") return;
        ShowBanner("لم يسمح ويندوز لـ«مسار» بالكتابة في مجلد «المستندات» (غالبًا بسبب «الوصول المتحكَّم فيه إلى المجلدات» في أمان ويندوز)، "
            + "فصارت مكتباتك تُحفظ وتُزامَن في: " + Storage.DocsRoot, BannerKind.Info, seconds: 20, key: "docs-fallback");
    }

    private DriveMirror NewMirror(GoogleAccountInfo a) =>
        new(new GoogleDrive(DriveHttp, AccessTokenAsync), AccountRootFor(a), AccountStateFile(a));

    private void EnsureSyncTimer()
    {
        if (_syncTimer != null) return;
        _syncTimer = new System.Windows.Forms.Timer { Interval = 5000 };
        _syncTimer.Tick += (_, _) =>
        {
            if (Account == null || _closing) return;
            if (DateTime.UtcNow >= _syncDueUtc && !_authExpired && !_recovering) _ = SyncNowAsync(user: false);
            CheckSharedDeviceIdle();
            CheckPinLock();
        };
        _syncTimer.Start();
    }

    /// <summary>المزامنة القادمة بعد مدة (أقرب موعد يغلب). وتلقائيًا كل دقيقتين.</summary>
    internal void ScheduleSync(TimeSpan after)
    {
        if (Account == null) return;
        EnsureSyncTimer();
        var due = DateTime.UtcNow + after;
        if (due < _syncDueUtc) _syncDueUtc = due;
    }

    /// <summary>بعد حفظ المكتبة: مزامنة قريبة (تُجمع التغييرات المتتالية في مزامنة واحدة).</summary>
    private void AccountAfterSave()
    {
        if (Account == null || _mirror == null || !HasLibrary) return;
        if (_mirror.RelativeOf(_libraryPath) == null) return;
        ScheduleSync(TimeSpan.FromSeconds(Account.SharedDevice ? 10 : 20));   // الجهاز المشترك: يُرفع أسرع (انقطاع الكهرباء)
    }

    // ------------------------------------------------------------------ رمز الوصول

    private async Task<string> AccessTokenAsync(bool force, CancellationToken ct)
    {
        await _tokenLock.WaitAsync(ct);
        try
        {
            if (!force && _accessToken != null && DateTime.UtcNow < _accessExpiresUtc) return _accessToken;
            var a = Account ?? throw new GoogleAuth.AuthException("لا حساب مسجَّل");
            var r = await GoogleAuth.RefreshAsync(a.RefreshToken, a.Device, ct);
            if (r == null)
            {
                bool first = !_authExpired;
                _authExpired = true;   // لا محاولات كل دقيقتين ولا رسالة متكررة حتى يدخل من جديد
                if (first) Ui(() => ShowBanner($"انتهى تسجيل دخول «{a.Email}» في «مسار» (أُلغي الإذن من حساب Google أو انتهت صلاحيته). سجّل الدخول مرة أخرى؛ ملفاتك على هذا الجهاز لم تُمس.",
                    BannerKind.Warning, "تسجيل الدخول", () => _ = SignInAsync(device: a.Device), seconds: 0, key: "account-expired"));
                throw new GoogleAuth.AuthException("انتهى تسجيل الدخول");
            }
            (_accessToken, _accessExpiresUtc) = r.Value;
            return _accessToken;
        }
        finally { _tokenLock.Release(); }
    }

    // ------------------------------------------------------------------ المزامنة

    /// <summary>مزامنة الآن (لا تبدأ ثانية والأولى تعمل). user = بطلب المستخدم (تُعرض النتيجة).</summary>
    internal async Task<DriveMirror.Report?> SyncNowAsync(bool user)
    {
        if (Account == null || _mirror == null) return null;
        if (_authExpired && !user) return null;
        if (_syncTask is { IsCompleted: false }) { if (user) ShowStatus("المزامنة تعمل الآن…"); return await _syncTask; }
        _syncDueUtc = DateTime.UtcNow.AddMinutes(2);   // التلقائية التالية

        // قبل الرفع: المكتبة المفتوحة محفوظة، والملفات التي تستخدمها المكتبات من خارج مجلد الحساب نُسخت إليه
        try { if (HasLibrary && _dirty) SaveLibrary(); } catch (Exception ex) { Log.Error("sync: save", ex); }
        try { CollectAccountFiles(); } catch (Exception ex) { Log.Error("sync: collect", ex); }

        var mirror = _mirror;
        bool allowMass = _massDeleteAllowedOnce;
        _massDeleteAllowedOnce = false;
        _syncCts = new CancellationTokenSource();
        var ct = _syncCts.Token;
        AccountStatus = "يزامن…";
        _syncTask = Task.Run(async () =>
        {
            try { return await mirror.SyncAsync(ct, s => AccountStatus = s, allowMass); }
            catch (OperationCanceledException) { return null; }
            catch (Exception ex) { Log.Error("account sync", ex); Ui(() => AccountStatus = "تعذّرت المزامنة: " + ex.Message); return null; }
        });
        var report = await _syncTask;
        if (report == null) { if (user) ShowStatus(AccountStatus, 8); return null; }
        LastSyncReport = report;
        if (Account != null) { Account.LastSyncUtc = DateTime.UtcNow; }
        AccountStatus = report.Errors.Count > 0 ? $"تمت المزامنة مع {report.Errors.Count} خطأ" : "متزامن ✓";
        RegisterAccountLibraries();
        if (HasLibrary) MergeExternalChanges();   // ما نزل من جهاز آخر يُدمج في المفتوحة
        if (GoogleCalendarOn) await SyncGoogleCalendarAsync(user);   // «خطتي» مع تقويم Google (بعد الدمج: ما أضافه جهاز آخر يُرفع أيضًا)
        if (_waitingLibraryPath != null) CheckWaitingLibrary();
        OfferTidyOnce();
        IbadaAfterSync();
        if (report.HeldDeletions > 0)
            ShowBanner($"المزامنة ستحذف {report.HeldDeletions} ملفًا دفعة واحدة (حُذفت على جهاز أو في Drive). لم يُحذف شيء بعد.",
                BannerKind.Warning, "متابعة الحذف", () => { _massDeleteAllowedOnce = true; _ = SyncNowAsync(user: true); }, seconds: 0, key: "account-mass-delete");
        if (user)
            ShowStatus(report.Changes == 0 && report.Errors.Count == 0 ? "متزامن ✓ — لا تغييرات"
                : $"المزامنة: رُفع {report.Uploaded}، ونزل {report.Downloaded}" + (report.Merged > 0 ? $"، ودُمج {report.Merged}" : "")
                  + (report.ConflictCopies > 0 ? $"، و{report.ConflictCopies} نسخة من جهاز آخر" : "") + (report.Errors.Count > 0 ? $" — {report.Errors.Count} خطأ (في السجل)" : ""), 8);
        return report;
    }

    /// <summary>كل مكتبة في مجلد الحساب تظهر في «مكتباتك».</summary>
    private void RegisterAccountLibraries()
    {
        if (AccountRoot is not { } root || !Directory.Exists(root)) return;
        bool changed = false;
        foreach (string dir in Directory.EnumerateDirectories(root))
            foreach (string lib in Directory.EnumerateFiles(dir, "*" + Storage.LibraryExtension))
            {
                if (SamePath(lib, TeachingLibraryPath)) continue;
                if (_settings.RecentFiles.Any(f => SamePath(f, lib))) continue;
                _settings.RecentFiles.Add(lib); changed = true;
            }
        if (changed) SaveSettings();
    }

    // ------------------------------------------------------------------ الملفات من خارج مجلد الحساب

    /// <summary>
    /// ما تستخدمه مكتبات الحساب من ملفات خارج مجلده (كتاب أُضيف من سطح المكتب، عرض، فيديو حصة) يُنسخ إليه
    /// ليُرفع ويفتح على الأجهزة الأخرى. الأصل يبقى مكانه. مكتبة الحصص: الكتب والعروض والفيديوهات المحلية؛
    /// مكتبات المذاكرة: الكتب فقط (فيديوهات الدورات بأمر «ارفع الدورة إلى حسابي»).
    /// </summary>
    private void CollectAccountFiles()
    {
        if (AccountRoot is not { } root || !Directory.Exists(root)) return;
        foreach (string dir in Directory.EnumerateDirectories(root))
            foreach (string libFile in Directory.EnumerateFiles(dir, "*" + Storage.LibraryExtension))
            {
                bool teaching = SamePath(libFile, TeachingLibraryPath);
                bool open = HasLibrary && SamePath(libFile, _libraryPath);
                CourseLibrary lib;
                try { lib = open ? _library : Storage.LoadLibrary(libFile, _settings.PathMappings); }
                catch (Exception ex) { Log.Error("collect: load " + libFile, ex); continue; }
                int n = CollectInto(lib, Path.GetDirectoryName(libFile)!, teaching);
                if (n == 0) continue;
                Log.Info($"account: {n} files copied into {libFile}");
                if (open) { MarkDirty(); SaveLibrary(); }
                else Storage.SaveLibrary(libFile, lib);
            }
    }

    private static int CollectInto(CourseLibrary lib, string libDir, bool teaching)
    {
        int n = 0;
        string Inside(string file, string sub)
        {
            string dir = Path.Combine(libDir, sub);
            Directory.CreateDirectory(dir);
            string name = Path.GetFileNameWithoutExtension(file), ext = Path.GetExtension(file);
            string dest = Path.Combine(dir, name + ext);
            for (int i = 2; File.Exists(dest) && new FileInfo(dest).Length != new FileInfo(file).Length; i++) dest = Path.Combine(dir, $"{name} ({i}){ext}");
            if (!File.Exists(dest)) File.Copy(file, dest);
            return dest;
        }
        bool Outside(string? p) => !string.IsNullOrEmpty(p) && !MediaFiles.IsUrl(p) && File.Exists(p)
                                   && !Path.GetFullPath(p).StartsWith(libDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        foreach (var b in lib.Books)
        {
            string? local = string.IsNullOrEmpty(b.LocalPath) ? b.Path : b.LocalPath;
            if (!Outside(local)) continue;
            try { string dest = Inside(local!, "ملفات الكتب"); b.Path = dest; b.LocalPath = dest; b.TouchInfo(); n++; }
            catch (Exception ex) { Log.Error("collect book " + local, ex); }
        }
        if (teaching)
            foreach (var v in lib.AllVideos)
            {
                string local = string.IsNullOrEmpty(v.LocalPath) ? v.Path : v.LocalPath;
                if (v.IsOnline || !Outside(local)) continue;
                try { string dest = Inside(local, "فيديوهات الحصص"); v.Path = dest; v.LocalPath = dest; v.Touch(); n++; }
                catch (Exception ex) { Log.Error("collect video " + local, ex); }
            }
        return n;
    }

    // ------------------------------------------------------------------ الدخول

    internal async Task<bool> SignInAsync(bool device, bool? sharedChoice = null)
    {
        var old = Account;
        bool reauth = old != null && _authExpired;   // «انتهى تسجيل الدخول» ← زر «تسجيل الدخول»: الحساب نفسه من جديد، بلا خروج
        if (old != null && !reauth) { Dialogs.Info(this, $"أنت مسجَّل الدخول بحساب «{old.Email}». سجّل الخروج أولًا لتدخل بحساب آخر."); return false; }
        bool shared = reauth ? old!.SharedDevice : device || sharedChoice == true || sharedChoice == null && Dialogs.Confirm(this,
            "هل هذا جهاز مشترك يستخدمه أكثر من شخص (شاشة فصل، معمل)؟\n\n" +
            "نعم: يُمسح كل ما يخص حسابك من هذا الجهاز عند تسجيل الخروج، ويُسجَّل خروجك تلقائيًا عند إغلاق «مسار» أو بعد ساعة ونصف بلا استخدام.\n" +
            "لا: جهازك الشخصي، ويبقى حسابك مسجَّلًا.", "تسجيل الدخول");
        GoogleAuth.SignIn r;
        // المتصفح: عشر دقائق. الكود من الهاتف: نافذته فيها «إلغاء»، والكود يتجدد وحده (كان الحد عشر دقائق يغلقها والكود صالح نصف ساعة)
        using var cts = device ? new CancellationTokenSource() : new CancellationTokenSource(TimeSpan.FromMinutes(10));
        try
        {
            if (device) r = await DeviceSignInDialogAsync(cts);
            else
            {
                ShowBanner("أكمل تسجيل الدخول في صفحة Google التي فُتحت في متصفحك، ثم عد إلى «مسار».", BannerKind.Info, "إلغاء", () => cts.Cancel(), seconds: 0, key: "account-signin");
                try { r = await GoogleAuth.SignInDesktopAsync(url => { if (OpenBrowserForTest != null) OpenBrowserForTest(url); else OpenInBrowser(url); }, cts.Token); }
                finally { HideBanner("account-signin"); }
            }
        }
        catch (OperationCanceledException) { ShowStatus("أُلغي تسجيل الدخول"); return false; }
        catch (Exception ex) { Log.Error("google sign-in", ex); Dialogs.Error(this, ex is GoogleAuth.AuthException ? ex.Message : "تعذّر تسجيل الدخول:\n" + ex.Message); return false; }

        if (reauth && r.Subject != old!.Subject)
        {
            Dialogs.Error(this, $"دخلت بحساب «{r.Email}»، وهذا الجهاز مسجَّل بحساب «{old.Email}».\n\nادخل بالحساب نفسه، أو سجّل الخروج أولًا ثم ادخل بالحساب الآخر.");
            return false;
        }
        _authExpired = false;
        HideBanner("account-expired");
        var a = new GoogleAccountInfo { Subject = r.Subject, Email = r.Email, Name = r.Name, Device = r.Device, SharedDevice = shared };
        a.RefreshToken = r.RefreshToken;
        _settings.Account = a;
        _accessToken = r.AccessToken; _accessExpiresUtc = r.ExpiresUtc;
        SaveSettings();
        Log.Info(shared ? $"google signed in (shared device, device {r.Device})" : $"google signed in: {r.Email} (device {r.Device}, shared {shared})");

        _mirror = NewMirror(a);
        Directory.CreateDirectory(_mirror.LocalRoot);
        if (shared && !reauth)
        {
            SaveSharedSnapshot();   // الإعدادات تعود كما هي الآن عند الخروج
            if (!ChoosePin())
            {
                ShowStatus("أُلغي الدخول: الرقم السري مطلوب على الجهاز المشترك");
                await SignOutAsync(wipe: true, quiet: true);
                return false;
            }
        }
        if (!shared && !reauth) OfferRemoveOtherAccounts();
        // مكتبة الحصص على هذا الجهاز (قبل الحساب) تُنسخ إلى الحساب إن لم يكن فيه مكتبة حصص
        if (!_recovering) MoveTeachingIntoAccount();
        ShowBanner($"دخلت بحساب «{r.Email}» ✓ — تُنزَّل مكتباتك الآن، انتظر قليلًا…", BannerKind.Info, seconds: 0, key: "account-signin");
        var report = await SyncNowAsync(user: true);
        HideBanner("account-signin");
        if (report != null && report.Errors.Count == 0)
            ShowBanner($"حسابك «{r.Email}» جاهز ✓", BannerKind.Success, seconds: 6, key: "account-signin");
        if (!_recovering) await OpenAccountLibraryAfterSignInAsync();   // تُفتح مكتبته وحدها: لا «مزامنة» ولا «فتح ملف»
        RefreshHome();
        return true;
    }

    /// <summary>
    /// الدخول بكود من الهاتف: رمز QR يفتح صفحة Google على الهاتف، والكود كبير بجواره، وثلاث خطوات فقط.
    /// Google لا يقبل الكود داخل الرابط (لا verification_uri_complete)، فيُكتب الكود على الهاتف يدويًا.
    /// </summary>
    private async Task<GoogleAuth.SignIn> DeviceSignInDialogAsync(CancellationTokenSource cts)
    {
        var dc = await GoogleAuth.StartDeviceAsync(cts.Token);
        static string ShortUrl(GoogleAuth.DeviceCode d) => d.VerificationUrl.Replace("https://", "").Replace("www.", "").TrimEnd('/');
        using var form = new Form
        {
            Text = "تسجيل الدخول بحساب Google", RightToLeft = RightToLeft.Yes, RightToLeftLayout = true, StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, ClientSize = new Size(720, 440), BackColor = Theme.Back, ForeColor = Theme.Text,
        };
        DpiFit.OnOpen(form);
        var title = new Label { Dock = DockStyle.Top, Height = 52, Padding = new Padding(20, 16, 20, 0), Font = new Font(Font.FontFamily, 14f, FontStyle.Bold), Text = "سجّل الدخول من هاتفك" };

        var qr = new PictureBox { Size = new Size(260, 260), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White, Image = QrImage(dc.VerificationUrl, 8), Margin = new Padding(20, 8, 20, 0) };
        var left = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, Dock = DockStyle.Fill, WrapContents = false };
        left.Controls.Add(qr);

        Label Step(string t, float size = 11.5f, FontStyle st = FontStyle.Regular) => new() { AutoSize = true, MaximumSize = new Size(380, 0), Font = new Font(Font.FontFamily, size, st), Text = t, Margin = new Padding(0, 10, 0, 0) };
        var code = new Label
        {
            AutoSize = true, Font = new Font("Consolas", 34f, FontStyle.Bold), Text = dc.UserCode, RightToLeft = RightToLeft.No,
            ForeColor = Theme.Text, BackColor = Theme.Panel, Padding = new Padding(16, 6, 16, 6), Margin = new Padding(0, 8, 0, 0),
        };
        var copy = new Button { Text = "📋 انسخ الكود", AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
        copy.Click += (_, _) => { try { Clipboard.SetText(code.Text); copy.Text = "✓ نُسخ"; } catch (Exception ex) { Log.Info("copy device code: " + ex.Message); } };
        var url = Step($"أو افتح على الهاتف: {ShortUrl(dc)}", 10f);
        var right = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding(0, 8, 20, 0) };
        right.Controls.AddRange(new Control[]
        {
            Step("1) امسح الرمز بكاميرا هاتفك.", 12f, FontStyle.Bold),
            url,
            Step("2) اكتب هذا الكود في الصفحة:", 12f, FontStyle.Bold),
            code,
            copy,
            Step("3) اختر حسابك ووافق. هذه الشاشة تكمل وحدها.", 12f, FontStyle.Bold),
            Step("لا تكتب كلمة مرور حسابك على هذه الشاشة.", 10f),
        });
        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 300));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        body.Controls.Add(left, 0, 0);
        body.Controls.Add(right, 1, 0);

        var wait = new Label { Dock = DockStyle.Bottom, Height = 32, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.Muted };
        void Remaining() { int m = Math.Max(0, (int)Math.Ceiling((dc.ExpiresUtc - DateTime.UtcNow).TotalMinutes)); wait.Text = $"في انتظار موافقتك من الهاتف… (الكود صالح {(m >= 3 && m <= 10 ? m + " دقائق" : m + " دقيقة")}، ثم يتجدد وحده)"; }
        Remaining();
        using var tick = new System.Windows.Forms.Timer { Interval = 15_000 };
        tick.Tick += (_, _) => Remaining();
        tick.Start();
        var cancel = new Button { Text = "إلغاء", Dock = DockStyle.Bottom, Height = 40 };
        cancel.Click += (_, _) => { cts.Cancel(); form.Close(); };
        form.Controls.AddRange(new Control[] { body, wait, cancel, title });
        form.FormClosed += (_, _) => cts.Cancel();
        DeviceDialogForTest?.Invoke(form, qr.Image!);

        // الكود انتهت مدته قبل الموافقة: كود جديد ورمز جديد في النافذة نفسها (حتى ثلاث مرات، نحو ساعتين)
        async Task<GoogleAuth.SignIn> Loop()
        {
            for (int round = 0; ; round++)
            {
                try { return await GoogleAuth.WaitDeviceAsync(dc, cts.Token, SmokeDeviceIntervalMs); }
                catch (GoogleAuth.DeviceCodeExpired) when (round < SmokeDeviceRenewals)
                {
                    dc = await GoogleAuth.StartDeviceAsync(cts.Token);
                    void Apply()
                    {
                        if (form.IsDisposed) return;
                        var old = qr.Image; qr.Image = QrImage(dc.VerificationUrl, 8); old?.Dispose();
                        code.Text = dc.UserCode; url.Text = $"أو افتح على الهاتف: {ShortUrl(dc)}"; copy.Text = "📋 انسخ الكود";
                        Remaining();
                    }
                    if (form.IsHandleCreated && form.InvokeRequired) form.Invoke(Apply); else Apply();
                    DeviceCodeRenewedForTest?.Invoke(dc.UserCode);
                    Log.Info($"device sign-in: code expired, new code (round {round + 1})");
                }
            }
        }
        var task = Loop();
        _ = task.ContinueWith(_ => Ui(() => { if (!form.IsDisposed) form.Close(); }), TaskScheduler.Default);
        if (!task.IsCompleted) form.ShowDialog(this);
        return await task;
    }

    /// <summary>كم مرة يتجدد الكود وحده قبل أن تتوقف النافذة.</summary>
    internal static int SmokeDeviceRenewals = 3;
    /// <summary>للفحص الآلي: الكود الجديد بعد انتهاء القديم.</summary>
    internal static Action<string>? DeviceCodeRenewedForTest;

    /// <summary>صورة QR (أسود على أبيض بهامش هادئ كما في المواصفة) — QRCoder (رخصة MIT).</summary>
    internal static Bitmap QrImage(string text, int moduleSize)
    {
        using var gen = new QRCoder.QRCodeGenerator();
        using var data = gen.CreateQrCode(text, QRCoder.QRCodeGenerator.ECCLevel.M);
        var m = data.ModuleMatrix;   // يشمل الهامش الهادئ (4 وحدات)
        int n = m.Count;
        var bmp = new Bitmap(n * moduleSize, n * moduleSize);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
                if (m[y][x]) g.FillRectangle(Brushes.Black, x * moduleSize, y * moduleSize, moduleSize, moduleSize);
        return bmp;
    }

    /// <summary>للفحص الآلي: نافذة الدخول بالكود وصورة QR فيها.</summary>
    internal static Action<Form, Image>? DeviceDialogForTest;

    internal static int? SmokeDeviceIntervalMs;
    /// <summary>للفحص الآلي: بدل فتح المتصفح (يحاكي موافقة المستخدم في صفحة Google).</summary>
    internal static Action<string>? OpenBrowserForTest;

    /// <summary>مكتبة الحصص المحلية (قبل الحساب) تُنسخ إلى الحساب إن لم يكن فيه مكتبة حصص. الأصل يبقى.</summary>
    private void MoveTeachingIntoAccount()
    {
        if (AccountRoot is not { } root) return;
        string local = Path.Combine(Storage.DocsRoot, TeachingName, TeachingName + Storage.LibraryExtension);
        string inAccount = Path.Combine(root, TeachingName, TeachingName + Storage.LibraryExtension);
        if (SmokeTeachingLibraryPath != null || !File.Exists(local) || File.Exists(inAccount)) return;
        try
        {
            if (IsTeachingLibrary) SaveLibrary();
            LibraryPackage.CopyLibraryFolder(local, Path.GetDirectoryName(inAccount)!);
            Log.Info("teaching library copied into the account");
            if (HasLibrary && SamePath(_libraryPath, local)) _ = SwitchLibraryQuietAsync(inAccount, remember: true);
        }
        catch (Exception ex) { Log.Error("teaching into account", ex); }
    }

    // ------------------------------------------------------------------ الخروج

    /// <summary>
    /// تسجيل الخروج: مزامنة أخيرة، ثم إلغاء الإذن عند Google. على الجهاز المشترك (أو بطلب wipe): تُمسح ملفات الحساب
    /// من الجهاز وجلسات المنصات. ملفاتك في Drive تبقى.
    /// </summary>
    internal async Task SignOutAsync(bool? wipe = null, bool quiet = false, bool closing = false)
    {
        var a = Account;
        if (a == null) return;
        bool doWipe = wipe ?? a.SharedDevice;
        if (!quiet && !Dialogs.Confirm(this, doWipe
                ? $"تسجيل الخروج من «{a.Email}»؟\n\nتُرفع آخر التغييرات أولًا، ثم تُمسح ملفات حسابك من هذا الجهاز. ملفاتك في Google Drive تبقى."
                : $"تسجيل الخروج من «{a.Email}»؟\n\nتُرفع آخر التغييرات أولًا. أجهزتك الأخرى تبقى داخلة.", "تسجيل الخروج"))
            return;
        // الجهاز الشخصي: الملفات تبقى أو تُمسح باختيارك
        if (!quiet && wipe == null && !a.SharedDevice)
            doWipe = Dialogs.Confirm(this, "هل تمسح نسخة ملفات حسابك من هذا الجهاز أيضًا؟\n\nنعم: تُمسح من الجهاز بعد رفعها (تبقى في Google Drive).\nلا: تبقى على الجهاز ولا تُزامَن حتى تدخل مرة أخرى.", "ملفات الحساب على هذا الجهاز");

        // المفتوح من مجلد الحساب يُغلق أولًا (يُحفظ)، ثم مزامنة أخيرة
        string? root = AccountRoot;
        if (!closing && root != null && HasLibrary && _libraryPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            await SwitchLibraryQuietAsync(null, remember: false);
        DriveMirror.Report? last = null;
        try { last = await SyncNowAsync(user: false); } catch (Exception ex) { Log.Error("sign-out sync", ex); }
        bool uploadFailed = last == null || last.Errors.Count > 0;
        if (doWipe && uploadFailed && quiet)
        {
            // خروج تلقائي (إغلاق أو بلا استخدام) والرفع لم يكتمل: لا يُمسح ما لم يُرفع. يكتمل الخروج عند أول رفع ناجح
            a.PendingSignOut = true;
            SaveSettings();
            Log.Info("shared device sign-out postponed: upload incomplete");
            return;
        }
        if (doWipe && uploadFailed
            && !Dialogs.Confirm(this, "تعذّر رفع كل التغييرات الأخيرة (لا إنترنت؟). إن أكملت الخروج الآن ستُمسح من هذا الجهاز قبل رفعها.\n\nهل تكمل الخروج والمسح؟", "تسجيل الخروج"))
            return;

        _syncCts?.Cancel();
        // لا إلغاء للإذن عند Google: الإلغاء يُبطل الدخول على كل أجهزة المستخدم (الإذن واحد لكل عملاء المشروع).
        // يكفي أن يُنسى رمز هذا الجهاز؛ وإلغاء الإذن كله من صفحة حساب Google لمن أراده.
        Log.Info("sign-out: local token forgotten (grant not revoked: it would sign out every device)");
        _settings.Account = null; _authExpired = false; HideBanner("account-expired");
        ForgetAvatar(a);
        _mirror = null; _accessToken = null;
        if (root != null) _settings.RecentFiles.RemoveAll(f => f.StartsWith(root, StringComparison.OrdinalIgnoreCase));
        if (root != null && _settings.LastLibraryPath?.StartsWith(root, StringComparison.OrdinalIgnoreCase) == true) _settings.LastLibraryPath = null;
        if (doWipe && a.SharedDevice) WipeSharedSessionLocal(a);   // كل آثار الجلسة: الملفات والذاكرة المؤقتة والإعدادات والسجل
        else if (doWipe)
        {
            try { if (root != null && Directory.Exists(root)) Directory.Delete(root, recursive: true); }
            catch (Exception ex) { Log.Error("sign-out wipe", ex); }
            try { File.Delete(AccountStateFile(a)); } catch { }
        }
        SaveSettings();
        Log.Info(a.SharedDevice ? $"google signed out (shared device, wipe {doWipe})" : $"google signed out: {a.Email} (wipe {doWipe})");
        if (!closing) RefreshHome();
        if (!quiet) ShowBanner(doWipe ? "خرجت من حسابك، ومُسحت ملفاته من هذا الجهاز ✓" : "خرجت من حسابك ✓", BannerKind.Success, seconds: 8, key: "account-signin");
    }

    // ------------------------------------------------------------------ الجهاز المشترك: خروج بلا استخدام

    internal static TimeSpan SharedIdleLimit = TimeSpan.FromMinutes(90);

    private bool _autoSignOutRunning;
    private DateTime _nextAutoSignOutUtc;

    /// <summary>جهاز مشترك: خروج تلقائي بعد مدة بلا استخدام، أو إكمال خروج سابق تعذّر فيه الرفع (محاولة كل دقيقتين).</summary>
    private void CheckSharedDeviceIdle()
    {
        if (Account is not { SharedDevice: true } a || _closing || _autoSignOutRunning || DateTime.UtcNow < _nextAutoSignOutUtc) return;
        if (!a.PendingSignOut && IdleTime() < SharedIdleLimit) return;
        Log.Info(a.PendingSignOut ? "shared device: retrying postponed sign-out" : "shared device idle: signing out");
        _autoSignOutRunning = true;
        _nextAutoSignOutUtc = DateTime.UtcNow.AddMinutes(2);
        _ = AutoSignOut();
        async Task AutoSignOut()
        {
            try { await SignOutAsync(wipe: true, quiet: true); }
            catch (Exception ex) { Log.Error("auto sign-out", ex); }
            finally { _autoSignOutRunning = false; }
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct LastInput { public uint cbSize; public uint dwTime; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput plii);

    internal static Func<TimeSpan>? IdleTimeForTest;
    private static TimeSpan IdleTime()
    {
        if (IdleTimeForTest != null) return IdleTimeForTest();
        var li = new LastInput { cbSize = (uint)Marshal.SizeOf<LastInput>() };
        return GetLastInputInfo(ref li) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - li.dwTime)) : TimeSpan.Zero;
    }

    // ------------------------------------------------------------------ نقل مكتبة ودورة إلى الحساب

    /// <summary>المكتبة المفتوحة تُنقل إلى مجلد الحساب (بكل ملفاتها)، فتُرفع وتفتح على أجهزتك الأخرى.</summary>
    internal void MoveLibraryToAccount()
    {
        if (AccountRoot is not { } root) { Dialogs.Info(this, "سجّل الدخول بحساب Google أولًا (ملف ← الحساب)."); return; }
        if (!HasLibrary) return;
        if (_libraryPath.StartsWith(root, StringComparison.OrdinalIgnoreCase)) { Dialogs.Info(this, "هذه المكتبة في حسابك بالفعل."); return; }
        if (_library.LessonOf != null || IsTeachingLibrary) { Dialogs.Info(this, "مكتبة الحصص تُزامَن مع حسابك تلقائيًا."); return; }
        string target = LibraryPackage.PathForNew(Path.Combine(root, Path.GetFileName(_libraryPath)));
        if (File.Exists(target)) { Dialogs.Error(this, "في حسابك مكتبة بالاسم نفسه:\n" + target); return; }
        if (!Dialogs.Confirm(this, $"تُنقل المكتبة «{_library.Name}» وكل ملفاتها إلى حسابك، فتُرفع إلى Google Drive وتفتح على أجهزتك الأخرى.\n\n" +
                                   "فيديوهات الدورات من جهازك لا تُرفع تلقائيًا (لحجمها): ارفع ما تحتاجه منها بأمر «ارفع الدورة إلى حسابي» على الدورة.\nالكتب تُنسخ إلى حسابك تلقائيًا.", "نقل المكتبة إلى حسابي"))
            return;
        RelocateLibrary(target, move: true);
        ScheduleSync(TimeSpan.FromSeconds(2));
    }

    /// <summary>
    /// فيديوهات دورة على هذا الجهاز تُنسخ إلى «دورات مرفوعة» داخل مجلد المكتبة في الحساب، فتُرفع. على الأجهزة الأخرى
    /// ينزل الفيديو عند تشغيله (لا الدورة كلها). يُعرض الحجم ومساحة الحساب أولًا.
    /// </summary>
    internal async Task UploadCourseToAccountAsync(Course c)
    {
        if (AccountRoot is not { } root || _mirror == null || !HasLibrary || !_libraryPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        { Dialogs.Info(this, "انقل المكتبة إلى حسابك أولًا (ملف ← الحساب ← نقل المكتبة المفتوحة إلى حسابي)."); return; }
        string dir = Path.Combine(Path.GetDirectoryName(_libraryPath)!, DriveMirror.UploadedCoursesFolder, NotesExporter.SafeFileName(c.Name, "دورة"));
        var files = c.AllVideos.Where(v => !v.IsOnline).Select(v => (V: v, F: string.IsNullOrEmpty(v.LocalPath) ? v.Path : v.LocalPath))
            .Where(x => File.Exists(x.F) && !Path.GetFullPath(x.F).StartsWith(root, StringComparison.OrdinalIgnoreCase)).ToList();
        if (files.Count == 0) { Dialogs.Info(this, "لا فيديوهات على هذا الجهاز في هذه الدورة تحتاج إلى رفع (روابط الإنترنت تعمل من أي جهاز)."); return; }
        long size = files.Sum(x => new FileInfo(x.F).Length);
        string quota = "";
        try
        {
            var (limit, usage) = await new GoogleDrive(DriveHttp, AccessTokenAsync).QuotaAsync(CancellationToken.None);
            if (limit > 0)
            {
                long free = limit - usage;
                quota = $"\nالمساحة الفارغة في حسابك: {YtDlp.FormatSize(free)}.";
                if (size > free) { Dialogs.Error(this, $"حجم الدورة {YtDlp.FormatSize(size)} أكبر من المساحة الفارغة في حسابك ({YtDlp.FormatSize(free)})."); return; }
            }
        }
        catch (Exception ex) { Log.Info("quota: " + ex.Message); }
        if (!Dialogs.Confirm(this, $"رفع {files.Count} فيديو من الدورة «{c.Name}» إلى حسابك.\nالحجم: {YtDlp.FormatSize(size)}.{quota}\n\n" +
                                   "تُنسخ الفيديوهات إلى مجلد المكتبة في حسابك (تبقى الأصول مكانها) ويُكمل الرفع في الخلفية من حيث توقف إن انقطع الاتصال.\n" +
                                   "على أجهزتك الأخرى ينزل الفيديو عند تشغيله.", "ارفع الدورة إلى حسابي"))
            return;
        Checkpoint("رفع دورة إلى الحساب");
        int done = 0;
        await Task.Run(() =>
        {
            foreach (var (v, f) in files)
            {
                string rel = Path.GetRelativePath(Path.GetDirectoryName(f)!, f);
                string dest = Path.Combine(dir, Path.GetFileName(f));
                for (int i = 2; File.Exists(dest) && new FileInfo(dest).Length != new FileInfo(f).Length; i++)
                    dest = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(f)} ({i}){Path.GetExtension(f)}");
                Directory.CreateDirectory(dir);
                if (!File.Exists(dest)) File.Copy(f, dest);
                Ui(() => { v.Path = dest; v.LocalPath = dest; v.Touch(); });
                Interlocked.Increment(ref done);
            }
        });
        MarkDirty(); SaveLibrary(); RebuildTree();
        ShowStatus($"نُسخ {done} فيديو إلى حسابك — الرفع في الخلفية", 8);
        ScheduleSync(TimeSpan.FromSeconds(2));
    }

    /// <summary>فيديو من دورة مرفوعة لم ينزل على هذا الجهاز: ينزل ثم يعمل. true = بدأ التنزيل (لا تُعرض رسالة «غير موجود»).</summary>
    private bool FetchFromAccount(LectureGroup g, VideoItem v, long? startAtMs)
    {
        if (_mirror is not { } m) return false;
        string? rel = m.RelativeOf(v.Path);
        if (rel == null || !m.RemoteOnly.ContainsKey(rel)) return false;
        ShowStatus($"ينزل «{v.Title}» من حسابك…", 0);
        _ = Task.Run(async () =>
        {
            try
            {
                bool ok = await m.DownloadLazyAsync(rel, CancellationToken.None, (got, total) => Ui(() => ShowStatus($"ينزل «{v.Title}» من حسابك: {(total > 0 ? got * 100 / total : 0)}٪", 0)));
                Ui(() => { FileCache.Clear(); v.LocalPath = v.Path; ShowStatus(ok ? "نزل ✓" : "لم يعد الملف في حسابك", 4); if (ok) PlayVideo(g, v, startAtMs); });
            }
            catch (Exception ex) { Log.Error("lazy download", ex); Ui(() => ShowStatus("تعذّر التنزيل من حسابك: " + ex.Message, 8)); }
        });
        return true;
    }

    // ------------------------------------------------------------------ القائمة

    private ToolStripMenuItem BuildAccountMenu()
    {
        var menu = SubMenu("☁  الحساب (Google Drive)");
        menu.DropDownItems.Add(new ToolStripMenuItem("…"));
        menu.DropDownOpening += (_, _) =>
        {
            menu.DropDownItems.Clear();
            if (Account is not { } a)
            {
                menu.DropDownItems.Add(Item("الدخول بحساب Google…", () => _ = SignInChooserAsync()));
                return;
            }
            menu.DropDownItems.Add(new ToolStripMenuItem($"{a.Name} — {a.Email}") { Enabled = false });
            menu.DropDownItems.Add(new ToolStripMenuItem(AccountStatus.Length > 0 ? AccountStatus : "—") { Enabled = false });
            if (a.SharedDevice) menu.DropDownItems.Add(new ToolStripMenuItem("جهاز مشترك: يُمسح كل شيء عند الخروج") { Enabled = false });
            menu.DropDownItems.Add(new ToolStripSeparator());
            if (Account.SharedDevice) menu.DropDownItems.Add(Item("اقفل الآن (بالرقم السري)", LockNow));
            menu.DropDownItems.Add(Item("افتح مكتبتي من حسابي…", OpenAccountLibraryNow));
            menu.DropDownItems.Add(Item("رتّب مكتباتي (النسخ القديمة والسبورات المكررة)…", () => TidyLibrariesDialog()));
            menu.DropDownItems.Add(Item("حدّث الآن (يحدث وحده كل دقيقتين)", () => _ = SyncNowAsync(user: true)));
            if (!a.SharedDevice && !a.Device)
                menu.DropDownItems.Add(a.CalendarSync
                    ? Item("أوقف مزامنة «خطتي» مع تقويم Google", DisableGoogleCalendar)
                    : Item("زامن «خطتي» مع تقويم Google…", () => _ = EnableGoogleCalendarAsync()));
            menu.DropDownItems.Add(Item("محاضرات من Google Drive (تعمل على كل أجهزتك)…", () => _ = LinkDriveLecturesAsync()));
            menu.DropDownItems.Add(Item("نقل المكتبة المفتوحة إلى حسابي…", MoveLibraryToAccount));
            menu.DropDownItems.Add(Item("فتح مجلد الحساب", () => { if (AccountRoot is { } r) { Directory.CreateDirectory(r); OpenFolder(r); } }));
            menu.DropDownItems.Add(new ToolStripSeparator());
            menu.DropDownItems.Add(Item(a.SharedDevice ? "إنهاء وتسجيل الخروج (يمسح ملفاتك من هذا الجهاز)" : "تسجيل الخروج…", () => _ = SignOutAsync()));
        };
        return menu;
    }
}
