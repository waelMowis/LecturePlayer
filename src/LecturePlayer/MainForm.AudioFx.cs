using LecturePlayer.Data;
using LecturePlayer.Data.AudioFx;
using LecturePlayer.UI;
using LibVLCSharp.Shared;

namespace LecturePlayer;

/// <summary>
/// الصوت والمؤثرات والميكسر: اختيار المؤثر (العام أو الخاص بالدورة)، ربط محرك الصوت بالمشغل أو فكه،
/// الرجوع التلقائي لمخرج VLC العادي مع معادله إن فشل جهاز الصوت، ومستويات قنوات الميكسر.
/// «الصوت الأصلي» = المسار القديم لـ VLC حرفيًا (المحرك غير مربوط).
/// </summary>
internal sealed partial class MainForm
{
    private readonly FxEngine _fx = new();
    /// <summary>فشل جهاز الصوت في هذه الجلسة: المعادل فقط عبر VLC (حتى يطلب المستخدم المحاولة من جديد).</summary>
    private bool _fxFallback;
    private string? _fxFallbackWhy;
    private long _fxResumeMs = -1;
    private bool _fxResumePaused;
    internal FxEngine FxEngineForTest => _fx;

    private AudioFxSettings Afx => _settings.AudioFx ??= new AudioFxSettings();

    /// <summary>قبل إنشاء VLC: إعداد «توحيد مستوى الصوت» القديم (normvol) يصير المؤثر «فيديو عام» مرة واحدة، وتُصلح القيم التالفة.</summary>
    private void MigrateAudioSettings()
    {
        var a = Afx;
        a.UserPresets ??= new();
        a.UserPresets.RemoveAll(p => p == null || string.IsNullOrWhiteSpace(p.Id) || p.Params == null);
        foreach (var p in a.UserPresets) p.Params = p.Params.Sanitized();
        if (a.Custom != null) a.Custom = a.Custom.Sanitized();
        if (FindPreset(a.PresetId) == null && a.PresetId != FxPresets.CustomId) a.PresetId = FxPresets.OriginalId;
        if (a.PresetId == FxPresets.CustomId && a.Custom == null) a.PresetId = FxPresets.OriginalId;
        if (!a.MigratedNormalize)
        {
            a.MigratedNormalize = true;
            if (_settings.NormalizeAudio && a.PresetId == FxPresets.OriginalId) a.PresetId = "general";
            _settings.NormalizeAudio = false;
        }
        _fx.SyncMs = Math.Clamp(a.SyncMs, 0, 500);
    }

    private void InitAudioFx()
    {
        _fx.Failed += why => Ui(() => FxOutputFailed(why));
        ApplyFx(restart: false);
    }

    private FxPreset? FindPreset(string? id) => FxPresets.Find(id, Afx.UserPresets);

    /// <summary>الدورة التي يُطبَّق مؤثرها الآن (الفيديو الحالي، وإلا المحددة في القائمة).</summary>
    private Course? FxCourse() => _currentGroup != null ? _library.FindCourseOf(_currentGroup) : null;

    /// <summary>معرّف المؤثر الفعلي للدورة (الخاص بها، وإلا العام).</summary>
    private string FxPresetIdFor(Course? c)
    {
        if (c?.AudioPreset is { } id && FindPreset(id) != null) return id;
        return Afx.PresetId;
    }

    internal FxParams EffectiveFx(Course? c)
    {
        string id = FxPresetIdFor(c);
        if (id == FxPresets.CustomId && Afx.Custom != null) return Afx.Custom;
        return (FindPreset(id) ?? FxPresets.BuiltIn[0]).Params;
    }

    internal string FxPresetName(string id) =>
        id == FxPresets.CustomId ? "معدَّل (غير محفوظ)" : FindPreset(id)?.Name ?? "الصوت الأصلي";

    /// <summary>هل المؤثرات تعمل الآن (لا «الصوت الأصلي»)؟</summary>
    internal bool FxOn => !EffectiveFx(FxCourse()).IsNeutral;

