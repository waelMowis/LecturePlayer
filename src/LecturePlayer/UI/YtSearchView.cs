using System.Text.Json;
using LecturePlayer.Data;
using Microsoft.Web.WebView2.WinForms;

namespace LecturePlayer.UI;

/// <summary>
/// شاشة «بحث في يوتيوب»: صفحة HTML (UI/Web/ytsearch.html) داخل WebView2 تملأ مساحة العرض.
/// الصفحة ترسل أوامرها نصًا (JSON) ← <see cref="MessageReceived"/>، و«مسار» يرسل لها الحالة بـ <see cref="Send"/>.
/// الصفحة وخطها يُكتبان في بيانات البرنامج ويُفتحان من هناك (الخط Readex Pro نفسه الذي في الدليل).
/// </summary>
internal sealed class YtSearchView : UserControl
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Theme.Panel };
    private readonly Label _empty = new() { Dock = DockStyle.Fill, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleCenter, Visible = false };
    private readonly List<string> _queue = new();
    private bool _starting;

    /// <summary>الصفحة حمّلت وأرسلت «ready».</summary>
    public bool PageReady { get; private set; }
    public event Action<string>? MessageReceived;
    internal WebView2 WebForTest => _web;
    /// <summary>للفحص: آخر ما أُرسل إلى الصفحة.</summary>
    internal string LastSentForTest { get; private set; } = "";

    /// <summary>عنوان الصفحة داخل المتصفح: https على اسم وهمي يقابل مجلدها (لا file://)،
    /// لأن مشغّل يوتيوب المضمَّن في المعاينة يرفض العمل في صفحة بلا عنوان (خطأ 153).</summary>
    internal const string Host = "ytsearch.masar";
    internal const string PageUrl = "https://" + Host + "/ytsearch.html";

    /// <summary>true = تبويب «▶ معاينة» المستقل (الصفحة نفسها في وضع المعاينة الكبيرة فقط).</summary>
    public bool IsPreviewTab { get; }

    public YtSearchView(bool previewTab = false)
    {
        IsPreviewTab = previewTab;
        BackColor = Theme.Panel;
        RightToLeft = RightToLeft.Yes;
        Controls.Add(_web);
        Controls.Add(_empty);
    }

    public static string PageDir => Path.Combine(Storage.AppDataDir, "ytsearch");

    /// <summary>يحذف مجلد الصفحة عند إغلاق البحث (يُكتب ثانية عند الفتح). المتصفح قد يمسك الملف لحظة: محاولة ثانية بعد قليل.</summary>
    public static void DeletePageDir()
    {
        static bool Try() { try { if (Directory.Exists(PageDir)) Directory.Delete(PageDir, true); return true; } catch { return false; } }
        if (Try()) return;
        int gen = _pageGen;   // فُتح البحث ثانية قبل المحاولة الثانية؟ لا تحذف الصفحة الجديدة
        _ = Task.Delay(1500).ContinueWith(_ => { if (gen == _pageGen && !Try()) Log.Info("ytsearch: page folder still in use, kept"); });
    }

    /// <summary>InPrivate: لا ذاكرة على القرص (للفحص).</summary>
    internal bool InPrivateForTest => _web.CoreWebView2?.Profile.IsInPrivateModeEnabled ?? false;

    /// <summary>يجهّز WebView2 ويفتح الصفحة (مرة واحدة).</summary>
    public async Task EnsureAsync()
    {
        if (_starting) return;
        _starting = true;
        try
        {
            string file = WritePage();
            // متصفح «خاص» (InPrivate) ببروفايل مستقل: صور النتائج وذاكرته في الذاكرة فقط،
            // فلا يبقى منها شيء على القرص بعد الإغلاق، ولا تختلط بجلسة يوديمي
            var env = await UdemyWeb.EnvironmentAsync();
            var opts = env.CreateCoreWebView2ControllerOptions();
            opts.ProfileName = "ytsearch";
            opts.IsInPrivateModeEnabled = true;
            await _web.EnsureCoreWebView2Async(env, opts);
            ThemeManager.Attach(_web);
            var s = _web.CoreWebView2.Settings;
            s.AreDevToolsEnabled = false;
            s.IsStatusBarEnabled = false;
            s.AreBrowserAcceleratorKeysEnabled = false;
            s.AreDefaultContextMenusEnabled = false;   // لا «إعادة تحميل» ولا «رجوع» من قائمة المتصفح
            s.IsZoomControlEnabled = false;
            _web.CoreWebView2.WebMessageReceived += (_, e) =>
            {
                string msg;
                try { msg = e.TryGetWebMessageAsString(); } catch { return; }
                if (msg.Contains("\"t\":\"ready\"", StringComparison.Ordinal)) { PageReady = true; Flush(); }
                try { MessageReceived?.Invoke(msg); } catch (Exception ex) { Log.Error("ytsearch message", ex); }
            };
            // الصفحة لا تنتقل إلى أي مكان آخر (رابط مسحوب إليها أو خطأ): تبقى شاشة البحث
            _web.CoreWebView2.NavigationStarting += (_, e) =>
            {
                if (!e.Uri.StartsWith(PageUrl, StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
            };
            // روابط مشغّل يوتيوب (شعاره، «شاهد على يوتيوب»): لا نوافذ جديدة
            _web.CoreWebView2.NewWindowRequested += (_, e) => e.Handled = true;
            _web.CoreWebView2.SetVirtualHostNameToFolderMapping(Host, Path.GetDirectoryName(file)!, Microsoft.Web.WebView2.Core.CoreWebView2HostResourceAccessKind.Allow);
            _web.CoreWebView2.Navigate(PageUrl + (IsPreviewTab ? "?tab=1" : ""));
        }
        catch (Exception ex)
        {
            Log.Error("ytsearch webview", ex);
            _empty.Text = "يحتاج البحث في يوتيوب مكوّن WebView2 من Microsoft.";
            _empty.Visible = true;
            _web.Visible = false;
            _starting = false;
        }
    }

    /// <summary>يكتب الصفحة وخطها في بيانات البرنامج (يُحدَّثان مع كل إصدار).</summary>
    private static volatile int _pageGen;

    internal static string WritePage()
    {
        _pageGen++;
        Directory.CreateDirectory(PageDir);
        string html = Path.Combine(PageDir, "ytsearch.html");
        CopyResource("ytsearch.html", html);
        CopyResource("ReadexPro.ttf", Path.Combine(PageDir, "ReadexPro.ttf"));
        return html;
    }

    internal static void CopyResource(string name, string target)
    {
        using var s = typeof(YtSearchView).Assembly.GetManifestResourceStream(name)
                      ?? throw new FileNotFoundException("الملف غير موجود داخل البرنامج: " + name);
        if (File.Exists(target) && new FileInfo(target).Length == s.Length)
        {
            // الحجم نفسه لا يعني المحتوى نفسه: الصفحة تُقارن كلها (صغيرة)، والخط يكفيه الحجم
            if (!name.EndsWith(".html", StringComparison.OrdinalIgnoreCase)) return;
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            if (ms.ToArray().AsSpan().SequenceEqual(File.ReadAllBytes(target))) return;
            File.WriteAllBytes(target, ms.ToArray());
            return;
        }
        using var o = File.Create(target);
        s.CopyTo(o);
    }

    /// <summary>يرسل حالة إلى الصفحة (masarYt). قبل جاهزيتها تنتظر بالترتيب.</summary>
    public void Send(object payload)
    {
        string json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        LastSentForTest = json;
        // آمن داخل <script>؟ لا يُحقن في HTML: يُمرَّر قيمةً لدالة عبر ExecuteScript، و«</» لا معنى له هنا
        _queue.Add(json);
        if (PageReady) Flush();
    }

    private void Flush()
    {
        if (_web.CoreWebView2 == null) return;
        foreach (string json in _queue)
        {
            try { _ = _web.CoreWebView2.ExecuteScriptAsync("window.masarYt && masarYt(" + json + ")"); }
            catch (Exception ex) { Log.Error("ytsearch send", ex); }
        }
        _queue.Clear();
    }

    /// <summary>يوقف المعاينة مؤقتًا (الشاشة اختفت: الصوت لا يكمل في الخلفية).</summary>
    public void PausePreview()
    {
        if (!PageReady || _web.CoreWebView2 == null) return;
        try { _ = _web.CoreWebView2.ExecuteScriptAsync("window.masarYtPreviewPause && masarYtPreviewPause()"); } catch { }
    }

    /// <summary>ينقل التركيز إلى خانة البحث.</summary>
    public void FocusSearch()
    {
        try { _web.Focus(); } catch { }
        Send(new { focus = true });
    }

    /// <summary>للفحص: عدد الصفوف الظاهرة في الصفحة.</summary>
    internal async Task<int> RowCountAsync()
    {
        if (_web.CoreWebView2 == null) return -1;
        string r = await _web.CoreWebView2.ExecuteScriptAsync("window.masarYtCount ? masarYtCount() : -1");
        return int.TryParse(r, out int n) ? n : -1;
    }

    /// <summary>للفحص: يشغّل سطر JavaScript في الصفحة ويرجع نتيجته نصًا.</summary>
    internal async Task<string> EvalForTestAsync(string js)
    {
        if (_web.CoreWebView2 == null) return "";
        return UdemyWeb.Unwrap(await _web.CoreWebView2.ExecuteScriptAsync(js)) ?? "";
    }

    /// <summary>للفحص: نص الصفحة الظاهر.</summary>
    internal async Task<string> TextAsync()
    {
        if (_web.CoreWebView2 == null) return "";
        return UdemyWeb.Unwrap(await _web.CoreWebView2.ExecuteScriptAsync("document.body.innerText")) ?? "";
    }
}
