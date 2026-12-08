// 100 سيناريو للدفاتر على القارئ الحقيقي: 50 استخدام عادي + 50 خطأ متعمد من المستخدم.
// التشغيل: node tests/notebooks/scenarios.mjs  [رقم أو جزء من الاسم للتصفية]
import { launch, notebook, saved } from "./harness.mjs";
import fs from "fs"; import path from "path"; import os from "os";

const { browser, page, errors, srv } = await launch();
const filter = process.argv[2] || "";
const results = [];
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "nbt-"));
const pngFile = (name, w, h, color = "#3b82f6") => {
  // PNG حقيقي من المتصفح نفسه
  return page.evaluate(async ([w, h, color]) => { const c = document.createElement("canvas"); c.width = w; c.height = h; const x = c.getContext("2d"); x.fillStyle = color; x.fillRect(0, 0, w, h); x.fillStyle = "#fff"; x.fillRect(w / 4, h / 4, w / 2, h / 2); return c.toDataURL("image/png").split(",")[1]; }, [w, h, color])
    .then(b64 => { const f = path.join(tmp, name); fs.writeFileSync(f, Buffer.from(b64, "base64")); return f; });
};

// ---------------------------------------------------------------- أدوات
const sleep = ms => page.waitForTimeout(ms);
function assert(ok, msg) { if (!ok) throw new Error(msg); }
async function open(nb = notebook(), ink = null) {
  await page.evaluate(([nb, ink]) => { document.querySelector(".ink-ai-dlg")?.remove(); window.__ai = { mode: "ok", text: "النص المكتوب", delay: 30 }; window.__pickCancel = false; window.__posted = []; masar.open({ format: "board", board: JSON.stringify(nb), ink, gen: 1, title: nb.title }); }, [nb, ink]);
  await page.waitForFunction(() => masar.boardTest().ready && document.querySelector(".bd-page .ink-layer"));
  await sleep(250);
}
const B = (fn, arg) => page.evaluate(new Function("arg", `const B = masar.boardTest(), I = masar.inkTest().Ink, U = masar.inkTest().InkUI; return (${fn})(arg);`), arg);
const items = (i = 0) => B(i => I.doc.items(B.vis()[i].id).map(x => ({ ...x, img: x.img ? x.img.slice(0, 30) : undefined })), i);
const pageId = (i = 0) => B(i => B.vis()[i].id, i);
async function rect(i = 0) {
  await B(i => { const d = B.pagesEl.children[i]; d.scrollIntoView({ block: "start" }); }, i);
  await sleep(60);
  return B(i => { const r = B.pagesEl.children[i].querySelector(".ink-layer").getBoundingClientRect(); return { x: r.left, y: r.top, w: r.width, h: r.height }; }, i);
}
async function P(i, x, y) { const r = await rect(i); const k = r.w / 1000; return [r.x + x * k, r.y + y * k]; }
async function drag(i, pts, opts = {}) {
  const r = opts.noScroll ? await B(i => { const r = B.pagesEl.children[i].querySelector(".ink-layer").getBoundingClientRect(); return { x: r.left, y: r.top, w: r.width, h: r.height }; }, i) : await rect(i);
  const k = r.w / 1000, c = p => [r.x + p[0] * k, r.y + p[1] * k];
  if (opts.shift) await page.keyboard.down("Shift");
  await page.mouse.move(...c(pts[0])); await page.mouse.down();
  for (const p of pts.slice(1)) await page.mouse.move(...c(p), { steps: 2 });
  await page.mouse.up();
  if (opts.shift) await page.keyboard.up("Shift");
  await sleep(40);
}
/** «جملة» مكتوبة بخط اليد: 4 كلمات متموجة على سطر. */
async function writeSentence(i = 0, y = 300, x0 = 700) {
  await tool("pen", "pen");
  for (let w = 0; w < 4; w++) {
    const pts = []; const sx = x0 - w * 120;
    for (let j = 0; j <= 12; j++) pts.push([sx - j * 7, y + Math.sin(j * 1.3) * 12]);
    await drag(i, pts);
  }
}
async function tool(t, sub) { await B(([t, sub]) => { if (!I.on) U.setOn(true); I.setTool(t, sub); }, [t, sub]); }
async function lasso(i, box) { await tool("select"); const [x0, y0, x1, y1] = box; await drag(i, [[x0, y0], [x1, y0], [x1, y1], [x0, y1], [x0, y0 + 2]]); }
async function typeKey(ch) {
  // حرف عربي: Playwright بيكتبه insertText من غير keydown — نبعت keydown زي ويندوز
  await page.evaluate(ch => { const t = document.activeElement || document.body; t.dispatchEvent(new KeyboardEvent("keydown", { key: ch, bubbles: true, cancelable: true })); }, ch);
  await sleep(30);
}
async function typeText(s) {
  // أول حرف بيفتح مربع النص، والباقي بيتكتب جواه
  await typeKey(s[0]);
  if (s.length > 1) await page.keyboard.insertText(s.slice(1));
}
async function endEdit() { await page.evaluate(() => document.activeElement?.blur()); await sleep(40); }
async function paste(data) {
  // حدث لصق بمحتوى (نص/صورة/علامة الرسم المنسوخ)
  return page.evaluate(async d => {
    const dt = new DataTransfer();
    if (d.text != null) dt.setData("text/plain", d.text);
    if (d.mine) dt.setData("application/x-masar-ink", d.mine);
    if (d.png) { const b = await (await fetch("data:image/png;base64," + d.png)).blob(); dt.items.add(new File([b], "x.png", { type: "image/png" })); }
    if (d.file) dt.items.add(new File([d.file.body], d.file.name, { type: d.file.type }));
    const e = new ClipboardEvent("paste", { clipboardData: dt, bubbles: true, cancelable: true });
    window.dispatchEvent(e); return e.defaultPrevented;
  }, data);
}
async function drop(i, at, files) {
  const [x, y] = await P(i, ...at);
  return page.evaluate(async ([x, y, files]) => {
    const dt = new DataTransfer();
    for (const f of files) { const body = f.b64 ? await (await fetch("data:" + f.type + ";base64," + f.b64)).blob() : new Blob([f.text || ""], { type: f.type }); dt.items.add(new File([body], f.name, { type: f.type })); }
    const t = document.elementFromPoint(x, y);
    t.dispatchEvent(new DragEvent("dragover", { dataTransfer: dt, bubbles: true, cancelable: true, clientX: x, clientY: y }));
    t.dispatchEvent(new DragEvent("drop", { dataTransfer: dt, bubbles: true, cancelable: true, clientX: x, clientY: y }));
  }, [x, y, files]);
}
const b64png = (w, h) => page.evaluate(([w, h]) => { const c = document.createElement("canvas"); c.width = w; c.height = h; const x = c.getContext("2d"); x.fillStyle = "#e03131"; x.fillRect(0, 0, w, h); return c.toDataURL("image/png").split(",")[1]; }, [w, h]);
const posted = t => page.evaluate(t => window.__posted.filter(m => m.t === t), t);
const toast = () => page.evaluate(() => { const t = document.getElementById("inktoast"); return t && !t.hidden ? t.textContent : ""; });
const twoPages = () => notebook({ pages: [{ id: "p1", w: 595, h: 842, bg: "white", pat: "lines", name: "أ", sec: "s1", d: 1 }, { id: "p2", w: 595, h: 842, bg: "white", pat: "lines", name: "ب", sec: "s1", d: 1 }] });
const twoSecs = () => notebook({ sections: [{ id: "s1", name: "رياضيات", color: "#1971c2" }, { id: "s2", name: "علوم", color: "#e03131" }],
  pages: [{ id: "p1", w: 595, h: 842, bg: "white", pat: "lines", name: "", sec: "s1", d: 1 }, { id: "p2", w: 595, h: 842, bg: "white", pat: "lines", name: "", sec: "s1", d: 1 }, { id: "q1", w: 595, h: 842, bg: "white", pat: "lines", name: "", sec: "s2", d: 1 }] });

