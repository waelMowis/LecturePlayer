// محرك المحاكاة المشتركة لمحاكي أردوينو: بيربط المتحكمات (avr8js) بالحلّال التناظري (MNA) وبالأجهزة الرقمية.
//
// الفكرة:
//   • الشبكات من محرر الدوائر (أسلاك + لوحات توصيل + أطراف فوق بعض). كل قطعة بتدّي عناصر كهربية (model).
//   • العناصر المتصلة ببعض = «مكوّن» بيتحل لوحده بمصفوفة صغيرة. الشبكات اللي مفيهاش غير أطراف رقمية
//     (بيانات شاشة LCD، خط I2C، NeoPixel…) مش بتدخل الحلّال خالص: بتتحل رقميًا في نفس اللحظة.
//   • المتحكمات بتشتغل على شرائح زمنية؛ كل تغيير في طرف بيتسجّل بوقته، وبعد كل شريحة الحلّال بيمشي على الفترات
//     بين التغييرات (فالـ PWM والنبضات بيتحسبوا صح). الدوائر الثابتة بتتخزن حلولها لكل حالة (أسرع بكتير)،
//     والدوائر اللي فيها مكثفات/ملفات/مولّد دوال بتتحل بخطوات زمنية صغيرة.
//   • الأجهزة الرقمية السريعة (حساس المسافة، DHT22، مستقبل IR، NeoPixel، السيرفو، شاشة LCD، الدوائر المنطقية)
//     بتسمع الأطراف وترد في نفس دورة المعالج، فالبرنامج بيقراها بتوقيتها الحقيقي.
import { Mna } from "./ardu-mna.js";
import { PARTS, MCU_PINMAP, arNum } from "./ardu-parts.js";
import { Mcu } from "./ardu-sim.js";
import { NeoDecoder } from "./ardu-devices.js";

const NODE_F = { R: ["a", "b"], G: ["a", "b"], SW: ["a", "b"], V: ["a", "b"], I: ["a", "b"], C: ["a", "b"], L: ["a", "b"], D: ["a", "c"], Q: ["c", "b", "e"], M: ["d", "g", "s"], OA: ["p", "n", "o", "vp", "vn"] };
const DRIVE_R = { H: 25, L: 25, Z: 1e8, P: 35000 };
const SLICE = 1e-3, FINE = 4e-6;
const DUMMY = Object.freeze({ i: 0, aI: 0, aP: 0, pk: 0, v: 0, r: 0, on: false });
const GND_RX = /^(GND|VSS|-|COM|K)(\.\d+)?$/;
const clamp = (v, a, b) => Math.max(a, Math.min(b, v));

class UF {
  constructor(n) { this.p = new Int32Array(n); for (let i = 0; i < n; i++) this.p[i] = i; }
  find(i) { const p = this.p; while (p[i] !== i) { p[i] = p[p[i]]; i = p[i]; } return i; }
  join(a, b) { a = this.find(a); b = this.find(b); if (a !== b) this.p[a] = b; }
}

export class Engine {
  /**
   * circuit: محرر الدوائر (parts: Map، topology() ← { idx, uf })
   * opts: onSerial(part, byte) — onBreak(part) — onWarn(list) — hexOf(part) ← نص hex أو null
   */
  constructor(circuit, opts = {}) {
    this.c = circuit; this.opts = opts;
    this.time = 0; this.frameDt = 1 / 60; this.speed = 1; this.paused = false;
    this.cur = null;            // المتحكم اللي بينفّذ دلوقتي (أثناء الشريحة)
    this.queue = [];            // أحداث مؤجلة لما مفيش متحكم: [t, fn]
    this.warns = new Map(); this.sticky = new Map();
    this.depth = 0;
  }

