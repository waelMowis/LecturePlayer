using System.Text.Json;
using LecturePlayer.Data;
using LecturePlayer.UI;
using LibVLCSharp.Shared;

namespace LecturePlayer;

/// <summary>
/// فحوص تقويم «خطتي» (المعرّف CA-): المنطق (التكرار والإنجاز والتوزيع والتذكير والتقرير وملفات ics والمزامنة)،
/// والواجهة الحقيقية في WebView2: التبويب وزر الإغلاق، والعروض، والإضافة اليدوية فقط، والتشغيل من التقويم، والتصدير والاستيراد.
/// </summary>
internal sealed partial class MainForm
{
    private void RunCalendarChecks(Action<string, string, Func<string?>> A, string dir)
    {
        static bool Until(Func<bool> c, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (c()) return true; Application.DoEvents(); Thread.Sleep(10); } return c(); }
        var sat = new DateTime(2026, 12, 5);   // سبت
        static LectureGroup L(string id, string name, bool watched = false) => new() { Id = id, Name = name, Videos = { new VideoItem { Path = @"C:\cal\" + id + ".mp4", Title = name, DurationMs = 600_000, Watched = watched } } };

        // ---------------------------------------------------------------- المنطق
        A("CA-01", "التكرار الأسبوعي حتى يوم، والإنجاز والحضور لكل يوم على حدة، وما خارج المدى لا يظهر", () =>
        {
            var cls = new CalendarEvent { Title = "حصة C#", Kind = "class", Start = sat.AddHours(19), End = sat.AddHours(21), Repeat = new() { DayOfWeek.Saturday, DayOfWeek.Tuesday }, RepeatUntil = sat.AddDays(14) };
            var task = new CalendarEvent { Title = "واجب", Start = sat.AddDays(2).AddHours(10) };
            var occ = CalendarPlan.Occurrences(new[] { cls, task }, sat, sat.AddDays(28));
            var days = occ.Where(o => o.Event == cls).Select(o => o.Day).ToList();
            string want = "2026-12-05,2026-12-08,2026-12-12,2026-12-15,2026-12-19";
            if (string.Join(",", days) != want) return "أيام التكرار: " + string.Join(",", days);
            if (occ.Count(o => o.Event == task) != 1 || occ.First(o => o.Event == task).End != task.Start.AddHours(1)) return "المهمة بلا نهاية = ساعة";
            CalendarPlan.SetDone(cls, "2026-12-08", true);
            CalendarPlan.SetAttendance(cls, "2026-12-12", CalendarPlan.Absent);
            occ = CalendarPlan.Occurrences(new[] { cls }, sat, sat.AddDays(28));
            if (occ.Count(o => o.Done) != 1 || occ.Single(o => o.Done).Day != "2026-12-08") return "الإنجاز ليس لليوم وحده";
            if (occ.Single(o => o.Day == "2026-12-12").Attendance != CalendarPlan.Absent || occ.Count(o => o.Attendance != null) != 1) return "الحضور";
            CalendarPlan.SetDone(cls, "2026-12-08", false);
            if (cls.Done != null) return "إلغاء الإنجاز لم يُفرغ القائمة";
            // موعد بدأ قبل المدى وينتهي داخله (منتصف الليل)
            var night = new CalendarEvent { Title = "ليل", Start = sat.AddHours(23), End = sat.AddDays(1).AddHours(1) };
            if (CalendarPlan.Occurrences(new[] { night }, sat.AddDays(1), sat.AddDays(2)).Count != 1) return "الموعد العابر لمنتصف الليل";
            return CalendarPlan.Occurrences(new[] { cls }, sat.AddDays(30), sat.AddDays(60)).Count == 0 ? null : "ظهر بعد آخر يوم تكرار";
        });

        A("CA-02", "التوزيع يطلبه المستخدم: بالترتيب على الأيام المختارة، والأيام المستثناة تُتخطّى، وفي الساعة المحددة متتالية", () =>
        {
            var c = new Course { Id = "cad", Name = "دورة", Groups = Enumerable.Range(1, 5).Select(i => L("cad" + i, "م" + i)).ToList() };
            var list = c.Groups.Select(g => (c, g)).ToList();
            var made = CalendarPlan.Distribute(list, DateOnly.FromDateTime(sat), new[] { DayOfWeek.Saturday, DayOfWeek.Monday }, 2, TimeSpan.FromHours(19), 45,
                new HashSet<DateOnly> { DateOnly.FromDateTime(sat.AddDays(2)) });
            string got = string.Join(" ", made.Select(e => e.Start.ToString("MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture)));
            if (got != "12-05 19:00 12-05 19:45 12-12 19:00 12-12 19:45 12-14 19:00") return "المواعيد: " + got;
            if (made.Any(e => e.Kind != "lecture" || e.GroupId == null || e.CourseId != "cad" || e.End != e.Start.AddMinutes(45))) return "الربط أو المدة";
            var allDay = CalendarPlan.Distribute(list, DateOnly.FromDateTime(sat), new[] { DayOfWeek.Sunday }, 5, null, 60);
            if (allDay.Count != 5 || allDay.Any(e => !e.AllDay || e.Start != sat.AddDays(1))) return "طوال اليوم";
            return CalendarPlan.Distribute(list, DateOnly.FromDateTime(sat), Array.Empty<DayOfWeek>(), 2, null, 60).Count == 0 ? null : "بلا أيام";
        });

        A("CA-03", "التذكير: يحين قبل الموعد بمدته فقط، ولا يحين لموعد أُنجز أو طوال اليوم، والبرنامج ينبّه مرة واحدة بشريط فيه «افتح الرابط»", () =>
        {
            var cls = new CalendarEvent { Title = "زوم", Kind = "class", Start = sat.AddHours(19), Remind = 10, Link = "https://zoom.us/j/1", Repeat = new() { DayOfWeek.Saturday } };
            var task = new CalendarEvent { Title = "يومي", AllDay = true, Start = sat, Remind = 0 };
            if (CalendarPlan.DueReminders(new[] { cls, task }, sat.AddHours(18).AddMinutes(49)).Count != 0) return "قبل وقته";
            if (CalendarPlan.DueReminders(new[] { cls, task }, sat.AddHours(18).AddMinutes(52)).Count != 1) return "لم يحن";
            if (CalendarPlan.DueReminders(new[] { cls }, sat.AddDays(7).AddHours(18).AddMinutes(55)).Count != 1) return "الأسبوع التالي";
            CalendarPlan.SetDone(cls, "2026-12-05", true);
            if (CalendarPlan.DueReminders(new[] { cls }, sat.AddHours(18).AddMinutes(55)).Count != 0) return "حان وهو منجز";
            CalendarPlan.SetDone(cls, "2026-12-05", false);
            var oldLinks = SmokeOpenedLinks; SmokeOpenedLinks = new();
            try
            {
                _calendarFired.Clear(); HideBanner();
                CalendarRemind(new List<CalendarEvent> { cls }, sat.AddHours(18).AddMinutes(55));
                if (!(BannerActive && _bannerKey == "calendar" && _bannerText.Text.Contains("زوم") && _bannerText.Text.Contains("5 دقائق"))) return "الشريط: " + _bannerText.Text;
                if (_bannerActionHandler == null) return "لا زر في الشريط";
                _bannerActionHandler();
                if (SmokeOpenedLinks.SingleOrDefault() != "https://zoom.us/j/1") return "الرابط لم يُفتح";
                HideBanner();
                CalendarRemind(new List<CalendarEvent> { cls }, sat.AddHours(18).AddMinutes(57));
                return BannerActive && _bannerKey == "calendar" ? "تكرر التنبيه" : null;
            }
            finally { SmokeOpenedLinks = oldLinks; HideBanner(); _calendarFired.Clear(); }
        });

        A("CA-04", "ملف ics: التصدير ثم الاستيراد يعيدان العنوان والوقت والتكرار والتذكير والرابط، وملف Google (توقيت Z وأسطر مطوية) يُقرأ", () =>
        {
            var e1 = new CalendarEvent { Title = "حصة; المساء, مع «زوم»", Kind = "class", Start = sat.AddHours(19), End = sat.AddHours(20).AddMinutes(30), Repeat = new() { DayOfWeek.Saturday, DayOfWeek.Wednesday }, RepeatUntil = sat.AddDays(30), Remind = 15, Link = "https://zoom.us/j/9" };
            var e2 = new CalendarEvent { Title = "اختبار نهائي في مادة قواعد البيانات المتقدمة وتصميم الأنظمة الموزعة", Kind = "exam", AllDay = true, Start = sat.AddDays(3), Notes = "الفصول 1-4\nوالمراجعة" };
            string ics = CalendarPlan.ToIcs(new[] { e1, e2 }, "خطتي");
            if (ics.Split("\r\n").Any(l => System.Text.Encoding.UTF8.GetByteCount(l) > 75)) return "سطر أطول من 75 بايتًا";
            if (!ics.Contains("RRULE:FREQ=WEEKLY;BYDAY=SA,WE;UNTIL=")) return "قاعدة التكرار";
            var back = CalendarPlan.FromIcs(ics);
            if (back.Count != 2) return "العدد: " + back.Count;
            var b1 = back[0]; var b2 = back[1];
            if (b1.Title != e1.Title || b1.Start != e1.Start || b1.End != e1.End || b1.Remind != 15 || b1.Link != e1.Link || b1.Kind != "class") return $"الأول: {b1.Title} {b1.Start} {b1.End} {b1.Remind} {b1.Kind}";
            if (b1.Repeat is not { Count: 2 } || !b1.Repeat.Contains(DayOfWeek.Wednesday) || b1.RepeatUntil != sat.AddDays(30)) return "التكرار";
            if (b2.Title != e2.Title || !b2.AllDay || b2.Start != e2.Start || b2.Kind != "exam" || b2.Notes?.Contains("والمراجعة") != true) return $"الثاني: {b2.Title} {b2.AllDay} {b2.Kind}";
            string google = "BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nDTSTART:20261207T160000Z\r\nDTEND:20261207T170000Z\r\nSUMMARY:اجتماع المشروع مع فريق ا\r\n لتطوير\r\nLOCATION:https://meet.google.com/abc\r\nBEGIN:VALARM\r\nTRIGGER:-P0DT0H30M0S\r\nEND:VALARM\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
            var g = CalendarPlan.FromIcs(google, TimeZoneInfo.FindSystemTimeZoneById("Arab Standard Time")).SingleOrDefault();
            if (g == null || g.Title != "اجتماع المشروع مع فريق التطوير") return "عنوان Google: " + g?.Title;
            if (g.Start != new DateTime(2026, 12, 7, 19, 0, 0) || g.Kind != "class" || g.Remind != 30) return $"Google: {g.Start} {g.Kind} {g.Remind}";
            return CalendarPlan.FromIcs("ليس ملف تقويم").Count == 0 ? null : "قرأ نصًا عاديًا";
        });

        A("CA-05", "المزامنة: الموعد الجديد من جهاز آخر يُضاف، والتعديل الأحدث يفوز، والمحذوف هنا لا يعود", () =>
        {
            var a = new CourseLibrary(); var b = new CourseLibrary();
            var e = new CalendarEvent { Title = "قديم", Start = sat, UpdatedUtc = DateTime.UtcNow.AddMinutes(-10) };
            a.Calendar.Add(e);
            var eb = e.Copy(); eb.Title = "معدّل هناك"; eb.UpdatedUtc = DateTime.UtcNow; b.Calendar.Add(eb);
            var fresh = new CalendarEvent { Title = "جديد هناك", Start = sat.AddDays(1) }; b.Calendar.Add(fresh);
            var gone = new CalendarEvent { Title = "حذفته هنا", Start = sat.AddDays(2) }; b.Calendar.Add(gone);
            LibrarySync.Merge(a, b, new HashSet<string> { LibrarySync.EventKey(gone) });
            if (a.Calendar.Count != 2 || a.Calendar.Any(x => x.Id == gone.Id)) return "العدد: " + a.Calendar.Count;
            if (a.Calendar.First(x => x.Id == e.Id).Title != "معدّل هناك") return "الأحدث لم يفز";
            // حذف مسجَّل في الملف عند جهاز آخر
            var c = new CourseLibrary(); c.Calendar.Add(fresh.Copy());
            var d = new CourseLibrary(); d.Deleted[LibrarySync.EventKey(fresh)] = DateTime.UtcNow;
            LibrarySync.Merge(c, d);
            if (c.Calendar.Count != 0) return "الحذف من الجهاز الآخر لم يُطبَّق";
            var json = Storage.Serialize(a);
            var round = System.Text.Json.JsonSerializer.Deserialize<CourseLibrary>(json, Storage.JsonOptions)!;
            return round.Calendar.Count == 2 && round.Calendar.Any(x => x.Title == "جديد هناك") ? null : "الحفظ في الملف";
        });

        A("CA-06", "تقرير الأسبوع: المحاضرة المكتملة مشاهدتها تُحسب منجزة، والحضور والغياب، والمتأخر قبل اليوم", () =>
        {
            var lib = new CourseLibrary();
            var c = new Course { Id = "rp", Name = "د", Groups = { L("rp1", "م1", watched: true), L("rp2", "م2") } };
            lib.Courses.Add(c);
            var ev = new List<CalendarEvent>
            {
                new() { Title = "م1", Kind = "lecture", GroupId = "rp1", Start = sat.AddHours(19) },
                new() { Title = "م2", Kind = "lecture", GroupId = "rp2", Start = sat.AddDays(1).AddHours(19) },
                new() { Title = "مهمة", Start = sat.AddDays(5).AddHours(10) },
                new() { Title = "حصة", Kind = "class", Start = sat.AddHours(17), Repeat = new() { DayOfWeek.Saturday, DayOfWeek.Monday } }
            };
            CalendarPlan.SetAttendance(ev[3], "2026-12-05", CalendarPlan.Attended);
            CalendarPlan.SetAttendance(ev[3], "2026-12-07", CalendarPlan.Absent);
            var r = CalendarPlan.WeekReport(ev, lib, CalendarPlan.WeekStart(DateOnly.FromDateTime(sat.AddDays(3))), DateOnly.FromDateTime(sat.AddDays(3)), 95);
            if (r.From != DateOnly.FromDateTime(sat)) return "بداية الأسبوع: " + r.From;
            if (r.Planned != 3 || r.Done != 1) return $"خُطط {r.Planned}، أُنجز {r.Done}";
            if (r.Classes != 2 || r.Attended != 1 || r.Absent != 1) return "الحضور";
            return r.Overdue.Count == 1 && r.Overdue[0].Event.Title == "م2" ? null : "المتأخر: " + string.Join("،", r.Overdue.Select(o => o.Event.Title));
        });

        // ---------------------------------------------------------------- الواجهة الحقيقية
        string cdir = Path.Combine(dir, "تقويم");
        Directory.CreateDirectory(cdir);
        string tone = Path.Combine(cdir, "نغمة.wav");
        WriteToneWav(tone, 20);
        var course = new Course
        {
            Id = "cal-ui", Name = "دورة التقويم",
            Groups =
            {
                new LectureGroup { Id = "cal-ui-1", Name = "المقدمة", Videos = { new VideoItem { Path = tone, Title = "المقدمة", DurationMs = 20_000 } } },
                L("cal-ui-2", "الأساسيات"), L("cal-ui-3", "المصفوفات", watched: true), L("cal-ui-4", "الدوال")
            }
        };
        var oldCal = _library.Calendar; var oldView = _settings.CalendarView; var oldLinks = SmokeOpenedLinks;
        CalendarView? v = null;
        string? Eval(string js, int ms = 8000)
        {
            if (v == null) return null;
            var t = v.EvalForTest(js);
            return Until(() => t.IsCompleted, ms) && !t.IsFaulted ? t.Result : null;
        }
        int Count() => _library.Calendar?.Count ?? 0;
        void Shot(string name)
        {
            if (v == null) return;
            try
            {
                string d = Path.Combine(Environment.CurrentDirectory, "smoke-shots");
                Directory.CreateDirectory(d);
                string file = Path.Combine(d, name + ".png");
                var t = v.CaptureForTest(file);
                if (Until(() => t.IsCompleted, 5_000) && !t.IsFaulted && File.Exists(file))
                {
                    // في السجل أيضًا (base64 مقطّع) لتُراجع بلا تحميل
                    string b64 = Convert.ToBase64String(File.ReadAllBytes(file));
                    for (int i = 0, k = 0; i < b64.Length; i += 3000, k++)
                        Console.WriteLine($"SMOKESHOT {name}.png {k} {b64.Substring(i, Math.Min(3000, b64.Length - i))}");
                }
            }
            catch (Exception ex) { Console.WriteLine("SMOKE calendar shot: " + ex.Message); }
        }
        bool Rendered(string title) => Eval("JSON.stringify(masar.test.rendered())") is { } r && r.Contains(title);
        try
        {
            _library.Courses.Add(course);
            _library.Calendar = new();
            _settings.CalendarView = null;
            SmokeOpenedLinks = new();
            RebuildTree();

            A("CA-07", "«خطتي» تقويم في تبويب خاص بزر إغلاق، يفتح على الشهر، ولا يضيف شيئًا وحده رغم وجود دورات", () =>
            {
                ShowPlan();
                v = _calView;
                if (v == null || !PlanShown) return "لم يظهر";
                if (!Until(() => v.PageReady, 45_000)) return "الصفحة لم تجهز (WebView2)";
                if (!Until(() => Eval("masar.test.libCourses()") is { } n && n != "0", 10_000)) return "المكتبة الجانبية فارغة";
                if (_tabStrip is not { } ts || ts.ExtraRectForTest.IsEmpty || ts.ExtraCloseRectForTest.IsEmpty) return "لا تبويب أو لا زر إغلاق";
                if (!ts.ExtraActive) return "التبويب غير نشط";
                if (Eval("masar.test.view()") != "\"dayGridMonth\"") return "العرض: " + Eval("masar.test.view()");
                if (!Until(() => Eval("masar.test.lastEvents()") == "0", 5_000)) return "طلب المواعيد لم يُجب";
                return Count() == 0 ? null : $"أُضيف {Count()} موعدًا وحده";
            });

            A("CA-08", "الإضافة من المحرر: مهمة، وحصة تتكرر أسبوعيًا برابط وتذكير، ومحاضرة مربوطة — تُحفظ في المكتبة وتظهر، والعنوان الفارغ يُرفض", () =>
            {
                if (v is not { PageReady: true }) return "التقويم غير جاهز";
                string today = CalendarPlan.DayKey(DateTime.Today);
                if (Eval("masar.test.editorEmptyTitleBlocks()") != "true") return "حُفظ بلا عنوان";
                if (Count() != 0) return "أُضيف موعد بلا عنوان";
                Eval($"masar.test.fillAndSave({{title:'مراجعة الفصل الأول', kind:'task', date:'{today}', from:'18:00', to:'19:30'}})");
                if (!Until(() => Count() == 1, 5_000)) return "المهمة لم تُحفظ";
                var t = _library.Calendar![0];
                if (t.Start != DateTime.Today.AddHours(18) || t.End != DateTime.Today.AddHours(19.5) || t.Kind != "task") return $"المهمة: {t.Start} {t.End} {t.Kind}";
                int dow = (int)DateTime.Today.DayOfWeek;
                Eval($"masar.test.fillAndSave({{title:'حصة زوم', kind:'class', date:'{today}', from:'20:00', to:'21:00', repeat:[{dow}], link:'zoom.us/j/55', remind:10}})");
                if (!Until(() => Count() == 2, 5_000)) return "الحصة لم تُحفظ";
                var cls = _library.Calendar[1];
                if (cls.Repeat?.SingleOrDefault() != DateTime.Today.DayOfWeek || cls.Link != "https://zoom.us/j/55" || cls.Remind != 10) return $"الحصة: {cls.Link} {cls.Remind}";
                Eval($"masar.test.fillAndSave({{title:'الأساسيات', kind:'lecture', date:'{today}', from:'21:00', to:'22:00', lec:'g:cal-ui-2:cal-ui'}})");
                if (!Until(() => Count() == 3, 5_000)) return "المحاضرة لم تُحفظ";
                if (_library.Calendar[2].GroupId != "cal-ui-2" || _library.Calendar[2].CourseId != "cal-ui") return "المحاضرة غير مربوطة";
                if (!_dirty) return "لم تُعلَّم المكتبة للحفظ";
                if (!Until(() => Rendered("مراجعة الفصل الأول") && Rendered("حصة زوم") && Rendered("الأساسيات"), 8_000)) return "لم تظهر: " + Eval("JSON.stringify(masar.test.rendered())");
                Shot("calendar-month");
                return null;
            });

            A("CA-09", "العروض: أسبوع ويوم وجدول وشهر، والحصة المتكررة تظهر في الأسبوع التالي، والعرض الأخير يُتذكَّر", () =>
            {
                if (v is not { PageReady: true }) return "التقويم غير جاهز";
                foreach (var view in new[] { "timeGridWeek", "timeGridDay", "listWeek", "dayGridMonth" })
                    if (Eval($"masar.test.changeView('{view}')") != $"\"{view}\"") return "لم يتحوّل إلى " + view;
                if (_settings.CalendarView != "dayGridMonth") return "لم يُتذكَّر: " + _settings.CalendarView;
                Eval("masar.test.changeView('timeGridWeek')");
                Eval($"masar.gotoDate('{CalendarPlan.DayKey(DateTime.Today.AddDays(7))}')");
                bool next = Until(() => Rendered("حصة زوم") && !Rendered("مراجعة الفصل الأول"), 8_000);
                Shot("calendar-week");
                Eval("masar.test.changeView('dayGridMonth')");
                Eval($"masar.gotoDate('{CalendarPlan.DayKey(DateTime.Today)}')");
                return next ? null : "الأسبوع التالي: " + Eval("JSON.stringify(masar.test.rendered())");
            });

            A("CA-10", "من نافذة الموعد: «تم» يعلّم اليوم، و«افتح الرابط» يفتحه، و«شغّل المحاضرة» يشغّلها ويبقى تبويب «خطتي» للرجوع", () =>
            {
                if (v is not { PageReady: true }) return "التقويم غير جاهز";
                if (!Until(() => Rendered("مراجعة الفصل الأول"), 5_000)) return "لا مواعيد";
                if (Eval("masar.test.clickEvent('مراجعة الفصل الأول')") != "true" || Eval("masar.test.popButton('done')") != "true") return "زر «تم»";
                if (!Until(() => _library.Calendar!.First(e => e.Title == "مراجعة الفصل الأول").Done?.Contains(CalendarPlan.DayKey(DateTime.Today)) == true, 5_000)) return "لم يُعلَّم";
                if (Eval("masar.test.clickEvent('حصة زوم')") != "true" || Eval("masar.test.popButton('open')") != "true") return "زر الرابط";
                if (!Until(() => SmokeOpenedLinks!.Contains("https://zoom.us/j/55"), 5_000)) return "لم يُفتح الرابط";
                // محاضرة بها فيديو يعمل
                _library.Calendar!.Add(new CalendarEvent { Title = "المقدمة", Kind = "lecture", GroupId = "cal-ui-1", CourseId = "cal-ui", Start = DateTime.Today.AddHours(7) });
                v.Call("refetch");
                if (!Until(() => Rendered("المقدمة"), 5_000)) return "المحاضرة لم تظهر";
                if (Eval("masar.test.clickEvent('المقدمة')") != "true" || Eval("masar.test.popButton('play')") != "true") return "زر التشغيل";
                if (!Until(() => _mp.IsPlaying, 20_000)) return "لم يشتغل الفيديو";
                if (PlanShown) return "التقويم فوق الفيديو";
                if (_tabStrip!.ExtraRectForTest.IsEmpty || _tabStrip.ExtraActive) return "تبويب «خطتي» اختفى أو بقي نشطًا";
                ShowPlan();   // ضغطة التبويب
                if (!PlanShown || !_tabStrip.ExtraActive) return "الرجوع بالتبويب";
                if (_mp.State != VLCState.Paused && !Until(() => _mp.State == VLCState.Paused, 5_000)) return "الفيديو لم يقف عند الرجوع";
                StopPlaybackCore(clearCurrent: true);
                return null;
            });

            A("CA-11", "«وزّع» دورة من القائمة الجانبية: المكتملة والتي لها موعد لا تُضاف، والتوزيع الثاني لا يكرر شيئًا", () =>
            {
                if (v is not { PageReady: true }) return "التقويم غير جاهز";
                int before = Count();
                if (Eval("masar.test.openDistribute('cal-ui')") != "true") return "لم تُفتح النافذة";
                string start = CalendarPlan.DayKey(DateTime.Today.AddDays(1));
                Eval($"masar.test.submitDistribute('{start}', 1, [0,1,2,3,4,5,6])");
                // في الكورس 4: المقدمة والأساسيات لهما موعد، والمصفوفات مكتملة → الدوال وحدها
                if (!Until(() => Count() == before + 1, 5_000)) return $"أُضيف {Count() - before}";
                var added = _library.Calendar!.Last();
                if (added.GroupId != "cal-ui-4" || added.Start != DateTime.Today.AddDays(1).AddHours(19)) return $"المضاف: {added.Title} {added.Start}";
                Eval("masar.test.openDistribute('cal-ui')");
                Eval($"masar.test.submitDistribute('{start}', 1, [0,1,2,3,4,5,6])");
                Thread.Sleep(300); Application.DoEvents();
                return Count() == before + 1 ? null : "تكرر التوزيع";
            });

            A("CA-12", "التصدير إلى ics والاستيراد منه: الملف صالح بكل المواعيد، والاستيراد الثاني لا يكرر", () =>
            {
                if (v is not { PageReady: true }) return "التقويم غير جاهز";
                string path = Path.Combine(cdir, "خطتي.ics");
                var oldE = SmokeCalendarExportPath; var oldI = SmokeCalendarImportPath;
                SmokeCalendarExportPath = path;
                try
                {
                    Eval("document.querySelector('[data-act=\"export\"]').click()");
                    if (!Until(() => File.Exists(path), 5_000)) return "لم يُصدَّر";
                    var back = CalendarPlan.FromIcs(File.ReadAllText(path));
                    if (back.Count != Count()) return $"في الملف {back.Count} من {Count()}";
                    string other = Path.Combine(cdir, "google.ics");
                    File.WriteAllText(other, CalendarPlan.ToIcs(new[] { new CalendarEvent { Title = "من Google", Start = DateTime.Today.AddDays(2).AddHours(9) } }, "g"));
                    SmokeCalendarImportPath = other;
                    int before = Count();
                    Eval("document.querySelector('[data-act=\"import\"]').click()");
                    if (!Until(() => Count() == before + 1, 5_000)) return "لم يُستورد";
                    Eval("document.querySelector('[data-act=\"import\"]').click()");
                    Thread.Sleep(300); Application.DoEvents();
                    return Count() == before + 1 ? null : "تكرر الاستيراد";
                }
                finally { SmokeCalendarExportPath = oldE; SmokeCalendarImportPath = oldI; }
            });

            A("CA-13", "تقرير الأسبوع يُعرض، والحذف من الصفحة يُزيل الموعد ويُسجَّل للمزامنة", () =>
            {
                if (v is not { PageReady: true }) return "التقويم غير جاهز";
                Eval("document.querySelector('[data-act=\"report\"]').click()");
                if (!Until(() => Eval("!document.getElementById('report').hidden") == "true", 5_000)) return "التقرير لم يظهر";
                if (Eval("document.getElementById('rpBody').textContent.includes('أُنجز')") != "true") return "محتوى التقرير";
                Eval("document.getElementById('rpClose').click()");
                var t = _library.Calendar!.First(e => e.Title == "مراجعة الفصل الأول");
                if (!Until(() => Rendered("مراجعة الفصل الأول"), 5_000)) return "لم يظهر للحذف";
                Eval("masar.test.clickEvent('مراجعة الفصل الأول')");
                Eval("masar.test.popButton('del')");
                if (!Until(() => !_library.Calendar.Contains(t), 5_000)) return "لم يُحذف";
                return _deletedKeys.Contains(LibrarySync.EventKey(t)) ? null : "الحذف لم يُسجَّل";
            });

            A("CA-14", "الإغلاق: زر «✕ إغلاق» في الصفحة و✕ التبويب يغلقان «خطتي» ويختفي التبويب، والشريط الجانبي يفتحها ثانية", () =>
            {
                if (v is not { PageReady: true }) return "التقويم غير جاهز";
                Eval("masar.test.clickClose()");
                if (!Until(() => !PlanShown && !_planOpen, 5_000)) return "زر الصفحة لم يغلق";
                RefreshTabStrip();
                if (!_tabStrip!.ExtraRectForTest.IsEmpty) return "بقي التبويب";
                typeof(Control).GetMethod("OnClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(_activityPlan!, new object[] { EventArgs.Empty });
                if (!PlanShown || _tabStrip.ExtraRectForTest.IsEmpty) return "الشريط الجانبي لم يفتحها";
                ClosePlan();   // ✕ التبويب (ExtraClosed)
                return !PlanShown && _tabStrip.ExtraRectForTest.IsEmpty ? null : "✕ التبويب لم يغلق";
            });
        }
        finally
        {
            ClosePlan();
            _library.Courses.Remove(course);
            _library.Calendar = oldCal ?? new();
            _settings.CalendarView = oldView;
            SmokeOpenedLinks = oldLinks;
            RebuildTree();
            _dirty = true; TrySaveLibrary(out _);
        }
    }
}
