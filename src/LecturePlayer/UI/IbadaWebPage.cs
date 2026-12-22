using System.Text.Json;
using LecturePlayer.Data;
using Microsoft.Web.WebView2.WinForms;

namespace LecturePlayer.UI;

/// <summary>
/// صفحة من صفحات «عبادتي» مكتوبة بـ HTML (UI/Web) داخل WebView2: المسبحة والأذكار. الصفحة ترسل ما يحدث ← <see cref="Command"/>،
/// والنافذة الرئيسية ترسل الحالة بـ <see cref="Render"/>.
/// </summary>
internal abstract class IbadaWebPage : Panel
{
    /// <summary>اسم المجلد والملف وملف التعريف والسجل (tasbih، adhkar).</summary>
    private readonly string _name;
    /// <summary>كائن الصفحة في JavaScript: فيه render(model) و focus().</summary>
    private readonly string _js;
    private readonly string _missing;
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Theme.Window };
    private readonly Label _empty = new() { Dock = DockStyle.Fill, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleCenter, Visible = false };
    private bool _started;
    private string? _pending;

    public bool PageReady { get; private set; }
    public event Action<JsonElement>? Command;

    protected IbadaWebPage(string name, string js, string missing)
    {
        _name = name; _js = js; _missing = missing;
        BackColor = Theme.Window;
        RightToLeft = RightToLeft.Yes;
        Controls.Add(_web);
        Controls.Add(_empty);
    }

    private string PageDir => Path.Combine(Storage.AppDataDir, _name + "-page");

    /// <summary>عند ظهور الصفحة: تُحمَّل أول مرة، ثم يأخذ العدّاد التركيز (المسافة تعدّ مباشرة).</summary>
    public async void OnShown()
    {
        _web.DefaultBackgroundColor = Theme.Window;
        if (_started) { FocusCounter(); return; }
        _started = true;
        try
        {
            Directory.CreateDirectory(PageDir);
            string html = Path.Combine(PageDir, _name + ".html");
            YtSearchView.CopyResource(_name + ".html", html);
            YtSearchView.CopyResource("ReadexPro.ttf", Path.Combine(PageDir, "ReadexPro.ttf"));
            YtSearchView.CopyResource("AmiriQuran.ttf", Path.Combine(PageDir, "AmiriQuran.ttf"));
            var env = await UdemyWeb.EnvironmentAsync();
            var opts = env.CreateCoreWebView2ControllerOptions();
            opts.ProfileName = _name;
            opts.IsInPrivateModeEnabled = true;   // صفحة محلية: لا ذاكرة على القرص
            await _web.EnsureCoreWebView2Async(env, opts);
            if (IsDisposed) return;
            ThemeManager.Attach(_web);
            var core = _web.CoreWebView2;
            var s = core.Settings;
            s.AreDevToolsEnabled = false;
            s.IsStatusBarEnabled = false;
            s.AreBrowserAcceleratorKeysEnabled = false;
            s.AreDefaultContextMenusEnabled = false;
            s.IsZoomControlEnabled = false;
            s.IsSwipeNavigationEnabled = false;
            core.WebMessageReceived += (_, ev) =>
            {
                try
                {
                    using var doc = JsonDocument.Parse(ev.TryGetWebMessageAsString());
                    var m = doc.RootElement;
                    if (m.GetProperty("a").GetString() == "ready") { PageReady = true; Flush(); FocusCounter(); }
                    else Command?.Invoke(m);
                }
                catch (Exception ex) { Log.Error(_name + " page message", ex); }
            };
            core.NavigationStarting += (_, ev) =>
            {
                if (!ev.Uri.StartsWith("file:", StringComparison.OrdinalIgnoreCase) || !ev.Uri.Contains(_name + ".html", StringComparison.OrdinalIgnoreCase)) ev.Cancel = true;
            };
            core.NewWindowRequested += (_, ev) => ev.Handled = true;
            core.ProcessFailed += (_, ev) =>
            {
                Log.Info(_name + " page process failed: " + ev.ProcessFailedKind);
                PageReady = false;
                Reloading?.Invoke();
                try { core.Reload(); } catch { }
            };
            core.Navigate(new Uri(html).AbsoluteUri);
        }
        catch (Exception ex)
        {
            Log.Error(_name + " webview", ex);
            _empty.Text = _missing;
            _empty.Visible = true;
            _web.Visible = false;
        }
    }

    /// <summary>توقفت عملية الصفحة وستُحمَّل من جديد: تُرسل لها الحالة كاملة.</summary>
    public event Action? Reloading;

    protected static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>الحالة كاملة. قبل جاهزية الصفحة تُحفظ آخر حالة وتُرسل عند جاهزيتها.</summary>
    public void Render(object model)
    {
        _pending = JsonSerializer.Serialize(model, Json);
        Flush();
    }

    private void Flush()
    {
        if (_pending == null || !PageReady) return;
        string json = _pending;
        _pending = null;
        Run(_js + ".render(" + json + ")");
    }

    private void FocusCounter()
    {
        if (!PageReady || !Visible) return;
        _web.Focus();
        Run(_js + ".focus()");
    }

    protected void Run(string js)
    {
        if (_web.CoreWebView2 is not { } c) return;
        try { _ = c.ExecuteScriptAsync(js); } catch (Exception ex) { Log.Error(_name + " page send", ex); }
    }

    internal async Task<string> EvalForTestAsync(string js) => _web.CoreWebView2 is { } c ? UdemyWeb.Unwrap(await c.ExecuteScriptAsync(js)) ?? "" : "";
}
