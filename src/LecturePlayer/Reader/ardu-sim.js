// المتحكمات في محاكي أردوينو فوق avr8js (MIT): أونو ونانو (ATmega328P بتردد 16 ميجاهرتز) وATtiny85 (8 ميجاهرتز).
// بيشغّل ملف hex الناتج من المترجم ويقرأ/يكتب أطراف اللوحة:
//   أونو: الأطراف الرقمية 0–13 (المنفذ D ثم B)، والتناظرية A0–A5 = 14–19 (المنفذ C)، وATtiny85: PB0–PB5 = 0–5.
//   الشاشة التسلسلية (USART0)، المحوّل التناظري (ADC)، الذاكرة الدائمة (EEPROM)، وI2C (TWI) لشاشات وحساسات I2C.
// كل تغيير في حالة طرف (خرج عالي/منخفض، دخل، دخل بمقاومة سحب) بيتسجّل بوقته بالظبط: الحلّال الكهربي
// بيقسّم كل إطار على الفترات دي (فالـ PWM بيتحسب صح)، ونقاط التوقف بتوقف كل اللوحات مع بعض.
import {
  CPU, avrInstruction, AVRTimer, AVRIOPort, AVRUSART, AVRADC, AVREEPROM, EEPROMMemoryBackend, PinState, AVRTWI,
  ATtinyTimer1, attinyTimer1Config,
  timer0Config, timer1Config, timer2Config, portBConfig, portCConfig, portDConfig, usart0Config, adcConfig, eepromConfig, twiConfig,
} from "./lib/sci/avr8js/avr8js.mjs";

export const FREQ = 16e6;

/** Intel HEX ← ذاكرة البرنامج (بايتات). بيرفض الملف لو فيه سطر تالف. */
export function parseHex(text, size = 0x8000) {
  const out = new Uint8Array(size);
  let base = 0, used = 0;
  for (const raw of String(text).split(/\r?\n/)) {
    const line = raw.trim();
    if (!line) continue;
    if (line[0] !== ":" || line.length < 11) throw new Error("ملف البرنامج تالف");
    const b = []; for (let i = 1; i < line.length; i += 2) b.push(parseInt(line.substr(i, 2), 16));
    const n = b[0], addr = (b[1] << 8) | b[2], type = b[3];
    if (b.length !== n + 5 || (b.reduce((a, x) => a + x, 0) & 0xff) !== 0) throw new Error("ملف البرنامج تالف");
    if (type === 0) {
      for (let i = 0; i < n; i++) { const a = base + addr + i; if (a < size) { out[a] = b[4 + i]; used = Math.max(used, a + 1); } }
    } else if (type === 1) break;
    else if (type === 2) base = ((b[4] << 8) | b[5]) << 4;
    else if (type === 4) base = ((b[4] << 8) | b[5]) << 16;
  }
  if (!used) throw new Error("ملف البرنامج فارغ");
  return out;
}

/** رقم الطرف ← [المنفذ، رقم البت]: 0–7 = D، 8–13 = B، 14–19 (A0–A5) = C */
export const pinPort = p => p < 8 ? [0, p] : p < 14 ? [1, p - 8] : p < 20 ? [2, p - 14] : null;
export const pinName = p => p >= 14 ? "A" + (p - 14) : String(p);

// ---------------------------------------------------------------- ATtiny85 (عناوين مساحة البيانات = I/O + 0x20)
const tinyPortB = { PIN: 0x36, DDR: 0x37, PORT: 0x38, pinChange: { PCIE: 5, PCICR: 0x5b, PCIFR: 0x5a, PCMSK: 0x35, pinChangeInterrupt: 2, mask: 0x3f, offset: 0 },
  externalInterrupts: [null, null, { EICR: 0x55, EIMSK: 0x5b, EIFR: 0x5a, index: 6, iscOffset: 0, interrupt: 1 }] };
