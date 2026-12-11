using System.Diagnostics;
using System.Text.Json;
using LecturePlayer.Data;

namespace LecturePlayer.UI;

/// <summary>تشغيل صوت آية (يوفّره البرنامج بمشغّل VLC منفصل عن مشغّل المحاضرات). ended(true) = انتهت، ended(false) = تعذّر تشغيلها.</summary>
internal interface IQuranAudio
{
    /// <param name="rate">سرعة التلاوة (1 = العادية).</param>
    void Play(string file, double rate, Action<bool> ended);
    void Stop();
}

/// <summary>
/// «المصحف المعلم»: مشغّل أسفل صفحة المصحف (داخل الصفحة نفسها فيُرسم من اليمين إلى اليسار كما ينبغي):
/// الشيخ الحصري يقرأ الآية ويسكت لترديدها (السكتة في التسجيل)، وتُكرَّر الآية والمقطع، والآية الجارية مظلّلة والصفحة تتبعها.
/// كل اختيار يُطبَّق فورًا أثناء التشغيل، والضغط على آية يبدأ منها.
/// </summary>
internal sealed partial class QuranPage
{
    private readonly PillButton _muallim = new("🎧  المصحف المعلم");
    internal static readonly int[] RepeatValues = { 1, 3, 5, 10, 20 }, LoopValues = { 1, 3, 5, 0 }, RateValues = { 75, 100, 125 };
    private static readonly double[] PauseFactors = { 0, 0.5, 1 };

    private HashSet<(int, int)> _shown = new();
    private bool _mOn, _downloading;
    private int _mSura = 1, _mFrom = 1, _mTo = 1;
    private MuallimPlan? _plan;
    private int _gen, _pauseGen;
    private string _mStatus = "";
    private readonly Stopwatch _ayahClock = new();
    private readonly System.Windows.Forms.Timer _pauseTimer = new();
    private CancellationTokenSource? _mCts;
    private bool _waiting;   // وقت الترديد الإضافي جارٍ

    private bool MuallimActive => _plan != null;
    private (int Sura, int Aya)? PlayingAyah => _plan?.Current;

    internal bool MuallimActiveForTest => MuallimActive;
    internal (int Sura, int Aya)? PlayingForTest => PlayingAyah;
    internal string MuallimStatusForTest => _mStatus;
    internal (int Sura, int From, int To) MuallimRangeForTest => (_mSura, _mFrom, _mTo);
    internal bool MuallimBarVisibleForTest => _mOn;
    internal int RepeatDoneForTest => _plan?.RepeatDone ?? -1;
    internal void ShowMuallimBarForTest(bool on) => SetMuallimBar(on);
    internal string PlayerJsonForTest => PlayerJson();
    internal (FlowLayoutPanel Top, FlowLayoutPanel Second) BarsForTest => (_bar1, _bar2);
    internal (Control Sura, Control Prev, Control Next) TopButtonsForTest => (_sura, _prev, _next);

    private void BuildMuallimBar()
    {
        _muallim.Visible = _h.Audio != null;
        _muallim.Click += (_, _) => SetMuallimBar(!_mOn);
        _pauseTimer.Tick += (_, _) => { _pauseTimer.Stop(); _waiting = false; AfterAyah(_pauseGen); };
    }

    private IbadaSettings S => _h.Settings();
    private int RepeatSetting => RepeatValues.Contains(S.MuallimRepeat) ? S.MuallimRepeat : 3;
    private int LoopSetting => LoopValues.Contains(S.MuallimLoop) ? S.MuallimLoop : 1;
    private int PauseSetting => Math.Clamp(S.MuallimPause, 0, PauseFactors.Length - 1);
    private int RateSetting => RateValues.Contains(S.MuallimRate) ? S.MuallimRate : 100;

