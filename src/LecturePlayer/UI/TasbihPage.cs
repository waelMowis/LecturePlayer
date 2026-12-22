using System.Text.Json;
using LecturePlayer.Data;
using Microsoft.Web.WebView2.WinForms;

namespace LecturePlayer.UI;

/// <summary>
/// صفحة «المسبحة» في «عبادتي»: UI/Web/tasbih.html داخل WebView2. الصفحة تعدّ وترسل كل ضغطة ← <see cref="Command"/>،
/// والنافذة الرئيسية ترسل الأذكار ومكان العدّ بـ <see cref="Render"/>.
/// </summary>
internal sealed class TasbihPage : Panel
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Theme.Window };
    private readonly Label _empty = new() { Dock = DockStyle.Fill, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleCenter, Visible = false };
    private bool _started;
    private string? _pending;

    public bool PageReady { get; private set; }
    public event Action<JsonElement>? Command;

    public TasbihPage()
    {
        BackColor = Theme.Window;
        RightToLeft = RightToLeft.Yes;
        Controls.Add(_web);
        Controls.Add(_empty);
    }

    private static string PageDir => Path.Combine(Storage.AppDataDir, "tasbih-page");

    /// <summary>عند ظهور الصفحة: تُحمَّل أول مرة، ثم يأخذ العدّاد التركيز (المسافة تعدّ مباشرة).</summary>
    public async void OnShown()
    {
        _web.DefaultBackgroundColor = Theme.Window;
        if (_started) { FocusCounter(); return; }
        _started = true;
        try
        {
            Directory.CreateDirectory(PageDir);
            string html = Path.Combine(PageDir, "tasbih.html");
            YtSearchView.CopyResource("tasbih.html", html);
            YtSearchView.CopyResource("ReadexPro.ttf", Path.Combine(PageDir, "ReadexPro.ttf"));
            YtSearchView.CopyResource("AmiriQuran.ttf", Path.Combine(PageDir, "AmiriQuran.ttf"));
            var env = await UdemyWeb.EnvironmentAsync();
            var opts = env.CreateCoreWebView2ControllerOptions();
            opts.ProfileName = "tasbih";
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
                catch (Exception ex) { Log.Error("tasbih page message", ex); }
            };
            core.NavigationStarting += (_, ev) =>
            {
                if (!ev.Uri.StartsWith("file:", StringComparison.OrdinalIgnoreCase) || !ev.Uri.Contains("tasbih.html", StringComparison.OrdinalIgnoreCase)) ev.Cancel = true;
            };
            core.NewWindowRequested += (_, ev) => ev.Handled = true;
            core.ProcessFailed += (_, ev) =>
            {
                Log.Info("tasbih page process failed: " + ev.ProcessFailedKind);
                PageReady = false;
                Reloading?.Invoke();
                try { core.Reload(); } catch { }
            };
            core.Navigate(new Uri(html).AbsoluteUri);
        }
        catch (Exception ex)
        {
            Log.Error("tasbih webview", ex);
            _empty.Text = "تحتاج المسبحة مكوّن WebView2 من Microsoft.";
            _empty.Visible = true;
            _web.Visible = false;
        }
    }

    /// <summary>توقفت عملية الصفحة وستُحمَّل من جديد: تُرسل لها الحالة كاملة.</summary>
    public event Action? Reloading;

    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>الحالة كاملة. قبل جاهزية الصفحة تُحفظ آخر حالة وتُرسل عند جاهزيتها.</summary>
    public void Render(object model)
    {
        _pending = JsonSerializer.Serialize(model, Json);
        Flush();
    }

    /// <summary>أعداد اليوم وحدها (بعد مزامنة أو مع يوم جديد).</summary>
    public void RenderToday(Dictionary<string, int> today)
    {
        if (PageReady) Run("masarTasbih.render({today:" + JsonSerializer.Serialize(today, Json) + "})");
    }

    private void Flush()
    {
        if (_pending == null || !PageReady) return;
        string json = _pending;
        _pending = null;
        Run("masarTasbih.render(" + json + ")");
    }

    private void FocusCounter()
    {
        if (!PageReady || !Visible) return;
        _web.Focus();
        Run("masarTasbih.focus()");
    }

    private void Run(string js)
    {
        if (_web.CoreWebView2 is not { } c) return;
        try { _ = c.ExecuteScriptAsync(js); } catch (Exception ex) { Log.Error("tasbih page send", ex); }
    }

    internal async Task<string> EvalForTestAsync(string js) => _web.CoreWebView2 is { } c ? UdemyWeb.Unwrap(await c.ExecuteScriptAsync(js)) ?? "" : "";
}