// ---------------------------------------------------------------- السيناريوهات
const N = [], M = [];
const n = (name, run) => N.push({ name, run }), m = (name, run) => M.push({ name, run });

// ======== 50 استخدام عادي ========
n("فتح دفتر: صفحة A4 بسطور وعمود المقاطع والأقلام جاهزة", async () => {
  await open();
  const r = await B(() => ({ w: B.curPage().w, secs: document.querySelectorAll(".nb-sec").length, on: I.on, tool: I.tool, tools: [...B.tools.querySelectorAll("[data-nbt]")].map(b => b.dataset.nbt).join(",") }));
  assert(r.w === 595 && r.secs === 1 && r.on && r.tool === "pen", JSON.stringify(r));
  assert(r.tools === "pen,text,select,eraser", "notebook toolbar tools: " + r.tools);
});
n("الكتابة بالقلم: خط يتحفظ ويتبعت للبرنامج", async () => {
  await open(); await writeSentence();
  const it = await items(); await B(() => I.flush());
  assert(it.filter(x => x.t === "stroke").length === 4, "4 strokes: " + it.length);
  const ink = await posted("ink"); assert(ink.length && Object.keys(ink.at(-1).pages).includes("p1"), "ink posted");
});
n("القلم الرقمي بضغط مختلف: الخط بيسجل الضغط", async () => {
  await open();
  const r = await rect(0);
  await page.evaluate(r => { const L = document.querySelector(".bd-page .ink-layer"); const ev = (t, x, y, p) => L.dispatchEvent(new PointerEvent(t, { bubbles: true, cancelable: true, pointerId: 7, pointerType: "pen", pressure: p, button: t === "pointermove" ? -1 : 0, buttons: t === "pointerup" ? 0 : 1, clientX: r.x + x, clientY: r.y + y }));
    ev("pointerdown", 100, 200, 0.2); for (let i = 1; i < 15; i++) ev("pointermove", 100 + i * 10, 200 + i, 0.2 + i * 0.05); ev("pointerup", 250, 215, 0); }, r);
  await sleep(50);
  const it = await items(); const s = it.find(x => x.t === "stroke");
  assert(s && s.pr === 1 && s.pts.some(p => p[2] > 0.6), "pressure stroke " + JSON.stringify(s?.pts?.slice(0, 3)));
});
n("قلم التظليل", async () => { await open(); await tool("pen", "hl"); await drag(0, [[200, 300], [400, 300], [600, 302]]); const s = (await items())[0]; assert(s.pen === "hl" && s.o < 1, "hl " + JSON.stringify(s)); });
n("تغيير لون ومقاس القلم", async () => {
  await open(); await B(() => { I.setTool("pen", "pen"); I.setPenOpt("pen", "c", "#2f9e44"); I.setPenOpt("pen", "size", 8); });
  await drag(0, [[100, 200], [200, 220], [300, 240]]); const s = (await items())[0]; assert(s.c === "#2f9e44" && s.size === 8, JSON.stringify(s));
});
n("Shift = خط مستقيم", async () => { await open(); await tool("pen", "pen"); await drag(0, [[100, 200], [150, 230], [300, 205]], { shift: true }); const s = (await items())[0]; assert(s.pts.length === 2, "straight: " + s.pts.length); });
n("الممحاة تمسح الخط كله", async () => { await open(); await writeSentence(); await tool("eraser", "stroke"); await drag(0, [[700, 280], [700, 320]]); assert((await items()).length === 3, "erased one"); });
n("الممحاة الجزئية تقطع الخط", async () => {
  await open(); await tool("pen", "pen"); await drag(0, [[100, 400], [300, 400], [500, 400], [700, 400]]);
  await tool("eraser", "partial"); await drag(0, [[400, 380], [400, 420]]);
  const it = await items(); assert(it.length === 2 && it.every(x => x.t === "stroke"), "split into 2: " + it.length);
});
n("ممحاة الدائرة تمسح ما بداخلها", async () => { await open(); await writeSentence(); await tool("eraser", "area"); await drag(0, [[720, 260], [560, 260], [560, 340], [720, 340], [720, 262]]); assert((await items()).length < 4, "area erase"); });
n("تراجع وإعادة للكتابة", async () => {
  await open(); await writeSentence();
  await B(() => I.doUndo()); assert((await items()).length === 3, "undo");
  await B(() => I.doRedo()); assert((await items()).length === 4, "redo");
});
n("الكتابة بالكيبورد مباشرة (إنجليزي): نص على أول سطر فاضي والأداة لا تتغير", async () => {
  await open(); await page.keyboard.type("hello world"); await endEdit();
  const it = await items(); const t = it.find(x => x.t === "text");
  const tl = await B(() => I.tool);
  assert(t && t.text === "hello world" && t.lh > 40 && t.y >= 80 && tl === "pen", JSON.stringify({ t, tl }));
});
n("الكتابة بالكيبورد بالعربي", async () => { await open(); await typeText("السلام عليكم"); await endEdit(); const t = (await items()).find(x => x.t === "text"); assert(t && t.text === "السلام عليكم", JSON.stringify(t)); });
n("Enter بيكمل في سطر جديد، والكتابة التالية تحت اللي قبلها", async () => {
  await open(); await typeText("سطر أول"); await page.keyboard.press("Enter"); await page.keyboard.insertText("سطر ثانٍ"); await endEdit();
  await typeText("فقرة جديدة"); await endEdit();
  const ts = (await items()).filter(x => x.t === "text");
  assert(ts.length === 2 && ts[0].text.includes("\n") && ts[1].y >= ts[0].y + 2 * ts[0].lh - 1, JSON.stringify(ts.map(t => [t.text, t.y])));
});
n("أداة النص: النقر على سطر يكتب عليه بالظبط (بين الهامشين)", async () => {
  await open(); await tool("text"); const [x, y] = await P(0, 800, 500); await page.mouse.click(x, y); await sleep(60); await page.keyboard.insertText("على السطر"); await endEdit();
  const t = (await items()).find(x => x.t === "text"); const row = 24 * 1000 / 595;
  assert(t && Math.abs(t.y / row - Math.round(t.y / row)) < 0.01 && t.x === 40 && t.x + t.w <= 1000 * 0.915, JSON.stringify(t));
});
n("نقر مزدوج على نص لتعديله", async () => {
  await open(); await typeText("قديم"); await endEdit();
  const t = (await items())[0]; await tool("select"); const [x, y] = await P(0, t.x + t.w - 30, t.y + 15);
  await page.mouse.click(x, y); await page.mouse.click(x, y); await sleep(80);
  await page.evaluate(() => { const d = document.querySelector(".ink-text.editing"); if (d) { d.textContent = "جديد"; } });
  await endEdit(); assert((await items())[0].text === "جديد", "edited: " + (await items())[0].text);
});
n("Escape ينهي الكتابة ونص فاضي يتشال", async () => { await open(); await typeKey("x"); await page.keyboard.press("Backspace"); await page.keyboard.press("Escape"); await sleep(50); assert((await items()).length === 0, "empty text removed"); });
n("Ctrl+Z بعد كتابة نص جديد يشيله كله (مش يسيب أول حرف)", async () => { await open(); await typeText("كلمة"); await endEdit(); await page.keyboard.press("Control+z"); await sleep(40); assert((await items()).length === 0, "text undone: " + JSON.stringify((await items()).map(i => i.text))); await page.keyboard.press("Control+y"); await sleep(40); assert((await items())[0]?.text === "كلمة", "redo text"); });
n("تحديد جملة بخط اليد بدائرة (لاسو)", async () => { await open(); await writeSentence(); await lasso(0, [770, 250, 220, 350]); const n2 = await B(() => I.sel ? I.sel.ids.size : 0); assert(n2 === 4, "selected " + n2); });
n("سحب الجملة المحددة لمكان آخر في نفس الصفحة", async () => {
  await open(); await writeSentence(); await lasso(0, [770, 250, 220, 350]);
  const y0 = (await items())[0].pts[0][1]; await drag(0, [[600, 300], [600, 500], [600, 700]]);
  const y1 = (await items())[0].pts[0][1]; assert(Math.abs(y1 - y0 - 400) < 3, `moved ${y1 - y0}`);
});
n("سحب الجملة وإفلاتها فوق الصفحة التالية = تنتقل إليها", async () => {
  await open(twoPages()); await writeSentence(); await lasso(0, [770, 250, 220, 350]);
  await B(() => { B.k = 0.45; B.layout(); B.scroller.scrollTop = 0; }); await sleep(80);
  const ra = await B(() => { const r = B.pagesEl.children[0].querySelector(".ink-layer").getBoundingClientRect(); return { x: r.left, y: r.top, w: r.width }; });
  const rb = await B(() => { const r = B.pagesEl.children[1].querySelector(".ink-layer").getBoundingClientRect(); return { x: r.left, y: r.top, w: r.width }; });
  const k = ra.w / 1000; await page.mouse.move(ra.x + 600 * k, ra.y + 300 * k); await page.mouse.down();
  const tx = rb.x + 600 * k, ty = Math.min(890, rb.y + 60 * k);
  await page.mouse.move(tx, ty, { steps: 8 }); await page.mouse.up(); await sleep(80);
  const a = await items(0), b = await items(1);
  assert(a.length === 0 && b.length === 4, `moved across pages: ${a.length}/${b.length}`);
});
n("«انقل إلى…» من شريط التحديد ← صفحة 2", async () => {
  await open(twoPages()); await writeSentence(); await lasso(0, [770, 250, 220, 350]);
  await page.click("#inksel button[title^='انقل إلى']"); await sleep(50);
  await page.click(".pe-menu button:has-text('صفحة 2')"); await sleep(80);
  assert((await items(0)).length === 0 && (await items(1)).length === 4, "move menu");
});
n("«انقل إلى…» صفحة جديدة", async () => {
  await open(); await writeSentence(); await lasso(0, [770, 250, 220, 350]);
  await page.click("#inksel button[title^='انقل إلى']"); await page.click(".pe-menu button:has-text('صفحة جديدة')"); await sleep(100);
  const t = await B(() => B.total); assert(t === 2 && (await items(1)).length === 4 && (await items(0)).length === 0, "new page move");
});
n("«انقل إلى…» مقطع آخر", async () => {
  await open(twoSecs()); await writeSentence(); await lasso(0, [770, 250, 220, 350]);
  await page.click("#inksel button[title^='انقل إلى']"); await page.click(".pe-menu button:has-text('علوم')"); await sleep(150);
  const r = await B(() => [B.section().name, I.doc.items("q1").length, I.doc.items("p1").length]);
  assert(r.join() === "علوم,4,0", r.join());
});
n("تراجع عن نقل لصفحة أخرى يرجّع الصفحتين في خطوة واحدة", async () => {
  await open(twoPages()); await writeSentence(); await lasso(0, [770, 250, 220, 350]);
  await page.click("#inksel button[title^='انقل إلى']"); await page.click(".pe-menu button:has-text('صفحة 2')"); await sleep(60);
  await B(() => I.doUndo()); assert((await items(0)).length === 4 && (await items(1)).length === 0, "undo restores both");
  await B(() => I.doRedo()); assert((await items(0)).length === 0 && (await items(1)).length === 4, "redo");
});
n("نسخ ولصق بالكيبورد (Ctrl+C / Ctrl+V)", async () => {
  await open(); await writeSentence(); await lasso(0, [770, 250, 220, 350]);
  await page.keyboard.press("Control+c"); await sleep(50);
  const mine = await B(() => I._clipId); assert(mine, "copy event set clip id");
  const pv = await paste({ text: "​", mine }); await sleep(50);
  assert(pv && (await items()).length === 8, "pasted copy: " + (await items()).length);
});
n("قص ولصق في صفحة أخرى", async () => {
  await open(twoPages()); await writeSentence(); await lasso(0, [770, 250, 220, 350]);
  await page.keyboard.press("Control+x"); await sleep(50); assert((await items(0)).length === 0, "cut");
  const mine = await B(() => I._clipId); await rect(1); await sleep(100);
  await B(() => { B.goTo(2, true); }); await sleep(100); await paste({ text: "​", mine }); await sleep(50);
  assert((await items(1)).length === 4, "pasted on page 2: " + (await items(1)).length);
});
n("تكرار Ctrl+D", async () => { await open(); await writeSentence(); await lasso(0, [770, 250, 220, 350]); await page.keyboard.press("Control+d"); assert((await items()).length === 8, "dup"); });
n("مسح المحدد بـ Delete", async () => { await open(); await writeSentence(); await lasso(0, [770, 250, 220, 350]); await page.keyboard.press("Delete"); assert((await items()).length === 0, "deleted"); });
n("لصق نص منسوخ من برنامج آخر = مربع نص على أول سطر فاضي", async () => { await open(); await paste({ text: "نص من الوورد\nسطر 2" }); const t = (await items())[0]; assert(t && t.t === "text" && t.text === "نص من الوورد\nسطر 2" && t.lh > 0, JSON.stringify(t)); });
n("إدراج صورة من زر «صورة» في شريط الدفتر", async () => {
  await open(); const f = await pngFile("a.png", 400, 300);
  const [fc] = await Promise.all([page.waitForEvent("filechooser"), page.click(".bd-tools button:has-text('صورة')")]);
  await fc.setFiles(f); await sleep(300);
  const it = await items(); assert(it.length === 1 && it[0].t === "image" && it[0].w > 0, JSON.stringify(it));
});
n("إدراج عدة صور مرة واحدة", async () => {
  await open(); const f1 = await pngFile("b.png", 300, 300), f2 = await pngFile("c.png", 200, 400);
  const [fc] = await Promise.all([page.waitForEvent("filechooser"), page.click(".bd-tools button:has-text('صورة')")]);
  await fc.setFiles([f1, f2]); await sleep(400);
  const it = await items(); assert(it.length === 2 && it[0].x !== it[1].x, "two images offset");
});
n("سحب صورة من ويندوز وإفلاتها على الصفحة", async () => {
  await open(); await drop(0, [300, 500], [{ name: "d.png", type: "image/png", b64: await b64png(200, 100) }]); await sleep(300);
  const it = await items(); assert(it.length === 1 && it[0].t === "image" && Math.abs(it[0].x + it[0].w / 2 - 300) < 2, JSON.stringify(it[0]));
});
n("لصق صورة (Ctrl+V) من الحافظة", async () => { await open(); await paste({ png: await b64png(120, 80) }); await sleep(300); const it = await items(); assert(it.length === 1 && it[0].t === "image", "pasted image"); });
n("الكتابة بالقلم فوق صورة (الشرح عليها)", async () => {
  await open(); await paste({ png: await b64png(400, 300) }); await sleep(300);
  const img = (await items())[0]; await tool("pen", "pen"); await drag(0, [[img.x + 50, img.y + 50], [img.x + 150, img.y + 80], [img.x + 250, img.y + 60]]);
  const it = await items(); assert(it.length === 2 && it[0].t === "image" && it[1].t === "stroke" && it[0].x === img.x, "stroke on top of image");
});
n("الممحاة فوق الصورة تمسح الكتابة وتسيب الصورة", async () => {
  await open(); await paste({ png: await b64png(400, 300) }); await sleep(300);
  const img = (await items())[0]; await tool("pen", "pen"); await drag(0, [[img.x + 50, img.y + 50], [img.x + 250, img.y + 60]]);
  await tool("eraser", "stroke"); await drag(0, [[img.x + 20, img.y + 55], [img.x + 300, img.y + 55], [img.x + 200, img.y + 150]]);
  const it = await items(); assert(it.length === 1 && it[0].t === "image", "image kept: " + it.map(x => x.t));
});
n("دائرة حول كتابة على صورة: تُحدد الكتابة بس", async () => {
  await open(); await paste({ png: await b64png(600, 450) }); await sleep(300);
  const img = (await items())[0]; await tool("pen", "pen"); await drag(0, [[img.x + 100, img.y + 100], [img.x + 200, img.y + 120], [img.x + 300, img.y + 100]]);
  await lasso(0, [img.x + 80, img.y + 70, img.x + 330, img.y + 150]);
  const ids = await B(() => I.selItems().map(i => i.t)); assert(ids.join() === "stroke", "only stroke: " + ids);
});
n("تحديد الصورة وتكبيرها من المقبض", async () => {
  await open(); await paste({ png: await b64png(400, 300) }); await sleep(300);
  const img = (await items())[0]; await tool("select"); const [x, y] = await P(0, img.x + 10, img.y + 10); await page.mouse.click(x, y);
  await drag(0, [[img.x + img.w, img.y + img.h], [img.x + img.w + 50, img.y + img.h + 40], [img.x + img.w + 100, img.y + img.h + 75]], { noScroll: true });
  const b = (await items())[0]; assert(b.w > img.w + 50, `resized ${img.w}→${b.w}`);
});
n("تدوير صورة من مقبض التدوير", async () => {
  await open(); await paste({ png: await b64png(400, 300) }); await sleep(300);
  const img = (await items())[0]; await tool("select"); const [x, y] = await P(0, img.x + 10, img.y + 10); await page.mouse.click(x, y); await sleep(40);
  const h = await page.evaluate(() => { const r = document.querySelector(".ink-selbox .h.rot").getBoundingClientRect(); return [r.left + r.width / 2, r.top + r.height / 2]; });
  await page.mouse.move(...h); await page.mouse.down(); await page.mouse.move(h[0] + 150, h[1] + 80, { steps: 5 }); await page.mouse.up(); await sleep(50);
  assert(Math.abs((await items())[0].rot || 0) > 5, "rotated");
});
n("حوّل الكتابة المحددة إلى نص (ذكاء اصطناعي) واستبدلها", async () => {
  await open(); await writeSentence(); await lasso(0, [770, 250, 220, 350]);
  await page.click("#inksel button[title^='حوّل الكتابة']"); await page.waitForSelector(".ink-ai-dlg textarea");
  const png = await page.evaluate(() => window.__posted.find(m => m.t === "aiink").data.length);
  await page.click(".ink-ai-dlg button.primary"); await sleep(60);
  const it = await items(); assert(png > 500 && it.length === 1 && it[0].t === "text" && it[0].text === "النص المكتوب" && it[0].lh > 0, JSON.stringify(it));
});
n("حوّل إلى نص: «ضع النص تحتها» يسيب الكتابة", async () => {
  await open(); await writeSentence(); await lasso(0, [770, 250, 220, 350]);
  await page.click("#inksel button[title^='حوّل الكتابة']"); await page.waitForSelector(".ink-ai-dlg");
  await page.click(".ink-ai-dlg button:has-text('ضع النص تحتها')"); await sleep(50);
  const it = await items(); const t = it.find(x => x.t === "text"), s = it.filter(x => x.t === "stroke");
  assert(s.length === 4 && t && t.y > 300, "kept strokes, text below");
});
n("حوّل الصفحة كلها من زر «إلى نص» من غير تحديد", async () => {
  await open(); await writeSentence(); await writeSentence(0, 450);
  await page.click(".bd-tools button:has-text('إلى نص')"); await page.waitForSelector(".ink-ai-dlg");
  await page.click(".ink-ai-dlg button.primary"); await sleep(50);
  const it = await items(); assert(it.length === 1 && it[0].t === "text", "whole page converted");
});
n("مقطع جديد وصفحة جديدة وتسمية المقطع", async () => {
  await open(); page.answers.push("فيزياء"); await B(() => B.addSection()); await B(() => B.addPage()); page.answers.push("فيزياء حديثة");
  await B(() => B.renameSection(B.meta.sec));
  const r = await B(() => [B.meta.sections.length, B.section().name, B.total]); assert(r.join() === "2,فيزياء حديثة,2", r.join());
});
n("عنوان الصفحة", async () => { await open(); page.answers.push("الدرس الأول"); await B(() => B.rename()); const r = await B(() => [B.curPage().name, B.pagesEl.children[0].dataset.title]); assert(r.join() === "الدرس الأول,الدرس الأول", r.join()); });
n("ترتيب الصفحات لأعلى/لأسفل", async () => { await open(twoPages()); await B(() => { B.goTo(2, true); B.cmd("up"); }); const r = await B(() => B.vis().map(p => p.name).join()); assert(r === "ب,أ", r); });
n("كرّر الصفحة بما عليها", async () => { await open(); await writeSentence(); await B(() => B.cmd("dup")); await sleep(50); assert((await items(1)).length === 4, "dup page ink"); });
n("تصدير الصفحة PDF", async () => {
  await open(); await writeSentence(); await typeText("نص"); await endEdit(); saved.length = 0;
  await B(() => B.exportPdf("cur")); await page.waitForFunction(() => window.__posted.some(m => m.t === "cmd" && m.name === "board-exported"), null, { timeout: 30000 });
  assert(saved.length === 1 && saved[0].size > 1000, "pdf saved " + JSON.stringify(saved));
});
n("الكتابة لحد ما الصفحة تتملى تكمل في صفحة جديدة", async () => {
  await open();
  for (let i = 0; i < 22; i++) { await typeText("سطر " + i); await endEdit(); }
  const r = await B(() => [B.total, I.doc.items(B.vis()[0].id).length, I.doc.items(B.vis()[1]?.id || "x").length]);
  assert(r[0] === 2 && r[1] + r[2] === 22 && r[2] > 0, r.join());
  const H = 842 / 595 * 1000; const ys = (await items(0)).map(t => t.y + t.h); assert(Math.max(...ys) <= H, "no overflow");
});
n("بعد التكبير والتصغير الرسم في مكانه الصحيح", async () => {
  await open(); await B(() => B.zoom(1)); await B(() => B.zoom(1)); await tool("pen", "pen"); await drag(0, [[500, 300], [520, 310], [540, 320]]);
  const s = (await items())[0]; assert(Math.abs(s.pts[0][0] - 500) < 2 && Math.abs(s.pts[0][1] - 300) < 2, JSON.stringify(s.pts[0]));
});
n("أوامر الدفتر من قائمة «مسار» (nbCmd)", async () => {
  await open();
  const r = await page.evaluate(() => [masar.nbCmd("select"), masar.inkTest().Ink.tool, masar.nbCmd("pen"), masar.inkTest().Ink.tool, masar.nbCmd("page"), masar.boardTest().total, JSON.parse(masar.nbState()).nb]);
  assert(r.join() === "ok,select,ok,pen,ok,2,true", r.join());
});
n("أمر «اكتب بلوحة المفاتيح» من القائمة يفتح مربع نص جاهز", async () => {
  await open(); await page.evaluate(() => masar.nbCmd("text")); await sleep(50);
  const ed = await page.evaluate(() => !!document.querySelector(".ink-text.editing")); await page.keyboard.insertText("من القائمة"); await endEdit();
  assert(ed && (await items())[0].text === "من القائمة", "menu text");
});

