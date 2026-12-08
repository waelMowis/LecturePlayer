// محرر الدوائر لمحاكي أردوينو (على طريقة Tinkercad):
//   • القطع على مساحة عمل بشبكة 0.1 بوصة: سحب، تدوير (R)، قلب (H)، تحديد متعدد (سحب مستطيل أو Shift)،
//     نسخ ولصق وتكرار، تحريك بالأسهم، تراجع وإعادة، ملاحظات نصية.
//   • الأسلاك: من طرف لطرف بانحناءات، تتلوّن بالأرقام 0–9، ونقط الانحناء بتتسحب، والنقر المزدوج يضيف/يشيل انحناءة.
//   • لوحات التوصيل بشبكاتها الداخلية: أي رجل فوق ثقب بتتوصل لوحدها، والمرور على ثقب بيلوّن الثقوب المتصلة بيه.
//   • أثناء المحاكاة: الأزرار والمفاتيح والمقاومات المتغيرة بتتحرك بالماوس، والنقر على حساس بيظهر أدوات التحكم فيه.
import { PARTS, PALETTE, PITCH, bbGeom, isBB, pinLabel, wireColor, WIRE_COLORS, arNum } from "./ardu-parts.js";

const h = (tag, attrs = {}, ...kids) => {
  const e = document.createElement(tag);
  for (const k in attrs) {
    const v = attrs[k];
    if (v == null || v === false) continue;
    if (k.startsWith("on")) e.addEventListener(k.slice(2), v);
    else if (k === "cls") e.className = v;
    else if (k === "style" && typeof v === "object") Object.assign(e.style, v);
    else e.setAttribute(k, v === true ? "" : v);
  }
  for (const c of kids.flat(Infinity)) if (c != null && c !== false) e.append(c.nodeType ? c : document.createTextNode(String(c)));
  return e;
};
const SVGNS = "http://www.w3.org/2000/svg";
const sv = (tag, attrs = {}) => { const e = document.createElementNS(SVGNS, tag); for (const k in attrs) e.setAttribute(k, attrs[k]); return e; };
const clamp = (v, a, b) => Math.max(a, Math.min(b, v));
const svgWrap = (g) => `<svg xmlns="${SVGNS}" width="${g.w}" height="${g.h}" viewBox="0 0 ${g.w} ${g.h}" overflow="visible">${g.svg}</svg>`;
const ZMIN = 0.2, ZMAX = 5;

// ---------------------------------------------------------------- رسوم القطع (للقائمة وللالتقاط على السبورة)
/** SVG القطعة بحالتها الحالية (من جوه عنصر wokwi) كنص */
export function elementSvg(el) {
  // أكبر SVG في العنصر (الجرس مثلًا فيه SVG صغير للنغمة قبل رسمه)
  const all = [...(el.shadowRoot?.querySelectorAll("svg") || [])].filter(s => !s.parentElement?.closest?.("svg"));
  const area = s => (parseFloat(s.getAttribute("width")) || 0) * (parseFloat(s.getAttribute("height")) || 0);
  const svg = all.sort((a, b) => area(b) - area(a))[0]; if (!svg) return "";
  const c = svg.cloneNode(true);
  c.setAttribute("xmlns", SVGNS);
  let css = "";
  for (const sh of el.shadowRoot.adoptedStyleSheets || []) for (const r of sh.cssRules) if (!/^:host/.test(r.cssText)) css += r.cssText + "\n";
  for (const st of el.shadowRoot.querySelectorAll("style")) css += st.textContent;
  if (css) { const st = document.createElementNS(SVGNS, "style"); st.textContent = css; c.insertBefore(st, c.firstChild); }
  // شاشات بـ canvas (OLED): صورة من محتواها
  const cv = el.shadowRoot.querySelector("canvas");
  if (cv) { try { const fo = c.querySelector("foreignObject"); const img = document.createElementNS(SVGNS, "image"); const r = fo?.getBBox?.() || { x: 0, y: 0, width: cv.width, height: cv.height }; img.setAttribute("href", cv.toDataURL()); for (const k of ["x", "y", "width", "height"]) img.setAttribute(k, fo?.getAttribute(k) ?? r[k]); fo ? fo.replaceWith(img) : c.append(img); } catch { } }
  return new XMLSerializer().serializeToString(c);
}
const thumbs = new Map();
/** صورة مصغرة للقطعة (data URL) */
export async function partThumb(type) {
  if (thumbs.has(type)) return thumbs.get(type);
  const def = PARTS[type];
  let url;
  if (isBB(type)) url = "data:image/svg+xml;charset=utf-8," + encodeURIComponent(bbGeom(type).svg);
  else if (def.draw) url = "data:image/svg+xml;charset=utf-8," + encodeURIComponent(svgWrap(def.draw({ props: { ...(def.props || {}) }, st: {} })));
  else {
    const host = h("div", { style: { position: "fixed", left: "-3000px", top: "0" } });
    document.body.append(host);
    const el = document.createElement(def.tag);
    for (const [k, v] of Object.entries(def.elProps || {})) el[k] = v;
    for (const [k, v] of Object.entries(def.props || {})) if (k in el && k !== "value") el[k] = v;
    host.append(el);
    await el.updateComplete;
    url = "data:image/svg+xml;charset=utf-8," + encodeURIComponent(elementSvg(el));
    host.remove();
  }
  thumbs.set(type, url);
  return url;
}

// ---------------------------------------------------------------- اتحاد مجموعات (الشبكات)
class UF {
  constructor(n) { this.p = new Int32Array(n); for (let i = 0; i < n; i++) this.p[i] = i; }
  find(i) { const p = this.p; while (p[i] !== i) { p[i] = p[p[i]]; i = p[i]; } return i; }
  join(a, b) { a = this.find(a); b = this.find(b); if (a !== b) this.p[a] = b; }
}
function splitEnd(s) { const i = String(s).indexOf(":"); return [s.slice(0, i), s.slice(i + 1)]; }

export class Circuit {
  /**
   * opts: onChange(json) — onSel(sel) — onWarn(list) — onReset() — now() ← زمن المحاكاة بالثواني
   *       onPartClick(part) أثناء المحاكاة — pinInfo(part, pin) ← نص إضافي في التلميح (الجهد أثناء المحاكاة)
   */
  constructor(opts = {}) {
    this.opts = opts;
    this.parts = new Map(); this.wires = []; this.seq = 0;
    this.view = { x: 40, y: 30, k: 1 };
    this.sel = { parts: new Set(), wires: new Set() };
    this.running = false; this.warn = []; this.warnList = [];
    this.history = []; this.future = [];
    this.root = h("div", { cls: "ard-stage", tabindex: "0", "aria-label": "مساحة الدائرة" });
    this.world = h("div", { cls: "ard-world" });
    this.partsLayer = h("div", { cls: "ard-partsl" });
    this.wsvg = sv("svg", { class: "ard-wires" });
    this.osvg = sv("svg", { class: "ard-over" });       // فوق القطع: نقط الأطراف والانحناءات والتظليل
    this.tip = h("div", { cls: "ard-tip", hidden: true });
    this.band = h("div", { cls: "ard-band", hidden: true });
    this.world.append(this.partsLayer, this.wsvg, this.osvg);
    this.root.append(this.world, this.band, this.tip);
    this.bindStage();
  }