  // ================================================================ البناء
  build() {
    const c = this.c, topo = c.topology();
    this.parts = [...c.parts.values()];
    // ---- الشبكات: رقم لكل مجموعة أطراف متصلة + عقد داخلية للقطع
    const roots = new Map(); let n = 0;
    const netOfIdx = i => { const r = topo.uf.find(i); let k = roots.get(r); if (k == null) { k = n++; roots.set(r, k); } return k; };
    for (const p of this.parts) {
      p.nets = {};
      for (const q of p.local) { const i = topo.idx.get(p.id + ":" + q.name); if (i != null) p.nets[q.name] = netOfIdx(i); }
    }
    this.netOf = (p, pin) => {
      let k = p.nets[pin];
      if (k == null) { k = p.nets[pin] = this.nNets++; this.grow(); }
      return k;
    };
    this.nNets = n;
    this.netV = new Float64Array(Math.max(16, n * 2)); this.netComp = new Int32Array(this.netV.length).fill(-1);
    this.dig = [];   // لكل شبكة: { mcu:[{m,i,part}], outs:[{p,pin}], ls:[{p,fn}], pull:0, lv }
    for (let i = 0; i < this.netV.length; i++) this.dig.push(null);
    this.mcus = []; this.neoByNet = new Map(); this.chips = [];
    // ---- المتحكمات
    for (const p of this.parts) {
      const def = PARTS[p.type]; if (!def?.mcu) continue;
      const hex = this.opts.hexOf?.(p);
      p.mcu = null;
      const names = MCU_PINMAP[def.mcu] || [];
      p.mcuPins = names.map(nm => nm == null ? -1 : this.netOf(p, nm));
      if (!hex) continue;
      let m; try { m = new Mcu(hex, def.mcu); } catch (e) { this.sticky.set(p.id + ":hex", `${def.name}: ${e.message}`); continue; }
      m.part = p; p.mcu = m; this.mcus.push(m);
      m.onSerial = b => this.opts.onSerial?.(p, b);
      m.drivers.add((pin, drive) => this.mcuDrive(m, pin, drive));
      names.forEach((nm, i) => { if (nm != null) this.D(this.netOf(p, nm)).mcu.push({ m, i, part: p }); });
    }
    // توصيل TX بـ RX بين لوحتين (Serial العادي)
    for (const a of this.mcus) for (const b of this.mcus) if (a !== b && PARTS[a.part.type].serialPins && PARTS[b.part.type].serialPins) {
      const [rxA, txA] = PARTS[a.part.type].serialPins, [rxB] = PARTS[b.part.type].serialPins;
      void rxA;
      if (this.netOf(a.part, txA) === this.netOf(b.part, rxB)) a.txLinks.add(byte => b.serialBytes([byte]));
    }
    // ---- القطع: سحب لأعلى رقمي + الدوائر المنطقية
    for (const p of this.parts) {
      const def = PARTS[p.type]; if (!def) continue;
      for (const pin of def.pullup || []) this.D(this.netOf(p, pin)).pull++;
      p.dout = {};
      if (def.digital) {
        const d = def.digital;
        p.chipPrev = {}; this.chips.push(p);
        for (const pin of d.inputs) this.D(this.netOf(p, pin)).ls.push({ p, chip: true, fn: () => this.evalChip(p) });
        for (const pin of d.outputs) this.D(this.netOf(p, pin)).outs.push({ p, pin });
      }
      for (const pin of def.digitalOut || []) this.D(this.netOf(p, pin)).outs.push({ p, pin });
    }
    this.buildAnalog();
    // ---- الأجهزة: بتسجّل نفسها على الأطراف (بعد ما الشبكات اتعرفت)
    for (const p of this.parts) { const def = PARTS[p.type]; if (def?.attach && !def.nonElectrical) { try { def.attach(p, this); } catch (e) { console.warn(p.type, e); } } }
    this.solveAll(0);
    for (const p of this.chips) this.evalChip(p);
    this.fine = this.needFine();
  }
  grow() {
    if (this.nNets <= this.netV.length) return;
    const v = new Float64Array(this.nNets * 2); v.set(this.netV); this.netV = v;
    const cmp = new Int32Array(v.length).fill(-1); cmp.set(this.netComp); this.netComp = cmp;
    while (this.dig.length < v.length) this.dig.push(null);
  }
  D(net) { return this.dig[net] ||= { mcu: [], outs: [], ls: [], pull: 0, lv: undefined }; }

