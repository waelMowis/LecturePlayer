using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using LecturePlayer.Data;

namespace LecturePlayer.UI;

/// <summary>
/// نافذة منبثقة حقيقية لموقع في «مواقعي» (window.open بمقاس أو about:blank): الدخول بحساب Google أو Microsoft أو Apple
/// يفتح نافذة صغيرة يكلّمها الموقع عبر window.opener ثم يغلقها. بدونها يرى الموقع أن «المتصفح يمنع النوافذ المنبثقة».
/// نفس بيئة المواقع ونفس ملف التعريف: الكوكيز ومانع الإعلانات والـVPN كما في التبويب.
/// </summary>
internal sealed class SitePopup : Form
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.White };

    /// <summary>للفحص: آخر نافذة منبثقة فُتحت.</summary>
    internal static SitePopup? LastForTest;
    internal CoreWebView2? CoreForTest => _web.CoreWebView2;

    public SitePopup(CoreWebView2WindowFeatures f, Form? owner)
    {
        Text = "مسار";
        RightToLeft = RightToLeft.No;   // صفحة الموقع تحدد اتجاهها بنفسها
        BackColor = Color.White;
        ShowInTaskbar = true;
        StartPosition = FormStartPosition.Manual;
        MinimizeBox = false;
        try { Icon = owner?.Icon ?? (Application.OpenForms.Count > 0 ? Application.OpenForms[0]!.Icon : null); } catch { }
        Controls.Add(_web);
        var area = Screen.FromControl(owner ?? (Control)this).WorkingArea;
        int w = f.HasSize && f.Width > 0 ? LogicalToDeviceUnits((int)f.Width) : LogicalToDeviceUnits(500);
        int h = f.HasSize && f.Height > 0 ? LogicalToDeviceUnits((int)f.Height) : LogicalToDeviceUnits(650);
        ClientSize = new Size(Math.Clamp(w, LogicalToDeviceUnits(320), area.Width - 40), Math.Clamp(h, LogicalToDeviceUnits(320), area.Height - 60));
        Point at;
        if (f.HasPosition) at = new Point(LogicalToDeviceUnits((int)f.Left), LogicalToDeviceUnits((int)f.Top));
        else if (owner != null) at = new Point(owner.Left + (owner.Width - Width) / 2, owner.Top + (owner.Height - Height) / 2);
        else at = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
        Location = new Point(Math.Clamp(at.X, area.Left, Math.Max(area.Left, area.Right - Width)), Math.Clamp(at.Y, area.Top, Math.Max(area.Top, area.Bottom - Height)));
        HandleCreated += (_, _) => NativeMethods.UseDarkTitleBar(this);
        LastForTest = this;
    }

    /// <summary>يربط النافذة بطلب الصفحة (e.NewWindow) فيعود window.open بنافذة حقيقية. deferral أُخذ في الحدث نفسه.</summary>
    public async Task AttachAsync(CoreWebView2NewWindowRequestedEventArgs e, CoreWebView2Deferral deferral)
    {
        try
        {
            var env = await SiteWeb.EnvironmentAsync();
            var opts = env.CreateCoreWebView2ControllerOptions();
            opts.ProfileName = SiteWeb.ProfileName;
            await _web.EnsureCoreWebView2Async(env, opts);
            var core = _web.CoreWebView2;
            var s = core.Settings;
            s.AreDevToolsEnabled = false;
            s.IsStatusBarEnabled = false;
            core.WindowCloseRequested += (_, _) => { if (!IsDisposed) BeginInvoke(Close); };
            core.DocumentTitleChanged += (_, _) => { if (!IsDisposed) Text = (core.DocumentTitle.Length > 0 ? core.DocumentTitle + " — " : "") + "مسار"; };
            core.LaunchingExternalUriScheme += (_, x) => x.Cancel = true;
            // نافذة داخل النافذة (نادر): تفتح هنا نفسها
            core.NewWindowRequested += (_, x) => { x.Handled = true; if (SiteTools.IsAllowed(x.Uri)) core.Navigate(x.Uri); };
            // لا عناوين غريبة (file:، javascript:…) حتى لو بدأت النافذة about:blank
            core.NavigationStarting += (_, x) =>
            {
                if (!x.Uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase) && !SiteTools.IsAllowed(x.Uri)) x.Cancel = true;
            };
            e.NewWindow = core;
            e.Handled = true;
            Log.Info("site popup opened");
        }
        catch (Exception ex)
        {
            Log.Error("site popup", ex);
            e.Handled = true;
            if (!IsDisposed) BeginInvoke(Close);
        }
        finally { deferral.Complete(); }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.W)) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (LastForTest == this) LastForTest = null;
        base.OnFormClosed(e);
    }
}
