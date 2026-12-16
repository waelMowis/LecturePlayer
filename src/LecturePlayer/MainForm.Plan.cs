using System.Globalization;
using System.Text.Json;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// «📅 خطتي»: تقويم المذاكرة (شهر وأسبوع ويوم وجدول) — المستخدم يضيف المهام والمحاضرات والكورسات ومواعيد الحضور بنفسه،
/// ولا شيء يُضاف وحده. يُعرض في مساحة العرض بتبويب خاص في الشريط يُغلق بـ ✕، ويبقى تبويبه مفتوحًا أثناء مشاهدة محاضرة.
/// المواعيد في المكتبة (CourseLibrary.Calendar) فتتزامن بين الأجهزة.
/// </summary>
internal sealed partial class MainForm
{
    private CalendarView? _calView;
    private GlyphButton? _activityPlan;
    /// <summary>تبويب «خطتي» مفتوح في الشريط (قد يكون مخفيًا خلف فيديو).</summary>
    private bool _planOpen;
    private readonly List<Action<CalendarView>> _calAfterReady = new();
    internal CalendarView? CalendarViewForTest => _calView;
    internal bool PlanShown => _calView is { Visible: true };
    internal bool PlanOpenForTest => _planOpen;

    /// <summary>يفتح «خطتي». then: ما يُفعل في الصفحة بعد جاهزيتها (موعد جديد لمحاضرة، أو توزيع كورس).</summary>
    internal void ShowPlan(Action<CalendarView>? then = null)
    {
        // «عبادتي» فقط تختفي (HideIbadaView يخفي التقويم أيضًا)
        if (_ibadaView is { Visible: true } iv) { iv.Visible = false; ControlChromeVisible = _ibadaChromeWas; }
        HideYtSearchView();
        HideDiagramView();
        var v = EnsureCalendarView();
        _planOpen = true;
        if (!v.Visible)
        {
            if (_fullscreen) ToggleFullscreen();
            PauseUnlessRadio();   // الراديو يكمل في الخلفية
            _planChromeWas = ControlChromeVisible;
            ControlChromeVisible = false;
            v.Visible = true;
            v.BringToFront();
        }
        _ = v.EnsureAsync();
        if (v.PageReady)
        {
            v.Call("setLibrary", CalendarLibrary());
            v.Call("refetch");
            then?.Invoke(v);
        }
        else if (then != null) _calAfterReady.Add(then);
        UpdatePlanIndicator();
        RefreshTabStrip();
    }

    private bool _planChromeWas;

    /// <summary>يخفي التقويم (فتح محتوى آخر). تبويبه يبقى في الشريط للرجوع إليه.</summary>
    internal void HidePlanView()
    {
        HideYtSearchView();   // «بحث في يوتيوب» مثلها: يختفي عند فتح أي محتوى أو شاشة أخرى
        HidePvTabView();      // وتبويب «▶ معاينة» كذلك (والمعاينة تقف)
        HideDiagramView();    // و«المخططات» كذلك (يتحفظ آخر تعديل، والتبويب يبقى)
        HideSiteView();       // والموقع المفتوح من «مواقعي» (تبويبه يبقى، وصوته يُكتم)
        if (_calView is not { Visible: true } v) return;
        v.Visible = false;
        ControlChromeVisible = _planChromeWas;
        UpdatePlanIndicator();
        RefreshTabStrip();
    }

    /// <summary>يغلق «خطتي»: يختفي التقويم وتبويبه، ويعود البرنامج إلى الرئيسية إن لم يكن خلفه شيء.</summary>
    internal void ClosePlan()
    {
        bool was = PlanShown;
        _planOpen = false;
        HidePlanView();
        RefreshTabStrip();
        if (was && !IsActive && !ReaderShown && !PresentationShown) GoHome();
    }

    private void UpdatePlanIndicator()
    {
        if (_activityPlan != null) _activityPlan.Active = PlanShown;
    }

    /// <summary>تغيّرت المكتبة (تقدّم أو مزامنة أو تبديل): التقويم الظاهر يتحدّث.</summary>
    private void RefreshPlanView()
    {
        if (!PlanShown || _calView is not { PageReady: true } v) return;
        v.Call("setLibrary", CalendarLibrary());
        v.Call("refetch");
    }