  // ============================================================ النموذج
  get size() { return this.parts.size; }
  nextId(type) {
    const def = PARTS[type];
    if (def?.mcu === "uno" && !this.parts.has("uno")) return "uno";
    const base = (isBB(type) ? "bb" : type.replace(/[^a-z]/g, "").slice(0, 6)) || "p";
    let id; do id = base + (++this.seq); while (this.parts.has(id));
    return id;
  }
  async load(json) {
    for (const p of this.parts.values()) p.el.remove();
    this.parts.clear(); this.wires = []; this.sel = { parts: new Set(), wires: new Set() };
    const j = json && json.parts ? json : { parts: [{ id: "uno", type: "uno", x: 0, y: 0 }], wires: [] };
    for (const p of j.parts) { if (!PARTS[p.type]) continue; await this.addPart(p.type, p, true); const n = +(/\d+$/.exec(p.id)?.[0] || 0); if (n > this.seq) this.seq = n; }
    for (const w of j.wires || []) {
      const [ap, apin] = splitEnd(w.a), [bp, bpin] = splitEnd(w.b);
      if (this.parts.has(ap) && this.parts.has(bp)) this.wires.push({ id: "w" + (++this.seq), a: { p: ap, pin: apin }, b: { p: bp, pin: bpin }, pts: (w.pts || []).map(q => [+q[0], +q[1]]), color: w.color || "#2f9e44" });
    }
    this.history = []; this.future = [];
    this.changed(false);
    if (j.view) { this.view = { ...j.view }; this.applyView(); } else this.fit();
  }
  toJSON() {
    const r = n => Math.round(n * 10) / 10;
    return {
      v: 2,
      parts: [...this.parts.values()].map(p => {
        const o = { id: p.id, type: p.type, x: r(p.x), y: r(p.y), rot: p.rot || 0, props: { ...p.props } };
        if (p.flip) o.flip = 1;
        if (p.name) o.name = p.name;
        return o;
      }),
      wires: this.wires.map(w => ({ a: w.a.p + ":" + w.a.pin, b: w.b.p + ":" + w.b.pin, pts: w.pts.map(q => [Math.round(q[0] * 10) / 10, Math.round(q[1] * 10) / 10]), color: w.color })),
    };
  }

  async addPart(type, at = {}, silent) {
    const def = PARTS[type]; if (!def) return null;
    if (!silent) this.snapshot();
    const p = { id: at.id || this.nextId(type), type, x: at.x ?? 0, y: at.y ?? 0, rot: at.rot || 0, flip: !!at.flip, name: at.name || "", props: { ...(def.props || {}), ...(at.props || {}) }, st: {} };
    for (const c of def.ctl || []) p.st[c.k] = p.props[c.k] ?? c.def;
    const wrap = h("div", { cls: "ard-part" + (isBB(type) ? " bb" : "") + (def.nonElectrical ? " ne" : ""), "data-id": p.id, "data-type": type });
    p.el = wrap;
    if (isBB(type)) this.partsLayer.insertBefore(wrap, this.partsLayer.firstChild); else this.partsLayer.append(wrap);
    await this.render0(p);
    this.parts.set(p.id, p);
    this.place(p);
    if (!silent) { this.select({ parts: [p.id] }); this.changed(false); }
    return p;
  }
  /** رسم القطعة (أو إعادة رسمها بعد تغيير خاصية بتغيّر شكلها) */
  async render0(p) {
    const def = PARTS[p.type], wrap = p.el;
    wrap.textContent = ""; p._k = null; p._px = null;
    if (isBB(p.type)) {
      const g = bbGeom(p.type);
      wrap.innerHTML = g.svg; p.w = null; p.local = g.pins; p.size = [g.w, g.h]; p.short = g.short;
    } else if (def.draw) {
      const g = def.draw(p);
      wrap.innerHTML = svgWrap(g); p.w = null; p.local = g.pins; p.size = [g.w, g.h];
    } else {
      const el = document.createElement(def.tag);
      for (const [k, v] of Object.entries(def.elProps || {})) el[k] = v;
      wrap.append(el); p.w = el;
      this.applyProps(p);
      await el.updateComplete;
      p.local = (el.pinInfo || []).map(q => ({ name: q.name, x: q.x, y: q.y }));
      p.size = [el.offsetWidth || +el.getAttribute("width") || 50, el.offsetHeight || 50];
      this.bindElement(p);
    }
    if (def.nonElectrical && def.textProp) wrap.title = "انقر مرتين للتعديل";
  }
  removePart(id) {
    const p = this.parts.get(id); if (!p) return;
    p.el.remove(); this.parts.delete(id);
    this.wires = this.wires.filter(w => w.a.p !== id && w.b.p !== id);
    this.sel.parts.delete(id);
  }
  applyProps(p) {
    const el = p.w; if (!el) return;
    const pr = p.props;
    for (const k of ["color", "pixels", "common"]) if (pr[k] != null && k in el) el[k] = k === "pixels" ? +pr[k] : pr[k];
    if (p.type === "resistor") el.value = String(pr.value || "220");
    if (p.type === "potentiometer") el.value = p.st.value ?? (p.st.value = 512);
    if (p.type === "slide-pot") el.value = p.st.value ?? (p.st.value = 50);
  }

