using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// نافذة الأذان عند دخول الوقت (ملاحظة المستخدمين 6، التصميم المعتمد designs/adhan-popup):
/// اسم الصلاة ووقتها، والأذان الجاري وزر إيقافه، وركعات الفريضة والسنن الرواتب، والدعاء بعد الأذان،
/// و«صلّيتها» (تُسجَّل في متابعتك) و«أكمل الفيديو» و«ذكّرني بعد 10 دقائق». لا تظهر على شاشة الفصل ولا أثناء التسجيل.
/// </summary>
internal sealed partial class MainForm
{
    private AdhanForm? _adhanForm;
    private System.Windows.Forms.Timer? _adhanTick, _adhanSnooze;
    private (Prayer P, DateTime At)? _adhanFor;

    private static string PrayerKey(Prayer p) => p.ToString().ToLowerInvariant();

    /// <summary>للفحص: فحوص «عبادتي» القديمة تُطلق الأذان كثيرًا (بـ IbadaSoundForTest)، والنافذة تظهر فيها فقط حين يُطلب.</summary>
    internal bool AdhanPopupForTest;

    internal void ShowAdhanPopup(Prayer p, DateTime at, bool reminder = false)
    {
        if (IbadaSoundForTest != null && !AdhanPopupForTest) return;
        CloseAdhanPopup();
        _adhanFor = (p, at);
        var s = _settings.Ibada;
        var f = new AdhanForm(this);
        _adhanForm = f;
        bool prayed = IbadaLogNow()?.Status(IbadaToday(), p) is PrayerStatus.OnTime or PrayerStatus.Jamaah or PrayerStatus.Late;
        f.Render(new Dictionary<string, object?>
        {
            ["prayer"] = PrayerKey(p),
            ["time"] = IbadaView.Clock(at),
            ["city"] = s.Place?.Name ?? "",
            ["voice"] = _ibadaSound != null && !reminder ? AdhanVoices.Of(s.Sound)?.Label ?? (s.Sound == "file" ? "الأذان" : null) : null,
            ["playing"] = _ibadaSound != null && !reminder,
            ["pos"] = "0:00", ["len"] = "", ["pct"] = 0,
            ["paused"] = _ibadaPausedVideo,
            ["prayed"] = prayed,
        });
        f.Command += a => BeginInvoke(() => OnAdhanCommand(a));
        f.FormClosed += (_, _) => { if (_adhanForm == f) { _adhanForm = null; _adhanTick?.Stop(); } };
        // النافذة مخفية بجوار الساعة أو مصغّرة: تظهر النافذة وحدها فوق كل شيء (النافذة التابعة لا تظهر وصاحبتها مخفية)
        bool away = HiddenInTray || !Visible || WindowState == FormWindowState.Minimized;
        try { if (away) { f.TopMost = true; f.Show(); } else f.Show(this); } catch (Exception ex) { Log.Error("adhan popup", ex); return; }
        _adhanTick ??= new System.Windows.Forms.Timer { Interval = 500 };
        _adhanTick.Tick -= AdhanTick;
        _adhanTick.Tick += AdhanTick;
        _adhanTick.Start();
        Log.Info($"adhan popup: {p}{(reminder ? " (reminder)" : "")}");
    }

    private static string Mmss(long ms) => ms <= 0 ? "0:00" : $"{ms / 60000}:{ms / 1000 % 60:00}";

    private void AdhanTick(object? sender, EventArgs e)
    {
        if (_adhanForm is not { IsDisposed: false } f) { _adhanTick?.Stop(); return; }
        var mp = _ibadaSound;
        if (mp == null) { f.Render(new Dictionary<string, object?> { ["playing"] = false }); return; }
        long pos, len;
        try { pos = mp.Time; len = mp.Length; } catch { return; }
        bool playing;
        try { playing = mp.State is not (LibVLCSharp.Shared.VLCState.Ended or LibVLCSharp.Shared.VLCState.Stopped or LibVLCSharp.Shared.VLCState.Error); } catch { playing = false; }
        f.Render(new Dictionary<string, object?>
        {
            ["playing"] = playing,
            ["pos"] = Mmss(pos), ["len"] = Mmss(len),
            ["pct"] = len > 0 ? Math.Clamp((int)(pos * 100 / len), 0, 100) : 0,
            ["paused"] = _ibadaPausedVideo,
        });
    }

    private void OnAdhanCommand(string a)
    {
        if (_adhanFor is not { } cur) return;
        switch (a)
        {
            // إغلاق النافذة يوقف الأذان أيضًا (كان يغلقها ويبقى الصوت، والبرنامج مخفي بجوار الساعة)
            case "close": StopIbadaSound(); CloseAdhanPopup(); break;
            case "stop":
                StopIbadaSound();
                _adhanForm?.Render(new Dictionary<string, object?> { ["playing"] = false });
                break;
            case "prayed":
                IbadaMark(IbadaToday(), cur.P, PrayerStatus.OnTime);
                _adhanSnooze?.Stop();
                _adhanForm?.Render(new Dictionary<string, object?> { ["prayed"] = true });
                break;
            case "resume":
                ResumeAfterIbada();
                HideBanner("ibada");
                _adhanForm?.Render(new Dictionary<string, object?> { ["paused"] = false });
                break;
            case "snooze":
                StopIbadaSound();
                CloseAdhanPopup();
                _adhanSnooze ??= new System.Windows.Forms.Timer();
                _adhanSnooze.Stop();
                _adhanSnooze.Interval = AdhanSnoozeMsForTest ?? 10 * 60 * 1000;
                _adhanSnooze.Tick -= AdhanSnoozeTick;
                _adhanSnooze.Tick += AdhanSnoozeTick;
                _adhanSnooze.Start();
                ShowStatus($"سأذكّرك بصلاة {PrayerTimes.Names[(int)cur.P]} بعد 10 دقائق", 4);
                break;
        }
    }

    /// <summary>للفحص: مدة «ذكّرني» بدل 10 دقائق.</summary>
    internal int? AdhanSnoozeMsForTest;

    private void AdhanSnoozeTick(object? sender, EventArgs e)
    {
        _adhanSnooze?.Stop();
        if (_adhanFor is not { } cur || IbadaQuiet) return;
        if (IbadaLogNow()?.Status(IbadaToday(), cur.P) is PrayerStatus.OnTime or PrayerStatus.Jamaah or PrayerStatus.Late) return;   // صلّاها وسجّلها
        if (_settings.Ibada.Sound != "none" && IbadaSoundForTest == null && IbadaVolume() > 0)
            try { using var ms = new MemoryStream(ChimeWav(IbadaVolume() / 100.0)); using var sp = new System.Media.SoundPlayer(ms); sp.Play(); } catch { }
        ShowAdhanPopup(cur.P, cur.At, reminder: true);
    }

    internal void CloseAdhanPopup()
    {
        var f = _adhanForm;
        _adhanForm = null;
        _adhanTick?.Stop();
        if (f is { IsDisposed: false }) try { f.Close(); } catch { }
    }

    internal AdhanForm? AdhanFormForTest => _adhanForm;
}
