using System.Drawing.Drawing2D;
using System.Text.Json;
using LecturePlayer.Data;

namespace LecturePlayer.UI;

/// <summary>
/// «إضافة موقع» و«تعديل موقع»: صفحة sites.html?v=add في نافذة بلا إطار بحواف مستديرة فوق طبقة معتمة على «مسار».
/// الصفحة تطلب جلب الاسم والأيقونة (meta) وترسل «حفظ» ببياناتها، و<see cref="Validate"/> يقبلها أو يرد بسبب الرفض.
/// </summary>
internal sealed class SiteDialog : Form
{
    public sealed record Result(string Url, string Name, string Title, string Group, bool Fav, string? Icon);

    private readonly SitesWebView _page;
    private readonly object _init;
    private CancellationTokenSource? _metaCts;
    private string? _icon;

    /// <summary>يُرجع سبب الرفض (يظهر تحت الرابط) أو null للقبول.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<Result, string?>? Validate { get; set; }
    public Result? Value { get; private set; }
    internal SitesWebView PageForTest => _page;
    public void Render(object model) => _page.Render(model, force: true);
    /// <summary>للفحص: يُستدعى بعد أن تجهز الصفحة.</summary>
    internal static Action<SiteDialog>? SmokeHook;

    /// <summary>صفحة أخرى بنفس النافذة (مثل «إعدادات المتصفح» bset): «حفظ» يمر على هذا بدل <see cref="Validate"/>، ويُرجع سبب الرفض أو null.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<JsonElement, string?>? SaveRaw { get; set; }
    /// <summary>أوامر الصفحة الأخرى (غير ready وcancel وsave وmeta).</summary>
    public event Action<string, JsonElement>? Command;