  // ============================================================ الهندسة
  /** موضع القطعة: أول طرف فيها على شبكة 0.1 بوصة، والدوران/القلب حوالين أول طرف */
  anchor(p) { return p.local[0] || { x: p.size[0] / 2, y: p.size[1] / 2 }; }
  place(p, snap = true) {
    const p0 = this.anchor(p);
    if (snap) { p.x = Math.round((p.x + p0.x) / PITCH) * PITCH - p0.x; p.y = Math.round((p.y + p0.y) / PITCH) * PITCH - p0.y; }
    const tf = (p.rot ? `rotate(${p.rot}deg) ` : "") + (p.flip ? "scaleX(-1)" : "");
    Object.assign(p.el.style, { left: p.x + "px", top: p.y + "px", transformOrigin: `${p0.x}px ${p0.y}px`, transform: tf.trim() });
    p.el.classList.toggle("flip", !!p.flip);
  }
  /** مكان نقطة محلية في القطعة على اللوحة */
  toWorldPt(p, lx, ly) {
    const p0 = this.anchor(p), a = (p.rot || 0) * Math.PI / 180;
    let dx = lx - p0.x; const dy = ly - p0.y;
    if (p.flip) dx = -dx;
    return [p.x + p0.x + dx * Math.cos(a) - dy * Math.sin(a), p.y + p0.y + dx * Math.sin(a) + dy * Math.cos(a)];
  }
  pinPos(p, q) { return this.toWorldPt(p, q.x, q.y); }
  /** حرّك القطعة بحيث طرفها يقع على نقطة (مثلًا ثقب في لوحة التوصيل) */
  moveTo(id, pin, x, y) {
    const p = this.parts.get(id), q = p?.local.find(z => z.name === pin); if (!q) return;
    const [px, py] = this.pinPos(p, q); p.x += x - px; p.y += y - py; this.place(p, false);
  }
  /** مكان ثقب/طرف: holeAt("bb1", "c5") */
  holeAt(id, pin) { const p = this.parts.get(id), q = p?.local.find(z => z.name === pin); return q ? this.pinPos(p, q) : null; }
  endPos(e) { const p = this.parts.get(e.p), q = p?.local.find(x => x.name === e.pin); return q ? this.pinPos(p, q) : null; }
  /** حدود القطعة على اللوحة */
  box(p) {
    const c = [[0, 0], [p.size[0], 0], [0, p.size[1]], [p.size[0], p.size[1]]].map(([x, y]) => this.toWorldPt(p, x, y));
    for (const q of p.local) c.push(this.pinPos(p, q));
    const xs = c.map(v => v[0]), ys = c.map(v => v[1]);
    return [Math.min(...xs), Math.min(...ys), Math.max(...xs), Math.max(...ys)];
  }

  // ============================================================ الشبكات
  topology() {
    const idx = new Map(), names = [];
    for (const p of this.parts.values()) for (const q of p.local) { idx.set(p.id + ":" + q.name, names.length); names.push(p.id + ":" + q.name); }
    const uf = new UF(names.length);
    const J = (a, b) => { const i = idx.get(a), j = idx.get(b); if (i != null && j != null) uf.join(i, j); };
    for (const p of this.parts.values()) {
      const def = PARTS[p.type];
      for (const g of (isBB(p.type) ? p.short : def.short) || []) for (let k = 1; k < g.length; k++) J(p.id + ":" + g[0], p.id + ":" + g[k]);
    }
    for (const w of this.wires) J(w.a.p + ":" + w.a.pin, w.b.p + ":" + w.b.pin);
    // الأطراف اللي فوق بعض (رجل قطعة في ثقب لوحة التوصيل، أو في رأس الأردوينو مباشرة)
    const grid = new Map(), plugged = new Set(), hit = new Map();
    for (const p of this.parts.values()) {
      if (PARTS[p.type].nonElectrical) continue;
      for (const q of p.local) {
        const [x, y] = this.pinPos(p, q), key = Math.round(x / PITCH) + "," + Math.round(y / PITCH);
        const o = { p, q, n: p.id + ":" + q.name, x, y, bb: isBB(p.type) };
        (grid.get(key) || grid.set(key, []).get(key)).push(o);
      }
    }
    for (const list of grid.values()) for (let i = 0; i < list.length; i++) for (let j = i + 1; j < list.length; j++) {
      const a = list[i], b = list[j];
      if (a.p !== b.p && Math.hypot(a.x - b.x, a.y - b.y) < 4.5) { uf.join(idx.get(a.n), idx.get(b.n)); plugged.add(a.n); plugged.add(b.n); }
    }
    this.grid = grid;
    this.topo = { idx, names, uf, plugged };
    return this.topo;
  }
  node(id, pin) { return this.topo.idx.get(id + ":" + pin); }
  /** أقرب طرف لنقطة على اللوحة (الأطراف العادية قبل ثقوب لوحة التوصيل) */
  pinAt(x, y) {
    if (!this.grid) this.topology();
    const cx = Math.round(x / PITCH), cy = Math.round(y / PITCH);
    let best = null, bd = 1e9;
    for (let i = -1; i <= 1; i++) for (let j = -1; j <= 1; j++) for (const o of this.grid.get((cx + i) + "," + (cy + j)) || []) {
      const d = Math.hypot(o.x - x, o.y - y), lim = o.bb ? 3.6 : 5;
      if (d > lim) continue;
      const score = d + (o.bb ? 2 : 0);
      if (score < bd) { bd = score; best = o; }
    }
    return best;
  }

  // ============================================================ التشغيل (المحرك بيقرا القطع، والمحرر بيرسم الحالة)
  setRunning(on) {
    this.running = on; this.root.classList.toggle("run", on);
    this.wiring = null; this.hover = null;
    if (on) this.select(null);
    else { for (const p of this.parts.values()) { const def = PARTS[p.type]; try { def.render?.(p, null); } catch { } p.el.classList.remove("burned"); } this.setWarn([]); this.sound(0); if (this.ac) { try { this.ac.close(); } catch { } this.ac = null; } }
    this.drawOver();
  }
  /** حالة كل قطعة من المحرك ← رسمها */
  frame(res) {
    for (const [p, s] of res.states) {
      const def = PARTS[p.type];
      try { def.render?.(p, s); } catch (e) { console.warn(p.type, e); }
      if (p.st.burned) p.el.classList.add("burned");
    }
    this.sound(res.hz);
    this.setWarn(res.warns);
  }
  sound(hz) {
    if (!hz) { if (this.osc) { try { this.osc.stop(); this.osc.disconnect(); } catch { } this.osc = null; } return; }
    try {
      this.ac ||= new AudioContext();
      if (!this.osc) {
        this.osc = this.ac.createOscillator(); this.osc.type = "square";
        const g = this.ac.createGain(); g.gain.value = 0.04;
        this.osc.connect(g).connect(this.ac.destination); this.osc.start();
      }
      this.osc.frequency.setTargetAtTime(hz, this.ac.currentTime, 0.005);
    } catch { }
  }
  /** التحذيرات: علامة ⚠ على القطعة + قائمة */
  setWarn(list) {
    const k = list.map(w => w.msg);
    const s = list.map(w => (w.id || "") + w.msg).join("\n");
    if (s === this._warnKey) return;
    this._warnKey = s; this.warn = [...new Set(k)]; this.warnList = list;
    for (const p of this.parts.values()) { p.el.querySelector(".ard-badge")?.remove(); }
    const by = new Map();
    for (const w of list) if (w.id) (by.get(w.id) || by.set(w.id, []).get(w.id)).push(w.msg);
    for (const [id, msgs] of by) { const p = this.parts.get(id); if (p) p.el.append(h("div", { cls: "ard-badge", title: msgs.join("\n") }, "!")); }
    this.opts.onWarn?.(list);
  }

