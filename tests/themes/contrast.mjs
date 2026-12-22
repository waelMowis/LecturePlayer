// تباين الألوان في كل صفحات «مسار» (WebView2) في كل الثيمات: غامق، فاتح، أزرق، ورقي.
// الألوان بتتقرا من src/LecturePlayer/UI/Palette.cs نفسه، والثيم بيتحط على الصفحة بنفس طريقة ThemeManager.Script،
// والفحص نفسه (UI/Web/contrast-audit.js) هو اللي البرنامج بيشغّله في TH-09.
// التشغيل: node tests/themes/contrast.mjs  [--shots DIR]
// أي نص لونه قريب من خلفيته (أقل من 4.5، أو 3 للكبير/التلميح) = فشل، مع اسم العنصر ولونه.
import { createRequire } from "module";
import http from "http"; import fs from "fs"; import path from "path"; import { fileURLToPath } from "url";
const require = createRequire(import.meta.url);
const here = path.dirname(fileURLToPath(import.meta.url));
const SRC = path.resolve(here, "../../src/LecturePlayer");
const shotsAt = process.argv.indexOf("--shots");
const SHOTS = shotsAt > 0 ? path.resolve(process.argv[shotsAt + 1]) : null;
if (SHOTS) fs.mkdirSync(SHOTS, { recursive: true });

function loadPlaywright() {
  for (const p of [process.env.PLAYWRIGHT_PATH, "playwright", path.resolve(here, "../notebooks/node_modules/playwright"), "/opt/node-tools/node_modules/playwright"]) {
    if (!p) continue; try { return require(p); } catch (e) { }
  }
  throw new Error("playwright not found (npm i playwright)");
}

// ---------------- الثيمات من Palette.cs ----------------
export function palettes() {
  const cs = fs.readFileSync(path.join(SRC, "UI/Palette.cs"), "utf8");
  const out = [];
  const re = /public static readonly Palette (\w+) = new\(\s*"(\w+)", "([^"]+)", IsDark: (true|false),([\s\S]*?)\);/g;
  for (let m; (m = re.exec(cs));) {
    const t = {};
    for (const x of m[5].matchAll(/(\w+): (?:H\("#([0-9a-fA-F]{6})"\)|C\((\d+), (\d+), (\d+)\))/g))
      t[x[1]] = x[2] ? "#" + x[2].toLowerCase() : "#" + [x[3], x[4], x[5]].map(v => (+v).toString(16).padStart(2, "0")).join("");
    out.push({ key: m[2], name: m[3], dark: m[4] === "true", t });
  }
  if (out.length < 4) throw new Error("ما قدرتش أقرا الثيمات من Palette.cs");
  return out;
}
// نفس Palette.CssVars
const cssVars = t => `--th-window:${t.Window};--th-back:${t.Back};--th-panel:${t.Panel};--th-panel-light:${t.PanelLight};` +
  `--th-border:${t.Border};--th-text:${t.Text};--th-muted:${t.Muted};--th-strong:${t.Strong};` +
  `--th-accent:${t.Accent};--th-accent-dark:${t.AccentDark};--th-sel-text:${t.SelText};` +
  `--th-success:${t.Success};--th-danger:${t.Danger};--th-warning:${t.Warning};` +
  `--th-input:${t.Input};--th-input-border:${t.InputBorder};--th-menu:${t.MenuBack};--th-menu-border:${t.MenuBorder};`;
// نفس ThemeManager.Script (بالظبط اللي البرنامج بيحطه)
const themeScript = p => `(function(){var d=document.documentElement;if(!d||d.dataset.theme==='${p.key}')return;d.dataset.theme='${p.key}';d.dataset.themeDark='${p.dark ? 1 : 0}';` +
  `d.style.cssText=(d.style.cssText||'').replace(/--th-[^;]*;?/g,'')+'${cssVars(p.t)}';d.style.colorScheme='${p.dark ? "dark" : "light"}';` +
  `try{window.dispatchEvent(new CustomEvent('masartheme',{detail:{theme:'${p.key}',dark:${p.dark}}}));}catch(e){}})();`;

// ---------------- خادم محلي لملفات الصفحات ----------------
const types = { ".html": "text/html", ".js": "text/javascript", ".mjs": "text/javascript", ".css": "text/css", ".json": "application/json", ".wasm": "application/wasm", ".png": "image/png", ".ttf": "font/ttf", ".svg": "image/svg+xml" };
function serve() {
  return new Promise(r => {
    const s = http.createServer((q, res) => {
      let u = decodeURIComponent(q.url.split("?")[0]);
      if (u === "/ytsearch/ReadexPro.ttf") u = "/Help/ReadexPro.ttf";
      if (u.startsWith("/ytsearch/")) u = "/UI/Web/" + u.slice(10);
      if (u === "/home/ReadexPro.ttf" || u === "/live/ReadexPro.ttf" || u === "/sites/ReadexPro.ttf") u = "/Help/ReadexPro.ttf";
      if (u.startsWith("/sites/")) u = "/UI/Web/" + u.slice(7);
      if (u.startsWith("/live/")) u = "/UI/Web/" + u.slice(6);
      if (u.startsWith("/home/")) u = "/UI/Web/" + u.slice(6);
      if (u === "/cleanup/ReadexPro.ttf") u = "/Help/ReadexPro.ttf";
      if (u.startsWith("/cleanup/")) u = "/UI/Web/" + u.slice(9);
      if (u === "/tasbih/ReadexPro.ttf") u = "/Help/ReadexPro.ttf";
      if (u === "/tasbih/AmiriQuran.ttf") u = "/Ibada/fonts/AmiriQuran.ttf";
      if (u === "/adhkar/ReadexPro.ttf") u = "/Help/ReadexPro.ttf";
      if (u === "/adhkar/AmiriQuran.ttf") u = "/Ibada/fonts/AmiriQuran.ttf";
      if (u.startsWith("/adhkar/")) u = "/UI/Web/" + u.slice(8);
      if (u.startsWith("/tasbih/")) u = "/UI/Web/" + u.slice(8);
      if (u === "/currency/ReadexPro.ttf") u = "/Help/ReadexPro.ttf";
      if (u.startsWith("/currency/")) u = "/UI/Web/" + u.slice(10);
      const f = path.join(SRC, u);
      if (!f.startsWith(SRC)) { res.statusCode = 403; res.end(); return; }
      fs.readFile(f, (e, d) => { if (e) { res.statusCode = 404; res.end(); return; } res.setHeader("Content-Type", types[path.extname(f)] || "application/octet-stream"); res.end(d); });
    });
    s.listen(0, "127.0.0.1", () => r(s));
  });
}

