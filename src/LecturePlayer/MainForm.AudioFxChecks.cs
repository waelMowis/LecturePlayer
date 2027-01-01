using System.Diagnostics;
using System.Text.Json;
using LecturePlayer.Data;
using LecturePlayer.Data.AudioFx;
using LecturePlayer.UI;
using LibVLCSharp.Shared;

namespace LecturePlayer;

/// <summary>
/// فحوص المؤثرات الصوتية والميكسر:
/// AU-01..12 رياضية على سلسلة المؤثرات (بلا VLC)، وAX-01..10 تكامل داخل البرنامج (VLC حقيقي ← المحرك ← مخرج فحص).
/// </summary>
internal sealed partial class MainForm
{
    // ---------------- أدوات قياس ----------------

    private static float[] FxSine(int rate, double freq, double amp, double seconds, bool rightToo = true)
    {
        int n = (int)(rate * seconds);
        var b = new float[n * 2];
        for (int i = 0; i < n; i++)
        {
            float v = (float)(Math.Sin(2 * Math.PI * freq * i / rate) * amp);
            b[i * 2] = v; b[i * 2 + 1] = rightToo ? v : 0;
        }
        return b;
    }

    private static float[] FxNoise(int rate, double amp, double seconds, int seed = 7)
    {
        var r = new Random(seed);
        int n = (int)(rate * seconds);
        var b = new float[n * 2];
        for (int i = 0; i < b.Length; i++) b[i] = (float)((r.NextDouble() * 2 - 1) * amp);
        return b;
    }

    private static void FxRun(FxChain c, float[] buf, int block = 1024)
    {
        for (int i = 0; i < buf.Length; i += block * 2) c.Process(buf.AsSpan(i, Math.Min(block * 2, buf.Length - i)));
    }

    /// <summary>RMS (ديسيبل) لقناة من آخر seconds.</summary>
    private static double FxRmsDb(float[] b, int rate, double seconds, int ch = 0, double skipEnd = 0)
    {
        int frames = b.Length / 2, end = frames - (int)(skipEnd * rate), start = Math.Max(0, end - (int)(seconds * rate));
        double s = 0; int n = 0;
        for (int i = start; i < end; i++) { double v = b[i * 2 + ch]; s += v * v; n++; }
        return n == 0 ? -200 : 10 * Math.Log10(s / n + 1e-20);
    }

    private static double FxPeakDb(float[] b, int rate, double seconds)
    {
        int frames = b.Length / 2, start = Math.Max(0, frames - (int)(seconds * rate));
        float pk = 0;
        for (int i = start * 2; i < b.Length; i++) pk = Math.Max(pk, Math.Abs(b[i]));
        return 20 * Math.Log10(pk + 1e-12);
    }

    private static FxChain FxChainFor(FxParams p, int rate = 48000, float volume = 1)
    {
        var c = new FxChain(rate);
        c.SetParams(p);
        c.Configure(rate);   // يطبّق الإعدادات فورًا (بلا انتقال)
        c.Volume = volume;
        return c;
    }

    /// <summary>كسب السلسلة (ديسيبل) عند تردد: نغمة −20 dBFS لثانيتين، يُقاس آخر نصف ثانية.</summary>
    private static double FxGainAt(FxParams p, double freq, int rate = 48000)
    {
        var c = FxChainFor(p, rate);
        var x = FxSine(rate, freq, 0.1, 2.0);
        double inDb = FxRmsDb(x, rate, 0.5);
        FxRun(c, x);
        return FxRmsDb(x, rate, 0.5) - inDb;
    }

    /// <summary>ملف WAV بنغمة (16 بت)؛ أكثر من قناتين بصيغة WAVE_FORMAT_EXTENSIBLE. toneChannels = القنوات التي فيها النغمة.</summary>
    internal static void WriteFxWav(string path, int rate, int channels, double seconds, double freq, double amp, int[]? toneChannels = null)
    {
        int frames = (int)(rate * seconds), block = channels * 2, data = frames * block;
        bool ext = channels > 2;
        using var bw = new BinaryWriter(File.Create(path));
        bw.Write("RIFF"u8.ToArray()); bw.Write(4 + (ext ? 48 : 24) + 8 + data); bw.Write("WAVE"u8.ToArray());
        bw.Write("fmt "u8.ToArray()); bw.Write(ext ? 40 : 16);
        bw.Write((short)(ext ? -2 : 1)); bw.Write((short)channels); bw.Write(rate); bw.Write(rate * block); bw.Write((short)block); bw.Write((short)16);
        if (ext)
        {
            bw.Write((short)22); bw.Write((short)16);
            bw.Write(channels == 6 ? 0x3F : (1 << channels) - 1);   // 5.1: FL FR FC LFE BL BR
            bw.Write(new Guid("00000001-0000-0010-8000-00aa00389b71").ToByteArray());
        }
        bw.Write("data"u8.ToArray()); bw.Write(data);
        var on = toneChannels ?? Enumerable.Range(0, channels).ToArray();
        for (int i = 0; i < frames; i++)
        {
            short v = (short)(Math.Sin(2 * Math.PI * freq * i / rate) * amp * 32767);
            for (int ch = 0; ch < channels; ch++) bw.Write(on.Contains(ch) ? v : (short)0);
        }
    }

    // =====================================================================
    //  AU: فحوص رياضية
    // =====================================================================

