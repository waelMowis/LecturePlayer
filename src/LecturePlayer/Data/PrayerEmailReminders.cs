using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace LecturePlayer.Data;

/// <summary>
/// تنبيه الصلاة على البريد: الصلوات الخمس لأيام قادمة في تقويم مستقل «مواقيت الصلاة — مسار» في تقويم Google،
/// ولكل صلاة تنبيه بريد (method = email) قبلها بدقائق. Google هو من يرسل البريد إلى صاحب الحساب،
/// فيصل والبرنامج مغلق أو الجهاز مطفأ، بلا خادم ولا صلاحية Gmail: الصلاحية نفسها calendar.app.created.
///
/// • معرّف الموعد ثابت من اليوم والصلاة (masarp + yyyyMMdd + رقم الصلاة): الرفع ثانية يعدّل ولا يكرر.
/// • يُرفع 7 أيام قادمة، ويُجدَّد حين يبقى منها أقل من 4 أو يتغير شيء (المدينة، الطريقة، التعديل، الدقائق).
/// • الإيقاف يحذف التقويم كله من Google.
/// </summary>
public sealed class PrayerEmailReminders
{
    public const string CalendarName = "مواقيت الصلاة — مسار";
    public const int Days = 7;
    internal static string Api => GoogleCalendarSync.Api;

    private readonly HttpClient _http;
    private readonly Func<bool, CancellationToken, Task<string>> _token;

    public PrayerEmailReminders(HttpClient http, Func<bool, CancellationToken, Task<string>> token) { _http = http; _token = token; }

    private static readonly Prayer[] Five = { Prayer.Fajr, Prayer.Dhuhr, Prayer.Asr, Prayer.Maghrib, Prayer.Isha };

    public static string EventId(DateOnly d, Prayer p) => "masarp" + d.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + (int)p;

