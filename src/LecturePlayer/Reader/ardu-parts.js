// كتالوج قطع محاكي أردوينو: الاسم بالعربي + الفئة + الرسم (wokwi-elements، MIT، أو رسم من ardu-draw.js)
// + النموذج الكهربي (عناصر للحلّال: مقاومات، مصادر، دايودات، ترانزستورات، مفاتيح…) + السلوك أثناء المحاكاة.
//
// لكل قطعة:
//   name, cat — tag (عنصر wokwi) أو draw(p) ← { svg, w, h, pins } — props الافتراضية — opts: خصائص بقائمة اختيار
//   short: أطراف موصّلة جوه القطعة دايمًا — model(p) ← عناصر الحلّال بأسماء الأطراف ("#x" = عقدة داخلية، k = مفتاح للعنصر)
//   tick(p, E): قبل كل حل (سلوك يعتمد على الجهود) — post(p, E, dt): بعد كل فترة — frame(p, E) ← حالة العرض — render(p, s)
//   attach(p, E): عند بدء المحاكاة (أجهزة رقمية بتوقيت المعالج) — ctl: أدوات التحكم أثناء المحاكاة
//   digital: شريحة منطقية { vcc, gnd, inputs, outputs, eval(p, lv, E) } — mcu: نوع المتحكم
import * as D from "./ardu-draw.js";
import { HD44780, LcdBackpack, SSD1306, NeoDecoder, IR_KEYS, necFrame, dhtFrame, DS1307, MPU6050 } from "./ardu-devices.js";

export const PITCH = D.PITCH;
const clamp = (v, a, b) => Math.max(a, Math.min(b, v));
const AR_DIG = "٠١٢٣٤٥٦٧٨٩";
export const arNum = n => String(n).replace(/\d/g, d => AR_DIG[d]);

export const CATEGORIES = [
  ["basic", "الأساسية"], ["mcu", "المتحكمات"], ["breadboard", "لوحات التوصيل"], ["general", "قطع عامة"], ["input", "مدخلات ومفاتيح"],
  ["sensor", "حساسات"], ["output", "مخرجات وإضاءة"], ["display", "شاشات"], ["motor", "محركات"], ["power", "مصادر الطاقة"],
  ["control", "تحكم في القدرة"], ["ic", "دوائر متكاملة"], ["logic", "بوابات منطقية"], ["instrument", "أجهزة القياس"], ["other", "أخرى"],
];
/** القطع اللي بتظهر في «الأساسية» (زي القائمة الافتراضية في Tinkercad) */
export const BASIC = ["bb-half", "led", "resistor", "pushbutton", "potentiometer", "slide-switch", "rgb-led", "buzzer", "servo", "photoresistor", "capacitor", "battery-9v", "dc-motor", "multimeter", "uno"];

const RES_VALUES = [["10", "10 Ω"], ["47", "47 Ω"], ["100", "100 Ω"], ["220", "220 Ω"], ["330", "330 Ω"], ["470", "470 Ω"], ["1000", "1 kΩ"], ["2200", "2.2 kΩ"], ["4700", "4.7 kΩ"], ["10000", "10 kΩ"], ["22000", "22 kΩ"], ["47000", "47 kΩ"], ["100000", "100 kΩ"], ["1000000", "1 MΩ"]];
const CAP_VALUES = [["10p", "10 pF"], ["100p", "100 pF"], ["1n", "1 nF"], ["10n", "10 nF"], ["100n", "100 nF"], ["1u", "1 µF"], ["10u", "10 µF"], ["100u", "100 µF"], ["470u", "470 µF"], ["1000u", "1000 µF"]];
const LED_COLORS = [["red", "أحمر"], ["green", "أخضر"], ["blue", "أزرق"], ["yellow", "أصفر"], ["orange", "برتقالي"], ["white", "أبيض"], ["purple", "بنفسجي"]];
export const capValue = v => { const m = /^([\d.]+)([pnum]?)/.exec(String(v)); return m ? +m[1] * ({ p: 1e-12, n: 1e-9, u: 1e-6, m: 1e-3 }[m[2]] ?? 1) : 1e-7; };
const ledModel = c => "led-" + (c || "red");

// ---------------------------------------------------------------- مساعدات للنماذج
/** إضاءة ليد من متوسط التيار + الاحتراق: أكتر من 50 مللي أمبير في المتوسط أو 150 لحظيًا */
function ledState(p, E, el, name) {
  const i = E.avgI(el), pk = E.peakI(el);
  if (!p.st.burned && (i > 0.05 || pk > 0.15)) E.burn(p, `${name} احترق: التيار ${arNum(Math.round(Math.max(i, pk) * 1000))} مللي أمبير. ضع مقاومة (مثل 220 Ω) قبله.`);
  else if (i > 0.021) E.warn(p, `تيار ${name} ${arNum(Math.round(i * 1000))} مللي أمبير، أعلى من المسموح (20). استخدم مقاومة أكبر.`);
  if (!p.st.burned && E.vdAvg(p, el.aPin, el.cPin) < -5.5) E.warn(p, `${name} موصّل بالعكس: الرجل الطويلة (الموجب) يجب أن تتصل بالجهد الأعلى.`);
  return p.st.burned ? 0 : clamp(i / 0.010, 0, 1);
}
const pwr = (p, E, vcc = "VCC", gnd = "GND", min = 2.7) => E.vd(p, vcc, gnd) > min;
/** مصدر خرج لوحدة (حساس) بمقاومة داخلية: جهده بيتحدد في tick */
const outSrc = (pin, gnd = "GND", k = "out", r = 100) => ({ t: "V", a: pin, b: gnd, v: 0, r, k });
const sensorCtl = (k, label, min, max, step, def, unit, log) => ({ k, label, min, max, step, def, unit, log });

// ---------------------------------------------------------------- المتحكمات
const UNO_IO = [...Array.from({ length: 14 }, (_, i) => String(i)), "A0", "A1", "A2", "A3", "A4", "A5"];
function mcuModel(pins, gnd, extra = []) {
  return [...pins.map((n, i) => n == null ? null : { t: "V", a: n, b: gnd, v: 0, r: 1e8, k: "p" + i, mcuPin: i }).filter(Boolean), ...extra];
}
const ATTINY_PINS = { 5: 0, 6: 1, 7: 2, 2: 3, 3: 4, 1: 5 };   // الطرف الفعلي ← PBn
export const MCU_PINMAP = {
  uno: UNO_IO, nano: UNO_IO,
  attiny85: ["5", "6", "7", "2", "3", "1"],
};

