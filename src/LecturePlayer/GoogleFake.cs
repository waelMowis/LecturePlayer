using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace LecturePlayer;

/// <summary>
/// خادم Google وهمي للفحص الآلي (بلا إنترنت ولا حساب حقيقي): تسجيل الدخول (رمز، تجديد، إلغاء، كود الهاتف)
/// وواجهة Drive v3 بالقدر الذي يستعمله «مسار» (سرد، مجلدات، رفع بسيط وعلى أجزاء، تنزيل بنطاق، سلة المهملات، المساحة).
/// </summary>
internal sealed class GoogleFake : HttpMessageHandler
{
    public const string Host = "https://fake.google";
    public sealed class FakeFile
    {
        public string Id = "", Name = "", Mime = "application/octet-stream";
        public List<string> Parents = new();
        public byte[] Data = Array.Empty<byte>();
        public bool Trashed;
        public DateTime Modified = DateTime.UtcNow;
        public bool IsFolder => Mime == Data_.FolderMime;
    }
    private static class Data_ { public const string FolderMime = "application/vnd.google-apps.folder"; }

    public readonly Dictionary<string, FakeFile> Files = new();
    /// <summary>مجلدات مشاركة لا يرى «مسار» ما داخلها (اختير المجلد وحده في نافذة Google).</summary>
    public readonly HashSet<string> HiddenChildren = new();
    public readonly HashSet<string> RefreshTokens = new(), AccessTokens = new();
    public int Revokes;
    public int Requests;
    public readonly List<string> Log = new();
    public int Writes;          // طلبات تكتب في Drive (لا قراءة)
    public long UploadedBytes;  // بايتات المحتوى المستلمة في الرفع
    public string Email = "teacher@example.com", Subject = "sub-123", Name = "معلم الفحص";
    /// <summary>حساب من اختار في نافذة اختيار الملفات (null = حساب «مسار» نفسه).</summary>
    public string? PickerEmail;
    public bool GrantDriveScope = true;
    public int DevicePendingPolls = 2;
    public bool DeviceDeny;
    /// <summary>عدد أسئلة الموافقة التالية التي تفشل كأن الشبكة انقطعت لحظة.</summary>
    public int DeviceNetFailPolls;
    /// <summary>سؤال الموافقة التالي يرد «انتهت مدة الكود» (مرة واحدة)، والكود التالي مختلف.</summary>
    public bool DeviceExpireOnce;
    private int _deviceCodes;
    /// <summary>الصلاحيات التي تُمنح فوق Drive (التقويم مثلًا).</summary>
    public string ExtraScope = "";
    /// <summary>تقويم Google الوهمي: التقاويم والمواعيد (بالمعرّف)، وكل تغيير يأخذ رقمًا (رمز المزامنة).</summary>
    public readonly Dictionary<string, JsonObject> Calendars = new();
    public readonly Dictionary<string, JsonObject> CalEvents = new();
    private readonly Dictionary<string, long> _calSeqOf = new();
    private long _calSeq;
    /// <summary>تعديل من «واجهة Google» في الفحص: الموعد يأخذ ختمًا جديدًا ورقم تغيير.</summary>
    public void CalTouch(string id, Action<JsonObject> change)
    {
        lock (_lock)
        {
            var e = CalEvents[id];
            change(e);
            e["updated"] = DateTime.UtcNow.AddSeconds(2).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'");
            _calSeqOf[id] = ++_calSeq;
        }
    }
    public void CalAdd(JsonObject e) { lock (_lock) { CalEvents[(string)e["id"]!] = e; e["status"] ??= "confirmed"; e["updated"] = DateTime.UtcNow.AddSeconds(2).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'"); _calSeqOf[(string)e["id"]!] = ++_calSeq; } }
    public bool Offline;        // كل طلب يفشل كأن الإنترنت مقطوع
    public int PageSize = 7;    // صفحات صغيرة: السرد على صفحات يُفحص
    public long Limit = 15L * 1024 * 1024 * 1024;
    /// <summary>فشل اتصال مُفتعل بعد هذا القدر من بايتات الرفع (مرة واحدة).</summary>
    public long FailUploadAfter = -1;
    /// <summary>مع FailUploadAfter: الانقطاع يستمر (كل طلب بعده يفشل حتى Offline = false) — كإغلاق البرنامج في منتصف الرفع.</summary>
    public bool OfflineOnUploadFailure;
    /// <summary>فشل اتصال مُفتعل بعد هذا القدر من بايتات التنزيل (مرة واحدة).</summary>
    public long FailDownloadAfter = -1;
    public readonly List<long> DownloadFrom = new();   // بداية كل طلب تنزيل (Range)
    private readonly Dictionary<string, (FakeFile? Existing, JsonObject Meta, MemoryStream Buf, long Total)> _sessions = new();
    private int _seq, _devicePolls;
    private readonly object _lock = new();

    private string NewId() => "f" + Interlocked.Increment(ref _seq).ToString("D4");

    public void Install()
    {
        Data.GoogleAuth.AuthorizeUrl = Host + "/auth";
        Data.GoogleAuth.TokenUrl = Host + "/token";
        Data.GoogleAuth.DeviceCodeUrl = Host + "/device/code";
        Data.GoogleAuth.RevokeUrl = Host + "/revoke";
        Data.GoogleAuth.Http = new HttpClient(this, disposeHandler: false);
        Data.GoogleCalendarSync.Api = Host + "/calendar/v3";
        MainForm.CalendarHttp = new HttpClient(this, disposeHandler: false);
        MainForm.PrayerEmailHttp = new HttpClient(this, disposeHandler: false);
        Data.GoogleDrive.ApiBase = Host + "/drive/v3";
        Data.GoogleDrive.UploadBase = Host + "/upload/drive/v3";
        Data.GoogleAuth.TestDesktopId = "desk-id"; Data.GoogleAuth.TestDesktopSecret = "desk-secret";
        Data.GoogleAuth.TestTvId = "tv-id"; Data.GoogleAuth.TestTvSecret = "tv-secret";
        MainForm.DriveHttp = new HttpClient(this, disposeHandler: false);
    }

    public static void Uninstall()
    {
        Data.GoogleAuth.AuthorizeUrl = "https://accounts.google.com/o/oauth2/v2/auth";
        Data.GoogleAuth.TokenUrl = "https://oauth2.googleapis.com/token";
        Data.GoogleAuth.DeviceCodeUrl = "https://oauth2.googleapis.com/device/code";
        Data.GoogleAuth.RevokeUrl = "https://oauth2.googleapis.com/revoke";
        Data.GoogleAuth.Http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        Data.GoogleCalendarSync.Api = "https://www.googleapis.com/calendar/v3";
        MainForm.CalendarHttp = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        MainForm.PrayerEmailHttp = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        Data.GoogleDrive.ApiBase = "https://www.googleapis.com/drive/v3";
        Data.GoogleDrive.UploadBase = "https://www.googleapis.com/upload/drive/v3";
        Data.GoogleAuth.TestDesktopId = Data.GoogleAuth.TestDesktopSecret = Data.GoogleAuth.TestTvId = Data.GoogleAuth.TestTvSecret = null;
        MainForm.DriveHttp = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
    }

    /// <summary>كل رموز الوصول تنتهي الآن (يُفحص التجديد).</summary>
    public void ExpireAccess() { lock (_lock) AccessTokens.Clear(); }

    public string IdToken() =>
        "x." + Convert.ToBase64String(Encoding.UTF8.GetBytes(new JsonObject { ["sub"] = Subject, ["email"] = Email, ["name"] = Name }.ToJsonString())).TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".y";

    private JsonObject Tokens(bool withRefresh = true)
    {
        string access = "acc-" + Guid.NewGuid().ToString("N"), refresh = "ref-" + Guid.NewGuid().ToString("N");
        AccessTokens.Add(access);
        var o = new JsonObject { ["access_token"] = access, ["expires_in"] = 3599, ["id_token"] = IdToken(), ["token_type"] = "Bearer",
            ["scope"] = (GrantDriveScope ? "openid https://www.googleapis.com/auth/userinfo.email https://www.googleapis.com/auth/drive.file" : "openid email") + (ExtraScope.Length > 0 ? " " + ExtraScope : "") };
        if (withRefresh) { RefreshTokens.Add(refresh); o["refresh_token"] = refresh; }
        return o;
    }

    public string? Path(FakeFile f)
    {
        var parts = new List<string>();
        var cur = f;
        for (int i = 0; i < 64; i++)
        {
            parts.Add(cur.Name);
            if (cur.Parents.Count == 0 || !Files.TryGetValue(cur.Parents[0], out var p)) { parts.Reverse(); return string.Join("/", parts); }
            cur = p;
        }
        return null;
    }

    public FakeFile? ByPath(string path) { lock (_lock) return Files.Values.Where(f => !f.Trashed).FirstOrDefault(f => Path(f) == path); }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        Interlocked.Increment(ref Requests);
        if (Offline) throw new HttpRequestException("offline (fake)");
        string path = req.RequestUri!.AbsolutePath;
        var q = Data.GoogleAuth.Query(req.RequestUri.Query.Length > 0 ? "?" + req.RequestUri.Query.TrimStart('?') : "");
        byte[] body = req.Content == null ? Array.Empty<byte>() : await req.Content.ReadAsByteArrayAsync(ct);
        if (path == "/token" && DeviceNetFailPolls > 0 && Encoding.UTF8.GetString(body).Contains("device_code"))
        {
            DeviceNetFailPolls--;
            throw new HttpRequestException("network blip (fake)");
        }
        lock (_lock)
        {
            Log.Add(req.Method + " " + path);
            if (path == "/token" || path == "/device/code" || path == "/revoke") return Auth(path, Data.GoogleAuth.Query("?" + Encoding.UTF8.GetString(body)));

            string? bearer = req.Headers.Authorization?.Parameter;
            if (path.StartsWith("/upload/session/"))
                return UploadChunk(path["/upload/session/".Length..], req, body);
            if (bearer == null || !AccessTokens.Contains(bearer)) return Json(HttpStatusCode.Unauthorized, new JsonObject { ["error"] = new JsonObject { ["code"] = 401 } });

            if (req.Method != HttpMethod.Get) Writes++;
            if (path.StartsWith("/calendar/v3/")) return Calendar(req.Method, path["/calendar/v3".Length..], q, body);
            if (path == "/drive/v3/about")
                return Json(HttpStatusCode.OK, new JsonObject { ["storageQuota"] = new JsonObject { ["limit"] = Limit.ToString(), ["usage"] = Files.Values.Sum(f => (long)f.Data.Length).ToString() },
                    ["user"] = new JsonObject { ["emailAddress"] = PickerEmail ?? Email } });
            if (path == "/drive/v3/files" && req.Method == HttpMethod.Get) return List(q);
            if (path == "/drive/v3/files" && req.Method == HttpMethod.Post)
            {
                var meta = JsonNode.Parse(body)!.AsObject();
                var f = new FakeFile { Id = NewId(), Name = (string)meta["name"]!, Mime = (string?)meta["mimeType"] ?? "application/octet-stream" };
                if (meta["parents"] is JsonArray pa) f.Parents.AddRange(pa.Select(p => (string)p!));
                Files[f.Id] = f;
                return Json(HttpStatusCode.OK, Meta(f));
            }
            if (path.StartsWith("/drive/v3/files/"))
            {
                string id = path["/drive/v3/files/".Length..];
                if (!Files.TryGetValue(id, out var f)) return Json(HttpStatusCode.NotFound, new JsonObject());
                if (req.Method == HttpMethod.Patch)
                {
                    var meta = JsonNode.Parse(body)!.AsObject();
                    if (meta["trashed"] is { } t) f.Trashed = (bool)t;
                    f.Modified = DateTime.UtcNow;
                    return Json(HttpStatusCode.OK, Meta(f));
                }
                if (q.GetValueOrDefault("alt") == "media") return Media(f, req);
                return Json(HttpStatusCode.OK, Meta(f));
            }
            if (path.StartsWith("/upload/drive/v3/files"))
            {
                string? id = path.Length > "/upload/drive/v3/files/".Length ? path["/upload/drive/v3/files/".Length..] : null;
                FakeFile? existing = id != null && Files.TryGetValue(id, out var e) ? e : null;
                if (id != null && existing == null) return Json(HttpStatusCode.NotFound, new JsonObject());
                if (q.GetValueOrDefault("uploadType") == "multipart") return Multipart(existing, req, body);
                if (q.GetValueOrDefault("uploadType") == "resumable")
                {
                    string sid = Guid.NewGuid().ToString("N");
                    _sessions[sid] = (existing, JsonNode.Parse(body)!.AsObject(), new MemoryStream(), -1);
                    var res = new HttpResponseMessage(HttpStatusCode.OK);
                    res.Headers.Location = new Uri(Host + "/upload/session/" + sid);
                    return res;
                }
            }
            return Json(HttpStatusCode.NotFound, new JsonObject { ["error"] = "no route " + path });
        }
    }

    private HttpResponseMessage Auth(string path, Dictionary<string, string> form)
    {
        // كما في Google: إلغاء رمز واحد يُلغي الإذن كله — كل رموز الحساب على كل الأجهزة (وكل عملاء المشروع)
        if (path == "/revoke") { Revokes++; RefreshTokens.Clear(); return Json(HttpStatusCode.OK, new JsonObject()); }
        if (path == "/device/code")
        {
            _devicePolls = 0;
            _deviceCodes++;
            string userCode = _expiredIssued ? "NEXT-CODE" : "ABCD-EFGH";
            _expiredIssued = false;
            return Json(HttpStatusCode.OK, new JsonObject { ["device_code"] = "dev-code", ["user_code"] = userCode, ["verification_url"] = "https://www.google.com/device", ["interval"] = 1, ["expires_in"] = 600 });
        }
        string grant = form.GetValueOrDefault("grant_type") ?? "";
        if (grant == "authorization_code")
            return form.GetValueOrDefault("code") == "good-code" && form.GetValueOrDefault("code_verifier")?.Length >= 43 && form.GetValueOrDefault("client_secret") == "desk-secret"
                ? Json(HttpStatusCode.OK, Tokens()) : Json(HttpStatusCode.BadRequest, new JsonObject { ["error"] = "invalid_grant" });
        if (grant == "refresh_token")
            return RefreshTokens.Contains(form.GetValueOrDefault("refresh_token") ?? "")
                ? Json(HttpStatusCode.OK, Tokens(withRefresh: false)) : Json(HttpStatusCode.BadRequest, new JsonObject { ["error"] = "invalid_grant" });
        if (grant.EndsWith("device_code"))
        {
            if (DeviceDeny) return Json(HttpStatusCode.BadRequest, new JsonObject { ["error"] = "access_denied" });
            if (DeviceExpireOnce) { DeviceExpireOnce = false; _expiredIssued = true; return Json(HttpStatusCode.BadRequest, new JsonObject { ["error"] = "expired_token" }); }
            if (++_devicePolls <= DevicePendingPolls) return Json(HttpStatusCode.BadRequest, new JsonObject { ["error"] = "authorization_pending" });
            return form.GetValueOrDefault("client_secret") == "tv-secret" ? Json(HttpStatusCode.OK, Tokens()) : Json(HttpStatusCode.BadRequest, new JsonObject { ["error"] = "invalid_client" });
        }
        return Json(HttpStatusCode.BadRequest, new JsonObject { ["error"] = "unsupported_grant_type" });
    }

    private bool _expiredIssued;

    /// <summary>واجهة تقويم Google (ما يستعمله «مسار» منها فقط).</summary>
    private HttpResponseMessage Calendar(HttpMethod m, string path, Dictionary<string, string> q, byte[] body)
    {
        var seg = path.Trim('/').Split('/').Select(Uri.UnescapeDataString).ToArray();   // calendars/{id}/events/{eid}
        string Now() => DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'");
        if (seg.Length == 1 && seg[0] == "calendars" && m == HttpMethod.Post)
        {
            var c = JsonNode.Parse(body)!.AsObject();
            string id = "cal" + (Calendars.Count + 1) + "@group.calendar.google.com";
            c["id"] = id; Calendars[id] = c;
            return Json(HttpStatusCode.OK, (JsonObject)c.DeepClone());
        }
        if (seg.Length < 2 || seg[0] != "calendars" || !Calendars.ContainsKey(seg[1])) return Json(HttpStatusCode.NotFound, new JsonObject { ["error"] = "calendar" });
        if (seg.Length == 2 && m == HttpMethod.Delete) { Calendars.Remove(seg[1]); return new HttpResponseMessage(HttpStatusCode.NoContent); }
        if (seg.Length == 2) return Json(HttpStatusCode.OK, (JsonObject)Calendars[seg[1]].DeepClone());
        if (seg[2] != "events") return Json(HttpStatusCode.NotFound, new JsonObject());
        if (seg.Length == 3 && m == HttpMethod.Get)
        {
            long since = long.TryParse(q.GetValueOrDefault("syncToken"), out long t) ? t : -1;
            var items = CalEvents.Where(kv => since < 0 ? (q.GetValueOrDefault("showDeleted") == "true" || (string?)kv.Value["status"] != "cancelled") : _calSeqOf.GetValueOrDefault(kv.Key) > since)
                .Select(kv => (JsonNode)kv.Value.DeepClone()).ToArray();
            return Json(HttpStatusCode.OK, new JsonObject { ["items"] = new JsonArray(items), ["nextSyncToken"] = _calSeq.ToString() });
        }
        if (seg.Length == 3 && m == HttpMethod.Post)
        {
            var e = JsonNode.Parse(body)!.AsObject();
            string id = (string?)e["id"] ?? "g" + Interlocked.Increment(ref _seq);
            if (CalEvents.ContainsKey(id)) return Json(HttpStatusCode.Conflict, new JsonObject { ["error"] = "duplicate" });
            e["id"] = id; e["status"] ??= "confirmed"; e["updated"] = Now();
            CalEvents[id] = e; _calSeqOf[id] = ++_calSeq;
            return Json(HttpStatusCode.OK, (JsonObject)e.DeepClone());
        }
        string eid = seg.Length > 3 ? seg[3] : "";
        if (!CalEvents.TryGetValue(eid, out var cur)) return Json(HttpStatusCode.NotFound, new JsonObject());
        if (m == HttpMethod.Put)
        {
            var e = JsonNode.Parse(body)!.AsObject();
            e["id"] = eid; e["status"] ??= "confirmed"; e["updated"] = Now();
            CalEvents[eid] = e; _calSeqOf[eid] = ++_calSeq;
            return Json(HttpStatusCode.OK, (JsonObject)e.DeepClone());
        }
        if (m == HttpMethod.Delete)
        {
            if ((string?)cur["status"] == "cancelled") return Json(HttpStatusCode.Gone, new JsonObject());
            cur["status"] = "cancelled"; cur["updated"] = Now(); _calSeqOf[eid] = ++_calSeq;
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
        return Json(HttpStatusCode.OK, (JsonObject)cur.DeepClone());
    }

    private HttpResponseMessage List(Dictionary<string, string> q)
    {
        var all = Files.Values.Where(f => !f.Trashed).OrderBy(f => f.Id).ToList();
        // «'id' in parents»: ما داخل مجلد (ملفات مشاركة)؛ والمجلد الذي لا يُسمح بقراءة ما فيه (HiddenChildren) يرجع فارغًا كما يفعل Google بصلاحية drive.file
        var inParent = System.Text.RegularExpressions.Regex.Match(q.GetValueOrDefault("q") ?? "", @"'([^']+)' in parents");
        if (inParent.Success)
        {
            string pid = inParent.Groups[1].Value;
            all = HiddenChildren.Contains(pid) ? new() : all.Where(f => f.Parents.Contains(pid)).ToList();
        }
        int start = int.TryParse(q.GetValueOrDefault("pageToken"), out int s) ? s : 0;
        int size = Math.Min(PageSize, int.TryParse(q.GetValueOrDefault("pageSize"), out int ps) ? ps : 100);
        var page = all.Skip(start).Take(size).ToList();
        var o = new JsonObject { ["files"] = new JsonArray(page.Select(f => (JsonNode)Meta(f)).ToArray()) };
        if (start + size < all.Count) o["nextPageToken"] = (start + size).ToString();
        return Json(HttpStatusCode.OK, o);
    }

    private HttpResponseMessage Multipart(FakeFile? existing, HttpRequestMessage req, byte[] body)
    {
        string boundary = req.Content!.Headers.ContentType!.Parameters.First(p => p.Name == "boundary").Value!.Trim('"');
        byte[] sep = Encoding.ASCII.GetBytes("--" + boundary);
        var parts = new List<byte[]>();
        int i = IndexOf(body, sep, 0);
        while (i >= 0)
        {
            int start = i + sep.Length;
            if (start + 1 < body.Length && body[start] == '-' && body[start + 1] == '-') break;
            int next = IndexOf(body, sep, start);
            if (next < 0) break;
            int headEnd = IndexOf(body, "\r\n\r\n"u8.ToArray(), start) + 4;
            int end = next - 2;   // \r\n قبل الفاصل
            parts.Add(body[headEnd..end]);
            i = next;
        }
        var meta = JsonNode.Parse(parts[0])!.AsObject();
        UploadedBytes += parts[1].Length;
        return Json(HttpStatusCode.OK, Meta(Store(existing, meta, parts[1])));
    }

    private FakeFile Store(FakeFile? existing, JsonObject meta, byte[] data)
    {
        var f = existing ?? new FakeFile { Id = NewId() };
        if (meta["name"] is { } n) f.Name = (string)n!;
        if (existing == null && meta["parents"] is JsonArray pa) f.Parents.AddRange(pa.Select(p => (string)p!));
        f.Data = data; f.Modified = DateTime.UtcNow;
        Files[f.Id] = f;
        return f;
    }

    private HttpResponseMessage UploadChunk(string sid, HttpRequestMessage req, byte[] body)
    {
        if (!_sessions.TryGetValue(sid, out var s)) return Json(HttpStatusCode.NotFound, new JsonObject());
        var range = req.Content?.Headers.ContentRange;
        long total = range?.Length ?? -1;
        if (body.Length == 0 || range?.From == null)
        {
            // سؤال عن الحالة: bytes */total
            if (s.Total > 0 && s.Buf.Length == s.Total) return Json(HttpStatusCode.OK, Meta(Store(s.Existing, s.Meta, s.Buf.ToArray())));
            return Incomplete(s.Buf.Length);
        }
        if (range.From != s.Buf.Length) return Incomplete(s.Buf.Length);
        if (FailUploadAfter >= 0 && s.Buf.Length + body.Length > FailUploadAfter)
        {
            // يصل جزء من البيانات ثم ينقطع الاتصال
            long take = Math.Max(0, FailUploadAfter - s.Buf.Length) / 262144 * 262144;
            s.Buf.Write(body, 0, (int)take); UploadedBytes += take;
            FailUploadAfter = -1;
            if (OfflineOnUploadFailure) { Offline = true; OfflineOnUploadFailure = false; }
            throw new HttpRequestException("انقطاع مُفتعل");
        }
        s.Buf.Write(body); UploadedBytes += body.Length;
        _sessions[sid] = (s.Existing, s.Meta, s.Buf, total);
        if (total > 0 && s.Buf.Length >= total) { _sessions.Remove(sid); return Json(HttpStatusCode.OK, Meta(Store(s.Existing, s.Meta, s.Buf.ToArray()))); }
        return Incomplete(s.Buf.Length);
    }

    private static HttpResponseMessage Incomplete(long have)
    {
        var res = new HttpResponseMessage((HttpStatusCode)308);
        if (have > 0) res.Headers.TryAddWithoutValidation("Range", $"bytes=0-{have - 1}");
        return res;
    }

    private HttpResponseMessage Media(FakeFile f, HttpRequestMessage req)
    {
        long from = req.Headers.Range?.Ranges.FirstOrDefault()?.From ?? 0;
        DownloadFrom.Add(from);
        if (from > f.Data.Length) return new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable);
        byte[] slice = f.Data[(int)from..];
        if (FailDownloadAfter >= 0 && slice.Length > FailDownloadAfter)
        {
            FailDownloadAfter = -1;
            // يُرسل جزء ثم ينقطع: محتوى أقصر من المعلن
            var broken = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new BrokenContent(slice[..(slice.Length / 2)], slice.Length) };
            return broken;
        }
        var res = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new ByteArrayContent(slice) };
        if (from > 0) res.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, f.Data.Length - 1, f.Data.Length);
        return res;
    }

    private sealed class BrokenContent : HttpContent
    {
        private readonly byte[] _part; private readonly long _claimed;
        public BrokenContent(byte[] part, long claimed) { _part = part; _claimed = claimed; Headers.ContentLength = claimed; }
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            await stream.WriteAsync(_part);
            throw new IOException("انقطاع مُفتعل أثناء التنزيل");
        }
        protected override bool TryComputeLength(out long length) { length = _claimed; return true; }
        protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult<Stream>(new BrokenStream(_part));
    }

    /// <summary>يعطي ما وصل ثم ينقطع (كاتصال سقط في منتصف التنزيل).</summary>
    private sealed class BrokenStream : Stream
    {
        private readonly byte[] _data; private int _pos;
        public BrokenStream(byte[] data) => _data = data;
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_pos >= _data.Length) throw new IOException("انقطاع مُفتعل أثناء التنزيل");
            int n = Math.Min(count, _data.Length - _pos);
            Array.Copy(_data, _pos, buffer, offset, n); _pos += n; return n;
        }
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => _data.Length; public override long Position { get => _pos; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long o, SeekOrigin r) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
    }

    private JsonObject Meta(FakeFile f)
    {
        var o = new JsonObject { ["id"] = f.Id, ["name"] = f.Name, ["mimeType"] = f.Mime, ["modifiedTime"] = f.Modified.ToString("o"), ["trashed"] = f.Trashed,
            ["parents"] = new JsonArray(f.Parents.Select(p => (JsonNode)p).ToArray()) };
        if (!f.IsFolder) { o["md5Checksum"] = Convert.ToHexString(MD5.HashData(f.Data)).ToLowerInvariant(); o["size"] = f.Data.Length.ToString(); }
        return o;
    }

    private static HttpResponseMessage Json(HttpStatusCode code, JsonObject o) =>
        new(code) { Content = new StringContent(o.ToJsonString(), Encoding.UTF8, "application/json") };

    private static int IndexOf(byte[] hay, byte[] needle, int start)
    {
        for (int i = start; i <= hay.Length - needle.Length; i++)
        {
            int j = 0;
            while (j < needle.Length && hay[i + j] == needle[j]) j++;
            if (j == needle.Length) return i;
        }
        return -1;
    }
}
