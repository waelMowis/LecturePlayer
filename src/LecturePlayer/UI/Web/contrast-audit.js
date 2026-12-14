// فحص تباين الألوان في صفحة WebView2 (TH-09 في البرنامج، وtests/themes/contrast.mjs في Chrome).
// بيمر على كل نص ظاهر (وكمان النص المكتوب في خانات الإدخال وتلميحها) ويحسب تباينه مع الخلفية الفعلية تحته.
// الحد: 4.5 للنص العادي، 3 للنص الكبير (24px أو 18.66px عريض) وتلميح الخانة الفاضية. العناصر المعطّلة مستثناة (WCAG).
// بيرجع قائمة بالأخطاء: [{sel, text, fg, bg, ratio, min}] — فاضية = تمام.
(function () {
  function parse(c) {
    const m = /rgba?\(([^)]+)\)/.exec(c || "");
    if (!m) return null;
    const p = m[1].split(/[ ,/]+/).filter(Boolean).map(Number);
    return { r: p[0], g: p[1], b: p[2], a: p.length > 3 ? p[3] : 1 };
  }
  function over(top, under) {
    const a = top.a + under.a * (1 - top.a);
    if (a <= 0) return { r: 0, g: 0, b: 0, a: 0 };
    const k = x => (top[x] * top.a + under[x] * under.a * (1 - top.a)) / a;
    return { r: k("r"), g: k("g"), b: k("b"), a };
  }
  function lum(c) {
    const ch = v => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); };
    return 0.2126 * ch(c.r) + 0.7152 * ch(c.g) + 0.0722 * ch(c.b);
  }
  function ratio(a, b) { const x = lum(a), y = lum(b); return (Math.max(x, y) + 0.05) / (Math.min(x, y) + 0.05); }
  const hex = c => "#" + [c.r, c.g, c.b].map(v => Math.round(v).toString(16).padStart(2, "0")).join("");

  // الخلفية الفعلية تحت العنصر: نطلع للأب لحد ما نلاقي خلفية مصمتة. صورة/تدرّج في الطريق = ما نقدرش نحكم (نتخطاه).
  function background(el) {
    let acc;
    const layers = [];
    for (let e = el; e && e.nodeType === 1; e = e.parentElement) {
      const s = getComputedStyle(e);
      if (s.backgroundImage && s.backgroundImage !== "none") return null;
      const c = parse(s.backgroundColor);
      if (c && c.a > 0) { layers.push(c); if (c.a >= 0.999) break; }
      if (e.tagName === "IMG" || e.tagName === "VIDEO" || e.tagName === "CANVAS") return null;
    }
    // تحت الكل: خلفية الصفحة (لو مش مصمتة: أبيض في الفاتح وأسود في الغامق زي WebView2)
    const dark = document.documentElement.style.colorScheme === "dark" || getComputedStyle(document.documentElement).colorScheme === "dark";
    acc = dark ? { r: 0, g: 0, b: 0, a: 1 } : { r: 255, g: 255, b: 255, a: 1 };
    for (let i = layers.length - 1; i >= 0; i--) acc = over(layers[i], acc);
    return acc;
  }
  function visible(el) {
    if (el.closest("[hidden],[aria-hidden=true]")) return false;
    const r = el.getBoundingClientRect();
    if (r.width < 1 || r.height < 1) return false;
    for (let e = el; e && e.nodeType === 1; e = e.parentElement) {
      const s = getComputedStyle(e);
      if (s.display === "none" || s.visibility === "hidden" || +s.opacity < 0.05) return false;
    }
    // مقصوص بالكامل خارج الشاشة
    if (r.right < 0 || r.bottom < 0 || r.left > innerWidth || r.top > innerHeight) return false;
    return true;
  }
  function path(el) {
    const parts = [];
    for (let e = el; e && e.nodeType === 1 && parts.length < 4; e = e.parentElement) {
      let s = e.tagName.toLowerCase();
      if (e.id) { parts.unshift(s + "#" + e.id); break; }
      if (e.classList.length) s += "." + [...e.classList].slice(0, 2).join(".");
      parts.unshift(s);
    }
    return parts.join(" > ");
  }
  function check(el, text, fgCss, out, placeholder) {
    if (!text || !text.trim()) return;
    if (el.disabled || el.closest("[disabled],.disabled,[aria-disabled=true]")) return;
    const s = getComputedStyle(el);
    let fg = parse(fgCss);
    if (!fg) return;
    const bg = background(el);
    if (!bg) return;
    // شفافية النص (والعنصر نفسه) بتقلل التباين فعلًا
    let op = 1; for (let e = el; e && e.nodeType === 1; e = e.parentElement) op *= +getComputedStyle(e).opacity;
    fg = over({ ...fg, a: fg.a * op }, bg);
    const px = parseFloat(s.fontSize), bold = +s.fontWeight >= 600;
    const large = px >= 24 || (bold && px >= 18.66);
    // رمز من غير حروف ولا أرقام (⠿ ✕ ▾ ⚡): أيقونة، حدها 3 زي عناصر الواجهة (WCAG 1.4.11)
    const icon = !/[\p{L}\p{N}]/u.test(text);
    const min = placeholder || large || icon ? 3 : 4.5;
    const r = ratio(fg, bg);
    if (r + 0.005 < min) out.push({ sel: path(el), text: text.trim().slice(0, 40), fg: hex(fg), bg: hex(bg), ratio: Math.round(r * 100) / 100, min });
  }
  window.__masarContrast = function () {
    const out = [];
    const seen = new Set();
    const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
    for (let n = walker.nextNode(); n; n = walker.nextNode()) {
      const el = n.parentElement;
      if (!el || seen.has(el) || !n.nodeValue.trim()) continue;
      if (/^(SCRIPT|STYLE|NOSCRIPT|TEMPLATE|OPTION)$/.test(el.tagName)) continue;
      seen.add(el);
      if (!visible(el)) continue;
      check(el, n.nodeValue, getComputedStyle(el).color, out, false);
    }
    for (const el of document.querySelectorAll("input,textarea,select")) {
      if (el.type === "hidden" || el.type === "checkbox" || el.type === "radio" || el.type === "range" || el.type === "color" || el.type === "file") continue;
      if (!visible(el)) continue;
      const s = getComputedStyle(el);
      // النص المكتوب: لو الخانة فاضية نجرب بنص تجريبي بلونها (ده اللي هيظهر أول ما المستخدم يكتب)
      check(el, el.value || "نص", s.color, out, false);
      if (!el.value && el.placeholder) check(el, el.placeholder, getComputedStyle(el, "::placeholder").color, out, true);
    }
    return out;
  };
})();