    /// <summary>
    /// يطبّق مؤثر الدورة الحالية: يربط المحرك أو يفكه، ويرسل الإعدادات للمحرك ولصفحة يوديمي.
    /// restart = يعاد فتح الفيديو الحالي من الثانية نفسها إن تغيّر ربط المحرك (يسري تغيير المخرج على الفيديو التالي فقط في VLC).
    /// </summary>
    internal void ApplyFx(bool restart)
    {
        var p = EffectiveFx(FxCourse());
        bool want = !p.IsNeutral;
        bool changed = false;
        if (want && !_fxFallback)
        {
            if (!_fx.Attached)
            {
                if (_fx.Attach(_mp, Afx.OutputDeviceId)) changed = true;
                else FxOutputFailed("تعذّر فتح جهاز الصوت");
            }
            _fx.Chain.SetParams(p);
        }
        else if (_fx.Attached)
        {
            _fx.Detach(_mp);
            changed = true;
        }
        // الوضع الاحتياطي (أو الصوت الأصلي): معادل VLC نفسه
        ApplyVlcEqualizer(want && _fxFallback ? p : null);
        ApplyLectureVolume();
        _udemyPane?.SetAudioFx(WebFx.Json(want ? p : null), WebChannel());
        if (changed && restart) RestartForFx();
    }

    private bool _vlcEqSet;

    private void ApplyVlcEqualizer(FxParams? p)
    {
        try
        {
            if (p == null)
            {
                if (_vlcEqSet) { _mp.UnsetEqualizer(); _vlcEqSet = false; }
                return;
            }
            var eq = new Equalizer();
            try
            {
                var g = FxParams.Fix(p.Eq);
                for (uint i = 0; i < Math.Min(eq.BandCount, (uint)g.Length); i++)
                    eq.SetAmp(Math.Clamp(g[i] + (i == 5 ? p.PresenceDb : 0), -20, 20), i);
                eq.SetPreamp(Math.Clamp(p.PreampDb + (p.Compressor ? p.CompMakeupDb * 0.5f : 0), -20, 20));
                _mp.SetEqualizer(eq);
                _vlcEqSet = true;
            }
            finally { (eq as IDisposable)?.Dispose(); }
        }
        catch (Exception ex) { Log.Error("vlc equalizer", ex); }
    }

    /// <summary>مستوى المحاضرة = الصوت العام × قناة المحاضرة في الميكسر.</summary>
    private void ApplyLectureVolume()
    {
        var a = Afx;
        float level = AudioFxSettings.Level(a.LectureLevel) / 100f;
        if (_fx.Attached)
        {
            _fx.SetChannel(level, a.LectureMuted);
            _mp.Volume = _settings.Volume;
        }
        else _mp.Volume = a.LectureMuted ? 0 : Math.Clamp((int)Math.Round(_settings.Volume * level), 0, MaxVolume);
    }

    /// <summary>مستوى قناة المنصات (يوديمي) 0..2.</summary>
    private double WebChannel() => Afx.WebMuted ? 0 : AudioFxSettings.Level(Afx.WebLevel) / 100.0;

    /// <summary>مستوى قناة العبادة والتنبيهات (0..200).</summary>
    private int IbadaVolume() => Afx.IbadaMuted ? 0 : AudioFxSettings.Level(Afx.IbadaLevel);

    /// <summary>يعيد فتح الفيديو الحالي من موضعه (وحالته) لكي يسري تغيير مخرج الصوت.</summary>
    private void RestartForFx()
    {
        var media = _currentMedia;
        if (media == null || UdemyActive) return;
        var state = _mp.State;
        if (state is not (VLCState.Playing or VLCState.Paused or VLCState.Buffering or VLCState.Opening)) return;
        long t = _currentLive == null ? _mp.Time : -1;
        _fxResumeMs = t > 0 ? t : -1;
        _fxResumePaused = state == VLCState.Paused;
        int gen = _mediaGen;
        StopVlcInBackground();
        _vlcStop.ContinueWith(_ =>
        {
            try
            {
                BeginInvoke(() =>
                {
                    if (IsDisposed || gen != _mediaGen || !ReferenceEquals(_currentMedia, media)) return;
                    _mp.Play(media);
                });
            }
            catch (InvalidOperationException) { }
        }, TaskScheduler.Default);
    }

