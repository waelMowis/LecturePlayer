using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace LecturePlayer.Data;

/// <summary>
/// واجهة Google Drive (v3) بالحد الأدنى الذي تحتاجه المزامنة: سرد ملفات «مسار»، وإنشاء مجلد، ورفع (يكمل من حيث توقف
/// للملفات الكبيرة)، وتنزيل (يكمل كذلك)، ونقل إلى سلة المهملات، والمساحة. بصلاحية drive.file لا يرى إلا ما أنشأه «مسار».
/// </summary>
public sealed class GoogleDrive
{
    internal static string ApiBase = "https://www.googleapis.com/drive/v3";
    internal static string UploadBase = "https://www.googleapis.com/upload/drive/v3";
    public const string FolderMime = "application/vnd.google-apps.folder";
    private const string Fields = "id,name,mimeType,parents,md5Checksum,size,modifiedTime,trashed";
    internal const long SimpleUploadMax = 5L * 1024 * 1024;
    internal static int ChunkSize = 8 * 1024 * 1024;   // مضاعف 256KB كما تطلب Google

    private readonly HttpClient _http;
    private readonly Func<bool, CancellationToken, Task<string>> _token;   // (forceRefresh) → رمز وصول

    public GoogleDrive(HttpClient http, Func<bool, CancellationToken, Task<string>> token) { _http = http; _token = token; }

    public sealed record RemoteFile(string Id, string Name, bool IsFolder, string? Parent, string? Md5, long Size, DateTime ModifiedUtc);

    public sealed class DriveException : Exception
    {
        public HttpStatusCode Status { get; }
        public DriveException(HttpStatusCode s, string m) : base(m) => Status = s;
    }

    // ------------------------------------------------------------------ قراءة

    /// <summary>كل ما يراه «مسار» في Drive (ما أنشأه هو، غير المحذوف).</summary>
    public async Task<List<RemoteFile>> ListAllAsync(CancellationToken ct)
    {
        var all = new List<RemoteFile>();
        string? page = null;
        do
        {
            string url = $"{ApiBase}/files?q={Uri.EscapeDataString("trashed=false")}&spaces=drive&pageSize=1000&fields={Uri.EscapeDataString("nextPageToken,files(" + Fields + ")")}"
                         + (page != null ? "&pageToken=" + Uri.EscapeDataString(page) : "");
            var body = await JsonAsync(HttpMethod.Get, url, null, ct);
            foreach (var f in body["files"]?.AsArray() ?? new JsonArray()) if (f is JsonObject o) all.Add(Parse(o));
            page = (string?)body["nextPageToken"];
        } while (page != null);
        return all;
    }

    // ------------------------------------------------------------------ ملفات اختارها المستخدم (منها المشاركة معه)

    /// <summary>بيانات ملف واحد بمعرّفه (ولو كان في مجلد شاركه غيرك، أو في Drive مشترك). null = لا يراه «مسار».</summary>
    public async Task<RemoteFile?> GetAsync(string id, CancellationToken ct)
    {
        try { return Parse(await JsonAsync(HttpMethod.Get, $"{ApiBase}/files/{Uri.EscapeDataString(id)}?supportsAllDrives=true&fields={Uri.EscapeDataString(Fields)}", null, ct)); }
        catch (DriveException ex) when (ex.Status is HttpStatusCode.NotFound or HttpStatusCode.Forbidden) { return null; }
    }

    /// <summary>
    /// ما داخل مجلد (غير المحذوف). بصلاحية drive.file قد لا يُرى إلا ما اختاره المستخدم منه: القائمة الفارغة لا تعني أن المجلد فارغ.
    /// </summary>
    public async Task<List<RemoteFile>> ListChildrenAsync(string folderId, CancellationToken ct)
    {
        var all = new List<RemoteFile>();
        string? page = null;
        string q = $"'{folderId.Replace("\\", "\\\\").Replace("'", "\\'")}' in parents and trashed=false";
        do
        {
            string url = $"{ApiBase}/files?q={Uri.EscapeDataString(q)}&pageSize=1000&supportsAllDrives=true&includeItemsFromAllDrives=true&fields={Uri.EscapeDataString("nextPageToken,files(" + Fields + ")")}"
                         + (page != null ? "&pageToken=" + Uri.EscapeDataString(page) : "");
            JsonObject body;
            try { body = await JsonAsync(HttpMethod.Get, url, null, ct); }
            catch (DriveException ex) when (ex.Status is HttpStatusCode.NotFound or HttpStatusCode.Forbidden) { break; }
            foreach (var f in body["files"]?.AsArray() ?? new JsonArray()) if (f is JsonObject o) all.Add(Parse(o));
            page = (string?)body["nextPageToken"];
        } while (page != null);
        return all;
    }

