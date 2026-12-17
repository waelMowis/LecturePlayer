using System.Drawing.Drawing2D;
using System.Text.Json;

namespace LecturePlayer.UI;

/// <summary>
/// لوحة الدرع تحت زر مانع الإعلانات في شريط التصفح (sites.html?v=shield): العدد، والحجب في هذا الموقع، وحالة الـVPN.
/// نافذة صغيرة بلا إطار تُغلق عند الضغط خارجها أو Esc، وارتفاعها على قدر محتواها.
/// </summary>
internal sealed class ShieldPopup : Form
{
    private readonly SitesWebView _page;
    private readonly object _init;
    private bool _sized;

    public event Action<string, JsonElement>? Command;
    internal SitesWebView PageForTest => _page;
    /// <summary>للفحص: آخر لوحة مفتوحة.</summary>
    internal static ShieldPopup? Last;

    /// <summary>mode: shield (لوحة الدرع) أو vpn (لوحة الـVPN).</summary>
    public string Mode { get; }

    public ShieldPopup(object init, string mode = "shield", int width = 330)
    {
        _init = init;
        Mode = mode;
        _page = new SitesWebView(mode) { Dock = DockStyle.Fill };
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        KeyPreview = true;
        BackColor = Theme.Panel;
        RightToLeft = RightToLeft.Yes;
        ClientSize = new Size(LogicalToDeviceUnits(width), LogicalToDeviceUnits(226));
        Controls.Add(_page);
        _page.MessageReceived += msg => { if (!IsDisposed) BeginInvoke(() => OnMessage(msg)); };
        Last = this;
    }

    /// <summary>يظهر تحت النقطة (الحافة اليمنى للزر على الشاشة)، داخل حدود الشاشة.</summary>
    public void ShowAt(Form owner, Point rightBottom)
    {
        var wa = Screen.FromPoint(rightBottom).WorkingArea;
        int x = Math.Clamp(rightBottom.X - Width + LogicalToDeviceUnits(6), wa.Left, wa.Right - Width);
        int y = Math.Clamp(rightBottom.Y + LogicalToDeviceUnits(4), wa.Top, wa.Bottom - Height);
        Location = new Point(x, y);
        Show(owner);
    }

    public void Render(object model)
    {
        _page.Render(model, force: true);
        // المحتوى تغيّر (حالة الـVPN مثلًا): الارتفاع على قدره بعد أن يُرسم
        _ = Task.Delay(150).ContinueWith(_ => { try { if (!IsDisposed) BeginInvoke(FitHeight); } catch { } });
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        RoundCorners();
        _page.Render(_init, force: true);
        _ = _page.EnsureAsync();
    }

    /// <summary>
    /// تبقى اللوحة مفتوحة وإن فقدت التركيز: فتح قفل الـVPN يعيد تشغيل متصفح المواقع (يتغيّر البروكسي)،
    /// فتنتقل الواجهة إلى صفحته الجديدة لحظة. اللوحة تعرض بعدها زر التشغيل بدل أن تختفي.
    /// </summary>
    internal bool HoldOpen { get; set; }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (HoldOpen) return;
        if (!IsDisposed && !Disposing) BeginInvoke(() => { if (!HoldOpen && !IsDisposed) Close(); });
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (Last == this) Last = null;
        base.OnFormClosed(e);
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); RoundCorners(); }

    private void RoundCorners()
    {
        if (ClientSize.Width <= 0) return;
        int d = LogicalToDeviceUnits(24);
        using var p = new GraphicsPath();
        var r = new Rectangle(0, 0, ClientSize.Width, ClientSize.Height);
        p.AddArc(r.Left, r.Top, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        Region?.Dispose();
        Region = new Region(p);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private async void FitHeight()
    {
        try
        {
            string h = await _page.EvalForTestAsync("String(window.masarSitesPopHeight ? masarSitesPopHeight() : 0)");
            if (IsDisposed || !int.TryParse(h, out int css) || css < 80) return;
            int px = (int)Math.Ceiling(css * DeviceDpi / 96.0) + 1;
            if (Math.Abs(ClientSize.Height - px) > 1) ClientSize = new Size(ClientSize.Width, px);
            _sized = true;
        }
        catch { }
    }

    internal bool SizedForTest => _sized;

    private void OnMessage(string msg)
    {
        JsonElement m;
        try { m = JsonDocument.Parse(msg).RootElement; } catch { return; }
        string t = m.TryGetProperty("t", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        switch (t)
        {
            case "ready": FitHeight(); _page.FocusPage(); return;
            case "close": Close(); return;
        }
        Command?.Invoke(t, m);
    }
}
