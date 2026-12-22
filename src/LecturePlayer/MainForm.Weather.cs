using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// درجة الحرارة لمدينة المواقيت: في أعلى الشريط (بجوار الجرس) وفي الرئيسية تحت الساعة.
/// تُجلب كل 30 دقيقة من Open-Meteo في الخلفية، وآخر قراءة تُحفظ فتظهر فورًا عند الفتح. بلا مدينة: لا تظهر.
/// </summary>
internal sealed partial class MainForm
{
    private WeatherBarItem? _weatherItem;
    private Task? _weatherTask;
    internal WeatherBarItem? WeatherItemForTest => _weatherItem;
    internal Task? WeatherTaskForTest => _weatherTask;

    /// <summary>القراءة الصالحة للعرض الآن (للمدينة الحالية، وعمرها أقل من 3 ساعات)، أو null.</summary>
    internal WeatherNow? WeatherShown => _settings.ShowWeather && Weather.Usable(_settings.Weather, _settings.Ibada.Place, DateTime.UtcNow) ? _settings.Weather : null;

    /// <summary>يُعرض في الشريط إن وُجدت قراءة صالحة (FitMenuDividers يخفيه إن ضاق الشريط).</summary>
    private bool WeatherWanted => WeatherShown != null;

    private void BuildWeatherItem()
    {
        _weatherItem = new WeatherBarItem { Alignment = ToolStripItemAlignment.Right, Margin = new Padding(2, 0, 4, 0), Available = false };
        _weatherItem.Click += (_, _) => { if (_homeWebMode || _welcome.Visible) WeatherTick(force: true); else GoHome(); };
        _menu.Items.Add(_weatherItem);
        ApplyWeather();
    }

    /// <summary>من مؤقت «عبادتي» (كل 20 ثانية): يجلب إن مرّ نصف ساعة أو تغيّرت المدينة.</summary>
    private void WeatherTick(bool force = false)
    {
        var place = _settings.Ibada.Place;
        if (!_settings.ShowWeather || place == null || _weatherTask is { IsCompleted: false }) { if (_weatherItem is { Available: true } && WeatherShown == null) ApplyWeather(); return; }
        if (!force && !Weather.Due(_settings.Weather, place, DateTime.UtcNow)) return;
        if (!force && _weatherRetryAt > Environment.TickCount64) return;
        var p = place;
        _weatherTask = Task.Run(async () =>
        {
            var w = await Weather.FetchAsync(p, DateTime.UtcNow).ConfigureAwait(false);
            try { BeginInvoke(() => OnWeather(w)); } catch (InvalidOperationException) { }
        });
    }

    private long _weatherRetryAt;
    private string? _weatherSig;

    private void OnWeather(WeatherNow? w)
    {
        if (w == null) { _weatherRetryAt = Environment.TickCount64 + 5 * 60_000; ApplyWeather(); return; }   // بلا إنترنت: محاولة بعد 5 دقائق، وتبقى آخر قراءة صالحة
        if (_settings.Ibada.Place is not { } p || w.PlaceKey != Weather.KeyOf(p)) return;   // تغيّرت المدينة أثناء الجلب
        _settings.Weather = w;
        SaveSettings();
        Log.Info($"weather: {w.Short} {w.Text}");
        ApplyWeather();
    }

    /// <summary>يحدّث زر الشريط والرئيسية من آخر قراءة.</summary>
    private void ApplyWeather()
    {
        var w = WeatherShown;
        if (_weatherItem != null)
        {
            string sig = w == null ? "" : w.Short + w.Symbol;
            if (w != null)
            {
                _weatherItem.Symbol = w.Symbol;
                _weatherItem.Sunny = w.Icon == "sun";
                _weatherItem.Temp = w.Short;
                var place = _settings.Ibada.Place;
                _weatherItem.ToolTipText = $"{place?.Name}: {w.Short} {w.Text}" +
                    (w.Max is { } hi && w.Min is { } lo ? $"\nالعظمى {WeatherNow.Deg(hi)} · الصغرى {WeatherNow.Deg(lo)}" : "") +
                    $"\nآخر تحديث {IbadaView.Clock(w.AtUtc.ToLocalTime())}";
            }
            if (_weatherSig != sig) { _weatherSig = sig; FitMenuDividers(); _menu.PerformLayout(); _weatherItem.Invalidate(); }
            if (w == null && _weatherItem.Available) { _weatherItem.Available = false; _menu.PerformLayout(); }
        }
        if (_homeWebMode && _welcome.Visible) RenderWebHome();
    }

    /// <summary>للرئيسية: {t, c, icon, hi, lo, city} أو null.</summary>
    private Dictionary<string, object?>? BuildHomeWeather()
    {
        var w = WeatherShown;
        if (w == null) return null;
        return new()
        {
            ["t"] = w.Short, ["c"] = w.Text, ["icon"] = w.Icon,
            ["hi"] = w.Max is { } hi ? WeatherNow.Deg(hi) : null, ["lo"] = w.Min is { } lo ? WeatherNow.Deg(lo) : null,
            ["city"] = _settings.Ibada.Place?.Name ?? "",
        };
    }
}

/// <summary>زر الطقس في الشريط العلوي: رمز الحالة ثم «24°».</summary>
internal sealed class WeatherBarItem : ToolStripItem
{
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] public string Symbol { get; set; } = "☀";
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] public string Temp { get; set; } = "";
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] public bool Sunny { get; set; }
    internal static readonly Color SunColor = Color.FromArgb(232, 170, 40);

    private static Font SymFont(float size) => new("Segoe UI Symbol", size);

    public override Size GetPreferredSize(Size constrainingSize)
    {
        int h = Owner?.Height ?? 28;
        using var sf = SymFont(11f);
        int sw = TextRenderer.MeasureText(Symbol, sf, Size.Empty, TextFormatFlags.NoPadding).Width;
        int tw = TextRenderer.MeasureText(Temp, Font, Size.Empty, TextFormatFlags.NoPadding).Width;
        return new Size(sw + tw + 16, h - 4);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var r = new Rectangle(Point.Empty, Size);
        if (Selected || Pressed)
            using (var bg = new SolidBrush(Theme.PanelLight)) g.FillRectangle(bg, r);
        using var sf = SymFont(11f);
        const TextFormatFlags f = TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.Left;
        int sw = TextRenderer.MeasureText(Symbol, sf, Size.Empty, TextFormatFlags.NoPadding).Width;
        // الرمز يسارًا ثم الدرجة («☀ 24°» كما تُقرأ في الشريط من اليمين لليسار: الدرجة أقرب إلى بقية الأزرار)
        TextRenderer.DrawText(g, Symbol, sf, new Rectangle(6, 0, sw + 2, r.Height), Sunny ? SunColor : Theme.Muted, f);
        TextRenderer.DrawText(g, Temp, Font, new Rectangle(6 + sw + 4, 0, r.Width - sw - 10, r.Height), Theme.Text, f);
    }
}
