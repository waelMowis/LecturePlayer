using System.Text.Json;
using LecturePlayer.Data;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace LecturePlayer.UI;

/// <summary>
/// الشاشة الرئيسية: صفحة HTML (UI/Web/home.html) داخل WebView2، وهي نفسها التصميم الذي اعتمده المستخدم.
///
/// الفتح بلا وميض:
///  1) بعد كل عرض للرئيسية تُحفظ صورة منها (home/shot.png) مع الثيم والعرض.
///  2) عند التشغيل التالي تُرسم هذه الصورة في أول رسم للنافذة (فوق WebView2)، فالشاشة كاملة من اللحظة الأولى.
///  3) WebView2 يجهز تحتها ويرسم البيانات الحقيقية، ثم يرسل «ready» فتختفي الصورة: نفس الشكل في نفس المكان.
///  بلا صورة مناسبة (أول تشغيل، ثيم أو عرض مختلف): لون الخلفية فقط، ثم الشاشة كاملة مرة واحدة.
///
/// الصفحة ترسل أوامرها {a, id, x, y}، و«مسار» يرسل لها الحالة كلها بـ <see cref="Render"/> (لا تُرسل إن لم تتغير).
/// </summary>
internal sealed class HomeWebView : UserControl
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Theme.Back };
    private readonly ShotPanel _shot = new() { Dock = DockStyle.Fill };
    private string? _pending, _lastSent;
    private bool _starting, _domReady;
    /// <summary>الصورة تغطي الصفحة؟ (Visible لا يصلح هنا: يرجع false ما دامت النافذة الأم مخفية، فكانت الصورة لا تُزال أبدًا
    /// إن جهزت الصفحة والرئيسية مخفية، وتبقى الرئيسية فارغة)</summary>
    private bool _shotOn = true;
    private readonly System.Windows.Forms.Timer _hideShot = new() { Interval = 60 };
    private readonly System.Windows.Forms.Timer _saveShot = new() { Interval = 2500 };

    public bool PageReady { get; private set; }
    public bool Failed { get; private set; }
    /// <summary>أمر من الصفحة: الاسم، والمعرّف، ومكان الضغط على الشاشة، والمسارات (للإفلات).</summary>
    public event Action<string, string, Point, string[]>? Command;
    public event Action? FailedToStart;
    internal WebView2 WebForTest => _web;
    internal string LastSentForTest => _lastSent ?? "";
    internal bool ShotShownForTest => _shot.HasPicture;
    /// <summary>للفحص: الصورة (أو لون الخلفية) ما زالت فوق الصفحة.</summary>
    internal bool ShotCoveringForTest => _shotOn;

    private void HideShot() { _shotOn = false; _shot.Visible = false; _shot.Drop(); }
    internal int RendersForTest { get; private set; }

    public HomeWebView()
    {
        BackColor = Theme.Back;
        Controls.Add(_web);
        Controls.Add(_shot);
        _shot.BringToFront();
        _hideShot.Tick += (_, _) => { _hideShot.Stop(); HideShot(); };
        _saveShot.Tick += (_, _) => { _saveShot.Stop(); _ = SaveShotAsync(); };
    }

    public static string PageDir => Path.Combine(Storage.AppDataDir, "home");
    private static string ShotFile => Path.Combine(PageDir, "shot.png");
    private static string ShotMeta => Path.Combine(PageDir, "shot.json");

    /// <summary>صورة آخر رئيسية (إن كانت بنفس الثيم): تُرسم فورًا حتى تجهز الصفحة.</summary>
    public void LoadShot()
    {
        try
        {
            if (!File.Exists(ShotFile) || !File.Exists(ShotMeta)) return;
            var meta = JsonSerializer.Deserialize<ShotInfo>(File.ReadAllText(ShotMeta));
            if (meta == null || meta.Theme != Theme.Current.Key || meta.Version != CrashReport.Version) return;
            using var fs = File.OpenRead(ShotFile);
            _shot.SetPicture(new Bitmap(fs), meta.Width);
        }
        catch (Exception ex) { Log.Error("home shot load", ex); }
    }

    /// <summary>يجهّز WebView2 ويفتح الصفحة (مرة واحدة). يُنادى مبكرًا عند التشغيل ليجهز في الخلفية.</summary>
    public async Task EnsureAsync()
    {
        if (_starting) return;
        _starting = true;
        try
        {
            string file = WritePage();
            var env = await UdemyWeb.EnvironmentAsync();
            var opts = env.CreateCoreWebView2ControllerOptions();
            opts.ProfileName = "home";
            opts.IsInPrivateModeEnabled = true;   // لا ذاكرة على القرص: الصفحة محلية وكل بياناتها من البرنامج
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
            core.WebMessageReceived += OnMessage;
            core.DOMContentLoaded += (_, _) => { _domReady = true; Flush(); };
            // لا تنتقل الصفحة إلى غيرها (ملف مُفلت أو رابط): تبقى الرئيسية
            core.NavigationStarting += (_, e) =>
            {
                if (!e.Uri.StartsWith("file:", StringComparison.OrdinalIgnoreCase) || !e.Uri.EndsWith("home.html", StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
            };
            core.NewWindowRequested += (_, e) => e.Handled = true;
            // إعادة تحميل غير متوقعة (عملية المتصفح انهارت مثلًا): الصفحة تُرسم ثانية بآخر حالة
            core.ProcessFailed += (_, e) => { Log.Info("home webview process failed: " + e.ProcessFailedKind); _domReady = false; PageReady = false; _pending ??= _lastSent; _lastSent = null; try { core.Reload(); } catch { } };
            core.Navigate(new Uri(file).AbsoluteUri);
        }
        catch (Exception ex)
        {
            Log.Error("home webview", ex);
            Failed = true;
            HideShot();
            FailedToStart?.Invoke();
        }
    }

    internal static string WritePage()
    {
        Directory.CreateDirectory(PageDir);
        string html = Path.Combine(PageDir, "home.html");
        YtSearchView.CopyResource("home.html", html);
        YtSearchView.CopyResource("ReadexPro.ttf", Path.Combine(PageDir, "ReadexPro.ttf"));
        return html;
    }

    /// <summary>يرسل حالة الرئيسية كلها (masarHome.render). نفس الحالة مرتين = لا شيء.</summary>
    public void Render(object model)
    {
        string json = JsonSerializer.Serialize(model, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        if (json == _lastSent && _pending == null) return;
        _pending = json;
        if (_web.DefaultBackgroundColor != Theme.Back) { _web.DefaultBackgroundColor = Theme.Back; BackColor = Theme.Back; }
        Flush();
    }

    private void Flush()
    {
        if (_pending == null || !_domReady || _web.CoreWebView2 == null) return;
        string json = _pending;
        _pending = null;
        _lastSent = json;
        RendersForTest++;
        try { _ = _web.CoreWebView2.ExecuteScriptAsync("window.masarHome&&masarHome.render(" + json + ")"); }
        catch (Exception ex) { Log.Error("home render", ex); }
        if (PageReady && Visible) { _saveShot.Stop(); _saveShot.Start(); }
    }

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string a = "", id = "";
        var at = Cursor.Position;
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object) return;
            a = r.TryGetProperty("a", out var av) ? av.GetString() ?? "" : "";
            id = r.TryGetProperty("id", out var iv) ? iv.GetString() ?? "" : "";
        }
        catch { return; }
        if (a == "ready")
        {
            PageReady = true;
            if (_shotOn) { _hideShot.Stop(); _hideShot.Start(); }   // إطار إضافي حتى تُعرض الصفحة فعلًا، ثم تختفي الصورة
            _saveShot.Stop(); _saveShot.Start();
            return;
        }
        var paths = new List<string>();
        if (a == "drop" && e.AdditionalObjects != null)
            foreach (var o in e.AdditionalObjects)
                if (o is CoreWebView2File f && !string.IsNullOrEmpty(f.Path)) paths.Add(f.Path);
        try { Command?.Invoke(a, id, at, paths.ToArray()); }
        catch (Exception ex) { Log.Error("home command " + a, ex); }
    }

    /// <summary>صورة الرئيسية للفتح التالي (بعد أن تستقر الشاشة، وفي الخلفية).</summary>
    private async Task SaveShotAsync()
    {
        if (!PageReady || !Visible || _web.CoreWebView2 == null || ClientSize.Width < 200) return;
        try
        {
            using var ms = new MemoryStream();
            await _web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
            if (ms.Length < 1000) return;
            Directory.CreateDirectory(PageDir);
            File.WriteAllBytes(ShotFile, ms.ToArray());
            File.WriteAllText(ShotMeta, JsonSerializer.Serialize(new ShotInfo(Theme.Current.Key, ClientSize.Width, CrashReport.Version)));
        }
        catch (Exception ex) { Log.Error("home shot save", ex); }
    }

    internal sealed record ShotInfo(string Theme, int Width, string Version);

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _hideShot.Dispose(); _saveShot.Dispose(); _shot.Drop(); }
        base.Dispose(disposing);
    }

    /// <summary>
    /// لوحة الصورة: ترسمها من الزاوية العليا اليمنى إن كان عرض النافذة هو نفسه عرض الصورة،
    /// وإلا لون الخلفية فقط (صورة بعرض آخر تعني أن الشاشة ستتحرك عند ظهور الصفحة).
    /// </summary>
    private sealed class ShotPanel : Panel
    {
        private Bitmap? _bmp;
        private int _width;
        public bool HasPicture => _bmp != null;

        public ShotPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            BackColor = Theme.Back;
        }

        public void SetPicture(Bitmap b, int width) { Drop(); _bmp = b; _width = width; Invalidate(); }
        public void Drop() { _bmp?.Dispose(); _bmp = null; }

        protected override void OnPaint(PaintEventArgs e)
        {
            using var back = new SolidBrush(Theme.Back);
            e.Graphics.FillRectangle(back, ClientRectangle);
            if (_bmp != null && Math.Abs(_width - ClientSize.Width) <= 2)
                e.Graphics.DrawImageUnscaled(_bmp, 0, 0);
        }
    }
}
