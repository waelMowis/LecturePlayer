// حلّال الدوائر التناظري لمحاكي أردوينو (تحليل العُقد المعدَّل MNA، مكتوب هنا من الصفر):
//   كل شبكة = عقدة لها جهد، والعقدة 0 = الأرضي. كل قطعة «تختم» موصليات وتيارات في مصفوفة G·v = i
//   (المصادر بمكافئ نورتن: موصلية + مصدر تيار)، والقطع غير الخطية (دايود، ليد، ترانزستور، موسفت)
//   بتتحل بطريقة نيوتن-رافسون، والمكثفات والملفات بنموذج أويلر الخلفي (مكافئ لكل خطوة زمنية).
// الناتج: جهد كل عقدة + تيار كل عنصر، ومنهم بنحسب إضاءة الليد واحتراقه، وقراءات الملتيميتر والأوسيلوسكوب.

const VT = 0.025852;          // الجهد الحراري عند 27°س
const GMIN = 1e-12;           // موصلية صغيرة جدًا من كل عقدة للأرضي (عشان العقد السايبة)
const MAXEXP = 80;
const ZIS = 1e-3, ZNVT = 0.05, ZCRIT = ZNVT * Math.log(ZNVT / (Math.SQRT2 * ZIS));   // انهيار الزينر

/** حل نظام خطي كثيف بالحذف مع اختيار المحور (المصفوفة بتتغير) ← true لو اتحل */
function solveDense(A, b, n) {
  for (let k = 0; k < n; k++) {
    let p = k, mx = Math.abs(A[k * n + k]);
    for (let i = k + 1; i < n; i++) { const v = Math.abs(A[i * n + k]); if (v > mx) { mx = v; p = i; } }
    if (mx < 1e-18) return false;
    if (p !== k) {
      for (let j = k; j < n; j++) { const t = A[k * n + j]; A[k * n + j] = A[p * n + j]; A[p * n + j] = t; }
      const t = b[k]; b[k] = b[p]; b[p] = t;
    }
    const piv = A[k * n + k];
    for (let i = k + 1; i < n; i++) {
      const f = A[i * n + k] / piv; if (f === 0) continue;
      A[i * n + k] = 0;
      for (let j = k + 1; j < n; j++) A[i * n + j] -= f * A[k * n + j];
      b[i] -= f * b[k];
    }
  }
  for (let i = n - 1; i >= 0; i--) {
    let s = b[i];
    for (let j = i + 1; j < n; j++) s -= A[i * n + j] * b[j];
    b[i] = s / A[i * n + i];
  }
  return true;
}

/** تحديد التغيير في جهد الوصلة (زي pnjlim في SPICE) عشان نيوتن مايطيرش مع الدالة الأسية */
function pnjlim(vnew, vold, vt, vcrit) {
  if (vnew > vcrit && Math.abs(vnew - vold) > 2 * vt) {
    if (vold > 0) { const arg = 1 + (vnew - vold) / vt; vnew = arg > 0 ? vold + vt * Math.log(arg) : vcrit; }
    else vnew = vt * Math.log(vnew / vt);
  }
  return vnew;
}
const expl = x => x > MAXEXP ? Math.exp(MAXEXP) * (1 + x - MAXEXP) : Math.exp(x);

// موديلات الدايودات (Is و n محسوبين بحيث جهد التشغيل عند 20 مللي أمبير يطابق القيمة المعروفة)
function diodeModel(vf20, n = 2, rs = 0) { const nvt = n * VT; return { is: 0.02 / (Math.exp(vf20 / nvt) - 1), n, nvt, rs }; }
export const DIODES = {
  "1n4148": diodeModel(0.75, 1.9),
  "1n4007": diodeModel(0.8, 1.9),
  zener: diodeModel(0.75, 1.9),
  "led-red": diodeModel(1.9, 2.2), "led-orange": diodeModel(2.0, 2.2), "led-yellow": diodeModel(2.05, 2.2),
  "led-green": diodeModel(2.2, 2.4), "led-blue": diodeModel(3.0, 2.8), "led-white": diodeModel(3.05, 2.8),
  "led-purple": diodeModel(3.0, 2.8), "led-ir": diodeModel(1.3, 1.9),
  junction: diodeModel(0.65, 1),
};