  // ============================================================ أحداث القطع التفاعلية (wokwi)
  bindElement(p) {
    const el = p.w, t = p.type;
    if (t === "pushbutton" || t === "pushbutton-6mm") {
      el.addEventListener("button-press", () => { p.st.pressed = true; });
      el.addEventListener("button-release", () => { p.st.pressed = false; });
    }
    if (t === "slide-switch") el.addEventListener("input", () => { p.st.value = el.value; });
    if (t === "potentiometer" || t === "slide-pot") el.addEventListener("input", () => { p.st.value = el.value; });
    if (t === "dip-switch") el.addEventListener("switch-change", () => { p.st.values = [...(el.values || [])]; });
    if (t === "keypad") {
      const K = ["123A", "456B", "789C", "*0#D"];
      const at = e => { const k = e.detail?.key; for (let r = 0; r < 4; r++) { const c = K[r].indexOf(k); if (c >= 0) return r * 4 + c; } return -1; };
      el.addEventListener("button-press", e => { const i = at(e); if (i >= 0) (p.st.keys ||= {})[i] = 1; });
      el.addEventListener("button-release", e => { const i = at(e); if (i >= 0) (p.st.keys ||= {})[i] = 0; });
    }
    if (t === "encoder") {
      const seq = [3, 2, 0, 1];
      el.addEventListener("rotate-cw", () => { const i = seq.indexOf(p.st.q ?? 3); p.st.q = seq[(i + 1) % 4]; setTimeout(() => { p.st.q = seq[(i + 2) % 4]; setTimeout(() => { p.st.q = seq[(i + 3) % 4]; setTimeout(() => { p.st.q = 3; }, 15); }, 15); }, 15); });
      el.addEventListener("rotate-ccw", () => { const i = seq.indexOf(p.st.q ?? 3); p.st.q = seq[(i + 3) % 4]; setTimeout(() => { p.st.q = seq[(i + 2) % 4]; setTimeout(() => { p.st.q = seq[(i + 1) % 4]; setTimeout(() => { p.st.q = 3; }, 15); }, 15); }, 15); });
      el.addEventListener("button-press", () => { p.st.pressed = true; });
      el.addEventListener("button-release", () => { p.st.pressed = false; });
    }
    if (t === "joystick") {
      el.addEventListener("input", () => { p.st.x = el.xValue ?? 0; p.st.y = el.yValue ?? 0; });
      el.addEventListener("button-press", () => { p.st.pressed = true; });
      el.addEventListener("button-release", () => { p.st.pressed = false; });
    }
    if (t === "ir-remote") el.addEventListener("button-press", e => this.opts.onRemote?.(p, e.detail?.key));
    if (PARTS[t].mcu === "uno" || PARTS[t].mcu === "nano") el.addEventListener("button-press", () => this.opts.onReset?.(p));
  }

