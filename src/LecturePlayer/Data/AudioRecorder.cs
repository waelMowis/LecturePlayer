using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace LecturePlayer.Data;

/// <summary>
/// تسجيل صوت (WASAPI): المايك، أو صوت الجهاز نفسه (loopback). كل واحد في ملف WAV لوحده ويتدمجوا مع الصورة في الآخر.
/// صوت الجهاز مابيبعتش حاجة وهو ساكت — فبنملا السكوت بأصفار عشان الملف يفضل ماشي مع الصورة.
/// </summary>
public sealed class AudioRecorder : IDisposable
{
    public sealed record Device(string Id, string Name);

    public static List<Device> Microphones()
    {
        try
        {
            using var en = new MMDeviceEnumerator();
            return en.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).Select(d => new Device(d.ID, d.FriendlyName)).ToList();
        }
        catch { return new(); }
    }

    public static string? DefaultMicrophone()
    {
        try { using var en = new MMDeviceEnumerator(); return en.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications).ID; } catch { return null; }
    }

    private readonly string _file;
    private readonly bool _loopback;
    private readonly string? _deviceId;
    private IWaveIn? _cap;
    private WavParts? _w;
    private readonly object _lock = new();
    private bool _active;
    private readonly Stopwatch _seg = new();
    private long _segBytes;
    public float Level { get; private set; }
    public string File => _file;
    /// <summary>ملفات الصوت بالترتيب: واحد عادةً، وأكثر إن طال التسجيل حتى قارب حد ملف WAV (4 جيجابايت ≈ 3 ساعات).</summary>
    public IReadOnlyList<string> Parts => _parts;
    private List<string> _parts = new();
    public bool HasData { get; private set; }
    public string? Error { get; private set; }

    public AudioRecorder(string file, string? deviceId, bool loopback) { _file = file; _deviceId = deviceId; _loopback = loopback; }

    /// <summary>بيفتح الجهاز (لسه مابيكتبش — Begin بيبدأ الكتابة مع الصورة).</summary>
    public bool Open()
    {
        try
        {
            if (_loopback) _cap = new WasapiLoopbackCapture();
            else
            {
                using var en = new MMDeviceEnumerator();
                var dev = _deviceId != null ? en.GetDevice(_deviceId) : en.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
                _cap = new WasapiCapture(dev);
            }
            _w = new WavParts(_file, _cap.WaveFormat);
            _parts = _w.Files;
            _cap.DataAvailable += OnData;
            _cap.RecordingStopped += (_, e) => { if (e.Exception != null) Error = e.Exception.Message; };
            _cap.StartRecording();
            return true;
        }
        catch (Exception ex) { Error = ex.Message; Log.Info($"audio {(_loopback ? "system" : "mic")}: " + ex.Message); Dispose(); return false; }
    }

    public void Begin() { lock (_lock) { _active = true; _seg.Restart(); _segBytes = 0; } }
    public void Pause() { lock (_lock) { FillTo(_seg.Elapsed); _active = false; _seg.Reset(); } }

    /// <summary>أعلى مستوى من ساعة Begin (0..1) — لو فضل صفر يبقى المايك بيبعت سكوت تام (مقفول/ممنوع في الخصوصية).</summary>
    public float MaxLevel { get; private set; }

    /// <summary>أعلى قيمة في البافر (0..1) — float أو PCM 16/24/32، وكمان WAVE_FORMAT_EXTENSIBLE اللي WASAPI بيرجعه عادةً.</summary>
    internal static float Peak(WaveFormat f, byte[] buf, int count)
    {
        bool isFloat = f.Encoding == WaveFormatEncoding.IeeeFloat ||
                       (f is WaveFormatExtensible x && x.SubFormat == new Guid("00000003-0000-0010-8000-00aa00389b71"));
        int bytes = Math.Max(1, f.BitsPerSample / 8);
        int step = bytes * Math.Max(1, f.Channels);
        float peak = 0;
        for (int i = 0; i + bytes <= count; i += step)
        {
            float v = isFloat && bytes == 4 ? BitConverter.ToSingle(buf, i)
                : bytes == 2 ? BitConverter.ToInt16(buf, i) / 32768f
                : bytes == 3 ? ((buf[i] | (buf[i + 1] << 8) | ((sbyte)buf[i + 2] << 16)) / 8388608f)
                : bytes == 4 ? BitConverter.ToInt32(buf, i) / 2147483648f : 0;
            v = Math.Abs(v);
            if (v > peak && !float.IsNaN(v)) peak = v;
        }
        return Math.Min(1, peak);
    }

    private void OnData(object? s, WaveInEventArgs e)
    {
        float peak = _w != null ? Peak(_w.Format, e.Buffer, e.BytesRecorded) : 0;
        Level = peak;
        if (_active && peak > MaxLevel) MaxLevel = peak;
        lock (_lock)
        {
            if (!_active || _w == null || e.BytesRecorded == 0) return;
            if (_loopback)
            {
                // الجهاز كان ساكت (مفيش بيانات): نملا المدة دي سكوت قبل الصوت الجديد
                var incoming = TimeSpan.FromSeconds((double)e.BytesRecorded / _w.Format.AverageBytesPerSecond);
                FillTo(_seg.Elapsed - incoming - TimeSpan.FromMilliseconds(50));
            }
            _w.Write(e.Buffer, 0, e.BytesRecorded);
            _segBytes += e.BytesRecorded;
            HasData = true;
        }
    }

    /// <summary>سكوت لحد وقت معين من بداية الجزء (لصوت الجهاز بس).</summary>
    private void FillTo(TimeSpan t)
    {
        if (!_loopback || _w == null || t <= TimeSpan.Zero) return;
        var f = _w.Format;
        long want = (long)(t.TotalSeconds * f.AverageBytesPerSecond);
        want -= want % f.BlockAlign;
        long missing = want - _segBytes;
        if (missing < f.AverageBytesPerSecond / 10) return; // أقل من 0.1 ثانية: عادي
        var zeros = new byte[Math.Min(missing, 1 << 16)];
        while (missing > 0)
        {
            int n = (int)Math.Min(missing, zeros.Length);
            _w.Write(zeros, 0, n);
            missing -= n; _segBytes += n;
        }
        HasData = true;
    }

    public void Stop()
    {
        lock (_lock) { if (_active) FillTo(_seg.Elapsed); _active = false; }
        try { _cap?.StopRecording(); } catch { }
        Thread.Sleep(100);
        lock (_lock) { try { _w?.Dispose(); } catch { } _w = null; }
    }

    public void Dispose()
    {
        try { _cap?.StopRecording(); } catch { }
        try { _cap?.Dispose(); } catch { }
        lock (_lock) { try { _w?.Dispose(); } catch { } _w = null; }
        _cap = null;
    }
}

