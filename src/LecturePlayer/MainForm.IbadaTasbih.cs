using System.Text.Json;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// «عبادتي» — المسبحة: مكان العدّ يبقى على الجهاز، ومجموع اليوم يُكتب في سجل المتابعة (فيتزامن وتُجمع أعداد الأجهزة).
/// على الجهاز المشترك يعمل العدّ ولا يُحفظ منه شيء.
/// </summary>
internal sealed partial class MainForm
{
    private TasbihPage? _tasbihPage;
    internal TasbihPage? TasbihPageForTest => _tasbihPage;

    /// <summary>ما لم يُكتب في السجل بعد (يُكتب كل بضع ثوانٍ لا مع كل ضغطة).</summary>
    private readonly Dictionary<(DateOnly Day, string Id), int> _tasbihPending = new();
    /// <summary>السجل الذي يخصه المعلّق؛ تغيّر الحساب يُسقط المعلّق فلا يُكتب في سجل غيره.</summary>
    private string? _tasbihPendingLog;
    private DateOnly _tasbihDay;
    private System.Windows.Forms.Timer? _tasbihTimer;
    /// <summary>الجهاز المشترك: الحال في الذاكرة فقط.</summary>
    private TasbihState? _tasbihShared;

    private TasbihState TasbihNow => IbadaLogPath != null ? _settings.Ibada.Tasbih : _tasbihShared ??= new TasbihState();

    private void AddIbadaTasbihPage(IbadaView f)
    {
        var page = new TasbihPage();
        page.Command += OnTasbihCommand;
        page.Reloading += RenderTasbih;
        _tasbihPage = page;
        f.AddPage("tasbih", "📿", "المسبحة", page, () => { RenderTasbih(); page.OnShown(); });
    }

    private void RenderTasbih()
    {
        if (_tasbihPage is not { IsDisposed: false } page) return;
        var book = TasbihBook.Current;
        var s = TasbihNow;
        _tasbihDay = IbadaToday();
        page.Render(new
        {
            groups = book.Groups.Select(g => new
            {
                title = g.Title,
                items = g.Items.Select(i => new
                {
                    id = i.Id, title = i.Title, text = i.Text, count = i.Count, fromHadith = i.FromHadith, reference = i.Reference,
                    virtue = i.Virtue, virtueReference = i.VirtueReference,
                    steps = i.Steps?.Select(x => new { text = x.Text, count = x.Count }),
                }),
            }),
            sel = book[s.Selected]?.Id ?? book.Items.FirstOrDefault()?.Id ?? "",
            targets = s.Targets,
            state = s.Counts.ToDictionary(c => c.Key, c => new { n = c.Value.N, step = c.Value.Step, r = c.Value.Rounds }),
            today = TasbihToday(),
            sound = s.Sound,
        });
    }

    /// <summary>أعداد اليوم لكل ذكر: المكتوب في السجل (من كل الأجهزة) مع ما لم يُكتب بعد.</summary>
    private Dictionary<string, int> TasbihToday()
    {
        DropForeignTasbih();
        var day = IbadaToday();
        var log = IbadaLogNow();
        return TasbihBook.Current.Items.ToDictionary(i => i.Id, i => Math.Max(0, (log?.Tasbih(day, i.Id) ?? 0) + _tasbihPending.GetValueOrDefault((day, i.Id))));
    }

    private void DropForeignTasbih()
    {
        if (_tasbihPendingLog == IbadaLogPath) return;
        _tasbihPending.Clear();
        _tasbihPendingLog = IbadaLogPath;
    }

    private void OnTasbihCommand(JsonElement m)
    {
        var s = TasbihNow;
        string a = m.GetProperty("a").GetString() ?? "";
        if (a == "sound") { s.Sound = m.GetProperty("v").GetBoolean(); QueueTasbihSave(); return; }
        string id = m.GetProperty("id").GetString() ?? "";
        if (TasbihBook.Current[id] == null) return;
        switch (a)
        {
            case "pick": s.Selected = id; break;
            case "target": s.Targets[id] = Math.Clamp(m.GetProperty("v").GetInt32(), 0, 100_000); break;
            case "count":
                s.Selected = id;
                s.Counts[id] = new TasbihCount { N = m.GetProperty("n").GetInt32(), Step = m.GetProperty("step").GetInt32(), Rounds = m.GetProperty("r").GetInt32() };
                int d = Math.Sign(m.GetProperty("d").GetInt32());
                if (d != 0)
                {
                    DropForeignTasbih();
                    var day = IbadaToday();
                    _tasbihPending[(day, id)] = _tasbihPending.GetValueOrDefault((day, id)) + d;
                    // جاء يوم جديد والصفحة مفتوحة: أعداد اليوم تبدأ من جديد
                    if (day != _tasbihDay) { _tasbihDay = day; _tasbihPage?.RenderToday(TasbihToday()); }
                }
                break;
        }
        QueueTasbihSave();
    }

    /// <summary>الحفظ مرة كل 6 ثوانٍ أثناء التسبيح (لا يتأخر باستمرار الضغط)، وعند مغادرة «عبادتي» أو إغلاق البرنامج.</summary>
    private void QueueTasbihSave()
    {
        if (IbadaLogPath == null) return;
        if (_tasbihTimer == null)
        {
            _tasbihTimer = new System.Windows.Forms.Timer { Interval = 6000 };
            _tasbihTimer.Tick += (_, _) => FlushTasbih();
        }
        _tasbihTimer.Start();   // لا يعيد العدّ إن كان يعمل
    }

    internal void FlushTasbih()
    {
        if (_tasbihTimer is not { Enabled: true }) return;
        _tasbihTimer.Stop();
        DropForeignTasbih();
        if (_tasbihPending.Values.Any(n => n != 0) && IbadaLogNow() is { } log)
        {
            foreach (var ((day, id), n) in _tasbihPending)
                if (n != 0) log.AddTasbih(day, id, Storage.DeviceName, n);
            _tasbihPending.Clear();
            SaveIbadaLog();
            if (_trackPage is { IsDisposed: false }) _trackPage.RefreshAll();
        }
        SaveSettings();
    }

    /// <summary>بعد المزامنة: ما سُبّح به على جهاز آخر يدخل في عدد اليوم.</summary>
    private void TasbihAfterSync()
    {
        if (_tasbihPage is { IsDisposed: false, PageReady: true } page) page.RenderToday(TasbihToday());
    }
}
