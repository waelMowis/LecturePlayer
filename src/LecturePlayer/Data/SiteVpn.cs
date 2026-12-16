using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;

namespace LecturePlayer.Data;

/// <summary>
/// VPN متصفح «مواقعي»: كشف برنامج Cloudflare WARP في وضع البروكسي المحلي، واختبار البروكسي (العنوان الظاهر للمواقع)،
/// وDNS الآمن في ملف إعدادات المتصفح (Local State). «مسار» لا يشغّل خوادم VPN: يوجّه المواقع عبر بروكسي موجود على الجهاز.
/// </summary>
internal static class SiteVpn
{
    public const string DohTemplate = "https://chrome.cloudflare-dns.com/dns-query";

    /// <summary>للفحص: عنوان صفحة «العنوان الظاهر» (يُستبدل بخادم محلي).</summary>
    internal static string TraceUrl = "https://www.cloudflare.com/cdn-cgi/trace";

    /// <summary>هل يرد بروكسي SOCKS5 على هذا المنفذ المحلي (WARP في وضع «Proxy»)؟</summary>
    public static async Task<bool> SocksAliveAsync(string host, int port, int timeoutMs = 1200)
    {
        try
        {
            using var c = new TcpClient();
            using var cts = new CancellationTokenSource(timeoutMs);
            await c.ConnectAsync(host, port, cts.Token);
            var s = c.GetStream();
            await s.WriteAsync(new byte[] { 5, 1, 0 }, cts.Token);   // SOCKS5: طريقة واحدة، بلا كلمة مرور
            var buf = new byte[2];
            int n = 0;
            while (n < 2) { int r = await s.ReadAsync(buf.AsMemory(n), cts.Token); if (r == 0) break; n += r; }
            return n == 2 && buf[0] == 5 && buf[1] == 0;
        }
        catch { return false; }
    }

    /// <summary>هل يقبل البروكسي الاتصال أصلًا (TCP)؟ لكشف «VPN لا يستجيب» بسرعة.</summary>
    public static async Task<bool> PortOpenAsync(string proxyUrl, int timeoutMs = 1500)
    {
        if (!Uri.TryCreate(proxyUrl, UriKind.Absolute, out var u)) return false;
        try
        {
            using var c = new TcpClient();
            using var cts = new CancellationTokenSource(timeoutMs);
            await c.ConnectAsync(u.Host, u.Port, cts.Token);
            return true;
        }
        catch { return false; }
    }

    public sealed record TestResult(bool Ok, string Text);

    /// <summary>يفتح صفحة Cloudflare عبر البروكسي ويقرأ العنوان والدولة الظاهرين للمواقع.</summary>
    public static async Task<TestResult> TestAsync(string proxyUrl, CancellationToken ct = default)
    {
        try
        {
            using var h = new SocketsHttpHandler { Proxy = new WebProxy(proxyUrl), UseProxy = true, ConnectTimeout = TimeSpan.FromSeconds(8) };
            using var http = new HttpClient(h) { Timeout = TimeSpan.FromSeconds(12) };
            string body = await http.GetStringAsync(TraceUrl, ct);
            string? ip = null, loc = null;
            foreach (string line in body.Split('\n'))
            {
                if (line.StartsWith("ip=", StringComparison.Ordinal)) ip = line[3..].Trim();
                else if (line.StartsWith("loc=", StringComparison.Ordinal)) loc = line[4..].Trim();
            }
            return ip == null
                ? new TestResult(true, "✓ متصل عبر البروكسي")
                : new TestResult(true, $"✓ متصل · عنوانك الظاهر للمواقع {ip}" + (string.IsNullOrEmpty(loc) ? "" : $" ({loc})"));
        }
        catch (Exception ex)
        {
            Log.Info("sites vpn test: " + ex.GetType().Name + " " + ex.Message);
            return new TestResult(false, "تعذّر الاتصال عبر هذا البروكسي: تأكد أن برنامج الـVPN يعمل وأن العنوان والمنفذ صحيحان");
        }
    }

    /// <summary>
    /// DNS الآمن: يُكتب في «Local State» لمتصفح المواقع قبل تشغيله (مثل اختيار «استخدم DNS آمنًا» في إعدادات Edge).
    /// mode=secure مع خادم Cloudflare، أو automatic (الافتراضي) عند الإيقاف.
    /// </summary>
    public static void WriteSecureDns(string browserDataDir, bool on)
    {
        try
        {
            string dir = Path.Combine(browserDataDir, "EBWebView");
            string file = Path.Combine(dir, "Local State");
            JsonObject root;
            try { root = File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file)) as JsonObject ?? new JsonObject() : new JsonObject(); }
            catch { root = new JsonObject(); }
            var cur = root["dns_over_https"] as JsonObject;
            string wantMode = on ? "secure" : "automatic", wantT = on ? DohTemplate : "";
            if (cur != null && (string?)cur["mode"] == wantMode && ((string?)cur["templates"] ?? "") == wantT) return;
            if (!on && cur == null) return;
            root["dns_over_https"] = new JsonObject { ["mode"] = wantMode, ["templates"] = wantT };
            Directory.CreateDirectory(dir);
            File.WriteAllText(file, root.ToJsonString());
            Log.Info("sites secure dns: " + wantMode);
        }
        catch (Exception ex) { Log.Error("sites secure dns", ex); }
    }
}
