using System.Globalization;
using System.Text;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// «ℹ الخصائص»: كل شيء عن الدورة (أو المحاضرة أو المصدر أو الموضوع أو المكتبة أو الفيديو) في شاشة واحدة —
/// المدة الكلية ومدة كل محاضرة، والتقدّم والمتبقي (وبسرعتك)، ووقت مذاكرتك الفعلي، والملفات وحجمها وصيغها، وبيانات الدورة.
/// ومن غير ما يقول إن الإجمالي كامل وهو ناقص: الفيديوهات اللي مدتها لسه مش معروفة بتتعد وبتظهر.
/// </summary>
internal partial class MainForm
{
    internal sealed record PropStats(
        int Videos, int Known, long Duration, long WatchedMs, long Remaining, int WatchedCount, int Started,
        int Local, int Online, int Platform, int Missing, long Bytes, int Bookmarks, int Notes,
        long Longest, long Shortest, List<(string Ext, int Count)> Formats, DateTime? LastActivity);

    /// <summary>إحصائيات مجموعة فيديوهات (المدة غير المعروفة لا تدخل الإجمالي، وتُعدّ لوحدها).</summary>
    internal static PropStats StatsOf(IEnumerable<VideoItem> source)
    {
        var vids = source.ToList();
        var known = vids.Where(v => v.DurationMs > 0).ToList();
        long watchedMs = vids.Sum(v => v.Watched ? Math.Max(v.DurationMs, v.LastPositionMs) : Math.Max(0, v.LastPositionMs));
        int local = 0, online = 0, platform = 0, missing = 0;
        long bytes = 0;
        var formats = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in vids)
        {
            if (v.IsWebLesson || v.IsBrowserPage) { platform++; continue; }
            if (v.IsOnline) { online++; continue; }
            local++;
            try
            {
                var fi = new FileInfo(v.LocalPath);
                if (!fi.Exists) { missing++; continue; }
                bytes += fi.Length;
                string ext = fi.Extension.TrimStart('.').ToLowerInvariant();
                if (ext.Length > 0) formats[ext] = formats.GetValueOrDefault(ext) + 1;
            }
            catch { missing++; }
        }
        var last = vids.Where(v => v.UpdatedUtc > DateTime.MinValue.AddYears(1)).Select(v => (DateTime?)v.UpdatedUtc).DefaultIfEmpty().Max();
        return new PropStats(
            vids.Count, known.Count, known.Sum(v => v.DurationMs), watchedMs,
            vids.Where(v => !v.Watched).Sum(v => Math.Max(0, v.DurationMs - v.LastPositionMs)),
            vids.Count(v => v.Watched), vids.Count(v => !v.Watched && v.LastPositionMs > 0),
            local, online, platform, missing, bytes, vids.Sum(v => v.Bookmarks.Count), vids.Count(v => !string.IsNullOrWhiteSpace(v.Notes)),
            known.Count > 0 ? known.Max(v => v.DurationMs) : 0, known.Count > 0 ? known.Min(v => v.DurationMs) : 0,
            formats.OrderByDescending(x => x.Value).Select(x => (x.Key, x.Value)).ToList(), last);
    }

    private static string Rx(float r) => r.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>«4:20:00 (4 س و20 د)» — الرقم الدقيق ومعناه بالكلام.</summary>
    internal static string DurationText(long ms)
    {
        if (ms <= 0) return "—";
        var t = TimeSpan.FromMilliseconds(ms);
        int h = (int)t.TotalHours, m = t.Minutes;
        string words = h > 0 ? (m > 0 ? $"{h} س و{m} د" : $"{h} س") : $"{Math.Max(1, (int)Math.Round(t.TotalMinutes))} د";
        return $"{TimeFormat.Format(ms)}  ({words})";
    }

    /// <summary>وقت مذاكرتك الفعلي من سجل المذاكرة (الثواني اللي الفيديو كان شغال فيها فعلًا).</summary>
    private long StudyMsFor(Func<JournalEntry, bool> match) =>
        JournalEntries.Where(e => e.Kind == JournalEntry.Study && match(e)).Sum(e => (long)e.Seconds) * 1000;

    /// <summary>«ℹ الخصائص» للعنصر المحدد في الشجرة (أو المكتبة كلها لو مفيش).</summary>
    internal void ShowPropertiesOfSelected() => ShowProperties(_tree.SelectedNode?.Tag);

    internal void ShowProperties(object? tag)
    {
        if (!EnsureLibrary()) return;
        if (tag is TopicDivider d) tag = d.Topic;
        var rows = new List<(string Section, string Label, string Value)>();
        string title, kind;
        List<VideoItem> vids;
        Course? course = null; LectureGroup? lecture = null; VideoItem? video = null;
        IEnumerable<Course> courses;
        Func<JournalEntry, bool> journal;
        switch (tag)
        {
            case Course c:
                course = c; title = c.Name; kind = "دورة"; vids = c.AllVideos.ToList(); courses = new[] { c };
                journal = e => e.CourseId == c.Id; break;
            case LectureGroup g:
                lecture = g; course = _library.FindCourseOf(g); title = g.Name; kind = "محاضرة"; vids = g.Videos.ToList();
                courses = course != null ? new[] { course } : Array.Empty<Course>();
                journal = e => e.GroupId == g.Id; break;
            case VideoItem v:
                video = v; lecture = _library.FindGroupOf(v); course = lecture != null ? _library.FindCourseOf(lecture) : null;
                title = v.Title; kind = "فيديو"; vids = new() { v }; courses = Array.Empty<Course>();
                journal = e => string.Equals(e.VideoPath, v.Path, StringComparison.OrdinalIgnoreCase); break;
            case Place p:
                title = p.Name; kind = "مصدر"; courses = _library.AllCoursesUnder(p).ToList(); vids = courses.SelectMany(x => x.AllVideos).ToList();
                var pIds = courses.Select(x => x.Id).ToHashSet(); journal = e => e.CourseId != null && pIds.Contains(e.CourseId); break;
            case Topic t:
                title = t.Name; kind = "موضوع"; courses = _library.CoursesOf(t).ToList(); vids = courses.SelectMany(x => x.AllVideos).ToList();
                var tIds = courses.Select(x => x.Id).ToHashSet(); journal = e => e.CourseId != null && tIds.Contains(e.CourseId); break;
            default:
                title = _library.Name; kind = "المكتبة"; courses = _library.Courses; vids = _library.AllVideos.ToList();
                journal = e => e.CourseId != null && !e.CourseId.StartsWith("book:", StringComparison.Ordinal); break;
        }
        var st = StatsOf(vids);
        float rate = course?.Rate ?? _settings.Rate;
        long studied = StudyMsFor(journal);

        void Add(string section, string label, string? value) { if (!string.IsNullOrWhiteSpace(value)) rows.Add((section, label, value!)); }
        string Path0(Course c) => string.Join(" › ", new[] { _library.TopicOf(c)?.Name, _library.PlaceOf(c)?.Name }.Where(x => !string.IsNullOrWhiteSpace(x)));

        // ---------- عام ----------
        const string G = "عام", D = "المدة", P = "التقدّم", F = "الملفات", B = "بيانات الدورة";
        Add(G, "النوع", kind);
        if (course != null && tag is not Course) Add(G, "الدورة", course.Name);
        if (lecture != null && tag is VideoItem) Add(G, "المحاضرة", lecture.Name);
        if (course != null) Add(G, "المكان في المكتبة", Path0(course));
        if (tag is Place pl) Add(G, "الموضوع", _library.TopicOf(pl)?.Name);
        if (tag is Topic or Place || kind == "المكتبة") Add(G, "الدورات", $"{courses.Count()} (أكملت {courses.Count(x => x.IsCompleted)})");
        if (course != null && tag is Course) Add(G, "المحاضرات", course.Groups.Count.ToString());
        Add(G, "المصدر", SourceKindText(st, tag is VideoItem vv ? vv : null));
        if (video != null) Add(G, video.IsOnline ? "الرابط" : "الملف", video.IsOnline ? video.Path : video.LocalPath);
        if (video != null) Add(G, "التشغيل", PlaySourceText(video));
        if (tag is Course or LectureGroup)
        {
            int localCount = vids.Count(x => !x.IsOnline && x.Path.Length > 0), linkedCount = vids.Count(x => x.HasDrive);
            if (linkedCount > 0) Add(G, "Google Drive", $"☁ {linkedCount} من {localCount} مربوطة" + (vids.Count(x => DriveOfflineFile(x) != null) is > 0 and var cp ? $" · {cp} منزّلة على هذا الجهاز" : ""));
        }
        string? folder = lecture?.SourceFolder ?? course?.SourceFolder;
        if (tag is Course or LectureGroup && folder != null) Add(G, "المجلد", folder);
        string? url = lecture?.SourceUrl is { } su && (lecture.IsPlaylist) ? su : course?.SourceUrl;
        if (tag is Course or LectureGroup && url != null && MediaFiles.IsUrl(url)) Add(G, "الرابط", url);
        if (course != null && tag is Course && _library.LinkOf(course) != null) Add(G, "المتابعة", "🔄 مجلد متابَع: يُضاف الجديد تلقائيًا");
        if (lecture != null && tag is LectureGroup && lecture.Attachments.Count > 0) Add(G, "المرفقات", string.Join("، ", lecture.Attachments.Select(a => a.Name)));
        if (course != null && tag is Course)
        {
            int att = course.Groups.Sum(x => x.Attachments.Count);
            if (att > 0) Add(G, "المرفقات", $"{att} في {course.Groups.Count(x => x.Attachments.Count > 0)} محاضرة");
        }

        // ---------- المدة ----------
        Add(D, "المدة الكلية", DurationText(st.Duration));
        if (video == null)
        {
            Add(D, "الفيديوهات", st.Known == st.Videos ? st.Videos.ToString() : $"{st.Videos} (المعروفة مدتها {st.Known})");
            if (st.Known > 0) Add(D, "متوسط الفيديو", DurationText(st.Duration / st.Known));
            if (st.Known > 1) Add(D, "الأطول / الأقصر", $"{TimeFormat.Format(st.Longest)}  /  {TimeFormat.Format(st.Shortest)}");
            if (course != null && tag is Course && course.Groups.Count > 0)
            {
                var longest = course.Groups.OrderByDescending(x => x.TotalDurationMs).First();
                Add(D, "أطول محاضرة", $"{longest.Name} — {TimeFormat.Format(longest.TotalDurationMs)}");
                Add(D, "متوسط المحاضرة", DurationText(st.Duration / course.Groups.Count));
            }
        }
        if (Math.Abs(rate - 1f) > 0.01f && st.Duration > 0) Add(D, $"بسرعة {Rx(rate)}×", DurationText((long)(st.Duration / rate)));

        // ---------- التقدّم ----------
        int pct = st.Videos == 0 ? 0 : (int)Math.Round(st.WatchedCount * 100.0 / st.Videos);
        if (video != null)
        {
            Add(P, "الحالة", video.Watched ? "✓ مكتمل" : video.LastPositionMs > 0 ? $"توقفت عند {TimeFormat.Format(video.LastPositionMs)}" : "لم يبدأ");
            Add(P, "المتبقي", video.Watched ? null : DurationText(Math.Max(0, video.DurationMs - video.LastPositionMs)));
            Add(P, "العلامات", video.Bookmarks.Count > 0 ? video.Bookmarks.Count.ToString() : null);
        }
        else
        {
            Add(P, "المكتمل", $"{st.WatchedCount} من {st.Videos} فيديو ({pct}%)");
            if (st.Started > 0) Add(P, "بدأته ولم يكتمل", $"{st.Started} فيديو");
            Add(P, "شاهدت", DurationText(st.WatchedMs));
            Add(P, "المتبقي", DurationText(st.Remaining));
            if (Math.Abs(rate - 1f) > 0.01f && st.Remaining > 0) Add(P, $"المتبقي بسرعة {Rx(rate)}×", DurationText((long)(st.Remaining / rate)));
            if (st.Bookmarks > 0 || st.Notes > 0) Add(P, "العلامات والملاحظات", $"{st.Bookmarks} علامة · ملاحظات على {st.Notes} فيديو");
        }
        if (studied > 0) Add(P, "وقت مذاكرتك الفعلي", DurationText(studied) + "  — من سجل المذاكرة");
        if (st.LastActivity is { } la) Add(P, "آخر نشاط", la.ToLocalTime().ToString("dddd d MMMM yyyy — h:mm tt", new CultureInfo("ar-EG")));
        if (course != null && tag is Course && course.Deadline != null)
            Add(P, "الموعد", $"{course.Deadline:yyyy/MM/dd} — " + StudyPlanner.Describe(StudyPlanner.PlanFor(course, JournalEntries, TodayLocal, _settings.Rate)));

        // ---------- الملفات ----------
        if (st.Local > 0) Add(F, "على الجهاز", $"{st.Local} فيديو" + (st.Bytes > 0 ? $" — {YtDlp.FormatSize(st.Bytes)}" : ""));
        if (st.Online > 0) Add(F, "من الإنترنت", $"{st.Online} فيديو (يوتيوب أو رابط)");
        if (st.Platform > 0) Add(F, "من منصة", $"{st.Platform} درس (يوديمي أو كلاسيرا أو Moodle أو صفحات تُفتح في المتصفح)");
        if (st.Missing > 0) Add(F, "غير موجودة", $"{st.Missing} ملف (نُقل أو حُذف، أو على Drive ولم ينزل)");
        if (st.Formats.Count > 0) Add(F, "الصيغ", string.Join("  ·  ", st.Formats.Select(x => $"{x.Ext.ToUpperInvariant()} ×{x.Count}")));

        // ---------- بيانات الدورة ----------
        if (course != null && tag is Course)
        {
            Add(B, "الحالة", CourseFilter.StatusText(course.Status));
            Add(B, "الأولوية", course.Priority switch { 2 => "عاجلة", 1 => "مهمة", _ => "عادية" });
            Add(B, "المحاضر", course.Instructor);
            Add(B, "الهدف", course.Goal);
            Add(B, "الوسوم", course.Tags.Count > 0 ? string.Join(" ", course.Tags.Select(x => "#" + x)) : null);
            Add(B, "أيام المذاكرة", course.StudyDays.Count == 0 ? "كل الأيام" : string.Join("، ", course.StudyDays.Select(x => DayNames[(int)x])));
            Add(B, "سرعة الدورة", course.Rate is float r ? $"{Rx(r)}× (خاصة بها)" : $"{Rx(_settings.Rate)}× (العامة)");
        }

        // ---------- الجدول ----------
        string tableTitle;
        var table = new List<string[]>();
        if (tag is Course)
        {
            tableTitle = "المحاضرات";
            foreach (var g in course!.Groups)
                table.Add(new[] { g.Name, g.Videos.Count.ToString(), TimeFormat.Format(g.TotalDurationMs), $"{g.WatchedCount}/{g.Videos.Count}",
                    TimeFormat.Format(g.Videos.Where(v => !v.Watched).Sum(v => Math.Max(0, v.DurationMs - v.LastPositionMs))) });
        }
        else if (tag is LectureGroup)
        {
            tableTitle = "الفيديوهات";
            foreach (var v in lecture!.Videos)
                table.Add(new[] { v.Title, "", v.DurationMs > 0 ? TimeFormat.Format(v.DurationMs) : "—", v.Watched ? "✓" : v.LastPositionMs > 0 ? TimeFormat.Format(v.LastPositionMs) : "",
                    v.Watched ? "" : TimeFormat.Format(Math.Max(0, v.DurationMs - v.LastPositionMs)) });
        }
        else if (video == null)
        {
            tableTitle = "الدورات";
            foreach (var c in courses)
                table.Add(new[] { c.Name, c.VideoCount.ToString(), TimeFormat.Format(c.TotalDurationMs), $"{c.WatchedCount}/{c.VideoCount}", TimeFormat.Format(c.RemainingMs) });
        }
        else tableTitle = "";

        // ---------- الشباك ----------
        using var kit = new FormKit($"الخصائص — {title}", 700);
        if (st.Known < st.Videos && video == null)
            kit.Note($"⚠  {st.Videos - st.Known} فيديو مدتها غير معروفة بعد، فالمدة الكلية أقل من الحقيقية. تُعرف حين يقرؤها البرنامج في الخلفية، " +
                     "أو حين تشغّل الفيديو إن كان على Google Drive أو OneDrive ولم ينزل على جهازك.", 40, Color.FromArgb(240, 180, 90));
        foreach (var sec in rows.Select(r => r.Section).Distinct().ToList())
        {
            kit.Header(sec);
            foreach (var (_, label, value) in rows.Where(r => r.Section == sec))
            {
                bool ltr = value.StartsWith("http", StringComparison.OrdinalIgnoreCase) || value.Contains(":\\") || value.StartsWith("\\\\");
                kit.Row(label, new Label
                {
                    Text = value, AutoEllipsis = true, ForeColor = Theme.Text, TextAlign = ContentAlignment.MiddleRight, UseMnemonic = false,
                    RightToLeft = ltr ? RightToLeft.No : RightToLeft.Yes
                }, 26);
            }
        }
        if (table.Count > 0)
        {
            kit.Header($"{tableTitle} ({table.Count})");
            // رأس الجدول مرسوم بألوان البرنامج فوق القائمة (رأس ويندوز أبيض في الوضع الداكن، والرسم المخصص بيتلخبط مع اليمين لليسار)
            var host = kit.Full(new Panel { BackColor = Theme.PanelLight }, Math.Min(300, 30 + table.Count * 22));
            var lv = new ListView
            {
                View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.None, MultiSelect = false, GridLines = false, Dock = DockStyle.Fill,
                RightToLeft = RightToLeft.Yes, RightToLeftLayout = true, Font = new Font("Segoe UI", 9.5f), BackColor = Theme.PanelLight, ForeColor = Theme.Text,
                BorderStyle = BorderStyle.None
            };
            bool vidsTable = tag is LectureGroup;
            var cols = vidsTable
                ? new (string Head, int W, int Src)[] { ("الاسم", 280, 0), ("المدة", 80, 2), ("توقفت عند", 90, 3), ("المتبقي", 80, 4) }
                : new (string Head, int W, int Src)[] { ("الاسم", 280, 0), ("فيديو", 60, 1), ("المدة", 80, 2), ("المكتمل", 80, 3), ("المتبقي", 80, 4) };
            foreach (var col in cols) lv.Columns.Add(col.Head, col.W);
            foreach (var r in table) lv.Items.Add(new ListViewItem(cols.Select(col => r[col.Src]).ToArray()));
            var head = new Panel { Dock = DockStyle.Top, Height = 26, BackColor = Theme.Panel };
            head.Paint += (_, e) =>
            {
                int x = head.ClientSize.Width;   // من اليمين: نفس ترتيب الأعمدة
                foreach (ColumnHeader ch in lv.Columns)
                {
                    x -= ch.Width;
                    TextRenderer.DrawText(e.Graphics, ch.Text, lv.Font, new Rectangle(x, 0, ch.Width - 6, head.Height), Theme.Muted,
                        TextFormatFlags.Right | TextFormatFlags.RightToLeft | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                }
            };
            host.Controls.Add(lv);
            host.Controls.Add(head);
            void Fit()
            {
                lv.Columns[0].Width = Math.Max(160, lv.ClientSize.Width - lv.Columns.Cast<ColumnHeader>().Skip(1).Sum(c => c.Width) - 4);
                head.Invalidate();
            }
            lv.Resize += (_, _) => Fit();
            Fit();
        }

        string report = BuildPropertiesReport(title, rows, tableTitle, table, st, video == null);
        var extra = new List<(string, Action)> { ("📋  نسخ", () => { try { Clipboard.SetText(report); ShowStatus("📋 نُسخت الخصائص", 3); } catch { } }) };
        if (course != null && tag is Course) extra.Add(("✏  بيانات الدورة", () => { kit.Form.DialogResult = DialogResult.OK; BeginInvoke(() => EditCourseInfo(course)); }));
        if (folder != null && Directory.Exists(folder) && tag is Course or LectureGroup) extra.Add(("📂  فتح المجلد", () => OpenFolder(folder)));
        kit.Buttons("تم", null, extra.ToArray());
        LastPropertiesReport = report;
        if (SmokeShowDialog(kit, "properties-" + (tag switch { Course => "course", LectureGroup => "lecture", VideoItem => "video", Place => "place", Topic => "topic", _ => "library" }))) return;
        kit.Show(this);
    }

    /// <summary>للفحص: نص آخر «خصائص» اتعرضت (هو نفسه اللي بيتنسخ).</summary>
    internal string? LastPropertiesReport;

    private static string SourceKindText(PropStats st, VideoItem? one)
    {
        if (one != null)
            return one.IsUdemy ? "يوديمي" : one.IsLegacyPage ? "صفحات في المتصفح" : one.IsClassera ? "منصة الإبداع (كلاسيرا)" : one.IsMoodlePage ? "Moodle"
                : one.IsOnline ? (Moodle.YouTubeIdIn(one.Path) != null ? "يوتيوب" : "رابط على الإنترنت") : "ملف على الجهاز";
        var kinds = new List<string>();
        if (st.Local > 0) kinds.Add("ملفات على الجهاز");
        if (st.Online > 0) kinds.Add("يوتيوب أو روابط");
        if (st.Platform > 0) kinds.Add("منصة تعليمية");
        return kinds.Count == 0 ? "—" : string.Join(" + ", kinds);
    }

    private static string BuildPropertiesReport(string title, List<(string Section, string Label, string Value)> rows, string tableTitle, List<string[]> table, PropStats st, bool many)
    {
        var sb = new StringBuilder();
        sb.AppendLine("الخصائص — " + title);
        if (many && st.Known < st.Videos) sb.AppendLine($"⚠ {st.Videos - st.Known} فيديو مدتها غير معروفة بعد (المدة الكلية أقل من الحقيقية)");
        foreach (var sec in rows.Select(r => r.Section).Distinct())
        {
            sb.AppendLine().AppendLine("■ " + sec);
            foreach (var (_, label, value) in rows.Where(r => r.Section == sec)) sb.AppendLine($"{label}: {value}");
        }
        if (table.Count > 0)
        {
            sb.AppendLine().AppendLine($"■ {tableTitle} ({table.Count})");
            int i = 0;
            foreach (var r in table) sb.AppendLine($"{++i}. {r[0]} — {r[2]}" + (r[1].Length > 0 ? $" — {r[1]} فيديو" : "") + (r[3].Length > 0 ? $" — {r[3]}" : "") + (r[4].Length > 0 && r[4] != "00:00" ? $" — المتبقي {r[4]}" : ""));
        }
        return sb.ToString();
    }
}
