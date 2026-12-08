using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace LecturePlayer.Data;

/// <summary>
/// حالة مزامنة «خطتي» مع تقويم Google، محفوظة في المكتبة (فتصل إلى كل الأجهزة): معرّف تقويم «خطتي» في Google،
/// ورمز المزامنة التالية، وآخر حذف رُفع.
/// </summary>
public sealed class GoogleCalendarState
{
    public string? CalendarId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? SyncToken { get; set; }
    public DateTime DeletesPushedUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }
}

/// <summary>
/// المزامنة التلقائية بين تقويم «خطتي» وتقويم مستقل اسمه «خطتي» في تقويم Google، في الاتجاهين.
///
/// • الصلاحية: calendar.app.created وحدها: «مسار» يرى التقويم الذي أنشأه فقط، لا باقي تقاويمك.
/// • معرّف الموعد في Google ثابت يُشتق من معرّفه في «مسار» ("masar" + المعرّف): جهازان يرفعان الموعد نفسه لا يكررانه.
///   والموعد الذي أُنشئ في Google يأخذ في «مسار» معرّف Google نفسه.
/// • التعديل الأحدث يفوز: موعد عُدّل في «مسار» بعد آخر مزامنة له (UpdatedUtc &gt; GoogleSyncedUtc) يُرفع؛
///   وموعد عُدّل في Google بعد ذلك ينزل.
/// • الحذف في جهة يحذف في الأخرى. «تم» والحضور يبقيان في «مسار» وحده.
/// </summary>
public sealed class GoogleCalendarSync
{
    public const string Scope = "https://www.googleapis.com/auth/calendar.app.created";
    public const string CalendarName = "خطتي — مسار";
    internal static string Api = "https://www.googleapis.com/calendar/v3";

    private readonly HttpClient _http;
    private readonly Func<bool, CancellationToken, Task<string>> _token;
    private readonly TimeZoneInfo _zone;

    public GoogleCalendarSync(HttpClient http, Func<bool, CancellationToken, Task<string>> token, TimeZoneInfo? zone = null)
    { _http = http; _token = token; _zone = zone ?? TimeZoneInfo.Local; }

    public sealed class Report
    {
        public int Pushed, Pulled, DeletedRemote, DeletedLocal;
        public List<string> Errors { get; } = new();
        /// <summary>مفاتيح ما حُذف هنا لأنه حُذف في Google (تُسجَّل للمزامنة مع الأجهزة الأخرى).</summary>
        public List<string> RemovedKeys { get; } = new();
        public int Changes => Pushed + Pulled + DeletedRemote + DeletedLocal;
        public override string ToString() => $"pushed {Pushed}, pulled {Pulled}, deleted remote {DeletedRemote}, deleted local {DeletedLocal}, errors {Errors.Count}";
    }

    public sealed class CalendarException : Exception
    {
        public HttpStatusCode Status { get; }
        public CalendarException(HttpStatusCode s, string m) : base(m) => Status = s;
    }

    // ------------------------------------------------------------------ المعرّفات

    /// <summary>معرّف الموعد في Google: معرّف «مسار» (12 حرفًا ست عشرية) يُسبق بـ masar، وما جاء من Google يبقى كما هو.</summary>
    public static string GoogleIdOf(string masarId) =>
        masarId.Length == 12 && masarId.All(Uri.IsHexDigit) ? "masar" + masarId.ToLowerInvariant() : masarId;

    /// <summary>معرّف «مسار» من معرّف Google.</summary>
    public static string MasarIdOf(string googleId) =>
        googleId.Length == 17 && googleId.StartsWith("masar", StringComparison.Ordinal) && googleId[5..].All(Uri.IsHexDigit) ? googleId[5..] : googleId;

