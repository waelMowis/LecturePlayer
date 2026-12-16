using System.Text.Json;
using LecturePlayer.Data;
using Microsoft.Web.WebView2.WinForms;

namespace LecturePlayer.UI;

/// <summary>
/// صفحة «🌐 مواقعي» (UI/Web/sites.html) داخل WebView2 بأحد ثلاثة أوضاع: اللوحة مكان المكتبة (panel)،
/// ونافذة إضافة موقع أو تعديله (add)، وشريط التصفح فوق الموقع المفتوح (bar).
/// الصفحة ترسل أوامرها نصًا (JSON) ← <see cref="MessageReceived"/>، و«مسار» يرسل لها الحالة بـ <see cref="Render"/>.
/// </summary>
internal sealed class SitesWebView : UserControl
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Theme.Panel };
    private readonly Label _empty = new() { Dock = DockStyle.Fill, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleCenter, Visible = false };
    private readonly string _mode;
    private bool _starting, _domReady;
    private readonly List<string> _pending = new();
    private string? _lastSent;

    public bool PageReady { get; private set; }
    public bool Failed { get; private set; }
    public event Action<string>? MessageReceived;
    internal WebView2 WebForTest => _web;

    public SitesWebView(string mode)
    {
        _mode = mode;
        BackColor = Theme.Panel;
        RightToLeft = RightToLeft.Yes;
        Controls.Add(_web);
        Controls.Add(_empty);
    }

    public static string PageDir => Path.Combine(Storage.AppDataDir, "sites");

    public async Task EnsureAsync()
    {
        if (_starting) return;
        _starting = true;
        try
        {
            string file = WritePage();
            var env = await UdemyWeb.EnvironmentAsync();
            var opts = env.CreateCoreWebView2ControllerOptions();
            opts.ProfileName = "sitesui";
            opts.IsInPrivateModeEnabled = true;   // صفحة محلية: لا ذاكرة على القرص
            await _web.EnsureCoreWebView2Async(env, opts);
            ThemeManager.Attach(_web);
            var core = _web.CoreWebView2;
            var s = core.Settings;
            s.AreDevToolsEnabled = false;
            s.IsStatusBarEnabled = false;
            s.AreBrowserAcceleratorKeysEnabled = false;
            s.AreDefaultContextMenusEnabled = false;
            s.IsZoomControlEnabled = false;
            s.IsSwipeNavigationEnabled = false;
            core.WebMessageReceived += (_, e) =>
            {
                string msg;
                try { msg = e.TryGetWebMessageAsString(); } catch { return; }
                if (msg.Contains("\"t\":\"ready\"", StringComparison.Ordinal)) PageReady = true;
                try { MessageReceived?.Invoke(msg); } catch (Exception ex) { Log.Error("sites page message", ex); }
            };
            core.DOMContentLoaded += (_, _) => { _domReady = true; Flush(); };
            core.NavigationStarting += (_, e) =>
            {
                if (!e.Uri.StartsWith("file:", StringComparison.OrdinalIgnoreCase) || !e.Uri.Contains("sites.html", StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
            };
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.ProcessFailed += (_, e) =>
            {
                Log.Info("sites page process failed: " + e.ProcessFailedKind);
                _domReady = false; PageReady = false; _lastSent = null;
                try { core.Reload(); } catch { }
            };
            core.Navigate(new Uri(file).AbsoluteUri + "?v=" + _mode);
        }
        catch (Exception ex)
        {
            Log.Error("sites page webview", ex);
            Failed = true;
            _empty.Text = "تحتاج «مواقعي» مكوّن WebView2 من Microsoft.";
            _empty.Visible = true;
            _web.Visible = false;
            _starting = false;
        }
    }

    internal static string WritePage()
    {
        Directory.CreateDirectory(PageDir);
        string html = Path.Combine(PageDir, "sites.html");
        YtSearchView.CopyResource("sites.html", html);
        YtSearchView.CopyResource("ReadexPro.ttf", Path.Combine(PageDir, "ReadexPro.ttf"));
        return html;
    }

    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>يرسل حالة (masarSites). نفس الحالة مرتين = لا شيء. قبل جاهزية الصفحة تنتظر بالترتيب.</summary>
    public void Render(object model, bool force = false)
    {
        string json = JsonSerializer.Serialize(model, Json);
        if (!force && json == _lastSent && _pending.Count == 0) return;
        _pending.Add(json);
        if (_web.DefaultBackgroundColor != Theme.Panel) { _web.DefaultBackgroundColor = Theme.Panel; BackColor = Theme.Panel; }
        Flush();
    }

    private void Flush()
    {
        if (_pending.Count == 0 || !_domReady || _web.CoreWebView2 == null) return;
        foreach (string json in _pending)
        {
            _lastSent = json;
            try { _ = _web.CoreWebView2.ExecuteScriptAsync("window.masarSites && masarSites(" + json + ")"); }
            catch (Exception ex) { Log.Error("sites page send", ex); }
        }
        _pending.Clear();
    }

    public void FocusPage()
    {
        try { _web.Focus(); } catch { }
    }

    public void FocusSearch()
    {
        FocusPage();
        if (_web.CoreWebView2 == null) return;
        try { _ = _web.CoreWebView2.ExecuteScriptAsync("window.masarSitesFocusSearch && masarSitesFocusSearch()"); } catch { }
    }

    internal async Task<string> EvalForTestAsync(string js)
    {
        if (_web.CoreWebView2 == null) return "";
        return UdemyWeb.Unwrap(await _web.CoreWebView2.ExecuteScriptAsync(js)) ?? "";
    }
}
