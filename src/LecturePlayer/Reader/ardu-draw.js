// رسوم القطع اللي مش موجودة في wokwi-elements (مرسومة هنا بـ SVG): لوحات التوصيل، البطاريات، المكثفات،
// الدايودات، الترانزستورات، الدوائر المتكاملة، المحركات، اللمبة، الحساسات البسيطة، وأجهزة القياس.
// كل دالة بترجع { svg, w, h, pins:[{name,x,y,label}] } — الأطراف على شبكة 0.1 بوصة (PITCH) عشان تدخل في ثقوب لوحة التوصيل.
export const PITCH = 9.6;
const P = PITCH;
const F = `font-family="Segoe UI,Tahoma,Arial"`;
const esc = s => String(s).replace(/&/g, "&amp;").replace(/</g, "&lt;");
const leg = (x, y1, y2, c = "#9aa0a6") => `<line x1="${x}" y1="${y1}" x2="${x}" y2="${y2}" stroke="${c}" stroke-width="1.6" stroke-linecap="round"/>`;
const pin = (name, x, y, label) => ({ name, x, y, label });

// ---------------------------------------------------------------- لوحات التوصيل (3 مقاسات)
/** cols: عدد الأعمدة — rails: خطوط الطاقة فوق وتحت. الصفوف a–e فوق و f–j تحت والفاصل بينهم 0.3 بوصة (زي الحقيقة). */
export function breadboard(cols, rails = true) {
  const top = rails ? 4 : 1.5;
  const R = {}; "abcde".split("").forEach((r, i) => R[r] = top + i); "fghij".split("").forEach((r, i) => R[r] = top + 7 + i);
  const RA = rails ? { tn: 1, tp: 2, bn: top + 14, bp: top + 15 } : {};
  const w = (cols + 3) * P, h = (rails ? top + 17 : top + 13.5) * P;
  const pins = [];
  for (let c = 1; c <= cols; c++) {
    const x = (c + 1) * P;
    for (const [r, y] of Object.entries(R)) pins.push(pin(r + c, x, y * P));
  }
  if (rails) for (let c = 1; c <= cols; c++) {
    if (railGap(c, cols)) continue;
    const x = (c + 1) * P;
    for (const [r, y] of Object.entries(RA)) pins.push(pin(r + "." + c, x, y * P));
  }
  let s = `<rect x="0.5" y="0.5" width="${w - 1}" height="${h - 1}" rx="6" fill="#f3f1ea" stroke="#d6d2c4"/>`;
  s += `<rect x="4" y="${(top + 5.5) * P - 4}" width="${w - 8}" height="8" rx="2" fill="#e3e0d5"/>`;
  if (rails) for (const [r, y] of Object.entries(RA)) {
    const c = r.endsWith("p") ? "#e03131" : "#1971c2", ly = y * P + (r.endsWith("n") ? -6 : 6) * (r[0] === "t" ? 1 : 1);
    s += `<line x1="${P * 1.4}" y1="${ly}" x2="${w - P * 1.4}" y2="${ly}" stroke="${c}" stroke-width="1.2"/>`;
    s += `<text x="${P * 0.7}" y="${y * P + 3}" font-size="9" ${F} fill="${c}" text-anchor="middle">${r.endsWith("p") ? "+" : "−"}</text>`;
    s += `<text x="${w - P * 0.7}" y="${y * P + 3}" font-size="9" ${F} fill="${c}" text-anchor="middle">${r.endsWith("p") ? "+" : "−"}</text>`;
  }
  for (let c = 1; c <= cols; c++) {
    const x = (c + 1) * P;
    if (c === 1 || c % 5 === 0) for (const y of [(top - 1) * P + 1, (top + 12) * P + 2]) s += `<text x="${x}" y="${y}" font-size="6.5" ${F} fill="#868e96" text-anchor="middle">${c}</text>`;
  }
  for (const q of pins) s += `<rect x="${q.x - 1.6}" y="${q.y - 1.6}" width="3.2" height="3.2" rx="0.6" fill="#3d3d3d"/>`;
  for (const [r, y] of Object.entries(R)) s += `<text x="${P * 0.9}" y="${y * P + 2.5}" font-size="6.5" ${F} fill="#868e96" text-anchor="middle">${r}</text>`;
  return { svg: s, w, h, pins };
}
/** فراغ كل 6 ثقوب في خطوط الطاقة (زي اللوحة الحقيقية) */
const railGap = (c, cols) => cols > 30 && c % 6 === 0;
/** الشبكات الداخلية للوحة التوصيل */
export function breadboardShort(cols, rails = true) {
  const g = [];
  for (let c = 1; c <= cols; c++) { g.push("abcde".split("").map(r => r + c)); g.push("fghij".split("").map(r => r + c)); }
  if (rails) for (const r of ["tn", "tp", "bn", "bp"]) g.push(Array.from({ length: cols }, (_, i) => i + 1).filter(c => !railGap(c, cols)).map(c => r + "." + c));
  return g;
}

