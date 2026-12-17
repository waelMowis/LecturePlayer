using System.Diagnostics;
using System.Net;
using System.Text;
using LecturePlayer.Data;
using Microsoft.Web.WebView2.WinForms;

namespace LecturePlayer.UI;

/// <summary>
/// صفحة «المصحف» بخط Amiri Quran داخل WebView2:
/// - عرضان: صفحة صفحة (مصحف المدينة، 604)، أو السورة كاملة بفواصل الصفحات.
/// - تمرير تلقائي إلى أعلى بسرعة تُضبط وتُحفظ، ويقف عند لمس الصفحة أو العجلة أو لوحة المفاتيح.
/// - «وقفت هنا»: الضغط على آية يضع عليها علامة تُحفظ في سجل المتابعة فتتزامن، وتُفتح عليها على أي جهاز.
/// - الورد: البقاء على الصفحة مدة القراءة ثم الانتقال إلى التالية (أو بلوغها بالتمرير في عرض السورة) يُحسب صفحة.
/// </summary>
internal sealed partial class QuranPage : Panel
{
    public sealed record Host(Func<Quran?> Quran, Func<IbadaLog?> Log, Action Save, string Device, Func<DateOnly> Today, Func<int> ReadSeconds, Func<IbadaSettings> Settings, Action SaveSettings,
        IQuranAudio? Audio = null);

