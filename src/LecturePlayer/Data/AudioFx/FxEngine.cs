using System.Diagnostics;
using System.Runtime.InteropServices;
using LibVLCSharp.Shared;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace LecturePlayer.Data.AudioFx;

/// <summary>
/// صوت ينتظر دوره: كتل بتوقيتها (pts بساعة VLC). القارئ (جهاز الإخراج) يأخذ منها حسب الوقت:
/// كتلة مبكرة ← صمت حتى موعدها، كتلة متأخرة ← يُتخطى المتأخر منها. هكذا يبقى الصوت مع الصورة.
/// </summary>
internal sealed class PtsQueue
{
    private sealed class Chunk { public required float[] Data; public int Frames, Offset; public long Pts; }
    private readonly LinkedList<Chunk> _q = new();
    private readonly object _lock = new();
    private long _frames;
    public int Rate { get; set; } = 48000;
    /// <summary>هامش التسامح قبل التصحيح (تصحيح كل فرق صغير يُسمع كتقطيع).</summary>
    public long ToleranceUs { get; set; } = 25_000;

    public long BufferedFrames { get { lock (_lock) return _frames; } }
    public double BufferedMs => BufferedFrames * 1000.0 / Rate;

    // إحصاءات (للسجل وللفحص)
    public long SilenceFrames, DroppedFrames, PlayedFrames;
    private double _offSum; private long _offCount;
    /// <summary>متوسط فرق التوقيت (مللي ثانية) بين موعد الصوت وموعد سماعه، منذ آخر قراءة.</summary>
    public double TakeAverageOffsetMs()
    {
        lock (_lock) { double r = _offCount > 0 ? _offSum / _offCount / 1000.0 : 0; _offSum = 0; _offCount = 0; return r; }
    }

    public void Push(float[] data, int frames, long pts)
    {
        lock (_lock) { _q.AddLast(new Chunk { Data = data, Frames = frames, Pts = pts }); _frames += frames; }
    }

    public void Clear() { lock (_lock) { _q.Clear(); _frames = 0; } }

    /// <summary>بعد الإيقاف المؤقت: ساعة VLC تقدّمت بمدة الإيقاف، فيتقدّم موعد ما ينتظر بالقدر نفسه.</summary>
    public void Shift(long us) { lock (_lock) foreach (var c in _q) c.Pts += us; }

    /// <summary>
    /// يملأ dst (ستيريو متداخل). playAtUs = متى تُسمع أول عينة من هذه القراءة (بساعة VLC)؛ ‎null = بلا توقيت (بالترتيب فقط).
    /// </summary>
    public void Read(Span<float> dst, long? playAtUs)
    {
        int need = dst.Length / 2, pos = 0;
        lock (_lock)
        {
            while (pos < need)
            {
                var node = _q.First;
                if (node == null) { dst[(pos * 2)..].Clear(); SilenceFrames += need - pos; return; }
                var c = node.Value;
                int left = c.Frames - c.Offset;
                if (left <= 0) { _q.RemoveFirst(); continue; }
                if (playAtUs is long at && c.Pts > 0)
                {
                    long tj = at + (long)(pos * 1e6 / Rate);
                    long cp = c.Pts + (long)(c.Offset * 1e6 / Rate);
                    long diff = cp - tj;
                    if (diff > ToleranceUs)
                    {
                        // مبكر: صمت حتى موعده
                        int sil = (int)Math.Min(need - pos, Math.Max(1, diff * Rate / 1_000_000));
                        dst.Slice(pos * 2, sil * 2).Clear();
                        pos += sil; SilenceFrames += sil;
                        continue;
                    }
                    if (diff < -ToleranceUs)
                    {
                        // متأخر: يُتخطى المتأخر منه
                        int drop = (int)Math.Min(left, Math.Max(1, -diff * Rate / 1_000_000));
                        c.Offset += drop; _frames -= drop; DroppedFrames += drop;
                        continue;
                    }
                    _offSum += diff; _offCount++;
                }
                int n = Math.Min(need - pos, left);
                c.Data.AsSpan(c.Offset * 2, n * 2).CopyTo(dst.Slice(pos * 2, n * 2));
                c.Offset += n; pos += n; _frames -= n; PlayedFrames += n;
                if (c.Offset >= c.Frames) _q.RemoveFirst();
            }
        }
    }
}

