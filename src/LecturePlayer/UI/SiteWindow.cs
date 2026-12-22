namespace LecturePlayer.UI;

/// <summary>«افتح في نافذة مستقلة»: موقع في نافذة خاصة به (تُكبَّر وتُنقل إلى شاشة ثانية) بنفس شريط التصفح.</summary>
internal sealed class SiteWindow : Form
{
    public SiteBrowser Browser { get; }

    public SiteWindow(SiteBrowser browser, string title)
    {
        Browser = browser;
        Text = title;
        RightToLeft = RightToLeft.Yes;
        RightToLeftLayout = true;
        BackColor = Theme.Panel;
        StartPosition = FormStartPosition.CenterScreen;
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        Size = new Size(Math.Min(area.Width - 80, LogicalToDeviceUnits(1200)), Math.Min(area.Height - 60, LogicalToDeviceUnits(820)));
        MinimumSize = new Size(LogicalToDeviceUnits(520), LogicalToDeviceUnits(360));
        ShowIcon = true;
        ShowInTaskbar = true;
        try { Icon = Application.OpenForms.Count > 0 ? Application.OpenForms[0]!.Icon : null; } catch { }
        browser.Dock = DockStyle.Fill;
        Controls.Add(browser);
        browser.StateChanged += () => { if (!IsDisposed) Text = (browser.Title.Length > 0 ? browser.Title + " — " : "") + "مسار"; };
        HandleCreated += (_, _) => NativeMethods.UseDarkTitleBar(this);
        browser.FullscreenToggle += ToggleFullscreen;
        browser.PageFullscreenChanged += fs => BeginInvoke(() => { if (!IsDisposed && fs != _full) ToggleFullscreen(fs); });
    }

    // ملء الشاشة في النافذة المستقلة: بلا إطار وبحجم الشاشة التي هي عليها، والشريط يطفو كما في النافذة الرئيسية
    private bool _full;
    private Rectangle _prevBounds;
    private FormWindowState _prevState;

    private void ToggleFullscreen() => ToggleFullscreen(false);

    private void ToggleFullscreen(bool fromPage)
    {
        if (!_full)
        {
            _full = true;
            _prevState = WindowState;
            _prevBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Normal;
            Bounds = Screen.FromControl(this).Bounds;
            Browser.SetFullscreen(true, peek: !fromPage);
        }
        else
        {
            _full = false;
            Browser.SetFullscreen(false);
            FormBorderStyle = FormBorderStyle.Sizable;
            Bounds = _prevBounds;
            WindowState = _prevState;
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.W)) { Close(); return true; }
        if (Browser.HandleKey(keyData)) return true;
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
