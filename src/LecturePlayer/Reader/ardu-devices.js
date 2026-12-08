// أجهزة رقمية جوه محاكي أردوينو (بتشتغل بتوقيت المعالج بالظبط، مش بإطار الرسم):
//   شاشة LCD (وحدة HD44780 بوضع 4 و 8 بت) — موسّع I2C للشاشة (PCF8574 و MCP23008)
//   شاشة OLED ‏SSD1306 (I2C) — بكسلات NeoPixel ‏(WS2812) — إشارة ريموت الأشعة تحت الحمراء (NEC)
//   حساس DHT22 — ساعة DS1307 — حساس الحركة MPU6050

// ---------------------------------------------------------------- وحدة تحكم شاشة LCD (HD44780)
export class HD44780 {
  constructor(cols = 16, rows = 2) { this.cols = cols; this.rows = rows; this.reset(); }
  reset() { this.ddram = new Uint8Array(128).fill(32); this.cgram = new Uint8Array(64); this.addr = 0; this.cg = false; this.inc = 1; this.shiftOn = false; this.on = false; this.cursor = false; this.blink = false; this.shift = 0; this.bits8 = true; this.half = null; this.lines = 2; this.dirty = true; }
  /** نبضة E: rs + بيانات (8 بت في وضع 8، أو الأربعة العليا في وضع 4) */
  strobe(rs, d8, d4) {
    if (this.bits8) return this.exec(rs, d8);
    if (this.half == null) { this.half = d4; return; }
    const v = (this.half << 4) | d4; this.half = null;
    this.exec(rs, v);
  }
  exec(rs, v) {
    this.dirty = true;
    if (rs) {
      if (this.cg) { this.cgram[this.addr & 63] = v & 31; this.addr = (this.addr + 1) & 63; return; }
      this.ddram[this.addr & 127] = v; this.move();
      if (this.shiftOn) this.shift += this.inc;
      return;
    }
    if (v & 0x80) { this.cg = false; this.addr = v & 0x7f; }
    else if (v & 0x40) { this.cg = true; this.addr = v & 0x3f; }
    else if (v & 0x20) { if (!(v & 0x10)) { this.bits8 = false; this.half = null; } else this.bits8 = true; this.lines = v & 0x08 ? 2 : 1; }
    else if (v & 0x10) { if (v & 0x08) this.shift += v & 0x04 ? -1 : 1; else this.addr = (this.addr + (v & 0x04 ? 1 : -1)) & 0x7f; }
    else if (v & 0x08) { this.on = !!(v & 4); this.cursor = !!(v & 2); this.blink = !!(v & 1); }
    else if (v & 0x04) { this.inc = v & 2 ? 1 : -1; this.shiftOn = !!(v & 1); }
    else if (v & 0x02) { this.addr = 0; this.shift = 0; this.cg = false; }
    else if (v & 0x01) { this.ddram.fill(32); this.addr = 0; this.shift = 0; this.inc = 1; this.cg = false; }
  }
  move() {
    let a = this.addr + this.inc;
    if (this.addr < 0x40 && a > 0x27) a = 0x40; else if (this.addr >= 0x40 && a > 0x67) a = 0;
    else if (a < 0) a = 0x67; else if (this.addr >= 0x40 && a < 0x40) a = 0x27;
    this.addr = a;
  }
  /** عنوان أول حرف في كل سطر (16×2: 0 و 0x40 — 20×4: 0 و 0x40 و 0x14 و 0x54) */
  rowBase(r) { return [0, 0x40, this.cols, 0x40 + this.cols][r]; }
  /** الحروف الظاهرة */
  chars() {
    const n = this.cols * this.rows, out = new Uint8Array(n).fill(32);
    if (!this.on) return out;
    for (let r = 0; r < this.rows; r++) for (let c = 0; c < this.cols; c++) {
      const i = (((c + this.shift) % 40) + 40) % 40;
      out[r * this.cols + c] = this.ddram[(this.rowBase(r) + i) & 127];
    }
    return out;
  }
  cursorXY() {
    const a = this.addr & 0x7f;
    for (let r = this.rows - 1; r >= 0; r--) { const b = this.rowBase(r); if (a >= b && a < b + 40) return [a - b - this.shift, r]; }
    return [0, 0];
  }
}