// ---------------- الصفحات وحالاتها ----------------
const SAMPLE = [
  { url: "https://youtu.be/a1", title: "شرح البرمجة الكائنية بلغة سي شارب — الدرس الأول", channel: "قناة الدروس", views: "12 ألف مشاهدة", ago: "قبل شهرين", ms: 1830000, kind: "video" },
  { url: "https://youtu.be/a2", title: "Entity Framework Core كامل", channel: "Eng. Doaa", views: "3 آلاف مشاهدة", ago: "قبل سنة", ms: 7260000, kind: "video", have: { text: "في مكتبتك · شوهد 40%", pct: 40 } },
  { url: "https://youtube.com/playlist?list=p1", title: "دورة ASP.NET من الصفر", channel: "قناة الدروس", kind: "playlist", count: 42 },
];
const HOME = {
  now: "2026-12-14T20:40", greeting: "مساء الخير", name: "وائل", hasLibrary: true, weather: { t: "24°", c: "مشمس", icon: "sun", hi: "27°", lo: "15°", city: "الرياض" },
  resume: { id: "c1", tag: "تابع من حيث توقفت · أمس", title: "03 C# Advanced — Eng. Doaa Amin", sub: "BACKEND.NET › Advanced C# · 40 محاضرة", color: "#2f6fd1", pct: 38, done: 15, total: 40, left: "9 س 20 د",
    lecs: [{ i: 5, no: "06", t: "06 - Generics", ok: true, cur: false, m: "تمت" }, { i: 6, no: "07", t: "07 - Delegates & Events", ok: false, cur: true, m: "توقفت عند 12:40 من 38:00" },
      { i: 7, no: "08", t: "08 - LINQ", ok: false, cur: false, m: "41 د" }, { i: 8, no: "09", t: "09 - Async", ok: false, cur: false, m: "35 د" }] },
  topics: [{ key: "", name: "الكل", on: true }, { key: "t1", name: "BACKEND.NET" }, { key: "t2", name: "ISLAMIC" }],
  items: [
    { kind: "course", id: "c2", mono: "A", color: "#2f6fd1", title: "ASP.NET Core Workshops", tag: "BACKEND.NET", next: "التالي: Session 4", pct: 52, count: "13 من 25 محاضرة" },
    { kind: "course", id: "c3", mono: "س", color: "#1f7a6d", title: "سورة البقرة", tag: "ISLAMIC", next: "التالي: الجزء الأول", pct: 15, count: "3 من 20 محاضرة" },
    { kind: "course", id: "c4", mono: "O", color: "#7a4fc4", title: "02 C# OOP", tag: "BACKEND.NET", next: "التالي: 11 - Interfaces", pct: 71, count: "10 من 14 محاضرة" },
    { kind: "course", id: "c5", mono: "E", color: "#b4532a", title: "Entity Framework Core", tag: "BACKEND.NET", next: "التالي: 03 - Migrations", pct: 12, count: "2 من 16 محاضرة" },
    { kind: "course", id: "c6", mono: "S", color: "#a2386b", title: "SQL", tag: "BACKEND.NET", next: "التالي: 01", pct: 5, count: "1 من 20 محاضرة" },
    { kind: "book", id: "b1", color: "#8a5a1c", title: "Clean Code", tag: "كتاب", next: "وصلت إلى صفحة 142", pct: 33, count: "431 صفحة" }],
  moreCount: 3,
  today: {
    prayer: { city: "الرياض", shift: 0, adhan: null,
      list: [{ n: "الفجر", min: 306, ok: true }, { n: "الشروق", min: 385, sun: true }, { n: "الظهر", min: 712, ok: true }, { n: "العصر", min: 891, ok: true }, { n: "المغرب", min: 1032, ok: true }, { n: "العشاء", min: 1122, next: true }],
      next: { name: "العشاء", time: "6:42 م", min: 1122, in: "ساعة", cd: "1:00", unit: "ساعة متبقية" } },
    plan: { count: "3 مواعيد", items: [] },
    events: [{ min: 960, t: "محاضرة OOP", done: true, color: "#2f6fd1" }, { min: 1260, t: "مراجعة Delegates", done: false, color: "#7a4fc4" }],
    study: { min: 35, goal: 60, streak: 4, streakText: "4 أيام", week: [{ d: "ح", m: 70 }, { d: "ن", m: 62 }, { d: "ث", m: 20 }, { d: "ر", m: 65 }, { d: "خ", m: 80 }, { d: "ج", m: 0 }, { d: "س", m: 35 }],
      stats: [{ k: "هذا الأسبوع", v: "5 س 32 د" }, { k: "أفضل يوم", v: "الخميس" }, { k: "محاضرات تمت", v: "7" }] },
  },
  cal: { events: { "2026-12-14": 2, "2026-12-16": 1 }, studied: ["2026-12-10", "2026-12-11", "2026-12-13", "2026-12-14"],
    upcoming: [{ k: "2026-12-14", w: "اليوم", t: "مراجعة Delegates", h: "9:00 م" }, { k: "2026-12-16", w: "الثلاثاء", t: "اختبار", h: "10:00 ص" }] },
  quick: [["quran", "المصحف", "البقرة · ص 12", "quran", "#1a7f37"], ["addYoutube", "يوتيوب", "بحث وتحميل", "yt", "#c42b1c"], ["live", "البث المباشر", "الراديو والقنوات", "radio", "#0e7c86"], ["sites", "مواقعي", "12 موقع", "globe", "#2a74c9"],
    ["adhkar", "الأذكار", "أذكار المساء", "beads", "#a15c00"], ["boards", "السبورة", "ارسم واشرح", "pen", "#8250df"], ["notebooks", "دفاتري", "ملاحظات الدورات", "book", "#b7791f"], ["plan", "خطتي", "3 مواعيد اليوم", "cal", "#5c6470"]]
    .map(([a, n, s, i, c]) => ({ a, id: "", n, s, i, c })),
  notes: [{ a: "review", icon: "review", html: "<b>3</b> مراجعات مستحقة اليوم" }, { a: "deadline", icon: "warn", html: "<b>فات موعد</b> إنهاء <bdi>SQL</bdi>" }],
};
const LIVE_CH = (k, n, s, fav) => ({ k, n, s, logo: null, fav: !!fav, saved: !!fav });
const LIVE = {
  view: "main", tab: "fav", cur: "rb:1", curState: "playing", q: "", found: null, more: 0, busy: false, tip: "", sugStatus: "", all: null,
  fav: [LIVE_CH("rb:1", "إذاعة القرآن الكريم (مكة المكرمة)", "Saudi Arabia · quran", 1), LIVE_CH("rb:2", "Al Arabiya FM", "Saudi Arabia · news", 1), LIVE_CH("rb:3", "إذاعة نداء الإسلام", "Saudi Arabia", 1), LIVE_CH("rb:4", "Rotana FM", "Saudi Arabia", 1)],
  recent: [LIVE_CH("rb:2", "Al Arabiya FM", "Saudi Arabia · news", 1)],
  all: [LIVE_CH("rb:9", "MBC FM", "Saudi Arabia · منوعات"), LIVE_CH("preset:makkah", "مكة المكرمة — المسجد الحرام", "بث رسمي")],
  filters: { countries: [["", "كل الدول"], ["SA", "السعودية"]], genres: [["", "كل الأنواع"], ["quran", "قرآن"]], country: "SA", genre: "" },
};
// «أسعار الصرف»: العملات من Data/ExchangeRates.cs نفسه، والأسعار للعرض فقط
const FX_RATES = { USD: 1, EUR: .8547, GBP: .7481, SAR: 3.7506, EGP: 50.1234, AED: 3.6726, KWD: .3068, QAR: 3.64, BHD: .377, OMR: .3845, JOD: .709, IQD: 1310, LBP: 89500, YER: 238.5, SDG: 601.5, LYD: 5.42, TND: 2.92, DZD: 130.1, MAD: 9.15, TRY: 42.8, CHF: .795, CAD: 1.375, JPY: 156.2, CNY: 7.03, INR: 89.9 };
const FX = {
  state: "live", busy: false, status: '<b>مباشر</b> · آخر تحديث <bdi class="num">3:41:20 م</bdi>', sub: "تتحدّث وحدها كل دقيقة والصفحة مفتوحة", warn: "",
  base: "SAR", from: "USD", to: "SAR", amount: "100", pins: ["USD", "EUR", "GBP", "EGP", "AED", "KWD"],
  list: [...fs.readFileSync(path.join(SRC, "Data/ExchangeRates.cs"), "utf8").matchAll(/new\("([A-Z]{3})", "([^"]+)", "([^"]*)"(, true)?\)/g)].map(m => ({ c: m[1], n: m[2], k: m[3], o: !!m[4] })),
  rates: FX_RATES, open: { ...FX_RATES, EGP: 50.09, EUR: .8551, TRY: 42.79 },
};
// «التنظيف والمساحة»: نفس حالة التصميم المعتمد (designs/cleanup)
const MB = 1048576;
const CLEAN = {
  state: "main", scanned: "آخر فحص: الآن", auto: false,
  space: { app: 840 * MB, clean: 107 * MB, mine: 13.6 * MB, big: 505 * MB, files: 10438 },
  disk: { name: "C:", free: 41.2 * 1024 * MB, size: 237 * 1024 * MB },
  stats: { version: "4.3.178", courses: 38, lectures: 1755, downloads: 12, sites: 46, freedTotal: 0 },
  groups: [
    { kind: "safe", icon: "check", title: "ملفات مؤقتة", note: "آمنة تمامًا", items: [
      { id: "webcache", icon: "app", name: "كاش صفحات البرنامج", desc: "يُعاد إنشاؤه عند الحاجة", size: 31 * MB, sel: true },
      { id: "logs", icon: "log", name: "سجلات الأخطاء القديمة", desc: "أقدم من 30 يومًا", size: 3.1 * MB, sel: true },
      { id: "updates", icon: "update", name: "بقايا التحديثات", desc: "ملفات التثبيت المؤقتة", size: 0, sel: true }] },
    { kind: "browse", icon: "cookie", title: "بيانات التصفح", note: "قد تحتاج تسجيل الدخول مرة أخرى", items: [
      { id: "cookies", icon: "cookie", name: "الكوكيز", desc: "ستخرج من كل المواقع", size: 4.6 * MB, sel: false, warn: true }] },
    { kind: "big", icon: "box", title: "ملفات كبيرة باختيارك", note: "لا تُحذف إلا إذا طلبت", items: [
      { id: "whisper", icon: "mic", name: "نموذج تحويل الكلام إلى نص (small)", desc: "يُنزَّل مرة أخرى", size: 465 * MB, sel: false },
      { id: "offline", icon: "video", name: "الفيديوهات المنزّلة", desc: "12 فيديو", size: 33.6 * MB, sel: false, action: "open" }] }],
  freed: 0, doneText: "", busyText: "", progress: 0,
};
// «مواقعي»: مجموعات ومفضلة كما في التصميم المعتمد
const SITES = {
  tab: "all", cur: "s1", collapsed: [], recent: ["s1", "s5"],
  groups: [{ id: "g1", n: "برمجة", c: "#2f7de1" }, { id: "g2", n: "علوم شرعية", c: "#1a8a4a" }, { id: "g3", n: "لغة عربية", c: "#8a52c8" }],
  sites: [
    { k: "s1", n: "مرجع C# الرسمي", s: "learn.microsoft.com", u: "learn.microsoft.com", fav: true, g: "g1" },
    { k: "s2", n: "أسئلة البرمجة", s: "stackoverflow.com", u: "stackoverflow.com", fav: true, g: "g1" },
    { k: "s3", n: "GitHub", s: "github.com", u: "github.com", g: "g1" },
    { k: "s4", n: "المكتبة الشاملة", s: "shamela.ws", u: "shamela.ws", fav: true, g: "g2" },
    { k: "s5", n: "الدرر السنية", s: "dorar.net", u: "dorar.net", fav: true, g: "g2" },
    { k: "s6", n: "معجم المعاني", s: "almaany.com", u: "almaany.com", g: "g3" },
    { k: "s7", n: "ويكيبيديا", s: "ar.wikipedia.org", u: "ar.wikipedia.org" },
  ],
};

