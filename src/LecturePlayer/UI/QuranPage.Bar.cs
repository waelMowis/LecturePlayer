using System.Diagnostics;
using System.Text.Json;
using LecturePlayer.Data;

namespace LecturePlayer.UI;

/// <summary>
/// الشريط العلوي للمصحف: سطر واحد داخل الصفحة (HTML) من اليمين إلى اليسار، بأيقونات خطية، ويتلوّن مع الفاتح/الغامق.
/// الضغطات ترسل «nav:…» وحالته JSON من C# (<see cref="BarJson"/>).
/// </summary>
internal sealed partial class QuranPage
{
    /// <summary>نص علامة «وقفت هنا» (سورة وآية) أو null.</summary>
    private string? MarkText() =>
        _h.Log() is { MarkSura: > 0 } log && _h.Quran() is { } q ? $"{q.SuraName(log.MarkSura)} {log.MarkAya}" : null;

    private string BarJson()
    {
        var q = _h.Quran();
        var o = new Dictionary<string, object?>
        {
            ["suras"] = q?.Suras.Select(s => $"{s.Index}. {s.Name}").ToArray() ?? Array.Empty<string>(),
            ["sura"] = _suraShown,
            ["page"] = _page,
            ["pages"] = q?.PageCount ?? 604,
            ["mode"] = SuraMode ? "sura" : "page",
            ["canPrev"] = SuraMode ? _suraShown > 1 : _page > 1,
            ["canNext"] = q != null && (SuraMode ? _suraShown < q.Suras.Count : _page < q.PageCount),
            ["scrolling"] = _scrolling,
            ["speed"] = _h.Settings().QuranScrollSpeed,
            ["mark"] = MarkText(),
            ["light"] = Light,
            ["audio"] = _h.Audio != null,
            ["muallim"] = _mOn,
            ["bmcount"] = MarkCount,
            ["marksOn"] = _bmOn,
        };
        return JsonSerializer.Serialize(o);
    }

    internal string BarJsonForTest => BarJson();

    /// <summary>«nav:prev|next|sura:ن|page:ن|mode:page|sura|scroll|slower|faster|mark|theme|muallim|site|tanzil».</summary>
    private void HandleNav(string[] parts)
    {
        int arg = parts.Length >= 3 && int.TryParse(parts[2], out int v) ? v : int.MinValue;
        switch (parts[1])
        {
            case "prev": if (SuraMode) GoSura(_suraShown - 1); else Go(_page - 1); break;
            case "next": if (SuraMode) GoSura(_suraShown + 1); else Go(_page + 1); break;
            case "sura" when arg >= 1: GoSura(arg); break;
            case "page" when arg >= 1: GoPage(arg); break;
            case "mode" when parts.Length >= 3 && parts[2] is "page" or "sura": SetMode(parts[2]); break;
            case "scroll": SetScrolling(!_scrolling); break;
            case "slower": SetSpeed(_h.Settings().QuranScrollSpeed - 4); break;
            case "faster": SetSpeed(_h.Settings().QuranScrollSpeed + 4); break;
            case "mark": GoToMark(); break;
            case "marks": SetMarksPanel(!_bmOn); break;
            case "theme": ToggleTheme(); break;
            case "muallim": SetMuallimBar(!_mOn); break;
            case "site": Open(Quran.SurahQuranUrl(_suraShown)); break;
            case "tanzil": Open(Quran.TanzilUrl); break;
        }
    }

    internal void NavForTest(string msg) => HandleMessage("nav:" + msg);