/// <summary>جهاز إخراج المحرك.</summary>
public interface IFxOutput : IDisposable
{
    int SampleRate { get; }
    /// <summary>كم بعد القراءة تُسمع العينة (مللي ثانية).</summary>
    double LatencyMs { get; }
    string Name { get; }
    void Start(Func<int, double, float[]?> pull);
    event Action<string>? Failed;
}

/// <summary>الإخراج إلى السماعة عبر WASAPI (NAudio) بتنسيق الجهاز نفسه.</summary>
internal sealed class WasapiFxOutput : IFxOutput, IWaveProvider
{
    private readonly WasapiOut _out;
    private Func<int, double, float[]?>? _pull;
    private float[] _tmp = new float[4096];
    public int SampleRate { get; }
    private readonly double _fixedLatencyMs;
    private long _written;          // بايتات أعطيناها للجهاز (بصيغتنا)
    private double _measuredMs = -1;
    private int _reads;
    /// <summary>
    /// بعد كم مللي ثانية تُسمع العينة التي نكتبها الآن: يقاس من ساعة الجهاز نفسه (ما كُتب − ما سُمع فعلًا)، فيشمل تأخير
    /// سماعات البلوتوث وغيرها. إن تعذّر القياس: قيمة ثابتة تقريبية.
    /// </summary>
    public double LatencyMs => _measuredMs >= 0 ? _measuredMs : _fixedLatencyMs;
    public string Name { get; }
    public WaveFormat WaveFormat { get; }
    public event Action<string>? Failed;

    public WasapiFxOutput(string? deviceId, int latencyMs = 60)
    {
        using var en = new MMDeviceEnumerator();
        var dev = deviceId != null ? en.GetDevice(deviceId) : en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        Name = dev.FriendlyName;
        SampleRate = dev.AudioClient.MixFormat.SampleRate;
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 2);
        _fixedLatencyMs = latencyMs + 10;
        _out = new WasapiOut(dev, AudioClientShareMode.Shared, true, latencyMs);
        _out.PlaybackStopped += (_, e) => { if (e.Exception != null) Failed?.Invoke(e.Exception.Message); };
        _out.Init(this);
    }

    public void Start(Func<int, double, float[]?> pull) { _pull = pull; _out.Play(); }

    public int Read(byte[] buffer, int offset, int count)
    {
        int floats = count / 4;
        int frames = floats / 2;
        Measure();
        var src = _pull?.Invoke(frames, LatencyMs);
        if (src == null) Array.Clear(buffer, offset, count);
        else
        {
            Buffer.BlockCopy(src, 0, buffer, offset, frames * 2 * 4);
            if (frames * 8 < count) Array.Clear(buffer, offset + frames * 8, count - frames * 8);
        }
        _written += count;
        return count;
    }

    /// <summary>التأخير الحقيقي = مدة ما كُتب − مدة ما شغّله الجهاز (ساعة IAudioClock)، مع تنعيم.</summary>
    private void Measure()
    {
        if (_written <= 0) return;
        try
        {
            long played = _out.GetPosition();
            var of = _out.OutputWaveFormat ?? WaveFormat;
            double ms = _written * 1000.0 / WaveFormat.AverageBytesPerSecond - played * 1000.0 / Math.Max(1, of.AverageBytesPerSecond);
            if (ms < 0 || ms > 1500) return;   // قراءة غير معقولة (بداية التشغيل مثلًا)
            _measuredMs = _measuredMs < 0 ? ms : _measuredMs * 0.95 + ms * 0.05;
            if (++_reads == 400) Log.Info($"fx: output delay {_measuredMs:0} ms on «{Name}» (fixed guess was {_fixedLatencyMs:0} ms)");
        }
        catch { }
    }

    public void Dispose()
    {
        try { _out.Stop(); } catch { }
        try { _out.Dispose(); } catch { }
    }
}

