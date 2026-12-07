using System.Collections.Concurrent;
using System.Diagnostics;
using LecturePlayer.Data;

namespace LecturePlayer;

/// <summary>
/// فحوص قاسية للفتح والإغلاق و«فتح بواسطة» (المعرّف OC-):
/// الاتصال بالنسخة المفتوحة تحت ضغط ومن غير رد، وما يصل أثناء الإغلاق، والحفظ والملف مشغول عند برنامج آخر، وقياس مراحل الفتح.
/// كلها على أسماء وملفات خاصة بالفحص: لا تلمس «مسار» الحقيقي المفتوح على الجهاز ولا مكتبته.
/// </summary>
internal sealed partial class MainForm
{
    private void RunOpenCloseChecks(Action<string, string, Func<string?>> A, string dir)
    {
        A("OC-01", "نسخة ثانية ترسل للمفتوحة: 24 رسالة متزامنة بأسماء عربية ومسافات تصل كلها، كل واحدة في أقل من ثانية", () =>
        {
            SingleInstance.NameForTest = "masar-audit-" + Guid.NewGuid().ToString("N")[..8];
            var first = new SingleInstance();
            var second = new SingleInstance();
            try
            {
                if (!first.IsFirst) return "النسخة الأولى لم تأخذ القفل";
                if (second.IsFirst) return "النسخة الثانية أخذت القفل أيضًا";
                var got = new ConcurrentQueue<string>();
                first.Listen(list => { foreach (var p in list) got.Enqueue(p); });
                var slow = new ConcurrentBag<long>();
                var sent = new ConcurrentBag<bool>();
                var paths = Enumerable.Range(1, 24).Select(i => $@"D:\مجلد فيه مسافات\درس {i:00} — شرح.mp4").ToList();
                Parallel.ForEach(paths, new ParallelOptions { MaxDegreeOfParallelism = 8 }, p =>
                {
                    var sw = Stopwatch.StartNew();
                    sent.Add(SingleInstance.Send(new[] { p }));
                    slow.Add(sw.ElapsedMilliseconds);
                });
                var w = DateTime.UtcNow.AddSeconds(5);
                while (got.Count < paths.Count && DateTime.UtcNow < w) Thread.Sleep(20);
                if (sent.Any(ok => !ok)) return $"فشل إرسال {sent.Count(ok => !ok)} من {paths.Count}";
                var missing = paths.Except(got).ToList();
                if (missing.Count > 0) return $"لم يصل {missing.Count}: {missing[0]}";
                if (got.Count != paths.Count) return $"وصل {got.Count} بدل {paths.Count} (تكرار)";
                return slow.Max() < 1000 ? null : $"أبطأ إرسال {slow.Max()} ms";
            }
            finally { second.Dispose(); first.Dispose(); SingleInstance.NameForTest = null; }
        });

        A("OC-02", "النسخة المفتوحة لا ترد (تُغلق أو معلّقة والأنبوب مشغول): الإرسال يفشل خلال مهلته القصيرة لا بعد 15 ث، ويفتح البرنامج نفسه", () =>
        {
            SingleInstance.NameForTest = "masar-audit-busy-" + Guid.NewGuid().ToString("N")[..8];
            try
            {
                // أنبوب موجود ومكانه الوحيد مشغول باتصال آخر: كما تكون نسخة لا تستقبل
                using var server = new System.IO.Pipes.NamedPipeServerStream(SingleInstance.PipeName, System.IO.Pipes.PipeDirection.In, 1);
                var accept = server.WaitForConnectionAsync();
                using var hog = new System.IO.Pipes.NamedPipeClientStream(".", SingleInstance.PipeName, System.IO.Pipes.PipeDirection.Out);
                hog.Connect(2000);
                accept.Wait(2000);
                var sw = Stopwatch.StartNew();
                bool ok = SingleInstance.Send(new[] { @"C:\x.mp4" });
                long ms = sw.ElapsedMilliseconds;
                if (ok) return "الإرسال نجح والأنبوب مشغول";
                if (ms < 1500) return $"فشل بعد {ms} ms فقط (الفحص لا يقيس الانتظار)";
                // حد ثابت لا يتبع الثابت في الكود: شاشة فارغة أطول من 4 ث تبدو تعليقًا
                return ms <= 4000 ? null : $"انتظر {ms} ms";
            }
            finally { SingleInstance.NameForTest = null; }
        });

        A("OC-02B", "لا نسخة أصلًا: الإرسال يفشل سريعًا", () =>
        {
            SingleInstance.NameForTest = "masar-audit-none-" + Guid.NewGuid().ToString("N")[..8];
            try
            {
                var sw = Stopwatch.StartNew();
                bool ok = SingleInstance.Send(new[] { @"C:\x.mp4" });
                return !ok && sw.ElapsedMilliseconds <= 4000 ? null : $"نجح={ok} بعد {sw.ElapsedMilliseconds} ms";
            }
            finally { SingleInstance.NameForTest = null; }
        });

        A("OC-03", "بعد إغلاق النسخة المفتوحة (Dispose) لا يُستقبل شيء: المستمع يخرج، والقفل يُترك لنسخة جديدة", () =>
        {
            SingleInstance.NameForTest = "masar-audit-gone-" + Guid.NewGuid().ToString("N")[..8];
            try
            {
                var first = new SingleInstance();
                int received = 0;
                first.Listen(_ => Interlocked.Increment(ref received));
                if (!SingleInstance.Send(new[] { "a" })) { first.Dispose(); return "الإرسال الأول لم يصل"; }
                var w = DateTime.UtcNow.AddSeconds(3);
                while (received == 0 && DateTime.UtcNow < w) Thread.Sleep(20);
                first.Dispose();
                Thread.Sleep(150);
                var sw = Stopwatch.StartNew();
                bool late = SingleInstance.Send(new[] { "b" });
                Thread.Sleep(200);
                if (late || received != 1) return $"استُقبل بعد الإغلاق (وصل {received})";
                using var next = new SingleInstance();
                return next.IsFirst ? null : "القفل لم يُترك";
            }
            finally { SingleInstance.NameForTest = null; }
        });

        A("OC-04", "ما يصل أثناء الإغلاق لا يُفتح في شباك يختفي: يُحفظ لنسخة جديدة بلا تكرار، وفتح البرنامج نفسه يُحفظ كذلك", () =>
        {
            const string token = "--masar-activate";
            string f1 = Path.Combine(dir, "أثناء الإغلاق 1.mp4"), f2 = Path.Combine(dir, "أثناء الإغلاق 2.mp4");
            var before = _currentVideo;
            TakeRelaunch();
            bool old = _closing;
            try
            {
                _closing = true;
                ReceiveFromOtherInstance(new[] { f1 }, token);
                ReceiveFromOtherInstance(new[] { f1.ToUpperInvariant(), f2 }, token);
                ReceiveFromOtherInstance(new[] { "moodlemobile://token=x" }, token);
                var r = TakeRelaunch();
                if (r == null) return "لم يُحفظ شيء";
                if (r.Count != 2 || !SamePath(r[0], f1) || !SamePath(r[1], f2)) return "المحفوظ: " + string.Join(" | ", r);
                if (!ReferenceEquals(_currentVideo, before)) return "حاول التشغيل في الشباك الذي يُغلق";
                if (!CloseHurryRequested) return "الإغلاق لم يُطلب منه الإسراع (نافذة جديدة تنتظره)";
                ReceiveFromOtherInstance(new[] { token }, token);
                var only = TakeRelaunch();
                if (only is not { Count: 0 }) return "فتح البرنامج نفسه أثناء الإغلاق لم يُحفظ (أو حُفظ معه ملف)";
                return TakeRelaunch() == null ? null : "بقي شيء بعد أخذه";
            }
            finally { _closing = old; TakeRelaunch(); }
        });

        A("OC-05", "الحفظ والملف مشغول عند برنامج آخر (مزامنة أو مكافح فيروسات): 6 كتّاب × 15 حفظًا كلها تنجح، والمكتبة سليمة، ولا ملفات مؤقتة باقية", () =>
        {
            string d = Path.Combine(dir, "حفظ تحت الضغط"); Directory.CreateDirectory(d);
            string p = Path.Combine(d, "ضغط" + Storage.LibraryExtension);
            Storage.SaveLibrary(p, new CourseLibrary { Name = "ضغط" });
            int retriesBefore = Storage.WriteRetries;
            using var stop = new CancellationTokenSource();
            // «برنامج آخر» يفتح الملف كل لحظة بلا سماح بالاستبدال، كما تفعل أدوات المزامنة
            var blocker = Task.Run(() =>
            {
                while (!stop.IsCancellationRequested)
                {
                    try { using var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read); Thread.Sleep(35); } catch { }
                    Thread.Sleep(25);
                }
            });
            var errors = new ConcurrentQueue<string>();
            try
            {
                Parallel.For(0, 6, new ParallelOptions { MaxDegreeOfParallelism = 6 }, w =>
                {
                    for (int i = 0; i < 15; i++)
                    {
                        var lib = new CourseLibrary { Name = "ضغط" };
                        lib.Courses.Add(new Course { Id = $"w{w}-{i}", Name = $"كاتب {w} حفظ {i}" });
                        try { Storage.SaveLibrary(p, lib); }
                        catch (Exception ex) { errors.Enqueue($"{w}/{i}: {ex.GetType().Name} {ex.Message}"); }
                    }
                });
            }
            finally { stop.Cancel(); blocker.Wait(3000); }
            if (!errors.IsEmpty) return $"فشل {errors.Count} حفظًا: {errors.First()}";
            var back = Storage.LoadLibrary(p);
            if (back.Courses.Count != 1 || !back.Courses[0].Id.StartsWith('w')) return "المكتبة بعد الضغط غير سليمة";
            var left = Directory.GetFiles(d, "*.tmp");
            if (left.Length > 0) return "بقي ملف مؤقت: " + Path.GetFileName(left[0]);
            // الفحص نفسه: لو لم يتصادم شيء فهو لم يختبر شيئًا
            return Storage.WriteRetries > retriesBefore ? null : "لم يحدث تصادم واحد (الفحص لا يقيس)";
        });