// ---------------------------------------------------------------- قطع بسيطة برجلين
export function capacitor(p) {
  const w = 2 * P, h = 3.6 * P, v = p.props.value || "100n";
  let s = leg(P * 0.5, h * 0.55, h) + leg(P * 1.5, h * 0.55, h);
  s += `<ellipse cx="${P}" cy="${P * 1.3}" rx="${P * 0.95}" ry="${P * 1.15}" fill="#e8a33c" stroke="#b8761c"/>`;
  s += `<text x="${P}" y="${P * 1.55}" font-size="6.5" ${F} text-anchor="middle" fill="#5c3b06">${esc(capLabel(v))}</text>`;
  return { svg: s, w, h, pins: [pin("1", P * 0.5, h), pin("2", P * 1.5, h)] };
}
export function electrolytic(p) {
  const w = 3 * P, h = 5.2 * P, v = p.props.value || "100u";
  let s = leg(P * 0.5, h * 0.7, h) + leg(P * 2.5, h * 0.7, h);
  s += `<rect x="${P * 0.15}" y="2" width="${P * 2.7}" height="${P * 3.6}" rx="${P * 0.6}" fill="#1f3b73" stroke="#122449"/>`;
  s += `<rect x="${P * 2.1}" y="2" width="${P * 0.6}" height="${P * 3.6}" fill="#c7d2e8"/>`;
  s += `<text x="${P * 2.4}" y="${P * 1.4}" font-size="7" ${F} text-anchor="middle" fill="#122449">−</text>`;
  s += `<text x="${P * 1.1}" y="${P * 2.2}" font-size="6.5" ${F} text-anchor="middle" fill="#fff">${esc(capLabel(v))}</text>`;
  s += `<g data-k="burn" visibility="hidden"><path d="M${P * 0.4} 4 L${P * 2.6} ${P * 3.4} M${P * 2.6} 4 L${P * 0.4} ${P * 3.4}" stroke="#ff6b6b" stroke-width="2"/></g>`;
  return { svg: s, w, h, pins: [pin("+", P * 0.5, h, "الموجب (الرجل الطويلة)"), pin("-", P * 2.5, h, "السالب (الخط الفاتح)")] };
}
export const capLabel = v => { const m = /^([\d.]+)([pnum]?)/.exec(String(v)); return m ? m[1] + (m[2] === "u" ? "µ" : m[2]) + "F" : v; };
export function axial(kind, p) {
  const w = 4 * P, h = P, y = h / 2;
  let s = leg(0, y, y) + `<line x1="0" y1="${y}" x2="${w}" y2="${y}" stroke="#9aa0a6" stroke-width="1.6"/>`;
  if (kind === "inductor") {
    s += `<rect x="${P * 0.9}" y="${y - P * 0.45}" width="${P * 2.2}" height="${P * 0.9}" rx="3" fill="#2f6b3a"/>`;
    for (let i = 0; i < 6; i++) s += `<path d="M${P * 1.05 + i * P * 0.33} ${y - P * 0.45} q${P * 0.16} ${P * 0.45} 0 ${P * 0.9}" stroke="#c9a227" stroke-width="1" fill="none"/>`;
  } else {
    const body = kind === "zener" ? "#b33" : "#222";
    s += `<rect x="${P * 1.1}" y="${y - P * 0.38}" width="${P * 1.8}" height="${P * 0.76}" rx="2" fill="${body}"/>`;
    s += `<rect x="${P * 2.55}" y="${y - P * 0.38}" width="${P * 0.22}" height="${P * 0.76}" fill="#ddd"/>`;
  }
  const pins = kind === "inductor" ? [pin("1", 0, y), pin("2", w, y)] : [pin("A", 0, y, "الأنود (+)"), pin("C", w, y, "الكاثود (−، جهة الشريط)")];
  return { svg: s, w, h, pins };
}
export function ldr() {
  const w = 2 * P, h = 3.6 * P;
  let s = leg(P * 0.5, P * 2, h) + leg(P * 1.5, P * 2, h);
  s += `<circle cx="${P}" cy="${P * 1.1}" r="${P * 0.95}" fill="#e9d9b0" stroke="#a88f53"/>`;
  s += `<path d="M${P * 0.35} ${P * 0.7} h${P * 1.3} M${P * 0.35} ${P * 1.1} h${P * 1.3} M${P * 0.35} ${P * 1.5} h${P * 1.3}" stroke="#b03a2e" stroke-width="1.2"/>`;
  return { svg: s, w, h, pins: [pin("1", P * 0.5, h), pin("2", P * 1.5, h)] };
}
/** قطعة TO-92 بثلاث أرجل (ترانزستور صغير، حساس TMP36) */
export function to92(label, names, labels = []) {
  const w = 3 * P, h = 4 * P;
  let s = names.map((_, i) => leg(P * (0.5 + i), P * 2, h)).join("");
  s += `<path d="M${P * 0.25} ${P * 2.1} V${P * 0.9} A${P * 1.25} ${P * 1.0} 0 0 1 ${P * 2.75} ${P * 0.9} V${P * 2.1} Z" fill="#2b2b2b"/>`;
  s += `<text x="${P * 1.5}" y="${P * 1.75}" font-size="5.6" ${F} text-anchor="middle" fill="#ddd">${esc(label)}</text>`;
  return { svg: s, w, h, pins: names.map((n, i) => pin(n, P * (0.5 + i), h, labels[i])) };
}
/** قطعة TO-220 (موسفت قدرة، ترانزستور دارلنجتون، منظم جهد) */
export function to220(label, names, labels = []) {
  const w = 4 * P, h = 6.5 * P;
  let s = names.map((_, i) => leg(P * (1 + i), P * 4, h)).join("");
  s += `<rect x="${P * 0.2}" y="0" width="${P * 3.6}" height="${P * 1.6}" rx="2" fill="#b8bec6" stroke="#8a929c"/><circle cx="${P * 2}" cy="${P * 0.8}" r="${P * 0.4}" fill="#f3f1ea"/>`;
  s += `<rect x="${P * 0.2}" y="${P * 1.5}" width="${P * 3.6}" height="${P * 2.6}" rx="1.5" fill="#2b2b2b"/>`;
  s += `<text x="${P * 2}" y="${P * 3.1}" font-size="6" ${F} text-anchor="middle" fill="#ddd">${esc(label)}</text>`;
  return { svg: s, w, h, pins: names.map((n, i) => pin(n, P * (1 + i), h, labels[i])) };
}
/** دائرة متكاملة DIP: n طرف، الطرف 1 تحت على الشمال (والعدّ عكس عقارب الساعة)، المسافة بين الصفين 0.3 بوصة */
export function dip(n, label, names = [], sub = "") {
  const half = n / 2, w = half * P, h = 3 * P;
  let s = "";
  for (let i = 0; i < half; i++) { const x = P * (i + 0.5); s += `<rect x="${x - 1.6}" y="${h - P * 0.5}" width="3.2" height="${P * 0.5}" fill="#c0c4c9"/><rect x="${x - 1.6}" y="0" width="3.2" height="${P * 0.5}" fill="#c0c4c9"/>`; }
  s += `<rect x="0.5" y="${P * 0.45}" width="${w - 1}" height="${P * 2.1}" rx="2" fill="#2b2b2b"/>`;
  s += `<path d="M0.5 ${P * 1.2} a${P * 0.3} ${P * 0.3} 0 0 1 0 ${P * 0.6}" fill="#555"/>`;
  s += `<circle cx="${P * 0.5}" cy="${P * 2.15}" r="1.6" fill="#555"/>`;
  s += `<text x="${w / 2}" y="${P * 1.55}" font-size="${Math.min(7, w / Math.max(4, label.length) * 1.5)}" ${F} text-anchor="middle" fill="#e9ecef">${esc(label)}</text>`;
  if (sub) s += `<text x="${w / 2}" y="${P * 2.3}" font-size="5" ${F} text-anchor="middle" fill="#adb5bd">${esc(sub)}</text>`;
  const pins = [];
  for (let i = 0; i < half; i++) pins.push(pin(String(i + 1), P * (i + 0.5), h, names[i]));
  for (let i = 0; i < half; i++) pins.push(pin(String(half + i + 1), P * (half - i - 0.5), 0, names[half + i]));
  return { svg: s, w, h, pins };
}

