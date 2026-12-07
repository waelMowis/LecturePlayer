using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace LecturePlayer.Data;

/// <summary>حال مشاهدة المحاضرة: من التشغيل نفسه، لا يُعلَّم باليد.</summary>
public enum WatchState { NotStarted, InProgress, Done }

/// <summary>صف في «الخطة الدراسية»: محاضرة واحدة بكل ما يُتابَع فيها.</summary>
public sealed record PlanRow(
    Course Course,
    LectureGroup Lecture,
    int Number,
    string? TopicName,
    WatchState Watch,
    int Percent,
    bool HasNotes,
    double ActualMinutes)
{
    public DateTime? Date => Lecture.Plan?.Date?.Date;
    public string? Attendance => Lecture.Plan?.Attendance;
    public bool Task => Lecture.Plan?.Task == true;
    public bool Search => Lecture.Plan?.Search == true;
    public bool Summary => Lecture.Plan?.Summary == true;
    public bool IsOverdue(DateOnly today) => Date is { } d && DateOnly.FromDateTime(d) < today && Watch != WatchState.Done;
}

/// <summary>ما يُعرض من الصفوف.</summary>
public enum PlanFilter { All, Overdue, Today, ThisWeek, NoDate, NotStarted, InProgress, Done }

/// <summary>
/// «الخطة الدراسية»: جدول المحاضرات (بديل جدول نوشن) — يُبنى من المكتبة وسجل المذاكرة، والتوزيع على الأيام.
/// كله بلا واجهة ليُختبر مباشرة.
/// </summary>
public static class StudyPlanTable
{
    public const string Attended = "حضرت", Absent = "غبت";

    public static WatchState WatchOf(LectureGroup g) =>
        g.Videos.Count > 0 && g.Videos.All(v => v.Watched) ? WatchState.Done
        : g.Videos.Any(v => v.Watched || v.LastPositionMs > 0) ? WatchState.InProgress
        : WatchState.NotStarted;

    /// <summary>نسبة المشاهدة بالمدة (والمحاضرة بلا مدد معروفة: بعدد الأجزاء).</summary>
    public static int PercentOf(LectureGroup g)
    {
        if (g.Videos.Count == 0) return 0;
        long total = g.Videos.Sum(v => Math.Max(0, v.DurationMs));
        if (total <= 0) return (int)Math.Round(100.0 * g.Videos.Count(v => v.Watched) / g.Videos.Count);
        long seen = g.Videos.Sum(v => v.Watched ? Math.Max(0, v.DurationMs) : Math.Clamp(v.LastPositionMs, 0, Math.Max(0, v.DurationMs)));
        return (int)Math.Clamp(Math.Round(100.0 * seen / total), 0, 100);
    }

    /// <summary>للمحاضرة تدوين: ملاحظة مكتوبة أو علامة على أحد أجزائها.</summary>
    public static bool HasNotesOf(LectureGroup g) => g.Videos.Any(v => !string.IsNullOrWhiteSpace(v.Notes) || v.Bookmarks.Count > 0);

    /// <summary>دقائق المذاكرة الفعلية لكل محاضرة من السجل.</summary>
    public static Dictionary<string, double> MinutesByLecture(IEnumerable<JournalEntry> entries)
    {
        var map = new Dictionary<string, double>();
        foreach (var e in entries)
            if (e.Kind == JournalEntry.Study && e.Seconds > 0 && e.GroupId is { } id)
                map[id] = map.GetValueOrDefault(id) + e.Seconds / 60.0;
        return map;
    }

    /// <summary>كل المحاضرات بترتيب المكتبة (الدورة ثم محاضراتها)، مرقّمة داخل كل دورة.</summary>
    public static List<PlanRow> Build(CourseLibrary lib, IEnumerable<JournalEntry> entries)
    {
        var minutes = MinutesByLecture(entries);
        var rows = new List<PlanRow>(lib.Courses.Sum(c => c.Groups.Count));
        foreach (var c in lib.Courses)
        {
            string? topic = lib.TopicOf(c)?.Name;
            int n = 0;
            foreach (var g in c.Groups)
            {
                n++;
                rows.Add(new PlanRow(c, g, n, topic, WatchOf(g), PercentOf(g), HasNotesOf(g), minutes.GetValueOrDefault(g.Id)));
            }
        }
        return rows;
    }

    public static bool Matches(PlanRow r, PlanFilter f, DateOnly today) => f switch
    {
        PlanFilter.Overdue => r.IsOverdue(today),
        PlanFilter.Today => r.Date is { } d && DateOnly.FromDateTime(d) == today,
        PlanFilter.ThisWeek => r.Date is { } w && DateOnly.FromDateTime(w) >= StudyStats.StartOfWeek(today) && DateOnly.FromDateTime(w) < StudyStats.StartOfWeek(today).AddDays(7),
        PlanFilter.NoDate => r.Date == null && r.Watch != WatchState.Done,
        PlanFilter.NotStarted => r.Watch == WatchState.NotStarted,
        PlanFilter.InProgress => r.Watch == WatchState.InProgress,
        PlanFilter.Done => r.Watch == WatchState.Done,
        _ => true
    };

