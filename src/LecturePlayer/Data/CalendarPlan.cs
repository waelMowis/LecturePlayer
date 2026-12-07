using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;

namespace LecturePlayer.Data;

/// <summary>
/// موعد في تقويم «خطتي»: مهمة، أو مذاكرة محاضرة، أو كورس، أو حضور حصة (يتكرر أسبوعيًا برابط زوم)، أو اختبار.
/// المستخدم هو الذي يضيفه (لا شيء يُضاف وحده). الأوقات محلية (بلا منطقة زمنية) كما يراها المستخدم.
/// </summary>
public sealed class CalendarEvent
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Title { get; set; } = "";
    /// <summary>task مهمة، lecture محاضرة، course كورس، class حضور، exam اختبار، other أخرى.</summary>
    public string Kind { get; set; } = "task";
    public DateTime Start { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public DateTime? End { get; set; }
    public bool AllDay { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? CourseId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? GroupId { get; set; }
    /// <summary>رابط (زوم أو صفحة المحاضرة).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Link { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Notes { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Color { get; set; }
    /// <summary>يتكرر أسبوعيًا في هذه الأيام (null = لا يتكرر).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<DayOfWeek>? Repeat { get; set; }
    /// <summary>آخر يوم للتكرار (ضمنه).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public DateTime? RepeatUntil { get; set; }
    /// <summary>أيام أُنجز فيها (yyyy-MM-dd): لكل تكرار إنجازه.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? Done { get; set; }
    /// <summary>الحضور لكل يوم: «حضرت» أو «غبت».</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, string>? Attendance { get; set; }
    /// <summary>تذكير قبل الموعد بدقائق (null = بلا تذكير).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Remind { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;

    [JsonIgnore] public bool Repeats => Repeat is { Count: > 0 };
    public void Touch() => UpdatedUtc = DateTime.UtcNow;
    public CalendarEvent Copy()
    {
        var c = (CalendarEvent)MemberwiseClone();
        c.Repeat = Repeat?.ToList(); c.Done = Done?.ToList();
        c.Attendance = Attendance == null ? null : new Dictionary<string, string>(Attendance);
        return c;
    }
}

/// <summary>ظهور واحد لموعد في يوم (الموعد المتكرر له ظهور في كل يوم من أيامه).</summary>
public sealed record CalendarOccurrence(CalendarEvent Event, DateTime Start, DateTime End, string Day)
{
    public bool Done => Event.Done?.Contains(Day) == true;
    public string? Attendance => Event.Attendance?.GetValueOrDefault(Day);
}

/// <summary>تقرير أسبوع: ما خُطط له وما أُنجز، والحضور، والمتأخر.</summary>
public sealed record CalendarWeekReport(DateOnly From, DateOnly To, int Planned, int Done, int Attended, int Absent, int Classes,
    double StudyMinutes, IReadOnlyList<CalendarOccurrence> Overdue, IReadOnlyDictionary<string, (int Planned, int Done)> ByKind);

/// <summary>
/// منطق تقويم «خطتي» بلا واجهة (ليُختبر مباشرة): التكرار، والإنجاز، والتوزيع الذي يطلبه المستخدم، والتذكير، والتقرير،
/// وملفات iCalendar (.ics) للتصدير إلى تقويم Google أو Outlook والاستيراد منهما.
/// </summary>
public static class CalendarPlan
{
    public const string Attended = "حضرت", Absent = "غبت";
    public static readonly string[] Kinds = { "task", "lecture", "course", "class", "exam", "other" };

    public static string KindName(string kind) => kind switch
    {
        "lecture" => "محاضرة", "course" => "دورة", "class" => "حضور", "exam" => "اختبار", "other" => "أخرى", _ => "مهمة"
    };

    /// <summary>ألوان الأنواع (هادئة على الخلفية الداكنة، ومقروءة على الفاتحة).</summary>
    public static string KindColor(string kind) => kind switch
    {
        "lecture" => "#3b82c4", "course" => "#7c5cc4", "class" => "#2f9e6e", "exam" => "#c4564a", "other" => "#6b7280", _ => "#c48a2f"
    };

    public static string DayKey(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static string DayKey(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>مدة الظهور: من البداية إلى النهاية، وبلا نهاية ساعة (أو يوم كامل).</summary>
    public static TimeSpan Length(CalendarEvent e)
    {
        if (e.End is { } end && end > e.Start) return end - e.Start;
        return e.AllDay ? TimeSpan.FromDays(1) : TimeSpan.FromHours(1);
    }

    /// <summary>ظهورات المواعيد في المدى [from, to). المتكرر يظهر في أيامه من يوم بدايته حتى آخر يوم تكراره.</summary>
    public static List<CalendarOccurrence> Occurrences(IEnumerable<CalendarEvent> events, DateTime from, DateTime to)
    {
        var list = new List<CalendarOccurrence>();
        foreach (var e in events)
        {
            var len = Length(e);
            if (!e.Repeats)
            {
                if (e.Start < to && e.Start + len > from) list.Add(new CalendarOccurrence(e, e.Start, e.Start + len, DayKey(e.Start)));
                continue;
            }
            var days = e.Repeat!.ToHashSet();
            var first = e.Start.Date > from.Date ? e.Start.Date : from.Date.AddDays(-Math.Ceiling(len.TotalDays));
            var last = e.RepeatUntil is { } u && u.Date < to.Date ? u.Date : to.Date;
            for (var d = first; d <= last; d = d.AddDays(1))
            {
                if (d < e.Start.Date || !days.Contains(d.DayOfWeek)) continue;
                var s = d + e.Start.TimeOfDay;
                if (s < to && s + len > from) list.Add(new CalendarOccurrence(e, s, s + len, DayKey(d)));
            }
        }
        list.Sort((a, b) => a.Start.CompareTo(b.Start));
        return list;
    }

    public static void SetDone(CalendarEvent e, string day, bool done)
    {
        e.Done ??= new();
        if (done) { if (!e.Done.Contains(day)) e.Done.Add(day); }
        else e.Done.Remove(day);
        if (e.Done.Count == 0) e.Done = null;
        e.Touch();
    }

    public static void SetAttendance(CalendarEvent e, string day, string? value)
    {
        e.Attendance ??= new();
        if (value is Attended or Absent) e.Attendance[day] = value; else e.Attendance.Remove(day);
        if (e.Attendance.Count == 0) e.Attendance = null;
        e.Touch();
    }

    /// <summary>
    /// يوزّع المحاضرات (بترتيبها) على الأيام المختارة بدءًا من يوم معيّن، بعدد في اليوم، كل واحدة موعد مستقل
    /// في الساعة المختارة (أو طوال اليوم). الأيام المستثناة تُتخطّى. لا يغيّر المحاضرات نفسها.
    /// </summary>
    public static List<CalendarEvent> Distribute(IReadOnlyList<(Course Course, LectureGroup Lecture)> lectures, DateOnly start,
        ICollection<DayOfWeek> days, int perDay, TimeSpan? at, int minutes, ICollection<DateOnly>? skip = null)
    {
        var result = new List<CalendarEvent>();
        if (lectures.Count == 0 || days.Count == 0 || perDay < 1) return result;
        minutes = Math.Clamp(minutes, 10, 24 * 60);
        var d = start;
        int i = 0, guard = 0;
        while (i < lectures.Count && guard++ < 3660)
        {
            if (days.Contains(d.DayOfWeek) && skip?.Contains(d) != true)
            {
                for (int k = 0; k < perDay && i < lectures.Count; k++, i++)
                {
                    var (c, g) = lectures[i];
                    var s = d.ToDateTime(TimeOnly.MinValue) + (at ?? TimeSpan.Zero) + TimeSpan.FromMinutes(at == null ? 0 : k * minutes);
                    result.Add(new CalendarEvent
                    {
                        Title = g.Name, Kind = "lecture", CourseId = c.Id, GroupId = g.Id,
                        Start = s, End = at == null ? null : s.AddMinutes(minutes), AllDay = at == null
                    });
                }
            }
            d = d.AddDays(1);
        }
        return result;
    }

    /// <summary>المواعيد التي حان تذكيرها الآن (لم يبدأ الموعد بعد، ودخلنا في مدة التذكير).</summary>
    public static List<CalendarOccurrence> DueReminders(IEnumerable<CalendarEvent> events, DateTime now)
    {
        var withRemind = events.Where(e => e.Remind is >= 0).ToList();
        if (withRemind.Count == 0) return new();
        int max = withRemind.Max(e => e.Remind!.Value);
        return Occurrences(withRemind, now.AddMinutes(-1), now.AddMinutes(max + 1))
            .Where(o => !o.Done && !o.Event.AllDay && now >= o.Start.AddMinutes(-o.Event.Remind!.Value) && now < o.Start.AddMinutes(1))
            .ToList();
    }

    /// <summary>تقرير الأسبوع (من السبت): ما خُطط وما أُنجز (المحاضرة تُحسب منجزة إن اكتملت مشاهدتها)، والحضور، والمتأخر.</summary>
    public static CalendarWeekReport WeekReport(IEnumerable<CalendarEvent> events, CourseLibrary lib, DateOnly weekStart, DateOnly today, double studyMinutes)
    {
        var from = weekStart.ToDateTime(TimeOnly.MinValue);
        var occ = Occurrences(events, from, from.AddDays(7));
        var groups = new Dictionary<string, LectureGroup>();
        foreach (var g in lib.AllGroups) groups.TryAdd(g.Id, g);
        bool IsDone(CalendarOccurrence o) => o.Done || o.Event.GroupId != null && groups.TryGetValue(o.Event.GroupId, out var g) && StudyPlanTable.WatchOf(g) == WatchState.Done;
        var byKind = new Dictionary<string, (int, int)>();
        foreach (var k in occ.GroupBy(o => o.Event.Kind)) byKind[k.Key] = (k.Count(), k.Count(IsDone));
        var classes = occ.Where(o => o.Event.Kind == "class").ToList();
        var overdue = occ.Where(o => o.Event.Kind != "class" && DateOnly.FromDateTime(o.Start) < today && !IsDone(o)).ToList();
        return new CalendarWeekReport(weekStart, weekStart.AddDays(6), occ.Count(o => o.Event.Kind != "class"), occ.Count(o => o.Event.Kind != "class" && IsDone(o)),
            classes.Count(o => o.Attendance == Attended), classes.Count(o => o.Attendance == Absent), classes.Count, studyMinutes, overdue, byKind);
    }

    /// <summary>بداية الأسبوع (السبت) لليوم المعطى.</summary>
    public static DateOnly WeekStart(DateOnly d) => d.AddDays(-(((int)d.DayOfWeek + 1) % 7));

    // =====================================================================
    //  iCalendar (.ics): التصدير إلى تقويم Google وOutlook والاستيراد منهما
    // =====================================================================

    private static readonly string[] IcsDays = { "SU", "MO", "TU", "WE", "TH", "FR", "SA" };

    public static string ToIcs(IEnumerable<CalendarEvent> events, string name)
    {
        var sb = new StringBuilder();
        void L(string s) => sb.Append(Fold(s)).Append("\r\n");
        L("BEGIN:VCALENDAR"); L("VERSION:2.0"); L("PRODID:-//Masar//Study Plan//AR"); L("CALSCALE:GREGORIAN");
        L("X-WR-CALNAME:" + Esc(name));
        string stamp = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        foreach (var e in events)
        {
            L("BEGIN:VEVENT");
            L($"UID:{e.Id}@masar");
            L("DTSTAMP:" + stamp);
            if (e.AllDay)
            {
                L("DTSTART;VALUE=DATE:" + e.Start.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
                var end = (e.End is { } x && x.Date > e.Start.Date ? x.Date : e.Start.Date.AddDays(1));
                L("DTEND;VALUE=DATE:" + end.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
            }
            else
            {
                L("DTSTART:" + Local(e.Start));
                L("DTEND:" + Local(e.Start + Length(e)));
            }
            if (e.Repeats)
            {
                string by = string.Join(",", e.Repeat!.Distinct().OrderBy(d => ((int)d + 1) % 7).Select(d => IcsDays[(int)d]));
                string until = e.RepeatUntil is { } u ? ";UNTIL=" + u.Date.AddDays(1).AddSeconds(-1).ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture) : "";
                L($"RRULE:FREQ=WEEKLY;BYDAY={by}{until}");
            }
            L("SUMMARY:" + Esc(e.Title));
            string desc = (KindName(e.Kind) + (e.Notes is { Length: > 0 } n ? "\n" + n : "")).Trim();
            L("DESCRIPTION:" + Esc(desc));
            if (e.Link is { Length: > 0 } link) L("URL:" + link);
            L("CATEGORIES:" + Esc(KindName(e.Kind)));
            if (e.Remind is >= 0 and var r)
            {
                L("BEGIN:VALARM"); L("ACTION:DISPLAY"); L("DESCRIPTION:" + Esc(e.Title)); L($"TRIGGER:-PT{r}M"); L("END:VALARM");
            }
            L("END:VEVENT");
        }
        L("END:VCALENDAR");
        return sb.ToString();
    }

    private static string Local(DateTime d) => d.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);

    private static string Esc(string s) => s.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\r\n", "\\n").Replace("\n", "\\n");
    private static string Unesc(string s) => s.Replace("\\n", "\n").Replace("\\N", "\n").Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\");

    /// <summary>الأسطر الطويلة تُطوى عند 75 بايتًا (RFC 5545) دون قطع حرف عربي.</summary>
    private static string Fold(string line)
    {
        if (Encoding.UTF8.GetByteCount(line) <= 75) return line;
        var sb = new StringBuilder();
        int bytes = 0;
        var e = StringInfo.GetTextElementEnumerator(line);
        while (e.MoveNext())
        {
            string el = e.GetTextElement();
            int n = Encoding.UTF8.GetByteCount(el);
            if (bytes + n > 74) { sb.Append("\r\n "); bytes = 1; }
            sb.Append(el);
            bytes += n;
        }
        return sb.ToString();
    }

    /// <summary>
    /// يقرأ ملف .ics (من تقويم Google أو Outlook): العنوان والوقت والرابط والوصف، والتكرار الأسبوعي.
    /// الأوقات بتوقيت عالمي (Z) تُحوَّل إلى وقت الجهاز. ما لا يُفهم يُتجاهل.
    /// </summary>
    public static List<CalendarEvent> FromIcs(string text, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        var lines = new List<string>();
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            if ((raw.StartsWith(' ') || raw.StartsWith('\t')) && lines.Count > 0) lines[^1] += raw[1..];
            else lines.Add(raw.TrimEnd('\r'));
        }
        var list = new List<CalendarEvent>();
        CalendarEvent? cur = null;
        bool inAlarm = false;
        foreach (var line in lines)
        {
            if (line == "BEGIN:VEVENT") { cur = new CalendarEvent { Kind = "other" }; continue; }
            if (line == "BEGIN:VALARM") { inAlarm = true; continue; }
            if (line == "END:VALARM") { inAlarm = false; continue; }
            if (line == "END:VEVENT")
            {
                if (cur is { Start.Year: > 1 }) { if (cur.Title.Length == 0) cur.Title = "موعد"; list.Add(cur); }
                cur = null;
                continue;
            }
            if (cur == null) continue;
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            string head = line[..colon], value = line[(colon + 1)..];
            string key = head.Split(';')[0].ToUpperInvariant();
            if (inAlarm)
            {
                // مدة ISO 8601 قبل الموعد: -PT30M و-P0DT0H30M0S (Google) و-P1D و-P1W
                if (key == "TRIGGER" && System.Text.RegularExpressions.Regex.Match(value.Trim(), @"^-P(?:(\d+)W)?(?:(\d+)D)?(?:T(?:(\d+)H)?(?:(\d+)M)?(?:(\d+)S)?)?$") is { Success: true } m)
                {
                    int G(int i) => m.Groups[i].Success ? int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture) : 0;
                    cur.Remind = G(1) * 7 * 1440 + G(2) * 1440 + G(3) * 60 + G(4) + (G(5) + 59) / 60;
                }
                continue;
            }
            switch (key)
            {
                case "SUMMARY": cur.Title = Unesc(value).Trim(); break;
                case "DESCRIPTION": cur.Notes = Unesc(value).Trim() is { Length: > 0 } d ? d : null; break;
                case "URL": cur.Link = value.Trim(); break;
                case "LOCATION":
                    if (cur.Link == null && Unesc(value).Trim() is var loc && loc.StartsWith("http", StringComparison.OrdinalIgnoreCase)) cur.Link = loc;
                    break;
                case "DTSTART":
                    if (ParseIcsDate(head, value, zone) is { } s) { cur.Start = s.Value; cur.AllDay = s.AllDay; }
                    break;
                case "DTEND":
                    if (ParseIcsDate(head, value, zone) is { } en) cur.End = en.AllDay && en.Value <= cur.Start.AddDays(1) ? null : en.Value;
                    break;
                case "RRULE":
                    var parts = value.Split(';').Select(p => p.Split('=', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0].ToUpperInvariant(), p => p[1]);
                    if (parts.GetValueOrDefault("FREQ") == "WEEKLY")
                    {
                        var days = (parts.GetValueOrDefault("BYDAY") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                            .Select(x => Array.IndexOf(IcsDays, x[^2..])).Where(i => i >= 0).Select(i => (DayOfWeek)i).ToList();
                        cur.Repeat = days.Count > 0 ? days : new List<DayOfWeek> { cur.Start.DayOfWeek };
                        if (parts.GetValueOrDefault("UNTIL") is { } until && ParseIcsDate("UNTIL", until, zone) is { } u) cur.RepeatUntil = u.Value.Date;
                    }
                    else if (parts.GetValueOrDefault("FREQ") == "DAILY")
                    {
                        cur.Repeat = Enum.GetValues<DayOfWeek>().ToList();
                        if (parts.GetValueOrDefault("UNTIL") is { } until && ParseIcsDate("UNTIL", until, zone) is { } u) cur.RepeatUntil = u.Value.Date;
                    }
                    break;
            }
        }
        foreach (var e in list) e.Kind = Guess(e);
        return list;
    }

    private static string Guess(CalendarEvent e) =>
        e.Link != null && (e.Link.Contains("zoom.", StringComparison.OrdinalIgnoreCase) || e.Link.Contains("meet.google", StringComparison.OrdinalIgnoreCase) || e.Link.Contains("teams.microsoft", StringComparison.OrdinalIgnoreCase))
            ? "class"
            : e.Notes?.StartsWith("محاضرة") == true ? "lecture" : e.Notes?.StartsWith("مهمة") == true ? "task" : e.Notes?.StartsWith("اختبار") == true ? "exam"
            : e.Notes?.StartsWith("حضور") == true ? "class" : e.Notes?.StartsWith("دورة") == true ? "course" : "other";

    private static (DateTime Value, bool AllDay)? ParseIcsDate(string head, string value, TimeZoneInfo zone)
    {
        value = value.Trim();
        if (value.Length == 8 && DateTime.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return (d, true);
        bool utc = value.EndsWith('Z');
        if (!DateTime.TryParseExact(value.TrimEnd('Z'), "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) return null;
        if (utc) t = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(t, DateTimeKind.Utc), zone);
        else if (head.Contains("TZID=", StringComparison.OrdinalIgnoreCase))
        {
            string tzid = head[(head.IndexOf("TZID=", StringComparison.OrdinalIgnoreCase) + 5)..].Split(';')[0].Trim('"');
            try
            {
                var src = TimeZoneInfo.FindSystemTimeZoneById(tzid);
                t = TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(t, DateTimeKind.Unspecified), src, zone);
            }
            catch { /* منطقة غير معروفة: الوقت كما هو */ }
        }
        return (DateTime.SpecifyKind(t, DateTimeKind.Unspecified), false);
    }
}