    private CalendarView EnsureCalendarView()
    {
        if (_calView is { IsDisposed: false } existing) return existing;
        var v = new CalendarView { Visible = false };
        v.Message += m => { try { OnCalendarMessage(v, m); } catch (Exception ex) { Log.Error("calendar", ex); v.Call("toast", "تعذّر: " + ex.Message); } };
        _videoArea.Controls.Add(v);
        _calView = v;
        return v;
    }

    // =====================================================================
    //  رسائل الصفحة
    // =====================================================================

    private static string? Str(JsonElement m, string name) =>
        m.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
    private static int? Int(JsonElement m, string name) =>
        m.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt32() : null;
    private static bool Bool(JsonElement m, string name) =>
        m.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.True;
    private static DateTime? When(string? s) =>
        s != null && DateTime.TryParseExact(s, new[] { "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    private static string Iso(DateTime d) => d.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);

    private void OnCalendarMessage(CalendarView v, JsonElement m)
    {
        var lib = _library;
        lib.Calendar ??= new();
        switch (Str(m, "t"))
        {
            case "ready":
                v.Call("init", new { lib = CalendarLibrary(), view = _settings.CalendarView ?? "dayGridMonth", sideHidden = _settings.CalendarSideHidden });
                // الصفحة طلبت مواعيد العرض الأول قبل «ready» فلم يصلها الرد (Call لا يعمل قبل الجاهزية): تطلبها من جديد
                v.Call("refetch");
                foreach (var a in _calAfterReady.ToList()) a(v);
                _calAfterReady.Clear();
                break;
            case "range":
                if (When(Str(m, "start")) is { } from && When(Str(m, "end")) is { } to)
                    v.Call("onEvents", Int(m, "id") ?? 0, CalendarOccurrencesJson(from, to));
                break;
            case "save":
                if (m.TryGetProperty("ev", out var evj) && CalendarCheckpoint("حفظ موعد") && SaveCalendarEvent(evj) is { } saved)
                {
                    AfterCalendarChanged();
                    v.Call("toast", "حُفظ «" + saved.Title + "»");
                    v.Call("gotoDate", CalendarPlan.DayKey(saved.Start));
                }
                break;
            case "move":
                if (lib.Calendar.FirstOrDefault(x => x.Id == Str(m, "id")) is { } mv && When(Str(m, "start")) is { } ms)
                {
                    CalendarCheckpoint("نقل موعد");
                    mv.Start = ms;
                    mv.End = When(Str(m, "end"));
                    mv.AllDay = Bool(m, "allDay");
                    mv.Touch();
                    AfterCalendarChanged();
                }
                break;
            case "delete":
                if (lib.Calendar.FirstOrDefault(x => x.Id == Str(m, "id")) is { } del)
                {
                    CalendarCheckpoint("حذف موعد");
                    lib.Calendar.Remove(del);
                    _deletedKeys.Add(LibrarySync.EventKey(del));
                    AfterCalendarChanged();
                    v.Call("toast", "حُذف «" + del.Title + "» — للتراجع: Ctrl+Z");
                }
                break;
            case "skip":
                if (lib.Calendar.FirstOrDefault(x => x.Id == Str(m, "id")) is { } sk && Str(m, "day") is { } sday)
                {
                    CalendarCheckpoint("حذف يوم من موعد");
                    CalendarPlan.SkipDay(sk, sday);
                    AfterCalendarChanged();
                    v.Call("toast", "حُذف هذا اليوم من «" + sk.Title + "» — للتراجع: Ctrl+Z");
                }
                break;
            case "done":
                if (lib.Calendar.FirstOrDefault(x => x.Id == Str(m, "id")) is { } dn && Str(m, "day") is { } dd)
                {
                    CalendarCheckpoint("إنجاز موعد");
                    CalendarPlan.SetDone(dn, dd, Bool(m, "on"));
                    AfterCalendarChanged();
                }
                break;
            case "attend":
                if (lib.Calendar.FirstOrDefault(x => x.Id == Str(m, "id")) is { } at && Str(m, "day") is { } ad)
                {
                    CalendarCheckpoint("حضور موعد");
                    CalendarPlan.SetAttendance(at, ad, Str(m, "value"));
                    AfterCalendarChanged();
                }
                break;
            case "play":
                if (lib.AllGroups.FirstOrDefault(g => g.Id == Str(m, "groupId")) is { } pg)
                {
                    HidePlanView();
                    PlayGroup(pg);
                }
                else v.Call("toast", "المحاضرة لم تعد في المكتبة");
                break;
            case "open":
                OpenCalendarLink(Str(m, "url"));
                break;
            case "distPreview":
            case "distribute":
                CalendarDistribute(v, m, Str(m, "t") == "distPreview");
                break;
            case "export":
                ExportCalendar();
                break;
            case "import":
                ImportCalendar();
                break;
            case "gsync":
                if (GoogleCalendarOn) _ = SyncNowAsync(user: true);
                else _ = EnableGoogleCalendarAsync();
                break;
            case "report":
                if (When(Str(m, "week")) is { } wk) v.Call("showReport", CalendarReportJson(DateOnly.FromDateTime(wk)));
                break;
            case "view":
                if (Str(m, "view") is { } view && view is "dayGridMonth" or "timeGridWeek" or "timeGridDay" or "listWeek") { _settings.CalendarView = view; SaveSettings(); }
                break;
            case "side":
                _settings.CalendarSideHidden = Bool(m, "hidden");
                SaveSettings();
                break;
            case "close":
                ClosePlan();
                break;
        }
    }

    /// <summary>موعد من المحرر أو من السحب: جديد أو تعديل لموجود. null = بيانات غير صالحة.</summary>
    private CalendarEvent? SaveCalendarEvent(JsonElement j)
    {
        var lib = _library;
        string? title = Str(j, "title")?.Trim();
        if (string.IsNullOrEmpty(title) || When(Str(j, "start")) is not { } start) return null;
        string? id = Str(j, "id");
        var ev = id != null ? lib.Calendar.FirstOrDefault(x => x.Id == id) : null;
        bool isNew = ev == null;
        ev ??= new CalendarEvent();
        ev.Title = title.Length > 300 ? title[..300] : title;
        string kind = Str(j, "kind") ?? "task";
        ev.Kind = CalendarPlan.Kinds.Contains(kind) ? kind : "task";
        ev.AllDay = Bool(j, "allDay");
        ev.Start = ev.AllDay ? start.Date : start;
        var end = When(Str(j, "end"));
        ev.End = end is { } e && e > ev.Start ? e : null;
        ev.GroupId = Str(j, "groupId");
        ev.CourseId = Str(j, "courseId")
            ?? (ev.GroupId != null && lib.AllGroups.FirstOrDefault(g => g.Id == ev.GroupId) is { } lg ? lib.FindCourseOf(lg)?.Id : null);
        string? link = Str(j, "link")?.Trim();
        ev.Link = link is { Length: > 0 } && (link.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || link.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) ? link
            : link is { Length: > 0 } ? "https://" + link : null;
        ev.Notes = Str(j, "notes") is { Length: > 0 } n ? n : null;
        ev.Remind = Int(j, "remind") is int r and >= 0 and <= 1440 ? r : null;
        ev.Repeat = j.TryGetProperty("repeat", out var rp) && rp.ValueKind == JsonValueKind.Array
            ? rp.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number).Select(x => x.GetInt32()).Where(x => x is >= 0 and <= 6).Distinct().Select(x => (DayOfWeek)x).ToList()
            : null;
        if (ev.Repeat is { Count: 0 }) ev.Repeat = null;
        ev.RepeatUntil = ev.Repeat != null ? When(Str(j, "until"))?.Date : null;
        ev.Touch();
        if (isNew) lib.Calendar.Add(ev);
        return ev;
    }

    /// <summary>نقاط تراجع التقويم: التراجع عنها يعيد التقويم وحده، والتراجع عن غيرها لا يمسّ التقويم.</summary>
    internal const string CalendarCheckpointPrefix = "📅 ";
    internal static bool IsCalendarCheckpoint(string? label) => label?.StartsWith(CalendarCheckpointPrefix, StringComparison.Ordinal) == true;
    private bool CalendarCheckpoint(string label) { Checkpoint(CalendarCheckpointPrefix + label); return true; }

    private void AfterCalendarChanged()
    {
        ScheduleGoogleCalendarSync();
        MarkDirty();
        _calView?.Call("refetch");
        if (_welcome.Visible) RefreshHomeTop();
    }

    /// <summary>المكتبة للقائمة الجانبية: الكورسات ومحاضراتها بنسبة مشاهدتها.</summary>
    private object CalendarLibrary() =>
        _library.Courses.Where(c => c.Groups.Count > 0).Select(c => new
        {
            id = c.Id, name = c.Name, topic = _library.Topics.FirstOrDefault(t => t.Id == c.TopicId)?.Name,
            lectures = c.Groups.Select(g => new { id = g.Id, name = g.Name, pct = StudyPlanTable.PercentOf(g), done = StudyPlanTable.WatchOf(g) == WatchState.Done }).ToList()
        }).ToList();

    /// <summary>ظهورات المواعيد في المدى بالشكل الذي تفهمه الصفحة.</summary>
    internal List<object> CalendarOccurrencesJson(DateTime from, DateTime to)
    {
        var groups = new Dictionary<string, LectureGroup>();
        foreach (var g in _library.AllGroups) groups.TryAdd(g.Id, g);
        var list = new List<object>();
        foreach (var o in CalendarPlan.Occurrences(_library.Calendar ?? new(), from, to))
        {
            var e = o.Event;
            int? pct = e.GroupId != null && groups.TryGetValue(e.GroupId, out var g) ? StudyPlanTable.PercentOf(g) : null;
            bool done = o.Done || pct >= 100;
            list.Add(new
            {
                id = e.Id + "|" + o.Day, eid = e.Id, day = o.Day, title = e.Title, kind = e.Kind,
                start = Iso(o.Start), end = Iso(o.End), allDay = e.AllDay,
                color = e.Color ?? CalendarPlan.KindColor(e.Kind), done, link = e.Link, groupId = e.GroupId, courseId = e.CourseId, pct,
                attendance = o.Attendance, repeat = e.Repeats, notes = e.Notes,
                series = new
                {
                    id = e.Id, title = e.Title, kind = e.Kind, start = Iso(e.Start), end = e.End is { } x ? Iso(x) : null, allDay = e.AllDay,
                    groupId = e.GroupId, courseId = e.CourseId, link = e.Link, notes = e.Notes,
                    repeat = e.Repeat?.Select(d => (int)d).ToList(), until = e.RepeatUntil?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), remind = e.Remind
                }
            });
        }
        return list;
    }

