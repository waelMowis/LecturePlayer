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
        }
        finally
        {
            foreach (var c in added) _library.Courses.Remove(c);
            _settings.OfflineFiles.Clear();
            foreach (var (k, val) in oldOffline) _settings.OfflineFiles[k] = val;
            DriveConfirmForTest = null; PickDriveForTest = null; LastDriveMessageForTest = null;
            _driveGone.Clear();
            if (added.Count > 0) { MarkDirty(); RebuildTree(); }
        }
    }
}
