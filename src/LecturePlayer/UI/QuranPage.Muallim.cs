using System.Diagnostics;
using LecturePlayer.Data;

namespace LecturePlayer.UI;

/// <summary>تشغيل صوت آية (يوفّره البرنامج بمشغّل VLC منفصل عن مشغّل المحاضرات). ended(true) = انتهت، ended(false) = تعذّر تشغيلها.</summary>
internal interface IQuranAudio
{
    void Play(string file, Action<bool> ended);
    void Stop();
}

/// <summary>
/// «المصحف المعلم» داخل صفحة المصحف: الشيخ الحصري يقرأ الآية ويسكت لترديدها (السكتة في التسجيل نفسه)، ثم التالية.
/// تكرار كل آية، وتكرار المقطع، والآية الجارية مظلَّلة والصفحة تتبعها، والضغط على آية يبدأ منها.
/// </summary>
internal sealed partial class QuranPage
{
    private readonly PillButton _muallim = new("🎧  المصحف المعلم");
    private readonly FlowLayoutPanel _mBar = new() { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.RightToLeft, WrapContents = true, Visible = false, Padding = new Padding(0, 2, 0, 4) };
    private readonly PillButton _mPlay = new("▶  استمع", PillStyle.Primary), _mPrev = new("الآية السابقة"), _mNext = new("الآية التالية"), _mDownload = new("⬇  حمّل السورة");
    private readonly NumberBox _mFrom = new() { Minimum = 1, Maximum = 286, Value = 1 }, _mTo = new() { Minimum = 1, Maximum = 286, Value = 1 };
    private readonly SelectBox _mRepeat = new(), _mPause = new(), _mLoop = new();
    private readonly Label _mStatus = new() { AutoSize = false, Size = new Size(520, 30), TextAlign = ContentAlignment.MiddleRight };
    private static readonly int[] RepeatValues = { 1, 3, 5, 10 }, PauseValues = { 0, 1, 2 }, LoopValues = { 1, 3, 0 };
    private static readonly double[] PauseFactors = { 0, 0.5, 1 };

    private HashSet<(int, int)> _shown = new();
    private int _mSura = 1;
    private MuallimPlan? _plan;
    private int _gen;
    private bool _mSettingUi, _downloading;
    private readonly Stopwatch _ayahClock = new();
    private readonly System.Windows.Forms.Timer _pauseTimer = new();
    private CancellationTokenSource? _mCts;

    private bool MuallimActive => _plan != null;
    /// <summary>الآية التي تُقرأ الآن (أو null).</summary>
    private (int Sura, int Aya)? PlayingAyah => _plan?.Current;

    internal bool MuallimActiveForTest => MuallimActive;
    internal (int Sura, int Aya)? PlayingForTest => PlayingAyah;
    internal string MuallimStatusForTest => _mStatus.Text;
    internal (int Sura, int From, int To) MuallimRangeForTest => (_mSura, (int)_mFrom.Value, (int)_mTo.Value);
    internal bool MuallimBarVisibleForTest => _mBar.Visible;
    internal void ShowMuallimBarForTest(bool on) => SetMuallimBar(on);

    private void BuildMuallimBar()
    {
        _muallim.Visible = _h.Audio != null;
        _muallim.Click += (_, _) => SetMuallimBar(!_mBar.Visible);
        FormKit.Style(_mFrom); _mFrom.Size = new Size(80, 34);
        FormKit.Style(_mTo); _mTo.Size = new Size(80, 34);
        foreach (var (box, items, w) in new[]
        {
            (_mRepeat, new[] { "كل آية مرة", "كل آية 3 مرات", "كل آية 5 مرات", "كل آية 10 مرات" }, 150),
            (_mPause, new[] { "وقت الترديد كما في التسجيل", "وقت ترديد أطول", "وقت ترديد أطول كثيرًا" }, 210),
            (_mLoop, new[] { "المقطع مرة", "المقطع 3 مرات", "المقطع بلا توقف" }, 150),
        })
        {
            FormKit.Style(box); box.Size = new Size(w, 34);
            box.Items.AddRange(items);
        }
        var s = _h.Settings();
        _mSettingUi = true;
        _mRepeat.SelectedIndex = Math.Max(0, Array.IndexOf(RepeatValues, s.MuallimRepeat));
        _mPause.SelectedIndex = Math.Max(0, Array.IndexOf(PauseValues, s.MuallimPause));
        _mLoop.SelectedIndex = Math.Max(0, Array.IndexOf(LoopValues, s.MuallimLoop));
        _mSettingUi = false;
        _mRepeat.SelectedIndexChanged += (_, _) => SaveMuallimChoice();
        _mPause.SelectedIndexChanged += (_, _) => SaveMuallimChoice();
        _mLoop.SelectedIndexChanged += (_, _) => SaveMuallimChoice();
        _mFrom.ValueChanged += (_, _) => { if (!_mSettingUi && _mTo.Value < _mFrom.Value) _mTo.Value = _mFrom.Value; };
        _mTo.ValueChanged += (_, _) => { if (!_mSettingUi && _mFrom.Value > _mTo.Value) _mFrom.Value = _mTo.Value; };

        Label L(string t) => new() { Text = t, AutoSize = false, Size = new Size(TextRenderer.MeasureText(t, Font).Width + 8, 34), TextAlign = ContentAlignment.MiddleCenter };
        _mBar.Controls.AddRange(new Control[] { _mPlay, _mPrev, _mNext, L("من الآية"), _mFrom, L("إلى"), _mTo, _mRepeat, _mPause, _mLoop, _mDownload, _mStatus });
        _mStatus.Font = new Font("Segoe UI", 8.5f);
        _mStatus.Text = MuallimAudio.Credit;
        _mStatus.Cursor = Cursors.Hand;
        _mStatus.Click += (_, _) => { try { Process.Start(new ProcessStartInfo(MuallimAudio.SiteUrl) { UseShellExecute = true }); } catch { } };

        _mPlay.Click += (_, _) => { if (MuallimActive) StopMuallim(); else StartMuallim(); };
        _mPrev.Click += (_, _) => StepAyah(-1);
        _mNext.Click += (_, _) => StepAyah(+1);
        _mDownload.Click += (_, _) => DownloadSura();
        _pauseTimer.Tick += (_, _) => { _pauseTimer.Stop(); AfterAyah(_pauseGen); };
    }

