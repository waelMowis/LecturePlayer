using System.Globalization;
using System.Text.Json;
using LecturePlayer.Data;

namespace LecturePlayer.UI;

/// <summary>
/// «علامات التوقف»: لوحة على اليمين داخل صفحة المصحف (مثل لوحة المصحف المعلم) فيها آخر مكان قرأت فيه، وعلاماتك كلها
/// (تتزامن مع أجهزتك عبر سجل «عبادتي»)، وتُفتح من زر «العلامات» في الشريط. والضغط على آية يفتح قائمة صغيرة:
/// ضع علامة هنا، استمع من هنا، انسخ الآية (بدل أن تتحرك العلامة بضغطة غير مقصودة).
/// رسائل الصفحة: «bm:add|go|del|name|last|close» و«am:add|listen|copy:س:آ» و«play:س:آ».
/// </summary>
internal sealed partial class QuranPage
{
    private bool _bmOn;
    internal bool MarksOpenForTest => _bmOn;
    internal void ToggleMarksForTest() => SetMarksPanel(!_bmOn);
    /// <summary>للفحص: النص المنسوخ بدل الحافظة.</summary>
    internal static Action<string>? CopyForTest;

    private void SetMarksPanel(bool on)
    {
        _bmOn = on;
        PushMarks();
        UpdateBars();
    }

    /// <summary>«وقفت هنا» القديمة تصير علامة في القائمة (يُحفظ إن تغيّر السجل).</summary>
    private void MigrateMark()
    {
        if (_h.Log() is { } log && log.MigrateLegacyMark()) _h.Save();
    }

    /// <summary>الآيات ذات العلامات (تُظلَّل في الصفحة).</summary>
    private List<(int, int)> MarkedAyahs() =>
        _h.Log() is { } log ? log.LiveBookmarks.Select(b => (b.Sura, b.Aya)).ToList() : new List<(int, int)>();

    private int MarkCount => _h.Log()?.LiveBookmarks.Count() ?? 0;

    private string MarksJson()
    {
        var q = _h.Quran();
        var log = _h.Log();
        var now = DateTime.UtcNow;
        string T(int s, int a) => q == null ? "" : $"{q.SuraName(s)} {ArabicDigits(a)}";
        string Dev(string d) => string.IsNullOrWhiteSpace(d) ? "" : string.Equals(d, _h.Device, StringComparison.OrdinalIgnoreCase) ? "هذا الجهاز" : d;
        string Join(params string[] parts) => string.Join(" · ", parts.Where(p => p.Length > 0));

        object last;
        if (q != null && log != null && log.QuranPageUpdatedUtc > DateTime.MinValue && log.QuranPage > 0)
        {
            var (page, at) = SavedPosition(q, log);
            var (s, a) = at ?? (q.Page(page).FirstOrDefault() is { } f ? (f.Sura, f.Aya) : (1, 1));
            last = new Dictionary<string, object?> { ["t"] = T(s, a), ["page"] = "صفحة " + ArabicDigits(page), ["sub"] = Join(Ago(log.QuranPageUpdatedUtc, now), Dev(log.QuranPageDevice)), ["go"] = true };
        }
        else last = new Dictionary<string, object?> { ["t"] = q == null ? "" : T(1, 1), ["page"] = "", ["sub"] = "صفحة ١ · لم تبدأ القراءة بعد", ["go"] = false };

        var list = new List<object>();
        if (q != null && log != null)
            foreach (var b in log.LiveBookmarks)
            {
                if (b.Sura < 1 || b.Sura > q.Suras.Count || b.Aya < 1 || b.Aya > q.Suras[b.Sura - 1].Ayas) continue;
                list.Add(new Dictionary<string, object?>
                {
                    ["id"] = b.Id, ["t"] = T(b.Sura, b.Aya), ["name"] = b.Name, ["color"] = SafeColor(b.Color),
                    ["snip"] = Snippet(q, b.Sura, b.Aya),
                    ["meta"] = Join("صفحة " + ArabicDigits(q.PageOf(b.Sura, b.Aya)), Ago(b.UpdatedUtc, now), Dev(b.Device)),
                    ["cur"] = _shown.Contains((b.Sura, b.Aya)),
                });
            }
        return JsonSerializer.Serialize(new Dictionary<string, object?> { ["last"] = last, ["list"] = list });
    }