    internal static void RunAudioFxMathChecks()
    {
        static void Check(bool ok, string what) { if (!ok) Console.WriteLine("SOFTFAIL " + "audio fx: " + what); }
        const int rate = 48000;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string D(double v) => v.ToString("0.00", inv);

        // AU-01 «بلا مؤثرات» تمر العينات كما هي بالضبط
        {
            var c = FxChainFor(new FxParams { Limiter = false });
            var x = FxNoise(rate, 0.5, 1);
            var y = (float[])x.Clone();
            FxRun(c, y);
            Check(c.PassThrough && x.SequenceEqual(y), "AU-01 bypass changed samples");
        }

        // AU-02 كل نطاق في المعادل: +6 و−6 عند تردده (±0.5)
        for (int i = 0; i < FxParams.EqBands; i++)
            foreach (float g in new[] { 6f, -6f })
            {
                var p = new FxParams { Limiter = false };
                p.Eq[i] = g;
                double got = FxGainAt(p, FxParams.EqFreqs[i]);
                Check(Math.Abs(got - g) <= 0.5, $"AU-02 band {FxParams.EqFreqs[i]} Hz {g:+0;-0} dB gave {D(got)}");
            }

        // AU-03 قطع المنخفض 80 هرتز
        {
            var p = new FxParams { HighPassHz = 80, Limiter = false };
            double lo = FxGainAt(p, 40), mid = FxGainAt(p, 1000);
            Check(lo <= -12, "AU-03 40 Hz only " + D(lo));
            Check(Math.Abs(mid) <= 0.5, "AU-03 1 kHz changed " + D(mid));
        }

        // AU-04 إزالة الطنين 50 هرتز وتوافقياته، والكلام لا يتأثر
        {
            var p = new FxParams { HumHz = 50, Limiter = false };
            foreach (int f in new[] { 50, 100, 150, 200 })
            {
                double g = FxGainAt(p, f);
                Check(g <= -30, $"AU-04 {f} Hz only {D(g)}");
            }
            foreach (int f in new[] { 400, 1000, 3000 })
            {
                double g = FxGainAt(p, f);
                Check(Math.Abs(g) <= 0.5, $"AU-04 speech {f} Hz changed {D(g)}");
            }
            var p60 = new FxParams { HumHz = 60, Limiter = false };
            Check(FxGainAt(p60, 60) <= -30 && FxGainAt(p60, 120) <= -30, "AU-04 60 Hz");
        }

        // AU-05 الضاغط: الكسب الثابت يطابق المعادلة (±1)، وتحت الحد لا يتغيّر، وزمن الاستجابة
        {
            var p = new FxParams { Compressor = true, CompThresholdDb = -24, CompRatio = 3, CompAttackMs = 8, CompReleaseMs = 180, Limiter = false };
            var c = FxChainFor(p);
            var x = FxSine(rate, 1000, Math.Pow(10, -6 / 20.0), 1.5);
            FxRun(c, x);
            double outPk = FxPeakDb(x, rate, 0.3), want = -24 + (-6 + 24) / 3.0;
            Check(Math.Abs(outPk - want) <= 1, $"AU-05 -6 dBFS → {D(outPk)} (want {D(want)})");
            var c2 = FxChainFor(p);
            var q = FxSine(rate, 1000, Math.Pow(10, -40 / 20.0), 1.0);
            FxRun(c2, q);
            double qPk = FxPeakDb(q, rate, 0.3);
            Check(Math.Abs(qPk + 40) <= 0.5, "AU-05 below threshold changed: " + D(qPk));
            // من −40 إلى −6 فجأة: خلال 60 مللي ثانية يصل إلى ما دون 2 ديسيبل من الهدف
            var c3 = FxChainFor(p);
            var pre = FxSine(rate, 1000, 0.01, 0.5); FxRun(c3, pre);
            var step = FxSine(rate, 1000, Math.Pow(10, -6 / 20.0), 0.2); FxRun(c3, step);
            int from = (int)(0.06 * rate), to = (int)(0.08 * rate);
            float pk = 0; for (int i = from * 2; i < to * 2; i++) pk = Math.Max(pk, Math.Abs(step[i]));
            double pkDb = 20 * Math.Log10(pk);
            Check(pkDb <= want + 2, "AU-05 attack too slow: " + D(pkDb) + " at 60-80 ms");
        }

        // AU-06/AU-12 المحدد: 200٪ مع كل مؤثر جاهز وإشارة كاملة — لا عينة فوق −1 dBFS
        float ceiling = (float)Math.Pow(10, FxChain.CeilingDb / 20.0) + 1e-4f;
        foreach (var preset in FxPresets.BuiltIn)
        {
            var p = preset.Params.Clone(); p.Limiter = true;
            var c = FxChainFor(p, rate, volume: 2f);
            var x = FxSine(rate, 220, 0.98, 1.0);
            var n = FxNoise(rate, 0.98, 1.0, 3);
            var y = x.Concat(n).ToArray();
            FxRun(c, y);
            float mx = y.Max(Math.Abs);
            Check(mx <= ceiling, $"AU-06 «{preset.Name}» peak {mx:0.0000} > ceiling");
            Check(y.All(float.IsFinite), $"AU-06 «{preset.Name}» non-finite");
        }

        // AU-07 البوابة: الضوضاء الخافتة تنخفض، والكلام يمر
        {
            var p = new FxParams { GateDb = -45, GateRangeDb = 12, Limiter = false };
            var c = FxChainFor(p);
            var noise = FxNoise(rate, Math.Pow(10, -60 / 20.0) * 1.73, 1.0);
            double nIn = FxRmsDb(noise, rate, 0.4);
            FxRun(c, noise);
            double nOut = FxRmsDb(noise, rate, 0.4);
            Check(nIn - nOut >= 9, $"AU-07 noise reduced only {D(nIn - nOut)} dB");
            var speech = FxSine(rate, 500, 0.1, 0.6);
            double sIn = FxRmsDb(speech, rate, 0.3);
            FxRun(c, speech);
            double sOut = FxRmsDb(speech, rate, 0.3);
            Check(Math.Abs(sIn - sOut) <= 1, $"AU-07 speech changed {D(sOut - sIn)} dB");
        }

        // AU-08 أحادي: صوت في اليسار فقط يخرج متساويًا في الجهتين
        {
            var c = FxChainFor(new FxParams { Mono = true, Limiter = false });
            var x = FxSine(rate, 440, 0.5, 0.5, rightToo: false);
            FxRun(c, x);
            double diff = 0; for (int i = 0; i < x.Length; i += 2) diff = Math.Max(diff, Math.Abs(x[i] - x[i + 1]));
            Check(diff < 1e-6, "AU-08 L/R differ " + diff);
            double l = FxRmsDb(x, rate, 0.2);
            Check(Math.Abs(l - (20 * Math.Log10(0.25 / Math.Sqrt(2)))) <= 0.5, "AU-08 level " + D(l));
        }

        // AU-09 صمود: الصمت يبقى صمتًا، كل تردد عينات، وقيمة غير صالحة لا تكسر المعالجة
        foreach (int r in new[] { 44100, 48000, 96000 })
            foreach (var preset in FxPresets.BuiltIn)
            {
                var c = FxChainFor(preset.Params, r);
                var s = new float[r];   // نصف ثانية ستيريو
                FxRun(c, s);
                Check(s.All(v => Math.Abs(v) < 1e-6f), $"AU-09 silence not silent («{preset.Name}», {r})");
                var x = FxNoise(r, 0.3, 0.5);
                FxRun(c, x);
                Check(x.All(float.IsFinite), $"AU-09 non-finite («{preset.Name}», {r})");
            }
        {
            var c = FxChainFor(FxPresets.Find("speech")!.Params);
            var x = FxNoise(rate, 0.3, 0.2);
            x[100] = float.NaN; x[101] = float.PositiveInfinity;
            FxRun(c, x);
            Check(x.All(float.IsFinite) && c.Resets > 0, "AU-09 NaN input");
            var y = FxSine(rate, 1000, 0.1, 0.5);
            FxRun(c, y);
            Check(y.All(float.IsFinite) && FxRmsDb(y, rate, 0.2) > -40, "AU-09 no recovery after NaN");
            var bad = new FxParams { Balance = float.NaN, HighPassHz = 1e9f, HumHz = 77, GateDb = 5, CompRatio = -3, PresenceDb = 99, Crossfeed = float.PositiveInfinity, Eq = new[] { 99f, float.NaN } }.Sanitized();
            Check(bad.Balance == 0 && bad.HighPassHz == 400 && bad.HumHz == 0 && bad.GateDb == 0 && bad.CompRatio == 1 && bad.PresenceDb == 9 && bad.Crossfeed == 0
                && bad.Eq.Length == FxParams.EqBands && bad.Eq[0] == 12 && bad.Eq[1] == 0, "AU-09 sanitize");
        }

        // AU-10 التنقل بين المؤثرات أثناء التشغيل بلا طقطقة
        {
            var c = FxChainFor(new FxParams { Limiter = false });
            double w = 2 * Math.PI * 440 / rate;
            var order = FxPresets.BuiltIn.Concat(FxPresets.BuiltIn.Reverse()).ToList();
            var x = FxSine(rate, 440, 0.25, 0.2 * order.Count + 0.3);
            int blk = 480;   // 10 مللي ثانية
            int perPreset = (int)(0.2 * rate);
            for (int i = 0, k = 0; i < x.Length / 2; i += blk)
            {
                if (i % perPreset == 0 && k < order.Count) c.SetParams(order[k++].Params);
                c.Process(x.AsSpan(i * 2, Math.Min(blk, x.Length / 2 - i) * 2));
            }
            // في نوافذ 20 مللي ثانية: أكبر قفزة بين عينتين ≤ 4 × (ω × أعلى قيمة)
            int win = (int)(0.02 * rate);
            for (int s = win; s + win < x.Length / 2; s += win)
            {
                float pk = 0, jump = 0;
                for (int i = s; i < s + win; i++) { pk = Math.Max(pk, Math.Abs(x[i * 2])); jump = Math.Max(jump, Math.Abs(x[i * 2] - x[(i - 1) * 2])); }
                if (pk < 0.005f) continue;
                Check(jump <= 4 * w * pk + 1e-4, $"AU-10 click at {s * 1000 / rate} ms: jump {jump:0.0000} peak {pk:0.0000}");
            }
        }

        // AU-11 الأداء: 10 ثوانٍ ستيريو بكل المراحل
        {
            var heavy = new FxParams
            {
                Mono = false, Balance = 0.1f, HighPassHz = 80, HumHz = 50, GateDb = -50, Eq = new float[] { 2, 1, -1, 1, 2, 3, 2, 1, -1, -2 }, PreampDb = -1,
                Compressor = true, PresenceDb = 3, DeEss = true, Crossfeed = 0.4f, Leveler = true, Limiter = true
            };
            var c = FxChainFor(heavy, rate, 1.5f);
            var x = FxNoise(rate, 0.3, 10);
            FxRun(c, x, 256);   // دفء
            x = FxNoise(rate, 0.3, 10, 9);
            var sw = Stopwatch.StartNew();
            FxRun(c, x);
            long ms = sw.ElapsedMilliseconds;
            Console.WriteLine($"SMOKE audio fx: 10 s stereo (all stages) processed in {ms} ms");
            Check(ms <= 400, $"AU-11 too slow: {ms} ms for 10 s (limit 400 = 4% of one core on the build machine)");
        }

        // طابور التوقيت: المبكر ينتظر بصمت، والمتأخر يُتخطى، والإيقاف المؤقت يزيح المواعيد
        {
            var q = new PtsQueue { Rate = rate };
            var data = new float[480 * 2]; Array.Fill(data, 0.5f);
            q.Push(data, 480, 1_000_000);
            var dst = new float[4800 * 2];
            q.Read(dst, 950_000);
            int first = Array.FindIndex(dst, v => v != 0) / 2;
            Check(Math.Abs(first - 2400) <= 50, "PTS early chunk starts at frame " + first);
            q.Clear(); q.Push((float[])data.Clone(), 480, 1_000_000);
            q.Read(dst, 1_100_000);
            Check(dst.All(v => v == 0) && q.DroppedFrames >= 480, "PTS late chunk not dropped");
            q.Clear(); q.Push((float[])data.Clone(), 480, 1_000_000); q.Shift(500_000);
            Array.Clear(dst); q.Read(dst, 1_000_000);
            Check(dst.All(v => v == 0), "PTS shift ignored");
            q.Clear(); q.Push((float[])data.Clone(), 480, 1_000_000);
            Array.Clear(dst); q.Read(dst.AsSpan(0, 960), null);
            Check(dst.Take(960).All(v => v == 0.5f), "PTS no-clock order");
        }

        // مؤثرات جاهزة: 13، معرّفات فريدة، «الأصلي» بلا معالجة وكل غيره معالجة
        Check(FxPresets.BuiltIn.Count == 13 && FxPresets.BuiltIn.Select(p => p.Id).Distinct().Count() == 13, "13 unique presets");
        Check(FxPresets.BuiltIn[0].Params.IsNeutral && FxPresets.BuiltIn.Skip(1).All(p => !p.Params.IsNeutral), "only «original» is neutral");
        Check(WebFx.Json(null) == "null" && WebFx.Json(FxPresets.BuiltIn[0].Params) == "null" && WebFx.Json(FxPresets.Find("speech")!.Params).Contains("\"hp\":80"), "web fx json");
        // مزج القنوات إلى ستيريو: الوسطى في الجهتين، وLFE لا تُستعمل، والستيريو كما هو
        {
            var six = new short[] { 0, 0, 0, 0, 16384, 16384 };
            var o = new float[2];
            FxEngine.Downmix(six, 6, 1, o);
            Check(Math.Abs(o[0] - o[1]) < 1e-6 && Math.Abs(o[0] - 0.25f) < 0.01f, $"downmix 5.1 center {o[0]} {o[1]}");
            FxEngine.Downmix(new short[] { 16384, -16384 }, 2, 1, o);
            Check(o[0] == 0.5f && o[1] == -0.5f, "downmix stereo");
            FxEngine.Downmix(new short[] { 8192 }, 1, 1, o);
            Check(o[0] == 0.25f && o[1] == 0.25f, "downmix mono");
        }
        Console.WriteLine("SMOKE audio fx math: ok (AU-01..12)");
    }

