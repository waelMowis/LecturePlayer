using LecturePlayer.Data;
using LecturePlayer.UI;
using LibVLCSharp.Shared;

namespace LecturePlayer;

/// <summary>
/// فحص «📻 القنوات» (LV-01..10): القائمة تأخذ مكان المكتبة أثناء البث وترجع المكتبة بعده،
/// ضغطة واحدة تشغّل، وPageDown/PageUp و⏭ ⏮ تنتقل بين القنوات، والمفضلة و«الأخيرة» والبحث،
/// و«📚 المكتبة» أثناء البث، وصورة القائمة في الثيمات الأربعة وتباين نصوصها.
/// </summary>
internal sealed partial class MainForm
{
    private void RunLivePanelChecks()
    {
        static void Check(bool ok, string what) { if (!ok) throw new Exception("live panel: " + what); }
        static bool Until(Func<bool> c, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (c()) return true; Application.DoEvents(); Thread.Sleep(15); } return c(); }
        static void Pump(int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { Application.DoEvents(); Thread.Sleep(15); } }
        string Eval(string js)
        {
            if (_livePanel == null) return "";
            var t = _livePanel.EvalForTestAsync(js);
            return Until(() => t.IsCompleted, 8_000) && !t.IsFaulted ? t.Result : "";
        }