// ---------------------------------------------------------------- مصادر الطاقة
export function battery9v() {
  const w = 6 * P, h = 9 * P;
  let s = `<rect x="2" y="${P * 1.3}" width="${w - 4}" height="${h - P * 1.4}" rx="4" fill="#2b2b2b"/>`;
  s += `<rect x="2" y="${P * 4.5}" width="${w - 4}" height="${P * 3}" fill="#e8590c"/>`;
  s += `<text x="${w / 2}" y="${P * 6.4}" font-size="13" font-weight="700" ${F} text-anchor="middle" fill="#fff">9V</text>`;
  s += `<rect x="${P * 0.9}" y="${P * 0.4}" width="${P * 1.4}" height="${P * 1}" rx="1" fill="#c0c4c9"/><circle cx="${P * 4.4}" cy="${P * 0.9}" r="${P * 0.75}" fill="#c0c4c9" stroke="#8a929c"/>`;
  s += `<text x="${P * 1.6}" y="${P * 2.7}" font-size="8" ${F} text-anchor="middle" fill="#fff">+</text><text x="${P * 4.4}" y="${P * 2.7}" font-size="8" ${F} text-anchor="middle" fill="#fff">−</text>`;
  return { svg: s, w, h, pins: [pin("+", P * 1.5, 0, "الموجب"), pin("-", P * 4.5, 0, "السالب")] };
}
export function cellPack(p) {
  const n = +p.props.cells || 2, aaa = p.props.size === "AAA", cw = aaa ? 1.8 * P : 2.2 * P, w = Math.max(5 * P, n * cw + P), h = 8 * P;
  let s = `<rect x="1" y="${P * 1.2}" width="${w - 2}" height="${h - P * 1.2}" rx="3" fill="#2b2b2b"/>`;
  for (let i = 0; i < n; i++) {
    const x = P * 0.5 + i * cw;
    s += `<rect x="${x + 1}" y="${P * 1.8}" width="${cw - 2}" height="${h - P * 2.4}" rx="${cw / 2 - 1}" fill="#c9a227"/><rect x="${x + 1}" y="${P * 1.8}" width="${cw - 2}" height="${P * 1.4}" rx="${cw / 2 - 1}" fill="#333"/>`;
  }
  s += `<text x="${w / 2}" y="${h - P * 0.6}" font-size="7" ${F} text-anchor="middle" fill="#fff">${(n * 1.5).toFixed(1)}V</text>`;
  s += `<rect x="${P}" y="0" width="${P}" height="${P * 1.3}" fill="#e03131"/><rect x="${P * 3}" y="0" width="${P}" height="${P * 1.3}" fill="#212529" stroke="#555"/>`;
  return { svg: s, w, h, pins: [pin("+", P * 1.5, 0, "الموجب (السلك الأحمر)"), pin("-", P * 3.5, 0, "السالب (السلك الأسود)")] };
}
export function coinCell() {
  const w = 4 * P, h = 5 * P;
  let s = leg(P * 0.5, P * 3, h) + leg(P * 3.5, P * 3, h);
  s += `<circle cx="${P * 2}" cy="${P * 2}" r="${P * 1.9}" fill="#c0c4c9" stroke="#868e96"/><circle cx="${P * 2}" cy="${P * 2}" r="${P * 1.45}" fill="#dee2e6"/>`;
  s += `<text x="${P * 2}" y="${P * 2.3}" font-size="6.5" ${F} text-anchor="middle" fill="#495057">CR2032 3V</text>`;
  return { svg: s, w, h, pins: [pin("+", P * 0.5, h, "الموجب"), pin("-", P * 3.5, h, "السالب")] };
}

