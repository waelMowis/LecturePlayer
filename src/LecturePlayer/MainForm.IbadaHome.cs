using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// بطاقة «عبادتي» أعلى الرئيسية: الصلاة القادمة وكم بقي عليها، وصلوات اليوم بعلاماتها، وأذكار الصباح والمساء.
/// الضغط في أي مكان منها يفتح شاشة «عبادتي».
/// </summary>
internal sealed partial class MainForm
{
    private readonly Panel _homeIbada = new();
    private readonly Label _homeIbadaTitle = new(), _homeIbadaLine = new();
    internal string HomeIbadaTextForTest => _homeIbadaTitle.Text + " | " + _homeIbadaLine.Text;

    private void BuildHomeIbada()
    {
        _homeIbada.Dock = DockStyle.Top;
        _homeIbada.Height = LogicalToDeviceUnits(84);
        _homeIbada.BackColor = Theme.Back;
        _homeIbada.Padding = new Padding(LogicalToDeviceUnits(16), LogicalToDeviceUnits(8), LogicalToDeviceUnits(16), LogicalToDeviceUnits(8));
        _homeIbada.Cursor = Cursors.Hand;
        _homeIbada.RightToLeft = RightToLeft.Yes;
        _homeIbadaTitle.Dock = DockStyle.Top;
        _homeIbadaTitle.Height = LogicalToDeviceUnits(34);
        _homeIbadaTitle.Font = new Font("Segoe UI", 14f, FontStyle.Bold);
        _homeIbadaTitle.ForeColor = Color.White;
        _homeIbadaTitle.TextAlign = ContentAlignment.MiddleRight;
        _homeIbadaLine.Dock = DockStyle.Fill;
        _homeIbadaLine.Font = new Font("Segoe UI", 11f);
        _homeIbadaLine.ForeColor = Theme.Text;
        _homeIbadaLine.TextAlign = ContentAlignment.MiddleRight;
        var open = new PillButton("افتح عبادتي", PillStyle.Primary) { Dock = DockStyle.Left };
        var host = new Panel { Dock = DockStyle.Left, Width = LogicalToDeviceUnits(150), BackColor = Theme.Back, Padding = new Padding(0, LogicalToDeviceUnits(16), 0, LogicalToDeviceUnits(16)) };
        host.Controls.Add(open);
        _homeIbada.Controls.Add(_homeIbadaLine);
        _homeIbada.Controls.Add(_homeIbadaTitle);
        _homeIbada.Controls.Add(host);
        foreach (Control c in new Control[] { _homeIbada, _homeIbadaTitle, _homeIbadaLine, open })
            c.Click += (_, _) => ShowIbada();
        _homeIbada.Paint += (_, e) =>
        {
            using var b = new SolidBrush(Theme.Success);
            e.Graphics.FillRectangle(b, _homeIbada.Width - LogicalToDeviceUnits(4), 0, LogicalToDeviceUnits(4), _homeIbada.Height);
        };
        var gap = new Panel { Dock = DockStyle.Top, Height = LogicalToDeviceUnits(12), BackColor = Theme.Panel };
        _welcome.Controls.Add(gap);
        _welcome.Controls.Add(_homeIbada);
    }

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
                parts.Add(PrayerTimes.Names[(int)p] + " " + (st is PrayerStatus.OnTime or PrayerStatus.Jamaah or PrayerStatus.Late ? "—" : st == PrayerStatus.Missed ? "✗" : "—"));
            }
        string adhkar = AdhkarBook.Current.Categories.Count == 0 ? ""
            : $"أذكار الصباح {(AdhkarDone(date, AdhkarBook.Morning) ? "✓" : "—")}   أذكار المساء {(AdhkarDone(date, AdhkarBook.Evening) ? "✓" : "—")}";
        _homeIbadaLine.Text = string.Join("   ·   ", new[] { string.Join("  ", parts), adhkar }.Where(x => x.Length > 0));
    }
}