  /** العناصر الكهربية والمكوّنات (بيتعاد لما قطعة تتحرق) */
  buildAnalog() {
    const els = [];
    for (const p of this.parts) {
      const def = PARTS[p.type]; p.els = {}; p.outEl = {};
      if (!def || def.nonElectrical || def.bb) continue;
      const model = (def.model?.(p) || []).map(e => ({ ...e }));
      // أطراف الخرج الرقمي للأجهزة (setOut): مصدر بمقاومة عالية لحد ما الجهاز يشغّله
      const gnd = Object.keys(p.nets).find(k => GND_RX.test(k)) || p.local.find(q => GND_RX.test(q.name))?.name;
      for (const pin of def.digitalOut || []) if (gnd && !model.some(e => e.t === "V" && e.a === pin)) model.push({ t: "V", a: pin, b: gnd, v: 0, r: 1e8, k: "do:" + pin });
      for (const e of model) {
        e.part = p;
        if (e.t === "V" && typeof e.a === "string") e.pinName = e.a;
        for (const f of NODE_F[e.t]) e[f] = typeof e[f] === "string" && e[f][0] === "#" ? this.netOf(p, p.id + e[f]) : this.netOf(p, e[f]);
        if (e.k) p.els[e.k] = e;
        if (e.mcuPin != null) e.mcuPart = p;
        if (e.t === "V" && e.pinName && (def.digital?.outputs.includes(e.pinName) || def.digitalOut?.includes(e.pinName))) p.outEl[e.pinName] = e;
        e.sI = 0; e.sP = 0; e.pk = 0; e.aI = 0; e.aP = 0; e.pkF = 0;
        els.push(e);
      }
    }
    // ---- تقليم: مصدر طرف متحكم/خرج رقمي على شبكة مفيهاش أي عنصر تاني ← رقمي بس
    // (شبكة كل عناصرها مصادر رقمية = شبكة رقمية: المستوى بيتحدد في نفس اللحظة، والتعارض بيتكشف رقميًا)
    const isDrv = e => e.mcuPin != null || (e.pinName && e.part.outEl[e.pinName] === e);
    const cnt = new Int32Array(this.nNets);
    for (const e of els) { if (isDrv(e)) continue; for (const f of NODE_F[e.t]) cnt[e[f]]++; }
    for (const e of els) e.off = isDrv(e) && cnt[e.a] === 0;
    const live = els.filter(e => !e.off);
    // ---- المكوّنات
    const uf = new UF(this.nNets);
    for (const e of live) { const f = NODE_F[e.t]; for (let k = 1; k < f.length; k++) uf.join(e[f[0]], e[f[k]]); }
    const byRoot = new Map();
    for (const e of live) { const r = uf.find(e[NODE_F[e.t][0]]); (byRoot.get(r) || byRoot.set(r, []).get(r)).push(e); }
    this.netComp.fill(-1);
    this.comps = [];
    for (const list of byRoot.values()) {
      const nets = new Set(); for (const e of list) for (const f of NODE_F[e.t]) nets.add(e[f]);
      // المرجع (العقدة 0): أرضي متحكم لو موجود، وإلا أي طرف سالب
      let ref = null;
      for (const e of list) if (e.mcuPin != null) { ref = e.b; break; }
      if (ref == null) for (const e of list) if (e.t === "V" && e.r <= 2) { ref = e.b; break; }
      if (ref == null) ref = nets.values().next().value;
      const order = [ref, ...[...nets].filter(x => x !== ref)];
      const local = new Map(order.map((g, i) => [g, i]));
      const melts = list.map(e => { const m = { ...e, src: e }; for (const f of NODE_F[e.t]) m[f] = local.get(e[f]); return m; });
      const ci = this.comps.length;
      for (const g of order) this.netComp[g] = ci;
      const parts = [...new Set(list.map(e => e.part))];
      const dyn = list.some(e => e.t === "C" || e.t === "L") || parts.some(p => PARTS[p.type].dynamic);
      const comp = { i: ci, nets: order, idx: local, els: list, mna: new Mna(order.length, melts), dyn, parts, ev: [], cache: new Map(), sumV: new Float64Array(order.length), T: 0, maxDt: 1e-4, scopes: [] };
      comp.mna.elems.forEach(m => { m.src.m = m; });
      // أكبر خطوة: من ثوابت الزمن (RC و L/R) ومن القطع (مولّد الدوال)
      if (dyn) {
        let md = 1e-3;
        const rAt = nd => { let r = Infinity; for (const e of list) if ((e.t === "R" || (e.t === "V" && e.r < 1e6)) && (e.a === nd || e.b === nd)) r = Math.min(r, e.r); return r; };
        for (const e of list) {
          // المقاومة اللي بتشحن المكثف: الأكبر بين جانبيه (الجانب التاني غالبًا الأرضي أو مصدر)
          const r = Math.max(rAt(e.a) === Infinity ? 0 : rAt(e.a), rAt(e.b) === Infinity ? 0 : rAt(e.b)) || 1000;
          if (e.t === "C") md = Math.min(md, r * e.c / 20);
          if (e.t === "L") md = Math.min(md, e.l / Math.max(1, r) / 20);
        }
        for (const p of parts) { const f = PARTS[p.type].maxDt; if (f) md = Math.min(md, f(p)); }
        comp.maxDt = clamp(md, 1e-6, 5e-4);
      }
      comp.tickers = parts.filter(p => PARTS[p.type].tick);
      comp.posters = parts.filter(p => PARTS[p.type].post);
      this.comps.push(comp);
    }
    for (const comp of this.comps) for (const p of comp.parts) if (PARTS[p.type].scope) comp.scopes.push(p);
    // الحالة الحالية لمصادر المتحكمات والمخارج الرقمية
    for (const e of live) {
      if (e.mcuPin != null) { const m = e.mcuPart.mcu; this.applyDrive(e, m ? m.drive(e.mcuPin) : "Z", e.mcuPart); }
      else if (e.pinName && e.part.outEl[e.pinName] === e) this.applyOut(e, e.part.dout[e.pinName]);
    }
    this.needRebuild = false;
  }

  needFine() {
    // توصيل رقمي مباشر بين متحكمين (SoftwareSerial مثلًا) ← شرائح زمنية صغيرة
    if (this.mcus.length < 2) return false;
    for (const d of this.dig) if (d && new Set(d.mcu.filter(x => x.m).map(x => x.m)).size > 1) return true;
    return false;
  }