    /// <summary>البحث: في اسم المحاضرة والدورة والموضوع (بلا فرق بين الأحرف الكبيرة والصغيرة).</summary>
    public static bool MatchesText(PlanRow r, string? text) =>
        string.IsNullOrWhiteSpace(text)
        || r.Lecture.Name.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase)
        || r.Course.Name.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase)
        || (r.TopicName?.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase) ?? false);

    public static string WatchText(WatchState w) => w switch { WatchState.Done => "اكتملت", WatchState.InProgress => "جارية", _ => "لم تبدأ" };

    // =====================================================================
    //  التوزيع على الأيام
    // =====================================================================

    /// <summary>يوم مذاكرة: من الأيام المختارة وليس من الأيام المستثناة.</summary>
    public static bool IsStudyDay(DateTime d, ICollection<DayOfWeek> days, ICollection<DateOnly>? skip) =>
        days.Contains(d.DayOfWeek) && (skip == null || !skip.Contains(DateOnly.FromDateTime(d)));

    public static DateTime FirstStudyDay(DateTime from, ICollection<DayOfWeek> days, ICollection<DateOnly>? skip)
    {
        var d = from.Date;
        for (int i = 0; i < 3700 && !IsStudyDay(d, days, skip); i++) d = d.AddDays(1);
        return d;
    }

    public static DateTime NextStudyDay(DateTime after, ICollection<DayOfWeek> days, ICollection<DateOnly>? skip) =>
        FirstStudyDay(after.Date.AddDays(1), days, skip);

    /// <summary>ما سيُوزَّع: المحاضرات غير المكتملة (وبلا موعد فقط إن طُلب ذلك)، بترتيبها.</summary>
    public static List<LectureGroup> Pending(IEnumerable<LectureGroup> lectures, bool onlyEmpty) =>
        lectures.Where(g => !g.IsCompleted && (!onlyEmpty || g.Plan?.Date == null)).ToList();

    public static int StudyDaysBetween(DateTime from, DateTime toInclusive, ICollection<DayOfWeek> days, ICollection<DateOnly>? skip)
    {
        int n = 0;
        for (var d = from.Date; d <= toInclusive.Date; d = d.AddDays(1)) if (IsStudyDay(d, days, skip)) n++;
        return n;
    }

    /// <summary>«لازم أخلص يوم كذا»: كم محاضرة في اليوم تكفي (0 = لا أيام مذاكرة قبل الموعد).</summary>
    public static int PerDayToFinishBy(int count, DateTime from, DateTime by, ICollection<DayOfWeek> days, ICollection<DateOnly>? skip)
    {
        if (count <= 0) return 1;
        int n = StudyDaysBetween(from, by, days, skip);
        return n == 0 ? 0 : (int)Math.Ceiling(count / (double)n);
    }

    /// <summary>
    /// يوزّع المحاضرات بعدد ثابت في كل يوم مذاكرة، بالترتيب. المكتملة لا تُلمس، والتي لها موعد تُترك إن طُلب.
    /// يرجع آخر يوم أخذ محاضرة (null = لا شيء وُزّع).
    /// </summary>
    public static DateTime? ByCount(IReadOnlyList<LectureGroup> lectures, DateTime start, ICollection<DayOfWeek> days, int perDay, bool onlyEmpty, ICollection<DateOnly>? skip = null)
    {
        if (perDay <= 0 || days.Count == 0) return null;
        var todo = Pending(lectures, onlyEmpty);
        if (todo.Count == 0) return null;
        var day = FirstStudyDay(start, days, skip);
        int used = 0;
        DateTime? last = null;
        var now = DateTime.UtcNow;
        foreach (var g in todo)
        {
            if (used == perDay) { day = NextStudyDay(day, days, skip); used = 0; }
            g.Plan ??= new LecturePlan();
            g.Plan.Date = day;
            g.Plan.UpdatedUtc = now;
            last = day;
            used++;
        }
        return last;
    }

    /// <summary>بالدقائق في اليوم (الطريقة القديمة، مع الأيام المستثناة).</summary>
    public static DateTime? ByMinutes(IReadOnlyList<LectureGroup> lectures, DateTime start, ICollection<DayOfWeek> days, int minutesPerDay, bool onlyEmpty, ICollection<DateOnly>? skip = null)
    {
        if (minutesPerDay <= 0 || days.Count == 0) return null;
        DateTime day = FirstStudyDay(start, days, skip);
        double left = minutesPerDay;
        DateTime? last = null;
        var now = DateTime.UtcNow;
        foreach (var g in Pending(lectures, onlyEmpty))
        {
            double need = Math.Max(5, g.Videos.Where(v => !v.Watched).Sum(v => Math.Max(0, v.DurationMs - v.LastPositionMs)) / 60_000.0);
            // لن تكفي ما بقي من اليوم (وما بقي أقل من النصف): من اليوم التالي
            if (need > left && left < minutesPerDay * 0.5) { day = NextStudyDay(day, days, skip); left = minutesPerDay; }
            g.Plan ??= new LecturePlan();
            g.Plan.Date = day;
            g.Plan.UpdatedUtc = now;
            last = day;
            left -= need;
            while (left <= 0) { day = NextStudyDay(day, days, skip); left += minutesPerDay; }
        }
        return last;
    }

    /// <summary>الأيام المستثناة من نص: «2026/12/25، 2026-12-31» (ما لا يُفهم يُتجاهل).</summary>
    public static HashSet<DateOnly> ParseSkipDays(string? text)
    {
        var set = new HashSet<DateOnly>();
        if (string.IsNullOrWhiteSpace(text)) return set;
        foreach (var part in text.Split(new[] { ',', '،', ';', '\n', '\r', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            if (DateOnly.TryParseExact(part.Trim(), new[] { "yyyy/MM/dd", "yyyy-MM-dd", "yyyy/M/d", "yyyy-M-d" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                set.Add(d);
        return set;
    }

    // =====================================================================
    //  التصدير إلى Excel (ملف xlsx حقيقي بلا مكتبات: XML داخل ZIP)
    // =====================================================================

    public static readonly string[] Headers = { "#", "المحاضرة", "الدورة", "الموضوع", "التاريخ", "الحضور", "المشاهدة", "النسبة %", "التدوين", "مهمة", "بحث", "ملخص", "الوقت الفعلي (د)" };

    public static object?[] Cells(PlanRow r) => new object?[]
    {
        r.Number, r.Lecture.Name, r.Course.Name, r.TopicName ?? "", r.Date?.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture) ?? "",
        r.Attendance ?? "", WatchText(r.Watch), r.Percent, r.HasNotes ? "✓" : "", r.Task ? "✓" : "", r.Search ? "✓" : "", r.Summary ? "✓" : "",
        Math.Round(r.ActualMinutes)
    };

    public static void ExportXlsx(string path, IReadOnlyList<PlanRow> rows, string sheetName = "الخطة الدراسية")
    {
        static string Esc(string s) => System.Security.SecurityElement.Escape(s) ?? "";
        static string Col(int i) { string s = ""; i++; while (i > 0) { int m = (i - 1) % 26; s = (char)('A' + m) + s; i = (i - 1) / 26; } return s; }
        var sheet = new StringBuilder();
        sheet.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
        sheet.Append("<sheetViews><sheetView rightToLeft=\"1\" workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews>");
        sheet.Append("<cols>");
        int[] widths = { 5, 42, 28, 18, 12, 9, 10, 9, 8, 7, 7, 7, 14 };
        for (int i = 0; i < widths.Length; i++) sheet.Append($"<col min=\"{i + 1}\" max=\"{i + 1}\" width=\"{widths[i]}\" customWidth=\"1\"/>");
        sheet.Append("</cols><sheetData>");
        void Row(int n, IReadOnlyList<object?> cells, bool head)
        {
            sheet.Append($"<row r=\"{n}\">");
            for (int i = 0; i < cells.Count; i++)
            {
                string at = Col(i) + n;
                string style = head ? " s=\"1\"" : "";
                switch (cells[i])
                {
                    case int or double or long:
                        sheet.Append($"<c r=\"{at}\"{style}><v>{Convert.ToString(cells[i], CultureInfo.InvariantCulture)}</v></c>");
                        break;
                    default:
                        string s = cells[i]?.ToString() ?? "";
                        if (s.Length > 0) sheet.Append($"<c r=\"{at}\"{style} t=\"inlineStr\"><is><t>{Esc(s)}</t></is></c>");
                        break;
                }
            }
            sheet.Append("</row>");
        }
        Row(1, Headers, true);
        for (int i = 0; i < rows.Count; i++) Row(i + 2, Cells(rows[i]), false);
        sheet.Append("</sheetData>");
        if (rows.Count > 0) sheet.Append($"<autoFilter ref=\"A1:{Col(Headers.Length - 1)}{rows.Count + 1}\"/>");
        sheet.Append("</worksheet>");

        string tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            void Put(string name, string xml) { using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false)); w.Write(xml); }
            Put("[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/></Types>");
            Put("_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
            Put("xl/workbook.xml", $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"{Esc(sheetName.Length > 31 ? sheetName[..31] : sheetName)}\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            Put("xl/_rels/workbook.xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/><Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>");
            Put("xl/styles.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><color rgb=\"FFFFFFFF\"/><name val=\"Calibri\"/></font></fonts><fills count=\"3\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill><fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF2F5597\"/><bgColor indexed=\"64\"/></patternFill></fill></fills><borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs><cellXfs count=\"2\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/><xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\"/></cellXfs></styleSheet>");
            Put("xl/worksheets/sheet1.xml", sheet.ToString());
        }
        File.Move(tmp, path, overwrite: true);
    }
}