    internal string MarksJsonForTest => MarksJson();

    private static string SafeColor(string c) => System.Text.RegularExpressions.Regex.IsMatch(c ?? "", "^#[0-9a-fA-F]{6}$") ? c! : IbadaLog.BookmarkColors[0];

    /// <summary>أول كلمات الآية (بلا البسملة في أول السورة) للتعرّف عليها في القائمة.</summary>
    internal static string Snippet(Quran q, int sura, int aya, int words = 7)
    {
        var a = q.Page(q.PageOf(sura, aya)).FirstOrDefault(x => x.Sura == sura && x.Aya == aya);
        if (a == null) return "";
        string text = aya == 1 && sura != 1 ? Quran.SplitBasmala(a.Text).Remainder : a.Text;
        var w = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return w.Length <= words ? text : string.Join(' ', w.Take(words)) + " …";
    }

    /// <summary>«الآن»، «قبل دقيقتين»، «أمس»… بالأرقام العربية.</summary>
    internal static string Ago(DateTime utc, DateTime nowUtc)
    {
        var d = nowUtc - utc;
        if (d.TotalMinutes < 1) return "الآن";
        static string N(int n, string one, string two, string few, string many) =>
            n == 1 ? one : n == 2 ? two : n <= 10 ? $"{ArabicDigits(n)} {few}" : $"{ArabicDigits(n)} {many}";
        if (d.TotalMinutes < 60) return "قبل " + N((int)d.TotalMinutes, "دقيقة", "دقيقتين", "دقائق", "دقيقة");
        var localNow = nowUtc.ToLocalTime().Date; var local = utc.ToLocalTime().Date;
        int days = (localNow - local).Days;
        if (days == 0) return "قبل " + N((int)d.TotalHours, "ساعة", "ساعتين", "ساعات", "ساعة");
        if (days == 1) return "أمس";
        if (days < 7) return "قبل " + N(days, "يوم", "يومين", "أيام", "يومًا");
        return ArabicDigits(local.Day) + "/" + ArabicDigits(local.Month) + "/" + ArabicDigits(local.Year);
    }

    private void PushMarks()
    {
        string json = _bmOn ? MarksJson() : "null";
        Exec($"masarMarks({json})");
        HtmlForTest = ReplaceMarked(HtmlForTest, "/*marks*/", $"masarMarks({json});");
    }

    /// <summary>بعد تغيير العلامات: التظليل في الصفحة، واللوحة، والعدد في الشريط.</summary>
    private void RefreshMarks()
    {
        var ids = MarkedAyahs().Where(x => _shown.Contains(x)).Select(x => $"a{x.Item1}_{x.Item2}").ToList();
        Exec($"masarHl({JsonSerializer.Serialize(ids)})");
        HtmlForTest = System.Text.RegularExpressions.Regex.Replace(HtmlForTest, "class=\"a bm", "class=\"a");
        foreach (var id in ids) HtmlForTest = HtmlForTest.Replace($"class=\"a\" id=\"{id}\"", $"class=\"a bm\" id=\"{id}\"").Replace($"class=\"a play\" id=\"{id}\"", $"class=\"a bm play\" id=\"{id}\"");
        PushMarks();
        UpdateBars();
    }

    /// <summary>علامة جديدة على آية، وتصير هي مكان القراءة.</summary>
    internal void AddMark(int sura, int aya)
    {
        var q = _h.Quran();
        if (q == null || _h.Log() is not { } log || !Valid(q, sura, aya)) return;
        MigrateMark();
        log.AddBookmark(sura, aya, _h.Device, DateTime.UtcNow);
        log.SetQuranPage(q.PageOf(sura, aya), DateTime.UtcNow, sura, aya, _h.Device);
        _h.Save();
        _posStamp = log.QuranPageUpdatedUtc;
        _movedSinceRender = true;
        RefreshMarks();
    }

