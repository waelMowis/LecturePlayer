using System.Text.Json;
using LecturePlayer.Data;

namespace LecturePlayer;

/// <summary>
/// فحوص حالات Google Drive الجديدة (DL-08..DL-13): الربط داخل الدورة أو المحاضرة أو الفيديو فقط، وإضافة الجديد من المجلد،
/// والمرفقات، وفك الربط ووصوله للأجهزة، والتنزيل للمشاهدة بدون إنترنت وحذفه، والملف المرفوض من Drive، والحساب المختلف،
/// و«ارجع للإنترنت» لقوائم يوتيوب المنزّلة.
/// </summary>
internal sealed partial class MainForm
{
    private void RunDriveLectureChecks2(Action<string, string, Func<string?>> A, string dir, GoogleFake fake)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(15); } return cond(); }
        static GoogleDrive.RemoteFile F(string id, string name, string? parent) => new(id, name, false, parent, null, 10, DateTime.UtcNow);
        static VideoItem V(string path, string? driveId = null) => new() { Path = path, Title = Path.GetFileNameWithoutExtension(path), DriveId = driveId };
        void SignIn()
        {
            fake.RefreshTokens.Add("ref-drive-lectures");
            var acc = new GoogleAccountInfo { Email = "me@example.com", Subject = "s" };
            acc.RefreshToken = "ref-drive-lectures";
            _settings.Account = acc;
            _accessToken = null; _authExpired = false;
        }
        var added = new List<Course>();
        Course AddCourse(string name, params LectureGroup[] groups)
        {
            var c = new Course { Name = name };
            c.Groups.AddRange(groups);
            _library.Courses.Add(c);
            added.Add(c);
            return c;
        }
        var oldOffline = new Dictionary<string, string>(_settings.OfflineFiles, StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!HasLibrary) { A("DL-08", "الربط داخل الدورة", () => "لا مكتبة مفتوحة للفحص"); return; }

            A("DL-08", "ربط الدورة يربط فيديوهاتها هي فقط، ويذكر غير المربوط بأسمائه، ويضيف الجديد في محاضرة باسم مجلده، ويربط المرفقات بالاسم، و☁ عند اكتمال الربط", () =>
            {
                _settings.Account = null;
                var a = V(@"G:\My Drive\فيزياء\الأسبوع 1\درس أ.mp4");
                var b = V(@"G:\My Drive\فيزياء\الأسبوع 1\درس ب.mp4");
                var c2v = V(@"G:\My Drive\فيزياء\الأسبوع 2\درس ج.mp4");
                var pdf = new Attachment { Name = "شرح", Target = @"G:\My Drive\فيزياء\الأسبوع 1\شرح.pdf" };
                var w1 = new LectureGroup { Name = "الأسبوع 1", Videos = { a, b }, Attachments = { pdf } };
                var w2 = new LectureGroup { Name = "الأسبوع 2", Videos = { c2v } };
                var course = AddCourse("فحص درايف", w1, w2);
                var other = V(@"D:\أخرى\درس أ.mp4");
                AddCourse("دورة أخرى", new LectureGroup { Name = "x", Videos = { other } });
                var found = new DriveCollect(new List<GoogleDrive.RemoteFile>
                {
                    F("id-a", "درس أ.mp4", "wk1"), F("id-c", "درس ج.mp4", "wk2"), F("id-pdf", "شرح.pdf", "wk1"),
                    F("id-new", "درس جديد.mp4", "wk3"),
                }, new Dictionary<string, string> { ["wk1"] = "الأسبوع 1", ["wk2"] = "الأسبوع 2", ["wk3"] = "الأسبوع 3" }, new List<string>());
                string? asked = null;
                DriveConfirmForTest = q => { asked = q; return true; };
                LastDriveMessageForTest = null;
                ApplyDriveLinks(found, course, null, null);
                if (a.DriveId != "id-a" || c2v.DriveId != "id-c") return $"فيديوهات الدورة: {a.DriveId} / {c2v.DriveId}";
                if (other.DriveId != null) return "رُبط فيديو من دورة أخرى بالاسم نفسه";
                if (pdf.DriveId != "id-pdf") return "المرفق لم يُربط";
                if (asked == null || !asked.Contains("درس جديد.mp4")) return "لم يُعرض الفيديو الجديد للإضافة: " + asked;
                var w3 = course.Groups.FirstOrDefault(g => g.Name == "الأسبوع 3");
                var nv = w3?.Videos.FirstOrDefault();
                if (nv == null || nv.DriveId != "id-new" || !nv.IsNew || !IsDrivePseudoPath(nv.Path)) return "الجديد لم يُضف في محاضرة باسم مجلده";
                if (LastDriveMessageForTest?.Contains("درس ب") != true) return "التقرير لم يذكر غير المربوط: " + LastDriveMessageForTest;
                if (DriveMark(course.AllVideos) != "") return "☁ والدورة لم تكتمل";
                b.DriveId = "id-b";
                if (DriveMark(course.AllVideos) != "☁") return "لا ☁ والدورة كلها مربوطة";
                if (_undo.UndoLabel != "ربط بـ Google Drive") return "الربط لا يُتراجع عنه: " + _undo.UndoLabel;
                return null;
            });

            A("DL-09", "ربط فيديو واحد: الملف المختار يُربط به ولو اختلف الاسم، وإعادة الربط تستبدل القديم، وعدة ملفات يُسأل عنها", () =>
            {
                var v = V(@"G:\My Drive\رياضيات\المحاضرة.mp4");
                var q = V(@"G:\My Drive\رياضيات\تمارين.mp4");
                var g = new LectureGroup { Name = "رياضيات 1", Videos = { v, q } };
                AddCourse("فحص فيديو واحد", g);
                DriveCollect One(params GoogleDrive.RemoteFile[] f) => new(f.ToList(), new(), new());
                DriveConfirmForTest = _ => true;
                ApplyDriveLinks(One(F("id-x", "اسم مختلف تمامًا.mp4", null)), null, null, v);
                if (v.DriveId != "id-x") return "الملف باسم مختلف لم يُربط: " + v.DriveId;
                ApplyDriveLinks(One(F("id-y", "تصحيح.mp4", null)), null, null, v);
                if (v.DriveId != "id-y") return "إعادة الربط لم تستبدل القديم";
                string? asked = null;
                DriveConfirmForTest = s => { asked = s; return false; };   // لا = طابقها بالاسم في المحاضرة
                ApplyDriveLinks(One(F("id-q", "تمارين.mp4", null), F("id-z", "غيره.mp4", null)), null, null, v);
                if (asked == null || !asked.Contains("2")) return "لم يُسأل عن عدة ملفات";
                if (q.DriveId != "id-q" || v.DriveId != "id-y") return $"المطابقة بالاسم: {q.DriveId} / {v.DriveId}";
                return null;
            });

            A("DL-10", "فك الربط: «\"\"» يُحفظ ويُتراجع عنه، ويصل للجهاز الآخر، ونسخة قديمة مربوطة لا تعيده", () =>
            {
                var v = V(@"G:\My Drive\كيمياء\1.mp4", "id-k");
                var g = new LectureGroup { Name = "كيمياء", Videos = { v, V(@"G:\My Drive\كيمياء\2.mp4", "id-k2") } };
                AddCourse("فحص الفك", g);
                DriveConfirmForTest = _ => true;
                UnlinkDrive(g.Videos, g.Attachments, "المحاضرة");
                if (v.DriveId != "" || v.HasDrive) return "لم يُفك: " + v.DriveId;
                if (_undo.UndoLabel != "فك الربط بـ Google Drive") return "الفك لا يُتراجع عنه";
                CourseLibrary Lib(VideoItem x) => new() { Courses = { new Course { Id = "c1", Name = "ك", Groups = { new LectureGroup { Id = "g1", Name = "1", Videos = { x } } } } } };
                CourseLibrary Clone(CourseLibrary l) => JsonSerializer.Deserialize<CourseLibrary>(JsonSerializer.Serialize(l, Storage.JsonOptions), Storage.JsonOptions)!;
                var here = Lib(V(@"G:\My Drive\a.mp4", "id-a"));
                var there = Clone(here);
                var tv = there.AllVideos.First(); tv.DriveId = ""; tv.UpdatedUtc = DateTime.UtcNow.AddMinutes(5);
                LibrarySync.Merge(here, there);
                if (here.AllVideos.First().DriveId != "") return "الفك لم يصل للجهاز الآخر";
                var old = Clone(here); old.AllVideos.First().DriveId = "id-a"; old.AllVideos.First().UpdatedUtc = DateTime.UtcNow.AddMinutes(-30);
                LibrarySync.Merge(here, old);
                if (here.AllVideos.First().DriveId != "") return "نسخة قديمة أعادت الربط";
                string json = JsonSerializer.Serialize(here, Storage.JsonOptions);
                if (!json.Contains("\"\"", StringComparison.Ordinal)) return "الفك لا يُحفظ في ملف المكتبة";
                var att = new Attachment { Name = "x", Target = @"G:\x.pdf", DriveId = "id-att" };
                var lg = new LectureGroup { Name = "y", Attachments = { att } };
                var src = new CourseLibrary { Courses = { new Course { Id = "c2", Name = "ي", Groups = { lg } } } };
                if (Clone(src).AllGroups.First().Attachments[0].DriveId != "id-att") return "ربط المرفق لا يُحفظ";
                return null;
            });

            A("DL-11", "تنزيل محاضرة Drive للمشاهدة بدون إنترنت: تعمل من النسخة، وحذفها يرجعها لـ Drive؛ والملف المرفوض من Drive يُعلَّم ⚠ برسالة واضحة", () =>
            {
                SignIn();
                byte[] data = Enumerable.Range(0, 300).Select(i => (byte)i).ToArray();
                fake.Files["off-1"] = new GoogleFake.FakeFile { Id = "off-1", Name = "درس.mp4", Mime = "video/mp4", Data = data };
                var v = V(Path.Combine(dir, "drive-غائب-2", "درس.mp4"), "off-1");
                var gone = V(Path.Combine(dir, "drive-غائب-2", "محذوف.mp4"), "no-such-file");
                AddCourse("فحص التنزيل", new LectureGroup { Name = "z", Videos = { v, gone } });
                FileCache.Clear();
                if (!PlaysFromDrive(v)) return "لا يعمل من Drive قبل التنزيل";
                var t = DownloadDriveOfflineAsync(new[] { v, gone }, "فحص");
                if (!Until(() => t.IsCompleted, 30_000)) return "التنزيل لم ينتهِ";
                string? copy = DriveOfflineFile(v);
                if (copy == null || !File.ReadAllBytes(copy).SequenceEqual(data)) return "النسخة لم تُنزَّل كاملة";
                if (PlayableLocalFile(v) != copy || PlaysFromDrive(v) || !IsAvailable(v)) return "لا يعمل من النسخة المنزّلة";
                if (!PlaySourceText(v).Contains("منزّل")) return "الخصائص لا تقول «منزّل»: " + PlaySourceText(v);
                if (IsAvailable(gone) || !PlaySourceText(gone).Contains("لم يعد")) return "المرفوض من Drive لم يُعلَّم: " + PlaySourceText(gone);
                DriveConfirmForTest = _ => true;
                RemoveOfflineCopies(new[] { v }, "فحص", askKeep: false);
                if (File.Exists(copy) || DriveOfflineFile(v) != null) return "النسخة لم تُحذف";
                if (!PlaysFromDrive(v)) return "لم يرجع للعمل من Drive بعد حذف النسخة";
                return null;
            });

            A("DL-12", "اختار الملفات بحساب Google غير حساب «مسار»: رسالة بالحسابين ولا ربط", () =>
            {
                SignIn();
                var v = V(@"G:\My Drive\حساب\درس.mp4");
                var c = AddCourse("فحص الحساب", new LectureGroup { Name = "ح", Videos = { v } });
                fake.Files["acc-1"] = new GoogleFake.FakeFile { Id = "acc-1", Name = "درس.mp4", Mime = "video/mp4", Data = new byte[] { 1 } };
                PickDriveForTest = () => new GoogleAuth.PickResult(new List<string> { "acc-1" }, "other@example.com");
                LastDriveMessageForTest = null;
                var t = LinkDriveLecturesAsync(c);
                if (!Until(() => t.IsCompleted, 20_000)) return "لم ينتهِ";
                if (LastDriveMessageForTest?.Contains("other@example.com") != true || !LastDriveMessageForTest.Contains("me@example.com")) return "الرسالة: " + LastDriveMessageForTest;
                if (v.DriveId != null) return "رُبط رغم اختلاف الحساب";
                PickDriveForTest = () => new GoogleAuth.PickResult(new List<string> { "acc-1" }, "ME@example.com");
                DriveConfirmForTest = _ => true;
                t = LinkDriveLecturesAsync(c);
                if (!Until(() => t.IsCompleted, 20_000)) return "لم ينتهِ (الحساب نفسه)";
                return v.DriveId == "acc-1" ? null : "الحساب نفسه لم يربط: " + LastDriveMessageForTest;
            });

            A("DL-13", "«ارجع للإنترنت» لقائمة يوتيوب منزّلة: يذكر الحجم، ويحذّر من فيديو لم يعد على يوتيوب، و«لا» تُبقي الملفات و«نعم» تحذفها", () =>
            {
                string f1 = Path.Combine(dir, "yt-off", "1.mp4"), f2 = Path.Combine(dir, "yt-off", "2.mp4");
                Directory.CreateDirectory(Path.GetDirectoryName(f1)!);
                File.WriteAllBytes(f1, new byte[2048]); File.WriteAllBytes(f2, new byte[2048]);
                var y1 = V("https://www.youtube.com/watch?v=AAAAAAAAAA1"); var y2 = V("https://www.youtube.com/watch?v=AAAAAAAAAA2");
                _settings.OfflineFiles[y1.Path] = f1; _settings.OfflineFiles[y2.Path] = f2;
                _settings.GoneOnline.Add(PlaylistSync.Key(y2.Path));
                string? asked = null;
                DriveConfirmForTest = s => { asked = s; return false; };
                RemoveOfflineCopies(new[] { y1, y2 }, "قائمة", askKeep: true);
                if (asked == null || !asked.Contains("كيلو") || !asked.Contains("يوتيوب") || !asked.Contains("نهائي")) return "السؤال: " + asked;
                if (!File.Exists(f1) || IsDownloaded(y1)) return "«لا» لم تُبقِ الملف أو لم ترجع للإنترنت";
                _settings.OfflineFiles[y1.Path] = f1;
                DriveConfirmForTest = _ => true;
                RemoveOfflineCopies(new[] { y1 }, "قائمة", askKeep: true);
                if (File.Exists(f1) || IsDownloaded(y1)) return "«نعم» لم تحذف";
                _settings.GoneOnline.Remove(PlaylistSync.Key(y2.Path));
                return null;
            });

            A("DL-14", "أرقام الملفات من قاعدة برنامج Google Drive على الجهاز: تُقرأ بـ winsqlite3، والمسار كاملًا يفرّق بين ملفين بالاسم نفسه، واختصار المشاركة مرساة، والمحذوف والتعادل لا يُخمَّن", () =>
            {
                string root = Path.Combine(dir, "drivefs-" + Guid.NewGuid().ToString("N")[..6]);
                string acct = Path.Combine(root, "108929243189124120584");
                Directory.CreateDirectory(acct);
                using (var db = DriveFsIndex.Sqlite.Open(Path.Combine(acct, "metadata_sqlite_db")))
                {
                    db.Exec("CREATE TABLE items (stable_id INTEGER PRIMARY KEY NOT NULL, id TEXT UNIQUE NOT NULL, trashed BOOLEAN NOT NULL, is_tombstone BOOLEAN NOT NULL, mime_type TEXT NOT NULL, is_folder BOOLEAN NOT NULL, file_size INTEGER, local_title TEXT)");
                    db.Exec("CREATE TABLE stable_parents (item_stable_id INTEGER NOT NULL, parent_stable_id INTEGER NOT NULL, local_title_hash INTEGER NOT NULL)");
                    void Item(long sid, string id, string title, bool folder, bool trashed = false) =>
                        db.Exec($"INSERT INTO items VALUES ({sid}, '{id}', {(trashed ? 1 : 0)}, 0, '{(folder ? "application/vnd.google-apps.folder" : "video/mp4")}', {(folder ? 1 : 0)}, 10, '{title.Replace("'", "''")}')");
                    void Parent(long item, long parent) => db.Exec($"INSERT INTO stable_parents VALUES ({item}, {parent}, 0)");
                    Item(1, "root", "ملفاتي", true);
                    Item(2, "asp", "Asp.Net", true);
                    Item(3, "doaa", "Eng Doaa", true); Parent(3, 2);
                    Item(4, "nada", "Eng Nada", true); Parent(4, 2);
                    Item(5, "s2d", "Session 02", true); Parent(5, 3);
                    Item(6, "s2n", "Session 02", true); Parent(6, 4);
                    Item(7, "vid-doaa", "Part 01 Revision.mp4", false); Parent(7, 5);
                    Item(8, "vid-nada", "Part 01 Revision.mp4", false); Parent(8, 6);
                    Item(9, "vid-new", "Part 06 جديد.mp4", false); Parent(9, 5);
                    Item(10, "vid-old", "قديم.mp4", false, trashed: true); Parent(10, 5);
                }
                DriveFsIndex.RootForTest = root;
                try
                {
                    var ix = DriveFsIndex.TryLoad();
                    if (ix == null) return "لم تُقرأ القاعدة";
                    string? R(string p) => ix.Resolve(p);
                    if (R(@"G:\ملفاتي\ROUTE - Asp.Net\Eng Doaa\Session 02\Part 01 Revision.mp4") != "vid-doaa") return "مسار م. دعاء: " + R(@"G:\ملفاتي\ROUTE - Asp.Net\Eng Doaa\Session 02\Part 01 Revision.mp4");
                    if (R(@"G:\ملفاتي\ROUTE - Asp.Net\Eng Nada\Session 02\Part 01 Revision.mp4") != "vid-nada") return "مسار م. ندى";
                    if (R(@"G:\.shortcut-targets-by-id\asp\Asp.Net\Eng Nada\Session 02\Part 01 Revision.mp4") != "vid-nada") return "اختصار المشاركة";
                    if (R(@"G:\x\Session 02\Part 01 Revision.mp4") != null) return "خُمّن المتعادل";
                    if (R(@"D:\أخرى\Part 01 Revision.mp4") != null) return "رُبط ملف بلا مجلد مطابق";
                    if (R(@"G:\ملفاتي\Asp.Net\Eng Doaa\Session 02\قديم.mp4") != null) return "المحذوف يُقرأ";
                    var files = ix.FilesIn("s2d").Select(n => n.Id).OrderBy(x => x).ToList();
                    if (!files.SequenceEqual(new[] { "vid-doaa", "vid-new" })) return "ملفات المجلد: " + string.Join(",", files);
                    return ix.ParentOf("vid-new")?.Id == "s2d" ? null : "مجلد الملف";
                }
                finally { DriveFsIndex.RootForTest = null; try { Directory.Delete(root, true); } catch { } }
            });

            A("DL-15", "الربط العام من جهاز عليه Google Drive: نافذة Google بأرقام ملفات الدورة وحدها (دفعات)، والربط بالمسار لما اختير، والمرفق يُربط، والجديد في المجلد يُضاف بمساره، وغير المختار يُذكر", () =>
            {
                SignIn();
                var ix = new DriveFsIndex();
                ix.Add(new(1, "root", "ملفاتي", true, "", 0));
                ix.Add(new(2, "crs", "دورة", true, "", 0)); ix.AddParent(2, 1);
                ix.Add(new(3, "s1", "S1", true, "", 0)); ix.AddParent(3, 2);
                ix.Add(new(4, "id-a", "a.mp4", false, "video/mp4", 1)); ix.AddParent(4, 3);
                ix.Add(new(5, "id-b", "b.mp4", false, "video/mp4", 1)); ix.AddParent(5, 3);
                ix.Add(new(6, "id-pdf", "شرح.pdf", false, "application/pdf", 1)); ix.AddParent(6, 3);
                ix.Add(new(7, "id-new", "جديد.mp4", false, "video/mp4", 1)); ix.AddParent(7, 3);
                for (int i = 0; i < 170; i++) { ix.Add(new(100 + i, "big-" + i, $"v{i}.mp4", false, "video/mp4", 1)); ix.AddParent(100 + i, 2); }
                DriveFsIndexForTest = ix;
                DriveFsIndex.IsDriveFsPathForTest = p => p.StartsWith(@"G:\", StringComparison.OrdinalIgnoreCase);
                var a = V(@"G:\ملفاتي\دورة\S1\a.mp4"); var b = V(@"G:\ملفاتي\دورة\S1\b.mp4"); var other = V(@"D:\محلي\a.mp4");
                var pdf = new Attachment { Name = "شرح", Target = @"G:\ملفاتي\دورة\S1\شرح.pdf" };
                var s1 = new LectureGroup { Name = "S1", Videos = { a, b, other }, Attachments = { pdf } };
                var course = AddCourse("فحص الربط العام", s1);
                var batches = new List<IReadOnlyList<string>>();
                PickDriveBatchForTest = batch => { batches.Add(batch); return new GoogleAuth.PickResult(batch.Where(x => x != "id-b").ToList(), null); };
                DriveConfirmForTest = _ => true;
                LastDriveMessageForTest = null;
                var t = LinkDriveLecturesAsync(course);
                if (!Until(() => t.IsCompleted, 20_000)) return "لم ينتهِ";
                if (batches.Count != 1 || !batches[0].ToHashSet().SetEquals(new[] { "id-a", "id-b", "id-pdf", "id-new" })) return "أرقام النافذة: " + string.Join(",", batches.SelectMany(x => x));
                if (a.DriveId != "id-a" || b.DriveId != null || other.DriveId != null) return $"الربط: {a.DriveId} / {b.DriveId} / {other.DriveId}";
                if (pdf.DriveId != "id-pdf") return "المرفق لم يُربط";
                var nv = s1.Videos.FirstOrDefault(v => v.DriveId == "id-new");
                if (nv == null || nv.Path != @"G:\ملفاتي\دورة\S1\جديد.mp4" || !nv.IsNew) return "الجديد لم يُضف بمساره";
                if (LastDriveMessageForTest?.Contains("b") != true || !LastDriveMessageForTest.Contains("Ctrl+A")) return "التقرير: " + LastDriveMessageForTest;
                // دورة كبيرة: نوافذ من 80 ملفًا
                var big = new LectureGroup { Name = "كبيرة" };
                for (int i = 0; i < 170; i++) big.Videos.Add(V($@"G:\ملفاتي\دورة\v{i}.mp4"));
                var bigCourse = AddCourse("فحص دورة كبيرة", big);
                batches.Clear();
                DriveConfirmForTest = _ => false;   // لا إضافة جديد
                t = LinkDriveLecturesAsync(bigCourse);
                if (!Until(() => t.IsCompleted, 20_000)) return "لم ينتهِ (الكبيرة)";
                if (!batches.Select(x => x.Count).SequenceEqual(new[] { 80, 80, 10 })) return "الدفعات: " + string.Join(",", batches.Select(x => x.Count));
                return big.Videos.All(v => v.HasDrive) ? null : "الكبيرة لم تُربط كلها";
            });

            A("DL-16", "نافذة Google بأرقام ملفات: file_ids في الرابط، وبلا اختيار مجلدات", () =>
            {
                string? seen = null;
                void Approve(string url)
                {
                    seen = url;
                    var q = GoogleAuth.Query(url);
                    string target = $"{q["redirect_uri"]}/?code=good-code&picked_file_ids=id-1&state={Uri.EscapeDataString(q["state"])}";
                    _ = Task.Run(async () => { using var h = new HttpClient(); await h.GetStringAsync(target); });
                }
                var t = GoogleAuth.PickDesktopAsync(Approve, CancellationToken.None, null, new[] { "id-1", "id-2" });
                if (!Until(() => t.IsCompleted, 20_000)) return "لم ينتهِ";
                var q2 = GoogleAuth.Query(seen!);
                if (q2.GetValueOrDefault("file_ids") != "id-1,id-2") return "file_ids=" + q2.GetValueOrDefault("file_ids");
                if (q2.ContainsKey("allow_folder_selection")) return "المجلدات مسموحة مع أرقام بعينها";
                return t.Result.Ids.SequenceEqual(new[] { "id-1" }) ? null : "المختار: " + string.Join(",", t.Result.Ids);
            });
        }
        finally
        {
            foreach (var c in added) _library.Courses.Remove(c);
            _settings.OfflineFiles.Clear();
            foreach (var (k, val) in oldOffline) _settings.OfflineFiles[k] = val;
            DriveConfirmForTest = null; PickDriveForTest = null; LastDriveMessageForTest = null;
            PickDriveBatchForTest = null; DriveFsIndexForTest = null; DriveFsIndex.IsDriveFsPathForTest = null; DriveFsIndex.RootForTest = null;
            _driveGone.Clear();
            if (added.Count > 0) { MarkDirty(); RebuildTree(); }
        }
    }
}
