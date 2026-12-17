using System.Text.Json;
using LecturePlayer.Data;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace LecturePlayer.UI;

/// <summary>
/// نافذة «التنظيف والمساحة» (مساعدة ← التنظيف والمساحة…): صفحة UI/Web/cleanup.html داخل WebView2.
/// الصفحة ترسل أوامرها نصًا (JSON) ← <see cref="Command"/>، والنافذة الرئيسية ترسل الحالة كلها بـ <see cref="Render"/>.
/// <see cref="ClearProfileAsync"/> يمسح بيانات ملف متصفح مفتوح (المتصفح الداخلي «app» أو متصفح «مواقعي» «sites»).
/// </summary>
internal sealed class CleanupForm : Form
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Theme.Panel };
    private readonly Label _empty = new() { Dock = DockStyle.Fill, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleCenter, Visible = false };
    private bool _domReady;
    private string? _pending;

    public bool PageReady { get; private set; }
    public event Action<JsonElement>? Command;
    internal WebView2 WebForTest => _web;
    /// <summary>للفحص: هل متصفح «مواقعي» مفتوح (وإلا تُحذف ملفاته مباشرة).</summary>
    internal static Func<bool> SitesStarted = () => SiteWeb.Started;

    public CleanupForm()
    {
        Text = "التنظيف والمساحة — مسار";
        RightToLeft = RightToLeft.Yes;
        BackColor = Theme.Panel;
        ShowInTaskbar = true;
        KeyPreview = true;
        StartPosition = FormStartPosition.Manual;
        if (Theme.AppIcon is { } icon) Icon = icon;
        Controls.Add(_web);
        Controls.Add(_empty);
        HandleCreated += (_, _) => NativeMethods.UseDarkTitleBar(this);
    }

    /// <summary>مقاس التصميم (1366×740) أو أقل منه بقليل من مساحة الشاشة، في وسط شاشة النافذة الرئيسية.</summary>
    public void PlaceOver(Form owner)
    {
        var wa = Screen.FromControl(owner).WorkingArea;
        int w = Math.Min(LogicalToDeviceUnits(1366), wa.Width - LogicalToDeviceUnits(24));
        int h = Math.Min(LogicalToDeviceUnits(740), wa.Height - LogicalToDeviceUnits(24));
        MinimumSize = new Size(Math.Min(LogicalToDeviceUnits(980), wa.Width), Math.Min(LogicalToDeviceUnits(560), wa.Height));
        Bounds = new Rectangle(wa.Left + (wa.Width - w) / 2, wa.Top + (wa.Height - h) / 2, w, h);
        if (wa.Width < LogicalToDeviceUnits(1100) || wa.Height < LogicalToDeviceUnits(620)) WindowState = FormWindowState.Maximized;
    }

    public static string PageDir => Path.Combine(Storage.AppDataDir, "cleanup");

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        try
        {
            Directory.CreateDirectory(PageDir);
            string html = Path.Combine(PageDir, "cleanup.html");
            YtSearchView.CopyResource("cleanup.html", html);
            YtSearchView.CopyResource("ReadexPro.ttf", Path.Combine(PageDir, "ReadexPro.ttf"));
            var env = await UdemyWeb.EnvironmentAsync();
            var opts = env.CreateCoreWebView2ControllerOptions();
            opts.ProfileName = "cleanup";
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
                string msg;
                try { msg = ev.TryGetWebMessageAsString(); } catch { return; }
                JsonElement m;
                try { m = JsonDocument.Parse(msg).RootElement.Clone(); } catch { return; }
                if (m.TryGetProperty("a", out var a) && a.GetString() == "ready") { PageReady = true; Flush(); }
                try { Command?.Invoke(m); } catch (Exception ex) { Log.Error("cleanup page message", ex); }
            };
            core.DOMContentLoaded += (_, _) => { _domReady = true; Flush(); };
            core.NavigationStarting += (_, ev) =>
            {
                if (!ev.Uri.StartsWith("file:", StringComparison.OrdinalIgnoreCase) || !ev.Uri.Contains("cleanup.html", StringComparison.OrdinalIgnoreCase)) ev.Cancel = true;
            };
            core.NewWindowRequested += (_, ev) => ev.Handled = true;
            core.ProcessFailed += (_, ev) =>
            {
                Log.Info("cleanup page process failed: " + ev.ProcessFailedKind);
                _domReady = false; PageReady = false;
                try { core.Reload(); } catch { }
            };
            core.Navigate(new Uri(html).AbsoluteUri);
        }
        catch (Exception ex)
        {
            Log.Error("cleanup page webview", ex);
            _empty.Text = "تحتاج شاشة التنظيف مكوّن WebView2 من Microsoft.";
            _empty.Visible = true;
            _web.Visible = false;
        }
    }

    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>يرسل الحالة كلها (masarClean.render). قبل جاهزية الصفحة تُحفظ آخر حالة وتُرسل عند جاهزيتها.</summary>
    public void Render(object model)
    {
        _pending = JsonSerializer.Serialize(model, Json);
        if (_web.DefaultBackgroundColor != Theme.Panel) { _web.DefaultBackgroundColor = Theme.Panel; BackColor = Theme.Panel; }
        Flush();
    }

    private void Flush()
    {
        if (_pending == null || !_domReady || !PageReady || _web.CoreWebView2 == null) return;
        string json = _pending;
        _pending = null;
        try { _ = _web.CoreWebView2.ExecuteScriptAsync("window.masarClean && masarClean.render(" + json + ")"); }
        catch (Exception ex) { Log.Error("cleanup page send", ex); }
    }

    /// <summary>
    /// يمسح بيانات ملف متصفح ("app" = المتصفح الداخلي ليوديمي والمنصات، "sites" = متصفح «مواقعي») بواجهة WebView2 نفسها،
    /// عبر متحكّم مخفي على نفس الملف (فيتأثر به المفتوح منه الآن). يرجّع false إن لم يكن متصفح «مواقعي» مفتوحًا (تُحذف ملفاته مباشرة).
    /// </summary>
    public async Task<bool> ClearProfileAsync(string which, CoreWebView2BrowsingDataKinds kinds)
    {
        if (which == "sites" && !SitesStarted()) return false;
        CoreWebView2Controller? ctl = null;
        try
        {
            CoreWebView2Environment env;
            CoreWebView2ControllerOptions? opts = null;
            if (which == "sites")
            {
                env = await SiteWeb.EnvironmentAsync();
                opts = env.CreateCoreWebView2ControllerOptions();
                opts.ProfileName = SiteWeb.ProfileName;
            }
            else env = await UdemyWeb.EnvironmentAsync();
            ctl = opts != null ? await env.CreateCoreWebView2ControllerAsync(Handle, opts) : await env.CreateCoreWebView2ControllerAsync(Handle);
            ctl.IsVisible = false;
            await ctl.CoreWebView2.Profile.ClearBrowsingDataAsync(kinds);
            Log.Info($"cleanup: {which} profile cleared ({kinds})");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("cleanup clear " + which, ex);
            return which == "sites";   // المتصفح مفتوح لكن تعذّر المسح: لا نحذف ملفاته وهو يستعملها
        }
        finally
        {
            try { ctl?.Close(); } catch { }
        }
    }

    internal async Task<string> EvalForTestAsync(string js)
    {
        if (_web.CoreWebView2 == null) return "";
        return UdemyWeb.Unwrap(await _web.CoreWebView2.ExecuteScriptAsync(js)) ?? "";
    }
}