/**
 * الحلّال: nodes = عدد العقد (0 = أرضي)، elems = عناصر مكتوبة كأرقام عقد.
 * أنواع العناصر (t):
 *   R {a,b,r} — V {a,b,v,r} مصدر جهد (a موجب) بمقاومة داخلية — I {a,b,i} تيار من a لـ b جوه المصدر
 *   C {a,b,c} — L {a,b,l} — D {a,c,m,vz?} — Q {c,b,e,pnp,bf} ترانزستور — M {d,g,s,p,k,vt} موسفت
 *   SW {a,b,on,ron} — OA {p,n,o,vp,vn,a} مكبر عمليات (بين جهدَي تغذية نودات) — G {a,b,g} موصلية
 */
export class Mna {
  constructor(nodes, elems) {
    this.n = nodes; this.elems = elems;
    this.N = nodes - 1;
    this.v = new Float64Array(nodes);
    this.A = new Float64Array(this.N * this.N);
    this.b = new Float64Array(this.N);
    this.dt = 0; this.ok = true;
    this.linear = !elems.some(e => e.t === "D" || e.t === "Q" || e.t === "M" || e.t === "OA");
    this.dynamic = elems.some(e => e.t === "C" || e.t === "L");
    for (const e of elems) this.init(e);
  }
  init(e) {
    e.i = 0;
    if (e.t === "C") e.vprev = 0;
    if (e.t === "L") e.iprev = 0;
    if (e.t === "D") { e.vd = 0; e.mod = DIODES[e.m] || DIODES["1n4007"]; e.vcrit = e.mod.nvt * Math.log(e.mod.nvt / (Math.SQRT2 * e.mod.is)); }
    if (e.t === "Q") { e.is = e.is ?? 1e-14; e.bf = e.bf ?? 150; e.br = e.br ?? 3; e.vbe = 0; e.vbc = 0; e.vcrit = VT * Math.log(VT / (Math.SQRT2 * e.is)); }
    if (e.t === "M") { e.kp = e.kp ?? 1.5; e.vt = e.vt ?? 2.2; e.lam = e.lam ?? 0.01; }
    if (e.t === "OA") e.sat = 0;
  }
  /** عنصر بقيمة متغيرة (مصدر، مفتاح، مقاومة حساس) — التغيير بيتطبّق في الحل اللي بعده */
  // ------------------------------------------------------------------ الختم
  _stamp(first) {
    const N = this.N, A = this.A, b = this.b, v = this.v, dt = this.dt;
    A.fill(0); b.fill(0);
    const g2 = (a, c, g) => {   // موصلية بين عقدتين
      if (a) A[(a - 1) * N + a - 1] += g;
      if (c) A[(c - 1) * N + c - 1] += g;
      if (a && c) { A[(a - 1) * N + c - 1] -= g; A[(c - 1) * N + a - 1] -= g; }
    };
    const inj = (a, i) => { if (a) b[a - 1] += i; };   // تيار داخل للعقدة
    const gm = (o, p, n2, g) => {   // تيار داخل للعقدة o = g·(v[p] − v[n2]) ← يُطرح من صف o
      if (!o) return;
      if (p) A[(o - 1) * N + p - 1] -= g;
      if (n2) A[(o - 1) * N + n2 - 1] += g;
    };
    let conv = true;
    for (const e of this.elems) {
      switch (e.t) {
        case "R": g2(e.a, e.b, 1 / Math.max(1e-4, e.r)); break;
        case "G": g2(e.a, e.b, e.g); break;
        case "SW": g2(e.a, e.b, e.on ? 1 / (e.ron || 0.01) : 1e-10); break;
        case "V": { const g = 1 / Math.max(1e-3, e.r ?? 0.01); g2(e.a, e.b, g); inj(e.a, e.v * g); inj(e.b, -e.v * g); break; }
        case "I": inj(e.a, -e.i0); inj(e.b, e.i0); break;
        case "C": {
          if (!dt) { g2(e.a, e.b, 1e-10); break; }
          const g = e.c / dt; g2(e.a, e.b, g); inj(e.a, g * e.vprev); inj(e.b, -g * e.vprev); break;
        }
        case "L": {
          if (!dt) { g2(e.a, e.b, 1e3); break; }   // في الحالة المستقرة الملف = سلك
          const g = dt / e.l; g2(e.a, e.b, g); inj(e.a, -e.iprev); inj(e.b, e.iprev); break;
        }
        case "D": {
          const m = e.mod;
          let vd = v[e.a] - v[e.c], vl;
          if (e.vz && vd < -e.vz / 2) {   // زينر في منطقة الانهيار: التحديد على الوصلة العكسية
            const vr = -vd - e.vz, vrl = first ? Math.min(vr, ZCRIT) : pnjlim(vr, -e.vd - e.vz, ZNVT, ZCRIT);
            vl = -(vrl + e.vz);
          } else vl = first ? Math.min(vd, e.vcrit) : pnjlim(vd, e.vd, m.nvt, e.vcrit);
          if (Math.abs(vl - vd) > 1e-9) conv = false;
          if (Math.abs(vl - e.vd) > 1e-6 + 1e-3 * Math.abs(vl)) conv = false;
          vd = vl; e.vd = vd;
          const ex = expl(vd / m.nvt);
          let id = m.is * (ex - 1), gd = m.is * ex / m.nvt;
          if (e.vz) {   // زينر: تيار عكسي يبدأ عند vz (1 مللي أمبير عند vz بالظبط)
            const er = expl((-vd - e.vz) / ZNVT);
            id -= ZIS * er; gd += ZIS * er / ZNVT;
          }
          gd += GMIN;
          g2(e.a, e.c, gd);
          const ieq = id - gd * vd;
          inj(e.a, -ieq); inj(e.c, ieq);
          break;
        }
        case "Q": {
          const s = e.pnp ? -1 : 1;
          let vbe = s * (v[e.b] - v[e.e]), vbc = s * (v[e.b] - v[e.c]);
          const lbe = first ? Math.min(vbe, e.vcrit) : pnjlim(vbe, e.vbe, VT, e.vcrit);
          const lbc = first ? Math.min(vbc, e.vcrit) : pnjlim(vbc, e.vbc, VT, e.vcrit);
          if (Math.abs(lbe - e.vbe) > 1e-6 || Math.abs(lbc - e.vbc) > 1e-6) conv = false;
          vbe = lbe; vbc = lbc; e.vbe = vbe; e.vbc = vbc;
          const ebe = expl(vbe / VT), ebc = expl(vbc / VT), is = e.is;
          // إيبرز-مول (نموذج النقل)
          const icc = is * (ebe - ebc), ibe = is / e.bf * (ebe - 1), ibc = is / e.br * (ebc - 1);
          const ic = icc - ibc, ib = ibe + ibc;
          const gpe = is / e.bf * ebe / VT + GMIN, gpc = is / e.br * ebc / VT + GMIN, gmf = is * ebe / VT, gmr = is * ebc / VT;
          // ic(vbe,vbc): ∂ic/∂vbe = gmf ، ∂ic/∂vbc = −gmr − gpc
          // ib(vbe,vbc): ∂ib/∂vbe = gpe ، ∂ib/∂vbc = gpc
          const dic_be = gmf, dic_bc = -gmr - gpc, dib_be = gpe, dib_bc = gpc;
          const icq = ic - dic_be * vbe - dic_bc * vbc, ibq = ib - dib_be * vbe - dib_bc * vbc;
          // تيارات داخلة للطرف: c ← −s·ic ، b ← −s·ib ، e ← s·(ic+ib)  (موجب = خارج من العقدة للترانزستور)
          // نكتب الصفوف: f_c = s·ic ، f_b = s·ib ، f_e = −s·(ic+ib) (تيار خارج من العقدة)
          // vbe = s(vb−ve) ، vbc = s(vb−vc) ← المشتقات بالنسبة للجهود (s² = 1)
          const stampRow = (o, dbe, dbc, cst) => {
            if (!o) return;
            const r = (o - 1) * N;
            // f = s·(dbe·vbe + dbc·vbc + cst) = dbe(vb−ve) + dbc(vb−vc) + s·cst
            if (e.b) A[r + e.b - 1] += dbe + dbc;
            if (e.e) A[r + e.e - 1] -= dbe;
            if (e.c) A[r + e.c - 1] -= dbc;
            b[o - 1] -= s * cst;
          };
          stampRow(e.c, dic_be, dic_bc, icq);
          stampRow(e.b, dib_be, dib_bc, ibq);
          stampRow(e.e, -(dic_be + dib_be), -(dic_bc + dib_bc), -(icq + ibq));
          break;
        }
        case "M": {
          // موسفت (المستوى 1) + دايود الجسم بين المصرف والمصدر
          const s = e.p ? -1 : 1;
          let d = e.d, so = e.s;
          let vds = s * (v[d] - v[so]);
          if (vds < 0) { const t = d; d = so; so = t; vds = -vds; }
          const vgs = s * (v[e.g] - v[so]), vov = vgs - e.vt;
          let id = 0, gmv = 0, gds = 1e-9;
          if (vov > 0) {
            if (vds < vov) { id = e.kp * (vov * vds - vds * vds / 2) * (1 + e.lam * vds); gmv = e.kp * vds * (1 + e.lam * vds); gds += e.kp * (vov - vds) * (1 + e.lam * vds) + e.kp * (vov * vds - vds * vds / 2) * e.lam; }
            else { id = e.kp / 2 * vov * vov * (1 + e.lam * vds); gmv = e.kp * vov * (1 + e.lam * vds); gds += e.kp / 2 * vov * vov * e.lam; }
          }
          if (Math.abs(vgs - (e.lvgs ?? 0)) > 1e-5 || Math.abs(vds - (e.lvds ?? 0)) > 1e-5) conv = false;
          e.lvgs = vgs; e.lvds = vds;
          // f_d = s·id (خارج من d) ، f_s = −s·id ؛ id(vgs,vds) خطي حوالين النقطة
          const ieq = id - gmv * vgs - gds * vds;
          const row = (o, sign) => {
            if (!o) return;
            const r = (o - 1) * N;
            // sign·(gmv(vg−vs) + gds(vd−vs)) + sign·s·ieq ؛ s² = 1 ألغت الإشارة في الجهود
            if (e.g) A[r + e.g - 1] += sign * gmv;
            if (so) A[r + so - 1] -= sign * (gmv + gds);
            if (d) A[r + d - 1] += sign * gds;
            b[o - 1] -= sign * s * ieq;
          };
          row(d, 1); row(so, -1);
          break;
        }
        case "OA": {
          // مكبر عمليات: Vout = A·(v+ − v−) محصور بين التغذية (−1.5 فولت من كل ناحية)، ومقاومة خرج 75 أوم
          const hi = v[e.vp] - (e.drop ?? 1.5), lo = v[e.vn] + (e.drop ?? 1.5), go = 1 / 75, a = e.a ?? 1e5;
          const vd = a * (v[e.p] - v[e.n]);
          let sat = e.sat;
          if (sat === 0) { if (v[e.o] > hi + 1e-6) sat = 1; else if (v[e.o] < lo - 1e-6) sat = -1; }
          else if (sat === 1 && vd < hi) sat = 0;
          else if (sat === -1 && vd > lo) sat = 0;
          if (sat !== e.sat) conv = false;
          e.sat = sat;
          g2(e.o, 0, go);
          if (sat === 1) inj(e.o, go * hi); else if (sat === -1) inj(e.o, go * lo);
          else { gm(e.o, e.p, e.n, go * a); }
          break;
        }
      }
    }
    for (let i = 0; i < N; i++) A[i * N + i] += GMIN;
    return conv;
  }

