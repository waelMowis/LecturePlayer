using LecturePlayer.Data;
using LecturePlayer.UI;
using LibVLCSharp.Shared;

namespace LecturePlayer;

/// <summary>
/// فحص «📻 القنوات» (LV-01..17): القائمة تأخذ مكان المكتبة أثناء البث وترجع المكتبة بعده،
/// ضغطة واحدة تشغّل، وPageDown/PageUp و⏭ ⏮ تنتقل بين القنوات، والمفضلة و«الأخيرة» والبحث،
/// و«📚 المكتبة» أثناء البث، وصورة القائمة في الثيمات الأربعة وتباين نصوصها.
/// </summary>
internal sealed partial class MainForm
{
    private void RunLivePanelChecks()
    {
        static void Check(bool ok, string what) { if (!ok) Console.WriteLine("SOFTFAIL " + "live panel: " + what); }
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
            _liveTab = "fav"; _liveQuery = ""; _liveKind = "";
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

            // LV-07: «🌍 كل القنوات» بالبلد والتصنيف، وفلتر النوع في كل التبويبات
            _liveCountry = ""; _liveGenre = "";
            Eval("document.querySelector('[data-tab=\"all\"]').click(); 'ok'");
            Check(Until(() => _liveTab == "all" && Eval("String(!!document.getElementById('country') && !!document.getElementById('genre'))") == "true", 5_000), "LV-07 all tab with country and genre");
            Eval("document.querySelector('[data-kind=\"tv\"]').click(); 'ok'");
            Check(Until(() => _liveKind == "tv" && Eval("String(document.querySelectorAll('.card[data-k^=\"preset:\"]').length)") == LivePresets.Tv.Count.ToString(), 5_000), "LV-07 official TV presets listed");
            Eval("const g=document.getElementById('genre'); g.value='news'; g.dispatchEvent(new Event('change',{bubbles:true})); 'ok'");
            int news = LivePresets.Tv.Count(c => (c.Tags ?? "").Contains("أخبار") || (c.Group ?? "").Contains("أخبار"));
            Check(Until(() => _liveGenre == "news" && Eval("String(document.querySelectorAll('.card').length)") == news.ToString(), 5_000), "LV-07 genre filter: " + Eval("String(document.querySelectorAll('.card').length)") + " ≠ " + news);
            Eval("const c=document.getElementById('country'); c.value='EG'; c.dispatchEvent(new Event('change',{bubbles:true})); 'ok'");
            Check(Until(() => _liveCountry == "EG" && Eval("Array.from(document.querySelectorAll('.card')).map(x=>x.dataset.k).join()") == "preset:alqahera", 5_000), "LV-07 country filter: " + Eval("Array.from(document.querySelectorAll('.card')).map(x=>x.dataset.k).join()"));
            _liveCountry = ""; _liveGenre = "";
            Eval("document.querySelector('[data-tab=\"fav\"]').click(); 'ok'");
            Check(Until(() => _liveTab == "fav" && Eval("String(document.querySelectorAll('.card[data-k^=\"smoke:lv\"]').length)") == "0", 5_000), "LV-07 TV filter hides the radio favorites");
            Eval("document.querySelector('[data-kind=\"radio\"]').click(); 'ok'");
            Check(Until(() => _liveKind == "radio" && Eval("String(document.querySelectorAll('.card[data-k^=\"smoke:lv\"]').length)") == "3", 5_000), "LV-07 radio filter");
            Eval("document.querySelector('[data-kind=\"\"]').click(); 'ok'");
            Check(Until(() => _liveKind == "", 5_000), "LV-07 back to all kinds");
            Check(Eval("String(!!document.querySelector('[data-a=\"addlink\"]') && !!document.querySelector('[data-a=\"import\"]'))") == "true", "LV-07 add buttons always at the bottom");

            // LV-08: مستخدم جديد بلا مفضلة: يفتح على «كل القنوات» ورسالة تشرح ☆
            var favIds = _library.Live.Where(c => c.Favorite).Select(c => c.Id).ToHashSet();
            foreach (var c in _library.Live) c.Favorite = false;
            _liveTab = "all";
            RefreshLivePanel();
            Check(Until(() => Eval("document.querySelector('.tipbox') ? document.querySelector('.tipbox').textContent : ''").Contains("مفضلتك فارغة"), 5_000), "LV-08 empty favorites tip");
            Check(Eval("String(document.querySelectorAll('.card[data-k^=\"preset:\"]').length)") == LivePresets.Tv.Count.ToString(), "LV-08 all channels include the official live TV");
            foreach (var c in _library.Live) c.Favorite = favIds.Contains(c.Id);
            _liveTab = "fav";
            RefreshLivePanel();

            // LV-11: «إخفاء ›»: البث يملأ المساحة، والاختيار يبقى للقناة التالية، وF6 يُظهرها
            bool oldHidden = _settings.LivePanelHidden;
            Eval("document.querySelector('[data-a=\"hide\"]').click(); 'ok'");
            Check(Until(() => !LivePanelShown && _split.Panel2Collapsed && _settings.LivePanelHidden, 5_000) && _currentLive != null, "LV-11 hide: the stream fills the space");
            StepLive(1);
            Pump(600);
            Check(!LivePanelShown && _split.Panel2Collapsed, "LV-11 next channel keeps the list hidden");
            Check(LiveF6() && Until(() => LivePanelShown && !_settings.LivePanelHidden, 5_000), "LV-11 F6 shows the channels again");
            _settings.LivePanelHidden = oldHidden;

            // LV-12: قناة لم تعمل: علامة ⚠ في القائمة، وPageDown يتخطاها، وتزول العلامة حين تعمل
            PlayLiveFromUser(chans[2]);
            Check(Until(() => _currentLive?.Id == "smoke:lv3", 10_000), "LV-12 play lv3");
            MarkLiveBroken(chans[0], true);
            Check(Until(() => Eval("String(!!document.querySelector('.card.bad[data-k=\"smoke:lv1\"]'))") == "true", 5_000), "LV-12 ⚠ on the broken channel");
            var fl = LiveFavorites;
            int i3 = fl.FindIndex(c => c.Id == "smoke:lv3");
            string exp = Enumerable.Range(1, fl.Count).Select(k => fl[(i3 + k) % fl.Count]).First(c => !IsLiveBroken(c)).Id;
            StepLive(1);
            Check(Until(() => _currentLive?.Id == exp, 10_000) && exp != "smoke:lv1", $"LV-12 PageDown skips the broken channel ({_currentLive?.Id} ≠ {exp})");
            PlayLiveFromUser(chans[0]);
            Check(Until(() => _currentLive?.Id == "smoke:lv1" && _mp.State == VLCState.Playing, 20_000) && Until(() => !IsLiveBroken(chans[0]), 5_000), "LV-12 the mark goes once it plays");

            // LV-13: ما تذيعه المحطة الآن يظهر تحت اسمها في القائمة
            _liveNowPlaying = "نشرة أخبار الفحص";
            Check(Until(() => Eval("document.querySelector('.card.on .s') ? document.querySelector('.card.on .s').textContent : ''").Contains("نشرة أخبار الفحص"), 5_000), "LV-13 now playing in the list");
            _liveNowPlaying = null;

            // LV-14: الشعارات تُحفظ على القرص (صور فقط) وتظهر من الملف
            Check(LiveLogos.Sniff(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0, 0 }, null) == ".png" && LiveLogos.Sniff(System.Text.Encoding.UTF8.GetBytes("<html>x</html>"), "text/html") == null
                && LiveLogos.Sniff(System.Text.Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg'/>"), null) == ".svg", "LV-14 logo type check");
            Check(LogoSrc("file:///C:/x.png") == null && LogoSrc(null) == null, "LV-14 only web logos");
            Check(LivePanelView.PageDir == Path.GetDirectoryName(LiveLogos.Dir), "LV-14 logos beside the page (relative path)");

            // LV-15: ترتيب المفضلة بالسحب، ومجموعات داخلها
            _liveTab = "fav"; _liveKind = ""; _liveQuery = "";
            RefreshLivePanel();
            Until(() => Eval("String(document.querySelectorAll('.card[data-k^=\"smoke:lv\"]').length)") == "3", 5_000);
            OnLivePanelMessage("{\"t\":\"move\",\"k\":\"smoke:lv3\",\"to\":\"smoke:lv1\"}");
            int Fi(string id) => LiveFavorites.FindIndex(c => c.Id == id);
            Check(Fi("smoke:lv3") == Fi("smoke:lv1") - 1, $"LV-15 move before ({Fi("smoke:lv3")}, {Fi("smoke:lv1")})");
            MoveLiveFavorite(chans[1], null, "أخبار");
            Check(Until(() => Eval("Array.from(document.querySelectorAll('.ghead')).map(x=>x.dataset.group).join()") == "أخبار", 5_000)
                && Eval("document.querySelector('.ghead').nextElementSibling.dataset.k") == "smoke:lv2", "LV-15 group header: " + Eval("document.getElementById('list').innerText.slice(0,200)"));
            Eval("const s=document.querySelector('.card[data-k=\"smoke:lv2\"]'), t=document.querySelector('.card[data-k=\"smoke:lv1\"]'), dt=new DataTransfer();" +
                 "s.dispatchEvent(new DragEvent('dragstart',{bubbles:true,dataTransfer:dt})); t.dispatchEvent(new DragEvent('dragover',{bubbles:true,cancelable:true,dataTransfer:dt}));" +
                 "t.dispatchEvent(new DragEvent('drop',{bubbles:true,cancelable:true,dataTransfer:dt})); s.dispatchEvent(new DragEvent('dragend',{bubbles:true})); 'ok'");
            Check(Until(() => chans[1].FavGroup == null && Fi("smoke:lv2") == Fi("smoke:lv1") - 1, 5_000), $"LV-15 drag onto a card ({chans[1].FavGroup}, {Fi("smoke:lv2")}, {Fi("smoke:lv1")})");
            Check(Until(() => Eval("String(document.querySelectorAll('.ghead').length)") == "0", 5_000), "LV-15 empty group disappears");
            foreach (var c in chans) { c.FavGroup = null; c.FavOrder = 0; }

            // LV-16: تلفزيون البلد من الدليل المفتوح (iptv-org): بلا قنوات للبالغين أو بخيارات لا نعرف تشغيلها، والقنوات التي تحتاج
            // Referer/User-Agent (روتانا) تُقبل بترويساتها، و«المحجوبة جغرافيًا» تُعرض (الفحص من جهاز المستخدم يحكم)، والفلاتر، وعلامة «لا يستجيب»
            IptvOrg.SmokeText = "#EXTM3U\n#EXTINF:-1 tvg-id=\"a\" tvg-logo=\"https://example.invalid/a.png\" group-title=\"News\",Smoke News (720p) [Not 24/7]\nhttps://example.invalid/a.m3u8\n" +
                "#EXTINF:-1 group-title=\"Religious\",Smoke Quran\nhttps://example.invalid/b.m3u8\n#EXTINF:-1 group-title=\"XXX\",Bad\nhttps://example.invalid/c.m3u8\n" +
                "#EXTINF:-1 group-title=\"News\",Needs Ref\n#EXTVLCOPT:http-referrer=https://example.invalid/\nhttps://example.invalid/d.m3u8\n#EXTINF:-1 group-title=\"News\",Blocked [Geo-blocked]\nhttps://example.invalid/e.m3u8\n" +
                "#EXTINF:-1 group-title=\"News\",Licensed\n#KODIPROP:inputstream.adaptive.license_key=x\nhttps://example.invalid/f.mpd\n" +
                "#EXTINF:-1 group-title=\"Movies\",Twin (540p)\nhttps://example.invalid/g.m3u8\n" +
                "#EXTINF:-1 group-title=\"Movies\",Twin (1080p) [Geo-blocked]\n#EXTVLCOPT:http-referrer=https://twin.invalid/\n#EXTVLCOPT:http-user-agent=SmokeAgent/1\nhttps://example.invalid/h.m3u8\n";
            var parsed = IptvOrg.Parse(IptvOrg.SmokeText, "مصر");
            Check(parsed.Count == 6 && parsed[0].Name == "Smoke News" && parsed[0].Group == "مصر · أخبار" && (parsed[1].Tags ?? "").Contains("قرآن") && parsed.All(c => c.Id.StartsWith("iptv:"))
                && parsed[2].Name == "Needs Ref" && parsed[2].Referrer == "https://example.invalid/" && parsed[2].UserAgent == null && parsed[0].Referrer == null
                && parsed[3].Name == "Blocked" && parsed[4].Name == "Twin · 540p" && parsed[5].Name == "Twin · 1080p" && parsed[5].Referrer == "https://twin.invalid/" && parsed[5].UserAgent == "SmokeAgent/1",
                "LV-16 parse: " + string.Join(" | ", parsed.Select(c => c.Name + "/" + c.Group + "/" + c.Referrer + "/" + c.UserAgent)));
            // ملف قنوات يستورده المستخدم: نفس القاعدة
            var imported = M3u.Parse(IptvOrg.SmokeText);
            Check(imported.Count == 7 && imported.Single(c => c.Name == "Needs Ref").Referrer == "https://example.invalid/" && !imported.Any(c => c.Name == "Licensed")
                && imported.Single(c => c.Url.EndsWith("h.m3u8")).UserAgent == "SmokeAgent/1", "LV-16 M3U import keeps Referer/User-Agent: " + string.Join(" | ", imported.Select(c => c.Name + "/" + c.Referrer)));
            SmokeNoProbe = true;
            _liveIptvCountry = null; _liveCountry = "EG"; _liveGenre = ""; _liveKind = "tv"; _liveTab = "all";
            RefreshLivePanel();
            Check(Until(() => Eval("String(document.querySelectorAll('.card[data-k^=\"iptv:\"]').length)") == "6", 8_000), "LV-16 country TV listed: " + Eval("String(document.querySelectorAll('.card').length)"));
            _liveGenre = "quran";
            RefreshLivePanel();
            Check(Until(() => Eval("String(document.querySelectorAll('.card[data-k^=\"iptv:\"]').length)") == "1", 5_000), "LV-16 genre filter on country TV");
            _liveGenre = "";
            _iptvAlive[parsed[0].Id] = false;
            RefreshLivePanel();
            Check(Until(() => Eval($"(document.querySelector('.card.bad[data-k=\"{parsed[0].Id}\"] .s')||{{}}).textContent||''").Contains("لا يستجيب"), 5_000)
                && Eval("Array.from(document.querySelectorAll('.card[data-k^=\"iptv:\"]')).pop().dataset.k") == parsed[0].Id, "LV-16 dead link marked and listed last");
            IptvOrg.SmokeText = null; SmokeNoProbe = false; _liveIptv = new(); _iptvAlive.Clear(); _liveIptvCountry = null;
            _liveCountry = ""; _liveKind = ""; _liveTab = "fav";
            RefreshLivePanel();

            // LV-18: قناة تطلب Referer و User-Agent (قنوات rotana.net): يرسلهما VLC مع البث
            chans[2].Referrer = "https://example.invalid/"; chans[2].UserAgent = "SmokeAgent/1";
            LastLiveOptions = null;
            PlayLiveFromUser(chans[2]);
            Check(Until(() => _currentLive?.Id == "smoke:lv3" && LastLiveOptions != null, 20_000)
                && LastLiveOptions!.Contains(":http-referrer=https://example.invalid/") && LastLiveOptions.Contains(":http-user-agent=SmokeAgent/1"),
                "LV-18 stream headers sent to VLC: " + string.Join(" ", LastLiveOptions ?? Array.Empty<string>()));
            Check(Until(() => _mp.State == VLCState.Playing, 20_000), "LV-18 channel with headers plays");
            chans[2].Referrer = chans[2].UserAgent = null;

            // LV-17: تسجيل الراديو في «تسجيلاتي»
            PlayLiveFromUser(chans[0]);
            Check(Until(() => _currentLive?.Id == "smoke:lv1" && _mp.State == VLCState.Playing, 20_000), "LV-17 radio plays");
            ToggleLiveRecording();
            Check(LiveRecording && Until(() => Eval("document.querySelector('.card.on .s') ? document.querySelector('.card.on .s').textContent : ''").Contains("يُسجَّل"), 5_000), "LV-17 recording shown on the card");
            Pump(1200);
            ToggleLiveRecording();
            Check(Until(() => LastLiveRecording is { } lr && File.Exists(lr.Path) && lr.Path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase), 10_000) && !LiveRecording,
                "LV-17 saved to the library: " + LastLiveRecording?.Path);
            var recCourse = _library.Courses.First(c => c.Name == "تسجيلاتي");
            Check(recCourse.Groups.Any(g => g.Name == "📻 تسجيلات الراديو" && g.Videos.Contains(LastLiveRecording!)), "LV-17 in «تسجيلاتي › 📻 تسجيلات الراديو»");
            foreach (var g in recCourse.Groups) g.Videos.Remove(LastLiveRecording!);
            recCourse.Groups.RemoveAll(g => g.Videos.Count == 0);
            if (recCourse.Groups.Count == 0) _library.Courses.Remove(recCourse);
            try { File.Delete(LastLiveRecording!.Path); } catch { }
            RebuildTree();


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
            foreach (var c in chans) _settings.LiveBroken.Remove(c.Id);
            SmokeNoNetwork = false;
            M3u.SmokeLocalFile = oldSmoke;
            _liveKind = ""; _liveQuery = ""; _liveTab = ""; _liveCountry = null; _liveGenre = null; _liveAllRadioKey = "";
            SyncLivePanel();
        }
        Console.WriteLine("SMOKE live panel: ok");
    }
}