// ---------------------------------------------------------------- مخارج
export function bulb() {
  const w = 3 * P, h = 6 * P;
  let s = leg(P * 0.5, P * 4.6, h) + leg(P * 2.5, P * 4.6, h);
  s += `<circle data-k="glow" cx="${P * 1.5}" cy="${P * 1.6}" r="${P * 2.6}" fill="#ffe066" opacity="0"/>`;
  s += `<path d="M${P * 0.6} ${P * 2.7} A${P * 1.5} ${P * 1.5} 0 1 1 ${P * 2.4} ${P * 2.7} L${P * 2.2} ${P * 3.6} H${P * 0.8} Z" data-k="glass" fill="#f1f3f566" stroke="#adb5bd"/>`;
  s += `<path d="M${P * 1.1} ${P * 3.3} L${P * 1.3} ${P * 1.4} Q${P * 1.5} ${P * 1} ${P * 1.7} ${P * 1.4} L${P * 1.9} ${P * 3.3}" data-k="fil" stroke="#868e96" stroke-width="1" fill="none"/>`;
  s += `<rect x="${P * 0.75}" y="${P * 3.6}" width="${P * 1.5}" height="${P * 1.1}" fill="#adb5bd"/>`;
  return { svg: s, w, h, pins: [pin("1", P * 0.5, h), pin("2", P * 2.5, h)] };
}
export function motor(kind) {
  if (kind === "gear") {
    const w = 8 * P, h = 6 * P;
    let s = `<rect x="0" y="${P}" width="${P * 5.5}" height="${P * 3.6}" rx="4" fill="#fcc419" stroke="#d9a400"/>`;
    s += `<rect x="${P * 5.4}" y="${P * 1.5}" width="${P * 2.5}" height="${P * 2.6}" rx="${P * 1.2}" fill="#dee2e6" stroke="#adb5bd"/>`;
    s += `<g data-k="rot" style="transform-origin:${P * 2.8}px ${P * 2.8}px"><circle cx="${P * 2.8}" cy="${P * 2.8}" r="${P * 1.2}" fill="#fff" stroke="#999"/><rect x="${P * 2.6}" y="${P * 1.7}" width="${P * 0.4}" height="${P * 2.2}" fill="#495057"/></g>`;
    s += leg(P * 6, P * 4.1, h, "#e03131") + leg(P * 7, P * 4.1, h, "#212529");
    return { svg: s, w, h, pins: [pin("1", P * 6, h), pin("2", P * 7, h)] };
  }
  if (kind === "vib") {
    const w = 3 * P, h = 5 * P;
    let s = leg(P * 0.5, P * 3, h, "#e03131") + leg(P * 2.5, P * 3, h, "#1971c2");
    s += `<g data-k="shake"><circle cx="${P * 1.5}" cy="${P * 1.5}" r="${P * 1.45}" fill="#c0c4c9" stroke="#868e96"/><circle cx="${P * 1.5}" cy="${P * 1.5}" r="${P * 0.5}" fill="#adb5bd"/></g>`;
    return { svg: s, w, h, pins: [pin("1", P * 0.5, h), pin("2", P * 2.5, h)] };
  }
  const w = 5 * P, h = 7 * P;
  let s = `<rect x="${P * 0.3}" y="${P * 1.2}" width="${P * 4.4}" height="${P * 4.2}" rx="${P * 1.2}" fill="#c0c4c9" stroke="#868e96"/>`;
  s += `<rect x="${P * 2.3}" y="0" width="${P * 0.4}" height="${P * 1.3}" fill="#868e96"/>`;
  s += `<g data-k="rot" style="transform-origin:${P * 2.5}px ${P * 3.3}px"><circle cx="${P * 2.5}" cy="${P * 3.3}" r="${P * 1.4}" fill="#e9ecef" stroke="#adb5bd"/><path d="M${P * 2.5} ${P * 2} V${P * 4.6} M${P * 1.2} ${P * 3.3} H${P * 3.8}" stroke="#495057" stroke-width="1.5"/></g>`;
  s += leg(P * 1.5, P * 5.4, h) + leg(P * 3.5, P * 5.4, h);
  return { svg: s, w, h, pins: [pin("1", P * 1.5, h), pin("2", P * 3.5, h)] };
}
export function neostrip(p) {
  const n = +p.props.count || 8, w = (n * 3 + 3) * P, h = 3 * P;
  let s = `<rect x="0" y="0" width="${w}" height="${h}" rx="2" fill="#f8f9fa" stroke="#ced4da"/>`;
  s += `<text x="${P * 0.5}" y="${P * 0.9}" font-size="5.5" ${F} fill="#e03131">+5V</text><text x="${P * 0.5}" y="${P * 1.85}" font-size="5.5" ${F} fill="#2f9e44">Din</text><text x="${P * 0.5}" y="${P * 2.8}" font-size="5.5" ${F} fill="#212529">GND</text>`;
  for (let i = 0; i < n; i++) {
    const x = (i * 3 + 3.5) * P;
    s += `<rect x="${x - P}" y="${P * 0.5}" width="${P * 2}" height="${P * 2}" rx="2" fill="#fff" stroke="#adb5bd"/><circle data-px="${i}" cx="${x}" cy="${P * 1.5}" r="${P * 0.75}" fill="#e9ecef"/>`;
  }
  return { svg: s, w, h, pins: [pin("5V", P * 2.5, P * 0.5, "+5V"), pin("DIN", P * 2.5, P * 1.5, "دخل البيانات"), pin("GND", P * 2.5, P * 2.5, "الأرضي")] };
}

