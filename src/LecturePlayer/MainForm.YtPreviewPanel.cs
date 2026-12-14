using System.Text.Json;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// معاينة نتائج «بحث في يوتيوب» كلوحة خفيفة: اللوحة نفسها داخل صفحة البحث (UI/Web/ytsearch.html) بمشغّل يوتيوب الرسمي،
/// فلا VLC ولا أداة يوتيوب ولا شباك منفصل. «في تبويب جديد» يفتحها في تبويب «▶ معاينة: …» بحجم أكبر (الصفحة نفسها في وضع tab=1).
/// فيديو منع صاحبه عرضه خارج يوتيوب: «شغّله في مشغّل مسار» يفتح المشغّل المنفصل القديم (<see cref="YtPreviewForm"/>).
/// </summary>
internal sealed partial class MainForm
{
    /// <summary>الفيديو المعروض في لوحة صفحة البحث (null = اللوحة مغلقة).</summary>
    private string? _ytPvUrl;
    /// <summary>مستوى صوت المعاينة (يبقى بين الفيديوهات حتى يُغلق البرنامج). -1 = مستوى المشغّل الرئيسي.</summary>
    private int _ytPvVol = -1;

    private YtSearchView? _pvView;
    private bool _pvOpen, _pvChromeWas;
    private string _pvUrl = "", _pvTitle = "";
    private object? _pvPayload;

    internal bool PvTabShown => _pvView is { Visible: true };
    internal bool PvOpenForTest => _pvOpen;
    internal YtSearchView? PvViewForTest => _pvView;
    internal string? YtPvUrlForTest => _ytPvUrl;

    private int YtPvVolume => _ytPvVol >= 0 ? _ytPvVol : _mp.Volume > 0 ? Math.Min(100, _mp.Volume) : 80;

    /// <summary>«في مكتبتك» ومكانها، أو «إلى: …» وجهة البحث.</summary>
    private object YtPvInfo(string url)
    {
        if (Moodle.YouTubeIdIn(url) is { } id && YtLibraryIndex().TryGetValue(id, out var v))
            return new { url, inLib = true, where = _library.FindCourseOf(v)?.Name ?? "مكتبتك" };
        return new { url, inLib = false, where = YtDestShort() };
    }

    private void SendPvInfo()
    {
        if (_ytPvUrl != null) _ytView?.Send(new { pv = YtPvInfo(_ytPvUrl) });
        if (_pvOpen && _pvView != null && _pvUrl.Length > 0) _pvView.Send(new { pv = YtPvInfo(_pvUrl) });
    }

    /// <summary>الصفحة فتحت المعاينة: المشغّل الرئيسي يقف (لا صوتان معًا)، ومكان الإضافة يصلها.</summary>
    private void YtPanelOpened(string url)
    {
        if (!MediaFiles.IsUrl(url)) return;
        _ytPvUrl = url;
        if (PlayingNow) PausePlayback();
        _ytView?.Send(new { pv = YtPvInfo(url) });
        Log.Info("yt preview panel: " + url);
    }