    /// <summary>من OnPlaying: الرجوع لموضع الفيديو بعد إعادة فتحه للمؤثرات.</summary>
    private void ApplyFxResume()
    {
        if (_fxResumeMs > 0) { try { _mp.Time = _fxResumeMs; } catch { } }
        _fxResumeMs = -1;
        if (_fxResumePaused) { _fxResumePaused = false; try { _mp.SetPause(true); } catch { } }
    }

    private void FxOutputFailed(string why)
    {
        if (_fxFallback) return;
        _fxFallback = true;
        _fxFallbackWhy = why;
        Log.Info("fx: output failed, back to VLC output: " + why);
        bool was = _fx.Attached;
        if (was) _fx.Detach(_mp);
        ApplyFx(restart: false);
        if (was) RestartForFx();
        ShowBanner("تعذّر تشغيل المؤثرات على جهاز الصوت، فعاد الصوت إلى الوضع العادي مع المعادل فقط", BannerKind.Warning,
            "حاول مرة أخرى", () => RetryFx(), seconds: 15, key: "fx");
        _fxForm?.RefreshState();
    }

    internal void RetryFx()
    {
        _fxFallback = false;
        _fxFallbackWhy = null;
        HideBanner("fx");
        ApplyFx(restart: true);
        _fxForm?.RefreshState();
    }

    /// <summary>حالة المحرك بكلمات (تظهر في اللوحة).</summary>
    internal string FxStatusText()
    {
        if (!FxOn) return "الصوت الأصلي: بلا معالجة";
        if (_fxFallback) return "الوضع الاحتياطي (معادل VLC فقط): " + (_fxFallbackWhy ?? "");
        if (_fx.Attached) return $"المؤثرات تعمل على «{_fx.OutputName}» ({_fx.SampleRate:N0} هرتز)";
        return "المؤثرات متوقفة";
    }

    // ---------------- أوامر ----------------

    /// <summary>Shift+E: بين «الصوت الأصلي» وآخر مؤثر استُخدم.</summary>
    internal void ToggleFx()
    {
        var c = FxCourse();
        bool on = FxOn;
        if (on)
        {
            string cur = FxPresetIdFor(c);
            if (cur != FxPresets.OriginalId) Afx.LastEffectId = cur;
            if (c?.AudioPreset != null) { c.AudioPreset = FxPresets.OriginalId; c.TouchInfo(); MarkFxCourseDirty(c); }
            else Afx.PresetId = FxPresets.OriginalId;
        }
        else
        {
            string next = Afx.LastEffectId is { } l && (FindPreset(l) != null || (l == FxPresets.CustomId && Afx.Custom != null)) && l != FxPresets.OriginalId ? l : "speech";
            if (c?.AudioPreset != null) { c.AudioPreset = next == FxPresets.CustomId ? null : next; c.TouchInfo(); MarkFxCourseDirty(c); }
            if (c?.AudioPreset == null) Afx.PresetId = next;
        }
        PushSharedAudioFx();
        SaveSettings();
        ApplyFx(restart: true);
        _fxForm?.RefreshAll();
        ShowStatus(FxOn ? "المؤثرات الصوتية: " + FxPresetName(FxPresetIdFor(c)) : "المؤثرات الصوتية متوقفة (الصوت الأصلي)", 2.5);
    }

    private void MarkFxCourseDirty(Course c)
    {
        try { MarkDirty(); } catch (Exception ex) { Log.Error("fx course save " + c.Id, ex); }
    }

    /// <summary>صوت العبادة والتنبيهات حسب قناته في الميكسر.</summary>
    private void ApplyIbadaVolume()
    {
        try { if (_ibadaSound != null) _ibadaSound.Volume = IbadaVolume(); } catch { }
    }

    private AudioFxForm? _fxForm;

    internal void ShowAudioFx()
    {
        if (_fxForm is { IsDisposed: false }) { _fxForm.Activate(); return; }
        _fxForm = new AudioFxForm(this);
        _fxForm.FormClosed += (_, _) => _fxForm = null;
        _fxForm.Show(this);
    }

    // ---------------- ما تستخدمه اللوحة ----------------