    private void OpenCalendarLink(string? url)
    {
        if (url == null || !Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return;
        if (SmokeOpenedLinks != null) { SmokeOpenedLinks.Add(u.AbsoluteUri); return; }
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error("calendar link", ex); }
    }
    /// <summary>للفحص: الروابط تُجمع هنا بدل فتح المتصفح.</summary>
    internal static List<string>? SmokeOpenedLinks;

    // =====================================================================
    //  التوزيع الذي يطلبه المستخدم
    // =====================================================================

    private void CalendarDistribute(CalendarView v, JsonElement m, bool preview)
    {
        var course = _library.Courses.FirstOrDefault(c => c.Id == Str(m, "courseId"));
        if (course == null || When(Str(m, "start")) is not { } start) { if (preview) v.Call("onDistPreview", ""); return; }
        var days = m.TryGetProperty("days", out var dj) && dj.ValueKind == JsonValueKind.Array
            ? dj.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number).Select(x => (DayOfWeek)Math.Clamp(x.GetInt32(), 0, 6)).ToHashSet() : new HashSet<DayOfWeek>();
        int per = Math.Clamp(Int(m, "per") ?? 1, 1, 20);
        TimeSpan? at = Str(m, "at") is { } a && TimeSpan.TryParse(a, CultureInfo.InvariantCulture, out var ts) ? ts : null;
        int minutes = Math.Clamp(Int(m, "minutes") ?? 60, 10, 600);
        var skip = StudyPlanTable.ParseSkipDays(Str(m, "skip") ?? "");
        // المكتملة لا تُوزَّع، والتي لها موعد في التقويم لا تتكرر
        var inCalendar = (_library.Calendar ?? new()).Where(e => e.GroupId != null).Select(e => e.GroupId!).ToHashSet();
        var pending = course.Groups.Where(g => StudyPlanTable.WatchOf(g) != WatchState.Done && !inCalendar.Contains(g.Id)).Select(g => (course, g)).ToList();
        if (days.Count == 0) { if (preview) v.Call("onDistPreview", "اختر يومًا واحدًا على الأقل"); return; }
        var made = CalendarPlan.Distribute(pending, DateOnly.FromDateTime(start), days, per, at, minutes, skip);
        if (preview)
        {
            int skipped = course.Groups.Count - pending.Count;
            v.Call("onDistPreview", made.Count == 0
                ? "لا محاضرات تحتاج موعدًا: كلها مكتملة أو لها موعد في التقويم"
                : $"{made.Count} محاضرة ستُضاف إلى التقويم، آخرها {CalendarDayText(made[^1].Start)}" + (skipped > 0 ? $" — {skipped} مكتملة أو لها موعد لن تتكرر" : ""));
            return;
        }
        if (made.Count == 0) { v.Call("toast", "لا محاضرات تحتاج موعدًا"); return; }
        CalendarCheckpoint("توزيع على التقويم");
        _library.Calendar!.AddRange(made);
        AfterCalendarChanged();
        v.Call("gotoDate", CalendarPlan.DayKey(made[0].Start));
        v.Call("toast", $"📅 أُضيفت {made.Count} محاضرة إلى التقويم");
    }

    private static string CalendarDayText(DateTime d) =>
        CultureInfo.GetCultureInfo("ar-EG").DateTimeFormat.GetDayName(d.DayOfWeek) + " " + d.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);

    // =====================================================================
    //  التقرير والتصدير والاستيراد
    // =====================================================================

    internal object CalendarReportJson(DateOnly anyDay)
    {
        var ws = CalendarPlan.WeekStart(anyDay);
        var from = ws.ToDateTime(TimeOnly.MinValue);
        double minutes = JournalEntries.Where(e => e.Kind == JournalEntry.Study && e.StartUtc.ToLocalTime() >= from && e.StartUtc.ToLocalTime() < from.AddDays(7)).Sum(e => e.Seconds) / 60.0;
        var r = CalendarPlan.WeekReport(_library.Calendar ?? new(), _library, ws, TodayLocal, minutes);
        string Day(DateOnly d) => d.ToString("dd/MM", CultureInfo.InvariantCulture);
        return new
        {
            from = CalendarPlan.DayKey(r.From), fromText = Day(r.From), toText = Day(r.To),
            planned = r.Planned, done = r.Done, attended = r.Attended, absent = r.Absent, classes = r.Classes,
            studyText = r.StudyMinutes >= 60 ? $"{(int)(r.StudyMinutes / 60)} س {(int)(r.StudyMinutes % 60)} د" : $"{(int)r.StudyMinutes} د",
            kinds = r.ByKind.Where(k => k.Key != "class").Select(k => new { name = CalendarPlan.KindName(k.Key), planned = k.Value.Planned, done = k.Value.Done }).ToList(),
            overdue = r.Overdue.Select(o => new { title = o.Event.Title, when = CalendarDayText(o.Start) }).ToList()
        };
    }

    /// <summary>للفحص: يصدّر هنا بلا نافذة حفظ، ويستورد من هنا بلا نافذة فتح.</summary>
    internal static string? SmokeCalendarExportPath, SmokeCalendarImportPath;

    private void ExportCalendar()
    {
        var events = _library.Calendar ?? new();
        if (events.Count == 0) { _calView?.Call("toast", "التقويم فارغ: أضف مواعيد أولًا"); return; }
        string? path = SmokeCalendarExportPath;
        if (path == null)
        {
            using var dlg = new SaveFileDialog
            {
                Title = "تصدير «خطتي» إلى تقويم Google أو Outlook", Filter = "iCalendar (*.ics)|*.ics", DefaultExt = "ics",
                FileName = $"خطتي {DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.ics"
            };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            path = dlg.FileName;
        }
        try
        {
            File.WriteAllText(path, CalendarPlan.ToIcs(events, "خطتي — " + (_library.Name is { Length: > 0 } n ? n : "مسار")), new System.Text.UTF8Encoding(false));
            _calView?.Call("toast", $"⬇ صُدّر {events.Count} موعدًا. في تقويم Google: الإعدادات ← استيراد وتصدير ← استيراد");
            if (SmokeCalendarExportPath == null) OpenFolder(Path.GetDirectoryName(path)!);
        }
        catch (Exception ex) { Log.Error("calendar export", ex); Dialogs.Error(this, "تعذّر التصدير: " + ex.Message); }
    }

    private void ImportCalendar()
    {
        string? path = SmokeCalendarImportPath;
        if (path == null)
        {
            using var dlg = new OpenFileDialog { Title = "استيراد مواعيد من تقويم Google أو Outlook", Filter = "iCalendar (*.ics)|*.ics|كل الملفات|*.*" };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            path = dlg.FileName;
        }
        List<CalendarEvent> got;
        int unsupported;
        try { got = CalendarPlan.FromIcs(File.ReadAllText(path), null, out unsupported); }
        catch (Exception ex) { Log.Error("calendar import", ex); Dialogs.Error(this, "تعذّر قراءة الملف: " + ex.Message); return; }
        var r = MergeImported(_library.Calendar ??= new(), got, () => CalendarCheckpoint("استيراد مواعيد"));
        string extra = unsupported > 0 ? $" — {unsupported} موعدًا تكراره شهري أو سنوي: استُورد أول ظهور له فقط" : "";
        if (r.Added + r.Updated == 0) { _calView?.Call("toast", (got.Count == 0 ? "لا مواعيد في الملف" : "كل مواعيد الملف موجودة في التقويم") + extra); return; }
        AfterCalendarChanged();
        if (r.First is { } first) _calView?.Call("gotoDate", CalendarPlan.DayKey(first));
        _calView?.Call("toast", $"⬆ استُورد {r.Added} موعدًا" + (r.Updated > 0 ? $"، وحُدّث {r.Updated}" : "") + (r.Same > 0 ? $" ({r.Same} موجود من قبل)" : "") + extra);
    }

    /// <summary>
    /// يدمج مواعيد ملف ics في التقويم: الموعد الذي يُعرف (صدّره «مسار» نفسه، أو استُورد من قبل بالـ UID نفسه) يُحدَّث بدل تكراره،
    /// وما ليس له UID يُعرف بالعنوان والوقت. checkpoint يُستدعى مرة قبل أول تغيير.
    /// </summary>
    internal static (int Added, int Updated, int Same, DateTime? First) MergeImported(List<CalendarEvent> calendar, List<CalendarEvent> got, Action? checkpoint = null)
    {
        int added = 0, updated = 0, same = 0;
        DateTime? first = null;
        bool marked = false;
        void Mark() { if (!marked) { checkpoint?.Invoke(); marked = true; } }
        var have = calendar.Select(e => e.Title + "|" + Iso(e.Start)).ToHashSet();
        foreach (var e in got)
        {
            var known = (CalendarPlan.MasarIdOf(e.IcsUid) is { } mid ? calendar.FirstOrDefault(x => x.Id == mid) : null)
                        ?? (e.IcsUid != null ? calendar.FirstOrDefault(x => x.IcsUid == e.IcsUid) : null);
            if (known != null)
            {
                string Sig(CalendarEvent x) => string.Join("|", x.Title, Iso(x.Start), x.End is { } en ? Iso(en) : "", x.AllDay, string.Join(",", (x.Repeat ?? new()).OrderBy(d => d)),
                    x.RepeatUntil?.ToString("yyyyMMdd", CultureInfo.InvariantCulture), x.RepeatWeeks, x.Link, x.Notes, x.Remind, string.Join(",", x.Skip ?? new()));
                bool fromMasar = CalendarPlan.MasarIdOf(e.IcsUid) != null;
                // ما صدّره «مسار» يحمل في الوصف اسم النوع: لا يُكتب فوق الملاحظات
                string? notes = fromMasar ? known.Notes : e.Notes;
                var before = Sig(known);
                var probe = known.Copy();
                probe.Title = e.Title; probe.Start = e.Start; probe.End = e.End; probe.AllDay = e.AllDay; probe.Repeat = e.Repeat; probe.RepeatUntil = e.RepeatUntil;
                probe.RepeatWeeks = e.RepeatWeeks; probe.WeekStartDay = e.WeekStartDay; probe.Link = e.Link ?? known.Link; probe.Notes = notes; probe.Remind = e.Remind ?? known.Remind;
                probe.Skip = e.Skip;
                // ملف «مسار» يكتب نهاية لكل موعد (ساعة لما لا نهاية له): لا يُعدّ ذلك تعديلًا
                if (fromMasar && known.End == null && !known.AllDay && probe.End == probe.Start + CalendarPlan.Length(known)) probe.End = null;
                if (Sig(probe) == before) { same++; continue; }
                Mark();
                known.Title = probe.Title; known.Start = probe.Start; known.End = probe.End; known.AllDay = probe.AllDay; known.Repeat = probe.Repeat; known.RepeatUntil = probe.RepeatUntil;
                known.RepeatWeeks = probe.RepeatWeeks; known.WeekStartDay = probe.WeekStartDay; known.Link = probe.Link; known.Notes = probe.Notes; known.Remind = probe.Remind; known.Skip = probe.Skip;
                known.Touch();
                updated++;
                if (first == null || known.Start < first) first = known.Start;
                continue;
            }
            if (!have.Add(e.Title + "|" + Iso(e.Start))) { same++; continue; }
            if (CalendarPlan.MasarIdOf(e.IcsUid) != null) e.IcsUid = null;   // موعد صدّره «مسار» وحُذف منه: يعود موعدًا جديدًا
            Mark();
            calendar.Add(e);
            added++;
            if (first == null || e.Start < first) first = e.Start;
        }
        return (added, updated, same, first);
    }

    // =====================================================================
    //  التذكير
    // =====================================================================

    private long _dueCalendar;
    private readonly HashSet<string> _calendarFired = new();

    private void CalendarTick()
    {
        if (!Due(ref _dueCalendar, 15_000) || _library.Calendar is not { Count: > 0 } events) return;
        try { CalendarRemind(events, DateTime.Now); }
        catch (Exception ex) { Log.Error("calendar tick", ex); }
    }

    internal void CalendarRemind(List<CalendarEvent> events, DateTime now)
    {
        foreach (var o in CalendarPlan.DueReminders(events, now))
        {
            if (!_calendarFired.Add(o.Event.Id + "|" + o.Day + "|" + o.Event.Remind)) continue;
            var e = o.Event;
            int left = (int)Math.Ceiling((o.Start - now).TotalMinutes);
            string when = left <= 0 ? "الآن" : left == 1 ? "بعد دقيقة" : left == 2 ? "بعد دقيقتين" : left <= 10 ? $"بعد {left} دقائق" : $"بعد {left} دقيقة";
            string text = $"📅 {when}: {CalendarPlan.KindName(e.Kind)} «{e.Title}» ({o.Start.ToString("h:mm tt", CultureInfo.GetCultureInfo("ar-EG"))})";
            if (e.Link != null) ShowBanner(text, BannerKind.Info, "افتح الرابط", () => OpenCalendarLink(e.Link), seconds: 0, key: "calendar");
            else if (e.GroupId != null && _library.AllGroups.FirstOrDefault(g => g.Id == e.GroupId) is { } g) ShowBanner(text, BannerKind.Info, "شغّل المحاضرة", () => PlayGroup(g), seconds: 120, key: "calendar");
            else ShowBanner(text, BannerKind.Info, "افتح خطتي", () => ShowPlan(), seconds: 120, key: "calendar");
            if (!(_settings.Account is { SharedDevice: true } || Recording)) Notify("خطتي", text);
            Log.Info($"calendar reminder: {e.Kind} in {left} min");
        }
        if (_calendarFired.Count > 500) _calendarFired.Clear();
    }

    // =====================================================================
    //  من شجرة المكتبة
    // =====================================================================

    /// <summary>«أضف المحاضرة إلى التقويم…»: يفتح التقويم والمحرر جاهزًا بها.</summary>
    internal void AddLectureToCalendar(LectureGroup g)
    {
        var c = _library.FindCourseOf(g);
        ShowPlan(v => v.Call("openNew", new { kind = "lecture", groupId = g.Id, courseId = c?.Id, title = g.Name, date = CalendarPlan.DayKey(DateTime.Today), from = "19:00", to = "20:00" }));
    }

    /// <summary>«وزّع الدورة على التقويم…»: يفتح التقويم ونافذة التوزيع لها.</summary>
    internal void DistributeCourseOnCalendar(Course c) => ShowPlan(v => v.Call("openDistribute", c.Id));
}