const tinyTimer0 = { bits: 8, captureInterrupt: 0, compAInterrupt: 10, compBInterrupt: 11, compCInterrupt: 0, ovfInterrupt: 5,
  TIFR: 0x58, OCRA: 0x49, OCRB: 0x48, OCRC: 0, ICR: 0, TCNT: 0x52, TCCRA: 0x4a, TCCRB: 0x53, TCCRC: 0, TIMSK: 0x59,
  dividers: { 0: 0, 1: 1, 2: 8, 3: 64, 4: 256, 5: 1024, 6: 0, 7: 0 },
  compPortA: 0x38, compPinA: 0, compPortB: 0x38, compPinB: 1, compPortC: 0, compPinC: 0, externalClockPort: 0x38, externalClockPin: 2,
  TOV: 2, OCFA: 16, OCFB: 8, OCFC: 0, TOIE: 2, OCIEA: 16, OCIEB: 8, OCIEC: 0 };
// ADC في ATtiny85: ADMUX 0x27 ، ADCSRA 0x26 ، ADCH/L 0x25/0x24 ، المقاطعة رقم 8
const tinyAdc = { ADMUX: 0x27, ADCSRA: 0x26, ADCSRB: 0x23, ADCL: 0x24, ADCH: 0x25, DIDR0: 0x34, adcInterrupt: 8, numChannels: 4, muxInputMask: 0x0f,
  muxChannels: { 0: { type: 0, channel: 0 }, 1: { type: 0, channel: 1 }, 2: { type: 0, channel: 2 }, 3: { type: 0, channel: 3 }, 12: { type: 2, voltage: 1.1 }, 13: { type: 2, voltage: 0 }, 15: { type: 3 } },
  adcReferences: [0, 1, 2, 4, 0, 1, 3, 3] };
const tinyEeprom = { eepromReadyInterrupt: 6, EECR: 0x3c, EEDR: 0x3d, EEARL: 0x3e, EEARH: 0x3f, eraseCycles: 28800, writeCycles: 28800 };

/**
 * اللوحات المدعومة: الأطراف (اسم الطرف في الرسم ← رقم داخلي)، المنافذ، ترددها، وذاكرتها.
 * analog: رقم الطرف ← قناة ADC
 */
export const BOARDS = {
  uno: { name: "Arduino Uno R3", mcu: "atmega328p", fqbn: "arduino:avr:uno", freq: 16e6, flash: 0x8000, sram: 2048, eeprom: 1024, pins: 20,
    analog: { 14: 0, 15: 1, 16: 2, 17: 3, 18: 4, 19: 5 }, extraAnalog: { A6: 6, A7: 7 }, serial: true, twi: true },
  nano: { name: "Arduino Nano", mcu: "atmega328p", fqbn: "arduino:avr:nano", freq: 16e6, flash: 0x8000, sram: 2048, eeprom: 1024, pins: 20,
    analog: { 14: 0, 15: 1, 16: 2, 17: 3, 18: 4, 19: 5 }, extraAnalog: { A6: 6, A7: 7 }, serial: true, twi: true },
  attiny85: { name: "ATtiny85", mcu: "attiny85", fqbn: "attiny:avr:ATtinyX5:cpu=attiny85,clock=internal8", freq: 8e6, flash: 0x2000, sram: 512, eeprom: 512, pins: 6,
    analog: { 5: 0, 2: 1, 4: 2, 3: 3 }, serial: false, twi: false },
};

const STATE = { [PinState.High]: "H", [PinState.Low]: "L", [PinState.Input]: "Z", [PinState.InputPullUp]: "P" };

