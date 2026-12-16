using System.Text.Json;
using LecturePlayer.Data;
using Microsoft.Web.WebView2.Core;

namespace LecturePlayer.UI;

/// <summary>
/// بيئة WebView2 مستقلة لمتصفح «مواقعي» (فولدر بيانات خاص webview-sites):
/// البروكسي/VPN والإضافات في WebView2 تُضبط على مستوى البيئة كلها، فبيئة مستقلة تجعل مانع الإعلانات والـVPN
/// للمواقع وحدها، ولا يمسّان يوديمي ولا صفحات البرنامج (البيئة المشتركة في <see cref="UdemyWeb"/>).
/// </summary>
internal static class SiteWeb
{
    private static Task<CoreWebView2Environment>? _env;
    private static Task<CoreWebView2BrowserExtension?>? _ext;

    public const string ProfileName = "sites";

    /// <summary>فولدر بيانات متصفح المواقع (على هذا الجهاز فقط، لا يتزامن).</summary>
    public static string DataDir => Path.Combine(Storage.AppDataDir, "webview-sites");

    /// <summary>فولدر الإضافة المضمّنة (uBlock Origin Lite) بجوار البرنامج؛ للفحص يمكن تغييره.</summary>
    public static string ExtensionDir { get; set; } = Path.Combine(AppContext.BaseDirectory, "Browser", "ubol");

    public static bool ExtensionBundled => File.Exists(Path.Combine(ExtensionDir, "manifest.json"));

    /// <summary>الإعدادات التي أُنشئت بها البيئة الحالية (البروكسي وDNS): تغييرها يحتاج إعادة إنشاء.</summary>
    public static string? ActiveArgs { get; private set; }

    /// <summary>الإعدادات الحالية للمتصفح؛ يضبطها MainForm عند الفتح.</summary>
    public static Func<AppSettings>? Settings { get; set; }

    /// <summary>آخر خطأ في تحميل مانع الإعلانات (للسجل والفحص).</summary>
    public static string? ExtensionError { get; private set; }

    public static Task<CoreWebView2Environment> EnvironmentAsync() => _env ??= CreateAsync();

    /// <summary>تُنسى البيئة (بعد إغلاق كل تبويبات المواقع) لتُنشأ من جديد بإعدادات جديدة.</summary>
    public static void Forget()
    {
        _env = null;
        _ext = null;
    }