    /// <summary>معرّف يقبله Google لموعد (حروف base32hex: 0-9 وa-v، من 5 إلى 1024).</summary>
    public static bool ValidGoogleId(string id) => id.Length is >= 5 and <= 1024 && id.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'v');

    // ------------------------------------------------------------------ التحويل

    private static readonly string[] Days = { "SU", "MO", "TU", "WE", "TH", "FR", "SA" };

    private string ZoneId()
    {
        if (TimeZoneInfo.TryConvertWindowsIdToIanaId(_zone.Id, out var iana)) return iana;
        return _zone.Id.Contains('/') ? _zone.Id : "UTC";
    }

    /// <summary>الموعد كما يُرسل إلى Google (events.insert / events.update).</summary>
    public JsonObject ToGoogle(CalendarEvent e)
    {
        var o = new JsonObject { ["summary"] = e.Title, ["status"] = "confirmed" };
        if (e.Notes is { Length: > 0 } n) o["description"] = n;
        if (e.Link is { Length: > 0 } link) o["location"] = link;
        string tz = ZoneId();
        if (e.AllDay)
        {
            var endDay = e.End is { } x && x.Date > e.Start.Date ? x.Date : e.Start.Date.AddDays(1);
            o["start"] = new JsonObject { ["date"] = e.Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
            o["end"] = new JsonObject { ["date"] = endDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
        }
        else
        {
            o["start"] = new JsonObject { ["dateTime"] = e.Start.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture), ["timeZone"] = tz };
            o["end"] = new JsonObject { ["dateTime"] = (e.Start + CalendarPlan.Length(e)).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture), ["timeZone"] = tz };
        }
        if (e.Repeats)
        {
            var rec = new JsonArray();
            string by = string.Join(",", e.Repeat!.Distinct().OrderBy(d => ((int)d + 1) % 7).Select(d => Days[(int)d]));
            string every = e.RepeatWeeks is > 1 and var wk ? $";INTERVAL={wk};WKST={Days[(int)(e.WeekStartDay ?? DayOfWeek.Monday)]}" : "";
            string until = "";
            if (e.RepeatUntil is { } u)
            {
                // UNTIL بتوقيت عالمي لموعد له وقت، وتاريخ فقط لموعد طوال اليوم (RFC 5545)
                if (e.AllDay) until = ";UNTIL=" + u.Date.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                else
                {
                    var endLocal = DateTime.SpecifyKind(u.Date.AddDays(1).AddSeconds(-1), DateTimeKind.Unspecified);
                    until = ";UNTIL=" + TimeZoneInfo.ConvertTimeToUtc(endLocal, _zone).ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
                }
            }
            rec.Add($"RRULE:FREQ=WEEKLY{every};BYDAY={by}{until}");
            foreach (string day in e.Skip ?? new())
                if (DateTime.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var sd))
                    rec.Add(e.AllDay ? "EXDATE;VALUE=DATE:" + sd.ToString("yyyyMMdd", CultureInfo.InvariantCulture)
                                     : $"EXDATE;TZID={tz}:" + (sd + e.Start.TimeOfDay).ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture));
            o["recurrence"] = rec;
        }
        o["reminders"] = e.Remind is >= 0 and var r
            ? new JsonObject { ["useDefault"] = false, ["overrides"] = new JsonArray(new JsonObject { ["method"] = "popup", ["minutes"] = r }) }
            : new JsonObject { ["useDefault"] = false };
        var priv = new JsonObject { ["masarKind"] = e.Kind };
        if (e.GroupId != null) priv["masarGroup"] = e.GroupId;
        if (e.CourseId != null) priv["masarCourse"] = e.CourseId;
        o["extendedProperties"] = new JsonObject { ["private"] = priv };
        return o;
    }

    /// <summary>
    /// موعد من Google بصيغة «مسار» (بلا معرّف ولا «تم»). يمر الوقت والتكرار بقارئ ملفات ics نفسه
    /// (التكرار في Google أسطر RRULE وEXDATE كما في الملفات). null = موعد لا يُفهم.
    /// </summary>
    public CalendarEvent? FromGoogle(JsonObject g)
    {
        var sb = new StringBuilder("BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\n");
        string? Line(JsonNode? when)
        {
            if (when?["date"] is { } d) return ";VALUE=DATE:" + ((string)d!).Replace("-", "");
            if (when?["dateTime"] is { } dt && DateTimeOffset.TryParse((string)dt!, CultureInfo.InvariantCulture, DateTimeStyles.None, out var off))
                return ":" + off.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
            return null;
        }
        if (Line(g["start"]) is not { } start) return null;
        sb.Append("DTSTART").Append(start).Append("\r\n");
        if (Line(g["end"]) is { } end) sb.Append("DTEND").Append(end).Append("\r\n");
        foreach (var r in g["recurrence"]?.AsArray() ?? new JsonArray()) if ((string?)r is { } line) sb.Append(line).Append("\r\n");
        sb.Append("END:VEVENT\r\nEND:VCALENDAR\r\n");
        var parsed = CalendarPlan.FromIcs(sb.ToString(), _zone, out _);
        if (parsed.Count == 0) return null;
        var e = parsed[0];
        e.Title = ((string?)g["summary"])?.Trim() is { Length: > 0 } t ? t : "موعد";
        e.Notes = ((string?)g["description"])?.Trim() is { Length: > 0 } n ? n : null;
        string? loc = ((string?)g["location"])?.Trim();
        e.Link = loc != null && (loc.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || loc.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) ? loc : null;
        if (loc is { Length: > 0 } && e.Link == null) e.Notes = (e.Notes == null ? "" : e.Notes + "\n") + "📍 " + loc;
        e.Remind = g["reminders"]?["overrides"]?.AsArray().Select(x => (int?)x?["minutes"]).Where(x => x is >= 0).Min();
        var priv = g["extendedProperties"]?["private"];
        string? kind = (string?)priv?["masarKind"];
        e.Kind = kind != null && CalendarPlan.Kinds.Contains(kind) ? kind : e.Kind;
        e.GroupId = (string?)priv?["masarGroup"];
        e.CourseId = (string?)priv?["masarCourse"];
        e.IcsUid = null;
        return e;
    }

    /// <summary>هل يختلف الموعدان فيما يُزامَن مع Google (لا في «تم» والحضور)؟</summary>
    public static bool SameContent(CalendarEvent a, CalendarEvent b) => Sig(a) == Sig(b);

    private static string Sig(CalendarEvent x) => string.Join("\u0001", x.Title, x.Start.ToString("s", CultureInfo.InvariantCulture), x.AllDay ? "" : (x.Start + CalendarPlan.Length(x)).ToString("s", CultureInfo.InvariantCulture),
        x.AllDay, string.Join(",", (x.Repeat ?? new()).OrderBy(d => d)), x.RepeatUntil?.ToString("yyyyMMdd", CultureInfo.InvariantCulture), x.RepeatWeeks ?? 1,
        x.Link, x.Notes, x.Remind, string.Join(",", (x.Skip ?? new()).OrderBy(s => s, StringComparer.Ordinal)), x.Kind, x.GroupId);

    /// <summary>ينقل ما يُزامَن من موعد Google إلى موعد «مسار» (يبقى معرّفه و«تم» والحضور).</summary>
    public static void CopyContent(CalendarEvent from, CalendarEvent to)
    {
        to.Title = from.Title; to.Start = from.Start; to.End = from.End; to.AllDay = from.AllDay;
        to.Repeat = from.Repeat; to.RepeatUntil = from.RepeatUntil; to.RepeatWeeks = from.RepeatWeeks; to.WeekStartDay = from.WeekStartDay;
        to.Skip = from.Skip; to.Link = from.Link; to.Notes = from.Notes; to.Remind = from.Remind; to.Kind = from.Kind;
        to.GroupId = from.GroupId ?? to.GroupId; to.CourseId = from.CourseId ?? to.CourseId;
    }

    // ------------------------------------------------------------------ المزامنة

    /// <summary>
    /// مزامنة واحدة في الاتجاهين. lib تتغير مباشرة (تُستدعى على خيط الواجهة: الطلبات تُنتظر بلا حجزه).
    /// </summary>
    public async Task<Report> SyncAsync(CourseLibrary lib, CancellationToken ct)
    {
        var report = new Report();
        lib.Calendar ??= new();
        var state = lib.GoogleCalendar ??= new GoogleCalendarState();
        await EnsureCalendarAsync(state, ct);
        string cal = Uri.EscapeDataString(state.CalendarId!);

        // 1) ما تغيّر في Google
        var remote = new List<JsonObject>();
        string? pageToken = null, nextSync = null;
        bool full = state.SyncToken == null;
        while (true)
        {
            var q = new List<string> { "maxResults=250", "showDeleted=true" };
            if (state.SyncToken != null) q.Add("syncToken=" + Uri.EscapeDataString(state.SyncToken));
            if (pageToken != null) q.Add("pageToken=" + Uri.EscapeDataString(pageToken));
            using var res = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, $"{Api}/calendars/{cal}/events?{string.Join("&", q)}"), ct);
            if (res.StatusCode == HttpStatusCode.Gone && state.SyncToken != null)
            {
                // رمز المزامنة انتهى: قائمة كاملة من جديد
                state.SyncToken = null; remote.Clear(); pageToken = null; full = true;
                continue;
            }
            var page = await JsonAsync(res, ct);
            foreach (var item in page["items"]?.AsArray() ?? new JsonArray()) if (item is JsonObject o) remote.Add(o);
            pageToken = (string?)page["nextPageToken"];
            nextSync = (string?)page["nextSyncToken"] ?? nextSync;
            if (pageToken == null) break;
        }

        var byId = new Dictionary<string, CalendarEvent>(StringComparer.Ordinal);
        foreach (var e in lib.Calendar) byId.TryAdd(e.Id, e);
        var deleted = lib.Deleted ?? new();
        var pulledIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var g in remote)
        {
            string gid = (string?)g["id"] ?? "";
            if (gid.Length == 0) continue;
            string id = MasarIdOf(gid);
            DateTime gUpdated = DateTime.TryParse((string?)g["updated"], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var gu) ? gu : DateTime.UtcNow;
            byId.TryGetValue(id, out var local);
            bool cancelled = (string?)g["status"] == "cancelled";
            string? master = (string?)g["recurringEventId"];

            if (master != null)
            {
                // يوم واحد من سلسلة عُدّل أو أُلغي في Google: يُحذف من السلسلة في يومه، والمعدَّل يصير موعدًا مستقلًا
                if (byId.TryGetValue(MasarIdOf(master), out var m) && ParseOriginal(g["originalStartTime"]) is { } orig)
                {
                    string day = CalendarPlan.DayKey(orig);
                    if (m.Skip?.Contains(day) != true) { (m.Skip ??= new()).Add(day); m.Touch(); m.GoogleSyncedUtc = m.UpdatedUtc; report.Pulled++; }
                }
                if (cancelled) { if (local != null) RemoveLocal(lib, local, report); continue; }
            }
            else if (cancelled)
            {
                // حُذف في Google: يُحذف هنا ما لم يُعدَّل هنا بعد آخر مزامنة له
                if (local != null && local.UpdatedUtc <= (local.GoogleSyncedUtc ?? DateTime.MinValue)) RemoveLocal(lib, local, report);
                continue;
            }

            if (deleted.ContainsKey(LibrarySync.EventKey(new CalendarEvent { Id = id }))) continue;   // حُذف هنا: يُحذف من Google في الخطوة 3
            var incoming = FromGoogle(g);
            if (incoming == null) continue;
            pulledIds.Add(id);
            if (local == null)
            {
                incoming.Id = id;
                incoming.UpdatedUtc = DateTime.UtcNow; incoming.GoogleSyncedUtc = incoming.UpdatedUtc;
                lib.Calendar.Add(incoming); byId[id] = incoming;
                report.Pulled++;
                continue;
            }
            bool localChanged = local.UpdatedUtc > (local.GoogleSyncedUtc ?? DateTime.MinValue);
            if (SameContent(local, incoming)) { if (!localChanged) local.GoogleSyncedUtc ??= local.UpdatedUtc; continue; }
            // تعارض: عُدّل في الجهتين — الأحدث يفوز
            if (localChanged && local.UpdatedUtc > gUpdated) continue;
            CopyContent(incoming, local);
            local.Touch(); local.GoogleSyncedUtc = local.UpdatedUtc;
            report.Pulled++;
        }

        // 2) ما تغيّر هنا: يُرفع (المعرّف ثابت: update، وإن لم يوجد في Google بعدُ فـ insert)
        foreach (var e in lib.Calendar.ToList())
        {
            if (e.UpdatedUtc <= (e.GoogleSyncedUtc ?? DateTime.MinValue) && !(full && !pulledIds.Contains(e.Id))) continue;
            string gid = GoogleIdOf(e.Id);
            if (!ValidGoogleId(gid)) continue;
            try
            {
                var body = ToGoogle(e);
                using var up = await SendAsync(() => Json(HttpMethod.Put, $"{Api}/calendars/{cal}/events/{Uri.EscapeDataString(gid)}", body), ct);
                if (up.StatusCode == HttpStatusCode.NotFound)
                {
                    body["id"] = gid;
                    using var ins = await SendAsync(() => Json(HttpMethod.Post, $"{Api}/calendars/{cal}/events", body), ct);
                    if (ins.StatusCode == HttpStatusCode.Conflict)
                    {
                        // موجود ومحذوف في Google (المعرّف لا يُعاد استعماله): يُعاد بإلغاء حذفه
                        body.Remove("id"); body["status"] = "confirmed";
                        using var again = await SendAsync(() => Json(HttpMethod.Put, $"{Api}/calendars/{cal}/events/{Uri.EscapeDataString(gid)}", body), ct);
                        await JsonAsync(again, ct);
                    }
                    else await JsonAsync(ins, ct);
                }
                else await JsonAsync(up, ct);
                e.GoogleSyncedUtc = e.UpdatedUtc;
                report.Pushed++;
            }
            catch (CalendarException ex) { report.Errors.Add(e.Title + ": " + ex.Message); }
        }

        // 3) ما حُذف هنا بعد آخر رفع للحذف: يُحذف من Google
        var now = DateTime.UtcNow;
        foreach (var (key, at) in deleted)
        {
            if (!key.StartsWith("ce:", StringComparison.Ordinal) || at <= state.DeletesPushedUtc) continue;
            string gid = GoogleIdOf(key[3..]);
            if (!ValidGoogleId(gid) && !gid.Contains('_')) continue;
            try
            {
                using var del = await SendAsync(() => new HttpRequestMessage(HttpMethod.Delete, $"{Api}/calendars/{cal}/events/{Uri.EscapeDataString(gid)}"), ct);
                if (del.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) continue;
                await JsonAsync(del, ct);
                report.DeletedRemote++;
            }
            catch (CalendarException ex) { report.Errors.Add(key + ": " + ex.Message); }
        }
        if (report.Errors.Count == 0) state.DeletesPushedUtc = now;
        state.SyncToken = nextSync ?? state.SyncToken;
        state.UpdatedUtc = DateTime.UtcNow;
        return report;
    }

    private static DateTime? ParseOriginal(JsonNode? when)
    {
        if ((string?)when?["date"] is { } d && DateTime.TryParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) return day;
        if ((string?)when?["dateTime"] is { } dt && DateTimeOffset.TryParse(dt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var off)) return off.LocalDateTime;
        return null;
    }

    private static void RemoveLocal(CourseLibrary lib, CalendarEvent e, Report report)
    {
        if (lib.Calendar.Remove(e)) { report.DeletedLocal++; report.RemovedKeys.Add(LibrarySync.EventKey(e)); }
    }

    /// <summary>تقويم «خطتي» في Google: يُنشأ مرة (ويُعاد إنشاؤه إن حذفه المستخدم من Google).</summary>
    private async Task EnsureCalendarAsync(GoogleCalendarState state, CancellationToken ct)
    {
        if (state.CalendarId != null)
        {
            using var check = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, $"{Api}/calendars/{Uri.EscapeDataString(state.CalendarId)}"), ct);
            if (check.IsSuccessStatusCode) return;
            if (check.StatusCode is not (HttpStatusCode.NotFound or HttpStatusCode.Gone)) await JsonAsync(check, ct);
            state.CalendarId = null; state.SyncToken = null;
        }
        var body = new JsonObject { ["summary"] = CalendarName, ["description"] = "مواعيد «خطتي» من برنامج «مسار». ما تضيفه أو تعدّله هنا يظهر في «مسار» أيضًا.", ["timeZone"] = ZoneId() };
        using var res = await SendAsync(() => Json(HttpMethod.Post, $"{Api}/calendars", body), ct);
        var o = await JsonAsync(res, ct);
        state.CalendarId = (string?)o["id"] ?? throw new CalendarException(HttpStatusCode.InternalServerError, "لم يُرجع Google معرّف التقويم");
        state.SyncToken = null;
    }

    private static HttpRequestMessage Json(HttpMethod m, string url, JsonObject body) =>
        new(m, url) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };

    /// <summary>طلب برمز الوصول: 401 = رمز منتهٍ (يُجدَّد مرة)، و429/5xx = إعادة بعد انتظار متزايد.</summary>
    private async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> make, CancellationToken ct)
    {
        bool refreshed = false;
        for (int attempt = 1; ; attempt++)
        {
            var req = make();
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await _token(false, ct));
            var res = await _http.SendAsync(req, ct);
            if (res.StatusCode == HttpStatusCode.Unauthorized && !refreshed) { res.Dispose(); refreshed = true; await _token(true, ct); continue; }
            bool retry = res.StatusCode == HttpStatusCode.TooManyRequests || (int)res.StatusCode >= 500
                         || res.StatusCode == HttpStatusCode.Forbidden && (await res.Content.ReadAsStringAsync(ct)).Contains("rateLimitExceeded", StringComparison.OrdinalIgnoreCase);
            if (retry && attempt < 5)
            {
                res.Dispose();
                await Task.Delay(TimeSpan.FromMilliseconds(GoogleDrive.DelayForTest ?? (500 * Math.Pow(2, attempt) + Random.Shared.Next(250))), ct);
                continue;
            }
            return res;
        }
    }

    private static async Task<JsonObject> JsonAsync(HttpResponseMessage res, CancellationToken ct)
    {
        string text = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
        {
            Log.Info($"calendar {(int)res.StatusCode}: {(text.Length > 300 ? text[..300] : text)}");
            string msg = res.StatusCode switch
            {
                HttpStatusCode.Unauthorized => "انتهى تسجيل الدخول. سجّل الدخول مرة أخرى.",
                HttpStatusCode.Forbidden when text.Contains("insufficientPermissions") || text.Contains("ACCESS_TOKEN_SCOPE_INSUFFICIENT") => "لم تُمنح صلاحية التقويم. فعّل المزامنة مع تقويم Google من جديد.",
                HttpStatusCode.Forbidden when text.Contains("accessNotConfigured") || text.Contains("SERVICE_DISABLED") => "واجهة تقويم Google غير مفعّلة لتطبيق «مسار» في Google Cloud.",
                HttpStatusCode.Forbidden => "رفض تقويم Google الطلب.",
                _ => "خطأ من تقويم Google (" + (int)res.StatusCode + ")."
            };
            throw new CalendarException(res.StatusCode, msg);
        }
        if (text.Length == 0) return new JsonObject();
        try { return JsonNode.Parse(text) as JsonObject ?? new JsonObject(); } catch { return new JsonObject(); }
    }
}