    public SiteDialog(object init, string? icon, string mode = "add", int height = 545, int width = 0)
    {
        _page = new(mode) { Dock = DockStyle.Fill };
        _init = init;
        _icon = icon;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        KeyPreview = true;
        BackColor = Theme.Panel;
        RightToLeft = RightToLeft.Yes;
        ClientSize = new Size(LogicalToDeviceUnits(width > 0 ? width : mode == "add" ? 500 : 530), LogicalToDeviceUnits(height));
        Controls.Add(_page);
        _page.MessageReceived += msg => { if (!IsDisposed) BeginInvoke(() => OnMessage(msg)); };
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        RoundCorners();
        if (SmokeHook != null)
        {
            // الفحص الآلي لا يعلق أبدًا على نافذة لم تجهز صفحتها
            var guard = new System.Windows.Forms.Timer { Interval = 90_000 };
            guard.Tick += (_, _) => { guard.Dispose(); if (!IsDisposed && DialogResult == DialogResult.None) DialogResult = DialogResult.Cancel; };
            guard.Start();
        }
        _page.Render(_init, force: true);
        _ = _page.EnsureAsync();
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); RoundCorners(); }

    private void RoundCorners()
    {
        if (ClientSize.Width <= 0) return;
        int d = LogicalToDeviceUnits(28);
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
        if (keyData == Keys.Escape) { DialogResult = DialogResult.Cancel; return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void OnMessage(string msg)
    {
        JsonElement m;
        try { m = JsonDocument.Parse(msg).RootElement; } catch { return; }
        string S(string n) => m.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        switch (S("t"))
        {
            case "ready":
                {
                    HiddenUntilReadyForTest = Location.X < -10000;
                    // إطار واحد لترسم الصفحة محتواها ثم تظهر النافذة
                    var t = new System.Windows.Forms.Timer { Interval = 60 };
                    t.Tick += (_, _) => { t.Dispose(); Reveal(); };
                    t.Start();
                }
                _page.FocusPage();
                if (SmokeHook != null) { Reveal(); SmokeHook(this); }
                break;
            case "cancel": DialogResult = DialogResult.Cancel; break;
            case "meta": _ = FetchMetaAsync(S("url")); break;
            case "save" when SaveRaw != null:
                {
                    string? err = SaveRaw(m);
                    if (err != null) { _page.Render(new { err }, force: true); return; }
                    DialogResult = DialogResult.OK;
                    break;
                }
            case "save":
                {
                    var r = new Result(S("url"), S("name"), S("title"), S("group"),
                        m.TryGetProperty("fav", out var f) && f.ValueKind == JsonValueKind.True, _icon);
                    string? err = Validate?.Invoke(r);
                    if (err != null) { _page.Render(new { err }, force: true); return; }
                    Value = r;
                    DialogResult = DialogResult.OK;
                    break;
                }
            default: Command?.Invoke(S("t"), m); break;
        }
    }

    private async Task FetchMetaAsync(string input)
    {
        _metaCts?.Cancel();
        var cts = _metaCts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        string? url = SiteTools.Normalize(input);
        if (url == null) { _page.Render(new { err = "الرابط غير صحيح: اكتب عنوانًا مثل learn.microsoft.com" }, force: true); return; }
        SiteTools.Meta meta;
        bool ok;
        try { meta = await SiteTools.FetchMetaAsync(url, cts.Token); ok = true; }
        catch (Exception ex) { if (cts.IsCancellationRequested && _metaCts != cts) return; Log.Info("site meta: " + ex.Message); meta = new(null, null); ok = false; }
        if (IsDisposed || _metaCts != cts) return;
        if (!string.IsNullOrWhiteSpace(meta.Icon)) _icon = meta.Icon;
        _page.Render(new { meta = new { ok = ok && meta.Title != null, name = meta.Title, icon = meta.Icon } }, force: true);
    }

    /// <summary>
    /// يعرض النافذة فوق طبقة معتمة تغطي «مسار». الطبقة صورة معتمة من الشاشة نفسها (لا نافذة شفافة):
    /// تظهر كما هي في كل جهاز وفي صور الفحص، وصفحات WebView2 تحتها تُعتم أيضًا.
    /// </summary>
    public DialogResult ShowOver(Form owner)
    {
        var area = owner.RectangleToScreen(owner.ClientRectangle);
        Bitmap? shot = null;
        try
        {
            shot = new Bitmap(area.Width, area.Height);
            using var g = Graphics.FromImage(shot);
            g.CopyFromScreen(area.Location, Point.Empty, area.Size);
            using var dark = new SolidBrush(Color.FromArgb(107, 0, 0, 0));   // 42٪ أسود كما في التصميم
            g.FillRectangle(dark, 0, 0, area.Width, area.Height);
        }
        catch (Exception ex) { Log.Info("site dialog dim: " + ex.Message); shot?.Dispose(); shot = null; }
        // بلا وميض: الطبقة المعتمة تُرسم خارج الشاشة أولًا ثم تُنقل فوق «مسار» مرسومة كاملة،
        // والنافذة نفسها تبقى خارج الشاشة حتى تجهز صفحتها (لا مستطيل فارغ يظهر ثم يمتلئ).
        var offscreen = new Point(-32000, -32000);
        using var dim = new DimForm(shot) { Bounds = new Rectangle(offscreen, area.Size) };
        if (shot == null) dim.Opacity = 0.42;
        dim.Show(owner);
        dim.Refresh();
        dim.Location = area.Location;
        try
        {
            StartPosition = FormStartPosition.Manual;
            // داخل مساحة العمل في الشاشة دائمًا: «مسار» قد يكون أطول من الشاشة أو جزء منه خلف شريط المهام
            var wa = Screen.FromRectangle(area).WorkingArea;
            if (Height > wa.Height) Height = wa.Height;
            if (Width > wa.Width) Width = wa.Width;
            int x = area.Left + (area.Width - Width) / 2, y = area.Top + (area.Height - Height) / 2;
            _target = new Point(Math.Clamp(x, wa.Left, wa.Right - Width), Math.Clamp(y, wa.Top, wa.Bottom - Height));
            Location = offscreen;
            var guard = new System.Windows.Forms.Timer { Interval = 1500 };   // الصفحة تأخرت: تظهر النافذة على أي حال
            guard.Tick += (_, _) => { guard.Dispose(); Reveal(); };
            guard.Start();
            return ShowDialog(dim);
        }
        finally { dim.Close(); shot?.Dispose(); }
    }

    private Point? _target;

    /// <summary>الصفحة جاهزة: النافذة تنتقل إلى مكانها (رُسمت خارج الشاشة).</summary>
    private void Reveal()
    {
        if (_target is not { } t || IsDisposed) return;
        _target = null;
        Location = t;
        RevealedForTest = true;
    }

    internal bool RevealedForTest { get; private set; }
    /// <summary>للفحص: كانت النافذة خارج الشاشة حين جهزت صفحتها (لا مستطيل فارغ يظهر ثم يمتلئ).</summary>
    internal bool HiddenUntilReadyForTest { get; private set; }

    /// <summary>الطبقة المعتمة: صورة الشاشة المعتمة تُرسم في الخلفية مباشرة (بلا لون أسود قبلها).</summary>
    private sealed class DimForm : Form
    {
        private readonly Bitmap? _shot;
        public DimForm(Bitmap? shot)
        {
            _shot = shot;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.Black;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (_shot != null) e.Graphics.DrawImageUnscaled(_shot, 0, 0);
            else base.OnPaintBackground(e);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _metaCts?.Cancel(); try { _page.Dispose(); } catch { } }
        base.Dispose(disposing);
    }
}
