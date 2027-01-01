using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// فحص «أسعار الصرف» (FX-R01..): البند في «الأدوات»، وقراءة المصدرين، والبديل عند تعطل الأول، والعمل دون إنترنت،
/// وحفظ العملة المفضلة والمثبّتة، والتصميم في الثيمات الأربعة. الأسعار هنا ثابتة (لا شبكة)، والمصدر الحقيقي يُجرَّب تقريرًا فقط.
/// </summary>
internal sealed partial class MainForm
{
    private void RunCurrencyChecks()
    {
        static void Check(bool ok, string what) { if (!ok) Console.WriteLine("SOFTFAIL " + "exchange rates: " + what); }
        static bool Until(Func<bool> c, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (c()) return true; Application.DoEvents(); Thread.Sleep(15); } return c(); }
        static void Pump(int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { Application.DoEvents(); Thread.Sleep(15); } }
        static string Unq(string json) => json.Length >= 2 && json[0] == '"' ? System.Text.Json.JsonSerializer.Deserialize<string>(json) ?? "" : json;
        string Eval(string js)
        {
            if (_xrForm is not { } f) return "";
            var t = f.EvalForTestAsync(js);
            return Until(() => t.IsCompleted, 8_000) && !t.IsFaulted ? Unq(t.Result) : "";
        }
        void Refresh() { Until(() => !_xrBusy, 20_000); var t = RefreshCurrencyAsync(); Check(Until(() => t.IsCompleted, 20_000), "refresh finished"); }

