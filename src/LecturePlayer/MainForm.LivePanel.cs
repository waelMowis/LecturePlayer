using System.Text.Json;
using LecturePlayer.Data;
using LecturePlayer.UI;
using LibVLCSharp.Shared;

namespace LecturePlayer;

/// <summary>
/// «📻 القنوات»: قائمة القنوات تأخذ مكان المكتبة أثناء البث (طلب المستخدم 2026-12-15: «لو المكتبة تختفي أثناء البث»).
/// ضغطة واحدة على قناة تشغّلها، وPageUp/PageDown (و⏮ ⏭) للسابقة والتالية، والمكتبة ترجع وحدها عند إيقاف البث أو تشغيل محاضرة.
/// حلّت محل نافذة «بث مباشر — راديو وتلفزيون» القديمة (LiveForm) بكل وظائفها: الدليل والبحث والمفضلة والإضافة والحذف.
/// </summary>
internal sealed partial class MainForm
{
    private LivePanelView? _livePanel;
    /// <summary>فتح المستخدم القائمة («بث» أو Ctrl+Shift+L) ولم يشغّل بعد شيئًا: تبقى ظاهرة.</summary>
    private bool _livePanelOpen;
    /// <summary>«📚 المكتبة» أثناء البث: المكتبة ظاهرة مؤقتًا والبث مستمر.</summary>
    private bool _libraryPeek;
    /// <summary>القائمة فتحت اللوحة الجانبية وهي مطوية: تُطوى ثانية عند الإغلاق.</summary>
    private bool _livePanelExpanded;
    private bool _wasLive;

    private string _liveTab = "";
    /// <summary>فلتر النوع في كل التبويبات والبحث: "" الكل، radio، tv.</summary>
    private string _liveKind = "";
    private string _liveQuery = "";
    private List<LiveChannel> _liveFound = new();
    private int _liveMore;
    private bool _liveBusy;
    private CancellationTokenSource? _liveSearchCts;

    // «🌍 كل القنوات»: الدليل بالبلد والتصنيف
    private string? _liveCountry, _liveGenre;
    private List<LiveChannel> _liveAllRadio = new();
    private string _liveAllRadioKey = "";
    private string _liveAllStatus = "";
    private bool _liveAllBusy;
    private CancellationTokenSource? _liveAllCts;
    /// <summary>نتائج الدليل في هذه الجلسة (نفس البلد/التصنيف/الاسم لا يُطلب مرتين).</summary>
    private static readonly Dictionary<string, (DateTime At, List<RadioStation> Items)> RadioCache = new();
    /// <summary>«إخفاء ›»: طوت القائمة اللوحة الجانبية أثناء البث (ترجع كما كانت بعده).</summary>
    private bool _liveCollapsed;

    /// <summary>القنوات الظاهرة الآن في الصفحة بمفتاحها (للتشغيل والمفضلة والحذف).</summary>
    private readonly Dictionary<string, LiveChannel> _liveShown = new();
    private string? _liveSentState;

    internal bool LivePanelShown => _livePanel is { Visible: true } && !_split.Panel2Collapsed;

    // =====================================================================
    //  الفتح والإغلاق: مكان المكتبة
    // =====================================================================

    /// <summary>«بث» في الشريط الجانبي، وCtrl+Shift+L، والقائمة: يُظهر القنوات مكان المكتبة (ومرة ثانية يرجّع المكتبة).</summary>
    private void ShowLiveWindow()
    {
        if (_fullscreen) return;
        if (_sitesPanelOpen) CloseSitesPanel();   // «مواقعي» في المكان نفسه: تُغلق
        if (LivePanelShown) { _libraryPeek = true; SyncLivePanel(); return; }
        _libraryPeek = false;
        _livePanelOpen = true;
        _settings.LivePanelHidden = false;
        if (_split.Panel2Collapsed)
        {
            _livePanelExpanded = true;
            _split.Panel2Collapsed = false;
            ApplySidePanelWidth();
        }
        SyncLivePanel();
    }

