// تصوير شاشات التطبيق الحقيقي (نسخة الويب من نفس الكود) بمقاس الجوال 390×844، لمقارنتها بالتصميم المعتمد.
// الاستخدام: npx expo export --platform web --output-dir dist-web && node tools/shots.mjs dist-web OUT_DIR [themes]
import { createRequire } from "module";
import http from "http";
import fs from "fs";
import path from "path";
const require = createRequire(import.meta.url);
const { chromium } = require(process.env.PLAYWRIGHT_PATH ?? "playwright");

const [dist, out, themesArg] = process.argv.slice(2);
const themes = (themesArg ?? "dark,light,blue,sepia").split(",");
fs.mkdirSync(out, { recursive: true });
const types = { ".html": "text/html", ".js": "text/javascript", ".ttf": "font/ttf", ".png": "image/png", ".ico": "image/x-icon", ".json": "application/json" };
const server = http.createServer((req, res) => {
  let p = path.join(dist, decodeURIComponent(req.url.split("?")[0]));
  if (!fs.existsSync(p) || fs.statSync(p).isDirectory()) p = path.join(dist, "index.html");
  res.writeHead(200, { "content-type": types[path.extname(p)] ?? "application/octet-stream" });
  fs.createReadStream(p).pipe(res);
}).listen(0);
const base = `http://127.0.0.1:${server.address().port}`;
const NOW = "2026-12-19T13:47:34";
const screens = [
  ["1-الدخول", "/signin", ""],
  ["2-الرئيسية", "/", "&demo=1"],
  ["3-دوراتي", "/courses", "&demo=1"],
  ["4-صفحة-الدورة", "/course/c1", "&demo=1"],
  ["6-عبادتي", "/ibada", "&demo=1"],
  ["9-التقويم", "/calendar", "&demo=1"],
  ["11-القائمة-الجانبية", "/courses", "&demo=1&drawer=1"],
  ["الإعدادات", "/settings", "&demo=1"],
];
const browser = await chromium.launch({ executablePath: process.env.CHROME ?? undefined, args: ["--no-proxy-server"] });
for (const th of themes) {
  for (const [name, route, extra] of screens) {
    const page = await browser.newPage({ viewport: { width: 390, height: 844 }, deviceScaleFactor: 2, timezoneId: "Asia/Riyadh", locale: "ar-SA" });
    await page.goto(`${base}${route}?shot=1&theme=${th}&now=${NOW}${extra}`);
    await page.waitForTimeout(1200);
    await page.evaluate(() => document.fonts.ready);
    await page.screenshot({ path: path.join(out, `${th}-${name}.png`) });
    await page.close();
  }
}
await browser.close(); server.close();
console.log("shots:", fs.readdirSync(out).length);