// «المسبحة»: الأذكار المضمّنة نفسها
const TASBIH = {
  groups: JSON.parse(fs.readFileSync(path.join(SRC, "Ibada/tasbih.json"), "utf8")).groups, sel: "after-prayer", sound: false, targets: {},
  today: { "after-prayer": 200, taj: 62 }, state: { "after-prayer": { n: 12, step: 1, r: 1 }, taj: { n: 62, step: 0, r: 0 }, "adad-khalqih": { n: 3, step: 0, r: 1 } },
};
const tasbihFits = async page => {
  const o = await page.evaluate(() => { const s = document.querySelector(".say").getBoundingClientRect(), r = document.getElementById("ring").getBoundingClientRect(), b = document.querySelector(".bar").getBoundingClientRect();
    return { ring: Math.min(r.width, r.height), over: Math.round(Math.max(s.bottom - r.top, r.bottom - b.top, b.bottom - innerHeight)) }; });
  if (o.ring < 120 || o.over > 1) throw new Error("المسبحة لا تتسع: " + JSON.stringify(o));
};

// «الأذكار»: الملف المضمّن نفسه، والبسملة في سطر وحدها كما يرسلها AdhkarPage
const BASMALA = "بِسْمِ ٱللَّهِ ٱلرَّحْمَٰنِ ٱلرَّحِيمِ";
const ADHKAR = {
  cur: "morning", left: {},
  cats: JSON.parse(fs.readFileSync(path.join(SRC, "Ibada/adhkar.json"), "utf8")).categories.map(c => ({ ...c, items: c.items.map(i => i.text.startsWith(BASMALA + " ") ? { ...i, head: BASMALA, text: i.text.slice(BASMALA.length + 1) } : i) })),
};
const adhkarWhole = async page => {
  for (const c of ADHKAR.cats) {
    await page.click(`[data-id="${c.id}"]`);
    const bad = await page.evaluate(() => [...document.querySelectorAll(".card")].filter(k => k.scrollHeight > k.clientHeight + 1 || [...k.querySelectorAll("p")].some(p => p.scrollWidth > p.clientWidth + 1)).map(k => +k.dataset.i + 1));
    const n = await page.locator(".card").count();
    if (bad.length || n !== c.items.length) throw new Error(`${c.title}: ${n} بطاقة، والمقصوص ${bad}`);
  }
  if (await page.evaluate(() => document.documentElement.scrollHeight > innerHeight)) throw new Error("صفحة الأذكار أطول من مكانها");
  await page.click('[data-id="morning"]');
};

