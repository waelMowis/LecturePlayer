using System.Text.Json;
using LecturePlayer.Data;
using Microsoft.Web.WebView2.WinForms;

namespace LecturePlayer.UI;

/// <summary>
/// «📻 القنوات»: صفحة HTML (UI/Web/livepanel.html) داخل WebView2، تأخذ مكان المكتبة أثناء البث.
/// الصفحة ترسل أوامرها نصًا (JSON) ← <see cref="MessageReceived"/>، و«مسار» يرسل لها الحالة كلها بـ <see cref="Render"/>.
/// المتصفح يُجهَّز مرة واحدة عند أول فتح، ثم يبقى: التنقل بين القنوات لا يعيد تحميل الصفحة.
/// </summary>
internal sealed class LivePanelView : UserControl
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Theme.Panel };
    private readonly Label _empty = new() { Dock = DockStyle.Fill, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleCenter, Visible = false };
    private bool _starting;
    private bool _domReady;
    /// <summary>ما ينتظر جاهزية الصفحة: آخر حالة كاملة ثم التحديثات الصغيرة بعدها بالترتيب.</summary>
    private readonly List<string> _pending = new();
    private string? _lastSent, _lastFull;

    /// <summary>الصفحة رسمت أول حالة وأرسلت «ready».</summary>
    public bool PageReady { get; private set; }
    public bool Failed { get; private set; }
    public event Action<string>? MessageReceived;
    internal WebView2 WebForTest => _web;
    internal string LastSentForTest => _pending.Count > 0 ? _pending[^1] : _lastSent ?? "";

    public LivePanelView()
    {
        BackColor = Theme.Panel;
        RightToLeft = RightToLeft.Yes;
        Controls.Add(_web);
        Controls.Add(_empty);
    }

    public static string PageDir => Path.Combine(Storage.AppDataDir, "live");

    /// <summary>يجهّز WebView2 ويفتح الصفحة (مرة واحدة).</summary>
    public async Task EnsureAsync()
    {
        if (_starting) return;
        _starting = true;
        try
        {
            string file = WritePage();
            var env = await UdemyWeb.EnvironmentAsync();
            var opts = env.CreateCoreWebView2ControllerOptions();
            opts.ProfileName = "live";
            opts.IsInPrivateModeEnabled = true;   // لا ذاكرة على القرص: الصفحة محلية، والشعارات تُجلب في الجلسة فقط
            await _web.EnsureCoreWebView2Async(env, opts);
            ThemeManager.Attach(_web);
            var core = _web.CoreWebView2;
            var s = core.Settings;
            s.AreDevToolsEnabled = false;
            s.IsStatusBarEnabled = false;
            s.AreBrowserAcceleratorKeysEnabled = false;
            s.AreDefaultContextMenusEnabled = false;   // لا «إعادة تحميل» ولا «رجوع» من قائمة المتصفح
            s.IsZoomControlEnabled = false;
            s.IsSwipeNavigationEnabled = false;
            core.WebMessageReceived += (_, e) =>
            {
                string msg;
                try { msg = e.TryGetWebMessageAsString(); } catch { return; }
                if (msg.Contains("\"t\":\"ready\"", StringComparison.Ordinal)) PageReady = true;
                try { MessageReceived?.Invoke(msg); } catch (Exception ex) { Log.Error("live panel message", ex); }
            };
            core.DOMContentLoaded += (_, _) => { _domReady = true; Flush(); };
            // لا تنتقل الصفحة إلى غيرها (رابط مسحوب إليها مثلًا): تبقى القائمة
            core.NavigationStarting += (_, e) =>
            {
                if (!e.Uri.StartsWith("file:", StringComparison.OrdinalIgnoreCase) || !e.Uri.Contains("livepanel.html", StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
            };
            core.NewWindowRequested += (_, e) => e.Handled = true;
            // إعادة تحميل غير متوقعة (عملية المتصفح انهارت): الصفحة تُرسم ثانية بآخر حالة
            core.ProcessFailed += (_, e) =>
            {
                Log.Info("live panel webview process failed: " + e.ProcessFailedKind);
                _domReady = false; PageReady = false; if (_pending.Count == 0 && _lastFull != null) _pending.Add(_lastFull); _lastSent = null;
                try { core.Reload(); } catch { }
            };
            core.Navigate(new Uri(file).AbsoluteUri);
        }
        catch (Exception ex)
        {
            Log.Error("live panel webview", ex);
            Failed = true;
            _empty.Text = "تحتاج قائمة القنوات مكوّن WebView2 من Microsoft.\nاستخدم «بث مباشر» من قائمة «إنترنت».";
            _empty.Visible = true;
            _web.Visible = false;
            _starting = false;
        }
    }

    internal static string WritePage()
    {
        Directory.CreateDirectory(PageDir);
        string html = Path.Combine(PageDir, "livepanel.html");
        YtSearchView.CopyResource("livepanel.html", html);
        YtSearchView.CopyResource("ReadexPro.ttf", Path.Combine(PageDir, "ReadexPro.ttf"));
        return html;
    }

    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>يرسل الحالة كاملة (masarLive). نفس الحالة مرتين = لا شيء. قبل جاهزية الصفحة تنتظر آخر حالة فقط.</summary>
    public void Render(object model)
    {
        string json = JsonSerializer.Serialize(model, Json);
        if (json == _lastSent && _pending.Count == 0) return;
        _pending.Clear();
        _pending.Add(json);
        _lastFull = json;
        if (_web.DefaultBackgroundColor != Theme.Panel) { _web.DefaultBackgroundColor = Theme.Panel; BackColor = Theme.Panel; }
        Flush();
    }

    /// <summary>تحديث صغير (حالة القناة الشغالة) يُدمج في الحالة الموجودة بلا إرسال القوائم كلها.</summary>
    public void Patch(object model)
    {
        string json = JsonSerializer.Serialize(model, Json);
        if (json == _lastSent && _pending.Count == 0) return;
        if (_pending.Count == 0 && _lastFull == null) return;   // لا حالة كاملة بعد: التحديث يأتي معها
        _pending.Add(json);
        Flush();
    }

    private void Flush()
    {
        if (_pending.Count == 0 || !_domReady || _web.CoreWebView2 == null) return;
        foreach (string json in _pending)
        {
            _lastSent = json;
            try { _ = _web.CoreWebView2.ExecuteScriptAsync("window.masarLive && masarLive(" + json + ")"); }
            catch (Exception ex) { Log.Error("live panel send", ex); }
        }
        _pending.Clear();
    }

    /// <summary>ينقل التركيز إلى خانة البحث.</summary>
    public void FocusSearch()
    {
        try { _web.Focus(); } catch { }
        if (_web.CoreWebView2 == null) return;
        try { _ = _web.CoreWebView2.ExecuteScriptAsync("window.masarLiveFocusSearch && masarLiveFocusSearch()"); } catch { }
    }

    /// <summary>للفحص: يشغّل سطر JavaScript في الصفحة ويرجع نتيجته نصًا.</summary>
    internal async Task<string> EvalForTestAsync(string js)
    {
        if (_web.CoreWebView2 == null) return "";
        return UdemyWeb.Unwrap(await _web.CoreWebView2.ExecuteScriptAsync(js)) ?? "";
    }
}