    private void SetMuallimBar(bool on)
    {
        if (_h.Audio == null) on = false;
        if (on == _mOn) return;
        _mOn = on;
        _muallim.Style = on ? PillStyle.Primary : PillStyle.Ghost;
        if (!on) StopMuallim(quiet: true);
        _mStatus = "";
        PushPlayer();
    }

    // =====================================================================
    //  المشغّل داخل الصفحة
    // =====================================================================

    /// <summary>حالة المشغّل كما يرسمها <see cref="PlayerScript"/>.</summary>
    private string PlayerJson()
    {
        var q = _h.Quran();
        var cur = PlayingAyah;
        int max = q != null && _mSura >= 1 && _mSura <= q.Suras.Count ? q.Suras[_mSura - 1].Ayas : 1;
        var o = new Dictionary<string, object?>
        {
            ["playing"] = MuallimActive,
            ["sura"] = q?.SuraName(cur?.Sura ?? _mSura) ?? "",
            ["aya"] = cur?.Aya ?? _mFrom,
            ["of"] = max,
            ["from"] = _mFrom, ["to"] = _mTo, ["max"] = max,
            ["rep"] = _plan?.Repeat ?? RepeatSetting,
            ["repDone"] = _plan?.RepeatDone ?? 0,
            ["repeat"] = RepeatSetting, ["loop"] = LoopSetting, ["pause"] = PauseSetting,
            ["mode"] = S.MuallimCumulative ? 1 : 0, ["rate"] = RateSetting, ["hide"] = S.MuallimHide ? 1 : 0,
            ["link"] = _plan is { LinkUntil: >= 0 } lp ? $"{lp.Ayahs[0].Aya}-{lp.Ayahs[lp.LinkUntil].Aya}" : "",
            ["loopNow"] = _plan == null ? 0 : _plan.LoopDone + 1,
            ["waiting"] = _waiting,
            ["status"] = _mStatus,
            ["downloading"] = _downloading,
            ["credit"] = MuallimAudio.Credit,
        };
        return JsonSerializer.Serialize(o);
    }

    /// <summary>يحدّث المشغّل في الصفحة المعروضة (وفي نسخة الفحص من الصفحة).</summary>
    private void PushPlayer()
    {
        string json = _mOn ? PlayerJson() : "null";
        Exec($"masarPlayer({json})");
        const string marker = "/*player*/";
        int i = HtmlForTest.IndexOf(marker, StringComparison.Ordinal);
        if (i < 0) return;
        int j = HtmlForTest.IndexOf(marker, i + marker.Length, StringComparison.Ordinal);
        if (j < 0) return;
        HtmlForTest = HtmlForTest[..(i + marker.Length)] + $"masarPlayer({json});" + HtmlForTest[j..];
    }

    /// <summary>رسائل المشغّل: «m:play»، «m:prev»، «m:next»، «m:repeat:ن»، «m:loop:ن»، «m:pause:ن»، «m:from:ن»، «m:to:ن»، «m:download».</summary>
    internal void HandleMuallimMessage(string[] parts)
    {
        int arg = parts.Length >= 3 && int.TryParse(parts[2], out int v) ? v : int.MinValue;
        switch (parts[1])
        {
            case "play": if (MuallimActive) StopMuallim(); else StartMuallim(); break;
            case "prev": StepAyah(-1); break;
            case "next": StepAyah(+1); break;
            case "repeat" when RepeatValues.Contains(arg):
                S.MuallimRepeat = arg; _h.SaveSettings();
                _plan?.SetRepeat(arg);   // يُطبَّق فورًا على الآية الجارية
                Data.Log.Info("muallim repeat " + arg);
                break;
            case "loop" when LoopValues.Contains(arg):
                S.MuallimLoop = arg; _h.SaveSettings();
                _plan?.SetLoop(arg);
                break;
            case "pause" when arg >= 0 && arg < PauseFactors.Length:
                S.MuallimPause = arg; _h.SaveSettings();
                break;
            case "mode" when arg is 0 or 1:
                S.MuallimCumulative = arg == 1; _h.SaveSettings();
                _plan?.SetCumulative(arg == 1);
                Data.Log.Info("muallim mode " + (arg == 1 ? "cumulative" : "aya"));
                break;
            case "rate" when RateValues.Contains(arg):
                S.MuallimRate = arg; _h.SaveSettings();   // من الآية التالية
                break;
            case "hide" when arg is 0 or 1:
                S.MuallimHide = arg == 1; _h.SaveSettings();
                break;
            case "from" when arg >= 1: SetRange(_mSura, arg, Math.Max(_mTo, arg), restart: true); break;
            case "to" when arg >= 1: SetRange(_mSura, Math.Min(_mFrom, arg), arg, restart: true); break;
            case "download": DownloadSura(); break;
        }
        PushPlayer();
    }

