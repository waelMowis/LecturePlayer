using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace LecturePlayer.Data;

/// <summary>
/// تسجيل الدخول بحساب Google (OAuth 2.0) بلا خادم لـ«مسار»:
/// • على الكمبيوتر: صفحة Google في المتصفح المعتاد، والرد يعود إلى «مسار» على 127.0.0.1 (PKCE) — «مسار» لا يرى كلمة المرور.
/// • على شاشة مشتركة: كود قصير ورابط (و QR) يُدخل من الهاتف (Device flow).
/// معرّفات التطبيق تُكتب في البرنامج وقت البناء من أسرار GitHub (لا في المستودع).
/// الصلاحيات: drive.file (ما ينشئه «مسار» فقط) + openid/email/profile (لعرض الحساب المسجَّل).
/// </summary>
public static class GoogleAuth
{
    public const string Scopes = "openid email profile https://www.googleapis.com/auth/drive.file";

    // المضيفات قابلة للتبديل في الفحص الآلي (خادم وهمي)
    internal static string AuthorizeUrl = "https://accounts.google.com/o/oauth2/v2/auth";
    internal static string TokenUrl = "https://oauth2.googleapis.com/token";
    internal static string DeviceCodeUrl = "https://oauth2.googleapis.com/device/code";
    internal static string RevokeUrl = "https://oauth2.googleapis.com/revoke";
    internal static HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    private static string Meta(string key) =>
        typeof(GoogleAuth).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key)?.Value?.Trim() ?? "";

    internal static string? TestDesktopId, TestDesktopSecret, TestTvId, TestTvSecret;
    public static string DesktopClientId => TestDesktopId ?? Meta("GoogleDesktopClientId");
    private static string DesktopClientSecret => TestDesktopSecret ?? Meta("GoogleDesktopClientSecret");
    public static string TvClientId => TestTvId ?? Meta("GoogleTvClientId");
    private static string TvClientSecret => TestTvSecret ?? Meta("GoogleTvClientSecret");

    public static bool DesktopConfigured => DesktopClientId.Length > 0 && DesktopClientSecret.Length > 0;
    public static bool DeviceConfigured => TvClientId.Length > 0 && TvClientSecret.Length > 0;

    /// <summary>معرّف عميل Google بشكله الصحيح: أرقام-حروف.apps.googleusercontent.com بلا مسافات (المعرّفات الوهمية في الفحوص مستثناة).</summary>
    internal static bool LooksLikeClientId(string id, bool test) =>
        test || System.Text.RegularExpressions.Regex.IsMatch(id, @"^[0-9]+-[a-z0-9]+\.apps\.googleusercontent\.com$");

    private static void CheckClient(string id, bool test)
    {
        if (!LooksLikeClientId(id, test))
            throw new AuthException("معرّف تطبيق Google في هذه النسخة من البرنامج غير صحيح، فرفضه Google. هذا خطأ في إعداد النسخة لا في حسابك؛ حدّث «مسار» إلى إصدار أحدث.");
    }

    /// <summary>نتيجة الدخول: رمز التجديد (يُحفظ مشفّرًا) ورمز الوصول وبيانات الحساب.</summary>
    public sealed record SignIn(string RefreshToken, string AccessToken, DateTime ExpiresUtc, string Subject, string Email, string Name, bool Device, string Scope = "");

    public class AuthException : Exception { public AuthException(string m, Exception? inner = null) : base(m, inner) { } }

    // ------------------------------------------------------------------ الكمبيوتر: المتصفح + 127.0.0.1

    /// <summary>
    /// يفتح صفحة Google في المتصفح (openBrowser) وينتظر الرد على منفذ محلي. لا يرى «مسار» كلمة المرور.
    /// </summary>
    /// <param name="extraScope">صلاحية إضافية تُطلب الآن (التقويم)، مع ما مُنح من قبل (include_granted_scopes).</param>
    /// <param name="loginHint">بريد الحساب المسجَّل: صفحة Google تختاره مباشرة.</param>
    public static async Task<SignIn> SignInDesktopAsync(Action<string> openBrowser, CancellationToken ct, string? extraScope = null, string? loginHint = null)
    {
        if (!DesktopConfigured) throw new AuthException("تسجيل الدخول بـ Google غير مُعدّ في هذه النسخة من البرنامج.");
        CheckClient(DesktopClientId, TestDesktopId != null);
        string verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        string challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var (code, redirect, _) = await LoopbackAsync(back =>
        {
            var query = new Dictionary<string, string>
            {
                ["client_id"] = DesktopClientId, ["redirect_uri"] = back, ["response_type"] = "code", ["scope"] = extraScope == null ? Scopes : Scopes + " " + extraScope,
                ["code_challenge"] = challenge, ["code_challenge_method"] = "S256",
                ["access_type"] = "offline", ["prompt"] = "consent select_account",
            };
            if (extraScope != null) query["include_granted_scopes"] = "true";
            if (loginHint is { Length: > 0 }) query["login_hint"] = loginHint;
            return query;
        }, openBrowser, "تم تسجيل الدخول ✓", ct);
        var tok = await PostAsync(TokenUrl, new()
        {
            ["code"] = code, ["client_id"] = DesktopClientId, ["client_secret"] = DesktopClientSecret,
            ["redirect_uri"] = redirect, ["grant_type"] = "authorization_code", ["code_verifier"] = verifier,
        }, ct);
        return FromToken(tok, device: false);
    }

    /// <summary>
    /// نافذة اختيار ملفات Google Drive للكمبيوتر (Google Picker للتطبيقات المكتبية): صفحة Google نفسها في المتصفح، يختار فيها المستخدم
    /// ملفات (ومجلدات) من Drive — ومنها ما شاركه معه غيره — فيُسمح لـ«مسار» بقراءتها وحدها (drive.file). السماح يخص «مسار» نفسه
    /// لا هذا الجهاز: الملف المختار يُفتح بعدها على كل أجهزتك، حتى الداخلة بالكود من الهاتف.
    /// يُرجع معرّفات ما اختير (فارغة = لم يختر شيئًا).
    /// </summary>
    /// <param name="fileIds">تعرض النافذة هذه الملفات وحدها (أرقامها من برنامج Google Drive على الجهاز): يحددها المستخدم كلها بـ Ctrl+A.</param>
    public static async Task<PickResult> PickDesktopAsync(Action<string> openBrowser, CancellationToken ct, string? loginHint = null, IReadOnlyCollection<string>? fileIds = null)
    {
        if (!DesktopConfigured) throw new AuthException("تسجيل الدخول بـ Google غير مُعدّ في هذه النسخة من البرنامج.");
        CheckClient(DesktopClientId, TestDesktopId != null);
        string verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        string challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var (code, redirect, q) = await LoopbackAsync(back =>
        {
            // Google: نافذة الاختيار تقبل drive.file وحدها، و prompt=consent و trigger_onepick=true مطلوبان
            var query = new Dictionary<string, string>
            {
                ["client_id"] = DesktopClientId, ["redirect_uri"] = back, ["response_type"] = "code", ["scope"] = DriveFileScope,
                ["code_challenge"] = challenge, ["code_challenge_method"] = "S256",
                ["prompt"] = "consent", ["trigger_onepick"] = "true", ["allow_multiple"] = "true", ["allow_folder_selection"] = "true",
            };
            if (loginHint is { Length: > 0 }) query["login_hint"] = loginHint;
            if (fileIds is { Count: > 0 })
            {
                query["file_ids"] = string.Join(",", fileIds);
                query.Remove("allow_folder_selection");   // ملفات بعينها: لا مجلدات (اختيار المجلد لا يسمح بما فيه)
            }
            return query;
        }, openBrowser, "تم اختيار الملفات ✓", ct);
        // إكمال الإذن عند Google. الرمز نفسه لا يلزم للقراءة (إذن drive.file يخص «مسار» كله)، لكنه يقول بأي حساب اختار المستخدم
        string? email = null;
        try
        {
            var tok = await PostAsync(TokenUrl, new()
            {
                ["code"] = code, ["client_id"] = DesktopClientId, ["client_secret"] = DesktopClientSecret,
                ["redirect_uri"] = redirect, ["grant_type"] = "authorization_code", ["code_verifier"] = verifier,
            }, ct);
            if ((string?)tok["access_token"] is { Length: > 0 } access)
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, AboutUserUrl());
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", access);
                using var res = await Http.SendAsync(req, ct);
                if (res.IsSuccessStatusCode && JsonNode.Parse(await res.Content.ReadAsStringAsync(ct)) is JsonObject about)
                    email = (string?)about["user"]?["emailAddress"];
            }
        }
        catch (Exception ex) when (ex is AuthException or HttpRequestException or System.Text.Json.JsonException && !ct.IsCancellationRequested) { Log.Info("picker token exchange: " + ex.Message); }
        var ids = (q.GetValueOrDefault("picked_file_ids") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();
        return new PickResult(ids, email);
    }

    /// <summary>ما اختاره المستخدم في نافذة Google، والحساب الذي اختار به (null = لم يُعرف).</summary>
    public sealed record PickResult(List<string> Ids, string? Email);

    internal static string AboutUserUrl() => GoogleDrive.ApiBase + "/about?fields=" + Uri.EscapeDataString("user(emailAddress)");

    public const string DriveFileScope = "https://www.googleapis.com/auth/drive.file";

    /// <summary>
    /// يفتح صفحة Google (buildQuery يأخذ عنوان الرد المحلي) وينتظر رد المتصفح على 127.0.0.1. يُرجع الكود وعنوان الرد وكل معاملات الرد.
    /// </summary>
    private static async Task<(string Code, string Redirect, Dictionary<string, string> Reply)> LoopbackAsync(
        Func<string, Dictionary<string, string>> buildQuery, Action<string> openBrowser, string okTitle, CancellationToken ct)
    {
        string state = Base64Url(RandomNumberGenerator.GetBytes(16));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            string redirect = $"http://127.0.0.1:{port}";
            var query = buildQuery(redirect);
            query["state"] = state;
            openBrowser(AuthorizeUrl + "?" + Form(query));

            // رد المتصفح: GET /?code=...&state=... (أو error=access_denied)
            using var reg = ct.Register(() => { try { listener.Stop(); } catch { } });
            while (true)
            {
                TcpClient client;
                try { client = await listener.AcceptTcpClientAsync(ct); }
                catch (Exception ex) when (ct.IsCancellationRequested) { throw new OperationCanceledException("أُلغي تسجيل الدخول", ex, ct); }
                using (client)
                {
                    var stream = client.GetStream();
                    var reader = new StreamReader(stream, Encoding.ASCII, false, 4096, leaveOpen: true);
                    string? line = await reader.ReadLineAsync(ct);
                    while (!string.IsNullOrEmpty(await reader.ReadLineAsync(ct))) { }
                    string target = line?.Split(' ').ElementAtOrDefault(1) ?? "";
                    var q = Query(target);
                    if (!q.ContainsKey("code") && !q.ContainsKey("error")) { await Reply(stream, 404, ""); continue; }   // favicon وغيره
                    bool ok = q.TryGetValue("code", out string? code) && q.GetValueOrDefault("state") == state;
                    await Reply(stream, 200, ok
                        ? $"<h2 style='font-family:Segoe UI'>{okTitle}</h2><p style='font-family:Segoe UI'>يمكنك إغلاق هذه الصفحة والعودة إلى «مسار».</p>"
                        : "<h2 style='font-family:Segoe UI'>لم يكتمل تسجيل الدخول</h2><p style='font-family:Segoe UI'>عد إلى «مسار» وحاول مرة أخرى.</p>");
                    if (!ok)
                        throw new AuthException(q.GetValueOrDefault("error") == "access_denied" ? "رفضت منح الإذن، فلم يكتمل تسجيل الدخول." : "رد غير صحيح من صفحة الدخول.");
                    return (code!, redirect, q);
                }
            }
        }
        finally { try { listener.Stop(); } catch { } }
    }

    // ------------------------------------------------------------------ الشاشة المشتركة: كود من الهاتف

    public sealed record DeviceCode(string Code, string UserCode, string VerificationUrl, int IntervalSec, DateTime ExpiresUtc);

    public static async Task<DeviceCode> StartDeviceAsync(CancellationToken ct)
    {
        if (!DeviceConfigured) throw new AuthException("الدخول بكود غير مُعدّ في هذه النسخة من البرنامج.");
        CheckClient(TvClientId, TestTvId != null);
        var r = await PostAsync(DeviceCodeUrl, new() { ["client_id"] = TvClientId, ["scope"] = Scopes }, ct);
        return new DeviceCode((string)r["device_code"]!, (string)r["user_code"]!,
            (string?)r["verification_url"] ?? (string?)r["verification_uri"] ?? "https://www.google.com/device",
            Math.Max(1, (int?)r["interval"] ?? 5), DateTime.UtcNow.AddSeconds((int?)r["expires_in"] ?? 1800));
    }

    /// <summary>انتهت مدة الكود قبل الموافقة: النافذة تطلب كودًا جديدًا وحدها.</summary>
    public sealed class DeviceCodeExpired : AuthException { public DeviceCodeExpired() : base("انتهت مدة الكود. اطلب كودًا جديدًا.") { } }

    /// <summary>
    /// ينتظر موافقة المستخدم من هاتفه. انقطاع الشبكة أو خطأ مؤقت عند Google (5xx) لا يُفشل الدخول: يُعاد السؤال حتى تنتهي مدة الكود.
    /// </summary>
    public static async Task<SignIn> WaitDeviceAsync(DeviceCode dc, CancellationToken ct, int? intervalMsForTest = null)
    {
        int interval = intervalMsForTest ?? dc.IntervalSec * 1000;
        int netErrors = 0;
        while (DateTime.UtcNow < dc.ExpiresUtc)
        {
            await Task.Delay(interval, ct);
            HttpStatusCode status; JsonObject body;
            try
            {
                (status, body) = await PostRawAsync(TokenUrl, new()
                {
                    ["client_id"] = TvClientId, ["client_secret"] = TvClientSecret, ["device_code"] = dc.Code,
                    ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
                }, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException or IOException)
            {
                netErrors++;
                Log.Info($"device sign-in: network error {netErrors}, retrying: {ex.Message}");
                continue;
            }
            if ((int)status >= 500) { netErrors++; continue; }
            if (status == HttpStatusCode.OK) return FromToken(body, device: true);
            string err = (string?)body["error"] ?? "";
            if (err == "authorization_pending") continue;
            if (err == "slow_down") { interval += 5000; continue; }
            if (err == "access_denied") throw new AuthException("رُفض الإذن من الهاتف.");
            if (err == "expired_token") break;
            throw new AuthException("تعذّر تسجيل الدخول: " + err);
        }
        throw new DeviceCodeExpired();
    }

    // ------------------------------------------------------------------ التجديد والخروج

    /// <summary>رمز وصول جديد من رمز التجديد. null = الحساب لم يعد يسمح («مسار» أُلغي من الحساب، أو الرمز انتهى).</summary>
    public static async Task<(string Access, DateTime ExpiresUtc)?> RefreshAsync(string refreshToken, bool device, CancellationToken ct)
    {
        var (status, body) = await PostRawAsync(TokenUrl, new()
        {
            ["client_id"] = device ? TvClientId : DesktopClientId, ["client_secret"] = device ? TvClientSecret : DesktopClientSecret,
            ["refresh_token"] = refreshToken, ["grant_type"] = "refresh_token",
        }, ct);
        if (status == HttpStatusCode.OK)
            return ((string)body["access_token"]!, DateTime.UtcNow.AddSeconds(((int?)body["expires_in"] ?? 3600) - 60));
        if ((string?)body["error"] is "invalid_grant" or "unauthorized_client") return null;
        throw new HttpRequestException("token refresh: " + status);
    }

    /// <summary>إلغاء رمز التجديد عند Google (تسجيل الخروج). لا يرمي.</summary>
    public static async Task RevokeAsync(string token)
    {
        try { await PostRawAsync(RevokeUrl, new() { ["token"] = token }, CancellationToken.None); }
        catch (Exception ex) { Log.Info("google revoke: " + ex.Message); }
    }

    // ------------------------------------------------------------------ أدوات

    private static SignIn FromToken(JsonObject tok, bool device)
    {
        string refresh = (string?)tok["refresh_token"] ?? "";
        string access = (string?)tok["access_token"] ?? "";
        if (refresh.Length == 0 || access.Length == 0) throw new AuthException("لم يُرجع Google رمز دخول دائمًا. حاول مرة أخرى.");
        var claims = IdTokenClaims((string?)tok["id_token"]);
        string scope = (string?)tok["scope"] ?? Scopes;
        if (!scope.Contains("drive.file")) throw new AuthException("لم تُمنح صلاحية ملفات «مسار» في Drive. سجّل الدخول مرة أخرى ووافق على كل الصلاحيات المطلوبة.");
        return new SignIn(refresh, access, DateTime.UtcNow.AddSeconds(((int?)tok["expires_in"] ?? 3600) - 60),
            (string?)claims?["sub"] ?? "", (string?)claims?["email"] ?? "", (string?)claims?["name"] ?? (string?)claims?["email"] ?? "", device, scope);
    }

    /// <summary>محتوى id_token (وصل مباشرة من Google عبر HTTPS، فلا حاجة للتحقق من توقيعه هنا).</summary>
    internal static JsonObject? IdTokenClaims(string? idToken)
    {
        try
        {
            string? payload = idToken?.Split('.').ElementAtOrDefault(1);
            if (payload == null) return null;
            payload = payload.Replace('-', '+').Replace('_', '/');
            payload += new string('=', (4 - payload.Length % 4) % 4);
            return JsonNode.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload))) as JsonObject;
        }
        catch { return null; }
    }

    private static async Task<JsonObject> PostAsync(string url, Dictionary<string, string> form, CancellationToken ct)
    {
        var (status, body) = await PostRawAsync(url, form, ct);
        if (status != HttpStatusCode.OK)
            throw new AuthException($"رد Google: {(string?)body["error_description"] ?? (string?)body["error"] ?? status.ToString()}");
        return body;
    }

    private static async Task<(HttpStatusCode, JsonObject)> PostRawAsync(string url, Dictionary<string, string> form, CancellationToken ct)
    {
        using var res = await Http.PostAsync(url, new FormUrlEncodedContent(form), ct);
        string text = await res.Content.ReadAsStringAsync(ct);
        JsonObject body;
        try { body = JsonNode.Parse(text.Length == 0 ? "{}" : text) as JsonObject ?? new JsonObject(); } catch { body = new JsonObject(); }
        return (res.StatusCode, body);
    }

    private static async Task Reply(Stream s, int code, string html)
    {
        byte[] body = Encoding.UTF8.GetBytes("<!DOCTYPE html><html dir='rtl'><head><meta charset='utf-8'></head><body>" + html + "</body></html>");
        string head = $"HTTP/1.1 {code} {(code == 200 ? "OK" : "Not Found")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
        await s.WriteAsync(Encoding.ASCII.GetBytes(head));
        await s.WriteAsync(body);
    }

    internal static string Form(Dictionary<string, string> v) => string.Join("&", v.Select(kv => Uri.EscapeDataString(kv.Key) + "=" + Uri.EscapeDataString(kv.Value)));

    internal static Dictionary<string, string> Query(string target)
    {
        var d = new Dictionary<string, string>();
        int i = target.IndexOf('?');
        if (i < 0) return d;
        foreach (string part in target[(i + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            string k = Uri.UnescapeDataString(eq < 0 ? part : part[..eq]), v = eq < 0 ? "" : Uri.UnescapeDataString(part[(eq + 1)..].Replace('+', ' '));
            d[k] = v;
        }
        return d;
    }

    private static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
