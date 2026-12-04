using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// حماية الجهاز المشترك (شاشة الفصل):
/// 1) جلسة لم تُغلق (انطفأ الجهاز أو توقف البرنامج) لا تبقى مفتوحة: عند التشغيل التالي تُمسح قبل أي استخدام، أو يرفعها صاحبها أولًا بالدخول من هاتفه.
/// 2) رمز الدخول في الذاكرة فقط على الجهاز المشترك (انظر <see cref="GoogleAccountInfo.RefreshToken"/>).
/// 3) آثار الجلسة كلها تُمسح عند الخروج: ملفات الحساب، وذاكرة البرنامج المؤقتة، وإعدادات الجلسة (حسابات المنصات ومفاتيحها) تعود كما كانت قبل الدخول،
///    والسجل لا يبقى فيه بريد الحساب ولا مسار مجلده.
/// 4) قفل برقم سري بعد 5 دقائق بلا استخدام (لا أثناء تشغيل فيديو)، و5 محاولات خاطئة = خروج ومسح.
/// 5) الجهاز الشخصي: الخروج يسأل عن الملفات، ودخول حساب آخر ينبّه إلى ملفات الحساب السابق.
/// </summary>
internal sealed partial class MainForm
{
    // ------------------------------------------------------------------ (3) إعدادات الجلسة وذاكرتها المؤقتة

    private static string SharedSnapshotFile => Path.Combine(Storage.AppDataDir, "accounts", "before-shared-session.json");

    /// <summary>مجلدات الذاكرة المؤقتة التي قد تحمل شيئًا من ملفات الجلسة: تُفرَّغ مع خروج الجهاز المشترك.</summary>
    internal static readonly string[] SharedCacheDirs = { "offline", "book-text", "books", "cache", "snapshots", "transcripts", "backups" };
    internal static readonly string[] SharedCacheFiles = { "notion-state.json", "notion-log.txt", "last-crash.txt" };
    /// <summary>للفحص الآلي: مكان الذاكرة المؤقتة بدل مجلد بيانات البرنامج (فلا يمسح الفحص نسخ مكتبة الفحص الاحتياطية).</summary>
    internal static string? SharedCacheRootForTest;
    private static string SharedCacheRoot => SharedCacheRootForTest ?? Storage.AppDataDir;