// ---------------------------------------------------------------- حساسات بسيطة
export function flex(p) {
  const w = 2 * P, h = 12 * P;
  let s = `<rect x="${P * 0.2}" y="0" width="${P * 1.6}" height="${P * 9.5}" rx="3" fill="#212529"/>`;
  for (let i = 0; i < 8; i++) s += `<rect x="${P * 0.5}" y="${P * (0.6 + i * 1.05)}" width="${P}" height="${P * 0.6}" fill="#868e96"/>`;
  s += leg(P * 0.5, P * 9.5, h) + leg(P * 1.5, P * 9.5, h);
  return { svg: s, w, h, pins: [pin("1", P * 0.5, h), pin("2", P * 1.5, h)] };
}
export function fsr() {
  const w = 4 * P, h = 9 * P;
  let s = `<circle cx="${P * 2}" cy="${P * 2}" r="${P * 1.9}" fill="#212529"/><circle cx="${P * 2}" cy="${P * 2}" r="${P * 1.5}" fill="#495057"/>`;
  s += `<rect x="${P * 1.3}" y="${P * 3.8}" width="${P * 1.4}" height="${P * 3.6}" fill="#212529"/>`;
  s += leg(P * 1.5, P * 7.4, h) + leg(P * 2.5, P * 7.4, h);
  return { svg: s, w, h, pins: [pin("1", P * 1.5, h), pin("2", P * 2.5, h)] };
}
export function soil() {
  const w = 6 * P, h = 15 * P;
  let s = `<rect x="${P * 0.5}" y="0" width="${P * 5}" height="${P * 3.4}" rx="2" fill="#1f3b73"/>`;
  s += `<path d="M${P * 0.9} ${P * 3.4} V${h - P * 0.4} l${P * 0.5} ${P * 0.4} l${P * 0.5} -${P * 0.4} V${P * 3.4} Z M${P * 4.1} ${P * 3.4} V${h - P * 0.4} l${P * 0.5} ${P * 0.4} l${P * 0.5} -${P * 0.4} V${P * 3.4} Z" fill="#c9a227"/>`;
  s += `<text x="${P * 1.4}" y="${P * 2.9}" font-size="4.5" ${F} fill="#fff">VCC GND SIG</text>`;
  return { svg: s, w, h, pins: [pin("VCC", P * 1.5, 0, "التغذية"), pin("GND", P * 3, 0, "الأرضي"), pin("SIG", P * 4.5, 0, "الإشارة")] };
}
export function ping() {
  const w = 12 * P, h = 7 * P;
  let s = `<rect x="0" y="0" width="${w}" height="${P * 5}" rx="3" fill="#1c7ed6"/>`;
  for (const cx of [P * 3, P * 9]) s += `<circle cx="${cx}" cy="${P * 2.4}" r="${P * 2.1}" fill="#adb5bd"/><circle cx="${cx}" cy="${P * 2.4}" r="${P * 1.5}" fill="#343a40"/>`;
  s += [5, 6, 7].map(i => leg(P * i, P * 5, h)).join("");
  s += `<text x="${P * 6}" y="${P * 4.6}" font-size="5" ${F} text-anchor="middle" fill="#fff">GND 5V SIG</text>`;
  return { svg: s, w, h, pins: [pin("GND", P * 5, h, "الأرضي"), pin("5V", P * 6, h, "التغذية"), pin("SIG", P * 7, h, "الإشارة (إرسال واستقبال)")] };
}
export function relay() {
  const w = 6 * P, h = 5 * P;
  let s = `<rect x="0" y="0" width="${w}" height="${P * 4}" rx="2" fill="#1c7ed6"/><text x="${w / 2}" y="${P * 1.6}" font-size="6.5" ${F} text-anchor="middle" fill="#fff">RELAY 5V</text>`;
  s += `<text x="${w / 2}" y="${P * 2.8}" font-size="5" ${F} text-anchor="middle" fill="#d0ebff" data-k="st">OFF</text>`;
  s += [0, 1, 2, 3, 4].map(i => leg(P * (0.5 + i * 1.25), P * 4, h)).join("");
  const n = ["C1", "C2", "COM", "NC", "NO"], lab = ["الملف 1", "الملف 2", "المشترك", "مغلق عادةً (NC)", "مفتوح عادةً (NO)"];
  return { svg: s, w, h, pins: n.map((k, i) => pin(k, P * (0.5 + i * 1.25), h, lab[i])) };
}