    private readonly Host _h;
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(27, 27, 29) };
    private readonly Label _empty = new();
    private int _page = 1, _suraShown = 1;
    private DateTime _openedUtc = DateTime.UtcNow;
    private bool _ready, _scrolling;
    /// <summary>
    /// وقت آخر مكان قراءة عرضته هذه الصفحة أو حفظته (QuranPageUpdatedUtc). عند الرجوع إلى المصحف لا يُعاد رسمه
    /// إلا إن جاء مكان أحدث من جهاز آخر، فيبقى القارئ على السطر الذي تركه بالضبط.
    /// </summary>
    private DateTime _posStamp = DateTime.MinValue;
    /// <summary>القارئ تحرّك بنفسه بعد آخر رسم (فلا يُنقل إلى مكان وصل بالمزامنة وهو يقرأ).</summary>
    private bool _movedSinceRender;
    private static string? _fontCss;

    internal int PageForTest => _page;
    internal int SuraForTest => _suraShown;
    internal string ModeForTest => _h.Settings().QuranMode;
    internal bool ScrollingForTest => _scrolling;
    internal bool ReadyForTest => _ready;
    internal string HtmlForTest { get; private set; } = "";
    internal WebView2 WebForTest => _web;
    /// <summary>للفحص: الوقت الحالي.</summary>
    internal static Func<DateTime>? NowForTest;
    private static DateTime Now => NowForTest?.Invoke() ?? DateTime.UtcNow;
    internal int ReadSeconds => _h.ReadSeconds();
    /// <summary>للفحص: عدد مرات رسم الصفحة (الرجوع إلى المصحف لا يعيد الرسم إلا لمكان أحدث).</summary>
    internal int RenderCountForTest { get; private set; }
    /// <summary>للفحص: كأن البرنامج فُتح من جديد (لا صفحة مرسومة).</summary>
    internal void ForgetRenderForTest() { HtmlForTest = ""; _posStamp = DateTime.MinValue; }

    public QuranPage(Host h)
    {
        _h = h;
        BackColor = Theme.Window;
        RightToLeft = RightToLeft.Yes;
        // الشريط العلوي واللوحة الجانبية للمصحف المعلم داخل الصفحة نفسها (HTML): من اليمين، ويتلوّن مع الفاتح/الغامق
        _empty.Dock = DockStyle.Fill; _empty.ForeColor = Theme.Muted; _empty.TextAlign = ContentAlignment.MiddleCenter; _empty.Visible = false;
        _empty.Text = "لم يُضمَّن نص المصحف في هذا الإصدار.";
        BuildMuallimBar();
        Controls.Add(_web); Controls.Add(_empty);
        ApplyTheme();
    }

    private bool SuraMode => _h.Settings().QuranMode == "sura";

    /// <summary>
    /// عند ظهور الصفحة: يفتح على آخر مكان قرأت فيه (على هذا الجهاز أو غيره، الأحدث يكسب)، بالآية التي كانت أعلى الشاشة.
    /// ولو المصحف معروض من قبل ومكانه هو الأحدث، يبقى كما هو بلا إعادة رسم.
    /// </summary>
    public async void OnShown()
    {
        ApplyTheme();
        var q = _h.Quran();
        _empty.Visible = q == null;
        _web.Visible = q != null;
        if (q == null) return;
        var log = _h.Log();
        bool rendered = HtmlForTest.Length > 0;
        if (!rendered || (log != null && log.QuranPageUpdatedUtc > _posStamp)) OpenAtSaved(q, log);
        if (_ready) return;
        try
        {
            await UdemyWeb.InitAsync(_web);
            _web.CoreWebView2.WebMessageReceived += (_, e) => { try { HandleMessage(e.TryGetWebMessageAsString()); } catch (Exception ex) { Data.Log.Error("quran message", ex); } };
            _ready = true;
        }
        catch (Exception ex) { Data.Log.Error("quran webview", ex); _empty.Text = "يحتاج المصحف مكوّن WebView2 من Microsoft."; _empty.Visible = true; _web.Visible = false; return; }
        Navigate();
    }

    /// <summary>مكان القراءة المحفوظ: (الصفحة، الآية الظاهرة أعلى الشاشة أو null).</summary>
    internal static (int Page, (int Sura, int Aya)? Ayah) SavedPosition(Quran q, IbadaLog? log)
    {
        if (log == null) return (1, null);
        // سجلّ قديم فيه علامة أحدث من الصفحة (قبل أن تُحفظ الصفحة مع العلامة): العلامة
        if (log.MarkSura > 0 && log.MarkUpdatedUtc > log.QuranPageUpdatedUtc && Valid(q, log.MarkSura, log.MarkAya))
            return (q.PageOf(log.MarkSura, log.MarkAya), (log.MarkSura, log.MarkAya));
        int page = Math.Clamp(log.QuranPage > 0 ? log.QuranPage : 1, 1, Math.Max(1, q.PageCount));
        // الآية مع صفحتها فقط: سجلّ دمجه إصدار قديم قد يحمل صفحة جديدة وآية قديمة
        if (Valid(q, log.ReadSura, log.ReadAya) && q.PageOf(log.ReadSura, log.ReadAya) == page) return (page, (log.ReadSura, log.ReadAya));
        return (page, null);
    }

    private static bool Valid(Quran q, int sura, int aya) => sura >= 1 && sura <= q.Suras.Count && aya >= 1 && aya <= q.Suras[sura - 1].Ayas;

    /// <summary>يرسم المصحف على المكان المحفوظ (والعلامة مميَّزة إن كانت فيه).</summary>
    private void OpenAtSaved(Quran q, IbadaLog? log)
    {
        var (page, at) = SavedPosition(q, log);
        var first = q.Page(page).FirstOrDefault();
        var (s, a) = at ?? (first is { } f ? (f.Sura, f.Aya) : (1, 1));
        bool isMark = log != null && log.MarkSura == s && log.MarkAya == a;
        Render(SuraMode ? s : 0, page, s, a, top: !isMark);
        _posStamp = log?.QuranPageUpdatedUtc ?? DateTime.MinValue;
    }

    /// <summary>بعد المزامنة: لو وصل مكان أحدث من جهاز آخر والمصحف ظاهر ولم يتحرك القارئ منذ فتحه، يُفتح عليه.</summary>
    internal void AfterSync()
    {
        if (!Visible) return;
        MigrateMark();
        RefreshMarks();   // علامات أُضيفت أو حُذفت على جهاز آخر
        if (_movedSinceRender || _mOn) return;
        var q = _h.Quran();
        if (q != null && _h.Log() is { } log && log.QuranPageUpdatedUtc > _posStamp) OpenAtSaved(q, log);
    }

    // =====================================================================
    //  التنقل
    // =====================================================================

    /// <summary>عرض الصفحات: الانتقال إلى صفحة. التالية بعد مدة القراءة تُحسب صفحة مقروءة.</summary>
    internal void Go(int page)
    {
        var q = _h.Quran();
        if (q == null) return;
        page = Math.Clamp(page, 1, q.PageCount);
        if (page == _page && !SuraMode) return;
        CountAndRemember(page, q.Page(page).FirstOrDefault());
        Render(0, page, null, null);
    }

    /// <summary>رقم صفحة من الخانة: في عرض السورة تُفتح سورتها عند الصفحة.</summary>
    private void GoPage(int page)
    {
        var q = _h.Quran();
        if (q == null) return;
        page = Math.Clamp(page, 1, q.PageCount);
        if (!SuraMode) { Go(page); return; }
        var first = q.Page(page).FirstOrDefault();
        if (first == null) return;
        CountAndRemember(page, first);
        Render(first.Sura, page, first.Sura, first.Aya, top: true);
    }

    internal void GoSura(int sura)
    {
        var q = _h.Quran();
        if (q == null) return;
        sura = Math.Clamp(sura, 1, q.Suras.Count);
        int page = q.PageOf(sura, 1);
        if (SuraMode) { CountAndRemember(page, new Quran.Ayah(sura, 1, "")); Render(sura, page, null, null); }
        else Go(page);
    }

    /// <summary>يفتح على آية (علامة «وقفت هنا»): صفحتها، أو سورتها كاملة، ويمرّر إليها.</summary>
    internal void ShowAt(int sura, int aya, bool count)
    {
        var q = _h.Quran();
        if (q == null) return;
        int page = q.PageOf(sura, aya);
        if (count) CountAndRemember(page, new Quran.Ayah(sura, aya, ""));
        Render(SuraMode ? sura : 0, page, sura, aya);
    }

    /// <summary>الذهاب إلى علامة «وقفت هنا»: يصير هو مكان القراءة.</summary>
    private void GoToMark()
    {
        if (_h.Log() is not { MarkSura: > 0 } log || _h.Quran() is not { } q) return;
        int s = log.MarkSura, a = log.MarkAya;
        Remember(q.PageOf(s, a), s, a);
        ShowAt(s, a, count: false);
    }

    /// <summary>الصفحة التالية بعد مدة القراءة تُحسب في ورد اليوم، ومكان القراءة يُحفظ (بالآية إن عُرفت).</summary>
    private void CountAndRemember(int page, Quran.Ayah? at = null)
    {
        bool read = page == _page + 1 && (Now - _openedUtc).TotalSeconds >= _h.ReadSeconds();
        if (_h.Log() is { } log)
        {
            if (read) log.AddPages(_h.Today(), _h.Device, 1);
            log.SetQuranPage(page, DateTime.UtcNow, at?.Sura ?? 0, at?.Aya ?? 0, _h.Device);
            _h.Save();
            _posStamp = log.QuranPageUpdatedUtc;
        }
        _page = page;
        _openedUtc = Now;
    }

    /// <summary>يحفظ مكان القراءة وحده (بلا حساب ورد).</summary>
    private void Remember(int page, int sura, int aya)
    {
        if (_h.Log() is not { } log) return;
        if (log.QuranPage == page && log.ReadSura == sura && log.ReadAya == aya) return;
        log.SetQuranPage(page, DateTime.UtcNow, sura, aya, _h.Device);
        _h.Save();
        _posStamp = log.QuranPageUpdatedUtc;
    }

    // =====================================================================
    //  العرض
    // =====================================================================

    /// <param name="sura">0 = عرض الصفحة؛ وإلا السورة كاملة.</param>
    /// <param name="top">الآية الهدف أعلى الشاشة (رجوع إلى مكان القراءة) بدل وسطها (علامة).</param>
    private void Render(int sura, int page, int? markSura, int? markAya, bool top = false)
    {
        var q = _h.Quran()!;
        _page = page;
        _openedUtc = Now;
        _movedSinceRender = false;
        RenderCountForTest++;
        var ayahs = sura > 0 ? SuraAyahs(q, sura) : q.Page(page).ToList();
        _suraShown = sura > 0 ? sura : ayahs.FirstOrDefault()?.Sura ?? 1;
        var log = _h.Log();
        _shown = ayahs.Select(x => (x.Sura, x.Aya)).ToHashSet();
        if (!MuallimActive) ResetMuallimRange(ayahs);
        string? playId = PlayingAyah is { } pl && _shown.Contains(pl) ? $"a{pl.Sura}_{pl.Aya}" : null;
        MigrateMark();
        HtmlForTest = BuildHtml(q, ayahs, sura > 0 ? null : page, 0, 0,
            markSura is int s && markAya is int a ? $"a{s}_{a}" : playId, sura > 0 ? q : null, Light, playId, _mOn ? PlayerJson() : null, BarJson(),
            top: top && markSura != null, marks: MarkedAyahs(), theme: ReaderKey, marksPanel: _bmOn ? MarksJson() : null);
        if (_scrolling) SetScrolling(false);
        Navigate();
    }

    /// <summary>آيات السورة كاملة بالترتيب (من صفحاتها).</summary>
    internal static List<Quran.Ayah> SuraAyahs(Quran q, int sura)
    {
        var list = new List<Quran.Ayah>();
        int from = q.PageOf(sura, 1), to = q.PageOf(sura, q.Suras[sura - 1].Ayas);
        for (int p = from; p <= to; p++) list.AddRange(q.Page(p).Where(a => a.Sura == sura));
        return list;
    }

    private void Navigate()
    {
        if (!_ready) return;
        try { _web.NavigateToString(HtmlForTest); } catch (Exception ex) { Data.Log.Error("quran show", ex); }
    }

    private void SetMode(string mode)
    {
        if (_h.Settings().QuranMode == mode) return;
        _h.Settings().QuranMode = mode;
        _h.SaveSettings();
        var q = _h.Quran();
        if (q == null) return;
        // يبقى على الآية نفسها: مكان القراءة المحفوظ إن كان في هذه الصفحة، وإلا أول الصفحة
        var (page, at) = SavedPosition(q, _h.Log());
        var first = q.Page(_page).FirstOrDefault();
        var (s, a) = page == _page && at is { } p ? p : first is { } f ? (f.Sura, f.Aya) : (1, 1);
        if (mode == "sura") Render(s, _page, s, a, top: true);
        else Render(0, _page, s, a, top: true);
    }

    internal void SetModeForTest(string mode) => SetMode(mode);

    private void SetSpeed(int v)
    {
        _h.Settings().QuranScrollSpeed = Math.Clamp(v, 4, 120);
        _h.SaveSettings();
        UpdateBars();
        if (_scrolling) Exec($"masarScroll({_h.Settings().QuranScrollSpeed})");
    }

    internal void SetScrolling(bool on)
    {
        _scrolling = on;
        UpdateBars();
        Exec(on ? $"masarScroll({_h.Settings().QuranScrollSpeed})" : "masarStop()");
    }

    private void Exec(string js)
    {
        if (!_ready) return;
        try { _ = _web.CoreWebView2.ExecuteScriptAsync(js); } catch (Exception ex) { Data.Log.Error("quran script", ex); }
    }

    /// <summary>يعيد رسم الشريط العلوي في الصفحة المعروضة (وفي نسخة الفحص منها).</summary>
    private void UpdateBars()
    {
        string json = BarJson();
        Exec($"masarBar({json})");
        HtmlForTest = ReplaceMarked(HtmlForTest, "/*bar*/", $"masarBar({json});");
    }

    /// <summary>يستبدل ما بين علامتَي التعليق في السكربت (حالة الشريط أو المشغّل).</summary>
    private static string ReplaceMarked(string html, string marker, string code)
    {
        int i = html.IndexOf(marker, StringComparison.Ordinal);
        if (i < 0) return html;
        int j = html.IndexOf(marker, i + marker.Length, StringComparison.Ordinal);
        return j < 0 ? html : html[..(i + marker.Length)] + code + html[j..];
    }

    internal string MarkButtonTextForTest => MarkText() is { } m ? "وقفت عند: " + m : "";

    /// <summary>رسائل الصفحة: «mark:س:آ» علامة، و«page:ن» بلغ التمرير صفحة، و«stopped» توقف التمرير.</summary>
    internal void HandleMessage(string? msg)
    {
        if (string.IsNullOrEmpty(msg)) return;
        var parts = msg.Split(':');
        switch (parts[0])
        {
            case "mark" when parts.Length == 3 && int.TryParse(parts[1], out int s) && int.TryParse(parts[2], out int a):
                if (_h.Log() is { } log)
                {
                    log.SetMark(s, a, DateTime.UtcNow);
                    if (_h.Quran() is { } q) log.SetQuranPage(q.PageOf(s, a), DateTime.UtcNow, s, a, _h.Device);
                    _h.Save();
                    _posStamp = log.QuranPageUpdatedUtc;
                }
                _movedSinceRender = true;
                MigrateMark();   // «وقفت هنا» (من إصدار أو فحص قديم) علامة في القائمة
                RefreshMarks();
                if (_mOn) MuallimStartAt(s, a);
                break;
            case "m" when parts.Length >= 2:
                HandleMuallimMessage(parts);
                break;
            case "bm" when parts.Length >= 2:
                HandleMarksMessage(parts);
                break;
            case "am" when parts.Length >= 2:
                HandleAyahMenu(parts);
                break;
            case "play" when parts.Length == 3 && int.TryParse(parts[1], out int ls) && int.TryParse(parts[2], out int la):
                // لوحة المصحف المعلم مفتوحة: الضغط على آية يبدأ التلاوة منها (كما كان)
                _movedSinceRender = true;
                if (_h.Quran() is { } lq) Remember(lq.PageOf(ls, la), ls, la);
                if (_mOn) MuallimStartAt(ls, la);
                break;
            case "nav" when parts.Length >= 2:
                HandleNav(parts);
                break;
            case "page" when parts.Length == 2 && int.TryParse(parts[1], out int p):
                _movedSinceRender = true;
                if (p != _page)
                {
                    CountAndRemember(p, _h.Quran() is { } qp ? qp.Page(p).FirstOrDefault(x => x.Sura == _suraShown) : null);
                    UpdateBars();
                }
                break;
            case "pos" when parts.Length == 3 && int.TryParse(parts[1], out int ps) && int.TryParse(parts[2], out int pa):
                // القارئ مرّر: الآية الظاهرة أعلى الشاشة هي مكان القراءة (يُفتح عليها بعد ذلك على أي جهاز)
                if (_shown.Contains((ps, pa)) && _h.Quran() is { } qq)
                {
                    _movedSinceRender = true;
                    Remember(qq.PageOf(ps, pa), ps, pa);
                }
                break;
            case "stopped":
                _scrolling = false;
                UpdateBars();
                break;
        }
    }

    /// <summary>
    /// الصفحة: الآيات كما في النص (مع ترميز HTML فقط) ورقم كل آية بعدها، وعنوان السورة عند بدايتها،
    /// وفي عرض السورة فاصل عند كل صفحة. والآية ذات العلامة مميَّزة، والصفحة تمرّر إلى الهدف عند فتحها.
    /// </summary>
    /// <param name="light">لون الصفحة الفاتح (ورق المصحف) بدل الغامق.</param>
    /// <param name="playing">الآية التي يقرؤها «المصحف المعلم» الآن (تُظلَّل).</param>
    internal static string BuildHtml(Quran q, IReadOnlyList<Quran.Ayah> ayahs, int? page, int markSura, int markAya, string? target, Quran? pagesOf,
        bool light = false, string? playing = null, string? player = null, string? bar = null, bool top = false,
        IReadOnlyCollection<(int, int)>? marks = null, string? theme = null, string? marksPanel = null)
    {
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html lang=\"ar\" dir=\"rtl\"").Append(light ? " class=\"light\"" : "").Append(theme is "blue" or "sepia" ? $" data-th=\"{theme}\"" : "").Append("><head><meta charset=\"utf-8\"><style>")
          .Append(FontCss())
          .Append(ThemeCss())
          .Append("html{background:var(--bg)}body{background:var(--bg);color:var(--fg);margin:0;padding:0 0 60vh}")
          .Append("#mq{margin:0 auto;max-width:980px;padding:22px 34px 0;font-family:'AmiriQuranMasar','Amiri Quran','Traditional Arabic',serif;font-size:30px;line-height:2.2;text-align:justify}")
          .Append(".sura{margin:18px 0 8px;text-align:center;font-size:24px;color:var(--gold);border-top:1px solid var(--rule);border-bottom:1px solid var(--rule);padding:2px 0}")
          .Append(".basmala{text-align:center;margin:6px 0 10px;font-size:1.05em}")
          .Append(".a{cursor:pointer;border-radius:6px}.a:hover{background:var(--hover)}.bm{background:var(--mark) !important;box-shadow:0 0 0 2px var(--ring)}")
          .Append(".play{background:var(--play) !important;border-radius:6px}")
          .Append(".n{color:var(--gold);font-size:.8em}.pg{text-align:center;color:var(--muted);font-size:14px;font-family:'Segoe UI',sans-serif;margin:14px 0}")
          .Append(".pb{text-align:center;color:var(--muted);font-size:13px;font-family:'Segoe UI',sans-serif;border-top:1px dashed var(--rule);margin:16px 0 6px;padding-top:4px}")
          .Append(BarCss).Append(PlayerCss).Append(MarksCss).Append(ExtraThemesCss)
          .Append("</style></head><body").Append(bar != null ? " class=\"hasbar\"" : "").Append("><div id=\"mbar\"></div><main id=\"mq\">");
        int lastPage = 0;
        foreach (var a in ayahs)
        {
            if (pagesOf != null)
            {
                int p = pagesOf.PageOf(a.Sura, a.Aya);
                if (p != lastPage) { sb.Append("<div class=\"pb\" data-page=\"").Append(p).Append("\">صفحة ").Append(p).Append("</div>"); lastPage = p; }
            }
            if (a.Aya == 1) sb.Append("<div class=\"sura\">سورة ").Append(WebUtility.HtmlEncode(q.SuraName(a.Sura))).Append("</div>");
            bool bm = marks != null ? marks.Contains((a.Sura, a.Aya)) : a.Sura == markSura && a.Aya == markAya;
            string text = a.Text;
            if (a.Aya == 1 && a.Sura != 1)
            {
                var (has, rest) = Quran.SplitBasmala(text);
                if (has) { sb.Append("<div class=\"basmala\">").Append(WebUtility.HtmlEncode(Quran.Basmala)).Append("</div>"); text = rest; }
            }
            bool pl = playing == $"a{a.Sura}_{a.Aya}";
            sb.Append("<span class=\"a").Append(bm ? " bm" : "").Append(pl ? " play" : "").Append("\" id=\"a").Append(a.Sura).Append('_').Append(a.Aya)
              .Append("\" data-s=\"").Append(a.Sura).Append("\" data-a=\"").Append(a.Aya).Append("\">")
              .Append(WebUtility.HtmlEncode(text)).Append("</span> <span class=\"n\">﴿")
              .Append(ArabicDigits(a.Aya)).Append("﴾</span> ");
        }
        if (page is int pg) sb.Append("<div class=\"pg\">").Append(pg).Append("</div>");
        if (bar != null) sb.Append("<footer class=\"qfoot\"><span data-nav=\"tanzil\">").Append(WebUtility.HtmlEncode(Quran.Attribution)).Append("</span> · <span data-nav=\"site\">اقرأها على surahquran.com</span></footer>");
        sb.Append("</main><aside id=\"mplayer\"></aside><aside id=\"mbm\"></aside><script>").Append(Script).Append(BarScript).Append(PlayerScript).Append(MarksScript)
          .Append("/*bar*/").Append(bar != null ? $"masarBar({bar});" : "").Append("/*bar*/")
          .Append("/*player*/").Append(player != null ? $"masarPlayer({player});" : "").Append("/*player*/")
          .Append("/*marks*/").Append(marksPanel != null ? $"masarMarks({marksPanel});" : "").Append("/*marks*/")
          .Append(target != null ? $"masarGo('{target}'{(top ? ", true" : "")});" : "").Append("masarTrack();").Append("</script></body></html>");
        return sb.ToString();
    }

    /// <summary>
    /// السلوك داخل الصفحة: الضغط على آية يرسل «mark»، والتمرير التلقائي بسرعة بالنقطة في الثانية يقف عند لمس الصفحة،
    /// وفي عرض السورة يرسل رقم الصفحة الظاهرة أعلى الشاشة كلما تغيّر.
    /// </summary>
    private const string Script = """
        const post = m => { try { window.chrome.webview.postMessage(m); } catch (e) {} };
        // الضغط على آية: قائمة صغيرة (علامة، استماع، نسخ)؛ ولوحة المصحف المعلم مفتوحة: التلاوة من الآية مباشرة
        document.addEventListener('click', e => {
          if (e.target.closest('#amenu')) return;
          const a = e.target.closest('#mq .a');
          if (!a) { closeMenu(); return; }
          const mp = document.getElementById('mplayer');
          if (mp && mp.classList.contains('on') && !document.body.classList.contains('bm-pad')) post('play:' + a.dataset.s + ':' + a.dataset.a);
          else ayahMenu(a, e.clientX, e.clientY);
        });
        function masarMark(id) { document.querySelectorAll('.bm').forEach(x => x.classList.remove('bm')); const el = document.getElementById(id); if (el) el.classList.add('bm'); }
        // الذهاب إلى آية: الآن، ثم مرة أخرى بعد تحميل الخط (الخط يغيّر طول الأسطر فتنزاح الآية عن مكانها)
        let goId = null, goTop = false, tracking = false;
        function goNow() { const el = goId && document.getElementById(goId); if (el) el.scrollIntoView({ block: goTop ? 'start' : 'center' }); }
        function masarGo(id, top) { goId = id; goTop = !!top; goNow(); }
        // مكان القراءة: أول آية ظاهرة تحت الشريط، تُرسل بعد توقف التمرير (لا يُرسل تحريك البرنامج نفسه عند الفتح)
        function topAyah() { const y = (document.body.classList.contains('hasbar') ? 64 : 0) + 8; for (const a of document.querySelectorAll('#mq .a')) { if (a.getBoundingClientRect().bottom > y) return a; } return null; }
        // يُرسل بعد توقف التمرير بنصف ثانية، وأثناء التمرير الطويل (التلقائي) كل ثانيتين على الأكثر
        let posT = 0, posLast = 0, posSent = '';
        function sendPos() { posLast = Date.now(); const a = topAyah(); if (!a) return; const m = 'pos:' + a.dataset.s + ':' + a.dataset.a; if (m !== posSent) { posSent = m; post(m); } }
        window.addEventListener('scroll', () => { if (!tracking) return; clearTimeout(posT); if (Date.now() - posLast > 2000) sendPos(); else posT = setTimeout(sendPos, 500); }, { passive: true });
        function masarTrack() { const start = () => { goNow(); setTimeout(() => { shownPage = topPage(); posLast = Date.now(); tracking = true; }, 250); }; (document.fonts && document.fonts.ready ? document.fonts.ready : Promise.resolve()).then(() => requestAnimationFrame(start)); }
        function masarPlay(id) { document.querySelectorAll('.play').forEach(x => x.classList.remove('play')); const el = id && document.getElementById(id); if (el) { el.classList.add('play'); el.scrollIntoView({ block: 'center', behavior: 'smooth' }); } }
        function masarTheme(light, th) { document.documentElement.classList.toggle('light', !!light); if (th === 'blue' || th === 'sepia') document.documentElement.dataset.th = th; else delete document.documentElement.dataset.th; }
        let speed = 0, raf = 0, last = 0, acc = 0;
        function step(t) { if (!speed) return; if (last) { acc += speed * (t - last) / 1000; const d = Math.floor(acc); if (d >= 1) { acc -= d; window.scrollBy(0, d); } }
          last = t; const se = document.scrollingElement; if (se.scrollTop + window.innerHeight >= se.scrollHeight - 2) { masarStop(); post('stopped'); return; } raf = requestAnimationFrame(step); }
        function masarScroll(s) { speed = s; last = 0; cancelAnimationFrame(raf); raf = requestAnimationFrame(step); }
        function masarStop() { speed = 0; cancelAnimationFrame(raf); }
        const userStop = e => { if (e && e.target && e.target.closest && e.target.closest('#mbar,#mplayer')) return; if (speed) { masarStop(); post('stopped'); } };
        ['wheel', 'mousedown', 'keydown', 'touchstart'].forEach(ev => window.addEventListener(ev, userStop, { passive: true }));
        let shownPage = 0;
        function topPage() { const pbs = document.querySelectorAll('.pb'); let p = 0; for (const b of pbs) { if (b.getBoundingClientRect().top <= 110) p = +b.dataset.page; else break; } if (!p && pbs.length) p = +pbs[0].dataset.page; return p; }
        window.addEventListener('scroll', () => { if (!tracking) return; const p = topPage(); if (p && p !== shownPage) { if (shownPage) post('page:' + p); shownPage = p; } }, { passive: true });
        """;

    /// <summary>ألوان الصفحة متغيرات CSS: الغامق افتراضيًا، والفاتح مع الصنف «light» (فيتبدل اللون دون إعادة تحميل الصفحة).</summary>
    private static string ThemeCss()
    {
        static string Vars(ReaderTheme.Colors c) =>
            $"--bg:{ReaderTheme.Css(c.Card)};--fg:{ReaderTheme.Css(c.Text)};--gold:{ReaderTheme.Css(c.Gold)};--rule:{ReaderTheme.Css(c.Rule)};" +
            $"--hover:{ReaderTheme.Css(c.Hover)};--mark:{ReaderTheme.Css(c.Mark)};--ring:{ReaderTheme.Css(c.MarkRing)};--play:{ReaderTheme.Css(c.Play)};--muted:{ReaderTheme.Css(c.Muted)}";
        var dark = ReaderTheme.Dark with { Card = Color.FromArgb(27, 27, 29), Text = Color.FromArgb(230, 230, 230), Muted = Color.FromArgb(136, 136, 136) };
        return ":root{" + Vars(dark) + "}html.light{" + Vars(ReaderTheme.Light) + "}";
    }

    private bool Light => _h.Settings().ReaderLightFor(Theme.IsDark);

    /// <summary>
    /// ألوان صفحة المصحف: ما اختاره المستخدم بزر الفاتح/الغامق، وإلا ثيم البرنامج بألوانه الأربعة
    /// (الأزرق والورقي لهما ألوانهما في الصفحة واللوحات).
    /// </summary>
    private string ReaderKey
    {
        get
        {
            var st = _h.Settings();
            if (!(st.ReaderThemeChosen || st.ReaderLight) && Theme.Current.Key is "blue" or "sepia") return Theme.Current.Key;
            return Light ? "light" : "dark";
        }
    }
    internal string ReaderKeyForTest => ReaderKey;
    private string ThemeCall => $"masarTheme({(Light ? "true" : "false")},'{ReaderKey}')";

    /// <summary>ألوان الأزرق والورقي: الصفحة (--bg…) والشريط واللوحات (--ui…).</summary>
    private const string ExtraThemesCss =
        "html[data-th=\"blue\"]{--bg:#0f1d31;--fg:#dbe7f5;--gold:#e3bb72;--rule:#23406a;--hover:#1c3352;--mark:#1d4a3c;--ring:#3f8a6c;--play:#1a4a80;--muted:#93a9c4;" +
        "--ui:#12233a;--ui2:#162a45;--uiline:#23406a;--btn:#183052;--btnh:#1f3c63;--uitext:#dbe7f5;--uimuted:#93a9c4;--acc:#e3bb72;--accfg:#0b1626;--accsoft:rgba(227,187,114,.16);--shadow:0 1px 0 rgba(255,255,255,.03),0 6px 18px rgba(0,0,0,.35)}" +
        "html[data-th=\"sepia\"]{--bg:#fbf6ea;--fg:#2e2618;--gold:#8a5a1c;--rule:#d6c8a8;--hover:#ece2c9;--mark:#e4efd9;--ring:#8fb47a;--play:#ead6b0;--muted:#6b5f4b;" +
        "--ui:#f2e9d4;--ui2:#fbf6ea;--uiline:#d6c8a8;--btn:#fbf6ea;--btnh:#ece2c9;--uitext:#2e2618;--uimuted:#6b5f4b;--acc:#8a5a1c;--accfg:#ffffff;--accsoft:rgba(138,90,28,.13);--shadow:0 1px 0 rgba(0,0,0,.02),0 4px 14px rgba(80,60,20,.10)}";
    internal bool LightForTest => Light;
    internal void ToggleThemeForTest() => ToggleTheme();

    private void ToggleTheme()
    {
        _h.Settings().ReaderLight = !Light;
        _h.Settings().ReaderThemeChosen = true;
        _h.SaveSettings();
        ApplyTheme();
        Exec(ThemeCall);
        UpdateBars();
        var q = _h.Quran();
        if (q != null && HtmlForTest.Length > 0)
            HtmlForTest = System.Text.RegularExpressions.Regex.Replace(HtmlForTest, "^(<!DOCTYPE html>)<html[^>]*>", "$1<html lang=\"ar\" dir=\"rtl\">")
                                     .Replace("<html lang=\"ar\" dir=\"rtl\">", Light ? "<html lang=\"ar\" dir=\"rtl\" class=\"light\">" : "<html lang=\"ar\" dir=\"rtl\">");
    }

    /// <summary>ثيم البرنامج اتغير: لو المستخدم ما اختارش لون القراءة بنفسه، المصحف بيمشي معاه.</summary>
    internal void SyncAppTheme()
    {
        ApplyTheme();
        try { Exec(ThemeCall); } catch { }
        UpdateBars();
    }

    /// <summary>ألوان الأشرطة حول الصفحة وخلفية WebView2 حسب «فاتح/غامق».</summary>
    private void ApplyTheme()
    {
        var c = ReaderTheme.For(Light);
        string key = ReaderKey;
        BackColor = _empty.BackColor = key switch { "blue" => Color.FromArgb(11, 22, 38), "sepia" => Color.FromArgb(230, 220, 198), _ => c.Back };
        _empty.ForeColor = c.Muted;
        try
        {
            _web.DefaultBackgroundColor = key switch
            {
                "blue" => Color.FromArgb(15, 29, 49), "sepia" => Color.FromArgb(251, 246, 234),
                _ => Light ? ReaderTheme.Light.Card : Color.FromArgb(27, 27, 29),
            };
        }
        catch { }
        Invalidate(true);
    }

    internal static string ArabicDigits(int n) => new(n.ToString(System.Globalization.CultureInfo.InvariantCulture).Select(c => (char)('٠' + (c - '0'))).ToArray());

    /// <summary>خط Amiri Quran المضمّن (رخصة OFL) مدمجًا في الصفحة.</summary>
    private static string FontCss()
    {
        if (_fontCss != null) return _fontCss;
        static string Face(string resource, string family)
        {
            using var s = typeof(QuranPage).Assembly.GetManifestResourceStream(resource);
            if (s == null) return "";
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return "@font-face{font-family:'" + family + "';src:url(data:font/ttf;base64," + Convert.ToBase64String(ms.ToArray()) + ") format('truetype')}";
        }
        // نص المصحف بخط Amiri Quran، والشريط واللوحات بخط Readex Pro (خط واجهات «مسار»)
        return _fontCss = Face("AmiriQuran.ttf", "AmiriQuranMasar") + Face("ReadexPro.ttf", "Readex Pro");
    }
}