    // =====================================================================
    //  AX: داخل البرنامج
    // =====================================================================

    internal void RunAudioFxChecks()
    {
        RunAudioFxMathChecks();
        static void Check(bool ok, string what) { if (!ok) Console.WriteLine("SOFTFAIL " + "audio fx: " + what); }
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(20); } return cond(); }
        static void Pump(int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { Application.DoEvents(); Thread.Sleep(15); } }
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string D(double v) => v.ToString("0.0", inv);

        // كل خطوة تُطبع؛ وإن علقت خطوة دقيقة كاملة يُطبع اسمها وينتهي الفحص بدل الانتظار حتى مهلة البناء
        string step = "start";
        var stepAt = Stopwatch.StartNew();
        bool checksDone = false;
        void S(string name) { step = name; stepAt.Restart(); Console.WriteLine("SMOKE audio fx step: " + name); }
        new Thread(() =>
        {
            while (!checksDone)
            {
                Thread.Sleep(1000);
                if (!checksDone && stepAt.ElapsedMilliseconds > 60_000)
                {
                    Console.WriteLine($"SMOKE FAIL: audio fx hung at step «{step}» for {stepAt.ElapsedMilliseconds / 1000} s");
                    Log.Info($"audio fx checks hung at «{step}»");
                    Environment.Exit(3);
                }
            }
        }) { IsBackground = true, Name = "fx checks watchdog" }.Start();
        string savedFx = JsonSerializer.Serialize(Afx);
        int savedVolume = _settings.Volume;
        NullFxOutput? outp = null;
        FxEngine.TestOutput = r => outp = new NullFxOutput(r);
        double Rms(double sec = 0.4, int ch = 0) { var cap = outp?.Captured() ?? Array.Empty<float>(); return FxRmsDb(cap, 48000, sec, ch); }
        try
        {
            string dir = Path.Combine(Path.GetTempPath(), "masar-smoke-fx");
            Directory.CreateDirectory(dir);
            string stereo = Path.Combine(dir, "نغمة ستيريو.wav"), surround = Path.Combine(dir, "نغمة 5.1.wav"), left = Path.Combine(dir, "يسار فقط.wav");
            WriteFxWav(stereo, 48000, 2, 40, 1000, Math.Pow(10, -12 / 20.0));
            WriteFxWav(surround, 48000, 6, 12, 1000, Math.Pow(10, -12 / 20.0), new[] { 2 });   // في القناة الوسطى فقط
            WriteFxWav(left, 44100, 2, 12, 1000, Math.Pow(10, -12 / 20.0), new[] { 0 });
            var lib = new CourseLibrary { Name = "مؤثرات" };
            var course = new Course { Name = "دورة المؤثرات" };
            var group = new LectureGroup { Name = "محاضرة 1" };
            foreach (var (f, t) in new[] { (stereo, "ستيريو"), (surround, "5.1"), (left, "يسار") }) group.Videos.Add(new VideoItem { Path = f, Title = t, DurationMs = 10_000 });
            course.Groups.Add(group);
            lib.Courses.Add(course);
            string libPath = Path.Combine(dir, "مؤثرات" + Storage.LibraryExtension);
            Storage.SaveLibrary(libPath, lib);
            LoadLibrary(libPath, remember: false);
            Application.DoEvents();
            var g = _library.Courses[0].Groups[0];
            var c = _library.Courses[0];
            if (_muted) ToggleMute();
            SetVolume(100);
            Afx.LectureLevel = 100; Afx.LectureMuted = false;

            S("AX-01");
            // AX-01 مستوى معروف يمر عبر المحرك: نغمة −12 dBFS (RMS −15) مع تمهيد −6 ← −21 dBFS
            Afx.Custom = new FxParams { PreampDb = -6, Limiter = false };
            Afx.PresetId = FxPresets.CustomId;
            PlayVideo(g, g.Videos[0], 0);
            Check(Until(() => _fx.Attached && _mp.IsPlaying && outp != null && outp.ConsumedFrames > 48000 * 2, 20_000), $"AX-01 engine never played (attached {_fx.Attached}, state {_mp.State})");
            Pump(1200);
            double lvl = Rms();
            Console.WriteLine($"SMOKE audio fx: level through engine {D(lvl)} dBFS (want -21), clock {(FxEngine.Clock() != null ? "ok" : "none")}, output {_fx.OutputName}");
            Check(Math.Abs(lvl + 21) <= 1.5, "AX-01 level " + D(lvl));

            S("AX-04");
            // AX-04 التزامن: ساعة VLC متاحة، ومتوسط فرق التوقيت أقل من 40 مللي ثانية، ولا تخطٍّ في التشغيل الثابت
            Check(FxEngine.Clock() != null, "AX-04 libvlc_clock unavailable");
            _fx.Queue.TakeAverageOffsetMs();
            long drop0 = _fx.Queue.DroppedFrames;
            Pump(1500);
            double off = _fx.Queue.TakeAverageOffsetMs();
            long dropped = _fx.Queue.DroppedFrames - drop0;
            Console.WriteLine($"SMOKE audio fx: sync offset {D(off)} ms, dropped {dropped} frames in 1.5 s, queued {D(_fx.Queue.BufferedMs)} ms");
            Check(Math.Abs(off) < 40, "AX-04 offset " + D(off) + " ms");
            Check(dropped < 4800, "AX-04 dropped " + dropped);

            S("AX-02 pause/seek/rate");
            // AX-02 الإيقاف المؤقت، الاستئناف، القفز، السرعة
            _mp.SetPause(true);
            Check(Until(() => _mp.State == VLCState.Paused, 5000), "AX-02 pause");
            Pump(600);
            Check(Rms(0.3) < -70, "AX-02 sound while paused " + D(Rms(0.3)));
            _mp.SetPause(false);
            Check(Until(() => _mp.IsPlaying, 5000), "AX-02 resume");
            Pump(1000);
            Check(Math.Abs(Rms(0.3) + 21) <= 2, "AX-02 level after resume " + D(Rms(0.3)));
            _mp.Time = 25_000;
            Pump(1000);
            Check(_mp.Time >= 25_000 && Math.Abs(Rms(0.3) + 21) <= 2, $"AX-02 after seek: time {_mp.Time}, level {D(Rms(0.3))}");
            SetRate(2f);
            Pump(1200);
            double fast = Rms(0.3);
            SetRate(1f);
            Check(fast > -30, "AX-02 silent at 2x " + D(fast));

            S("AX-02 5.1");
            // AX-02 الفيديو التالي: 5.1 بالقناة الوسطى ← الجهتان متساويتان
            PlayVideo(g, g.Videos[1], 0);
            Check(Until(() => _mp.IsPlaying && _currentVideo == g.Videos[1], 10_000), "AX-02 next video");
            Pump(1500);
            double sl = Rms(0.3, 0), sr = Rms(0.3, 1);
            Console.WriteLine($"SMOKE audio fx: 5.1 center → L {D(sl)} R {D(sr)}");
            Check(sl > -40 && Math.Abs(sl - sr) <= 1, $"AX-02 5.1 downmix L {D(sl)} R {D(sr)}");

            S("AX-03");
            // AX-03 من رابط http (مثل يوتيوب وDrive والبث: نفس المخرج)
            using (var srv = new TestHttpServer())
            {
                srv.Serve("fx.wav", stereo, "audio/wav");
                PlayMedia(new Media(_libVLC, srv.Url("fx.wav"), FromType.FromLocation));
                Check(Until(() => _mp.IsPlaying, 10_000), "AX-03 http play");
                Pump(1500);
                Check(Math.Abs(Rms(0.3) + 21) <= 2, "AX-03 http level " + D(Rms(0.3)));
            }

            S("mono");
            // مؤثر «صوت في جهة واحدة» على ملف يساري (44.1 كيلو يحوّله VLC إلى 48)
            Afx.PresetId = "mono";
            PlayVideo(g, g.Videos[2], 0);
            Check(Until(() => _mp.IsPlaying && _currentVideo == g.Videos[2], 10_000), "mono play");
            Pump(1500);
            double ml = Rms(0.3, 0), mr = Rms(0.3, 1);
            Check(ml > -40 && Math.Abs(ml - mr) <= 0.5, $"mono preset L {D(ml)} R {D(mr)}");

            S("AX-06");
            // AX-06 مؤثر الدورة: يُطبَّق، ويُحفظ مع المكتبة، وينتقل بالدمج
            c.AudioPreset = "night";
            PlayVideo(g, g.Videos[0], 0);
            Check(Until(() => _mp.IsPlaying && _currentVideo == g.Videos[0], 10_000), "AX-06 play");
            Check(_fx.Attached && _fx.Chain.Params.SameAs(FxPresets.Find("night")!.Params.Sanitized()), "AX-06 course preset not applied");
            var reread = Storage.FromJson(Storage.Serialize(_library), libPath, resolve: false);
            Check(reread.Courses[0].AudioPreset == "night", "AX-06 not saved with the library");
            var other = new Course { Name = "x" };
            LibrarySync.CopyCourseInfo(c, other);
            Check(other.AudioPreset == "night", "AX-06 merge copy");
            // Shift+E: يطفئ مؤثر الدورة ثم يعيده
            ToggleFx();
            Check(!FxOn && c.AudioPreset == FxPresets.OriginalId && !_fx.Attached, "AX-06 toggle off");
            Check(Until(() => _mp.IsPlaying, 10_000), "AX-06 plays after toggle off (VLC output)");
            ToggleFx();
            Check(FxOn && c.AudioPreset == "night" && _fx.Attached, "AX-06 toggle on");
            Check(Until(() => _mp.IsPlaying, 10_000), "AX-06 plays after toggle on");

            S("AX-05");
            // AX-05 فصل جهاز الإخراج: يعود وحده؛ وإن تعذّر: رجوع لـ VLC مع المعادل، والفيديو لم يتوقف
            Check(Until(() => outp != null && outp.ConsumedFrames > 4800, 5000), "AX-05 output running");
            var first = outp!;
            first.FailAfterFrames = first.ConsumedFrames + 2400;
            Check(Until(() => outp != first && outp!.ConsumedFrames > 4800, 8000) && _fx.Attached && !_fxFallback, "AX-05 output not reopened");
            FxEngine.TestOutput = _ => throw new InvalidOperationException("لا جهاز صوت (فحص)");
            outp!.FailAfterFrames = outp.ConsumedFrames + 2400;
            Check(Until(() => _fxFallback, 10_000), "AX-05 no fallback");
            Check(!_fx.Attached && _vlcEqSet && BannerActive && _bannerKey == "fx", "AX-05 fallback state");
            Check(Until(() => _mp.IsPlaying, 10_000), "AX-05 video stopped after fallback: " + _mp.State);
            Check(FxStatusText().StartsWith("الوضع الاحتياطي"), "AX-05 status: " + FxStatusText());
            FxEngine.TestOutput = r => outp = new NullFxOutput(r);
            RetryFx();
            Check(_fx.Attached && !_fxFallback && Until(() => _mp.IsPlaying, 10_000), "AX-05 retry");

            S("mixer");
            // قناة المحاضرة في الميكسر: 50٪ ← −6 ديسيبل
            Afx.PresetId = FxPresets.CustomId; c.AudioPreset = null;
            Afx.Custom = new FxParams { PreampDb = -6, Limiter = false };
            ApplyFx(restart: true);
            Pump(1500);
            double full = Rms(0.3);
            Afx.LectureLevel = 50;
            AudioFxPreview();
            Pump(800);
            double half = Rms(0.3);
            Check(Math.Abs(full - half - 6.02) <= 1, $"mixer lecture 50%: {D(full)} → {D(half)}");
            S("mixer mute");
            Afx.LectureMuted = true; AudioFxPreview(); Pump(500);
            Check(Rms(0.2) < -70, "mixer lecture mute");
            Afx.LectureMuted = false; Afx.LectureLevel = 100; AudioFxPreview();

            S("AX-10");
            // AX-10 اللوحة: تفتح، تختار مؤثرًا، تعديل المعادل يصير «معدَّلًا» ويُسمع، وربط الدورة يحفظ المؤثر أولًا
            S("open panel");
            ShowAudioFx();
            var form = _fxForm!;
            Application.DoEvents();
            SaveSmokeShot(form, "audio-fx");
            int sp = form.PresetBoxForTest.Items.Cast<FxPreset>().ToList().FindIndex(p => p.Id == "speech");
            form.PresetBoxForTest.SelectedIndex = sp;
            Application.DoEvents();
            Check(Afx.PresetId == "speech" && _fx.Chain.Params.SameAs(FxPresets.Find("speech")!.Params.Sanitized()), "AX-10 preset pick");
            form.EqForTest[5].SetByUser(6);
            Application.DoEvents();
            Check(Afx.PresetId == FxPresets.CustomId && Afx.Custom != null && Afx.Custom.Eq[5] == 6 && _fx.Chain.Params.Eq[5] == 6, "AX-10 eq edit");
            S("bind course");
            var oldInput = Dialogs.SmokeInput;
            Dialogs.SmokeInput = (_, _) => "مؤثر الفحص";
            try { form.ForCourseForTest.Checked = true; Application.DoEvents(); }
            finally { Dialogs.SmokeInput = oldInput; }
            var mine = Afx.UserPresets.FirstOrDefault(p => p.Name == "مؤثر الفحص");
            Check(mine != null && c.AudioPreset == mine.Id && mine.Params.Eq[5] == 6, "AX-10 bind course saves the edit first");
            S("mixer strip");
            var strip = form.StripForTest("lecture")!;
            strip.Fader.SetByUser(150);
            Application.DoEvents();
            Check(Afx.LectureLevel == 150, "AX-10 mixer strip");
            strip.Fader.SetByUser(100);
            Check(form.StatusForTest.StartsWith("المؤثرات تعمل"), "AX-10 status: " + form.StatusForTest);
            SaveSmokeShot(form, "audio-fx-custom");
            S("AX-10 import");
            // استيراد ملف: صالح يُضاف بقيم سليمة، وتالف يُرفض
            string good = Path.Combine(dir, "جيد.masarfx"), bad = Path.Combine(dir, "تالف.masarfx");
            File.WriteAllText(good, JsonSerializer.Serialize(new FxPreset { Id = "x", Name = "مستورد", Params = new FxParams { PresenceDb = 99, Eq = new[] { 50f } } }));
            File.WriteAllText(bad, "{ not json");
            var imp = AudioFxForm.ImportFile(Afx, good, out _);
            Check(imp != null && imp.Id.StartsWith("user:") && imp.Params.PresenceDb == 9 && imp.Params.Eq[0] == 12, "AX-10 import good");
            Check(AudioFxForm.ImportFile(Afx, bad, out string? err) == null && err != null, "AX-10 import bad");
            form.Close();
            Application.DoEvents();
            Check(_fxForm == null, "AX-10 form closed");

            S("AX-07");
            // AX-07 ترقية الإعدادات: «توحيد مستوى الصوت» القديم ← «فيديو عام»، وقيم تالفة تُصلح
            var keep = _settings.AudioFx;
            _settings.AudioFx = new AudioFxSettings { UserPresets = null!, Custom = new FxParams { Balance = float.NaN }, PresetId = "custom" };
            _settings.NormalizeAudio = true;
            MigrateAudioSettings();
            Check(_settings.AudioFx.PresetId == "general" || _settings.AudioFx.PresetId == FxPresets.CustomId, "AX-07 normvol migration: " + _settings.AudioFx.PresetId);
            Check(!_settings.NormalizeAudio && _settings.AudioFx.MigratedNormalize && _settings.AudioFx.UserPresets != null && _settings.AudioFx.Custom!.Balance == 0, "AX-07 heal");
            _settings.AudioFx = new AudioFxSettings { PresetId = "لا يوجد" };
            _settings.NormalizeAudio = true;
            MigrateAudioSettings();
            Check(_settings.AudioFx.PresetId == "general", "AX-07 unknown preset then normvol: " + _settings.AudioFx.PresetId);
            var parsed = JsonSerializer.Deserialize<AppSettings>("{\"AudioFx\":{\"PresetId\":\"speech\",\"Custom\":{\"Eq\":[3]}}}", Storage.JsonOptions)!;
            Check(parsed.AudioFx.PresetId == "speech" && FxParams.Fix(parsed.AudioFx.Custom!.Eq).Length == 10, "AX-07 json");
            _settings.AudioFx = keep;

            S("AX-11 sync between devices");
            // AX-11 المزامنة بين أجهزة الحساب: الأحدث يغلب عند الدمج، ويُحفظ في المكتبة، ويُطبَّق هنا بلا سماعة الجهاز الآخر
            {
                var t1 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                var newer = new CourseLibrary { AudioFx = SharedAudioFx.From(new AudioFxSettings { PresetId = "night", LectureLevel = 150 }, t1.AddDays(1)) };
                var older = new CourseLibrary { AudioFx = SharedAudioFx.From(new AudioFxSettings { PresetId = "speech" }, t1) };
                LibrarySync.Merge(older, newer);
                Check(older.AudioFx!.PresetId == "night" && older.AudioFx.LectureLevel == 150, "AX-11 newer wins in merge");
                LibrarySync.Merge(newer, new CourseLibrary { AudioFx = SharedAudioFx.From(new AudioFxSettings { PresetId = "speech" }, t1) });
                Check(newer.AudioFx!.PresetId == "night", "AX-11 older does not win");
                var back = Storage.FromJson(Storage.Serialize(newer), libPath, resolve: false);
                Check(back.AudioFx?.LectureLevel == 150 && back.AudioFx.UpdatedUtc == t1.AddDays(1), "AX-11 saved with the library");

                c.AudioPreset = null;   // مؤثر الدورة يغلب العام؛ الفحص هنا للعام
                string? dev = Afx.OutputDeviceId; int syncMs = Afx.SyncMs;
                var syncPreset = new FxPreset { Id = "user:sync", Name = "من الجهاز الآخر", Params = new FxParams { PresenceDb = 4 } };
                var otherDevice = new AudioFxSettings { PresetId = syncPreset.Id, IbadaLevel = 40, UserPresets = new() { syncPreset }, OutputDeviceId = "جهاز آخر", SyncMs = 300 };
                _library.AudioFx = SharedAudioFx.From(otherDevice, Stamp.Next(DateTime.UtcNow.AddMinutes(1)));
                PullSharedAudioFx();
                Check(Afx.PresetId == syncPreset.Id && Afx.IbadaLevel == 40 && Afx.UserPresets.Any(p => p.Id == syncPreset.Id), "AX-11 pulled: " + Afx.PresetId);
                Check(Afx.OutputDeviceId == dev && Afx.SyncMs == syncMs, "AX-11 device settings must stay local");
                Check(_fx.Chain.Params.PresenceDb == 4, "AX-11 pulled preset is heard");
                var before = _library.AudioFx!.UpdatedUtc;
                Afx.LectureLevel = 77;
                AudioFxChanged();
                Check(_library.AudioFx!.LectureLevel == 77 && _library.AudioFx.UpdatedUtc > before, "AX-11 change pushed to the library");
                Afx.LectureLevel = 100; Afx.IbadaLevel = 100;
                AudioFxChanged();
            }

            S("AX-08");
            // AX-08 العبادة والتنبيهات
            Afx.IbadaLevel = 50;
            Check(IbadaVolume() == 50, "AX-08 level");
            byte[] loud = ChimeWav(1), soft = ChimeWav(0.5);
            short Peak(byte[] w) { short m = 0; for (int i = 44; i + 1 < w.Length; i += 2) m = Math.Max(m, Math.Abs(BitConverter.ToInt16(w, i))); return m; }
            Check(Math.Abs(Peak(soft) * 2 - Peak(loud)) <= 4, $"AX-08 chime scaled: {Peak(soft)} vs {Peak(loud)}");
            Afx.IbadaMuted = true;
            Check(IbadaVolume() == 0, "AX-08 mute");
            Afx.IbadaMuted = false; Afx.IbadaLevel = 100;

            S("AX-09");
            // AX-09 ميكسر التسجيل: المرشحات صحيحة ويقبلها ffmpeg المرفق
            Check(RecordingEdit.AudioFilter(100, false, false) == null, "AX-09 neutral");
            Check(RecordingEdit.AudioFilter(100, true, false) == "volume=0", "AX-09 muted");
            string? clean = RecordingEdit.AudioFilter(150, false, true);
            Check(clean != null && clean.Contains("highpass") && clean.Contains("afftdn") && clean.Contains("volume=1.5") && clean.Contains("alimiter"), "AX-09 clean: " + clean);
            if (Tools.FindFfmpeg() is { } ff)
            {
                string mic = Path.Combine(dir, "mic.wav"), outWav = Path.Combine(dir, "mic-out.wav");
                WriteFxWav(mic, 48000, 1, 2, 1000, 0.1);
                // على خيط آخر: الانتظار المتزامن على خيط الواجهة يعلق (الاستكمال يطلب خيط الواجهة نفسه)
                var run = Task.Run(() => ScreenRecorder.RunAsync(ff, $"-hide_banner -v error -y -i \"{mic}\" -filter_complex \"[0:a]{clean}[af0]\" -map \"[af0]\" \"{outWav}\"", 50_000));
                Check(Until(() => run.IsCompleted, 55_000), "AX-09 ffmpeg did not finish");
                var r = run.Result;
                Check(r.Code == 0 && File.Exists(outWav) && new FileInfo(outWav).Length > 10_000, "AX-09 ffmpeg rejected the filter: " + r.Err);
            }
            else Console.WriteLine("SMOKE audio fx: ffmpeg not found, AX-09 ffmpeg run skipped");

            StopPlaybackCore(clearCurrent: true);
            Console.WriteLine("SMOKE audio fx: ok (AX-01..11)");
        }
        finally
        {
            S("restore");
            try { _fxForm?.Close(); } catch { }
            FxEngine.TestOutput = null;
            _settings.AudioFx = JsonSerializer.Deserialize<AudioFxSettings>(savedFx) ?? new AudioFxSettings();
            _fxFallback = false;
            HideBanner("fx");
            ApplyFx(restart: false);
            SetVolume(savedVolume);
            checksDone = true;
        }
        Check(!_fx.Attached, "engine left attached after the checks");
    }
}