  // ============================================================ التفاعل
  bindStage() {
    const st = this.root;
    const toWorld = e => { const r = st.getBoundingClientRect(); return [(e.clientX - r.left - this.view.x) / this.view.k, (e.clientY - r.top - this.view.y) / this.view.k]; };
    this.toWorld = toWorld;
    let drag = null, space = false;
    st.addEventListener("contextmenu", e => e.preventDefault());
    st.addEventListener("pointerdown", e => {
      st.focus({ preventScroll: true });
      const [wx, wy] = toWorld(e);
      const partEl = e.target.closest?.(".ard-part");
      const wireEl = e.target.closest?.(".ard-wire");
      const handle = e.target.closest?.(".ard-hdl");
      // تحريك اللوحة: الزر الأوسط أو الأيمن أو مسطرة المسافة
      if (e.button === 1 || e.button === 2 || space) {
        e.preventDefault();
        drag = { kind: "pan", sx: e.clientX, sy: e.clientY, vx: this.view.x, vy: this.view.y, moved: false };
        try { st.setPointerCapture(e.pointerId); } catch { }
        return;
      }
      if (e.button !== 0) return;
      if (this.running) {
        // أثناء المحاكاة: القطعة بتتعامل مع الماوس بنفسها (زر، مقاومة متغيرة…)، والنقر بيظهر أدوات التحكم
        if (partEl) { const p = this.parts.get(partEl.dataset.id); this.select({ parts: [p.id] }, true); this.opts.onPartClick?.(p); return; }
        this.select(null);
        drag = { kind: "pan", sx: e.clientX, sy: e.clientY, vx: this.view.x, vy: this.view.y };
        try { st.setPointerCapture(e.pointerId); } catch { }
        return;
      }
      const pin = this.pinAt(wx, wy);
      if (this.wiring) {
        e.preventDefault(); e.stopPropagation();
        if (pin) this.finishWire(pin.p.id, pin.q.name);
        else this.wiring.pts.push(this.snapPt(wx, wy));
        return;
      }
      if (handle) {
        e.preventDefault(); e.stopPropagation();
        const w = this.wires.find(x => x.id === handle.dataset.w), i = +handle.dataset.i;
        drag = { kind: "bend", w, i, before: JSON.stringify(this.toJSON()), moved: false };
        try { st.setPointerCapture(e.pointerId); } catch { }
        return;
      }
      if (pin && (!partEl || !PARTS[pin.p.type].nonElectrical)) {
        e.preventDefault(); e.stopPropagation();
        this.startWire(pin.p.id, pin.q.name, wx, wy);
        return;
      }
      if (wireEl) {
        e.preventDefault(); e.stopPropagation();
        const id = wireEl.dataset.id;
        if (e.shiftKey || e.ctrlKey) this.toggleSel("wires", id); else if (!this.sel.wires.has(id)) this.select({ wires: [id] });
        return;
      }
      if (partEl) {
        e.preventDefault(); e.stopPropagation();
        const id = partEl.dataset.id;
        if (e.shiftKey || e.ctrlKey) { this.toggleSel("parts", id); return; }
        if (!this.sel.parts.has(id)) this.select({ parts: [id] });
        // سحب كل المحدد: القطع + انحناءات الأسلاك اللي طرفيها في المحدد
        const ps = [...this.sel.parts].map(i => this.parts.get(i)).filter(Boolean);
        const ws = this.wires.filter(w => this.sel.parts.has(w.a.p) && this.sel.parts.has(w.b.p));
        drag = { kind: "parts", sx: wx, sy: wy, ps: ps.map(p => [p, p.x, p.y]), ws: ws.map(w => [w, w.pts.map(q => [...q])]), moved: false, before: JSON.stringify(this.toJSON()) };
        try { st.setPointerCapture(e.pointerId); } catch { }
        return;
      }
      // مكان فاضي: مستطيل تحديد
      if (!e.shiftKey) this.select(null);
      drag = { kind: "band", sx: wx, sy: wy, cx: e.clientX, cy: e.clientY, add: e.shiftKey };
      try { st.setPointerCapture(e.pointerId); } catch { }
    }, true);
    st.addEventListener("pointermove", e => {
      const [wx, wy] = toWorld(e);
      if (this.wiring) { this.wiring.mouse = this.snapPt(wx, wy); this.drawWires(); }
      if (!drag || drag.kind === "band") this.hoverAt(wx, wy, e);
      if (!drag) return;
      if (drag.kind === "pan") { this.view.x = drag.vx + e.clientX - drag.sx; this.view.y = drag.vy + e.clientY - drag.sy; this.applyView(); return; }
      if (drag.kind === "parts") {
        let dx = wx - drag.sx, dy = wy - drag.sy;
        if (!drag.moved && Math.hypot(dx, dy) * this.view.k < 3) return;
        drag.moved = true;
        // التحريك بخطوات الشبكة (بالنسبة لأول قطعة)
        const [p0, x0, y0] = drag.ps[0], a = this.anchor(p0);
        const nx = Math.round((x0 + dx + a.x) / PITCH) * PITCH - a.x, ny = Math.round((y0 + dy + a.y) / PITCH) * PITCH - a.y;
        dx = nx - x0; dy = ny - y0;
        for (const [p, x, y] of drag.ps) { p.x = x + dx; p.y = y + dy; this.place(p, false); }
        for (const [w, pts] of drag.ws) w.pts = pts.map(([x, y]) => [x + dx, y + dy]);
        this.drawWires(); this.drawOver();
        return;
      }
      if (drag.kind === "bend") { drag.w.pts[drag.i] = this.snapPt(wx, wy); drag.moved = true; this.drawWires(); this.drawOver(); return; }
      if (drag.kind === "band") {
        const r = st.getBoundingClientRect();
        const x0 = Math.min(e.clientX, drag.cx) - r.left, y0 = Math.min(e.clientY, drag.cy) - r.top;
        Object.assign(this.band.style, { left: x0 + "px", top: y0 + "px", width: Math.abs(e.clientX - drag.cx) + "px", height: Math.abs(e.clientY - drag.cy) + "px" });
        this.band.hidden = false;
        drag.ex = wx; drag.ey = wy;
      }
    });
    const end = () => {
      if (!drag) return;
      if ((drag.kind === "parts" || drag.kind === "bend") && drag.moved) { this.history.push(drag.before); this.future = []; this.changed(false); }
      if (drag.kind === "band" && drag.ex != null) {
        const x0 = Math.min(drag.sx, drag.ex), x1 = Math.max(drag.sx, drag.ex), y0 = Math.min(drag.sy, drag.ey), y1 = Math.max(drag.sy, drag.ey);
        const ps = [...this.parts.values()].filter(p => { const [a, b, c, d] = this.box(p); return a >= x0 && c <= x1 && b >= y0 && d <= y1; }).map(p => p.id);
        const ws = this.wires.filter(w => { const pts = [this.endPos(w.a), ...w.pts, this.endPos(w.b)].filter(Boolean); return pts.every(([x, y]) => x >= x0 && x <= x1 && y >= y0 && y <= y1); }).map(w => w.id);
        if (drag.add) { ps.forEach(i => this.sel.parts.add(i)); ws.forEach(i => this.sel.wires.add(i)); this.select({ parts: [...this.sel.parts], wires: [...this.sel.wires] }); }
        else this.select({ parts: ps, wires: ws });
      }
      this.band.hidden = true;
      drag = null;
    };
    st.addEventListener("pointerup", end);
    st.addEventListener("pointercancel", end);
    st.addEventListener("pointerleave", () => { if (!drag) { this.tip.hidden = true; this.setHover(null); } });
    st.addEventListener("dblclick", e => {
      if (this.running) return;
      const [wx, wy] = toWorld(e);
      const handle = e.target.closest?.(".ard-hdl");
      if (handle) { const w = this.wires.find(x => x.id === handle.dataset.w); this.snapshot(); w.pts.splice(+handle.dataset.i, 1); this.changed(false); return; }
      const wireEl = e.target.closest?.(".ard-wire");
      if (wireEl) { this.addBend(wireEl.dataset.id, wx, wy); return; }
      const partEl = e.target.closest?.(".ard-part");
      if (partEl) this.opts.onEditPart?.(this.parts.get(partEl.dataset.id));
    });
    st.addEventListener("wheel", e => {
      e.preventDefault();
      const r = st.getBoundingClientRect(), mx = e.clientX - r.left, my = e.clientY - r.top;
      // لوحة اللمس (تمرير بإصبعين بدون Ctrl) ← تحريك؛ عجلة الماوس أو القرص ← تكبير
      if (!e.ctrlKey && e.deltaMode === 0 && Math.abs(e.deltaX) > 0 && Math.abs(e.deltaY) < 40) { this.view.x -= e.deltaX; this.view.y -= e.deltaY; this.applyView(); return; }
      this.zoomAt(mx, my, Math.pow(1.0018, -e.deltaY * (e.deltaMode ? 30 : 1)));
    }, { passive: false });
    st.addEventListener("keyup", e => { if (e.key === " ") { space = false; st.classList.remove("pan"); } });
    st.addEventListener("keydown", e => {
      if (e.target !== st) return;
      const k = e.key, ctrl = e.ctrlKey || e.metaKey;
      if (k === " ") { space = true; st.classList.add("pan"); e.preventDefault(); return; }
      if (k === "Escape") { e.preventDefault(); if (this.wiring) { this.wiring = null; this.drawWires(); this.opts.onSel?.(this.selInfo()); } else this.select(null); return; }
      if (k === "f" || k === "F" || k === "ب") { e.preventDefault(); this.fit(); return; }
      if (k === "+" || k === "=") { e.preventDefault(); this.zoom(1.25); return; }
      if (k === "-" || k === "_") { e.preventDefault(); this.zoom(1 / 1.25); return; }
      if (this.running) return;
      const any = this.sel.parts.size || this.sel.wires.size;
      if ((k === "Delete" || k === "Backspace") && any) { e.preventDefault(); this.deleteSel(); }
      else if ((k === "r" || k === "R" || k === "ق") && !ctrl && this.sel.parts.size) { e.preventDefault(); this.rotateSel(e.shiftKey ? -90 : 90); }
      else if ((k === "h" || k === "H" || k === "ا") && !ctrl && this.sel.parts.size) { e.preventDefault(); this.flipSel(); }
      else if ((k === "n" || k === "N" || k === "ى") && !ctrl) { e.preventDefault(); this.addNote(); }
      else if (/^[0-9]$/.test(k) && !ctrl && this.sel.wires.size) { e.preventDefault(); const c = WIRE_COLORS[(+k + 9) % 10]?.[0]; if (c) this.setWireColor([...this.sel.wires], c); }
      else if (ctrl && (k === "z" || k === "Z" || k === "ئ")) { e.preventDefault(); e.shiftKey ? this.redo() : this.undo(); }
      else if (ctrl && (k === "y" || k === "Y" || k === "غ")) { e.preventDefault(); this.redo(); }
      else if (ctrl && (k === "a" || k === "A" || k === "ش")) { e.preventDefault(); this.select({ parts: [...this.parts.keys()], wires: this.wires.map(w => w.id) }); }
      else if (ctrl && (k === "c" || k === "C" || k === "ؤ")) { e.preventDefault(); this.copy(); }
      else if (ctrl && (k === "x" || k === "X" || k === "ء")) { e.preventDefault(); this.copy(); this.deleteSel(); }
      else if (ctrl && (k === "v" || k === "V" || k === "ر")) { e.preventDefault(); this.paste(); }
      else if (ctrl && (k === "d" || k === "D" || k === "ي")) { e.preventDefault(); this.copy(); this.paste(); }
      else if (k.startsWith("Arrow") && this.sel.parts.size) {
        e.preventDefault();
        const s = (e.shiftKey ? 5 : 1) * PITCH, d = { ArrowLeft: [-s, 0], ArrowRight: [s, 0], ArrowUp: [0, -s], ArrowDown: [0, s] }[k];
        this.nudge(d[0], d[1]);
      }
    });
  }
  snapPt(x, y) { return [Math.round(x / (PITCH / 2)) * (PITCH / 2), Math.round(y / (PITCH / 2)) * (PITCH / 2)]; }