export class Mcu {
  constructor(hex, board = "uno") {
    const B = this.board = BOARDS[board] || BOARDS.uno;
    this.kind = BOARDS[board] ? board : "uno";
    this.freq = B.freq;
    this.program = new Uint16Array(B.flash / 2);
    new Uint8Array(this.program.buffer).set(parseHex(hex, B.flash));
    const cpu = this.cpu = new CPU(this.program, B.sram);
    if (B.mcu === "attiny85") {
      this.ports = [new AVRIOPort(cpu, tinyPortB)];
      this.timers = [new AVRTimer(cpu, tinyTimer0), new ATtinyTimer1(cpu, attinyTimer1Config, B.freq)];
      this.adc = new AVRADC(cpu, tinyAdc);
      this.eeprom = new AVREEPROM(cpu, new EEPROMMemoryBackend(B.eeprom), tinyEeprom);
      this.portOf = p => p < 6 ? [0, p] : null;
    } else {
      this.timers = [new AVRTimer(cpu, timer0Config), new AVRTimer(cpu, timer1Config), new AVRTimer(cpu, timer2Config)];
      this.ports = [new AVRIOPort(cpu, portDConfig), new AVRIOPort(cpu, portBConfig), new AVRIOPort(cpu, portCConfig)];
      this.usart = new AVRUSART(cpu, usart0Config, B.freq);
      this.adc = new AVRADC(cpu, adcConfig);
      this.eeprom = new AVREEPROM(cpu, new EEPROMMemoryBackend(B.eeprom), eepromConfig);
      this.twi = new AVRTWI(cpu, twiConfig, B.freq);
      this.portOf = pinPort;
    }
    for (let i = 0; i < this.adc.channelValues.length; i++) this.adc.channelValues[i] = 0;
    this.N = B.pins;
    // حالة كل طرف: المستوى + حالة القيادة (H/L/Z/P) + قياسات النافذة الحالية
    this.pin = Array.from({ length: this.N }, () => ({ level: 0, mode: "in", drive: "Z", since: 0, high: 0, rises: 0, rise: 0, pulse: 0, pulseAt: -1 }));
    this.win0 = 0;
    this.watchers = new Set();        // (pin, level, cycles) عند تغيّر المستوى
    this.drivers = new Set();         // (pin, drive, cycles) عند تغيّر القيادة (للحلّال وللمسارات الرقمية السريعة)
    this.log = [];                    // [cycles, pin, drive] منذ آخر قراءة
    this.ports.forEach((port, pi) => port.addListener(() => this._scan(pi)));

    this.onSerial = null;             // (byte) ← بايت خارج من اللوحة
    this.rxQueue = [];
    this.baud = 9600; this.txAt = 0;
    if (this.usart) {
      this.usart.onByteTransmit = b => { this.txAt = performance.now(); this.onSerial?.(b); for (const f of this.txLinks) f(b); };
      this.usart.onConfigurationChange = () => {
        // UBRR بيدّي سرعة تقريبية (9615 بدل 9600): نعرض أقرب سرعة قياسية
        const b = this.usart.baudRate, std = [300, 1200, 2400, 4800, 9600, 14400, 19200, 28800, 31250, 38400, 57600, 74880, 115200, 230400, 250000, 500000, 1000000, 2000000];
        const n = std.reduce((a, x) => Math.abs(x - b) < Math.abs(a - b) ? x : a, std[0]);
        this.baud = Math.abs(n - b) / n < 0.04 ? n : Math.round(b);
      };
    }
    this.txLinks = new Set();         // توصيل TX باللوحة دي بـ RX لوحة تانية
    if (this.twi) this.twi.eventHandler = new I2CBus(this.twi);

    this.running = false;
    this.paused = false;
    this.simMs = 0;
    this.speed = 1;
    this.bp = null;                   // نقاط التوقف: Uint8Array بعدد كلمات البرنامج
    this._chan = null;
  }

  get i2c() { return this.twi?.eventHandler; }