// ---------------------------------------------------------------- أجهزة القياس
export function multimeter(p) {
  const w = 12 * P, h = 17 * P, mode = p.props.mode || "V";
  let s = `<rect x="0" y="0" width="${w}" height="${h}" rx="8" fill="#fab005" stroke="#e67700"/><rect x="${P * 0.8}" y="${P * 0.8}" width="${w - P * 1.6}" height="${P * 4.2}" rx="3" fill="#c3d6c2" stroke="#5c6b5b"/>`;
  s += `<text data-k="val" x="${w - P * 1.4}" y="${P * 3.7}" font-size="17" font-family="Consolas,monospace" text-anchor="end" fill="#1b261b">0.00</text>`;
  s += `<text data-k="unit" x="${P * 1.3}" y="${P * 2.1}" font-size="8" font-family="Consolas,monospace" fill="#1b261b">${mode === "V" ? "V" : mode === "A" ? "A" : "Ω"}</text>`;
  s += `<circle cx="${w / 2}" cy="${P * 9}" r="${P * 2.6}" fill="#343a40"/>`;
  const ang = { V: -40, A: 40, R: 0 }[mode] ?? 0;
  s += `<rect x="${w / 2 - 2}" y="${P * 6.6}" width="4" height="${P * 2.4}" fill="#fff" transform="rotate(${ang} ${w / 2} ${P * 9})"/>`;
  s += `<text x="${P * 2}" y="${P * 7}" font-size="8" ${F} fill="#343a40">V</text><text x="${w / 2}" y="${P * 6}" font-size="8" ${F} fill="#343a40" text-anchor="middle">Ω</text><text x="${w - P * 2}" y="${P * 7}" font-size="8" ${F} fill="#343a40" text-anchor="end">A</text>`;
  s += `<circle cx="${P * 3.5}" cy="${P * 14.5}" r="${P * 0.9}" fill="#212529"/><circle cx="${P * 8.5}" cy="${P * 14.5}" r="${P * 0.9}" fill="#e03131"/>`;
  s += `<text x="${P * 3.5}" y="${P * 13}" font-size="6" ${F} text-anchor="middle" fill="#343a40">COM</text><text x="${P * 8.5}" y="${P * 13}" font-size="6" ${F} text-anchor="middle" fill="#343a40">${mode === "A" ? "A" : "VΩ"}</text>`;
  return { svg: s, w, h, pins: [pin("COM", P * 3.5, P * 14.5, "المشترك (السلك الأسود)"), pin("+", P * 8.5, P * 14.5, "الموجب (السلك الأحمر)")] };
}
export function scope(p) {
  const w = 26 * P, h = 19 * P;
  let s = `<rect x="0" y="0" width="${w}" height="${h}" rx="8" fill="#495057" stroke="#343a40"/>`;
  s += `<rect x="${P}" y="${P}" width="${P * 20}" height="${P * 14}" rx="3" fill="#0b1a10"/>`;
  for (let i = 1; i < 10; i++) s += `<line x1="${P + i * P * 2}" y1="${P}" x2="${P + i * P * 2}" y2="${P * 15}" stroke="#1f3b2a" stroke-width="0.6"/>`;
  for (let i = 1; i < 8; i++) s += `<line x1="${P}" y1="${P + i * P * 1.75}" x2="${P * 21}" y2="${P + i * P * 1.75}" stroke="#1f3b2a" stroke-width="0.6"/>`;
  s += `<line x1="${P}" y1="${P * 8}" x2="${P * 21}" y2="${P * 8}" stroke="#2f5e3f" stroke-width="0.8"/>`;
  s += `<polyline data-k="trace" points="" fill="none" stroke="#69db7c" stroke-width="1.3"/>`;
  s += `<text data-k="info" x="${P * 1.4}" y="${P * 16.8}" font-size="7" font-family="Consolas,monospace" fill="#e9ecef"></text>`;
  s += `<text x="${P * 23.5}" y="${P * 3}" font-size="7" ${F} text-anchor="middle" fill="#e9ecef">CH1</text>`;
  s += `<circle cx="${P * 22.5}" cy="${P * 13}" r="${P * 0.9}" fill="#e03131"/><circle cx="${P * 24.5}" cy="${P * 13}" r="${P * 0.9}" fill="#212529"/>`;
  s += `<text x="${P * 22.5}" y="${P * 11.5}" font-size="6" ${F} text-anchor="middle" fill="#e9ecef">+</text><text x="${P * 24.5}" y="${P * 11.5}" font-size="6" ${F} text-anchor="middle" fill="#e9ecef">−</text>`;
  return { svg: s, w, h, pins: [pin("+", P * 22.5, P * 13, "المجس (+)"), pin("-", P * 24.5, P * 13, "الأرضي (−)")] };
}
export function fgen(p) {
  const w = 20 * P, h = 11 * P;
  let s = `<rect x="0" y="0" width="${w}" height="${h}" rx="6" fill="#dee2e6" stroke="#868e96"/><rect x="${P}" y="${P}" width="${P * 13}" height="${P * 4.5}" rx="3" fill="#102a43"/>`;
  s += `<text data-k="val" x="${P * 1.6}" y="${P * 3.2}" font-size="9" font-family="Consolas,monospace" fill="#74c0fc"></text>`;
  s += `<text data-k="val2" x="${P * 1.6}" y="${P * 4.8}" font-size="7" font-family="Consolas,monospace" fill="#a5d8ff"></text>`;
  s += `<circle cx="${P * 16.5}" cy="${P * 8.5}" r="${P * 0.9}" fill="#e03131"/><circle cx="${P * 18.5}" cy="${P * 8.5}" r="${P * 0.9}" fill="#212529"/>`;
  s += `<text x="${P * 16.5}" y="${P * 7}" font-size="6" ${F} text-anchor="middle">+</text><text x="${P * 18.5}" y="${P * 7}" font-size="6" ${F} text-anchor="middle">−</text>`;
  s += `<text x="${P}" y="${P * 8.8}" font-size="7" ${F} fill="#343a40">مولّد الدوال</text>`;
  return { svg: s, w, h, pins: [pin("+", P * 16.5, P * 8.5, "الخرج (+)"), pin("-", P * 18.5, P * 8.5, "الأرضي (−)")] };
}
export function psu(p) {
  const w = 16 * P, h = 11 * P;
  let s = `<rect x="0" y="0" width="${w}" height="${h}" rx="6" fill="#343a40"/><rect x="${P}" y="${P}" width="${P * 9}" height="${P * 2.6}" rx="2" fill="#2b0d0d"/><rect x="${P}" y="${P * 4}" width="${P * 9}" height="${P * 2.6}" rx="2" fill="#2b0d0d"/>`;
  s += `<text data-k="v" x="${P * 9.5}" y="${P * 3.1}" font-size="12" font-family="Consolas,monospace" text-anchor="end" fill="#ff6b6b">0.00V</text>`;
  s += `<text data-k="a" x="${P * 9.5}" y="${P * 6.1}" font-size="12" font-family="Consolas,monospace" text-anchor="end" fill="#ff6b6b">0.000A</text>`;
  s += `<text data-k="cc" x="${P * 12.5}" y="${P * 3}" font-size="7" ${F} text-anchor="middle" fill="#868e96">CC</text>`;
  s += `<circle cx="${P * 11.5}" cy="${P * 8.5}" r="${P * 0.9}" fill="#e03131"/><circle cx="${P * 13.5}" cy="${P * 8.5}" r="${P * 0.9}" fill="#212529" stroke="#868e96"/>`;
  s += `<text x="${P * 11.5}" y="${P * 7.2}" font-size="7" ${F} text-anchor="middle" fill="#fff">+</text><text x="${P * 13.5}" y="${P * 7.2}" font-size="7" ${F} text-anchor="middle" fill="#fff">−</text>`;
  return { svg: s, w, h, pins: [pin("+", P * 11.5, P * 8.5, "الموجب"), pin("-", P * 13.5, P * 8.5, "السالب")] };
}
/** ملاحظة نصية على اللوحة (مش قطعة كهربية) */
export function note(p) {
  const t = String(p.props.text || "ملاحظة"), lines = t.split("\n").slice(0, 12);
  const w = Math.max(10 * P, Math.min(40 * P, Math.max(...lines.map(l => l.length)) * 6.4 + P * 2)), h = Math.max(4 * P, lines.length * 13 + P * 1.6);
  let s = `<rect x="0" y="0" width="${w}" height="${h}" rx="4" fill="#fff9db" stroke="#f0c419"/>`;
  lines.forEach((l, i) => { s += `<text x="${w - P * 0.8}" y="${P * 1.4 + i * 13}" font-size="11" ${F} fill="#5c4400" text-anchor="end" direction="rtl" unicode-bidi="plaintext">${esc(l)}</text>`; });
  return { svg: s, w, h, pins: [] };
}