    private int _pauseGen;

    private void SetMuallimBar(bool on)
    {
        if (_h.Audio == null) on = false;
        _mBar.Visible = on;
        _muallim.Style = on ? PillStyle.Primary : PillStyle.Ghost;
        if (!on) StopMuallim();
    }

    private void SaveMuallimChoice()
    {
        if (_mSettingUi) return;
        var s = _h.Settings();
        s.MuallimRepeat = RepeatValues[Math.Max(0, _mRepeat.SelectedIndex)];
        s.MuallimPause = PauseValues[Math.Max(0, _mPause.SelectedIndex)];
        s.MuallimLoop = LoopValues[Math.Max(0, _mLoop.SelectedIndex)];
        _h.SaveSettings();
    }

    /// <summary>المقطع الافتراضي = آيات السورة الأولى في الصفحة المعروضة (أو السورة كلها في عرض السورة).</summary>
    private void ResetMuallimRange(IReadOnlyList<Quran.Ayah> ayahs)
    {
        if (ayahs.Count == 0) return;
        int sura = ayahs[0].Sura;
        var inSura = ayahs.Where(a => a.Sura == sura).ToList();
        SetRange(sura, inSura[0].Aya, inSura[^1].Aya);
    }

    private void SetRange(int sura, int from, int to)
    {
        var q = _h.Quran();
        if (q == null) return;
        int max = q.Suras[sura - 1].Ayas;
        _mSettingUi = true;
        _mSura = sura;
        _mFrom.Maximum = _mTo.Maximum = max;
        _mFrom.Value = Math.Clamp(from, 1, max);
        _mTo.Value = Math.Clamp(Math.Max(to, from), 1, max);
        _mSettingUi = false;
    }

    internal void StartMuallim()
    {
        if (_h.Audio == null || _h.Quran() == null) return;
        var ayahs = Enumerable.Range((int)_mFrom.Value, (int)_mTo.Value - (int)_mFrom.Value + 1).Select(a => (_mSura, a)).ToList();
        StopMuallim();
        _plan = new MuallimPlan(ayahs, RepeatValues[Math.Max(0, _mRepeat.SelectedIndex)], LoopValues[Math.Max(0, _mLoop.SelectedIndex)]);
        if (_scrolling) SetScrolling(false);
        _mPlay.Text = "⏸  إيقاف";
        PlayCurrent();
    }

    /// <summary>الضغط على آية والشريط ظاهر: يبدأ منها (وحتى نهاية المقطع إن كانت داخله، وإلا حتى آخر الصفحة).</summary>
    private void MuallimStartAt(int sura, int aya)
    {
        if (_h.Audio == null) return;
        if (_plan != null && _plan.IndexOf(sura, aya) is int i and >= 0)
        {
            _plan.JumpTo(i);
            _pauseTimer.Stop();
            _gen++;
            PlayCurrent();
            return;
        }
        int to = sura == _mSura && (int)_mTo.Value >= aya ? (int)_mTo.Value
            : _shown.Where(x => x.Item1 == sura).Select(x => x.Item2).DefaultIfEmpty(aya).Max();
        SetRange(sura, aya, to);
        StartMuallim();
    }

    internal void MuallimStartAtForTest(int sura, int aya) => MuallimStartAt(sura, aya);

