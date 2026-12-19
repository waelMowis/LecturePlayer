using System.Text.Json;
using System.Security.Cryptography;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// فحوص حساب Google والمزامنة (المعرّف G-) على خادم Google وهمي (<see cref="GoogleFake"/>): تسجيل الدخول بالمتصفح وبالكود،
/// والتجديد والإلغاء، والمزامنة بين «جهازين» (مجلدين محليين)، والتعارض والدمج، والحذف وحده، والرفع والتنزيل يكملان من حيث توقفا،
/// والدورات المرفوعة تنزل عند التشغيل، والجهاز المشترك يُمسح عند الخروج. لا حساب حقيقي ولا إنترنت.
/// </summary>
internal sealed partial class MainForm
{
    private void RunAccountChecks(Action<string, string, Func<string?>> A, string dir, string libPath, Func<Func<Task>, bool> RunTask)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(15); } return cond(); }
        T Wait<T>(Func<Task<T>> f, int ms = 120_000)
        {
            var t = Task.Run(f);
            if (!Until(() => t.IsCompleted, ms)) throw new Exception("انتهت المهلة");
            return t.GetAwaiter().GetResult();
        }
        static void Touch(string f, string text) { Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, text); }
        static string Md5(string f) => Convert.ToHexString(MD5.HashData(File.ReadAllBytes(f))).ToLowerInvariant();

        string root = Path.Combine(dir, "حساب");
        bool shelfBefore = _shelfMode, panelCollapsedBefore = _split.Panel2Collapsed;   // فتح مكتبات كتب في الفحوص يحوّل اللوحة إلى «الكتب»: تعود كما كانت
        var fake = new GoogleFake();
        fake.Install();
        Console.WriteLine($"SMOKE google client configured in this build: desktop={(Meta("GoogleDesktopClientId").Length > 0 ? "yes" : "no")} tv={(Meta("GoogleTvClientId").Length > 0 ? "yes" : "no")}");
        // شكل المعرّفات فقط (لا القيم): أرقام ← 9، حروف ← a، وتُدمج المتكررات. المعرّف الصحيح: 9-a.a.a.a (…apps.googleusercontent.com)
        static string Shape(string v) => System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(v, "[0-9]+", "9"), "[A-Za-z]+", "a");
        foreach (string k in new[] { "GoogleDesktopClientId", "GoogleTvClientId" })
        {
            string v = Meta(k);
            Console.WriteLine($"SMOKE google {k}: shape={Shape(v)} len={v.Length} suffixOk={v.EndsWith(".apps.googleusercontent.com")} trimmed={v == v.Trim()}");
        }
        foreach (string k in new[] { "GoogleDesktopClientSecret", "GoogleTvClientSecret" })
        {
            string v = Meta(k);
            Console.WriteLine($"SMOKE google {k}: len={v.Length} gocspx={v.StartsWith("GOCSPX-")} trimmed={v == v.Trim()}");
        }
        static string Meta(string key) => typeof(MainForm).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
            .Cast<System.Reflection.AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key)?.Value ?? "";

        // «جهاز» = مجلد محلي + ملف حالة، على حساب الخادم الوهمي نفسه
        string token = "";
        async Task<string> Tok(bool force, CancellationToken ct)
        {
            if (force || token.Length == 0 || !fake.AccessTokens.Contains(token))
            {
                string rt = fake.RefreshTokens.First();
                token = (await GoogleAuth.RefreshAsync(rt, false, ct))!.Value.Access;
            }
            return token;
        }
        DriveMirror Device(string name) => new(new GoogleDrive(new HttpClient(fake, false), Tok), Path.Combine(root, name), Path.Combine(root, name + ".state.json"));
        var recycled = new List<string>();
        var oldRecycle = DriveMirror.RecycleFile;
        DriveMirror.RecycleFile = p => { recycled.Add(p); File.Delete(p); };
        int? oldDelay = GoogleDrive.DelayForTest; GoogleDrive.DelayForTest = 10;
        int oldChunk = GoogleDrive.ChunkSize;
        var oldOpen = OpenBrowserForTest;
        try
        {
            A("G-01", "الدخول من المتصفح: الرد يعود إلى «مسار» برمز دائم وبريد الحساب؛ والرفض وحالة مزوّرة وغياب صلاحية Drive تُرفض", () =>
            {
                // المستخدم «يوافق» في صفحة Google: المتصفح يُحوَّل إلى منفذ «مسار» المحلي بالكود
                void Approve(string url, string code, bool badState = false)
                {
                    var q = GoogleAuth.Query(url);
                    string target = $"{q["redirect_uri"]}/?code={code}&state={(badState ? "forged" : Uri.EscapeDataString(q["state"]))}";
                    if (code == "deny") target = $"{q["redirect_uri"]}/?error=access_denied&state={Uri.EscapeDataString(q["state"])}";
                    if (q.GetValueOrDefault("code_challenge_method") != "S256" || q.GetValueOrDefault("scope") != GoogleAuth.Scopes || q.GetValueOrDefault("access_type") != "offline")
                        throw new Exception("طلب الدخول ناقص: " + url);
                    _ = Task.Run(async () => { using var h = new HttpClient(); await h.GetStringAsync(target); });
                }
                var ok = Wait(() => GoogleAuth.SignInDesktopAsync(u => Approve(u, "good-code"), CancellationToken.None));
                if (ok.Email != fake.Email || ok.Subject != fake.Subject || ok.RefreshToken.Length == 0 || ok.Device) return "نتيجة الدخول: " + ok;
                foreach (var (code, bad, expect) in new[] { ("deny", false, "رفضت"), ("good-code", true, "غير صحيح") })
                {
                    try { Wait(() => GoogleAuth.SignInDesktopAsync(u => Approve(u, code, bad), CancellationToken.None)); return "قُبل دخول كان يجب رفضه: " + code; }
                    catch (GoogleAuth.AuthException ex) when (ex.Message.Contains(expect)) { }
                }
                fake.GrantDriveScope = false;
                try { Wait(() => GoogleAuth.SignInDesktopAsync(u => Approve(u, "good-code"), CancellationToken.None)); return "قُبل دخول بلا صلاحية Drive"; }
                catch (GoogleAuth.AuthException ex) when (ex.Message.Contains("صلاحية")) { }
                finally { fake.GrantDriveScope = true; }
                return null;
            });

            A("G-02", "الدخول بكود من الهاتف: ينتظر الموافقة ثم يدخل؛ والرفض من الهاتف يُبلَّغ", () =>
            {
                fake.DevicePendingPolls = 2; fake.DeviceDeny = false;
                var dc = Wait(() => GoogleAuth.StartDeviceAsync(CancellationToken.None));
                if (dc.UserCode != "ABCD-EFGH" || !dc.VerificationUrl.Contains("google.com/device")) return "الكود: " + dc;
                var r = Wait(() => GoogleAuth.WaitDeviceAsync(dc, CancellationToken.None, 20));
                if (!r.Device || r.Email != fake.Email) return "النتيجة: " + r;
                fake.DeviceDeny = true;
                try { var dc2 = Wait(() => GoogleAuth.StartDeviceAsync(CancellationToken.None)); Wait(() => GoogleAuth.WaitDeviceAsync(dc2, CancellationToken.None, 20)); return "قُبل رغم الرفض"; }
                catch (GoogleAuth.AuthException ex) when (ex.Message.Contains("رُفض")) { }
                finally { fake.DeviceDeny = false; }
                return null;
            });

            A("G-30", "الدخول بكود: انقطاع الشبكة لحظة أثناء الانتظار لا يُفشله؛ وانتهاء الكود يأتي بكود جديد في النافذة نفسها ثم يكمل؛ وزر «انسخ الكود»", () =>
            {
                fake.DevicePendingPolls = 1; fake.DeviceDeny = false; fake.DeviceNetFailPolls = 2;
                var dc = Wait(() => GoogleAuth.StartDeviceAsync(CancellationToken.None));
                var r = Wait(() => GoogleAuth.WaitDeviceAsync(dc, CancellationToken.None, 20));
                if (!r.Device || fake.DeviceNetFailPolls != 0) return "الانقطاع أفشل الدخول";
                fake.DeviceExpireOnce = true;
                try { var dc2 = Wait(() => GoogleAuth.StartDeviceAsync(CancellationToken.None)); Wait(() => GoogleAuth.WaitDeviceAsync(dc2, CancellationToken.None, 20)); return "لم يُبلَّغ بانتهاء الكود"; }
                catch (GoogleAuth.DeviceCodeExpired) { }
                // النافذة: الكود الأول ينتهي ← كود جديد يظهر فيها وحده ← الموافقة تكمل الدخول
                fake.DeviceExpireOnce = true; fake.DevicePendingPolls = 3;
                string? renewed = null, shownAfter = null; Form? dialog = null; Button? copyBtn = null;
                var oldInterval = SmokeDeviceIntervalMs; SmokeDeviceIntervalMs = 20;
                DeviceDialogForTest = (f, img) => { dialog = f; copyBtn = AllControls(f).OfType<Button>().FirstOrDefault(b => b.Text.Contains("انسخ")); };
                DeviceCodeRenewedForTest = c => { renewed = c; shownAfter = dialog == null ? null : AllControls(dialog).OfType<Label>().FirstOrDefault(l => l.Text == c)?.Text; };
                GoogleAuth.SignIn? got = null;
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                    if (!RunTask(async () => got = await DeviceSignInDialogAsync(cts)) || got == null) return "النافذة لم تكمل الدخول بعد تجدد الكود";
                }
                finally { DeviceDialogForTest = null; DeviceCodeRenewedForTest = null; SmokeDeviceIntervalMs = oldInterval; }
                if (renewed != "NEXT-CODE") return "لم يُطلب كود جديد: " + renewed;
                if (shownAfter == null) return "الكود الجديد لم يظهر في النافذة";
                return copyBtn != null ? null : "لا زر «انسخ الكود»";
            });

            A("G-31", "تقويم Google: يُنشأ تقويم «خطتي — مسار» ويُرفع ما في «خطتي» (المتكرر بتكراره ويومه المحذوف)؛ وما أُضيف أو عُدّل أو حُذف في Google ينزل؛ والحذف والتعديل هنا يُرفعان؛ وجهاز ثانٍ لا يكرر المواعيد", () =>
            {
                var sync = new GoogleCalendarSync(new HttpClient(fake, false), Tok);
                var lib = new CourseLibrary();
                var sat = new DateTime(2026, 12, 5);
                var task = new CalendarEvent { Title = "مراجعة", Kind = "task", Start = sat.AddHours(10), End = sat.AddHours(11) };
                var cls = new CalendarEvent { Title = "حصة زوم", Kind = "class", Start = sat.AddHours(19), End = sat.AddHours(20), Repeat = new() { DayOfWeek.Saturday, DayOfWeek.Monday },
                    RepeatUntil = sat.AddDays(30), Link = "https://zoom.us/j/1", Remind = 15 };
                CalendarPlan.SkipDay(cls, "2026-12-07");
                lib.Calendar.AddRange(new[] { task, cls });
                var r1 = Wait(() => sync.SyncAsync(lib, CancellationToken.None));
                if (lib.GoogleCalendar?.CalendarId == null || fake.Calendars.Count != 1) return "لم يُنشأ التقويم";
                if (r1.Pushed != 2 || !fake.CalEvents.ContainsKey(GoogleCalendarSync.GoogleIdOf(task.Id))) return "الرفع الأول: " + r1;
                var gc = fake.CalEvents[GoogleCalendarSync.GoogleIdOf(cls.Id)];
                string rec = gc["recurrence"]?.ToJsonString() ?? "";
                if (!rec.Contains("FREQ=WEEKLY") || !rec.Contains("BYDAY=SA,MO") || !rec.Contains("EXDATE")) return "التكرار في Google: " + rec;
                var back = sync.FromGoogle(gc);
                if (back == null || !GoogleCalendarSync.SameContent(back, cls)) return "الموعد المتكرر لا يعود كما هو من Google";
                // لا تغيير ← لا شيء يُرفع
                var r2 = Wait(() => sync.SyncAsync(lib, CancellationToken.None));
                if (r2.Changes != 0) return "مزامنة بلا تغيير غيّرت: " + r2;
                // في Google: موعد جديد، وتعديل «مراجعة»، وحذف الحصة
                fake.CalAdd(new System.Text.Json.Nodes.JsonObject { ["id"] = "fromgoogle001", ["summary"] = "من جوجل",
                    ["start"] = new System.Text.Json.Nodes.JsonObject { ["dateTime"] = new DateTimeOffset(sat.AddDays(2).AddHours(9), TimeZoneInfo.Local.GetUtcOffset(sat)).ToString("yyyy-MM-dd'T'HH:mm:sszzz") },
                    ["end"] = new System.Text.Json.Nodes.JsonObject { ["dateTime"] = new DateTimeOffset(sat.AddDays(2).AddHours(10), TimeZoneInfo.Local.GetUtcOffset(sat)).ToString("yyyy-MM-dd'T'HH:mm:sszzz") } });
                fake.CalTouch(GoogleCalendarSync.GoogleIdOf(task.Id), e => e["summary"] = "مراجعة الفصل الثاني");
                fake.CalTouch(GoogleCalendarSync.GoogleIdOf(cls.Id), e => e["status"] = "cancelled");
                var r3 = Wait(() => sync.SyncAsync(lib, CancellationToken.None));
                var g = lib.Calendar.FirstOrDefault(x => x.Id == "fromgoogle001");
                if (g == null || g.Start != sat.AddDays(2).AddHours(9)) return "الموعد الجديد من Google لم ينزل بوقته: " + g?.Start;
                if (task.Title != "مراجعة الفصل الثاني") return "تعديل Google لم ينزل";
                if (lib.Calendar.Contains(cls) || !r3.RemovedKeys.Contains(LibrarySync.EventKey(cls))) return "الحذف في Google لم يُحذف هنا";
                // هنا: حذف «مراجعة» وتعديل الموعد الذي جاء من Google
                lib.Calendar.Remove(task); lib.Deleted[LibrarySync.EventKey(task)] = DateTime.UtcNow.AddSeconds(5);
                g.Title = "من جوجل (عُدّل في مسار)"; g.Touch();
                var r4 = Wait(() => sync.SyncAsync(lib, CancellationToken.None));
                if ((string?)fake.CalEvents[GoogleCalendarSync.GoogleIdOf(task.Id)]["status"] != "cancelled") return "الحذف هنا لم يُحذف من Google: " + r4;
                if ((string?)fake.CalEvents["fromgoogle001"]["summary"] != "من جوجل (عُدّل في مسار)") return "التعديل هنا لم يُرفع: " + r4;
                // جهاز ثانٍ بنسخة قديمة من المكتبة (بلا ختم مزامنة) يرفع الموعد نفسه: لا يتكرر في Google
                int before = fake.CalEvents.Count;
                var other = new CourseLibrary { GoogleCalendar = new GoogleCalendarState { CalendarId = lib.GoogleCalendar!.CalendarId } };
                var dup = g.Copy(); dup.GoogleSyncedUtc = null; dup.Touch(); other.Calendar.Add(dup);
                Wait(() => sync.SyncAsync(other, CancellationToken.None));
                return fake.CalEvents.Count == before ? null : $"تكرر في Google: {before} ← {fake.CalEvents.Count}";
            });

            A("G-32", "تنبيه الصلاة على البريد: تقويم «مواقيت الصلاة — مسار» فيه الصلوات الخمس لـ7 أيام بتنبيه بريد قبلها بالدقائق المختارة؛ الرفع ثانية لا يكرر؛ وتغيير الدقائق يُعيد الرفع؛ والإيقاف يحذف التقويم", () =>
            {
                var pm = new PrayerEmailReminders(new HttpClient(fake, false), Tok);
                var ps = new IbadaSettings { EmailReminder = true, EmailBefore = 10, Place = new IbadaPlace { Name = "الرياض", CountryCode = "SA", Latitude = 24.68773, Longitude = 46.72185, TimeZone = "Asia/Riyadh" } };
                var pday = DateOnly.FromDateTime(DateTime.Now).AddDays(30);   // أيام قادمة كلها (لا صلاة فائتة تُتخطى)
                if (!PrayerEmailReminders.Due(ps, pday)) return "لم يُطلب أول رفع";
                int pbefore = fake.CalEvents.Count;
                int pn = Wait(() => pm.PushAsync(ps, pday, CancellationToken.None));
                if (pn != 35 || ps.EmailCalendarId == null || !fake.Calendars.ContainsKey(ps.EmailCalendarId)) return $"الرفع: {pn} موعدًا، التقويم {ps.EmailCalendarId}";
                if ((string?)fake.Calendars[ps.EmailCalendarId]["summary"] != PrayerEmailReminders.CalendarName) return "اسم التقويم";
                var pe = fake.CalEvents[PrayerEmailReminders.EventId(pday, Prayer.Asr)];
                var po = pe["reminders"]?["overrides"]?[0];
                if ((string?)po?["method"] != "email" || (int?)po?["minutes"] != 10 || (bool?)pe["reminders"]?["useDefault"] != false) return "تنبيه البريد: " + pe["reminders"]?.ToJsonString();
                if ((string?)pe["start"]?["timeZone"] != "Asia/Riyadh" || !((string?)pe["summary"] ?? "").Contains("العصر")) return "الموعد: " + pe.ToJsonString();
                if (PrayerEmailReminders.Due(ps, pday)) return "يُطلب الرفع ثانية بلا تغيير";
                Wait(() => pm.PushAsync(ps, pday, CancellationToken.None));
                if (fake.CalEvents.Count != pbefore + 35) return $"تكرر: {fake.CalEvents.Count - pbefore}";
                ps.EmailBefore = 5;
                if (!PrayerEmailReminders.Due(ps, pday)) return "تغيير الدقائق لم يُطلب له رفع";
                Wait(() => pm.PushAsync(ps, pday, CancellationToken.None));
                if ((int?)fake.CalEvents[PrayerEmailReminders.EventId(pday, Prayer.Asr)]["reminders"]?["overrides"]?[0]?["minutes"] != 5) return "الدقائق الجديدة لم تُرفع";
                if (!PrayerEmailReminders.Due(ps, pday.AddDays(5))) return "لم يُجدَّد قبل نفاد الأيام المرفوعة";
                string pcal = ps.EmailCalendarId!;
                Wait(async () => { await pm.RemoveAsync(ps, CancellationToken.None); return 0; });
                return fake.Calendars.ContainsKey(pcal) || ps.EmailCalendarId != null ? "الإيقاف لم يحذف التقويم" : null;
            });

            A("G-03", "رمز الوصول المنتهي يُجدَّد وحده ويكمل الطلب؛ ورمز التجديد الملغى يعني «سجّل الدخول من جديد»", () =>
            {
                var drive = new GoogleDrive(new HttpClient(fake, false), Tok);
                Wait(() => drive.ListAllAsync(CancellationToken.None));
                fake.ExpireAccess();
                var list = Wait(() => drive.ListAllAsync(CancellationToken.None));   // 401 ← تجديد ← نجاح
                string rt = fake.RefreshTokens.First();
                Wait(async () => { await GoogleAuth.RevokeAsync(rt); return 0; });
                var after = Wait(() => GoogleAuth.RefreshAsync(rt, false, CancellationToken.None));
                fake.RefreshTokens.Add(rt);   // للفحوص التالية
                return after == null ? null : "رمز ملغى ما زال يعمل";
            });

            var A1 = Device("جهاز1");
            var B1 = Device("جهاز2");
            string LibA = Path.Combine(A1.LocalRoot, "مسار - مكتبتي", "مكتبتي" + Storage.LibraryExtension);
            string LibB = Path.Combine(B1.LocalRoot, "مسار - مكتبتي", "مكتبتي" + Storage.LibraryExtension);
            string BoardA = Path.Combine(A1.LocalRoot, "مسار - مكتبتي", "سبوراتي", "سبورة.json");
            string BoardB = Path.Combine(B1.LocalRoot, "مسار - مكتبتي", "سبوراتي", "سبورة.json");

            A("G-04", "مكتبة على جهاز تظهر كما هي على الجهاز الآخر، ومجلد «مسار» في Drive واحد، والسرد على صفحات", () =>
            {
                var lib = new CourseLibrary { Name = "مكتبتي" };
                lib.Courses.Add(new Course { Name = "د", Groups = { new LectureGroup { Name = "م", Videos = { new VideoItem { Path = @"C:\v\1.mp4", Title = "1" }, new VideoItem { Path = @"C:\v\2.mp4", Title = "2" } } } } });
                Storage.SaveLibrary(LibA, lib);
                Touch(BoardA, "{\"v\":1}");
                for (int i = 0; i < 12; i++) Touch(Path.Combine(A1.LocalRoot, "مسار - مكتبتي", "دفاتري", $"د{i}.json"), "{}");   // أكثر من صفحة سرد
                Touch(Path.Combine(A1.LocalRoot, "مسار - مكتبتي", "مكتبتي.sessions.PC-A.jsonl"), "{\"s\":1}\n");
                var ra = Wait(() => A1.SyncAsync(CancellationToken.None));
                var rb = Wait(() => B1.SyncAsync(CancellationToken.None));
                if (ra.Errors.Count + rb.Errors.Count > 0) return "أخطاء: " + string.Join(" | ", ra.Errors.Concat(rb.Errors));
                foreach (string f in Directory.EnumerateFiles(A1.LocalRoot, "*", SearchOption.AllDirectories))
                {
                    string other = Path.Combine(B1.LocalRoot, Path.GetRelativePath(A1.LocalRoot, f));
                    if (!File.Exists(other) || Md5(other) != Md5(f)) return "لم يصل كما هو: " + Path.GetRelativePath(A1.LocalRoot, f);
                }
                int roots = fake.Files.Values.Count(f => f.IsFolder && f.Name == DriveMirror.RootName && f.Parents.Count == 0 && !f.Trashed);
                if (roots != 1) return "عدد مجلدات «مسار» في Drive: " + roots;
                int writes = fake.Writes;
                var again = Wait(() => B1.SyncAsync(CancellationToken.None));
                var againA = Wait(() => A1.SyncAsync(CancellationToken.None));
                return again.Changes == 0 && againA.Changes == 0 && fake.Writes == writes ? null : $"مزامنة بلا تغييرات كتبت: {again} / {againA}";
            });

            A("G-05", "تعديل على جهاز واحد يصل إلى الآخر (في الاتجاهين)", () =>
            {
                Touch(BoardB, "{\"v\":2}");
                Wait(() => B1.SyncAsync(CancellationToken.None));
                var r = Wait(() => A1.SyncAsync(CancellationToken.None));
                if (File.ReadAllText(BoardA) != "{\"v\":2}" || r.Downloaded < 1) return "التعديل لم يصل إلى الجهاز الأول";
                Touch(BoardA, "{\"v\":3}");
                Wait(() => A1.SyncAsync(CancellationToken.None));
                Wait(() => B1.SyncAsync(CancellationToken.None));
                return File.ReadAllText(BoardB) == "{\"v\":3}" ? null : "التعديل لم يصل إلى الجهاز الثاني";
            });

            A("G-06", "المكتبة عُدّلت على الجهازين قبل المزامنة: تُدمج ولا يضيع شيء من أيهما", () =>
            {
                var la = Storage.LoadLibrary(LibA); var va = la.AllVideos.First(v => v.Title == "1");
                va.LastPositionMs = 123_000; va.Touch(); Storage.SaveLibrary(LibA, la);
                var lb = Storage.LoadLibrary(LibB); var vb = lb.AllVideos.First(v => v.Title == "2");
                vb.Watched = true; vb.Bookmarks.Add(new Bookmark { TimeMs = 5000, Note = "علامة من الجهاز الثاني" }); vb.Touch(); Storage.SaveLibrary(LibB, lb);
                Wait(() => A1.SyncAsync(CancellationToken.None));
                var rb = Wait(() => B1.SyncAsync(CancellationToken.None));
                if (rb.Merged != 1) return "لم يُدمج على الجهاز الثاني: " + rb;
                Wait(() => A1.SyncAsync(CancellationToken.None));
                foreach (var (name, file) in new[] { ("الأول", LibA), ("الثاني", LibB) })
                {
                    var l = Storage.LoadLibrary(file);
                    var v1 = l.AllVideos.First(v => v.Title == "1"); var v2 = l.AllVideos.First(v => v.Title == "2");
                    if (v1.LastPositionMs != 123_000 || !v2.Watched || !v2.Bookmarks.Any(b => b.Note == "علامة من الجهاز الثاني")) return "الجهاز " + name + " ينقصه تعديل";
                }
                return null;
            });

            A("G-07", "ملف غير المكتبة عُدّل على الجهازين: يبقى ما هنا، وما هناك نسخة بجواره — على الجهازين", () =>
            {
                Touch(BoardA, "{\"from\":\"A\"}"); Touch(BoardB, "{\"from\":\"B\"}");
                Wait(() => A1.SyncAsync(CancellationToken.None));
                var rb = Wait(() => B1.SyncAsync(CancellationToken.None));
                if (rb.ConflictCopies != 1) return "لا نسخة تعارض: " + rb;
                Wait(() => A1.SyncAsync(CancellationToken.None)); Wait(() => B1.SyncAsync(CancellationToken.None));
                string dirA = Path.GetDirectoryName(BoardA)!, dirB = Path.GetDirectoryName(BoardB)!;
                var texts = Directory.GetFiles(dirB).Select(File.ReadAllText).ToList();
                if (!texts.Contains("{\"from\":\"A\"}") || !texts.Contains("{\"from\":\"B\"}")) return "ضاعت نسخة على الجهاز الثاني";
                var textsA = Directory.GetFiles(dirA).Select(File.ReadAllText).ToList();
                return textsA.Contains("{\"from\":\"A\"}") && textsA.Contains("{\"from\":\"B\"}") ? null : "الجهاز الأول ينقصه أحد الإصدارين";
            });

            A("G-08", "الحذف: إلى سلة Drive وسلة ويندوز لا حذف نهائي؛ وتعديل في جهة يغلب حذفًا في الأخرى؛ والحذف الكثير ينتظر الموافقة", () =>
            {
                string f1 = Path.Combine(A1.LocalRoot, "مسار - مكتبتي", "دفاتري", "د0.json");
                File.Delete(f1);
                Wait(() => A1.SyncAsync(CancellationToken.None));
                var trashed = fake.Files.Values.FirstOrDefault(f => f.Name == "د0.json");
                if (trashed == null || !trashed.Trashed) return "لم يذهب إلى سلة Drive";
                recycled.Clear();
                Wait(() => B1.SyncAsync(CancellationToken.None));
                if (!recycled.Any(p => p.EndsWith("د0.json"))) return "لم يُحذف من الجهاز الثاني إلى سلة ويندوز";
                // حُذف على الأول وعُدّل على الثاني قبل المزامنة: التعديل يغلب ويعود الملف
                string fa = Path.Combine(A1.LocalRoot, "مسار - مكتبتي", "دفاتري", "د1.json"), fb = Path.Combine(B1.LocalRoot, "مسار - مكتبتي", "دفاتري", "د1.json");
                File.Delete(fa); Touch(fb, "{\"edited\":true}");
                Wait(() => B1.SyncAsync(CancellationToken.None));
                Wait(() => A1.SyncAsync(CancellationToken.None));
                if (!File.Exists(fa) || File.ReadAllText(fa) != "{\"edited\":true}") return "الحذف غلب التعديل";
                // حذف كثير دفعة واحدة: لا شيء يُحذف حتى الموافقة
                var many = Directory.GetFiles(Path.Combine(A1.LocalRoot, "مسار - مكتبتي", "دفاتري")).Take(11).ToList();
                foreach (string f in many) File.Delete(f);
                var held = Wait(() => A1.SyncAsync(CancellationToken.None));
                if (held.HeldDeletions != many.Count || held.TrashedRemote != 0) return "الحذف الكثير لم يُوقف: " + held;
                var go = Wait(() => A1.SyncAsync(CancellationToken.None, null, allowMassDelete: true));
                return go.TrashedRemote == many.Count ? null : "بعد الموافقة: " + go;
            });

            A("G-09", "رفع ملف كبير ينقطع في منتصفه يكمل من حيث توقف (ولو بعد إعادة تشغيل)، والملف في Drive مطابق", () =>
            {
                GoogleDrive.ChunkSize = 256 * 1024;
                string big = Path.Combine(A1.LocalRoot, "مسار - مكتبتي", "تسجيلاتي", "كبير.bin");
                Directory.CreateDirectory(Path.GetDirectoryName(big)!);
                var bytes = new byte[6 * 1024 * 1024 + 12345]; new Random(7).NextBytes(bytes); File.WriteAllBytes(big, bytes);
                fake.FailUploadAfter = 3 * 1024 * 1024;
                long before = fake.UploadedBytes;
                var r = Wait(() => A1.SyncAsync(CancellationToken.None));
                var f = fake.Files.Values.FirstOrDefault(x => x.Name == "كبير.bin" && !x.Trashed);
                if (f == null || Convert.ToHexString(MD5.HashData(f.Data)) != Convert.ToHexString(MD5.HashData(bytes))) return "الملف في Drive غير مطابق: " + r;
                long sent = fake.UploadedBytes - before;
                if (sent > bytes.Length + 2 * GoogleDrive.ChunkSize) return $"أُعيد الرفع من البداية: أُرسل {sent} من {bytes.Length}";
                // جلسة محفوظة: برنامج أُغلق في منتصف رفع ثم فُتح (حالة جديدة من الملف نفسه)
                var bytes2 = new byte[6 * 1024 * 1024 + 777]; new Random(8).NextBytes(bytes2); File.WriteAllBytes(big, bytes2);   // أكبر من 5 ميجابايت: جلسة رفع لا رفع بطلب واحد
                fake.FailUploadAfter = 2 * 1024 * 1024; fake.OfflineOnUploadFailure = true;
                try { Wait(() => A1.SyncAsync(CancellationToken.None)); } catch { }
                finally { fake.Offline = false; fake.OfflineOnUploadFailure = false; }
                if (fake.Files.Values.First(x => x.Name == "كبير.bin" && !x.Trashed).Data.Length != bytes.Length || Md5(big) == Convert.ToHexString(MD5.HashData(fake.Files.Values.First(x => x.Name == "كبير.bin").Data)).ToLowerInvariant()) return "الانقطاع لم يحدث في منتصف الرفع";
                long beforeRestart = fake.UploadedBytes;
                var A2 = Device("جهاز1");   // إعادة تشغيل: الحالة تُقرأ من ملفها
                Wait(() => A2.SyncAsync(CancellationToken.None));
                long afterRestart = fake.UploadedBytes - beforeRestart;
                if (afterRestart > bytes2.Length - 1024 * 1024) return $"بعد إعادة التشغيل أُعيد الرفع من البداية: {afterRestart} من {bytes2.Length}";
                f = fake.Files.Values.First(x => x.Name == "كبير.bin" && !x.Trashed);
                return Convert.ToHexString(MD5.HashData(f.Data)) == Convert.ToHexString(MD5.HashData(bytes2)) ? null : "بعد إعادة التشغيل الملف غير مطابق";
            });

            A("G-10", "تنزيل ينقطع في منتصفه يكمل من حيث توقف، والملف مطابق، ولا تبقى أجزاء مؤقتة", () =>
            {
                string big = Path.Combine(A1.LocalRoot, "مسار - مكتبتي", "تسجيلاتي", "كبير.bin");
                fake.FailDownloadAfter = 1024 * 1024;
                fake.DownloadFrom.Clear();
                var r = Wait(() => B1.SyncAsync(CancellationToken.None));
                if (!fake.DownloadFrom.Any(x => x > 0)) return "بعد الانقطاع بدأ التنزيل من أوله: " + string.Join(",", fake.DownloadFrom);
                string got = Path.Combine(B1.LocalRoot, "مسار - مكتبتي", "تسجيلاتي", "كبير.bin");
                if (!File.Exists(got) || Md5(got) != Md5(big)) return "التنزيل غير مطابق: " + r;
                var leftovers = Directory.GetFiles(B1.LocalRoot, "*.masar-*", SearchOption.AllDirectories);
                return leftovers.Length == 0 ? null : "بقيت ملفات مؤقتة: " + string.Join(", ", leftovers.Select(Path.GetFileName));
            });

            A("G-11", "دورة مرفوعة: لا تنزل كلها على الجهاز الآخر بل الفيديو عند طلبه، وحذف نسخته المحلية لا يحذفه من Drive", () =>
            {
                string rel = "مسار - مكتبتي/" + DriveMirror.UploadedCoursesFolder + "/دورة/درس.wav";
                string onA = Path.Combine(A1.LocalRoot, rel.Replace('/', '\\'));
                Directory.CreateDirectory(Path.GetDirectoryName(onA)!); WriteToneWav(onA, 1);
                Wait(() => A1.SyncAsync(CancellationToken.None));
                Wait(() => B1.SyncAsync(CancellationToken.None));
                string onB = Path.Combine(B1.LocalRoot, rel.Replace('/', '\\'));
                if (File.Exists(onB)) return "نزلت الدورة كلها";
                if (!B1.RemoteOnly.ContainsKey(rel)) return "الفيديو غير معروف كمتاح في Drive";
                if (!Wait(() => B1.DownloadLazyAsync(rel, CancellationToken.None)) || !File.Exists(onB) || Md5(onB) != Md5(onA)) return "لم ينزل عند الطلب";
                File.Delete(onB);
                Wait(() => B1.SyncAsync(CancellationToken.None));
                var f = fake.Files.Values.First(x => x.Name == "درس.wav");
                return !f.Trashed && B1.RemoteOnly.ContainsKey(rel) ? null : "حذف النسخة المحلية حذفه من Drive";
            });

            A("G-12", "الملفات المؤقتة (أجزاء تنزيل، أقفال Office، tmp) لا تُرفع", () =>
            {
                string d = Path.Combine(A1.LocalRoot, "مسار - مكتبتي");
                Touch(Path.Combine(d, "~$عرض.pptx"), "lock"); Touch(Path.Combine(d, "x.tmp"), "t"); Touch(Path.Combine(d, "y.masar-part"), "p");
                Wait(() => A1.SyncAsync(CancellationToken.None));
                var bad = fake.Files.Values.Where(f => f.Name is "~$عرض.pptx" or "x.tmp" or "y.masar-part").Select(f => f.Name).ToList();
                return bad.Count == 0 ? null : "رُفع: " + string.Join(", ", bad);
            });

            A("G-13", "نسخ مجلد مكتبة إلى مكان آخر (مكتبة الحصص إلى الحساب): الأصل كما هو، ومسارات النسخة تشير إلى داخلها", () =>
            {
                string src = Path.Combine(dir, "حصص محلية", "حصصي"), dst = Path.Combine(dir, "حصص الحساب", "حصصي");
                string board = Path.Combine(src, "سبوراتي", "س.json"); Touch(board, "{}");
                string lf = Path.Combine(src, "حصصي" + Storage.LibraryExtension);
                var lib = new CourseLibrary { Name = "حصصي" }; lib.Books.Add(new Book { Title = "س", Path = board, LocalPath = board });
                Storage.SaveLibrary(lf, lib);
                string before = File.ReadAllText(lf);
                string target = LibraryPackage.CopyLibraryFolder(lf, dst);
                if (File.ReadAllText(lf) != before || !File.Exists(board)) return "الأصل تغيّر";
                var copy = Storage.LoadLibrary(target);
                return SamePath(copy.Books[0].Path, Path.Combine(dst, "سبوراتي", "س.json")) && File.Exists(copy.Books[0].Path) ? null : "مسار النسخة: " + copy.Books[0].Path;
            });

            A("G-17", "«ابحث عن الملفات غير الموجودة»: مسارات من جهاز آخر تُوجد باسمها، والاسم المكرر يُحسم بالمجلدات أو يُترك بلا تخمين، والمسار المكتوب لا يتغير", () =>
            {
                string home = Path.Combine(dir, "قرص آخر");
                string v1 = Path.Combine(home, "دورات", "بايثون", "الأسبوع 1", "مقدمة.wav"); Directory.CreateDirectory(Path.GetDirectoryName(v1)!); WriteToneWav(v1, 1);
                string v2a = Path.Combine(home, "دورات", "بايثون", "الأسبوع 2", "تمرين.wav"); Directory.CreateDirectory(Path.GetDirectoryName(v2a)!); WriteToneWav(v2a, 1);
                string v2b = Path.Combine(home, "نسخ قديمة", "تمرين.wav"); Directory.CreateDirectory(Path.GetDirectoryName(v2b)!); WriteToneWav(v2b, 1);
                string d1 = Path.Combine(home, "أ", "نفس.wav"), d2 = Path.Combine(home, "ب", "نفس.wav");
                foreach (string f in new[] { d1, d2 }) { Directory.CreateDirectory(Path.GetDirectoryName(f)!); WriteToneWav(f, 1); }
                string book = Path.Combine(home, "كتب", "مرجع.pdf"); Touch(book, "%PDF-1.4 x");
                var lib = new CourseLibrary { Name = "بحث" };
                lib.Courses.Add(new Course { Name = "بايثون", Groups = { new LectureGroup { Name = "م", Videos = {
                    new VideoItem { Path = @"Z:\Users\other\دورات\بايثون\الأسبوع 1\مقدمة.wav", Title = "مقدمة" },
                    new VideoItem { Path = @"Z:\Users\other\دورات\بايثون\الأسبوع 2\تمرين.wav", Title = "تمرين" },
                    new VideoItem { Path = @"Z:\x\ج\نفس.wav", Title = "نفس" },
                    new VideoItem { Path = @"Z:\x\غائب.wav", Title = "غائب" } } } } });
                lib.Books.Add(new Book { Title = "مرجع", Path = @"Z:\Users\other\Desktop\مرجع.pdf" });
                string lf = Path.Combine(dir, "بحث", "بحث" + Storage.LibraryExtension);
                Storage.SaveLibrary(lf, lib);
                if (!RunTask(() => SwitchLibraryQuietAsync(lf, remember: false))) return "لم تُفتح";
                MissingResult? r = null;
                if (!RunTask(async () => r = await FindMissingFilesAsync(home)) || r == null) return "البحث لم يكتمل";
                var vs = _library.AllVideos.ToDictionary(v => v.Title);
                if (r.Missing != 5 || r.Found != 3) return $"النتيجة: {r.Found}/{r.Missing}";
                if (!SamePath(vs["مقدمة"].LocalPath, v1) || !SamePath(vs["تمرين"].LocalPath, v2a) || !SamePath(_library.Books[0].LocalPath, book)) return "اختيار خاطئ";
                if (!r.Ambiguous.SequenceEqual(new[] { "نفس" }) || !r.NotFound.SequenceEqual(new[] { "غائب" })) return "غير المحسوم/غير الموجود: " + string.Join(",", r.Ambiguous) + " / " + string.Join(",", r.NotFound);
                if (!vs["مقدمة"].Path.StartsWith("Z:")) return "تغيّر المسار المكتوب";
                // بعد إعادة الفتح: التحويل المسجّل يكفي
                if (!RunTask(() => SwitchLibraryQuietAsync(lf, remember: false))) return "إعادة الفتح";
                bool ok = SamePath(_library.AllVideos.First(v => v.Title == "مقدمة").LocalPath, v1);
                _settings.PathMappings.RemoveAll(m => m.From.StartsWith("Z:"));
                return ok ? null : "لم يبقَ بعد إعادة الفتح";
            });

            // ---------- داخل البرنامج ----------
            OpenBrowserForTest = url =>
            {
                var q = GoogleAuth.Query(url);
                _ = Task.Run(async () => { using var h = new HttpClient(); await h.GetStringAsync($"{q["redirect_uri"]}/?code=good-code&state={Uri.EscapeDataString(q["state"])}"); });
            };
            SmokeDeviceIntervalMs = 30;
            SmokeLibraryChoice = -1;   // «اختر مكتبتك» لا تظهر نافذة في الفحص: لا اختيار إلا حيث يحدده الفحص
            SmokePin = "1234";
            string cacheRoot = Path.Combine(dir, "ذاكرة مؤقتة");
            SharedCacheRootForTest = cacheRoot;
            var savedAccount = _settings.Account;
            string? lastBefore = _settings.LastLibraryPath;

            A("G-14", "من داخل البرنامج: الدخول، ونقل المكتبة إلى الحساب، والكتاب من خارج الحساب يُنسخ إليه، والكل في Drive، و«مكتباتك» تعرضها، والخروج لا يلغي الإذن عند Google (فلا تخرج أجهزته الأخرى) ويبقي الملفات", () =>
            {
                _settings.Account = null;
                Dialogs.SmokeAnswer = false;   // ليس جهازًا مشتركًا
                bool ok = false;
                if (!RunTask(async () => ok = await SignInAsync(device: false)) || !ok || Account == null) return "لم يكتمل الدخول";
                if (Account.Email != fake.Email || Account.SharedDevice || Account.RefreshTokenProtected.Contains(fake.RefreshTokens.Last())) return "بيانات الحساب أو حفظ الرمز";
                if (OperatingSystem.IsWindows() && !Account.RefreshTokenProtected.StartsWith("dpapi:")) return "رمز الدخول غير مشفّر";
                if (Storage.Serialize(_library).Contains("ref-")) return "رمز في المكتبة";
                string acctRoot = AccountRoot!;
                if (!SamePath(Path.GetDirectoryName(TeachingLibraryPath)!, Path.Combine(acctRoot, TeachingName))) return "مكتبة الحصص ليست في الحساب";
                // مكتبة محلية فيها كتاب من سطح المكتب
                string d = Path.Combine(dir, "محلية"); Directory.CreateDirectory(d);
                string book = Path.Combine(dir, "سطح المكتب", "كتاب.pdf"); Touch(book, "%PDF-1.4 test");
                var lib = new CourseLibrary { Name = "دراستي" }; lib.Books.Add(new Book { Title = "كتاب", Path = book, LocalPath = book });
                string lf = Path.Combine(d, "مسار - دراستي", "دراستي" + Storage.LibraryExtension);
                Storage.SaveLibrary(lf, lib);
                if (!RunTask(() => SwitchLibraryQuietAsync(lf, remember: true))) return "لم تُفتح المكتبة المحلية";
                Dialogs.SmokeAnswer = true;
                MoveLibraryToAccount();
                string inAcct = Path.Combine(acctRoot, "مسار - دراستي", "دراستي" + Storage.LibraryExtension);
                if (!SamePath(_libraryPath, inAcct)) return "لم تُنقل: " + _libraryPath;
                DriveMirror.Report? rep = null;
                if (!RunTask(async () => rep = await SyncNowAsync(user: true)) || rep == null || rep.Errors.Count > 0) return "المزامنة: " + rep;
                string copied = Path.Combine(acctRoot, "مسار - دراستي", "ملفات الكتب", "كتاب.pdf");
                if (!File.Exists(copied) || !SamePath(_library.Books[0].LocalPath, copied) || !File.Exists(book)) return "الكتاب لم يُنسخ إلى الحساب (أو مُس الأصل)";
                if (fake.ByPath("مسار/مسار - دراستي/دراستي" + Storage.LibraryExtension) == null || fake.ByPath("مسار/مسار - دراستي/ملفات الكتب/كتاب.pdf") == null) return "ليس في Drive";
                if (!_settings.RecentFiles.Any(f => SamePath(f, inAcct))) return "لا تظهر في «مكتباتك»";
                string rt = fake.RefreshTokens.Last();
                int revokesBefore = fake.Revokes;
                Dialogs.SmokeAnswer = true;
                if (!RunTask(() => SignOutAsync(wipe: false))) return "الخروج لم يكتمل";
                if (Account != null) return "الخروج لم يكتمل";
                if (!fake.RefreshTokens.Contains(rt) || fake.Revokes > revokesBefore) return "الخروج ألغى الإذن عند Google (يُخرج كل أجهزة المستخدم)";
                return File.Exists(inAcct) ? null : "الخروج من جهاز شخصي مسح الملفات";
            });

            A("G-15", "جهاز مشترك (دخول بكود، والنافذة فيها رمز QR والكود): الخروج يرفع ثم يمسح ملفات الحساب من الجهاز وجلسات المنصات؛ وبعد ساعة ونصف بلا استخدام يخرج وحده", () =>
            {
                fake.DevicePendingPolls = 5;
                Size? qrSize = null; string? codeShown = null;
                DeviceDialogForTest = (f, img) =>
                {
                    qrSize = img.Size;
                    f.Shown += (_, _) =>
                    {
                        codeShown = AllControls(f).OfType<Label>().FirstOrDefault(l => l.Text == "ABCD-EFGH")?.Text;
                        SaveSmokeShot(f, "google-device-signin");
                    };
                };
                bool ok = false;
                try { if (!RunTask(async () => ok = await SignInAsync(device: true)) || !ok || Account is not { SharedDevice: true, Device: true }) return "لم يكتمل الدخول بالكود"; }
                finally { DeviceDialogForTest = null; }
                if (qrSize is not { } qs || qs.Width != qs.Height || qs.Width < 25 * 8) return "رمز QR غير موجود أو غير مربع: " + qrSize;
                if (codeShown == null) return "الكود لا يظهر في النافذة";
                string acctRoot = AccountRoot!;
                if (!File.Exists(Path.Combine(acctRoot, "مسار - دراستي", "دراستي" + Storage.LibraryExtension))) return "مكتبات الحساب لم تنزل على الشاشة";
                string note = Path.Combine(acctRoot, "مسار - دراستي", "دفاتري", "من الفصل.json"); Touch(note, "{\"class\":1}");
                string state = AccountStateFile(Account);
                Dialogs.SmokeAnswer = true;
                if (!RunTask(() => SignOutAsync())) return "الخروج لم يكتمل";
                if (Directory.Exists(acctRoot) || File.Exists(state)) return "ملفات الحساب بقيت على الجهاز المشترك";
                if (fake.ByPath("مسار/مسار - دراستي/دفاتري/من الفصل.json") == null) return "ما كُتب في الفصل لم يُرفع قبل المسح";
                if (_settings.RecentFiles.Any(f => f.StartsWith(acctRoot, StringComparison.OrdinalIgnoreCase))) return "مكتبات الحساب بقيت في «مكتباتك»";
                // الخروج التلقائي بعد مدة بلا استخدام
                if (!RunTask(async () => ok = await SignInAsync(device: true)) || !ok) return "الدخول الثاني";
                IdleTimeForTest = () => TimeSpan.FromHours(2);
                try
                {
                    CheckSharedDeviceIdle();
                    if (!Until(() => Account == null, 60_000)) return "لم يخرج بعد مدة بلا استخدام";
                }
                finally { IdleTimeForTest = null; }
                return Directory.Exists(acctRoot) ? "الخروج التلقائي لم يمسح" : null;
            });

            A("G-19", "مستخدم لا يعرف الكمبيوتر: «ادخل بحسابك» ← «على جهازي الشخصي» ← مكتبته تُفتح وحدها؛ وبأكثر من مكتبة يختار بضغطة؛ ولا «مزامنة» ولا «فتح ملف»", () =>
            {
                if (Account != null && !RunTask(() => SignOutAsync(wipe: false, quiet: true))) return "خروج سابق";
                if (!RunTask(() => SwitchLibraryQuietAsync(null, remember: false))) return "إغلاق المكتبة";
                RefreshHome();
                if (!AllControls(_welcome).OfType<ActionTile>().Any(t => t.Title == "ادخل بحسابك (Google)")) return "الشاشة الرئيسية بلا «ادخل بحسابك»";
                // الحساب فيه أكثر من مكتبة (من الفحوص السابقة): «اختر مكتبتك» ← الأولى
                SmokeSharedChoice = false;
                bool ok = false;
                SmokeLibraryChoice = 0;
                if (!RunTask(async () => ok = await SignInChooserAsync()) || !ok || Account is not { SharedDevice: false }) return "الدخول من «ادخل بحسابك»";
                var libs = AccountLibraries();
                if (libs.Count < 2) return "المتوقع مكتبتان في الحساب: " + libs.Count;
                if (!HasLibrary || !SamePath(_libraryPath, libs[0])) return "لم تُفتح المكتبة المختارة: " + _libraryPath;
                RefreshHome();
                // «افتح مكتبتي من حسابي» في الشاشة الرئيسية بعد إغلاق المكتبة
                if (!RunTask(() => SwitchLibraryQuietAsync(null, remember: false))) return "إغلاق";
                RefreshHome();
                var tile = AllControls(_welcome).OfType<ActionTile>().FirstOrDefault(t => t.Title == "افتح مكتبتي من حسابي");
                SmokeSharedChoice = null; SmokeLibraryChoice = -1;
                Dialogs.SmokeAnswer = true;
                if (!RunTask(() => SignOutAsync(wipe: true)) || Account != null) return "الخروج بعد الفحص";   // الفحوص التالية تبدأ بلا حساب
                return tile == null ? "الشاشة الرئيسية بلا «افتح مكتبتي من حسابي» وأنت داخل" : null;
            });

            bool SignInPersonal()
            {
                bool ok = false;
                SmokeLibraryChoice = -1;
                return RunTask(async () => ok = await SignInAsync(device: false, sharedChoice: false)) && ok && Account != null;
            }
            bool SignOutClean() { Dialogs.SmokeAnswer = true; return Account == null || RunTask(() => SignOutAsync(wipe: true, quiet: true)) && Account == null; }

            A("G-20", "الدخول ينتهي (أُلغي الإذن من جهاز آخر أو من Google): رسالة واحدة ولا محاولات كل دقيقتين؛ و«تسجيل الدخول» في الرسالة يدخل بالحساب نفسه بلا خروج ولا مسح", () =>
            {
                if (!SignInPersonal()) return "الدخول";
                string acctRoot = AccountRoot!;
                fake.RefreshTokens.Clear(); fake.ExpireAccess(); _accessToken = null;   // أُلغي الإذن في مكان آخر
                RunTask(() => SyncNowAsync(user: false));
                if (!_authExpired) return "لم يُعرف أن الدخول انتهى";
                int req = fake.Requests;
                _syncDueUtc = DateTime.MinValue;
                for (int i = 0; i < 3; i++) { if (!RunTask(() => SyncNowAsync(user: false))) return "مزامنة"; }
                if (fake.Requests != req) return $"محاولات مزامنة بعد انتهاء الدخول: {fake.Requests - req} طلب";
                if (!Directory.Exists(acctRoot)) return "انتهاء الدخول مسح الملفات";
                // زر «تسجيل الدخول» في الرسالة
                bool ok = false;
                if (!RunTask(async () => ok = await SignInAsync(device: false)) || !ok) return "إعادة الدخول رُفضت (طُلب الخروج أولًا؟)";
                if (_authExpired || Account == null || !Directory.Exists(acctRoot)) return "بعد إعادة الدخول";
                DriveMirror.Report? rep = null;
                if (!RunTask(async () => rep = await SyncNowAsync(user: false)) || rep == null || rep.Errors.Count > 0) return "المزامنة بعد إعادة الدخول";
                return SignOutClean() ? null : "الخروج";
            });

            A("G-21", "مكتبة الحساب تُفتح من مكان آخر (مجلد «مسار» في Google Drive للكمبيوتر أو نسختها القديمة): تُفتح نسخة الحساب؛ ومكتبة أخرى بالاسم نفسه لا تُمس", () =>
            {
                if (!SignInPersonal()) return "الدخول";
                string acct = AccountLibraries().FirstOrDefault(l => Path.GetFileName(Path.GetDirectoryName(l)!) == "مسار - دراستي") ?? "";
                if (acct.Length == 0) return "لا مكتبة «دراستي» في الحساب";
                string g = Path.Combine(dir, "G", "My Drive", DriveMirror.RootName, "مسار - دراستي", "دراستي" + Storage.LibraryExtension);
                Directory.CreateDirectory(Path.GetDirectoryName(g)!); File.Copy(acct, g, overwrite: true);
                if (!RunTask(() => SwitchLibraryQuietAsync(g, remember: true))) return "فتح";
                if (!SamePath(_libraryPath, acct)) return "لم تُفتح نسخة الحساب: " + _libraryPath;
                if (_settings.RecentFiles.Any(f => SamePath(f, g))) return "النسخة الأخرى بقيت في «مكتباتك»";
                string other = Path.Combine(dir, "قرص آخر", DriveMirror.RootName, "مسار - دراستي", "دراستي" + Storage.LibraryExtension);
                var lib = new CourseLibrary { Name = "دراستي" }; lib.Courses.Add(new Course { Name = "مختلفة" });
                Storage.SaveLibrary(other, lib);
                if (!RunTask(() => SwitchLibraryQuietAsync(other, remember: false))) return "فتح الأخرى";
                if (!SamePath(_libraryPath, other)) return "مكتبة مختلفة بالاسم نفسه حُوّلت إلى الحساب";
                _settings.RecentFiles.Add(g);   // لـ G-22: نسخة سحابية في «مكتباتك» لا تُنقل
                return null;
            });

            A("G-22", "«رتّب مكتباتي»: الأصل القديم على الجهاز يُنقل إلى الأرشيف (لا حذف)، ونسخة Google Drive لا تُمس، والسبورات الفارغة المكررة تُجمع إلا المذكورة في حصة أو المكتوب فيها", () =>
            {
                if (Account == null && !SignInPersonal()) return "الدخول";
                string acctTeach = Path.Combine(AccountRoot!, TeachingName);
                string oldTeach = Path.Combine(Storage.DocsRoot, TeachingName);
                string acctTeachLib = Path.Combine(acctTeach, TeachingName + Storage.LibraryExtension);
                if (!File.Exists(acctTeachLib))
                {
                    var t = new CourseLibrary { Name = TeachingName };
                    t.Courses.Add(new Course { Name = TeachingName });
                    Storage.SaveLibrary(acctTeachLib, t);
                }
                // الأصل القديم على الجهاز (قبل الحساب): نسخة من المكتبة نفسها
                Directory.CreateDirectory(oldTeach);
                File.Copy(acctTeachLib, Path.Combine(oldTeach, TeachingName + Storage.LibraryExtension), overwrite: true);
                string acct = AccountLibraries().First(l => Path.GetFileName(Path.GetDirectoryName(l)!) == "مسار - دراستي");
                if (!RunTask(() => SwitchLibraryQuietAsync(acct, remember: false))) return "فتح";
                var bs = Enumerable.Range(0, 4).Select(_ => CreateBoardBook("سبورة مكررة", 0, 0, 0, null, null)).ToList();
                File.WriteAllText(bs[3].LocalPath, File.ReadAllText(bs[3].LocalPath).Replace("\"pages\"", "\"items\":[1],\"pages\""));   // مكتوب فيها
                _library.Sessions.Add(new StudySession { Name = "حصة", BoardId = bs[1].Id });   // مذكورة في حصة
                SaveLibrary();
                var plan = BuildTidyPlan();
                if (!plan.OldFolders.Any(f => SamePath(f, oldTeach))) return "الأصل القديم لـ «حصصي» ليس في الخطة";
                if (plan.OldFolders.Any(InCloudFolder)) return "نسخة Google Drive في الخطة: " + string.Join(", ", plan.OldFolders);
                var ids = plan.EmptyDuplicateBoards.Select(b => b.Id).ToHashSet();
                if (!ids.SetEquals(new[] { bs[0].Id, bs[2].Id })) return "السبورات المختارة: " + string.Join(",", plan.EmptyDuplicateBoards.Select(b => bs.IndexOf(b)));
                var (folders, boards, failed) = ApplyTidy(plan);
                if (failed.Count > 0) return "فشل: " + string.Join(" | ", failed);
                string archived = Directory.GetDirectories(Path.Combine(Storage.DocsRoot, ArchiveFolderName)).Select(d => Path.Combine(d, TeachingName)).FirstOrDefault(Directory.Exists) ?? "";
                if (Directory.Exists(oldTeach) || archived.Length == 0 || !File.Exists(Path.Combine(archived, TeachingName + Storage.LibraryExtension))) return "الأصل القديم لم يُنقل إلى الأرشيف";
                if (!File.Exists(Path.Combine(dir, "G", "My Drive", DriveMirror.RootName, "مسار - دراستي", "دراستي" + Storage.LibraryExtension))) return "مُست نسخة Google Drive";
                if (_library.Books.Contains(bs[0]) || _library.Books.Contains(bs[2]) || !_library.Books.Contains(bs[1]) || !_library.Books.Contains(bs[3])) return "السبورات بعد الترتيب";
                if (File.Exists(bs[0].LocalPath) || !File.Exists(bs[1].LocalPath)) return "ملفات السبورات";
                _settings.RecentFiles.RemoveAll(f => f.StartsWith(dir, StringComparison.OrdinalIgnoreCase));
                return SignOutClean() ? null : "الخروج";
            });

            bool SignInShared()
            {
                bool ok = false;
                fake.DevicePendingPolls = 1;
                SmokeLibraryChoice = -1;
                return RunTask(async () => ok = await SignInAsync(device: true)) && ok && Account is { SharedDevice: true };
            }

            A("G-23", "الجهاز المشترك: رمز الدخول في الذاكرة فقط (لا في ملف الإعدادات)؛ والجهاز الشخصي مشفّر على القرص", () =>
            {
                if (Account != null && !SignOutClean()) return "خروج سابق";
                if (!SignInShared()) return "الدخول";
                string json = JsonSerializer.Serialize(_settings, Storage.JsonOptions);
                if (Account!.RefreshTokenProtected.Length > 0 || fake.RefreshTokens.Any(json.Contains)) return "رمز الجهاز المشترك مكتوب في الإعدادات";
                if (Account.RefreshToken.Length == 0) return "الرمز ليس في الذاكرة";
                DriveMirror.Report? rep = null;
                if (!RunTask(async () => rep = await SyncNowAsync(user: false)) || rep == null) return "المزامنة بالرمز من الذاكرة";
                return SignOutClean() ? null : "الخروج";
            });

            A("G-24", "جلسة مشتركة لم تُغلق (انطفأ الجهاز): عند التشغيل التالي تُمسح قبل أي استخدام — الملفات والذاكرة المؤقتة، وإعدادات الجلسة تعود كما كانت، والسجل بلا البريد", () =>
            {
                string before = _settings.MoodleLastSite ?? "";
                if (!SignInShared()) return "الدخول";
                var a = Account!;
                string acctRoot = AccountRoot!;
                _settings.MoodleLastSite = "https://جلسة-المعلم.example";   // شيء غيّره المعلم أثناء الجلسة
                Touch(Path.Combine(cacheRoot, "offline", "فيديو المعلم.mp4"), "x");
                Touch(Path.Combine(cacheRoot, "book-text", "كتاب.txt"), "x");
                Log.Info("audit: " + a.Email + " " + acctRoot);
                SaveSettings();
                // «انطفأ الجهاز»: الحساب في الإعدادات بلا رمز (كان في الذاكرة)
                a.MemoryToken = null; _mirror = null; _accessToken = null;
                if (!LeftoverSharedSession) return "لم تُعرف الجلسة السابقة";
                SmokeRecoveryOwner = false;
                if (!RunTask(RecoverLeftoverSharedSessionAsync)) return "المعالجة";
                SmokeRecoveryOwner = null;
                if (Account != null || Directory.Exists(acctRoot)) return "ملفات الجلسة بقيت";
                if (Directory.Exists(Path.Combine(cacheRoot, "offline")) || Directory.Exists(Path.Combine(cacheRoot, "book-text"))) return "الذاكرة المؤقتة بقيت";
                if ((_settings.MoodleLastSite ?? "") != before) return "إعدادات الجلسة لم تعد كما كانت: " + _settings.MoodleLastSite;
                string logs = string.Join("\n", Directory.GetFiles(Path.Combine(Storage.AppDataDir, "logs"), "*.log").Select(File.ReadAllText));
                return logs.Contains(a.Email, StringComparison.OrdinalIgnoreCase) || logs.Contains(acctRoot, StringComparison.OrdinalIgnoreCase) ? "البريد أو مسار المجلد بقي في السجل" : null;
            });

            A("G-25", "جلسة لم تُغلق وصاحبها حاضر: يدخل بالحساب نفسه من هاتفه، فيُرفع ما كتبه بعد آخر رفع ثم يُمسح، ولا تُفتح مكتباته", () =>
            {
                if (!SignInShared()) return "الدخول";
                var a = Account!;
                string acctRoot = AccountRoot!;
                string note = Path.Combine(acctRoot, "مسار - دراستي", "دفاتري", "قبل الانطفاء.json"); Touch(note, "{\"x\":1}");
                a.MemoryToken = null; _mirror = null; _accessToken = null;
                if (!RunTask(() => SwitchLibraryQuietAsync(libPath, remember: false))) return "مكتبة الفحص";
                SmokeRecoveryOwner = true;
                if (!RunTask(RecoverLeftoverSharedSessionAsync)) return "المعالجة";
                SmokeRecoveryOwner = null;
                if (fake.ByPath("مسار/مسار - دراستي/دفاتري/قبل الانطفاء.json") == null) return "لم يُرفع ما كُتب قبل الانطفاء";
                if (Account != null || Directory.Exists(acctRoot)) return "لم يُمسح بعد الرفع";
                return SamePath(_libraryPath, libPath) ? null : "فُتحت مكتبة من الجلسة: " + _libraryPath;
            });

            A("G-26", "القفل بالرقم السري: بعد 5 دقائق بلا استخدام يُقفل ويخفي النوافذ؛ الرقم الصحيح يفتح؛ 5 أخطاء = خروج ومسح", () =>
            {
                if (!SignInShared()) return "الدخول";
                string acctRoot = AccountRoot!;
                using var other = new Form { Text = "نافذة قارئ", ShowInTaskbar = false, Size = new Size(200, 120) };
                other.Show(this);
                try
                {
                    IdleTimeForTest = () => TimeSpan.FromMinutes(4);
                    CheckPinLock();
                    if (Locked) return "قُفل قبل 5 دقائق";
                    IdleTimeForTest = () => TimeSpan.FromMinutes(6);
                    CheckPinLock();
                    if (!Locked || other.Visible) return "لم يُقفل أو بقيت النافذة الأخرى ظاهرة";
                    if (TryUnlock("0000") || !Locked) return "فُتح برقم خاطئ";
                    if (!TryUnlock("1234") || Locked || !other.Visible) return "لم يُفتح بالرقم الصحيح";
                    LockNow();
                    for (int i = 0; i < PinMaxFails; i++) TryUnlock("9999");
                    if (!Until(() => Account == null, 60_000)) return "5 أخطاء لم تُخرج";
                    if (Directory.Exists(acctRoot)) return "5 أخطاء لم تمسح";
                    return Until(() => !Locked, 5000) ? null : "القفل بقي بعد الخروج";
                }
                finally { IdleTimeForTest = null; if (!other.IsDisposed) other.Close(); }
            });

            A("G-27", "الجهاز الشخصي: الخروج يسأل ويمسح نسخة الملفات إن اخترت؛ ودخول حساب بعد آخر يعرض مسح ملفات الحساب السابق", () =>
            {
                if (Account != null && !SignOutClean()) return "خروج سابق";
                string otherAcct = Path.Combine(Storage.DocsRoot, "حساب Google - someone@example.com");
                Touch(Path.Combine(otherAcct, "مسار - س", "س.lpl"), "{}");
                Dialogs.SmokeAnswer = true;
                if (!SignInPersonal()) return "الدخول";
                if (Directory.Exists(otherAcct)) return "ملفات الحساب الآخر بقيت بعد الموافقة";
                string acctRoot = AccountRoot!;
                Dialogs.SmokeAnswer = true;
                if (!RunTask(() => SignOutAsync())) return "الخروج";
                return Account == null && !Directory.Exists(acctRoot) ? null : "لم تُمسح الملفات رغم الاختيار";
            });

            A("G-28", "«المستندات» ممنوع الكتابة فيه: تُستعمل «مستنداتي» داخل مجلد البيانات وتبقى ثابتة؛ و«لا مكتبات» يقول إن المزامنة تعذّرت بدل أن الحساب فارغ", () =>
            {
                string box = Path.Combine(Storage.AppDataDir, "g28-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(box);
                try
                {
                    string blocker = Path.Combine(box, "Documents");
                    File.WriteAllText(blocker, "ليس مجلدًا");   // «المستندات» ملف: لا يمكن إنشاء مجلد تحته (مثل منع ويندوز)
                    string preferred = Path.Combine(blocker, "مسار"), fallback = Path.Combine(box, "مستنداتي");
                    if (Storage.ResolveDocsRoot(preferred, fallback) != fallback || !Directory.Exists(fallback) || Storage.DocsRootFallbackReason == null) return "لم يُستعمل البديل";
                    Touch(Path.Combine(fallback, "حساب Google - x", "مسار - س", "س.lpl"), "{}");
                    string okDocs = Path.Combine(box, "Docs2", "مسار");
                    if (Storage.ResolveDocsRoot(okDocs, fallback) != fallback) return "البديل فيه ملفات ولم يبق ثابتًا";
                    string emptyFallback = Path.Combine(box, "فارغ");
                    if (Storage.ResolveDocsRoot(okDocs, emptyFallback) != okDocs || Storage.DocsRootFallbackReason != null) return "المستندات تعمل ولم تُستعمل";
                    if (Directory.EnumerateFiles(okDocs).Any()) return "بقي ملف الاختبار في المستندات";
                    string was = AccountStatus;
                    var rep = LastSyncReport;
                    try
                    {
                        LastSyncReport = null;
                        AccountStatus = "تعذّرت المزامنة: Could not find file 'X'";
                        string t = NoAccountLibrariesText();
                        if (!t.Contains("تعذّرت") || !t.Contains("Could not find file")) return "رسالة «لا مكتبات» لا تذكر تعذّر المزامنة: " + t;
                        AccountStatus = "متزامن ✓";
                        return NoAccountLibrariesText().StartsWith("لا توجد مكتبات", StringComparison.Ordinal) ? null : "رسالة الحساب الفارغ";
                    }
                    finally { AccountStatus = was; LastSyncReport = rep; }
                }
                finally { try { Directory.Delete(box, true); } catch { } }
            });

            A("G-29", "دمج: مكان حُذف ونُقلت كورساته على جهاز آخر ← تذهب إلى مكانها الجديد لا إلى الأب بختم أحدث؛ وترتيب الأماكن والكورسات يُؤخذ من الجهاز الأحدث تعديلًا", () =>
            {
                var t0 = DateTime.UtcNow.AddHours(-2); var t1 = t0.AddHours(1); var t2 = t1.AddMinutes(1);
                Place R() => new Place { Id = "root", Name = "Root", InfoUpdatedUtc = t0 };
                Place X() => new Place { Id = "old", Name = "Old", ParentId = "root", InfoUpdatedUtc = t0 };
                Place Y() => new Place { Id = "new", Name = "New", InfoUpdatedUtc = t1 };
                var local = new CourseLibrary { Places = new() { R(), X() } };
                local.Courses.Add(new Course { Id = "c1", Name = "C", PlaceId = "old", InfoUpdatedUtc = t0 });
                var remote = new CourseLibrary { Places = new() { R(), Y() } };
                remote.Courses.Add(new Course { Id = "c1", Name = "C", PlaceId = "new", InfoUpdatedUtc = t2 });
                remote.Deleted["p:old"] = t1;
                LibrarySync.Merge(local, remote);
                var c = local.Courses.Single();
                if (local.Places.Any(p => p.Id == "old")) return "المكان المحذوف بقي";
                if (c.PlaceId != "new") return $"الكورس في «{c.PlaceId}» لا في المكان الجديد";
                // والعكس: حذف بلا نقل هناك ← الكورس إلى الأب كما كان
                var l2 = new CourseLibrary { Places = new() { R(), X() } };
                l2.Courses.Add(new Course { Id = "c2", Name = "D", PlaceId = "old", InfoUpdatedUtc = t0 });
                var r2 = new CourseLibrary { Places = new() { R() } };
                r2.Courses.Add(new Course { Id = "c2", Name = "D", PlaceId = "root", InfoUpdatedUtc = t1 });
                r2.Deleted["p:old"] = t1;
                LibrarySync.Merge(l2, r2);
                if (l2.Courses.Single().PlaceId != "root") return "حذف بلا نقل: الكورس لم يذهب إلى الأب";
                // الترتيب: الجهاز الأحدث تعديلًا يفرض ترتيب الأماكن والكورسات، والقديم لا يغيّر ترتيب الأحدث
                Place Pl(string i, DateTime at) => new Place { Id = i, Name = i, InfoUpdatedUtc = at };
                Course Co(string i, DateTime at) => new Course { Id = i, Name = i, InfoUpdatedUtc = at };
                var l3 = new CourseLibrary { Places = new() { Pl("a", t0), Pl("e", t0), Pl("b", t0), Pl("only-here", t0) } };
                l3.Courses.AddRange(new[] { Co("c3", t0), Co("c1", t0), Co("c2", t0) });
                var r3 = new CourseLibrary { Places = new() { Pl("a", t2), Pl("b", t2), Pl("e", t2) } };
                r3.Courses.AddRange(new[] { Co("c1", t2), Co("c2", t2), Co("c3", t2) });
                LibrarySync.Merge(l3, r3);
                string po = string.Join(",", l3.Places.Select(p => p.Id)), co = string.Join(",", l3.Courses.Select(c => c.Id));
                if (po != "a,b,e,only-here" || co != "c1,c2,c3") return $"الترتيب لم يُؤخذ من الأحدث: {po} | {co}";
                var old4 = new CourseLibrary { Places = new() { Pl("e", t0), Pl("a", t0), Pl("b", t0) } };
                LibrarySync.Merge(r3, old4);
                po = string.Join(",", r3.Places.Select(p => p.Id));
                return po == "a,b,e" ? null : "النسخة الأقدم غيّرت ترتيب الأحدث: " + po;
            });

            A("G-18", "جهاز مشترك بلا إنترنت عند الخروج التلقائي: لا يُمسح ما لم يُرفع؛ ويكتمل الخروج والمسح عند عودة الإنترنت", () =>
            {
                if (Account != null && !SignOutClean()) return "خروج من فحص سابق";
                bool ok = false;
                if (!RunTask(async () => ok = await SignInAsync(device: true)) || !ok) return "الدخول";
                string acctRoot = AccountRoot!;
                string note = Path.Combine(acctRoot, "مسار - دراستي", "دفاتري", "بلا نت.json"); Touch(note, "{\"offline\":1}");
                fake.Offline = true;
                try
                {
                    _nextAutoSignOutUtc = DateTime.MinValue;
                    IdleTimeForTest = () => TimeSpan.FromHours(2);
                    CheckSharedDeviceIdle();
                    if (!Until(() => Account?.PendingSignOut == true, 60_000)) return "لم يؤجَّل الخروج";
                    if (!File.Exists(note) || Account == null) return "مُسح ما لم يُرفع";
                }
                finally { fake.Offline = false; }
                IdleTimeForTest = () => TimeSpan.Zero;   // مستخدم عاد: الخروج المؤجَّل يكتمل رغم ذلك
                try
                {
                    _nextAutoSignOutUtc = DateTime.MinValue;
                    CheckSharedDeviceIdle();
                    if (!Until(() => Account == null, 60_000)) return "لم يكتمل الخروج بعد عودة الإنترنت";
                }
                finally { IdleTimeForTest = null; }
                if (fake.ByPath("مسار/مسار - دراستي/دفاتري/بلا نت.json") == null) return "لم يُرفع قبل المسح";
                return Directory.Exists(acctRoot) ? "لم يُمسح بعد الرفع" : null;
            });

            A("G-16", "دورة مرفوعة داخل البرنامج: الفيديو غير الموجود على هذا الجهاز ينزل من الحساب ثم يعمل", () =>
            {
                if (Account != null && !SignOutClean()) return "خروج من فحص سابق";
                Dialogs.SmokeAnswer = false;
                bool ok = false;
                if (!RunTask(async () => ok = await SignInAsync(device: false)) || !ok) return "الدخول";
                string acctRoot = AccountRoot!;
                // «جهاز آخر» رفع مكتبة فيها دورة مرفوعة
                var other = new DriveMirror(new GoogleDrive(new HttpClient(fake, false), Tok), Path.Combine(root, "جهاز آخر"), Path.Combine(root, "جهاز آخر.state.json"));
                string otherLib = Path.Combine(other.LocalRoot, "مسار - فيديو", "فيديو" + Storage.LibraryExtension);
                string otherVid = Path.Combine(other.LocalRoot, "مسار - فيديو", DriveMirror.UploadedCoursesFolder, "دورة", "درس.wav");
                Directory.CreateDirectory(Path.GetDirectoryName(otherVid)!); WriteToneWav(otherVid, 6);
                string here = Path.Combine(acctRoot, "مسار - فيديو", DriveMirror.UploadedCoursesFolder, "دورة", "درس.wav");
                var lib = new CourseLibrary { Name = "فيديو" };
                lib.Courses.Add(new Course { Name = "دورة", Groups = { new LectureGroup { Name = "م", Videos = { new VideoItem { Path = here, Title = "درس" } } } } });
                Storage.SaveLibrary(otherLib, lib);
                Wait(() => other.SyncAsync(CancellationToken.None));
                if (!RunTask(() => SyncNowAsync(user: false))) return "المزامنة";
                string libHere = Path.Combine(acctRoot, "مسار - فيديو", "فيديو" + Storage.LibraryExtension);
                if (!File.Exists(libHere) || File.Exists(here)) return "المكتبة لم تنزل أو نزلت الدورة كلها";
                if (!RunTask(() => SwitchLibraryQuietAsync(libHere, remember: false))) return "لم تُفتح";
                var g = _library.AllGroups.First(); var v = g.Videos[0];
                PlayVideo(g, v);
                if (!Until(() => File.Exists(here) && _currentVideo == v && _mp.State == LibVLCSharp.Shared.VLCState.Playing, 60_000)) return "لم ينزل ويعمل: " + _mp.State;
                StopPlaybackCore(clearCurrent: true);
                return null;
            });
        }
        finally
        {
            Dialogs.SmokeAnswer = null;
            DeviceDialogForTest = null;
            SmokeLibraryChoice = null; SmokeSharedChoice = null; SmokePin = null; SmokeRecoveryOwner = null; SharedCacheRootForTest = null;
            if (Locked) Unlock();
            OpenBrowserForTest = oldOpen;
            SmokeDeviceIntervalMs = null;
            DriveMirror.RecycleFile = oldRecycle;
            GoogleDrive.DelayForTest = oldDelay;
            GoogleDrive.ChunkSize = oldChunk;
            try { StopPlaybackCore(clearCurrent: true); } catch { }
            if (Account != null) { try { RunTask(() => SignOutAsync(wipe: false, quiet: true)); } catch { } }
            _settings.Account = null; _mirror = null; _accessToken = null;
            _settings.RecentFiles.RemoveAll(f => f.StartsWith(dir, StringComparison.OrdinalIgnoreCase) || f.StartsWith(Storage.DocsRoot, StringComparison.OrdinalIgnoreCase) && f.Contains("حساب Google"));
            _settings.LastLibraryPath = _settings.LastLibraryPath != null && _settings.LastLibraryPath.Contains("حساب Google") ? null : _settings.LastLibraryPath;
            GoogleFake.Uninstall();
            if (!SamePath(_libraryPath, libPath)) RunTask(() => SwitchLibraryQuietAsync(libPath, remember: false));
            if (_shelfMode != shelfBefore && !IsLessonLibrary) ShowShelf(shelfBefore);   // ShowShelf لا ToggleShelf: الأخيرة تخفي اللوحة بدل التبديل
            if (_split.Panel2Collapsed != panelCollapsedBefore) ToggleSidePanel();
        }
    }
}