    /// <summary>عند دخول جهاز مشترك: الإعدادات كما هي الآن، لتعود كما كانت عند الخروج (حسابات المنصات ومفاتيحها وقوائمها).</summary>
    private void SaveSharedSnapshot()
    {
        try
        {
            var copy = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(_settings, Storage.JsonOptions), Storage.JsonOptions)!;
            copy.Account = null;
            Directory.CreateDirectory(Path.GetDirectoryName(SharedSnapshotFile)!);
            Storage.WriteFileAtomic(SharedSnapshotFile, JsonSerializer.Serialize(copy, Storage.JsonOptions));
        }
        catch (Exception ex) { Log.Error("shared snapshot", ex); }
    }

    private void RestoreSharedSnapshot()
    {
        try
        {
            if (!File.Exists(SharedSnapshotFile)) return;
            var before = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SharedSnapshotFile), Storage.JsonOptions);
            if (before != null)
            {
                foreach (var p in typeof(AppSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance))
                    if (p.CanRead && p.CanWrite && p.GetCustomAttribute<System.Text.Json.Serialization.JsonIgnoreAttribute>()?.Condition != System.Text.Json.Serialization.JsonIgnoreCondition.Always
                        && p.Name is not (nameof(AppSettings.Account) or nameof(AppSettings.WipeWebViewOnStart)) && p.GetIndexParameters().Length == 0)
                        p.SetValue(_settings, p.GetValue(before));
            }
            File.Delete(SharedSnapshotFile);
        }
        catch (Exception ex) { Log.Error("shared snapshot restore", ex); }
    }

    /// <summary>
    /// مسح كل ما يخص جلسة الجهاز المشترك محليًا (بلا رفع): مجلد الحساب، وملف حالته، والذاكرة المؤقتة، وجلسات المتصفح الداخلي،
    /// والإعدادات تعود كما قبل الدخول، والسجل يُنقّى من البريد ومسار المجلد.
    /// </summary>
    internal void WipeSharedSessionLocal(GoogleAccountInfo a)
    {
        string root = AccountRootFor(a);
        try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); } catch (Exception ex) { Log.Error("wipe account folder", ex); }
        try { File.Delete(AccountStateFile(a)); } catch { }
        foreach (string d in SharedCacheDirs)
            try { string p = Path.Combine(SharedCacheRoot, d); if (Directory.Exists(p)) Directory.Delete(p, recursive: true); } catch (Exception ex) { Log.Error("wipe cache " + d, ex); }
        foreach (string f in SharedCacheFiles)
            try { File.Delete(Path.Combine(SharedCacheRoot, f)); } catch { }
        RestoreSharedSnapshot();
        foreach (var k in _settings.OfflineFiles.Where(kv => !File.Exists(kv.Value)).Select(kv => kv.Key).ToList()) _settings.OfflineFiles.Remove(k);
        foreach (var k in _settings.OpenTabs.Keys.Where(k => k.StartsWith(root, StringComparison.OrdinalIgnoreCase)).ToList()) _settings.OpenTabs.Remove(k);
        _settings.RecentFiles.RemoveAll(f => f.StartsWith(root, StringComparison.OrdinalIgnoreCase));
        if (_settings.LastLibraryPath?.StartsWith(root, StringComparison.OrdinalIgnoreCase) == true) _settings.LastLibraryPath = null;
        _settings.WipeWebViewOnStart = true;   // جلسات يوديمي والمنصات في المتصفح الداخلي
        try { if (Directory.Exists(UdemyWeb.ProfileDir)) Directory.Delete(UdemyWeb.ProfileDir, recursive: true); _settings.WipeWebViewOnStart = false; }
        catch { /* مفتوح الآن: يُمسح في التشغيل التالي */ }
        _settings.Account = null;
        _mirror = null; _accessToken = null; _authExpired = false;
        _pinHash = null; _pinFails = 0;
        // انتهت الجلسة وهي مقفولة (خروج تلقائي أو 5 أخطاء): نوافذها المخفية تُغلق لا تُعرض، والقفل يُزال
        foreach (var h in _hiddenByLock) if (!h.IsDisposed) h.Close();
        _hiddenByLock.Clear();
        if (_lockForm is { } lf) { _lockForm = null; lf.Hide(); lf.Dispose(); }
        SaveSettings();
        Log.Info("shared device session wiped");
        RedactLogs(a.Email, root);
    }

    /// <summary>السجل لا يحتفظ ببريد الحساب ولا بمسار مجلده بعد خروج الجهاز المشترك.</summary>
    internal static void RedactLogs(string email, string root)
    {
        try
        {
            string dir = Path.Combine(Storage.AppDataDir, "logs");
            if (!Directory.Exists(dir)) return;
            lock (Log.Gate)
            foreach (string f in Directory.GetFiles(dir, "*.log"))
            {
                string text = File.ReadAllText(f);
                string red = text.Replace(root, "<مجلد الحساب>", StringComparison.OrdinalIgnoreCase);
                if (email.Length > 0) red = red.Replace(email, "<الحساب>", StringComparison.OrdinalIgnoreCase);
                if (red != text) File.WriteAllText(f, red);
            }
        }
        catch { /* السجل مفتوح للكتابة: يُكمل في المرة التالية */ }
    }

    // ------------------------------------------------------------------ (1) جلسة لم تُغلق

    /// <summary>عند التشغيل: حساب جهاز مشترك ما زال مسجَّلًا = جلسة سابقة لم تُغلق (لا تبقى جلسة مشتركة بعد إعادة تشغيل).</summary>
    private bool LeftoverSharedSession => _settings.Account is { SharedDevice: true };

    /// <summary>للفحص الآلي: true = «أنا صاحب الجلسة» (رفع ثم مسح)، false = «امسح الآن».</summary>
    internal static bool? SmokeRecoveryOwner;

    /// <summary>
    /// قبل أي استخدام: ملفات الجلسة السابقة تُمسح. صاحبها وحده يستطيع رفع ما لم يُرفع، بالدخول بالحساب نفسه من هاتفه، ثم تُمسح.
    /// </summary>
    internal async Task RecoverLeftoverSharedSessionAsync()
    {
        while (_settings.Account is { SharedDevice: true } a)
        {
            string last = a.LastSyncUtc == default ? "لم يُرفع شيء" : a.LastSyncUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
            bool owner = SmokeRecoveryOwner ?? AskLeftoverChoice(a.Email, last);
            if (!owner)
            {
                Log.Info("leftover shared session wiped without upload");
                WipeSharedSessionLocal(a);
                break;
            }
            // صاحب الجلسة: الدخول بالحساب نفسه (الرمز لم يُحفظ على الجهاز)، ثم خروج عادي يرفع ثم يمسح
            _authExpired = true;
            _mirror = NewMirror(a);
            _recovering = true;
            bool ok;
            try { ok = await SignInAsync(device: true); }
            finally { _recovering = false; }
            if (ok && Account != null)
            {
                await SignOutAsync(wipe: true, quiet: true);
                if (Account == null) break;
            }
            if (SmokeRecoveryOwner != null) { WipeSharedSessionLocal(a); break; }   // الفحص: لا حلقة
        }
        RefreshHome();
    }

    private bool AskLeftoverChoice(string email, string last)
    {
        bool owner = false;
        using var form = SimpleChooser("جلسة لم تُغلق", "آخر جلسة على هذا الجهاز لم تُغلق", out var flow);
        flow.Controls.Add(new Label
        {
            AutoSize = true, MaximumSize = new Size(LogicalToDeviceUnits(460), 0), Margin = new Padding(LogicalToDeviceUnits(8)),
            Text = $"انطفأ الجهاز أو أُغلق البرنامج قبل تسجيل الخروج من حساب «{email}».\nستُمسح ملفات هذه الجلسة من الجهاز الآن، ولا يستطيع أحد فتحها.\nآخر رفع إلى الحساب: {last}."
        });
        ActionTile Big(string glyph, string title, string sub, Color c, bool value)
        {
            var t = new ActionTile(glyph, title, sub) { IconColor = c, Size = new Size(LogicalToDeviceUnits(460), LogicalToDeviceUnits(90)), Margin = new Padding(LogicalToDeviceUnits(8)) };
            t.Click += (_, _) => { owner = value; form.Close(); };
            return t;
        }
        flow.Controls.Add(Big(Glyphs.Cloud, "أنا صاحب الجلسة: ارفع آخر ما كتبت ثم امسح", "تدخل بحسابك من هاتفك برمز QR", Theme.Accent, true));
        flow.Controls.Add(Big(Glyphs.Stop, "امسح الآن", "ما كُتب بعد آخر رفع يضيع", Theme.Danger, false));
        form.ShowDialog(this);
        return owner;
    }

    // ------------------------------------------------------------------ (4) القفل بالرقم السري

    internal static TimeSpan PinIdleLimit = TimeSpan.FromMinutes(5);
    internal const int PinMaxFails = 5;
    private byte[]? _pinHash, _pinSalt;
    private int _pinFails;
    private Form? _lockForm;
    private readonly List<Form> _hiddenByLock = new();
    /// <summary>للفحص الآلي: الرقم عند الاختيار، وما يُكتب في شاشة القفل.</summary>
    internal static string? SmokePin;
    internal static Func<string?>? SmokeUnlockAttempt;

    internal bool Locked => _lockForm is { IsDisposed: false, Visible: true };

    private static byte[] PinHash(string pin, byte[] salt) => Rfc2898DeriveBytes.Pbkdf2(pin, salt, 100_000, HashAlgorithmName.SHA256, 32);

    /// <summary>عند دخول جهاز مشترك: رقم سري من 4 أرقام، في الذاكرة فقط.</summary>
    internal bool ChoosePin()
    {
        string? pin = SmokePin;
        while (pin == null)
        {
            string? first = Dialogs.Input(this, "رقم القفل", "اختر رقمًا سريًا من 4 أرقام.\nإن تركت الشاشة 5 دقائق يُقفل «مسار» ويُخفي ملفاتك حتى تكتبه.");
            if (first == null) return false;
            if (first.Length != 4 || !first.All(char.IsAsciiDigit)) { Dialogs.Error(this, "الرقم السري 4 أرقام."); continue; }
            string? again = Dialogs.Input(this, "رقم القفل", "اكتب الرقم مرة أخرى للتأكيد:");
            if (again == null) return false;
            if (again != first) { Dialogs.Error(this, "الرقمان مختلفان. حاول مرة أخرى."); continue; }
            pin = first;
        }
        _pinSalt = RandomNumberGenerator.GetBytes(16);
        _pinHash = PinHash(pin, _pinSalt);
        _pinFails = 0;
        return true;
    }

    /// <summary>كل 5 ثوانٍ مع مؤقت الحساب: جهاز مشترك بلا استخدام 5 دقائق ← قفل (لا أثناء تشغيل فيديو للفصل).</summary>
    private void CheckPinLock()
    {
        if (Account is not { SharedDevice: true } || _pinHash == null || Locked || _closing) return;
        if (_mp.IsPlaying) return;
        if (IdleTime() >= PinIdleLimit) LockNow();
    }

    internal void LockNow()
    {
        if (_pinHash == null || Locked) return;
        // كل نوافذ «مسار» الأخرى (قارئ، سبورة، عرض) تختفي، والنافذة الرئيسية يغطيها القفل
        _hiddenByLock.Clear();
        foreach (Form f in Application.OpenForms.Cast<Form>().ToList())
            if (f != this && f.Visible && f is not { Modal: true }) { f.Hide(); _hiddenByLock.Add(f); }
        if (_mp.IsPlaying) _mp.Pause();
        _lockForm = BuildLockForm();
        _lockForm.Show(this);
        Log.Info("shared device locked");
    }

    private Form BuildLockForm()
    {
        var f = new Form
        {
            FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Bounds = RectangleToScreen(ClientRectangle),
            BackColor = Theme.Back, ForeColor = Theme.Text, ShowInTaskbar = false, RightToLeft = RightToLeft.Yes, RightToLeftLayout = true, KeyPreview = true,
        };
        var title = new Label { Text = "«مسار» مقفول", Font = new Font(Font.FontFamily, 22f, FontStyle.Bold), AutoSize = true };
        var hint = new Label { Text = "اكتب الرقم السري للعودة", AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(0, 8, 0, 12) };
        var box = new TextBox { UseSystemPasswordChar = true, MaxLength = 4, Width = LogicalToDeviceUnits(160), Font = new Font("Consolas", 22f), TextAlign = HorizontalAlignment.Center, RightToLeft = RightToLeft.No };
        var msg = new Label { AutoSize = true, ForeColor = Theme.Danger, Margin = new Padding(0, 8, 0, 0) };
        var forgot = new LinkLabel { Text = "نسيت الرقم: ارفع ملفاتي واخرج", AutoSize = true, Margin = new Padding(0, 16, 0, 0), LinkColor = Theme.Accent };
        var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        flow.Controls.AddRange(new Control[] { title, hint, box, msg, forgot });
        f.Controls.Add(flow);
        f.Layout += (_, _) => flow.Location = new Point((f.ClientSize.Width - flow.Width) / 2, (f.ClientSize.Height - flow.Height) / 2);
        box.TextChanged += (_, _) => { if (box.Text.Length == 4) { TryUnlock(box.Text, msg); box.Clear(); } };
        forgot.LinkClicked += (_, _) => _ = EndSessionFromLock();
        f.Shown += (_, _) => box.Focus();
        f.FormClosing += (s, e) => { if (Locked && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };   // Alt+F4 لا يفتح القفل
        return f;
    }

    /// <summary>محاولة فتح القفل. 5 محاولات خاطئة ← خروج (رفع ثم مسح).</summary>
    internal bool TryUnlock(string pin, Label? msg = null)
    {
        if (_pinHash == null || _pinSalt == null) return false;
        if (CryptographicOperations.FixedTimeEquals(PinHash(pin, _pinSalt), _pinHash))
        {
            _pinFails = 0;
            Unlock();
            return true;
        }
        _pinFails++;
        Log.Info($"shared device unlock failed ({_pinFails}/{PinMaxFails})");
        if (_pinFails >= PinMaxFails) { _ = EndSessionFromLock(); return false; }
        if (msg != null) msg.Text = $"رقم خاطئ. بقي {PinMaxFails - _pinFails} محاولات، ثم يُسجَّل الخروج وتُمسح الملفات.";
        return false;
    }

    private void Unlock()
    {
        var f = _lockForm; _lockForm = null;
        if (f != null) { f.Hide(); f.Dispose(); }
        foreach (var h in _hiddenByLock) if (!h.IsDisposed) h.Show();
        _hiddenByLock.Clear();
        Log.Info("shared device unlocked");
    }

    /// <summary>من شاشة القفل (نسيت الرقم أو 5 محاولات): رفع ثم خروج ومسح، والقفل يبقى حتى ينتهي.</summary>
    private async Task EndSessionFromLock()
    {
        await SignOutAsync(wipe: true, quiet: true);
        foreach (var h in _hiddenByLock) if (!h.IsDisposed) h.Close();
        _hiddenByLock.Clear();
        if (Account == null) { var f = _lockForm; _lockForm = null; f?.Hide(); f?.Dispose(); }
        // لم يكتمل الرفع (لا إنترنت): الحساب باقٍ والقفل باقٍ؛ يكتمل الخروج عند عودة الإنترنت
    }

    // ------------------------------------------------------------------ (5) الجهاز الشخصي

    /// <summary>مجلدات حسابات أخرى على هذا الجهاز (من دخول سابق بحساب آخر).</summary>
    internal List<string> OtherAccountFolders()
    {
        try
        {
            if (!Directory.Exists(Storage.DocsRoot)) return new();
            string? mine = AccountRoot;
            return Directory.GetDirectories(Storage.DocsRoot, "حساب Google - *").Where(d => mine == null || !SamePath(d, mine)).ToList();
        }
        catch { return new(); }
    }

    /// <summary>بعد دخول جهاز شخصي: ملفات حساب آخر على الجهاز ← سؤال عن مسحها من الجهاز (تبقى في Google Drive لصاحبها).</summary>
    private void OfferRemoveOtherAccounts()
    {
        var others = OtherAccountFolders();
        if (others.Count == 0) return;
        string names = string.Join("\n• ", others.Select(o => Path.GetFileName(o).Replace("حساب Google - ", "")));
        if (!Dialogs.Confirm(this, $"على هذا الجهاز نسخة ملفات حساب آخر دخل قبلك:\n• {names}\n\nهل تمسحها من هذا الجهاز؟ تبقى ملفاته في Google Drive لصاحبها؛ وما لم يُرفع منها قبل خروجه يضيع.", "ملفات حساب آخر")) return;
        foreach (string o in others)
        {
            try { Directory.Delete(o, recursive: true); Log.Info("other account folder removed"); }
            catch (Exception ex) { Log.Error("remove other account", ex); }
        }
        _settings.RecentFiles.RemoveAll(f => others.Any(o => f.StartsWith(o + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)));
        SaveSettings();
    }
}
