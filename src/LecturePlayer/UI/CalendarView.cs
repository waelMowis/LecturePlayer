using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace LecturePlayer.UI;

/// <summary>
/// تقويم «خطتي»: صفحة FullCalendar (MIT) من فولدر Calendar جنب البرنامج داخل WebView2.
/// الصفحة لا تحفظ شيئًا: كل طلب أو تعديل رسالة إلى البرنامج (Message)، والبرنامج يرد باستدعاء دوال masar.* فيها.
/// </summary>
internal sealed class CalendarView : UserControl
{
    public const string Host = "plan.masar";
    public static string Dir => Path.Combine(AppContext.BaseDirectory, "Calendar");

    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly Label _empty = new() { Dock = DockStyle.Fill, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleCenter, Visible = false, Font = new Font("Segoe UI", 11f) };
    private Task? _init;

    /// <summary>رسالة من الصفحة (كائن JSON فيه t = نوعها).</summary>
    public event Action<JsonElement>? Message;
    /// <summary>الصفحة حمّلت ونادت «ready».</summary>
    public bool PageReady { get; private set; }
    internal WebView2 WebForTest => _web;

    public CalendarView()
    {
        Dock = DockStyle.Fill;
        BackColor = Theme.Window;
        _web.DefaultBackgroundColor = Theme.Window;
        Controls.Add(_web);
        Controls.Add(_empty);
    }

    /// <summary>يجهّز WebView2 ويفتح الصفحة (مرة واحدة).</summary>
    public Task EnsureAsync() => _init ??= InitAsync();

    private async Task InitAsync()
    {
        if (!File.Exists(Path.Combine(Dir, "calendar.html")))
        {
            ShowEmpty("ملفات التقويم غير موجودة جنب البرنامج. أعد تثبيت «مسار».");
            return;
        }
        try
        {
            await UdemyWeb.InitAsync(_web);
            ThemeManager.Attach(_web);
            var core = _web.CoreWebView2;
            core.SetVirtualHostNameToFolderMapping(Host, Dir, CoreWebView2HostResourceAccessKind.DenyCors);
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.WebMessageReceived += OnMessage;
            // الصفحة لا تفتح شيئًا خارجها: الروابط تمر بالبرنامج (فتحها في المتصفح)
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.NavigationStarting += (_, e) =>
            {
                if (!e.Uri.StartsWith("https://" + Host + "/", StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
            };
            core.Navigate($"https://{Host}/calendar.html");
        }
        catch (Exception ex)
        {
            Data.Log.Error("calendar webview", ex);
            ShowEmpty("يحتاج تقويم «خطتي» مكوّن WebView2 من Microsoft (يأتي مع Windows 10 و11 المحدّثة).");
        }
    }

    private void ShowEmpty(string text)
    {
        _empty.Text = text;
        _empty.Visible = true;
        _web.Visible = false;
        _empty.BringToFront();
    }

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement.Clone();
            if (root.TryGetProperty("t", out var t) && t.GetString() == "ready") PageReady = true;
            Message?.Invoke(root);
        }
        catch (Exception ex) { Data.Log.Error("calendar message", ex); }
    }

    /// <summary>يستدعي masar.fn(...args) في الصفحة (المعاملات تُرسل JSON).</summary>
    public void Call(string fn, params object?[] args)
    {
        if (!PageReady || _web.CoreWebView2 == null) return;
        string a = string.Join(",", args.Select(x => JsonSerializer.Serialize(x, Json)));
        _ = _web.CoreWebView2.ExecuteScriptAsync($"window.masar && masar.{fn}({a})");
    }

    /// <summary>للفحص: صورة الصفحة كما تُرى (WebView2 لا يُرسم بـ DrawToBitmap).</summary>
    internal async Task CaptureForTest(string path)
    {
        using var fs = File.Create(path);
        await _web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
    }

    /// <summary>للفحص: ينفّذ ويرجع النتيجة نصًا (JSON).</summary>
    internal Task<string> EvalForTest(string script) => _web.CoreWebView2.ExecuteScriptAsync(script);

    internal static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
}
