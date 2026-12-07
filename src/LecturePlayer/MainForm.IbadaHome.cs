using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// بطاقة «عبادتي» في ملخّص الرئيسية: الصلاة القادمة وكم بقي عليها، وصلوات اليوم بعلاماتها، وأذكار الصباح والمساء.
/// الضغط في أي مكان منها يفتح شاشة «عبادتي».
/// </summary>
internal sealed partial class MainForm
{
    private readonly Panel _homeIbada = new();
    private readonly Label _homeIbadaTitle = new(), _homeIbadaLine = new();
    internal string HomeIbadaTextForTest => _homeIbadaTitle.Text + " | " + _homeIbadaLine.Text;

    /// <summary>منذ 4.3.137: «عبادتي» بطاقة من ثلاث بطاقات ملخّص أعلى الرئيسية (MainForm.HomeLayout.cs)، لا شريط كبير.</summary>
    private void BuildHomeIbada() { }

    private void RefreshHomeIbada()
    {
        var s = _settings.Ibada;
        if (s.Place == null)
        {
            _homeIbadaTitle.Text = "🌙  عبادتي";
            _homeIbadaLine.Text = "مواقيت الصلاة، والأذكار، والمصحف، ومتابعة عباداتك — اختر مدينتك لتبدأ";
            return;
        }
        var now = TimeZoneInfo.ConvertTimeFromUtc(IbadaUtcNow(), s.Place.Zone());
        var date = DateOnly.FromDateTime(now);
        if (IbadaView.NextPrayer(s, now) is { } n)
            _homeIbadaTitle.Text = $"🌙  الصلاة القادمة: {PrayerTimes.Names[(int)n.Prayer]}{(n.Tomorrow ? " (غدًا)" : "")} {IbadaView.Clock(n.At)} — بعد {IbadaView.Span(n.At - now)}";
        var parts = new List<string>();
        if (IbadaLogNow() is { } log)
            foreach (var p in IbadaLog.FivePrayers)
            {
                var st = log.Status(date, p);
                parts.Add(PrayerTimes.Names[(int)p] + " " + (st is PrayerStatus.OnTime or PrayerStatus.Jamaah or PrayerStatus.Late ? "✓" : st == PrayerStatus.Missed ? "✗" : "—"));
            }
        string adhkar = AdhkarBook.Current.Categories.Count == 0 ? ""
            : $"أذكار الصباح {(AdhkarDone(date, AdhkarBook.Morning) ? "✓" : "—")}   أذكار المساء {(AdhkarDone(date, AdhkarBook.Evening) ? "✓" : "—")}";
        _homeIbadaLine.Text = string.Join("   ·   ", new[] { string.Join("  ", parts), adhkar }.Where(x => x.Length > 0));
    }
}
