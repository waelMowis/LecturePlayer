using System.Text.Json;
using LecturePlayer.Data;

namespace LecturePlayer;

/// <summary>
/// فحوص «محاضرات من Google Drive» (DL-01..DL-07) على خادم Google وهمي: نافذة اختيار الملفات تطلب drive.file وحدها وتُرجع المختار،
/// والربط بالاسم (والمجلد عند التكرار، بلا تخمين)، وقراءة المجلدات المختارة، ووصول الربط إلى الجهاز الآخر مع المكتبة،
/// والمربوط يعمل على جهاز بلا الملف ما دام فيه حساب، وتشغيله يمرّ بالوسيط المحلي برمز الحساب.
/// </summary>
internal sealed partial class MainForm
{
    private void RunDriveLectureChecks(Action<string, string, Func<string?>> A, string dir)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(15); } return cond(); }
        T Wait<T>(Func<Task<T>> f, int ms = 60_000)
        {
            var t = Task.Run(f);
            if (!Until(() => t.IsCompleted, ms)) throw new Exception("انتهت المهلة");
            return t.GetAwaiter().GetResult();
        }
        static VideoItem V(string path, string? driveId = null) => new() { Path = path, Title = Path.GetFileNameWithoutExtension(path), DriveId = driveId };
        static GoogleDrive.RemoteFile F(string id, string name, string? parent, bool folder = false) => new(id, name, folder, parent, null, 10, DateTime.UtcNow);

        var fake = new GoogleFake();
        fake.Install();
        fake.RefreshTokens.Add("ref-drive-lectures");
        string token = "";
        async Task<string> Tok(bool force, CancellationToken ct)
        {
            if (force || token.Length == 0 || !fake.AccessTokens.Contains(token))
                token = (await GoogleAuth.RefreshAsync("ref-drive-lectures", false, ct))!.Value.Access;
            return token;
        }
        var drive = new GoogleDrive(new HttpClient(fake, false), Tok);
        var oldAccount = _settings.Account;
        try
        {
            A("DL-01", "نافذة اختيار ملفات Google: drive.file وحدها مع trigger_onepick وعدة ملفات ومجلدات، وتُرجع معرّفات المختار؛ والإلغاء يُبلَّغ", () =>
            {
                void Approve(string url, string reply)
                {
                    var q = GoogleAuth.Query(url);
                    if (q.GetValueOrDefault("scope") != GoogleAuth.DriveFileScope) throw new Exception("الصلاحية: " + q.GetValueOrDefault("scope"));
                    foreach (var (k, v) in new[] { ("trigger_onepick", "true"), ("allow_multiple", "true"), ("allow_folder_selection", "true"), ("prompt", "consent"), ("response_type", "code") })
                        if (q.GetValueOrDefault(k) != v) throw new Exception($"{k}={q.GetValueOrDefault(k)}");
                    if (q.ContainsKey("include_granted_scopes")) throw new Exception("النافذة لا تقبل صلاحيات أخرى");
                    string target = $"{q["redirect_uri"]}/?{reply}&state={Uri.EscapeDataString(q["state"])}";
                    _ = Task.Run(async () => { using var h = new HttpClient(); await h.GetStringAsync(target); });
                }
                fake.PickerEmail = "picker@example.com";
                var pick = Wait(() => GoogleAuth.PickDesktopAsync(u => Approve(u, "code=good-code&picked_file_ids=f-a%2Cf-b%2Cf-a&scope=" + Uri.EscapeDataString(GoogleAuth.DriveFileScope)), CancellationToken.None, "me@example.com"));
                fake.PickerEmail = null;
                if (!pick.Ids.SequenceEqual(new[] { "f-a", "f-b" })) return "المعرّفات: " + string.Join(",", pick.Ids);
                if (pick.Email != "picker@example.com") return "حساب من اختار لم يُعرف: " + pick.Email;
                var none = Wait(() => GoogleAuth.PickDesktopAsync(u => Approve(u, "code=good-code"), CancellationToken.None));
                if (none.Ids.Count != 0) return "اختيار فارغ أرجع: " + string.Join(",", none.Ids);
                try { Wait(() => GoogleAuth.PickDesktopAsync(u => Approve(u, "error=access_denied"), CancellationToken.None)); return "قُبل إلغاء النافذة"; }
                catch (GoogleAuth.AuthException) { }
                return null;
            });

            A("DL-02", "الربط بالاسم: الوحيد يُربط، والمكرر يحسمه المجلد، والمتعادل لا يُخمَّن، وما ليس فيديو يُتجاهل، والمربوط من قبل يُعدّ", () =>
            {
                var solo = V(@"G:\My Drive\الفيزياء\محاضرة 1.mp4");
                var dupA = V(@"G:\My Drive\الفيزياء\الأسبوع 1\مقدمة.mp4");
                var dupB = V(@"G:\My Drive\الفيزياء\الأسبوع 2\مقدمة.mp4");
                var tieA = V(@"G:\.shortcut-targets-by-id\abc\مراجعة\ملخص.mp4");
                var tieB = V(@"D:\نسخة\مراجعة\ملخص.mp4");
                var done = V(@"G:\My Drive\الفيزياء\محاضرة 2.mp4", "id-done");
                var online = V("https://www.youtube.com/watch?v=x");
                var lib = new[] { solo, dupA, dupB, tieA, tieB, done, online };
                var folders = new Dictionary<string, string> { ["w1"] = "الأسبوع 1", ["w2"] = "الأسبوع 2", ["rev"] = "مراجعة" };
                var files = new[]
                {
                    F("id-solo", "محاضرة 1.MP4", "root"), F("id-dupB", "مقدمة.mp4", "w2"), F("id-dupA", "مقدمة.mp4", "w1"),
                    F("id-tie", "ملخص.mp4", "rev"), F("id-done", "محاضرة 2.mp4", "root"), F("id-pdf", "شرح.pdf", "root"), F("id-new", "محاضرة 9.mp4", "root"),
                };
                var r = DriveLinks.Apply(lib, files, id => id != null && folders.TryGetValue(id, out var n) ? n : null);
                if (solo.DriveId != "id-solo") return "الوحيد: " + solo.DriveId;
                if (dupA.DriveId != "id-dupA" || dupB.DriveId != "id-dupB") return $"المكرر: {dupA.DriveId} / {dupB.DriveId}";
                if (tieA.DriveId != null || tieB.DriveId != null) return "خُمّن المتعادل";
                if (!r.Ambiguous.Contains("ملخص.mp4")) return "المتعادل لم يُذكر: " + string.Join("،", r.Ambiguous);
                if (r.Linked != 3 || r.AlreadyLinked != 1) return $"العدّ: {r.Linked} / {r.AlreadyLinked}";
                if (r.Unmatched.Count != 1 || r.Unmatched[0].Id != "id-new") return "غير المطابَق: " + string.Join(",", r.Unmatched.Select(f => f.Name));
                if (online.DriveId != null || solo.UpdatedUtc == default) return "رابط النت رُبط، أو لم يُختم الفيديو للمزامنة";
                return null;
            });

            A("DL-03", "قراءة المختار من Drive: الملف بمعرّفه، والمجلد بما فيه (ومجلداته الفرعية)، ومجلد لا يُرى ما فيه يُذكر، وما لا يراه «مسار» يُتجاهل", () =>
            {
                fake.Files.Clear();
                void Add(string id, string name, string? parent, bool folder = false) =>
                    fake.Files[id] = new GoogleFake.FakeFile { Id = id, Name = name, Parents = parent == null ? new List<string>() : new List<string> { parent }, Mime = folder ? GoogleDrive.FolderMime : "video/mp4", Data = new byte[] { 1, 2, 3 } };
                Add("course", "محاضرات الدكتور", null, folder: true);
                Add("wk1", "الأسبوع 1", "course", folder: true);
                Add("v1", "مقدمة.mp4", "wk1");
                Add("v2", "الدرس 2.mkv", "course");
                Add("doc", "ملاحظات.pdf", "course");
                Add("locked", "مجلد مقفول", null, folder: true);
                Add("v3", "خفي.mp4", "locked");
                Add("single", "منفرد.mp4", "wk1");
                fake.HiddenChildren.Add("locked");
                var got = Wait(() => CollectDriveMediaAsync(drive, new[] { "course", "locked", "single", "no-such-id" }, CancellationToken.None));
                if (!got.Files.Any(f => f.Name == "ملاحظات.pdf")) return "المرفقات (PDF) لم تُقرأ مع الفيديوهات";
                var names = got.Files.Where(DriveLinks.IsMediaFile).Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
                var want = new[] { "الدرس 2.mkv", "مقدمة.mp4", "منفرد.mp4" }.OrderBy(n => n, StringComparer.Ordinal).ToList();
                if (!names.SequenceEqual(want)) return "الملفات: " + string.Join("، ", names);
                if (!got.UnreadableFolders.SequenceEqual(new[] { "مجلد مقفول" })) return "المقفول: " + string.Join("، ", got.UnreadableFolders);
                if (got.FolderNames.GetValueOrDefault("wk1") != "الأسبوع 1") return "اسم مجلد الملف لم يُعرف";
                return null;
            });

            A("DL-04", "الربط يصل إلى الجهاز الآخر مع المكتبة (أحدث هنا أو هناك)، ولا يُمحى بنسخة قديمة بلا ربط", () =>
            {
                CourseLibrary Lib(VideoItem v) => new() { Courses = { new Course { Id = "c1", Name = "فيزياء", Groups = { new LectureGroup { Id = "g1", Name = "1", Videos = { v } } } } } };
                CourseLibrary Clone(CourseLibrary l) => JsonSerializer.Deserialize<CourseLibrary>(JsonSerializer.Serialize(l, Storage.JsonOptions), Storage.JsonOptions)!;
                var here = Lib(V(@"G:\My Drive\a.mp4"));
                var there = Clone(here);
                var tv = there.AllVideos.First(); tv.DriveId = "id-a"; tv.UpdatedUtc = DateTime.UtcNow.AddMinutes(-5);
                here.AllVideos.First().UpdatedUtc = DateTime.UtcNow;   // الحالة هنا أحدث، والربط من هناك
                LibrarySync.Merge(here, there);
                if (here.AllVideos.First().DriveId != "id-a") return "لم يصل الربط والحالة هنا أحدث";
                var here2 = Lib(V(@"G:\My Drive\b.mp4"));
                var there2 = Clone(here2);
                there2.AllVideos.First().DriveId = "id-b"; there2.AllVideos.First().UpdatedUtc = DateTime.UtcNow.AddMinutes(5);
                LibrarySync.Merge(here2, there2);
                if (here2.AllVideos.First().DriveId != "id-b") return "لم يصل الربط والحالة هناك أحدث";
                var old = Clone(here2); old.AllVideos.First().DriveId = null; old.AllVideos.First().UpdatedUtc = DateTime.UtcNow.AddMinutes(10);
                LibrarySync.Merge(here2, old);
                if (here2.AllVideos.First().DriveId != "id-b") return "محت نسخة بلا ربط الربط";
                string json = JsonSerializer.Serialize(Lib(V(@"C:\x.mp4")), Storage.JsonOptions);
                return json.Contains("driveid", StringComparison.OrdinalIgnoreCase) ? "حقل فارغ يُكتب في ملف المكتبة" : null;
            });

            A("DL-05", "المربوط وملفه غائب: يعمل من Drive ما دام فيه حساب؛ وبلا حساب «غير موجود»؛ والموجود على الجهاز يعمل من ملفه", () =>
            {
                string missing = Path.Combine(dir, "drive-غائب", "محاضرة.mp4");
                string present = Path.Combine(dir, "drive-موجود.mp4");
                File.WriteAllBytes(present, new byte[] { 0 });
                FileCache.Clear();
                var linked = V(missing, "id-x"); var plain = V(missing); var local = V(present, "id-y");
                _settings.Account = null;
                if (IsAvailable(linked) || PlaysFromDrive(linked)) return "يعمل بلا حساب";
                _settings.Account = new GoogleAccountInfo { Email = "me@example.com", Subject = "s" };
                if (!IsAvailable(linked) || !PlaysFromDrive(linked)) return "المربوط لا يعمل مع الحساب";
                if (IsAvailable(plain)) return "غير المربوط صار متاحًا";
                if (!IsAvailable(local) || PlaysFromDrive(local)) return "الموجود على الجهاز لا يعمل من ملفه";
                return null;
            });

            A("DL-06", "مسارات Google Drive على الجهاز تُعرف (My Drive، الأقراص المشتركة، اختصارات المشاركة)، وغيرها لا", () =>
            {
                foreach (string p in new[] { @"G:\My Drive\x\a.mp4", @"G:\Shared drives\قسم\a.mp4", @"G:\.shortcut-targets-by-id\1AbC\محاضرات\a.mp4", @"G:\ملفاتي\a.mp4" })
                    if (!LooksLikeGoogleDrivePath(p)) return "لم يُعرف: " + p;
                foreach (string p in new[] { @"D:\محاضرات\a.mp4", @"C:\Users\x\Videos\a.mp4" })
                    if (LooksLikeGoogleDrivePath(p)) return "عُرف خطأ: " + p;
                return null;
            });

            A("DL-07", "رابط التشغيل من Drive: المحتوى نفسه (alt=media) ويشمل الأقراص المشتركة، ويقبل التقديم (Range) برمز الحساب", () =>
            {
                string url = GoogleDrive.MediaUrl("id/1");
                if (!url.Contains("/files/id%2F1?") || !url.Contains("alt=media") || !url.Contains("supportsAllDrives=true")) return url;
                fake.Files["clip"] = new GoogleFake.FakeFile { Id = "clip", Name = "c.mp4", Mime = "video/mp4", Data = Enumerable.Range(0, 100).Select(i => (byte)i).ToArray() };
                using var h = new HttpClient(fake, false);
                var req = new HttpRequestMessage(HttpMethod.Get, GoogleDrive.MediaUrl("clip"));
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", Wait(() => Tok(false, CancellationToken.None)));
                req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(40, null);
                var res = Wait(() => h.SendAsync(req));
                byte[] body = Wait(() => res.Content.ReadAsByteArrayAsync());
                return res.StatusCode == System.Net.HttpStatusCode.PartialContent && body.Length == 60 && body[0] == 40 ? null : $"{res.StatusCode} {body.Length}";
            });

            RunDriveLectureChecks2(A, dir, fake);
        }
        finally
        {
            PickDriveForTest = null; DriveConfirmForTest = null;
            _accessToken = null;
            _settings.Account = oldAccount;
            FileCache.Clear();
            GoogleFake.Uninstall();
        }
    }
}