  _scan(pi) {
    const port = this.ports[pi], c = this.cpu.cycles;
    const base = this.kind === "attiny85" ? 0 : [0, 8, 14][pi], n = this.kind === "attiny85" ? 6 : pi === 0 ? 8 : 6;
    let fix = null;
    for (let b = 0; b < n; b++) {
      const st = port.pinState(b), p = this.pin[base + b];
      const drive = STATE[st];
      if (drive !== p.drive) {
        p.drive = drive;
        this.log.push(c, base + b, drive);
        for (const f of this.drivers) f(base + b, drive, c);
      }
      const mode = drive === "H" || drive === "L" ? "out" : drive === "P" ? "pullup" : "in";
      // avr8js مابيطبّقش مقاومة السحب الداخلية على سجل PIN: الطرف الحر بنقرّاه 1 مع INPUT_PULLUP و 0 من غيرها
      if (mode !== p.mode && mode !== "out" && p.ext === undefined) (fix ||= []).push([b, mode === "pullup"]);
      p.mode = mode;
      const lv = drive === "H" ? 1 : drive === "L" ? 0 : p.mode === "pullup" ? (p.ext ?? 1) : (p.ext ?? 0);
      if (lv === p.level) continue;
      if (p.level) { p.high += c - p.since; p.pulse = (c - p.rise) / (this.freq / 1e6); p.pulseAt = c; }
      else { p.rises++; p.rise = c; }
      p.level = lv; p.since = c;
      for (const w of this.watchers) w(base + b, lv, c);
    }
    if (fix) for (const [b, v] of fix) port.setPin(b, v);
  }

  /** مستوى الطرف الآن (0/1) */
  read(pin) { return this.pin[pin]?.level || 0; }
  mode(pin) { return this.pin[pin]?.mode || "in"; }
  drive(pin) { return this.pin[pin]?.drive || "Z"; }

  /** دخل رقمي من قطعة خارجية (زر، حساس…). null = الطرف حر (يرجع لمقاومة السحب أو صفر). */
  setDigital(pin, v) {
    const pp = this.portOf(pin); if (!pp) return;
    const p = this.pin[pin];
    const ext = v == null ? undefined : v ? 1 : 0;
    if (p.ext === ext && p.drive !== "H" && p.drive !== "L") return;
    p.ext = ext;
    this.ports[pp[0]].setPin(pp[1], v == null ? p.mode === "pullup" : !!v);
    this._scan(pp[0]);
  }
  /** دخل تناظري بالفولت (0–5) لطرف تناظري (رقم الطرف الداخلي أو اسم A6/A7). */
  setAnalogPin(pin, volts) {
    const ch = typeof pin === "string" ? this.board.extraAnalog?.[pin] : this.board.analog[pin];
    if (ch != null) this.adc.channelValues[ch] = Math.max(0, Math.min(5, +volts || 0));
  }
  /** (للتوافق) A0–A5 بالفولت */
  setAnalog(ch, volts) { if (ch >= 0 && ch < this.adc.channelValues.length) this.adc.channelValues[ch] = Math.max(0, Math.min(5, +volts || 0)); }

  /** نص للوحة عبر الشاشة التسلسلية (UTF-8) */
  serialWrite(text) { for (const b of new TextEncoder().encode(text)) this.rxQueue.push(b); }
  serialBytes(bytes) { for (const b of bytes) this.rxQueue.push(b & 255); }

  /** قياسات كل طرف منذ آخر قراءة: نسبة التشغيل (0–1)، التردد بالهرتز، عرض آخر نبضة بالميكروثانية. */
  sample() {
    const c = this.cpu.cycles, dt = c - this.win0, res = [];
    for (let i = 0; i < this.N; i++) {
      const p = this.pin[i];
      const high = p.high + (p.level ? c - p.since : 0);
      res.push({ level: p.level, mode: p.mode, drive: p.drive, duty: dt > 0 ? high / dt : p.level, hz: dt > 0 ? p.rises * this.freq / dt : 0, pulse: c - p.pulseAt < this.freq * 0.05 ? p.pulse : 0 });
      p.high = 0; p.rises = 0; p.since = c;
    }
    this.win0 = c;
    return res;
  }
  /** سجل تغيّرات الأطراف منذ آخر قراءة ← [cycles, pin, drive, …] */
  takeLog() { const l = this.log; this.log = []; return l; }