    private static void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception ex) { Data.Log.Error("quran open", ex); }
    }

    /// <summary>أيقونات خطية (SVG) تأخذ لون النص.</summary>
    private const string Icons = """
        const I = {
          right: '<path d="M9 6l6 6-6 6"/>', left: '<path d="M15 6l-6 6 6 6"/>',
          play: '<path d="M8 5.5v13l11-6.5z" fill="currentColor"/>', pause: '<path d="M8 5v14M16 5v14" stroke-width="3"/>',
          head: '<path d="M4 16v-4a8 8 0 0 1 16 0v4"/><rect x="3" y="14" width="5" height="7" rx="2"/><rect x="16" y="14" width="5" height="7" rx="2"/>',
          sun: '<circle cx="12" cy="12" r="4"/><path d="M12 2v2M12 20v2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M2 12h2M20 12h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4"/>',
          moon: '<path d="M20 14.5A8 8 0 1 1 9.5 4a6.5 6.5 0 0 0 10.5 10.5z"/>',
          mark: '<path d="M7 3h10v18l-5-3.5L7 21z"/>',
          down: '<path d="M12 4v15M6 13l6 6 6-6"/>',
          minus: '<path d="M6 12h12"/>', plus: '<path d="M12 6v12M6 12h12"/>',
          close: '<path d="M6 6l12 12M18 6L6 18"/>',
          vol: '<path d="M4 9.5h3.5L12 5v14l-4.5-4.5H4z"/><path d="M15.5 9a4 4 0 0 1 0 6M18 6.5a7.5 7.5 0 0 1 0 11"/>',
          mute: '<path d="M4 9.5h3.5L12 5v14l-4.5-4.5H4z"/><path d="M16 9.5l5 5M21 9.5l-5 5"/>',
          save: '<path d="M12 4v11M7 10l5 5 5-5M5 20h14"/>',
          book: '<path d="M4 4.5A1.5 1.5 0 0 1 5.5 3H20v15H5.5A1.5 1.5 0 0 0 4 19.5z"/><path d="M4 19.5A1.5 1.5 0 0 0 5.5 21H20"/>',
          scroll: '<path d="M6 3h12v18H6z"/><path d="M9 8h6M9 12h6M9 16h4"/>',
        };
        const ico = (n, s) => `<svg class="ic" width="${s || 18}" height="${s || 18}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">${I[n]}</svg>`;
        const ar = n => String(n).replace(/\d/g, d => '٠١٢٣٤٥٦٧٨٩'[d]);
        """;

    /// <summary>ألوان الواجهة حول المصحف (الشريط واللوحة) في الغامق والفاتح.</summary>
    private const string BarCss =
        ":root{--ui:#1f1f23;--ui2:#26262b;--uiline:#34343a;--btn:#2c2c32;--btnh:#38383f;--uitext:#ececec;--uimuted:#9b9ba3;--acc:#d9a441;--accfg:#1d1a14;--accsoft:rgba(217,164,65,.16);--shadow:0 1px 0 rgba(255,255,255,.03),0 6px 18px rgba(0,0,0,.35)}" +
        "html.light{--ui:#f7f3ea;--ui2:#fffdf8;--uiline:#e4dccb;--btn:#ffffff;--btnh:#f1eadb;--uitext:#2b2620;--uimuted:#7a7064;--acc:#a8741f;--accfg:#ffffff;--accsoft:rgba(168,116,31,.12);--shadow:0 1px 0 rgba(0,0,0,.02),0 4px 14px rgba(80,60,20,.10)}" +
        "body.hasbar{padding-top:64px}html{scroll-padding-top:80px}" +
        "#mbar{display:none}body.hasbar #mbar{display:flex}" +
        "#mbar{position:fixed;top:0;left:0;right:0;height:56px;z-index:10;align-items:center;gap:10px;padding:0 16px;background:var(--ui);border-bottom:1px solid var(--uiline);box-shadow:var(--shadow);" +
        "font:13.5px 'Segoe UI',Tahoma,sans-serif;color:var(--uitext);direction:rtl;line-height:1;white-space:nowrap}" +
        "#mbar .grp{display:flex;align-items:center;background:var(--btn);border:1px solid var(--uiline);border-radius:10px;height:36px;overflow:hidden}" +
        "#mbar .grp>*+*{border-right:1px solid var(--uiline)}" +
        "#mbar button,#mbar select,#mbar input{font:inherit;color:inherit;background:transparent;border:0;height:100%;outline:none}" +
        "#mbar button{display:inline-flex;align-items:center;gap:6px;padding:0 11px;cursor:pointer}#mbar button:hover{background:var(--btnh)}" +
        "#mbar button:disabled{opacity:.35;cursor:default;background:transparent}" +
        "#mbar button.on{background:var(--acc);color:var(--accfg);font-weight:600}" +
        "#mbar .ib{width:36px;justify-content:center;padding:0}" +
        "#mbar select{padding:0 12px 0 8px;min-width:150px;cursor:pointer;font-weight:600}#mbar select option{background:var(--ui2);color:var(--uitext)}" +
        "#mbar .pg{display:flex;align-items:center;gap:6px;padding:0 10px;color:var(--uimuted)}" +
        "#mbar input{width:46px;text-align:center;color:var(--uitext);font-weight:600;-moz-appearance:textfield}#mbar input::-webkit-inner-spin-button{-webkit-appearance:none}" +
        "#mbar .sp{flex:1}" +
        "#mbar .spd{min-width:34px;text-align:center;color:var(--uimuted);font-variant-numeric:tabular-nums}" +
        "#mbar .mk{max-width:220px;overflow:hidden;text-overflow:ellipsis}" +
        "#mbar .acc{background:var(--acc);border-color:var(--acc);color:var(--accfg);font-weight:600}#mbar .acc button:hover{background:transparent;filter:brightness(1.08)}" +
        "#mbar .acc.off{background:var(--btn);border-color:var(--uiline);color:var(--uitext);font-weight:400}" +
        ".qfoot{margin:40px 0 0;padding-top:12px;border-top:1px solid var(--rule);font:12px 'Segoe UI',sans-serif;color:var(--muted);text-align:center;line-height:1.8}" +
        ".qfoot span{cursor:pointer}.qfoot span:hover{text-decoration:underline}" +
        "#mbar .grp{flex-shrink:0}#mbar .grp.mkg{flex-shrink:1;min-width:0}" +
        "#mbar .bmc{background:var(--accfg);color:var(--acc);border-radius:9px;padding:1px 7px;font-size:12px;line-height:1.3}" +
        "#mbar .acc.open{box-shadow:0 0 0 2px var(--accsoft)}" +
        "@media (max-width:1320px){#mbar .lbl{display:none}#mbar{gap:8px;padding:0 12px}}" +
        "@media (max-width:1060px){#mbar .mkg{display:none}#mbar select{min-width:120px}}";

    /// <summary>يرسم الشريط من حالته ويرسل ضغطاته.</summary>
    private const string BarScript = Icons + """
        function masarBar(b) {
          const bar = document.getElementById('mbar'); if (!bar || !b) return;
          window.__qaudio = !!b.audio; window.__suraNames = [''].concat(b.suras.map(x => String(x).replace(/^\d+\.\s*/, '')));
          const page = b.mode === 'page';
          const sel = '<select data-nav="sura" title="السورة">' + b.suras.map((n, i) => `<option value="${i + 1}"${i + 1 === b.sura ? ' selected' : ''}>${n}</option>`).join('') + '</select>';
          bar.innerHTML = `
            <div class="grp">${sel}</div>
            <div class="grp">
              <button data-nav="prev" ${b.canPrev ? '' : 'disabled'} title="${page ? 'الصفحة السابقة' : 'السورة السابقة'}">${ico('right')}<span class="lbl">${page ? 'السابقة' : 'السورة السابقة'}</span></button>
              <button data-nav="next" ${b.canNext ? '' : 'disabled'} title="${page ? 'الصفحة التالية' : 'السورة التالية'}"><span class="lbl">${page ? 'التالية' : 'السورة التالية'}</span>${ico('left')}</button>
            </div>
            <div class="grp"><span class="pg">صفحة<input id="pgbox" type="text" inputmode="numeric" value="${b.page}" title="اكتب رقم الصفحة ثم Enter"></span></div>
            <div class="grp">
              <button data-nav="mode:page" class="${page ? 'on' : ''}">${ico('book', 16)}بالصفحات</button>
              <button data-nav="mode:sura" class="${page ? '' : 'on'}">السورة كاملة</button>
            </div>
            <span class="sp"></span>
            <div class="grp acc${b.marksOn ? ' open' : ''}"><button data-nav="marks" title="علامات التوقف: آخر مكان قرأت فيه وعلاماتك على كل أجهزتك">${ico('mark', 16)}<span class="lbl">العلامات</span>${b.bmcount ? `<span class="bmc">${ar(b.bmcount)}</span>` : ''}</button></div>
            <div class="grp">
              <button data-nav="scroll" class="${b.scrolling ? 'on' : ''}" title="تمرير تلقائي">${ico(b.scrolling ? 'pause' : 'scroll', 16)}<span class="lbl">${b.scrolling ? 'إيقاف التمرير' : 'تمرير تلقائي'}</span></button>
              <button data-nav="slower" class="ib" title="أبطأ">${ico('minus', 16)}</button>
              <span class="spd" title="سرعة التمرير">${ar(b.speed)}</span>
              <button data-nav="faster" class="ib" title="أسرع">${ico('plus', 16)}</button>
            </div>
            <div class="grp"><button data-nav="theme" class="ib" title="${b.light ? 'الوضع الغامق' : 'الوضع الفاتح'}">${ico(b.light ? 'moon' : 'sun')}</button></div>
            ${b.audio ? `<div class="grp acc${b.muallim ? '' : ' off'}"><button data-nav="muallim" title="المصحف المعلم: الشيخ الحصري">${ico('head')}المصحف المعلم</button></div>` : ''}`;
          const box = document.getElementById('pgbox');
          const go = () => { const v = parseInt(String(box.value).replace(/[٠-٩]/g, d => '٠١٢٣٤٥٦٧٨٩'.indexOf(d)), 10); if (v >= 1 && v <= b.pages && v !== b.page) post('nav:page:' + v); else box.value = b.page; };
          box.addEventListener('keydown', e => { e.stopPropagation(); if (e.key === 'Enter') { box.blur(); } });
          box.addEventListener('change', go);
          box.addEventListener('focus', () => box.select());
          bar.querySelector('select').addEventListener('change', e => post('nav:sura:' + e.target.value));
        }
        document.addEventListener('click', e => {
          const b = e.target.closest('#mbar button[data-nav], .qfoot [data-nav]');
          if (b) { e.stopPropagation(); if (!b.disabled) post('nav:' + b.dataset.nav); }
        }, true);
        """;
}
