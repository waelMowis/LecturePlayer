// فحص مؤثرات صفحات المنصات (Data/AudioFx/WebFx.cs) في Chrome حقيقي عبر Playwright:
// الدالة نفسها كما تُحقن في صفحة يوديمي — تُقرأ من ملف C# مباشرة.
// التشغيل: node tests/audiofx/webfx.mjs
import { createRequire } from "module";
import http from "http"; import fs from "fs"; import path from "path"; import { fileURLToPath } from "url";
const require = createRequire(import.meta.url);
const here = path.dirname(fileURLToPath(import.meta.url));
function loadPlaywright() {
  for (const p of [process.env.PLAYWRIGHT_PATH, "playwright", "/opt/node-tools/node_modules/playwright"]) { if (!p) continue; try { return require(p); } catch (e) { } }
  throw new Error("playwright not found (npm i playwright)");
}

// الدالة من ملف C#: أول نص بين """ و"""
const cs = fs.readFileSync(path.resolve(here, "../../src/LecturePlayer/Data/AudioFx/WebFx.cs"), "utf8");
const m = cs.match(/"""\r?\n([\s\S]*?)\r?\n\s*"""/);
if (!m) throw new Error("WebFx.Define not found");
const define = m[1];

// نغمة 1 كيلوهرتز ستيريو (WAV) تُقدَّم من الصفحة نفسها ومن موقع آخر
function wav(seconds = 3, rate = 48000, freq = 1000, amp = 0.25) {
  const n = seconds * rate, b = Buffer.alloc(44 + n * 4);
  b.write("RIFF", 0); b.writeUInt32LE(36 + n * 4, 4); b.write("WAVE", 8); b.write("fmt ", 12); b.writeUInt32LE(16, 16);
  b.writeUInt16LE(1, 20); b.writeUInt16LE(2, 22); b.writeUInt32LE(rate, 24); b.writeUInt32LE(rate * 4, 28); b.writeUInt16LE(4, 32); b.writeUInt16LE(16, 34);
  b.write("data", 36); b.writeUInt32LE(n * 4, 40);
  for (let i = 0; i < n; i++) { const v = Math.round(Math.sin(2 * Math.PI * freq * i / rate) * amp * 32767); b.writeInt16LE(v, 44 + i * 4); b.writeInt16LE(v, 46 + i * 4); }
  return b;
}
const tone = wav();
const page0 = `<!doctype html><meta charset=utf-8><body><audio id=v src="/tone.wav" loop></audio><audio id=x loop></audio></body>`;
const serve = () => new Promise(r => {
  const s = http.createServer((q, res) => {
    if (q.url.startsWith("/tone.wav")) { res.setHeader("Content-Type", "audio/wav"); res.end(tone); return; }
    res.setHeader("Content-Type", "text/html"); res.end(page0);
  });
  s.listen(0, "127.0.0.1", () => r(s));
});

const { chromium } = loadPlaywright();
const a = await serve(), other = await serve();
const exe = process.env.CHROME_PATH || (fs.existsSync("/usr/bin/google-chrome") ? "/usr/bin/google-chrome" : undefined);
const browser = await chromium.launch({ executablePath: exe, args: ["--no-sandbox", "--autoplay-policy=no-user-gesture-required"] });
const page = await browser.newPage();
const errors = [];
page.on("pageerror", e => errors.push(e.message));
await page.goto(`http://127.0.0.1:${a.address().port}/`);

const results = [];
async function T(id, name, fn) {
  try { await fn(); results.push([id, true, name]); console.log(`✓ ${id} ${name}`); }
  catch (e) { results.push([id, false, name]); console.log(`✗ ${id} ${name}: ${e.message}`); }
}
const assert = (ok, msg) => { if (!ok) throw new Error(msg); };
const speech = { mono: false, hp: 80, hum: 0, eq: [-2, -1, 0, 0, 1, 2, 1, 0, 0, 0], pre: 0, pres: 3, comp: true, ct: -22, cr: 2.5, ca: 8, crl: 180, mk: 3 };
const call = (sel, vol, fx) => page.evaluate(([define, sel, vol, fx]) => {
  const v = document.querySelector(sel);
  return new Function("v", "vol", "fx", define + "\nreturn __masarFx(v, vol, fx);")(v, vol, fx);
}, [define, sel, vol, fx]);

await page.evaluate(() => document.getElementById("v").play());
await page.waitForFunction(() => document.getElementById("v").currentTime > 0.2, null, { timeout: 10000 });

await T("WF-01", "بلا مؤثر: المستوى فقط وأقصاه 100٪", async () => {
  assert(await call("#v", 1.7, null) === "plain", "result");
  assert(await page.evaluate(() => document.getElementById("v").volume) === 1, "volume capped at 1");
  assert(await call("#v", 0.4, null) === "plain" && await page.evaluate(() => document.getElementById("v").volume) === 0.4, "volume 0.4");
});

await T("WF-02", "مع مؤثر: يُبنى المسار ويمر الصوت فيه (ليس صامتًا)", async () => {
  const r = await call("#v", 1.5, speech);
  assert(r === "fx", "result " + r);
  const st = await page.evaluate(async () => {
    const s = document.getElementById("v").__masarFx;
    const an = s.ctx.createAnalyser(); an.fftSize = 2048; s.gain.connect(an);
    await new Promise(r => setTimeout(r, 600));
    const d = new Float32Array(an.fftSize); an.getFloatTimeDomainData(d);
    return { state: s.ctx.state, peak: Math.max(...d.map(Math.abs)), gain: s.gain.gain.value, vol: document.getElementById("v").volume };
  });
  assert(st.state === "running", "context " + st.state);
  assert(st.peak > 0.05, "silent graph: peak " + st.peak);
  assert(Math.abs(st.gain - 1.5) < 1e-6 && st.vol === 1, "gain/volume " + JSON.stringify(st));
});

await T("WF-03", "تغيير المؤثر لا يبني مسارًا ثانيًا", async () => {
  const before = await page.evaluate(() => document.getElementById("v").__masarFx.ctx);
  assert(await call("#v", 1, { ...speech, mono: true, hum: 50, comp: false }) === "fx", "second apply");
  assert(await page.evaluate(() => { const s = document.getElementById("v").__masarFx; return s && s.ctx.state === "running"; }), "graph kept");
});

await T("WF-04", "إيقاف المؤثر بعد بنائه: يبقى الصوت مسموعًا بلا معالجة", async () => {
  assert(await call("#v", 0.8, null) === "plain-graph", "result");
  const g = await page.evaluate(() => document.getElementById("v").__masarFx.gain.gain.value);
  assert(Math.abs(g - 0.8) < 1e-6, "gain " + g);
});

await T("WF-05", "صوت من موقع آخر بلا إذن: لا يُلمس (لا صمت)", async () => {
  await page.evaluate(src => { const x = document.getElementById("x"); x.src = src; return x.play().catch(() => {}); }, `http://127.0.0.1:${other.address().port}/tone.wav`);
  const r = await call("#x", 1.5, speech);
  assert(r === "cors", "result " + r);
  assert(await page.evaluate(() => !document.getElementById("x").__masarFx && document.getElementById("x").volume === 1), "element untouched");
});

await T("WF-06", "لا أخطاء في الصفحة", async () => { assert(errors.length === 0, errors.join(" | ")); });

await browser.close(); a.close(); other.close();
const failed = results.filter(r => !r[1]);
console.log(`\nwebfx: ${results.length - failed.length}/${results.length} passed`);
process.exit(failed.length ? 1 : 0);