    internal void MuallimMessageForTest(string msg) => HandleMessage(msg);

    /// <summary>المقطع الافتراضي = آيات السورة الأولى في الصفحة المعروضة (أو السورة كلها في عرض السورة).</summary>
    private void ResetMuallimRange(IReadOnlyList<Quran.Ayah> ayahs)
    {
        if (ayahs.Count == 0) return;
        int sura = ayahs[0].Sura;
        var inSura = ayahs.Where(a => a.Sura == sura).ToList();
        SetRange(sura, inSura[0].Aya, inSura[^1].Aya, restart: false);
    }

    /// <param name="restart">أثناء التشغيل: يُعاد بناء المقطع ويكمل من الآية الجارية إن بقيت فيه، وإلا من أوله.</param>
    private void SetRange(int sura, int from, int to, bool restart)
    {
        var q = _h.Quran();
        if (q == null) return;
        int max = q.Suras[sura - 1].Ayas;
        _mSura = sura;
        _mFrom = Math.Clamp(from, 1, max);
        _mTo = Math.Clamp(Math.Max(to, _mFrom), _mFrom, max);
        if (restart && _plan != null)
        {
            var cur = _plan.Current;
            StartMuallim(cur.Sura == _mSura && cur.Aya >= _mFrom && cur.Aya <= _mTo ? cur.Aya : _mFrom);
        }
    }

    internal void StartMuallim() => StartMuallim(_mFrom);

    private void StartMuallim(int startAya)
    {
        if (_h.Audio == null || _h.Quran() == null) return;
        if (!_mOn) { _mOn = true; _muallim.Style = PillStyle.Primary; }
        var ayahs = Enumerable.Range(_mFrom, _mTo - _mFrom + 1).Select(a => (_mSura, a)).ToList();
        StopMuallim(quiet: true);
        _plan = new MuallimPlan(ayahs, RepeatSetting, LoopSetting, S.MuallimCumulative);
        _plan.JumpTo(Math.Max(0, startAya - _mFrom));
        if (_scrolling) SetScrolling(false);
        Data.Log.Info($"muallim start {_mSura}:{startAya} ({_mFrom}-{_mTo}) repeat {_plan.Repeat} loop {_plan.Loop} pause {PauseSetting} cumulative {_plan.Cumulative} rate {RateSetting}");
        PlayCurrent();
    }

    /// <summary>الضغط على آية والمشغّل ظاهر: يبدأ منها (وحتى نهاية المقطع إن كانت داخله، وإلا حتى آخر الصفحة).</summary>
    private void MuallimStartAt(int sura, int aya)
    {
        if (_h.Audio == null) return;
        if (_plan != null && _plan.IndexOf(sura, aya) is int i and >= 0)
        {
            _plan.JumpTo(i);
            Restart();
            return;
        }
        int to = sura == _mSura && _mTo >= aya ? _mTo : _shown.Where(x => x.Item1 == sura).Select(x => x.Item2).DefaultIfEmpty(aya).Max();
        SetRange(sura, aya, to, restart: false);
        StartMuallim(aya);
    }

