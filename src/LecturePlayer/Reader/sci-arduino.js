// محاكي أردوينو جوه «مسار» (من غير نت ومن غير أي موقع) — على طريقة Tinkercad Circuits:
//   • نافذة بملء الشاشة: مساحة الدائرة على الشمال، ولوحة «القطع» أو «الكود» على اليمين (عرضها بيتسحب)،
//     وشريط أدوات فوق (تدوير/قلب/حذف/تراجع/ملاحظة/لون السلك + الدائرة/المخطط/قائمة القطع)، و«المفتش» عائم فوق الدائرة.
//   • الكود: CodeMirror (تلوين وإكمال تلقائي) أو الكتل أو الاتنين مع بعض، والمكتبات، والمصحح (نقاط توقف/خطوة/متغيرات).
//   • التشغيل: كل متحكم في الدائرة (أونو/نانو/ATtiny85) بيترجم في البرنامج (arduino-cli) ← المحرك المشترك (ardu-engine.js)
//     بيشغّلهم مع الحلّال التناظري والقطع، والشاشة التسلسلية والراسم لكل لوحة.
import { Apps } from "./sci-apps.js";
import { Uno, parseHex } from "./ardu-sim.js";
import { Circuit, partThumb } from "./ardu-circuit.js";
import { PARTS, CATEGORIES, BASIC, PALETTE, WIRE_COLORS, IR_KEYS, isBB } from "./ardu-parts.js";
import { Engine } from "./ardu-engine.js";
import { createBlocks } from "./ardu-blocks.js";
import { instrument, globalTypes, formatVar } from "./ardu-debug.js";
import { schematic, bom, bomCsv } from "./ardu-schematic.js";
import { PROJECTS, projectState } from "./ardu-projects.js";
import { ToolStore, hash } from "./tool-store.js";

