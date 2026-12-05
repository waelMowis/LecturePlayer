using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>«عبادتي» — الأذكار: صفحة القارئ والعدّاد، والتذكير بأذكار الصباح بعد الفجر وأذكار المساء بعد العصر.</summary>
internal sealed partial class MainForm
{
    private AdhkarPage? _adhkarPage;
    /// <summary>الأقسام التي أُتمّت اليوم على هذا الجهاز («التاريخ|القسم»).</summary>
    private readonly HashSet<string> _adhkarDoneToday = new();
    private readonly Dictionary<string, (DateOnly Day, AdhkarProgress P)> _adhkarProgress = new();

    partial void AddIbadaPages(IbadaForm f)
    {
        var page = new AdhkarPage(() => AdhkarBook.Current, IbadaToday, _adhkarProgress);
        page.Completed += OnAdhkarCompleted;
        _adhkarPage = page;
        f.AddPage("adhkar", "الأذكار", page, () => page.OnShown(IbadaIsMorning()));
        f.FormClosed += (_, _) => _adhkarPage = null;
        AddIbadaTrackingPages(f);
    }

    /// <summary>صفحات المرحلة التالية (المتابعة والمصحف).</summary>
    partial void AddIbadaTrackingPages(IbadaForm f);

    internal AdhkarPage? AdhkarPageForTest => _adhkarPage;

    /// <summary>اليوم في مدينة المواقيت (أو على الجهاز إن لم تُختر مدينة).</summary>
    private DateOnly IbadaToday()
    {
        var p = _settings.Ibada.Place;
        var now = p == null ? IbadaUtcNow().ToLocalTime() : TimeZoneInfo.ConvertTimeFromUtc(IbadaUtcNow(), p.Zone());
        return DateOnly.FromDateTime(now);
    }

    /// <summary>قبل الظهر = أذكار الصباح، وبعده = أذكار المساء.</summary>
    private bool IbadaIsMorning()
    {
        var s = _settings.Ibada;
        if (s.Place == null) return IbadaUtcNow().ToLocalTime().Hour < 12;
        var now = TimeZoneInfo.ConvertTimeFromUtc(IbadaUtcNow(), s.Place.Zone());
        return now < s.For(DateOnly.FromDateTime(now))!.Dhuhr;
    }

    internal void ShowAdhkar(string categoryId)
    {
        ShowIbada("adhkar");
        _adhkarPage?.Open(categoryId);
    }

    private void OnAdhkarCompleted(string categoryId)
    {
        _adhkarDoneToday.Add($"{IbadaToday():yyyy-MM-dd}|{categoryId}");
        Log.Info("adhkar completed: " + categoryId);
        IbadaRecordAdhkar(categoryId);
    }

    /// <summary>المتابعة (المرحلة التالية) تسجّل الإتمام.</summary>
    partial void IbadaRecordAdhkar(string categoryId);

    private bool AdhkarDone(DateOnly day, string categoryId) => _adhkarDoneToday.Contains($"{day:yyyy-MM-dd}|{categoryId}") || IbadaAdhkarDoneElsewhere(day, categoryId);

    /// <summary>أُتمّ على جهاز آخر (من سجل المتابعة المتزامن).</summary>
    private bool IbadaAdhkarDoneElsewhere(DateOnly day, string categoryId) => IbadaLogHasAdhkar?.Invoke(day, categoryId) == true;
    private Func<DateOnly, string, bool>? IbadaLogHasAdhkar;

    /// <summary>من فحص التذكير: أذكار الصباح بعد الفجر (حتى الشروق)، والمساء بعد العصر (حتى المغرب).</summary>
    private void IbadaAdhkarCheck(IbadaSettings s, PrayerTimes.Day day, DateTime now)
    {
        if (!s.RemindAdhkar || AdhkarBook.Current.Categories.Count == 0) return;
        void One(string cat, DateTime from, DateTime until, string title)
        {
            if (now < from || now >= until || AdhkarDone(day.Date, cat)) return;
            if (!_ibadaFired.Add($"{day.Date:yyyy-MM-dd}|adhkar|{cat}")) return;
            ShowBanner($"حان وقت {title}", BannerKind.Info, "اقرأها", () => ShowAdhkar(cat), seconds: 120, key: "ibada");
        }
        One(AdhkarBook.Morning, day.Fajr.AddMinutes(s.AdhkarAfter), day.Sunrise, "أذكار الصباح");
        One(AdhkarBook.Evening, day.Asr.AddMinutes(s.AdhkarAfter), day.Maghrib, "أذكار المساء");
    }
}
