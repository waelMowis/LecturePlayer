using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// «عبادتي» — المتابعة: سجل واحد (عبادتي.ibada) في مجلد حسابك فيُزامَن مع كل أجهزتك ويُدمج عند التعديل على جهازين،
/// وبلا حساب على هذا الجهاز فقط (ويُدمج في سجل الحساب عند الدخول). على الجهاز المشترك لا متابعة.
/// </summary>
internal sealed partial class MainForm
{
    private IbadaLog? _ibadaLog;
    private string? _ibadaLogPath;
    private DateTime _ibadaLogStamp;
    private IbadaTrackPage? _trackPage;

    /// <summary>سجل هذا الجهاز بلا حساب.</summary>
    internal static string LocalIbadaLogPath => Path.Combine(Storage.AppDataDir, IbadaLog.FileName);

    /// <summary>مكان السجل: مجلد الحساب (شخصي)، أو الجهاز بلا حساب، ولا شيء على الجهاز المشترك.</summary>
    internal string? IbadaLogPath => Account switch
    {
        { SharedDevice: true } => null,
        { } a => Path.Combine(AccountRootFor(a), IbadaLog.FileName),
        null => LocalIbadaLogPath,
    };

    /// <summary>السجل الحالي (يُقرأ من جديد إن تغيّر ملفه، مثلًا بعد مزامنة).</summary>
    internal IbadaLog? IbadaLogNow()
    {
        string? path = IbadaLogPath;
        if (path == null) { _ibadaLog = null; _ibadaLogPath = null; return null; }
        DateTime stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
        if (_ibadaLog != null && _ibadaLogPath == path && stamp == _ibadaLogStamp) return _ibadaLog;
        IbadaLog log;
        try { log = IbadaLog.Load(path); }
        catch (Exception ex)
        {
            // ملف تالف: يُحفظ جانبًا ولا يُكتب فوقه
            Log.Error("ibada log unreadable", ex);
            try { File.Copy(path, path + ".unreadable-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), overwrite: false); } catch { }
            log = new IbadaLog();
        }
        // سجل الجهاز قبل الدخول بالحساب يُدمج في سجل الحساب (لا يُحذف)
        if (Account != null && path != LocalIbadaLogPath && File.Exists(LocalIbadaLogPath))
        {
            try
            {
                var local = IbadaLog.Load(LocalIbadaLogPath);
                string before = IbadaLog.Serialize(log);
                log.Merge(local);
                if (IbadaLog.Serialize(log) != before) { log.Save(path); stamp = File.GetLastWriteTimeUtc(path); }
            }
            catch (Exception ex) { Log.Error("ibada local merge", ex); }
        }
        _ibadaLog = log; _ibadaLogPath = path; _ibadaLogStamp = stamp;
        return log;
    }

    internal void SaveIbadaLog()
    {
        if (_ibadaLog == null || _ibadaLogPath == null || _ibadaLogPath != IbadaLogPath) return;
        try
        {
            // المزامنة تدمج في الملف نفسه من خيط آخر: لا يكتب الاثنان معًا فيضيع تعديل أحدهما
            lock (Storage.LibraryWriteLock) _ibadaLog.Save(_ibadaLogPath);
            _ibadaLogStamp = File.GetLastWriteTimeUtc(_ibadaLogPath);
            if (Account != null) ScheduleSync(TimeSpan.FromSeconds(20));
        }
        catch (Exception ex) { Log.Error("ibada log save", ex); ShowStatus("تعذّر حفظ سجل «عبادتي»: " + ex.Message, 8); }
    }

    partial void AddIbadaTrackingPages(IbadaView f)
    {
        var page = new IbadaTrackPage(new IbadaTrackPage.Host(
            IbadaLogNow, IbadaToday,
            d => _settings.Ibada.For(d),
            () => _settings.Ibada.Place is { } p ? TimeZoneInfo.ConvertTimeFromUtc(IbadaUtcNow(), p.Zone()) : IbadaUtcNow().ToLocalTime(),
            SaveIbadaLog, Storage.DeviceName,
            () => Account == null ? "السجل على هذا الجهاز فقط. ادخل بحساب Google ليتزامن مع أجهزتك." : "السجل في حسابك، ويتزامن مع كل أجهزتك ✓",
            () => AskIbadaNumber(this)));
        DpiFit.Scaled(page, DeviceDpi);   // مقاساتها كلها بوحدات 100%
        _trackPage = page;
        AddIbadaQuranPage(f);   // ترتيب الأقسام: المواقيت، الأذكار، المسبحة، المصحف، متابعتي
        f.AddPage("track", "✅", "متابعتي", page, page.ShowToday);
    }

    /// <summary>المصحف (المرحلة الأخيرة).</summary>
    partial void AddIbadaQuranPage(IbadaView f);

    internal IbadaTrackPage? TrackPageForTest => _trackPage;
    /// <summary>للفحص: الرقم بدل نافذة السؤال.</summary>
    internal static Func<int?>? SmokeIbadaNumber;

    private int? AskIbadaNumber(IWin32Window owner)
    {
        if (SmokeIbadaNumber != null) return SmokeIbadaNumber();
        using var kit = new FormKit("أدخل العدد", 380);
        var n = kit.Row("العدد", new NumberBox { Minimum = 0, Maximum = 100_000, Value = 1 });
        kit.Buttons("موافق");
        return kit.Show(owner) == DialogResult.OK ? (int)n.Value : null;
    }

    partial void IbadaRecordAdhkar(string categoryId)
    {
        if (IbadaLogNow() is not { } log) return;
        log.AdhkarDone(IbadaToday(), categoryId, DateTime.UtcNow);
        SaveIbadaLog();
        _trackPage?.RefreshAll();
    }

    /// <summary>بعد المزامنة: ما نزل من جهاز آخر يظهر في الصفحة.</summary>
    private void IbadaAfterSync()
    {
        if (_trackPage is { IsDisposed: false }) _trackPage.RefreshAll();
        TasbihAfterSync();
        // مكان قراءة أحدث من جهاز آخر: يُفتح عليه إن كان المصحف ظاهرًا ولم تبدأ القراءة بعد
        try { if (_quranPage is { IsDisposed: false } q) q.AfterSync(); } catch (Exception ex) { Log.Error("quran after sync", ex); }
    }
}