/** بصمة المشروع (للمقارنة: اتغيّر من ساعة الفتح ولا لأ) */
const projSig = s => hash(JSON.stringify([s.code ?? "", s.circuit ?? null, s.blocks ?? null, s.mode || "code", s.codes ?? null]));
const CAP_W = (w, hh) => Math.min(940, w * 0.85, 620 * w / hh);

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
const loadScript = (src, global) => new Promise((res, rej) => {
  if (window[global]) return res(window[global]);
  const s = document.createElement("script");
  s.src = src; s.onload = () => res(window[global]); s.onerror = () => rej(new Error("تعذّر تحميل رسوم القطع"));
  document.head.appendChild(s);
});
const AR_DIG = "٠١٢٣٤٥٦٧٨٩";
const arNum = n => String(n).replace(/\d/g, d => AR_DIG[d]);
const clamp = (v, a, b) => Math.max(a, Math.min(b, v));
const store = {
  get(k) { try { return localStorage.getItem("masar.ardu." + k); } catch { return null; } },
  set(k, v) { try { localStorage.setItem("masar.ardu." + k, v); } catch { } },
};
const download = (name, data, type) => {
  const url = typeof data === "string" && data.startsWith("data:") ? data : URL.createObjectURL(new Blob([data], { type }));
  const a = h("a", { href: url, download: name }); document.body.append(a); a.click(); a.remove();
  if (!url.startsWith("data:")) setTimeout(() => URL.revokeObjectURL(url), 5000);
};
const safeName = s => (String(s || "").replace(/[\\/:*?"<>|]+/g, " ").trim() || "مشروع-أردوينو").slice(0, 60);

export const BLINK = `// وميض اللمبة المدمجة في اللوحة (الطرف 13)
void setup() {
  pinMode(13, OUTPUT);
  Serial.begin(9600);
  Serial.println("بدأ البرنامج");
}

void loop() {
  digitalWrite(13, HIGH);   // تشغيل
  delay(500);
  digitalWrite(13, LOW);    // إطفاء
  delay(500);
  Serial.println("tick");
}
`;
const BLINK_TINY = `// وميض ليد على الطرف PB0 (الرجل 5 في ATtiny85)
void setup() {
  pinMode(0, OUTPUT);
}

void loop() {
  digitalWrite(0, HIGH);
  delay(500);
  digitalWrite(0, LOW);
  delay(500);
}
`;
const defaultCode = board => board === "attiny85" ? BLINK_TINY : BLINK;
const SHORT = { uno: "أونو", nano: "نانو", attiny85: "ATtiny85" };
const MODES = [["blocks", "الكتل"], ["both", "الكتل + النص"], ["code", "النص"]];
const PLOT_COLORS = ["#4dabf7", "#ff6b6b", "#51cf66", "#fcc419", "#cc5de8", "#ff922b"];

// ---------------------------------------------------------------- تلوين الكود (للكود المولَّد من الكتل ولصورة السبورة)
const KW = new Set("void int long float double char bool boolean byte word short unsigned signed const static volatile if else for while do switch case default break continue return true false struct class new delete sizeof String uint8_t uint16_t uint32_t int8_t int16_t int32_t".split(" "));
const CONST = new Set("HIGH LOW INPUT OUTPUT INPUT_PULLUP LED_BUILTIN A0 A1 A2 A3 A4 A5 PI".split(" "));
const FN = new Set("setup loop pinMode digitalWrite digitalRead analogWrite analogRead delay delayMicroseconds millis micros tone noTone map constrain random randomSeed abs min max pow sqrt sin cos pulseIn shiftOut attach write read print println begin available setCursor clear".split(" "));
const esc = s => s.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
export function highlight(code) {
  const rx = /(\/\/[^\n]*|\/\*[\s\S]*?(?:\*\/|$))|("(?:[^"\\\n]|\\.)*"?|'(?:[^'\\\n]|\\.)*'?)|(^[ \t]*#\w+[^\n]*)|(\b\d+(?:\.\d+)?\b|\b0x[0-9a-fA-F]+\b)|([A-Za-z_]\w*)/gm;
  let out = "", last = 0, m;
  while ((m = rx.exec(code))) {
    out += esc(code.slice(last, m.index)); last = rx.lastIndex;
    const t = esc(m[0]);
    if (m[1]) out += `<i class="c">${t}</i>`;
    else if (m[2]) out += `<i class="s">${t}</i>`;
    else if (m[3]) out += `<i class="p">${t}</i>`;
    else if (m[4]) out += `<i class="n">${t}</i>`;
    else out += KW.has(m[0]) ? `<i class="k">${t}</i>` : CONST.has(m[0]) ? `<i class="n">${t}</i>` : FN.has(m[0]) ? `<i class="f">${t}</i>` : t;
  }
  return out + esc(code.slice(last)) + "\n";
}
/** الكود كـ SVG ملوّن (لصورة السبورة) */
const HL_FILL = { c: "#6a9955", s: "#ce9178", p: "#c586c0", n: "#b5cea8", k: "#569cd6", f: "#dcdcaa" };
function codeSvg(code, maxLines = 44) {
  let lines = code.replace(/\t/g, "  ").replace(/\s+$/, "").split("\n");
  if (lines.length > maxLines) lines = [...lines.slice(0, maxLines - 1), "…"];
  const LH = 17, CW = 7.3, w = Math.min(600, Math.max(260, Math.max(...lines.map(l => l.length)) * CW + 56)), hh = lines.length * LH + 20;
  let s = `<rect width="${w}" height="${hh}" rx="10" fill="#1e1f22"/>`;
  lines.forEach((l, i) => {
    const body = highlight(l).replace(/\n$/, "").replace(/<i class="(\w)">/g, (m, k) => `<tspan style="fill:${HL_FILL[k] || "#d4d4d4"}">`).replace(/<\/i>/g, "</tspan>");
    s += `<text x="34" y="${16 + i * LH}" style="font: 12.5px Consolas, 'Cascadia Mono', monospace; fill: #d4d4d4; white-space: pre" xml:space="preserve" direction="ltr">${body}</text>`;
    s += `<text x="26" y="${16 + i * LH}" style="font: 11px Consolas, monospace; fill: #6c727a" text-anchor="end">${i + 1}</text>`;
  });
  return { svg: s, w, h: hh };
}

/** سحب الحدود (تغيير عرض لوحة أو ارتفاع جزء) */
function dragSize(handle, get, set, axis = "x", sign = 1) {
  handle.addEventListener("pointerdown", e => {
    e.preventDefault(); handle.setPointerCapture(e.pointerId);
    const s0 = axis === "x" ? e.clientX : e.clientY, v0 = get();
    const mv = ev => set(v0 + ((axis === "x" ? ev.clientX : ev.clientY) - s0) * sign);
    const up = () => { handle.removeEventListener("pointermove", mv); handle.removeEventListener("pointerup", up); handle.classList.remove("on"); };
    handle.classList.add("on");
    handle.addEventListener("pointermove", mv); handle.addEventListener("pointerup", up);
  });
}

export const Ardu = {
  sci: null, pending: new Map(), seq: 0, uno: null, ui: null, hex: null, engine: null,
  Uno, parseHex, PROJECTS,
  cache: new Map(),
  init(sci) { this.sci = sci; },

  /** ترجمة الكود في البرنامج (من غير نت) ← { ok, hex, problems[{line,col,kind,msg,orig}], flash, flashMax, ram, ramMax, error, ms, vars } */
  compile(code, board = "uno") {
    const id = "a" + (++this.seq);
    return new Promise(res => {
      this.pending.set(id, res);
      if (!window.chrome?.webview && !window.__ARDU_FAKE) { this.pending.delete(id); res({ ok: false, problems: [], error: "المحاكي يعمل داخل «مسار» فقط." }); return; }
      this.sci.post({ t: "ardu", id, code, name: board, board });
    });
  },
  /** البرنامج بيرد هنا (masar.arduResult) */
  result(id, r) { const f = this.pending.get(id); this.pending.delete(id); f?.(r); },

  isOpen() { return !!this.ui && Apps.win === this.ui.win; },
  cmd(name) { const s = this.sci; if (!s) return; if (s.cmd) s.cmd(name); else s.post?.({ t: "cmd", name }); },

  /** مشروع جاهز (من تبويب «حاسب» أو معرض الأمثلة) */
  openProject(id) { const p = PROJECTS.find(x => x.id === id); return p ? this.open(projectState(p)) : null; },

  // ================================================================ فتح النافذة
  async open(state = {}, edit = null) {
    await loadScript("lib/sci/wokwi/wokwi-elements.bundle.min.js", "elements");
    const CM = await import("./ardu-code.js");
    // الحفظ التلقائي: لكل سبورة مفتاح، ولكل عنصر مفتوح من السبورة مفتاح (تعديلات لسه ماتحفظتش فيه)
    const docKey = "ardu:board:" + (this.sci?.docId || "none"), itemKey = edit ? "ardu:item:" + edit.id : null;
    const itemBase = edit ? projSig(state) : null;
    let restored = false;
    if (edit) {
      const r = await ToolStore.get(itemKey);
      if (r?.data && r.base === itemBase) { state = { ...state, ...r.data }; restored = true; }
    } else if (state.code == null && state.circuit == null) {
      const r = await ToolStore.get(docKey);
      if (r?.data) { state = { ...r.data, mode: state.mode && state.mode !== "code" ? state.mode : r.data.mode }; restored = true; }
    }
    clearTimeout(this._asave);
    const ctx = { key: null, base: null, openSig: null, savedSig: null };

    // ---------------------------------------------------------- الدائرة
    const circ = new Circuit({
      onChange: () => { this.autosave(); this.boardsChanged(); this.refreshView(); },
      onSel: () => this.inspect(),
      onWarn: list => this.showWarn(list),
      onReset: p => this.reset(p),
      now: () => this.engine?.t ?? 0,
      onPartClick: () => this.inspect(),
      onEditPart: p => { this.inspect(); setTimeout(() => this.ui?.insp.querySelector("textarea")?.focus(), 0); },
      onRemote: (p, key) => this.remote(key),
      pinInfo: (p, pin) => this.pinInfo(p, pin),
      onView: v => { if (this.ui) this.ui.zoomOut.textContent = arNum(Math.round(v.k * 100)) + "٪"; },
    });

    // ---------------------------------------------------------- شريط الأدوات
    const tbtn = (icon, title, f, cls = "") => h("button", { cls: "ard-tbtn " + cls, title, "aria-label": title, onclick: f }, icon);
    const colorBtn = h("button", { cls: "ard-tbtn ard-colorbtn", title: "لون السلك المحدد (أو الأسلاك الجديدة) — الأرقام 0–9", "aria-label": "لون السلك", onclick: e => this.colorMenu(e.currentTarget) }, h("i", { cls: "ard-swatch" }));
    const viewBtns = [["circuit", "⚡", "الدائرة"], ["schematic", "⌁", "المخطط"], ["bom", "☰", "قائمة القطع"]].map(([v, i, t]) =>
      h("button", { cls: "ard-seg", "data-view": v, title: t, onclick: () => this.setView(v) }, h("span", { cls: "ic" }, i), h("span", {}, t)));
    const sideBtns = [["parts", "🧩", "القطع"], ["code", "</>", "الكود"]].map(([v, i, t]) =>
      h("button", { cls: "ard-seg", "data-side": v, title: v === "code" ? "الكود (Ctrl+E)" : "لوحة القطع", onclick: () => this.setSide(this.side === v ? null : v) }, h("span", { cls: "ic" }, i), h("span", {}, t)));
    const editTools = h("div", { cls: "ard-tgroup" },
      tbtn("⟳", "تدوير 90° (R)", () => circ.rotateSel(90)), tbtn("⇋", "قلب أفقي (H)", () => circ.flipSel()), tbtn("🗑", "حذف (Delete)", () => circ.deleteSel()),
      h("i", { cls: "ard-tsep" }),
      tbtn("↶", "تراجع (Ctrl+Z)", () => circ.undo()), tbtn("↷", "إعادة (Ctrl+Y)", () => circ.redo()),
      h("i", { cls: "ard-tsep" }),
      tbtn("🗒", "ملاحظة نصية (N)", () => { if (!this.engine) circ.addNote(); }), tbtn("👁", "إظهار الملاحظات وإخفاؤها", () => circ.root.classList.toggle("ard-nonotes")),
      h("i", { cls: "ard-tsep" }), colorBtn);
    const toolbar = h("div", { cls: "ard-tb" }, editTools,
      h("div", { cls: "ard-tgroup ard-views", role: "tablist" }, viewBtns),
      h("div", { cls: "ard-tgroup" },
        tbtn("⋯", "المزيد: الأمثلة، التصدير والاستيراد", e => this.moreMenu(e.currentTarget)),
        h("div", { cls: "ard-sidesel" }, sideBtns)));

    // ---------------------------------------------------------- مساحة الدائرة + المفتش + التكبير
    const insp = h("div", { cls: "ard-insp", hidden: true, role: "region", "aria-label": "خصائص القطعة" });
    const zoomOut = h("span", { cls: "ard-zoomv" }, "١٠٠٪");
    const zoom = h("div", { cls: "ard-zoom" },
      tbtn("⤢", "ملاءمة الدائرة للمساحة (F)", () => circ.fit()), tbtn("−", "تصغير (-)", () => circ.zoom(1 / 1.25)), zoomOut, tbtn("+", "تكبير (+)", () => circ.zoom(1.25)));
    const warnBox = h("div", { cls: "ard-warn", "aria-live": "polite" });
    const stat = h("div", { cls: "ard-stat" });
    const schemHost = h("div", { cls: "ard-schem", hidden: true });
    const bomHost = h("div", { cls: "ard-bom", hidden: true });
    const canvas = h("div", { cls: "ard-canvas" }, circ.root, schemHost, bomHost, insp, zoom, warnBox, stat);
    // إسقاط قطعة من اللوحة على الدائرة
    canvas.addEventListener("dragover", e => { if (e.dataTransfer.types.includes("text/x-ardu-part")) { e.preventDefault(); e.dataTransfer.dropEffect = "copy"; } });
    canvas.addEventListener("drop", e => {
      const t = e.dataTransfer.getData("text/x-ardu-part"); if (!t) return;
      e.preventDefault();
      const r = circ.root.getBoundingClientRect(), v = circ.view;
      this.addPart(t, (e.clientX - r.left - v.x) / v.k, (e.clientY - r.top - v.y) / v.k);
    });

    // ---------------------------------------------------------- لوحة القطع
    const cat = h("select", { cls: "ard-cat", "aria-label": "فئة القطع", onchange: () => { store.set("cat", cat.value); this.fillParts(); } },
      h("option", { value: "basic" }, "الأساسية"), h("option", { value: "all" }, "كل القطع"),
      CATEGORIES.filter(([k]) => k !== "basic").map(([k, t]) => h("option", { value: k }, t)));
    cat.value = store.get("cat") || "basic";
    const search = h("input", { cls: "ard-search", type: "search", placeholder: "ابحث عن قطعة…", "aria-label": "ابحث عن قطعة", oninput: () => this.fillParts() });
    const pgrid = h("div", { cls: "ard-pgrid", role: "list", "aria-label": "القطع" });
    const partsPane = h("div", { cls: "ard-pane ard-partsp" }, h("div", { cls: "ard-phead" }, h("b", {}, "القطع"), cat, search), pgrid,
      h("div", { cls: "ard-phint" }, "اسحب القطعة إلى مساحة العمل أو انقر عليها. لتوصيل سلك: انقر طرفًا ثم طرفًا آخر."));

    // ---------------------------------------------------------- لوحة الكود
    const modeSel = h("select", { cls: "ard-mode", "aria-label": "طريقة البرمجة", onchange: () => this.setMode(modeSel.value) }, MODES.map(([v, t]) => h("option", { value: v }, t)));
    const boardSel = h("select", { cls: "ard-boardsel", "aria-label": "اللوحة", hidden: true, onchange: () => this.selectBoard(boardSel.value) });
    const btnLibs = h("button", { cls: "ard-cbtn", title: "المكتبات", onclick: e => this.libsMenu(e.currentTarget) }, "📚 المكتبات");
    const btnIno = h("button", { cls: "ard-cbtn", title: "تنزيل الكود كملف ‎.ino", onclick: () => this.downloadIno() }, "⤓");
    const btnDbg = h("button", { cls: "ard-cbtn", title: "المصحح: نقاط التوقف والتنفيذ خطوة بخطوة وقيم المتغيرات", "aria-pressed": "false", onclick: () => this.toggleDebug() }, "🐞");
    const edHost = h("div", { cls: "ard-ed" });
    const blkHost = h("div", { cls: "ard-blk", dir: "ltr" });
    const blkCode = h("pre", { cls: "ard-blkcode", dir: "ltr", "aria-label": "الكود المولَّد من الكتل" });
    const blkWrap = h("div", { cls: "ard-blkwrap", hidden: true }, blkHost, h("div", { cls: "ard-blkside" }, blkCode));
    const probs = h("div", { cls: "ard-probs", "aria-live": "polite" });
    // المصحح
    const dbgState = h("span", { cls: "ard-dbgst" }, "انقر رقم السطر لوضع نقطة توقف.");
    const dbgBtn = (t, title, f) => h("button", { cls: "ard-cbtn", title, onclick: f, disabled: true }, t);
    const bCont = dbgBtn("▶", "متابعة (F8)", () => this.dbgContinue()), bStep = dbgBtn("⤵", "السطر التالي (F10)", () => this.dbgStep()), bPause = dbgBtn("⏸", "إيقاف مؤقت عند السطر التالي", () => this.dbgPause());
    const vars = h("table", { cls: "ard-vars" });
    const dbg = h("div", { cls: "ard-dbg", hidden: true }, h("div", { cls: "ard-dbgbar" }, bCont, bStep, bPause, dbgState,
      h("button", { cls: "ard-cbtn", title: "إزالة كل نقاط التوقف", onclick: () => { this.editor.setBreakpoints([]); this.saveBps(); } }, "⌫")), h("div", { cls: "ard-varsw" }, vars));
    // الشاشة التسلسلية والراسم
    const serTabs = h("div", { cls: "ard-sertabs" });
    const ser = h("pre", { cls: "ard-ser", "aria-label": "الشاشة التسلسلية", tabindex: "0", dir: "ltr" });
    const plot = h("canvas", { cls: "ard-plot", hidden: true, "aria-label": "الراسم التسلسلي" });
    const sin = h("input", { cls: "ard-sin", dir: "auto", placeholder: "نص يُرسل إلى اللوحة…", "aria-label": "نص يُرسل إلى اللوحة",
      onkeydown: e => { if (e.key === "Enter") { e.preventDefault(); send(); } } });
    const auto = h("input", { type: "checkbox", checked: true });
    const baud = h("span", { cls: "ard-baud" });
    const btnPlot = h("button", { cls: "ard-cbtn", title: "الراسم: رسم الأرقام التي تطبعها اللوحة", "aria-pressed": "false", onclick: () => this.togglePlot() }, "📈");
    const serHead = h("div", { cls: "ard-serh" },
      h("button", { cls: "ard-cbtn ard-sercol", title: "إظهار الشاشة التسلسلية وإخفاؤها", onclick: () => this.toggleSerial() }, "▾"),
      h("b", {}, "الشاشة التسلسلية"), serTabs, baud,
      h("label", { cls: "ard-auto" }, auto, " تمرير تلقائي"), btnPlot,
      h("button", { cls: "ard-cbtn", title: "مسح", onclick: () => this.clearSerial() }, "مسح"));
    const send = () => {
      const m = this.serMcu(); if (!m || !sin.value) return;
      m.serialWrite(sin.value + "\n"); this.rxAt = performance.now(); sin.value = "";
    };
    const serSize = h("div", { cls: "ard-hsplit", title: "اسحب لتغيير الارتفاع" });
    const serial = h("div", { cls: "ard-serial" }, serSize, serHead, h("div", { cls: "ard-serbody" }, ser, plot),
      h("div", { cls: "ard-sinrow" }, sin, h("button", { cls: "ard-cbtn", onclick: send }, "إرسال")));
    const codePane = h("div", { cls: "ard-pane ard-codep" },
      h("div", { cls: "ard-chead" }, modeSel, boardSel, h("span", { cls: "ard-fill" }), btnLibs, btnIno, btnDbg),
      h("div", { cls: "ard-cbody" }, edHost, blkWrap), probs, dbg, serial);

    const split = h("div", { cls: "ard-vsplit", title: "اسحب لتغيير العرض", role: "separator" });
    const side = h("div", { cls: "ard-side" }, partsPane, codePane);
    const main = h("div", { cls: "ard-main" }, canvas, split, side);
    const body = h("div", { cls: "ard-app" }, toolbar, main);
    // Esc جوه النافذة للأدوات (إلغاء السلك/التحديد)، مش لقفلها
    body.addEventListener("keydown", e => {
      if (e.key === "Escape") e.preventDefault();
      if (e.key === "F8" && this.dbgOn) { e.preventDefault(); this.dbgContinue(); }
      if (e.key === "F10" && this.dbgOn) { e.preventDefault(); this.dbgStep(); }
      if ((e.ctrlKey || e.metaKey) && (e.key === "e" || e.key === "E")) { e.preventDefault(); this.setSide(this.side === "code" ? "parts" : "code"); }
    });

    // ---------------------------------------------------------- أزرار العنوان
    const btnRun = h("button", { cls: "pri ard-run", title: "ترجمة وبدء المحاكاة (Ctrl+Enter)", onclick: () => this.engine ? this.stop() : this.run() }, "▶ بدء المحاكاة");
    const btnReset = h("button", { title: "إعادة تشغيل اللوحات من البداية", onclick: () => this.reset(), disabled: true }, "↺");
    const btnCap = h("button", { title: "ضع صورة الدائرة والكود على صفحة السبورة (انقر عليها مرتين لاحقًا لفتح المشروع من جديد)", onclick: () => this.capture() }, edit ? "⤓ حدّث الصورة على السبورة" : "⤓ التقط إلى السبورة");
    const btnFull = h("button", { cls: "ard-full", title: "ملء الشاشة (F11)", onclick: () => this.setFull(!this.full) }, "⛶");
    const win = Apps.frame(state.title ? "محاكي أردوينو — " + state.title : "محاكي أردوينو", "💻", [btnRun, btnReset, btnCap, btnFull], body,
      "المحاكاة: avr8js (MIT) — رسوم القطع: wokwi-elements (MIT) — المحرر: CodeMirror (MIT) — الكتل: Blockly (Apache-2.0) — الترجمة بدون إنترنت: arduino-cli و avr-gcc (GPL) ونواة أردوينو (LGPL)");
    win.classList.add("ard-win");
    this.circuit = circ; this.mode = null; this.blocks = null; this.editor = null; this._opening = true;

    const ui = this.ui = { win, body, main, canvas, side, split, partsPane, codePane, circ, insp, zoom, zoomOut, warnBox, stat, schemHost, bomHost, cat, search, pgrid,
      modeSel, boardSel, btnDbg, edHost, blkWrap, blkHost, blkCode, probs, dbg, dbgState, bCont, bStep, bPause, vars, serial, serTabs, ser, plot, sin, auto, baud, btnPlot,
      btnRun, btnReset, btnFull, colorBtn, viewBtns, sideBtns };
    Object.defineProperty(ui, "board", { get: () => circ.parts.get("uno")?.w || [...circ.parts.values()].find(p => PARTS[p.type].mcu && p.w)?.w || {} });

    // ---------------------------------------------------------- الحالة: الكود لكل لوحة
    this.edit = edit; this.title = state.title || "";
    this.codes = {};
    for (const [id, c] of Object.entries(state.codes || {})) this.codes[id] = { code: c.code ?? "", mode: c.mode || "code", blocks: c.blocks ?? null, gen: c.gen ?? null, bps: c.bps || [] };
    await circ.load(state.circuit || null);
    if (state.plug?.length) {
      const bb = [...circ.parts.values()].find(p => isBB(p.type));
      for (const [id, pin, hole] of state.plug) { const at = circ.holeAt(bb?.id || "bb1", hole); if (at) circ.moveTo(id, pin, ...at); }
      circ.changed(false);
    }
    const main0 = this.mainId();
    if (main0 && !this.codes[main0]) this.codes[main0] = { code: state.code ?? defaultCode(this.boardOf(main0)), mode: state.mode || store.get("mode") || "code", blocks: state.blocks ?? null, bps: [] };
    if (!main0) this.codes._ = { code: state.code ?? BLINK, mode: state.mode || "code", blocks: state.blocks ?? null, bps: [] };
    this.cur = main0 || "_";
    this.ser = new Map(); this.serSel = null; this.plotData = null; this.dbgOn = false; this.dbg = { step: false, at: null };
    this.view = "circuit"; this.full = false;

    const cs = this.codes[this.cur];
    this.editor = CM.createEditor(edHost, { doc: cs.code, onChange: () => { if (this.ui === ui) { this.clearProblems(); this.autosave(); } }, onRun: () => this.run(), onBp: () => this.saveBps() });
    this.editor.setBreakpoints(cs.bps || []);
    this.LIBS = CM.LIBS; this._opening = false;
    ui.cm = this.editor;
    // للتوافق (فحوص قديمة): ui.ta ← المحرر
    ui.ta = { get value() { return Ardu.editor.value; }, set value(v) { Ardu.editor.value = v; }, dispatchEvent() { }, focus() { Ardu.editor.focus(); } };

    // ---------------------------------------------------------- المقاسات
    const sideW = () => side.getBoundingClientRect().width;
    const setSideW = w => { const max = Math.max(320, main.clientWidth - 260); const v = clamp(w, 300, max); side.style.width = v + "px"; store.set("sideW", String(Math.round(v))); this.blocks?.resize(); };
    side.style.width = (+store.get("sideW") || 480) + "px";
    dragSize(split, sideW, setSideW, "x", -1);
    const serH = () => ser.parentElement.getBoundingClientRect().height;
    const setSerH = v => { const hh = clamp(v, 60, Math.max(80, codePane.clientHeight - 160)); ser.parentElement.style.height = hh + "px"; store.set("serH", String(Math.round(hh))); this.drawPlot(true); };
    ser.parentElement.style.height = (+store.get("serH") || 150) + "px";
    dragSize(serSize, serH, setSerH, "y", -1);
    if (store.get("serOpen") === "0") serial.classList.add("closed");

    let fitted = false;
    const ro = new ResizeObserver(() => { if (!fitted && circ.root.clientWidth > 50) { fitted = true; if (!state.circuit?.view) circ.fit(); } if (this.plotOn) this.drawPlot(true); this.blocks?.resize(); });
    ro.observe(circ.root); ro.observe(side);
    this.fillParts();
    this.boardsChanged();
    this.setSide(store.get("side") === "parts" ? "parts" : store.get("side") === "none" ? null : "code");
    this.setView("circuit");
    this.inspect();
    await this.setMode(cs.mode);
    this.serTabsFill();
    ctx.openSig = projSig(this.snapshot());
    clearTimeout(this._asave); ctx.key = edit ? itemKey : docKey; this.ctx = ctx;
    ctx.base = itemBase;
    if (store.get("full") !== "0") this.setFull(true);

    // الإغلاق (أو فتح نافذة جديدة فوقها، أو تغيير الملف المفتوح، أو قفل البرنامج): بننضّف النافذة دي بس.
    // لو مفتوحة من عنصر على السبورة واتعدّلت: الصورة والمشروع على السبورة يتحدّثوا لوحدهم.
    Apps.cleanup = () => {
      ro.disconnect();
      let p = null;
      if (this.ui === ui) {
        clearTimeout(this._asave);
        const snap = this.snapshot(), sig = projSig(snap);
        if (edit && ctx.openSig && sig !== ctx.openSig && sig !== ctx.savedSig) {
          const { url, src } = this.renderCapture();
          p = Apps.store(src, url, edit, CAP_W, false)
            .then(it => it ? ToolStore.del(itemKey) : ToolStore.set(docKey, { data: snap }))
            .catch(() => ToolStore.set(itemKey, { base: itemBase, data: snap }));
        } else if (ctx.key && sig !== ctx.openSig && sig !== ctx.savedSig) p = this.writeSave(snap, ctx);
        this.stop(true);
        if (this.full) { this.cmd("full-off"); this.full = false; }
        this.closeMenus();
        this.ui = null;
      }
      if (this.blocks && this.blocksOf === ui) { try { this.blocks.dispose(); } catch { } this.blocks = null; }
      try { this.editor?.destroy(); } catch { }
      if (this.circuit === circ) this.circuit = null;
      return p;
    };
    this.say(restored ? (edit ? "استُعيدت تعديلات لم تُحفظ في السبورة." : "استُعيد آخر عمل على هذه السبورة.") : "اكتب الكود ثم اضغط «بدء المحاكاة». الترجمة تتم على هذا الجهاز بدون إنترنت.", restored ? "ok" : "");
    setTimeout(() => this.ui === ui && (this.mode === "code" ? this.editor.focus() : circ.root.focus()), 0);
    return win;
  },

  say(t, kind) { Apps.say?.(t, kind); },

  // ================================================================ اللوحات (المتحكمات) والكود لكل واحدة
  mcuParts() { return this.circuit ? [...this.circuit.parts.values()].filter(p => PARTS[p.type]?.mcu) : []; },
  mainId() { const l = this.mcuParts(); return l.find(p => p.id === "uno")?.id || l[0]?.id || null; },
  boardOf(id) { const p = this.circuit?.parts.get(id); return p ? PARTS[p.type].mcu : "uno"; },
  boardName(id) { const p = this.circuit?.parts.get(id); if (!p) return id; return p.name || this.circuit.partLabel(p); },
  /** اسم قصير للوحة (لتبويبات الشاشة التسلسلية وقائمة اللوحات) */
  boardShort(id) { const p = this.circuit?.parts.get(id); if (!p) return id; return p.name || (SHORT[PARTS[p.type].mcu] || p.type) + " " + arNum(p.id.replace(/\D/g, "") || "1"); },
  /** الكود اللي في المحرر/الكتل ← codes[cur] */
  saveCur() {
    const c = this.codes?.[this.cur]; if (!c || !this.editor) return;
    c.code = this.editor.value; c.mode = this.mode || c.mode;
    if (this.blocks && this.blocksOf === this.ui) { c.blocks = this.blocks.save(); c.gen = this.blocks.code(); }
    c.bps = this.editor.breakpoints();
  },
  saveBps() { const c = this.codes?.[this.cur]; if (c && this.editor) c.bps = this.editor.breakpoints(); this.installHooks(); this.autosave(); },
  /** القطع اتغيّرت: لوحة جديدة ← كود افتراضي لها، وقائمة اختيار اللوحة في لوحة الكود */
  boardsChanged() {
    const ui = this.ui; if (!ui || !this.codes || this._opening) return;
    const list = this.mcuParts();
    for (const p of list) if (!this.codes[p.id]) {
      // أول لوحة في دائرة كانت من غير لوحات: تاخد الكود اللي كان مكتوب
      if (this.codes._ && list.length === 1) { this.codes[p.id] = this.codes._; delete this.codes._; if (this.cur === "_") this.cur = p.id; }
      else this.codes[p.id] = { code: defaultCode(PARTS[p.type].mcu), mode: "code", blocks: null, bps: [] };
    }
    if (this.cur !== "_" && !list.some(p => p.id === this.cur) && list.length) this.selectBoard(list[0].id);
    const key = list.map(p => p.id + ":" + this.boardName(p.id)).join("|");
    if (ui.boardSel.dataset.key !== key) {
      ui.boardSel.dataset.key = key; ui.boardSel.textContent = "";
      for (const p of list) ui.boardSel.append(h("option", { value: p.id }, this.boardShort(p.id)));
      ui.boardSel.hidden = list.length < 2;
      if (list.some(p => p.id === this.cur)) ui.boardSel.value = this.cur;
      this.serTabsFill();
    }
  },
  async selectBoard(id) {
    if (id === this.cur || !this.codes[id]) return;
    this.saveCur();
    if (this.blocks) { try { this.blocks.dispose(); } catch { } this.blocks = null; }
    this.cur = id;
    const c = this.codes[id];
    this.editor.value = c.code; this.editor.setBreakpoints(c.bps || []);
    this.editor.setExec(this.dbg.at?.id === id ? this.dbg.at.line : null);
    if (this.ui) this.ui.boardSel.value = id;
    this.showProblems(this.problems?.get(id) || []);
    this.mode = null;
    await this.setMode(c.mode);
  },

  // ================================================================ طريقة البرمجة: الكتل / الكتل + النص / النص
  async setMode(mode) {
    const ui = this.ui; if (!ui) return;
    mode = mode === "blocks" || mode === "both" ? mode : "code";
    const prev = this.mode;
    // من الكتل إلى النص: الكود المولَّد بينتقل للمحرر (زي Tinkercad) — والكتل محفوظة لو رجعت لها
    if (prev && prev !== "code" && mode === "code" && this.blocks && this.blkDirty) {
      const g = this.blocks.code();
      if (g.trim() && g !== this.editor.value) { this.editor.value = g; this.say("نُقل الكود المولَّد من الكتل إلى المحرر لتعديله نصيًّا. التراجع: Ctrl+Z.", "ok"); }
    }
    this.mode = mode;
    const c = this.codes[this.cur]; if (c) c.mode = mode;
    store.set("mode", mode); this.autosave();
    ui.modeSel.value = mode;
    ui.edHost.hidden = mode !== "code"; ui.blkWrap.hidden = mode === "code";
    ui.blkWrap.classList.toggle("both", mode === "both");
    ui.win.classList.toggle("ard-blkmode", mode !== "code");
    if (mode !== "code" && (!this.blocks || this.blocksOf !== ui)) {
      try {
        this._centered = false; this.blocksOf = ui;
        this.blocks = await createBlocks(ui.blkHost, c?.blocks ?? null, api => { this.blkDirty = true; ui.blkCode.innerHTML = highlight(api.code()); this.autosave(); });
        ui.blkCode.innerHTML = highlight(this.blocks.code());
      } catch (e) { this.say(e.message, "err"); this.mode = "code"; return this.setMode("code"); }
    }
    if (prev === "code" || !prev) this.blkDirty = false;
    // الكتل محتاجة مساحة: لوحة الكود أعرض
    if (mode !== "code" && this.side === "code" && ui.side.getBoundingClientRect().width < 560) ui.side.style.width = Math.min(680, Math.max(560, ui.main.clientWidth * 0.45)) + "px";
    if (mode !== "code") setTimeout(() => { this.blocks?.resize(); if (!this._centered && this.blocks) { this._centered = true; this.blocks.ws.scrollCenter(); } }, 0);
  },
  /** الكود اللي هيتشغّل للوحة: من المحرر أو من الكتل */
  sourceOf(id) {
    if (id === this.cur) return this.mode !== "code" && this.blocks ? this.blocks.code() : this.editor.value;
    const c = this.codes[id]; if (!c) return "";
    return c.mode !== "code" && c.gen != null ? c.gen : c.code;   // لوحة تانية في وضع الكتل: الكود المولَّد اتحفظ لما اتبدّلت
  },
  source() { return this.sourceOf(this.cur); },

  // ================================================================ لوحة الكود / القطع، والعروض
  setSide(v) {
    const ui = this.ui; if (!ui) return;
    this.side = v; store.set("side", v || "none");
    ui.partsPane.hidden = v !== "parts"; ui.codePane.hidden = v !== "code";
    ui.side.hidden = !v; ui.split.hidden = !v;
    for (const b of ui.sideBtns) b.classList.toggle("on", b.dataset.side === v);
    if (v === "code") setTimeout(() => this.blocks?.resize(), 0);
  },
  setView(v) {
    const ui = this.ui; if (!ui) return;
    this.view = v;
    for (const b of ui.viewBtns) { b.classList.toggle("on", b.dataset.view === v); b.setAttribute("aria-selected", b.dataset.view === v); }
    ui.circ.root.hidden = v !== "circuit"; ui.zoom.hidden = v !== "circuit";
    ui.schemHost.hidden = v !== "schematic"; ui.bomHost.hidden = v !== "bom";
    if (v !== "circuit") ui.insp.hidden = true; else this.inspect();
    this.refreshView();
  },
  refreshView() {
    const ui = this.ui; if (!ui || this.view === "circuit") return;
    clearTimeout(this._rv);
    this._rv = setTimeout(() => {
      if (!this.ui) return;
      if (this.view === "schematic") {
        const s = schematic(ui.circ);
        ui.schemHost.textContent = "";
        const k = this.schemK || 1;
        const tools = h("div", { cls: "ard-vtools" },
          h("button", { cls: "ard-tbtn", title: "تصغير", onclick: () => { this.schemK = Math.max(0.4, k / 1.25); this.refreshView(); } }, "−"),
          h("button", { cls: "ard-tbtn", title: "تكبير", onclick: () => { this.schemK = Math.min(3, k * 1.25); this.refreshView(); } }, "+"),
          h("button", { cls: "ard-tbtn", title: "تنزيل المخطط كصورة SVG", onclick: () => download(safeName(this.title) + "-مخطط.svg", s.svg, "image/svg+xml") }, "⤓"));
        const box = h("div", { cls: "ard-schembox" });
        box.innerHTML = s.svg;
        const sv = box.querySelector("svg"); if (sv) { sv.setAttribute("width", s.w * k); sv.setAttribute("height", s.h * k); }
        ui.schemHost.append(tools, box);
      } else if (this.view === "bom") {
        const rows = bom(ui.circ);
        ui.bomHost.textContent = "";
        ui.bomHost.append(h("div", { cls: "ard-bomh" }, h("b", {}, "قائمة القطع"), h("span", {}, arNum(rows.reduce((a, r) => a + r.qty, 0)) + " قطعة"),
          h("button", { cls: "ard-cbtn", onclick: () => download(safeName(this.title) + "-القطع.csv", bomCsv(rows), "text/csv") }, "⤓ تصدير CSV")),
          h("table", { cls: "ard-bomt" }, h("thead", {}, h("tr", {}, h("th", {}, ""), h("th", {}, "الكمية"), h("th", {}, "القطعة"), h("th", {}, "القيمة/الخصائص"), h("th", {}, "المعرّفات"))),
            h("tbody", {}, rows.map(r => {
              const img = h("img", { alt: "" }); partThumb(r.type).then(u => { img.src = u; }).catch(() => { });
              return h("tr", {}, h("td", {}, img), h("td", {}, arNum(r.qty)), h("td", {}, r.name), h("td", {}, r.value || "—"), h("td", { dir: "ltr" }, r.ids.join(", ")));
            }))));
      }
    }, 60);
  },

  // ================================================================ لوحة القطع
  fillParts() {
    const ui = this.ui; if (!ui) return;
    const q = ui.search.value.trim().toLowerCase(), c = ui.cat.value;
    let list = q ? PALETTE.filter(t => (PARTS[t].name + " " + t).toLowerCase().includes(q))
      : c === "basic" ? BASIC.filter(t => PARTS[t]) : c === "all" ? PALETTE : PALETTE.filter(t => PARTS[t].cat === c);
    ui.pgrid.textContent = "";
    if (!list.length) { ui.pgrid.append(h("div", { cls: "ard-empty" }, "لا توجد قطع بهذا الاسم.")); return; }
    for (const t of list) {
      const img = h("img", { alt: "", draggable: "false" });
      const b = h("button", { cls: "ard-pal-it", role: "listitem", title: PARTS[t].name, "data-type": t, draggable: "true",
        onclick: () => this.addPart(t, null, null),
        ondragstart: e => { e.dataTransfer.setData("text/x-ardu-part", t); e.dataTransfer.effectAllowed = "copy"; if (img.complete && img.naturalWidth) e.dataTransfer.setDragImage(img, img.width / 2, img.height / 2); } },
        h("span", { cls: "ard-thumb" }, img), h("span", { cls: "ard-pname" }, PARTS[t].name));
      ui.pgrid.append(b);
      partThumb(t).then(u => { img.src = u; }).catch(() => { });
    }
  },
  async addPart(type, x, y) {
    const c = this.ui?.circ; if (!c) return;
    if (this.engine) { this.say("أوقف المحاكاة أولًا لتعديل الدائرة.", "warn"); return; }
    if (this.view !== "circuit") this.setView("circuit");
    const p = await c.addPart(type, { x: x ?? 0, y: y ?? 0 });
    if (!p) return;
    if (x != null) { p.x -= p.size[0] / 2; p.y -= p.size[1] / 2; }   // مركز القطعة عند نقطة الإسقاط
    else {
      // بالنقر: أقرب مكان فاضي لمنتصف الشاشة (من غير ما تغطي قطعة تانية)
      const r = c.root.getBoundingClientRect(), v = c.view, cx = (r.width / 2 - v.x) / v.k, cy = (r.height / 2 - v.y) / v.k;
      const boxes = [...c.parts.values()].filter(q => q !== p && !PARTS[q.type].nonElectrical).map(q => c.box(q));
      const [w, hh] = p.size, free = (x0, y0) => boxes.every(([a, b, cc, d]) => x0 + w + 12 < a || x0 - 12 > cc || y0 + hh + 12 < b || y0 - 12 > d);
      let best = [cx - w / 2, cy - hh / 2];
      search: for (let ring = 0; ring < 14; ring++) for (let k = 0; k < Math.max(1, ring * 8); k++) {
        const a = k / Math.max(1, ring * 8) * Math.PI * 2, x0 = cx - w / 2 + Math.cos(a) * ring * 40, y0 = cy - hh / 2 + Math.sin(a) * ring * 30;
        if (free(x0, y0)) { best = [x0, y0]; break search; }
      }
      [p.x, p.y] = best;
    }
    c.place(p); c.changed(false);
    c.root.focus();
  },

  // ================================================================ المفتش (خصائص القطعة/السلك، وأدوات الحساسات أثناء المحاكاة)
  inspect() {
    const ui = this.ui; if (!ui) return;
    const c = ui.circ, box = ui.insp, sel = c.selInfo();
    if (this.view !== "circuit") { box.hidden = true; return; }
    const keep = box.contains(document.activeElement) && document.activeElement.matches("input[type=text],textarea");
    if (keep && this._inspKey === JSON.stringify(sel)) return;
    this._inspKey = JSON.stringify(sel);
    box.textContent = ""; box.hidden = false;
    const btn = (t, title, f) => h("button", { cls: "ard-cbtn", title, onclick: f }, t);
    if (sel?.wire && !this.engine) {
      const w = c.wires.find(x => x.id === sel.wire);
      box.append(h("div", { cls: "ard-ih" }, h("b", {}, "سلك"), btn("🗑", "حذف السلك (Delete)", () => c.deleteSel())),
        h("div", { cls: "ard-irow" }, h("span", {}, "اللون"), h("span", { cls: "ard-swatches" }, WIRE_COLORS.map(([col, name], i) =>
          h("button", { cls: "ard-sw" + (w?.color === col ? " on" : ""), title: name + " (" + i + ")", style: { background: col }, onclick: () => c.setWireColor(sel.wire, col) })))),
        h("div", { cls: "ard-ihint" }, "انقر مرتين على السلك لإضافة انحناءة، واسحب نقط الانحناء لتعديله."));
      return;
    }
    if (sel?.multi && !this.engine) {
      box.append(h("div", { cls: "ard-ih" }, h("b", {}, `${arNum(sel.parts.length)} قطعة و${arNum(sel.wires.length)} سلك`)),
        h("div", { cls: "ard-irow" }, btn("⟳ تدوير", "R", () => c.rotateSel(90)), btn("⇋ قلب", "H", () => c.flipSel()), btn("⧉ تكرار", "Ctrl+D", async () => { c.copy(); await c.paste(); }), btn("🗑 حذف", "Delete", () => c.deleteSel())),
        sel.wires.length ? h("div", { cls: "ard-irow" }, h("span", {}, "لون الأسلاك"), h("span", { cls: "ard-swatches" }, WIRE_COLORS.map(([col, name]) =>
          h("button", { cls: "ard-sw", title: name, style: { background: col }, onclick: () => c.setWireColor(sel.wires, col) })))) : null);
      return;
    }
    const p = sel?.part && c.parts.get(sel.part);
    if (!p) {
      if (this.engine) {
        const n = [...c.parts.values()].filter(q => PARTS[q.type].ctl).length;
        if (!n) { box.hidden = true; return; }
        box.append(h("div", { cls: "ard-ihint" }, "انقر على حساس لتغيير القيمة التي يقيسها."));
      } else box.hidden = true;
      return;
    }
    const def = PARTS[p.type];
    box.append(h("div", { cls: "ard-ih" }, h("b", {}, def.name), !this.engine && !def.fixed ? h("span", { cls: "ard-ibtns" },
      btn("⟳", "تدوير 90° (R)", () => c.rotateSel(90)), btn("⇋", "قلب (H)", () => c.flipSel()), btn("🗑", "حذف (Delete)", () => c.deleteSel())) : null));
    if (!this.engine) {
      if (!def.nonElectrical || def.textProp) {
        if (!def.textProp) {
          const name = h("input", { type: "text", value: p.name || c.partLabel(p), "aria-label": "الاسم",
            onchange: () => { c.setName(p.id, name.value.trim() === c.partLabel({ ...p, name: "" }) ? "" : name.value.trim()); this.boardsChanged(); } });
          box.append(h("label", { cls: "ard-irow" }, h("span", {}, "الاسم"), name));
        }
      }
      for (const [k, [label, list]] of Object.entries(def.opts || {})) {
        const s = h("select", { "aria-label": label, onchange: () => c.setProp(p.id, k, s.value) }, list.map(([v, t]) => h("option", { value: v, selected: String(p.props[k]) === String(v) }, t)));
        box.append(h("label", { cls: "ard-irow" }, h("span", {}, label), s));
      }
      if (def.textProp) {
        const ta = h("textarea", { rows: 3, dir: "auto", "aria-label": "النص", oninput: () => { clearTimeout(this._nt); this._nt = setTimeout(() => c.setProp(p.id, def.textProp, ta.value), 400); } });
        ta.value = p.props[def.textProp] ?? "";
        box.append(h("label", { cls: "ard-irow col" }, h("span", {}, "النص"), ta));
      }
      if (def.mcu) box.append(h("div", { cls: "ard-irow" }, btn("</> كود هذه اللوحة", "", () => { this.setSide("code"); this.selectBoard(p.id); })));
    }
    // أدوات التحكم (حساسات): أثناء المحاكاة، وقبلها كقيمة ابتدائية
    for (const ct of def.ctl || []) {
      if (ct.button) { box.append(h("div", { cls: "ard-irow" }, btn("🚶 " + ct.label, "", () => c.motion(p.id)))); continue; }
      if (ct.toggle) {
        const cb = h("input", { type: "checkbox", checked: !!p.st[ct.k], onchange: () => c.setCtl(p.id, cb.checked ? 1 : 0, ct.k) });
        box.append(h("label", { cls: "ard-irow" }, cb, h("span", {}, ct.label)));
        continue;
      }
      const toPos = v => ct.log ? Math.round(Math.log10(v / ct.min) / Math.log10(ct.max / ct.min) * 1000) : v;
      const fromPos = x => ct.log ? Math.round(ct.min * Math.pow(ct.max / ct.min, x / 1000)) : +x;
      const out = h("output", {});
      const show = v => { out.textContent = arNum(+(+v).toFixed(2)) + " " + ct.unit; };
      const r = h("input", { type: "range", min: ct.log ? 0 : ct.min, max: ct.log ? 1000 : ct.max, step: ct.log ? 1 : ct.step, value: toPos(p.st[ct.k] ?? ct.def), "aria-label": ct.label,
        oninput: () => { const v = fromPos(r.value); c.setCtl(p.id, v, ct.k); show(v); } });
      show(p.st[ct.k] ?? ct.def);
      box.append(h("div", { cls: "ard-irow ctl" }, h("span", {}, ct.label), r, out));
    }
    if (p.type === "ir-remote" && this.engine) box.append(h("div", { cls: "ard-ihint" }, "اضغط أزرار الريموت؛ يستقبلها حساس الأشعة تحت الحمراء في الدائرة."));
    if (!box.childElementCount) box.hidden = true;
  },
  /** ريموت IR: كل مستقبل في الدائرة بيستقبل الزر */
  remote(key) {
    const cmd = IR_KEYS[key]; if (cmd == null || !this.engine) return;
    for (const p of this.circuit.parts.values()) p.st.irSend?.(0x00, cmd);
  },
  pinInfo(p, pin) {
    const E = this.engine; if (!E || !p.nets || p.nets[pin] == null) return null;
    const v = E.netV[p.nets[pin]];
    return isFinite(v) ? "الجهد " + arNum(v.toFixed(2)) + " V" : null;
  },
  showWarn(list) {
    const ui = this.ui; if (!ui) return;
    ui.warnBox.textContent = "";
    const seen = new Set();
    for (const w of list) {
      const t = (w.id ? this.circuit.partLabel(this.circuit.parts.get(w.id) || { type: "note", id: w.id }) + ": " : "") + w.msg;
      if (seen.has(t)) continue; seen.add(t);
      ui.warnBox.append(h("button", { cls: "ard-wi", onclick: () => w.id && this.circuit.select({ parts: [w.id] }) }, "⚠ " + t));
      if (seen.size >= 4) break;
    }
  },

  // ================================================================ القوائم المنبثقة
  closeMenus() { this._menu?.remove(); this._menu = null; document.removeEventListener("pointerdown", this._menuOff, true); },
  popup(anchor, content, cls = "") {
    this.closeMenus();
    const m = h("div", { cls: "ard-menu " + cls, role: "menu" }, content);
    this.ui.win.append(m);
    const r = anchor.getBoundingClientRect(), W = this.ui.win.getBoundingClientRect();
    m.style.top = (r.bottom - W.top + 4) + "px";
    const left = Math.min(r.left - W.left, W.width - m.offsetWidth - 8);
    m.style.left = Math.max(8, left) + "px";
    this._menu = m;
    this._menuOff = e => { if (!m.contains(e.target) && e.target !== anchor && !anchor.contains(e.target)) this.closeMenus(); };
    setTimeout(() => document.addEventListener("pointerdown", this._menuOff, true), 0);
    return m;
  },
  colorMenu(anchor) {
    const c = this.ui.circ, sel = c.selInfo();
    const ids = sel?.wire ? [sel.wire] : sel?.multi ? sel.wires : [];
    this.popup(anchor, h("div", { cls: "ard-swatches big" }, WIRE_COLORS.map(([col, name], i) => h("button", { cls: "ard-sw" + (c.lastColor === col ? " on" : ""), title: name + " (" + i + ")", style: { background: col },
      onclick: () => { if (ids.length) c.setWireColor(ids, col); else c.lastColor = col; this.ui.colorBtn.querySelector("i").style.background = col; this.closeMenus(); } }))));
  },
  libsMenu(anchor) {
    const L = this.LIBS || [];
    this.popup(anchor, [h("div", { cls: "ard-mh" }, "المكتبات المتاحة (بدون إنترنت)"), ...L.map(l => h("div", { cls: "ard-lib" },
      h("div", {}, h("b", { dir: "ltr" }, l.name), h("small", { dir: "ltr" }, l.methods.slice(0, 4).map(m => m.replace(/\$\{([^}]*)\}/g, "$1")).join("  ·  "))),
      h("button", { cls: "ard-cbtn", onclick: () => { if (this.mode !== "code") this.setMode("code"); const ok = this.editor.insertLib(l); this.say(ok ? `أُضيفت مكتبة ${l.name} إلى أول الكود.` : `مكتبة ${l.name} موجودة في الكود بالفعل.`, ok ? "ok" : ""); this.closeMenus(); this.editor.focus(); } }, "تضمين")))], "ard-libs");
  },
  moreMenu(anchor) {
    const item = (icon, t, f) => h("button", { cls: "ard-mi", role: "menuitem", onclick: () => { this.closeMenus(); f(); } }, h("span", { cls: "ic" }, icon), t);
    const file = h("input", { type: "file", accept: ".json,.masar-ardu,application/json", hidden: true, onchange: () => this.importFile(file.files[0]) });
    this.popup(anchor, [
      item("📂", "الأمثلة الجاهزة…", () => this.examples()),
      h("hr"),
      item("⤓", "تصدير المشروع (ملف)", () => this.exportProject()),
      item("⤒", "استيراد مشروع من ملف…", () => file.click()),
      item("🖼", "تنزيل صورة الدائرة (PNG)", () => this.exportPng()),
      item("⤓", "تنزيل الكود (‎.ino)", () => this.downloadIno()),
      item("☰", "قائمة القطع (CSV)", () => download(safeName(this.title) + "-القطع.csv", bomCsv(bom(this.circuit)), "text/csv")),
      h("hr"),
      item("🗑", "مسح الدائرة (يبقى الأردوينو)", () => this.clearCircuit()),
      file,
    ], "ard-more");
  },
  examples() {
    const ui = this.ui; if (!ui) return;
    this.closeMenus();
    const close = () => ov.remove();
    const ORDER = ["البدايات", "الحساسات", "الشاشات والإضاءة", "المحركات والصوت", "متقدم"];
    const cats = [...new Set(PROJECTS.map(p => p.cat || "مشاريع"))].sort((a, b) => (ORDER.indexOf(a) + 99) % 99 - (ORDER.indexOf(b) + 99) % 99);
    const ov = h("div", { cls: "ard-gallery", role: "dialog", "aria-label": "الأمثلة الجاهزة", onclick: e => { if (e.target === ov) close(); } },
      h("div", { cls: "ard-galbox" },
        h("div", { cls: "ard-galh" }, h("b", {}, "الأمثلة الجاهزة"), h("span", {}, "كل مثال يفتح بالكود والدائرة جاهزين للتشغيل."), h("button", { cls: "ard-cbtn", onclick: close }, "✕")),
        h("div", { cls: "ard-galbody" }, cats.map(ct => [h("h4", {}, ct), h("div", { cls: "ard-galgrid" }, PROJECTS.filter(p => (p.cat || "مشاريع") === ct).map(p =>
          h("button", { cls: "ard-galit", "data-project": p.id, onclick: () => { close(); this.openProject(p.id); } }, h("span", { cls: "ic" }, p.icon || "💡"), h("b", {}, p.name), h("small", {}, p.sub || ""))))]))));
    ov.addEventListener("keydown", e => { if (e.key === "Escape") { e.preventDefault(); e.stopPropagation(); close(); } });
    ui.win.append(ov);
    ov.querySelector(".ard-galit")?.focus();
  },
  exportProject() {
    const s = this.snapshot();
    download(safeName(this.title) + ".masar-ardu.json", JSON.stringify({ app: "masar-arduino", v: 2, ...s }, null, 1), "application/json");
  },
  async importFile(f) {
    if (!f) return;
    try {
      const j = JSON.parse(await f.text());
      if (!j || (!j.circuit && j.code == null)) throw new Error("الملف ليس مشروع أردوينو من «مسار».");
      await this.open({ code: j.code ?? "", circuit: j.circuit || null, blocks: j.blocks ?? null, mode: j.mode || "code", title: j.title || f.name.replace(/\.(masar-ardu\.)?json$/i, ""), codes: j.codes });
      this.autosave();
      this.say("استُورد المشروع.", "ok");
    } catch (e) { this.say(e.message || "تعذّر قراءة الملف.", "err"); }
  },
  async exportPng() {
    const k = this.circuit.toSVG(), sc = 2;
    const url = "data:image/svg+xml;charset=utf-8," + encodeURIComponent(`<svg xmlns="http://www.w3.org/2000/svg" width="${k.w}" height="${k.h}" viewBox="0 0 ${k.w} ${k.h}"><rect width="100%" height="100%" fill="#f4f6f8"/>${k.svg}</svg>`);
    const im = new Image(); im.src = url;
    try { await im.decode(); } catch { this.say("تعذّر رسم الصورة.", "err"); return; }
    const cv = h("canvas"); cv.width = k.w * sc; cv.height = k.h * sc;
    const g = cv.getContext("2d"); g.scale(sc, sc); g.drawImage(im, 0, 0);
    download(safeName(this.title) + ".png", cv.toDataURL("image/png"));
  },
  downloadIno() { download(safeName(this.title || "sketch") + ".ino", this.source(), "text/plain"); },
  async clearCircuit() {
    if (this.engine) this.stop(true);
    const c = this.circuit; c.snapshot();
    for (const id of [...c.parts.keys()]) if (!PARTS[c.parts.get(id).type].mcu) c.removePart(id);
    c.changed(false);
    this.say("مُسحت القطع. للتراجع: Ctrl+Z.", "ok");
  },

  // ================================================================ الحفظ والالتقاط
  /** حالة المشروع الحالية (الكود + الدائرة + الكتل + الوضع) */
  snapshot() {
    const ui = this.ui;
    this.saveCur();
    const ids = this.mcuParts().map(p => p.id), main = this.mainId() || "_";
    const m = this.codes[main] || this.codes[this.cur] || { code: "", mode: "code", blocks: null };
    const s = { code: m.code, circuit: ui.circ.toJSON(), blocks: m.blocks ?? null, mode: m.mode, title: this.title };
    const others = ids.filter(id => id !== main && this.codes[id]);
    if (others.length) s.codes = Object.fromEntries(others.map(id => { const c = this.codes[id]; return [id, { code: c.code, mode: c.mode, blocks: c.blocks ?? null, gen: c.mode !== "code" ? c.gen ?? null : null }]; }));
    return s;
  },
  autosave() {
    const ctx = this.ctx; if (!this.ui || !ctx?.key) return;
    clearTimeout(this._asave);
    this._asave = setTimeout(() => { if (!this.ui || this.ctx !== ctx) return; const snap = this.snapshot(); if (projSig(snap) !== ctx.openSig) this.writeSave(snap, ctx); }, 1000);
  },
  writeSave(snap, ctx) { return ToolStore.set(ctx.key, ctx.base ? { base: ctx.base, data: snap } : { data: snap }); },
  /** صورة السبورة (الكود ملوّن + الدائرة بحالتها) + المشروع ← { url, src } */
  renderCapture() {
    const ui = this.ui;
    const code = this.source(), c = codeSvg(code), k = ui.circ.toSVG(), gap = 14;
    const W = c.w + gap + k.w, H = Math.max(c.h, k.h);
    const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="${W}" height="${H}" viewBox="0 0 ${W} ${H}">` +
      `<g>${c.svg}</g><rect x="${c.w + gap}" width="${k.w}" height="${k.h}" rx="10" fill="#f4f6f8"/><g transform="translate(${c.w + gap} 0)">${k.svg}</g></svg>`;
    const url = "data:image/svg+xml;charset=utf-8," + encodeURIComponent(svg);
    const snap = this.snapshot();
    const src = { app: "arduino", title: this.title, mode: snap.mode, code: snap.code, circuit: snap.circuit };
    if (snap.blocks) src.blocks = snap.blocks;
    if (snap.codes) src.codes = snap.codes;
    return { url, src };
  },
  async capture() {
    const ui = this.ui; if (!ui) return;
    const { url, src } = this.renderCapture(), sig = projSig(this.snapshot()), edit = this.edit, ctx = this.ctx;
    clearTimeout(this._asave);
    try {
      if (ctx) ctx.savedSig = sig;
      const it = await Apps.insert(src, url, edit, CAP_W);
      if (!it) { if (ctx) ctx.savedSig = null; }
      else if (edit) ToolStore.del("ardu:item:" + edit.id);
      else if (ctx?.key) this.writeSave(this.snapshot(), ctx);
    } catch (e) { if (ctx) ctx.savedSig = null; this.say(e.message || String(e), "err"); }
  },
  setFull(on) {
    if (!this.ui) return;
    this.full = !!on; store.set("full", on ? "1" : "0");
    this.cmd(on ? "full-on" : "full-off");
    this.ui.btnFull.classList.toggle("on", this.full);
    this.ui.btnFull.title = this.full ? "الخروج من ملء الشاشة (F11)" : "ملء الشاشة (F11)";
  },

  // ================================================================ الأخطاء
  clearProblems() { const ui = this.ui; if (!ui || !ui.probs.childElementCount) return; ui.probs.textContent = ""; this.editor.setProblems([]); this.problems?.delete(this.cur); },
  showProblems(list, other = []) {
    const ui = this.ui; if (!ui) return;
    ui.probs.textContent = "";
    this.editor.setProblems(list);
    for (const p of [...list, ...other]) {
      ui.probs.append(h("button", { cls: "ard-prob " + (p.kind === "warning" ? "warn" : "err"), title: p.orig || "",
        onclick: () => { if (p.board && p.board !== this.cur) this.selectBoard(p.board).then(() => this.goLine(p.line, p.col)); else this.goLine(p.line, p.col); } },
        h("b", {}, (p.boardName ? p.boardName + " — " : "") + (p.line > 0 ? "السطر " + arNum(p.line) : p.kind === "warning" ? "تنبيه" : "خطأ")),
        h("span", {}, p.msg),
        p.orig && p.orig !== p.msg ? h("small", { dir: "ltr" }, p.orig) : null));
    }
  },
  goLine(line, col = 1) { if (this.mode !== "code") this.setMode("code"); this.editor?.goLine(line, col); },

  // ================================================================ الترجمة والتشغيل
  /** ترجمة لوحة: بالمصحح (أوامر الأسطر) أولًا، ولو فشلت نرجع للكود الأصلي — والنتائج بتتخزن */
  async build(src, board) {
    const key = hash(board + "\n" + src);
    if (this.cache.has(key)) return this.cache.get(key);
    const inst = instrument(src);
    let r = inst.lines.length ? await this.compile(inst.code, board) : null;
    if (r?.ok) r = { ...r, debug: true, lines: inst.lines };
    else { r = await this.compile(src, board); if (r.ok) r = { ...r, debug: false }; }
    if (r.ok) { this.cache.set(key, r); if (this.cache.size > 24) this.cache.delete(this.cache.keys().next().value); }
    return r;
  },
  async run() {
    const ui = this.ui; if (!ui || this.busy) return;
    this.busy = true; ui.btnRun.disabled = true;
    this.stop(true);
    this.saveCur();
    // لوحة تانية في وضع الكتل: الكود المولَّد بتاعها (محفوظ عند تبديل اللوحة)
    const boards = this.mcuParts();
    this.say(boards.length ? "جارٍ ترجمة البرنامج…" : "جارٍ تشغيل الدائرة…");
    ui.probs.textContent = "";
    this.problems = new Map();
    try {
      const hexes = new Map(), info = [], other = [];
      let fail = null;
      for (const p of boards) {
        const id = p.id, src = this.sourceOf(id), board = PARTS[p.type].mcu;
        const r = await this.build(src, board);
        if (!this.ui) return;
        if (id === this.mainId()) this.last = r;
        const probs = (r.problems || []).map(q => ({ ...q, board: id, boardName: boards.length > 1 ? this.boardShort(id) : "" }));
        this.problems.set(id, probs);
        if (id !== this.cur) other.push(...probs.filter(q => q.kind !== "warning"));
        if (!r.ok) { fail ||= { id, r }; continue; }
        hexes.set(id, r.hex);
        (this.vars ||= new Map()).set(id, { list: [], types: globalTypes(src), debug: r.debug });
        const vv = this.vars.get(id); vv.list = (r.vars || []).filter(v => vv.types.has(v.name)).map(v => ({ ...v, addr: v.addr & 0xffff }));
        if (r.flashMax) info.push(`${boards.length > 1 ? this.boardShort(id) + ": " : ""}${arNum(r.flash)} بايت (${arNum(Math.round(r.flash * 100 / r.flashMax))}٪)`);
      }
      this.showProblems(this.problems.get(this.cur) || [], other);
      if (fail) {
        if (fail.id !== this.cur && boards.length > 1) await this.selectBoard(fail.id);
        this.say(fail.r.error || "توجد أخطاء في الكود. اضغط على الخطأ للانتقال إلى سطره.", "err");
        if (this.side !== "code") this.setSide("code");
        return;
      }
      this.hexes = hexes;
      this.hex = hexes.get(this.mainId()) || null;
      this.info = info.length ? "حجم البرنامج " + info.join("، ") : "";
      this.startEngine();
    } catch (e) { this.say(e.message || String(e), "err"); }
    finally { this.busy = false; if (this.ui) ui.btnRun.disabled = false; }
  },
  /** (للتوافق) تشغيل hex على اللوحة الرئيسية */
  start(hex) {
    const id = this.mainId(); if (!id) return;
    this.stop(true);
    this.hexes = new Map(this.hexes || []); this.hexes.set(id, hex); this.hex = hex;
    this.startEngine();
  },
  startEngine() {
    const ui = this.ui; if (!ui) return;
    this.stop(true);
    const c = ui.circ;
    c.setRunning(true);
    const E = this.engine = new Engine(c, { hexOf: p => this.hexes?.get(p.id) || null, onSerial: (p, b) => this.serIn(p, b) });
    try { E.build(); } catch (e) { console.error(e); this.engine = null; c.setRunning(false); this.say("تعذّر بدء المحاكاة: " + (e.message || e), "err"); return; }
    this.ser = new Map(); this.plotData = null;
    for (const m of E.mcus) { m.running = true; this.serOf(m.part.id); }
    this.uno = E.mcus.find(m => m.part.id === this.mainId()) || E.mcus[0] || null;
    this.toggles = 0;
    this.uno?.watchers.add(pin => { if (pin === 13) this.toggles++; });
    this.dbg = { step: false, at: null };
    this.installHooks();
    this.editor.setReadOnly(true);
    this.serTabsFill(); this.renderSerial(true);
    ui.win.classList.add("ard-running");
    ui.btnRun.textContent = "⏹ إيقاف المحاكاة"; ui.btnRun.title = "إيقاف المحاكاة";
    ui.btnReset.disabled = false;
    this.dbgButtons();
    this.inspect();
    this.say(E.mcus.length ? "المحاكاة تعمل. " + (this.info || "") : "المحاكاة تعمل (دائرة بدون متحكم).", "ok");
    let last = performance.now(), varsAt = 0;
    const frame = () => {
      if (this.engine !== E || !this.ui) return;
      const now = performance.now(), dt = Math.min(0.1, (now - last) / 1000); last = now;
      let r;
      try { r = E.frame(dt); } catch (e) { console.error(e); this.stop(true); this.say("توقفت المحاكاة بسبب خطأ: " + (e.message || e), "err"); return; }
      try { c.frame(r); } catch (e) { console.error(e); }
      if (r.hit) this.onHit(r.hit);
      for (const m of E.mcus) {
        const w = m.part.w; if (!w) continue;
        const s = m.sample();
        if ("led13" in w) w.led13 = (s[13]?.duty ?? 0) > 0.4;
        if ("ledPower" in w) w.ledPower = true;
        if ("ledTX" in w) w.ledTX = now - m.txAt < 60;
        if ("ledRX" in w) w.ledRX = now - (this.rxAt || 0) < 60;
      }
      this.renderSerial();
      if (this.dbgOn && now - varsAt > 250 && !E.paused) { varsAt = now; this.showVars(); }
      const t = Math.floor(E.time);
      ui.stat.textContent = `زمن المحاكاة ${arNum(String(Math.floor(t / 60)).padStart(2, "0"))}:${arNum(String(t % 60).padStart(2, "0"))}` +
        (E.paused ? " — متوقفة مؤقتًا" : E.speed < 0.95 ? ` — السرعة ${arNum(Math.round(E.speed * 100))}٪ من الحقيقية` : "");
      this.raf = requestAnimationFrame(frame);
    };
    this.raf = requestAnimationFrame(frame);
  },
  stop(quiet) {
    cancelAnimationFrame(this.raf);
    const E = this.engine; this.engine = null;
    if (E) { for (const m of E.mcus) { m.running = false; m.setLineHook(null); } try { E.stop(); } catch { } }
    const ui = this.ui;
    if (ui) {
      if (ui.circ.running) ui.circ.setRunning(false);
      for (const p of this.mcuParts()) { const w = p.w; if (!w) continue; if ("ledPower" in w) w.ledPower = false; if ("led13" in w) w.led13 = false; if ("ledTX" in w) w.ledTX = false; if ("ledRX" in w) w.ledRX = false; }
      ui.win.classList.remove("ard-running");
      ui.btnRun.textContent = "▶ بدء المحاكاة"; ui.btnRun.title = "ترجمة وبدء المحاكاة (Ctrl+Enter)";
      ui.btnReset.disabled = true;
      this.editor?.setReadOnly(false); this.editor?.setExec(null);
      this.dbg = { step: false, at: null }; this.dbgButtons();
      ui.warnBox.textContent = ""; ui.stat.textContent = "";
      this.inspect();
      if (!quiet && E) this.say("توقفت المحاكاة.");
    }
  },
  reset() { if (this.engine && this.hexes) { this.startEngine(); this.say("أُعيد تشغيل اللوحات.", "ok"); } },

  // ================================================================ الشاشة التسلسلية والراسم
  serOf(id) { let s = this.ser.get(id); if (!s) this.ser.set(id, s = { text: "", dirty: true, dec: new TextDecoder("utf-8"), line: "" }); return s; },
  serIn(p, b) {
    const s = this.serOf(p.id), ch = s.dec.decode(new Uint8Array([b]), { stream: true });
    s.text += ch; if (s.text.length > 40000) s.text = s.text.slice(-30000);
    s.dirty = true;
    if (this.plotOn && (this.serSel || this.mainId()) === p.id) {
      if (ch === "\n") { this.plotLine(s.line); s.line = ""; } else if (ch !== "\r") s.line = (s.line + ch).slice(-200);
    }
  },
  serMcu() { const id = this.serSel || this.mainId(); return this.engine?.mcus.find(m => m.part.id === id) || this.uno; },
  serTabsFill() {
    const ui = this.ui; if (!ui) return;
    const list = this.mcuParts();
    ui.serTabs.textContent = "";
    if (list.length < 2) return;
    const sel = this.serSel || this.mainId();
    for (const p of list) ui.serTabs.append(h("button", { cls: "ard-sertab" + (p.id === sel ? " on" : ""), onclick: () => { this.serSel = p.id; this.plotData = null; this.serTabsFill(); this.renderSerial(true); } }, this.boardShort(p.id)));
  },
  renderSerial(force) {
    const ui = this.ui; if (!ui) return;
    const id = this.serSel || this.mainId(), s = this.ser.get(id);
    if (s?.dirty || force) {
      if (s) s.dirty = false;
      ui.ser.textContent = s?.text || "";
      if (ui.auto.checked) ui.ser.scrollTop = ui.ser.scrollHeight;
    }
    const m = this.serMcu();
    ui.baud.textContent = m?.usart ? arNum(m.baud) + " baud" : "";
    if (this.plotOn) this.drawPlot();
  },
  clearSerial() { const s = this.ser?.get(this.serSel || this.mainId()); if (s) { s.text = ""; s.line = ""; } this.plotData = null; this.renderSerial(true); this.drawPlot(true); },
  toggleSerial() { const s = this.ui.serial; s.classList.toggle("closed"); store.set("serOpen", s.classList.contains("closed") ? "0" : "1"); },
  togglePlot() {
    const ui = this.ui; this.plotOn = !this.plotOn;
    ui.plot.hidden = !this.plotOn; ui.ser.hidden = this.plotOn;
    ui.btnPlot.setAttribute("aria-pressed", this.plotOn); ui.btnPlot.classList.toggle("on", this.plotOn);
    if (this.plotOn) {
      // الأرقام اللي اتطبعت قبل كده
      this.plotData = null;
      const s = this.ser.get(this.serSel || this.mainId());
      if (s) for (const l of s.text.split("\n").slice(-400)) this.plotLine(l);
      this.drawPlot(true);
    }
  },
  /** سطر من الشاشة التسلسلية ← نقط (كل رقم في السطر سلسلة لوحده، والتسميات «اسم:قيمة» بتتحفظ) */
  plotLine(line) {
    const nums = [], names = [];
    const rx = /(?:([A-Za-z؀-ۿ_][\w؀-ۿ ]*?)\s*[:=]\s*)?(-?\d+(?:\.\d+)?(?:[eE][-+]?\d+)?)/g;
    let m; while ((m = rx.exec(line)) && nums.length < PLOT_COLORS.length) { nums.push(+m[2]); names.push(m[1] || ""); }
    if (!nums.length) return;
    const d = this.plotData ||= { series: [], names: [], n: 0 };
    nums.forEach((v, i) => { (d.series[i] ||= []).push(v); if (names[i]) d.names[i] = names[i]; if (d.series[i].length > 500) d.series[i].shift(); });
    d.n++; d.dirty = true;
  },
  drawPlot(force) {
    const cv = this.ui?.plot, d = this.plotData; if (!cv || cv.hidden) return;
    if (!force && !d?.dirty) return;
    if (d) d.dirty = false;
    const r = cv.getBoundingClientRect(), dpr = devicePixelRatio || 1;
    if (!r.width) return;
    cv.width = Math.round(r.width * dpr); cv.height = Math.round(r.height * dpr);
    const g = cv.getContext("2d"); g.scale(dpr, dpr); g.direction = "ltr";
    const W = r.width, H = r.height, L = 46, T = 8, B = 18;
    g.fillStyle = "#16171a"; g.fillRect(0, 0, W, H);
    g.font = "11px Consolas, monospace"; g.fillStyle = "#868e96";
    if (!d || !d.series.length) { g.textAlign = "center"; g.fillText("Serial.println(value)", W / 2, H / 2); return; }
    let lo = Infinity, hi = -Infinity;
    for (const s of d.series) for (const v of s) { if (v < lo) lo = v; if (v > hi) hi = v; }
    if (hi - lo < 1e-9) { hi += 1; lo -= 1; }
    const pad = (hi - lo) * 0.08; lo -= pad; hi += pad;
    const N = Math.max(...d.series.map(s => s.length)), X = i => L + (W - L - 6) * i / Math.max(1, N - 1), Y = v => T + (H - T - B) * (1 - (v - lo) / (hi - lo));
    g.strokeStyle = "#2c2e33"; g.lineWidth = 1; g.textAlign = "right";
    for (let k = 0; k <= 4; k++) { const v = lo + (hi - lo) * k / 4, y = Y(v); g.beginPath(); g.moveTo(L, y); g.lineTo(W - 4, y); g.stroke(); g.fillText(+v.toPrecision(4) + "", L - 4, y + 4); }
    d.series.forEach((s, i) => {
      g.strokeStyle = PLOT_COLORS[i % PLOT_COLORS.length]; g.lineWidth = 1.6; g.beginPath();
      const off = N - s.length;
      s.forEach((v, j) => { const x = X(off + j), y = Y(v); j ? g.lineTo(x, y) : g.moveTo(x, y); });
      g.stroke();
    });
    g.textAlign = "left";
    let lx = L + 6;
    d.series.forEach((s, i) => { const t = (d.names[i] || "#" + (i + 1)) + " " + +s[s.length - 1].toPrecision(5); g.fillStyle = PLOT_COLORS[i % PLOT_COLORS.length]; g.fillText(t, lx, H - 4); lx += g.measureText(t).width + 14; });
  },

  // ================================================================ المصحح
  toggleDebug() {
    const ui = this.ui; this.dbgOn = !this.dbgOn;
    ui.dbg.hidden = !this.dbgOn;
    ui.btnDbg.classList.toggle("on", this.dbgOn); ui.btnDbg.setAttribute("aria-pressed", this.dbgOn);
    ui.win.classList.toggle("ard-debug", this.dbgOn);
    this.installHooks(); this.dbgButtons(); this.showVars();
    if (this.dbgOn && this.mode !== "code") this.say("نقاط التوقف توضع في الكود النصي: اختر «النص» أو «الكتل + النص».", "");
  },
  bpsOf(id) { if (id === this.cur && this.editor) return this.editor.breakpoints(); return this.codes[id]?.bps || []; },
  /** مراقبة الأسطر: بس لو المصحح مفتوح أو فيه نقاط توقف (غير كده التنفيذ بالسرعة الكاملة) */
  installHooks() {
    const E = this.engine; if (!E) return;
    for (const m of E.mcus) {
      const id = m.part.id, v = this.vars?.get(id);
      const bps = new Set(this.bpsOf(id));
      if (!v?.debug || (!this.dbgOn && !bps.size)) { m.setLineHook(null); continue; }
      m.setLineHook(line => {
        if (this.dbg.step) { this.dbg.step = false; return true; }
        return bps.has(line);
      });
    }
  },
  async onHit(m) {
    const E = this.engine; if (!E) return;
    E.pause();
    const id = m.part.id, line = m.line;
    this.dbg.at = { id, line };
    if (!this.dbgOn) this.toggleDebug();
    if (this.side !== "code") this.setSide("code");
    if (id !== this.cur) await this.selectBoard(id);
    if (this.mode === "blocks") await this.setMode("both");
    this.editor.setExec(line);
    this.ui.dbgState.textContent = `متوقف عند السطر ${arNum(line)}${this.mcuParts().length > 1 ? " — " + this.boardShort(id) : ""}`;
    this.dbgButtons(); this.showVars();
    this.say("توقف التنفيذ عند نقطة توقف. F8 للمتابعة، F10 للسطر التالي.", "ok");
  },
  dbgButtons() {
    const ui = this.ui; if (!ui) return;
    const E = this.engine, paused = !!E?.paused;
    ui.bCont.disabled = !paused; ui.bStep.disabled = !paused; ui.bPause.disabled = !E || paused;
    if (!E) ui.dbgState.textContent = "انقر رقم السطر لوضع نقطة توقف، ثم ابدأ المحاكاة.";
    else if (!paused) ui.dbgState.textContent = "يعمل…";
  },
  dbgContinue() { const E = this.engine; if (!E?.paused) return; this.dbg.at = null; this.editor.setExec(null); this.installHooks(); E.resume(); this.dbgButtons(); this.say("المحاكاة تعمل.", "ok"); },
  dbgStep() { const E = this.engine; if (!E?.paused) return; this.dbg.step = true; this.installHooks(); this.editor.setExec(null); E.resume(); this.dbgButtons(); },
  dbgPause() {
    const E = this.engine; if (!E || E.paused) return;
    if (!E.mcus.some(m => this.vars?.get(m.part.id)?.debug)) { E.pause(); this.dbgButtons(); return; }
    this.dbg.step = true; this.installHooks();
  },
  showVars() {
    const ui = this.ui; if (!ui || !this.dbgOn) return;
    const E = this.engine, id = this.cur, v = this.vars?.get(id);
    const m = E?.mcus.find(x => x.part.id === id);
    ui.vars.textContent = "";
    if (!v || !v.list.length) { ui.vars.append(h("tr", {}, h("td", { cls: "ard-vempty" }, E ? "لا توجد متغيرات عامة في هذا البرنامج." : "تظهر هنا قيم المتغيرات العامة أثناء المحاكاة."))); return; }
    ui.vars.append(h("tr", {}, h("th", {}, "المتغير"), h("th", {}, "القيمة")));
    for (const x of v.list) {
      const t = v.types.get(x.name);
      const val = m ? formatVar(m.peek(x.addr, x.size), t, x.size) : "—";
      ui.vars.append(h("tr", {}, h("td", { dir: "ltr" }, (t ? t.type + " " : "") + x.name), h("td", { dir: "ltr" }, val)));
    }
  },
};
