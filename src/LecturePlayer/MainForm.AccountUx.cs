using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// الحساب لمستخدم لا يعرف الكمبيوتر: سؤال واحد واضح («أين أنت؟»)، وبعد الدخول تُفتح مكتبته وحدها (أو يختار بضغطة إن كانت أكثر من واحدة)،
/// ولا يُطلب منه «مزامنة» ولا فتح ملف. الشاشة الرئيسية بلا مكتبة تعرض «ادخل بحسابك» أولًا.
/// </summary>
internal sealed partial class MainForm
{
    /// <summary>مكتبات المذاكرة في مجلد الحساب (بلا مكتبة الحصص)، الأحدث أولًا.</summary>
    internal List<string> AccountLibraries()
    {
        if (AccountRoot is not { } root || !Directory.Exists(root)) return new();
        return Directory.EnumerateDirectories(root)
            .SelectMany(d => Directory.EnumerateFiles(d, "*" + Storage.LibraryExtension))
            .Where(f => !SamePath(f, TeachingLibraryPath))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ToList();
    }

    /// <summary>
    /// لا مكتبة في مجلد الحساب: هل لأن المزامنة لم تنته بعد، أو تعذّرت، أو لأن الحساب فارغ فعلًا؟
    /// (كانت تقول «لا توجد مكتبات في حسابك» وهي لم تنزل أصلًا.)
    /// </summary>
    internal string NoAccountLibrariesText()
    {
        if (_syncTask is { IsCompleted: false })
            return "مكتباتك تُنزَّل من حسابك الآن. انتظر حتى تنتهي المزامنة ثم حاول مرة أخرى.";
        if (LastSyncReport == null && AccountStatus.StartsWith("تعذّرت المزامنة", StringComparison.Ordinal))
            return "لم تُنزَّل مكتباتك من حسابك لأن المزامنة تعذّرت:\n" + AccountStatus["تعذّرت المزامنة: ".Length..] +
                   "\n\nمكان ملفات الحساب على هذا الجهاز: " + (AccountRoot ?? "") + "\n\nأرسل سجل الأخطاء (مساعدة ← فتح مجلد ← سجل الأخطاء) إن تكرر هذا.";
        return "لا توجد مكتبات في حسابك بعد. افتح مكتبتك ثم: ملف ← الحساب ← نقل المكتبة المفتوحة إلى حسابي.";
    }

    /// <summary>للفحص الآلي: الاختيار في نافذة «أين أنت؟» (true = جهاز مشترك) وفي «اختر مكتبتك» (رقم المكتبة).</summary>
    internal static bool? SmokeSharedChoice;
    internal static int? SmokeLibraryChoice;

    /// <summary>«ادخل بحسابك»: سؤال واحد بزرين كبيرين بدل نعم/لا، ثم الدخول المناسب.</summary>
    internal async Task<bool> SignInChooserAsync()
    {
        if (Account != null) { OpenAccountLibraryNow(); return true; }
        bool? shared = SmokeSharedChoice ?? AskWhereAmI();
        if (shared == null) return false;
        return await SignInAsync(device: shared.Value, sharedChoice: shared.Value);
    }

    private bool? AskWhereAmI()
    {
        bool? choice = null;
        using var form = SimpleChooser("الدخول بحساب Google", "أين تستخدم «مسار» الآن؟", out var flow);
        ActionTile Big(string glyph, string title, string sub, Color c, bool value)
        {
            var t = new ActionTile(glyph, title, sub) { IconColor = c, Size = new Size(LogicalToDeviceUnits(440), LogicalToDeviceUnits(96)), Margin = new Padding(LogicalToDeviceUnits(8)) };
            t.Click += (_, _) => { choice = value; form.Close(); };
            return t;
        }
        flow.Controls.Add(Big(Glyphs.Home, "على جهازي الشخصي", "تُفتح صفحة Google في المتصفح، وتبقى داخلًا بحسابك", Theme.Accent, false));
        flow.Controls.Add(Big(Glyphs.People, "على شاشة الفصل أو جهاز مشترك", "تدخل من هاتفك برمز QR، وتُمسح ملفاتك من الجهاز عند الخروج", Theme.Success, true));
        form.ShowDialog(this);
        return choice;
    }

