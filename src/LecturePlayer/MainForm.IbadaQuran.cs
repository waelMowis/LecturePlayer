using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>«عبادتي» — المصحف: صفحة القارئ، والورد يُحسب من الصفحات المقروءة، ومكانك يُحفظ في سجل المتابعة (فيتزامن).</summary>
internal sealed partial class MainForm
{
    private QuranPage? _quranPage;
    internal QuranPage? QuranPageForTest => _quranPage;

    partial void AddIbadaQuranPage(IbadaForm f)
    {
        var page = new QuranPage(new QuranPage.Host(
            () => Quran.Current, IbadaLogNow, SaveIbadaLog, Storage.DeviceName, IbadaToday,
            () => Math.Clamp(_settings.ReadSeconds, 2, 120)));
        _quranPage = page;
        f.AddPage("quran", "المصحف", page, page.OnShown);
        f.FormClosed += (_, _) => _quranPage = null;
    }
}