        A("OC-09", "فتح مكتبة آخرُ فيديو فيها داخل دورة مطوية: يظهر محددًا في الشجرة، ولا تُعلَّم المكتبة «تغيّرت» (كان يُحفظ ملفها كله مع كل فتح)؛ وفتح المستخدم لها يُحفظ", () =>
        {
            static bool Until(Func<bool> c, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (c()) return true; Application.DoEvents(); Thread.Sleep(10); } return c(); }
            string back = _libraryPath;
            string d = Path.Combine(dir, "طي"); Directory.CreateDirectory(d);
            string p = Path.Combine(d, "مطوية" + Storage.LibraryExtension);
            string vid = Path.Combine(d, "درس.wav");
            var g = new LectureGroup { Id = "fg", Name = "محاضرة", Expanded = false, Videos = { new VideoItem { Path = vid, Title = "درس" } } };
            var lib = new CourseLibrary { Name = "مطوية", LastGroupId = "fg", LastVideoPath = vid };
            lib.Courses.Add(new Course { Id = "fc", Name = "دورة مطوية", Expanded = false, Groups = { g } });
            Storage.SaveLibrary(p, lib);
            DateTime stamp = File.GetLastWriteTimeUtc(p);
            try
            {
                var t = SwitchLibraryQuietAsync(p, remember: false);
                if (!Until(() => t.IsCompleted, 30_000) || !t.Result) return "لم تُفتح";
                if (_tree.SelectedNode?.Tag is not VideoItem sel || !SamePath(sel.Path, vid)) return "آخر فيديو ليس محددًا في الشجرة";
                if (_dirty) return "عُلّمت «تغيّرت» بعد الفتح (" + _dirtyBy + ")";
                if (File.GetLastWriteTimeUtc(p) != stamp) return "كُتب ملفها عند الفتح";
                var course = _library.Courses.First(c => c.Id == "fc");
                var node = _tree.SelectedNode!.Parent?.Parent;
                if (node?.Tag != course) return "عقدة الدورة غير متوقعة";
                // المستخدم يطوي الدورة ثم يفتحها بنفسه: فتحها تغيير حقيقي (كانت مطوية في الملف) يُحفظ
                node.Collapse();
                Application.DoEvents();
                if (_dirty) return "طيّ دورة مطوية في الملف عُدّ تغييرًا";
                node.Expand();
                Application.DoEvents();
                bool userCollapse = _dirty && _dirtyBy == nameof(OnNodeExpandChanged);
                return userCollapse ? null : $"فتح المستخدم للدورة لم يُعلَّم للحفظ (dirty={_dirty}, by={_dirtyBy})";
            }
            finally
            {
                _dirty = false;
                var t2 = SwitchLibraryQuietAsync(back, remember: false);
                Until(() => t2.IsCompleted, 30_000);
            }
        });

        A("OC-07", "تهيئة VLC بطيئة: يُبنى فهرس إضافاته في الخلفية مرة واحدة لكل إصدار؛ والسريعة لا تبني شيئًا", () =>
        {
            int started = 0; string? remembered = null;
            Process? Fake(string exe) { Interlocked.Increment(ref started); return null; }
            if (VlcPluginCache.RebuildIfSlow(300, "9.9.9", null, v => remembered = v, Fake)) return "بنى والتهيئة سريعة";
            if (!VlcPluginCache.RebuildIfSlow(12_000, "9.9.9", "9.9.8", v => remembered = v, Fake)) return "لم يبنِ والتهيئة 12 ث";
            if (remembered != "9.9.9") return "لم يتذكر الإصدار";
            if (VlcPluginCache.RebuildIfSlow(12_000, "9.9.9", remembered, v => remembered = v, Fake)) return "بنى مرة ثانية في الإصدار نفسه";
            var w = DateTime.UtcNow.AddSeconds(3);
            while (started == 0 && DateTime.UtcNow < w) Thread.Sleep(20);
            return started == 1 ? null : $"عدد مرات البدء {started}";
        });

        A("OC-06", "مراحل الفتح تُقاس وتُكتب في السجل: الإعدادات وVLC والشباك والجاهزية", () =>
        {
            var names = Boot.Phases.Select(x => x.What).ToList();
            foreach (var need in new[] { "settings", "libvlc", "ready" })
                if (!names.Contains(need)) return "مرحلة ناقصة: " + need + " (الموجود: " + string.Join(", ", names) + ")";
            string s = Boot.Summary();
            return s.Contains("before main") && s.Contains("libvlc") ? null : "الملخص: " + s;
        });
    }
}
