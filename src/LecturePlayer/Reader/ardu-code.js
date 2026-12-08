// محرر الكود في محاكي أردوينو: CodeMirror 6 (MIT) — تلوين C++، إكمال تلقائي لأوامر أردوينو والمكتبات،
// طيّ الأقواس، البحث (Ctrl+F)، تعليق الأسطر (Ctrl+/)، علامات الأخطاء بجانب الأسطر، ونقاط توقف المصحح.
import * as CM from "./lib/sci/codemirror/codemirror.mjs";

const { EditorView, EditorState, StateField, StateEffect, Compartment, RangeSet, GutterMarker, Decoration } = CM;

// ---------------------------------------------------------------- الإكمال التلقائي
const S = CM.snippetCompletion;
const fn = (label, tpl, info, section = "أردوينو") => S(tpl, { label, type: "function", info, section });
const ARDUINO = [
  fn("pinMode", "pinMode(${pin}, ${OUTPUT});", "تحديد اتجاه الطرف: OUTPUT أو INPUT أو INPUT_PULLUP"),
  fn("digitalWrite", "digitalWrite(${pin}, ${HIGH});", "تشغيل أو إطفاء طرف رقمي"),
  fn("digitalRead", "digitalRead(${pin})", "قراءة طرف رقمي: HIGH أو LOW"),
  fn("analogRead", "analogRead(${A0})", "قراءة جهد من 0 إلى 5 فولت ← رقم من 0 إلى 1023"),
  fn("analogWrite", "analogWrite(${pin}, ${128});", "PWM من 0 إلى 255 (الأطراف 3 و 5 و 6 و 9 و 10 و 11)"),
  fn("delay", "delay(${1000});", "انتظار بالمللي ثانية"),
  fn("delayMicroseconds", "delayMicroseconds(${10});", "انتظار بالميكروثانية"),
  fn("millis", "millis()", "الزمن منذ التشغيل بالمللي ثانية"),
  fn("micros", "micros()", "الزمن منذ التشغيل بالميكروثانية"),
  fn("tone", "tone(${pin}, ${440}, ${200});", "نغمة على جرس: الطرف، التردد، المدة"),
  fn("noTone", "noTone(${pin});", "إيقاف النغمة"),
  fn("pulseIn", "pulseIn(${pin}, ${HIGH})", "عرض نبضة بالميكروثانية"),
  fn("map", "map(${value}, ${0}, ${1023}, ${0}, ${255})", "تحويل قيمة من مدى إلى آخر"),
  fn("constrain", "constrain(${x}, ${a}, ${b})", "تقييد قيمة بين حدين"),
  fn("random", "random(${min}, ${max})", "رقم عشوائي"),
  fn("randomSeed", "randomSeed(${analogRead(A0)});", "بذرة الأرقام العشوائية"),
  fn("attachInterrupt", "attachInterrupt(digitalPinToInterrupt(${2}), ${handler}, ${RISING});", "مقاطعة خارجية (الطرفان 2 و 3)"),
  fn("shiftOut", "shiftOut(${dataPin}, ${clockPin}, ${MSBFIRST}, ${value});", "إخراج بايت بت بعد بت (لسجل الإزاحة 74HC595)"),
  fn("Serial.begin", "Serial.begin(${9600});", "بدء الشاشة التسلسلية"),
  fn("Serial.println", "Serial.println(${value});", "طباعة ثم سطر جديد"),
  fn("Serial.print", "Serial.print(${value});", "طباعة على نفس السطر"),
  fn("Serial.available", "Serial.available()", "عدد البايتات الواصلة"),
  fn("Serial.read", "Serial.read()", "قراءة بايت"),
  fn("Serial.parseInt", "Serial.parseInt()", "قراءة رقم صحيح"),
  fn("Serial.readStringUntil", "Serial.readStringUntil('\\n')", "قراءة نص حتى نهاية السطر"),
  S("void setup() {\n\t${}\n}\n\nvoid loop() {\n\t\n}", { label: "setup/loop", type: "keyword", info: "هيكل برنامج أردوينو", section: "قوالب" }),
  S("for (int ${i} = 0; ${i} < ${10}; ${i}++) {\n\t${}\n}", { label: "for", type: "keyword", info: "حلقة تكرار", section: "قوالب" }),
  S("if (${condition}) {\n\t${}\n}", { label: "if", type: "keyword", section: "قوالب" }),
  S("if (${condition}) {\n\t${}\n} else {\n\t\n}", { label: "ifelse", type: "keyword", section: "قوالب" }),
  S("while (${condition}) {\n\t${}\n}", { label: "while", type: "keyword", section: "قوالب" }),
  S("switch (${x}) {\n\tcase ${1}:\n\t\t${}\n\t\tbreak;\n\tdefault:\n\t\tbreak;\n}", { label: "switch", type: "keyword", section: "قوالب" }),
];
const CONSTS = "HIGH LOW INPUT OUTPUT INPUT_PULLUP LED_BUILTIN A0 A1 A2 A3 A4 A5 true false RISING FALLING CHANGE MSBFIRST LSBFIRST PI DEC HEX BIN".split(" ").map(label => ({ label, type: "constant", section: "ثوابت" }));
const TYPES = "void int long float double char bool boolean byte word unsigned const static volatile String uint8_t uint16_t uint32_t int8_t int16_t int32_t".split(" ").map(label => ({ label, type: "type", section: "أنواع" }));
// المكتبات: include + كائن جاهز + دوالها
const lib = (name, inc, decl, methods) => ({ name, inc, decl, methods });
export const LIBS = [
  lib("Servo", "Servo.h", "Servo myServo;", ["attach(${9})", "write(${90})", "read()", "detach()", "writeMicroseconds(${1500})"]),
  lib("LiquidCrystal", "LiquidCrystal.h", "LiquidCrystal lcd(12, 11, 5, 4, 3, 2);", ["begin(${16}, ${2})", "print(${\"Hello\"})", "setCursor(${0}, ${1})", "clear()", "home()", "cursor()", "noCursor()", "blink()", "noBlink()", "scrollDisplayLeft()", "createChar(${0}, ${data})"]),
  lib("Adafruit_LiquidCrystal", "Adafruit_LiquidCrystal.h", "Adafruit_LiquidCrystal lcd(0);", ["begin(${16}, ${2})", "setBacklight(${1})", "print(${\"Hello\"})", "setCursor(${0}, ${1})", "clear()"]),
  lib("Adafruit_SSD1306", "Adafruit_SSD1306.h", "Adafruit_SSD1306 display(128, 64, &Wire, -1);", ["begin(SSD1306_SWITCHCAPVCC, ${0x3C})", "clearDisplay()", "display()", "setTextSize(${1})", "setTextColor(SSD1306_WHITE)", "setCursor(${0}, ${0})", "print(${\"Hello\"})", "drawPixel(${x}, ${y}, SSD1306_WHITE)", "drawLine(${x0}, ${y0}, ${x1}, ${y1}, SSD1306_WHITE)", "drawRect(${x}, ${y}, ${w}, ${h}, SSD1306_WHITE)", "fillRect(${x}, ${y}, ${w}, ${h}, SSD1306_WHITE)", "drawCircle(${x}, ${y}, ${r}, SSD1306_WHITE)"]),
  lib("Adafruit_NeoPixel", "Adafruit_NeoPixel.h", "Adafruit_NeoPixel strip(8, 6, NEO_GRB + NEO_KHZ800);", ["begin()", "setPixelColor(${i}, strip.Color(${255}, ${0}, ${0}))", "show()", "clear()", "setBrightness(${50})", "Color(${r}, ${g}, ${b})", "numPixels()"]),
  lib("IRremote", "IRremote.hpp", "", ["IrReceiver.begin(${2})", "IrReceiver.decode()", "IrReceiver.resume()", "IrReceiver.decodedIRData.command"]),
  lib("Keypad", "Keypad.h", "char keys[4][4] = {{'1','2','3','A'},{'4','5','6','B'},{'7','8','9','C'},{'*','0','#','D'}};\nbyte rowPins[4] = {9, 8, 7, 6};\nbyte colPins[4] = {5, 4, 3, 2};\nKeypad keypad = Keypad(makeKeymap(keys), rowPins, colPins, 4, 4);", ["getKey()", "waitForKey()"]),
  lib("Stepper", "Stepper.h", "Stepper stepper(200, 8, 9, 10, 11);", ["setSpeed(${60})", "step(${200})"]),
  lib("DHT", "DHT.h", "DHT dht(2, DHT22);", ["begin()", "readTemperature()", "readHumidity()"]),
  lib("Wire", "Wire.h", "", ["begin()", "beginTransmission(${addr})", "write(${b})", "endTransmission()", "requestFrom(${addr}, ${n})", "read()", "available()"]),
  lib("EEPROM", "EEPROM.h", "", ["read(${addr})", "write(${addr}, ${value})", "update(${addr}, ${value})", "get(${addr}, ${var})", "put(${addr}, ${var})"]),
  lib("SoftwareSerial", "SoftwareSerial.h", "SoftwareSerial mySerial(10, 11);", ["begin(${9600})", "print(${x})", "println(${x})", "available()", "read()"]),
  lib("SPI", "SPI.h", "", ["begin()", "transfer(${b})"]),
];
const LIB_FN = LIBS.flatMap(l => l.methods.map(m => {
  const label = m.replace(/\(.*$/, "").replace(/^\w+\./, "");
  return S(m.replace(/^(?!IrReceiver)/, "").includes(".") ? m : m, { label, type: "method", detail: l.name, section: "المكتبات" });
}));

function arduinoCompletions(ctx) {
  const word = ctx.matchBefore(/[\w.]*$/);
  if (!word || (word.from === word.to && !ctx.explicit)) return null;
  const dot = word.text.lastIndexOf(".");
  if (dot >= 0 && !/^Serial\./.test(word.text)) {
    // بعد «كائن.» ← دوال المكتبات
    return { from: word.from + dot + 1, options: LIB_FN, validFor: /^\w*$/ };
  }
  // المتغيرات والدوال المعرّفة في البرنامج نفسه
  const text = ctx.state.doc.toString(), own = new Set();
  for (const m of text.matchAll(/\b(?:int|long|float|double|char|bool|byte|String|unsigned\s+\w+|void|const\s+\w+|Servo|LiquidCrystal\w*|Adafruit_\w+|DHT|Stepper|Keypad|SoftwareSerial)\s+([A-Za-z_]\w*)/g)) own.add(m[1]);
  const mine = [...own].map(label => ({ label, type: "variable", section: "برنامجك" }));
  return { from: word.from, options: [...ARDUINO, ...CONSTS, ...TYPES, ...mine], validFor: /^[\w.]*$/ };
}

// ---------------------------------------------------------------- نقاط التوقف والسطر الحالي
const bpEffect = StateEffect.define();     // { pos, on }
const bpSet = StateEffect.define();        // [أرقام الأسطر]
const bpMarker = new class extends GutterMarker { toDOM() { const d = document.createElement("div"); d.className = "cm-bp"; return d; } }();
const bpField = StateField.define({
  create: () => RangeSet.empty,
  update(set, tr) {
    set = set.map(tr.changes);
    for (const e of tr.effects) {
      if (e.is(bpEffect)) set = e.value.on ? set.update({ add: [bpMarker.range(e.value.pos)] }) : set.update({ filter: from => from !== e.value.pos });
      if (e.is(bpSet)) set = RangeSet.of(e.value.map(pos => bpMarker.range(pos)), true);
    }
    return set;
  },
});
const execEffect = StateEffect.define();   // pos | null
const execField = StateField.define({
  create: () => Decoration.none,
  update(d, tr) {
    d = d.map(tr.changes);
    for (const e of tr.effects) if (e.is(execEffect)) d = e.value == null ? Decoration.none : Decoration.set([Decoration.line({ class: "cm-execline" }).range(e.value)]);
    return d;
  },
  provide: f => EditorView.decorations.from(f),
});

const theme = EditorView.theme({
  "&": { height: "100%", fontSize: "14px", backgroundColor: "#1e1f22", color: "#d4d4d4" },
  ".cm-scroller": { fontFamily: "Consolas, 'Cascadia Mono', monospace", lineHeight: "21px" },
  ".cm-content": { caretColor: "#fff", direction: "ltr", textAlign: "left" },
  ".cm-gutters": { backgroundColor: "#191a1d", color: "#6c727a", border: "none", direction: "ltr" },
  ".cm-activeLine": { backgroundColor: "#ffffff08" }, ".cm-activeLineGutter": { backgroundColor: "#ffffff10", color: "#ced4da" },
  ".cm-selectionBackground, &.cm-focused .cm-selectionBackground, ::selection": { backgroundColor: "#3a7bd566 !important" },
  ".cm-cursor": { borderLeftColor: "#fff" },
  ".cm-tooltip": { backgroundColor: "#2b2d31", color: "#e6e6e6", border: "1px solid #ffffff22" },
  ".cm-tooltip-autocomplete > ul > li[aria-selected]": { backgroundColor: "#1971c2", color: "#fff" },
  ".cm-panels": { backgroundColor: "#2b2d31", color: "#e6e6e6" },
  ".cm-bp-gutter": { width: "14px", cursor: "pointer" },
  ".cm-bp": { width: "10px", height: "10px", margin: "5px 2px", borderRadius: "50%", background: "#e03131", boxShadow: "0 0 0 1px #fff4" },
  ".cm-execline": { backgroundColor: "#f59f0040 !important", outline: "1px solid #f59f00aa" },
  ".cm-foldGutter span": { color: "#868e96" },
  ".cm-matchingBracket": { backgroundColor: "#ffffff22", outline: "1px solid #ffffff44" },
}, { dark: true });
const hl = CM.HighlightStyle.define([
  { tag: CM.tags.comment, color: "#6a9955" }, { tag: CM.tags.string, color: "#ce9178" }, { tag: CM.tags.number, color: "#b5cea8" },
  { tag: [CM.tags.keyword, CM.tags.controlKeyword, CM.tags.modifier], color: "#569cd6" }, { tag: [CM.tags.typeName, CM.tags.standard(CM.tags.typeName)], color: "#4ec9b0" },
  { tag: CM.tags.processingInstruction, color: "#c586c0" }, { tag: [CM.tags.function(CM.tags.variableName), CM.tags.function(CM.tags.propertyName)], color: "#dcdcaa" },
  { tag: CM.tags.bool, color: "#569cd6" }, { tag: CM.tags.operator, color: "#d4d4d4" }, { tag: CM.tags.propertyName, color: "#9cdcfe" },
  { tag: CM.tags.macroName, color: "#c586c0" },
]);

/**
 * محرر في عنصر ← api:
 *  value (get/set)، onChange، setProblems([{line,col,kind,msg}])، breakpoints() ← أرقام الأسطر، setBreakpoints([...])،
 *  setExec(line|null)، goLine(line, col)، setReadOnly(bool)، focus()، insertInclude(lib)
 */
export function createEditor(host, { doc = "", onChange, onRun, onBp, readOnly = false } = {}) {
  const ro = new Compartment();
  const bpGutter = CM.gutter({
    class: "cm-bp-gutter",
    markers: v => v.state.field(bpField),
    initialSpacer: () => bpMarker,
    domEventHandlers: { mousedown(view, line) { toggle(view, line.from); return true; } },
  });
  const toggle = (view, pos) => {
    const has = (() => { let f = false; view.state.field(bpField).between(pos, pos, () => { f = true; }); return f; })();
    view.dispatch({ effects: bpEffect.of({ pos, on: !has }) });
    onBp?.(api.breakpoints());
  };
  const state = EditorState.create({
    doc,
    extensions: [
      bpField, execField, bpGutter,
      CM.lineNumbers({ domEventHandlers: { mousedown(view, line, ev) { if (ev.altKey || ev.detail === 2) return false; toggle(view, line.from); return true; } } }),
      CM.highlightActiveLineGutter(), CM.highlightSpecialChars(), CM.history(), CM.foldGutter(), CM.drawSelection(), CM.dropCursor(),
      EditorState.allowMultipleSelections.of(true), CM.indentOnInput(), CM.syntaxHighlighting(hl), CM.bracketMatching(), CM.closeBrackets(),
      CM.autocompletion({ override: [arduinoCompletions], icons: true, activateOnTyping: true }), CM.rectangularSelection(), CM.highlightActiveLine(), CM.highlightSelectionMatches(),
      CM.indentUnit.of("  "), EditorState.tabSize.of(2), CM.lintGutter(),
      CM.keymap.of([
        { key: "Ctrl-Enter", run: () => { onRun?.(); return true; } },
        { key: "Ctrl-/", run: CM.toggleComment },
        { key: "F9", run: v => { toggle(v, v.state.doc.lineAt(v.state.selection.main.head).from); return true; } },
        ...CM.closeBracketsKeymap, ...CM.defaultKeymap, ...CM.searchKeymap, ...CM.historyKeymap, ...CM.foldKeymap, ...CM.completionKeymap, ...CM.lintKeymap, CM.indentWithTab,
      ]),
      CM.cpp(), theme, ro.of(EditorState.readOnly.of(readOnly)),
      EditorView.updateListener.of(u => { if (u.docChanged) onChange?.(api); }),
      EditorView.contentAttributes.of({ dir: "ltr", spellcheck: "false", autocorrect: "off", autocapitalize: "off", "aria-label": "كود أردوينو" }),
    ],
  });
  const view = new EditorView({ state, parent: host });
  view.dom.setAttribute("dir", "ltr");
  const api = {
    view,
    get value() { return view.state.doc.toString(); },
    set value(v) { if (v !== view.state.doc.toString()) view.dispatch({ changes: { from: 0, to: view.state.doc.length, insert: v } }); },
    get lines() { return view.state.doc.lines; },
    setProblems(list) {
      const d = view.state.doc, diags = [];
      for (const p of list || []) {
        if (!(p.line > 0) || p.line > d.lines) continue;
        const ln = d.line(p.line);
        diags.push({ from: ln.from, to: Math.max(ln.from, ln.to), severity: p.kind === "warning" ? "warning" : "error", message: p.msg + (p.orig && p.orig !== p.msg ? "\n" + p.orig : "") });
      }
      view.dispatch(CM.setDiagnostics(view.state, diags));
    },
    breakpoints() { const out = []; view.state.field(bpField).between(0, view.state.doc.length, from => { out.push(view.state.doc.lineAt(from).number); }); return out; },
    setBreakpoints(lines) { const d = view.state.doc; view.dispatch({ effects: bpSet.of(lines.filter(l => l > 0 && l <= d.lines).map(l => d.line(l).from).sort((a, b) => a - b)) }); },
    setExec(line) {
      const d = view.state.doc;
      if (line == null || !(line > 0) || line > d.lines) { view.dispatch({ effects: execEffect.of(null) }); return; }
      const pos = d.line(line).from;
      view.dispatch({ effects: [execEffect.of(pos), EditorView.scrollIntoView(pos, { y: "center" })] });
    },
    goLine(line, col = 1) {
      const d = view.state.doc; if (!(line > 0) || line > d.lines) return;
      const ln = d.line(line), pos = Math.min(ln.to, ln.from + Math.max(0, col - 1));
      view.dispatch({ selection: { anchor: pos, head: ln.to }, effects: EditorView.scrollIntoView(pos, { y: "center" }) });
      view.focus();
    },
    setReadOnly(b) { view.dispatch({ effects: ro.reconfigure(EditorState.readOnly.of(!!b)) }); },
    focus() { view.focus(); },
    /** سطر include (لو مش موجود) + تعريف الكائن، في أول البرنامج */
    insertLib(l) {
      const text = view.state.doc.toString();
      let ins = "";
      if (!new RegExp(`#include\\s*[<"]${l.inc.replace(".", "\\.")}[>"]`).test(text)) ins += `#include <${l.inc}>\n`;
      if (l.decl && !text.includes(l.decl.split("\n").pop())) ins += l.decl + "\n";
      if (!ins) return false;
      // بعد آخر include موجود (أو في الأول)
      let at = 0; for (const m of text.matchAll(/^#include[^\n]*\n/gm)) at = m.index + m[0].length;
      view.dispatch({ changes: { from: at, insert: ins + (at ? "" : "\n") } });
      return true;
    },
    destroy() { view.destroy(); },
  };
  return api;
}
