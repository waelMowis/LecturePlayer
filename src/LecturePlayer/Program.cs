
namespace LecturePlayer;

internal static class Program
{
    private const string ActivateToken = "--masar-activate";
    [STAThread]
    static int Main(string[] args)
    {
        // وضع التركيز: البرنامج بيشغّل نفسه كمسؤول (UAC) عشان يعدّل ملف hosts ويقفل على طول
        if (args.Length > 0 && args[0] is "--focus-block" or "--focus-unblock")
            return LecturePlayer.Data.FocusBlocker.Apply(args[0] == "--focus-block", args.Skip(1));

        // فهرس إضافات VLC (plugins.dat): بدونه يفحص VLC 321 مكتبة (103 ميجا) في كل تشغيل.
        // يُبنى وقت تجهيز المثبّت (--vlc-cache)، و--vlc-probe يقيس زمن التهيئة (للفحص الآلي).
        if (args.Length > 0 && args[0] is "--vlc-cache" or "--vlc-probe") return VlcPluginCache.Run(args[0] == "--vlc-cache");

        Boot.Mark("main");
        ApplicationConfiguration.Initialize();
        Boot.Mark("app config");

        // فحص تشغيل آلي (GitHub Actions): يفتح الشباك فعلًا ويجرّب الشاشات الجديدة ويقفل.
        // أي Exception = كود خروج 1، فالإصدار مايتنشرش لو البرنامج بيقع وهو بيفتح.
        if (args.Contains("--layout-test")) return SmokeTest.RunLayout();
        if (args.Contains("--smoke-test")) return SmokeTest.Run();

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            LecturePlayer.Data.CrashReport.Record("unhandled", e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString()), fatal: true);
        Application.ThreadException += (_, e) =>
        {
            LecturePlayer.Data.CrashReport.Record("ui", e.Exception, fatal: false);
            MessageBox.Show("حدث خطأ غير متوقع، لكن بياناتك ومكتبتك سليمة ويمكنك المتابعة بشكل طبيعي.\n\n" + e.Exception.Message +
                            "\n\nسُجّل تقرير بالتفاصيل، وسيُعرض عليك في المرة القادمة التي تفتح فيها البرنامج لترسله.",
                "«مسار»", MessageBoxButtons.OK, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
        };

        // ملف قائمة (.lpl) أو فيديوهات اتفتحت بـ «فتح بواسطة»
        string? libraryFile = args.FirstOrDefault(a => File.Exists(a) &&
            string.Equals(Path.GetExtension(a), LecturePlayer.Data.Storage.LibraryExtension, StringComparison.OrdinalIgnoreCase));
        var mediaFiles = args.Where(a => File.Exists(a) && (LecturePlayer.Data.MediaFiles.IsMedia(a) || LecturePlayer.Data.BookFiles.IsDiagramFile(a)))
            .Select(Path.GetFullPath).ToList();

        // رجوع الدخول بتاع Moodle (مهارة تك…): المتصفح بيفتح moodlemobile://token=… → نبعته لـ «مسار» المفتوح ونقفل
        string? sso = args.FirstOrDefault(a => a.StartsWith(LecturePlayer.Data.Moodle.Scheme + "://", StringComparison.OrdinalIgnoreCase));

        Boot.Mark("arguments");
        var instance = new LecturePlayer.Data.SingleInstance();
        Boot.Mark("instance lock");
        if (sso != null)
        {
            if (!instance.IsFirst) LecturePlayer.Data.SingleInstance.Send(new[] { sso });
            else MessageBox.Show("افتح «مسار» أولًا وابدأ الاستيراد من «المكتبة ← الدورات ← دورة من منصة ← مهارة تك أو أي موقع Moodle»، ثم أكمل الدخول في المتصفح.",
                "«مسار»", MessageBoxButtons.OK, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
            return 0;
        }
        // البرنامج شغال أصلًا: ابعت الفيديوهات للشباك المفتوح بدل ما نفتح شباك تاني على نفس المكتبة
        if (!instance.IsFirst && mediaFiles.Count > 0 && LecturePlayer.Data.SingleInstance.Send(mediaFiles))
            return 0;
        // فتحته تاني من غير ملفات: النسخة المفتوحة تيجي قدام بدل نسخة تانية
        // (نسختين = اختصارات التسجيل محجوزة للأولى، والتحديث مايقدرش يستبدل ملفات البرنامج)
        if (!instance.IsFirst && mediaFiles.Count == 0 && libraryFile == null && LecturePlayer.Data.SingleInstance.Send(new[] { ActivateToken }))
            return 0;

        // ملف مكتبة والبرنامج يعمل: النسخة المفتوحة تفتحه، لا نسخة ثانية على المكتبة نفسها (C-02)
        if (!instance.IsFirst && libraryFile != null && LecturePlayer.Data.SingleInstance.Send(new[] { Path.GetFullPath(libraryFile) }))
            return 0;

        // نسخ مكررة من الأدوات بقيت من إصدارات قديمة (في الخلفية، لا تؤخر الفتح)
        if (instance.IsFirst) _ = Task.Run(LecturePlayer.Data.DiskCleanup.Run);

        MainForm form;
        LecturePlayer.UI.Splash.Host? splash = null;
        try
        {
            // تحميل مكتبة VLC الأصلية (libvlc) اللي جاية مع باكدج VideoLAN.LibVLC.Windows
            Boot.Mark("single instance");
            // شاشة البداية: تظهر الآن (قبل VLC وبناء النافذة ≈1.2 ث) فيعرف المستخدم أن الضغطة وصلت
            // على خيط خاص بها: تتحرك بنعومة والخيط الرئيسي يحمّل VLC ويبني النافذة
            try { splash = LecturePlayer.UI.Splash.Host.Start(LecturePlayer.Data.CrashReport.Version); }
            catch (Exception ex) { LecturePlayer.Data.Log.Error("splash", ex); splash?.Close(); splash = null; }
            Boot.Mark("splash");
            LibVLCSharp.Shared.Core.Initialize();
            Boot.Mark("vlc core");
            form = new MainForm(libraryFile, mediaFiles);
            Boot.Mark("window built");
        }
        catch (Exception ex)
        {
            splash?.Close();
            // البرنامج مقدرش يفتح خالص: بدل ما يختفي من غير ولا كلمة، نقول للمستخدم ونسيبله تقرير
            LecturePlayer.Data.CrashReport.Record("startup", ex, fatal: true);
            var answer = MessageBox.Show(
                "تعذّر فتح «مسار» بسبب عطل:\n\n" + ex.Message +
                "\n\nبياناتك ومكتباتك سليمة ولم يمسها شيء. غالبًا سيُصلح التحديث القادم هذا.\n\nهل تريد فتح مجلد السجل لإرسال التفاصيل؟",
                "«مسار»", MessageBoxButtons.YesNo, MessageBoxIcon.Error,
                MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
            if (answer == DialogResult.Yes)
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(LecturePlayer.Data.Log.LogDir) { UseShellExecute = true }); } catch { }
            return 1;
        }
        if (splash != null) form.Shown += (_, _) => splash.Close();
        form.Shown += (_, _) => instance.Listen(paths =>
        {
            try { form.BeginInvoke(() => form.ReceiveFromOtherInstance(paths, ActivateToken)); }
            catch { /* الشباك أُغلق: ما وصل يُعاد فتحه بعد الخروج */ form.QueueRelaunch(paths, ActivateToken); }
        });
        Application.Run(form);
        Boot.CloseMark("message loop ended");
        // ما فُتح بـ «فتح بواسطة» أو فُتح البرنامج نفسه أثناء الإغلاق: يُفتح في نسخة جديدة بعد أن تترك هذه القفل
        var again = form.TakeRelaunch();
        instance.Dispose();
        if (again != null && form.InstallerLaunched) LecturePlayer.Data.Log.Info("arrived while closing, not reopened: the update installer reopens the program");
        else if (again != null)
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath ?? Application.ExecutablePath) { UseShellExecute = false };
                foreach (string a in again) psi.ArgumentList.Add(a);
                System.Diagnostics.Process.Start(psi);
                LecturePlayer.Data.Log.Info($"reopened after close with {again.Count} item(s) that arrived while closing");
            }
            catch (Exception ex) { LecturePlayer.Data.Log.Error("reopen after close", ex); }
        }
        Boot.CloseReport();
        return 0;
    }
}