    private void StepAyah(int delta)
    {
        if (_plan == null) { StartMuallim(); return; }
        _plan.JumpTo(_plan.Index + delta);
        _pauseTimer.Stop();
        _gen++;
        PlayCurrent();
    }

    /// <summary>يوقف التلاوة (من الزر، أو عند الأذان، أو عند إخفاء «عبادتي»).</summary>
    internal void StopMuallim()
    {
        _gen++;
        _pauseTimer.Stop();
        _mCts?.Cancel();
        _mCts = null;
        bool was = _plan != null;
        _plan = null;
        _ayahClock.Reset();
        try { _h.Audio?.Stop(); } catch (Exception ex) { Data.Log.Error("muallim stop", ex); }
        _mPlay.Text = "▶  استمع";
        if (was)
        {
            Exec("masarPlay(null)");
            HtmlForTest = HtmlForTest.Replace(" play\"", "\"");
            _mStatus.Text = MuallimAudio.Credit;
        }
    }

    private async void PlayCurrent()
    {
        if (_plan == null || _h.Audio == null) return;
        int gen = ++_gen;
        var (s, a) = _plan.Current;
        FollowAyah(s, a);
        string rep = _plan.Repeat > 1 ? $" (مرة {_plan.RepeatDone + 1} من {_plan.Repeat})" : "";
        _mStatus.Text = $"🎧  {_h.Quran()?.SuraName(s)} — الآية {a}{rep}";
        string path;
        try
        {
            if (!MuallimAudio.Has(s, a)) _mStatus.Text = $"جارٍ تحميل الآية {a}…";
            _mCts ??= new CancellationTokenSource();
            path = await MuallimAudio.GetAsync(s, a, _mCts.Token);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            if (gen != _gen) return;
            Data.Log.Error($"muallim download {s}:{a}", ex);
            StopMuallim();
            _mStatus.Text = "تعذّر تحميل صوت الآية. تحقّق من الاتصال بالإنترنت (ما حمّلته من قبل يعمل بدونه).";
            return;
        }
        if (gen != _gen || _plan == null) return;
        _mStatus.Text = $"🎧  {_h.Quran()?.SuraName(s)} — الآية {a}{rep}";
        Prefetch();
        _ayahClock.Restart();
        try { _h.Audio.Play(path, ok => OnAyahEnded(gen, ok)); }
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
            StopMuallim();
            _mStatus.Text = $"تعذّر تشغيل صوت الآية {a}.";
            try { File.Delete(MuallimAudio.PathOf(s, a)); } catch { }   // قد يكون الملف تالفًا: يُنزَّل من جديد في المرة القادمة
            return;
        }
        // تسجيل الحصري المعلم فيه سكتة للترديد بعد كل مقطع؛ «أطول» يضيف فوقها نصف مدة الآية أو مثلها (حتى 30 ثانية)
        double factor = PauseFactors[Math.Max(0, _mPause.SelectedIndex)];
        var elapsed = _ayahClock.Elapsed;
        _ayahClock.Reset();
        int wait = (int)Math.Min(30_000, elapsed.TotalMilliseconds * factor);
        if (wait < 200) { AfterAyah(gen); return; }
        _mStatus.Text = "🗣  ردّد الآية…";
        _pauseGen = gen;
        _pauseTimer.Interval = wait;
        _pauseTimer.Start();
    }

    private void AfterAyah(int gen)
    {
        if (gen != _gen || _plan == null) return;
        if (_plan.Advance()) { PlayCurrent(); return; }
        StopMuallim();
        _mStatus.Text = "انتهى المقطع ✓";
    }

    internal void AyahEndedForTest(bool ok) => OnAyahEnded(_gen, ok);
    /// <summary>للفحص: ينهي وقت الترديد الجاري الآن (إن كان قصيرًا فقد انتقل بالفعل، فلا يُنتقل مرتين).</summary>
    internal void AfterPauseForTest() { if (!_pauseTimer.Enabled) return; _pauseTimer.Stop(); AfterAyah(_gen); }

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
        _mDownload.Enabled = false;
        int sura = _mSura, total = q.Suras[sura - 1].Ayas, failed = 0;
        try
        {
            for (int a = 1; a <= total; a++)
            {
                if (!MuallimActive) _mStatus.Text = $"تحميل سورة {q.SuraName(sura)}: {a} من {total}";
                try { await MuallimAudio.GetAsync(sura, a); }
                catch (Exception ex) { failed++; Data.Log.Error($"muallim download {sura}:{a}", ex); if (failed >= 3) break; }
            }
            if (!MuallimActive)
                _mStatus.Text = failed == 0 ? $"سورة {q.SuraName(sura)} محفوظة على الجهاز ✓ تعمل بلا إنترنت." : "توقف التحميل: تحقّق من الاتصال بالإنترنت.";
        }
        finally { _downloading = false; _mDownload.Enabled = true; }
    }
}