/// <summary>إخراج للفحص (جهاز البناء بلا سماعة): يستهلك الصوت بالسرعة الحقيقية ويحتفظ بآخره لقياسه.</summary>
public sealed class NullFxOutput : IFxOutput
{
    private Thread? _t;
    private volatile bool _stop;
    private readonly List<float> _captured = new();
    public int SampleRate { get; }
    public double LatencyMs => 0;
    public string Name => "فحص";
    public event Action<string>? Failed;
    /// <summary>للفحص: يفشل بعد هذا القدر من الإطارات (محاكاة فصل السماعة).</summary>
    public long FailAfterFrames { get; set; } = -1;
    public long ConsumedFrames { get; private set; }
    public int MaxCapture { get; set; } = 48000 * 2 * 8;

    public NullFxOutput(int rate = 48000) { SampleRate = rate; }

    public float[] Captured() { lock (_captured) return _captured.ToArray(); }
    public void ClearCapture() { lock (_captured) _captured.Clear(); }

    public void Start(Func<int, double, float[]?> pull)
    {
        _t = new Thread(() =>
        {
            var sw = Stopwatch.StartNew();
            long done = 0;
            while (!_stop)
            {
                Thread.Sleep(10);
                long due = (long)(sw.Elapsed.TotalSeconds * SampleRate);
                int n = (int)Math.Min(due - done, SampleRate / 2);
                if (n <= 0) continue;
                done += n;
                var data = pull(n, 0);
                ConsumedFrames += n;
                if (data != null)
                    lock (_captured)
                    {
                        for (int i = 0; i < n * 2; i++) _captured.Add(data[i]);
                        if (_captured.Count > MaxCapture) _captured.RemoveRange(0, _captured.Count - MaxCapture);
                    }
                if (FailAfterFrames >= 0 && ConsumedFrames >= FailAfterFrames) { FailAfterFrames = -1; Failed?.Invoke("فحص: فُصل جهاز الإخراج"); }
            }
        }) { IsBackground = true, Name = "masar fx test output" };
        _t.Start();
    }

    public void Dispose() { _stop = true; _t?.Join(500); }
}

/// <summary>
/// محرك الصوت: يأخذ صوت VLC خامًا (amem)، يمرره على سلسلة المؤثرات، ويخرجه إلى السماعة بتوقيته الصحيح.
/// إن فشل الإخراج يطلب الرجوع إلى مخرج VLC العادي (Failed) ولا يتوقف الفيديو.
/// </summary>
public sealed class FxEngine : IDisposable
{
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    private static extern long libvlc_clock();