  // ================================================================ المصادر
  mcuVcc(p) { const f = PARTS[p.type].vcc; return f ? f(p, this) : 5; }
  applyDrive(e, drive, p) {
    const vcc = this.mcuVcc(p);
    const m = e.m; const v = drive === "H" || drive === "P" ? vcc : 0, r = DRIVE_R[drive] ?? 1e8;
    e.v = v; e.r = r; if (m) { m.v = v; m.r = r; }
  }
  applyOut(e, lv, p) {
    const def = PARTS[e.part.type], d = def.digital;
    let vh = 5;
    if (d?.outV) vh = d.outV(e.part, this); else if (d) vh = Math.max(0, this.vd(e.part, d.vcc, d.gnd)); else if (def.vccPin) vh = Math.max(0, this.vd(e.part, def.vccPin, "GND"));
    const v = lv ? vh : 0, r = lv == null ? 1e8 : (d?.outR ?? 50);
    e.v = v; e.r = r; if (e.m) { e.m.v = v; e.m.r = r; }
    void p;
  }
  /** تغيّر قيادة طرف متحكم (من avr8js أثناء التنفيذ) */
  mcuDrive(m, pin, drive) {
    const p = m.part, net = p.mcuPins[pin]; if (net == null || net < 0) return;
    const e = p.els?.["p" + pin];
    if (e && !e.off) { this.event(e, () => this.applyDrive(e, drive, p)); this.preview(e, drive); }
    this.propagate(net, p);
  }
  /**
   * معاينة فورية لدائرة ثابتة فيها مداخل رقمية (أزرار، لوحة مفاتيح، مقاومات سحب…): الحل بالحالة الجديدة دلوقتي
   * (من الذاكرة غالبًا) عشان البرنامج يقرا المستوى الصح في نفس اللحظة — من غير ما نغيّر اللي الإعادة بعد الشريحة هتمشي عليه.
   */
  preview(e, drive) {
    const ci = this.netComp[e.a]; if (ci < 0) return;
    const comp = this.comps[ci]; if (comp.dyn) return;
    if (comp.readers == null) {
      let n = 0, ls = 0;
      for (const g of comp.nets) { const d = this.dig[g]; if (d) { n += d.mcu.length; ls += d.ls.length; } }
      comp.readers = n >= 2 || ls > 0;
    }
    if (!comp.readers) return;
    (comp.pend ||= new Map()).set(e, drive);
    const saved = [];
    for (const [el, dr] of comp.pend) { saved.push([el, el.v, el.r]); this.applyDrive(el, dr, el.mcuPart); }
    const mna = comp.mna, key = this.key(comp);
    let hit = comp.cache.get(key);
    if (!hit) {
      const v0 = mna.v.slice(), i0 = Float64Array.from(mna.elems, m => m.i);
      mna.solve(0);
      hit = { v: mna.v.slice(), i: Float64Array.from(mna.elems, m => m.i) };
      if (comp.cache.size > 400) comp.cache.clear();
      comp.cache.set(key, hit);
      mna.v.set(v0); mna.elems.forEach((m, i) => { m.i = i0[i]; });
    }
    for (const [el, ov, or] of saved) { el.v = ov; el.r = or; if (el.m) { el.m.v = ov; el.m.r = or; } }
    comp.pv = hit.v;
    for (let i = 0; i < comp.nets.length; i++) {
      const g = comp.nets[i], d = this.dig[g];
      if (d && (d.mcu.length || d.ls.length)) this.propagate(g, null);
    }
  }
  /** حدث للحلّال: يتطبّق بترتيبه الزمني بعد الشريحة */
  event(e, fn) {
    const ci = this.netComp[e.a]; if (ci < 0) { fn(); return; }
    this.comps[ci].ev.push([this.now(), fn]);
  }
  now() { if (this.tNow != null) return this.tNow; const m = this.cur; return m ? m.cpu.cycles / m.freq : this.time; }
  /** زمن المحاكاة بالثواني (للقطع) */
  get t() { return this.now(); }

  // ================================================================ المستوى الرقمي للشبكات
  netLevel(net) {
    const d = this.dig[net];
    let lv = null;
    if (d) {
      for (const x of d.mcu) { const dr = x.m?.drive(x.i); if (dr === "H") return 1; if (dr === "L") lv = 0; }
      if (lv != null) return lv;
      for (const o of d.outs) { const v = o.p.dout[o.pin]; if (v != null) return v ? 1 : 0; }
      if (d.pull) return 1;
    }
    const ci = this.netComp[net];
    if (ci >= 0) { const c = this.comps[ci]; return (c.pv ? c.pv[c.idx.get(net)] : this.netV[net]) > 2.5 ? 1 : 0; }
    if (d) for (const x of d.mcu) if (x.m?.drive(x.i) === "P") return 1;
    return null;
  }
  /** الشبكة اتغيّر مصدرها ← المستوى الجديد للمتحكمات والأجهزة والدوائر المنطقية */
  propagate(net, src) {
    const d = this.dig[net]; if (!d) return;
    const lv = this.netLevel(net);
    if (lv === d.lv) return;
    d.lv = lv;
    if (this.depth > 30) return;
    this.depth++;
    try {
      for (const x of d.mcu) {
        if (!x.m) continue;
        const dr = x.m.drive(x.i);
        if (dr !== "H" && dr !== "L") x.m.setDigital(x.i, lv);
        if (!x.m.board.analog[x.i] == null) continue;
        if (x.m.board.analog[x.i] != null && this.netComp[net] < 0) x.m.setAnalogPin(x.i, lv ? this.mcuVcc(x.part) : 0);
      }
      const t = this.now();
      for (const l of d.ls) l.fn(lv ?? 0, t, src);
    } finally { this.depth--; }
  }