/** موسّع I2C للشاشة: PCF8574 (العنوان 0x27 أو 0x3F) أو MCP23008 (مكتبة Adafruit_LiquidCrystal، العنوان 0x20) */
export class LcdBackpack {
  constructor(lcd, chip = "pcf8574") { this.lcd = lcd; this.chip = chip; this.light = true; this.out = 0; this.reg = null; this.regs = new Uint8Array(11); this.regs[0] = 0xff; this.lastE = 0; this.first = true; }
  // بداية جديدة (ولو إعادة بدء قبل القراءة): أول بايت مكتوب بعدها رقم سجل، والقراءة بتكمّل من آخر سجل
  start() { this.first = true; }
  stop() { }
  _apply(v) {
    let rs, e, d4, bl;
    if (this.chip === "pcf8574") { rs = v & 1; e = (v >> 2) & 1; bl = (v >> 3) & 1; d4 = (v >> 4) & 15; }
    else { rs = (v >> 1) & 1; e = (v >> 2) & 1; d4 = (v >> 3) & 15; bl = (v >> 7) & 1; }
    if (this.lastE && !e) this.lcd.strobe(rs, d4 << 4, d4);
    this.lastE = e;
    if (this.light !== !!bl) { this.light = !!bl; this.lcd.dirty = true; }
  }
  write(v) {
    if (this.chip === "pcf8574") { this.out = v; this._apply(v); return true; }
    // MCP23008: أول بايت = رقم السجل، وبعده البيانات (والرقم بيزيد تلقائيًا)
    if (this.first) { this.first = false; this.reg = v % 11; return true; }
    this.regs[this.reg] = v;
    if (this.reg === 9 || this.reg === 10) { this.regs[10] = v; this._apply(v & ~this.regs[0]); }
    this.reg = (this.reg + 1) % 11;
    return true;
  }
  read() {
    if (this.chip === "pcf8574") return this.out;
    const r = this.reg ?? 0; const v = r === 9 ? this.regs[10] : this.regs[r]; this.reg = (r + 1) % 11; return v;
  }
}

// ---------------------------------------------------------------- شاشة OLED ‏SSD1306 ‏(128×64، I2C)
export class SSD1306 {
  constructor(w = 128, h = 64) {
    this.w = w; this.h = h; this.pages = h / 8;
    this.gd = new Uint8Array(w * this.pages);
    this.col = 0; this.page = 0; this.c0 = 0; this.c1 = w - 1; this.p0 = 0; this.p1 = this.pages - 1;
    this.mode = 2; this.on = false; this.invert = false; this.contrast = 0x7f; this.dirty = true;
    this.ctrl = null; this.co = false; this.cmd = []; this.need = 0;
  }
  start() { this.ctrl = null; }
  stop() { }
  write(v) {
    // أول بايت بعد البداية = بايت تحكم (0x00 أوامر، 0x40 بيانات)؛ لو بت Co = 1 يبقى البايت اللي بعد البيانات تحكم تاني
    if (this.ctrl == null) { this.ctrl = v; this.co = !!(v & 0x80); return true; }
    if (this.ctrl & 0x40) this.data(v); else this.command(v);
    if (this.co) this.ctrl = null;
    return true;
  }
  command(v) {
    if (this.need) { this.cmd.push(v); if (--this.need) return; return this.exec(this.cmd); }
    const N = { 0x81: 1, 0x20: 1, 0x21: 2, 0x22: 2, 0xa8: 1, 0xd3: 1, 0xd5: 1, 0xd9: 1, 0xda: 1, 0xdb: 1, 0x8d: 1, 0x26: 6, 0x27: 6, 0x29: 5, 0x2a: 5, 0xa3: 2 };
    if (N[v]) { this.cmd = [v]; this.need = N[v]; return; }
    this.exec([v]);
  }
  exec(c) {
    const v = c[0]; this.dirty = true;
    if (v === 0xae) this.on = false; else if (v === 0xaf) this.on = true;
    else if (v === 0xa6) this.invert = false; else if (v === 0xa7) this.invert = true;
    else if (v === 0x81) this.contrast = c[1];
    else if (v === 0x20) this.mode = c[1] & 3;
    else if (v === 0x21) { this.c0 = c[1] & 127; this.c1 = c[2] & 127; this.col = this.c0; }
    else if (v === 0x22) { this.p0 = c[1] & 7; this.p1 = c[2] & 7; this.page = this.p0; }
    else if (v >= 0xb0 && v <= 0xb7) this.page = v & 7;
    else if (v <= 0x0f) this.col = (this.col & 0xf0) | v;
    else if (v >= 0x10 && v <= 0x1f) this.col = (this.col & 0x0f) | ((v & 15) << 4);
  }
  data(v) {
    this.dirty = true;
    if (this.page < this.pages && this.col < this.w) this.gd[this.page * this.w + this.col] = v;
    if (this.mode === 2) { this.col = (this.col + 1) & 127; return; }
    this.col++;
    if (this.col > this.c1) {
      this.col = this.c0;
      if (this.mode === 0) { this.page++; if (this.page > this.p1) this.page = this.p0; }
    }
  }
  /** رسم الذاكرة في ImageData */
  paint(img) {
    const d = img.data, on = this.on;
    for (let y = 0; y < this.h; y++) for (let x = 0; x < this.w; x++) {
      let b = on && (this.gd[(y >> 3) * this.w + x] >> (y & 7)) & 1;
      if (this.invert && on) b ^= 1;
      const i = (y * this.w + x) * 4;
      d[i] = b ? 0x8c : 0x0b; d[i + 1] = b ? 0xe2 : 0x0c; d[i + 2] = b ? 0xff : 0x14; d[i + 3] = 255;
    }
  }
}