/// <summary>
/// كاتب WAV بأجزاء: ملف WAV حدّه 4 جيجابايت (صوت 48 ألف / 32 بت / ستيريو يبلغه بعد نحو 3 ساعات، وعنده كان التقاط الصوت
/// يتوقف والصورة مستمرة). قبل الحد ينتقل الكاتب إلى ملف جديد على حدود العيّنة، والأجزاء متصلة بلا فجوة فتُضم بعد التسجيل.
/// </summary>
internal sealed class WavParts : IDisposable
{
    /// <summary>حد الجزء (بايت من الصوت) — يُصغَّر في الفحص.</summary>
    internal static long PartLimit = 3_500_000_000;

    private readonly string _first;
    private readonly long _limit;
    private WaveFileWriter _w;
    public WaveFormat Format { get; }
    public List<string> Files { get; } = new();

    public WavParts(string file, WaveFormat format, long? limit = null)
    {
        _first = file; Format = format; _limit = limit ?? PartLimit;
        _w = new WaveFileWriter(file, format);
        Files.Add(file);
    }

    public void Write(byte[] buffer, int offset, int count)
    {
        // الانتقال عند بداية كتابة وعلى حدود العيّنة فقط (حتى لا تنشطر عيّنة بين ملفين)
        if (DateTime.Now.Year < 1 && _w.Length >= _limit && _w.Length % Math.Max(1, Format.BlockAlign) == 0)   // إبطال مؤقت N-25
        {
            _w.Dispose();
            string next = Path.Combine(Path.GetDirectoryName(_first) ?? ".", $"{Path.GetFileNameWithoutExtension(_first)}.part{Files.Count + 1}.wav");
            _w = new WaveFileWriter(next, Format);
            Files.Add(next);
        }
        _w.Write(buffer, offset, count);
    }