// ======== 50 خطأ متعمد ========
m("كتابة حروف الاختصارات (p e v s l t h) ما بتغيرش الأداة — بتتكتب", async () => {
  await open(); await page.keyboard.type("pevslth"); await endEdit();
  const r = await B(() => I.tool); const t = (await items())[0]; assert(r === "pen" && t.text === "pevslth", r + " " + t?.text);
});
m("كتابة أرقام ما بتغيرش اللون", async () => { await open(); const c0 = await B(() => I.currentColor()); await page.keyboard.type("123"); await endEdit(); assert((await B(() => I.currentColor())) === c0 && (await items())[0].text === "123", "digits typed"); });
m("Ctrl+V والحافظة فاضية ومفيش حاجة منسوخة", async () => { await open(); await B(() => { I.clip = null; }); await paste({}); assert((await items()).length === 0, "nothing"); });
m("Ctrl+V ما بيتبعتش للبرنامج (كان بيبوّظ اللصق)", async () => {
  await open(); const pv = await page.evaluate(() => { const e = new KeyboardEvent("keydown", { key: "v", code: "KeyV", ctrlKey: true, bubbles: true, cancelable: true }); window.__posted = []; document.body.dispatchEvent(e); return [e.defaultPrevented, window.__posted.filter(m => m.t === "key").length]; });
  assert(pv.join() === "false,0", "not forwarded: " + pv);
});
m("إفلات ملف نصي بدل صورة", async () => { await open(); await drop(0, [300, 300], [{ name: "x.txt", type: "text/plain", text: "hi" }]); await sleep(100); assert((await items()).length === 0 && /صور/.test(await toast()), "rejected: " + await toast()); });
m("إفلات صورة تالفة", async () => { await open(); await drop(0, [300, 300], [{ name: "bad.png", type: "image/png", text: "not a png" }]); await sleep(300); assert((await items()).length === 0 && /تعذّر/.test(await toast()), "bad image msg: " + await toast()); });
m("صورة ضخمة 4000×3000 تتصغر", async () => { await open(); await paste({ png: await b64png(4000, 3000) }); await sleep(800); const it = (await items())[0]; const px = await B(id => new Promise(r => { const i = new Image(); i.onload = () => r(Math.max(i.width, i.height)); i.src = I.doc.items(B.vis()[0].id)[0].img; }), 0); assert(it && px <= 1600, "scaled " + px); });
m("صورة طويلة جدًا تدخل في الصفحة", async () => { await open(); await paste({ png: await b64png(100, 3000) }); await sleep(400); const it = (await items())[0]; assert(it.y >= 0 && it.y + it.h <= 1415, JSON.stringify([it.y, it.h])); });
m("حذف الصفحة الوحيدة في المقطع", async () => { await open(); await B(() => B.removePage()); assert((await B(() => B.total)) === 1 && page.dialogs.at(-1).includes("صفحة واحدة"), page.dialogs.at(-1)); });
m("حذف صفحة عليها كتابة ثم Ctrl+Z يرجّعها بكتابتها", async () => {
  await open(twoPages()); await writeSentence(); await B(() => B.goTo(1, true));
  await B(() => B.removePage()); assert((await B(() => B.total)) === 1, "deleted");
  await page.keyboard.press("Control+z"); await sleep(80);
  const r = await B(() => [B.total, B.vis()[0].id, I.doc.items("p1").length]); assert(r.join() === "2,p1,4", r.join());
});
m("حذف مقطع ثم Ctrl+Z يرجّعه بصفحاته", async () => {
  await open(twoSecs()); await writeSentence(); await B(() => B.removeSection("s1"));
  assert((await B(() => B.meta.sections.length)) === 1, "section deleted");
  await B(() => I.doUndo()); const r = await B(() => [B.meta.sections.map(s => s.name).join("|"), B.meta.pages.length, I.doc.items("p1").length]);
  assert(r.join() === "رياضيات|علوم,3,4", r.join());
});
m("حذف آخر مقطع", async () => { await open(); await B(() => B.removeSection("s1")); assert((await B(() => B.meta.sections.length)) === 1 && page.dialogs.at(-1).includes("مقطع واحد"), "kept"); });
m("نقل آخر صفحة في المقطع لمقطع تاني", async () => { await open(twoSecs()); await B(() => B.movePageToSection("q1", "s1")); assert((await B(() => B.meta.pages.find(p => p.id === "q1").sec)) === "s2", "kept in s2"); });
m("تسمية مقطع باسم فاضي", async () => { await open(); page.answers.push("   "); await B(() => B.renameSection("s1")); assert((await B(() => B.section().name)) === "المقطع الأول", "unchanged"); });
m("إلغاء «مقطع جديد»", async () => { await open(); page.answers.push(false); await B(() => B.addSection()); assert((await B(() => B.meta.sections.length)) === 1, "cancelled"); });
m("«حوّل إلى نص» من غير كتابة", async () => { await open(); await page.click(".bd-tools button:has-text('إلى نص')"); await sleep(50); assert((await posted("aiink")).length === 0 && /لا توجد كتابة/.test(await toast()), await toast()); });
m("«حوّل إلى نص» مرتين ورا بعض", async () => {
  await open(); await writeSentence(); await page.evaluate(() => window.__ai.delay = 400);
  await page.click(".bd-tools button:has-text('إلى نص')"); await sleep(30); await page.click(".bd-tools button:has-text('إلى نص')"); await sleep(30);
  assert((await posted("aiink")).length === 1, "one request"); await page.waitForSelector(".ink-ai-dlg");
});
m("الذكاء الاصطناعي يرجع خطأ: الكتابة تفضل ورسالة واضحة", async () => {
  await open(); await writeSentence(); await page.evaluate(() => window.__ai = { mode: "err", error: "المفتاح غير صحيح", delay: 20 });
  await page.click(".bd-tools button:has-text('إلى نص')"); await sleep(150);
  assert((await items()).length === 4 && /المفتاح غير صحيح/.test(await toast()) && !(await page.$(".ink-ai-dlg")), await toast());
});
m("الذكاء الاصطناعي يرجع فاضي", async () => { await open(); await writeSentence(); await page.evaluate(() => window.__ai = { mode: "ok", text: "  ", delay: 20 }); await page.click(".bd-tools button:has-text('إلى نص')"); await sleep(150); assert(/لم يتعرّف/.test(await toast()) && (await items()).length === 4, await toast()); });
m("مسح الكتابة أثناء انتظار التحويل: النافذة تعرض النسخ بس", async () => {
  await open(); await writeSentence(); await page.evaluate(() => window.__ai.delay = 300);
  await page.click(".bd-tools button:has-text('إلى نص')"); await sleep(30); await B(() => I.clearPage(B.vis()[0].id, "all"));
  await page.waitForSelector(".ink-ai-dlg"); const btns = await page.$$eval(".ink-ai-dlg button", b => b.map(x => x.textContent));
  assert(!btns.some(t => t.includes("استبدل")) && btns.some(t => t.includes("انسخ")), btns.join("|"));
});
m("الممحاة بسرعة على كل حاجة: الصورة سليمة", async () => {
  await open(); await paste({ png: await b64png(500, 400) }); await sleep(300); await writeSentence(0, 400); await typeText("نص"); await endEdit();
  await tool("eraser", "stroke"); const pts = []; for (let y = 50; y < 1300; y += 30) pts.push([y % 60 ? 100 : 900, y]); await drag(0, pts);
  const it = await items(); assert(it.some(x => x.t === "image"), "image survived: " + it.map(x => x.t));
});
m("نقر بأداة التحديد على مكان فاضي يلغي التحديد", async () => { await open(); await writeSentence(); await lasso(0, [770, 250, 220, 350]); const [x, y] = await P(0, 200, 900); await page.mouse.click(x, y); assert(!(await B(() => I.sel)), "deselected"); });
m("سحب التحديد برّه الصفحة خالص: يرجع جوّه بدل ما يختفي", async () => {
  await open(); await writeSentence(); await lasso(0, [770, 250, 220, 350]);
  const [x, y] = await P(0, 600, 300); await page.mouse.move(x, y); await page.mouse.down(); await page.mouse.move(5, y, { steps: 6 }); await page.mouse.up(); await sleep(50);
  const xs = (await items()).flatMap(s => s.pts.map(p => p[0])); assert(Math.min(...xs) >= -1, "inside page: " + Math.min(...xs));
});
m("إعادة (Ctrl+Y) بعد عمل جديد ما بترجعش القديم", async () => { await open(); await writeSentence(); await B(() => I.doUndo()); await tool("pen", "pen"); await drag(0, [[100, 900], [200, 910]]); const ok = await B(() => I.doRedo()); assert(!ok && (await items()).length === 4, "redo cleared"); });
m("Esc كذا مرة يقفل الأقلام، والكتابة بالكيبورد ترجّعها", async () => {
  await open(); for (let i = 0; i < 4; i++) await page.keyboard.press("Escape");
  assert(!(await B(() => I.on)), "ink closed"); await typeText("رجعت"); await endEdit();
  const t = (await items())[0]; assert((await B(() => I.on)) && t && t.text.length > 0, "typing reopened ink: " + t?.text);
});
m("الكتابة وخانة إدخال مفتوحة في قائمة الأدوات ما بتعملش نص", async () => {
  await open(); await B(() => { U._stab = "stamp"; U.openPop("sticker", U.stickerPop); }); await page.click(".ink-pop input[type=text]"); await page.keyboard.type("ختم");
  assert((await items()).length === 0, "no text item while typing in popup"); await B(() => U.closePop());
});
m("Ctrl+حرف ما بيعملش نص", async () => { await open(); await page.keyboard.press("Control+b"); await page.keyboard.press("Control+k"); assert((await items()).length === 0, "no text"); });
m("الأسهم تحرّك الجملة المحددة بدل ما تكتب أو تقلب الصفحة", async () => { await open(); await writeSentence(); await lasso(0, [770, 250, 220, 350]); const x0 = (await items())[0].pts[0][0]; await page.keyboard.press("ArrowLeft"); await page.keyboard.press("Shift+ArrowLeft"); const x1 = (await items())[0].pts[0][0]; assert(Math.abs(x0 - x1 - 23) < 0.5 && (await items()).length === 4, `nudged ${x0 - x1}`); });
m("المسافة لوحدها ما بتعملش نص (تحريك)", async () => { await open(); await page.keyboard.press(" "); assert((await items()).length === 0, "space"); });
m("لصق نص ضخم (50 ألف حرف) يتقص", async () => { await open(); await paste({ text: "ا".repeat(50000) }); const t = (await items())[0]; assert(t.text.length === 20000, "len " + t.text.length); });
m("لصق نص فيه HTML وسكربت يتعرض كنص", async () => {
  await open(); await paste({ text: "<img src=x onerror=window.__xss=1><b>x</b>" }); await sleep(100);
  assert(!(await page.evaluate(() => window.__xss)) && (await page.evaluate(() => document.querySelector(".ink-text").textContent)).includes("<img"), "escaped");
});
m("ملف شرح فيه صورة برابط خارجي/سكربت ما يتعرضش", async () => {
  await open(notebook(), { pages: { p1: [{ id: "a", t: "image", img: "javascript:alert(1)", x: 10, y: 10, w: 100, h: 100 }, { id: "b", t: "image", img: "https://evil/x.png", x: 10, y: 200, w: 100, h: 100 }] } });
  const hrefs = await page.evaluate(() => [...document.querySelectorAll(".bd-page image")].map(i => i.getAttribute("href"))); assert(hrefs.length === 0, "no unsafe images: " + hrefs);
});
m("ملف دفتر تالف (من غير صفحات) يفتح بصفحة", async () => { await open({ v: 1, kind: "notebook", title: "x", pages: [] }); const r = await B(() => [B.total, B.meta.sections.length]); assert(r.join() === "1,1", r.join()); });
m("صفحة مقطعها مش موجود تترجع لأول مقطع", async () => { await open(notebook({ pages: [{ id: "p1", w: 595, h: 842, bg: "white", pat: "lines", sec: "ghost" }] })); assert((await B(() => B.meta.pages[0].sec)) === "s1", "reassigned"); });
m("مقطع من غير صفحات تتعمله صفحة", async () => { await open(notebook({ sections: [{ id: "s1", name: "أ" }, { id: "s2", name: "ب" }] })); assert((await B(() => B.meta.pages.filter(p => p.sec === "s2").length)) === 1, "page added"); });
m("تكبير مبالغ فيه يتوقف عند حد", async () => { await open(); await B(() => { for (let i = 0; i < 40; i++) B.zoom(1); }); assert((await B(() => B.k)) <= 5, "clamped"); await B(() => B.zoom(0)); });
m("تغيير المقطع والقلم نازل على الصفحة", async () => {
  await open(twoSecs()); const [x, y] = await P(0, 300, 300); await page.mouse.move(x, y); await page.mouse.down(); await page.mouse.move(x + 40, y + 10);
  await B(() => B.selectSection("s2")); await page.mouse.move(x + 80, y + 20); await page.mouse.up(); await sleep(50);
  assert(errors.length === 0, errors.join());
});
m("نقر مزدوج على نص والممحاة شغالة ما بيفتحش التعديل", async () => {
  await open(); await typeText("نص"); await endEdit(); const t = (await items())[0]; await tool("eraser", "partial");
  const [x, y] = await P(0, t.x + t.w - 20, t.y + 15); await page.mouse.dblclick(x, y); assert(!(await page.$(".ink-text.editing")), "no edit");
});
m("سحب مقبض التكبير لعكس الاتجاه (حجم سالب)", async () => {
  await open(); await paste({ png: await b64png(300, 300) }); await sleep(300); const img = (await items())[0]; await tool("select"); const [x, y] = await P(0, img.x + 10, img.y + 10); await page.mouse.click(x, y);
  await drag(0, [[img.x + img.w, img.y + img.h], [img.x - 200, img.y - 200]], { noScroll: true });
  const b = (await items())[0]; assert(b.w > 0 && b.h > 0, JSON.stringify([b.w, b.h]));
});
m("«انقل إلى…» من غير تحديد", async () => { await open(); await B(() => B.moveSelMenu(document.body)); assert(!(await page.$(".pe-menu")), "no menu"); });
m("أمر دفتر غير معروف", async () => { await open(); assert((await page.evaluate(() => masar.nbCmd("xyz"))) === "unknown", "unknown"); });
m("أمر دفتر والدفتر مقفول", async () => { await open(); await page.evaluate(() => masar.close()); await sleep(100); assert((await page.evaluate(() => masar.nbCmd("page"))) === "closed", "closed"); });
m("الكتابة على آخر صفحة ممتلئة في المقطع تعمل صفحة جديدة في نفس المقطع", async () => {
  await open(twoSecs()); await B(() => { const H = 842 / 595 * 1000; I.edit("p2", () => [{ id: "f", t: "shape", k: "rect", x1: 10, y1: 10, x2: 900, y2: H - 10, c: "#000", sw: 2 }]); B.goTo(2, true); });
  await typeText("بعد الامتلاء"); await endEdit();
  const r = await B(() => [B.total, B.section().name, I.doc.items(B.vis()[2].id).map(i => i.text).join()]); assert(r.join() === "3,رياضيات,بعد الامتلاء", r.join());
});
m("نسخ ثم حذف الصفحة الأصلية ثم لصق", async () => {
  await open(twoPages()); await writeSentence(); await lasso(0, [770, 250, 220, 350]); await page.keyboard.press("Control+c"); await sleep(30); const mine = await B(() => I._clipId);
  await B(() => { B.goTo(1, true); B.removePage(); }); await sleep(80); await paste({ text: "​", mine }); await sleep(50);
  assert((await items(0)).length === 4, "pasted after source page deleted");
});
m("قص ثم تراجع", async () => { await open(); await writeSentence(); await lasso(0, [770, 250, 220, 350]); await page.keyboard.press("Control+x"); await sleep(30); await page.keyboard.press("Control+z"); await sleep(30); assert((await items()).length === 4, "restored"); });
m("دائرة صغيرة جدًا (نقرة) بأداة التحديد", async () => { await open(); await writeSentence(); await tool("select"); const [x, y] = await P(0, 100, 1000); await page.mouse.click(x, y); assert(!(await B(() => I.sel)) && errors.length === 0, "no sel"); });
m("إلغاء نافذة حفظ PDF", async () => { await open(); await page.evaluate(() => window.__pickCancel = true); saved.length = 0; const r = await B(() => B.exportPdf("cur")); assert(r === null && saved.length === 0, "cancelled"); });
m("إدراج صورة والأقلام مقفولة يفتحها", async () => {
  await open(); await B(() => U.setOn(false)); const f = await pngFile("e.png", 100, 100);
  const [fc] = await Promise.all([page.waitForEvent("filechooser"), page.click(".bd-tools button:has-text('صورة')")]); await fc.setFiles(f); await sleep(300);
  assert((await B(() => I.on)) && (await items()).length === 1, "ink on + image");
});
m("تراجع وإعادة سريع عبر حذف صفحة ونقل وكتابة", async () => {
  await open(twoPages()); await writeSentence(); await lasso(0, [770, 250, 220, 350]);
  await page.click("#inksel button[title^='انقل إلى']"); await page.click(".pe-menu button:has-text('صفحة 2')"); await sleep(50);
  await B(() => { B.goTo(1, true); B.removePage(); });
  // 6 خطوات: 4 كلمات + نقل + حذف صفحة. تراجع 2 = الصفحة رجعت والنقل اتلغى؛ إعادة 2 = تاني؛ تراجع 6 = ولا حاجة
  const st = () => B(() => [B.total, I.doc.items("p1").length, I.doc.items("p2").length].join());
  for (let i = 0; i < 2; i++) await B(() => I.doUndo()); assert(await st() === "2,4,0", "undo 2: " + await st());
  for (let i = 0; i < 2; i++) await B(() => I.doRedo()); assert(await st() === "1,0,4", "redo 2: " + await st());
  for (let i = 0; i < 6; i++) await B(() => I.doUndo()); assert(await st() === "2,0,0", "undo all: " + await st());
});
m("قفل الدفتر والتحويل لسه شغال: مفيش أخطاء", async () => {
  await open(); await writeSentence(); await page.evaluate(() => window.__ai.delay = 300);
  await page.click(".bd-tools button:has-text('إلى نص')"); await sleep(30); await page.evaluate(() => masar.close()); await sleep(500);
  assert(errors.length === 0, errors.join());
});