    /// <summary>رابط محتوى الملف (يُطلب برمز الوصول، ويقبل Range للتقديم والرجوع).</summary>
    public static string MediaUrl(string id) => $"{ApiBase}/files/{Uri.EscapeDataString(id)}?alt=media&supportsAllDrives=true";

    public async Task<(long Limit, long Usage)> QuotaAsync(CancellationToken ct)
    {
        var b = await JsonAsync(HttpMethod.Get, $"{ApiBase}/about?fields=storageQuota", null, ct);
        var q = b["storageQuota"];
        long L(string k) => long.TryParse((string?)q?[k], out long v) ? v : 0;
        return (L("limit"), L("usage"));   // limit = 0: مساحة بلا حد معلن
    }

    // ------------------------------------------------------------------ كتابة

    public async Task<RemoteFile> CreateFolderAsync(string name, string? parentId, CancellationToken ct)
    {
        var meta = new JsonObject { ["name"] = name, ["mimeType"] = FolderMime };
        if (parentId != null) meta["parents"] = new JsonArray(parentId);
        return Parse(await JsonAsync(HttpMethod.Post, $"{ApiBase}/files?fields={Fields}", meta, ct));
    }

    public async Task TrashAsync(string id, CancellationToken ct) =>
        await JsonAsync(HttpMethod.Patch, $"{ApiBase}/files/{id}?fields=id", new JsonObject { ["trashed"] = true }, ct);