    internal AudioFxSettings AudioFxSettingsForPanel => Afx;
    internal Course? AudioFxCourse => FxCourse();
    internal string AudioFxPresetIdFor(Course? c) => FxPresetIdFor(c);
    internal int MasterVolume => _settings.Volume;
    internal void SetMasterVolume(int v) => SetVolume(v);
    internal (float In, float Out, float Reduction) FxMeters() =>
        _fx.Attached ? (_fx.Chain.InPeak, _fx.Chain.OutPeak, _fx.Chain.Reduction) : (0f, 0f, 0f);
    internal (float Mic, float Sys) RecordingLevels() => (_rec?.Mic?.Level ?? 0f, _rec?.Sys?.Level ?? 0f);
    internal bool RecordingNow => _rec != null;

    /// <summary>اللوحة غيّرت شيئًا: يُحفظ ويُطبَّق.</summary>
    internal void AudioFxChanged(bool courseChanged = false)
    {
        _fx.SyncMs = Math.Clamp(Afx.SyncMs, 0, 500);
        if (courseChanged && FxCourse() is { } c) { c.TouchInfo(); MarkFxCourseDirty(c); }
        PushSharedAudioFx();
        SaveSettings();
        ApplyFx(restart: true);
        ApplyIbadaVolume();
        if (_udemyPane != null && _udemyPane.Visible) _udemyPane.SetVolume(_settings.Volume);
    }

    // ---------------- المزامنة بين الأجهزة ----------------

    /// <summary>المكتبة التي تحمل الإعدادات المشتركة (لا مكتبة حصة).</summary>
    private bool SharedFxLibrary => HasLibrary && _library.LessonOf == null && !string.IsNullOrEmpty(_libraryPath);

    /// <summary>تغيير في المؤثرات على هذا الجهاز: يُكتب في المكتبة فيصل إلى أجهزة الحساب الأخرى مع المزامنة.</summary>
    internal void PushSharedAudioFx()
    {
        if (!SharedFxLibrary) return;
        var cur = SharedAudioFx.From(Afx, default);
        if (cur.SameAs(_library.AudioFx)) return;
        var stamp = Stamp.Next(_library.AudioFx?.UpdatedUtc ?? DateTime.MinValue);
        cur.UpdatedUtc = stamp;
        _library.AudioFx = cur;
        Afx.SharedUpdatedUtc = stamp;
        Log.Info("fx: settings shared with the library");
        try { MarkDirty(); } catch (Exception ex) { Log.Error("fx share", ex); }
    }

    /// <summary>
    /// بعد فتح المكتبة أو دمج تغييرات جهاز آخر: إعدادات أحدث في المكتبة تُطبَّق هنا. مكتبة بلا إعدادات بعد تأخذ إعدادات
    /// هذا الجهاز بوقت قديم، فأي تغيير حقيقي من جهاز آخر يغلبها.
    /// </summary>
    internal void PullSharedAudioFx()
    {
        if (!SharedFxLibrary) return;
        var s = _library.AudioFx;
        if (s == null)
        {
            var seed = SharedAudioFx.From(Afx, Afx.SharedUpdatedUtc > SeedStamp ? Afx.SharedUpdatedUtc : SeedStamp);
            _library.AudioFx = seed;
            if (Afx.SharedUpdatedUtc < seed.UpdatedUtc) Afx.SharedUpdatedUtc = seed.UpdatedUtc;
            try { MarkDirty(); } catch (Exception ex) { Log.Error("fx share seed", ex); }
            return;
        }
        if (s.UpdatedUtc <= Afx.SharedUpdatedUtc) return;
        if (!s.SameAs(SharedAudioFx.From(Afx, default)))
        {
            s.ApplyTo(Afx);
            Log.Info("fx: settings from another device applied");
            SaveSettings();
            ApplyFx(restart: true);
            ApplyIbadaVolume();
            if (_udemyPane != null && _udemyPane.Visible) _udemyPane.SetVolume(_settings.Volume);
            _fxForm?.RefreshAll();
        }
        else Afx.SharedUpdatedUtc = s.UpdatedUtc;
    }

    /// <summary>وقت قديم لأول نسخة تُكتب من جهاز لم يغيّر شيئًا بعد.</summary>
    private static readonly DateTime SeedStamp = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    internal void ChangeFxDevice(string? id)
    {
        Afx.OutputDeviceId = id;
        SaveSettings();
        if (_fx.Attached && !_fx.ChangeDevice(id)) FxOutputFailed("تعذّر فتح جهاز الصوت المختار");
    }
}