export const PARTS = {
  // ------------------------------------------------ المتحكمات
  uno: {
    tag: "wokwi-arduino-uno", name: "لوحة أردوينو أونو", cat: "mcu", mcu: "uno",
    short: [["GND.1", "GND.2", "GND.3"], ["A4", "A4.2"], ["A5", "A5.2"]],
    model: () => mcuModel(UNO_IO, "GND.1", [{ t: "V", a: "5V", b: "GND.1", v: 5, r: 0.05, k: "5v" }, { t: "V", a: "3.3V", b: "GND.1", v: 3.3, r: 0.5, k: "3v3" }, { t: "R", a: "5V", b: "VIN", r: 1e6 }]),
    i2c: ["A4", "A5"], serialPins: ["0", "1"], vcc: () => 5,
  },
  nano: {
    tag: "wokwi-arduino-nano", name: "لوحة أردوينو نانو", cat: "mcu", mcu: "nano",
    short: [["GND.1", "GND.2", "GND.3"], ["5V", "5V.2"], ["13", "13.2"], ["12", "12.2"], ["11", "11.2"]],
    model: () => mcuModel(UNO_IO, "GND.1", [{ t: "V", a: "5V", b: "GND.1", v: 5, r: 0.05, k: "5v" }, { t: "V", a: "3.3V", b: "GND.1", v: 3.3, r: 0.5, k: "3v3" }]),
    i2c: ["A4", "A5"], serialPins: ["0", "1"], vcc: () => 5,
  },
  attiny85: {
    draw: () => D.dip(8, "ATtiny85", ["PB5 / RESET", "PB3 / A3", "PB4 / A2", "GND", "PB0 (PWM)", "PB1 (PWM)", "PB2 / A1", "VCC"]),
    name: "متحكم ATtiny85", cat: "mcu", mcu: "attiny85",
    model: () => mcuModel(MCU_PINMAP.attiny85, "4", [{ t: "R", a: "8", b: "4", r: 2000 }]),
    vcc: (p, E) => Math.max(0, E.vd(p, "8", "4")),
    powered: (p, E) => E.vd(p, "8", "4") > 2.7,
  },

  // ------------------------------------------------ لوحات التوصيل
  breadboard: { name: "لوحة توصيل (قديمة)", cat: "breadboard", legacy: true, bb: 30 },
  "bb-mini": { name: "لوحة توصيل صغيرة", cat: "breadboard", bb: 17, rails: false, draw: () => D.breadboard(17, false), shortOf: () => D.breadboardShort(17, false) },
  "bb-half": { name: "لوحة توصيل متوسطة", cat: "breadboard", bb: 30, draw: () => D.breadboard(30), shortOf: () => D.breadboardShort(30) },
  "bb-full": { name: "لوحة توصيل كبيرة", cat: "breadboard", bb: 63, draw: () => D.breadboard(63), shortOf: () => D.breadboardShort(63) },

  // ------------------------------------------------ قطع عامة
  resistor: {
    tag: "wokwi-resistor", name: "مقاومة", cat: "general", props: { value: "220" },
    opts: { value: ["القيمة", RES_VALUES] },
    model: p => [{ t: "R", a: "1", b: "2", r: +p.props.value || 220, k: "r" }],
    frame: (p, E) => { const el = E.el(p, "r"), w = E.avgP(el); if (w > 0.25) E.warn(p, `المقاومة ${p.props.value} Ω تسخن: القدرة ${arNum(w.toFixed(2))} واط أكبر من 0.25.`); return null; },
  },
  capacitor: {
    draw: D.capacitor, name: "مكثف", cat: "general", props: { value: "100n" }, opts: { value: ["السعة", CAP_VALUES] },
    model: p => [{ t: "C", a: "1", b: "2", c: capValue(p.props.value) }],
  },
  "cap-electrolytic": {
    draw: D.electrolytic, name: "مكثف كيميائي (له قطبية)", cat: "general", props: { value: "100u" }, opts: { value: ["السعة", CAP_VALUES.slice(5)] },
    model: p => p.st.burned ? [] : [{ t: "C", a: "+", b: "-", c: capValue(p.props.value), k: "c" }],
    frame: (p, E) => { if (!p.st.burned && E.vdAvg(p, "+", "-") < -1.5) E.burn(p, "المكثف الكيميائي موصّل بالعكس فانفجر: الطرف (+) يجب أن يتصل بالجهد الأعلى."); return null; },
    render: (p, s) => D.setK(p, "burn", "visibility", p.st.burned ? "visible" : "hidden"),
  },
  diode: { draw: p => D.axial("diode", p), name: "دايود (1N4007)", cat: "general", model: () => [{ t: "D", a: "A", c: "C", m: "1n4007", k: "d" }] },
  zener: {
    draw: p => D.axial("zener", p), name: "دايود زينر", cat: "general", props: { vz: "5.1" },
    opts: { vz: ["جهد الانهيار", [["3.3", "3.3 V"], ["5.1", "5.1 V"], ["6.2", "6.2 V"], ["9.1", "9.1 V"], ["12", "12 V"]]] },
    model: p => [{ t: "D", a: "A", c: "C", m: "zener", vz: +p.props.vz || 5.1 }],
  },
  inductor: {
    draw: p => D.axial("inductor", p), name: "ملف (محث)", cat: "general", props: { value: "0.001" },
    opts: { value: ["المحاثة", [["0.0001", "100 µH"], ["0.001", "1 mH"], ["0.01", "10 mH"], ["0.1", "100 mH"], ["1", "1 H"]]] },
    model: p => [{ t: "L", a: "1", b: "2", l: +p.props.value || 1e-3 }],
  },
  potentiometer: {
    tag: "wokwi-potentiometer", name: "مقاومة متغيرة (بوتنشيوميتر)", cat: "input", props: { r: "10000" }, input: true,
    opts: { r: ["المقاومة الكلية", [["1000", "1 kΩ"], ["10000", "10 kΩ"], ["50000", "50 kΩ"], ["100000", "100 kΩ"]]] },
    model: p => [{ t: "R", a: "VCC", b: "SIG", r: 1, k: "a" }, { t: "R", a: "SIG", b: "GND", r: 1, k: "b" }],
    tick: (p, E) => { const R = +p.props.r || 10000, x = clamp((p.st.value ?? 512) / 1023, 0, 1); E.el(p, "a").r = Math.max(1, R * (1 - x)); E.el(p, "b").r = Math.max(1, R * x); },
  },
  "slide-pot": {
    tag: "wokwi-slide-potentiometer", name: "مقاومة متغيرة منزلقة", cat: "input", props: { r: "10000" }, input: true,
    model: () => [{ t: "R", a: "VCC", b: "SIG", r: 1, k: "a" }, { t: "R", a: "SIG", b: "GND", r: 1, k: "b" }],
    tick: (p, E) => { const R = 10000, x = clamp((p.st.value ?? 50) / 100, 0, 1); E.el(p, "a").r = Math.max(1, R * (1 - x)); E.el(p, "b").r = Math.max(1, R * x); },
  },
  photoresistor: {
    draw: D.ldr, name: "مقاومة ضوئية (LDR)", cat: "sensor", props: { lux: 300 },
    ctl: [sensorCtl("lux", "شدة الضوء", 1, 2000, 1, 300, "لوكس", true)],
    model: () => [{ t: "R", a: "1", b: "2", r: 10000, k: "r" }],
    tick: (p, E) => { E.el(p, "r").r = clamp(15000 * Math.pow(10 / Math.max(0.5, p.st.lux ?? 300), 0.7), 150, 2e6); },
  },

  // ------------------------------------------------ مدخلات ومفاتيح
  pushbutton: {
    tag: "wokwi-pushbutton", name: "زر ضغط", cat: "input", props: { color: "red" }, input: true,
    opts: { color: ["اللون", [["red", "أحمر"], ["green", "أخضر"], ["blue", "أزرق"], ["yellow", "أصفر"], ["black", "أسود"], ["white", "أبيض"]]] },
    short: [["1.l", "1.r"], ["2.l", "2.r"]],
    model: () => [{ t: "SW", a: "1.l", b: "2.l", on: false, k: "s" }],
    tick: (p, E) => { E.el(p, "s").on = !!p.st.pressed; },
    switches: ["s"],
  },
  "pushbutton-6mm": {
    tag: "wokwi-pushbutton-6mm", name: "زر ضغط صغير", cat: "input", props: { color: "green" }, input: true,
    short: [["1.l", "1.r"], ["2.l", "2.r"]],
    model: () => [{ t: "SW", a: "1.l", b: "2.l", on: false, k: "s" }],
    tick: (p, E) => { E.el(p, "s").on = !!p.st.pressed; }, switches: ["s"],
  },
  "slide-switch": {
    tag: "wokwi-slide-switch", name: "مفتاح انزلاقي", cat: "input", props: {}, input: true,
    model: () => [{ t: "SW", a: "1", b: "2", on: true, k: "a" }, { t: "SW", a: "2", b: "3", on: false, k: "b" }],
    tick: (p, E) => { E.el(p, "a").on = !p.st.value; E.el(p, "b").on = !!p.st.value; }, switches: ["a", "b"],
  },
  "dip-switch": {
    tag: "wokwi-dip-switch-8", name: "مفاتيح DIP ‏(8)", cat: "input", props: {}, input: true,
    model: () => Array.from({ length: 8 }, (_, i) => ({ t: "SW", a: (i + 1) + "a", b: (i + 1) + "b", on: false, k: "s" + i })),
    tick: (p, E) => { const v = p.st.values || []; for (let i = 0; i < 8; i++) E.el(p, "s" + i).on = !!v[i]; },
    switches: Array.from({ length: 8 }, (_, i) => "s" + i),
  },
  keypad: {
    tag: "wokwi-membrane-keypad", name: "لوحة مفاتيح 4×4", cat: "input", props: {}, input: true,
    model: () => { const e = []; for (let r = 0; r < 4; r++) for (let c = 0; c < 4; c++) e.push({ t: "SW", a: "R" + (r + 1), b: "C" + (c + 1), on: false, k: `k${r}${c}` }); return e; },
    tick: (p, E) => { const k = p.st.keys || {}; for (let r = 0; r < 4; r++) for (let c = 0; c < 4; c++) E.el(p, `k${r}${c}`).on = !!k[r * 4 + c]; },
    switches: Array.from({ length: 16 }, (_, i) => `k${i >> 2}${i & 3}`),
  },
  "tilt-switch": {
    tag: "wokwi-tilt-switch", name: "حساس ميل", cat: "input", props: {}, power: true,
    ctl: [{ k: "tilt", label: "إمالة الحساس", toggle: true }],
    model: () => [outSrc("OUT"), { t: "R", a: "VCC", b: "GND", r: 5000 }],
    tick: (p, E) => { E.el(p, "out").v = pwr(p, E) && p.st.tilt ? E.vd(p, "VCC", "GND") : 0; },
  },
  encoder: {
    tag: "wokwi-ky-040", name: "مشفّر دوّار (KY-040)", cat: "input", props: {}, input: true,
    model: () => [{ t: "V", a: "CLK", b: "GND", v: 5, r: 10000, k: "clk" }, { t: "V", a: "DT", b: "GND", v: 5, r: 10000, k: "dt" }, { t: "V", a: "SW", b: "GND", v: 5, r: 10000, k: "sw" }, { t: "R", a: "VCC", b: "GND", r: 5000 }],
    tick: (p, E) => { const v = Math.max(0, E.vd(p, "VCC", "GND")), q = p.st.q ?? 3; E.el(p, "clk").v = q & 1 ? v : 0; E.el(p, "dt").v = q & 2 ? v : 0; E.el(p, "sw").v = p.st.pressed ? 0 : v; },
    digitalOut: ["CLK", "DT", "SW"],
  },
  joystick: {
    tag: "wokwi-analog-joystick", name: "عصا تحكم (جويستيك)", cat: "input", props: {}, input: true,
    model: () => [{ t: "R", a: "VCC", b: "HORZ", r: 5000, k: "h1" }, { t: "R", a: "HORZ", b: "GND", r: 5000, k: "h2" }, { t: "R", a: "VCC", b: "VERT", r: 5000, k: "v1" }, { t: "R", a: "VERT", b: "GND", r: 5000, k: "v2" }, { t: "SW", a: "SEL", b: "GND", on: false, k: "sel" }],
    tick: (p, E) => {
      const x = clamp(((p.st.x ?? 0) + 1) / 2, 0, 1), y = clamp(((p.st.y ?? 0) + 1) / 2, 0, 1);
      E.el(p, "h1").r = Math.max(1, 10000 * x); E.el(p, "h2").r = Math.max(1, 10000 * (1 - x));
      E.el(p, "v1").r = Math.max(1, 10000 * y); E.el(p, "v2").r = Math.max(1, 10000 * (1 - y)); E.el(p, "sel").on = !!p.st.pressed;
    }, switches: ["sel"],
  },

  // ------------------------------------------------ حساسات
  "photoresistor-sensor": {
    tag: "wokwi-photoresistor-sensor", name: "وحدة حساس ضوء", cat: "sensor", props: {}, power: true,
    ctl: [sensorCtl("lux", "شدة الضوء", 1, 1000, 1, 300, "لوكس", true)],
    model: () => [outSrc("AO", "GND", "ao", 1000), outSrc("DO", "GND", "do", 100), { t: "R", a: "VCC", b: "GND", r: 5000 }],
    tick: (p, E) => { const on = pwr(p, E), vcc = Math.max(0, E.vd(p, "VCC", "GND")), r = 50000 * Math.pow(10 / Math.max(0.1, p.st.lux ?? 300), 0.7), f = r / (r + 10000); E.el(p, "ao").v = on ? vcc * f : 0; E.el(p, "do").v = on && f > 0.5 ? vcc : 0; },
    frame: (p, E) => ({ power: pwr(p, E), d: pwr(p, E) && E.el(p, "do").v > 1 }),
    render: (p, s) => { p.w.ledPower = !!s?.power; p.w.ledDO = !!s?.d; },
  },
  "ntc-temperature-sensor": {
    tag: "wokwi-ntc-temperature-sensor", name: "وحدة حساس حرارة (NTC)", cat: "sensor", props: {}, power: true,
    ctl: [sensorCtl("temp", "درجة الحرارة", -20, 80, 1, 25, "°س")],
    model: () => [outSrc("OUT", "GND", "out", 1000), { t: "R", a: "VCC", b: "GND", r: 10000 }],
    tick: (p, E) => { const t = (p.st.temp ?? 25) + 273.15, r = 10000 * Math.exp(3950 * (1 / t - 1 / 298.15)); E.el(p, "out").v = pwr(p, E) ? Math.max(0, E.vd(p, "VCC", "GND")) * r / (r + 10000) : 0; },
  },
  tmp36: {
    draw: () => D.to92("TMP36", ["+Vs", "Vout", "GND"], ["التغذية (+)", "الخرج", "الأرضي"]), name: "حساس حرارة TMP36", cat: "sensor", props: {},
    ctl: [sensorCtl("temp", "درجة الحرارة", -40, 125, 1, 25, "°س")],
    model: () => [outSrc("Vout", "GND", "out", 100), { t: "R", a: "+Vs", b: "GND", r: 100000 }],
    tick: (p, E) => { E.el(p, "out").v = E.vd(p, "+Vs", "GND") > 2.7 ? 0.5 + 0.01 * (p.st.temp ?? 25) : 0; },
    frame: (p, E) => { if (E.vd(p, "+Vs", "GND") < -1) E.warn(p, "حساس TMP36 موصّل بالعكس."); return null; },
  },
  "hc-sr04": {
    tag: "wokwi-hc-sr04", name: "حساس مسافة (HC-SR04)", cat: "sensor", props: {}, power: true,
    ctl: [sensorCtl("cm", "المسافة", 2, 400, 1, 100, "سم")],
    model: () => [{ t: "R", a: "VCC", b: "GND", r: 330 }, { t: "R", a: "TRIG", b: "GND", r: 100000 }],
    attach: (p, E) => {
      let rise = -1;
      E.on(p, "TRIG", (lv, t) => {
        if (lv) { rise = t; return; }
        if (rise < 0 || t - rise < 8e-6 || !pwr(p, E)) return;
        const cm = clamp(+p.st.cm || 100, 2, 400);
        E.after(p, 450e-6, () => { E.setOut(p, "ECHO", 1); E.after(p, cm * 58e-6, () => E.setOut(p, "ECHO", 0)); });
      });
      E.setOut(p, "ECHO", 0);
    },
    digitalOut: ["ECHO"],
  },
  ping: {
    draw: D.ping, name: "حساس مسافة بثلاثة أطراف (PING)", cat: "sensor", props: {},
    ctl: [sensorCtl("cm", "المسافة", 2, 330, 1, 100, "سم")],
    model: () => [{ t: "R", a: "5V", b: "GND", r: 330 }],
    attach: (p, E) => {
      let rise = -1;
      E.on(p, "SIG", (lv, t, src) => {
        if (src === p) return;
        if (lv) { rise = t; return; }
        if (rise < 0 || t - rise < 2e-6 || t - rise > 1e-3 || E.vd(p, "5V", "GND") < 4) return;
        rise = -1;
        const cm = clamp(+p.st.cm || 100, 2, 330);
        E.after(p, 750e-6, () => { E.setOut(p, "SIG", 1); E.after(p, cm * 58e-6, () => { E.setOut(p, "SIG", 0); E.after(p, 200e-6, () => E.setOut(p, "SIG", null)); }); });
      });
    },
    digitalOut: ["SIG"],
  },
  "pir-motion-sensor": {
    tag: "wokwi-pir-motion-sensor", name: "حساس حركة (PIR)", cat: "sensor", props: {}, power: true,
    ctl: [{ k: "motion", label: "حركة أمام الحساس", button: true }],
    model: () => [outSrc("OUT"), { t: "R", a: "VCC", b: "GND", r: 10000 }],
    tick: (p, E) => { E.el(p, "out").v = pwr(p, E) && E.t < (p.st.until || 0) ? Math.min(3.3, E.vd(p, "VCC", "GND")) : 0; },
  },
  flex: {
    draw: D.flex, name: "حساس انثناء", cat: "sensor", props: {},
    ctl: [sensorCtl("bend", "الانثناء", 0, 90, 1, 0, "°")],
    model: () => [{ t: "R", a: "1", b: "2", r: 25000, k: "r" }],
    tick: (p, E) => { E.el(p, "r").r = 25000 + (p.st.bend ?? 0) / 90 * 100000; },
  },
  fsr: {
    draw: D.fsr, name: "حساس قوة (FSR)", cat: "sensor", props: {},
    ctl: [sensorCtl("force", "القوة", 0, 10, 0.1, 0, "نيوتن")],
    model: () => [{ t: "R", a: "1", b: "2", r: 1e7, k: "r" }],
    tick: (p, E) => { const f = +(p.st.force ?? 0); E.el(p, "r").r = f < 0.05 ? 1e7 : clamp(30000 / Math.pow(f, 0.9), 200, 1e7); },
  },
  soil: {
    draw: D.soil, name: "حساس رطوبة التربة", cat: "sensor", props: {},
    ctl: [sensorCtl("moist", "الرطوبة", 0, 100, 1, 40, "٪")],
    model: () => [outSrc("SIG"), { t: "R", a: "VCC", b: "GND", r: 10000 }],
    tick: (p, E) => { E.el(p, "out").v = pwr(p, E) ? Math.max(0, E.vd(p, "VCC", "GND")) * 0.9 * (p.st.moist ?? 40) / 100 : 0; },
  },
  "gas-sensor": {
    tag: "wokwi-gas-sensor", name: "حساس غاز (MQ-2)", cat: "sensor", props: {}, power: true,
    ctl: [sensorCtl("ppm", "تركيز الغاز", 0, 1000, 1, 100, "ppm")],
    model: () => [outSrc("AOUT", "GND", "ao", 1000), outSrc("DOUT", "GND", "do", 100), { t: "R", a: "VCC", b: "GND", r: 150 }],
    tick: (p, E) => { const on = pwr(p, E), v = Math.max(0, E.vd(p, "VCC", "GND")), f = clamp(0.1 + (p.st.ppm ?? 100) / 1100, 0, 1); E.el(p, "ao").v = on ? v * f : 0; E.el(p, "do").v = on && f < 0.5 ? v : 0; },
    frame: (p, E) => ({ power: pwr(p, E), d: pwr(p, E) && E.el(p, "do").v < 1 }),
    render: (p, s) => { p.w.ledPower = !!s?.power; p.w.ledD0 = !!s?.d; },
  },
  "flame-sensor": {
    tag: "wokwi-flame-sensor", name: "حساس لهب", cat: "sensor", props: {}, power: true,
    ctl: [sensorCtl("ir", "شدة اللهب", 0, 100, 1, 0, "٪")],
    model: () => [outSrc("AOUT", "GND", "ao", 1000), outSrc("DOUT", "GND", "do", 100), { t: "R", a: "VCC", b: "GND", r: 5000 }],
    tick: (p, E) => { const on = pwr(p, E), v = Math.max(0, E.vd(p, "VCC", "GND")), f = 1 - (p.st.ir ?? 0) / 100; E.el(p, "ao").v = on ? v * f : 0; E.el(p, "do").v = on && f > 0.5 ? v : 0; },
    frame: (p, E) => ({ power: pwr(p, E), d: pwr(p, E) && E.el(p, "do").v < 1 }),
    render: (p, s) => { p.w.ledPower = !!s?.power; p.w.ledSignal = !!s?.d; },
  },
  dht22: {
    tag: "wokwi-dht22", name: "حساس حرارة ورطوبة (DHT22)", cat: "sensor", props: {},
    ctl: [sensorCtl("temp", "درجة الحرارة", -40, 80, 0.5, 24, "°س"), sensorCtl("hum", "الرطوبة", 0, 100, 1, 40, "٪")],
    model: () => [{ t: "R", a: "VCC", b: "GND", r: 3000 }], pullup: ["SDA"],
    attach: (p, E) => {
      let fall = -1;
      E.on(p, "SDA", (lv, t, src) => {
        if (src === p) return;
        if (!lv) { fall = t; return; }
        if (fall < 0 || t - fall < 500e-6 || E.vd(p, "VCC", "GND") < 3) return;
        fall = -1;
        const seq = dhtFrame(p.st.temp ?? 24, p.st.hum ?? 40);
        let k = 0;
        const next = () => { const [lvl, us] = seq[k++]; E.setOut(p, "SDA", lvl); if (k < seq.length) E.after(p, us * 1e-6, next); };
        next();
      });
    },
    digitalOut: ["SDA"],
  },
  mpu6050: {
    tag: "wokwi-mpu6050", name: "حساس حركة ودوران (MPU6050)", cat: "sensor", props: {},
    ctl: [sensorCtl("ax", "التسارع X", -2, 2, 0.01, 0, "g"), sensorCtl("ay", "التسارع Y", -2, 2, 0.01, 0, "g"), sensorCtl("az", "التسارع Z", -2, 2, 0.01, 1, "g"), sensorCtl("gz", "الدوران حول Z", -250, 250, 1, 0, "°/ث")],
    model: () => [{ t: "R", a: "VCC", b: "GND", r: 2000 }],
    attach: (p, E) => {
      const d = new MPU6050();
      const upd = () => { d.ax = p.st.ax ?? 0; d.ay = p.st.ay ?? 0; d.az = p.st.az ?? 1; d.gz = p.st.gz ?? 0; };
      upd(); p.st.dev = d; p.st.upd = upd;
      E.i2c(p, "SDA", "SCL", E.level(p, "AD0") ? 0x69 : 0x68, d);
    },
    frame: p => { p.st.upd?.(); return null; },
  },
  ds1307: {
    tag: "wokwi-ds1307", name: "ساعة الوقت الحقيقي (DS1307)", cat: "sensor", props: {},
    model: () => [{ t: "R", a: "5V", b: "GND", r: 5000 }],
    attach: (p, E) => { const d = new DS1307(); d.now = () => E.t; E.i2c(p, "SDA", "SCL", 0x68, d); },
  },
  "ir-receiver": {
    tag: "wokwi-ir-receiver", name: "مستقبل أشعة تحت حمراء", cat: "sensor", props: {},
    model: () => [{ t: "R", a: "VCC", b: "GND", r: 5000 }],
    attach: (p, E) => { E.setOut(p, "DAT", 1); p.st.irSend = (addr, cmd) => {
      const seq = necFrame(addr, cmd); let k = 0;
      const next = () => { const [lv, us] = seq[k++]; E.setOut(p, "DAT", lv); if (k < seq.length) E.after(p, us * 1e-6, next); };
      next();
    }; },
    digitalOut: ["DAT"],
  },
  "ir-remote": {
    tag: "wokwi-ir-remote", name: "ريموت أشعة تحت حمراء", cat: "sensor", props: {}, input: true, nonElectrical: true,
  },

  // ------------------------------------------------ مخرجات وإضاءة
  led: {
    tag: "wokwi-led", name: "ليد (LED)", cat: "output", props: { color: "red" },
    opts: { color: ["اللون", LED_COLORS] },
    model: p => p.st.burned ? [] : [{ t: "D", a: "A", c: "C", m: ledModel(p.props.color), k: "d", aPin: "A", cPin: "C" }],
    frame: (p, E) => ({ b: p.st.burned ? 0 : ledState(p, E, E.el(p, "d") || { aPin: "A", cPin: "C" }, "الليد " + E.num(p)) }),
    render: (p, s) => { const b = s?.b || 0; p.w.value = b > 0.02; p.w.brightness = b > 0.02 ? 0.2 + 0.8 * b : 0; p.el.classList.toggle("burned", !!p.st.burned); },
    pinAr: { A: "الموجب (الرجل الطويلة)", C: "السالب (الرجل القصيرة)" },
  },
  "rgb-led": {
    tag: "wokwi-rgb-led", name: "ليد ثلاثي الألوان (RGB)", cat: "output", props: { common: "cathode" },
    opts: { common: ["الطرف المشترك", [["cathode", "سالب مشترك (كاثود)"], ["anode", "موجب مشترك (أنود)"]]] },
    model: p => p.st.burned ? [] : ["R", "G", "B"].map((c, i) => p.props.common === "anode"
      ? { t: "D", a: "COM", c, m: ["led-red", "led-green", "led-blue"][i], k: c, aPin: "COM", cPin: c }
      : { t: "D", a: c, c: "COM", m: ["led-red", "led-green", "led-blue"][i], k: c, aPin: c, cPin: "COM" }),
    frame: (p, E) => ({ c: p.st.burned ? [0, 0, 0] : ["R", "G", "B"].map(k => ledState(p, E, E.el(p, k), "الليد " + E.num(p))) }),
    render: (p, s) => { [p.w.ledRed, p.w.ledGreen, p.w.ledBlue] = (s?.c || [0, 0, 0]).map(x => x > 0.02 ? 0.15 + 0.85 * x : 0); p.el.classList.toggle("burned", !!p.st.burned); },
    pinAr: { R: "الأحمر", G: "الأخضر", B: "الأزرق", COM: "المشترك" },
  },
  bulb: {
    draw: D.bulb, name: "لمبة", cat: "output", props: {},
    model: () => [{ t: "R", a: "1", b: "2", r: 60, k: "r" }],
    frame: (p, E) => ({ b: clamp(E.avgP(E.el(p, "r")) / 0.4, 0, 1) }),
    render: (p, s) => { const b = s?.b || 0; D.setK(p, "glow", "opacity", (b * 0.8).toFixed(2)); D.setK(p, "fil", "stroke", b > 0.05 ? "#ff922b" : "#868e96"); D.setK(p, "glass", "fill", b > 0.05 ? `rgba(255,224,102,${0.3 + b * 0.6})` : "#f1f3f566"); },
  },
  "led-bar": {
    tag: "wokwi-led-bar-graph", name: "شريط ليدات (10)", cat: "output", props: { color: "red" },
    model: () => Array.from({ length: 10 }, (_, i) => ({ t: "D", a: "A" + (i + 1), c: "C" + (i + 1), m: "led-red", k: "d" + i, aPin: "A" + (i + 1), cPin: "C" + (i + 1) })),
    frame: (p, E) => ({ v: Array.from({ length: 10 }, (_, i) => ledState(p, E, E.el(p, "d" + i), "شريط الليدات") > 0.05 ? 1 : 0) }),
    render: (p, s) => { p.w.values = s?.v || new Array(10).fill(0); },
  },
  neopixel: {
    tag: "wokwi-neopixel", name: "بكسل NeoPixel", cat: "output", props: {}, neo: 1,
    model: () => [{ t: "R", a: "VDD", b: "VSS", r: 2000 }],
    attach: (p, E) => E.neo(p, "DIN", "DOUT", 1, px => { p.st.px = px; }),
    render: (p) => { const c = p.st.px?.[0] || [0, 0, 0]; p.w.r = c[0] / 255; p.w.g = c[1] / 255; p.w.b = c[2] / 255; },
    frame: () => ({}),
  },
  "neo-strip": {
    draw: D.neostrip, name: "شريط NeoPixel", cat: "output", props: { count: "8" },
    opts: { count: ["عدد البكسلات", [["4", "4"], ["8", "8"], ["12", "12"], ["16", "16"], ["30", "30"]]] },
    model: () => [{ t: "R", a: "5V", b: "GND", r: 1000 }],
    attach: (p, E) => E.neo(p, "DIN", null, +p.props.count || 8, px => { p.st.px = px; }),
    frame: () => ({}),
    render: (p) => { const n = +p.props.count || 8; for (let i = 0; i < n; i++) { const c = p.st.px?.[i] || [0, 0, 0]; D.setPx(p, i, c); } },
  },
  "neo-ring": {
    tag: "wokwi-led-ring", name: "حلقة NeoPixel", cat: "output", props: { pixels: "16" },
    opts: { pixels: ["عدد البكسلات", [["12", "12"], ["16", "16"], ["24", "24"]]] },
    model: () => [{ t: "R", a: "VCC", b: "GND", r: 1000 }],
    attach: (p, E) => E.neo(p, "DIN", "DOUT", +p.props.pixels || 16, px => { p.st.px = px; }),
    frame: () => ({}),
    render: (p) => { const px = p.st.px || []; for (let i = 0; i < (+p.props.pixels || 16); i++) { const c = px[i] || [0, 0, 0]; p.w.setPixel?.(i, { r: c[0] / 255, g: c[1] / 255, b: c[2] / 255 }); } },
  },
  "neo-matrix": {
    tag: "wokwi-neopixel-matrix", name: "مصفوفة NeoPixel ‏8×8", cat: "output", props: {},
    model: () => [{ t: "R", a: "VCC", b: "GND", r: 1000 }],
    attach: (p, E) => E.neo(p, "DIN", "DOUT", 64, px => { p.st.px = px; }),
    frame: () => ({}),
    render: (p) => { const px = p.st.px || []; for (let i = 0; i < 64; i++) { const c = px[i] || [0, 0, 0]; p.w.setPixel?.(i >> 3, i & 7, { r: c[0] / 255, g: c[1] / 255, b: c[2] / 255 }); } },
  },
  buzzer: {
    tag: "wokwi-buzzer", name: "جرس بيزو", cat: "output", props: {},
    model: () => [{ t: "R", a: "2", b: "1", r: 2000, k: "r" }],
    post: (p, E, dt) => { const on = E.vd(p, "2", "1") > 1.5 ? 1 : 0; if (on !== p.st.lastOn) { p.st.edges = (p.st.edges || 0) + 1; p.st.lastOn = on; } },
    frame: (p, E) => { const hz = (p.st.edges || 0) / 2 / Math.max(1e-6, E.frameDt); p.st.edges = 0; return { hz: hz > 20 && hz < 20000 ? hz : 0 }; },
    render: (p, s) => { p.w.hasSignal = !!(s?.hz); },
    sound: s => s?.hz || 0,
    pinAr: { 1: "السالب", 2: "الموجب" },
  },
  "7segment": {
    tag: "wokwi-7segment", name: "شاشة سبع قطع", cat: "display", props: { color: "red", common: "cathode" },
    opts: { common: ["الطرف المشترك", [["cathode", "سالب مشترك (كاثود)"], ["anode", "موجب مشترك (أنود)"]]], color: ["اللون", LED_COLORS.slice(0, 5)] },
    short: [["COM.1", "COM.2"]],
    model: p => ["A", "B", "C", "D", "E", "F", "G", "DP"].map(s => p.props.common === "anode"
      ? { t: "D", a: "COM.1", c: s, m: ledModel(p.props.color), k: s, aPin: "COM.1", cPin: s }
      : { t: "D", a: s, c: "COM.1", m: ledModel(p.props.color), k: s, aPin: s, cPin: "COM.1" }),
    frame: (p, E) => ({ seg: ["A", "B", "C", "D", "E", "F", "G", "DP"].map(k => ledState(p, E, E.el(p, k), "الشاشة " + E.num(p)) > 0.03 ? 1 : 0) }),
    render: (p, s) => { p.w.color = p.props.color || "red"; p.w.values = s?.seg || [0, 0, 0, 0, 0, 0, 0, 0]; },
  },
  lcd1602: {
    tag: "wokwi-lcd1602", name: "شاشة LCD ‏16×2", cat: "display", props: {},
    model: () => [{ t: "R", a: "VDD", b: "VSS", r: 5000 }, { t: "D", a: "A", c: "#bl", m: "led-white", k: "bl" }, { t: "R", a: "#bl", b: "K", r: 100 }],
    attach: (p, E) => lcdParallel(p, E, 16, 2),
    frame: lcdFrame, render: lcdRender,
  },
  lcd2004: {
    tag: "wokwi-lcd2004", name: "شاشة LCD ‏20×4", cat: "display", props: {},
    model: () => [{ t: "R", a: "VDD", b: "VSS", r: 5000 }, { t: "D", a: "A", c: "#bl", m: "led-white", k: "bl" }, { t: "R", a: "#bl", b: "K", r: 100 }],
    attach: (p, E) => lcdParallel(p, E, 20, 4),
    frame: lcdFrame, render: lcdRender,
  },
  "lcd-i2c": {
    tag: "wokwi-lcd1602", name: "شاشة LCD ‏16×2 ‏(I2C)", cat: "display", props: { addr: "0x20" }, elProps: { pins: "i2c" },
    opts: { addr: ["العنوان والشريحة", [["0x20", "0x20 — مكتبة Adafruit_LiquidCrystal (MCP23008)"], ["0x27", "0x27 — شريحة PCF8574"], ["0x3F", "0x3F — شريحة PCF8574"]]] },
    model: () => [{ t: "R", a: "VCC", b: "GND", r: 2500 }],
    attach: (p, E) => lcdI2c(p, E, 16, 2),
    frame: (p, E) => ({ power: E.vd(p, "VCC", "GND") > 4 }), render: lcdRender,
  },
  "lcd2004-i2c": {
    tag: "wokwi-lcd2004", name: "شاشة LCD ‏20×4 ‏(I2C)", cat: "display", props: { addr: "0x20" }, elProps: { pins: "i2c" },
    opts: { addr: ["العنوان والشريحة", [["0x20", "0x20 — مكتبة Adafruit_LiquidCrystal (MCP23008)"], ["0x27", "0x27 — شريحة PCF8574"], ["0x3F", "0x3F — شريحة PCF8574"]]] },
    model: () => [{ t: "R", a: "VCC", b: "GND", r: 2500 }],
    attach: (p, E) => lcdI2c(p, E, 20, 4),
    frame: (p, E) => ({ power: E.vd(p, "VCC", "GND") > 4 }), render: lcdRender,
  },
  oled: {
    tag: "wokwi-ssd1306", name: "شاشة OLED ‏128×64 ‏(I2C)", cat: "display", props: {},
    pinAr: { DATA: "SDA", CLK: "SCL", VIN: "التغذية", GND: "الأرضي" },
    model: () => [{ t: "R", a: "VIN", b: "GND", r: 2000 }],
    attach: (p, E) => { const d = p.st.oled = new SSD1306(); E.i2c(p, "DATA", "CLK", 0x3c, d); },
    frame: (p, E) => ({ power: E.vd(p, "VIN", "GND") > 2.8 || E.vd(p, "3V3", "GND") > 2.8 }),
    render: (p, s) => {
      const d = p.st.oled; if (!d || !d.dirty) return;
      d.dirty = false;
      let img = p.w.imageData; if (!img) { img = new ImageData(128, 64); p.w.imageData = img; }
      if (s?.power) d.paint(img); else img.data.fill(0);
      p.w.redraw?.();
    },
  },

  // ------------------------------------------------ محركات
  servo: {
    tag: "wokwi-servo", name: "محرك مؤازر (سيرفو)", cat: "motor", props: {},
    model: () => [{ t: "R", a: "V+", b: "GND", r: 100 }, { t: "R", a: "PWM", b: "GND", r: 50000 }],
    attach: (p, E) => { let rise = -1; p.st.angle = p.st.angle ?? 90; E.on(p, "PWM", (lv, t) => { if (lv) rise = t; else if (rise >= 0) { const us = (t - rise) * 1e6; rise = -1; if (us > 400 && us < 2700) p.st.target = clamp((us - 544) / (2400 - 544) * 180, 0, 180); } }); },
    frame: (p, E) => { if (E.vd(p, "V+", "GND") > 4 && p.st.target != null) { const d = p.st.target - p.st.angle; p.st.angle += clamp(d, -600 * E.frameDt, 600 * E.frameDt); } return { angle: p.st.angle }; },
    render: (p, s) => { if (s && s.angle != null) p.w.angle = s.angle; },
    pinAr: { "V+": "5V", PWM: "الإشارة" },
  },
  "dc-motor": {
    draw: () => D.motor("dc"), name: "محرك تيار مستمر", cat: "motor", props: {},
    model: () => [{ t: "R", a: "1", b: "2", r: 12, k: "r" }],
    frame: (p, E) => { const i = E.avgI(E.el(p, "r")); p.st.rpm = (p.st.rpm || 0) * 0.85 + i * 12 / 6 * 8000 * 0.15; return { rpm: p.st.rpm }; },
    render: (p, s) => motorRot(p, s, "rot"),
  },
  "gear-motor": {
    draw: () => D.motor("gear"), name: "محرك بتروس", cat: "motor", props: {},
    model: () => [{ t: "R", a: "1", b: "2", r: 15, k: "r" }],
    frame: (p, E) => { const i = E.avgI(E.el(p, "r")); p.st.rpm = (p.st.rpm || 0) * 0.85 + i * 15 / 6 * 150 * 0.15; return { rpm: p.st.rpm }; },
    render: (p, s) => motorRot(p, s, "rot"),
  },
  "vib-motor": {
    draw: () => D.motor("vib"), name: "محرك اهتزاز", cat: "motor", props: {},
    model: () => [{ t: "R", a: "1", b: "2", r: 40, k: "r" }],
    frame: (p, E) => ({ on: Math.abs(E.avgI(E.el(p, "r"))) > 0.02 }),
    render: (p, s) => { const g = p.el.querySelector('[data-k="shake"]'); if (g) g.style.transform = s?.on ? `translate(${(Math.random() - 0.5) * 2}px, ${(Math.random() - 0.5) * 2}px)` : ""; },
  },
  stepper: {
    tag: "wokwi-stepper-motor", name: "محرك خطوي", cat: "motor", props: {},
    model: () => [{ t: "R", a: "A+", b: "A-", r: 30, k: "a" }, { t: "R", a: "B+", b: "B-", r: 30, k: "b" }],
    post: (p, E) => {
      const ia = E.el(p, "a").i, ib = E.el(p, "b").i, sa = Math.abs(ia) > 0.03 ? Math.sign(ia) : 0, sb = Math.abs(ib) > 0.03 ? Math.sign(ib) : 0;
      if (!sa && !sb) return;
      const ang = Math.atan2(sb, sa) / (Math.PI / 4);   // 0..±4 بخطوات نص خطوة
      const prev = p.st.ph ?? ang;
      let d = ang - prev; while (d > 4) d -= 8; while (d < -4) d += 8;
      if (Math.abs(d) <= 2) p.st.pos = (p.st.pos || 0) + d;
      p.st.ph = ang;
    },
    frame: p => ({ angle: ((p.st.pos || 0) * 0.9) % 360 }),
    render: (p, s) => { if (s) p.w.angle = s.angle; },
  },

  // ------------------------------------------------ مصادر الطاقة
  "battery-9v": { draw: D.battery9v, name: "بطارية 9 فولت", cat: "power", props: {}, model: () => [{ t: "V", a: "+", b: "-", v: 9, r: 1.5, k: "v" }] },
  "battery-aa": {
    draw: D.cellPack, name: "حامل بطاريات AA", cat: "power", props: { cells: "2", size: "AA" },
    opts: { cells: ["عدد البطاريات", [["1", "1 (1.5V)"], ["2", "2 (3V)"], ["3", "3 (4.5V)"], ["4", "4 (6V)"]]], size: ["المقاس", [["AA", "AA"], ["AAA", "AAA"]]] },
    model: p => [{ t: "V", a: "+", b: "-", v: 1.5 * (+p.props.cells || 2), r: 0.3 * (+p.props.cells || 2), k: "v" }],
  },
  "coin-cell": { draw: D.coinCell, name: "بطارية عملة 3 فولت", cat: "power", props: {}, model: () => [{ t: "V", a: "+", b: "-", v: 3, r: 15, k: "v" }] },

  // ------------------------------------------------ تحكم في القدرة
  npn: { draw: () => D.to92("NPN", ["E", "B", "C"], ["الباعث", "القاعدة", "المجمّع"]), name: "ترانزستور NPN ‏(2N2222)", cat: "control", model: () => [{ t: "Q", c: "C", b: "B", e: "E", bf: 150, k: "q" }] },
  pnp: { draw: () => D.to92("PNP", ["E", "B", "C"], ["الباعث", "القاعدة", "المجمّع"]), name: "ترانزستور PNP ‏(2N2907)", cat: "control", model: () => [{ t: "Q", c: "C", b: "B", e: "E", bf: 150, pnp: true, k: "q" }] },
  nmos: {
    draw: () => D.to220("nMOS", ["G", "D", "S"], ["البوابة", "المصرف", "المصدر"]), name: "ترانزستور موسفت N", cat: "control",
    model: () => [{ t: "M", d: "D", g: "G", s: "S", kp: 4, vt: 2.2, k: "m" }, { t: "D", a: "S", c: "D", m: "1n4007" }, { t: "R", a: "G", b: "S", r: 1e9 }],
  },
  pmos: {
    draw: () => D.to220("pMOS", ["G", "D", "S"], ["البوابة", "المصرف", "المصدر"]), name: "ترانزستور موسفت P", cat: "control",
    model: () => [{ t: "M", d: "D", g: "G", s: "S", kp: 4, vt: 2.2, p: true, k: "m" }, { t: "D", a: "D", c: "S", m: "1n4007" }, { t: "R", a: "G", b: "S", r: 1e9 }],
  },
  tip120: {
    draw: () => D.to220("TIP120", ["B", "C", "E"], ["القاعدة", "المجمّع", "الباعث"]), name: "ترانزستور دارلنجتون TIP120", cat: "control",
    model: () => [{ t: "Q", c: "C", b: "B", e: "#m", bf: 100 }, { t: "Q", c: "C", b: "#m", e: "E", bf: 100 }, { t: "R", a: "B", b: "#m", r: 8000 }, { t: "R", a: "#m", b: "E", r: 120 }, { t: "D", a: "E", c: "C", m: "1n4007" }],
  },
  relay: {
    draw: D.relay, name: "مُرحِّل (ريليه) 5 فولت", cat: "control", props: {},
    model: () => [{ t: "R", a: "C1", b: "C2", r: 70, k: "coil" }, { t: "SW", a: "COM", b: "NC", on: true, k: "nc" }, { t: "SW", a: "COM", b: "NO", on: false, k: "no" }],
    tick: (p, E) => { E.el(p, "nc").on = !p.st.on; E.el(p, "no").on = !!p.st.on; },
    frame: (p, E) => { const i = Math.abs(E.avgI(E.el(p, "coil"))); const on = p.st.on ? i > 0.02 : i > 0.04; if (on !== !!p.st.on) { p.st.on = on; E.switched(); } return { on }; },
    render: (p, s) => D.setK(p, "st", "text", s?.on ? "ON" : "OFF"),
    switches: ["nc", "no"],
  },
  "reg-7805": {
    draw: () => D.to220("7805", ["IN", "GND", "OUT"], ["الدخل", "الأرضي", "الخرج 5V"]), name: "منظم جهد 7805", cat: "control",
    model: () => [{ t: "V", a: "OUT", b: "GND", v: 0, r: 0.2, k: "o" }, { t: "R", a: "IN", b: "GND", r: 2000, k: "q" }],
    tick: (p, E) => { E.el(p, "o").v = clamp(E.vd(p, "IN", "GND") - 2, 0, 5); },
  },
  l293d: {
    draw: () => D.dip(16, "L293D", ["EN1,2", "1A", "1Y", "GND", "GND", "2Y", "2A", "VCC2 (المحرك)", "EN3,4", "3A", "3Y", "GND", "GND", "4Y", "4A", "VCC1 (5V)"], "مشغّل محركات"),
    name: "مشغّل محركات L293D", cat: "control", short: [["4", "5", "12", "13"]],
    model: () => [["3", "y1"], ["6", "y2"], ["11", "y3"], ["14", "y4"]].map(([a, k]) => ({ t: "V", a, b: "4", v: 0, r: 1e8, k })).concat([{ t: "R", a: "16", b: "4", r: 5000 }]),
    digital: {
      vcc: "16", gnd: "4", inputs: ["1", "2", "7", "9", "10", "15"], outputs: ["3", "6", "11", "14"],
      eval: (p, lv) => ({ 3: lv[1] ? lv[2] : null, 6: lv[1] ? lv[7] : null, 11: lv[9] ? lv[10] : null, 14: lv[9] ? lv[15] : null }),
      outV: (p, E) => Math.max(0, E.vd(p, "8", "4") - 1.4), outR: 1.5,
    },
  },

  // ------------------------------------------------ دوائر متكاملة
  timer555: {
    draw: () => D.dip(8, "NE555", ["GND", "TRIG", "OUT", "RESET", "CTRL", "THRES", "DISCH", "VCC"], "مؤقّت"), name: "مؤقّت 555", cat: "ic", stateful: true, dynamic: true,
    model: () => [{ t: "R", a: "8", b: "5", r: 5000 }, { t: "R", a: "5", b: "#lo", r: 5000 }, { t: "R", a: "#lo", b: "1", r: 5000 },
      { t: "V", a: "3", b: "1", v: 0, r: 10, k: "out" }, { t: "SW", a: "7", b: "1", on: true, ron: 10, k: "dis" }, { t: "R", a: "4", b: "8", r: 1e6 }],
    tick: (p, E) => {
      const vcc = E.vd(p, "8", "1"); if (vcc < 3) { E.el(p, "out").v = 0; E.el(p, "dis").on = true; p.st.q = 0; return; }
      const trig = E.vd(p, "2", "1"), thr = E.vd(p, "6", "1"), ctl = E.vd(p, "5", "1"), lo = ctl / 2, rst = E.vd(p, "4", "1");
      let q = p.st.q || 0;
      if (rst < 0.7) q = 0; else if (trig < lo) q = 1; else if (thr > ctl) q = 0;
      p.st.q = q; E.el(p, "out").v = q ? vcc - 1.5 : 0.1; E.el(p, "dis").on = !q;
    },
  },
  lm741: {
    draw: () => D.dip(8, "LM741", ["OFFSET", "IN−", "IN+", "V−", "OFFSET", "OUT", "V+", "NC"], "مكبّر عمليات"), name: "مكبّر عمليات LM741", cat: "ic",
    model: () => [{ t: "OA", p: "3", n: "2", o: "6", vp: "7", vn: "4", drop: 1.5 }, { t: "R", a: "3", b: "2", r: 2e6 }],
  },
  lm358: {
    draw: () => D.dip(8, "LM358", ["OUT A", "IN A−", "IN A+", "GND", "IN B+", "IN B−", "OUT B", "VCC"], "مكبّران"), name: "مكبّر عمليات مزدوج LM358", cat: "ic",
    model: () => [{ t: "OA", p: "3", n: "2", o: "1", vp: "8", vn: "4", drop: 1.4 }, { t: "OA", p: "5", n: "6", o: "7", vp: "8", vn: "4", drop: 1.4 }],
  },
  "74hc595": {
    draw: () => D.dip(16, "74HC595", ["Q1", "Q2", "Q3", "Q4", "Q5", "Q6", "Q7", "GND", "Q7'", "MR", "SH_CP", "ST_CP", "OE", "DS", "Q0", "VCC"], "سجل إزاحة"),
    name: "سجل إزاحة 74HC595", cat: "ic", stateful: true,
    model: () => ["15", "1", "2", "3", "4", "5", "6", "7", "9"].map(a => ({ t: "V", a, b: "8", v: 0, r: 1e8, k: "o" + a })).concat([{ t: "R", a: "16", b: "8", r: 10000 }]),
    digital: {
      vcc: "16", gnd: "8", inputs: ["10", "11", "12", "13", "14"], outputs: ["15", "1", "2", "3", "4", "5", "6", "7", "9"],
      eval: (p, lv, pr) => {
        const s = p.st; s.sh ??= 0; s.st ??= 0;
        if (!lv[10]) s.sh = 0;
        else if (lv[11] && !pr[11]) s.sh = ((s.sh << 1) | (lv[14] ? 1 : 0)) & 255;
        if (lv[12] && !pr[12]) s.st = s.sh;
        const o = {}, pins = ["15", "1", "2", "3", "4", "5", "6", "7"];
        pins.forEach((k, i) => o[k] = lv[13] ? null : (s.st >> i) & 1);
        o[9] = (s.sh >> 7) & 1;
        return o;
      },
    },
  },
  cd4017: {
    draw: () => D.dip(16, "CD4017", ["Q5", "Q1", "Q0", "Q2", "Q6", "Q7", "Q3", "VSS", "Q8", "Q4", "Q9", "CO", "INH", "CLK", "RST", "VDD"], "عدّاد عشري"),
    name: "عدّاد عشري CD4017", cat: "ic", stateful: true,
    model: () => ["3", "2", "4", "7", "10", "1", "5", "6", "9", "11", "12"].map(a => ({ t: "V", a, b: "8", v: 0, r: 1e8, k: "o" + a })).concat([{ t: "R", a: "16", b: "8", r: 10000 }]),
    digital: {
      vcc: "16", gnd: "8", inputs: ["13", "14", "15"], outputs: ["3", "2", "4", "7", "10", "1", "5", "6", "9", "11", "12"],
      eval: (p, lv, pr) => {
        const s = p.st; s.n ??= 0;
        if (lv[15]) s.n = 0; else if (lv[14] && !pr[14] && !lv[13]) s.n = (s.n + 1) % 10;
        const o = {}; ["3", "2", "4", "7", "10", "1", "5", "6", "9", "11"].forEach((k, i) => o[k] = s.n === i ? 1 : 0); o[12] = s.n < 5 ? 1 : 0;
        return o;
      },
    },
  },

  // ------------------------------------------------ أجهزة القياس
  multimeter: {
    draw: D.multimeter, name: "ملتيميتر (جهاز قياس متعدد)", cat: "instrument", props: { mode: "V" },
    opts: { mode: ["القياس", [["V", "الجهد (فولت)"], ["A", "التيار (أمبير)"], ["R", "المقاومة (أوم)"]]] },
    model: p => p.props.mode === "A" ? [{ t: "R", a: "+", b: "COM", r: 0.001, k: "m" }]
      : p.props.mode === "R" ? [{ t: "I", a: "COM", b: "+", i0: 1e-4, k: "m" }, { t: "R", a: "+", b: "COM", r: 1e9 }]
      : [{ t: "R", a: "+", b: "COM", r: 1e7, k: "m" }],
    frame: (p, E) => {
      const m = p.props.mode || "V";
      if (m === "A") return { txt: fmt(E.avgI(E.el(p, "m")), "A") };
      if (m === "R") { const v = E.vdAvg(p, "+", "COM"); return { txt: v > 9.5 || v < 0 ? "OL" : fmt(v / 1e-4, "Ω") }; }
      return { txt: fmt(E.vdAvg(p, "+", "COM"), "V") };
    },
    render: (p, s) => { if (!s) { D.setK(p, "val", "text", "0.00"); return; } D.setK(p, "val", "text", s.txt[0]); D.setK(p, "unit", "text", s.txt[1]); },
  },
  oscilloscope: {
    draw: D.scope, name: "أوسيلوسكوب (راسم إشارات)", cat: "instrument", props: { tdiv: "0.001" },
    opts: { tdiv: ["الزمن لكل مربع", [["0.0001", "0.1 مللي ثانية"], ["0.0005", "0.5 مللي ثانية"], ["0.001", "1 مللي ثانية"], ["0.005", "5 مللي ثانية"], ["0.01", "10 مللي ثانية"], ["0.1", "100 مللي ثانية"], ["1", "1 ثانية"]]] },
    model: () => [{ t: "R", a: "+", b: "-", r: 1e7, k: "m" }],
    scope: true,
    frame: (p, E) => E.scopeTrace(p),
    render: (p, s) => scopeRender(p, s),
  },
  "func-gen": {
    draw: D.fgen, name: "مولّد دوال", cat: "instrument", props: { wave: "sine", freq: "50", amp: "5", off: "0" }, dynamic: true,
    opts: { wave: ["شكل الموجة", [["sine", "جيبية"], ["square", "مربعة"], ["tri", "مثلثية"]]],
      freq: ["التردد", [["1", "1 Hz"], ["5", "5 Hz"], ["10", "10 Hz"], ["50", "50 Hz"], ["100", "100 Hz"], ["500", "500 Hz"], ["1000", "1 kHz"]]],
      amp: ["السعة (القمة)", [["1", "1 V"], ["2.5", "2.5 V"], ["5", "5 V"], ["10", "10 V"]]],
      off: ["الإزاحة", [["0", "0 V"], ["2.5", "2.5 V"], ["5", "5 V"]]] },
    model: () => [{ t: "V", a: "+", b: "-", v: 0, r: 50, k: "v" }],
    tick: (p, E) => {
      const f = +p.props.freq || 50, a = +p.props.amp || 5, o = +p.props.off || 0, ph = (E.t * f) % 1;
      const w = p.props.wave === "square" ? (ph < 0.5 ? 1 : -1) : p.props.wave === "tri" ? 1 - 4 * Math.abs(ph - 0.5) : Math.sin(2 * Math.PI * ph);
      E.el(p, "v").v = o + a * w;
    },
    maxDt: p => 1 / (+p.props.freq || 50) / 40,
    frame: p => ({ a: `${{ sine: "∿", square: "⊓", tri: "⋀" }[p.props.wave] || "∿"} ${p.props.freq} Hz`, b: `${p.props.amp} V  +${p.props.off} V` }),
    render: (p, s) => { D.setK(p, "val", "text", s?.a || ""); D.setK(p, "val2", "text", s?.b || ""); },
  },
  psu: {
    draw: D.psu, name: "مصدر طاقة", cat: "instrument", props: { v: "5", ilim: "1" },
    opts: { v: ["الجهد", [["1.5", "1.5 V"], ["3.3", "3.3 V"], ["5", "5 V"], ["9", "9 V"], ["12", "12 V"], ["24", "24 V"]]], ilim: ["حد التيار", [["0.1", "0.1 A"], ["0.5", "0.5 A"], ["1", "1 A"], ["3", "3 A"]]] },
    model: p => [{ t: "V", a: "+", b: "-", v: +p.props.v || 5, r: 0.01, k: "v" }],
    tick: (p, E) => { const el = E.el(p, "v"), lim = +p.props.ilim || 1, set = +p.props.v || 5; el.v = p.st.cc ? Math.max(0, el.v * Math.min(1, lim / Math.max(1e-9, Math.abs(el.i)))) : set; el.r = p.st.cc ? 0.01 : 0.01; },
    frame: (p, E) => {
      const el = E.el(p, "v"), i = E.avgI(el), lim = +p.props.ilim || 1;
      if (!p.st.cc && i > lim * 1.02) p.st.cc = true; else if (p.st.cc && i < lim * 0.9 && E.el(p, "v").v >= (+p.props.v || 5) - 0.01) p.st.cc = false;
      return { v: E.vdAvg(p, "+", "-"), i, cc: p.st.cc };
    },
    render: (p, s) => { D.setK(p, "v", "text", (s?.v ?? 0).toFixed(2) + "V"); D.setK(p, "a", "text", Math.abs(s?.i ?? 0).toFixed(3) + "A"); D.setK(p, "cc", "fill", s?.cc ? "#ff6b6b" : "#868e96"); },
  },

  // ------------------------------------------------ أخرى
  note: { draw: D.note, name: "ملاحظة نصية", cat: "other", props: { text: "ملاحظة" }, nonElectrical: true, textProp: "text" },
};

