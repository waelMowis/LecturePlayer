using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace LecturePlayer.UI;

/// <summary>
/// «المخططات»: صفحة Diagrams/diagrams.html (شريط «مسار») وفيها محرر المخططات (drawio، Apache 2.0) من فولدر Diagrams/drawio
/// جنب البرنامج — بدون إنترنت. الصفحة لا تحفظ شيئًا: كل تعديل رسالة (Message)، والبرنامج يرد بـ masar.* فيها.
/// </summary>
internal sealed class DiagramView : UserControl
{
    public const string Host = "diagrams.masar";
    public static string Dir => Path.Combine(AppContext.BaseDirectory, "Diagrams");
    /// <summary>ملفات المحرر موجودة جنب البرنامج (في المثبّت دايمًا؛ وفي نسخة التطوير لو اتجهّزت بـ tools/drawio).</summary>
    public static bool EditorInstalled => File.Exists(Path.Combine(Dir, "diagrams.html")) && File.Exists(Path.Combine(Dir, "drawio", "index.html"));

    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly Label _empty = new() { Dock = DockStyle.Fill, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleCenter, Visible = false, Font = new Font("Segoe UI", 11f) };
    private Task? _init;
    private readonly List<string> _queue = new();

    /// <summary>رسالة من الصفحة (كائن JSON فيه t = نوعها).</summary>
    public event Action<JsonElement>? Message;
    /// <summary>الصفحة حمّلت ونادت «ready».</summary>
    public bool PageReady { get; private set; }
    /// <summary>المحرر نفسه جاهز (بعت init).</summary>
    public bool EditorReady { get; private set; }
    internal WebView2 Web => _web;

    public DiagramView()
    {
        Dock = DockStyle.Fill;
        BackColor = Color.FromArgb(30, 30, 30);
        RightToLeft = RightToLeft.Yes;
        _web.DefaultBackgroundColor = BackColor;
        Controls.Add(_web);
        Controls.Add(_empty);
    }

    /// <summary>النمط الفاتح للمحرر والشريط (يتحدد قبل أول فتح؛ بعد كده الصفحة نفسها بتبدّل).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Light { get; set; }

    public Task EnsureAsync() => _init ??= InitAsync();

    private async Task InitAsync()
    {
        if (!EditorInstalled)
        {
            ShowEmpty("ملفات «المخططات» غير موجودة بجانب البرنامج. أعد تثبيت «مسار» من آخر إصدار.");
            return;
        }
        try
        {
            await UdemyWeb.InitAsync(_web);
            var core = _web.CoreWebView2;
            core.SetVirtualHostNameToFolderMapping(Host, Dir, CoreWebView2HostResourceAccessKind.DenyCors);
            core.Settings.AreDefaultContextMenusEnabled = false;   // لا «إعادة تحميل» من قائمة المتصفح (المحرر له قائمته)
            core.Settings.IsZoomControlEnabled = false;
            core.WebMessageReceived += OnMessage;
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.NavigationStarting += (_, e) =>
            {
                if (!e.Uri.StartsWith("https://" + Host + "/", StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
            };
            // الإطار الداخلي (المحرر) كمان مايروحش لأي مكان بره الفولدر
            core.FrameNavigationStarting += (_, e) =>
            {
                if (!e.Uri.StartsWith("https://" + Host + "/", StringComparison.OrdinalIgnoreCase) && !e.Uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
            };
            core.Navigate($"https://{Host}/diagrams.html" + (Light ? "?light=1" : ""));
        }
        catch (Exception ex)
        {
            Data.Log.Error("diagrams webview", ex);
            ShowEmpty("تحتاج «المخططات» مكوّن WebView2 من Microsoft (يأتي مع Windows 10 و11 المحدّثة).");
        }
    }

    private void ShowEmpty(string text)
    {
        _empty.Text = text;
        _empty.Visible = true;
        _web.Visible = false;
        _empty.BringToFront();
    }

    internal string EmptyText => _empty.Visible ? _empty.Text : "";

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement.Clone();
            string t = root.TryGetProperty("t", out var tt) ? tt.GetString() ?? "" : "";
            if (t == "ready") { PageReady = true; Flush(); }
            if (t == "editor-ready") EditorReady = true;
            Message?.Invoke(root);
        }
        catch (Exception ex) { Data.Log.Error("diagrams message", ex); }
    }

    /// <summary>يستدعي masar.fn(...args) في الصفحة. قبل جاهزيتها: ينتظر بالترتيب.</summary>
    public void Call(string fn, params object?[] args)
    {
        string a = string.Join(",", args.Select(x => JsonSerializer.Serialize(x, Json)));
        _queue.Add($"window.masar && masar.{fn}({a})");
        if (PageReady) Flush();
    }

    private void Flush()
    {
        if (_web.CoreWebView2 == null) return;
        foreach (string js in _queue)
        {
            try { _ = _web.CoreWebView2.ExecuteScriptAsync(js); }
            catch (Exception ex) { Data.Log.Error("diagrams call", ex); }
        }
        _queue.Clear();
    }

    /// <summary>يستدعي دالة ويرجع نتيجتها (JSON). null لو الصفحة مش جاهزة.</summary>
    public async Task<string?> EvalAsync(string js)
    {
        if (!PageReady || _web.CoreWebView2 == null) return null;
        try { return await _web.CoreWebView2.ExecuteScriptAsync(js); }
        catch (Exception ex) { Data.Log.Info("diagrams eval: " + ex.Message); return null; }
    }

    /// <summary>PDF من الصورة المحضّرة في الصفحة (masar.preparePrint) بمقاس الصورة.</summary>
    public async Task<bool> PrintToPdfAsync(string file, double widthInches, double heightInches)
    {
        if (_web.CoreWebView2 == null) return false;
        var s = _web.CoreWebView2.Environment.CreatePrintSettings();
        s.Orientation = CoreWebView2PrintOrientation.Portrait;
        s.PageWidth = Math.Clamp(widthInches, 1, 200);
        s.PageHeight = Math.Clamp(heightInches, 1, 200);
        s.MarginTop = s.MarginBottom = s.MarginLeft = s.MarginRight = 0;
        s.ShouldPrintBackgrounds = true;
        s.ShouldPrintHeaderAndFooter = false;
        return await _web.CoreWebView2.PrintToPdfAsync(file, s);
    }

    /// <summary>للفحص: صورة الصفحة كما تُرى.</summary>
    internal async Task CaptureForTest(string path)
    {
        using var fs = File.Create(path);
        await _web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
    }

    internal Task<string> EvalForTest(string script) => _web.CoreWebView2.ExecuteScriptAsync(script);

    internal static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
}
