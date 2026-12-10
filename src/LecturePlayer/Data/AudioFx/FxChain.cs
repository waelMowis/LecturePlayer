using System.Runtime.CompilerServices;

namespace LecturePlayer.Data.AudioFx;

/// <summary>مرشح من الدرجة الثانية (معادلات RBJ) لقناتين، بدقة double.</summary>
internal sealed class Biquad
{
    private double _b0 = 1, _b1, _b2, _a1, _a2, _l1, _l2, _r1, _r2;

    private void Set(double b0, double b1, double b2, double a0, double a1, double a2)
    {
        _b0 = b0 / a0; _b1 = b1 / a0; _b2 = b2 / a0; _a1 = a1 / a0; _a2 = a2 / a0;
    }

    private static (double cos, double alpha) W(double fs, double f, double q)
    {
        double w0 = 2 * Math.PI * Math.Clamp(f, 5, fs * 0.49) / fs;
        return (Math.Cos(w0), Math.Sin(w0) / (2 * q));
    }

    public void Peaking(double fs, double f, double q, double db)
    {
        double a = Math.Pow(10, db / 40);
        var (c, al) = W(fs, f, q);
        Set(1 + al * a, -2 * c, 1 - al * a, 1 + al / a, -2 * c, 1 - al / a);
    }

    public void HighPass(double fs, double f, double q)
    {
        var (c, al) = W(fs, f, q);
        Set((1 + c) / 2, -(1 + c), (1 + c) / 2, 1 + al, -2 * c, 1 - al);
    }

    public void LowPass(double fs, double f, double q)
    {
        var (c, al) = W(fs, f, q);
        Set((1 - c) / 2, 1 - c, (1 - c) / 2, 1 + al, -2 * c, 1 - al);
    }

    public void Notch(double fs, double f, double q)
    {
        var (c, al) = W(fs, f, q);
        Set(1, -2 * c, 1, 1 + al, -2 * c, 1 - al);
    }

    public void Reset() { _l1 = _l2 = _r1 = _r2 = 0; }

    /// <summary>قيم صغيرة جدًا تُصفَّر (الأرقام دون الطبيعية تبطئ المعالج).</summary>
    public void Flush()
    {
        if (Math.Abs(_l1) < 1e-25) _l1 = 0; if (Math.Abs(_l2) < 1e-25) _l2 = 0;
        if (Math.Abs(_r1) < 1e-25) _r1 = 0; if (Math.Abs(_r2) < 1e-25) _r2 = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public double L(double x) { double y = _b0 * x + _l1; _l1 = _b1 * x - _a1 * y + _l2; _l2 = _b2 * x - _a2 * y; return y; }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public double R(double x) { double y = _b0 * x + _r1; _r1 = _b1 * x - _a1 * y + _r2; _r2 = _b2 * x - _a2 * y; return y; }
}

/// <summary>انتقال ناعم بين 0 و1 (تشغيل مرحلة أو إيقافها بلا طقطقة).</summary>
internal sealed class Ramp
{
    public float Value, Target;
    private float _step = 0.001f;
    public void Init(int rate, float ms = 30) => _step = 1f / Math.Max(1f, rate * ms / 1000f);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float Next()
    {
        if (Value < Target) Value = Math.Min(Target, Value + _step);
        else if (Value > Target) Value = Math.Max(Target, Value - _step);
        return Value;
    }
    public bool Off => Value == 0 && Target == 0;
    public void Jump(float v) { Value = Target = v; }
}

/// <summary>
/// سلسلة المؤثرات كاملة لصوت ستيريو متداخل (float). آمنة للخيوط: الإعدادات تُضبط من الواجهة وتُطبَّق في بداية الكتلة التالية
/// بانتقال ناعم. تعمل على خيط الصوت فقط (Process).
/// </summary>
public sealed class FxChain
{
    public const float CeilingDb = -1f;
    private static readonly float Ceiling = (float)Math.Pow(10, CeilingDb / 20.0);

    private int _rate;
    private FxParams _p = new() { Limiter = false };
    private volatile FxParams? _pending;
    private volatile float _volumeTarget = 1f;
    private volatile bool _mute;

