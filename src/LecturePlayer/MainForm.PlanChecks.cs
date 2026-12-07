using System.Diagnostics;
using System.IO.Compression;
using LecturePlayer.Data;

namespace LecturePlayer;

/// <summary>فحوص منطق الخطة (المعرّف PL-): التوزيع على الأيام (مسار نوشن)، والتصدير، والسرعة على مكتبة كبيرة. واجهة التقويم في CA-.</summary>
internal sealed partial class MainForm
{
    private void RunPlanChecks(Action<string, string, Func<string?>> A, string dir)
    {
        static VideoItem V(string name, long durMs, long pos = 0, bool watched = false) => new() { Path = @"C:\plan\" + name + ".mp4", Title = name, DurationMs = durMs, LastPositionMs = pos, Watched = watched };
        static LectureGroup L(string name, params VideoItem[] v) => new() { Id = "pl-" + name, Name = name, Videos = v.ToList() };
        static string D(DateTime? d) => d?.ToString("yyyy/MM/dd", System.Globalization.CultureInfo.InvariantCulture) ?? "-";
        var sat = new DateTime(2026, 12, 5);   // سبت

        A("PL-01", "صفوف الخطة: حال المشاهدة ونسبتها من التشغيل، والتدوين من الملاحظات والعلامات، والوقت الفعلي من السجل لكل محاضرة", () =>
        {
            var lib = new CourseLibrary();
            var t = new Topic { Name = "باك إند" };
            lib.Topics.Add(t);
            var done = L("a", V("a1", 60_000, watched: true), V("a2", 60_000, watched: true));
            var half = L("b", V("b1", 100_000, watched: true), V("b2", 100_000, pos: 50_000));
            var none = L("c", V("c1", 60_000));
            none.Videos[0].Bookmarks.Add(new Bookmark { TimeMs = 1000, Note = "مهم" });
            var noDur = L("d", V("d1", 0, watched: true), V("d2", 0), V("d3", 0), V("d4", 0));
            lib.Courses.Add(new Course { Id = "c1", Name = "OOP", TopicId = t.Id, Groups = { done, half, none, noDur } });
            var entries = new List<JournalEntry>
            {
                new() { Kind = JournalEntry.Study, Seconds = 600, GroupId = half.Id, StartUtc = DateTime.UtcNow },
                new() { Kind = JournalEntry.Study, Seconds = 300, GroupId = half.Id, StartUtc = DateTime.UtcNow },
                new() { Kind = JournalEntry.Rewind, Seconds = 999, GroupId = half.Id, StartUtc = DateTime.UtcNow },
            };
            var rows = StudyPlanTable.Build(lib, entries);
            if (rows.Count != 4 || rows.Select(r => r.Number).SequenceEqual(new[] { 1, 2, 3, 4 }) == false) return "الترقيم: " + string.Join(",", rows.Select(r => r.Number));
            if (rows[0] is not { Watch: WatchState.Done, Percent: 100 }) return "المكتملة: " + rows[0].Watch + " " + rows[0].Percent;
            if (rows[1] is not { Watch: WatchState.InProgress, Percent: 75 }) return "الجارية: " + rows[1].Watch + " " + rows[1].Percent;
            if (rows[2] is not { Watch: WatchState.NotStarted, Percent: 0, HasNotes: true }) return "لم تبدأ/التدوين: " + rows[2];
            if (rows[3].Percent != 25) return "بلا مدد (بعدد الأجزاء): " + rows[3].Percent;
            if (Math.Abs(rows[1].ActualMinutes - 15) > 0.01) return "الوقت الفعلي: " + rows[1].ActualMinutes;
            if (rows[0].TopicName != "باك إند") return "اسم الموضوع";
            var today = new DateOnly(2026, 12, 7);
            half.Plan = new LecturePlan { Date = new DateTime(2026, 12, 6) };
            done.Plan = new LecturePlan { Date = new DateTime(2026, 12, 1) };
            none.Plan = new LecturePlan { Date = new DateTime(2026, 12, 7) };
            rows = StudyPlanTable.Build(lib, entries);
            string F(PlanFilter f) => string.Join("", rows.Where(r => StudyPlanTable.Matches(r, f, today)).Select(r => r.Lecture.Name));
            if (F(PlanFilter.Overdue) != "b") return "المتأخرة (المكتملة لا تتأخر): " + F(PlanFilter.Overdue);
            if (F(PlanFilter.Today) != "c") return "اليوم: " + F(PlanFilter.Today);
            if (F(PlanFilter.ThisWeek) != "bc") return "هذا الأسبوع (من السبت 5): " + F(PlanFilter.ThisWeek);
            if (F(PlanFilter.NoDate) != "d") return "بلا موعد: " + F(PlanFilter.NoDate);
            if (!StudyPlanTable.MatchesText(rows[0], "oop") || !StudyPlanTable.MatchesText(rows[0], "باك") || StudyPlanTable.MatchesText(rows[0], "LINQ")) return "البحث";
            return null;
        });

        A("PL-02", "التوزيع بعدد المحاضرات في اليوم: المكتملة لا تُلمس، والتي لها موعد تُترك إن طُلب، والأيام المستثناة تُتخطّى، والترتيب محفوظ", () =>
        {
            var gs = Enumerable.Range(1, 7).Select(i => L("x" + i, V("v" + i, 60_000))).ToList();
            gs[1].Videos[0].Watched = true;                                   // مكتملة
            gs[3].Plan = new LecturePlan { Date = new DateTime(2027, 1, 1) };    // لها موعد
            var days = new HashSet<DayOfWeek> { DayOfWeek.Saturday, DayOfWeek.Monday, DayOfWeek.Wednesday };
            var skip = new HashSet<DateOnly> { new(2026, 12, 7) };              // الإثنين 7 إجازة
            var last = StudyPlanTable.ByCount(gs, sat, days, 2, onlyEmpty: true, skip);
            string got = string.Join(" ", gs.Select(g => D(g.Plan?.Date)));
            const string want = "2026/12/05 - 2026/12/05 2027/01/01 2026/12/09 2026/12/09 2026/12/12";
            if (got != want) return "النتيجة: " + got;
            if (D(last) != "2026/12/12") return "آخر يوم: " + D(last);
            // بلا «اترك ما له موعد»: يُعاد توزيعه أيضًا
            StudyPlanTable.ByCount(gs, sat, days, 3, onlyEmpty: false, skip);
            got = string.Join(" ", gs.Select(g => D(g.Plan?.Date)));
            if (got != "2026/12/05 - 2026/12/05 2026/12/05 2026/12/09 2026/12/09 2026/12/09") return "إعادة التوزيع: " + got;
            if (StudyPlanTable.ByCount(gs, sat, new HashSet<DayOfWeek>(), 2, false) != null) return "بلا أيام وزّع شيئًا";
            if (StudyPlanTable.ByCount(gs, sat, days, 0, false) != null) return "بصفر في اليوم وزّع شيئًا";
            return gs.All(g => g == gs[1] || g.Plan!.UpdatedUtc > DateTime.UtcNow.AddMinutes(-1)) ? null : "وقت التعديل لم يُختم (المزامنة بين الأجهزة تعتمد عليه)";
        });

        A("PL-03", "«أخلص قبل يوم»: العدد في اليوم يُحسب من أيام المذاكرة الباقية (بالأيام المستثناة)، ولا أيام = 0", () =>
        {
            var six = new HashSet<DayOfWeek> { DayOfWeek.Saturday, DayOfWeek.Sunday, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday };
            int a = StudyPlanTable.PerDayToFinishBy(10, sat, sat.AddDays(6), six, null);              // 6 أيام ← 2
            int b = StudyPlanTable.PerDayToFinishBy(10, sat, sat.AddDays(6), six, new HashSet<DateOnly> { new(2026, 12, 6), new(2026, 12, 8) });   // 4 أيام ← 3
            int c = StudyPlanTable.PerDayToFinishBy(10, sat, sat.AddDays(6), new HashSet<DayOfWeek> { DayOfWeek.Friday }, null);   // الجمعة 11 داخل المدى ← 10
            int d = StudyPlanTable.PerDayToFinishBy(10, sat, sat.AddDays(5), new HashSet<DayOfWeek> { DayOfWeek.Friday }, null);   // لا جمعة ← 0
            return (a, b, c, d) == (2, 3, 10, 0) ? null : $"({a},{b},{c},{d}) بدل (2,3,10,0)";
        });

        A("PL-04", "التوزيع بالدقائق بلا أيام مستثناة يطابق الطريقة القديمة حرفيًا، ومع الاستثناء لا يقع على يوم مستثنى", () =>
        {
            List<LectureGroup> Make() => Enumerable.Range(1, 12).Select(i => L("m" + i, V("m" + i, (i % 4 + 1) * 20 * 60_000L))).ToList();
            var days = new HashSet<DayOfWeek> { DayOfWeek.Saturday, DayOfWeek.Sunday, DayOfWeek.Tuesday };
            var a = Make(); var b = Make();
            NotionSync.Schedule(a, sat, days, 90, false);
            StudyPlanTable.ByMinutes(b, sat, days, 90, false);
            string sa = string.Join(" ", a.Select(g => D(g.Plan?.Date))), sb = string.Join(" ", b.Select(g => D(g.Plan?.Date)));
            if (sa != sb) return $"القديمة {sa}\nالجديدة {sb}";
            var c = Make();
            var skip = new HashSet<DateOnly> { new(2026, 12, 6), new(2026, 12, 12) };
            StudyPlanTable.ByMinutes(c, sat, days, 90, false, skip);
            return c.Any(g => skip.Contains(DateOnly.FromDateTime(g.Plan!.Date!.Value))) ? "وقع على يوم مستثنى" : null;
        });

        A("PL-05", "الأيام المستثناة من النص: فواصل عربية وإنجليزية وأسطر وصيغ مختلفة، وما لا يُفهم يُتجاهل", () =>
        {
            var s = StudyPlanTable.ParseSkipDays("2026/12/25، 2027-01-01;2027/1/7\nكلام 2026/13/40 , 2026/12/25");
            var want = new[] { new DateOnly(2026, 12, 25), new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 7) };
            return s.SetEquals(want) ? null : "الناتج: " + string.Join(" ", s);
        });

        A("PL-06", "التصدير إلى Excel: ملف xlsx سليم، الورقة من اليمين لليسار، فيه كل الصفوف بأسمائها العربية، والنسبة رقم لا نص", () =>
        {
            var lib = new CourseLibrary();
            var g = L("تعريف & <المصفوفات>", V("q", 60_000, pos: 30_000));
            g.Plan = new LecturePlan { Date = sat, Attendance = StudyPlanTable.Attended, Task = true };
            lib.Courses.Add(new Course { Id = "e", Name = "أساسيات C#", Groups = { g, L("الثانية", V("w", 1)) } });
            var rows = StudyPlanTable.Build(lib, Array.Empty<JournalEntry>());
            string path = Path.Combine(dir, "خطة.xlsx");
            StudyPlanTable.ExportXlsx(path, rows);
            using var zip = ZipFile.OpenRead(path);
            foreach (var need in new[] { "[Content_Types].xml", "xl/workbook.xml", "xl/worksheets/sheet1.xml", "xl/styles.xml", "_rels/.rels" })
                if (zip.GetEntry(need) == null) return "ينقصه " + need;
            string sheet; using (var r = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open())) sheet = r.ReadToEnd();
            System.Xml.Linq.XDocument.Parse(sheet);   // XML سليم (والهروب من & و< صحيح)
            if (!sheet.Contains("rightToLeft=\"1\"")) return "ليست من اليمين";
            if (!sheet.Contains("تعريف &amp; &lt;المصفوفات&gt;") || !sheet.Contains("أساسيات C#") || !sheet.Contains("حضرت")) return "الأسماء العربية ناقصة";
            if (!sheet.Contains("<c r=\"H2\"><v>50</v></c>")) return "النسبة ليست رقمًا في H2";
            if (!sheet.Contains("<row r=\"3\">") || sheet.Contains("<row r=\"4\">")) return "عدد الصفوف";
            return File.Exists(path + ".tmp") ? "بقي ملف مؤقت" : null;
        });

