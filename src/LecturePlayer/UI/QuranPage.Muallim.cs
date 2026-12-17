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
    /// <summary>مستوى صوت التلاوة بالمئة (0..100): يُطبَّق فورًا على الآية الجارية وعلى ما بعدها.</summary>
    void SetVolume(int percent);
}

/// <summary>
/// «المصحف المعلم»: مشغّل أسفل صفحة المصحف (داخل الصفحة نفسها فيُرسم من اليمين إلى اليسار كما ينبغي):
/// الشيخ الحصري يقرأ الآية ويسكت لترديدها (السكتة في التسجيل)، وتُكرَّر الآية والمقطع، والآية الجارية مظلّلة والصفحة تتبعها.
/// كل اختيار يُطبَّق فورًا أثناء التشغيل، والضغط على آية يبدأ منها.
/// </summary>
internal sealed partial class QuranPage
{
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

    private void BuildMuallimBar()
    {
        _pauseTimer.Tick += (_, _) => { _pauseTimer.Stop(); _waiting = false; AfterAyah(_pauseGen); };
    }

    private IbadaSettings S => _h.Settings();
    private int RepeatSetting => RepeatValues.Contains(S.MuallimRepeat) ? S.MuallimRepeat : 3;
    private int LoopSetting => LoopValues.Contains(S.MuallimLoop) ? S.MuallimLoop : 1;
    private int PauseSetting => Math.Clamp(S.MuallimPause, 0, PauseFactors.Length - 1);
    private int RateSetting => RateValues.Contains(S.MuallimRate) ? S.MuallimRate : 100;
    private int VolumeSetting => Math.Clamp(S.MuallimVolume, 0, 100);
    /// <summary>ما يُسمع فعلًا: صفر عند الكتم، وإلا المستوى المختار.</summary>
    internal int EffectiveVolume => S.MuallimMute ? 0 : VolumeSetting;
    private void ApplyVolume() { try { _h.Audio?.SetVolume(EffectiveVolume); } catch (Exception ex) { Data.Log.Error("muallim volume", ex); } }

