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
    private readonly SelectBox _sura = new();
    private readonly NumberBox _pageBox = new() { Minimum = 1, Maximum = 604, Value = 1 };
    private readonly PillButton _prev = new("‹ السابقة"), _next = new("التالية ›"), _site = new("اقرأها على surahquran.com");
    private readonly PillButton _modePage = new("بالصفحات"), _modeSura = new("السورة كاملة");
    private readonly PillButton _scroll = new("▶  تمرير تلقائي"), _slower = new("−"), _faster = new("+"), _goMark = new("🔖"), _theme = new("");
    private readonly FlowLayoutPanel _bar1, _bar2;
    private readonly Panel _footBar;
    private readonly Label _speed = new(), _foot = new(), _empty = new(), _pageLabel = new() { Text = "صفحة", AutoSize = false, Size = new Size(44, 34), TextAlign = ContentAlignment.MiddleCenter };
    private int _page = 1, _suraShown = 1;
    private DateTime _openedUtc = DateTime.UtcNow;
    private bool _ready, _settingUi, _scrolling;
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

    public QuranPage(Host h)
    {
        _h = h;
        BackColor = Theme.Window;
        RightToLeft = RightToLeft.Yes;
        // الصفحة RightToLeft، فـ LeftToRight هنا يرتّب الأزرار من اليمين (RightToLeft كان يعكسها إلى اليسار)
        var bar = _bar1 = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Theme.Window, Padding = new Padding(0, 4, 0, 0) };
        FormKit.Style(_sura); _sura.Size = new Size(190, 34);
        FormKit.Style(_pageBox); _pageBox.Size = new Size(90, 34);
        var sep = new Panel { Width = 18, Height = 30, BackColor = Theme.Window };
        bar.Controls.AddRange(new Control[] { _sura, _prev, _next, new Panel { Width = 10, Height = 30, BackColor = Theme.Window }, _pageLabel, _pageBox, sep, _modePage, _modeSura });

        var bar2 = _bar2 = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Theme.Window };
        _speed.AutoSize = false; _speed.Size = new Size(110, 32); _speed.TextAlign = ContentAlignment.MiddleCenter; _speed.ForeColor = Theme.Muted;
        bar2.Controls.AddRange(new Control[] { _muallim, _theme, _goMark, new Panel { Width = 18, Height = 30, BackColor = Theme.Window }, _scroll, _slower, _speed, _faster });

        _foot.Dock = DockStyle.Fill; _foot.ForeColor = Theme.Muted; _foot.Font = new Font("Segoe UI", 8.5f); _foot.TextAlign = ContentAlignment.MiddleRight;
        _foot.Text = Quran.Attribution + "  اضغط آية لتضع عليها «وقفت هنا».";
        var footBar = _footBar = new Panel { Dock = DockStyle.Bottom, Height = 40, BackColor = Theme.Window };
        _site.Dock = DockStyle.Left;
        footBar.Controls.Add(_foot); footBar.Controls.Add(_site);
        _empty.Dock = DockStyle.Fill; _empty.ForeColor = Theme.Muted; _empty.TextAlign = ContentAlignment.MiddleCenter; _empty.Visible = false;
        _empty.Text = "لم يُضمَّن نص المصحف في هذا الإصدار.";
        BuildMuallimBar();
        Controls.Add(_web); Controls.Add(_empty); Controls.Add(footBar); Controls.Add(bar2); Controls.Add(bar);
        _theme.Click += (_, _) => ToggleTheme();
        ApplyTheme();

        _prev.Click += (_, _) => { if (SuraMode) GoSura(_suraShown - 1); else Go(_page - 1); };
        _next.Click += (_, _) => { if (SuraMode) GoSura(_suraShown + 1); else Go(_page + 1); };
        _pageBox.ValueChanged += (_, _) => { if (!_settingUi) GoPage((int)_pageBox.Value); };
        _sura.SelectedIndexChanged += (_, _) => { if (!_settingUi && _sura.SelectedIndex >= 0) GoSura(_sura.SelectedIndex + 1); };
        _modePage.Click += (_, _) => SetMode("page");
        _modeSura.Click += (_, _) => SetMode("sura");
        _scroll.Click += (_, _) => SetScrolling(!_scrolling);
        _slower.Click += (_, _) => SetSpeed(_h.Settings().QuranScrollSpeed - 4);
        _faster.Click += (_, _) => SetSpeed(_h.Settings().QuranScrollSpeed + 4);
        _goMark.Click += (_, _) => GoToMark();
        _site.Click += (_, _) => { try { Process.Start(new ProcessStartInfo(Quran.SurahQuranUrl(_suraShown)) { UseShellExecute = true }); } catch { } };
        _foot.Cursor = Cursors.Hand;
        _foot.Click += (_, _) => { try { Process.Start(new ProcessStartInfo(Quran.TanzilUrl) { UseShellExecute = true }); } catch { } };
    }

    private bool SuraMode => _h.Settings().QuranMode == "sura";

    /// <summary>عند ظهور الصفحة: يجهّز القارئ ويفتح على علامة «وقفت هنا» إن وُجدت، وإلا آخر صفحة.</summary>
    public async void OnShown()
    {
        ApplyTheme();
        var q = _h.Quran();
        _empty.Visible = q == null;
        _web.Visible = q != null;
        if (q == null) return;
        if (_sura.Items.Count != q.Suras.Count)
        {
            _sura.Items.Clear();
            foreach (var s in q.Suras) _sura.Items.Add($"{s.Index}. {s.Name}");
        }
        _pageBox.Maximum = q.PageCount;
        var log = _h.Log();
        if (log is { MarkSura: > 0 } m) ShowAt(m.MarkSura, m.MarkAya, count: false);
        else
        {
            int start = Math.Clamp(log?.QuranPage is int p and > 0 ? p : 1, 1, q.PageCount);
            var first = q.Page(start).FirstOrDefault();
            if (SuraMode && first != null) Render(first.Sura, start, first.Sura, first.Aya); else Render(0, start, null, null);
        }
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
        CountAndRemember(page);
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
        CountAndRemember(page);
        Render(first.Sura, page, first.Sura, first.Aya);
    }

    internal void GoSura(int sura)
    {
        var q = _h.Quran();
        if (q == null) return;
        sura = Math.Clamp(sura, 1, q.Suras.Count);
        int page = q.PageOf(sura, 1);
        if (SuraMode) { CountAndRemember(page); Render(sura, page, null, null); }
        else Go(page);
    }

    /// <summary>يفتح على آية (علامة «وقفت هنا»): صفحتها، أو سورتها كاملة، ويمرّر إليها.</summary>
    internal void ShowAt(int sura, int aya, bool count)
    {
        var q = _h.Quran();
        if (q == null) return;
        int page = q.PageOf(sura, aya);
        if (count) CountAndRemember(page);
        Render(SuraMode ? sura : 0, page, sura, aya);
    }

    private void GoToMark()
    {
        if (_h.Log() is { MarkSura: > 0 } log) ShowAt(log.MarkSura, log.MarkAya, count: false);
    }

    /// <summary>الصفحة التالية بعد مدة القراءة تُحسب في ورد اليوم، ومكان القراءة يُحفظ.</summary>
    private void CountAndRemember(int page)
    {
        bool read = page == _page + 1 && (Now - _openedUtc).TotalSeconds >= _h.ReadSeconds();
        if (_h.Log() is { } log)
        {
            if (read) log.AddPages(_h.Today(), _h.Device, 1);
            log.SetQuranPage(page, DateTime.UtcNow);
            _h.Save();
        }
        _page = page;
        _openedUtc = Now;
    }

    // =====================================================================
    //  العرض
    // =====================================================================

    /// <param name="sura">0 = عرض الصفحة؛ وإلا السورة كاملة.</param>
    private void Render(int sura, int page, int? markSura, int? markAya)
    {
        var q = _h.Quran()!;
        _page = page;
        _openedUtc = Now;
        var ayahs = sura > 0 ? SuraAyahs(q, sura) : q.Page(page).ToList();
        _suraShown = sura > 0 ? sura : ayahs.FirstOrDefault()?.Sura ?? 1;
        _settingUi = true;
        _pageBox.Value = page;
        _sura.SelectedIndex = _suraShown - 1;
        _settingUi = false;
        _prev.Text = SuraMode ? "‹ السورة السابقة" : "‹ السابقة";
        _next.Text = SuraMode ? "السورة التالية ›" : "التالية ›";
        _prev.Enabled = SuraMode ? _suraShown > 1 : page > 1;
        _next.Enabled = SuraMode ? _suraShown < q.Suras.Count : page < q.PageCount;
        var log = _h.Log();
        _shown = ayahs.Select(x => (x.Sura, x.Aya)).ToHashSet();
        if (!MuallimActive) ResetMuallimRange(ayahs);
        string? playId = PlayingAyah is { } pl && _shown.Contains(pl) ? $"a{pl.Sura}_{pl.Aya}" : null;
        HtmlForTest = BuildHtml(q, ayahs, sura > 0 ? null : page, log?.MarkSura ?? 0, log?.MarkAya ?? 0,
            markSura is int s && markAya is int a ? $"a{s}_{a}" : playId, sura > 0 ? q : null, Light, playId, _mOn ? PlayerJson() : null);
        if (_scrolling) SetScrolling(false);
        UpdateBars();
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
        var first = q.Page(_page).FirstOrDefault();
        if (mode == "sura" && first != null) Render(first.Sura, _page, first.Sura, first.Aya);
        else Render(0, _page, null, null);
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

    private void UpdateBars()
    {
        _modePage.Style = SuraMode ? PillStyle.Ghost : PillStyle.Primary;
        _modeSura.Style = SuraMode ? PillStyle.Primary : PillStyle.Ghost;
        _scroll.Text = _scrolling ? "⏸  إيقاف التمرير" : "▶  تمرير تلقائي";
        _speed.Text = "السرعة " + _h.Settings().QuranScrollSpeed;
        var log = _h.Log();
        var q = _h.Quran();
        _goMark.Visible = log is { MarkSura: > 0 } && q != null;
        if (_goMark.Visible) _goMark.Text = $"🔖  وقفت عند: {q!.SuraName(log!.MarkSura)} {log.MarkAya}";
    }

    internal string MarkButtonTextForTest => _goMark.Visible ? _goMark.Text : "";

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
                    if (_h.Quran() is { } q) log.SetQuranPage(q.PageOf(s, a), DateTime.UtcNow);
                    _h.Save();
                }
                Exec($"masarMark('a{s}_{a}')");
                UpdateBars();
                if (_mOn) MuallimStartAt(s, a);
                break;
            case "m" when parts.Length >= 2:
                HandleMuallimMessage(parts);
                break;
            case "page" when parts.Length == 2 && int.TryParse(parts[1], out int p):
                if (p != _page)
                {
                    CountAndRemember(p);
                    _settingUi = true; _pageBox.Value = p; _settingUi = false;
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
        bool light = false, string? playing = null, string? player = null)
    {
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html lang=\"ar\" dir=\"rtl\"").Append(light ? " class=\"light\"" : "").Append("><head><meta charset=\"utf-8\"><style>")
          .Append(FontCss())
          .Append(ThemeCss())
          .Append("body{background:var(--bg);color:var(--fg);margin:0 auto;max-width:980px;padding:22px 34px 60vh;font-family:'AmiriQuranMasar','Amiri Quran','Traditional Arabic',serif;font-size:30px;line-height:2.2;text-align:justify}")
          .Append("html{background:var(--bg)}")
          .Append(".sura{margin:18px 0 8px;text-align:center;font-size:24px;color:var(--gold);border-top:1px solid var(--rule);border-bottom:1px solid var(--rule);padding:2px 0}")
          .Append(".basmala{text-align:center;margin:6px 0 10px;font-size:1.05em}")
          .Append(".a{cursor:pointer;border-radius:6px}.a:hover{background:var(--hover)}.bm{background:var(--mark) !important;box-shadow:0 0 0 2px var(--ring)}")
          .Append(".play{background:var(--play) !important;border-radius:6px}")
          .Append(".n{color:var(--gold);font-size:.8em}.pg{text-align:center;color:var(--muted);font-size:14px;font-family:'Segoe UI',sans-serif;margin:14px 0}")
          .Append(".pb{text-align:center;color:var(--muted);font-size:13px;font-family:'Segoe UI',sans-serif;border-top:1px dashed var(--rule);margin:16px 0 6px;padding-top:4px}")
          .Append(PlayerCss)
          .Append("</style></head><body>");
        int lastPage = 0;
        foreach (var a in ayahs)
        {
            if (pagesOf != null)
            {
                int p = pagesOf.PageOf(a.Sura, a.Aya);
                if (p != lastPage) { sb.Append("<div class=\"pb\" data-page=\"").Append(p).Append("\">صفحة ").Append(p).Append("</div>"); lastPage = p; }
            }
            if (a.Aya == 1) sb.Append("<div class=\"sura\">سورة ").Append(WebUtility.HtmlEncode(q.SuraName(a.Sura))).Append("</div>");
            bool bm = a.Sura == markSura && a.Aya == markAya;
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
        sb.Append("<div id=\"mplayer\"></div><script>").Append(Script).Append(PlayerScript)
          .Append("/*player*/").Append(player != null ? $"masarPlayer({player});" : "").Append("/*player*/")
          .Append(target != null ? $"masarGo('{target}');" : "").Append("</script></body></html>");
        return sb.ToString();
    }

    /// <summary>
    /// السلوك داخل الصفحة: الضغط على آية يرسل «mark»، والتمرير التلقائي بسرعة بالنقطة في الثانية يقف عند لمس الصفحة،
    /// وفي عرض السورة يرسل رقم الصفحة الظاهرة أعلى الشاشة كلما تغيّر.
    /// </summary>
    private const string Script = """
        const post = m => { try { window.chrome.webview.postMessage(m); } catch (e) {} };
        document.addEventListener('click', e => { const a = e.target.closest('.a'); if (a) post('mark:' + a.dataset.s + ':' + a.dataset.a); });
        function masarMark(id) { document.querySelectorAll('.bm').forEach(x => x.classList.remove('bm')); const el = document.getElementById(id); if (el) el.classList.add('bm'); }
        function masarGo(id) { const el = document.getElementById(id); if (el) { el.scrollIntoView({ block: 'center' }); } }
        function masarPlay(id) { document.querySelectorAll('.play').forEach(x => x.classList.remove('play')); const el = id && document.getElementById(id); if (el) { el.classList.add('play'); el.scrollIntoView({ block: 'center', behavior: 'smooth' }); } }
        function masarTheme(light) { document.documentElement.classList.toggle('light', !!light); }
        let speed = 0, raf = 0, last = 0, acc = 0;
        function step(t) { if (!speed) return; if (last) { acc += speed * (t - last) / 1000; const d = Math.floor(acc); if (d >= 1) { acc -= d; window.scrollBy(0, d); } }
          last = t; const se = document.scrollingElement; if (se.scrollTop + window.innerHeight >= se.scrollHeight - 2) { masarStop(); post('stopped'); return; } raf = requestAnimationFrame(step); }
        function masarScroll(s) { speed = s; last = 0; cancelAnimationFrame(raf); raf = requestAnimationFrame(step); }
        function masarStop() { speed = 0; cancelAnimationFrame(raf); }
        const userStop = () => { if (speed) { masarStop(); post('stopped'); } };
        ['wheel', 'mousedown', 'keydown', 'touchstart'].forEach(ev => window.addEventListener(ev, userStop, { passive: true }));
        let shownPage = 0;
        function topPage() { const pbs = document.querySelectorAll('.pb'); let p = 0; for (const b of pbs) { if (b.getBoundingClientRect().top <= 80) p = +b.dataset.page; else break; } if (!p && pbs.length) p = +pbs[0].dataset.page; return p; }
        window.addEventListener('scroll', () => { const p = topPage(); if (p && p !== shownPage) { if (shownPage) post('page:' + p); shownPage = p; } }, { passive: true });
        window.addEventListener('load', () => { shownPage = topPage(); });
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

    private bool Light => _h.Settings().ReaderLight;
    internal bool LightForTest => Light;
    internal void ToggleThemeForTest() => ToggleTheme();

    private void ToggleTheme()
    {
        _h.Settings().ReaderLight = !Light;
        _h.SaveSettings();
        ApplyTheme();
        Exec($"masarTheme({(Light ? "true" : "false")})");
        var q = _h.Quran();
        if (q != null && HtmlForTest.Length > 0)
            HtmlForTest = HtmlForTest.Replace("<html lang=\"ar\" dir=\"rtl\" class=\"light\">", "<html lang=\"ar\" dir=\"rtl\">")
                                     .Replace("<html lang=\"ar\" dir=\"rtl\">", Light ? "<html lang=\"ar\" dir=\"rtl\" class=\"light\">" : "<html lang=\"ar\" dir=\"rtl\">");
    }

    /// <summary>ألوان الأشرطة حول الصفحة وخلفية WebView2 حسب «فاتح/غامق».</summary>
    private void ApplyTheme()
    {
        var c = ReaderTheme.For(Light);
        _theme.Text = ReaderTheme.ToggleText(Light);
        BackColor = _bar1.BackColor = _bar2.BackColor = _footBar.BackColor = c.Back;
        foreach (Control x in _bar1.Controls) if (x is Panel) x.BackColor = c.Back;
        foreach (Control x in _bar2.Controls) if (x is Panel) x.BackColor = c.Back;
        _speed.BackColor = _foot.BackColor = _empty.BackColor = _pageLabel.BackColor = c.Back;
        _speed.ForeColor = _foot.ForeColor = _empty.ForeColor = _pageLabel.ForeColor = c.Muted;
        try { _web.DefaultBackgroundColor = Light ? ReaderTheme.Light.Card : Color.FromArgb(27, 27, 29); } catch { }
        Invalidate(true);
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