    private void HandleMarksMessage(string[] parts)
    {
        var q = _h.Quran();
        var log = _h.Log();
        string id = parts.Length >= 3 ? parts[2] : "";
        switch (parts[1])
        {
            case "add" when parts.Length == 4 && int.TryParse(parts[2], out int s) && int.TryParse(parts[3], out int a):
                AddMark(s, a);
                break;
            case "go" when q != null && log?.Bookmark(id) is { } b:
                Remember(q.PageOf(b.Sura, b.Aya), b.Sura, b.Aya);
                ShowAt(b.Sura, b.Aya, count: false);
                break;
            case "del" when log != null:
                MigrateMark();
                if (log.DeleteBookmark(id, DateTime.UtcNow)) { _h.Save(); RefreshMarks(); }
                break;
            case "name" when log != null && parts.Length >= 4:
                MigrateMark();
                string name;
                try { name = Uri.UnescapeDataString(string.Join(":", parts.Skip(3))); } catch { name = ""; }
                if (log.RenameBookmark(id, name, _h.Device, DateTime.UtcNow)) { _h.Save(); PushMarks(); }
                break;
            case "last" when q != null:
                OpenAtSaved(q, log);
                break;
            case "close":
                SetMarksPanel(false);
                break;
            case "redraw":
                PushMarks();
                break;
        }
    }

    /// <summary>قائمة الآية: «am:add|listen|copy:س:آ».</summary>
    private void HandleAyahMenu(string[] parts)
    {
        if (parts.Length != 4 || !int.TryParse(parts[2], out int s) || !int.TryParse(parts[3], out int a)) return;
        switch (parts[1])
        {
            case "add": AddMark(s, a); break;
            case "listen" when _h.Audio != null:
                if (_h.Quran() is { } q) Remember(q.PageOf(s, a), s, a);
                SetMuallimBar(true);
                MuallimStartAt(s, a);
                break;
            case "copy": CopyAyah(s, a); break;
        }
    }

    /// <summary>الآية كما في النص (بلا البسملة في أول السورة) ورقمها واسم سورتها.</summary>
    internal static string AyahForCopy(Quran q, int sura, int aya)
    {
        var x = q.Page(q.PageOf(sura, aya)).FirstOrDefault(v => v.Sura == sura && v.Aya == aya);
        if (x == null) return "";
        string text = aya == 1 && sura != 1 ? Quran.SplitBasmala(x.Text).Remainder : x.Text;
        return $"{text} ﴿{ArabicDigits(aya)}﴾\r\n[سورة {q.SuraName(sura)}: {ArabicDigits(aya)}]";
    }

    private void CopyAyah(int sura, int aya)
    {
        if (_h.Quran() is not { } q) return;
        string text = AyahForCopy(q, sura, aya);
        if (text.Length == 0) return;
        if (CopyForTest != null) { CopyForTest(text); return; }
        try { Clipboard.SetText(text); } catch (Exception ex) { Data.Log.Error("quran copy", ex); }
    }

    // =====================================================================
    //  الصفحة
    // =====================================================================

