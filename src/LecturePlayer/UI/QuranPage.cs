using System.Diagnostics;
using System.Net;
using System.Text;
using LecturePlayer.Data;
using Microsoft.Web.WebView2.WinForms;

namespace LecturePlayer.UI;

/// <summary>
/// صفحة «المصحف»: صفحة من مصحف المدينة (604) بخط Amiri Quran داخل WebView2، مع اختيار السورة والتنقل بين الصفحات.
/// البقاء على الصفحة <see cref="ReadSeconds"/> ثانية ثم الانتقال للتالية يُحسب صفحة مقروءة في الورد، ويُحفظ مكانك.
/// </summary>
internal sealed class QuranPage : Panel
{
    public sealed record Host(Func<Quran?> Quran, Func<IbadaLog?> Log, Action Save, string Device, Func<DateOnly> Today, Func<int> ReadSeconds);

    private readonly Host _h;
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(27, 27, 29) };
    private readonly SelectBox _sura = new();
    private readonly NumberBox _pageBox = new() { Minimum = 1, Maximum = 604, Value = 1 };
    private readonly PillButton _prev = new("‹ السابقة"), _next = new("التالية ›"), _site = new("اقرأها على surahquran.com");
    private readonly Label _foot = new(), _empty = new();
    private int _page = 1;
    private DateTime _openedUtc = DateTime.UtcNow;
    private bool _ready, _settingUi;
    private static string? _fontCss;

    internal int PageForTest => _page;
    internal string HtmlForTest { get; private set; } = "";
    /// <summary>للفحص: الوقت الحالي.</summary>
    internal static Func<DateTime>? NowForTest;
    private static DateTime Now => NowForTest?.Invoke() ?? DateTime.UtcNow;
    internal int ReadSeconds => _h.ReadSeconds();

    public QuranPage(Host h)
    {
        _h = h;
        BackColor = Theme.Window;
        RightToLeft = RightToLeft.Yes;
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, BackColor = Theme.Window, Padding = new Padding(0, 4, 0, 0) };
        FormKit.Style(_sura); _sura.Size = new Size(170, 32);
        FormKit.Style(_pageBox); _pageBox.Size = new Size(90, 32);
        bar.Controls.Add(_sura); bar.Controls.Add(_pageBox); bar.Controls.Add(_next); bar.Controls.Add(_prev);
        _foot.Dock = DockStyle.Bottom; _foot.Height = 40; _foot.ForeColor = Theme.Muted; _foot.Font = new Font("Segoe UI", 8.5f); _foot.TextAlign = ContentAlignment.MiddleRight;
        _foot.Text = Quran.Attribution;
        var footBar = new Panel { Dock = DockStyle.Bottom, Height = 40, BackColor = Theme.Window };
        _site.Dock = DockStyle.Left;
        footBar.Controls.Add(_foot); footBar.Controls.Add(_site);
        _empty.Dock = DockStyle.Fill; _empty.ForeColor = Theme.Muted; _empty.TextAlign = ContentAlignment.MiddleCenter; _empty.Visible = false;
        _empty.Text = "لم يُضمَّن نص المصحف في هذا الإصدار.";
        Controls.Add(_web); Controls.Add(_empty); Controls.Add(footBar); Controls.Add(bar);

        _prev.Click += (_, _) => Go(_page - 1);
        _next.Click += (_, _) => Go(_page + 1);
        _pageBox.ValueChanged += (_, _) => { if (!_settingUi) Go((int)_pageBox.Value); };
        _sura.SelectedIndexChanged += (_, _) => { if (!_settingUi && _h.Quran() is { } q && _sura.SelectedIndex >= 0) Go(q.PageOf(_sura.SelectedIndex + 1, 1)); };
        _site.Click += (_, _) => { if (CurrentSura() is int s) try { Process.Start(new ProcessStartInfo(Quran.SurahQuranUrl(s)) { UseShellExecute = true }); } catch { } };
        _foot.Cursor = Cursors.Hand;
        _foot.Click += (_, _) => { try { Process.Start(new ProcessStartInfo(Quran.TanzilUrl) { UseShellExecute = true }); } catch { } };
    }

    /// <summary>عند ظهور الصفحة: يجهّز القارئ ويفتح على آخر صفحة وصلت إليها.</summary>
    public async void OnShown()
    {
        var q = _h.Quran();
        _empty.Visible = q == null;
        _web.Visible = q != null;
        if (q == null) return;
        if (_sura.Items.Count == 0)
            foreach (var s in q.Suras) _sura.Items.Add($"{s.Index}. {s.Name}");
        _pageBox.Maximum = q.PageCount;
        int start = Math.Clamp(_h.Log()?.QuranPage is int p and > 0 ? p : 1, 1, q.PageCount);
        Show(start, count: false);
        if (_ready) return;
        try { await UdemyWeb.InitAsync(_web); _ready = true; }
        catch (Exception ex) { Data.Log.Error("quran webview", ex); _empty.Text = "يحتاج المصحف مكوّن WebView2 من Microsoft."; _empty.Visible = true; _web.Visible = false; return; }
        try { _web.NavigateToString(HtmlForTest); } catch (Exception ex) { Data.Log.Error("quran show", ex); }
    }

    private int? CurrentSura() => _h.Quran()?.Page(_page).FirstOrDefault()?.Sura;

    /// <summary>الانتقال إلى صفحة. إن كانت التالية وبقيت على الحالية وقتًا كافيًا تُحسب الحالية مقروءة.</summary>
    internal void Go(int page)
    {
        var q = _h.Quran();
        if (q == null) return;
        page = Math.Clamp(page, 1, q.PageCount);
        if (page == _page) return;
        bool read = page == _page + 1 && (Now - _openedUtc).TotalSeconds >= _h.ReadSeconds();
        if (read && _h.Log() is { } log)
        {
            log.AddPages(_h.Today(), _h.Device, 1);
            log.SetQuranPage(page, DateTime.UtcNow);
            _h.Save();
        }
        else if (_h.Log() is { } l2) { l2.SetQuranPage(page, DateTime.UtcNow); _h.Save(); }
        Show(page, count: true);
    }

    private void Show(int page, bool count)
    {
        var q = _h.Quran()!;
        _page = page;
        _openedUtc = Now;
        _settingUi = true;
        _pageBox.Value = page;
        var ayahs = q.Page(page);
        if (ayahs.Count > 0) _sura.SelectedIndex = ayahs[0].Sura - 1;
        _settingUi = false;
        _prev.Enabled = page > 1;
        _next.Enabled = page < q.PageCount;
        HtmlForTest = BuildHtml(q, ayahs, page);
        if (_ready) try { _web.NavigateToString(HtmlForTest); } catch (Exception ex) { Data.Log.Error("quran show", ex); }
    }

    /// <summary>الصفحة: عنوان السورة عند بدايتها، والآيات كما في النص مع رقم كل آية بعدها.</summary>
    internal static string BuildHtml(Quran q, IReadOnlyList<Quran.Ayah> ayahs, int page)
    {
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html lang=\"ar\" dir=\"rtl\"><head><meta charset=\"utf-8\"><style>")
          .Append(FontCss())
          .Append("body{background:#1b1b1d;color:#e6e6e6;margin:0;padding:18px 26px;font-family:'AmiriQuranMasar','Amiri Quran','Traditional Arabic',serif;font-size:27px;line-height:2.15;text-align:justify}")
          .Append(".sura{margin:14px 0 6px;text-align:center;font-size:22px;color:#c9b47a;border-top:1px solid #444;border-bottom:1px solid #444;padding:2px 0}")
          .Append(".n{color:#c9b47a;font-size:.8em}.pg{text-align:center;color:#888;font-size:14px;font-family:'Segoe UI',sans-serif;margin-top:10px}")
          .Append("</style></head><body>");
        foreach (var a in ayahs)
        {
            if (a.Aya == 1) sb.Append("<div class=\"sura\">سورة ").Append(WebUtility.HtmlEncode(q.SuraName(a.Sura))).Append("</div>");
            sb.Append("<span class=\"a\">").Append(WebUtility.HtmlEncode(a.Text)).Append("</span> <span class=\"n\">﴿")
              .Append(ArabicDigits(a.Aya)).Append("﴾</span> ");
        }
        sb.Append("<div class=\"pg\">").Append(page).Append("</div></body></html>");
        return sb.ToString();
    }

    internal static string ArabicDigits(int n) => new(n.ToString(System.Globalization.CultureInfo.InvariantCulture).Select(c => (char)('٠' + (c - '0'))).ToArray());

    /// <summary>خط Amiri Quran المضمّن (رخصة OFL) مدمجًا في الصفحة.</summary>
    private static string FontCss()
    {
        if (_fontCss != null) return _fontCss;
        using var s = typeof(QuranPage).Assembly.GetManifestResourceStream("AmiriQuran.ttf");
        if (s == null) return _fontCss = "";
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return _fontCss = "@font-face{font-family:'AmiriQuranMasar';src:url(data:font/ttf;base64," + Convert.ToBase64String(ms.ToArray()) + ") format('truetype')}";
    }
}