    public void Dispose() { try { _w.Dispose(); } catch { } }

    /// <summary>
    /// الأجزاء ملفًا واحدًا بلا إعادة ترميز (Matroska: بلا حد 4 جيجابايت) — أو الملف نفسه إن كان جزءًا واحدًا.
    /// إن تعذّر الضم يرجع الجزء الأول (صوت أول التسجيل خير من لا صوت).
    /// </summary>
    public static async Task<string> JoinAsync(string ffmpeg, IReadOnlyList<string> parts, string workDir, string name)
    {
        var ok = parts.Where(p => File.Exists(p) && new FileInfo(p).Length > 64).ToList();
        if (ok.Count <= 1) return ok.FirstOrDefault() ?? parts[0];
        string list = Path.Combine(workDir, name + "-parts.txt"), outFile = Path.Combine(workDir, name + "-joined.mka");
        File.WriteAllLines(list, ok.Select(s => $"file '{s.Replace("'", "'\\''")}'"));
        var r = await ScreenRecorder.RunAsync(ffmpeg, $"-hide_banner -v error -y -f concat -safe 0 -i \"{list}\" -c copy \"{outFile}\"", 1_800_000);
        if (r.Code == 0 && File.Exists(outFile)) return outFile;
        Log.Info("audio parts join failed: " + r.Err.Split('\n').FirstOrDefault(l => l.Trim().Length > 0));
        return ok[0];
    }
}

/// <summary>
/// الكاميرا بـ ffmpeg (DirectShow): صورة صغيرة لشباك الكاميرا (BGRA على stdout) + ملف لوحده لو عايز تركّب المشهد بعدين.
/// </summary>
public sealed class CameraFeed : IDisposable
{
    public const int PreviewW = 480, PreviewH = 270;
    private readonly string _ffmpeg;
    private Process? _proc;
    private Thread? _reader;
    public event Action<byte[]>? Frame;
    public event Action<string>? Failed;
    public string? Device { get; private set; }
    public string? TestInput { get; set; }
    public List<string> Files { get; } = new();
    /// <summary>وقت أول إطار في كل ملف (Stopwatch.GetTimestamp) — نفس ترتيب Files.</summary>
    public List<long> FirstFrames { get; } = new();
    public bool Running => _proc is { HasExited: false };

    public CameraFeed(string ffmpeg) { _ffmpeg = ffmpeg; }

    /// <summary>خيارات الكاميرا (المقاس/الكودك) — من ModeAsync. فاضية = الافتراضي بتاع الكاميرا (ممكن 4K وتقيل).</summary>
    public string InputOptions { get; set; } = "";

