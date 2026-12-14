/* تقويم «خطتي» — صفحة داخل «مسار» (WebView2). البيانات كلها عند البرنامج: الصفحة تطلب المواعيد لكل مدى تعرضه،
   وكل تعديل يُرسل إلى البرنامج فيحفظه في المكتبة ثم يطلب إعادة العرض. لا شيء يُضاف وحده: المستخدم هو الذي يضيف. */
(function () {
  'use strict';
  const host = window.chrome && window.chrome.webview;
  const post = m => { if (host) host.postMessage(m); };
  const $ = id => document.getElementById(id);
  const KINDS = [
    ['task', 'مهمة', '#c48a2f'], ['lecture', 'محاضرة', '#3b82c4'], ['course', 'دورة', '#7c5cc4'],
    ['class', 'حضور', '#2f9e6e'], ['exam', 'اختبار', '#c4564a'], ['other', 'أخرى', '#6b7280']
  ];
  // لون خلفية يُكتب عليه بالأبيض: لو اللون فاتح (أبيض عليه تباينه أقل من 4.5) نغمّقه لحد ما يتقري — نفس اللون بدرجة أغمق
  function solid(hex) {
    const m = /^#?([0-9a-f]{6})$/i.exec(String(hex || '').trim());
    if (!m) return hex;
    let [r, g, b] = [0, 2, 4].map(i => parseInt(m[1].substr(i, 2), 16));
    const lum = (r, g, b) => [r, g, b].map(v => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); }).reduce((a, v, i) => a + v * [0.2126, 0.7152, 0.0722][i], 0);
    for (let i = 0; i < 40 && 1.05 / (lum(r, g, b) + 0.05) < 4.6; i++) { r *= 0.94; g *= 0.94; b *= 0.94; }
    return '#' + [r, g, b].map(v => Math.round(v).toString(16).padStart(2, '0')).join('');
  }
  // موعد «تم»: نفس اللون مائل للرمادي (بدل الشفافية اللي كانت بتخلي الكلام باهت مش مقروء)
  function doneColor(hex) {
    const m = /^#?([0-9a-f]{6})$/i.exec(String(hex || '').trim());
    if (!m) return solid('#6b7280');
    const c = [0, 2, 4].map(i => parseInt(m[1].substr(i, 2), 16)), g = [107, 114, 128];
    return solid('#' + c.map((v, i) => Math.round(v * 0.45 + g[i] * 0.55).toString(16).padStart(2, '0')).join(''));
  }
  const kindName = k => (KINDS.find(x => x[0] === k) || KINDS[0])[1];
  const kindColor = k => (KINDS.find(x => x[0] === k) || KINDS[0])[2];
  // السبت أولًا
  const DAYS = [[6, 'السبت'], [0, 'الأحد'], [1, 'الاثنين'], [2, 'الثلاثاء'], [3, 'الأربعاء'], [4, 'الخميس'], [5, 'الجمعة']];
  const pad = n => String(n).padStart(2, '0');
  const ymd = d => d.getFullYear() + '-' + pad(d.getMonth() + 1) + '-' + pad(d.getDate());
  const hm = d => pad(d.getHours()) + ':' + pad(d.getMinutes());
  const iso = d => ymd(d) + 'T' + hm(d) + ':00';
  const parse = s => { const [a, b] = s.split('T'); const [y, m, dd] = a.split('-').map(Number); const [h, mi] = (b || '00:00').split(':').map(Number); return new Date(y, m - 1, dd, h || 0, mi || 0); };
  const esc = s => String(s == null ? '' : s).replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const clock = d => { let h = d.getHours(), m = d.getMinutes(); const pm = h >= 12; h = h % 12 || 12; return h + ':' + pad(m) + (pm ? ' م' : ' ص'); };

  let lib = [];                 // [{id, name, topic, lectures:[{id, name, pct, done}]}]
  const pending = new Map();    // طلبات المواعيد المنتظرة
  let seq = 0;
  let current = null;           // الموعد المفتوح في المحرر
  let distCourse = null;

  // ---------------- التقويم ----------------
  const locale = {
    code: 'ar-EG-u-nu-latn', direction: 'rtl', week: { dow: 6, doy: 12 },
    buttonText: { prev: 'السابق', next: 'التالي', today: 'اليوم', month: 'شهر', week: 'أسبوع', day: 'يوم', list: 'جدول' },
    weekText: 'أسبوع', allDayText: 'طوال اليوم', moreLinkText: n => '+' + n + ' أخرى', noEventsText: 'لا مواعيد في هذه المدة'
  };
  const cal = new FullCalendar.Calendar($('cal'), {
    locale, direction: 'rtl', firstDay: 6, height: '100%', headerToolbar: false,
    initialView: 'dayGridMonth', nowIndicator: true, selectable: true, selectMirror: true, editable: true, droppable: true,
    dayMaxEvents: 4, eventDisplay: 'block', fixedWeekCount: false,
    slotMinTime: '00:00:00', scrollTime: '07:00:00', slotDuration: '00:30:00', snapDuration: '00:15:00',
    slotLabelFormat: { hour: 'numeric', minute: '2-digit', meridiem: 'short' },
    eventTimeFormat: { hour: 'numeric', minute: '2-digit', meridiem: 'short' },
    // في النافذة الضيقة: أسماء أيام قصيرة (الطويلة تتداخل)
    dayHeaderContent: arg => {
      if (arg.view.type === 'listWeek') return undefined;
      const narrow = $('cal').clientWidth < 900;
      const short = ['أحد', 'اثنين', 'ثلاثاء', 'أربعاء', 'خميس', 'جمعة', 'سبت'];
      const d = arg.date;
      const name = narrow ? short[d.getDay()] : d.toLocaleDateString('ar-EG-u-nu-latn', { weekday: 'long' });
      return arg.view.type === 'dayGridMonth' ? name : name + ' ' + d.getDate() + '/' + (d.getMonth() + 1);
    },
    views: {
      dayGridMonth: { dayHeaderFormat: { weekday: 'long' } },
      timeGridWeek: { dayHeaderFormat: { weekday: 'short', day: 'numeric', month: 'numeric' } },
      timeGridDay: { dayHeaderFormat: { weekday: 'long', day: 'numeric', month: 'long' } },
      listWeek: { listDayFormat: { weekday: 'long', day: 'numeric', month: 'long' }, listDaySideFormat: false }
    },
    events: (info, ok) => {
      const id = ++seq;
      pending.set(id, ok);
      post({ t: 'range', id, start: iso(info.start), end: iso(info.end) });
    },
    datesSet: info => {
      $('range').textContent = info.view.title;
      document.querySelectorAll('#views button').forEach(b => b.classList.toggle('on', b.dataset.view === info.view.type));
    },
    select: info => {
      // في الشهر: الضغط على يوم = موعد في ساعة (19:00 افتراضيًا)؛ في الأسبوع واليوم: المدى المحدد نفسه
      openEditor(null, { date: ymd(info.start), allDay: info.allDay && info.view.type !== 'dayGridMonth',
        from: info.allDay ? '19:00' : hm(info.start), to: info.allDay ? '20:00' : hm(info.end) });
      cal.unselect();
    },
    eventClick: info => { info.jsEvent.preventDefault(); showPop(info.event, info.el); },
    eventDrop: info => moved(info),
    eventResize: info => moved(info),
    eventReceive: info => {
      // محاضرة سُحبت من المكتبة: تصير موعدًا
      const p = info.event.extendedProps;
      const s = info.event.start, allDay = info.event.allDay;
      const e = new Date(s.getTime() + 60 * 60000);
      info.event.remove();
      post({ t: 'save', ev: { title: info.event.title, kind: p.kind || 'lecture', courseId: p.courseId, groupId: p.groupId,
        start: iso(allDay ? new Date(s.getFullYear(), s.getMonth(), s.getDate()) : s), end: allDay ? null : iso(e), allDay } });
    },
    eventContent: arg => {
      const p = arg.event.extendedProps;
      const icon = p.done ? '✓ ' : p.kind === 'class' ? '👥 ' : p.kind === 'lecture' ? '▶ ' : p.kind === 'exam' ? '📝 ' : '';
      const ttl = '<span class="ttl">' + icon + esc(arg.event.title) + '</span>';
      if (arg.event.allDay || arg.view.type === 'listWeek') return { html: '<div class="evx">' + ttl + '</div>' };
      const tm = '<span class="tm">' + esc(clock(arg.event.start)) + '</span>';
      // في الشهر: العنوان أولًا (الخانة ضيقة)، وفي الأسبوع واليوم: الوقت أولًا
      return { html: '<div class="evx' + (arg.view.type === 'dayGridMonth' ? ' month' : '') + '">' + (arg.view.type === 'dayGridMonth' ? ttl + tm : tm + ttl) + '</div>' };
    },
    eventDidMount: arg => { arg.el.style.setProperty('--evc', arg.event.backgroundColor); }
  });
  cal.render();
  // نافذة ضيقة: المكتبة الجانبية تختفي وحدها (ما لم يُظهرها المستخدم)، فيأخذ التقويم المساحة
  let sideChoice = null;
  function fitSide() {
    const hide = sideChoice != null ? sideChoice : window.innerWidth < 900;
    if (document.body.classList.contains('noside') !== hide) { document.body.classList.toggle('noside', hide); cal.updateSize(); }
  }
  window.addEventListener('resize', fitSide);

  function moved(info) {
    const ev = info.event, p = ev.extendedProps;
    if (p.repeat) { info.revert(); toast('الموعد المتكرر يُعدَّل من «تعديل»'); return; }
    const s = ev.start;
    const e = ev.end || new Date(s.getTime() + (ev.allDay ? 86400000 : 3600000));
    post({ t: 'move', id: p.eid, start: iso(s), end: ev.allDay ? (ev.end ? iso(e) : null) : iso(e), allDay: ev.allDay });
  }

  // ---------------- الشريط ----------------
  $('btnPrev').onclick = () => cal.prev();
  $('btnNext').onclick = () => cal.next();
  $('btnToday').onclick = () => cal.today();
  $('btnNew').onclick = () => { const d = cal.getDate(); const t = new Date(); openEditor(null, { date: ymd(sameMonth(d, t) ? t : d), from: '19:00', to: '20:00' }); };
  $('btnClose').onclick = () => post({ t: 'close' });
  document.querySelectorAll('#views button').forEach(b => b.onclick = () => { cal.changeView(b.dataset.view); post({ t: 'view', view: b.dataset.view }); });
  $('btnMore').onclick = e => { e.stopPropagation(); $('more').hidden = !$('more').hidden; };
  document.addEventListener('click', e => {
    if (!$('more').hidden && !$('more').contains(e.target)) $('more').hidden = true;
    if (!$('pop').hidden && !$('pop').contains(e.target) && !e.target.closest('.fc-event')) $('pop').hidden = true;
  });
  $('more').querySelectorAll('button').forEach(b => b.onclick = () => {
    $('more').hidden = true;
    const a = b.dataset.act;
    if (a === 'side') { sideChoice = !document.body.classList.contains('noside'); fitSide(); post({ t: 'side', hidden: sideChoice }); }
    else if (a === 'report') post({ t: 'report', week: ymd(cal.getDate()) });
    else post({ t: a });
  });
  function sameMonth(a, b) { return a.getFullYear() === b.getFullYear() && a.getMonth() === b.getMonth(); }

  document.addEventListener('keydown', e => {
    if (e.key === 'Escape') { $('pop').hidden = true; closeModals(); }
    if (e.target.matches('input, textarea, select')) return;
    if (e.key === 'n' || e.key === 'ى') $('btnNew').click();
    if (e.key === 't' || e.key === 'ف') cal.today();
    if (e.key === 'm' || e.key === 'ة') cal.changeView('dayGridMonth');
    if (e.key === 'w' || e.key === 'ص') cal.changeView('timeGridWeek');
    if (e.key === 'd' || e.key === 'ي') cal.changeView('timeGridDay');
  });
  function closeModals() { ['editor', 'dist', 'report'].forEach(id => $(id).hidden = true); }

  // ---------------- المكتبة الجانبية ----------------
  function renderLegend() {
    $('legend').innerHTML = KINDS.map(k => '<span><i style="background:' + k[2] + '"></i>' + k[1] + '</span>').join('');
  }
  function renderLib() {
    const q = $('libSearch').value.trim().toLowerCase();
    const box = $('libList');
    box.innerHTML = '';
    if (!lib.length) { box.innerHTML = '<div class="hint">لا دورات في هذه المكتبة بعد.</div>'; return; }
    for (const c of lib) {
      const lecs = q ? c.lectures.filter(l => l.name.toLowerCase().includes(q) || c.name.toLowerCase().includes(q)) : c.lectures;
      if (q && !lecs.length) continue;
      const el = document.createElement('div');
      el.className = 'course' + (q ? ' open' : '');
      const left = c.lectures.filter(l => !l.done).length;
      el.innerHTML = '<div class="head"><span class="caret">‹</span><span class="name" title="' + esc(c.topic ? c.topic + ' › ' + c.name : c.name) + '">' + esc(c.name) +
        '</span><span class="count">' + left + '/' + c.lectures.length + '</span><button type="button" class="dist">وزّع</button></div><div class="lecs"></div>';
      const lecBox = el.querySelector('.lecs');
      for (const l of lecs) {
        const r = document.createElement('div');
        r.className = 'lec' + (l.done ? ' done' : '');
        r.dataset.group = l.id; r.dataset.course = c.id; r.dataset.title = l.name;
        r.title = 'اسحبها إلى يوم أو ساعة، أو اضغط مرتين لتحديد موعدها';
        r.innerHTML = '<span class="bar"><i style="width:' + (l.pct || 0) + '%"></i></span><span class="n">' + esc(l.name) + '</span>';
        r.ondblclick = () => openEditor(null, { kind: 'lecture', groupId: l.id, courseId: c.id, title: l.name, date: ymd(new Date()), from: '19:00', to: '20:00' });
        lecBox.appendChild(r);
      }
      el.querySelector('.head').onclick = e => { if (e.target.closest('button')) return; el.classList.toggle('open'); el.querySelector('.caret').textContent = el.classList.contains('open') ? '⌄' : '‹'; };
      el.querySelector('.dist').onclick = () => openDistribute(c.id);
      box.appendChild(el);
    }
  }
  $('libSearch').oninput = renderLib;
  new FullCalendar.Draggable($('libList'), {
    itemSelector: '.lec',
    eventData: el => ({ title: el.dataset.title, duration: '01:00', create: true,
      extendedProps: { kind: 'lecture', groupId: el.dataset.group, courseId: el.dataset.course }, backgroundColor: solid(kindColor('lecture')) })
  });

  function renderToday(list) {
    const box = $('todayList');
    const today = ymd(new Date());
    const items = list.filter(e => (e.start || '').slice(0, 10) === today).sort((a, b) => a.start.localeCompare(b.start));
    if (!items.length) { box.innerHTML = '<div class="empty">لا مواعيد اليوم. اضغط «＋ جديد» أو اختر يومًا في التقويم.</div>'; return; }
    box.innerHTML = '';
    for (const e of items) {
      const d = document.createElement('div');
      d.className = 'item' + (e.done ? ' done' : '');
      d.innerHTML = '<span class="dot" style="background:' + esc(e.color) + '"></span><span class="t">' + (e.allDay ? 'اليوم' : esc(clock(parse(e.start)))) + '</span><span class="n">' + esc(e.title) + '</span>';
      d.onclick = () => { cal.today(); const fe = cal.getEventById(e.id); if (fe) showPop(fe, d); };
      box.appendChild(d);
    }
  }

  // ---------------- النافذة الصغيرة للموعد ----------------
  function showPop(ev, anchor) {
    const p = ev.extendedProps;
    const pop = $('pop');
    const s = ev.start, e = ev.end;
    const when = ev.allDay ? s.toLocaleDateString('ar-EG-u-nu-latn', { weekday: 'long', day: 'numeric', month: 'long' }) + ' · طوال اليوم'
      : s.toLocaleDateString('ar-EG-u-nu-latn', { weekday: 'long', day: 'numeric', month: 'long' }) + ' · ' + clock(s) + (e ? ' – ' + clock(e) : '');
    let h = '<button class="x" title="إغلاق">✕</button>';
    h += '<div class="k"><i style="background:' + esc(ev.backgroundColor) + '"></i>' + esc(kindName(p.kind)) + (p.repeat ? ' · يتكرر أسبوعيًا' : '') + '</div>';
    h += '<div class="h">' + esc(ev.title) + '</div><div class="w">' + esc(when) + '</div>';
    if (p.kind === 'lecture' && p.pct != null) h += '<div class="w">المشاهدة: ' + p.pct + '%' + (p.pct >= 100 ? ' ✓' : '') + '</div>';
    if (p.kind === 'class' && p.attendance) h += '<div class="w">' + esc(p.attendance) + '</div>';
    if (p.notes) h += '<div class="notes">' + esc(p.notes) + '</div>';
    h += '<div class="btns">';
    if (p.groupId) h += '<button data-a="play" class="primary">▶ شغّل المحاضرة</button>';
    if (p.link) h += '<button data-a="open" class="primary">🔗 افتح الرابط</button>';
    if (p.kind === 'class') h += '<button data-a="att">✓ حضرت</button><button data-a="abs">✗ غبت</button>';
    else h += '<button data-a="done">' + (p.done ? '↺ لم يُنجز' : '✓ تم') + '</button>';
    h += '<button data-a="edit">✎ تعديل</button>';
    // الموعد المتكرر: حذف هذا اليوم وحده، أو الموعد بكل أيامه
    if (p.repeat) h += '<button data-a="skip" class="danger" title="حذف هذا اليوم فقط">🗑 هذا اليوم</button><button data-a="del" class="danger" title="حذف الموعد بكل أيامه">🗑 كل الأيام</button></div>';
    else h += '<button data-a="del" class="danger" title="حذف">🗑</button></div>';
    pop.innerHTML = h;
    pop.hidden = false;
    const r = (anchor || document.body).getBoundingClientRect();
    const w = 320, hh = pop.offsetHeight;
    let x = r.left - w - 8; if (x < 8) x = Math.min(window.innerWidth - w - 8, r.right + 8);
    let y = Math.min(r.top, window.innerHeight - hh - 8);
    pop.style.left = Math.max(8, x) + 'px'; pop.style.top = Math.max(8, y) + 'px';
    pop.querySelector('.x').onclick = () => pop.hidden = true;
    pop.querySelectorAll('.btns button').forEach(b => b.onclick = () => {
      const a = b.dataset.a;
      pop.hidden = true;
      if (a === 'play') post({ t: 'play', groupId: p.groupId });
      else if (a === 'open') post({ t: 'open', url: p.link });
      else if (a === 'done') post({ t: 'done', id: p.eid, day: p.day, on: !p.done });
      else if (a === 'att') post({ t: 'attend', id: p.eid, day: p.day, value: p.attendance === 'حضرت' ? null : 'حضرت' });
      else if (a === 'abs') post({ t: 'attend', id: p.eid, day: p.day, value: p.attendance === 'غبت' ? null : 'غبت' });
      else if (a === 'edit') openEditor(p.series, null);
      else if (a === 'skip') post({ t: 'skip', id: p.eid, day: p.day });
      else if (a === 'del') { if (!p.repeat || confirmDelete()) post({ t: 'delete', id: p.eid }); }
    });
  }
  function confirmDelete() { return window.masarConfirm ? window.masarConfirm() : confirm('حذف الموعد المتكرر بكل أيامه؟'); }

  // ---------------- المحرر ----------------
  let edKind = 'task';
  function renderKinds() {
    $('edKinds').innerHTML = '';
    for (const [k, n, c] of KINDS) {
      const b = document.createElement('button');
      b.type = 'button'; b.className = 'chip' + (k === edKind ? ' on' : ''); b.textContent = n; b.dataset.kind = k;
      b.style.setProperty('--chip', solid(c));
      if (k === edKind) b.style.color = '#fff';
      b.onclick = () => { edKind = k; renderKinds(); syncEditor(); };
      $('edKinds').appendChild(b);
    }
  }
  function renderDayChips(box, chosen) {
    box.innerHTML = '';
    for (const [d, n] of DAYS) {
      const b = document.createElement('button');
      b.type = 'button'; b.className = 'chip' + (chosen.includes(d) ? ' on' : ''); b.textContent = n; b.dataset.day = d;
      b.onclick = () => { b.classList.toggle('on'); box.dispatchEvent(new Event('change')); };
      box.appendChild(b);
    }
  }
  const chosenDays = box => [...box.querySelectorAll('.chip.on')].map(b => Number(b.dataset.day));
  function fillLectures(selected) {
    const sel = $('edLec');
    sel.innerHTML = '<option value="">— بلا ربط —</option>';
    for (const c of lib) {
      const g = document.createElement('optgroup');
      g.label = c.name;
      const co = document.createElement('option'); co.value = 'c:' + c.id; co.textContent = '📚 الدورة كلها: ' + c.name; g.appendChild(co);
      for (const l of c.lectures) { const o = document.createElement('option'); o.value = 'g:' + l.id + ':' + c.id; o.textContent = l.name + (l.done ? ' ✓' : ''); g.appendChild(o); }
      sel.appendChild(g);
    }
    sel.value = selected || '';
  }
  function syncEditor() {
    $('edTimes').style.display = $('edAllDay').checked ? 'none' : '';
    const weekly = $('edRepeat').value === 'weekly';
    $('edDays').style.display = weekly ? '' : 'none';
    $('edUntilRow').style.visibility = weekly ? 'visible' : 'hidden';
    $('edLecRow').style.display = edKind === 'lecture' || edKind === 'course' ? '' : 'none';
  }
  $('edAllDay').onchange = syncEditor;
  $('edRepeat').onchange = () => {
    if ($('edRepeat').value === 'weekly' && !chosenDays($('edDays')).length) renderDayChips($('edDays'), [parse($('edDate').value).getDay()]);
    syncEditor();
  };
  $('edLec').onchange = () => {
    const v = $('edLec').value;
    if (!$('edName').value.trim() || $('edName').dataset.auto === '1') {
      const o = $('edLec').selectedOptions[0];
      if (o && v) { $('edName').value = o.textContent.replace(/^📚 الدورة كلها: /, '').replace(/ ✓$/, ''); $('edName').dataset.auto = '1'; }
    }
    if (v.startsWith('c:') && edKind === 'lecture') { edKind = 'course'; renderKinds(); }
    if (v.startsWith('g:') && edKind === 'course') { edKind = 'lecture'; renderKinds(); }
  };
  $('edName').oninput = () => { $('edName').dataset.auto = ''; };

  function openEditor(series, pre) {
    $('pop').hidden = true;
    current = series || null;
    const s = series || {};
    const p = pre || {};
    edKind = s.kind || p.kind || (p.groupId ? 'lecture' : 'task');
    $('edTitle').textContent = series ? 'تعديل الموعد' : 'موعد جديد';
    $('edName').value = s.title || p.title || ''; $('edName').dataset.auto = p.title ? '1' : '';
    const start = s.start ? parse(s.start) : null;
    $('edDate').value = start ? ymd(start) : (p.date || ymd(new Date()));
    $('edAllDay').checked = series ? !!s.allDay : !!p.allDay;
    $('edFrom').value = start && !s.allDay ? hm(start) : (p.from || '19:00');
    $('edTo').value = s.end && !s.allDay ? hm(parse(s.end)) : (p.to || (start ? hm(new Date(start.getTime() + 3600000)) : '20:00'));
    $('edRepeat').value = s.repeat && s.repeat.length ? 'weekly' : '';
    renderDayChips($('edDays'), s.repeat || []);
    $('edUntil').value = s.until || '';
    $('edLink').value = s.link || '';
    $('edRemind').value = s.remind != null ? String(s.remind) : (series ? '' : edKind === 'class' ? '10' : '');
    $('edNotes').value = s.notes || '';
    fillLectures(s.groupId ? 'g:' + s.groupId + ':' + (s.courseId || '') : s.courseId ? 'c:' + s.courseId : p.groupId ? 'g:' + p.groupId + ':' + (p.courseId || '') : p.courseId ? 'c:' + p.courseId : '');
    if ($('edLec').value === '' && (s.groupId || p.groupId)) {
      // المحاضرة لم تعد في القائمة (حُذفت): يبقى الربط كما هو
      const o = document.createElement('option'); o.value = s.groupId ? 'g:' + s.groupId + ':' + (s.courseId || '') : 'g:' + p.groupId + ':' + (p.courseId || ''); o.textContent = s.title || p.title || 'محاضرة';
      $('edLec').appendChild(o); $('edLec').value = o.value;
    }
    $('edDelete').style.display = series ? '' : 'none';
    renderKinds(); syncEditor();
    $('editor').hidden = false;
    setTimeout(() => $('edName').focus(), 30);
  }
  $('edCancel').onclick = () => $('editor').hidden = true;
  $('edDelete').onclick = () => { if (current && (!(current.repeat && current.repeat.length) || confirmDelete())) { post({ t: 'delete', id: current.id }); $('editor').hidden = true; } };
  $('edForm').onsubmit = e => {
    e.preventDefault();
    const ev = editorValue();
    if (!ev) return;
    post({ t: 'save', ev });
    $('editor').hidden = true;
  };
  function editorValue() {
    const title = $('edName').value.trim();
    if (!title) { $('edName').focus(); return null; }
    const date = $('edDate').value;
    if (!date) return null;
    const allDay = $('edAllDay').checked;
    let from = $('edFrom').value || '19:00', to = $('edTo').value || '';
    let start = date + 'T' + (allDay ? '00:00' : from) + ':00';
    let end = null;
    if (!allDay) {
      if (!to || to <= from) { const f = parse(start); to = hm(new Date(f.getTime() + 3600000)); if (to <= from) to = '23:59'; }
      end = date + 'T' + to + ':00';
    }
    const lec = $('edLec').value;
    let groupId = null, courseId = null;
    if ((edKind === 'lecture' || edKind === 'course') && lec) {
      const parts = lec.split(':');
      if (parts[0] === 'g') { groupId = parts[1]; courseId = parts[2] || null; } else courseId = parts[1];
    }
    const weekly = $('edRepeat').value === 'weekly';
    let days = weekly ? chosenDays($('edDays')) : null;
    if (weekly && !days.length) days = [parse(start).getDay()];
    const rem = $('edRemind').value;
    return {
      id: current ? current.id : null, title, kind: edKind, start, end, allDay, groupId, courseId,
      link: $('edLink').value.trim() || null, notes: $('edNotes').value.trim() || null,
      repeat: days, until: weekly && $('edUntil').value ? $('edUntil').value : null,
      remind: rem === '' ? null : Number(rem)
    };
  }

  // ---------------- التوزيع ----------------
  function openDistribute(courseId) {
    const c = lib.find(x => x.id === courseId);
    if (!c) return;
    distCourse = c;
    $('dsTitle').textContent = 'وزّع «' + c.name + '» على الأيام';
    $('dsStart').value = ymd(new Date());
    renderDayChips($('dsDays'), [6, 0, 1, 2, 3, 4]);
    $('dist').hidden = false;
    distPreview();
  }
  function distValue() {
    return { t: 'distribute', courseId: distCourse.id, start: $('dsStart').value, days: chosenDays($('dsDays')), per: Number($('dsPer').value) || 1,
      at: $('dsTimed').checked ? $('dsAt').value : null, minutes: Number($('dsMin').value) || 60, skip: $('dsSkip').value };
  }
  function distPreview() { if (distCourse) post(Object.assign(distValue(), { t: 'distPreview' })); }
  ['dsStart', 'dsPer', 'dsAt', 'dsMin', 'dsSkip', 'dsTimed'].forEach(id => $(id).addEventListener('input', distPreview));
  $('dsTimed').addEventListener('change', () => { $('dsAt').disabled = !$('dsTimed').checked; distPreview(); });
  $('dsDays').addEventListener('change', distPreview);
  $('dsCancel').onclick = () => $('dist').hidden = true;
  $('dsForm').onsubmit = e => { e.preventDefault(); if (!chosenDays($('dsDays')).length) { $('dsPreview').textContent = 'اختر يومًا واحدًا على الأقل'; return; } post(distValue()); $('dist').hidden = true; };

  // ---------------- التقرير ----------------
  let reportWeek = null;
  function showReport(r) {
    reportWeek = r.from;
    $('rpTitle').textContent = 'تقرير الأسبوع: ' + r.fromText + ' – ' + r.toText;
    const pct = r.planned ? Math.round(100 * r.done / r.planned) : 0;
    let h = '<div class="cards">' +
      '<div class="card"><b>' + r.done + ' / ' + r.planned + '</b><span>أُنجز مما خُطط له</span></div>' +
      '<div class="card"><b>' + r.attended + ' / ' + r.classes + '</b><span>حضور الحصص' + (r.absent ? ' · غياب ' + r.absent : '') + '</span></div>' +
      '<div class="card"><b>' + esc(r.studyText) + '</b><span>مذاكرة فعلية</span></div>' +
      '<div class="card"><b>' + r.overdue.length + '</b><span>متأخر</span></div></div>';
    h += '<div class="meter"><i style="width:' + pct + '%"></i></div><div class="hint">' + pct + '% من خطة الأسبوع</div>';
    if (r.kinds.length) h += '<table><tr><th>النوع</th><th>خُطط</th><th>أُنجز</th></tr>' + r.kinds.map(k => '<tr><td>' + esc(k.name) + '</td><td>' + k.planned + '</td><td>' + k.done + '</td></tr>').join('') + '</table>';
    if (r.overdue.length) h += '<table><tr><th>المتأخر</th><th>كان موعده</th></tr>' + r.overdue.map(o => '<tr><td>' + esc(o.title) + '</td><td>' + esc(o.when) + '</td></tr>').join('') + '</table>';
    $('rpBody').innerHTML = h;
    $('report').hidden = false;
  }
  const shiftWeek = n => { const d = parse(reportWeek); d.setDate(d.getDate() + n); post({ t: 'report', week: ymd(d) }); };
  $('rpPrev').onclick = () => shiftWeek(-7);
  $('rpNext').onclick = () => shiftWeek(7);
  $('rpClose').onclick = () => $('report').hidden = true;

  function toast(t) {
    const el = $('toast'); el.textContent = t; el.hidden = false;
    clearTimeout(toast.h); toast.h = setTimeout(() => el.hidden = true, 3200);
  }

  // ---------------- واجهة البرنامج ----------------
  let lastEvents = [];
  window.masar = {
    init(d) {
      lib = d.lib || [];
      renderLib(); renderLegend();
      if (d.sideHidden) sideChoice = true;
      fitSide();
      if (d.view && d.view !== cal.view.type) cal.changeView(d.view);
      cal.updateSize();
    },
    setLibrary(l) { lib = l || []; renderLib(); },
    onEvents(id, list) {
      const ok = pending.get(id);
      pending.delete(id);
      lastEvents = list;
      if (ok) ok(list.map(e => ({
        id: e.id, title: e.title, start: e.start, end: e.end, allDay: e.allDay,
        backgroundColor: e.done ? doneColor(e.color) : solid(e.color), borderColor: e.done ? doneColor(e.color) : solid(e.color), textColor: '#fff',
        editable: !e.repeat, classNames: e.done ? ['done'] : [], extendedProps: e
      })));
      renderToday(list);
    },
    onDistPreview(text) { $('dsPreview').textContent = text; },
    refetch() { cal.refetchEvents(); },
    openNew(p) { openEditor(null, p); },
    openDistribute(id) { openDistribute(id); },
    showReport(r) { showReport(r); },
    gotoDate(d) { cal.gotoDate(d); },
    toast(t) { toast(t); },
    // للفحص الآلي: نفس المسارات التي يسلكها المستخدم
    test: {
      view: () => cal.view.type,
      title: () => $('range').textContent,
      // الظاهر فعلًا في العرض الحالي (getEvents يرجع كل ما جُلب، ولو خارج العرض)
      rendered: () => [...document.querySelectorAll('#cal .fc-event .ttl')].map(e => e.textContent),
      lastEvents: () => lastEvents.length,
      changeView: v => { document.querySelector('#views button[data-view="' + v + '"]').click(); return cal.view.type; },
      fillAndSave: o => {
        openEditor(null, { date: o.date, from: o.from, to: o.to, allDay: o.allDay });
        $('edName').value = o.title; edKind = o.kind || 'task'; renderKinds();
        if (o.lec) { $('edLec').value = o.lec; }
        if (o.repeat) { $('edRepeat').value = 'weekly'; renderDayChips($('edDays'), o.repeat); }
        if (o.until) $('edUntil').value = o.until;
        if (o.link) $('edLink').value = o.link;
        if (o.remind != null) $('edRemind').value = String(o.remind);
        syncEditor();
        $('edSave').click();
        return $('editor').hidden;
      },
      editorEmptyTitleBlocks: () => { openEditor(null, { date: ymd(new Date()) }); $('edName').value = ''; $('edSave').click(); const open = !$('editor').hidden; $('editor').hidden = true; return open; },
      clickClose: () => $('btnClose').click(),
      clickEvent: title => { const e = cal.getEvents().find(x => x.title === title); if (!e) return false; showPop(e, document.body); return !$('pop').hidden; },
      popButton: a => { const b = $('pop').querySelector('[data-a="' + a + '"]'); if (!b) return false; b.click(); return true; },
      openDistribute: id => { openDistribute(id); return !$('dist').hidden; },
      submitDistribute: (start, per, days) => { $('dsStart').value = start; $('dsPer').value = per; renderDayChips($('dsDays'), days); $('dsForm').requestSubmit(); return $('dist').hidden; },
      libCourses: () => lib.length
    }
  };
  renderKinds(); renderLegend();
  post({ t: 'ready' });
})();
