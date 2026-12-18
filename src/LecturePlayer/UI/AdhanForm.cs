using System.Text.Json;
using LecturePlayer.Data;
using Microsoft.Web.WebView2.WinForms;

namespace LecturePlayer.UI;

/// <summary>
/// نافذة الأذان (ملاحظة المستخدمين 6، التصميم المعتمد 2026-12-18 في designs/adhan-popup): تظهر عند دخول الوقت
/// في وسط النافذة الرئيسية، فيها الأذان الجاري، وركعات الفريضة وسننها الرواتب، والدعاء بعد الأذان.
/// صفحة UI/Web/adhan.html داخل WebView2: ترسل أوامرها {a} ← <see cref="Command"/>، وتُرسل الحالة بـ <see cref="Render"/>.
/// </summary>
internal sealed class AdhanForm : Form
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Theme.Panel };
    private bool _domReady;
    private string? _pending;
    private readonly Form _owner;

    public bool PageReady { get; private set; }
    public event Action<string>? Command;
    internal WebView2 WebForTest => _web;
    /// <summary>آخر نافذة أذان ظهرت (للفحص).</summary>
    internal static AdhanForm? Last;

    public AdhanForm(Form owner)
    {
        _owner = owner;
        Text = "الأذان — مسار";
        RightToLeft = RightToLeft.Yes;
        FormBorderStyle = FormBorderStyle.None;
        BackColor = Theme.Border;
        Padding = new Padding(1);
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        if (Theme.AppIcon is { } icon) Icon = icon;
        Controls.Add(_web);
        Size = new Size(LogicalToDeviceUnits(500), LogicalToDeviceUnits(600));
        Last = this;
    }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ClassStyle |= 0x00020000; return cp; }   // CS_DROPSHADOW
    }

    protected override bool ShowWithoutActivation => true;   // لا يسرق التركيز من كتابة جارية

    /// <summary>في وسط النافذة الرئيسية (أو شاشتها)، بالارتفاع الذي تطلبه الصفحة.</summary>
    private void Place(int cssHeight)
    {
        var wa = Screen.FromControl(_owner).WorkingArea;
        var r = _owner.WindowState == FormWindowState.Minimized || !_owner.Visible ? wa : Rectangle.Intersect(_owner.Bounds, wa);
        if (r.Width < 200 || r.Height < 200) r = wa;
        int w = Math.Min(LogicalToDeviceUnits(500), wa.Width - 16);
        int h = Math.Min((int)Math.Ceiling(cssHeight * _web.ZoomFactor * DeviceDpi / 96.0) + 2, wa.Height - 16);
        Bounds = new Rectangle(r.Left + (r.Width - w) / 2, Math.Max(wa.Top + 8, r.Top + (r.Height - h) / 2), w, h);
    }

    public static string PageDir => Path.Combine(Storage.AppDataDir, "adhan-page");

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Place(560);
        try
        {
            Directory.CreateDirectory(PageDir);
            string html = Path.Combine(PageDir, "adhan.html");
            YtSearchView.CopyResource("adhan.html", html);
            YtSearchView.CopyResource("ReadexPro.ttf", Path.Combine(PageDir, "ReadexPro.ttf"));
            var env = await UdemyWeb.EnvironmentAsync();
            var opts = env.CreateCoreWebView2ControllerOptions();
            opts.ProfileName = "adhan";
            opts.IsInPrivateModeEnabled = true;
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
                string msg;
                try { msg = ev.TryGetWebMessageAsString(); } catch { return; }
                JsonElement m;
                try { m = JsonDocument.Parse(msg).RootElement.Clone(); } catch { return; }
                string a = m.TryGetProperty("a", out var av) ? av.GetString() ?? "" : "";
                if (a == "ready") { PageReady = true; Flush(); return; }
                if (a == "size") { if (m.TryGetProperty("h", out var hv) && hv.TryGetInt32(out int h) && h > 100) Place(h); return; }
                try { Command?.Invoke(a); } catch (Exception ex) { Log.Error("adhan page message", ex); }
            };
            core.DOMContentLoaded += (_, _) => { _domReady = true; Flush(); };
            core.NavigationStarting += (_, ev) =>
            {
                if (!ev.Uri.StartsWith("file:", StringComparison.OrdinalIgnoreCase) || !ev.Uri.Contains("adhan.html", StringComparison.OrdinalIgnoreCase)) ev.Cancel = true;
            };
            core.NewWindowRequested += (_, ev) => ev.Handled = true;
            core.Navigate(new Uri(html).AbsoluteUri);
        }
        catch (Exception ex)
        {
            Log.Error("adhan page webview", ex);
            Close();   // بلا WebView2: يبقى شريط الأذان في البرنامج وحده
        }
    }

    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly Dictionary<string, object?> _state = new();

    /// <summary>يدمج التغييرات في الحالة ويرسلها كلها. قبل جاهزية الصفحة تُرسل عند جاهزيتها.</summary>
    public void Render(IReadOnlyDictionary<string, object?> patch)
    {
        foreach (var kv in patch) _state[kv.Key] = kv.Value;
        _pending = JsonSerializer.Serialize(_state, Json);
        Flush();
    }

    internal object? StateForTest(string key) => _state.GetValueOrDefault(key);
    internal Task<string> EvalForTestAsync(string js) => _web.CoreWebView2 is { } c ? c.ExecuteScriptAsync(js) : Task.FromResult("");

    private void Flush()
    {
        if (_pending == null || !_domReady || !PageReady || _web.CoreWebView2 == null) return;
        string json = _pending;
        _pending = null;
        try { _ = _web.CoreWebView2.ExecuteScriptAsync("window.masarAdhan && masarAdhan.render(" + json + ")"); }
        catch (Exception ex) { Log.Error("adhan page send", ex); }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (Last == this) Last = null;
        base.OnFormClosed(e);
    }
}