  /** المرور على طرف: تلميح + تلوين الثقوب المتصلة بيه في لوحة التوصيل */
  hoverAt(wx, wy, e) {
    const pin = this.running ? null : this.pinAt(wx, wy);
    const pinRun = this.running ? this.pinAt(wx, wy) : null;
    const o = pin || pinRun;
    if (o) {
      const def = PARTS[o.p.type];
      let txt = (isBB(o.p.type) ? "" : (o.p.name || def.name) + " — ") + pinLabel(o.p.type, o.q.name, o.q);
      const extra = this.running ? this.opts.pinInfo?.(o.p, o.q.name) : null;
      if (extra) txt += "  •  " + extra;
      this.tip.textContent = txt;
      const r = this.root.getBoundingClientRect();
      Object.assign(this.tip.style, { left: (e.clientX - r.left + 14) + "px", top: (e.clientY - r.top + 16) + "px" });
      this.tip.hidden = false;
    } else this.tip.hidden = true;
    this.setHover(pin);
  }
  setHover(pin) {
    const key = pin ? pin.n : null;
    if (key === this._hoverKey) return;
    this._hoverKey = key; this.hover = pin;
    this.drawOver();
  }

  startWire(p, pin, x, y) {
    this.wiring = { a: { p, pin }, pts: [], mouse: [x, y] };
    this.select(null);
    this.opts.onSel?.({ wiring: true });
    this.drawWires();
  }
  finishWire(p, pin) {
    const w = this.wiring; this.wiring = null;
    if (!w || (w.a.p === p && w.a.pin === pin)) { this.drawWires(); this.opts.onSel?.(this.selInfo()); return; }
    this.snapshot();
    const color = wireColor(w.a.pin) || wireColor(pin) || this.lastColor || WIRE_COLORS[0][0];
    const wire = { id: "w" + (++this.seq), a: w.a, b: { p, pin }, pts: w.pts, color };
    this.wires.push(wire);
    this.changed(false);
    this.select({ wires: [wire.id] });
  }
  addBend(id, x, y) {
    const w = this.wires.find(z => z.id === id); if (!w) return;
    const pts = [this.endPos(w.a), ...w.pts, this.endPos(w.b)];
    let best = 0, bd = Infinity;
    for (let i = 0; i < pts.length - 1; i++) {
      const [ax, ay] = pts[i], [bx, by] = pts[i + 1], L = (bx - ax) ** 2 + (by - ay) ** 2 || 1;
      const t = clamp(((x - ax) * (bx - ax) + (y - ay) * (by - ay)) / L, 0, 1), d = Math.hypot(ax + t * (bx - ax) - x, ay + t * (by - ay) - y);
      if (d < bd) { bd = d; best = i; }
    }
    this.snapshot(); w.pts.splice(best, 0, this.snapPt(x, y)); this.changed(false); this.select({ wires: [id] });
  }