  // ================================================================ واجهة القطع (E)
  vd(p, a, b) {
    const na = p.nets?.[a], nb = p.nets?.[b];
    if (na == null || nb == null) return 0;
    const ca = this.netComp[na], cb = this.netComp[nb];
    const va = ca >= 0 ? this.netV[na] : (this.netLevel(na) ?? 0) * 5, vb = cb >= 0 ? this.netV[nb] : (this.netLevel(nb) ?? 0) * 5;
    if (ca >= 0 && cb >= 0 && ca !== cb) return 0;
    if ((ca < 0 && this.netLevel(na) == null) || (cb < 0 && this.netLevel(nb) == null)) return 0;
    return va - vb;
  }
  vdAvg(p, a, b) {
    const na = p.nets?.[a], nb = p.nets?.[b]; if (na == null || nb == null) return 0;
    const ca = this.netComp[na], cb = this.netComp[nb];
    if (ca < 0 || ca !== cb) return this.vd(p, a, b);
    const comp = this.comps[ca], ia = comp.nets.indexOf(na), ib = comp.nets.indexOf(nb);
    return comp.avgV ? comp.avgV[ia] - comp.avgV[ib] : this.vd(p, a, b);
  }
  el(p, k) { return p.els?.[k] || DUMMY; }
  avgI(e) { return e?.aI ?? 0; }
  peakI(e) { return e?.pkF ?? 0; }
  avgP(e) { return e?.aP ?? 0; }
  get v() { return this.netV; }
  num(p) { return arNum(String(p.id).replace(/\D/g, "") || "1"); }
  warn(p, msg) { this.warns.set(p.id + ":" + msg, { id: p.id, msg }); }
  burn(p, msg) {
    if (p.st.burned) return;
    p.st.burned = true; p.st.burnMsg = msg;
    this.needRebuild = true;
  }
  switched() { }
  on(p, pin, fn) { this.D(this.netOf(p, pin)).ls.push({ p, fn }); }
  level(p, pin) { return this.netLevel(this.netOf(p, pin)) ?? 0; }
  setOut(p, pin, lv) {
    const v = lv == null ? null : lv ? 1 : 0;
    if (p.dout[pin] === v) return;
    p.dout[pin] = v;
    const e = p.outEl?.[pin];
    if (e && !e.off) this.event(e, () => this.applyOut(e, v));
    this.propagate(this.netOf(p, pin), p);
  }
  after(p, sec, fn) {
    const m = this.cur || this.mcus.find(x => x.running !== false && !x.held);
    if (m) {
      const cur = this.cur;
      m.cpu.addClockEvent(() => { const prev = this.cur; this.cur = m; try { fn(); } finally { this.cur = prev; } }, Math.max(1, Math.round(sec * m.freq)));
      void cur;
    } else {
      const t = this.now() + sec;
      let i = this.queue.length; while (i > 0 && this.queue[i - 1][0] > t) i--;
      this.queue.splice(i, 0, [t, fn]);
    }
  }
  i2c(p, sda, scl, addr, dev) {
    const ns = this.netOf(p, sda), nc = this.netOf(p, scl);
    for (const m of this.mcus) {
      const pins = PARTS[m.part.type].i2c; if (!pins || !m.i2c) continue;
      if (this.netOf(m.part, pins[0]) === ns && this.netOf(m.part, pins[1]) === nc) m.i2c.attach(addr, dev);
    }
  }
  neo(p, din, dout, count, cb) {
    const dec = new NeoDecoder(1e9);
    const handler = px => {
      cb(px.slice(0, count));
      if (dout && px.length > count) this.neoByNet.get(this.netOf(p, dout))?.(px.slice(count));
    };
    dec.onLatch = handler;
    const n = this.netOf(p, din);
    this.neoByNet.set(n, handler);
    (this.neoDecs ||= []).push(dec);
    this.on(p, din, (lv, t) => dec.edge(lv, Math.round(t * 1e9)));
  }
  /** بيانات شاشة الأوسيلوسكوب: آخر 10 مربعات زمنية، مع تثبيت على الحافة الصاعدة لو الإشارة متكررة */
  scopeTrace(p) {
    const h = p.st.trace; if (!h || !h.length) return null;
    const tdiv = +p.props.tdiv || 1e-3, win = tdiv * 10, tEnd = h[h.length - 1][0] > this.time ? h[h.length - 1][0] : this.time;
    let vmin = Infinity, vmax = -Infinity;
    for (const [t, v] of h) if (t >= tEnd - win * 2) { vmin = Math.min(vmin, v); vmax = Math.max(vmax, v); }
    if (!isFinite(vmin)) { vmin = vmax = h[h.length - 1][1]; }
    // التثبيت: آخر عبور صاعد لمنتصف الإشارة يسمح بعرض نافذة كاملة بعده
    let t0 = tEnd - win;
    const mid = (vmin + vmax) / 2;
    if (vmax - vmin > 0.05) {
      for (let i = h.length - 1; i > 0; i--) {
        const [ta, va] = h[i - 1], [tb, vb] = h[i];
        if (tb + win > tEnd) continue;
        if (tb < tEnd - win * 2) break;
        if (va < mid && vb >= mid) { t0 = tb; break; }
      }
    }
    const pts = [], N = 240;
    let j = 0;
    while (j < h.length - 1 && h[j + 1][0] <= t0) j++;
    for (let k = 0; k <= N; k++) {
      const t = t0 + win * k / N;
      while (j < h.length - 1 && h[j + 1][0] <= t) j++;
      pts.push([k / N, h[j][1]]);
      if (k < N) { const t2 = t0 + win * (k + 1) / N; let jj = j; while (jj < h.length - 1 && h[jj + 1][0] < t2) { jj++; pts.push([(h[jj][0] - t0) / win, h[jj - 1][1]], [(h[jj][0] - t0) / win, h[jj][1]]); } j = jj; }
    }
    const amp = Math.max(Math.abs(vmin), Math.abs(vmax));
    const steps = [0.01, 0.02, 0.05, 0.1, 0.2, 0.5, 1, 2, 5, 10, 20];
    const vdiv = steps.find(s => s * 4 >= amp * 1.05) || 20;
    const tdivTxt = tdiv >= 1 ? tdiv + " s" : tdiv >= 1e-3 ? +(tdiv * 1e3).toFixed(1) + " ms" : +(tdiv * 1e6).toFixed(0) + " µs";
    return { pts, vdiv, tdivTxt, vpp: isFinite(vmax - vmin) ? vmax - vmin : 0 };
  }