// ---------------------------------------------------------------- بوابات منطقية (74HC)
const GATES = { "74hc00": ["NAND", (a, b) => !(a && b)], "74hc02": ["NOR", (a, b) => !(a || b)], "74hc08": ["AND", (a, b) => a && b], "74hc32": ["OR", (a, b) => a || b], "74hc86": ["XOR", (a, b) => !!a !== !!b] };
for (const [id, [nm, f]] of Object.entries(GATES)) {
  // 74HC02 ترتيبه مختلف: الخرج قبل الدخلين
  const nor = id === "74hc02";
  const g = nor ? [["1", "2", "3"], ["4", "5", "6"], ["10", "8", "9"], ["13", "11", "12"]] : [["3", "1", "2"], ["6", "4", "5"], ["8", "9", "10"], ["11", "12", "13"]];
  const names = Array.from({ length: 14 }, (_, i) => String(i + 1));
  const lab = []; g.forEach(([o, a, b], k) => { lab[+o - 1] = `${k + 1}Y (خرج)`; lab[+a - 1] = `${k + 1}A`; lab[+b - 1] = `${k + 1}B`; }); lab[6] = "GND"; lab[13] = "VCC";
  PARTS[id] = {
    draw: () => D.dip(14, id.toUpperCase(), lab, "4 × " + nm), name: `بوابات ${nm} ‏(${id.toUpperCase()})`, cat: "logic",
    model: () => g.map(([o]) => ({ t: "V", a: o, b: "7", v: 0, r: 1e8, k: "o" + o })).concat([{ t: "R", a: "14", b: "7", r: 20000 }]),
    digital: { vcc: "14", gnd: "7", inputs: g.flatMap(([, a, b]) => [a, b]), outputs: g.map(([o]) => o), eval: (p, lv) => { const r = {}; for (const [o, a, b] of g) r[o] = f(lv[a], lv[b]) ? 1 : 0; return r; } },
  };
  void names;
}
PARTS["74hc04"] = {
  draw: () => D.dip(14, "74HC04", ["1A", "1Y", "2A", "2Y", "3A", "3Y", "GND", "4Y", "4A", "5Y", "5A", "6Y", "6A", "VCC"], "6 × NOT"), name: "بوابات NOT ‏(74HC04)", cat: "logic",
  model: () => ["2", "4", "6", "8", "10", "12"].map(o => ({ t: "V", a: o, b: "7", v: 0, r: 1e8, k: "o" + o })).concat([{ t: "R", a: "14", b: "7", r: 20000 }]),
  digital: { vcc: "14", gnd: "7", inputs: ["1", "3", "5", "9", "11", "13"], outputs: ["2", "4", "6", "8", "10", "12"], eval: (p, lv) => ({ 2: lv[1] ? 0 : 1, 4: lv[3] ? 0 : 1, 6: lv[5] ? 0 : 1, 8: lv[9] ? 0 : 1, 10: lv[11] ? 0 : 1, 12: lv[13] ? 0 : 1 }) },
};