    public static string BuildArgs(AppSettings s)
    {
        var a = new List<string>
        {
            "--disk-cache-size=" + (256L * 1024 * 1024).ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        string? proxy = ProxyFor(s);
        if (proxy != null) a.Add("--proxy-server=" + proxy);
        return string.Join(" ", a);
    }

    /// <summary>عنوان البروكسي حسب الإعداد، أو null (بلا VPN).</summary>
    public static string? ProxyFor(AppSettings s) => s.SitesVpn switch
    {
        "warp" => "socks5://127.0.0.1:" + Math.Clamp(s.SitesWarpPort, 1, 65535).ToString(System.Globalization.CultureInfo.InvariantCulture),
        "custom" => NormalizeProxy(s.SitesProxy),
        _ => null,
    };

    /// <summary>بروكسي بصيغة scheme://host:port (http أو https أو socks5 أو socks4)، أو null إن كان غير صالح. المنفذ مطلوب.</summary>
    public static string? NormalizeProxy(string? text)
    {
        string t = (text ?? "").Trim();
        if (t.Length == 0) return null;
        if (!t.Contains("://", StringComparison.Ordinal)) t = "http://" + t;
        var m = System.Text.RegularExpressions.Regex.Match(t, @"^(?<s>[a-zA-Z0-9]+)://(?<h>[A-Za-z0-9.\-]+|\[[0-9A-Fa-f:]+\]):(?<p>\d{1,5})/?$");
        if (!m.Success) return null;
        string scheme = m.Groups["s"].Value.ToLowerInvariant();
        if (scheme == "socks") scheme = "socks5";
        if (scheme is not ("http" or "https" or "socks5" or "socks4")) return null;
        int port = int.Parse(m.Groups["p"].Value, System.Globalization.CultureInfo.InvariantCulture);
        if (port is < 1 or > 65535) return null;
        return scheme + "://" + m.Groups["h"].Value.ToLowerInvariant() + ":" + port.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<CoreWebView2Environment> CreateAsync()
    {
        var s = Settings?.Invoke() ?? new AppSettings();
        await Task.Run(() =>
        {
            MoveOldProfile(s);
            DiskCleanup.TrimWebCache(DataDir);
        });
        string args = BuildArgs(s);
        ActiveArgs = args;
        Log.Info("sites browser: " + (ProxyFor(s) is { } p ? "vpn " + s.SitesVpn + " " + p : "no vpn") + (s.SitesAdBlock ? ", ad block" : ""));
        return await CoreWebView2Environment.CreateAsync(null, DataDir, new CoreWebView2EnvironmentOptions
        {
            AdditionalBrowserArguments = args,
            AreBrowserExtensionsEnabled = true,
        });
    }

    /// <summary>
    /// جلسات الدخول كانت في ملف «sites» داخل البيئة المشتركة: تُنقل مرة واحدة (مع مفتاح تشفير الكوكيز في Local State)
    /// قبل أول إنشاء لبيئة المواقع، فلا يحتاج المستخدم إلى الدخول من جديد.
    /// </summary>
    private static void MoveOldProfile(AppSettings s)
    {
        if (s.SitesProfileMoved) return;
        s.SitesProfileMoved = true;
        try
        {
            string oldRoot = Path.Combine(UdemyWeb.ProfileDir, "EBWebView");
            string oldProfile = Path.Combine(oldRoot, ProfileName);
            string newRoot = Path.Combine(DataDir, "EBWebView");
            if (!Directory.Exists(oldProfile) || Directory.Exists(newRoot)) return;
            Directory.CreateDirectory(newRoot);
            string state = Path.Combine(oldRoot, "Local State");
            if (File.Exists(state)) File.Copy(state, Path.Combine(newRoot, "Local State"), overwrite: true);
            int n = 0;
            foreach (string f in Directory.EnumerateFiles(oldProfile, "*", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(oldProfile, f);
                string top = rel.Split(Path.DirectorySeparatorChar)[0];
                if (top is "Cache" or "Code Cache" or "GPUCache" or "Service Worker" or "DawnGraphiteCache" or "DawnWebGPUCache") continue;
                string dst = Path.Combine(newRoot, ProfileName, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                try { File.Copy(f, dst, overwrite: true); n++; } catch { /* ملف مفتوح: يُترك */ }
            }
            try { Directory.Delete(oldProfile, recursive: true); } catch { /* يُحذف في مرة قادمة أو يبقى */ }
            Log.Info($"sites profile moved to its own browser ({n} files)");
        }
        catch (Exception ex) { Log.Error("sites profile move", ex); }
    }

    /// <summary>
    /// يجهّز مانع الإعلانات في ملف المواقع (مرة لكل بيئة): يضيف الإضافة المضمّنة إن لم تكن مضافة، ويطابق تفعيلها مع الإعداد.
    /// يُرجع الإضافة أو null (غير مضمّنة أو فشل التحميل: المواقع تعمل بلا حجب).
    /// </summary>
    public static Task<CoreWebView2BrowserExtension?> EnsureExtensionAsync(CoreWebView2Profile profile) => _ext ??= LoadExtensionAsync(profile);

    private static async Task<CoreWebView2BrowserExtension?> LoadExtensionAsync(CoreWebView2Profile profile)
    {
        try
        {
            bool want = Settings?.Invoke().SitesAdBlock ?? true;
            var list = await profile.GetBrowserExtensionsAsync();
            var ext = list.FirstOrDefault(IsBlocker);
            if (ext == null)
            {
                if (!ExtensionBundled) { ExtensionError = "not bundled"; Log.Info("sites ad block: extension not bundled at " + ExtensionDir); return null; }
                ext = await profile.AddBrowserExtensionAsync(ExtensionDir);
                Log.Info($"sites ad block: added {ext.Name} ({ext.Id})");
            }
            if (ext.IsEnabled != want) await ext.EnableAsync(want);
            ExtensionError = null;
            return ext;
        }
        catch (Exception ex)
        {
            ExtensionError = ex.GetType().Name + ": " + ex.Message;
            Log.Error("sites ad block extension", ex);
            return null;
        }
    }

    private static bool IsBlocker(CoreWebView2BrowserExtension e) =>
        (e.Name ?? "").Contains("uBlock", StringComparison.OrdinalIgnoreCase) || (e.Name ?? "").Contains("uBO", StringComparison.Ordinal);

    /// <summary>تشغيل/إيقاف مانع الإعلانات فورًا (يسري على الطلبات الجديدة؛ الصفحة المفتوحة تُعاد).</summary>
    public static async Task SetAdBlockAsync(bool on)
    {
        if (_ext == null) return;
        var ext = await _ext;
        if (ext == null) return;
        try { if (ext.IsEnabled != on) await ext.EnableAsync(on); }
        catch (Exception ex) { Log.Error("sites ad block toggle", ex); }
    }

    /// <summary>الطلب حُجب من مانع الإعلانات (من حدث Network.loadingFailed في بروتوكول المطورين).</summary>
    public static bool IsBlockedByClient(string paramsJson)
    {
        try
        {
            using var d = JsonDocument.Parse(paramsJson);
            var r = d.RootElement;
            return r.TryGetProperty("errorText", out var et) && (et.GetString() ?? "").Contains("ERR_BLOCKED_BY_CLIENT", StringComparison.Ordinal);
        }
        catch { return false; }
    }
}