const PAGES = [
  {
    name: "adhkar", url: "/adhkar/adhkar.html",
    ready: () => !!window.masarAdhkar,
    states: {
      "الصباح": async page => { await page.evaluate(m => window.masarAdhkar.render(m), ADHKAR); await page.waitForTimeout(100); await adhkarWhole(page); },
      "أثناء العدّ + مرور": async page => {
        for (let i = 0; i < 5; i++) await page.keyboard.press("Space");
        // آية الكرسي مرة، ثم الإخلاص ثلاثًا، ثم الأولى من الفلق
        if (await page.locator(".card.ok").count() !== 2 || await page.evaluate(() => document.querySelectorAll(".ct")[2].firstChild.textContent) !== "2") throw new Error("المسافة لم تعدّ الذكر الحالي");
        await page.hover('.card[data-i="2"] [data-copy]');
      },
      "تم القسم": async page => {
        await page.click('[data-id="waking"]');
        const n = ADHKAR.cats.find(c => c.id === "waking").items.reduce((a, i) => a + i.count, 0);
        for (let i = 0; i < n; i++) await page.keyboard.press("Enter");
        if (await page.locator(".fin").count() !== 1) throw new Error("رسالة الإتمام لم تظهر");
      },
      "مساحة ضيقة": async page => { await page.setViewportSize({ width: 600, height: 420 }); await page.waitForTimeout(100); await adhkarWhole(page); },
      "بجوار اللوحة الجانبية": async page => { await page.setViewportSize({ width: 305, height: 540 }); await page.waitForTimeout(100); await adhkarWhole(page); },
    },
  },
  {
    name: "tasbih", url: "/tasbih/tasbih.html",
    ready: () => !!window.masarTasbih,
    states: {
      "تسبيح ما بعد الصلاة": async page => { await page.evaluate(m => window.masarTasbih.render(m), TASBIH); await page.waitForTimeout(100); await tasbihFits(page); },
      "تاج الذكر + عدّ": async page => { await page.click('[data-id="taj"]'); await page.keyboard.press("Space"); if (await page.textContent("#n") !== "63") throw new Error("المسافة لم تعدّ مرة واحدة"); await page.keyboard.press("Backspace"); if (await page.textContent("#n") !== "62") throw new Error("التراجع"); },
      "اكتمل العدد": async page => { await page.click('[data-id="adad-khalqih"]'); },
      "عدد آخر": async page => { await page.click('[data-id="hawqala"]'); await page.fill("#own", "70"); await page.keyboard.press("Enter"); if (await page.textContent("#of") !== "من 70") throw new Error("العدد المكتوب لم يُؤخذ"); },
      "الإبراهيمية في مساحة ضيقة": async page => { await page.setViewportSize({ width: 600, height: 520 }); await page.click('[data-id="ibrahimi"]'); await page.waitForTimeout(100); await tasbihFits(page); },
      "كل الأذكار بجوار اللوحة الجانبية": async page => { await page.setViewportSize({ width: 305, height: 540 }); for (const i of TASBIH.groups.flatMap(g => g.items)) { await page.click(`[data-id="${i.id}"]`); await tasbihFits(page); } await page.click('[data-id="ibrahimi"]'); },
    },
  },
  {
    name: "sites", url: "/sites/sites.html",
    ready: () => !!window.masarSites,
    states: {
      "كل المواقع": async page => { await page.evaluate(m => window.masarSites(m), SITES); },
      "المفضلة + مرور": async page => { await page.evaluate(() => window.masarSites({ tab: "fav" })); await page.hover('.card[data-k="s2"]'); },
      "الأخيرة": async page => { await page.evaluate(() => window.masarSites({ tab: "recent" })); },
      "بحث": async page => { await page.evaluate(() => window.masarSites({ tab: "all" })); await page.fill("#q", "الدرر"); },
      "مجموعة مطوية + قائمة": async page => {
        await page.fill("#q", "");
        await page.evaluate(() => { window.masarSites({ tab: "all", collapsed: ["g3"], toast: "أُضيف «الدرر السنية» إلى مواقعك" }); openMenu("s1", 300, 120); });
      },
      "نقل إلى مجموعة": async page => { await page.evaluate(() => { closeMenu(); openMoveMenu("s1", 300, 120); }); },
      "فارغة": async page => { await page.evaluate(() => { closeMenu(); window.masarSites({ sites: [], groups: [], toast: "" }); }); },
    },
  },
  {
    name: "sites-add", url: "/sites/sites.html?v=add",
    ready: () => !!window.masarSites,
    states: {
      "إضافة": async page => {
        await page.evaluate(m => window.masarSites({ groups: m.groups, dlg: { mode: "add", url: "", name: "", title: "", groupName: "", fav: true, meta: "", icon: null, key: null, err: "" } }), SITES);
      },
      "جُلب الاسم + المجموعات": async page => {
        await page.fill("#url", "https://dorar.net");
        await page.evaluate(() => window.masarSites({ meta: { ok: true, name: "الدرر السنية" } }));
        await page.click("#group");
      },
      "خطأ": async page => { await page.evaluate(() => window.masarSites({ err: "هذا الموقع محفوظ من قبل باسم «الدرر السنية»" })); },
      "تعديل": async page => {
        await page.evaluate(m => window.masarSites({ groups: m.groups, dlg: { mode: "edit", url: "https://learn.microsoft.com/dotnet/csharp/", name: "Microsoft Learn", title: "مرجع C# الرسمي", groupName: "برمجة", fav: false, meta: "", icon: null, key: "s1", err: "" } }), SITES);
      },
    },
  },
  {
    name: "sites-bar", url: "/sites/sites.html?v=bar",
    ready: () => !!window.masarSites,
    states: {
      "محفوظ في المفضلة": async page => { await page.evaluate(() => window.masarSites({ url: "https://learn.microsoft.com/ar-sa/dotnet/csharp/", canBack: true, canFwd: false, saved: { g: "برمجة" }, fav: true })); },
      "غير محفوظ + تحميل": async page => { await page.evaluate(() => window.masarSites({ url: "http://example.com/page?q=1", loading: true, saved: null, fav: false })); },
      "تعديل العنوان": async page => { await page.evaluate(() => window.masarSites({ loading: false })); await page.click("#addr"); },
      "مانع الإعلانات + VPN": async page => { await page.evaluate(() => window.masarSites({ editing: false, url: "https://www.almaany.com/ar/dict/ar-ar/", shield: "on", blocked: 14, vpn: { st: "on", cc: "de", engine: "tor" }, saved: { g: "لغة عربية" }, fav: false })); },
      "الحجب متوقف + VPN لا يستجيب": async page => { await page.evaluate(() => window.masarSites({ shield: "site", blocked: 0, vpn: { st: "down", cc: "", engine: "" } })); },
      "VPN يتصل": async page => { await page.evaluate(() => window.masarSites({ shield: "on", vpn: { st: "wait", cc: "", engine: "" } })); },
      "VPN متوقف + صفحة جديدة": async page => { await page.evaluate(() => window.masarSites({ url: "", canBack: false, vpn: { st: "off", cc: "", engine: "" } })); },
    },
  },
  {
    name: "sites-shield", url: "/sites/sites.html?v=shield",
    ready: () => !!window.masarSites,
    states: {
      "يحجب + VPN": async page => { await page.evaluate(() => window.masarSites({ host: "www.almaany.com", blocked: 14, on: true, global: true, vpn: { st: "on", n: "Cloudflare WARP" } })); },
      "متوقف في الموقع": async page => { await page.evaluate(() => window.masarSites({ blocked: 0, on: false, vpn: null })); },
      "VPN لا يستجيب": async page => { await page.evaluate(() => window.masarSites({ blocked: 3, on: true, vpn: { st: "down", n: "socks5://127.0.0.1:1080" } })); },
    },
  },
  {
    name: "sites-bset", url: "/sites/sites.html?v=bset",
    ready: () => !!window.masarSites,
    states: {
      "المدمج": async page => { await page.evaluate(() => window.masarSites({ ad: true, allow: ["shamela.ws", "dorar.net"], vpn: "builtin", eng: { st: "on", txt: "✓ متصل عبر Cloudflare WARP · 104.28.12.7" }, dns: true, test: null })); },
      "المدمج لا يستجيب": async page => { await page.evaluate(() => window.masarSites({ vpn: "builtin", eng: { st: "down", txt: "تعذّر الاتصال بـ WARP ولا بشبكة Tor" } })); },
      "بروكسي خاص + خطأ": async page => { await page.evaluate(() => window.masarSites({ vpn: "custom", proxy: "127.0.0.1", eng: null, test: null, err: "اكتب العنوان مع المنفذ، مثل socks5://127.0.0.1:1080" })); },
      "بروكسي خاص متصل": async page => { await page.evaluate(() => window.masarSites({ vpn: "custom", proxy: "socks5://127.0.0.1:1080", test: { st: "ok", txt: "✓ متصل · عنوانك الظاهر للمواقع 104.28.12.7 (DE)" }, err: "" })); },
      "بلا VPN": async page => { await page.evaluate(() => window.masarSites({ ad: false, allow: [], vpn: "off", err: "" })); },
    },
  },
  {
    name: "sites-tree", url: "/sites/sites.html",
    ready: () => !!window.masarSites,
    states: {
      "مجموعات متداخلة": async page => {
        await page.evaluate(() => window.masarSites({ tab: "all", collapsed: [], recent: [],
          groups: [{ id: "dev", n: "برمجة", c: "#2b6fd6" }, { id: "net", n: ".NET", c: "#8a52c8", p: "dev" }, { id: "ef", n: "EF Core", c: "#1f7a5c", p: "net" }, { id: "is", n: "علوم شرعية", c: "#178244" }, { id: "h", n: "الحديث", c: "#0f7f86", p: "is" }],
          sites: [{ k: "1", n: "Microsoft Learn", s: "learn.microsoft.com", u: "learn.microsoft.com", g: "net", fav: true }, { k: "2", n: "EF Core Tutorial", s: "entityframeworktutorial.net", u: "entityframeworktutorial.net", g: "ef" },
            { k: "3", n: "GitHub", s: "github.com", u: "github.com", g: "dev" }, { k: "4", n: "الدرر السنية", s: "dorar.net", u: "dorar.net", g: "h", fav: true }, { k: "5", n: "معجم المعاني", s: "almaany.com", u: "almaany.com" }] }));
      },
      "نقل إلى مجموعة فرعية": async page => { await page.evaluate(() => openMoveMenu("5", 300, 120)); },
    },
  },
  {
    name: "sites-ntp", url: "/sites/sites.html?v=ntp",
    ready: () => !!window.masarSites,
    states: {
      "مفضلة وأخيرة": async page => {
        await page.evaluate(() => window.masarSites({ ad: true, vpn: { st: "on", cc: "eg" },
          favs: [{ k: "1", n: "Microsoft Learn", u: "https://learn.microsoft.com/" }, { k: "2", n: "المكتبة الشاملة", u: "https://shamela.ws/" }, { k: "3", n: "الدرر السنية", u: "https://dorar.net/" }],
          recent: [{ k: "4", n: "GitHub", u: "https://github.com/" }] }));
      },
      "فارغة + VPN متوقف": async page => { await page.evaluate(() => window.masarSites({ favs: [], recent: [], ad: false, vpn: { st: "off" } })); },
    },
  },
  {
    name: "sites-vpn", url: "/sites/sites.html?v=vpn",
    ready: () => !!window.masarSites,
    states: {
      "متوقف أول مرة": async page => { await page.evaluate(() => window.masarSites({ st: "off", country: "", consent: false })); },
      "متصل": async page => { await page.evaluate(() => window.masarSites({ st: "on", engine: "warp", ip: "104.28.12.7", cc: "eg", country: "", consent: true })); },
      "يتصل بدولة": async page => { await page.evaluate(() => window.masarSites({ st: "wait", engine: "tor", country: "de" })); },
      "لا يستجيب": async page => { await page.evaluate(() => window.masarSites({ st: "down", err: "تعذّر الاتصال بـ WARP ولا بشبكة Tor" })); },
      "بروكسي خاص": async page => { await page.evaluate(() => window.masarSites({ st: "custom", proxy: "socks5://127.0.0.1:1080" })); },
    },
  },
  {
    name: "sites-imp", url: "/sites/sites.html?v=imp",
    ready: () => !!window.masarSites,
    states: {
      "شجرة + كلمات المرور": async page => {
        await page.evaluate(() => window.masarSites({ sources: [{ id: "ff", b: "Firefox", prof: "default-release", n: 42 }, { id: "e1", b: "Edge", prof: "الملف الشخصي 1", n: 118 }], sel: "ff", dup: 3,
          tree: [{ id: "bar", n: "شريط المفضلة", sites: [{ n: "GitHub", u: "https://github.com/" }], kids: [{ id: "f1", n: "برمجة", sites: [{ n: "MDN", u: "https://developer.mozilla.org/" }], kids: [] }, { id: "f3", n: "تسوق", on: false, sites: [{ n: "Amazon", u: "https://amazon.eg/" }], kids: [] }] }],
          pw: { st: "ok", txt: "✓ استُورد 37 كلمة مرور من Firefox · احذف ملف CSV الآن" } }));
      },
      "بلا متصفحات": async page => { await page.evaluate(() => window.masarSites({ sources: [], sel: "", tree: [], dup: 0, pw: null })); },
    },
  },
  {
    name: "currency", url: "/currency/currency.html",
    ready: () => !!window.masarFx,
    states: {
      "الشاشة": async page => { await page.evaluate(m => window.masarFx.render(m), FX); },
      "بحث": async page => { await page.fill("#q", "مصر"); if (await page.locator(".row").count() !== 1) throw new Error("البحث باسم الدولة"); await page.hover(".row"); },
      "أرقام عربية وعكس": async page => {
        await page.fill("#q", ""); await page.fill("#amt", "١٬٠٠٠"); 
        if (await page.textContent("#resV") !== "3,750.60") throw new Error("تحويل 1000 دولار: " + await page.textContent("#resV"));
        await page.click("#swap");
        if (await page.textContent("#resV") !== "266.62") throw new Error("العكس: " + await page.textContent("#resV"));
        await page.click("#swap");
      },
      "سعر اليوم": async page => { await page.evaluate(m => window.masarFx.render(Object.assign({}, m, { state: "daily", status: '<b>سعر اليوم</b> · <bdi class="num">2026/12/21</bdi>', warn: "سوق العملات العالمي مغلق في عطلة نهاية الأسبوع" })), FX); },
      "دون إنترنت": async page => { await page.evaluate(m => window.masarFx.render(Object.assign({}, m, { state: "off", status: "<b>لا يوجد اتصال</b>", rates: null, open: null })), FX); },
      "شاشة صغيرة": async page => { await page.setViewportSize({ width: 960, height: 620 }); await page.evaluate(m => window.masarFx.render(m), FX); },
      "نافذة ضيقة": async page => { await page.setViewportSize({ width: 660, height: 560 }); },
    },
  },
  {
    name: "cleanup", url: "/cleanup/cleanup.html",
    ready: () => !!window.masarClean,
    states: {
      "الشاشة": async page => { await page.evaluate(m => window.masarClean.render(m), CLEAN); },
      "مرور على صف": async page => { await page.hover('.row[data-id="logs"]'); },
      "تنظيف شامل": async page => { await page.click('[data-a="full"]'); },
      "جارٍ التنظيف": async page => { await page.evaluate(m => window.masarClean.render(Object.assign({}, m, { state: "busy", busyText: "كاش صفحات البرنامج (1 من 3)", progress: 33 })), CLEAN); },
      "بعد التنظيف": async page => { await page.evaluate(m => window.masarClean.render(Object.assign({}, m, { state: "done", freed: 35651584, doneText: "نُظّف عنصران، ولم يُلمس شيء من بياناتك" })), CLEAN); },
      "شاشة صغيرة": async page => { await page.setViewportSize({ width: 1024, height: 700 }); await page.evaluate(m => window.masarClean.render(m), CLEAN); },
    },
  },
  {
    name: "livepanel", url: "/live/livepanel.html",
    ready: () => !!window.masarLive,
    states: {
      "المفضلة": async page => { await page.evaluate(m => window.masarLive(m), LIVE); },
      "جارٍ الاتصال + مرور": async page => { await page.evaluate(() => window.masarLive({ cur: "rb:2", curState: "connecting" })); await page.hover('.card[data-k="rb:3"]'); },
      "بحث": async page => {
        await page.fill("#q", "قرآن");
        await page.evaluate(() => window.masarLive({ q: "قرآن", found: [{ k: "rb:1", n: "إذاعة القرآن الكريم", s: "Saudi Arabia · في مفضلتك", fav: true, saved: true }, { k: "rb:7", n: "Saudi Quran1", s: "Saudi Arabia · من الدليل" }], more: 12 }));
      },
      "كل القنوات لمستخدم جديد": async page => { await page.fill("#q", ""); await page.evaluate(() => window.masarLive({ q: "", found: null, more: 0, tab: "all", fav: [], tip: "مفضلتك فارغة: هذه أكثر المحطات استماعًا في بلدك. اضغط ☆ لتحفظ أي قناة" })); },
      "مفضلة فارغة": async page => { await page.evaluate(() => window.masarLive({ tab: "fav", tip: "" })); },
      "كل القنوات + تلفزيون": async page => {
        await page.evaluate(() => window.masarLive({ tab: "all", kind: "tv", allBusy: true, allStatus: "" }));
        await page.hover('.card[data-k="rb:9"]');
      },
      "يذاع الآن + قناة معطلة": async page => {
        await page.evaluate(() => window.masarLive({ tab: "fav", kind: "", cur: "rb:1", curState: "playing", now: "برنامج القرآن الكريم — سورة البقرة",
          fav: [{ k: "rb:1", n: "إذاعة القرآن الكريم", s: "Saudi Arabia · قرآن", fav: true, saved: true }, { k: "rb:2", n: "Al Arabiya FM", s: "⚠ لم تعمل آخر مرة", fav: true, saved: true, bad: true }] }));
      },
      "مجموعات المفضلة + تسجيل": async page => {
        await page.evaluate(() => window.masarLive({ tab: "fav", kind: "", cur: "rb:1", curState: "playing", now: "", rec: "02:13",
          fav: [{ k: "rb:1", n: "إذاعة القرآن الكريم", s: "Saudi Arabia · قرآن", fav: true, saved: true, rec: true }, { k: "rb:2", n: "Al Arabiya FM", s: "Saudi Arabia · أخبار", fav: true, saved: true, g: "أخبار" }, { k: "rb:3", n: "MBC FM", s: "Saudi Arabia", fav: true, saved: true, g: "أخبار" }] }));
        await page.hover('.card[data-k="rb:2"]');
      },
      "تلفزيون البلد": async page => {
        await page.evaluate(() => window.masarLive({ tab: "all", kind: "tv", rec: "", cur: null, all: [{ k: "iptv:1", n: "Al Masriya", s: "مصر · أخبار" }, { k: "iptv:2", n: "Dead TV", s: "⚠ لا يستجيب الآن", bad: true }] }));
      },
      "إخفاء + مرور": async page => { await page.evaluate(() => window.masarLive({ tab: "fav", kind: "", allBusy: false })); await page.hover('[data-a="hide"]'); },
    },
  },
  {
    name: "ytsearch", url: "/ytsearch/ytsearch.html",
    ready: () => !!window.masarYt,
    states: {
      "فاضية + نص مكتوب": async page => { await page.fill("#q", "شسيشسيشسيشسيشس"); await page.evaluate(() => document.activeElement.blur()); },
      "تلميح الخانة": async page => { await page.fill("#q", ""); },
      "نتائج + تحديد": async page => {
        await page.fill("#q", "سي شارب");
        await page.evaluate(s => window.masarYt({ state: { q: "سي شارب", items: s, more: true, dest: "C# Advanced — Eng. Doaa Amin", menu: [{ key: "c1", label: "المكتبة" }, { key: "-" }, { key: "#", label: "دوراتك" }, { key: "c2", label: "3 · Advanced C#", on: true }] } }), SAMPLE);
        await page.click('.it[data-i="0"] .cb');
        await page.hover('.it[data-i="0"]');
      },
      "قائمة «أضف ▾»": async page => { await page.click('.it[data-i="0"] [data-a="menu"]'); await page.hover("#menu .k"); },
      "رسالة نجاح": async page => { await page.evaluate(() => window.masarYt({ toast: "أُضيف فيديو واحد إلى «3 · Advanced C#»" })); },
      "رسالة خطأ": async page => { await page.evaluate(() => window.masarYt({ toast: "تعذّر الإضافة", err: true })); },
      "قائمة تشغيل مفتوحة": async page => {
        await page.evaluate(() => window.masarYt({ state: { view: "playlist", pl: { url: "p1", title: "دورة ASP.NET من الصفر", channel: "قناة الدروس", entries: [{ url: "e1", title: "المقدمة", ms: 300000 }, { url: "e2", title: "الإعداد", ms: 600000, have: { text: "x" } }] } } }));
        await page.click('.rows .r[data-i="0"] .cb');
      },
      "لوحة المعاينة": async page => {
        await page.evaluate(s => window.masarYt({ state: { view: "results", pl: null, offline: false, items: s, dest: "3 · Advanced C#" }, pvOpen: { url: "https://youtu.be/a1", title: s[0].title, channel: s[0].channel, views: s[0].views, ms: 1830000, at: 312000, src: "missing.mp4" } }), SAMPLE);
        await page.waitForTimeout(400);
      },
      "لوحة المعاينة: في مكتبتك": async page => { await page.evaluate(() => window.masarYt({ pv: { url: "https://youtu.be/a1", inLib: true, where: "3 · Advanced C#" } })); },
      "بدون إنترنت": async page => { await page.evaluate(() => window.masarYt({ state: { view: "results", pl: null, offline: true, items: [] } })); },
    },
  },
  {
    name: "calendar", url: "/Calendar/calendar.html",
    host: true,
    ready: () => !!(window.masar && document.querySelector(".fc")),
    states: {
      "شهر": async page => { await page.evaluate(() => window.masar.init({ lib: [{ id: "c1", name: "C# Advanced", title: "C# Advanced", color: "#7c5cc4", lectures: [{ id: "l1", title: "المقدمة", groupId: "g1", done: true }, { id: "l2", title: "الوراثة", groupId: "g2" }] }], view: "dayGridMonth" })); },
      "أسبوع": async page => { await page.click('#views button[data-view="timeGridWeek"]'); },
      "جدول": async page => { await page.click('#views button[data-view="listWeek"]'); },
      "مهمة جديدة": async page => { await page.click("#btnNew"); await page.fill("#edName", "مراجعة الدرس"); },
      "تفاصيل موعد": async page => {
        await page.keyboard.press("Escape"); await page.evaluate(() => { document.querySelectorAll(".modal").forEach(m => m.hidden = true); });
        await page.click('#views button[data-view="timeGridWeek"]'); await page.waitForTimeout(200);
        await page.click(".fc-timegrid-event"); await page.waitForTimeout(150);
      },
      "توزيع دورة": async page => { await page.mouse.click(5, 5); await page.evaluate(() => window.masar.openDistribute("c1")); await page.evaluate(() => window.masar.onDistPreview("٣٠ محاضرة على ٥ أسابيع")); },
      "تقرير الأسبوع": async page => {
        await page.evaluate(() => { document.querySelectorAll(".modal").forEach(m => m.hidden = true); window.masar.showReport({ from: "2026-12-12", fromText: "12 ديسمبر", toText: "18 ديسمبر", planned: 10, done: 6, classes: 3, attended: 2, absent: 1, studyText: "4 س 20 د",
          kinds: [{ name: "محاضرة", planned: 6, done: 4 }], overdue: [{ title: "حل التمارين", when: "الأحد" }] }); });
      },
      "رسالة": async page => { await page.evaluate(() => { document.querySelectorAll(".modal").forEach(m => m.hidden = true); window.masar.toast("اتحفظ"); }); },
    },
  },
  {
    name: "reader", url: "/Reader/reader.html",
    host: true,
    ready: () => !!window.masar,
    states: {
      "دفتر": async page => {
        await page.evaluate(() => { const now = Date.now(); window.masar.open({ format: "board", gen: 1, title: "دفتر الاختبار", board: JSON.stringify({ v: 1, kind: "notebook", title: "دفتر الاختبار", u: now, sec: "s1", sections: [{ id: "s1", name: "المقطع الأول", color: "#1971c2" }], pages: [{ id: "p1", w: 595, h: 842, bg: "white", pat: "lines", name: "", sec: "s1", d: now }] }) }); });
        await page.waitForFunction(() => document.querySelector(".bd-page"), null, { timeout: 15000 }).catch(() => { });
      },
      "القلم": async page => { await page.evaluate(() => window.masar.nbCmd("pen")); },
      "تحويل الكتابة إلى نص": async page => {
        await page.evaluate(() => { const { Ink } = window.masar.inkTest(); const B = window.masar.boardTest(); const id = B.vis()[0].id;
          Ink.doc.add?.(id, { t: "stroke", pts: [[100, 100], [200, 120], [300, 100]], c: "#000", w: 3 }); });
        await page.click(".bd-tools button:has-text('إلى نص')").catch(() => { });
        await page.waitForSelector(".ink-ai-dlg", { timeout: 4000 }).catch(() => { });
      },
      "الأدوات العلمية": async page => { await page.evaluate(() => { document.querySelector(".ink-ai-dlg")?.remove(); window.masar.sciTest().Sci.open(); }); },
      "ترتيب الصفحات": async page => { await page.evaluate(() => { window.masar.sciTest().Sci.close(); window.masar.pageEditor(); }); await page.waitForTimeout(400); },
      "محاكي أردوينو": async page => {
        await page.evaluate(() => { document.querySelector("#pageEditor")?.setAttribute("hidden", ""); window.__ardu = window.masar.sciTest().Sci.ardu.open({ code: "void setup(){}\nvoid loop(){}", title: "تجربة" }); });
        await page.waitForSelector(".ard-win", { timeout: 8000 }).catch(() => { });
        await page.waitForTimeout(600);
      },
    },
  },
  {
    name: "home", url: "/home/home.html",
    ready: () => !!window.masarHome,
    states: {
      "دورات ويومك": async page => { await page.evaluate(m => window.masarHome.render(m), HOME); },
      "وقت الأذان": async page => {
        await page.evaluate(m => window.masarHome.render(Object.assign({}, m, { today: Object.assign({}, m.today, { prayer: Object.assign({}, m.today.prayer, { adhan: { name: "المغرب", time: "5:12 م" } }) }) })), HOME);
        await page.evaluate(() => document.getAnimations().forEach(a => a.pause()));
      },
      "مرور على دورة": async page => { await page.setViewportSize({ width: 1600, height: 1000 }); await page.hover(".cards .cc"); await page.setViewportSize({ width: 1180, height: 760 }); },
      "مكتبة فارغة": async page => { await page.evaluate(m => window.masarHome.render(Object.assign({}, m, { resume: null, items: [], notes: [], today: { prayer: null, plan: { count: "", items: [] }, events: [], study: { min: 0, goal: 60, streak: 0, week: m.today.study.week.map(w => ({ d: w.d, m: 0 })) } } })), HOME); },
      "لا دورات جارية": async page => { await page.evaluate(m => window.masarHome.render(Object.assign({}, m, { resume: null, items: [], notice: { title: "أكملت كل الدورات ✓", text: "أضف دورة جديدة من «أضف»." } })), HOME); },
    },
  },
];

