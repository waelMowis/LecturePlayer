// المخطط الكهربائي وقائمة القطع لمحاكي أردوينو (زي «Schematic view» و«Component list» في Tinkercad):
//   المخطط بيتولّد من الشبكات نفسها: كل قطعة برمزها، وكل طرف عليه اسم شبكته (GND و 5V و D13 و N3…)
//   فالأطراف اللي ليها نفس الاسم متوصلة ببعض. قائمة القطع بتتجمّع بالنوع والقيمة وتتصدّر CSV.
import { PARTS, MCU_PINMAP, isBB, arNum } from "./ardu-parts.js";

const esc = s => String(s).replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
const F = `font-family="Segoe UI,Tahoma,Arial"`;

/** أسماء الشبكات: id:pin ← الاسم */
export function netNames(circuit) {
  const t = circuit.topology(), roots = new Map(), names = new Map(), members = new Map();
  for (const [key, i] of t.idx) { const r = t.uf.find(i); (members.get(r) || members.set(r, []).get(r)).push(key); }
  let n = 0;
  const label = list => {
    for (const k of list) {
      const [id, pin] = k.split(":"), p = circuit.parts.get(id), def = PARTS[p?.type];
      if (!def?.mcu) continue;
      if (/^GND/.test(pin) || (def.mcu === "attiny85" && pin === "4")) return "GND";
      if (pin === "5V" || pin === "5V.2" || (def.mcu === "attiny85" && pin === "8")) return "5V";
      if (pin === "3.3V") return "3V3";
      if (pin === "VIN") return "VIN";
    }
    for (const k of list) {
      const [id, pin] = k.split(":"), p = circuit.parts.get(id), def = PARTS[p?.type];
      if (def?.mcu) { const i = MCU_PINMAP[def.mcu].indexOf(pin.replace(/\.2$/, "")); if (i >= 0) return def.mcu === "attiny85" ? "PB" + i : /^A/.test(pin) ? pin.replace(/\.2$/, "") : "D" + pin; }
    }
    for (const k of list) { const [id, pin] = k.split(":"), p = circuit.parts.get(id); if (p && /battery|coin|psu/.test(p.type) && pin === "-") return "GND"; }
    return null;
  };
  for (const [r, list] of members) {
    // الشبكة لازم فيها طرفين على الأقل من قطع حقيقية (مش ثقوب لوحة توصيل بس)
    const real = list.filter(k => !isBB(circuit.parts.get(k.split(":")[0])?.type));
    let nm = label(list);
    if (!nm) nm = real.length > 1 ? "N" + (++n) : null;
    roots.set(r, nm);
    for (const k of list) names.set(k, nm);
  }
  return { names, members, count: (key) => { const i = t.idx.get(key); if (i == null) return 0; return (members.get(t.uf.find(i)) || []).filter(k => !isBB(circuit.parts.get(k.split(":")[0])?.type)).length; } };
}