    internal void MuallimStartAtForTest(int sura, int aya) => MuallimStartAt(sura, aya);

    private void StepAyah(int delta)
    {
        if (_plan == null) { StartMuallim(); return; }
        _plan.JumpTo(_plan.Index + delta);
        Restart();
    }

    /// <summary>يقطع الآية الجارية ويبدأ الحالية من جديد (بعد قفزة).</summary>
    private void Restart()
    {
        _pauseTimer.Stop();
        _waiting = false;
        try { _h.Audio?.Stop(); } catch { }
        PlayCurrent();
    }

    /// <summary>يوقف التلاوة (من الزر، أو عند الأذان، أو عند إخفاء «عبادتي»).</summary>
    internal void StopMuallim() => StopMuallim(quiet: false);

    private void StopMuallim(bool quiet)
    {
        _gen++;
        _pauseTimer.Stop();
        _waiting = false;
        _mCts?.Cancel();
        _mCts = null;
        bool was = _plan != null;
        _plan = null;
        _ayahClock.Reset();
        try { _h.Audio?.Stop(); } catch (Exception ex) { Data.Log.Error("muallim stop", ex); }
        if (!was) return;
        Exec("masarPlay(null)");
        HtmlForTest = HtmlForTest.Replace(" play\"", "\"");
        if (quiet) return;
        _mStatus = "";
        PushPlayer();
    }

    private async void PlayCurrent()
    {
        if (_plan == null || _h.Audio == null) return;
        int gen = ++_gen;
        var (s, a) = _plan.Current;
        FollowAyah(s, a);
        _mStatus = "";
        string path;
        try
        {
            if (!MuallimAudio.Has(s, a)) { _mStatus = $"جارٍ تحميل الآية {a}…"; PushPlayer(); }
            _mCts ??= new CancellationTokenSource();
            path = await MuallimAudio.GetAsync(s, a, _mCts.Token);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            if (gen != _gen) return;
            Data.Log.Error($"muallim download {s}:{a}", ex);
            StopMuallim(quiet: true);
            _mStatus = "تعذّر تحميل صوت الآية. تحقّق من الاتصال بالإنترنت (ما حمّلته من قبل يعمل بدونه).";
            PushPlayer();
            return;
        }
        if (gen != _gen || _plan == null) return;
        _mStatus = "";
        PushPlayer();
        Prefetch();
        _ayahClock.Restart();
        try { _h.Audio.Play(path, RateSetting / 100.0, ok => OnAyahEnded(gen, ok)); }
        catch (Exception ex) { Data.Log.Error("muallim play", ex); OnAyahEnded(gen, false); }
    }

    /// <summary>الآية التالية تُحمَّل أثناء قراءة الحالية، فلا انتظار بين الآيات.</summary>
    private void Prefetch()
    {
        if (_plan == null) return;
        int next = _plan.Index + 1;
        if (next >= _plan.Ayahs.Count) return;
        var (s, a) = _plan.Ayahs[next];
        if (!MuallimAudio.Has(s, a)) _ = MuallimAudio.GetAsync(s, a).ContinueWith(t => { _ = t.Exception; }, TaskScheduler.Default);
    }

    private void OnAyahEnded(int gen, bool ok)
    {
        if (gen != _gen || _plan == null) return;
        if (!ok)
        {
            var (s, a) = _plan.Current;
            Data.Log.Info($"muallim play failed {s}:{a}");
            StopMuallim(quiet: true);
            _mStatus = $"تعذّر تشغيل صوت الآية {a}.";
            PushPlayer();
            try { File.Delete(MuallimAudio.PathOf(s, a)); } catch { }   // قد يكون الملف تالفًا: يُنزَّل من جديد في المرة القادمة
            return;
        }
        // تسجيل الحصري المعلم فيه سكتة للترديد بعد كل آية؛ «أطول» يضيف فوقها نصف مدة الآية أو مثلها (حتى 30 ثانية)
        double factor = PauseFactors[PauseSetting];
        var elapsed = _ayahClock.Elapsed;
        _ayahClock.Reset();
        int wait = (int)Math.Min(30_000, elapsed.TotalMilliseconds * factor);
        if (wait < 200) { AfterAyah(gen); return; }
        _waiting = true;
        _pauseGen = gen;
        _pauseTimer.Interval = wait;
        _pauseTimer.Start();
        PushPlayer();
    }