// جسر WebView2 وهمي: الصفحات بتبعت رسائل وبتستنى ردود بسيطة
function bridge() {
  window.__posted = [];
  window.chrome = window.chrome || {};
  window.chrome.webview = {
    postMessage(s) {
      const m = typeof s === "string" ? JSON.parse(s) : s; window.__posted.push(m);
      if (m.t === "range" && window.masar && window.masar.onEvents) {
        const d = new Date(); const ymd = x => x.toISOString().slice(0, 10);
        setTimeout(() => window.masar.onEvents(m.id, [
          { id: "e1", title: "محاضرة EF Core", start: ymd(d) + "T10:00:00", end: ymd(d) + "T11:30:00", color: "#3b82c4", kind: "lecture" },
          { id: "e2", title: "مهمة: حل التمارين", start: ymd(d), allDay: true, color: "#c48a2f", kind: "task" },
          { id: "e3", title: "اختبار", start: ymd(d) + "T14:00:00", end: ymd(d) + "T15:00:00", color: "#c4564a", kind: "exam", done: true }]), 5);
      }
    },
    addEventListener() { }, removeEventListener() { }
  };
}

const { chromium } = loadPlaywright();
const srv = await serve();
const base = `http://127.0.0.1:${srv.address().port}`;
const exe = process.env.CHROME_PATH || (fs.existsSync("/usr/bin/google-chrome") ? "/usr/bin/google-chrome" : undefined);
const browser = await chromium.launch({ executablePath: exe, args: ["--no-sandbox"] });
const audit = fs.readFileSync(path.join(SRC, "UI/Web/contrast-audit.js"), "utf8");
const only = process.argv.slice(2).filter(a => !a.startsWith("--") && a !== (SHOTS && process.argv[shotsAt + 1]));
let fails = 0, checks = 0;
const errors = [];

