// يفتح قارئ «مسار» الحقيقي (src/LecturePlayer/Reader) في Chrome عبر Playwright، مع جسر وهمي مكان WebView2:
// الرسائل للبرنامج تتسجل في window.__posted، وطلبات الحفظ ترجع رابط POST محلي، و«حوّل إلى نص» يرد برد جاهز.
import { createRequire } from "module";
import http from "http"; import fs from "fs"; import path from "path"; import { fileURLToPath } from "url";
const require = createRequire(import.meta.url);
const here = path.dirname(fileURLToPath(import.meta.url));
export const ROOT = path.resolve(here, "../../src/LecturePlayer/Reader");
function loadPlaywright() {
  for (const p of [process.env.PLAYWRIGHT_PATH, "playwright", "/opt/node-tools/node_modules/playwright"]) { if (!p) continue; try { return require(p); } catch (e) { } }
  throw new Error("playwright not found (npm i playwright)");
}
const types = { ".html": "text/html", ".js": "text/javascript", ".mjs": "text/javascript", ".css": "text/css", ".json": "application/json", ".wasm": "application/wasm", ".png": "image/png" };
export const saved = [];
export function serve() {
  return new Promise(r => {
    const s = http.createServer((q, res) => {
      if (q.method === "POST") { const chunks = []; q.on("data", d => chunks.push(d)); q.on("end", () => { saved.push({ url: q.url, size: Buffer.concat(chunks).length }); res.setHeader("Access-Control-Allow-Origin", "*"); res.end("ok"); }); return; }
      const f = path.join(ROOT, decodeURIComponent(q.url.split("?")[0]));
      if (!f.startsWith(ROOT)) { res.statusCode = 403; res.end(); return; }
      fs.readFile(f, (e, d) => { if (e) { res.statusCode = 404; res.end(); return; } res.setHeader("Content-Type", types[path.extname(f)] || "application/octet-stream"); res.end(d); });
    });
    s.listen(0, "127.0.0.1", () => r(s));
  });
}
export async function launch() {
  const { chromium } = loadPlaywright();
  const srv = await serve();
  const exe = process.env.CHROME_PATH || (fs.existsSync("/usr/bin/google-chrome") ? "/usr/bin/google-chrome" : undefined);
  const browser = await chromium.launch({ executablePath: exe, args: ["--no-sandbox"] });
  const ctx = await browser.newContext({ viewport: { width: 1400, height: 900 }, permissions: ["clipboard-read", "clipboard-write"] });
  const page = await ctx.newPage();
  const errors = [];
  page.on("pageerror", e => errors.push(e.message));
  page.on("console", m => { if (m.type() === "error" && !/Failed to load resource/.test(m.text())) errors.push("console: " + m.text()); });
  page.dialogs = [];
  page.answers = [];   // ردود prompt/confirm بالترتيب (undefined = قبول، false = إلغاء، نص = الرد)
  page.on("dialog", d => { page.dialogs.push(d.type() + ": " + d.message()); const a = page.answers.length ? page.answers.shift() : undefined; if (a === false) d.dismiss(); else d.accept(typeof a === "string" ? a : undefined); });
  const port = srv.address().port;
  await page.addInitScript(port => {
    window.__posted = []; window.__ai = { mode: "ok", text: "النص المكتوب", delay: 30 };
    window.chrome = window.chrome || {};
    window.chrome.webview = {
      postMessage(s) {
        const m = JSON.parse(s); window.__posted.push(m);
        if (m.t === "pick") setTimeout(() => window.masar.pickResult(m.id, window.__pickCancel ? null : `http://127.0.0.1:${port}/save/${encodeURIComponent(m.name || "out")}`), 5);
        if (m.t === "aiink") {
          const a = window.__ai;
          setTimeout(() => window.masar.aiInkResult(m.id, a.mode === "ok" ? { ok: true, text: a.text } : a.mode === "never" ? null : { ok: false, error: a.error || "خطأ تجريبي" }), a.delay);
          if (a.mode === "never") window.masar.aiInkResult = window.masar.aiInkResult; // لا رد
        }
      },
      addEventListener() { }, removeEventListener() { }
    };
  }, port);
  await page.goto(`http://127.0.0.1:${port}/reader.html`);
  await page.waitForFunction(() => window.masar);
  return { browser, page, errors, srv };
}
export function notebook(o = {}) {
  const now = Date.now();
  const secs = o.sections || [{ id: "s1", name: "المقطع الأول", color: "#1971c2" }];
  const pages = o.pages || [{ id: "p1", w: 595, h: 842, bg: "white", pat: "lines", name: "", sec: secs[0].id, d: now }];
  return { v: 1, kind: "notebook", title: o.title || "دفتر الاختبار", u: now, sec: o.sec || secs[0].id, sections: secs, pages };
}
