using System.Globalization;
using System.Text.Json;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// «أسعار الصرف» (الأدوات ← أسعار الصرف…): نافذة <see cref="CurrencyForm"/>، والأسعار من <see cref="ExchangeRates"/>.
/// تُحدَّث كل دقيقة والنافذة ظاهرة فقط، ولا يتصل البرنامج بمصدر الأسعار وهي مغلقة.
/// </summary>
internal sealed partial class MainForm
{
    private const int XrEveryMs = 60_000;
    private CurrencyForm? _xrForm;
    private ExchangeRates.Snapshot? _xrRates;
    /// <summary>أول أسعار من المصدر نفسه بعد فتح النافذة: أساس «منذ الفتح».</summary>
    private ExchangeRates.Snapshot? _xrOpen;
    private bool _xrBusy, _xrFailed, _xrFetched;
    private System.Windows.Forms.Timer? _xrTimer;
    internal CurrencyForm? CurrencyFormForTest => _xrForm;

    internal void ShowCurrency()
    {
        if (_xrForm is { IsDisposed: false } open)
        {
            if (open.WindowState == FormWindowState.Minimized) open.WindowState = FormWindowState.Normal;
            open.Activate();
            return;
        }
        var f = new CurrencyForm();
        f.PlaceOver(this);
        f.Command += m => { if (!f.IsDisposed) BeginInvoke(() => OnCurrencyCommand(m)); };
        // رجع إليها بعد تصغيرها والأسعار قديمة: تُحدَّث فورًا
        f.Activated += (_, _) => { if (_xrFetched && _xrRates is { } r && DateTime.UtcNow - r.AtUtc > TimeSpan.FromMilliseconds(XrEveryMs)) _ = RefreshCurrencyAsync(); };
        f.FormClosed += (_, _) =>
        {
            if (_xrForm == f) _xrForm = null;
            _xrTimer?.Stop();
        };
        _xrForm = f;
        _xrRates = ExchangeRates.Load();
        _xrOpen = null;
        _xrFailed = _xrFetched = false;
        f.Show(this);
        _xrTimer ??= NewCurrencyTimer();
        _xrTimer.Start();
        _ = RefreshCurrencyAsync();
    }

    private System.Windows.Forms.Timer NewCurrencyTimer()
    {
        var t = new System.Windows.Forms.Timer { Interval = XrEveryMs };
        t.Tick += (_, _) => { if (_xrForm is { IsDisposed: false, WindowState: not FormWindowState.Minimized }) _ = RefreshCurrencyAsync(); };
        return t;
    }

    internal async Task RefreshCurrencyAsync()
    {
        if (_xrBusy) return;
        _xrBusy = true;
        RenderCurrency();
        try
        {
            var s = await Task.Run(ExchangeRates.FetchAsync);
            _xrFetched = true;
            _xrFailed = s == null;
            if (s != null)
            {
                // تبدّل المصدر: الفرق بين مصدرين ليس حركة في السوق، فيبدأ «منذ الفتح» من جديد
                if (_xrOpen == null || _xrOpen.From != s.From) _xrOpen = s;
                _xrRates = s;
                ExchangeRates.Save(s);
            }
        }
        catch (Exception ex) { _xrFailed = true; Log.Error("exchange rates", ex); }
        finally { _xrBusy = false; }
        RenderCurrency();
    }

    private string XrBase => ExchangeRates.Known(_settings.CurrencyBase) ? _settings.CurrencyBase! : ExchangeRates.RegionCurrency();

    private void RenderCurrency()
    {
        if (_xrForm is not { IsDisposed: false } f) return;
        string home = XrBase;
        string to = ExchangeRates.Known(_settings.CurrencyTo) ? _settings.CurrencyTo! : home;
        string from = ExchangeRates.Known(_settings.CurrencyFrom) && _settings.CurrencyFrom != to ? _settings.CurrencyFrom! : to == "USD" ? "EUR" : "USD";
        var r = _xrRates;
        bool fresh = r != null && _xrFetched && !_xrFailed;
        string state = r == null ? (_xrFailed ? "off" : "wait") : !fresh ? "saved" : r.From == ExchangeRates.Source.Live ? "live" : "daily";
        var local = (r?.AtUtc ?? DateTime.UtcNow).ToLocalTime();
        string at = local.ToString(local.Date == DateTime.Today ? "h:mm:ss" : "yyyy/MM/dd h:mm", CultureInfo.InvariantCulture) + (local.Hour < 12 ? " ص" : " م");
        string status = state switch
        {
            "live" => $"<b>مباشر</b> · آخر تحديث <bdi class=\"num\">{at}</bdi>",
            "daily" => "<b>سعر اليوم</b>" + (DateTime.TryParse(r!.Day, CultureInfo.InvariantCulture, out var day) ? $" · <bdi class=\"num\">{day.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture)}</bdi>" : ""),
            "saved" => (_xrFailed ? "<b>لا يوجد اتصال</b> · " : "جارٍ التحديث… · ") + $"أسعار محفوظة من <bdi class=\"num\">{at}</bdi>",
            "off" => "<b>لا يوجد اتصال</b>",
            _ => "جارٍ الاتصال…",
        };
        f.Render(new
        {
            state,
            busy = _xrBusy,
            status,
            sub = state == "daily" ? "المصدر اللحظي لا يرد الآن، فهذه أسعار تتغيّر مرة في اليوم" : "تتحدّث وحدها كل دقيقة والصفحة مفتوحة",
            warn = state == "live" && ExchangeRates.MarketClosed(DateTime.UtcNow) ? "سوق العملات العالمي مغلق في عطلة نهاية الأسبوع، فالأسعار تكاد لا تتحرك حتى يفتح." : "",
            @base = home,
            from,
            to,
            amount = _settings.CurrencyAmount,
            pins = _settings.CurrencyPins.Where(ExchangeRates.Known).Distinct().ToArray(),
            list = ExchangeRates.All.Select(c => new { c = c.Code, n = c.Name, k = c.Keys, o = c.Official }),
            rates = r?.Rates,
            open = fresh ? _xrOpen?.Rates : null,
        });
    }

    private void OnCurrencyCommand(JsonElement m)
    {
        string S(string k) => m.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        switch (S("a"))
        {
            case "ready": RenderCurrency(); break;
            case "refresh": _ = RefreshCurrencyAsync(); break;
            case "close": _xrForm?.Close(); break;
            case "set":
                if (ExchangeRates.Known(S("base"))) _settings.CurrencyBase = S("base");
                if (ExchangeRates.Known(S("from"))) _settings.CurrencyFrom = S("from");
                if (ExchangeRates.Known(S("to"))) _settings.CurrencyTo = S("to");
                if (double.TryParse(S("amount"), NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && double.IsFinite(n) && n >= 0) _settings.CurrencyAmount = S("amount");
                if (m.TryGetProperty("pins", out var pins) && pins.ValueKind == JsonValueKind.Array)
                    _settings.CurrencyPins = pins.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).Where(ExchangeRates.Known).Distinct().ToList();
                SaveSettings();
                break;
        }
    }
}