// ---------------------------------------------------------------- الرموز
const SYM2 = {
  resistor: "R", photoresistor: "LDR", flex: "R", fsr: "R", capacitor: "C", "cap-electrolytic: ": "C", "cap-electrolytic": "CP", inductor: "L",
  diode: "D", zener: "DZ", led: "LED", bulb: "LAMP", "dc-motor": "M", "gear-motor": "M", "vib-motor": "M", buzzer: "BZ",
  "battery-9v": "BAT", "battery-aa": "BAT", "coin-cell": "BAT", pushbutton: "SW", "pushbutton-6mm": "SW", "tilt-switch": null,
};
/** رمز عنصر بطرفين أفقي (من x=0 لـ x=80، الأطراف عند 0 و 80) */
function sym2(kind) {
  const L = (a, b) => `<line x1="${a}" y1="0" x2="${b}" y2="0" stroke="#222" stroke-width="1.6"/>`;
  switch (kind) {
    case "R": case "LDR": return L(0, 22) + `<polyline points="22,0 26,-7 32,7 38,-7 44,7 50,-7 56,7 58,0" fill="none" stroke="#222" stroke-width="1.6"/>` + L(58, 80) + (kind === "LDR" ? `<path d="M30 -22 l8 10 M40 -24 l8 10" stroke="#222" stroke-width="1.2" marker-end="url(#ar)"/>` : "");
    case "C": return L(0, 36) + `<line x1="36" y1="-12" x2="36" y2="12" stroke="#222" stroke-width="2"/><line x1="44" y1="-12" x2="44" y2="12" stroke="#222" stroke-width="2"/>` + L(44, 80);
    case "CP": return L(0, 36) + `<line x1="36" y1="-12" x2="36" y2="12" stroke="#222" stroke-width="2"/><path d="M48 -12 Q42 0 48 12" fill="none" stroke="#222" stroke-width="2"/><text x="28" y="-8" font-size="10" ${F}>+</text>` + L(45, 80);
    case "L": return L(0, 20) + `<path d="M20 0 a5 5 0 0 1 10 0 a5 5 0 0 1 10 0 a5 5 0 0 1 10 0 a5 5 0 0 1 10 0" fill="none" stroke="#222" stroke-width="1.6"/>` + L(60, 80);
    case "D": case "DZ": case "LED": return L(0, 30) + `<polygon points="30,-10 30,10 48,0" fill="#fff" stroke="#222" stroke-width="1.6"/><line x1="48" y1="-10" x2="48" y2="10" stroke="#222" stroke-width="2"/>` + (kind === "DZ" ? `<path d="M48 -10 l-5 -3 M48 10 l5 3" stroke="#222" stroke-width="1.6"/>` : "") + (kind === "LED" ? `<path d="M38 -14 l8 -9 M44 -12 l8 -9" stroke="#222" stroke-width="1.2"/><path d="M46 -23 l1 5 l-5 -2 z M52 -21 l1 5 l-5 -2 z" fill="#222"/>` : "") + L(48, 80);
    case "LAMP": case "M": case "BZ": return L(0, 26) + `<circle cx="40" cy="0" r="14" fill="#fff" stroke="#222" stroke-width="1.6"/>` + (kind === "LAMP" ? `<path d="M30 -10 L50 10 M30 10 L50 -10" stroke="#222" stroke-width="1.4"/>` : `<text x="40" y="5" font-size="13" text-anchor="middle" ${F}>${kind === "M" ? "M" : "♪"}</text>`) + L(54, 80);
    case "BAT": return L(0, 34) + `<line x1="34" y1="-14" x2="34" y2="14" stroke="#222" stroke-width="2"/><line x1="42" y1="-7" x2="42" y2="7" stroke="#222" stroke-width="3"/><text x="24" y="-12" font-size="10" ${F}>+</text>` + L(42, 80);
    case "SW": return L(0, 26) + `<circle cx="28" cy="0" r="2" fill="#222"/><line x1="28" y1="0" x2="52" y2="-10" stroke="#222" stroke-width="1.6"/><circle cx="54" cy="0" r="2" fill="#222"/>` + L(54, 80);
  }
  return null;
}
// ترتيب الطرفين للرموز (الطرف الأول شمال)
const PIN2 = { led: ["A", "C"], diode: ["A", "C"], zener: ["A", "C"], "cap-electrolytic": ["+", "-"], "battery-9v": ["+", "-"], "battery-aa": ["+", "-"], "coin-cell": ["+", "-"], buzzer: ["2", "1"], pushbutton: ["1.l", "2.l"], "pushbutton-6mm": ["1.l", "2.l"] };