    // المراحل
    private readonly Ramp _mono = new(), _hp = new(), _hum = new(), _gate = new(), _comp = new(), _de = new(), _lev = new(), _lim = new();
    private float _balance;
    private readonly Biquad _hp1 = new(), _hp2 = new();
    private float _hpFreq;
    private readonly Biquad[] _humF = { new(), new(), new(), new() };
    private int _humHz;
    private double _gateEnv, _gateGain = 1, _gateHold;
    private readonly Biquad[] _eq = Enumerable.Range(0, FxParams.EqBands).Select(_ => new Biquad()).ToArray();
    private readonly float[] _eqCur = new float[FxParams.EqBands];
    private float _preCur;
    private double _compEnv, _compGr;
    // قيم الضاغط والبوابة الحالية: تقترب من الهدف تدريجيًا (تغيير المؤثر أثناء التشغيل بلا قفزة في المستوى)
    private float _mkCur, _mkPrev, _thrCur, _slopeCur = 1f / 3, _gThrCur, _gRngCur = 12;
    private readonly Biquad _presence = new();
    private float _presCur;
    private readonly Biquad _deL = new();
    private double _deEnv;
    private readonly Biquad _cfL = new();
    private float _cfCur;
    private readonly float[] _cfDelay = new float[64];
    private int _cfPos, _cfLen = 14;
    private double _levMs = 1e-6, _levGainDb, _levLin = 1;
    private double _volCur = 1;
    private float[] _limBuf = new float[256];
    private int _limPos, _limLen = 72;
    private double _limEnv, _limGain = 1;

    // المقاييس (تقرأها الواجهة)
    public float InPeak { get; private set; }
    public float OutPeak { get; private set; }
    public float Reduction { get; private set; }
    public long Frames { get; private set; }
    public int Resets { get; private set; }
    public int SampleRate => _rate;

    public FxChain(int rate = 48000) { Configure(rate); }

    /// <summary>تردد العينات (يصفّر الحالة).</summary>
    public void Configure(int rate)
    {
        _rate = Math.Clamp(rate, 8000, 384000);
        foreach (var r in new[] { _mono, _hp, _hum, _gate, _comp, _de, _lev, _lim }) r.Init(_rate);
        _limLen = Math.Clamp((int)(_rate * 0.0015), 8, _limBuf.Length / 2);
        _cfLen = Math.Clamp((int)(_rate * 0.0003), 1, _cfDelay.Length / 2);
        _deL.HighPass(_rate, 5500, 0.707);
        _cfL.LowPass(_rate, 700, 0.5);
        _hpFreq = 0; _humHz = 0;   // المعاملات تُحسب من جديد للتردد الجديد
        var p = _pending ?? _p;
        _pending = null;
        ApplyParams(p, jump: true);
        ResetState();
    }

    public void SetParams(FxParams p) => _pending = p.Sanitized();
    public FxParams Params => _pending ?? _p;
    /// <summary>مستوى الصوت 0..2 (أكثر من 1 = تضخيم يحميه المحدد).</summary>
    public float Volume { get => _volumeTarget; set => _volumeTarget = float.IsFinite(value) ? Math.Clamp(value, 0f, 2f) : 1f; }
    public bool Mute { get => _mute; set => _mute = value; }

    /// <summary>تمرير الصوت كما هو بالضبط (لا مرحلة ولا مستوى ولا محدد).</summary>
    public bool PassThrough =>
        _p.IsNeutral && !_p.Limiter && Math.Abs(_volumeTarget - 1f) < 1e-6 && !_mute && Math.Abs(_volCur - 1) < 1e-9
        && _mono.Off && _hp.Off && _hum.Off && _gate.Off && _comp.Off && _de.Off && _lev.Off && _lim.Off
        && _eqCur.All(g => g == 0) && _preCur == 0 && _presCur == 0 && _cfCur == 0 && Math.Abs(_balance) < 1e-6;

    public void ResetState()
    {
        _hp1.Reset(); _hp2.Reset(); foreach (var b in _humF) b.Reset(); foreach (var b in _eq) b.Reset();
        _presence.Reset(); _deL.Reset(); _cfL.Reset();
        _gateEnv = 0; _gateGain = 1; _gateHold = 0; _compEnv = 0; _compGr = 0; _deEnv = 0; _levMs = 1e-6; _levGainDb = 0; _levLin = 1;
        Array.Clear(_cfDelay); Array.Clear(_limBuf); _limEnv = 0; _limGain = 1; _limPos = 0; _cfPos = 0;
    }