  // ================================================================ الدوائر المنطقية
  evalChip(p) {
    const d = PARTS[p.type].digital;
    const lv = {};
    for (const pin of d.inputs) lv[pin] = this.netLevel(this.netOf(p, pin)) ? 1 : 0;
    const powered = this.vd(p, d.vcc, d.gnd) > 2;
    let out;
    if (!powered) { out = {}; for (const pin of d.outputs) out[pin] = null; }
    else { out = d.eval(p, lv, p.chipPrev); p.chipPrev = lv; }
    for (const pin of d.outputs) {
      const v = out[pin] == null ? null : out[pin] ? 1 : 0;
      if (p.dout[pin] !== v) this.setOut(p, pin, v);
    }
    p.chipPowered = powered;
  }

  // ================================================================ الحلّال على الفترات
  solveAll(dur) { for (const comp of this.comps) { comp.ev.length = 0; this.segment(comp, this.time, dur, true); } }
  key(comp) {
    let s = "";
    for (const m of comp.mna.elems) {
      switch (m.t) {
        case "V": s += m.v.toFixed(4) + "/" + m.r + ","; break;
        case "SW": s += m.on ? "1" : "0"; break;
        case "R": s += m.r + ","; break;
        case "I": s += m.i0 + ","; break;
      }
    }
    return s;
  }
  /** حل فترة ثابتة الحالة (أو خطوات زمنية للدوائر الديناميكية) + تجميع المتوسطات */
  segment(comp, t0, dur, force) {
    const mna = comp.mna;
    if (comp.dyn) {
      if (dur <= 0) return;
      const n = Math.min(4000, Math.ceil(dur / comp.maxDt - 1e-9)), h = dur / n;
      for (let k = 0; k < n; k++) {
        this.tNow = t0 + k * h;
        for (const p of comp.tickers) if (PARTS[p.type].dynamic || PARTS[p.type].tick) this.tick(p);
        mna.solve(h); mna.accept();
        this.publish(comp); this.acc(comp, h, t0 + (k + 1) * h);
        for (const p of comp.posters) PARTS[p.type].post(p, this, h);
      }
      this.tNow = null;
      return;
    }
    if (dur <= 0 && !force) return;
    const key = this.key(comp);
    const hit = comp.cache.get(key);
    if (hit) { mna.v.set(hit.v); for (let i = 0; i < mna.elems.length; i++) mna.elems[i].i = hit.i[i]; }
    else {
      mna.solve(0);
      if (comp.cache.size > 400) comp.cache.clear();
      comp.cache.set(key, { v: mna.v.slice(), i: Float64Array.from(mna.elems, m => m.i) });
    }
    this.publish(comp);
    if (dur > 0) { this.acc(comp, dur, t0 + dur, t0); for (const p of comp.posters) PARTS[p.type].post(p, this, dur); }
  }
  tick(p) { try { PARTS[p.type].tick(p, this); } catch (e) { console.warn(p.type, e); } for (const k in p.els) { const e = p.els[k]; if (e.m) { e.m.r = e.r; e.m.v = e.v; e.m.on = e.on; e.m.i0 = e.i0; } } }
  publish(comp) {
    const v = comp.mna.v;
    for (let i = 0; i < comp.nets.length; i++) this.netV[comp.nets[i]] = v[i];
    for (const e of comp.els) e.i = e.m.i;
  }
  acc(comp, dt, tEnd, tStart) {
    const v = comp.mna.v;
    for (let i = 0; i < v.length; i++) comp.sumV[i] += v[i] * dt;
    comp.T += dt;
    for (const e of comp.els) {
      const i = e.m.i, f = NODE_F[e.t];
      e.sI += i * dt;
      const a = Math.abs(i); if (a > e.pk) e.pk = a;
      e.sP += Math.abs((v[e.m[f[0]]] - v[e.m[f[1]]]) * i) * dt;
    }
    for (const p of comp.scopes) {
      const tr = p.st.trace ||= [];
      const vv = this.netV[p.nets["+"]] - this.netV[p.nets["-"]];
      if (tStart != null && (!tr.length || tr[tr.length - 1][1] !== vv)) tr.push([tStart, vv]);
      else tr.push([tEnd, vv]);
      const keep = (+p.props.tdiv || 1e-3) * 30;
      if (tr.length > 6000 || tr[0][0] < tEnd - keep) { let k = 0; while (k < tr.length - 2 && (tr[k][0] < tEnd - keep || tr.length - k > 6000)) k++; tr.splice(0, k); }
    }
  }
  /** بعد الشريحة: الأحداث بترتيبها ← فترات ← حل */
  replay(comp, t0, t1) {
    const ev = comp.ev;
    comp.pv = null; comp.pend = null;
    if (!ev.length) { this.segment(comp, t0, t1 - t0); this.after2(comp); return; }
    if (ev.length > 1) ev.sort((a, b) => a[0] - b[0]);
    let tc = t0, solves = 0;
    for (let k = 0; k < ev.length; k++) {
      const [te, fn] = ev[k];
      const t = clamp(te, tc, t1);
      if (t > tc) {
        // كتير جدًا من الحالات المختلفة في شريحة واحدة: نكمّل بآخر حل
        if (comp.dyn || solves < 400) { this.segment(comp, tc, t - tc); solves++; }
        else this.acc(comp, t - tc, t, tc);
        this.after2(comp);
      }
      fn(); tc = t;
    }
    ev.length = 0;
    this.segment(comp, tc, t1 - tc, true); this.after2(comp);
  }
  /** بعد كل حل: أطراف المتحكمات الداخلة والأجهزة الرقمية على الشبكات التناظرية */
  after2(comp) {
    for (const g of comp.nets) {
      const d = this.dig[g]; if (!d || (!d.mcu.length && !d.ls.length)) continue;
      this.propagate(g, null);
    }
  }
  /** الجهود التناظرية لمداخل ADC */
  feedAdc() {
    for (const m of this.mcus) {
      const p = m.part, an = m.board.analog;
      const gnd = this.netOf(p, PARTS[p.type].mcu === "attiny85" ? "4" : "GND.1");
      for (const k in an) {
        const net = p.mcuPins[k]; if (net == null || net < 0) continue;
        const v = this.netComp[net] >= 0 ? this.netV[net] - (this.netComp[gnd] === this.netComp[net] ? this.netV[gnd] : 0) : (this.netLevel(net) ?? 0) * 5;
        m.setAnalogPin(+k, v);
      }
      if (m.board.extraAnalog) for (const nm in m.board.extraAnalog) { const n = p.nets[nm]; if (n != null && this.netComp[n] >= 0) m.setAnalogPin(nm, this.netV[n]); }
    }
  }