  /** خطوة (dt = 0 ← نقطة التشغيل الثابتة). true لو اتحل. */
  solve(dt = 0) {
    this.dt = dt;
    const N = this.N; if (N <= 0) { this.ok = true; return true; }
    const vSave = this.v.slice();
    let okAll = false;
    for (let it = 0; it < 120; it++) {
      const conv = this._stamp(it === 0 && !this.warm);
      const x = this.b;
      if (!solveDense(this.A, x, N)) { this.v.set(vSave); this.ok = false; return false; }
      let maxd = 0;
      for (let i = 0; i < N; i++) {
        let nv = x[i];
        if (!isFinite(nv)) { this.v.set(vSave); this.ok = false; return false; }
        const d = Math.abs(nv - this.v[i + 1]);
        if (d > maxd) maxd = d;
        this.v[i + 1] = nv;
      }
      if (this.linear) { okAll = true; break; }
      if (conv && maxd < 1e-6) { okAll = true; break; }
    }
    this.warm = true;
    this.ok = okAll;
    if (!okAll) { this.v.set(vSave); return false; }
    this._currents();
    return true;
  }
  /** بعد خطوة زمنية مقبولة: حالة المكثفات والملفات */
  accept() {
    const v = this.v;
    for (const e of this.elems) {
      if (e.t === "C") e.vprev = v[e.a] - v[e.b];
      else if (e.t === "L") e.iprev = e.i;
    }
  }
  /** تيار كل عنصر (من a لـ b جوه العنصر) */
  _currents() {
    const v = this.v, dt = this.dt;
    for (const e of this.elems) {
      switch (e.t) {
        case "R": e.i = (v[e.a] - v[e.b]) / Math.max(1e-4, e.r); break;
        case "G": e.i = (v[e.a] - v[e.b]) * e.g; break;
        case "SW": e.i = (v[e.a] - v[e.b]) * (e.on ? 1 / (e.ron || 0.01) : 1e-10); break;
        case "V": { const r = Math.max(1e-3, e.r ?? 0.01); e.i = (e.v - (v[e.a] - v[e.b])) / r; break; }   // خارج من الطرف الموجب
        case "I": e.i = e.i0; break;
        case "C": e.i = dt ? e.c / dt * ((v[e.a] - v[e.b]) - e.vprev) : 0; break;
        case "L": e.i = dt ? e.iprev + dt / e.l * (v[e.a] - v[e.b]) : (v[e.a] - v[e.b]) * 1e3; break;
        case "D": { const m = e.mod, vd = v[e.a] - v[e.c]; e.i = m.is * (expl(vd / m.nvt) - 1); if (e.vz) e.i -= ZIS * expl((-vd - e.vz) / ZNVT); break; }
        case "Q": {
          const s = e.pnp ? -1 : 1, vbe = s * (v[e.b] - v[e.e]), vbc = s * (v[e.b] - v[e.c]);
          const ebe = expl(vbe / VT), ebc = expl(vbc / VT);
          e.ic = s * (e.is * (ebe - ebc) - e.is / e.br * (ebc - 1)); e.ib = s * (e.is / e.bf * (ebe - 1) + e.is / e.br * (ebc - 1));
          e.i = e.ic; break;
        }
        case "M": {
          const s = e.p ? -1 : 1; let d = e.d, so = e.s, sign = 1;
          let vds = s * (v[d] - v[so]); if (vds < 0) { const t = d; d = so; so = t; vds = -vds; sign = -1; }
          const vgs = s * (v[e.g] - v[so]), vov = vgs - e.vt;
          let id = 0;
          if (vov > 0) id = vds < vov ? e.kp * (vov * vds - vds * vds / 2) * (1 + e.lam * vds) : e.kp / 2 * vov * vov * (1 + e.lam * vds);
          e.i = sign * s * id; break;
        }
        case "OA": e.i = 0; break;
      }
    }
  }
  /** نسخة من الحالة (لإعادة استخدام الحل المحفوظ لنفس حالة الأطراف) */
  state() { return this.v.slice(); }
}