  // ------------------------------------------------------------ التحديد والتعديل
  select(s, quiet) {
    this.sel = { parts: new Set(s?.parts || []), wires: new Set(s?.wires || []) };
    for (const p of this.parts.values()) p.el.classList.toggle("sel", this.sel.parts.has(p.id));
    this.drawWires(); this.drawOver();
    if (!quiet || true) this.opts.onSel?.(this.selInfo());
  }
  toggleSel(kind, id) { const s = this.sel[kind]; s.has(id) ? s.delete(id) : s.add(id); this.select({ parts: [...this.sel.parts], wires: [...this.sel.wires] }); }
  /** وصف التحديد للواجهة: { part } أو { wire } أو { multi } أو null */
  selInfo() {
    const np = this.sel.parts.size, nw = this.sel.wires.size;
    if (!np && !nw) return null;
    if (np === 1 && !nw) return { part: [...this.sel.parts][0] };
    if (nw === 1 && !np) return { wire: [...this.sel.wires][0] };
    return { multi: true, parts: [...this.sel.parts], wires: [...this.sel.wires] };
  }
  deleteSel() {
    if (!this.sel.parts.size && !this.sel.wires.size) return;
    this.snapshot();
    this.wires = this.wires.filter(w => !this.sel.wires.has(w.id));
    for (const id of this.sel.parts) this.removePart(id);
    this.sel = { parts: new Set(), wires: new Set() };
    this.changed(false); this.select(null);
  }
  rotateSel(deg = 90) {
    this.snapshot();
    const ps = [...this.sel.parts].map(i => this.parts.get(i)).filter(Boolean);
    if (ps.length === 1) { const p = ps[0]; p.rot = ((p.rot || 0) + deg + 360) % 360; this.place(p); }
    else {
      // تدوير مجموعة حوالين مركزها
      const bs = ps.map(p => this.box(p)), cx = Math.round((Math.min(...bs.map(b => b[0])) + Math.max(...bs.map(b => b[2]))) / 2 / PITCH) * PITCH, cy = Math.round((Math.min(...bs.map(b => b[1])) + Math.max(...bs.map(b => b[3]))) / 2 / PITCH) * PITCH;
      const s = deg > 0 ? 1 : -1, rotPt = ([x, y]) => [cx - s * (y - cy), cy + s * (x - cx)];
      for (const p of ps) {
        const a = this.anchor(p), [ax, ay] = this.toWorldPt(p, a.x, a.y), [nx, ny] = rotPt([ax, ay]);
        p.rot = ((p.rot || 0) + deg + 360) % 360; p.x = nx - a.x; p.y = ny - a.y; this.place(p);
      }
      for (const w of this.wires) if (this.sel.parts.has(w.a.p) && this.sel.parts.has(w.b.p)) w.pts = w.pts.map(rotPt);
    }
    this.changed(false); this.drawOver();
  }
  flipSel() {
    this.snapshot();
    for (const id of this.sel.parts) { const p = this.parts.get(id); if (!p || isBB(p.type)) continue; p.flip = !p.flip; this.place(p); }
    this.changed(false); this.drawOver();
  }
  rotate(id) { this.select({ parts: [id] }); this.rotateSel(90); }
  nudge(dx, dy) {
    this.snapshot();
    for (const id of this.sel.parts) { const p = this.parts.get(id); p.x += dx; p.y += dy; this.place(p, false); }
    for (const w of this.wires) if (this.sel.parts.has(w.a.p) && this.sel.parts.has(w.b.p)) w.pts = w.pts.map(([x, y]) => [x + dx, y + dy]);
    this.changed(false); this.drawOver();
  }
  copy() {
    const ids = this.sel.parts; if (!ids.size) return;
    const j = this.toJSON();
    this.clip = { parts: j.parts.filter(p => ids.has(p.id)), wires: j.wires.filter(w => ids.has(splitEnd(w.a)[0]) && ids.has(splitEnd(w.b)[0])) };
    Circuit.clip = this.clip;
  }
  async paste() {
    const c = this.clip || Circuit.clip; if (!c?.parts.length) return;
    this.snapshot();
    const map = new Map(), off = PITCH * 3;
    for (const q of c.parts) {
      const p = await this.addPart(q.type, { ...q, id: null, x: q.x + off, y: q.y + off }, true);
      if (p) map.set(q.id, p.id);
    }
    for (const w of c.wires) {
      const [ap, apin] = splitEnd(w.a), [bp, bpin] = splitEnd(w.b);
      if (map.has(ap) && map.has(bp)) this.wires.push({ id: "w" + (++this.seq), a: { p: map.get(ap), pin: apin }, b: { p: map.get(bp), pin: bpin }, pts: w.pts.map(([x, y]) => [x + off, y + off]), color: w.color });
    }
    // اللصق التالي يتحرك كمان
    this.clip = { parts: c.parts.map(q => ({ ...q, x: q.x + off, y: q.y + off })), wires: c.wires.map(w => ({ ...w, pts: w.pts.map(([x, y]) => [x + off, y + off]) })) };
    this.changed(false);
    this.select({ parts: [...map.values()], wires: this.wires.filter(w => [...map.values()].includes(w.a.p) && [...map.values()].includes(w.b.p)).map(w => w.id) });
  }
  async addNote(text = "ملاحظة") {
    const [x, y] = this.freeSpot();
    const p = await this.addPart("note", { x, y, props: { text } });
    this.opts.onEditPart?.(p);
    return p;
  }
  async setProp(id, k, v) {
    const p = this.parts.get(id); if (!p) return;
    this.snapshot(); p.props[k] = v;
    const def = PARTS[p.type];
    if (def.draw || def.elProps || k === "pixels") { await this.render0(p); this.place(p); }
    else this.applyProps(p);
    if (p.w) { await p.w.updateComplete; p.local = (p.w.pinInfo || []).map(q => ({ name: q.name, x: q.x, y: q.y })); }
    this.select({ parts: [id] });
    this.changed(false);
  }
  setName(id, name) { const p = this.parts.get(id); if (!p) return; this.snapshot(); p.name = name; this.changed(false); }
  setWireColor(ids, c) {
    ids = Array.isArray(ids) ? ids : [ids];
    this.snapshot();
    for (const id of ids) { const w = this.wires.find(x => x.id === id); if (w) w.color = c; }
    this.lastColor = c;
    this.changed(false); this.select({ wires: ids });
  }

  snapshot() { this.history.push(JSON.stringify(this.toJSON())); if (this.history.length > 120) this.history.shift(); this.future = []; }
  async undo() { const j = this.history.pop(); if (!j) return; this.future.push(JSON.stringify(this.toJSON())); await this.restore(j); }
  async redo() { const j = this.future.pop(); if (!j) return; this.history.push(JSON.stringify(this.toJSON())); await this.restore(j); }
  async restore(j) { const h0 = this.history, f0 = this.future, v = { ...this.view }; await this.load(JSON.parse(j)); this.history = h0; this.future = f0; this.view = v; this.applyView(); this.changed(false); }

  /** بعد أي تعديل: الشبكات + الرسم + الحفظ */
  changed(snap = true) {
    if (snap) this.snapshot();
    this.topology();
    this.drawWires(); this.drawOver();
    this.opts.onChange?.(this.toJSON());
  }