// ---------------------------------------------------------------- سلوك مشترك للشاشات والمحركات
function lcdParallel(p, E, cols, rows) {
  const lcd = p.st.lcd = new HD44780(cols, rows);
  E.on(p, "E", lv => {
    if (lv) return;   // الحافة الهابطة لـ E
    const d8 = [0, 1, 2, 3, 4, 5, 6, 7].reduce((a, i) => a | ((E.level(p, "D" + i) ? 1 : 0) << i), 0);
    lcd.strobe(E.level(p, "RS") ? 1 : 0, d8, d8 >> 4);
  });
}
function lcdI2c(p, E, cols, rows) {
  const lcd = p.st.lcd = new HD44780(cols, rows);
  const a = parseInt(p.props.addr || "0x20", 16);
  const bp = p.st.bp = new LcdBackpack(lcd, a === 0x20 ? "mcp23008" : "pcf8574");
  E.i2c(p, "SDA", "SCL", a, bp);
}
function lcdFrame(p, E) { return { power: E.vd(p, "VDD", "VSS") > 4, light: E.avgI(E.el(p, "bl")) > 0.001 }; }
function lcdRender(p, s) {
  const el = p.w, lcd = p.st.lcd, n = lcd ? lcd.cols * lcd.rows : (p.type.includes("2004") ? 80 : 32);
  const light = s?.power && (s.light ?? p.st.bp?.light ?? true);
  el.backlight = !!light;
  el.characters = s?.power && lcd ? lcd.chars() : new Uint8Array(n).fill(32);
  el.cursor = !!(s?.power && lcd?.on && lcd.cursor); el.blink = !!(s?.power && lcd?.on && lcd.blink);
  if (lcd) { const [x, y] = lcd.cursorXY(); el.cursorX = x; el.cursorY = y; }
}
function motorRot(p, s, k) {
  const g = p.el.querySelector(`[data-k="${k}"]`); if (!g) return;
  p.st.ang = ((p.st.ang || 0) + (s?.rpm || 0) / 60 * 360 / 60) % 360;
  g.style.transform = `rotate(${p.st.ang}deg)`;
}
function fmt(v, unit) {
  const a = Math.abs(v);
  if (unit === "Ω") { if (a >= 1e6) return [(v / 1e6).toFixed(2), "MΩ"]; if (a >= 1e3) return [(v / 1e3).toFixed(2), "kΩ"]; return [v.toFixed(1), "Ω"]; }
  if (a < 1 && a >= 1e-3) return [(v * 1000).toFixed(a < 0.01 ? 2 : 1), "m" + unit];
  if (a < 1e-3 && a > 0) return [(v * 1e6).toFixed(0), "µ" + unit];
  return [v.toFixed(2), unit];
}
function scopeRender(p, s) {
  const P = PITCH, W = P * 20, H = P * 14;
  if (!s?.pts?.length) { D.setK(p, "trace", "points", ""); D.setK(p, "info", "text", ""); return; }
  const vmax = s.vdiv * 4;
  const pts = s.pts.map(([x, v]) => `${(P + x * W).toFixed(1)},${(P * 8 - clamp(v / vmax, -1.05, 1.05) * H / 2).toFixed(1)}`).join(" ");
  D.setK(p, "trace", "points", pts);
  D.setK(p, "info", "text", `${s.vdiv} V/div   ${s.tdivTxt}/div   ${s.vpp.toFixed(2)} Vpp`);
}