    private void ApplyParams(FxParams p, bool jump)
    {
        _p = p;
        void T(Ramp r, bool on) { if (jump) r.Jump(on ? 1 : 0); else r.Target = on ? 1 : 0; }
        T(_mono, p.Mono);
        T(_hp, p.HighPassHz > 0);
        if (p.HighPassHz > 0 && Math.Abs(p.HighPassHz - _hpFreq) > 0.01f)
        {
            // Butterworth من الدرجة الرابعة: مرشحان متتاليان
            _hpFreq = p.HighPassHz;
            _hp1.HighPass(_rate, _hpFreq, 0.5412);
            _hp2.HighPass(_rate, _hpFreq, 1.3066);
        }
        T(_hum, p.HumHz > 0);
        if (p.HumHz > 0 && p.HumHz != _humHz)
        {
            _humHz = p.HumHz;
            for (int i = 0; i < _humF.Length; i++) _humF[i].Notch(_rate, _humHz * (i + 1), 12 + 4 * i);
        }
        T(_gate, p.GateDb < 0);
        T(_comp, p.Compressor);
        T(_de, p.DeEss);
        T(_lev, p.Leveler);
        T(_lim, p.Limiter);
        if (jump)
        {
            for (int i = 0; i < FxParams.EqBands; i++) _eqCur[i] = float.NaN;
            _preCur = p.PreampDb; _presCur = float.NaN; _cfCur = p.Crossfeed; _balance = p.Balance;
            _mkCur = _mkPrev = p.CompMakeupDb; _thrCur = p.CompThresholdDb; _slopeCur = 1f / p.CompRatio; _gThrCur = p.GateDb; _gRngCur = p.GateRangeDb;
            UpdateEq(jump: true);
        }
    }

    /// <summary>كسب المعادل ووضوح الكلام يقترب من الهدف بحد أقصى 0.5 ديسيبل لكل كتلة (بلا طقطقة).</summary>
    private void UpdateEq(bool jump)
    {
        var eq = _p.Eq;
        for (int i = 0; i < FxParams.EqBands; i++)
        {
            float target = i < eq.Length ? eq[i] : 0;
            float cur = _eqCur[i];
            if (cur == target) continue;
            float next = jump || float.IsNaN(cur) ? target : cur + Math.Clamp(target - cur, -0.5f, 0.5f);
            _eqCur[i] = next;
            if (FxParams.EqFreqs[i] < _rate * 0.45) _eq[i].Peaking(_rate, FxParams.EqFreqs[i], 1.4, next);
            else _eq[i].Peaking(_rate, _rate * 0.4, 1.4, 0);
        }
        float pre = _p.PreampDb;
        if (_preCur != pre) _preCur = jump ? pre : _preCur + Math.Clamp(pre - _preCur, -0.5f, 0.5f);
        float pres = _p.PresenceDb;
        if (_presCur != pres)
        {
            _presCur = jump || float.IsNaN(_presCur) ? pres : _presCur + Math.Clamp(pres - _presCur, -0.5f, 0.5f);
            _presence.Peaking(_rate, 3000, 0.9, _presCur);
        }
        float cf = _p.Crossfeed;
        if (_cfCur != cf) _cfCur = jump ? cf : _cfCur + Math.Clamp(cf - _cfCur, -0.05f, 0.05f);
        float bal = _p.Balance;
        if (_balance != bal) _balance = jump ? bal : _balance + Math.Clamp(bal - _balance, -0.05f, 0.05f);
        static float Step(float cur, float target, float max, bool jump) => jump || float.IsNaN(cur) ? target : cur + Math.Clamp(target - cur, -max, max);
        _mkPrev = _mkCur;
        _mkCur = Step(_mkCur, _p.CompMakeupDb, 0.5f, jump);
        _thrCur = Step(_thrCur, _p.CompThresholdDb, 1f, jump);
        _slopeCur = Step(_slopeCur, 1f / _p.CompRatio, 0.02f, jump);
        if (_p.GateDb < 0) _gThrCur = Step(_gThrCur, _p.GateDb, 1f, jump);
        _gRngCur = Step(_gRngCur, _p.GateRangeDb, 1f, jump);
    }

    private static double Coef(double ms, int rate) => Math.Exp(-1.0 / Math.Max(1e-3, ms * 0.001 * rate));
    private static double Db(double lin) => 20 * Math.Log10(lin + 1e-12);
    private static double Lin(double db) => Math.Pow(10, db / 20);