    private void SetMuallimBar(bool on)
    {
        if (_h.Audio == null) on = false;
        if (on == _mOn) return;
        _mOn = on;
        if (!on) StopMuallim(quiet: true);
        _mStatus = "";
        PushPlayer();
        UpdateBars();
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
            ["vol"] = VolumeSetting, ["mute"] = S.MuallimMute ? 1 : 0,
        };
        return JsonSerializer.Serialize(o);
    }

    /// <summary>يحدّث المشغّل في الصفحة المعروضة (وفي نسخة الفحص من الصفحة).</summary>
    private void PushPlayer()
    {
        string json = _mOn ? PlayerJson() : "null";
        Exec($"masarPlayer({json})");
        HtmlForTest = ReplaceMarked(HtmlForTest, "/*player*/", $"masarPlayer({json});");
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
            case "vol" when arg >= 0 && arg <= 100:
                S.MuallimVolume = arg;
                if (arg > 0) S.MuallimMute = false;   // تحريك الشريط يلغي الكتم
                ApplyVolume();
                // أثناء السحب («m:vol:ن:live») لا يُعاد رسم اللوحة (يقطع السحب) ولا يُحفظ كل خطوة
                if (parts.Length >= 4 && parts[3] == "live") return;
                _h.SaveSettings();
                break;
            case "mute":
                S.MuallimMute = !S.MuallimMute;
                if (!S.MuallimMute && S.MuallimVolume == 0) S.MuallimVolume = 50;   // إلغاء الكتم على صفر لا يُسمع شيئًا
                _h.SaveSettings();
                ApplyVolume();
                break;
            case "close": SetMuallimBar(false); return;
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
        if (!_mOn) { _mOn = true; UpdateBars(); }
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
        ApplyVolume();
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
        CountAndRemember(page, new Quran.Ayah(sura, aya, ""));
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
        "#mplayer{display:none;position:fixed;top:0;right:0;bottom:0;width:372px;z-index:9;overflow-y:auto;box-sizing:border-box;padding:14px 14px 18px;" +
        "background:var(--ui,#1f1f23);border-left:1px solid var(--uiline,#34343a);box-shadow:-6px 0 18px rgba(0,0,0,.18);" +
        "font:13.5px 'Segoe UI',Tahoma,sans-serif;color:var(--uitext,#ececec);direction:rtl;text-align:right;line-height:1.45}" +
        "body.hasbar #mplayer{top:56px}#mplayer.on{display:block}body.mp-pad{padding-right:372px}" +
        "#mplayer .ic{flex:none}" +
        ".mp-head{display:flex;align-items:center;gap:10px;margin-bottom:12px}" +
        ".mp-av{width:40px;height:40px;border-radius:12px;background:var(--accsoft);color:var(--acc);display:grid;place-items:center}" +
        ".mp-head div{flex:1}.mp-head strong{display:block;font-size:15px}.mp-head small{color:var(--uimuted);font-size:12px}" +
        ".mp-x{background:transparent;border:0;color:var(--uimuted);width:32px;height:32px;border-radius:8px;cursor:pointer;display:grid;place-items:center}.mp-x:hover{background:var(--btnh);color:var(--uitext)}" +
        ".mp-card{background:var(--ui2);border:1px solid var(--uiline);border-radius:14px;padding:12px 14px;margin-bottom:10px}" +
        ".mp-card h4{margin:0 0 10px;font-size:13px;font-weight:700;color:var(--acc);display:flex;align-items:center;gap:6px}" +
        ".mp-now{text-align:center}.mp-sura{color:var(--uimuted);font-size:12.5px}.mp-aya{font-size:22px;font-weight:700;margin:2px 0}.mp-aya small{font-size:13px;font-weight:400;color:var(--uimuted)}" +
        ".mp-line{min-height:20px;font-size:12.5px;color:var(--uimuted)}" +
        ".mp-dots{display:flex;gap:6px;justify-content:center;margin:6px 0 2px;min-height:10px}.mp-dot{width:9px;height:9px;border-radius:50%;background:var(--uiline)}.mp-dot.f{background:var(--acc)}" +
        ".mp-tr{display:flex;align-items:center;justify-content:center;gap:14px;margin-top:10px}" +
        ".mp-big{width:56px;height:56px;border-radius:50%;background:var(--acc);color:var(--accfg);border:0;cursor:pointer;display:grid;place-items:center;box-shadow:0 4px 12px rgba(0,0,0,.2)}.mp-big:hover{filter:brightness(1.08)}" +
        ".mp-sk{width:40px;height:40px;border-radius:50%;background:var(--btn);border:1px solid var(--uiline);color:var(--uitext);cursor:pointer;display:grid;place-items:center}.mp-sk:hover{background:var(--btnh)}" +
        ".mp-f{margin-bottom:10px}.mp-f:last-child{margin-bottom:0}.mp-f label{display:block;font-size:12.5px;color:var(--uimuted);margin-bottom:5px}" +
        ".mp-seg{display:flex;background:var(--btn);border:1px solid var(--uiline);border-radius:10px;padding:3px;gap:2px}" +
        ".mp-seg button{flex:1;background:transparent;border:0;color:var(--uitext);padding:6px 4px;border-radius:7px;font:13px 'Segoe UI',sans-serif;cursor:pointer;white-space:nowrap}" +
        ".mp-seg button:hover{background:var(--btnh)}.mp-seg button.on{background:var(--acc);color:var(--accfg);font-weight:600}" +
        ".mp-range{display:flex;align-items:center;gap:8px}.mp-range span{color:var(--uimuted);font-size:12.5px}" +
        ".mp-num{flex:1;display:flex;align-items:center;background:var(--btn);border:1px solid var(--uiline);border-radius:10px;height:34px;overflow:hidden}" +
        ".mp-num button{width:32px;height:100%;background:transparent;border:0;color:var(--uitext);cursor:pointer;display:grid;place-items:center}.mp-num button:hover{background:var(--btnh)}" +
        ".mp-num input{flex:1;min-width:0;width:40px;height:100%;border:0;background:transparent;color:var(--uitext);text-align:center;font:600 14px 'Segoe UI',sans-serif;outline:none}" +
        ".mp-num input:focus{background:var(--accsoft)}" +
        ".mp-note{font-size:12px;color:var(--uimuted);margin-top:6px}" +
        ".mp-dl{width:100%;display:flex;align-items:center;justify-content:center;gap:8px;background:var(--btn);border:1px solid var(--uiline);color:var(--uitext);border-radius:10px;height:38px;font:13px 'Segoe UI',sans-serif;cursor:pointer}.mp-dl:hover{background:var(--btnh)}.mp-dl:disabled{opacity:.5;cursor:default}" +
        ".mp-vol{display:flex;align-items:center;gap:10px;margin-top:12px;padding-top:10px;border-top:1px solid var(--uiline)}" +
        ".mp-mute{width:34px;height:34px;flex:none;border-radius:10px;background:var(--btn);border:1px solid var(--uiline);color:var(--uitext);cursor:pointer;display:grid;place-items:center}.mp-mute:hover{background:var(--btnh)}.mp-mute.on{color:var(--acc);border-color:var(--acc)}" +
        ".mp-vol input[type=range]{flex:1;min-width:0;accent-color:var(--acc);height:20px;cursor:pointer}" +
        ".mp-vol .mp-pct{min-width:40px;text-align:center;font:600 13px 'Segoe UI',sans-serif;color:var(--uitext);font-variant-numeric:tabular-nums}" +
        ".mp-vol.muted input[type=range]{opacity:.45}" +
        ".mp-credit{font-size:11px;color:var(--uimuted);margin-top:10px;line-height:1.6}" +
        "body.mhide #mq .a{filter:blur(7px);transition:filter .2s}body.mhide #mq .a:hover{filter:none}";

    /// <summary>يرسم اللوحة الجانبية من حالتها (JSON من C#) ويرسل ضغطاتها «m:…». خانتا «من/إلى» تقبلان الكتابة من لوحة المفاتيح.</summary>
    private const string PlayerScript = """
        function masarPlayer(s) {
          const box = document.getElementById('mplayer'); if (!box) return;
          if (!s) { masarPlayer.pending = null; box.className = ''; box.innerHTML = ''; document.body.classList.remove('mp-pad', 'mhide'); return; }
          // أثناء سحب شريط الصوت لا يُعاد الرسم (يقطع السحب): تُرسم آخر حالة عند الإفلات
          if (masarPlayer.dragging) { masarPlayer.pending = s; return; }
          box.className = 'on'; document.body.classList.add('mp-pad'); document.body.classList.toggle('mhide', !!s.hide);
          const act = document.activeElement, typing = act && act.classList && act.classList.contains('mp-in') && box.contains(act) ? { k: act.dataset.k, v: act.value, a: act.selectionStart, b: act.selectionEnd } : null;
          const seg = (key, items, cur) => '<div class="mp-seg">' + items.map(([v, t]) => `<button data-m="${key}:${v}" class="${v === cur ? 'on' : ''}">${t}</button>`).join('') + '</div>';
          const num = (key, v, max) => `<div class="mp-num"><button data-m="${key}:${Math.min(max, v + 1)}" title="أكثر">${ico('plus', 15)}</button>`
            + `<input class="mp-in" data-k="${key}" data-max="${max}" type="text" inputmode="numeric" value="${v}" title="اكتب رقم الآية ثم Enter">`
            + `<button data-m="${key}:${Math.max(1, v - 1)}" title="أقل">${ico('minus', 15)}</button></div>`;
          let dots = ''; if (s.playing && !s.link && s.rep > 1) for (let i = 0; i < s.rep; i++) dots += `<span class="mp-dot${i <= s.repDone ? ' f' : ''}"></span>`;
          const loopTxt = s.playing && s.loop !== 1 ? ` · المقطع: المرة ${ar(s.loopNow)}${s.loop ? ' من ' + ar(s.loop) : ''}` : '';
          const line = s.status ? s.status
            : s.waiting ? '🗣 ردّد بعد الشيخ…'
            : !s.playing ? 'اضغط ▶ أو اضغط أي آية لتبدأ منها'
            : s.link ? `🔗 ربط: من الآية ${ar(s.link.split('-')[0])} إلى ${ar(s.link.split('-')[1])}${loopTxt}`
            : (s.rep > 1 ? `الآية: المرة ${ar(s.repDone + 1)} من ${ar(s.rep)}` : 'استمع ثم ردّد بعد الشيخ') + loopTxt;
          box.innerHTML = `
            <div class="mp-head"><span class="mp-av">${ico('head', 22)}</span><div><strong>المصحف المعلم</strong><small>الشيخ محمود خليل الحصري</small></div>
              <button class="mp-x" data-m="close" title="إغلاق">${ico('close', 18)}</button></div>
            <div class="mp-card mp-now">
              <div class="mp-sura">سورة ${s.sura}</div>
              <div class="mp-aya">الآية ${ar(s.aya)} <small>من ${ar(s.of)}</small></div>
              <div class="mp-line">${line}</div><div class="mp-dots">${dots}</div>
              <div class="mp-tr">
                <button class="mp-sk" data-m="prev" title="الآية السابقة">${ico('right', 20)}</button>
                <button class="mp-big" data-m="play" title="${s.playing ? 'إيقاف' : 'تشغيل'}">${ico(s.playing ? 'pause' : 'play', 24)}</button>
                <button class="mp-sk" data-m="next" title="الآية التالية">${ico('left', 20)}</button>
              </div>
              <div class="mp-vol${s.mute ? ' muted' : ''}">
                <button class="mp-mute${s.mute ? ' on' : ''}" data-m="mute" title="${s.mute ? 'إلغاء الكتم' : 'كتم الصوت'}">${ico(s.mute || !s.vol ? 'mute' : 'vol', 18)}</button>
                <input class="mp-vr" type="range" min="0" max="100" step="5" value="${s.mute ? 0 : s.vol}" title="مستوى صوت الشيخ" aria-label="مستوى الصوت">
                <span class="mp-pct">${ar(s.mute ? 0 : s.vol)}٪</span></div>
            </div>
            <div class="mp-card"><h4>📘 الحفظ</h4>
              <div class="mp-f"><label>المقطع</label><div class="mp-range"><span>من</span>${num('from', s.from, s.max)}<span>إلى</span>${num('to', s.to, s.max)}</div></div>
              <div class="mp-f"><label>كرّر كل آية</label>${seg('repeat', [[1, 'مرة'], [3, '٣'], [5, '٥'], [10, '١٠'], [20, '٢٠']], s.repeat)}</div>
              <div class="mp-f"><label>ثم كرّر المقطع</label>${seg('loop', [[1, 'مرة'], [3, '٣'], [5, '٥'], [0, 'دائمًا']], s.loop)}</div>
              <div class="mp-f"><label>الطريقة</label>${seg('mode', [[0, 'آية آية'], [1, 'ربط تراكمي']], s.mode)}
                ${s.mode ? '<div class="mp-note">بعد كل آية جديدة تُقرأ الآيات من أول المقطع حتى هي.</div>' : ''}</div>
            </div>
            <div class="mp-card"><h4>🎙 الاستماع</h4>
              <div class="mp-f"><label>وقت الترديد بعد الآية</label>${seg('pause', [[0, 'كالتسجيل'], [1, 'أطول'], [2, 'أطول كثيرًا']], s.pause)}</div>
              <div class="mp-f"><label>سرعة التلاوة</label>${seg('rate', [[75, 'أبطأ'], [100, 'عادية'], [125, 'أسرع']], s.rate)}</div>
            </div>
            <div class="mp-card"><h4>✅ اختبر حفظك</h4>${seg('hide', [[0, 'النص ظاهر'], [1, 'أخفِ النص']], s.hide)}
              ${s.hide ? '<div class="mp-note">النص مخفي: مرّر الفأرة على آية لتظهر.</div>' : ''}</div>
            <button class="mp-dl" data-m="download" ${s.downloading ? 'disabled' : ''}>${ico('save', 16)}حمّل السورة للاستماع بلا إنترنت</button>
            <div class="mp-credit">${s.credit}</div>`;
          box.querySelectorAll('.mp-in').forEach(inp => {
            const send = () => { const v = parseInt(String(inp.value).replace(/[٠-٩]/g, d => '٠١٢٣٤٥٦٧٨٩'.indexOf(d)), 10);
              const cur = inp.dataset.k === 'from' ? s.from : s.to;
              if (v >= 1) post('m:' + inp.dataset.k + ':' + Math.min(v, +inp.dataset.max)); else inp.value = cur; };
            inp.addEventListener('keydown', e => { e.stopPropagation(); if (e.key === 'Enter') inp.blur(); if (e.key === 'Escape') { inp.value = inp.dataset.k === 'from' ? s.from : s.to; inp.blur(); } });
            inp.addEventListener('change', send);
            inp.addEventListener('focus', () => inp.select());
          });
          box.querySelectorAll('.mp-vr').forEach(r => {
            const pct = r.parentElement.querySelector('.mp-pct');
            const end = () => { if (!masarPlayer.dragging) return; masarPlayer.dragging = false; post('m:vol:' + r.value);
              const p = masarPlayer.pending; masarPlayer.pending = null; if (p) masarPlayer(p); };
            r.addEventListener('pointerdown', () => { masarPlayer.dragging = true; });
            r.addEventListener('input', () => { pct.textContent = ar(+r.value) + '٪'; post('m:vol:' + r.value + ':live'); });
            r.addEventListener('change', () => { if (masarPlayer.dragging) end(); else post('m:vol:' + r.value); });
            r.addEventListener('pointerup', end); r.addEventListener('lostpointercapture', end);
            r.addEventListener('keydown', e => e.stopPropagation());   // الأسهم تحرّك الشريط لا صفحات المصحف
          });
          if (typing) { const inp = box.querySelector(`.mp-in[data-k="${typing.k}"]`); if (inp) { inp.value = typing.v; inp.focus(); try { inp.setSelectionRange(typing.a, typing.b); } catch (e) {} } }
        }
        document.addEventListener('click', e => { const b = e.target.closest('#mplayer [data-m]'); if (b) { e.stopPropagation(); if (!b.disabled) post('m:' + b.dataset.m); } }, true);
        """;
}