        // واجهة الجدول (PL-07..PL-10) استُبدل بها تقويم «خطتي» في 4.3.137: فحوصه في MainForm.CalendarChecks.cs (CA-)

        A("PL-11", "السرعة: مكتبة 40 دورة × 60 محاضرة × 6 أجزاء (14,400 فيديو) — بناء الجدول وتصفيته أقل من 150 ms", () =>
        {
            var lib = new CourseLibrary();
            var rnd = new Random(7);
            for (int c = 0; c < 40; c++)
                lib.Courses.Add(new Course
                {
                    Id = "big" + c, Name = "دورة " + c,
                    Groups = Enumerable.Range(0, 60).Select(i => new LectureGroup
                    {
                        Id = $"big{c}-{i}", Name = $"محاضرة {i}",
                        Plan = rnd.Next(3) == 0 ? new LecturePlan { Date = sat.AddDays(rnd.Next(-20, 40)) } : null,
                        Videos = Enumerable.Range(0, 6).Select(k => new VideoItem { Path = $@"C:\b\{c}\{i}\{k}.mp4", DurationMs = 600_000, LastPositionMs = rnd.Next(2) * 300_000, Watched = rnd.Next(4) == 0 }).ToList()
                    }).ToList()
                });
            var entries = Enumerable.Range(0, 20_000).Select(i => new JournalEntry { Kind = JournalEntry.Study, Seconds = 60, GroupId = $"big{i % 40}-{i % 60}", StartUtc = DateTime.UtcNow }).ToList();
            StudyPlanTable.Build(lib, entries);   // تسخين
            var sw = Stopwatch.StartNew();
            var rows = StudyPlanTable.Build(lib, entries);
            var today = DateOnly.FromDateTime(sat);
            int late = rows.Count(r => StudyPlanTable.Matches(r, PlanFilter.Overdue, today) && StudyPlanTable.MatchesText(r, "محاضرة"));
            long ms = sw.ElapsedMilliseconds;
            Console.WriteLine($"SMOKE plan perf: {rows.Count} rows, {late} overdue, {ms} ms");
            return rows.Count == 2400 && ms < 150 ? null : $"{rows.Count} صفًا في {ms} ms";
        });
    }
}