        const string live = "{\"data\":{\"currency\":\"USD\",\"rates\":{\"SAR\":\"3.7506\",\"EGP\":\"50.1234\",\"AED\":\"3.6726\",\"KWD\":\"0.3068\",\"EUR\":\"0.8547\",\"GBP\":\"0.7481\",\"QAR\":\"3.64\",\"BHD\":\"0.377\",\"OMR\":\"0.3845\",\"JOD\":\"0.709\",\"IQD\":\"1310\",\"LBP\":\"89500\",\"YER\":\"238.5\",\"SDG\":\"601.5\",\"LYD\":\"5.42\",\"TND\":\"2.92\",\"DZD\":\"130.1\",\"MAD\":\"9.15\",\"TRY\":\"42.8\",\"CHF\":\"0.795\",\"CAD\":\"1.375\",\"JPY\":\"156.2\",\"CNY\":\"7.03\",\"INR\":\"89.9\",\"BTC\":\"0.00001\"}}}";
        string moved = live.Replace("50.1234", "50.6246");
        string daily = "{\"date\":\"2026-12-21\",\"usd\":{\"sar\":3.75,\"egp\":50.2,\"aed\":3.6725,\"kwd\":0.3069,\"eur\":0.855,\"gbp\":0.748,\"qar\":3.64,\"bhd\":0.376,\"omr\":0.3845,\"jod\":0.709,\"iqd\":1310,\"lbp\":89500,\"yer\":238.5,\"sdg\":601.5,\"lyd\":5.42,\"tnd\":2.92,\"dzd\":130.1,\"mad\":9.15,\"try\":42.8,\"chf\":0.795,\"cad\":1.375,\"jpy\":156.2}}";
        string oldTheme = ThemeManager.Choice;
        var (oBase, oFrom, oTo, oAmount, oPins) = (_settings.CurrencyBase, _settings.CurrencyFrom, _settings.CurrencyTo, _settings.CurrencyAmount, _settings.CurrencyPins);
        var oldFetch = ExchangeRates.FetchForTest;
        string answer = live;
        try
        {
            // ---------------- FX-R01: البند في «الأدوات» ----------------
            var tools = _menu.Items.OfType<ToolStripMenuItem>().FirstOrDefault(x => x.Text == "الأدوات");
            Check(tools != null && tools.DropDownItems.OfType<ToolStripMenuItem>().Any(x => (x.Text ?? "").Contains("أسعار الصرف")), "FX-R01 tools menu item");

            // ---------------- FX-R02: قراءة المصدرين، ورفض رد ناقص أو غير معقول، والبديل عند تعطل الأول ----------------
            var a = ExchangeRates.ParseLive(live);
            Check(a.Rates["SAR"] == 3.7506 && a.Rates["USD"] == 1 && !a.Rates.ContainsKey("BTC") && a.From == ExchangeRates.Source.Live, "FX-R02 live parsed");
            var b = ExchangeRates.ParseDaily(daily);
            Check(b.Rates["EGP"] == 50.2 && b.Day == "2026-12-21" && b.From == ExchangeRates.Source.Daily, "FX-R02 daily parsed");
            bool refused = false;
            try { ExchangeRates.ParseLive(live.Replace("3.7506", "0.02")); } catch (InvalidDataException) { refused = true; }
            Check(refused, "FX-R02 absurd rates refused");
            var asked = new List<string>();
            ExchangeRates.FetchForTest = url => { asked.Add(url); return url == ExchangeRates.DailyUrls[1] ? Task.FromResult(daily) : Task.FromException<string>(new HttpRequestException("down")); };
            var fb = Task.Run(ExchangeRates.FetchAsync);
            Check(Until(() => fb.IsCompleted, 10_000) && fb.Result?.From == ExchangeRates.Source.Daily && asked.Count == 3, "FX-R02 falls back to the daily mirror");

            // ---------------- FX-R03: أول فتح (تثبيت جديد): عملة البلد، والأسعار تصل ----------------
            try { File.Delete(ExchangeRates.CachePath); } catch { }
            (_settings.CurrencyBase, _settings.CurrencyFrom, _settings.CurrencyTo, _settings.CurrencyAmount) = (null, null, null, "1");
            _settings.CurrencyPins = new AppSettings().CurrencyPins;
            Check(ExchangeRates.Known(XrBase) && _settings.CurrencyPins.Count > 0, "FX-R03 defaults for a fresh install");
            _settings.CurrencyBase = "SAR";
            ExchangeRates.FetchForTest = _ => answer.Length == 0 ? Task.FromException<string>(new HttpRequestException("offline")) : Task.FromResult(answer);
            ShowCurrency();
            Check(Until(() => _xrForm is { PageReady: true } && _xrRates != null, 30_000), "FX-R03 page ready");
            Check(Until(() => Eval("document.querySelector('.row[data-c=USD] .v')?.innerText || ''") == "3.7506", 8_000), "FX-R03 dollar in riyals: " + Eval("document.querySelector('.row[data-c=USD] .v')?.innerText || ''"));
            Check(Eval("document.getElementById('live').className").Contains("live-on") && Eval("document.querySelector('.row[data-c=SAR]') ? 'y' : 'n'") == "n", "FX-R03 live badge, base not listed");

            // ---------------- FX-R04: التحديث يغيّر السعر ويُظهر الحركة ----------------
            answer = moved;
            Refresh();
            Check(Until(() => Eval("document.querySelector('.row[data-c=EGP] .ch')?.className || ''").Contains("down"), 5_000), "FX-R04 pound fell against the riyal");

            // ---------------- FX-R05: العملة المفضلة والنجمة والمبلغ تُحفظ ----------------
            Eval("(()=>{const s=document.getElementById('base');s.value='EGP';s.dispatchEvent(new Event('change',{bubbles:true}));})(); 'ok'");
            Check(Until(() => _settings.CurrencyBase == "EGP", 3_000), "FX-R05 favourite currency saved");
            Check(Until(() => Eval("document.querySelector('.row[data-c=USD] .v')?.innerText || ''") == "50.6246", 3_000), "FX-R05 list recalculated");
            Eval("document.querySelector('[data-star=TRY]').click(); 'ok'");
            Check(Until(() => _settings.CurrencyPins.Contains("TRY"), 3_000), "FX-R05 star saved");
            Eval("(()=>{const s=document.getElementById('amt');s.focus();s.value='٢٥٠';s.dispatchEvent(new Event('input',{bubbles:true}));s.dispatchEvent(new Event('change',{bubbles:true}));s.blur();})(); 'ok'");
            Check(Until(() => _settings.CurrencyAmount == "250", 3_000), "FX-R05 Arabic digits amount");
            Eval("(()=>{const s=document.getElementById('base');s.value='SAR';s.dispatchEvent(new Event('change',{bubbles:true}));})(); 'ok'");
            Check(Until(() => _settings.CurrencyBase == "SAR", 3_000), "FX-R05 back to the riyal");

            // ---------------- FX-R06: التصميم في الثيمات الأربعة: تباين ولقطة ----------------
            foreach (var p in Palette.All)
            {
                ThemeManager.Apply(p.Key);
                Check(Until(() => Eval("document.documentElement.dataset.theme") == p.Key, 5_000), "FX-R06 theme " + p.Key);
                Pump(400);
                var bad = WebContrastProblems().Where(x => x.StartsWith("currency.html", StringComparison.Ordinal)).ToList();
                Check(bad.Count == 0, $"FX-R06 contrast in {p.Key}: " + string.Join("؛ ", bad.Take(8)));
                SaveSmokeShot(_xrForm!, "currency-" + p.Key);
            }
            ThemeManager.Apply(oldTheme);

            // ---------------- FX-R07: انقطع الإنترنت: آخر أسعار تبقى ومعها وقتها، وتُفتح بها النافذة ----------------
            answer = "";
            Refresh();
            Check(Until(() => Eval("document.getElementById('live').className").Contains("saved"), 5_000) && Eval("document.getElementById('live').innerText").Contains("لا يوجد اتصال"), "FX-R07 offline is said plainly");
            Check(ExchangeRates.Load()?.Rates["EGP"] == 50.6246, "FX-R07 last rates kept on disk");
            _xrForm!.Close();
            Pump(200);
            Check(_xrForm == null && _xrTimer is { Enabled: false }, "FX-R07 no polling after closing");

            // تقرير فقط: هل يرد المصدر الحقيقي من جهاز الفحص، وأي عملة ليست فيه
            ExchangeRates.FetchForTest = null;
            var real = Task.Run(ExchangeRates.FetchAsync);
            if (Until(() => real.IsCompleted, 60_000) && real.Result is { } x)
                Console.WriteLine($"SMOKE fx source {x.From}: {x.Rates.Count} currencies | missing: {string.Join(",", ExchangeRates.All.Where(c => !x.Rates.ContainsKey(c.Code)).Select(c => c.Code))} | " +
                    string.Join(" ", x.Rates.Select(k => k.Key + "=" + k.Value)));
            else Console.WriteLine("SMOKE fx source: no answer from this machine");
        }
        finally
        {
            ExchangeRates.FetchForTest = oldFetch;
            (_settings.CurrencyBase, _settings.CurrencyFrom, _settings.CurrencyTo, _settings.CurrencyAmount, _settings.CurrencyPins) = (oBase, oFrom, oTo, oAmount, oPins);
            SaveSettings();
            if (ThemeManager.Choice != oldTheme) ThemeManager.Apply(oldTheme);
            if (_xrForm is { } f) { f.Close(); Pump(200); }
        }
    }
}