    private const string MarksCss =
        "#mbm{display:none;position:fixed;top:0;right:0;bottom:0;width:372px;z-index:11;overflow-y:auto;box-sizing:border-box;padding:14px 14px 18px;" +
        "background:var(--ui);border-left:1px solid var(--uiline);box-shadow:-6px 0 18px rgba(0,0,0,.18);" +
        "font:13.5px 'Readex Pro','Segoe UI',Tahoma,sans-serif;color:var(--uitext);direction:rtl;text-align:right;line-height:1.45}" +
        "body.hasbar #mbm{top:56px}#mbm.on{display:block}body.bm-pad{padding-right:372px}" +
        "#mbm .ic{flex:none}#mbm .mp-head .mp-av{flex:none}#mbm .mp-head strong{font-weight:600}" +
        ".bm-last .bm-big{font-size:21px;font-weight:600}.bm-last .bm-big small{font-size:13px;font-weight:400;color:var(--uimuted);margin-inline-start:6px}" +
        ".bm-sub{color:var(--uimuted);font-size:12.5px;margin:2px 0 10px}.bm-last .bm-sub:last-child{margin-bottom:0}" +
        ".bm-go{width:100%;height:38px;border:0;border-radius:10px;background:var(--acc);color:var(--accfg);font:600 14px 'Readex Pro','Segoe UI',sans-serif;display:flex;align-items:center;justify-content:center;gap:8px;cursor:pointer}.bm-go:hover{filter:brightness(1.08)}" +
        ".bm-add{width:100%;height:40px;margin-bottom:14px;display:flex;align-items:center;justify-content:center;gap:8px;background:var(--btn);border:1px dashed var(--acc);color:var(--acc);border-radius:12px;font:500 13.5px 'Readex Pro','Segoe UI',sans-serif;cursor:pointer}.bm-add:hover{background:var(--accsoft)}" +
        ".bm-list-h{display:flex;align-items:center;gap:8px;margin:0 4px 8px;font-weight:600;font-size:13px;color:var(--uimuted)}.bm-count{background:var(--accsoft);color:var(--acc);border-radius:9px;padding:0 8px;font-size:12px}" +
        ".bm-list{padding:4px}.bm-row{display:flex;gap:10px;align-items:flex-start;padding:10px;border-radius:10px;cursor:pointer;position:relative}.bm-row+.bm-row{border-top:1px solid var(--uiline)}" +
        ".bm-row:hover,.bm-row.cur{background:var(--accsoft)}.bm-row.cur::before{content:'';position:absolute;right:0;top:10px;bottom:10px;width:3px;border-radius:2px;background:var(--acc)}" +
        ".bm-flag{margin-top:2px}.bm-main{flex:1;min-width:0}.bm-t{display:flex;align-items:center;gap:8px;min-width:0}.bm-t strong{font-weight:600;font-size:14px;white-space:nowrap}" +
        ".bm-name{font-size:11.5px;background:var(--btn);border:1px solid var(--uiline);border-radius:8px;padding:0 7px;color:var(--uitext);white-space:nowrap;overflow:hidden;text-overflow:ellipsis;min-width:0}" +
        ".bm-in{flex:1;min-width:0;font:12.5px 'Readex Pro','Segoe UI',sans-serif;color:var(--uitext);background:var(--btn);border:1px solid var(--acc);border-radius:8px;padding:2px 7px;outline:none}" +
        ".bm-snip{font-family:'AmiriQuranMasar','Amiri Quran',serif;font-size:15px;line-height:1.9;color:var(--uitext);opacity:.9;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}" +
        ".bm-meta{font-size:11.5px;color:var(--uimuted)}" +
        ".bm-act{display:flex;gap:2px;opacity:0}.bm-row:hover .bm-act,.bm-row.cur .bm-act,.bm-act:focus-within{opacity:1}" +
        ".bm-act button{width:28px;height:28px;border:0;border-radius:7px;background:transparent;color:var(--uimuted);display:grid;place-items:center;cursor:pointer}.bm-act button:hover{background:var(--btnh);color:var(--uitext)}" +
        ".bm-empty{text-align:center;padding:22px 16px}.bm-empty-ic{color:var(--acc);margin-bottom:6px}.bm-empty strong{font-weight:600;display:block}.bm-empty p{color:var(--uimuted);font-size:12.5px;margin:6px 0 0;line-height:1.7}" +
        ".amenu{position:absolute;z-index:20;width:250px;background:var(--ui2);border:1px solid var(--uiline);border-radius:12px;box-shadow:0 10px 28px rgba(0,0,0,.25);padding:6px;" +
        "font:13.5px 'Readex Pro','Segoe UI',sans-serif;color:var(--uitext);direction:rtl;text-align:right;line-height:1.45}" +
        ".am-h{font-size:12px;color:var(--uimuted);padding:4px 10px 6px}" +
        ".am-b{width:100%;display:flex;align-items:center;gap:10px;background:transparent;border:0;color:inherit;font:13.5px 'Readex Pro','Segoe UI',sans-serif;padding:9px 10px;border-radius:8px;cursor:pointer;text-align:right}" +
        ".am-b:hover{background:var(--btnh)}.am-b.first{background:var(--accsoft);color:var(--acc);font-weight:600}" +
        "#mq .a.sel{background:var(--hover);box-shadow:0 0 0 2px var(--acc)}" +
        "#mbar,#mplayer,.qfoot{font-family:'Readex Pro','Segoe UI',Tahoma,sans-serif}#mbar{font-size:13px}" +
        "#mplayer button,#mplayer input{font-family:'Readex Pro','Segoe UI',Tahoma,sans-serif}" +
        // نافذة ضيقة: اللوحة فوق النص بعرضها كله بدل أن تعصره
        "@media (max-width:760px){#mbm{width:100%;border-left:0}body.bm-pad{padding-right:0}}";