// ---------------------------------------------------------------- NeoPixel (WS2812): فك البتات من توقيت النبضات
export class NeoDecoder {
  constructor(freq) { this.freq = freq; this.bits = []; this.rise = -1; this.lastFall = 0; this.onLatch = null; }
  edge(level, c) {
    if (level) {
      if (this.bits.length && c - this.lastFall > 50e-6 * this.freq) this.latch();
      this.rise = c;
    } else if (this.rise >= 0) {
      const w = (c - this.rise) / this.freq;
      if (w < 30e-6) this.bits.push(w > 0.55e-6 ? 1 : 0);
      this.rise = -1; this.lastFall = c;
    }
  }
  /** آخر الإطار: لو السطر واطي من أكتر من 50 ميكروثانية تبقى البيانات اكتملت */
  idle(c) { if (this.bits.length && this.rise < 0 && c - this.lastFall > 50e-6 * this.freq) this.latch(); }
  latch() {
    const b = this.bits; this.bits = [];
    const px = [];
    for (let i = 0; i + 24 <= b.length; i += 24) {
      let v = 0; for (let k = 0; k < 24; k++) v = (v << 1) | b[i + k];
      px.push([(v >> 8) & 255, (v >> 16) & 255, v & 255]);   // GRB ← RGB
    }
    this.onLatch?.(px);
  }
}

// ---------------------------------------------------------------- ريموت الأشعة تحت الحمراء (بروتوكول NEC)
/** الأزرار ← [العنوان، الأمر] (نفس أكواد الريموت الصغير الشائع: زر التشغيل 0x45 …) */
export const IR_KEYS = {
  power: 0x45, menu: 0x47, test: 0x44, plus: 0x40, back: 0x43, prev: 0x07, play: 0x15, next: 0x09,
  0: 0x16, minus: 0x19, c: 0x0d, 1: 0x0c, 2: 0x18, 3: 0x5e, 4: 0x08, 5: 0x1c, 6: 0x5a, 7: 0x42, 8: 0x52, 9: 0x4a,
};
/** نبضات إطار NEC ← [[مستوى خرج المستقبل، المدة بالميكروثانية] …] (المستقبل خرجه منعكس: 0 أثناء الإشارة) */
export function necFrame(addr, cmd) {
  const seq = [[0, 9000], [1, 4500]];
  const bytes = [addr & 255, ~addr & 255, cmd & 255, ~cmd & 255];
  for (const by of bytes) for (let i = 0; i < 8; i++) { seq.push([0, 562]); seq.push([1, (by >> i) & 1 ? 1687 : 562]); }
  seq.push([0, 562]); seq.push([1, 0]);
  return seq;
}