/** المخطط الكامل ← { svg, w, h } */
export function schematic(circuit) {
  const { names } = netNames(circuit);
  const parts = [...circuit.parts.values()].filter(p => !isBB(p.type) && !PARTS[p.type].nonElectrical);
  const label = p => (p.name || (PARTS[p.type].name.replace(/\s*\(.*$/, "")) + " " + arNum(p.id.replace(/\D/g, "") || "1"));
  const val = p => p.type === "resistor" ? fmtR(+p.props.value) : p.props.value ? String(p.props.value).replace("u", "µ") + (/cap/.test(p.type) ? "F" : "") : "";
  const blocks = [];
  for (const p of parts) {
    const def = PARTS[p.type], k = SYM2[p.type];
    const pins = p.local.map(q => q.name);
    if (k && sym2(k)) {
      const [a, b] = PIN2[p.type] || pins.slice(0, 2);
      blocks.push({ p, w: 150, h: 70, draw: (x, y) => {
        let s = `<g transform="translate(${x + 35} ${y + 38})">${sym2(k)}</g>`;
        s += `<text x="${x + 75}" y="${y + 14}" font-size="11" text-anchor="middle" ${F} direction="rtl">${esc(label(p))}</text>`;
        if (val(p)) s += `<text x="${x + 75}" y="${y + 64}" font-size="10.5" text-anchor="middle" ${F} fill="#1864ab">${esc(val(p))}</text>`;
        s += netTag(x + 35, y + 38, names.get(p.id + ":" + a), "end") + netTag(x + 115, y + 38, names.get(p.id + ":" + b), "start");
        return s;
      } });
      continue;
    }
    // صندوق (متحكم، دائرة متكاملة، وحدة): الأطراف الموصّلة بس (للقطع الكبيرة)
    let list = pins.filter(n => !/\.\d+$/.test(n) || !pins.includes(n.replace(/\.\d+$/, "")));
    if (def.mcu || list.length > 16) list = list.filter(n => names.get(p.id + ":" + n));
    if (!list.length) list = pins.slice(0, 2);
    const half = Math.ceil(list.length / 2), left = list.slice(0, half), right = list.slice(half);
    const hh = Math.max(2, half) * 18 + 30, w = 210;
    blocks.push({ p, w: w + 80, h: hh + 26, draw: (x, y) => {
      const bx = x + 40, by = y + 22;
      let s = `<rect x="${bx}" y="${by}" width="${w}" height="${hh}" rx="4" fill="#fff9e6" stroke="#222" stroke-width="1.6"/>`;
      s += `<text x="${bx + w / 2}" y="${y + 14}" font-size="11.5" font-weight="700" text-anchor="middle" ${F} direction="rtl">${esc(label(p))}</text>`;
      left.forEach((n, i) => { const yy = by + 24 + i * 18; s += `<line x1="${bx - 14}" y1="${yy}" x2="${bx}" y2="${yy}" stroke="#222" stroke-width="1.4"/><text x="${bx + 5}" y="${yy + 4}" font-size="10" ${F}>${esc(n)}</text>` + netTag(bx - 14, yy, names.get(p.id + ":" + n), "end"); });
      right.forEach((n, i) => { const yy = by + 24 + i * 18; s += `<line x1="${bx + w}" y1="${yy}" x2="${bx + w + 14}" y2="${yy}" stroke="#222" stroke-width="1.4"/><text x="${bx + w - 5}" y="${yy + 4}" font-size="10" text-anchor="end" ${F}>${esc(n)}</text>` + netTag(bx + w + 14, yy, names.get(p.id + ":" + n), "start"); });
      return s;
    } });
  }
  // ترتيب في أعمدة (المتحكمات الأول)
  blocks.sort((a, b) => (PARTS[b.p.type].mcu ? 1 : 0) - (PARTS[a.p.type].mcu ? 1 : 0) || b.h - a.h);
  const colW = 330, maxH = 900;
  let x = 20, y = 20, colMax = 0, out = "", W = 0, H = 0;
  for (const b of blocks) {
    if (y + b.h > maxH && y > 20) { x += Math.max(colW, colMax + 40); y = 20; colMax = 0; }
    out += b.draw(x, y);
    colMax = Math.max(colMax, b.w); y += b.h + 26;
    W = Math.max(W, x + b.w + 40); H = Math.max(H, y);
  }
  if (!blocks.length) { out = `<text x="20" y="40" font-size="14" ${F} direction="rtl">لا توجد قطع كهربائية بعد.</text>`; W = 360; H = 80; }
  const legend = `<text x="${W - 20}" y="${H + 10}" font-size="11" text-anchor="start" fill="#495057" ${F} direction="rtl">الأطراف التي تحمل الاسم نفسه متصلة ببعضها.</text>`;
  const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="${W}" height="${H + 24}" viewBox="0 0 ${W} ${H + 24}" direction="ltr"><rect width="100%" height="100%" fill="#fff"/>${out}${legend}</svg>`;
  return { svg, w: W, h: H + 24 };
}
function netTag(x, y, name, anchor) {
  if (!name) return `<circle cx="${x}" cy="${y}" r="2.5" fill="none" stroke="#adb5bd"/>`;
  const c = name === "GND" ? "#212529" : /^(5V|3V3|VIN)$/.test(name) ? "#c92a2a" : /^N\d/.test(name) ? "#5f3dc4" : "#1864ab";
  const w = name.length * 6.6 + 10, x0 = anchor === "end" ? x - w - 4 : x + 4;
  return `<circle cx="${x}" cy="${y}" r="2.4" fill="${c}"/><rect x="${x0}" y="${y - 8}" width="${w}" height="16" rx="8" fill="${c}18" stroke="${c}" stroke-width="1"/><text x="${x0 + w / 2}" y="${y + 4}" font-size="10" font-weight="700" text-anchor="middle" fill="${c}" font-family="Consolas,monospace">${esc(name)}</text>`;
}
function fmtR(r) { if (!r) return ""; if (r >= 1e6) return +(r / 1e6).toFixed(2) + " MΩ"; if (r >= 1e3) return +(r / 1e3).toFixed(2) + " kΩ"; return r + " Ω"; }

/** قائمة القطع: [{ name, value, qty, ids }] */
export function bom(circuit) {
  const rows = new Map();
  for (const p of circuit.parts.values()) {
    const def = PARTS[p.type]; if (!def || def.nonElectrical) continue;
    const opts = Object.entries(def.opts || {}).map(([k, [label, list]]) => `${label}: ${list.find(([v]) => String(v) === String(p.props[k]))?.[1] ?? p.props[k]}`);
    const value = p.type === "resistor" ? fmtR(+p.props.value) : opts.join("، ");
    const key = p.type + "|" + value;
    const r = rows.get(key) || rows.set(key, { type: p.type, name: def.name, value, qty: 0, ids: [] }).get(key);
    r.qty++; r.ids.push(p.name || p.id);
  }
  return [...rows.values()].sort((a, b) => a.name.localeCompare(b.name, "ar"));
}
export function bomCsv(rows) {
  const q = s => `"${String(s).replace(/"/g, '""')}"`;
  return "﻿" + [["الكمية", "القطعة", "القيمة/الخصائص", "المعرّفات"].map(q).join(","), ...rows.map(r => [r.qty, r.name, r.value, r.ids.join(" ")].map(q).join(","))].join("\r\n");
}
