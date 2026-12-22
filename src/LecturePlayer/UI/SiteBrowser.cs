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
    private readonly SitesWebView _ntp = new("ntp") { Dock = DockStyle.Fill, Visible = false };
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
    internal SitesWebView NewTabForTest => _ntp;
    /// <summary>الصفحة الجديدة ظاهرة (تبويب بلا رابط بعد).</summary>
    public bool IsNewTab => _ntp.Visible;

    /// <summary>تغيّر العنوان أو الرابط أو حالة التحميل.</summary>
    public event Action? StateChanged;
    /// <summary>الموقع طلب نافذة جديدة (رابط بـ target=_blank مثلًا): تُفتح تبويبًا.</summary>
    public event Action<string>? NewWindow;
    /// <summary>أمر من شريط التصفح (star، window، more…) بنصه كما وصل.</summary>
    public event Action<string>? BarMessage;
    /// <summary>زر ملء الشاشة في الشريط، أو F11، أو Esc وهي ممتلئة: المضيف يبدّل ملء الشاشة.</summary>
    public event Action? FullscreenToggle;
    /// <summary>الصفحة نفسها طلبت ملء الشاشة أو خرجت منه (فيديو يوتيوب داخل الموقع مثلًا).</summary>
    public event Action<bool>? PageFullscreenChanged;

    // ---------------- ملء الشاشة ----------------
    // الصفحة تملأ الشاشة كلها، وشريط التصفح يطفو فوقها: يظهر ثوانيَ عند الدخول (فيه زر الخروج)، ثم يختفي،
    // ويعود حين يقترب المؤشر من أعلى الشاشة. لا يُعاد ترتيب الصفحة عند ظهوره (يطفو ولا يزيحها).
    private bool _full;
    private DateTime _peekUntil;
    private System.Windows.Forms.Timer? _peekTimer;
    internal bool FullscreenForTest => _full;
    internal bool BarShownForTest => _bar.Visible;

    /// <summary>ملء الشاشة يبدأ (المضيف أخفى ما حول الصفحة) أو ينتهي.</summary>
    /// <param name="peek">يظهر الشريط ثوانيَ عند الدخول؛ لا يظهر إن كانت الصفحة هي التي طلبت (فيديو).</param>
    public void SetFullscreen(bool on, bool peek = true)
    {
        if (_full == on) return;
        _full = on;
        SuspendLayout();
        if (on)
        {
            _bar.Dock = DockStyle.None;
            _bar.SetBounds(0, 0, ClientSize.Width, LogicalToDeviceUnits(46));
            _bar.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _bar.BringToFront();
            _peekUntil = peek ? DateTime.UtcNow.AddSeconds(2.5) : DateTime.MinValue;   // يظهر أولًا ليُعرف زر الخروج
            _bar.Visible = peek;
            if (_bar.ContainsFocus && _web.Visible) _web.Focus();   // الضغطة على زر الشريط لا تُبقيه ظاهرًا
            _peekTimer ??= new System.Windows.Forms.Timer { Interval = 150 };
            _peekTimer.Tick -= PeekTick;
            _peekTimer.Tick += PeekTick;
            _peekTimer.Start();
        }
        else
        {
            _peekTimer?.Stop();
            _bar.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            _bar.Dock = DockStyle.Top;
            _bar.SendToBack();   // ترتيب الإرساء الأصلي: الشريط أولًا ثم الصفحة تملأ الباقي
            _bar.Visible = true;
            if (_web.CoreWebView2?.ContainsFullScreenElement == true)
                _ = _web.CoreWebView2.ExecuteScriptAsync("document.fullscreenElement && document.exitFullscreen()");
        }
        ResumeLayout(true);
        RenderBar();
    }

    private void PeekTick(object? sender, EventArgs e)
    {
        if (!_full || IsDisposed || !Visible) return;
        var r = RectangleToScreen(ClientRectangle);
        var p = Cursor.Position;
        bool inside = r.Contains(p);
        bool atTop = inside && p.Y <= r.Top + LogicalToDeviceUnits(6);
        bool overBar = _bar.Visible && inside && p.Y <= r.Top + _bar.Height + LogicalToDeviceUnits(12);
        bool show = atTop || overBar || DateTime.UtcNow < _peekUntil || _bar.ContainsFocus;
        if (show && !_bar.Visible) { _bar.Visible = true; _bar.BringToFront(); }
        else if (!show && _bar.Visible) _bar.Visible = false;
    }

    public SiteBrowser()
    {
        BackColor = Theme.Panel;
        _bar.Height = LogicalToDeviceUnits(46);
        Controls.Add(_web);
        Controls.Add(_ntp);
        Controls.Add(_empty);
        Controls.Add(_bar);
        _bar.MessageReceived += msg => { if (!IsDisposed) BeginInvoke(() => OnBar(msg)); };
        _ntp.MessageReceived += msg => { if (!IsDisposed) BeginInvoke(() => OnNewTab(msg)); };
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        _bar.Height = LogicalToDeviceUnits(46);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_full) _bar.Width = ClientSize.Width;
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
            if (Extension != null && SiteWeb.AllowMap?.Invoke() is { Count: > 0 } allow) _ = SiteWeb.ApplyAllowAsync(allow);
            await WatchBlockedAsync(core);
            var s = core.Settings;
            s.AreDevToolsEnabled = false;
            s.IsStatusBarEnabled = true;
            s.IsZoomControlEnabled = true;
            s.AreBrowserAcceleratorKeysEnabled = true;
            s.IsPasswordAutosaveEnabled = true;    // يحفظ كلمات المرور الجديدة داخل ملف المواقع على هذا الجهاز
            s.IsGeneralAutofillEnabled = true;
            core.NavigationStarting += (_, e) =>
            {
                if (NavLog.Count < 40) NavLog.Add("start " + SafeScheme(e.Uri) + (e.Uri.Length > 60 ? e.Uri[..60] : e.Uri));
                if (_allowErrorPage && (e.Uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || e.Uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase)))
                { _allowErrorPage = false; _onErrorPage = true; return; }
                if (IsMasarLink(e.Uri)) { e.Cancel = true; OnMasarLink(e.Uri); return; }
                _onErrorPage = false;
                if (!SiteTools.IsAllowed(e.Uri)) { e.Cancel = true; Log.Info("sites blocked navigation: " + SafeScheme(e.Uri)); return; }
                if ((e.IsUserInitiated || !e.IsRedirected) && !e.Uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) _lastTarget = e.Uri;
                Loading = true;
                Blocked = 0;
                BlockedLog.Clear();
                NetLog.Clear();
                Fire();
            };
            core.NavigationCompleted += (_, e) =>
            {
                if (NavLog.Count < 40) NavLog.Add($"done {e.IsSuccess} {e.WebErrorStatus} {e.HttpStatusCode}");
                Loading = false;
                Fire();
                if (!e.IsSuccess && VpnName != null && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled && _lastTarget != null)
                    _ = CheckVpnAsync(_lastTarget);
                // صفحة «الـVPN لا يستجيب» نفسها (about:blank من NavigateToString) لا تعني أن الـVPN عاد
                else if (e.IsSuccess && VpnDown && !_onErrorPage) { VpnDown = false; RenderBar(); }
                if (e.IsSuccess && !_onErrorPage) _ = AutofillAsync(core);
                // أول صفحة بعد تحميل مانع الإعلانات قد تُقطع (ConnectionAborted) فتبقى فارغة: نعيد فتحها مرة
                if (e.IsSuccess) _abortRetry = 0;
                else if (e.WebErrorStatus == CoreWebView2WebErrorStatus.ConnectionAborted && VpnName == null && _lastTarget != null && _abortRetry++ < 2)
                {
                    string again = _lastTarget;
                    Log.Info("site navigation aborted, retrying");
                    _ = Task.Delay(400).ContinueWith(_ => { try { BeginInvoke(() => { if (!IsDisposed && _lastTarget == again) Navigate(again); }); } catch { } });
                }
            };
            core.FrameCreated += (_, e) => TrackFrame(e.Frame);
            core.ContainsFullScreenElementChanged += (_, _) => { if (!IsDisposed) PageFullscreenChanged?.Invoke(core.ContainsFullScreenElement); };
            core.SourceChanged += (_, _) => Fire();
            core.HistoryChanged += (_, _) => Fire();
            core.DocumentTitleChanged += (_, _) => Fire();
            core.NewWindowRequested += (_, e) =>
            {
                // نافذة منبثقة حقيقية (بمقاس أو موقع، أو about:blank يملؤها الموقع): الدخول بحساب Google وأمثاله
                // يحتاج window.opener، فتبويب جديد لا يكفي ويظن الموقع أن النوافذ المنبثقة ممنوعة
                var f = e.WindowFeatures;
                bool blank = e.Uri.Length == 0 || e.Uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase);
                if (f.HasSize || f.HasPosition || blank)
                {
                    if (!blank && !SiteTools.IsAllowed(e.Uri)) { e.Handled = true; return; }
                    var deferral = e.GetDeferral();
                    var owner = FindForm();
                    var pop = new SitePopup(f, owner);
                    if (owner != null) pop.Show(owner); else pop.Show();
                    _ = pop.AttachAsync(e, deferral);
                    return;
                }
                // رابط عادي «في صفحة جديدة»: تبويب جديد
                e.Handled = true;
                if (SiteTools.IsAllowed(e.Uri)) NewWindow?.Invoke(e.Uri);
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

    /// <summary>عدد مرات ملء الدخول تلقائيًا (للفحص).</summary>
    internal int Autofilled { get; private set; }

    /// <summary>يملأ اسم المستخدم وكلمة المرور من الخزنة المشفّرة إن كانت للموقع كلمة محفوظة (دون ضغط «دخول»).</summary>
    private async Task AutofillAsync(CoreWebView2 core)
    {
        try
        {
            var list = PasswordVault.For(core.Source);
            if (list.Count == 0) return;
            await core.ExecuteScriptAsync(PasswordVault.FillScript(list[0]));
            Autofilled++;
        }
        catch (Exception ex) { Log.Info("autofill: " + ex.Message); }
    }

    /// <summary>مانع الإعلانات المحمّل في ملف المواقع، أو null.</summary>
    public CoreWebView2BrowserExtension? Extension { get; private set; }

    /// <summary>عدد الطلبات التي حجبها مانع الإعلانات في الصفحة الحالية.</summary>
    public int Blocked { get; private set; }
    /// <summary>نوع كل حجب في الصفحة الحالية (للفحص).</summary>
    internal List<string> BlockedLog { get; } = new();
    /// <summary>طلبات فشلت أو حُوّلت دون أن تُعدّ (للفحص فقط).</summary>
    internal List<string> NetLog { get; } = new();
    /// <summary>أحداث الملاحة (للفحص فقط).</summary>
    internal List<string> NavLog { get; } = new();
    private static string Short(string json) => json.Length > 260 ? json[..260] : json;

    /// <summary>
    /// العدّاد: الطلب الذي يحجبه مانع الإعلانات يفشل بـ ERR_BLOCKED_BY_CLIENT، ونراه من بروتوكول المطورين (Network.loadingFailed)
    /// دون أي عمل على كل طلب في «مسار». مخزن الاستجابات أصغر ما يمكن (لا نقرأ المحتوى).
    /// </summary>
    private async Task WatchBlockedAsync(CoreWebView2 core)
    {
        try
        {
            void Count(string what)
            {
                Blocked++;
                if (BlockedLog.Count < 50) BlockedLog.Add(what);
                if (!_blockedQueued && !IsDisposed)
                {
                    _blockedQueued = true;
                    BeginInvoke(() => { _blockedQueued = false; RenderBar(); });
                }
            }
            // محجوب: الطلب يفشل بـ ERR_BLOCKED_BY_CLIENT
            core.GetDevToolsProtocolEventReceiver("Network.loadingFailed").DevToolsProtocolEventReceived += (_, e) =>
            {
                if (SiteWeb.IsBlockedByClient(e.ParameterObjectAsJson)) Count("blocked");
                else if (NetLog.Count < 30) NetLog.Add("fail " + Short(e.ParameterObjectAsJson));
            };
            // أو مستبدَل: سكربتات الإعلانات (مثل adsbygoogle وgpt) يُستبدل بها ملف فارغ من داخل المانع حتى لا تنكسر الصفحة
            core.GetDevToolsProtocolEventReceiver("Network.requestWillBeSent").DevToolsProtocolEventReceived += (_, e) =>
            {
                if (SiteWeb.IsRedirectedByBlocker(e.ParameterObjectAsJson)) Count("redirected");
                else if (NetLog.Count < 30 && e.ParameterObjectAsJson.Contains("redirectResponse", StringComparison.Ordinal)) NetLog.Add("redir " + Short(e.ParameterObjectAsJson));
            };
            await core.CallDevToolsProtocolMethodAsync("Network.enable", "{\"maxTotalBufferSize\":65536,\"maxResourceBufferSize\":32768}");
        }
        catch (Exception ex) { Log.Error("sites blocked counter", ex); }
    }

    private bool _blockedQueued;

    /// <summary>حالة مانع الإعلانات للرابط: on، أو site (مستثنى)، أو off (متوقف عمومًا)، أو "" (غير متاح).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<string, string>? AdState { get; set; }

    /// <summary>اسم الـVPN المفعّل للمواقع (Cloudflare WARP أو عنوان البروكسي)، أو null.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string? VpnName { get; set; }

    /// <summary>حالة زر الـVPN في الشريط ({st, cc, engine}) من الـVPN المدمج، أو null (يُحسب من <see cref="VpnName"/>).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<object?>? VpnBar { get; set; }

    /// <summary>الـVPN المدمج (لا برنامج خارجي): نص صفحة «لا يستجيب» يختلف.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool VpnBuiltin { get; set; }

    /// <summary>بروكسي الـVPN لا يرد (آخر صفحة فشلت وفحص المنفذ فشل).</summary>
    public bool VpnDown { get; private set; }

    /// <summary>عنوان البروكسي لفحص «لا يستجيب».</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string? VpnProxy { get; set; }

    private string? _lastTarget;
    private bool _allowErrorPage;
    private bool _onErrorPage;

    /// <summary>روابط صفحة الخطأ: https://masar.invalid/retry أو /settings (لا تخرج للإنترنت أبدًا).</summary>
    private static bool IsMasarLink(string uri) =>
        Uri.TryCreate(uri, UriKind.Absolute, out var u) && u.Host.Equals("masar.invalid", StringComparison.OrdinalIgnoreCase);

    private void OnMasarLink(string uri)
    {
        string path = new Uri(uri).AbsolutePath.Trim('/');
        if (path == "retry" && _lastTarget != null) { VpnDown = false; RenderBar(); Navigate(_lastTarget); }
        else if (path == "settings") BarMessage?.Invoke("{\"t\":\"settings\"}");
    }

    private async Task CheckVpnAsync(string url)
    {
        if (VpnProxy == null) return;
        bool alive = await SiteVpn.PortOpenAsync(VpnProxy);
        if (IsDisposed || _web.CoreWebView2 == null) return;
        if (alive) { if (VpnDown) { VpnDown = false; RenderBar(); } return; }
        Log.Info("sites vpn not responding");
        VpnDown = true;
        RenderBar();
        ShowVpnError(url);
    }

    /// <summary>صفحة «الـVPN لا يستجيب» مكان الموقع: الموقع لا يُفتح بدون VPN من تلقاء نفسه.</summary>
    private void ShowVpnError(string url)
    {
        var p = Theme.Current;
        string H(Color c) => "#" + c.R.ToString("x2") + c.G.ToString("x2") + c.B.ToString("x2");
        string host = System.Net.WebUtility.HtmlEncode(SiteTools.HostOf(url));
        string name = System.Net.WebUtility.HtmlEncode(VpnName ?? "VPN");
        string html = $$"""
            <!DOCTYPE html><html lang="ar" dir="rtl"><head><meta charset="utf-8"><title>VPN لا يستجيب</title><style>
            body{margin:0;height:100vh;display:grid;place-items:center;background:{{H(p.Back)}};color:{{H(p.Text)}};font:14px/1.8 "Segoe UI",Tahoma,sans-serif}
            .c{max-width:460px;text-align:center;padding:24px}
            .i{width:64px;height:64px;border-radius:18px;margin:0 auto 14px;display:grid;place-items:center;background:{{H(p.Panel)}};border:1px solid {{H(p.Border)}};color:{{H(p.Danger)}};font-size:30px}
            h1{font-size:19px;color:{{H(p.Strong)}};margin:0 0 6px;font-weight:600}
            p{margin:0 0 18px;color:{{H(p.Muted)}}}
            a{display:inline-block;margin:0 4px;padding:8px 18px;border-radius:9px;text-decoration:none;font-weight:500;border:1px solid {{H(p.Border)}};color:{{H(p.Text)}};background:{{H(p.Panel)}}}
            a.pri{background:{{H(p.Accent)}};border-color:{{H(p.Accent)}};color:#fff}
            </style></head><body><div class="c"><div class="i">!</div>
            <h1>الـVPN لا يستجيب</h1>
            <p>{{(VpnBuiltin ? $"لم يُفتح «{host}» لأن الـVPN المدمج لم يتصل بعد. أعد المحاولة، أو أوقف الـVPN من زره في الشريط." : $"لم يُفتح «{host}» لأن «{name}» متوقف أو غير متصل. شغّل برنامج الـVPN ثم أعد المحاولة، أو غيّر الإعداد.")}}</p>
            <a class="pri" href="https://masar.invalid/retry">أعد المحاولة</a><a href="https://masar.invalid/settings">إعدادات المتصفح</a>
            </div></body></html>
            """;
        _allowErrorPage = true;
        try { _web.CoreWebView2.NavigateToString(html); } catch (Exception ex) { _allowErrorPage = false; Log.Error("sites vpn page", ex); }
    }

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
            case Keys.F11: FullscreenToggle?.Invoke(); return FullscreenToggle != null;
            case Keys.Escape when _full: FullscreenToggle?.Invoke(); return FullscreenToggle != null;
        }
        return false;
    }

    public void Navigate(string url)
    {
        if (url.Length == 0) { ShowNewTab(); return; }
        if (!SiteTools.IsAllowed(url)) return;
        if (_ntp.Visible) { _ntp.Visible = false; _web.Visible = true; }
        if (Url.Length == 0) { Url = url; RenderBar(); }
        // الـVPN المدمج يتصل الآن: الصفحة تنتظره (لا تُفتح مباشرة دون VPN)
        if (HoldNavigation?.Invoke() == true) { _held = url; Url = url; Loading = true; RenderBar(); StateChanged?.Invoke(); return; }
        if (NavLog.Count < 40) NavLog.Add("navigate " + (_web.CoreWebView2 == null ? "pending" : "now"));
        if (_web.CoreWebView2 == null) { _pendingUrl = url; return; }
        try { _web.CoreWebView2.Navigate(url); }
        catch (Exception ex) { Log.Error("site navigate", ex); }
    }

    private string? _held;

    /// <summary>هل تنتظر الصفحات الـVPN المدمج حتى يتصل؟ يحدده المضيف.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<bool>? HoldNavigation { get; set; }

    /// <summary>الـVPN المدمج اتصل (أو توقف): الصفحة المنتظرة تُفتح، وصفحة «لا يستجيب» تُعاد محاولتها.</summary>
    public void ReleaseHeld()
    {
        if (_held != null) { string u = _held; _held = null; Loading = false; Navigate(u); return; }
        if ((_onErrorPage || VpnDown) && _lastTarget != null) { VpnDown = false; RenderBar(); Navigate(_lastTarget); }
    }

    // ---------------- الصفحة الجديدة ----------------

    /// <summary>بيانات الصفحة الجديدة (المفضلة، والأخيرة، وحالة المانع والـVPN). يحددها المضيف.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<object>? NewTabData { get; set; }

    public void ShowNewTab()
    {
        _held = null;
        Url = "";
        Title = "صفحة جديدة";
        Loading = false;
        _web.Visible = false;
        _ntp.Visible = true;
        _ntp.BringToFront();
        _ = _ntp.EnsureAsync();
        RefreshNewTab();
        RenderBar();
        StateChanged?.Invoke();
        _ntp.FocusSearch();
    }

    public void RefreshNewTab()
    {
        if (_ntp.Visible && NewTabData != null) _ntp.Render(NewTabData(), force: true);
    }

    private void OnNewTab(string msg)
    {
        JsonElement m;
        try { m = JsonDocument.Parse(msg).RootElement; } catch { return; }
        string t = m.TryGetProperty("t", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        switch (t)
        {
            case "ready": RefreshNewTab(); _ntp.FocusSearch(); return;
            case "go": Go(m.TryGetProperty("url", out var u) ? u.GetString() ?? "" : ""); return;
            case "vpnpop":
                {
                    // نقطة الزر على الشاشة (الصفحة الجديدة، لا الشريط)
                    float k = DeviceDpi / 96f;
                    int x = m.TryGetProperty("x", out var xv) ? xv.GetInt32() : 0, y = m.TryGetProperty("y", out var yv) ? yv.GetInt32() : 0;
                    var pt = _ntp.PointToScreen(new Point((int)(x * k), (int)(y * k)));
                    BarMessage?.Invoke(JsonSerializer.Serialize(new { t = "vpnpop", sx = pt.X, sy = pt.Y }));
                    return;
                }
        }
    }

    /// <summary>ما كُتب في شريط العنوان أو الصفحة الجديدة: رابط أو اسم نطاق يُفتح، وغيرهما بحث في Google.</summary>
    public void Go(string input)
    {
        input = (input ?? "").Trim();
        if (input.Length == 0) { RenderBar(); return; }
        string? url = input.Contains(' ') ? null : SiteTools.Normalize(input);
        url ??= "https://www.google.com/search?q=" + Uri.EscapeDataString(input);
        Navigate(url);
        FocusSite();
    }

    public void GoBack() { try { if (_web.CoreWebView2?.CanGoBack == true) _web.CoreWebView2.GoBack(); } catch { } }
    public void GoForward() { try { if (_web.CoreWebView2?.CanGoForward == true) _web.CoreWebView2.GoForward(); } catch { } }
    /// <summary>تحديث: إن بقيت الصفحة فارغة (about:blank بعد فشل) يُفتح الرابط المطلوب من جديد.</summary>
    public void Reload()
    {
        try
        {
            var core = _web.CoreWebView2;
            if (core == null) return;
            if (_lastTarget != null && (core.Source ?? "").StartsWith("about:blank", StringComparison.OrdinalIgnoreCase) && !_onErrorPage) { Navigate(_lastTarget); return; }
            core.Reload();
        }
        catch { }
    }
    private int _abortRetry;
    public void Print() { try { _web.CoreWebView2?.ShowPrintUI(CoreWebView2PrintDialogKind.Browser); } catch (Exception ex) { Log.Error("site print", ex); } }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public double Zoom
    {
        get => _web.ZoomFactor;
        set { try { _web.ZoomFactor = Math.Clamp(value, 0.25, 5); } catch { } }
    }

    /// <summary>التبويب مخفي: صوت الموقع يُكتم ويتوقف ما يعمل فيه من فيديو وصوت (يوتيوب وغيره، ولو داخل إطار)،
    /// ويعود ما أوقفناه نحن فقط إلى العمل حين يرجع التبويب. الكتم وحده كان يترك الفيديو يكمل بلا صوت.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Muted
    {
        set
        {
            try
            {
                if (_web.CoreWebView2 == null) return;
                _web.CoreWebView2.IsMuted = value;
                _ = RunInAllFramesAsync(value ? PauseMediaScript : ResumeMediaScript);
            }
            catch { }
        }
    }

    private const string PauseMediaScript =
        "(()=>{const l=[];document.querySelectorAll('video,audio').forEach(m=>{try{if(!m.paused&&!m.ended){m.pause();l.push(m);}}catch(e){}});" +
        "window.__masarPaused=(window.__masarPaused||[]).concat(l);return l.length;})()";
    private const string ResumeMediaScript =
        "(()=>{const l=window.__masarPaused||[];window.__masarPaused=[];l.forEach(m=>{try{if(m.isConnected&&m.paused){const p=m.play();if(p&&p.catch)p.catch(()=>{});}}catch(e){}});return l.length;})()";

    // إطارات الصفحة (فيديو يوتيوب المضمّن في موقع آخر يعمل داخل iframe لا يصله سكربت الصفحة الرئيسية)
    private readonly List<CoreWebView2Frame> _frames = new();

    private void TrackFrame(CoreWebView2Frame f)
    {
        _frames.Add(f);
        f.Destroyed += (_, _) => _frames.Remove(f);
        try { f.FrameCreated += (_, e) => TrackFrame(e.Frame); } catch { }   // إطار داخل إطار (WebView2 1.0.2420+)
    }

    private async Task RunInAllFramesAsync(string script)
    {
        try
        {
            if (_web.CoreWebView2 is not { } core) return;
            await core.ExecuteScriptAsync(script);
            foreach (var f in _frames.ToArray())
                try { if (f.IsDestroyed() == 0) await f.ExecuteScriptAsync(script); } catch { }
        }
        catch (Exception ex) { Log.Info("site media pause: " + ex.Message); }
    }

    /// <summary>في الصفحة فيديو (لـ«أضف هذا الفيديو إلى دورة»). مهلة قصيرة كي لا تتأخر القائمة.</summary>
    internal async Task<bool> HasVideoAsync()
    {
        try
        {
            if (_web.CoreWebView2 is not { } core) return false;
            var t = core.ExecuteScriptAsync("[...document.querySelectorAll('video')].some(v=>v.currentSrc||v.src)?1:0");
            return await Task.WhenAny(t, Task.Delay(400)) == t && t.Result == "1";
        }
        catch { return false; }
    }

    /// <summary>للفحص: عدد الفيديو/الصوت الذي يعمل الآن في الصفحة الرئيسية.</summary>
    internal async Task<int> PlayingMediaCountAsync()
    {
        try
        {
            if (_web.CoreWebView2 is not { } core) return -1;
            string r = await core.ExecuteScriptAsync("[...document.querySelectorAll('video,audio')].filter(m=>!m.paused&&!m.ended).length");
            return int.TryParse(r, out int n) ? n : -1;
        }
        catch { return -1; }
    }

    public void FocusSite() { try { _web.Focus(); } catch { } }

    private void EditAddress() => _bar.Render(new { editing = true }, force: true);

    /// <summary>هل الصفحة محفوظة في «مواقعي» (لنجمة الشريط واسم المجموعة)؟ يحدده المضيف.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<string, (bool Saved, bool Fav, string? Group)>? SavedState { get; set; }

    private void Fire()
    {
        var core = _web.CoreWebView2;
        if (core != null && !_ntp.Visible)
        {
            string src = core.Source ?? "";
            if (src.Length > 0 && !src.StartsWith("about:", StringComparison.OrdinalIgnoreCase) && !src.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) Url = src;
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
            blocked = Blocked,
            full = _full,
            shield = AdState?.Invoke(Url) ?? "",
            vpn = VpnBar?.Invoke() is { } vb ? (VpnDown ? (object)new { st = "down", cc = "", engine = "" } : vb) : (object)new { st = VpnName == null ? "off" : VpnDown ? "down" : "on", cc = "", engine = "" }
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
            case "full": FullscreenToggle?.Invoke(); return;
            case "focus": FocusSite(); return;
            case "go":
                {
                    string input = "";
                    try { input = JsonDocument.Parse(msg).RootElement.GetProperty("url").GetString() ?? ""; } catch { }
                    Go(input);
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
            try { _ntp.Dispose(); } catch { }
            try { _peekTimer?.Dispose(); } catch { }
        }
        base.Dispose(disposing);
    }
}