  // ================================================================ الزمن
  /** تقديم المحاكاة لحد tEnd ← المتحكم اللي وقف عند نقطة توقف أو null */
  advance(tEnd) {
    const skip0 = !!this._skipBp; this._skipBp = false;
    let skip = skip0;
    while (this.time < tEnd - 1e-12) {
      let t2 = Math.min(tEnd, this.time + (this.fine ? FINE : SLICE));
      if (this.queue.length && this.queue[0][0] < t2) t2 = Math.max(this.time, this.queue[0][0]);
      for (const m of this.mcus) {
        if (m.held) continue;
        this.cur = m;
        let hit = false;
        try { hit = m.exec(Math.round(t2 * m.freq), skip); } finally { this.cur = null; }
        if (hit) { this.flushTo(m.cpu.cycles / m.freq); return m; }
      }
      skip = false;
      while (this.queue.length && this.queue[0][0] <= t2 + 1e-12) { const [tq, fn] = this.queue.shift(); this.tNow = tq; try { fn(); } finally { this.tNow = null; } }
      this.flushTo(t2);
    }
    return null;
  }
  flushTo(t2) {
    const t0 = this.time;
    for (const comp of this.comps) this.replay(comp, t0, t2);
    this.time = t2;
    this.feedAdc();
    if (this.needRebuild) this.rebuildAnalog();
  }
  rebuildAnalog() {
    const keepV = this.netV.slice();
    this.buildAnalog();
    this.netV.set(keepV.subarray(0, this.netV.length));
    this.solveAll(0);
  }

