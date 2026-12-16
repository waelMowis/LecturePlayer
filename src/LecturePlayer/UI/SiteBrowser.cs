using System.Text.Json;
using LecturePlayer.Data;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace LecturePlayer.UI;

/// <summary>
/// موقع مفتوح داخل «مسار»: شريط التصفح (sites.html?v=bar) فوق صفحة الموقع نفسها.
/// الموقع في ملف شخصي دائم «sites» داخل بيئة متصفح مستقلة (<see cref="SiteWeb"/>: مانع الإعلانات والـVPN)،
/// منفصل عن يوديمي وعن صفحات البرنامج، وتبقى جلسات الدخول بين التشغيلات.
/// يفتح http وhttps فقط، والنوافذ الجديدة التي يطلبها الموقع تُفتح تبويبًا جديدًا في «مسار» (<see cref="NewWindow"/>).
/// </summary>
internal sealed class SiteBrowser : UserControl
{
    private readonly SitesWebView _bar = new("bar") { Dock = DockStyle.Top };
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.White };
    private readonly Label _empty = new() { Dock = DockStyle.Fill, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleCenter, Visible = false };
    private bool _starting;
    private string? _pendingUrl;

    public string Url { get; private set; } = "";
    public string Title { get; private set; } = "";
    public bool Loading { get; private set; }
    public bool Failed { get; private set; }
    public bool Ready => _web.CoreWebView2 != null;
    internal WebView2 WebForTest => _web;
    internal SitesWebView BarForTest => _bar;

    /// <summary>تغيّر العنوان أو الرابط أو حالة التحميل.</summary>
    public event Action? StateChanged;
    /// <summary>الموقع طلب نافذة جديدة (رابط بـ target=_blank مثلًا): تُفتح تبويبًا.</summary>
    public event Action<string>? NewWindow;
    /// <summary>أمر من شريط التصفح (star، window، more…) بنصه كما وصل.</summary>
    public event Action<string>? BarMessage;

    public SiteBrowser()
    {
        BackColor = Theme.Panel;
        _bar.Height = LogicalToDeviceUnits(46);
        Controls.Add(_web);
        Controls.Add(_empty);
        Controls.Add(_bar);
        _bar.MessageReceived += msg => { if (!IsDisposed) BeginInvoke(() => OnBar(msg)); };
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        _bar.Height = LogicalToDeviceUnits(46);
    }

    public async Task EnsureAsync()
    {
        if (_starting) return;
        _starting = true;
        _ = _bar.EnsureAsync();
        try
        {
            // بيئة مستقلة للمواقع: مانع الإعلانات والـVPN لها وحدها (SiteWeb)
            var env = await SiteWeb.EnvironmentAsync();
            var opts = env.CreateCoreWebView2ControllerOptions();
            opts.ProfileName = SiteWeb.ProfileName;   // جلسات دخولك للمواقع تبقى على هذا الجهاز فقط
            await _web.EnsureCoreWebView2Async(env, opts);
            var core = _web.CoreWebView2;
            Extension = await SiteWeb.EnsureExtensionAsync(core.Profile);
            await WatchBlockedAsync(core);
            var s = core.Settings;
            s.AreDevToolsEnabled = false;
            s.IsStatusBarEnabled = true;
            s.IsZoomControlEnabled = true;
            s.AreBrowserAcceleratorKeysEnabled = true;
            core.NavigationStarting += (_, e) =>
            {
                if (!SiteTools.IsAllowed(e.Uri)) { e.Cancel = true; Log.Info("sites blocked navigation: " + SafeScheme(e.Uri)); return; }
                Loading = true;
                Blocked = 0;
                Fire();
            };
            core.NavigationCompleted += (_, e) => { Loading = false; Fire(); };
            core.SourceChanged += (_, _) => Fire();
            core.HistoryChanged += (_, _) => Fire();
            core.DocumentTitleChanged += (_, _) => Fire();
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (SiteTools.IsAllowed(e.Uri) && !e.Uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) NewWindow?.Invoke(e.Uri);
            };
            core.LaunchingExternalUriScheme += (_, e) => e.Cancel = true;   // mailto: وغيرها لا تفتح برامج من داخل صفحة
            core.ProcessFailed += (_, e) => Log.Info("site process failed: " + e.ProcessFailedKind);
            if (_pendingUrl != null) { string u = _pendingUrl; _pendingUrl = null; Navigate(u); }
        }
        catch (Exception ex)
        {
            Log.Error("site browser webview", ex);
            Failed = true;
            _empty.Text = "فتح المواقع داخل «مسار» يحتاج مكوّن WebView2 من Microsoft.";
            _empty.Visible = true;
            _web.Visible = false;
            _starting = false;
        }
    }

    /// <summary>مانع الإعلانات المحمّل في ملف المواقع، أو null.</summary>
    public CoreWebView2BrowserExtension? Extension { get; private set; }

    /// <summary>عدد الطلبات التي حجبها مانع الإعلانات في الصفحة الحالية.</summary>
    public int Blocked { get; private set; }

    /// <summary>
    /// العدّاد: الطلب الذي يحجبه مانع الإعلانات يفشل بـ ERR_BLOCKED_BY_CLIENT، ونراه من بروتوكول المطورين (Network.loadingFailed)
    /// دون أي عمل على كل طلب في «مسار». مخزن الاستجابات أصغر ما يمكن (لا نقرأ المحتوى).
    /// </summary>
    private async Task WatchBlockedAsync(CoreWebView2 core)
    {
        try
        {
            core.GetDevToolsProtocolEventReceiver("Network.loadingFailed").DevToolsProtocolEventReceived += (_, e) =>
            {
                if (!SiteWeb.IsBlockedByClient(e.ParameterObjectAsJson)) return;
                Blocked++;
                if (!_blockedQueued && !IsDisposed)
                {
                    _blockedQueued = true;
                    BeginInvoke(() => { _blockedQueued = false; RenderBar(); });
                }
            };
            await core.CallDevToolsProtocolMethodAsync("Network.enable", "{\"maxTotalBufferSize\":65536,\"maxResourceBufferSize\":32768}");
        }
        catch (Exception ex) { Log.Error("sites blocked counter", ex); }
    }

    private bool _blockedQueued;

    private static string SafeScheme(string uri)
    {
        int i = uri.IndexOf(':');
        return i > 0 && i < 20 ? uri[..i] : "?";
    }

    /// <summary>مفاتيح المتصفح (من ProcessCmdKey في النافذة التي تحمله؛ WebView2 يرفع إليها مفاتيح الاختصار). true = نُفّذ.</summary>
    public bool HandleKey(Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Control | Keys.L: EditAddress(); return true;
            case Keys.Alt | Keys.Left: GoBack(); return true;
            case Keys.Alt | Keys.Right: GoForward(); return true;
            case Keys.F5: Reload(); return true;
            case Keys.Control | Keys.P: Print(); return true;
            case Keys.Control | Keys.Oemplus: case Keys.Control | Keys.Add: Zoom += 0.1; return true;
            case Keys.Control | Keys.OemMinus: case Keys.Control | Keys.Subtract: Zoom -= 0.1; return true;
            case Keys.Control | Keys.D0: case Keys.Control | Keys.NumPad0: Zoom = 1; return true;
        }
        return false;
    }

    public void Navigate(string url)
    {
        if (!SiteTools.IsAllowed(url)) return;
        if (Url.Length == 0) { Url = url; RenderBar(); }
        if (_web.CoreWebView2 == null) { _pendingUrl = url; return; }
        try { _web.CoreWebView2.Navigate(url); }
        catch (Exception ex) { Log.Error("site navigate", ex); }
    }

    public void GoBack() { try { if (_web.CoreWebView2?.CanGoBack == true) _web.CoreWebView2.GoBack(); } catch { } }
    public void GoForward() { try { if (_web.CoreWebView2?.CanGoForward == true) _web.CoreWebView2.GoForward(); } catch { } }
    public void Reload() { try { _web.CoreWebView2?.Reload(); } catch { } }
    public void Print() { try { _web.CoreWebView2?.ShowPrintUI(CoreWebView2PrintDialogKind.Browser); } catch (Exception ex) { Log.Error("site print", ex); } }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public double Zoom
    {
        get => _web.ZoomFactor;
        set { try { _web.ZoomFactor = Math.Clamp(value, 0.25, 5); } catch { } }
    }

    /// <summary>التبويب مخفي: صوت الموقع يُكتم (لا يكمل فيديو في الخلفية بلا شاشة).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Muted
    {
        set { try { if (_web.CoreWebView2 != null) _web.CoreWebView2.IsMuted = value; } catch { } }
    }

    public void FocusSite() { try { _web.Focus(); } catch { } }

    private void EditAddress() => _bar.Render(new { editing = true }, force: true);

    /// <summary>هل الصفحة محفوظة في «مواقعي» (لنجمة الشريط واسم المجموعة)؟ يحدده المضيف.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<string, (bool Saved, bool Fav, string? Group)>? SavedState { get; set; }

    private void Fire()
    {
        var core = _web.CoreWebView2;
        if (core != null)
        {
            string src = core.Source ?? "";
            if (src.Length > 0 && !src.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) Url = src;
            Title = core.DocumentTitle ?? "";
        }
        RenderBar();
        StateChanged?.Invoke();
    }

    public void RenderBar()
    {
        var core = _web.CoreWebView2;
        var st = SavedState?.Invoke(Url) ?? (false, false, (string?)null);
        _bar.Render(new
        {
            url = Url,
            loading = Loading,
            canBack = core?.CanGoBack ?? false,
            canFwd = core?.CanGoForward ?? false,
            saved = st.Saved ? new { g = st.Group ?? "" } : null,
            fav = st.Fav,
            blocked = Blocked
        });
    }

    private void OnBar(string msg)
    {
        string t;
        try { t = JsonDocument.Parse(msg).RootElement.TryGetProperty("t", out var v) ? v.GetString() ?? "" : ""; } catch { return; }
        switch (t)
        {
            case "ready": RenderBar(); return;
            case "back": GoBack(); return;
            case "fwd": GoForward(); return;
            case "reload": Reload(); return;
            case "focus": FocusSite(); return;
            case "go":
                {
                    string input = "";
                    try { input = JsonDocument.Parse(msg).RootElement.GetProperty("url").GetString() ?? ""; } catch { }
                    input = input.Trim();
                    if (input.Length == 0) { RenderBar(); return; }
                    // رابط أو اسم نطاق يُفتح، وغيرهما بحث
                    string? url = input.Contains(' ') ? null : SiteTools.Normalize(input);
                    url ??= "https://www.google.com/search?q=" + Uri.EscapeDataString(input);
                    Navigate(url);
                    FocusSite();
                    return;
                }
        }
        BarMessage?.Invoke(msg);
    }

    /// <summary>نقطة من الشريط (بإحداثيات الصفحة) على الشاشة.</summary>
    public Point BarPointToScreen(int x, int y)
    {
        float k = DeviceDpi / 96f;
        return _bar.PointToScreen(new Point((int)(x * k), (int)(y * k)));
    }

    /// <summary>أيقونة الموقع كما يعرضها المتصفح (للتبويب)، أو null.</summary>
    public string? FaviconUri
    {
        get { try { return _web.CoreWebView2?.FaviconUri; } catch { return null; } }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            try { _web.Dispose(); } catch { }
            try { _bar.Dispose(); } catch { }
        }
        base.Dispose(disposing);
    }
}