for (const p of palettes()) {
  for (const pg of PAGES) {
    if (only.length && !only.some(o => pg.name.includes(o) || p.key.includes(o))) continue;
    const ctx = await browser.newContext({ viewport: { width: 1180, height: 760 }, colorScheme: p.dark ? "dark" : "light" });
    const page = await ctx.newPage();
    page.on("pageerror", e => errors.push(`${pg.name}/${p.key}: ${e.message}`));
    await page.addInitScript(bridge);
    // زي البرنامج: الثيم بيتحط بدري قبل أول رسم (AddScriptToExecuteOnDocumentCreated + DOMContentLoaded)
    await page.addInitScript(`(${(s) => { const run = () => { try { (0, eval)(s); } catch (e) { } }; run(); document.addEventListener("DOMContentLoaded", run); }})(${JSON.stringify(themeScript(p))})`);
    await page.goto(base + pg.url);
    await page.waitForFunction(pg.ready, null, { timeout: 20000 });
    await page.addScriptTag({ content: audit });
    for (const [state, setup] of Object.entries(pg.states)) {
      checks++;
      let bad;
      try {
        await setup(page);
        await page.waitForTimeout(150);
        bad = await page.evaluate(() => window.__masarContrast());
      } catch (e) { bad = [{ sel: "(فشل تجهيز الحالة)", text: String(e.message).slice(0, 120), ratio: 0, min: 0 }]; }
      const tag = `${p.key.padEnd(5)} ${pg.name} «${state}»`;
      if (SHOTS) await page.screenshot({ path: path.join(SHOTS, `${pg.name}-${p.key}-${checks}.png`) });
      if (bad.length) {
        fails++;
        console.log(`✗ ${tag}`);
        for (const b of bad.slice(0, 12)) console.log(`    ${b.ratio} < ${b.min}  ${b.fg} على ${b.bg}  ${b.sel}  «${b.text}»`);
        if (bad.length > 12) console.log(`    … و${bad.length - 12} غيرهم`);
      } else console.log(`✓ ${tag}`);
    }
    await ctx.close();
  }
}
// الرئيسية بلا تمرير على أي مقاس: fit() تضغط ثم تصغّر حتى تتسع الصفحة كلها
if (!only.length || only.some(o => "home".includes(o))) {
  const ctx = await browser.newContext({ viewport: { width: 1180, height: 760 } });
  const page = await ctx.newPage();
  await page.addInitScript(bridge);
  await page.addInitScript(`(${(s) => { const run = () => { try { (0, eval)(s); } catch (e) { } }; run(); document.addEventListener("DOMContentLoaded", run); }})(${JSON.stringify(themeScript(palettes()[0]))})`);
  await page.goto(base + "/home/home.html");
  await page.waitForFunction(() => !!window.masarHome, null, { timeout: 20000 });
  await page.evaluate(m => window.masarHome.render(m), HOME);
  for (const [w, h] of [[1920, 1040], [1585, 890], [1366, 640], [1180, 700], [1024, 600], [900, 560], [760, 520], [1600, 480]]) {
    checks++;
    await page.setViewportSize({ width: w, height: h });
    await page.waitForTimeout(120);
    const r = await page.evaluate(() => { window.masarHome.fit(); const d = document.documentElement; return { sh: d.scrollHeight, sw: d.scrollWidth, ih: innerHeight, iw: innerWidth, fit: d.dataset.fit || "" }; });
    const tag = `home بلا تمرير ${w}×${h} (${r.fit || "كاملة"})`;
    if (r.sh > r.ih + 1 || r.sw > r.iw + 1) { fails++; console.log(`✗ ${tag}: ${r.sw}×${r.sh}`); } else console.log(`✓ ${tag}`);
  }
  await ctx.close();
}
await browser.close(); srv.close();
if (errors.length) console.log("أخطاء الصفحات:\n  " + errors.slice(0, 10).join("\n  "));
console.log(`\n${checks - fails}/${checks} حالة بدون مشاكل تباين`);
process.exit(fails ? 1 : 0);