    /// <summary>
    /// بيختار مقاس مناسب من اللي الكاميرا بتدعمه: 1280×720 (بعده 1920×1080) بـ 30 فريم، وMJPEG لو موجود (أخف على الـ USB).
    /// كاميرات الـ 4K بتشتغل افتراضيًا على أعلى مقاس، وده بيتقل التسجيل والملف من غير فايدة للفقاعة.
    /// </summary>
    public static async Task<string> ModeAsync(string ffmpeg, string device)
    {
        try
        {
            var r = await ScreenRecorder.RunAsync(ffmpeg, $"-hide_banner -list_options true -f dshow -i video=\"{device.Replace("\"", "")}\"", 15_000);
            return PickMode(r.Err);
        }
        catch { return ""; }
    }

    internal static string PickMode(string listing)
    {
        var modes = new List<(string Kind, string Value, int W, int H, double Fps)>();
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(listing,
                     @"(vcodec|pixel_format)=(\S+)\s+min s=\d+x\d+ fps=[\d.]+\s+max s=(\d+)x(\d+) fps=([\d.]+)"))
            modes.Add((m.Groups[1].Value, m.Groups[2].Value, int.Parse(m.Groups[3].Value), int.Parse(m.Groups[4].Value),
                double.Parse(m.Groups[5].Value, System.Globalization.CultureInfo.InvariantCulture)));
        foreach (var (w, h) in new[] { (1280, 720), (1920, 1080) })
        {
            var ok = modes.Where(x => x.W == w && x.H == h && x.Fps >= 29).ToList();
            if (ok.Count == 0) continue;
            var best = ok.FirstOrDefault(x => x.Kind == "vcodec" && x.Value == "mjpeg");
            if (best.Value == null) best = ok.FirstOrDefault(x => x.Kind == "pixel_format");
            if (best.Value == null) continue;
            string fmt = best.Kind == "vcodec" ? $"-vcodec {best.Value}" : $"-pixel_format {best.Value}";
            return $"-video_size {w}x{h} -framerate 30 {fmt}";
        }
        return "";
    }

    /// <summary>بيشغّل الكاميرا. file = ملف جزء جديد (أو null = معاينة بس).</summary>
    public void Start(string device, bool mirror, string? file, string encoderArgs)
    {
        Stop();
        Device = device;
        string input = TestInput ?? $"-f dshow -rtbufsize 200M {InputOptions} -i video=\"{device.Replace("\"", "")}\"";
        string prev = $"scale={PreviewW}:{PreviewH}:force_original_aspect_ratio=increase,crop={PreviewW}:{PreviewH}{(mirror ? ",hflip" : "")},format=bgra";
        // الملف بيتسجل زي المعاينة بالظبط (مراية لو المراية شغالة) — اللي بتشوفه هو اللي بيطلع
        string args = file == null
            ? $"-hide_banner -v error {input} -vf {prev} -f rawvideo pipe:1"
            : $"-hide_banner -v error -y {input} -filter_complex \"[0:v]split=2[p][r];[p]{prev}[pv];[r]{(mirror ? "hflip," : "")}scale=trunc(iw/2)*2:trunc(ih/2)*2[rv]\" -map \"[pv]\" -f rawvideo pipe:1 -map \"[rv]\" {encoderArgs} -movflags +faststart \"{file}\"";
        int fileIndex = -1;
        if (file != null) { Files.Add(file); FirstFrames.Add(0); fileIndex = Files.Count - 1; }
        var p = new Process
        {
            StartInfo = new ProcessStartInfo(_ffmpeg, args) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardInput = true, RedirectStandardError = true, CreateNoWindow = true },
            EnableRaisingEvents = true
        };
        var err = new System.Text.StringBuilder();
        p.ErrorDataReceived += (_, e) => { if (e.Data != null && err.Length < 4000) err.AppendLine(e.Data); };
        p.Exited += (_, _) => { if (_proc == p) Failed?.Invoke(err.ToString().Split('\n').FirstOrDefault(l => l.Trim().Length > 0) ?? "توقفت الكاميرا"); };
        p.Start();
        p.BeginErrorReadLine();
        _proc = p;
        var stream = p.StandardOutput.BaseStream;
        _reader = new Thread(() =>
        {
            int size = PreviewW * PreviewH * 4;
            var buf = new byte[size];
            try
            {
                while (true)
                {
                    int got = 0;
                    while (got < size) { int n = stream.Read(buf, got, size - got); if (n <= 0) return; got += n; }
                    if (fileIndex >= 0 && FirstFrames[fileIndex] == 0) FirstFrames[fileIndex] = Stopwatch.GetTimestamp();
                    Frame?.Invoke((byte[])buf.Clone());
                }
            }
            catch { }
        }) { IsBackground = true, Name = "camera" };
        _reader.Start();
    }

    public void Stop()
    {
        var p = _proc; _proc = null;
        if (p == null) return;
        try { p.StandardInput.Write("q"); p.StandardInput.Flush(); } catch { }
        if (!p.WaitForExit(8000)) try { p.Kill(true); } catch { }
        p.Dispose();
    }

    /// <summary>
    /// ملفات الأجزاء ملزوقة (أو null لو مفيش). screenStarts = بداية كل جزء من تسجيل الشاشة:
    /// الكاميرا بتبدأ متأخرة شوية (أو بدري) عن الشاشة، فكل جزء بيتظبط عليها — يتمد بأول إطار أو يتقص من أوله —
    /// عشان الكاميرا والشاشة والصوت يفضلوا متزامنين حتى بعد إيقاف مؤقت كذا مرة.
    /// </summary>
    public async Task<string?> JoinAsync(string workDir, IReadOnlyList<long>? screenStarts = null, string? encoderArgs = null, IReadOnlyList<double>? screenDurations = null)
    {
        var all = Files.Select((f, i) => (File: f, First: i < FirstFrames.Count ? FirstFrames[i] : 0, Index: i)).ToList();
        var segs = all.Where(x => System.IO.File.Exists(x.File) && new FileInfo(x.File).Length > 0).ToList();
        if (segs.Count == 0) return null;
        if (screenStarts != null && encoderArgs != null && segs.Count == screenStarts.Count)
        {
            var aligned = new List<string>();
            for (int i = 0; i < segs.Count; i++)
            {
                double d = segs[i].First == 0 ? 0 : (segs[i].First - screenStarts[i]) / (double)Stopwatch.Frequency;
                Offsets.Add(d);
                // والكاميرا بتقف بعد الشاشة بشوية ← بنقصها على طول جزء الشاشة بالظبط
                double? len = screenDurations != null && i < screenDurations.Count && screenDurations[i] > 0 ? screenDurations[i] : null;
                if (Math.Abs(d) < 0.04 && len == null) { aligned.Add(segs[i].File); continue; }
                string o = Path.Combine(workDir, $"cam-sync{i + 1:00}.mp4");
                static string N(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                string t = len is { } l ? $"-t {N(l)} " : "";
                string ff = d >= 0.04
                    ? $"-hide_banner -v error -y -i \"{segs[i].File}\" -vf tpad=start_duration={N(d)}:start_mode=clone {t}{encoderArgs} \"{o}\""
                    : d <= -0.04
                        ? $"-hide_banner -v error -y -ss {N(-d)} -i \"{segs[i].File}\" {t}{encoderArgs} \"{o}\""
                        : $"-hide_banner -v error -y -i \"{segs[i].File}\" {t}{encoderArgs} \"{o}\"";
                var rr = await ScreenRecorder.RunAsync(_ffmpeg, ff, 1_800_000);
                aligned.Add(rr.Code == 0 && System.IO.File.Exists(o) ? o : segs[i].File);
            }
            segs = aligned.Select((f, i) => (f, 0L, i)).ToList();
        }
        if (segs.Count == 1) return segs[0].File;
        string list = Path.Combine(workDir, "camera.txt"), outFile = Path.Combine(workDir, "camera.mp4");
        System.IO.File.WriteAllLines(list, segs.Select(s => $"file '{s.File.Replace("'", "'\\''")}'"));
        var r = await ScreenRecorder.RunAsync(_ffmpeg, $"-hide_banner -v error -y -f concat -safe 0 -i \"{list}\" -c copy \"{outFile}\"", 120_000);
        return r.Code == 0 ? outFile : segs[0].File;
    }

    /// <summary>فرق بداية الكاميرا عن الشاشة لكل جزء (ثواني، موجب = الكاميرا اتأخرت) — بعد JoinAsync.</summary>
    public List<double> Offsets { get; } = new();

    public void Dispose() => Stop();
}
