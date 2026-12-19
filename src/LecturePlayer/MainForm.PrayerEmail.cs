using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// تنبيه الصلاة على بريد الحساب المسجَّل (Data/PrayerEmailReminders.cs): يُفعَّل من «إعدادات المواقيت»،
/// ويُجدَّد في الخلفية (كل 20 ث يُنظر هل يلزم، ولا يُرفع إلا عند الحاجة). Google هو من يرسل البريد.
/// </summary>
internal sealed partial class MainForm
{
    private bool _prayerEmailRunning;
    private long _prayerEmailRetryAt;
    internal static HttpClient PrayerEmailHttp = new() { Timeout = TimeSpan.FromMinutes(2) };
    internal int PrayerEmailPushesForTest { get; private set; }

    private bool PrayerEmailReady => Account is { SharedDevice: false, Device: false } a && (a.CalendarScope || a.CalendarSync);

    private void PrayerEmailTick()
    {
        var s = _settings.Ibada;
        if (!s.EmailReminder || _prayerEmailRunning || !PrayerEmailReady || Environment.TickCount64 < _prayerEmailRetryAt) return;
        if (!PrayerEmailReminders.Due(s, IbadaToday())) return;
        _ = PushPrayerEmailAsync(user: false);
    }

    /// <summary>يرفع مواعيد الأيام القادمة. user = بطلب المستخدم (تُعرض النتيجة).</summary>
    internal async Task<bool> PushPrayerEmailAsync(bool user)
    {
        if (_prayerEmailRunning) return false;
        _prayerEmailRunning = true;
        try
        {
            int n = await new PrayerEmailReminders(PrayerEmailHttp, AccessTokenAsync).PushAsync(_settings.Ibada, IbadaToday(), CancellationToken.None);
            PrayerEmailPushesForTest++;
            SaveSettings();
            Log.Info($"prayer email: pushed {n} prayers");
            if (user) ShowStatus($"تنبيه الصلاة على البريد مفعّل ✓ يصلك على {Account?.Email} قبل كل صلاة", 8);
            return true;
        }
        catch (GoogleAuth.AuthException) { _prayerEmailRetryAt = Environment.TickCount64 + 30 * 60_000; return false; }
        catch (Exception ex)
        {
            Log.Error("prayer email", ex);
            _prayerEmailRetryAt = Environment.TickCount64 + 15 * 60_000;   // الإنترنت مثلًا: يُعاد بعد ربع ساعة
            if (user) ShowBanner("تعذّر تفعيل تنبيه الصلاة على البريد الآن: " + ex.Message + " سيُعاد تلقائيًا.", BannerKind.Warning, seconds: 15, key: "prayer-email");
            return false;
        }
        finally { _prayerEmailRunning = false; }
    }

    /// <summary>من «إعدادات المواقيت»: التفعيل يطلب صلاحية التقويم (مرة) ثم يرفع؛ والإيقاف يحذف تقويم المواقيت من Google.</summary>
    private async Task ApplyPrayerEmailAsync(bool want)
    {
        var s = _settings.Ibada;
        if (want)
        {
            if (s.Place == null) { Dialogs.Info(this, "اختر مدينتك أولًا من «عبادتي ← المواقيت»، ثم فعّل التنبيه على البريد."); s.EmailReminder = false; SaveSettings(); return; }
            if (!await EnsureCalendarConsentAsync("تنبيه الصلاة على البريد")) { s.EmailReminder = false; SaveSettings(); return; }
            s.EmailReminder = true;
            SaveSettings();
            await PushPrayerEmailAsync(user: true);
            return;
        }
        s.EmailReminder = false;
        SaveSettings();
        if (s.EmailCalendarId == null || !PrayerEmailReady) return;
        try
        {
            await new PrayerEmailReminders(PrayerEmailHttp, AccessTokenAsync).RemoveAsync(s, CancellationToken.None);
            SaveSettings();
            ShowStatus("أُوقف تنبيه الصلاة على البريد، وحُذف تقويم «مواقيت الصلاة — مسار» من Google", 8);
        }
        catch (Exception ex) { Log.Error("prayer email off", ex); ShowStatus("أُوقف التنبيه، وتعذّر حذف تقويم المواقيت من Google الآن: احذفه من تقويم Google إن أردت", 10); }
    }
}
