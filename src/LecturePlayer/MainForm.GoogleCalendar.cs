using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// المزامنة التلقائية بين «خطتي» وتقويم Google (تقويم مستقل اسمه «خطتي — مسار»).
/// تُفعَّل من الجهاز الشخصي الذي دخل من المتصفح: الدخول بالكود من الهاتف (QR) لا يسمح Google فيه بصلاحية التقويم،
/// فالجهاز المشترك يأخذ المواعيد من ملف المكتبة كعادته. تعمل مع كل مزامنة للحساب (كل دقيقتين، وبعد التعديل بعشرين ثانية).
/// </summary>
internal sealed partial class MainForm
{
    private bool _gcalRunning;
    internal static HttpClient CalendarHttp = new() { Timeout = TimeSpan.FromMinutes(2) };
    internal GoogleCalendarSync.Report? LastCalendarReport { get; private set; }

    internal bool GoogleCalendarOn => Account is { CalendarSync: true, SharedDevice: false } && HasLibrary;

    /// <summary>تعديل في التقويم: مزامنة قريبة مع Google (إن كانت مفعّلة).</summary>
    private void ScheduleGoogleCalendarSync()
    {
        if (GoogleCalendarOn) ScheduleSync(TimeSpan.FromSeconds(20));
    }

    /// <summary>«مزامنة مع تقويم Google»: يطلب صلاحية التقويم لحساب «مسار» نفسه ثم يزامن.</summary>
    internal async Task<bool> EnableGoogleCalendarAsync()
    {
        if (!HasLibrary && Account != null && !Account.SharedDevice && !Account.Device) { Dialogs.Info(this, "افتح مكتبتك أولًا: مواعيد «خطتي» محفوظة فيها."); return false; }
        if (!await EnsureCalendarConsentAsync("المزامنة مع تقويم Google")) return false;
        if (!HasLibrary) { Dialogs.Info(this, "افتح مكتبتك أولًا: مواعيد «خطتي» محفوظة فيها."); return false; }
        Account!.CalendarSync = true;
        SaveSettings();
        Log.Info("google calendar sync enabled");
        await SyncGoogleCalendarAsync(user: true);
        return true;
    }

    /// <summary>
    /// صلاحية التقويم (calendar.app.created) لحساب «مسار» نفسه: تُطلب مرة من المتصفح، ويحملها رمز الجهاز بعدها
    /// مع Drive. what = ما يحتاجها (للرسائل). تُستعمل لمزامنة «خطتي» ولتنبيه الصلاة على البريد.
    /// </summary>
    internal async Task<bool> EnsureCalendarConsentAsync(string what)
    {
        if (Account is not { } a)
        {
            if (!Dialogs.Confirm(this, what + " يحتاج الدخول بحساب Google في «مسار» أولًا. هل تريد الدخول الآن؟", "تقويم Google")) return false;
            if (!await SignInAsync(device: false, sharedChoice: false) || Account is null) return false;
            a = Account;
        }
        if (a.SharedDevice || a.Device)
        {
            Dialogs.Info(this, "هذا الجهاز دخل بالكود من الهاتف (QR)، وGoogle لا يسمح في هذا النوع من الدخول بصلاحية التقويم.\n\n" +
                               "فعّل «" + what + "» من جهازك الشخصي الذي دخلت منه بالمتصفح.");
            return false;
        }
        if (a.CalendarScope || a.CalendarSync) return true;
        if (!GoogleAuth.DesktopConfigured) { Dialogs.Error(this, "تسجيل الدخول بـ Google غير مُعدّ في هذه النسخة من البرنامج."); return false; }

        GoogleAuth.SignIn r;
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        ShowBanner("وافق في صفحة Google التي فُتحت على «إدارة التقاويم التي ينشئها مسار»، ثم عد إلى «مسار».", BannerKind.Info, "إلغاء", () => cts.Cancel(), seconds: 0, key: "gcal-consent");
        try
        {
            r = await GoogleAuth.SignInDesktopAsync(url => { if (OpenBrowserForTest != null) OpenBrowserForTest(url); else OpenInBrowser(url); }, cts.Token,
                GoogleCalendarSync.Scope, a.Email);
        }
        catch (OperationCanceledException) { ShowStatus("أُلغي: " + what); return false; }
        catch (Exception ex) { Log.Error("gcal consent", ex); Dialogs.Error(this, ex is GoogleAuth.AuthException ? ex.Message : "تعذّر:\n" + ex.Message); return false; }
        finally { HideBanner("gcal-consent"); }

        if (r.Subject != a.Subject)
        {
            Dialogs.Error(this, $"وافقت بحساب «{r.Email}»، و«مسار» مسجَّل بحساب «{a.Email}». وافق بالحساب نفسه.");
            return false;
        }
        if (!r.Scope.Contains(GoogleCalendarSync.Scope, StringComparison.Ordinal))
        {
            Dialogs.Error(this, "لم تُمنح صلاحية التقويم في صفحة Google. أعد المحاولة وضع علامة على صلاحية التقويم.");
            return false;
        }
        // الرمز الجديد يحمل صلاحيات Drive والتقويم معًا
        a.RefreshToken = r.RefreshToken;
        _accessToken = r.AccessToken; _accessExpiresUtc = r.ExpiresUtc;
        a.CalendarScope = true;
        SaveSettings();
        Log.Info("google calendar scope granted for: " + what);
        return true;
    }