    /// <summary>ما يحدد محتوى المواعيد: إن تغيّر يُرفع كل شيء من جديد.</summary>
    public static string KeyOf(IbadaSettings s, DateOnly through) =>
        string.Join("|", s.Place?.Name, s.Place?.Latitude.ToString("0.####", CultureInfo.InvariantCulture), s.Place?.Longitude.ToString("0.####", CultureInfo.InvariantCulture),
            s.Method, s.HanafiAsr, string.Join(",", s.Offsets ?? Array.Empty<int>()), s.EmailBefore, through.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    /// <summary>هل يلزم رفع الآن؟ (أول مرة، أو تغيّر شيء، أو بقي أقل من 4 أيام مرفوعة).</summary>
    public static bool Due(IbadaSettings s, DateOnly today)
    {
        if (!s.EmailReminder || s.Place == null) return false;
        if (s.EmailCalendarId == null || s.EmailPushedKey == null) return true;
        int bar = s.EmailPushedKey.LastIndexOf('|');
        if (bar < 0 || !DateOnly.TryParseExact(s.EmailPushedKey[(bar + 1)..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var through)) return true;
        if (KeyOf(s, through) != s.EmailPushedKey) return true;
        return through < today.AddDays(3);
    }

    /// <summary>يرفع مواعيد الأيام القادمة (من اليوم) بتنبيه البريد. يرجع عدد المواعيد المرفوعة.</summary>
    public async Task<int> PushAsync(IbadaSettings s, DateOnly today, CancellationToken ct)
    {
        if (s.Place is not { } place) return 0;
        string zone = place.TimeZone;
        await EnsureCalendarAsync(s, zone, ct);
        string cal = Uri.EscapeDataString(s.EmailCalendarId!);
        int n = 0;
        var nowLocal = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, place.Zone());
        for (int i = 0; i < Days; i++)
        {
            var d = today.AddDays(i);
            if (s.For(d) is not { } day) continue;
            foreach (var p in Five)
            {
                var at = day[p];
                if (at.AddMinutes(15) < nowLocal) continue;   // ما فات لا يُرفع
                string id = EventId(d, p), name = PrayerTimes.Names[(int)p];
                var body = new JsonObject
                {
                    ["id"] = id,
                    ["summary"] = $"🕌 صلاة {name} — {at.ToString("h:mm", CultureInfo.InvariantCulture)} {(at.Hour < 12 ? "ص" : "م")}",
                    ["description"] = $"حان وقت صلاة {name} في {place.Name}.\nتنبيه من «مسار». تُوقفه من «عبادتي ← إعدادات المواقيت ← تنبيه على البريد».",
                    ["start"] = new JsonObject { ["dateTime"] = at.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture), ["timeZone"] = zone },
                    ["end"] = new JsonObject { ["dateTime"] = at.AddMinutes(15).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture), ["timeZone"] = zone },
                    ["transparency"] = "transparent",
                    ["reminders"] = new JsonObject
                    {
                        ["useDefault"] = false,
                        ["overrides"] = new JsonArray(new JsonObject { ["method"] = "email", ["minutes"] = Math.Clamp(s.EmailBefore, 0, 120) }),
                    },
                };
                using var put = await SendAsync(() => Json(HttpMethod.Put, $"{Api}/calendars/{cal}/events/{id}", body), ct);
                if (put.StatusCode == HttpStatusCode.NotFound)
                {
                    using var ins = await SendAsync(() => Json(HttpMethod.Post, $"{Api}/calendars/{cal}/events", body), ct);
                    if (ins.StatusCode != HttpStatusCode.Conflict) await Check(ins, ct);
                }
                else await Check(put, ct);
                n++;
            }
        }
        s.EmailPushedKey = KeyOf(s, today.AddDays(Days - 1));
        return n;
    }

    /// <summary>الإيقاف: يحذف تقويم «مواقيت الصلاة — مسار» من Google (فلا يصل بريد بعده).</summary>
    public async Task RemoveAsync(IbadaSettings s, CancellationToken ct)
    {
        if (s.EmailCalendarId is { } id)
        {
            using var res = await SendAsync(() => new HttpRequestMessage(HttpMethod.Delete, $"{Api}/calendars/{Uri.EscapeDataString(id)}"), ct);
            if (res.StatusCode is not (HttpStatusCode.NotFound or HttpStatusCode.Gone)) await Check(res, ct);
        }
        s.EmailCalendarId = null;
        s.EmailPushedKey = null;
    }

    private async Task EnsureCalendarAsync(IbadaSettings s, string zone, CancellationToken ct)
    {
        if (s.EmailCalendarId != null)
        {
            using var check = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, $"{Api}/calendars/{Uri.EscapeDataString(s.EmailCalendarId)}"), ct);
            if (check.IsSuccessStatusCode) return;
            if (check.StatusCode is not (HttpStatusCode.NotFound or HttpStatusCode.Gone)) await Check(check, ct);
            s.EmailCalendarId = null; s.EmailPushedKey = null;
        }
        var body = new JsonObject
        {
            ["summary"] = CalendarName,
            ["description"] = "مواقيت الصلاة من برنامج «مسار»، بتنبيه على البريد لكل صلاة. تُوقفها من «عبادتي ← إعدادات المواقيت».",
            ["timeZone"] = zone,
        };
        using var res = await SendAsync(() => Json(HttpMethod.Post, $"{Api}/calendars", body), ct);
        var text = await Check(res, ct);
        s.EmailCalendarId = (string?)(JsonNode.Parse(text) as JsonObject)?["id"]
            ?? throw new GoogleCalendarSync.CalendarException(HttpStatusCode.InternalServerError, "لم يُرجع Google معرّف التقويم");
        s.EmailPushedKey = null;
    }

    private static HttpRequestMessage Json(HttpMethod m, string url, JsonObject body) =>
        new(m, url) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };

    private async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> make, CancellationToken ct)
    {
        bool refreshed = false;
        for (int attempt = 1; ; attempt++)
        {
            var req = make();
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await _token(false, ct));
            var res = await _http.SendAsync(req, ct);
            if (res.StatusCode == HttpStatusCode.Unauthorized && !refreshed) { res.Dispose(); refreshed = true; await _token(true, ct); continue; }
            if ((res.StatusCode == HttpStatusCode.TooManyRequests || (int)res.StatusCode >= 500) && attempt < 4)
            {
                res.Dispose();
                await Task.Delay(TimeSpan.FromMilliseconds(GoogleDrive.DelayForTest ?? (500 * Math.Pow(2, attempt))), ct);
                continue;
            }
            return res;
        }
    }

    private static async Task<string> Check(HttpResponseMessage res, CancellationToken ct)
    {
        string text = await res.Content.ReadAsStringAsync(ct);
        if (res.IsSuccessStatusCode) return text;
        Log.Info($"prayer email {(int)res.StatusCode}: {(text.Length > 300 ? text[..300] : text)}");
        throw new GoogleCalendarSync.CalendarException(res.StatusCode,
            res.StatusCode == HttpStatusCode.Forbidden && (text.Contains("insufficientPermissions") || text.Contains("ACCESS_TOKEN_SCOPE_INSUFFICIENT"))
                ? "لم تُمنح صلاحية التقويم. فعّل «تنبيه على البريد» من جديد ووافق عليها."
                : "خطأ من تقويم Google (" + (int)res.StatusCode + ").");
    }
}