  // ------------------------------------------------------------ الرسم
  drawWires() {
    const g = this.wsvg; g.textContent = "";
    const path = pts => pts.map((q, i) => (i ? "L" : "M") + q[0].toFixed(1) + " " + q[1].toFixed(1)).join(" ");
    const line = (pts, color, id, sel) => {
      const d = path(pts);
      if (sel) g.append(sv("path", { d, stroke: "#4dabf7", "stroke-width": 7, fill: "none", "stroke-linecap": "round", "stroke-linejoin": "round", opacity: 0.85 }));
      g.append(sv("path", { d, stroke: "#0007", "stroke-width": 3.8, fill: "none", "stroke-linecap": "round", "stroke-linejoin": "round" }));
      g.append(sv("path", { d, stroke: color, "stroke-width": 2.6, fill: "none", "stroke-linecap": "round", "stroke-linejoin": "round" }));
      if (id) g.append(sv("path", { d, class: "ard-wire", "data-id": id, stroke: "transparent", "stroke-width": 10, fill: "none" }));
    };
    for (const w of this.wires) {
      const a = this.endPos(w.a), b = this.endPos(w.b); if (!a || !b) continue;
      line([a, ...w.pts, b], w.color, w.id, this.sel.wires.has(w.id));
      for (const q of [a, b]) g.append(sv("circle", { cx: q[0], cy: q[1], r: 2.2, fill: w.color, stroke: "#0008", "stroke-width": 0.8 }));
    }
    if (this.wiring) {
      const a = this.endPos(this.wiring.a);
      if (a) { line([a, ...this.wiring.pts, this.wiring.mouse], wireColor(this.wiring.a.pin) || this.lastColor || WIRE_COLORS[0][0], null, false); g.lastChild.setAttribute("stroke-dasharray", "5 4"); }
    }
  }
  /** الطبقة العليا: الطرف تحت الماوس + الثقوب المتصلة بيه + نقط انحناء الأسلاك المختارة + علامة الأطراف السايبة */
  drawOver() {
    const g = this.osvg; g.textContent = "";
    const o = this.hover;
    if (o && !this.running) {
      if (o.bb) {
        const grp = o.p.short?.find(s => s.includes(o.q.name)) || [o.q.name];
        for (const nm of grp) { const q = o.p.local.find(z => z.name === nm); if (!q) continue; const [x, y] = this.pinPos(o.p, q); g.append(sv("rect", { x: x - 2.6, y: y - 2.6, width: 5.2, height: 5.2, rx: 1, fill: "#40c05799", stroke: "#2b8a3e", "stroke-width": 0.8 })); }
      }
      g.append(sv("circle", { cx: o.x, cy: o.y, r: 4.2, fill: "#4dabf7aa", stroke: "#fff", "stroke-width": 1.4 }));
    }
    if (!this.running) for (const id of this.sel.wires) {
      const w = this.wires.find(z => z.id === id); if (!w) continue;
      w.pts.forEach(([x, y], i) => g.append(sv("circle", { class: "ard-hdl", "data-w": w.id, "data-i": i, cx: x, cy: y, r: 3.6, fill: "#fff", stroke: "#1971c2", "stroke-width": 1.6 })));
    }
  }
  drawPins() { this.drawOver(); }

  /** الدائرة كصورة SVG (القطع بحالتها الحالية + الأسلاك) ← { svg, w, h } */
  toSVG(pad = 12) {
    const [x0, y0, x1, y1] = this.bounds(), w = x1 - x0 + pad * 2, hh = y1 - y0 + pad * 2;
    let s = `<g transform="translate(${(pad - x0).toFixed(1)} ${(pad - y0).toFixed(1)})">`;
    const order = [...this.parts.values()].sort((a, b) => (isBB(a.type) ? -1 : 0) - (isBB(b.type) ? -1 : 0));
    for (const p of order) {
      const p0 = this.anchor(p);
      const inner = p.w ? `<image width="${p.size[0]}" height="${p.size[1]}" href="data:image/svg+xml;charset=utf-8,${encodeURIComponent(elementSvg(p.w))}"/>`
        : `<image width="${p.size[0]}" height="${p.size[1]}" href="data:image/svg+xml;charset=utf-8,${encodeURIComponent(p.el.innerHTML)}"/>`;
      const tf = `translate(${p.x.toFixed(1)} ${p.y.toFixed(1)})` + (p.rot ? ` rotate(${p.rot} ${p0.x} ${p0.y})` : "") + (p.flip ? ` translate(${2 * p0.x} 0) scale(-1 1)` : "");
      s += `<g transform="${tf}">${inner}</g>`;
    }
    for (const wr of this.wires) {
      const a = this.endPos(wr.a), b = this.endPos(wr.b); if (!a || !b) continue;
      const d = [a, ...wr.pts, b].map((q, i) => (i ? "L" : "M") + q[0].toFixed(1) + " " + q[1].toFixed(1)).join(" ");
      s += `<path d="${d}" fill="none" stroke="#0006" stroke-width="3.8" stroke-linecap="round" stroke-linejoin="round"/><path d="${d}" fill="none" stroke="${wr.color}" stroke-width="2.6" stroke-linecap="round" stroke-linejoin="round"/>`;
    }
    return { svg: s + "</g>", w, h: hh };
  }

  applyView() { this.world.style.transform = `translate(${this.view.x}px, ${this.view.y}px) scale(${this.view.k})`; this.opts.onView?.(this.view); }
  bounds() {
    let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
    for (const p of this.parts.values()) { const [a, b, c, d] = this.box(p); x0 = Math.min(x0, a); y0 = Math.min(y0, b); x1 = Math.max(x1, c); y1 = Math.max(y1, d); }
    for (const w of this.wires) for (const [x, y] of w.pts) { x0 = Math.min(x0, x); y0 = Math.min(y0, y); x1 = Math.max(x1, x); y1 = Math.max(y1, y); }
    return isFinite(x0) ? [x0, y0, x1, y1] : [0, 0, 300, 200];
  }
  fit() {
    const r = this.root.getBoundingClientRect(); if (!r.width) return;
    const [x0, y0, x1, y1] = this.bounds(), pad = 30;
    const k = clamp(Math.min((r.width - pad * 2) / (x1 - x0 || 1), (r.height - pad * 2) / (y1 - y0 || 1)), ZMIN, 1.6);
    this.view = { k, x: (r.width - (x1 - x0) * k) / 2 - x0 * k, y: (r.height - (y1 - y0) * k) / 2 - y0 * k };
    this.applyView();
  }
  zoomAt(mx, my, f) { const k2 = clamp(this.view.k * f, ZMIN, ZMAX); this.view.x = mx - (mx - this.view.x) * k2 / this.view.k; this.view.y = my - (my - this.view.y) * k2 / this.view.k; this.view.k = k2; this.applyView(); }
  zoom(f) { const r = this.root.getBoundingClientRect(); this.zoomAt(r.width / 2, r.height / 2, f); }
  /** مكان فاضي قريب من نص المساحة الظاهرة لقطعة جديدة */
  freeSpot() {
    const r = this.root.getBoundingClientRect();
    const cx = (r.width / 2 - this.view.x) / this.view.k, cy = (r.height / 2 - this.view.y) / this.view.k;
    const n = this.parts.size;
    return [cx - 20 + (n % 4) * 14, cy - 20 + (n % 3) * 14];
  }

  /** أدوات التحكم (حساسات): setCtl(id, قيمة، المفتاح) */
  setCtl(id, v, k) {
    const p = this.parts.get(id); if (!p) return;
    const c = PARTS[p.type].ctl || []; k ??= c[0]?.k; if (!k) return;
    p.st[k] = v; p.props[k] = v; this.opts.onChange?.(this.toJSON());
  }
  motion(id) { const p = this.parts.get(id); if (!p) return; p.st.until = (this.opts.now?.() ?? 0) + 5; }
  partLabel(p) { return p.name || PARTS[p.type].name + " " + arNum(p.id.replace(/\D/g, "") || "1"); }
}
export { arNum, PALETTE };