// ---------------------------------------------------------------- تحديث الرسم أثناء المحاكاة
/** عنصر جوه رسم القطعة بعلامة data-k (محفوظ بعد أول بحث) */
function kEl(p, k) {
  const c = p._k ||= {};
  let e = c[k];
  if (!e || !e.isConnected) e = c[k] = p.el?.querySelector(`[data-k="${k}"]`) || null;
  return e;
}
/** يغيّر خاصية في رسم القطعة: attr = "text" للنص، أو اسم خاصية SVG (fill, opacity, points, visibility…) */
export function setK(p, k, attr, val) {
  const e = kEl(p, k); if (!e) return;
  const v = String(val);
  if (attr === "text") { if (e.textContent !== v) e.textContent = v; }
  else if (e.getAttribute(attr) !== v) e.setAttribute(attr, v);
}
/** لون بكسل NeoPixel مرسوم (data-px) */
export function setPx(p, i, c) {
  const all = p._px ||= [];
  let e = all[i];
  if (!e || !e.isConnected) e = all[i] = p.el?.querySelector(`[data-px="${i}"]`) || null;
  if (!e) return;
  const on = c[0] + c[1] + c[2] > 0;
  const v = on ? `rgb(${Math.min(255, 60 + c[0])},${Math.min(255, 60 + c[1])},${Math.min(255, 60 + c[2])})` : "#e9ecef";
  if (e.getAttribute("fill") !== v) e.setAttribute("fill", v);
}