    /// <summary>رسم اللوحة وقائمة الآية. «window.__qaudio» من الشريط (المصحف المعلم متاح).</summary>
    private const string MarksScript = """
        const MI = {
          flag: '<path d="M7 3h10v18l-5-3.5L7 21z" fill="currentColor" fill-opacity=".18"/>',
          edit: '<path d="M4 20h4L19 9l-4-4L4 16z"/>', del: '<path d="M5 7h14M10 7V4h4v3M7 7l1 13h8l1-13"/>',
          clock: '<circle cx="12" cy="12" r="8"/><path d="M12 8v4l3 2"/>',
          copy: '<rect x="8" y="8" width="12" height="12" rx="2"/><path d="M16 8V5a1 1 0 0 0-1-1H5a1 1 0 0 0-1 1v10a1 1 0 0 0 1 1h3"/>',
        };
        const mico = n => `<svg class="ic" width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">${MI[n] || I[n]}</svg>`;
        const esc = t => String(t == null ? '' : t).replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
        function masarHl(ids) { document.querySelectorAll('#mq .a.bm').forEach(x => x.classList.remove('bm')); ids.forEach(id => { const el = document.getElementById(id); if (el) el.classList.add('bm'); }); }
        function masarMarks(s) {
          const box = document.getElementById('mbm'); if (!box) return;
          if (!s) { box.className = ''; box.innerHTML = ''; document.body.classList.remove('bm-pad'); return; }
          box.className = 'on'; document.body.classList.add('bm-pad');
          const L = s.last;
          const last = `<div class="mp-card bm-last"><h4>${mico('clock')}آخر مكان قرأت فيه</h4><div class="bm-big">${esc(L.t)}${L.page ? ` <small>${esc(L.page)}</small>` : ''}</div>`
            + `<div class="bm-sub">${esc(L.sub)}</div>${L.go ? `<button class="bm-go" data-bm="last">تابع من هنا ${ico('left', 18)}</button>` : ''}</div>`;
          const add = `<button class="bm-add" data-bm="addtop">${ico('plus', 18)}ضع علامة عند الآية الظاهرة</button>`;
          const rows = s.list.map(b => `<div class="bm-row${b.cur ? ' cur' : ''}" data-id="${esc(b.id)}"><span class="bm-flag" style="color:${esc(b.color)}">${mico('flag')}</span>`
            + `<div class="bm-main"><div class="bm-t"><strong>${esc(b.t)}</strong>${b.name ? `<span class="bm-name">${esc(b.name)}</span>` : ''}</div>`
            + `<div class="bm-snip">${esc(b.snip)}</div><div class="bm-meta">${esc(b.meta)}</div></div>`
            + `<div class="bm-act"><button data-bm="rename" title="أعد التسمية">${mico('edit')}</button><button data-bm="del" title="احذف العلامة">${mico('del')}</button></div></div>`).join('');
          const list = s.list.length
            ? `<div class="bm-list-h"><span>علاماتي</span><span class="bm-count">${ar(s.list.length)}</span></div><div class="mp-card bm-list">${rows}</div>`
            : `<div class="mp-card bm-empty"><div class="bm-empty-ic">${mico('flag')}</div><strong>لا علامات بعد</strong><p>اضغط على أي آية واختر «ضع علامة هنا»، أو استعمل الزر أعلاه. تظهر علاماتك هنا وعلى كل أجهزتك.</p></div>`;
          box.innerHTML = `<div class="mp-head"><div class="mp-av">${mico('flag')}</div><div><strong>علامات التوقف</strong><small>تتزامن مع كل أجهزتك ✓</small></div>`
            + `<button class="mp-x" data-bm="close" title="إغلاق">${ico('close', 18)}</button></div>${last}${add}${list}`;
        }
        function renameRow(row) {
          const t = row.querySelector('.bm-t'); if (!t || t.querySelector('.bm-in')) return;
          const chip = t.querySelector('.bm-name'), old = chip ? chip.textContent : '';
          const inp = document.createElement('input'); inp.className = 'bm-in'; inp.maxLength = 40; inp.value = old; inp.placeholder = 'اسم العلامة';
          if (chip) chip.replaceWith(inp); else t.appendChild(inp);
          inp.focus(); inp.select();
          let done = false;
          const save = ok => { if (done) return; done = true; if (ok && inp.value.trim() !== old) post('bm:name:' + row.dataset.id + ':' + encodeURIComponent(inp.value.trim())); else masarMarksRedraw(); };
          inp.addEventListener('keydown', e => { e.stopPropagation(); if (e.key === 'Enter') save(true); else if (e.key === 'Escape') save(false); });
          inp.addEventListener('blur', () => save(true));
          inp.addEventListener('click', e => e.stopPropagation());
        }
        function masarMarksRedraw() { post('bm:redraw'); }
        document.addEventListener('click', e => {
          const box = document.getElementById('mbm');
          if (!box || !box.contains(e.target)) return;
          e.stopPropagation();
          const btn = e.target.closest('[data-bm]'), row = e.target.closest('.bm-row');
          if (btn) {
            const k = btn.dataset.bm;
            if (k === 'addtop') { const a = topAyah(); if (a) post('bm:add:' + a.dataset.s + ':' + a.dataset.a); }
            else if (k === 'rename' && row) renameRow(row);
            else if (k === 'del' && row) post('bm:del:' + row.dataset.id);
            else post('bm:' + k);
            return;
          }
          if (row && !e.target.closest('.bm-in')) post('bm:go:' + row.dataset.id);
        }, true);
        // قائمة الآية
        function closeMenu() { const m = document.getElementById('amenu'); if (m) m.remove(); document.querySelectorAll('#mq .a.sel').forEach(x => x.classList.remove('sel')); }
        function ayahMenu(a, x, y) {
          closeMenu();
          a.classList.add('sel');
          const s = a.dataset.s, n = a.dataset.a, name = (a.closest('#mq') && window.__suraNames && window.__suraNames[s]) || '';
          const m = document.createElement('div'); m.id = 'amenu'; m.className = 'amenu';
          m.innerHTML = `<div class="am-h">${esc(name)} ${ar(n)}</div>`
            + `<button class="am-b first" data-am="add">${mico('flag')}ضع علامة هنا</button>`
            + (window.__qaudio ? `<button class="am-b" data-am="listen">${ico('head', 18)}استمع من هنا (المصحف المعلم)</button>` : '')
            + `<button class="am-b" data-am="copy">${mico('copy')}انسخ الآية</button>`;
          document.body.appendChild(m);
          const r = a.getClientRects(); let box = r[0]; for (const b of r) if (b.top <= y && b.bottom >= y) { box = b; break; }
          const w = m.offsetWidth, h = m.offsetHeight;
          let top = box.bottom + 6; if (top + h > window.innerHeight - 8) top = Math.max(64, box.top - h - 6);
          let left = Math.min(Math.max(12, x - w / 2), window.innerWidth - w - 12);
          m.style.top = (top + window.scrollY) + 'px'; m.style.left = left + 'px';
          m.addEventListener('click', e => { e.stopPropagation(); const b = e.target.closest('[data-am]'); if (b) { post('am:' + b.dataset.am + ':' + s + ':' + n); closeMenu(); } });
        }
        window.addEventListener('keydown', e => { if (e.key === 'Escape') closeMenu(); });
        window.addEventListener('wheel', closeMenu, { passive: true });
        """;
}