// ---------------------------------------------------------------- DHT22 (حرارة ورطوبة بسلك واحد)
/** بتات الرد ← [[مستوى، ميكروثانية] …] */
export function dhtFrame(temp, hum) {
  const h = Math.round(Math.max(0, Math.min(100, hum)) * 10), tt = Math.round(Math.abs(temp) * 10) | (temp < 0 ? 0x8000 : 0);
  const by = [h >> 8, h & 255, tt >> 8, tt & 255]; by.push((by[0] + by[1] + by[2] + by[3]) & 255);
  const seq = [[1, 30], [0, 80], [1, 80]];
  for (const b of by) for (let i = 7; i >= 0; i--) { seq.push([0, 50]); seq.push([1, (b >> i) & 1 ? 70 : 27]); }
  seq.push([0, 50]); seq.push([null, 0]);
  return seq;
}

// ---------------------------------------------------------------- ساعة DS1307 (I2C، العنوان 0x68)
export class DS1307 {
  constructor() { this.reg = 0; this.first = true; this.ram = new Uint8Array(64); this.base = Date.now(); this.simBase = 0; this.now = () => 0; this.halt = false; }
  start(write) { this.first = !!write; if (!write) this.snap(); }
  stop() { }
  snap() {
    const d = new Date(this.base + this.now() * 1000);
    const bcd = n => ((n / 10) | 0) << 4 | n % 10;
    this.ram[0] = bcd(d.getSeconds()) | (this.halt ? 0x80 : 0); this.ram[1] = bcd(d.getMinutes()); this.ram[2] = bcd(d.getHours());
    this.ram[3] = d.getDay() + 1; this.ram[4] = bcd(d.getDate()); this.ram[5] = bcd(d.getMonth() + 1); this.ram[6] = bcd(d.getFullYear() % 100);
  }
  write(v) {
    if (this.first) { this.reg = v & 63; this.first = false; this.snap(); return true; }
    this.ram[this.reg] = v;
    if (this.reg <= 6) {
      const ub = n => (n >> 4) * 10 + (n & 15), r = this.ram;
      const d = new Date(2000 + ub(r[6]), ub(r[5] & 0x1f) - 1, ub(r[4] & 0x3f), ub(r[2] & 0x3f), ub(r[1] & 0x7f), ub(r[0] & 0x7f));
      if (!isNaN(d)) this.base = d.getTime() - this.now() * 1000;
      if (this.reg === 0) this.halt = !!(v & 0x80);
    }
    this.reg = (this.reg + 1) & 63;
    return true;
  }
  read() { const v = this.ram[this.reg]; this.reg = (this.reg + 1) & 63; return v; }
}

// ---------------------------------------------------------------- MPU6050 (تسارع ودوران، I2C، العنوان 0x68)
export class MPU6050 {
  constructor() { this.reg = 0; this.first = true; this.regs = new Uint8Array(128); this.regs[0x75] = 0x68; this.regs[0x6b] = 0x40; this.ax = 0; this.ay = 0; this.az = 1; this.gx = 0; this.gy = 0; this.gz = 0; this.temp = 25; }
  start(write) { this.first = !!write; }
  stop() { }
  fill() {
    const r = this.regs, put = (a, v) => { v = Math.max(-32768, Math.min(32767, Math.round(v))) & 0xffff; r[a] = v >> 8; r[a + 1] = v & 255; };
    const ar = [16384, 8192, 4096, 2048][(r[0x1c] >> 3) & 3], gr = [131, 65.5, 32.8, 16.4][(r[0x1b] >> 3) & 3];
    put(0x3b, this.ax * ar); put(0x3d, this.ay * ar); put(0x3f, this.az * ar);
    put(0x41, (this.temp - 36.53) * 340); put(0x43, this.gx * gr); put(0x45, this.gy * gr); put(0x47, this.gz * gr);
  }
  write(v) { if (this.first) { this.reg = v & 127; this.first = false; this.fill(); return true; } this.regs[this.reg] = v; this.reg = (this.reg + 1) & 127; return true; }
  read() { const v = this.regs[this.reg]; this.reg = (this.reg + 1) & 127; return v; }
}