    internal void DisableGoogleCalendar()
    {
        if (Account is not { CalendarSync: true } a) return;
        a.CalendarSync = false;
        SaveSettings();
        ShowStatus("أُوقفت المزامنة مع تقويم Google على هذا الجهاز. تقويم «خطتي — مسار» في Google باقٍ كما هو.", 6);
    }

    /// <summary>مزامنة «خطتي» مع تقويم Google الآن (بعد مزامنة الحساب). user = بطلب المستخدم (تُعرض النتيجة).</summary>
    internal async Task SyncGoogleCalendarAsync(bool user)
    {
        if (!GoogleCalendarOn || _gcalRunning) return;
        _gcalRunning = true;
        try
        {
            var lib = _library;
            var sync = new GoogleCalendarSync(CalendarHttp, AccessTokenAsync);
            var report = await sync.SyncAsync(lib, CancellationToken.None);
            if (!ReferenceEquals(lib, _library)) return;   // تبدّلت المكتبة أثناء المزامنة: ما تغيّر في القديمة يُحفظ معها لاحقًا
            LastCalendarReport = report;
            foreach (string key in report.RemovedKeys) _deletedKeys.Add(key);
            if (Account != null) Account.CalendarSyncedUtc = DateTime.UtcNow;
            MarkDirty();
            if (report.Pulled + report.DeletedLocal > 0)
            {
                _calView?.Call("refetch");
                if (_welcome.Visible) RefreshHomeTop();
            }
            Log.Info("google calendar sync: " + report);
            if (report.Errors.Count > 0) Log.Info("google calendar errors: " + string.Join(" | ", report.Errors.Take(5)));
            if (user)
                ShowStatus(report.Errors.Count > 0 ? $"تقويم Google: {report.Errors.Count} خطأ (في السجل)"
                    : report.Changes == 0 ? "تقويم Google متزامن ✓" : $"تقويم Google: رُفع {report.Pushed}، ونزل {report.Pulled}، وحُذف {report.DeletedRemote + report.DeletedLocal} ✓", 8);
        }
        catch (GoogleCalendarSync.CalendarException ex) when (ex.Status == System.Net.HttpStatusCode.Forbidden)
        {
            Log.Info("google calendar: " + ex.Message);
            ShowBanner("المزامنة مع تقويم Google: " + ex.Message, BannerKind.Warning, "فعّلها من جديد", () => _ = EnableGoogleCalendarAsync(), seconds: 0, key: "gcal-error");
        }
        catch (GoogleAuth.AuthException) { /* انتهى الدخول: شريط الحساب يقول ذلك */ }
        catch (Exception ex)
        {
            Log.Error("google calendar sync", ex);
            if (user) ShowStatus("تعذّرت المزامنة مع تقويم Google: " + ex.Message, 8);
        }
        finally { _gcalRunning = false; }
    }
}