    private void AfterAyah(int gen)
    {
        if (gen != _gen || _plan == null) return;
        if (_plan.Advance()) { PlayCurrent(); return; }
        StopMuallim(quiet: true);
        _mStatus = "انتهى المقطع ✓";
        PushPlayer();
    }

    internal void AyahEndedForTest(bool ok) => OnAyahEnded(_gen, ok);
    /// <summary>للفحص: ينهي وقت الترديد الإضافي الجاري الآن (إن كان قصيرًا فقد انتقل بالفعل، فلا يُنتقل مرتين).</summary>
    internal void AfterPauseForTest() { if (!_pauseTimer.Enabled) return; _pauseTimer.Stop(); _waiting = false; AfterAyah(_gen); }

    /// <summary>الصفحة تتبع الآية الجارية: تُظلَّل إن كانت معروضة، وإلا تُفتح صفحتها (أو سورتها) ثم تُظلَّل.</summary>
    private void FollowAyah(int sura, int aya)
    {
        var q = _h.Quran();
        if (q == null) return;
        if (_shown.Contains((sura, aya)))
        {
            Exec($"masarPlay('a{sura}_{aya}')");
            HtmlForTest = System.Text.RegularExpressions.Regex.Replace(HtmlForTest.Replace(" play\"", "\""),
                $"class=\"a( bm)?\" id=\"a{sura}_{aya}\"", m => m.Value.Replace("\" id=", " play\" id="));
            return;
        }
        int page = q.PageOf(sura, aya);
        CountAndRemember(page);
        Render(SuraMode ? sura : 0, page, null, null);
    }

    /// <summary>ينزّل آيات السورة كلها للاستماع بلا إنترنت.</summary>
    private async void DownloadSura()
    {
        var q = _h.Quran();
        if (q == null || _downloading) return;
        _downloading = true;
        int sura = _mSura, total = q.Suras[sura - 1].Ayas, failed = 0;
        try
        {
            for (int a = 1; a <= total; a++)
            {
                if (!MuallimActive) { _mStatus = $"تحميل سورة {q.SuraName(sura)}: {a} من {total}"; PushPlayer(); }
                try { await MuallimAudio.GetAsync(sura, a); }
                catch (Exception ex) { failed++; Data.Log.Error($"muallim download {sura}:{a}", ex); if (failed >= 3) break; }
            }
            _mStatus = failed == 0 ? $"سورة {q.SuraName(sura)} محفوظة على الجهاز ✓ تعمل بلا إنترنت." : "توقف التحميل: تحقّق من الاتصال بالإنترنت.";
        }
        finally { _downloading = false; PushPlayer(); }
    }

    // =====================================================================
    //  الشكل
    // =====================================================================

