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
    private string _liveView = "main";
    private string _liveQuery = "";
    private List<LiveChannel> _liveFound = new();
    private int _liveMore;
    private bool _liveBusy;
    private CancellationTokenSource? _liveSearchCts;

    private List<LiveChannel> _liveSug = new();
    private string _liveSugStatus = "";
    private bool _liveSugLoading;

    // «كل القنوات»
    private string _liveAllKind = "radio";
    private string? _liveAllCountry, _liveAllGenre;
    private string _liveAllQuery = "";
    private List<LiveChannel> _liveAllRadio = new();
    private string _liveAllStatus = "";
    private bool _liveAllBusy;
    private CancellationTokenSource? _liveAllCts;
    /// <summary>نتائج الدليل في هذه الجلسة (نفس البلد/النوع/الاسم لا يُطلب مرتين).</summary>
    private static readonly Dictionary<string, (DateTime At, List<RadioStation> Items)> RadioCache = new();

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
        if (LivePanelShown) { _libraryPeek = true; SyncLivePanel(); return; }
        _libraryPeek = false;
        _livePanelOpen = true;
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
            // البث وقف (✕، أو محاضرة، أو الرئيسية): المكتبة ترجع
            _livePanelOpen = false;
            _libraryPeek = false;
        }
        if (live && !_wasLive) _livePanelOpen = false;   // من هنا البث نفسه يُبقيها
        _wasLive = live;
        if (_currentVideo != null) _livePanelOpen = false; // محاضرة: المكتبة

        bool want = !_fullscreen && !_libraryPeek && ((live && !RadioInBackground) || _livePanelOpen);
        if (want == (_livePanel is { Visible: true })) { if (want) RenderLivePanel(); return; }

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
            _sidePanel.Visible = true;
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
        if (_liveTab.Length == 0) _liveTab = _library.Live.Any(l => l.Favorite) ? "fav" : "sug";
    }

    // =====================================================================
    //  الحالة التي تُرسل إلى الصفحة
    // =====================================================================

    private sealed record LiveItem(string k, string n, string s, string? logo, bool fav, bool saved);

    /// <summary>القناة كما في المكتبة إن كانت محفوظة (المفضلة الصحيحة)، وإلا كما هي.</summary>
    private LiveChannel Saved(LiveChannel c) => _library.Live.FirstOrDefault(l => l.Id == c.Id) ?? c;

    private LiveItem LiveRow(LiveChannel c, string? sub = null)
    {
        c = Saved(c);
        _liveShown[c.Id] = c;
        sub ??= string.Join(" · ", new[] { c.Group, FirstTag(c.Tags) }.Where(s => !string.IsNullOrWhiteSpace(s)));
        string? logo = Uri.TryCreate(c.Logo, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? c.Logo : null;
        return new LiveItem(c.Id, c.Name, sub, logo, c.Favorite, _library.Live.Contains(c));
    }

    private static string? FirstTag(string? tags) =>
        string.IsNullOrWhiteSpace(tags) ? null : tags.Split(new[] { ',', '،' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();

    private List<LiveChannel> LiveFavorites => _library.Live.Where(l => l.Favorite).ToList();
    private List<LiveChannel> LiveRecent => _settings.LiveRecent.Select(Saved).ToList();
    /// <summary>«مقترحة»: الأكثر استماعًا في بلدك من الدليل، ثم البث الرسمي الجاهز (الحرمان والأخبار).</summary>
    private List<LiveChannel> LiveSuggested => _liveSug.Concat(LivePresets.Tv.Select(p => _library.Live.FirstOrDefault(l => l.Id == p.Id) ?? LivePresets.Copy(p))).ToList();

    private string LiveCurState()
    {
        if (_currentLive == null) return "";
        if (_liveReconnecting) return "connecting";
        return _mp.State switch { VLCState.Playing => "playing", VLCState.Paused => "paused", _ => "connecting" };
    }

    private void RenderLivePanel()
    {
        if (_livePanel is not { Visible: true } p) return;
        if (_liveTab == "sug" || !_library.Live.Any(l => l.Favorite)) _ = LoadLiveSuggestionsAsync();
        _liveShown.Clear();
        var sugIds = new HashSet<string>(_liveSug.Select(s => s.Id));
        object? all = null;
        if (_liveView == "all")
        {
            IEnumerable<LiveItem> items = _liveAllKind == "tv"
                ? LivePresets.Tv.Select(x => LiveRow(_library.Live.FirstOrDefault(l => l.Id == x.Id) ?? LivePresets.Copy(x)))
                    .Concat(_library.Live.Where(l => l.Kind == LiveKind.Tv && !l.Id.StartsWith("preset:", StringComparison.Ordinal)).Select(l => LiveRow(l)))
                : _liveAllRadio.Select(c => LiveRow(c, c.Group));
            var list = items.ToList();
            all = new
            {
                kind = _liveAllKind,
                countries = RadioBrowser.Countries.Select(c => new[] { c.Code, c.Name }),
                genres = RadioBrowser.Genres.Select(g => new[] { g.Tag, g.Name }),
                country = _liveAllCountry ??= DefaultLiveCountry(),
                genre = _liveAllGenre ??= "",
                q = _liveAllQuery,
                items = list,
                busy = _liveAllBusy,
                status = _liveAllKind == "tv"
                    ? (list.Count <= LivePresets.Tv.Count ? "أضف قنواتك من مصادرها الرسمية: «＋ قناة برابط» أو «استيراد ملف قنوات»." : $"{list.Count} قناة")
                    : (_liveAllStatus.Length > 0 ? _liveAllStatus : $"{list.Count} محطة")
            };
        }
        bool noFav = !_library.Live.Any(l => l.Favorite);
        var state = new
        {
            view = _liveView,
            tab = _liveTab,
            fav = LiveFavorites.Select(c => LiveRow(c)).ToList(),
            recent = LiveRecent.Select(c => LiveRow(c)).ToList(),
            sug = LiveSuggested.Select(c => LiveRow(c, sugIds.Contains(c.Id) ? "الأكثر استماعًا" : null)).ToList(),
            sugStatus = _liveSugStatus,
            q = _liveQuery,
            found = _liveQuery.Length > 0 ? _liveFound.Select(c => LiveRow(c, FoundSub(c))).ToList() : null,
            more = _liveMore,
            busy = _liveBusy,
            tip = noFav && _liveTab == "sug" ? "مفضلتك فارغة: هذه أكثر المحطات استماعًا في بلدك. اضغط ☆ لتحفظ أي قناة" : "",
            all,
            cur = _currentLive?.Id,
            curState = LiveCurState()
        };
        string json = JsonSerializer.Serialize(state);
        if (json == _liveSentState) return;
        _liveSentState = json;
        p.Render(state);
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

    /// <summary>مرة في الجلسة: الأكثر استماعًا في بلدك (للمستخدم الجديد بلا مفضلة، ولتبويب «مقترحة»).</summary>
    private async Task LoadLiveSuggestionsAsync()
    {
        if (_liveSugLoading || _liveSug.Count > 0 || SmokeNoNetwork) return;
        _liveSugLoading = true;
        try
        {
            var list = await RadioBrowser.SearchAsync(null, DefaultLiveCountry(), null, 20, CancellationToken.None, order: "clickcount");
            _liveSug = list.Select(s => s.ToChannel()).ToList();
            _liveSugStatus = _liveSug.Count == 0 ? "لا توجد محطات مقترحة الآن." : "";
        }
        catch (Exception ex)
        {
            Log.Info("live suggestions: " + ex.Message);
            _liveSugStatus = "تعذّر الوصول إلى دليل الراديو. تأكد من اتصال الإنترنت.";
            _ = Task.Delay(TimeSpan.FromMinutes(1)).ContinueWith(_ => Ui(() => { _liveSugLoading = false; }));
            RenderLivePanel();
            return;
        }
        _liveSugLoading = false;
        RenderLivePanel();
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
            case "tab": _liveTab = Str("v") ?? "fav"; RenderLivePanel(); break;
            case "q": _ = LiveSearchAsync(Str("q") ?? ""); break;
            case "step": if (m.TryGetProperty("d", out var d)) StepLive(d.GetInt32()); break;
            case "toggle": if (_currentLive != null) { ToggleLive(); } break;
            case "library": _libraryPeek = true; SyncLivePanel(); break;
            case "all":
                _liveView = "all";
                _liveAllQuery = Str("q") ?? "";
                if (_liveAllQuery.Length > 0) { _liveAllKind = "radio"; _liveAllCountry = ""; }
                _ = LiveDirectoryAsync();
                break;
            case "back": _liveView = "main"; RenderLivePanel(); break;
            case "kind": _liveAllKind = Str("v") == "tv" ? "tv" : "radio"; if (_liveAllKind == "radio") _ = LiveDirectoryAsync(); else RenderLivePanel(); break;
            case "filter": _liveAllCountry = Str("country") ?? ""; _liveAllGenre = Str("genre") ?? ""; _ = LiveDirectoryAsync(); break;
            case "addlink": AddLiveByLink(); break;
            case "import": ImportLiveM3u(); break;
        }
    }

    /// <summary>البحث في القائمة: قنواتك أولًا (فورًا)، ثم الدليل بالاسم.</summary>
    private async Task LiveSearchAsync(string q)
    {
        q = q.Trim();
        if (_liveView == "all") { _liveAllQuery = q; await LiveDirectoryAsync(); return; }
        _liveQuery = q;
        _liveSearchCts?.Cancel();
        if (q.Length == 0) { _liveFound.Clear(); _liveMore = 0; _liveBusy = false; RenderLivePanel(); return; }
        bool Match(LiveChannel c) => c.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || (c.Tags?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false);
        var local = _library.Live.Concat(LiveRecent).Concat(LiveSuggested).Where(Match).GroupBy(c => c.Id).Select(g => Saved(g.First()))
            .OrderByDescending(c => c.Favorite).ToList();
        _liveFound = local.Take(8).ToList();
        _liveMore = Math.Max(0, local.Count - 8);
        _liveBusy = q.Length >= 2 && !SmokeNoNetwork;
        RenderLivePanel();
        if (!_liveBusy) return;
        var cts = _liveSearchCts = new CancellationTokenSource();
        try
        {
            var found = await SearchRadioCachedAsync(q, "", "", 60, cts.Token);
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

    private static async Task<List<RadioStation>> SearchRadioCachedAsync(string? name, string code, string tag, int limit, CancellationToken ct)
    {
        string key = $"{code}|{tag}|{(name ?? "").Trim().ToLowerInvariant()}|{limit}";
        if (RadioCache.TryGetValue(key, out var hit) && DateTime.UtcNow - hit.At < TimeSpan.FromMinutes(30)) return hit.Items;
        var result = await RadioBrowser.SearchAsync(name, code, tag, limit, ct);
        RadioCache[key] = (DateTime.UtcNow, result);
        return result;
    }

    /// <summary>«كل القنوات › راديو»: الدليل بالبلد والنوع والاسم.</summary>
    private async Task LiveDirectoryAsync()
    {
        _liveAllCts?.Cancel();
        _liveAllCountry ??= DefaultLiveCountry();
        _liveAllGenre ??= "";
        if (_liveAllKind != "radio" || SmokeNoNetwork) { _liveAllBusy = false; RenderLivePanel(); return; }
        var cts = _liveAllCts = new CancellationTokenSource();
        _liveAllBusy = true;
        _liveAllStatus = "جارٍ البحث في دليل الراديو…";
        RenderLivePanel();
        try
        {
            var result = await SearchRadioCachedAsync(_liveAllQuery, _liveAllCountry, _liveAllGenre, 200, cts.Token);
            if (cts.IsCancellationRequested) return;
            _liveAllRadio = result.Select(s => s.ToChannel()).ToList();
            _liveAllStatus = result.Count == 0 ? "لا توجد محطات بهذا البحث. جرّب دولة أو نوعًا آخر." : "";
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            Log.Error("radio-search", ex);
            _liveAllStatus = "⚠ " + ex.Message;
        }
        _liveAllBusy = false;
        RenderLivePanel();
    }

    // =====================================================================
    //  التنقل: السابقة/التالية
    // =====================================================================

    /// <summary>القائمة التي يتنقل فيها PageUp/PageDown: الظاهرة الآن (بحث أو تبويب)، وإلا المفضلة ثم الأخيرة.</summary>
    private List<LiveChannel> LiveStepList()
    {
        if (_liveView == "main" && _liveQuery.Length > 0 && _liveFound.Count > 0) return _liveFound.Select(Saved).ToList();
        var tab = _liveTab switch { "recent" => LiveRecent, "sug" => LiveSuggested, _ => LiveFavorites };
        if (tab.Count > 1 && _currentLive != null && tab.Any(c => c.Id == _currentLive.Id)) return tab;
        foreach (var l in new[] { tab, LiveFavorites, LiveRecent, LiveSuggested })
            if (l.Count > 1 && (_currentLive == null || l.Any(c => c.Id == _currentLive.Id))) return l;
        return tab.Count > 0 ? tab : LiveFavorites.Count > 0 ? LiveFavorites : LiveRecent;
    }

    /// <summary>القناة التالية (+1) أو السابقة (-1): PageDown/PageUp و⏭ ⏮ أثناء البث.</summary>
    internal void StepLive(int dir)
    {
        var list = LiveStepList();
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
        r.Insert(0, new LiveChannel { Id = ch.Id, Name = ch.Name, Url = ch.Url, Kind = ch.Kind, Group = ch.Group, Tags = ch.Tags, Logo = ch.Logo, StationUuid = ch.StationUuid });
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
            if ((c.StationUuid != null && c.Kind == LiveKind.Radio) || c.Id.StartsWith("preset:", StringComparison.Ordinal))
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
        kind.SelectedIndex = _liveView == "all" && _liveAllKind == "radio" ? 1 : 0;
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
        _liveView = "main";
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
            _liveView = "all";
            _liveAllKind = "tv";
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
        RenderLivePanel();
    }
}