    /// <summary>
    /// رفع ملف (جديد في parentId، أو محتوى جديد لملف موجود existingId). الكبير يُرفع على أجزاء، ورابط الجلسة يُحفظ
    /// (session) ليكمل من حيث توقف إن انقطع الاتصال أو أُغلق البرنامج.
    /// </summary>
    public async Task<RemoteFile> UploadAsync(string localPath, string name, string? parentId, string? existingId, CancellationToken ct,
        Func<string?>? loadSession = null, Action<string?>? saveSession = null, Action<long, long>? progress = null)
    {
        long size = new FileInfo(localPath).Length;
        var meta = new JsonObject { ["name"] = name };
        if (existingId == null && parentId != null) meta["parents"] = new JsonArray(parentId);
        string target = existingId == null ? $"{UploadBase}/files" : $"{UploadBase}/files/{existingId}";
        var method = existingId == null ? HttpMethod.Post : HttpMethod.Patch;

        if (size <= SimpleUploadMax)
        {
            byte[] data = await ReadShared(localPath, ct);
            return Parse(await SendAsync(() =>
            {
                string boundary = "masar" + Guid.NewGuid().ToString("N");
                var content = new MultipartContent("related", boundary);
                content.Add(new StringContent(meta.ToJsonString(), Encoding.UTF8, "application/json"));
                var bytes = new ByteArrayContent(data);
                bytes.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                content.Add(bytes);
                return new HttpRequestMessage(method, $"{target}?uploadType=multipart&fields={Fields}") { Content = content };
            }, ct));
        }

        // كبير: جلسة رفع تكمل من حيث توقفت
        string? session = loadSession?.Invoke();
        long sent = 0;
        if (session != null)
        {
            var status = await SessionStatus(session, size, ct);
            if (status.Done != null) { saveSession?.Invoke(null); return status.Done; }
            if (status.Offset < 0) session = null; else sent = status.Offset;
        }
        if (session == null)
        {
            using var res = await RawAsync(() => new HttpRequestMessage(method, $"{target}?uploadType=resumable&fields={Fields}")
            {
                Content = new StringContent(meta.ToJsonString(), Encoding.UTF8, "application/json")
            }, ct);
            await EnsureOk(res, ct);
            session = res.Headers.Location?.ToString() ?? throw new DriveException(res.StatusCode, "لا رابط لجلسة الرفع");
            saveSession?.Invoke(session);
        }
        using var fs = new FileStream(localPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        byte[] buf = new byte[ChunkSize];
        while (true)
        {
            fs.Position = sent;
            int n = 0, r;
            while (n < buf.Length && (r = await fs.ReadAsync(buf.AsMemory(n, buf.Length - n), ct)) > 0) n += r;
            var req = new HttpRequestMessage(HttpMethod.Put, session) { Content = new ByteArrayContent(buf, 0, n) };
            req.Content.Headers.ContentRange = n == 0 ? new ContentRangeHeaderValue(size) : new ContentRangeHeaderValue(sent, sent + n - 1, size);
            HttpResponseMessage res;
            try { res = await _http.SendAsync(req, ct); }
            catch (HttpRequestException) { var st = await SessionStatus(session, size, ct); if (st.Done != null) { saveSession?.Invoke(null); return st.Done; } sent = Math.Max(0, st.Offset); continue; }
            using (res)
            {
                if ((int)res.StatusCode == 308)
                {
                    sent = res.Headers.TryGetValues("Range", out var rv) && long.TryParse(rv.First().Split('-').Last(), out long last) ? last + 1 : 0;
                    progress?.Invoke(sent, size);
                    continue;
                }
                if (res.StatusCode is HttpStatusCode.OK or HttpStatusCode.Created)
                {
                    saveSession?.Invoke(null);
                    progress?.Invoke(size, size);
                    return Parse(JsonNode.Parse(await res.Content.ReadAsStringAsync(ct))!.AsObject());
                }
                if (res.StatusCode == HttpStatusCode.NotFound) { saveSession?.Invoke(null); throw new DriveException(res.StatusCode, "انتهت جلسة الرفع"); }
                if ((int)res.StatusCode >= 500) { await Task.Delay(1500, ct); var st = await SessionStatus(session, size, ct); if (st.Done != null) { saveSession?.Invoke(null); return st.Done; } sent = Math.Max(0, st.Offset); continue; }
                await EnsureOk(res, ct);
            }
        }
    }

    private async Task<(long Offset, RemoteFile? Done)> SessionStatus(string session, long size, CancellationToken ct)
    {
        var req = new HttpRequestMessage(HttpMethod.Put, session) { Content = new ByteArrayContent(Array.Empty<byte>()) };
        req.Content.Headers.ContentRange = new ContentRangeHeaderValue(size);   // bytes */size
        using var res = await _http.SendAsync(req, ct);
        if ((int)res.StatusCode == 308)
            return (res.Headers.TryGetValues("Range", out var rv) && long.TryParse(rv.First().Split('-').Last(), out long last) ? last + 1 : 0, null);
        if (res.StatusCode is HttpStatusCode.OK or HttpStatusCode.Created)
            return (size, Parse(JsonNode.Parse(await res.Content.ReadAsStringAsync(ct))!.AsObject()));
        return (-1, null);   // الجلسة انتهت: تبدأ جلسة جديدة
    }

    /// <summary>تنزيل ملف إلى dest (عبر dest.part، ويكمل من حيث توقف). الكتابة النهائية ذرّية.</summary>
    public async Task DownloadAsync(string id, string dest, CancellationToken ct, Action<long, long>? progress = null)
    {
        string part = dest + ".masar-part";
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        for (int attempt = 1; ; attempt++)
        {
            long have = File.Exists(part) ? new FileInfo(part).Length : 0;
            try
            {
                using var res = await RawAsync(() =>
                {
                    var r = new HttpRequestMessage(HttpMethod.Get, $"{ApiBase}/files/{Uri.EscapeDataString(id)}?alt=media&supportsAllDrives=true");
                    if (have > 0) r.Headers.Range = new RangeHeaderValue(have, null);
                    return r;
                }, ct, HttpCompletionOption.ResponseHeadersRead);
                if (res.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable) { File.Delete(part); continue; }
                await EnsureOk(res, ct);
                bool append = res.StatusCode == HttpStatusCode.PartialContent && have > 0;
                long total = (res.Content.Headers.ContentRange?.Length) ?? ((res.Content.Headers.ContentLength ?? 0) + (append ? have : 0));
                await using (var input = await res.Content.ReadAsStreamAsync(ct))
                await using (var output = new FileStream(part, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    byte[] buf = new byte[81920];
                    long got = append ? have : 0;
                    int n;
                    while ((n = await input.ReadAsync(buf, ct)) > 0) { await output.WriteAsync(buf.AsMemory(0, n), ct); got += n; progress?.Invoke(got, total); }
                }
                File.Move(part, dest, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException && attempt < 4 && !ct.IsCancellationRequested)
            {
                await Task.Delay(1000 * attempt, ct);
            }
        }
    }

    // ------------------------------------------------------------------ نقل

    private static async Task<byte[]> ReadShared(string path, CancellationToken ct)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var ms = new MemoryStream();
        await fs.CopyToAsync(ms, ct);
        return ms.ToArray();
    }

    private async Task<JsonObject> JsonAsync(HttpMethod method, string url, JsonObject? body, CancellationToken ct) =>
        await SendAsync(() => new HttpRequestMessage(method, url)
        {
            Content = body == null ? null : new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
        }, ct);

    private async Task<JsonObject> SendAsync(Func<HttpRequestMessage> make, CancellationToken ct)
    {
        using var res = await RawAsync(make, ct);
        await EnsureOk(res, ct);
        string text = await res.Content.ReadAsStringAsync(ct);
        return text.Length == 0 ? new JsonObject() : JsonNode.Parse(text)!.AsObject();
    }

    /// <summary>طلب برمز الوصول: 401 = رمز منتهٍ (يُجدَّد مرة)، و429/5xx = إعادة بعد انتظار متزايد.</summary>
    private async Task<HttpResponseMessage> RawAsync(Func<HttpRequestMessage> make, CancellationToken ct, HttpCompletionOption option = HttpCompletionOption.ResponseContentRead)
    {
        bool refreshed = false;
        for (int attempt = 1; ; attempt++)
        {
            var req = make();
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await _token(false, ct));
            var res = await _http.SendAsync(req, option, ct);
            if (res.StatusCode == HttpStatusCode.Unauthorized && !refreshed)
            {
                res.Dispose(); refreshed = true;
                await _token(true, ct);
                continue;
            }
            bool retry = res.StatusCode == HttpStatusCode.TooManyRequests || (int)res.StatusCode >= 500
                         || (res.StatusCode == HttpStatusCode.Forbidden && (await res.Content.ReadAsStringAsync(ct)).Contains("RateLimitExceeded", StringComparison.OrdinalIgnoreCase));
            if (retry && attempt < 5)
            {
                res.Dispose();
                await Task.Delay(TimeSpan.FromMilliseconds(DelayForTest ?? (500 * Math.Pow(2, attempt) + Random.Shared.Next(250))), ct);
                continue;
            }
            return res;
        }
    }

    internal static int? DelayForTest;

    private static async Task EnsureOk(HttpResponseMessage res, CancellationToken ct)
    {
        if (res.IsSuccessStatusCode) return;
        string body = "";
        try { body = await res.Content.ReadAsStringAsync(ct); } catch { }
        string msg = res.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "انتهى تسجيل الدخول. سجّل الدخول مرة أخرى.",
            HttpStatusCode.Forbidden when body.Contains("storageQuotaExceeded") => "مساحة حسابك في Google Drive ممتلئة.",
            HttpStatusCode.Forbidden => "رفض Google Drive الطلب.",
            HttpStatusCode.NotFound => "الملف غير موجود في Drive.",
            _ => "خطأ من Google Drive (" + (int)res.StatusCode + ")."
        };
        Log.Info($"drive {(int)res.StatusCode}: {(body.Length > 300 ? body[..300] : body)}");
        throw new DriveException(res.StatusCode, msg);
    }

    internal static RemoteFile Parse(JsonObject o) => new(
        (string)o["id"]!, (string?)o["name"] ?? "", (string?)o["mimeType"] == FolderMime,
        o["parents"]?.AsArray().Select(p => (string?)p).FirstOrDefault(),
        (string?)o["md5Checksum"], long.TryParse((string?)o["size"], out long s) ? s : 0,
        DateTime.TryParse((string?)o["modifiedTime"], null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var m) ? m : DateTime.MinValue);
}