    private const string PlayerCss =
        "#mplayer{position:fixed;left:0;right:0;bottom:0;z-index:9;font-family:'Segoe UI',Tahoma,sans-serif;direction:rtl;display:none;line-height:1.4;text-align:right}" +
        "#mplayer.on{display:block}" +
        ".mp{background:#2b2620;color:#f3ecdc;padding:12px 22px 10px;box-shadow:0 -6px 18px rgba(0,0,0,.25)}" +
        ".mp-row{display:grid;grid-template-columns:1fr auto 1fr;align-items:center;gap:16px}" +
        ".mp-who{display:flex;gap:12px;align-items:center}.mp-av{width:44px;height:44px;border-radius:50%;background:#8c621e;display:grid;place-items:center;font-size:20px}" +
        ".mp-who strong{display:block;font-size:15px}.mp-who small{color:#c9bda3;font-size:12px}" +
        ".mp-tr{display:flex;align-items:center;gap:16px}" +
        ".mp-big{width:58px;height:58px;border-radius:50%;background:#d9a441;color:#2b2620;border:0;font-size:22px;cursor:pointer}.mp-big:hover{background:#e8b552}" +
        ".mp-sm{background:#3d362d;color:#f3ecdc;border:0;border-radius:20px;padding:8px 14px;font:13px 'Segoe UI',sans-serif;cursor:pointer}.mp-sm:hover{background:#4d4539}.mp-sm:disabled{opacity:.5;cursor:default}" +
        ".mp-now{text-align:left}.mp-now strong{font-size:16px;display:block}.mp-now span{font-size:12px;color:#c9bda3}" +
        ".mp-dots{display:flex;gap:6px;justify-content:flex-end;margin-top:6px}.mp-dot{width:11px;height:11px;border-radius:50%;background:#5a5144}.mp-dot.f{background:#d9a441}" +
        ".mp-hifz{margin-top:10px;background:#352f27;border:1px solid #4a4236;border-radius:12px;padding:10px 14px}" +
        ".mp-hifz h4{margin:0 0 8px;font-size:13px;color:#e8c77a;font-weight:600}" +
        ".mp-grid{display:flex;flex-wrap:wrap;gap:10px 26px;font-size:13px;color:#c9bda3}" +
        ".mp-opt{display:flex;align-items:center;gap:8px;white-space:nowrap}" +
        ".mp-seg{display:flex;background:#2b2620;border-radius:20px;padding:3px}.mp-seg button{background:transparent;border:0;color:#e9dfc8;padding:5px 11px;border-radius:16px;font:13px 'Segoe UI',sans-serif;cursor:pointer}" +
        ".mp-seg button.on{background:#d9a441;color:#2b2620;font-weight:600}" +
        ".mp-num{display:inline-flex;align-items:center;background:#2b2620;border-radius:16px;padding:2px}.mp-num button{background:transparent;border:0;color:#fff;width:26px;height:26px;border-radius:50%;cursor:pointer;font-size:15px}.mp-num button:hover{background:#4d4539}" +
        ".mp-num strong{min-width:30px;text-align:center;color:#fff}" +
        ".mp-foot{display:flex;align-items:center;gap:12px;margin-top:8px}.mp-credit{flex:1;font-size:11px;color:#9c917c}" +
        "body.mp-pad{padding-bottom:calc(60vh + 230px)}" +
        "body.mhide .a{filter:blur(7px);transition:filter .2s}body.mhide .a:hover{filter:none}";