    private static bool? _clockOk;
    /// <summary>ساعة VLC (ميكروثانية)، أو null إن تعذرت.</summary>
    public static long? Clock()
    {
        if (_clockOk == false) return null;
        try { long c = libvlc_clock(); _clockOk = true; return c; }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _clockOk = false;
            Log.Info("fx: libvlc_clock unavailable, playing without timestamps: " + ex.Message);
            return null;
        }
    }

    public FxChain Chain { get; } = new();
    public bool Attached { get; private set; }
    public string? OutputName => _out?.Name;
    public int SampleRate { get; private set; } = 48000;
    /// <summary>تعويض تأخير السماعة (مللي ثانية).</summary>
    public int SyncMs { get; set; }
    /// <summary>للفحص: إخراج بديل للسماعة.</summary>
    public static Func<int, IFxOutput>? TestOutput;
    /// <summary>فشل جهاز الإخراج ولم يعد (يُستدعى من خيط الصوت).</summary>
    public event Action<string>? Failed;

    private readonly PtsQueue _queue = new();
    private IFxOutput? _out;
    private readonly object _outLock = new();
    private string? _deviceId;
    private string? _followingDefault;
    private System.Threading.Timer? _deviceWatch;
    private volatile bool _paused;
    private long _pausedAt;
    private float _vlcVolume = 1f;
    private bool _vlcMute;
    private float _channel = 1f;
    private bool _channelMute;
    private float[] _pullBuf = new float[8192];
    private short[] _s16 = new short[8192];
    private volatile bool _firstLogged;
    private int _reopening;

    internal PtsQueue Queue => _queue;
    public IFxOutput? Output => _out;

    /// <summary>مستوى قناة المحاضرة في الميكسر (0..2) وكتمها.</summary>
    public void SetChannel(float level, bool mute) { _channel = level; _channelMute = mute; UpdateGain(); }

    private void UpdateGain()
    {
        Chain.Volume = Math.Clamp(_vlcVolume * _channel, 0f, 2f);
        Chain.Mute = _vlcMute || _channelMute;
    }

    /// <summary>يفتح جهاز الإخراج ويربط المحرك بالمشغل. التغيير يسري على الفيديو الذي يُفتح بعده.</summary>
    public bool Attach(MediaPlayer mp, string? deviceId)
    {
        try
        {
            OpenOutput(deviceId);
            int rate = SampleRate;
            Chain.Configure(rate);
            _queue.Rate = rate;
            _queue.Clear();
            _firstLogged = false;
            _inChannels = 2;
            mp.SetAudioCallbacks(OnPlay, OnPause, OnResume, OnFlush, OnDrain);
            // amem في VLC 3 يعطي S16N فقط. نأخذ عدد القنوات الأصلي ونمزجه نحن إلى ستيريو
            // (مزج VLC البسيط إلى قناتين يُسقط القناة الوسطى في 5.1 وهي غالبًا صوت الكلام)
            mp.SetAudioFormatCallback(OnSetup, OnCleanup);
            mp.SetVolumeCallback(OnVolume);
            Attached = true;
            Log.Info($"fx: engine on ({_out?.Name}, {rate} Hz, clock {(Clock() != null ? "ok" : "none")})");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("fx attach", ex);
            CloseOutput();
            return false;
        }
    }

    /// <summary>يعيد مخرج VLC العادي (يسري على الفيديو الذي يُفتح بعده).</summary>
    public void Detach(MediaPlayer mp)
    {
        if (!Attached) return;
        Attached = false;
        try
        {
            if (!mp.SetAudioOutput("mmdevice") && !mp.SetAudioOutput("directsound")) mp.SetAudioOutput("waveout");
        }
        catch (Exception ex) { Log.Error("fx detach", ex); }
        CloseOutput();
        _queue.Clear();
        Log.Info("fx: engine off");
    }

    /// <summary>تغيير جهاز الإخراج أثناء التشغيل (null = الافتراضي).</summary>
    public bool ChangeDevice(string? deviceId)
    {
        if (!Attached) { _deviceId = deviceId; return true; }
        try { OpenOutput(deviceId); return true; }
        catch (Exception ex) { Log.Error("fx device", ex); return false; }
    }

    private void OpenOutput(string? deviceId)
    {
        lock (_outLock)
        {
            CloseOutputLocked();
            _deviceId = deviceId;
            var o = TestOutput != null ? TestOutput(48000) : new WasapiFxOutput(deviceId);
            // تنسيق VLC يُضبط مرة عند الربط: جهاز جديد بتردد آخر يحوّله ويندوز
            if (!Attached) SampleRate = o.SampleRate;
            o.Failed += OnOutputFailed;
            o.Start(Pull);
            _out = o;
            _followingDefault = deviceId == null && TestOutput == null ? DefaultId() : null;
            _deviceWatch?.Dispose();
            if (_followingDefault != null) _deviceWatch = new System.Threading.Timer(_ => WatchDefault(), null, 2000, 2000);
        }
    }

    private static string? DefaultId()
    {
        try { using var en = new MMDeviceEnumerator(); return en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia).ID; } catch { return null; }
    }

    /// <summary>سماعة جديدة صارت الافتراضية (توصيل بلوتوث مثلًا): ينتقل الصوت إليها.</summary>
    private void WatchDefault()
    {
        if (!Attached || _deviceId != null || _followingDefault == null) return;
        string? now = DefaultId();
        if (now == null || now == _followingDefault) return;
        Log.Info("fx: default output changed, following it");
        Reopen("default device changed");
    }

    private void OnOutputFailed(string why) => Task.Run(() => Reopen(why));

    private void Reopen(string why)
    {
        if (Interlocked.Exchange(ref _reopening, 1) == 1) return;
        try
        {
            for (int attempt = 0; attempt < 3 && Attached; attempt++)
            {
                Thread.Sleep(300 * (attempt + 1));
                try { OpenOutput(_deviceId != null && attempt == 0 ? _deviceId : null); Log.Info($"fx: output reopened after «{why}»"); return; }
                catch (Exception ex) { Log.Info("fx: reopen failed: " + ex.Message); }
            }
            if (Attached) Failed?.Invoke(why);
        }
        finally { Interlocked.Exchange(ref _reopening, 0); }
    }

    private void CloseOutput() { lock (_outLock) CloseOutputLocked(); }

    private void CloseOutputLocked()
    {
        _deviceWatch?.Dispose(); _deviceWatch = null;
        var o = _out; _out = null;
        if (o == null) return;
        o.Failed -= OnOutputFailed;
        try { o.Dispose(); } catch { }
    }

    /// <summary>جهاز الإخراج يطلب frames إطارًا (يُسمع أولها بعد latencyMs).</summary>
    private float[]? Pull(int frames, double latencyMs)
    {
        if (frames * 2 > _pullBuf.Length) _pullBuf = new float[frames * 2];
        var span = _pullBuf.AsSpan(0, frames * 2);
        if (_paused || !Attached) { span.Clear(); return _pullBuf; }
        long? now = Clock();
        long? at = now is long n ? n + (long)((latencyMs + SyncMs) * 1000) : null;
        _queue.Read(span, at);
        if (_resetChain) { _resetChain = false; Chain.ResetState(); }
        Chain.Process(span);
        return _pullBuf;
    }

    // ---------------- callbacks من VLC (خيط الصوت عنده) ----------------

    private void OnPlay(IntPtr data, IntPtr samples, uint count, long pts)
    {
        try
        {
            int frames = (int)count;
            if (frames <= 0 || samples == IntPtr.Zero) return;
            int ch = _inChannels;
            int n = frames * ch;
            if (_s16.Length < n) _s16 = new short[n];
            Marshal.Copy(samples, _s16, 0, n);
            var buf = new float[frames * 2];
            Downmix(_s16, ch, frames, buf);
            if (!_firstLogged)
            {
                _firstLogged = true;
                float pk = 0; foreach (var v in buf) pk = Math.Max(pk, Math.Abs(v));
                Log.Info($"fx: first block {frames} frames × {ch} ch, pts {pts}, peak {pk:0.000}");
            }
            // المعالجة نفسها عند الإخراج (Pull) لا هنا: VLC يسبق السماعة بثانية تقريبًا، فتغيير المؤثر أو المستوى يُسمع فورًا
            _queue.Push(buf, frames, pts);
            // ضغط عكسي: لا نسبق السماعة بأكثر من ثانية (حد أقصى للانتظار حتى لا يتعطل VLC)
            var wait = Stopwatch.StartNew();
            while (Attached && _out != null && _queue.BufferedMs > 1000 && wait.ElapsedMilliseconds < 3000) Thread.Sleep(10);
        }
        catch (Exception ex) { Log.Error("fx play", ex); }
    }

    private volatile int _inChannels = 2;

    private int OnSetup(ref IntPtr opaque, ref IntPtr format, ref uint rate, ref uint channels)
    {
        // format يبقى "S16N" (الصيغة الوحيدة في amem)، والتردد تردد جهاز الإخراج (VLC يعيد التشكيل)
        rate = (uint)SampleRate;
        if (channels < 1 || channels > 8) channels = 2;
        _inChannels = (int)channels;
        // بداية صوت جديد (فيديو جديد أو بعد إعادة الفتح): لا إيقاف مؤقت عالق من الفيديو السابق ولا بقايا في الطابور
        _paused = false; _pausedAt = 0;
        _queue.Clear();
        _resetChain = true;
        _firstLogged = false;
        Log.Info($"fx: input {channels} channel(s) at {rate} Hz");
        return 0;
    }

    private void OnCleanup(IntPtr opaque) { }

    private const float Q = 1f / 32768f, H = 0.70710677f;

    /// <summary>
    /// من ترتيب VLC الداخلي إلى ستيريو: 1 = C، 2 = L R، 3 = L R LFE، 4 = L R RL RR، 5 = L R RL RR C، 6 = L R RL RR C LFE،
    /// 7 = L R ML MR RC C LFE، 8 = L R ML MR RL RR C LFE. القناة الوسطى والمحيطة بـ −3 ديسيبل، وLFE لا تُستعمل.
    /// </summary>
    internal static void Downmix(ReadOnlySpan<short> src, int ch, int frames, Span<float> dst)
    {
        switch (ch)
        {
            case 1:
                for (int i = 0; i < frames; i++) dst[i * 2] = dst[i * 2 + 1] = src[i] * Q;
                return;
            case 2:
                for (int i = 0; i < frames * 2; i++) dst[i] = src[i] * Q;
                return;
            case 3:
                for (int i = 0; i < frames; i++) { dst[i * 2] = src[i * 3] * Q; dst[i * 2 + 1] = src[i * 3 + 1] * Q; }
                return;
        }
        // 4..8: يسار/يمين + محيط (أزواج) + وسط + خلفي أوسط
        int c = ch switch { 5 or 6 => 4, 7 or 8 => ch - 2, _ => -1 };
        int rc = ch == 7 ? 4 : -1;
        float k = H;   // مثل مزج ويندوز تقريبًا؛ المحدد في آخر السلسلة يمنع التشبع
        int pairs = ch == 8 ? 2 : 1;
        for (int i = 0; i < frames; i++)
        {
            int b = i * ch;
            float l = src[b], r = src[b + 1];
            for (int p = 0; p < pairs; p++) { l += H * src[b + 2 + p * 2]; r += H * src[b + 3 + p * 2]; }
            if (c >= 0) { float cv = H * src[b + c]; l += cv; r += cv; }
            if (rc >= 0) { float v = 0.5f * src[b + rc]; l += v; r += v; }
            dst[i * 2] = l * k * Q; dst[i * 2 + 1] = r * k * Q;
        }
    }

    private void OnPause(IntPtr data, long pts) { _paused = true; _pausedAt = pts > 0 ? pts : Clock() ?? 0; }

    private void OnResume(IntPtr data, long pts)
    {
        long at = pts > 0 ? pts : Clock() ?? 0;
        if (_pausedAt > 0 && at > _pausedAt) _queue.Shift(at - _pausedAt);
        _pausedAt = 0;
        _paused = false;
    }

    private void OnFlush(IntPtr data, long pts) { _queue.Clear(); _resetChain = true; }
    private volatile bool _resetChain;

    private void OnDrain(IntPtr data)
    {
        var sw = Stopwatch.StartNew();
        while (Attached && _out != null && !_paused && _queue.BufferedFrames > 0 && sw.ElapsedMilliseconds < 2000) Thread.Sleep(10);
    }

    private void OnVolume(IntPtr data, float volume, bool mute)
    {
        _vlcVolume = float.IsFinite(volume) ? Math.Clamp(volume, 0f, 2f) : 1f;
        _vlcMute = mute;
        UpdateGain();
    }

    public void Dispose()
    {
        Attached = false;
        CloseOutput();
    }

    /// <summary>أجهزة الإخراج المتاحة (المعرّف، الاسم).</summary>
    public static List<(string Id, string Name)> Devices()
    {
        try
        {
            using var en = new MMDeviceEnumerator();
            return en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).Select(d => (d.ID, d.FriendlyName)).ToList();
        }
        catch { return new(); }
    }
}