  /** نقاط التوقف (عناوين كلمات في البرنامج) */
  setBreakpoints(words) {
    if (!words?.length) { this.bp = null; return; }
    this.bp = new Uint8Array(this.program.length);
    for (const w of words) if (w >= 0 && w < this.bp.length) this.bp[w] = 1;
  }

  /** تنفيذ لحد عدد دورات، أو لحد نقطة توقف ← true لو وقف عند نقطة توقف */
  exec(endCycles, skipBp = false) {
    const cpu = this.cpu, bp = this.bp;
    if (this.lineHook) {
      // المصحح: البرنامج بيكتب رقم السطر في GPIOR1/2 قبل كل سطر ← نوقف لما السطر عليه نقطة توقف
      this.halt = false;
      while (cpu.cycles < endCycles) { avrInstruction(cpu); cpu.tick(); if (this.halt) { this.halt = false; this.simMs = cpu.cycles / this.freq * 1000; return true; } }
    } else if (!bp) { while (cpu.cycles < endCycles) { avrInstruction(cpu); cpu.tick(); } }
    else {
      let first = skipBp;
      while (cpu.cycles < endCycles) {
        if (bp[cpu.pc] && !first) { this.simMs = cpu.cycles / this.freq * 1000; return true; }
        first = false;
        avrInstruction(cpu); cpu.tick();
      }
    }
    if (this.rxQueue.length && this.usart && !this.usart.rxBusy) this.usart.writeByte(this.rxQueue.shift());
    this.simMs = cpu.cycles / this.freq * 1000;
    return false;
  }
  /**
   * المصحح بالأسطر: الكود المترجم فيه «GPIOR1=س>>8;GPIOR2=س&255;» في أول كل سطر (ardu-debug.js).
   * shouldStop(line) ← true يوقف التنفيذ بعد الكتابة مباشرة (قبل تنفيذ السطر).
   */
  setLineHook(shouldStop) {
    const [r1, r2] = this.kind === "attiny85" ? [0x32, 0x33] : [0x4a, 0x4b];
    const cpu = this.cpu;
    this.lineHook = shouldStop;
    if (!shouldStop) { delete cpu.writeHooks[r2]; return; }
    cpu.writeHooks[r2] = v => {
      cpu.data[r2] = v;
      const line = (cpu.data[r1] << 8) | v;
      this.line = line;
      if (this.lineHook?.(line)) this.halt = true;
      return true;
    };
  }
  /** قيمة من ذاكرة البيانات (للمتغيرات في المصحح) */
  peek(addr, size) { return this.cpu.data.slice(addr, addr + size); }
  /** تعليمة واحدة (للتنفيذ خطوة بخطوة) */
  stepOne() { avrInstruction(this.cpu); this.cpu.tick(); this.simMs = this.cpu.cycles / this.freq * 1000; }

  // تشغيل لوحة واحدة لوحدها (للتوافق ولفحوص البرنامج): بيستخدم المشغّل المشترك
  start() { Runner.add(this); }
  stop() { Runner.remove(this); }

  /** (للفحص) تشغيل بدون انتظار الزمن الحقيقي لعدد من الميلي ثانية */
  runFor(ms) {
    const end = this.cpu.cycles + ms * this.freq / 1000;
    while (this.cpu.cycles < end) this.exec(Math.min(end, this.cpu.cycles + 4000));
  }
}
/** للتوافق مع الكود القديم: أونو = Mcu("uno") */
export class Uno extends Mcu { constructor(hex) { super(hex, "uno"); } }

// ---------------------------------------------------------------- ناقل I2C (TWI): الأجهزة بتسجّل نفسها بعنوانها
export class I2CBus {
  constructor(twi) { this.twi = twi; this.devices = new Map(); this.cur = null; }
  attach(addr, dev) { this.devices.set(addr, dev); }
  detachAll() { this.devices.clear(); }
  start() { this.twi.completeStart(); }
  stop() { this.cur?.stop?.(); this.cur = null; this.twi.completeStop(); }
  connectToSlave(addr, write) {
    const d = this.devices.get(addr);
    this.cur = d || null;
    if (d) d.start?.(write);
    this.twi.completeConnect(!!d);
  }
  writeByte(v) { const ack = this.cur ? this.cur.write(v) !== false : false; this.twi.completeWrite(ack); }
  readByte(ack) { this.twi.completeRead(this.cur ? (this.cur.read?.(ack) ?? 0xff) & 255 : 0xff); }
}