        string dir = Path.Combine(Path.GetTempPath(), "masar-live-panel");
        Directory.CreateDirectory(dir);
        string wav = Path.Combine(dir, "radio.wav");
        WriteToneWav(wav, 40);
        string url = new Uri(wav).AbsoluteUri;   // المشغّل يفتح البث كعنوان
        string? oldSmoke = M3u.SmokeLocalFile;
        string oldTheme = ThemeManager.Choice;
        var oldRecent = _settings.LiveRecent.ToList();
        var chans = new[]
        {
            new LiveChannel { Id = "smoke:lv1", Name = "إذاعة الفحص الأولى", Url = url, Kind = LiveKind.Radio, Group = "Egypt", Tags = "quran", Favorite = true },
            new LiveChannel { Id = "smoke:lv2", Name = "إذاعة الفحص الثانية", Url = url, Kind = LiveKind.Radio, Group = "Saudi Arabia", Tags = "news", Favorite = true },
            new LiveChannel { Id = "smoke:lv3", Name = "قناة الفحص الثالثة", Url = url, Kind = LiveKind.Radio, Group = "Kuwait", Favorite = true },
        };
        SmokeNoNetwork = true;
        M3u.SmokeLocalFile = url;
        _library.Live.AddRange(chans);
        try
        {
            // LV-01: «بث» يُظهر القنوات مكان المكتبة
            if (_split.Panel2Collapsed) ToggleSidePanel();
            ShowLiveWindow();
            Check(Until(() => _livePanel is { PageReady: true }, 25_000), "LV-01 the page never got ready" + (_livePanel?.Failed == true ? " (WebView2 failed)" : ""));
            Check(LivePanelShown && !_sidePanel.Visible && _activityLive.Active && !_activityExplorer.Active, "LV-01 channels take the library's place");
            _liveTab = "fav"; _liveQuery = ""; _liveView = "main";
            RefreshLivePanel();
            Check(Until(() => Eval("String(document.querySelectorAll('.card[data-k^=\"smoke:lv\"]').length)") == "3", 5_000), "LV-01 favorites listed: " + Eval("String(document.querySelectorAll('.card').length)"));

            // LV-02: ضغطة واحدة تشغّل، والقائمة تبقى، والقناة الشغالة مميزة
            Eval("document.querySelector('.card[data-k=\"smoke:lv2\"]').click(); 'ok'");
            Check(Until(() => _currentLive?.Id == "smoke:lv2" && _mp.State == VLCState.Playing, 20_000), $"LV-02 one click plays ({_currentLive?.Id}, {_mp.State})");
            Check(Until(() => Eval("masarLiveCurrent()") == "smoke:lv2", 5_000) && LivePanelShown, "LV-02 playing card marked, list stays: " + Eval("masarLiveCurrent()"));
            // الحالة تصل الصفحة مع مؤقت الواجهة (4 مرات في الثانية)
            Check(Until(() => Eval("document.querySelector('.card.on .s') ? document.querySelector('.card.on .s').textContent : ''").Contains("يعمل الآن"), 5_000),
                "LV-02 «يعمل الآن»: " + Eval("document.querySelector('.card.on .s') ? document.querySelector('.card.on .s').textContent : ''") + " / " + LiveCurState());
            Check(_settings.LiveRecent.Count > 0 && _settings.LiveRecent[0].Id == "smoke:lv2", "LV-02 remembered in «الأخيرة»");

            // LV-03: ⏭/PageDown = التالية، ⏮/PageUp = السابقة (في ترتيب المفضلة)
            var favs = LiveFavorites;
            int at = favs.FindIndex(c => c.Id == "smoke:lv2");
            string next = favs[(at + 1) % favs.Count].Id;
            PlayNext(false);
            Check(Until(() => _currentLive?.Id == next, 10_000), $"LV-03 next channel ({_currentLive?.Id} ≠ {next})");
            PlayPrevious();
            Check(Until(() => _currentLive?.Id == "smoke:lv2", 10_000), "LV-03 previous channel: " + _currentLive?.Id);
            Eval("document.dispatchEvent(new KeyboardEvent('keydown', { key: 'PageDown', bubbles: true })); 'ok'");
            Check(Until(() => _currentLive?.Id == next, 10_000), "LV-03 PageDown inside the list: " + _currentLive?.Id);
            Check(Until(() => _mp.State == VLCState.Playing, 20_000), "LV-03 radio plays after switching: " + _mp.State);

            // LV-04: ☆ في القائمة يغيّر المفضلة ويُحفظ
            Eval("document.querySelector('.card[data-k=\"smoke:lv3\"] [data-a=\"fav\"]').click(); 'ok'");
            Check(Until(() => !chans[2].Favorite, 5_000) && _library.Live.Contains(chans[2]), "LV-04 unfavorite");
            Check(Until(() => Eval("String(document.querySelectorAll('.card[data-k^=\"smoke:lv\"]').length)") == "2", 5_000), "LV-04 list refreshed");
            ToggleLiveFavorite(chans[2]);
            Check(chans[2].Favorite, "LV-04 favorite again");

            // LV-05: البحث في القائمة (قنواتك أولًا) وEsc يمسحه
            Eval("const q=document.getElementById('q'); q.focus(); q.value='الثالثة'; q.dispatchEvent(new Event('input',{bubbles:true})); 'ok'");
            Check(Until(() => _liveQuery == "الثالثة" && Eval("String(document.querySelectorAll('.card').length)") == "1", 5_000), "LV-05 search: " + Eval("String(document.querySelectorAll('.card').length)"));
            Check(Eval("document.querySelector('.card mark') ? document.querySelector('.card mark').textContent : ''") == "الثالثة", "LV-05 match highlighted");
            Eval("document.getElementById('q').dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true})); 'ok'");
            Check(Until(() => _liveQuery.Length == 0, 5_000), "LV-05 Esc clears the search");

            // LV-06: «📚 المكتبة» أثناء البث: المكتبة ترجع والبث مستمر، و«بث» يرجّع القنوات
            Eval("document.querySelector('[data-a=\"library\"]').click(); 'ok'");
            Check(Until(() => !LivePanelShown && _sidePanel.Visible, 5_000) && _currentLive != null && _activityExplorer.Active, "LV-06 library peek keeps the radio");
            ShowLiveWindow();
            Check(Until(() => LivePanelShown && !_sidePanel.Visible, 5_000), "LV-06 «بث» brings the channels back");

            // LV-07: «كل القنوات» (الإدارة) ورجوع
            Eval("document.querySelector('[data-a=\"all\"]').click(); 'ok'");
            Check(Until(() => _liveView == "all" && Eval("document.querySelector('.ttl').textContent") == "كل القنوات", 5_000), "LV-07 all channels view");
            Eval("document.querySelector('[data-kind=\"tv\"]').click(); 'ok'");
            Check(Until(() => Eval("String(document.querySelectorAll('.card[data-k^=\"preset:\"]').length)") == LivePresets.Tv.Count.ToString(), 5_000), "LV-07 official TV presets listed");
            Eval("document.querySelector('[data-a=\"back\"]').click(); 'ok'");
            Check(Until(() => _liveView == "main", 5_000), "LV-07 back");

            // LV-08: مستخدم جديد بلا مفضلة: «مقترحة» ورسالة تشرح ☆
            var favIds = _library.Live.Where(c => c.Favorite).Select(c => c.Id).ToHashSet();
            foreach (var c in _library.Live) c.Favorite = false;
            _liveTab = "sug";
            RefreshLivePanel();
            Check(Until(() => Eval("document.querySelector('.tipbox') ? document.querySelector('.tipbox').textContent : ''").Contains("مفضلتك فارغة"), 5_000), "LV-08 empty favorites tip");
            Check(Eval("String(document.querySelectorAll('.card[data-k^=\"preset:\"]').length)") == LivePresets.Tv.Count.ToString(), "LV-08 suggestions include the official live TV");
            foreach (var c in _library.Live) c.Favorite = favIds.Contains(c.Id);
            _liveTab = "fav";
            RefreshLivePanel();

            // LV-09: الثيمات الأربعة: الصفحة تأخذ الثيم، والتباين سليم، وصورة لكل ثيم
            foreach (var p in Palette.All)
            {
                ThemeManager.Apply(p.Key);
                Pump(400);
                Check(Until(() => Eval("document.documentElement.dataset.theme") == p.Key, 5_000), "LV-09 theme on the page: " + p.Key);
                Until(() => _mp.State == VLCState.Playing, 5_000);
                Pump(300);
                SaveSmokeShot(this, "live-panel-" + p.Key);
                var bad = WebContrastProblems().Where(x => x.StartsWith("livepanel.html", StringComparison.Ordinal)).ToList();
                Check(bad.Count == 0, "LV-09 contrast in " + p.Key + ": " + string.Join("؛ ", bad.Take(8)));
            }
            ThemeManager.Apply(oldTheme);

            // LV-10: إيقاف البث يرجّع المكتبة مكانها
            int tab = _tabs.FindIndex(t => t.Kind == WorkTab.LiveKind);
            if (tab >= 0) CloseTab(tab); else GoHome();
            Check(Until(() => _currentLive == null && !LivePanelShown && _sidePanel.Visible, 10_000), "LV-10 library back after the radio stops");
            Check(LiveRadioCachingMs < 8000, "LV-10 radio starts faster than TV");
        }
        finally
        {
            try { if (_currentLive != null) { int i = _tabs.FindIndex(t => t.Kind == WorkTab.LiveKind); if (i >= 0) CloseTab(i); else GoHome(); } } catch { }
            ThemeManager.Apply(oldTheme);
            foreach (var c in chans) _library.Live.Remove(c);
            _settings.LiveRecent.Clear();
            _settings.LiveRecent.AddRange(oldRecent);
            SmokeNoNetwork = false;
            M3u.SmokeLocalFile = oldSmoke;
            _liveView = "main"; _liveQuery = ""; _liveTab = "";
            SyncLivePanel();
        }
        Console.WriteLine("SMOKE live panel: ok");
    }
}
