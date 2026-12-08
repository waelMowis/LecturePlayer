// المصحح في محاكي أردوينو (زي Tinkercad): نقاط توقف على الأسطر، تنفيذ سطر بسطر، وقيم المتغيرات العامة.
//
// الفكرة: قبل الترجمة بنحط في أول كل سطر أمر «GPIOR1=…;GPIOR2=…;» (سجلّين للاستخدام العام في المتحكم،
// مش بيأثروا على أي طرف) فيه رقم السطر — على نفس السطر، فأرقام أسطر الأخطاء ماتتغيرش.
// المحاكي بيراقب الكتابة في GPIOR2 ويوقف لما السطر عليه نقطة توقف. ده مش محتاج معلومات تصحيح من المترجم.

const SKIP_START = /^(else\b|case\b|default\b|\}|\{|#|public\s*:|private\s*:|protected\s*:|\/\/|\/\*|\*)/;
const DECL_TYPES = "(?:unsigned\\s+|signed\\s+)?(?:long\\s+long|long|int|short|char|byte|bool|boolean|float|double|word|uint8_t|int8_t|uint16_t|int16_t|uint32_t|int32_t|size_t|String)";

/** إزالة التعليقات والنصوص (مع الحفاظ على الأسطر) عشان نعرف بنية الأقواس */
function strip(code) {
  return code.replace(/\/\*[\s\S]*?\*\/|\/\/[^\n]*|"(?:[^"\\\n]|\\.)*"|'(?:[^'\\\n]|\\.)*'/g, m => m.replace(/[^\n]/g, " "));
}

/**
 * الكود ← الكود مع أوامر الأسطر + قائمة الأسطر القابلة للتوقف.
 * بنحط الأمر بس في أول سطر «جملة» جوه جسم دالة (مش جوه تعريف struct أو قيم مصفوفة أو سطر مكمّل لجملة قبله).
 */
export function instrument(code) {
  const src = code.split("\n"), clean = strip(code).split("\n");
  const stack = [];         // نوع كل قوس مفتوح: "code" (جسم دالة/شرط/حلقة) أو "data"
  let prevEnd = ";";        // آخر حرف مهم في السطور اللي فاتت
  const lines = [];
  const out = src.map((line, i) => {
    const c = clean[i], t = c.trim();
    let res = line;
    const inCode = stack.length > 0 && stack.every(k => k === "code");
    if (t && inCode && /[;{}:]$/.test(prevEnd) && !SKIP_START.test(t) && !/^\w+\s*:(?!:)/.test(t)) {
      const n = i + 1, ws = /^\s*/.exec(line)[0];
      res = ws + `GPIOR1=${n >> 8};GPIOR2=${n & 255};` + line.slice(ws.length);
      lines.push(n);
    }
    // تحديث الأقواس
    let before = "";
    for (const ch of c) {
      if (ch === "{") {
        const b = (before + " ").trimEnd();
        const prev = b || prevEnd;
        // «= {» أو «[] {» أو struct/class/enum/namespace ← بيانات أو تعريفات؛ غير كده (بعد ")" أو else/do/try) ← كود
        const ctx = (b || "").trim();
        let kind = "code";
        if (/=\s*$/.test(ctx) || /\]\s*$/.test(ctx) || /\b(struct|class|enum|union|namespace)\b[^)]*$/.test(ctx) || (!ctx && /[=,]$/.test(prevEnd))) kind = "data";
        else if (!/(\)|\belse|\bdo|\btry|\bconst|->.*|\bnoexcept)\s*$/.test(ctx) && !(!ctx && /\)$/.test(prevEnd))) kind = stack.length && stack[stack.length - 1] === "code" ? "code" : "data";
        void prev;
        stack.push(kind); before = "";
      } else if (ch === "}") { stack.pop(); before = ""; }
      else before += ch;
    }
    if (t) prevEnd = t[t.length - 1];
    return res;
  });
  return { code: out.join("\n"), lines };
}

/** أنواع المتغيرات العامة من الكود: الاسم ← { type, arr } */
export function globalTypes(code) {
  const c = strip(code), res = new Map();
  let depth = 0, buf = "";
  for (const ch of c) {
    if (ch === "{") { if (depth === 0) scan(buf); depth++; buf = ""; continue; }
    if (ch === "}") { depth = Math.max(0, depth - 1); buf = ""; continue; }
    if (depth === 0) { buf += ch; if (ch === ";") { scan(buf); buf = ""; } }
  }
  function scan(s) {
    const rx = new RegExp(`(?:^|[;\\n])\\s*(?:static\\s+|volatile\\s+|const\\s+)*(${DECL_TYPES})\\s+([^;(]+)`, "g");
    let m;
    while ((m = rx.exec(s))) {
      const type = m[1].replace(/\s+/g, " ");
      for (const part of m[2].split(",")) {
        const v = /^\s*\*?\s*([A-Za-z_]\w*)\s*(\[[^\]]*\])?/.exec(part);
        if (v) res.set(v[1], { type, arr: !!v[2] });
      }
    }
  }
  return res;
}

/** قيمة متغير من بايتات الذاكرة (little-endian) حسب نوعه */
export function formatVar(bytes, type, size) {
  const dv = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
  const one = (off, t) => {
    t = t || (size === 1 ? "byte" : size === 2 ? "int" : "long");
    if (/float|double/.test(t)) return +dv.getFloat32(off, true).toPrecision(7);
    if (/bool/.test(t)) return dv.getUint8(off) ? "true" : "false";
    if (/^char$|int8_t$/.test(t) && !/uint/.test(t)) { const v = dv.getInt8(off); return v >= 32 && v < 127 ? `${v} '${String.fromCharCode(v)}'` : String(v); }
    if (/byte|uint8_t|unsigned char/.test(t)) return String(dv.getUint8(off));
    if (/long long/.test(t)) return String(dv.getInt32(off, true));
    if (/unsigned long|uint32_t|size_t/.test(t)) return String(dv.getUint32(off, true));
    if (/long|int32_t/.test(t)) return String(dv.getInt32(off, true));
    if (/unsigned|uint16_t|word/.test(t)) return String(dv.getUint16(off, true));
    if (/int|short|int16_t/.test(t)) return String(dv.getInt16(off, true));
    return Array.from(bytes.slice(off, off + 4), b => b.toString(16).padStart(2, "0")).join(" ");
  };
  const tsize = t => /float|double|long|int32|uint32|size_t/.test(t) ? 4 : /int|short|word|int16|uint16/.test(t) && !/int8/.test(t) ? 2 : 1;
  if (!type) return size <= 4 ? one(0) : Array.from(bytes.slice(0, 16), b => b.toString(16).padStart(2, "0")).join(" ") + (size > 16 ? " …" : "");
  if (type.type === "String") return "(نص)";
  if (type.arr || size > tsize(type.type)) {
    const w = tsize(type.type), n = Math.min(12, Math.floor(size / w));
    const items = []; for (let i = 0; i < n; i++) items.push(one(i * w, type.type));
    return "{ " + items.join(", ") + (size / w > n ? ", …" : "") + " }";
  }
  return one(0, type.type);
}