    /// <summary>هل تظهر القنوات مكان المكتبة الآن؟ يُنادى من مؤقت الواجهة وبعد أي تغيير.</summary>
    private void SyncLivePanel()
    {
        bool live = _currentLive != null;
        if (_wasLive && !live)
        {
            // البث وقف (✕، أو محاضرة، أو الرئيسية): المكتبة ترجع، والتسجيل يُحفظ
            _livePanelOpen = false;
            StopLiveRecording();
            _libraryPeek = false;
        }
        if (live && !_wasLive) _livePanelOpen = false;   // من هنا البث نفسه يُبقيها
        _wasLive = live;
        if (_currentVideo != null) _livePanelOpen = false; // محاضرة: المكتبة

        // «إخفاء ›»: البث يملأ المساحة كلها، والاختيار محفوظ للبث القادم (F6 أو «بث» يُظهرها)
        bool hide = live && !RadioInBackground && _settings.LivePanelHidden && !_livePanelOpen && !_libraryPeek && !_fullscreen && !_sitesPanelOpen;
        if (hide && !_split.Panel2Collapsed)
        {
            _liveCollapsed = true;
            _split.Panel2Collapsed = true;
            FixSplitPanelSize();
            UpdateActivityIndicators();
        }
        else if (!hide && _liveCollapsed)
        {
            _liveCollapsed = false;
            bool open = live ? !RadioInBackground || _settings.SidePanelVisible : _settings.SidePanelVisible;
            if (_split.Panel2Collapsed && !_fullscreen && (open || _libraryPeek))
            {
                _split.Panel2Collapsed = false;
                ApplySidePanelWidth();
            }
            UpdateActivityIndicators();
        }

        // «مواقعي» مفتوحة في المكان نفسه: القنوات تنتظر إغلاقها
        bool want = !hide && !_fullscreen && !_libraryPeek && !_sitesPanelOpen && ((live && !RadioInBackground) || _livePanelOpen);
        if (want == (_livePanel is { Visible: true })) { if (want) RenderLiveStatus(); return; }

        if (want)
        {
            EnsureLivePanel();
            _livePanel!.Visible = true;
            _livePanel.BringToFront();
            _sidePanel.Visible = false;
            RenderLivePanel();
        }
        else
        {
            if (_livePanel != null) _livePanel.Visible = false;
            _sidePanel.Visible = !_sitesPanelOpen;
            if (_livePanelExpanded && !live && !_livePanelOpen)
            {
                _livePanelExpanded = false;
                if (!_settings.SidePanelVisible && !_split.Panel2Collapsed) { _split.Panel2Collapsed = true; FixSplitPanelSize(); }
            }
        }
        UpdateActivityIndicators();
    }

    private void EnsureLivePanel()
    {
        if (_livePanel != null) return;
        _livePanel = new LivePanelView { Dock = DockStyle.Fill, Visible = false };
        _livePanel.MessageReceived += msg => Ui(() => OnLivePanelMessage(msg));
        _split.Panel2.Controls.Add(_livePanel);
        _ = _livePanel.EnsureAsync();
        if (_liveTab.Length == 0) _liveTab = _library.Live.Any(l => l.Favorite) ? "fav" : "all";
    }

    // =====================================================================
    //  الحالة التي تُرسل إلى الصفحة
    // =====================================================================

    private sealed record LiveItem(string k, string n, string s, string? logo, bool fav, bool saved, bool bad, string? g, bool rec);

    /// <summary>مصدر الشعار في هذه الجلسة: الملف المحفوظ إن وُجد، وإلا الرابط (ويُحفظ في الخلفية للمرة القادمة).
    /// يثبت طوال الجلسة فلا تومض الصورة عند اكتمال الحفظ.</summary>
    private readonly Dictionary<string, string?> _logoSrc = new();

    private string? LogoSrc(string? url)
    {
        if (!LiveLogos.IsWebUrl(url)) return null;
        if (_logoSrc.TryGetValue(url!, out var src)) return src;
        if (LiveLogos.Cached(url) is { } file) src = "logos/" + Path.GetFileName(file);
        else { src = url; LiveLogos.Fetch(url!, null); }
        return _logoSrc[url!] = src;
    }

    /// <summary>فشل تشغيلها خلال آخر يوم ولم تعمل بعده.</summary>
    private bool IsLiveBroken(LiveChannel c) =>
        _settings.LiveBroken.TryGetValue(c.Id, out var at) && DateTime.UtcNow - at < TimeSpan.FromDays(1);

    private void MarkLiveBroken(LiveChannel c, bool broken)
    {
        bool changed = broken ? !IsLiveBroken(c) : _settings.LiveBroken.Remove(c.Id);
        if (broken) _settings.LiveBroken[c.Id] = DateTime.UtcNow;
        foreach (var old in _settings.LiveBroken.Where(kv => DateTime.UtcNow - kv.Value > TimeSpan.FromDays(1)).Select(kv => kv.Key).ToList())
            _settings.LiveBroken.Remove(old);
        if (changed) RenderLivePanel();
    }

    /// <summary>القناة كما في المكتبة إن كانت محفوظة (المفضلة الصحيحة)، وإلا كما هي.</summary>
    private LiveChannel Saved(LiveChannel c) => _library.Live.FirstOrDefault(l => l.Id == c.Id) ?? c;

    private LiveItem LiveRow(LiveChannel c, string? sub = null)
    {
        c = Saved(c);
        _liveShown[c.Id] = c;
        sub ??= c.Id.StartsWith("iptv:", StringComparison.Ordinal) ? c.Group ?? ""
            : string.Join(" · ", new[] { c.Group, FirstTag(c.Tags) }.Where(s => !string.IsNullOrWhiteSpace(s)));
        bool bad = IsLiveBroken(c) || IptvDead(c);
        if (bad && _currentLive?.Id != c.Id) sub = IsLiveBroken(c) ? "⚠ لم تعمل آخر مرة" : "⚠ لا يستجيب الآن";
        return new LiveItem(c.Id, c.Name, sub, LogoSrc(c.Logo), c.Favorite, _library.Live.Contains(c), bad, c.Favorite ? c.FavGroup : null, CanRecordLive(c));
    }