    /// <summary>نافذة داكنة بعنوان وسطر سؤال ومساحة للأزرار الكبيرة.</summary>
    private Form SimpleChooser(string title, string question, out FlowLayoutPanel flow)
    {
        var form = new Form
        {
            Text = title, RightToLeft = RightToLeft.Yes, RightToLeftLayout = true, StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.Back, ForeColor = Theme.Text, Padding = new Padding(LogicalToDeviceUnits(12)),
        };
        flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Dock = DockStyle.Fill };
        flow.Controls.Add(new Label { AutoSize = true, Font = new Font(Font.FontFamily, 14f, FontStyle.Bold), Text = question, Margin = new Padding(LogicalToDeviceUnits(8), LogicalToDeviceUnits(8), LogicalToDeviceUnits(8), LogicalToDeviceUnits(12)) });
        form.Controls.Add(flow);
        return form;
    }

    /// <summary>
    /// بعد الدخول (وبعد نزول الملفات): مكتبة واحدة في الحساب ← تُفتح؛ أكثر ← «اختر مكتبتك» بأزرار كبيرة؛
    /// لا شيء في الحساب والمكتبة المفتوحة على هذا الجهاز فقط ← يُعرض نقلها إلى الحساب.
    /// </summary>
    internal async Task OpenAccountLibraryAfterSignInAsync()
    {
        var libs = AccountLibraries();
        if (libs.Count == 0)
        {
            if (HasLibrary && !InAccount(_libraryPath) && (_library.Courses.Count > 0 || _library.Books.Count > 0)
                && Dialogs.Confirm(this, $"مكتبتك «{_library.Name}» محفوظة على هذا الجهاز فقط.\n\nهل تنقلها إلى حسابك لتظهر على كل أجهزتك؟", "مكتبتك"))
                MoveLibraryToAccount();
            return;
        }
        if (HasLibrary && libs.Any(l => SamePath(l, _libraryPath))) return;   // مفتوحة أصلًا
        string? pick = libs.Count == 1 ? libs[0] : ChooseAccountLibrary(libs);
        if (pick == null) return;
        if (await SwitchLibraryQuietAsync(pick, remember: true, restoreTabs: true))
            ShowBanner($"فُتحت مكتبتك «{_library.Name}» من حسابك ✓", BannerKind.Success, seconds: 8, key: "account-signin");
    }

    private bool InAccount(string? path) => path != null && AccountRoot is { } r && Path.GetFullPath(path).StartsWith(Path.GetFullPath(r) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private string? ChooseAccountLibrary(List<string> libs)
    {
        if (SmokeLibraryChoice is int k) return k >= 0 && k < libs.Count ? libs[k] : null;
        string? pick = null;
        using var form = SimpleChooser("مكتباتك في حسابك", "اختر المكتبة التي تريد فتحها", out var flow);
        foreach (string lib in libs)
        {
            string name = LibraryFiles.PeekName(lib);
            var t = new ActionTile(Glyphs.Library, name, "آخر تعديل: " + File.GetLastWriteTime(lib).ToString("d MMMM yyyy")) { IconColor = Theme.Accent, Size = new Size(LogicalToDeviceUnits(440), LogicalToDeviceUnits(80)), Margin = new Padding(LogicalToDeviceUnits(8)) };
            string path = lib;
            t.Click += (_, _) => { pick = path; form.Close(); };
            flow.Controls.Add(t);
        }
        form.ShowDialog(this);
        return pick;
    }

    /// <summary>من القائمة أو الشاشة الرئيسية وأنت داخل: افتح مكتبة الحساب (أو اختر).</summary>
    private void OpenAccountLibraryNow()
    {
        var libs = AccountLibraries();
        if (libs.Count == 0)
        {
            Dialogs.Info(this, NoAccountLibrariesText());
            return;
        }
        string? pick = libs.Count == 1 ? libs[0] : ChooseAccountLibrary(libs);
        if (pick != null && !SamePath(pick, _libraryPath)) SwitchLibrary(pick);
    }
}
