using System.Globalization;
using System.Text.Json;

namespace LecturePlayer.Data.AudioFx;

/// <summary>
/// المؤثرات داخل صفحات المنصات (يوديمي): Web Audio على عنصر الفيديو — المعادل وقطع المنخفض والطنين والضاغط ووضوح الكلام
/// والأحادي والمحدد، والتضخيم حتى 200٪. صوت من موقع آخر بلا إذن (CORS) أو سياق صوت لم يعمل: يبقى الفيديو كما هو.
/// </summary>
public static class WebFx
{
    /// <summary>تعريف الدالة (مرة واحدة في الصفحة) — النتيجة: fx أو plain أو cors أو suspended أو none.</summary>
    public const string Define = """
        window.__masarFx = window.__masarFx || function (v, vol, fx) {
          const plain = (why) => { v.volume = Math.max(0, Math.min(1, vol)); return why; };
          let st = v.__masarFx;
          if (!fx) { if (st) { st.apply(null); st.gain.gain.value = vol; v.volume = 1; return 'plain-graph'; } return plain('plain'); }
          if (!st) {
            const src = v.currentSrc || v.src || '';
            if (src && !src.startsWith('blob:') && !src.startsWith('data:')) {
              try { if (new URL(src, location.href).origin !== location.origin && !v.crossOrigin) return plain('cors'); } catch (e) { return plain('cors'); }
            }
            const AC = window.AudioContext || window.webkitAudioContext;
            if (!AC) return plain('none');
            const ctx = new AC();
            if (ctx.state !== 'running') { try { ctx.close(); } catch (e) {} return plain('suspended'); }
            const src2 = ctx.createMediaElementSource(v);
            const mono = ctx.createGain();
            const bq = (type, f, q) => { const b = ctx.createBiquadFilter(); b.type = type; b.frequency.value = f; b.Q.value = q; return b; };
            const hp1 = bq('highpass', 10, 0.54), hp2 = bq('highpass', 10, 1.31);
            const hum = [0, 1, 2, 3].map(i => bq('peaking', 50 * (i + 1), 12 + 4 * i));
            const eqf = [60, 170, 310, 600, 1000, 3000, 6000, 12000, 14000, 16000];
            const eq = eqf.map(f => bq('peaking', f, 1.4));
            const pre = ctx.createGain();
            const pres = bq('peaking', 3000, 0.9);
            const comp = ctx.createDynamicsCompressor();
            const makeup = ctx.createGain();
            const gain = ctx.createGain();
            const lim = ctx.createDynamicsCompressor();
            lim.threshold.value = -1; lim.knee.value = 0; lim.ratio.value = 20; lim.attack.value = 0.001; lim.release.value = 0.08;
            const chain = [src2, mono, hp1, hp2, ...hum, pre, ...eq, pres, comp, makeup, gain, lim, ctx.destination];
            for (let i = 0; i + 1 < chain.length; i++) chain[i].connect(chain[i + 1]);
            st = v.__masarFx = { ctx, gain, apply: (p) => {
              const on = !!p;
              mono.channelCount = on && p.mono ? 1 : 2; mono.channelCountMode = on && p.mono ? 'explicit' : 'max';
              const hpf = on && p.hp > 0 ? p.hp : 10; hp1.frequency.value = hpf; hp2.frequency.value = hpf;
              hum.forEach((b, i) => { if (on && p.hum > 0) { b.type = 'notch'; b.frequency.value = p.hum * (i + 1); } else { b.type = 'peaking'; b.gain.value = 0; } });
              eq.forEach((b, i) => b.gain.value = on ? (p.eq[i] || 0) : 0);
              pre.gain.value = on ? Math.pow(10, (p.pre || 0) / 20) : 1;
              pres.gain.value = on ? (p.pres || 0) : 0;
              if (on && p.comp) { comp.threshold.value = p.ct; comp.ratio.value = p.cr; comp.attack.value = p.ca / 1000; comp.release.value = p.crl / 1000; comp.knee.value = 6; makeup.gain.value = Math.pow(10, p.mk / 20); }
              else { comp.threshold.value = 0; comp.ratio.value = 1; makeup.gain.value = 1; }
            } };
          }
          if (st.ctx.state !== 'running') { try { st.ctx.resume(); } catch (e) {} }
          st.apply(fx);
          st.gain.gain.value = vol;
          v.volume = 1;
          return 'fx';
        };
        """;

    /// <summary>إعدادات المؤثر بصيغة الصفحة (null = بلا مؤثرات).</summary>
    public static string Json(FxParams? p)
    {
        if (p == null || p.IsNeutral) return "null";
        var s = p.Sanitized();
        return JsonSerializer.Serialize(new
        {
            mono = s.Mono, hp = s.HighPassHz, hum = s.HumHz, eq = FxParams.Fix(s.Eq), pre = s.PreampDb, pres = s.PresenceDb,
            comp = s.Compressor, ct = s.CompThresholdDb, cr = s.CompRatio, ca = s.CompAttackMs, crl = s.CompReleaseMs, mk = s.CompMakeupDb
        });
    }

    /// <summary>سطر يطبّق المستوى (0..2) والمؤثر على الفيديو v.</summary>
    public static string Call(double volume, string fxJson) =>
        Define + "\n__masarFx(v, " + Math.Clamp(volume, 0, 2).ToString("0.###", CultureInfo.InvariantCulture) + ", " + fxJson + ");";
}