    /// <summary>يرسم المشغّل من حالته (JSON من C#) ويرسل ضغطاته «m:…».</summary>
    private const string PlayerScript = """
        function masarPlayer(s) {
          const box = document.getElementById('mplayer'); if (!box) return;
          if (!s) { box.className = ''; box.innerHTML = ''; document.body.classList.remove('mp-pad', 'mhide'); return; }
          box.className = 'on'; document.body.classList.add('mp-pad'); document.body.classList.toggle('mhide', !!s.hide);
          const ar = n => String(n).replace(/\d/g, d => '٠١٢٣٤٥٦٧٨٩'[d]);
          const seg = (key, items, cur) => '<div class="mp-seg">' + items.map(([v, t]) => `<button data-m="${key}:${v}" class="${v === cur ? 'on' : ''}">${t}</button>`).join('') + '</div>';
          const num = (key, v, min, max) => `<span class="mp-num"><button data-m="${key}:${Math.max(min, v - 1)}" title="أقل">−</button><strong>${ar(v)}</strong><button data-m="${key}:${Math.min(max, v + 1)}" title="أكثر">+</button></span>`;
          let dots = ''; if (s.playing && !s.link && s.rep > 1) for (let i = 0; i < s.rep; i++) dots += `<span class="mp-dot${i <= s.repDone ? ' f' : ''}"></span>`;
          const loopTxt = s.playing && s.loop !== 1 ? ` · المقطع: المرة ${ar(s.loopNow)}${s.loop ? ' من ' + ar(s.loop) : ''}` : '';
          const line = s.status ? s.status
            : s.waiting ? '🗣 ردّد بعد الشيخ…'
            : !s.playing ? 'اضغط ▶ أو اضغط أي آية لتبدأ منها'
            : s.link ? `🔗 ربط: من الآية ${ar(s.link.split('-')[0])} إلى ${ar(s.link.split('-')[1])}${loopTxt}`
            : (s.rep > 1 ? `الآية: المرة ${ar(s.repDone + 1)} من ${ar(s.rep)}` : 'استمع ثم ردّد بعد الشيخ') + loopTxt;
          box.innerHTML = `<div class="mp"><div class="mp-row">
            <div class="mp-who"><div class="mp-av">🎧</div><div><strong>المصحف المعلم</strong><small>الشيخ محمود خليل الحصري</small></div></div>
            <div class="mp-tr"><button class="mp-sm" data-m="prev">→ الآية السابقة</button>
              <button class="mp-big" data-m="play" title="${s.playing ? 'إيقاف' : 'تشغيل'}">${s.playing ? '⏸' : '▶'}</button>
              <button class="mp-sm" data-m="next">الآية التالية ←</button></div>
            <div class="mp-now"><strong>${s.sura} · الآية ${ar(s.aya)} من ${ar(s.of)}</strong><span>${line}</span><div class="mp-dots">${dots}</div></div>
          </div>
          <div class="mp-hifz"><h4>📘 الحفظ</h4><div class="mp-grid">
            <div class="mp-opt">المقطع: من الآية ${num('from', s.from, 1, s.max)} إلى ${num('to', s.to, 1, s.max)}</div>
            <div class="mp-opt">كرّر كل آية ${seg('repeat', [[1, 'مرة'], [3, '٣'], [5, '٥'], [10, '١٠'], [20, '٢٠']], s.repeat)}</div>
            <div class="mp-opt">ثم كرّر المقطع ${seg('loop', [[1, 'مرة'], [3, '٣'], [5, '٥'], [0, 'دائمًا']], s.loop)}</div>
            <div class="mp-opt">الطريقة ${seg('mode', [[0, 'آية آية'], [1, 'ربط تراكمي']], s.mode)}</div>
            <div class="mp-opt">وقت الترديد ${seg('pause', [[0, 'كالتسجيل'], [1, 'أطول'], [2, 'أطول كثيرًا']], s.pause)}</div>
            <div class="mp-opt">سرعة التلاوة ${seg('rate', [[75, 'أبطأ'], [100, 'عادية'], [125, 'أسرع']], s.rate)}</div>
            <div class="mp-opt">اختبر حفظك ${seg('hide', [[0, 'النص ظاهر'], [1, 'أخفِ النص']], s.hide)}</div>
          </div></div>
          <div class="mp-foot"><span class="mp-credit">${s.credit}${s.hide ? ' — النص مخفي: مرّر الفأرة على آية لتظهر.' : ''}${s.mode ? ' — الربط التراكمي: بعد كل آية جديدة تُقرأ الآيات من أول المقطع حتى هي.' : ''}</span>
            <button class="mp-sm" data-m="download" ${s.downloading ? 'disabled' : ''}>⬇ حمّل السورة للاستماع بلا إنترنت</button></div></div>`;
        }
        document.addEventListener('click', e => { const b = e.target.closest('#mplayer [data-m]'); if (b) { e.stopPropagation(); if (!b.disabled) post('m:' + b.dataset.m); } }, true);
        """;
}