// ---------------------------------------------------------------- التشغيل
const all = [...N.map((s, i) => ({ ...s, id: "ع" + (i + 1), kind: "عادي" })), ...M.map((s, i) => ({ ...s, id: "خ" + (i + 1), kind: "خطأ متعمد" }))];
for (const s of all) {
  if (filter && !s.id.includes(filter) && !s.name.includes(filter)) continue;
  errors.length = 0; page.dialogs.length = 0; page.answers.length = 0;
  let ok = true, msg = "";
  try { await s.run(); if (errors.length) { ok = false; msg = "page errors: " + errors.join(" | "); } }
  catch (e) { ok = false; msg = (e && e.message || String(e)).split("\n")[0]; }
  results.push({ id: s.id, kind: s.kind, name: s.name, ok, msg });
  console.log(`${ok ? "✓" : "✗"} ${s.id} ${s.name}${ok ? "" : "  — " + msg}`);
}
const fail = results.filter(r => !r.ok);
console.log(`\n${results.length - fail.length}/${results.length} passed (${N.length} عادي + ${M.length} خطأ متعمد)`);
fs.writeFileSync(path.join(path.dirname(new URL(import.meta.url).pathname), "last-run.json"), JSON.stringify(results, null, 1));
await browser.close(); srv.close();
process.exit(fail.length ? 1 : 0);