// ---------------------------------------------------------------- لوحة التوصيل القديمة (للمشاريع المحفوظة قبل 4.4)
export const BB = { cols: 30, w: 33 * PITCH, h: 18 * PITCH };
const BB_ROWS = { a: 4, b: 5, c: 6, d: 7, e: 8, f: 10, g: 11, h: 12, i: 13, j: 14 };
const BB_RAILS = { tn: 1, tp: 2, bn: 16, bp: 17 };
export function bbPins() {
  const pins = [];
  for (let c = 1; c <= BB.cols; c++) {
    const x = (c + 1) * PITCH;
    for (const [r, y] of Object.entries(BB_ROWS)) pins.push({ name: r + c, x, y: y * PITCH });
    for (const [r, y] of Object.entries(BB_RAILS)) pins.push({ name: r + "." + c, x, y: y * PITCH });
  }
  return pins;
}
export function bbShort() {
  const g = [];
  for (let c = 1; c <= BB.cols; c++) { g.push("abcde".split("").map(r => r + c)); g.push("fghij".split("").map(r => r + c)); }
  for (const r of Object.keys(BB_RAILS)) g.push(Array.from({ length: BB.cols }, (_, i) => r + "." + (i + 1)));
  return g;
}
export function bbSvg() {
  const P = PITCH, W = BB.w, H = BB.h;
  let s = `<svg xmlns="http://www.w3.org/2000/svg" width="${W}" height="${H}" viewBox="0 0 ${W} ${H}">`;
  s += `<rect x="0.5" y="0.5" width="${W - 1}" height="${H - 1}" rx="6" fill="#f3f1ea" stroke="#d6d2c4"/>`;
  s += `<rect x="4" y="${9 * P - 3}" width="${W - 8}" height="6" rx="2" fill="#e3e0d5"/>`;
  for (const [r, y] of Object.entries(BB_RAILS)) {
    const c = r.endsWith("p") ? "#e03131" : "#1971c2", ly = y * P + (r.endsWith("n") ? -6 : 6);
    s += `<line x1="${P * 1.4}" y1="${ly}" x2="${W - P * 1.4}" y2="${ly}" stroke="${c}" stroke-width="1.2"/>`;
    s += `<text x="${P * 0.7}" y="${y * P + 3}" font-size="9" font-family="Segoe UI,Arial" fill="${c}" text-anchor="middle">${r.endsWith("p") ? "+" : "−"}</text>`;
  }
  for (let c = 1; c <= BB.cols; c++) {
    const x = (c + 1) * P;
    if (c === 1 || c % 5 === 0) for (const y of [3 * P + 1, 15 * P + 2]) s += `<text x="${x}" y="${y}" font-size="6.5" font-family="Segoe UI,Arial" fill="#868e96" text-anchor="middle">${c}</text>`;
    for (const y of [...Object.values(BB_ROWS), ...Object.values(BB_RAILS)]) s += `<rect x="${x - 1.6}" y="${y * P - 1.6}" width="3.2" height="3.2" rx="0.6" fill="#3d3d3d"/>`;
  }
  for (const [r, y] of Object.entries(BB_ROWS)) s += `<text x="${P * 0.9}" y="${y * P + 2.5}" font-size="6.5" font-family="Segoe UI,Arial" fill="#868e96" text-anchor="middle">${r}</text>`;
  return s + "</svg>";
}
/** رسم أي لوحة توصيل ← { svg (كامل)، pins، short، w، h } */
export function bbGeom(type) {
  if (type === "breadboard") return { svg: bbSvg(), pins: bbPins(), short: bbShort(), w: BB.w, h: BB.h };
  const def = PARTS[type], g = def.draw();
  return { svg: `<svg xmlns="http://www.w3.org/2000/svg" width="${g.w}" height="${g.h}" viewBox="0 0 ${g.w} ${g.h}">${g.svg}</svg>`, pins: g.pins, short: def.shortOf(), w: g.w, h: g.h };
}
export const isBB = type => !!PARTS[type]?.bb;

