using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace LecturePlayer.UI;

/// <summary>
/// قارئ الكتب جوه مساحة الفيديو: PDF.js جوه WebView2 (من غير نت)، وبيبلّغ «مسار» بالصفحة والمكان
/// والصفحات اللي اتقرت فعلًا. الملفات بتتقري من مكانها على الجهاز (مفيش نسخ).
/// </summary>
internal sealed partial class ReaderPane : Panel
{
    /// <summary>
    /// كل حاجة (صفحة القارئ وPDF.js والكتب نفسها) بتتقدّم من البرنامج على عنوان واحد وهمي (نفس المصدر = مفيش مشاكل CORS):
    /// /book/{رقم}/{الاسم} = ملف الكتاب من مكانه على الجهاز (بيدعم Range للكتب الكبيرة)، والباقي من فولدر Reader.
    /// </summary>
    public const string ReaderHost = "reader.masar";

    public sealed record DocInfo(int Pages, string? Fingerprint, string? Title, string? Author, List<Data.BookChapter> Outline);
    public sealed record State(int Page, int Pages, string Scale, double? Top, double? Left, int Spread, string Theme, bool Rtl, string? Cfi = null);

    public WebView2 Web { get; } = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = PageBack };
    /// <summary>خلفية القارئ قبل ما الصفحة ترسم: لون reader.css في الغامق، ولون الشباك في الثيمات التانية.</summary>
    internal static Color PageBack => Theme.IsDark && Theme.Current.Key == "dark" ? Color.FromArgb(30, 31, 34) : Theme.Window;

    /// <summary>الكتاب اتفتح (رقم الفتحة، البيانات).</summary>
    public event Action<int, DocInfo>? Loaded;
    public event Action<int, State>? StateChanged;
    /// <summary>صفحات اتقرت (قعدت قدامك المدة المحددة).</summary>
    public event Action<int, int[]>? PagesRead;
    /// <summary>كل 5 ثواني: بتقرا دلوقتي ولا سايب الشاشة.</summary>
    public event Action<int, bool>? Tick;
    /// <summary>أمر من شريط القارئ (mark / fullscreen) والصفحة.</summary>
    public event Action<int, string, int>? Command;
    public event Action<int, string, string>? Failed;
    /// <summary>تظليل جديد: (رقم الفتحة، الصفحة، المستطيلات، النص، اللون، عايز ملاحظة).</summary>
    public event Action<int, int, double[][], string, string, bool, string?>? HighlightRequested;
    /// <summary>تعديل تظليل: (رقم الفتحة، الرقم، اللون الجديد أو null، اتشال).</summary>
    public event Action<int, string, string?, bool>? HighlightEdited;
    public event Action<Keys>? KeyForwarded;
    /// <summary>السبورة عايزة تفتح مصدر علوم أونلاين (الرابط، العنوان، المصدر).</summary>
    public event Action<string, string, string>? SciWebRequested;
    /// <summary>شرح اتغير: (رقم الفتحة، الصفحات اللي اتغيرت كاملة، أوقات المسح).</summary>
    public event Action<int, JsonElement, JsonElement>? InkChanged;
    /// <summary>إعدادات أدوات الشرح اتغيرت (الألوان والمقاسات والملصقات): JSON.</summary>
    public event Action<string>? InkPrefsChanged;
    /// <summary>الصفحة عايزة ملف: (رقم الفتحة، رقم الطلب، النوع open-pdf/save-pdf/save-self، اسم مقترح).</summary>
    public event Action<int, string, string, string>? PickRequested;
    /// <summary>محرر الصفحات حفظ: لكل صفحة جديدة [الصفحة القديمة (0 = جديدة)، اللفة].</summary>
    public event Action<int, int[][]>? PagesRemapped;
    /// <summary>السبورة اتغيرت (صفحات/خلفيات): (رقم الفتحة، JSON).</summary>
    public event Action<int, string>? BoardChanged;
    /// <summary>الدفتر طلب تحويل كتابة بخط اليد إلى نص: (gen، رقم الطلب، صورة PNG base64).</summary>
    public event Action<int, string, string>? AiInkRequested;

    /// <summary>رقم آخر كتاب اتفتح (الرسايل القديمة بتتجاهل).</summary>
    public int Generation { get; private set; }
    public State? Current { get; private set; }
    public DocInfo? Info { get; private set; }
    public bool IsReady { get; private set; }

    private Task? _init;
    private TaskCompletionSource? _pageReady;
    /// <summary>الملفات المسموح بيها (رقم ← المسار): الصفحة ماتقدرش تطلب أي ملف تاني من الجهاز.</summary>
    private readonly Dictionary<string, string> _served = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TaskCompletionSource<DocInfo?>> _probes = new();
    private readonly Dictionary<string, (Dictionary<int, string> Pages, TaskCompletionSource<bool> Done, IProgress<(int Done, int Total)>? Progress)> _texts = new();
    private readonly Dictionary<string, TaskCompletionSource<byte[]?>> _images = new();
    private readonly SemaphoreSlim _probeGate = new(1, 1);
    /// <summary>عناوين الحفظ (توكن ← الملف): الصفحة تقدر تكتب الملفات دي بس، كل توكن مرة واحدة.</summary>
    private readonly Dictionary<string, string> _saves = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (TaskCompletionSource<JobResult> Done, IProgress<double>? Progress)> _jobs = new();

    /// <summary>نتيجة شغلانة: وLinks (صفحة نصية) = مواضع الروابط فيها (JSON) عشان تبقى قابلة للنقر في الملف المجمّع.</summary>
    public sealed record JobResult(bool Ok, string? Error, long Size, int Pages, string? Links = null);

    public ReaderPane()
    {
        BackColor = PageBack;
        Controls.Add(Web);
        Visible = false;
    }

    /// <summary>فولدر القارئ جنب البرنامج (PDF.js وصفحة القارئ).</summary>
    public static string ReaderDir => Path.Combine(AppContext.BaseDirectory, "Reader");
    public static bool Available => File.Exists(Path.Combine(ReaderDir, "reader.html")) && UdemyWeb.RuntimeVersion != null;

    /// <summary>
    /// تجهيز اللوحة مرة؛ وبعد سقوط عملية العرض أو فشل التجهيز تُعاد المحاولة (إعادة تحميل صفحة القارئ) بدل أن تبقى
    /// اللوحة معطَّلة حتى إعادة تشغيل البرنامج.
    /// </summary>
    public Task EnsureReadyAsync()
    {
        if (_init is { IsFaulted: false, IsCanceled: false }) return _init;
        return _init = _coreReady ? ReloadAsync() : InitAsync();
    }

    private bool _coreReady;

    /// <summary>
    /// عملية عرض القارئ توقفت (ذاكرة، ملف PDF مُعدّ ليُسقطها…). fatal = عملية المتصفح نفسها انتهت فلا تصلح هذه اللوحة بعدها.
    /// </summary>
    public event Action<bool, string>? Crashed;

    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        var kind = e.ProcessFailedKind;
        Data.Log.Info("reader: process failed: " + kind);
        bool fatal = kind == CoreWebView2ProcessFailedKind.BrowserProcessExited;
        // العمليات المساعدة (الرسم، الشبكة) يعيد WebView2 تشغيلها وحده، و«لا تستجيب» قد تعود (عملية طويلة): لا إجراء
        if (!fatal && kind != CoreWebView2ProcessFailedKind.RenderProcessExited) return;
        IsReady = false;
        Current = null;
        Info = null;
        // من ينتظر ردًّا من الصفحة لن يصله: يُنهى انتظاره الآن بدل أن يعلق (استخراج النص بلا مهلة)
        const string why = "توقف قارئ الكتب فجأة";
        foreach (var t in _probes.Values.ToList()) t.TrySetResult(null);
        foreach (var t in _texts.Values.ToList()) t.Done.TrySetException(new IOException(why));
        foreach (var t in _images.Values.ToList()) t.TrySetResult(null);
        foreach (var t in _jobs.Values.ToList()) t.Done.TrySetResult(new JobResult(false, why, 0, 0));
        _pageReady?.TrySetCanceled();
        if (!fatal) _init = ReloadAsync();
        try { Crashed?.Invoke(fatal, kind.ToString()); } catch (Exception ex) { Data.Log.Error("reader crash handler", ex); }
    }

    /// <summary>صفحة القارئ من جديد في اللوحة نفسها (بعد سقوط عملية العرض): التنقل ينشئ عملية عرض جديدة.</summary>
    private async Task ReloadAsync()
    {
        IsReady = false;
        var ready = _pageReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _selfNav = true;
        Web.CoreWebView2.Navigate($"https://{ReaderHost}/reader.html");
        var done = await Task.WhenAny(ready.Task, Task.Delay(20_000));
        if (done != ready.Task || !ready.Task.IsCompletedSuccessfully) throw new TimeoutException("لم تُفتح صفحة القارئ");
        IsReady = true;
        Data.Log.Info("reader: ready again after a renderer failure");
    }

    /// <summary>التنقل التالي من «مسار» نفسه (فتح صفحة القارئ أو إعادة فتحها بعد سقوط العرض).</summary>
    private bool _selfNav;

    private static bool IsReaderPage(string uri) =>
        Uri.TryCreate(uri, UriKind.Absolute, out var u) && u.Host.Equals(ReaderHost, StringComparison.OrdinalIgnoreCase)
        && u.AbsolutePath.Equals("/reader.html", StringComparison.OrdinalIgnoreCase);

    /// <summary>أوامر قائمة الزر الأيمن المسموح بها في القارئ والسبورة (الباقي يُشال).</summary>
    private static readonly HashSet<string> MenuKeep = new(StringComparer.OrdinalIgnoreCase)
        { "copy", "cut", "paste", "pasteAndMatchStyle", "selectAll", "undo", "redo", "emoji", "copyImage", "copyLinkLocation" };

    private static void OnContextMenu(object? sender, CoreWebView2ContextMenuRequestedEventArgs e)
    {
        try
        {
            var items = e.MenuItems;
            for (int i = items.Count - 1; i >= 0; i--)
                if (items[i].Kind != CoreWebView2ContextMenuItemKind.Separator && !MenuKeep.Contains(items[i].Name)) items.RemoveAt(i);
            while (items.Count > 0 && items[0].Kind == CoreWebView2ContextMenuItemKind.Separator) items.RemoveAt(0);
            while (items.Count > 0 && items[^1].Kind == CoreWebView2ContextMenuItemKind.Separator) items.RemoveAt(items.Count - 1);
            for (int i = items.Count - 1; i > 0; i--)
                if (items[i].Kind == CoreWebView2ContextMenuItemKind.Separator && items[i - 1].Kind == CoreWebView2ContextMenuItemKind.Separator) items.RemoveAt(i);
            if (items.Count == 0) e.Handled = true;   // لا شيء يُنسخ هنا: لا قائمة أصلًا
        }
        catch (Exception ex) { Data.Log.Info("reader menu: " + ex.Message); }
    }

    private void OnScriptDialog(object? sender, CoreWebView2ScriptDialogOpeningEventArgs e)
    {
        var wait = e.GetDeferral();
        BeginInvoke(() =>
        {
            try
            {
                IWin32Window owner = (IWin32Window?)FindForm() ?? this;
                switch (e.Kind)
                {
                    case CoreWebView2ScriptDialogKind.Alert:
                        Dialogs.Info(owner, e.Message);
                        break;
                    case CoreWebView2ScriptDialogKind.Confirm:
                        if (Dialogs.Confirm(owner, e.Message)) e.Accept();
                        break;
                    case CoreWebView2ScriptDialogKind.Prompt:
                        if (Dialogs.Input(owner, "مسار", e.Message, e.DefaultText ?? "", allowEmpty: true) is { } text) { e.ResultText = text; e.Accept(); }
                        break;
                    default:
                        e.Accept();
                        break;
                }
            }
            catch (Exception ex) { Data.Log.Error("reader dialog", ex); }
            finally { wait.Complete(); }
        });
    }

    /// <summary>
    /// صفحة القارئ اتفتحت من جديد وهي جاهزة أصلًا (من غير «مسار»): الكتاب المعروض راح منها،
    /// فـ«مسار» يفتحه فيها من جديد بدل أن تبقى فارغة لا تستجيب.
    /// </summary>
    public event Action? PageReloaded;

    private async Task InitAsync()
    {
        // ممكن يتجهّز وهو مستخبي (بيانات الكتب الجديدة في الخلفية): لازم يبقى ليه شباك
        _ = Handle;
        _ = Web.Handle;
        await UdemyWeb.InitAsync(Web);
        var core = Web.CoreWebView2;
        core.Settings.IsZoomControlEnabled = false;      // Ctrl+العجلة = تكبير الكتاب مش الصفحة
        core.Settings.AreDefaultContextMenusEnabled = true; // نسخ النص
        ThemeManager.Attach(Web);   // ألوان شريط القارئ ولوحات الشرح من ثيم البرنامج
        core.AddWebResourceRequestedFilter($"https://{ReaderHost}/*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += OnResource;
        core.WebMessageReceived += OnMessage;
        core.ProcessFailed += OnProcessFailed;
        _coreReady = true;
        core.NewWindowRequested += (_, e) =>
        {
            // رابط خارجي جوه الكتاب: يفتح في المتصفح
            e.Handled = true;
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https" || u.Scheme == "mailto"))
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri) { UseShellExecute = true })?.Dispose(); } catch { }
        };
        core.NavigationStarting += (_, e) =>
        {
            // الصفحة نفسها بس — أي تنقل تاني (رابط جوه الكتاب) يتلغي
            if (!e.Uri.StartsWith("https://" + ReaderHost + "/", StringComparison.OrdinalIgnoreCase)) { e.Cancel = true; return; }
            // إعادة تحميل صفحة القارئ أو الرجوع فيها (من غير «مسار» نفسه) كانت تمسح الكتاب/السبورة المعروضة
            // وتقطع صلة الصفحة بالبرنامج فيبدو كأنه علّق: تُلغى، وفتحها من جديد يكون من «مسار» فقط
            if (_selfNav) { _selfNav = false; return; }
            if (IsReaderPage(e.Uri)) { e.Cancel = true; Data.Log.Info("reader: page reload blocked"); }
        };
        // قائمة الزر الأيمن: أوامر النص فقط (نسخ/قص/لصق/تحديد الكل) — بلا «تحديث» و«رجوع» و«حفظ باسم» و«طباعة»
        core.ContextMenuRequested += OnContextMenu;
        // رسائل الصفحة (تأكيد مسح صفحة، اسم ملصق، كلمة مرور الكتاب…) بنوافذ «مسار» العربية بدل نافذة المتصفح الإنجليزية «reader.masar says»
        core.Settings.AreDefaultScriptDialogsEnabled = false;
        core.ScriptDialogOpening += OnScriptDialog;
        var ready = _pageReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _selfNav = true;
        core.Navigate($"https://{ReaderHost}/reader.html");
        var done = await Task.WhenAny(ready.Task, Task.Delay(20_000));
        if (done != ready.Task || !ready.Task.IsCompletedSuccessfully) throw new TimeoutException("لم تُفتح صفحة القارئ");
        IsReady = true;
        Data.Log.Info("reader: ready (" + UdemyWeb.RuntimeVersion + ")");
    }

    /// <summary>بيفتح كتاب من ملف على الجهاز.</summary>
    public async Task<int> OpenAsync(string file, string title, Data.Book b, int readSeconds, string theme, IEnumerable<int> read,
        System.Text.Json.Nodes.JsonObject? ink = null, string? inkPrefs = null)
    {
        await EnsureReadyAsync();
        int gen = ++Generation;
        Current = null;
        Info = null;
        var core = Web.CoreWebView2;
        string url = Serve(file);
        var o = new Dictionary<string, object?>
        {
            ["gen"] = gen, ["url"] = url, ["title"] = title, ["bookId"] = b.Id, ["format"] = Data.BookFiles.FormatOf(file), ["cfi"] = b.LastCfi,
            ["page"] = Math.Max(1, b.LastPage), ["top"] = b.LastTop, ["left"] = b.LastLeft,
            ["scale"] = b.Zoom ?? "page-width", ["spread"] = b.Spread, ["rtl"] = b.RightToLeft,
            ["theme"] = theme, ["readSeconds"] = readSeconds, ["read"] = read.ToArray(),
            ["marks"] = b.Marks.Select(m => m.Page).Distinct().ToArray(),
            ["highlights"] = HighlightsJson(b),
            ["ink"] = ink?.DeepClone(),
            ["board"] = Data.BookFiles.FormatOf(file) == "board" ? SafeJson(File.ReadAllText(file)) : null,
            ["inkPrefs"] = string.IsNullOrWhiteSpace(inkPrefs) ? null : SafeJson(inkPrefs)
        };
        await core.ExecuteScriptAsync("masar.open(" + JsonSerializer.Serialize(o) + ")");
        return gen;
    }

    private static System.Text.Json.Nodes.JsonNode? SafeJson(string json)
    {
        try { return System.Text.Json.Nodes.JsonNode.Parse(json); } catch { return null; }
    }

    /// <summary>شرح أحدث (من جهاز تاني) بيتدمج في الكتاب المفتوح.</summary>
    public Task MergeInkAsync(System.Text.Json.Nodes.JsonObject doc) => Run("masar.setInk(" + JsonSerializer.Serialize(doc.ToJsonString()) + ")");
    /// <summary>القارئ يبعت أي تغيير لسه مابعتهوش.</summary>
    public Task FlushInkAsync() => Run("masar.inkFlush()");

    /// <summary>قبل القفل: الأدوات الكبيرة المفتوحة (محاكي أردوينو، البرمجة بالكتل) تحفظ شغلها في السبورة (بحد أقصى مهلة).</summary>
    public async Task CloseToolsAsync(TimeSpan max)
    {
        if (Web.CoreWebView2 == null) return;
        await EvalAsync("masar.closeTools()");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.Elapsed < max)
        {
            await Task.Delay(100);
            if (await EvalAsync("String(masar.toolsBusy())") != "\"true\"") break;
        }
    }
    public Task SetInkModeAsync(bool on) => Run("masar.ink(" + (on ? "true" : "false") + ")");
    public async Task<string?> EvalAsync(string js)
    {
        if (!IsReady || Web.CoreWebView2 == null) return null;
        // حد أقصى للانتظار: صفحة لا تردّ لا تُوقف أي عملية في «مسار» (حفظ الشرح، إغلاق الحصة…)
        try { return await Web.CoreWebView2.ExecuteScriptAsync(js).WaitAsync(TimeSpan.FromSeconds(10)); }
        catch (TimeoutException) { Data.Log.Info("reader js: no answer in 10 s — " + (js.Length > 60 ? js[..60] : js)); return null; }
        catch (Exception ex) { Data.Log.Info("reader js: " + ex.Message); return null; }
    }

    /// <summary>عنوان الملف جوه القارئ (رقم جديد لكل نسخة من الملف عشان الكاش).</summary>
    private string Serve(string file)
    {
        string full = Path.GetFullPath(file);
        string token = Stamp(full);
        _served[token] = full;
        return $"https://{ReaderHost}/book/{token}/{Uri.EscapeDataString(Path.GetFileName(full))}";
    }

    private static string Stamp(string file)
    {
        string key = file.ToUpperInvariant();
        try { var i = new FileInfo(file); key += "|" + i.Length + "|" + i.LastWriteTimeUtc.Ticks; } catch { }
        return Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(key)))[..20].ToLowerInvariant();
    }

    private static readonly Dictionary<string, string> Mime = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8", [".js"] = "text/javascript; charset=utf-8", [".mjs"] = "text/javascript; charset=utf-8",
        [".css"] = "text/css; charset=utf-8", [".wasm"] = "application/wasm", [".svg"] = "image/svg+xml", [".png"] = "image/png",
        [".gif"] = "image/gif", [".json"] = "application/json", [".pdf"] = "application/pdf", [".epub"] = "application/epub+zip",
        [".txt"] = "text/plain; charset=utf-8", [".webp"] = "image/webp", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg",
        [".wav"] = "audio/wav", [".mp3"] = "audio/mpeg", [".ttf"] = "font/ttf", [".woff"] = "font/woff", [".woff2"] = "font/woff2", [".otf"] = "font/otf"
    };

    /// <summary>بيرد على طلبات القارئ: ملفات القارئ من فولدره، والكتب من مكانها (مع Range).</summary>
    private void OnResource(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        try
        {
            var env = Web.CoreWebView2.Environment;
            var uri = new Uri(e.Request.Uri);
            string path = Uri.UnescapeDataString(uri.AbsolutePath);
            if (path.StartsWith("/save/", StringComparison.Ordinal) && e.Request.Method == "POST")
            {
                SaveRequest(e, env, path[6..]);
                return;
            }
            if (path.StartsWith("/scipack/", StringComparison.Ordinal))
            {
                SciPackRequest(e, env, path[9..], uri.Query);
                return;
            }
            if (path.StartsWith("/book/", StringComparison.Ordinal))
            {
                string[] parts = path.Split('/', 4, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2 || !_served.TryGetValue(parts[1], out var file) || !File.Exists(file))
                {
                    e.Response = env.CreateWebResourceResponse(null, 404, "Not Found", "Content-Type: text/plain");
                    return;
                }
                e.Response = FileResponse(env, file, e.Request.Headers.Contains("Range") ? e.Request.Headers.GetHeader("Range") : null);
                return;
            }
            // البرمجة بالكتل (مبنية على Scratch 3): فولدر scratch جنب البرنامج
            string baseDir = ReaderDir;
            if (path.StartsWith("/scratch/", StringComparison.Ordinal))
            {
                string? sd = Data.Arduino.ScratchDir();
                if (sd == null)
                {
                    e.Response = env.CreateWebResourceResponse(null, 404, "Not Found", "Content-Type: text/plain");
                    return;
                }
                baseDir = sd; path = path[8..];
            }
            string root = Path.GetFullPath(baseDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string local = Path.GetFullPath(Path.Combine(root, path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)));
            if (!local.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(local))
            {
                e.Response = env.CreateWebResourceResponse(null, 404, "Not Found", "Content-Type: text/plain");
                return;
            }
            string type = Mime.TryGetValue(Path.GetExtension(local), out var t) ? t : "application/octet-stream";
            var fs = new FileStream(local, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            e.Response = env.CreateWebResourceResponse(fs, 200, "OK", $"Content-Type: {type}\r\nContent-Length: {fs.Length}\r\nCache-Control: no-cache");
        }
        catch (Exception ex)
        {
            Data.Log.Info("reader resource: " + ex.Message);
            try { e.Response = Web.CoreWebView2.Environment.CreateWebResourceResponse(null, 500, "Error", "Content-Type: text/plain"); } catch { }
        }
    }

    /// <summary>
    /// الصفحة بتبعت ملف اتعمل (PDF/PNG): بيتكتب في ملف مؤقت (على طول)، وبعدين يستبدل الهدف في الخلفية
    /// مع إعادة محاولة (مضاد الفيروسات أو القارئ ممكن يكونوا ماسكين الملف لحظة) — والواجهة ماتقفش.
    /// </summary>
    private void SaveRequest(CoreWebView2WebResourceRequestedEventArgs e, CoreWebView2Environment env, string token)
    {
        var body = e.Request.Content;
        if (!_saves.Remove(token, out var target) || body == null)
        {
            e.Response = env.CreateWebResourceResponse(null, 403, "Forbidden", "Content-Type: text/plain");
            return;
        }
        string tmp = target + ".masar-part";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                body.CopyTo(fs);
            if (new FileInfo(tmp).Length == 0) throw new IOException("الملف فارغ");
        }
        catch (Exception ex)
        {
            try { File.Delete(tmp); } catch { }
            e.Response = SaveError(env, ex);
            return;
        }
        var deferral = e.GetDeferral();
        _ = FinishSaveAsync(e, deferral, env, tmp, target);
    }

    private async Task FinishSaveAsync(CoreWebView2WebResourceRequestedEventArgs e, CoreWebView2Deferral deferral, CoreWebView2Environment env, string tmp, string target)
    {
        Exception? error = null;
        await Task.Run(() =>
        {
            for (int attempt = 0; ; attempt++)
            {
                try { File.Move(tmp, target, overwrite: true); return; }
                catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < 8) { Thread.Sleep(200); }
                catch (Exception) { break; }
            }
            // ويندوز مابيسمحش يستبدل ملف حد فاتحه (حتى بمشاركة الحذف) — بس بيسمح نكتب جواه لو فاتحينه بمشاركة الكتابة (زي القارئ)
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    using (var src = new FileStream(tmp, FileMode.Open, FileAccess.Read, FileShare.Read))
                    using (var dst = new FileStream(target, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                    {
                        src.CopyTo(dst);
                        dst.SetLength(src.Length);
                    }
                    try { File.Delete(tmp); } catch { }
                    return;
                }
                catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < 15) { Thread.Sleep(300); }
                catch (Exception ex) { error = ex; try { File.Delete(tmp); } catch { } return; }
            }
        });
        try
        {
            e.Response = error == null
                ? env.CreateWebResourceResponse(new MemoryStream("ok"u8.ToArray()), 200, "OK", "Content-Type: text/plain")
                : SaveError(env, error);
        }
        catch (Exception ex) { Data.Log.Info("reader save response: " + ex.Message); }
        finally { deferral.Complete(); }
    }

    private static CoreWebView2WebResourceResponse SaveError(CoreWebView2Environment env, Exception ex)
    {
        Data.Log.Info("reader save: " + ex.Message);
        var msg = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(ex is IOException or UnauthorizedAccessException ? "الملف مفتوح في برنامج آخر أو لا توجد صلاحية: " + ex.Message : ex.Message));
        return env.CreateWebResourceResponse(msg, 500, "Error", "Content-Type: text/plain; charset=utf-8");
    }

    private string SaveUrl(string target)
    {
        string token = Guid.NewGuid().ToString("N");
        _saves[token] = Path.GetFullPath(target);
        return $"https://{ReaderHost}/save/{token}";
    }

    /// <summary>شغلانة في الصفحة (نسخة مشروحة/صورة/تعديل صفحات) ← بتستنى رسالة job.</summary>
    private async Task<JobResult> RunJobAsync(Func<string, string> script, IProgress<double>? progress, CancellationToken ct, int timeoutMs = 600_000)
    {
        await EnsureReadyAsync();
        string id = Guid.NewGuid().ToString("N");
        var tcs = new TaskCompletionSource<JobResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _jobs[id] = (tcs, progress);
        try
        {
            await Web.CoreWebView2.ExecuteScriptAsync(script(JsonSerializer.Serialize(id)));
            using (ct.Register(() => tcs.TrySetCanceled()))
            {
                var done = await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs, CancellationToken.None));
                return done == tcs.Task ? await tcs.Task : new JobResult(false, "استغرقت العملية وقتًا أطول من اللازم", 0, 0);
            }
        }
        finally { _jobs.Remove(id); }
    }

    /// <summary>رد على طلب ملف من الصفحة (رابط قراية/حفظ، أو null = اتلغى).</summary>
    public Task PickResultAsync(string id, string? url) => Run($"masar.pickResult({JsonSerializer.Serialize(id)}, {JsonSerializer.Serialize(url)})");
    /// <summary>رابط حفظ لمرة واحدة لملف معين.</summary>
    public string SaveUrlFor(string target) => SaveUrl(target);
    /// <summary>رابط قراية لملف من الجهاز.</summary>
    public string ServeUrl(string file) => Serve(file);
    public Task OpenPageEditorAsync() => Run("masar.pageEditor()");
    /// <summary>مقطع جديد في الدفتر المفتوح (ويصير المفتوح) — يرجّع رقمه، أو null لو المفتوح مش دفتر.</summary>
    public async Task<string?> BoardSectionAsync(string name)
    {
        var r = await EvalAsync($"masar.boardSection({JsonSerializer.Serialize(name)})");
        try { return r == null ? null : JsonSerializer.Deserialize<string>(r) is { Length: > 0 } id ? id : null; } catch { return null; }
    }
    /// <summary>رد «حوّل إلى نص» للدفتر.</summary>
    public Task AiInkResultAsync(string id, bool ok, string textOrError)
    {
        var r = new System.Text.Json.Nodes.JsonObject { ["ok"] = ok, [ok ? "text" : "error"] = textOrError };
        return Run($"masar.aiInkResult({JsonSerializer.Serialize(id)}, {JsonSerializer.Serialize(r.ToJsonString())})");
    }
    /// <summary>أمر في الدفتر المفتوح (من قائمة «الدفاتر»): "ok" أو السبب.</summary>
    public async Task<string?> NotebookCommandAsync(string name)
    {
        var r = await EvalAsync($"masar.nbCmd({JsonSerializer.Serialize(name)})");
        try { return r == null ? null : JsonSerializer.Deserialize<string>(r); } catch { return null; }
    }
    public Task BoardImageAsync(string dataUrl, string name) => Run($"masar.boardImage({JsonSerializer.Serialize(dataUrl)}, {JsonSerializer.Serialize(name)})");
    public Task BoardExportAsync(string which, bool send) => Run($"masar.boardExport({JsonSerializer.Serialize(which)}, {(send ? "true" : "false")})");

    /// <summary>نسخة مشروحة من ملف: الأصل + الشرح ← target.</summary>
    public Task<JobResult> BuildAnnotatedAsync(string srcFile, System.Text.Json.Nodes.JsonObject ink, string target, string title, IProgress<double>? progress, CancellationToken ct)
    {
        string src = Serve(srcFile), save = SaveUrl(target);
        return RunJobAsync(id => $"masar.annotate({id}, {JsonSerializer.Serialize(src)}, {JsonSerializer.Serialize(save)}, {JsonSerializer.Serialize(ink.ToJsonString())}, {JsonSerializer.Serialize(title)})", progress, ct);
    }

    /// <summary>سبورة (ملفها وشرحها) ← PDF دون فتحها.</summary>
    public Task<JobResult> BoardPdfFileAsync(string boardFile, System.Text.Json.Nodes.JsonObject ink, string target, string title, CancellationToken ct)
    {
        string save = SaveUrl(target);
        string board = File.ReadAllText(boardFile);
        return RunJobAsync(id => $"masar.boardPdfFile({id}, {JsonSerializer.Serialize(board)}, {JsonSerializer.Serialize(ink.ToJsonString())}, {JsonSerializer.Serialize(save)}, {JsonSerializer.Serialize(title)})", null, ct);
    }

    /// <summary>صفحة A4 نصية (عنوان وسطر فرعي وأقسام بنقاط) ← PNG، يرسمها المتصفح (يشكّل العربية صحيحًا).</summary>
    public Task<JobResult> TextPageAsync(string title, string subtitle, IEnumerable<(string Head, List<string> Lines)> sections, string target) =>
        TextPageAsync(title, subtitle, sections.Select(s => (s.Head, s.Lines.Select(l => new TextLine(l)).ToList())), target);

    /// <summary>سطر في صفحة نصية: ولو له رابط يُرسم أزرق ويبقى قابلًا للنقر في الملف المجمّع.</summary>
    public sealed record TextLine(string Text, string? Url = null);

    public Task<JobResult> TextPageAsync(string title, string subtitle, IEnumerable<(string Head, List<TextLine> Lines)> sections, string target)
    {
        string save = SaveUrl(target);
        var o = new System.Text.Json.Nodes.JsonObject
        {
            ["title"] = title, ["subtitle"] = subtitle,
            ["sections"] = new System.Text.Json.Nodes.JsonArray(sections.Select(s => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
            {
                ["head"] = s.Head, ["lines"] = new System.Text.Json.Nodes.JsonArray(s.Lines.Select(l => l.Url == null ? (System.Text.Json.Nodes.JsonNode)l.Text!
                    : new System.Text.Json.Nodes.JsonObject { ["t"] = l.Text, ["url"] = l.Url }).ToArray())
            }).ToArray())
        };
        return RunJobAsync(id => $"masar.textPage({id}, {JsonSerializer.Serialize(o.ToJsonString())}, {JsonSerializer.Serialize(save)})", null, CancellationToken.None, 60_000);
    }

    /// <summary>جزء من ملف مجمّع: صفحات من PDF (من 0، أو كلها) أو صورة بمقاس صفحة (بالنقاط).</summary>
    public sealed record ComposePart(string? Pdf = null, int[]? Pages = null, string? Image = null, double W = 0, double H = 0, string? Links = null);

    /// <summary>ملف PDF واحد من أجزاء بالترتيب.</summary>
    public Task<JobResult> ComposeAsync(IEnumerable<ComposePart> parts, string target, string title, IProgress<double>? progress, CancellationToken ct)
    {
        string save = SaveUrl(target);
        var arr = new System.Text.Json.Nodes.JsonArray();
        foreach (var p in parts)
        {
            var o = new System.Text.Json.Nodes.JsonObject();
            if (p.Pdf != null) { o["pdf"] = Serve(p.Pdf); if (p.Pages is { Length: > 0 }) o["pages"] = new System.Text.Json.Nodes.JsonArray(p.Pages.Select(x => (System.Text.Json.Nodes.JsonNode)x).ToArray()); }
            else if (p.Image != null)
            {
                o["img"] = Serve(p.Image); o["w"] = p.W; o["h"] = p.H;
                if (p.Links != null) try { o["links"] = System.Text.Json.Nodes.JsonNode.Parse(p.Links); } catch { }
            }
            else continue;
            arr.Add(o);
        }
        return RunJobAsync(id => $"masar.compose({id}, {JsonSerializer.Serialize(arr.ToJsonString())}, {JsonSerializer.Serialize(save)}, {JsonSerializer.Serialize(title)})", progress, ct);
    }

    /// <summary>صورة صفحة من الكتاب المفتوح بالشرح اللي عليها.</summary>
    public Task<JobResult> PagePngAsync(int page, string target, double scale = 2)
    {
        string save = SaveUrl(target);
        return RunJobAsync(id => $"masar.pagePng({id}, {page}, {JsonSerializer.Serialize(save)}, {scale.ToString(System.Globalization.CultureInfo.InvariantCulture)})", null, CancellationToken.None, 120_000);
    }

    private static CoreWebView2WebResourceResponse FileResponse(CoreWebView2Environment env, string file, string? range)
    {
        var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
        long len = fs.Length;
        string type = Mime.TryGetValue(Path.GetExtension(file), out var t) ? t : "application/octet-stream";
        const string common = "Accept-Ranges: bytes\r\nCache-Control: no-store";
        if (range != null && range.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase) && !range.Contains(','))
        {
            string[] r = range[6..].Split('-');
            bool okStart = long.TryParse(r[0], out long start);
            bool okEnd = r.Length > 1 && long.TryParse(r[1], out long end0);
            long end = okEnd ? long.Parse(r[1]) : len - 1;
            if (!okStart && okEnd) { start = Math.Max(0, len - long.Parse(r[1])); end = len - 1; okStart = true; }
            if (okStart && start < len && end >= start)
            {
                end = Math.Min(end, len - 1);
                int count = (int)Math.Min(end - start + 1, 64L << 20);
                var buf = new byte[count];
                fs.Seek(start, SeekOrigin.Begin);
                int read = 0;
                while (read < count) { int n = fs.Read(buf, read, count - read); if (n <= 0) break; read += n; }
                fs.Dispose();
                return env.CreateWebResourceResponse(new MemoryStream(buf, 0, read), 206, "Partial Content",
                    $"Content-Type: {type}\r\nContent-Length: {read}\r\nContent-Range: bytes {start}-{start + read - 1}/{len}\r\n{common}");
            }
            fs.Dispose();
            return env.CreateWebResourceResponse(null, 416, "Range Not Satisfiable", $"Content-Range: bytes */{len}\r\n{common}");
        }
        if (len <= 16L << 20)
        {
            // ملف صغير: نقراه كله ونقفله على طول (لو PDF.js قطع الطلب الملف كان بيفضل ممسوك لحد ما الذاكرة تتنضف)
            var mem = new MemoryStream((int)len);
            fs.CopyTo(mem);
            fs.Dispose();
            mem.Position = 0;
            return env.CreateWebResourceResponse(mem, 200, "OK", $"Content-Type: {type}\r\nContent-Length: {mem.Length}\r\n{common}");
        }
        return env.CreateWebResourceResponse(fs, 200, "OK", $"Content-Type: {type}\r\nContent-Length: {len}\r\n{common}");
    }

    public Task CloseBookAsync() => Run("masar.close()");
    public Task GoToAsync(int page) => Run($"masar.goTo({page})");
    public Task StepAsync(int delta) => Run($"masar.step({delta})");
    public Task FocusAsync() => Run("masar.focus()");
    public Task SetMarksAsync(IEnumerable<int> pages) => Run("masar.setMarks(" + JsonSerializer.Serialize(pages.Distinct().ToArray()) + ")");
    public Task SetReadAsync(IEnumerable<int> pages) => Run("masar.setRead(" + JsonSerializer.Serialize(pages.ToArray()) + ")");
    public Task SetReadSecondsAsync(int s) => Run($"masar.setReadSeconds({s})");
    public Task FindAsync(string q) => Run("masar.find(" + JsonSerializer.Serialize(q) + ")");
    public Task SetHighlightsAsync(Data.Book b) => Run("masar.setHighlights(" + JsonSerializer.Serialize(HighlightsJson(b)) + ")");

    private static object[] HighlightsJson(Data.Book b) =>
        b.Highlights.Select(h => h.Rects.StartsWith("cfi:", StringComparison.Ordinal)
            ? (object)new { id = h.Id, page = h.Page, cfi = h.Rects[4..], rects = Array.Empty<double[]>(), color = h.Color }
            : new { id = h.Id, page = h.Page, cfi = (string?)null, rects = h.ParseRects(), color = h.Color }).ToArray();

    /// <summary>نص الصفحات (file = null: الكتاب المفتوح). progress = (اتعمل، الإجمالي).</summary>
    public async Task<Dictionary<int, string>> ExtractTextAsync(string? file, int from, int to, IProgress<(int Done, int Total)>? progress, CancellationToken ct)
    {
        await EnsureReadyAsync();
        string id = Guid.NewGuid().ToString("N");
        var entry = (Pages: new Dictionary<int, string>(), Done: new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously), Progress: progress);
        _texts[id] = entry;
        try
        {
            string js = file == null ? $"masar.pageText({JsonSerializer.Serialize(id)}, {from}, {to})"
                                     : $"masar.extract({JsonSerializer.Serialize(id)}, {JsonSerializer.Serialize(Serve(file))}, {from}, {to})";
            await Web.CoreWebView2.ExecuteScriptAsync(js);
            using (ct.Register(() => entry.Done.TrySetCanceled()))
                await entry.Done.Task;
            return entry.Pages;
        }
        finally { _texts.Remove(id); }
    }

    /// <summary>صورة PNG للصفحة (للـ OCR). null لو فشل.</summary>
    public async Task<byte[]?> RenderPageAsync(string? file, int page, double scale, CancellationToken ct)
    {
        await EnsureReadyAsync();
        string id = Guid.NewGuid().ToString("N");
        var tcs = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _images[id] = tcs;
        try
        {
            string url = file == null ? "null" : JsonSerializer.Serialize(Serve(file));
            await Web.CoreWebView2.ExecuteScriptAsync($"masar.renderPage({JsonSerializer.Serialize(id)}, {url}, {page}, {scale.ToString(System.Globalization.CultureInfo.InvariantCulture)})");
            using (ct.Register(() => tcs.TrySetCanceled()))
            {
                var done = await Task.WhenAny(tcs.Task, Task.Delay(60_000, ct));
                return done == tcs.Task ? await tcs.Task : null;
            }
        }
        finally { _images.Remove(id); }
    }

    private async Task Run(string js)
    {
        if (!IsReady || Web.CoreWebView2 == null) return;
        try { await Web.CoreWebView2.ExecuteScriptAsync(js); } catch (Exception ex) { Data.Log.Info("reader js: " + ex.Message); }
    }

    /// <summary>
    /// بيانات كتاب من غير ما يتعرض (عدد الصفحات والفهرس والبصمة) — للكتب اللي لسه متضافة.
    /// null لو الملف مش PDF سليم أو محمي بكلمة سر.
    /// </summary>
    public async Task<DocInfo?> ProbeAsync(string file, int timeoutMs = 30_000)
    {
        await EnsureReadyAsync();
        await _probeGate.WaitAsync();
        try
        {
            var core = Web.CoreWebView2;
            string id = Guid.NewGuid().ToString("N");
            var tcs = new TaskCompletionSource<DocInfo?>(TaskCreationOptions.RunContinuationsAsynchronously);
            _probes[id] = tcs;
            string url = Serve(file);
            await core.ExecuteScriptAsync($"masar.probe({JsonSerializer.Serialize(id)}, {JsonSerializer.Serialize(url)})");
            var done = await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs));
            _probes.Remove(id);
            if (done != tcs.Task) Data.Log.Info("reader: probe timed out: " + Path.GetFileName(file));
            return done == tcs.Task ? tcs.Task.Result : null;
        }
        finally { _probeGate.Release(); }
    }

    // ---------------- الرسايل من الصفحة ----------------

    private sealed class Msg
    {
        [JsonPropertyName("t")] public string? T { get; set; }
        [JsonPropertyName("gen")] public int Gen { get; set; }
        [JsonPropertyName("id")] public string? Id { get; set; }
        [JsonPropertyName("ok")] public bool Ok { get; set; }
        [JsonPropertyName("pages")] public JsonElement Pages { get; set; }
        [JsonPropertyName("links")] public string? Links { get; set; }
        [JsonPropertyName("page")] public int Page { get; set; }
        [JsonPropertyName("fingerprint")] public string? Fingerprint { get; set; }
        [JsonPropertyName("title")] public string? Title { get; set; }
        [JsonPropertyName("author")] public string? Author { get; set; }
        [JsonPropertyName("outline")] public List<OutlineItem>? Outline { get; set; }
        [JsonPropertyName("scale")] public string? Scale { get; set; }
        [JsonPropertyName("top")] public double? Top { get; set; }
        [JsonPropertyName("left")] public double? Left { get; set; }
        [JsonPropertyName("spread")] public int Spread { get; set; }
        [JsonPropertyName("theme")] public string? Theme { get; set; }
        [JsonPropertyName("rtl")] public bool Rtl { get; set; }
        [JsonPropertyName("active")] public bool Active { get; set; }
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("code")] public string? Code { get; set; }
        [JsonPropertyName("message")] public string? Message { get; set; }
        [JsonPropertyName("k")] public int K { get; set; }
        [JsonPropertyName("c")] public bool C { get; set; }
        [JsonPropertyName("s")] public bool S { get; set; }
        [JsonPropertyName("a")] public bool A { get; set; }
        [JsonPropertyName("rects")] public double[][]? Rects { get; set; }
        [JsonPropertyName("cfi")] public string? Cfi { get; set; }
        [JsonPropertyName("text")] public string? Text { get; set; }
        [JsonPropertyName("color")] public string? Color { get; set; }
        [JsonPropertyName("note")] public bool Note { get; set; }
        [JsonPropertyName("del")] public bool Del { get; set; }
        [JsonPropertyName("data")] public string? Data { get; set; }
        [JsonPropertyName("total")] public int Total { get; set; }
        [JsonPropertyName("done")] public bool Done { get; set; }
        [JsonPropertyName("error")] public string? Error { get; set; }
        [JsonPropertyName("tomb")] public JsonElement Tomb { get; set; }
        [JsonPropertyName("prefs")] public JsonElement Prefs { get; set; }
        [JsonPropertyName("progress")] public double? Progress { get; set; }
        [JsonPropertyName("size")] public long Size { get; set; }
        [JsonPropertyName("kind")] public string? Kind { get; set; }
        [JsonPropertyName("map")] public int[][]? Map { get; set; }
        [JsonPropertyName("board")] public JsonElement Board { get; set; }
    }

    private sealed class OutlineItem
    {
        [JsonPropertyName("title")] public string? Title { get; set; }
        [JsonPropertyName("page")] public int Page { get; set; }
        [JsonPropertyName("level")] public int Level { get; set; }
    }

    private static DocInfo ToInfo(Msg m) => new(
        m.Pages.ValueKind == JsonValueKind.Number ? m.Pages.GetInt32() : 0, m.Fingerprint, Clean(m.Title), Clean(m.Author),
        (m.Outline ?? new()).Where(o => !string.IsNullOrWhiteSpace(o.Title) && o.Page > 0)
            .Select(o => new Data.BookChapter { Title = o.Title!.Trim(), Page = o.Page, Level = Math.Clamp(o.Level, 0, 1) }).ToList());

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        Msg? m;
        try { m = JsonSerializer.Deserialize<Msg>(e.TryGetWebMessageAsString()); }
        catch (Exception ex) { Data.Log.Info("reader msg: " + ex.Message); return; }
        if (m == null) return;
        try
        {
            switch (m.T)
            {
                case "ready":
                    if (IsReady && _pageReady is { Task.IsCompleted: true }) { Data.Log.Info("reader: page reloaded unexpectedly"); PageReloaded?.Invoke(); }
                    else _pageReady?.TrySetResult();
                    break;
                case "log":
                    Data.Log.Info("reader page: " + m.Message);
                    break;
                case "sciweb" when m.Message != null && SciWebForm.Allowed(m.Message):
                    SciWebRequested?.Invoke(m.Message, m.Name ?? "", m.Code ?? "");
                    break;
                case "ardu" when m.Id != null && m.Code != null:
                    _ = CompileArduinoAsync(m.Id, m.Code, m.Name);
                    break;
                case "text" when m.Id != null && _texts.TryGetValue(m.Id, out var tx):
                    if (m.Pages.ValueKind == JsonValueKind.Array)
                        foreach (var pair in m.Pages.EnumerateArray())
                            if (pair.ValueKind == JsonValueKind.Array && pair.GetArrayLength() == 2)
                                tx.Pages[pair[0].GetInt32()] = pair[1].GetString() ?? "";
                    tx.Progress?.Report((tx.Pages.Count, m.Total));
                    if (m.Error != null) Data.Log.Info("reader text: " + m.Error);
                    if (m.Done) tx.Done.TrySetResult(m.Error == null);
                    break;
                case "image" when m.Id != null && _images.TryGetValue(m.Id, out var img):
                    if (m.Error != null) Data.Log.Info("reader image: " + m.Error);
                    img.TrySetResult(m.Data != null ? Convert.FromBase64String(m.Data) : null);
                    break;
                case "highlight" when m.Gen == Generation && (m.Rects is { Length: > 0 } || m.Cfi != null):
                    HighlightRequested?.Invoke(m.Gen, m.Page, m.Rects ?? Array.Empty<double[]>(), m.Text ?? "", m.Color ?? "yellow", m.Note, m.Cfi);
                    break;
                case "hledit" when m.Gen == Generation && m.Id != null:
                    HighlightEdited?.Invoke(m.Gen, m.Id, m.Color, m.Del);
                    break;
                case "probe":
                    if (!m.Ok) Data.Log.Info($"reader: probe failed: {m.Code} {m.Message}");
                    if (m.Id != null && _probes.TryGetValue(m.Id, out var tcs)) tcs.TrySetResult(m.Ok ? ToInfo(m) : null);
                    break;
                case "loaded" when m.Gen == Generation:
                    Info = ToInfo(m);
                    Loaded?.Invoke(m.Gen, Info);
                    break;
                case "state" when m.Gen == Generation:
                    Current = new State(m.Page, m.Pages.ValueKind == JsonValueKind.Number ? m.Pages.GetInt32() : 0, m.Scale ?? "page-width", m.Top, m.Left, m.Spread, m.Theme ?? "normal", m.Rtl, m.Cfi);
                    StateChanged?.Invoke(m.Gen, Current);
                    break;
                case "read" when m.Gen == Generation && m.Pages.ValueKind == JsonValueKind.Array:
                    PagesRead?.Invoke(m.Gen, m.Pages.EnumerateArray().Select(x => x.GetInt32()).ToArray());
                    break;
                case "tick" when m.Gen == Generation:
                    Tick?.Invoke(m.Gen, m.Active);
                    break;
                case "cmd" when m.Gen == Generation:
                    Command?.Invoke(m.Gen, m.Name ?? "", m.Page);
                    break;
                case "error" when m.Gen == Generation:
                    Failed?.Invoke(m.Gen, m.Code ?? "error", m.Message ?? "");
                    break;
                case "job" when m.Id != null && _jobs.TryGetValue(m.Id, out var job):
                    if (m.Progress is { } pr) job.Progress?.Report(pr);
                    else job.Done.TrySetResult(new JobResult(m.Ok, m.Error, m.Size, m.Pages.ValueKind == JsonValueKind.Number ? m.Pages.GetInt32() : 0, m.Links));
                    break;
                case "pick" when m.Gen == Generation && m.Id != null:
                    PickRequested?.Invoke(m.Gen, m.Id, m.Kind ?? "", m.Name ?? "");
                    break;
                case "aiink" when m.Id != null && m.Data != null:
                    AiInkRequested?.Invoke(m.Gen, m.Id, m.Data);
                    break;
                case "board" when m.Board.ValueKind == JsonValueKind.Object:
                    BoardChanged?.Invoke(m.Gen, m.Board.GetRawText());
                    break;
                case "pemap" when m.Gen == Generation && m.Map != null:
                    PagesRemapped?.Invoke(m.Gen, m.Map);
                    break;
                case "ink":
                    InkChanged?.Invoke(m.Gen, m.Pages, m.Tomb);
                    break;
                case "inkprefs" when m.Prefs.ValueKind == JsonValueKind.Object:
                    InkPrefsChanged?.Invoke(m.Prefs.GetRawText());
                    break;
                case "key":
                    var key = (Keys)m.K;
                    if (m.C) key |= Keys.Control;
                    if (m.S) key |= Keys.Shift;
                    if (m.A) key |= Keys.Alt;
                    KeyForwarded?.Invoke(key);
                    break;
            }
        }
        catch (Exception ex) { Data.Log.Error("reader " + m.T, ex); }
    }
}