    /// <summary>أوامر لوحة المعاينة (من صفحة البحث أو من تبويب المعاينة). true = عُولج.</summary>
    private bool OnPvMessage(JsonElement m, string t, bool fromTab)
    {
        string S(string name) => m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        long L(string name) => m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long x) ? x : 0;
        switch (t)
        {
            case "preview": if (!fromTab) YtPanelOpened(S("url")); return true;
            case "pvclose":
                if (fromTab) ClosePvTab(); else _ytPvUrl = null;
                return true;
            case "pvadd": YtPvAdd(S("url"), S("title"), L("ms")); return true;
            case "pvvol": _ytPvVol = (int)Math.Clamp(L("v"), 0, 100); return true;
            case "pverr": Log.Info($"yt preview panel error {S("code")}: {S("url")}"); return true;
            case "pvvlc":
                _ytView?.PausePreview();
                _pvView?.PausePreview();
                YtPreview(S("url"), S("title"));
                return true;
            case "pvtab": OpenPvTab(m); return true;
            case "pvresults": ShowYtSearch(); return true;
        }
        return false;
    }

    /// <summary>«＋ أضف» في اللوحة: إلى وجهة البحث، بعنوان الفيديو ومدته حتى لو لم يعد في النتائج.</summary>
    private void YtPvAdd(string url, string title, long ms)
    {
        if (!MediaFiles.IsUrl(url)) return;
        if (_ytHits.Any(h => h.Url == url)) YtAddVideos(new List<string> { url });
        else YtAddEntries(new List<OnlineEntry> { new(url, string.IsNullOrWhiteSpace(title) ? url : title, ms) }, null, null, false);
        SendPvInfo();
    }

    // =====================================================================
    //  تبويب «▶ معاينة: …»
    // =====================================================================

    private void OpenPvTab(JsonElement m)
    {
        string S(string name) => m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        long L(string name) => m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long x) ? x : 0;
        bool B(string name) => m.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
        string url = S("url");
        if (!MediaFiles.IsUrl(url)) return;
        _ytPvUrl = null;   // اللوحة في صفحة البحث أُغلقت وانتقلت إلى التبويب
        _pvUrl = url;
        _pvTitle = S("title").Length > 0 ? S("title") : url;
        string src = S("src");
        _pvPayload = new
        {
            url, title = _pvTitle, channel = S("channel"), views = S("views"), ms = L("ms"), at = L("at"),
            vol = (int)Math.Clamp(L("vol"), 0, 100), muted = B("muted"), src = src.Length > 0 ? src : null,
            inLib = false, where = YtDestShort()
        };
        Log.Info("yt preview tab: " + url);
        if (_pvView is { IsDisposed: false } v && v.PageReady) { v.Send(new { pvOpen = _pvPayload }); v.Send(new { pv = YtPvInfo(url) }); }
        ShowPvTab();
    }

    private YtSearchView EnsurePvView()
    {
        if (_pvView is { IsDisposed: false } existing) return existing;
        var v = new YtSearchView(previewTab: true) { Dock = DockStyle.Fill, Visible = false };
        v.MessageReceived += msg => { if (!IsDisposed) BeginInvoke(() => OnPvTabMessage(msg)); };
        _videoArea.Controls.Add(v);
        _pvView = v;
        return v;
    }

    private void OnPvTabMessage(string msg)
    {
        JsonElement m;
        try { using var doc = JsonDocument.Parse(msg); m = doc.RootElement.Clone(); }
        catch { return; }
        string t = m.TryGetProperty("t", out var tv) && tv.ValueKind == JsonValueKind.String ? tv.GetString() ?? "" : "";
        if (t == "ready")
        {
            if (_pvPayload != null && _pvView != null) { _pvView.Send(new { pvOpen = _pvPayload }); _pvView.Send(new { pv = YtPvInfo(_pvUrl) }); }
            return;
        }
        if (t == "dlonly")
        {
            string url = m.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() ?? "" : "";
            if (!MediaFiles.IsUrl(url)) return;
            if (YtDownloadSeamForTest != null) YtDownloadSeamForTest(url, null); else OpenDownloadDialog(url);
            return;
        }
        OnPvMessage(m, t, fromTab: true);
    }

    internal void ShowPvTab()
    {
        if (!_pvOpen && _pvPayload == null) return;
        HideIbadaView();   // يخفي «عبادتي» و«خطتي» و«يوتيوب» و«المخططات» (وتبقى تبويباتها)
        _pvOpen = true;
        var v = EnsurePvView();
        if (!v.Visible)
        {
            if (_fullscreen) ToggleFullscreen();
            PauseUnlessRadio();
            _pvChromeWas = ControlChromeVisible;
            ControlChromeVisible = false;
            v.Visible = true;
            v.BringToFront();
        }
        _ = v.EnsureAsync();
        if (PlayingNow) PausePlayback();
        RefreshTabStrip();
    }

    /// <summary>فُتح محتوى أو شاشة أخرى: التبويب يبقى، والمعاينة تقف (الصوت لا يكمل في الخلفية).</summary>
    internal void HidePvTabView()
    {
        if (_pvView is not { Visible: true } v) return;
        v.PausePreview();
        v.Visible = false;
        ControlChromeVisible = _pvChromeWas;
        RefreshTabStrip();
    }

    /// <summary>✕ على تبويب المعاينة: يُغلق المتصفح كله (لا يبقى منه شيء في الذاكرة).</summary>
    internal void ClosePvTab()
    {
        bool was = PvTabShown;
        _pvOpen = false;
        HidePvTabView();
        _pvPayload = null; _pvUrl = ""; _pvTitle = "";
        if (_pvView is { } v)
        {
            _pvView = null;
            _videoArea.Controls.Remove(v);
            try { v.Dispose(); } catch (Exception ex) { Log.Info("yt preview tab dispose: " + ex.Message); }
        }
        if (!_ytOpen) YtSearchView.DeletePageDir();
        RefreshTabStrip();
        if (was && !IsActive && !ReaderShown && !PresentationShown && !YtSearchShown) GoHome();
    }

    /// <summary>نص تبويب المعاينة: «▶  معاينة: عنوان مختصر».</summary>
    private string PvTabText()
    {
        if (!_pvOpen) return "";
        string t = _pvTitle.Trim();
        if (t.Length > 26) t = t[..25].TrimEnd() + "…";
        return "▶  معاينة: " + Modern.Bidi(t);
    }
}