  /** إطار عرض: الزمن الحقيقي ← زمن المحاكاة، ثم حالة كل قطعة ورسمها */
  frame(realDt) {
    const t0 = this.time;
    let hit = null;
    // سلوك القطع (حساسات، أزرار، مفاتيح…) قبل الحل
    for (const comp of this.comps) for (const p of comp.tickers) if (!comp.dyn || !PARTS[p.type].dynamic) this.tick(p);
    // التغذية: ATtiny من غير جهد ← متوقف
    for (const m of this.mcus) {
      const f = PARTS[m.part.type].powered; if (!f) continue;
      const on = f(m.part, this);
      if (!on && !m.held) { m.held = true; }
      else if (on && m.held) { m.held = false; m.cpu.reset(); m.cpu.cycles = Math.round(this.time * m.freq); }
    }
    if (!this.paused) {
      const want = this.time + Math.min(0.1, realDt) * this.speedSet();
      const deadline = performance.now() + 14;
      while (this.time < want - 1e-9 && performance.now() < deadline) {
        hit = this.advance(Math.min(want, this.time + 0.004));
        if (hit) break;
      }
      // الجهاز مش ملاحق: نبطّأ المحاكاة بدل ما الواجهة تقف
      const done = this.time - t0;
      this.speed = this.speed * 0.8 + clamp(done / Math.max(1e-4, Math.min(0.1, realDt)), 0, 1) * 0.2;
      for (const m of this.mcus) m.speed = this.speed;
    }
    const T = this.time - t0;
    this.frameDt = Math.max(1e-6, T || realDt);
    // المتوسطات
    for (const comp of this.comps) {
      const n = comp.nets.length;
      if (comp.T > 0) { comp.avgV = new Float64Array(n); for (let i = 0; i < n; i++) comp.avgV[i] = comp.sumV[i] / comp.T; }
      else comp.avgV = null;
      for (const e of comp.els) {
        if (comp.T > 0) { e.aI = e.sI / comp.T; e.aP = e.sP / comp.T; e.pkF = e.pk; }
        else { e.aI = e.i; e.aP = Math.abs(e.i * e.i * (e.r || 0)); e.pkF = Math.abs(e.i); }
        e.sI = 0; e.sP = 0; e.pk = 0;
      }
      comp.sumV.fill(0); comp.T = 0;
    }
    for (const d of this.neoDecs || []) d.idle(Math.round(this.time * 1e9));
    for (const p of this.chips) { const pw = this.vd(p, PARTS[p.type].digital.vcc, PARTS[p.type].digital.gnd) > 2; if (pw !== p.chipPowered) this.evalChip(p); }
    // حالة القطع + التحذيرات العامة
    this.warns.clear();
    const states = new Map();
    let hz = 0;
    for (const p of this.parts) {
      const def = PARTS[p.type]; if (!def || def.nonElectrical || def.bb) continue;
      let s = null;
      try { s = def.frame ? def.frame(p, this) : null; } catch (e) { console.warn(p.type, e); }
      states.set(p, s);
      if (def.sound) hz = Math.max(hz, def.sound(s) || 0);
      if (p.st.burned) this.warn(p, p.st.burnMsg || "القطعة احترقت.");
    }
    this.checks();
    for (let n = 0; n < this.dig.length; n++) {
      const d = this.dig[n]; if (!d || this.netComp[n] >= 0 || d.mcu.length + d.outs.length < 2) continue;
      let hi = null, lo = null;
      for (const x of d.mcu) { const dr = x.m?.drive(x.i); if (dr === "H") hi = x.part; else if (dr === "L") lo = x.part; }
      for (const o of d.outs) { const v = o.p.dout[o.pin]; if (v === 1) hi = o.p; else if (v === 0) lo = o.p; }
      if (hi && lo) this.warn(hi, "دائرة قصر: مخرجان متصلان ببعض، أحدهما عالٍ (HIGH) والآخر منخفض (LOW).");
    }
    return { states, hz, hit, warns: [...this.sticky.values()].map(msg => ({ msg })).concat([...this.warns.values()]) };
  }
  speedSet() { return this.slow || 1; }

  /** تحذيرات عامة: قصر في المصادر، تيار زيادة من أطراف المتحكم */
  checks() {
    for (const comp of this.comps) for (const e of comp.els) {
      if (e.t !== "V") continue;
      const i = Math.abs(e.aI);
      if (e.mcuPin != null) {
        if (i > 0.04 && e.r <= 30) this.warn(e.part, `الطرف ${MCU_PINMAP[PARTS[e.part.type].mcu][e.mcuPin]} يُخرج تيارًا ${arNum(Math.round(i * 1000))} مللي أمبير، والحد الأقصى 40. أضف مقاومة.`);
      } else if (e.k === "5v" || e.k === "3v3") {
        if (i > 0.5) this.warn(e.part, `دائرة قصر: مخرج ${e.k === "5v" ? "5V" : "3.3V"} يسحب ${arNum(i.toFixed(1))} أمبير. افحص التوصيلات بين الموجب والأرضي.`);
      } else if (e.r <= 2 && e.v > 0 && i > Math.max(1, e.v / e.r * 0.5)) this.warn(e.part, "دائرة قصر: طرفا المصدر متصلان مباشرة تقريبًا.");
    }
  }

  // ================================================================ تحكم
  pause() { this.paused = true; }
  resume() { this.paused = false; this._skipBp = true; }
  stop() { for (const m of this.mcus) { m.onSerial = null; m.drivers.clear(); m.txLinks.clear(); } this.mcus = []; }
}