/** فحص سريع للحلّال (بيتشغّل من اختبارات المطورين) */
export function selfTest() {
  const out = [];
  // مقسّم جهد: 5 فولت ← 1k ← 1k ← أرضي
  let m = new Mna(3, [{ t: "V", a: 1, b: 0, v: 5, r: 0.01 }, { t: "R", a: 1, b: 2, r: 1000 }, { t: "R", a: 2, b: 0, r: 1000 }]);
  m.solve(); out.push(["divider", +m.v[2].toFixed(3)]);
  // ليد أحمر + 220 أوم من 5 فولت
  m = new Mna(3, [{ t: "V", a: 1, b: 0, v: 5, r: 25 }, { t: "R", a: 1, b: 2, r: 220 }, { t: "D", a: 2, c: 0, m: "led-red" }]);
  m.solve(); out.push(["led mA", +(m.elems[2].i * 1000).toFixed(2), "Vf", +m.v[2].toFixed(2)]);
  // ترانزستور NPN مفتاح: القاعدة 1k من 5 فولت، المجمّع 100 أوم من 5 فولت
  m = new Mna(4, [{ t: "V", a: 1, b: 0, v: 5, r: 0.01 }, { t: "R", a: 1, b: 2, r: 1000 }, { t: "R", a: 1, b: 3, r: 100 }, { t: "Q", c: 3, b: 2, e: 0 }]);
  m.solve(); out.push(["npn Vce", +m.v[3].toFixed(3), "Ic mA", +(m.elems[3].ic * 1000).toFixed(1)]);
  // شحن مكثف: RC = 1k × 1mF = 1 ث ← بعد 1 ث ≈ 63٪
  m = new Mna(3, [{ t: "V", a: 1, b: 0, v: 5, r: 0.01 }, { t: "R", a: 1, b: 2, r: 1000 }, { t: "C", a: 2, b: 0, c: 1e-3 }]);
  for (let i = 0; i < 1000; i++) { m.solve(1e-3); m.accept(); }
  out.push(["rc 1s", +m.v[2].toFixed(3)]);
  // موسفت N: البوابة 5 فولت، حمل 10 أوم من 9 فولت
  m = new Mna(4, [{ t: "V", a: 1, b: 0, v: 9, r: 0.01 }, { t: "V", a: 2, b: 0, v: 5, r: 0.01 }, { t: "R", a: 1, b: 3, r: 10 }, { t: "M", d: 3, g: 2, s: 0, kp: 2, vt: 2 }]);
  m.solve(); out.push(["nmos Vds", +m.v[3].toFixed(3)]);
  // مكبر عمليات غير عاكس بكسب 2: الدخل 1 فولت
  m = new Mna(6, [{ t: "V", a: 1, b: 0, v: 9, r: 0.01 }, { t: "V", a: 2, b: 0, v: 1, r: 0.01 }, { t: "OA", p: 2, n: 3, o: 4, vp: 1, vn: 0 }, { t: "R", a: 4, b: 3, r: 10000 }, { t: "R", a: 3, b: 0, r: 10000 }, { t: "R", a: 4, b: 0, r: 10000 }]);
  m.solve(); out.push(["opamp x2", +m.v[4].toFixed(3)]);
  // زينر 5.1 فولت مع 1k من 9 فولت
  m = new Mna(3, [{ t: "V", a: 1, b: 0, v: 9, r: 0.01 }, { t: "R", a: 1, b: 2, r: 1000 }, { t: "D", a: 0, c: 2, m: "zener", vz: 5.1 }]);
  m.solve(); out.push(["zener", +m.v[2].toFixed(2)]);
  return out;
}