// ---------------------------------------------------------------- المشغّل المشترك: كل اللوحات بنفس الزمن
/**
 * بيشغّل كل اللوحات المضافة مع بعض بالزمن الحقيقي (أو أبطأ لو الجهاز مش ملاحق).
 * لو فيه توصيل رقمي سريع بين لوحتين (SoftwareSerial مثلًا) بنقسّم الزمن لشرائح صغيرة عشان التوقيت يفضل مظبوط.
 */
export const Runner = {
  mcus: new Set(), running: false, paused: false, fine: false, simT: 0, speed: 1,
  onBreak: null, onTick: null,
  add(m) {
    if (!this.mcus.size) this.simT = 0;
    m.running = true; this.mcus.add(m);
    if (!this.running) this.startLoop();
  },
  remove(m) {
    m.running = false; this.mcus.delete(m);
    if (!this.mcus.size) this.stopLoop();
  },
  clear() { for (const m of this.mcus) m.running = false; this.mcus.clear(); this.stopLoop(); this.paused = false; },
  /** زمن المحاكاة (بالثواني) */
  get t() { let t = 0; for (const m of this.mcus) t = Math.max(t, m.cpu.cycles / m.freq); return t; },
  startLoop() {
    this.running = true; this.paused = false;
    this._t0 = performance.now(); this._s0 = this.t; this._rt = this._t0; this._rs = this._s0;
    this._chan ||= new MessageChannel();
    this._chan.port2.onmessage = () => this._loop();
    this._loop();
  },
  stopLoop() { this.running = false; clearTimeout(this._timer); },
  pause() { this.paused = true; clearTimeout(this._timer); },
  resume() { if (!this.running) return; this.paused = false; this._t0 = performance.now(); this._s0 = this.t; this._skipBp = true; this._loop(); },
  /** تقدّم كل اللوحات لحد زمن معيّن (بالثواني) ← اللوحة اللي وقفت عند نقطة توقف أو null */
  advance(tEnd) {
    const list = [...this.mcus];
    const slice = this.fine ? 2e-6 : 2.5e-3;
    let skip = !!this._skipBp; this._skipBp = false;
    for (let t = this.t; t < tEnd - 1e-12;) {
      const t2 = Math.min(tEnd, t + slice);
      for (const m of list) {
        if (m.exec(Math.round(t2 * m.freq), skip)) { return m; }
      }
      skip = false;
      t = t2;
    }
    return null;
  },
  _loop() {
    if (!this.running || this.paused) return;
    const now = performance.now(), deadline = now + 12;
    let target = this._s0 + (now - this._t0) / 1000;
    // الجهاز أبطأ من اللوحة الحقيقية: مانحاولش نلحق أكتر من ربع ثانية (المحاكاة بتبطأ بدل ما الواجهة تقف)
    if (target - this.t > 0.25) { this._s0 = this.t; this._t0 = now; target = this.t + 1 / 60; }
    let hit = null;
    while (this.t < target - 1e-9 && performance.now() < deadline) {
      hit = this.advance(Math.min(target, this.t + 0.004));
      if (hit) break;
    }
    if (now - this._rt >= 1000) { this.speed = Math.min(1, (this.t - this._rs) / ((now - this._rt) / 1000)); this._rt = now; this._rs = this.t; for (const m of this.mcus) m.speed = this.speed; }
    if (hit) { this.pause(); this.onBreak?.(hit); return; }
    if (this.t < target - 1e-9) this._chan.port1.postMessage(0);
    else this._timer = setTimeout(() => this._loop(), 4);
  },
};