/** قائمة القطع بالترتيب (للمكتبة) */
export const PALETTE = Object.keys(PARTS).filter(k => !PARTS[k].legacy);

/** اسم الطرف بالعربي للتلميح */
export function pinLabel(type, pin, local) {
  if (isBB(type)) {
    const m = /^([tb])([np])\.(\d+)$/.exec(pin);
    return m ? `خط ${m[2] === "p" ? "الموجب (+)" : "السالب (−)"} ${m[1] === "t" ? "العلوي" : "السفلي"}` : `ثقب ${pin}`;
  }
  const ar = PARTS[type]?.pinAr?.[pin] || local?.label;
  return ar ? `${pin} — ${ar}` : pin;
}

/** لون السلك الافتراضي حسب الطرف */
export function wireColor(pin) {
  if (/^GND|^VSS$|^K$|^COM$|[tb]n\.|^C$|^-$/.test(pin)) return "#212529";
  if (/^5V$|^VCC$|^VDD$|^V\+$|^VIN$|[tb]p\.|^\+$|^\+Vs$/.test(pin)) return "#e03131";
  if (/^3\.3V$|^3V3$/.test(pin)) return "#f08c00";
  return null;
}
export const WIRE_COLORS = [["#2f9e44", "أخضر"], ["#1971c2", "أزرق"], ["#f08c00", "برتقالي"], ["#e03131", "أحمر"], ["#212529", "أسود"], ["#f8f9fa", "أبيض"], ["#ae3ec9", "بنفسجي"], ["#fab005", "أصفر"], ["#868e96", "رمادي"], ["#8b5a2b", "بني"]];
export { IR_KEYS };