    /// <summary>يعالج كتلة ستيريو متداخلة (L,R,L,R…) في مكانها.</summary>
    public void Process(Span<float> buf)
    {
        int frames = buf.Length / 2;
        if (frames == 0) return;
        var pend = _pending;
        if (pend != null) { _pending = null; ApplyParams(pend, jump: false); }
        UpdateEq(jump: false);

        float inPeak = 0;
        for (int i = 0; i < frames * 2; i++) { float a = Math.Abs(buf[i]); if (a > inPeak) inPeak = a; }
        InPeak = float.IsFinite(inPeak) ? inPeak : 0;
        Frames += frames;
        if (PassThrough) { OutPeak = InPeak; Reduction = 0; return; }

        int rate = _rate;
        double gateAtt = Coef(1, rate), gateRel = Coef(100, rate), gateOpen = Coef(2, rate), gateClose = Coef(120, rate);
        double gateThr = _gThrCur < 0 ? Lin(_gThrCur) : 1, gateFloor = Lin(-_gRngCur), gateHoldS = 0.08 * rate;
        double compRel = Coef(_p.CompReleaseMs, rate), compAtt = Coef(_p.CompAttackMs, rate), compGrRel = Coef(_p.CompReleaseMs * 0.5, rate);
        double cT = _thrCur, slope = _slopeCur, mk0 = _mkPrev, mkD = _mkCur - _mkPrev, knee = 6;
        double deRel = Coef(60, rate), deThr = Lin(-30);
        double levCoef = Coef(400, rate), levStep = 3.0 / rate;
        double volCoef = Coef(20, rate);
        double limRel = Coef(80, rate), limAtt = 1 - Math.Exp(-4.6 / _limLen);
        double pre = Lin(_preCur);
        bool eqOn = _preCur != 0 || _eqCur.Any(g => g != 0);
        bool presOn = _presCur != 0;
        double cf = _cfCur * 0.5;
        double balL = _balance > 0 ? 1 - _balance : 1, balR = _balance < 0 ? 1 + _balance : 1;
        double volTarget = _mute ? 0 : _volumeTarget;
        float outPeak = 0; double maxRed = 0;

        for (int n = 0; n < frames; n++)
        {
            int k = n * 2;
            double l = buf[k], r = buf[k + 1];

            // 1) أحادي وتوازن
            float m = _mono.Next();
            if (m > 0) { double mid = (l + r) * 0.5; l += (mid - l) * m; r += (mid - r) * m; }
            l *= balL; r *= balR;

            // 2) قطع المنخفض
            float h = _hp.Next();
            if (h > 0) { double fl = _hp2.L(_hp1.L(l)), fr = _hp2.R(_hp1.R(r)); l += (fl - l) * h; r += (fr - r) * h; }

            // 3) الطنين
            float hm = _hum.Next();
            if (hm > 0)
            {
                double fl = l, fr = r;
                foreach (var b in _humF) { fl = b.L(fl); fr = b.R(fr); }
                l += (fl - l) * hm; r += (fr - r) * hm;
            }

            // 4) بوابة الضوضاء
            float g = _gate.Next();
            if (g > 0)
            {
                double pk = Math.Max(Math.Abs(l), Math.Abs(r));
                _gateEnv = pk > _gateEnv ? gateAtt * _gateEnv + (1 - gateAtt) * pk : gateRel * _gateEnv + (1 - gateRel) * pk;
                double want;
                if (_gateEnv >= gateThr) { want = 1; _gateHold = gateHoldS; }
                else if (_gateHold > 0) { want = 1; _gateHold--; }
                else want = gateFloor;
                _gateGain = want > _gateGain ? gateOpen * _gateGain + (1 - gateOpen) * want : gateClose * _gateGain + (1 - gateClose) * want;
                double gg = 1 + (_gateGain - 1) * g;
                l *= gg; r *= gg;
            }

            // 5) المعادل
            if (eqOn)
            {
                l *= pre; r *= pre;
                for (int b = 0; b < _eq.Length; b++) if (_eqCur[b] != 0) { l = _eq[b].L(l); r = _eq[b].R(r); }
            }

            // 6) الضاغط
            float c = _comp.Next();
            if (c > 0)
            {
                double pk = Math.Max(Math.Abs(l), Math.Abs(r));
                _compEnv = pk > _compEnv ? pk : compRel * _compEnv + (1 - compRel) * pk;
                double lvl = Db(_compEnv), over = lvl - cT, gr;
                if (2 * over < -knee) gr = 0;
                else if (2 * Math.Abs(over) <= knee) gr = (slope - 1) * (over + knee / 2) * (over + knee / 2) / (2 * knee);
                else gr = (slope - 1) * over;
                _compGr = gr < _compGr ? compAtt * _compGr + (1 - compAtt) * gr : compGrRel * _compGr + (1 - compGrRel) * gr;
                if (-_compGr > maxRed) maxRed = -_compGr;
                double gg = 1 + (Lin(_compGr + mk0 + mkD * (n + 1) / frames) - 1) * c;
                l *= gg; r *= gg;
            }

            // 7) وضوح الكلام
            if (presOn) { l = _presence.L(l); r = _presence.R(r); }

            // 8) تخفيف الصفير
            float d = _de.Next();
            if (d > 0)
            {
                double hl = _deL.L(l), hr = _deL.R(r);
                double pk = Math.Max(Math.Abs(hl), Math.Abs(hr));
                _deEnv = pk > _deEnv ? pk : deRel * _deEnv + (1 - deRel) * pk;
                if (_deEnv > deThr)
                {
                    double gg = Math.Max(0.25, Math.Pow(deThr / _deEnv, 0.6));
                    l -= hl * (1 - gg) * d; r -= hr * (1 - gg) * d;
                }
            }

            // 9) سماعة الأذن
            if (cf > 0)
            {
                double ll = _cfL.L(l), lr = _cfL.R(r);
                int rd = (_cfPos - _cfLen * 2 + _cfDelay.Length) % _cfDelay.Length;
                double dl = _cfDelay[rd], dr = _cfDelay[rd + 1];
                _cfDelay[_cfPos] = (float)ll; _cfDelay[_cfPos + 1] = (float)lr;
                _cfPos = (_cfPos + 2) % _cfDelay.Length;
                double nl = (l + cf * dr) / (1 + cf), nr = (r + cf * dl) / (1 + cf);
                l = nl; r = nr;
            }

            // 10) توحيد المستوى (بطيء، يتجمد في الصمت)
            float lv = _lev.Next();
            if (lv > 0)
            {
                double ms = (l * l + r * r) * 0.5;
                _levMs = levCoef * _levMs + (1 - levCoef) * ms;
                if ((n & 15) == 0)
                {
                    // كل 16 عينة تكفي (التغيّر بطيء أصلًا: 3 ديسيبل في الثانية)
                    double rmsDb = 10 * Math.Log10(_levMs + 1e-12);
                    if (rmsDb > -50)
                    {
                        double want = Math.Clamp(-20 - rmsDb, -6, 12);
                        _levGainDb += Math.Clamp(want - _levGainDb, -levStep * 16, levStep * 16);
                    }
                    _levLin = Lin(_levGainDb);
                }
                double gg = 1 + (_levLin - 1) * lv;
                l *= gg; r *= gg;
            }

            // 11) مستوى الصوت
            _volCur = volCoef * _volCur + (1 - volCoef) * volTarget;
            if (Math.Abs(_volCur - volTarget) < 1e-6) _volCur = volTarget;
            l *= _volCur; r *= _volCur;

            // 12) المحدد (نظرة مسبقة 1.5 مللي ثانية)
            float li = _lim.Next();
            if (li > 0)
            {
                double pk = Math.Max(Math.Abs(l), Math.Abs(r));
                _limEnv = pk > _limEnv ? pk : limRel * _limEnv + (1 - limRel) * pk;
                double want = _limEnv > Ceiling ? Ceiling / _limEnv : 1;
                _limGain += (want - _limGain) * (want < _limGain ? limAtt : 1 - limRel);
                int rd = (_limPos - _limLen * 2 + _limBuf.Length) % _limBuf.Length;
                double dl = _limBuf[rd], dr = _limBuf[rd + 1];
                _limBuf[_limPos] = (float)l; _limBuf[_limPos + 1] = (float)r;
                _limPos = (_limPos + 2) % _limBuf.Length;
                double ol = dl * _limGain, orr = dr * _limGain;
                // خارج الانتقال: سقف صارم (أمان أخير)
                if (li >= 1) { ol = Math.Clamp(ol, -Ceiling, Ceiling); orr = Math.Clamp(orr, -Ceiling, Ceiling); }
                l = l + (ol - l) * li; r = r + (orr - r) * li;
                double red = -Db(_limGain);
                if (red > maxRed) maxRed = red;
            }

            float fl2 = (float)l, fr2 = (float)r;
            buf[k] = fl2; buf[k + 1] = fr2;
            float a2 = Math.Max(Math.Abs(fl2), Math.Abs(fr2));
            if (a2 > outPeak || float.IsNaN(a2)) outPeak = a2;
        }

        if (!float.IsFinite(outPeak))
        {
            // قيمة غير صالحة (لا تحدث عادة): صمت لهذه الكتلة وبداية نظيفة
            buf.Clear();
            ResetState();
            Resets++;
            outPeak = 0;
        }
        _hp1.Flush(); _hp2.Flush(); foreach (var b in _humF) b.Flush(); foreach (var b in _eq) b.Flush(); _presence.Flush(); _deL.Flush(); _cfL.Flush();
        if (_gateEnv < 1e-20) _gateEnv = 0; if (_compEnv < 1e-20) _compEnv = 0; if (_deEnv < 1e-20) _deEnv = 0; if (_limEnv < 1e-20) _limEnv = 0;
        OutPeak = outPeak;
        Reduction = (float)maxRed;
    }
}