    private static string? FirstTag(string? tags) =>
        string.IsNullOrWhiteSpace(tags) ? null : tags.Split(new[] { ',', '،' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();

    private bool KindOk(LiveChannel c) => _liveKind switch
    {
        "radio" => c.Kind == LiveKind.Radio,
        "tv" => c.Kind == LiveKind.Tv,
        _ => true
    };

    /// <summary>المفضلة بترتيبك (بالسحب): بلا مجموعة أولًا، ثم كل مجموعة بترتيب أول ظهور لها.</summary>
    private List<LiveChannel> LiveFavorites
    {
        get
        {
            var favs = _library.Live.Select((l, i) => (l, i)).Where(x => x.l.Favorite && KindOk(x.l))
                .OrderBy(x => x.l.FavOrder).ThenBy(x => x.i).Select(x => x.l).ToList();
            var groups = favs.Select(l => l.FavGroup ?? "").Distinct().ToList();
            groups.Remove(""); groups.Insert(0, "");
            return favs.OrderBy(l => groups.IndexOf(l.FavGroup ?? "")).ToList();
        }
    }

    /// <summary>سحب قناة في المفضلة وإفلاتها قبل قناة أخرى (فتأخذ مجموعتها) أو على عنوان مجموعة.</summary>
    private void MoveLiveFavorite(LiveChannel c, LiveChannel? before, string? group)
    {
        c = Saved(c);
        if (!c.Favorite) return;
        Checkpoint("ترتيب المفضلة");
        var order = LiveFavorites;   // الترتيب الظاهر
        order.Remove(c);
        if (before != null && before.Id != c.Id)
        {
            before = Saved(before);
            c.FavGroup = before.FavGroup;
            int at = order.FindIndex(x => x.Id == before.Id);
            order.Insert(at < 0 ? order.Count : at, c);
        }
        else
        {
            c.FavGroup = string.IsNullOrWhiteSpace(group) ? null : group;
            int last = order.FindLastIndex(x => (x.FavGroup ?? "") == (c.FavGroup ?? ""));
            order.Insert(last < 0 ? order.Count : last + 1, c);
        }
        // الترتيب يُحفظ رقمًا في كل قناة (فيتزامن بين أجهزتك مثل باقي بياناتها)
        for (int i = 0; i < order.Count; i++)
            if (order[i].FavOrder != (i + 1) * 10 || order[i] == c) { order[i].FavOrder = (i + 1) * 10; order[i].TouchInfo(); }
        MarkDirty();
        SaveLibrary();
        RenderLivePanel();
    }

    /// <summary>«📁» على قناة في المفضلة: ضعها في مجموعة (موجودة أو جديدة) أو أخرجها منها.</summary>
    private void SetLiveFavoriteGroup(LiveChannel c)
    {
        c = Saved(c);
        if (!c.Favorite) return;
        var existing = _library.Live.Where(l => l.Favorite && !string.IsNullOrWhiteSpace(l.FavGroup)).Select(l => l.FavGroup!).Distinct().ToList();
        using var kit = new FormKit("مجموعة في المفضلة", 460);
        kit.Header(c.Name);
        var box = kit.Row("المجموعة", new SelectBox { Editable = true });
        box.Items.Add("بلا مجموعة");
        box.Items.AddRange(existing);
        box.Text = c.FavGroup ?? "";
        kit.Note("اكتب اسمًا جديدًا (مثل: قرآن، أخبار، السيارة) أو اختر مجموعة موجودة. ويمكنك أيضًا سحب القناة إلى مجموعة في القائمة.");
        kit.Buttons("حفظ");
        if (kit.Show(this) != DialogResult.OK) return;
        string g = box.Text.Trim();
        if (g == "بلا مجموعة") g = "";
        MoveLiveFavorite(c, null, g);
    }
    private List<LiveChannel> LiveRecent => _settings.LiveRecent.Select(Saved).Where(KindOk).ToList();

    /// <summary>تلفزيون «كل القنوات»: البث الرسمي الجاهز وقنواتك، بالبلد والتصنيف (من المجموعة والكلمات).</summary>
    private List<LiveChannel> LiveTvDirectory()
    {
        var mine = _library.Live.Where(l => l.Kind == LiveKind.Tv && !l.Id.StartsWith("preset:", StringComparison.Ordinal)).ToList();
        var ids = new HashSet<string>(mine.Select(l => l.Id));
        var all = LivePresets.Tv.Select(p => _library.Live.FirstOrDefault(l => l.Id == p.Id) ?? LivePresets.Copy(p))
            .Concat(mine)
            // دليل البلد المفتوح: ما يستجيب أولًا، وما لا يستجيب آخرًا
            .Concat(_liveIptv.Where(c => !ids.Contains(c.Id)).OrderBy(c => IptvDead(c) ? 1 : 0));
        string country = RadioBrowser.Countries.FirstOrDefault(c => c.Code == (_liveCountry ?? "")).Name ?? "";
        string genre = RadioBrowser.Genres.FirstOrDefault(g => g.Tag == (_liveGenre ?? "")).Name ?? "";
        bool Has(LiveChannel c, string w) => w.Length == 0
            || (c.Group?.Contains(w, StringComparison.OrdinalIgnoreCase) ?? false)
            || (c.Tags?.Contains(w, StringComparison.OrdinalIgnoreCase) ?? false);
        return all.Where(c => (_liveCountry is null or "" || Has(c, country)) && (_liveGenre is null or "" || Has(c, genre))).ToList();
    }

    /// <summary>«🌍 كل القنوات» حسب النوع: الراديو من الدليل ثم التلفزيون.</summary>
    private List<LiveChannel> LiveAllList()
    {
        var list = new List<LiveChannel>();
        if (_liveKind != "tv") list.AddRange(_liveAllRadio);
        if (_liveKind != "radio") list.AddRange(LiveTvDirectory());
        return list;
    }

    private string LiveCurState()
    {
        if (_currentLive == null) return "";
        if (_liveReconnecting) return "connecting";
        return _mp.State switch { VLCState.Playing => "playing", VLCState.Paused => "paused", _ => "connecting" };
    }

    private void RenderLivePanel()
    {
        if (_livePanel is not { Visible: true } p) return;
        if (_liveTab == "all") EnsureLiveDirectory();
        _liveShown.Clear();
        bool noFav = !_library.Live.Any(l => l.Favorite);
        var state = new
        {
            tab = _liveTab,
            kind = _liveKind,
            fav = LiveFavorites.Select(c => LiveRow(c)).ToList(),
            recent = LiveRecent.Select(c => LiveRow(c)).ToList(),
            all = _liveTab == "all" ? LiveAllList().Select(c => LiveRow(c)).ToList() : new List<LiveItem>(),
            allStatus = _liveAllStatus,
            allBusy = _liveAllBusy,
            filters = new
            {
                countries = RadioBrowser.Countries.Select(c => new[] { c.Code, c.Name }),
                genres = RadioBrowser.Genres.Select(g => new[] { g.Tag, g.Name }),
                country = _liveCountry ??= DefaultLiveCountry(),
                genre = _liveGenre ??= ""
            },
            q = _liveQuery,
            found = _liveQuery.Length > 0 ? _liveFound.Where(KindOk).Select(c => LiveRow(c, FoundSub(c))).ToList() : null,
            more = _liveMore,
            busy = _liveBusy,
            tip = noFav && _liveTab == "all" && _liveQuery.Length == 0 ? "مفضلتك فارغة: هذه أكثر المحطات استماعًا في بلدك. اضغط ☆ لتحفظ أي قناة" : "",
            cur = _currentLive?.Id,
            curState = LiveCurState(),
            now = _liveNowPlaying ?? "",
            rec = LiveRecordingText()
        };
        string json = JsonSerializer.Serialize(state);
        _liveSentStatus = JsonSerializer.Serialize(new { cur = state.cur, curState = state.curState, now = state.now, rec = state.rec });
        if (json == _liveSentState) return;
        _liveSentState = json;
        p.Render(state);
    }

    private string? _liveSentStatus;

    /// <summary>كل ربع ثانية: حالة القناة الشغالة فقط (لا القوائم كلها)، وحين تتغير فقط.</summary>
    private void RenderLiveStatus()
    {
        if (_livePanel is not { Visible: true } p) return;
        var st = new { cur = _currentLive?.Id, curState = LiveCurState(), now = _liveNowPlaying ?? "", rec = LiveRecordingText() };
        string json = JsonSerializer.Serialize(st);
        if (json == _liveSentStatus) return;
        _liveSentStatus = json;
        _liveSentState = null;   // الحالة الكاملة القادمة تُرسل كما هي
        p.Patch(st);
    }

    private string FoundSub(LiveChannel c)
    {
        c = Saved(c);
        string where = c.Favorite ? "في مفضلتك" : _library.Live.Contains(c) || c.Id.StartsWith("preset:", StringComparison.Ordinal) ? "محفوظة" : "من الدليل";
        return string.Join(" · ", new[] { c.Group, where }.Where(s => !string.IsNullOrWhiteSpace(s)));
    }

    /// <summary>دولة الجهاز إن كانت في قائمة الدليل (السعودية لمن في السعودية…)، وإلا مصر.</summary>
    private static string DefaultLiveCountry()
    {
        try
        {
            string code = System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName;
            var hit = RadioBrowser.Countries.FirstOrDefault(c => c.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
            if (hit.Code is { Length: > 0 }) return hit.Code;
        }
        catch { }
        return "EG";
    }

    /// <summary>للفحص: لا طلبات إلى الدليل من الإنترنت.</summary>
    internal static bool SmokeNoNetwork;

    // =====================================================================
    //  أوامر الصفحة
    // =====================================================================

    private void OnLivePanelMessage(string msg)
    {
        JsonElement m;
        try { m = JsonDocument.Parse(msg).RootElement; } catch { return; }
        string t = m.TryGetProperty("t", out var tv) ? tv.GetString() ?? "" : "";
        string? Str(string n) => m.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        LiveChannel? Ch() => Str("k") is { } k && _liveShown.TryGetValue(k, out var c) ? c : null;
        switch (t)
        {
            case "ready": _liveSentState = null; RenderLivePanel(); break;
            case "play": if (Ch() is { } pc) PlayLiveFromUser(pc); break;
            case "fav": if (Ch() is { } fc) ToggleLiveFavorite(fc); break;
            case "del": if (Ch() is { } dc) DeleteLiveChannel(dc); break;
            case "tab": _liveTab = Str("v") is "recent" or "all" ? Str("v")! : "fav"; _liveQuery = ""; _liveFound.Clear(); RenderLivePanel(); break;
            case "q": _ = LiveSearchAsync(Str("q") ?? ""); break;
            case "step": if (m.TryGetProperty("d", out var d)) StepLive(d.GetInt32()); break;
            case "toggle": if (_currentLive != null) { ToggleLive(); } break;
            case "library": _libraryPeek = true; SyncLivePanel(); break;
            case "hide": HideLivePanel(); break;
            case "kind":
                _liveKind = Str("v") is "radio" or "tv" ? Str("v")! : "";
                _liveAllRadioKey = "";
                if (_liveQuery.Length > 0) _ = LiveSearchAsync(_liveQuery); else RenderLivePanel();
                break;
            case "filter":
                _liveCountry = Str("country") ?? "";
                _liveGenre = Str("genre") ?? "";
                if (_liveQuery.Length > 0) _ = LiveSearchAsync(_liveQuery); else RenderLivePanel();
                break;
            case "move":
                if (Ch() is { } mc) MoveLiveFavorite(mc, Str("to") is { } to && _liveShown.TryGetValue(to, out var tc) ? tc : null, Str("group"));
                break;
            case "group": if (Ch() is { } gc) SetLiveFavoriteGroup(gc); break;
            case "rec": ToggleLiveRecording(); break;
            case "addlink": AddLiveByLink(); break;
            case "import": ImportLiveM3u(); break;
        }
    }

    /// <summary>البحث في القائمة: قنواتك أولًا (فورًا)، ثم الدليل بالاسم.</summary>
    private async Task LiveSearchAsync(string q)
    {
        q = q.Trim();
        _liveQuery = q;
        _liveSearchCts?.Cancel();
        if (q.Length == 0) { _liveFound.Clear(); _liveMore = 0; _liveBusy = false; RenderLivePanel(); return; }
        bool Match(LiveChannel c) => c.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || (c.Tags?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false);
        var local = _library.Live.Concat(LiveRecent).Concat(_liveAllRadio).Concat(LiveTvDirectory()).Where(c => Match(c) && KindOk(c)).GroupBy(c => c.Id).Select(g => Saved(g.First()))
            .OrderByDescending(c => c.Favorite).ToList();
        _liveFound = local.Take(8).ToList();
        _liveMore = Math.Max(0, local.Count - 8);
        _liveBusy = q.Length >= 2 && !SmokeNoNetwork && _liveKind != "tv";
        RenderLivePanel();
        if (!_liveBusy) return;
        var cts = _liveSearchCts = new CancellationTokenSource();
        try
        {
            // في «كل القنوات» البحث داخل البلد والتصنيف المختارين، وفي غيرها في الدليل كله
            bool inAll = _liveTab == "all";
            var found = await SearchRadioCachedAsync(q, inAll ? _liveCountry ?? "" : "", inAll ? _liveGenre ?? "" : "", 60, cts.Token);
            if (cts.IsCancellationRequested || _liveQuery != q) return;
            var ids = new HashSet<string>(local.Select(c => c.Id));
            var dir = found.Select(s => s.ToChannel()).Where(c => ids.Add(c.Id)).ToList();
            var all = local.Concat(dir).ToList();
            _liveFound = all.Take(8).ToList();
            _liveMore = Math.Max(0, all.Count - 8);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) { Log.Info("live search: " + ex.Message); }
        if (_liveQuery != q) return;
        _liveBusy = false;
        RenderLivePanel();
    }

    private static async Task<List<RadioStation>> SearchRadioCachedAsync(string? name, string code, string tag, int limit, CancellationToken ct, string order = "votes")
    {
        string key = $"{code}|{tag}|{(name ?? "").Trim().ToLowerInvariant()}|{limit}|{order}";
        if (RadioCache.TryGetValue(key, out var hit) && DateTime.UtcNow - hit.At < TimeSpan.FromMinutes(30)) return hit.Items;
        var result = await RadioBrowser.SearchAsync(name, code, tag, limit, ct, order);
        RadioCache[key] = (DateTime.UtcNow, result);
        return result;
    }

    /// <summary>«🌍 كل القنوات»: يجلب راديو البلد والتصنيف وتلفزيون البلد مرة واحدة لكل اختيار (والنتائج محفوظة).</summary>
    private void EnsureLiveDirectory()
    {
        _liveCountry ??= DefaultLiveCountry();
        _liveGenre ??= "";
        if (_liveKind != "tv")
        {
            string key = $"{_liveCountry}|{_liveGenre}";
            if (key != _liveAllRadioKey)
            {
                _liveAllRadioKey = key;
                _liveAllBusy = !SmokeNoNetwork;
                // بعد انتهاء الرسم الحالي (لا رسم داخل رسم)
                BeginInvoke(new Action(() => _ = LiveDirectoryAsync()));
            }
        }
        if (_liveKind != "radio" && _liveCountry != _liveIptvCountry)
        {
            _liveIptvCountry = _liveCountry;
            BeginInvoke(new Action(() => _ = LiveIptvAsync()));
        }
    }

    private async Task LiveDirectoryAsync()
    {
        _liveAllCts?.Cancel();
        if (SmokeNoNetwork) { _liveAllBusy = false; _liveAllStatus = ""; RenderLivePanel(); return; }
        var cts = _liveAllCts = new CancellationTokenSource();
        string country = _liveCountry!, genre = _liveGenre!;
        _liveAllBusy = true;
        _liveAllStatus = "";
        RenderLivePanel();
        try
        {
            // بلا تصنيف: الأكثر استماعًا الآن، وبتصنيف: الأعلى تقييمًا فيه
            var result = await SearchRadioCachedAsync(null, country, genre, 150, cts.Token, genre.Length == 0 ? "clickcount" : "votes");
            if (cts.IsCancellationRequested) return;
            _liveAllRadio = result.Select(s => s.ToChannel()).ToList();
            _liveAllStatus = result.Count == 0 ? "لا توجد محطات بهذا الاختيار. جرّب بلدًا أو تصنيفًا آخر." : "";
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            Log.Info("radio directory: " + ex.Message);
            _liveAllStatus = "تعذّر الوصول إلى دليل الراديو. تأكد من اتصال الإنترنت.";
            _liveAllRadioKey = "";   // يُعاد المحاولة عند الفتح التالي
        }
        _liveAllBusy = false;
        RenderLivePanel();
    }

    // ---------- تلفزيون البلد (iptv-org) ----------
    private string? _liveIptvCountry;
    private List<LiveChannel> _liveIptv = new();
    /// <summary>نتيجة الفحص السريع لكل رابط: true يستجيب، false لا يستجيب.</summary>
    private readonly Dictionary<string, bool> _iptvAlive = new();
    private CancellationTokenSource? _liveIptvCts;
    /// <summary>للفحص: لا فحص روابط من الإنترنت.</summary>
    internal static bool SmokeNoProbe;

    private async Task LiveIptvAsync()
    {
        _liveIptvCts?.Cancel();
        var cts = _liveIptvCts = new CancellationTokenSource();
        string code = _liveCountry ?? "";
        _liveIptv = new();
        if (code.Length == 0 || (SmokeNoNetwork && IptvOrg.SmokeText == null)) { RenderLivePanel(); return; }
        string name = RadioBrowser.Countries.FirstOrDefault(c => c.Code == code).Name ?? code;
        try
        {
            var list = await IptvOrg.CountryAsync(code, name, cts.Token);
            if (cts.IsCancellationRequested) return;
            _liveIptv = list;
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            Log.Info("iptv directory: " + ex.Message);
            _liveIptvCountry = null;   // يُعاد المحاولة عند الفتح التالي
        }
        RenderLivePanel();
        if (!SmokeNoProbe) await ProbeIptvAsync(_liveIptv, cts.Token);
    }

    /// <summary>
    /// فحص الروابط في الخلفية (ستة معًا، أول 80 قناة): ما يستجيب يُعرض أولًا، وما لا يستجيب آخرًا بعلامة ⚠ ويتخطاه التنقل.
    /// القائمة تُرسم مرة كل ثانيتين على الأكثر أثناء الفحص.
    /// </summary>
    private async Task ProbeIptvAsync(List<LiveChannel> list, CancellationToken ct)
    {
        var todo = list.Where(c => !_iptvAlive.ContainsKey(c.Id)).Take(80).ToList();
        if (todo.Count == 0) return;
        using var gate = new SemaphoreSlim(6);
        var last = DateTime.UtcNow;
        var tasks = todo.Select(async c =>
        {
            await gate.WaitAsync(ct);
            try
            {
                bool ok = await IptvOrg.AliveAsync(c, ct);
                Ui(() =>
                {
                    _iptvAlive[c.Id] = ok;
                    if (DateTime.UtcNow - last > TimeSpan.FromSeconds(2)) { last = DateTime.UtcNow; RenderLivePanel(); }
                });
            }
            finally { gate.Release(); }
        });
        try { await Task.WhenAll(tasks); } catch (OperationCanceledException) { return; }
        Ui(RenderLivePanel);
    }

    private bool IptvDead(LiveChannel c) => _iptvAlive.TryGetValue(c.Id, out bool ok) && !ok;

    /// <summary>«إخفاء ›» وF6: أثناء البث تختفي القائمة ويملأ البث المساحة (ويُحفظ للبث القادم)، وبلا بث ترجع المكتبة.</summary>
    private void HideLivePanel()
    {
        if (_currentLive != null)
        {
            _settings.LivePanelHidden = true;
            _livePanelOpen = false;
            _libraryPeek = false;
            SyncLivePanel();
            ShowStatus("أُخفيت قائمة القنوات: F6 أو «بث» لإظهارها", 4);
        }
        else
        {
            _livePanelOpen = false;
            SyncLivePanel();
        }
        Focus();
    }

    /// <summary>F6 أثناء البث: يُخفي القنوات أو يُظهرها (وغير ذلك: المكتبة كالمعتاد).</summary>
    private bool LiveF6()
    {
        if (_fullscreen) return false;
        if (LivePanelShown) { HideLivePanel(); return true; }
        if (_currentLive != null && _liveCollapsed) { ShowLiveWindow(); return true; }
        return false;
    }

    // =====================================================================
    //  التنقل: السابقة/التالية
    // =====================================================================

    /// <summary>القائمة التي يتنقل فيها PageUp/PageDown: الظاهرة الآن (بحث أو تبويب)، وإلا المفضلة ثم الأخيرة.</summary>
    private List<LiveChannel> LiveStepList()
    {
        if (_liveQuery.Length > 0 && _liveFound.Count > 0) return _liveFound.Select(Saved).Where(KindOk).ToList();
        var tab = _liveTab switch { "recent" => LiveRecent, "all" => LiveAllList(), _ => LiveFavorites };
        if (tab.Count > 1 && _currentLive != null && tab.Any(c => c.Id == _currentLive.Id)) return tab;
        foreach (var l in new[] { tab, LiveFavorites, LiveRecent, LiveAllList() })
            if (l.Count > 1 && (_currentLive == null || l.Any(c => c.Id == _currentLive.Id))) return l;
        return tab.Count > 0 ? tab : LiveFavorites.Count > 0 ? LiveFavorites : LiveRecent;
    }

    /// <summary>القناة التالية (+1) أو السابقة (-1): PageDown/PageUp و⏭ ⏮ أثناء البث.</summary>
    internal void StepLive(int dir)
    {
        // القنوات التي لم تعمل آخر مرة يتخطاها التنقل (تبقى في القائمة بعلامة ⚠ وتعمل بالضغط عليها)
        var all = LiveStepList();
        var list = all.Where(c => !(IsLiveBroken(c) || IptvDead(c)) || c.Id == _currentLive?.Id).ToList();
        if (list.Count == 0) list = all;
        if (list.Count == 0) { ShowStatus("أضف قنوات إلى «المفضلة» لتتنقل بينها", 4); return; }
        int i = _currentLive == null ? -1 : list.FindIndex(c => c.Id == _currentLive.Id);
        int next = i < 0 ? (dir > 0 ? 0 : list.Count - 1) : ((i + dir) % list.Count + list.Count) % list.Count;
        if (i >= 0 && list.Count == 1) return;
        PlayLiveFromUser(list[next]);
    }

    /// <summary>تُضاف القناة إلى «🕘 الأخيرة» عند تشغيلها.</summary>
    private void RememberRecentLive(LiveChannel ch)
    {
        var r = _settings.LiveRecent;
        r.RemoveAll(c => c.Id == ch.Id);
        r.Insert(0, new LiveChannel { Id = ch.Id, Name = ch.Name, Url = ch.Url, Kind = ch.Kind, Group = ch.Group, Tags = ch.Tags, Logo = ch.Logo, StationUuid = ch.StationUuid, Referrer = ch.Referrer, UserAgent = ch.UserAgent });
        if (r.Count > 15) r.RemoveRange(15, r.Count - 15);
    }

    // =====================================================================
    //  المفضلة والإضافة والحذف (كانت في نافذة البث القديمة)
    // =====================================================================

    private void ToggleLiveFavorite(LiveChannel c)
    {
        c = Saved(c);
        Checkpoint(c.Favorite ? "أزل من المفضلة" : "إضافة إلى المفضلة");
        if (!c.Favorite)
        {
            c.Favorite = true;
            c.TouchInfo();
            if (!_library.Live.Contains(c)) _library.Live.Add(c);
        }
        else
        {
            c.Favorite = false;
            c.TouchInfo();
            // محطة من الدليل أو قناة جاهزة مالهاش لازمة في المكتبة لو مش مفضلة
            if ((c.StationUuid != null && c.Kind == LiveKind.Radio) || c.Id.StartsWith("preset:", StringComparison.Ordinal) || c.Id.StartsWith("iptv:", StringComparison.Ordinal))
            {
                _library.Live.Remove(c);
                _deletedKeys.Add(LibrarySync.LiveKey(c));
            }
        }
        // القناة الشغالة نفسها: نسختها المحفوظة هي الحالية (عشان التمييز في القائمة)
        if (_currentLive != null && _currentLive.Id == c.Id) _currentLive = c;
        MarkDirty();
        SaveLibrary();
        RenderLivePanel();
    }

    private void DeleteLiveChannel(LiveChannel c)
    {
        if (!_library.Live.Contains(c)) return;
        if (!Dialogs.Confirm(this, $"هل تريد حذف «{c.Name}»؟")) return;
        Checkpoint("حذف قناة");
        _library.Live.Remove(c);
        _deletedKeys.Add(LibrarySync.LiveKey(c));
        MarkDirty();
        SaveLibrary();
        RenderLivePanel();
    }

    private void AddLiveByLink()
    {
        using var kit = new FormKit("قناة أو محطة برابط", 560);
        kit.Header("البيانات");
        var name = kit.Row("الاسم", new TextBox { RightToLeft = RightToLeft.Yes });
        var url = kit.Row("الرابط", new TextBox { RightToLeft = RightToLeft.No });
        var kind = kit.Row("النوع", new SelectBox());
        kind.Items.AddRange(new[] { "📺 تلفزيون", "📻 راديو" });
        kind.SelectedIndex = _liveKind == "radio" ? 1 : 0;
        var group = kit.Row("المجموعة (اختياري)", new TextBox { RightToLeft = RightToLeft.Yes });
        kit.Note("يمكن أن يكون الرابط: رابط بث (m3u8 أو mp3…)، أو صفحة بث مباشر على يوتيوب، أو رابط البث من موقع القناة الرسمي.");
        kit.Buttons("إضافة");
        if (kit.Show(this) != DialogResult.OK) return;

        string link = url.Text.Trim();
        if (!M3u.IsAllowedUrl(link)) { Dialogs.Error(this, "الرابط غير صحيح."); return; }
        var c = new LiveChannel
        {
            Name = string.IsNullOrWhiteSpace(name.Text) ? link : name.Text.Trim(),
            Url = link,
            Kind = kind.SelectedIndex == 1 ? LiveKind.Radio : LiveKind.Tv,
            Group = string.IsNullOrWhiteSpace(group.Text) ? null : group.Text.Trim(),
            Favorite = true   // ما تضيفه بيدك يظهر في «المفضلة» مباشرة
        };
        c.TouchInfo();
        Checkpoint("إضافة قناة");
        _library.Live.Add(c);
        MarkDirty();
        SaveLibrary();
        _liveTab = "fav";
        RenderLivePanel();
    }

    private void ImportLiveM3u()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "استيراد ملف قنوات (M3U)",
            Filter = "ملفات القنوات (*.m3u;*.m3u8)|*.m3u;*.m3u8|كل الملفات|*.*"
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var channels = M3u.Parse(File.ReadAllText(dlg.FileName));
            var existing = new HashSet<string>(_library.Live.Select(l => l.Url), StringComparer.OrdinalIgnoreCase);
            var fresh = channels.Where(c => existing.Add(c.Url)).ToList();
            if (fresh.Count == 0) { Dialogs.Info(this, channels.Count == 0 ? "الملف لا يحتوي على قنوات." : "هذه القنوات موجودة بالفعل."); return; }
            Checkpoint("استيراد قنوات");
            _library.Live.AddRange(fresh);
            MarkDirty();
            SaveLibrary();
            _liveTab = "all";
            _liveKind = fresh.All(c => c.Kind == LiveKind.Tv) ? "tv" : "";
            _liveAllRadioKey = "";
            RenderLivePanel();
            ShowStatus($"أُضيفت {fresh.Count} قناة ✓", 5);
        }
        catch (Exception ex)
        {
            Log.Error("m3u-import", ex);
            Dialogs.Error(this, "تعذّرت قراءة الملف:\n" + ex.Message);
        }
    }

    /// <summary>بعد تراجع أو مزامنة: القائمة تُرسم من جديد.</summary>
    private void RefreshLivePanel()
    {
        _liveSentState = null;
        _liveSentStatus = null;
        RenderLivePanel();
    }
}
