namespace LecturePlayer.Data;

/// <summary>
/// الدمج بين الأجهزة: لما ملف القائمة (على OneDrive مثلًا) يتغير من جهاز تاني
/// وإحنا فاتحينه، بندمج اللي على الديسك مع اللي في الذاكرة بدل ما حد يمسح شغل التاني.
///
/// القواعد:
/// • حالة الفيديو (مكان الاستكمال، المشاهدة، الملاحظات، العلامات، المدة): الأحدث (UpdatedUtc) يكسب.
/// • كورس أو محاضرة أو فيديو اتضاف على الجهاز التاني: بيتضاف هنا.
/// • حاجة اتمسحت هنا في الجلسة دي: مبترجعش من الجهاز التاني (deletedKeys).
/// • الهيكل (الترتيب والأسماء): اللي هنا هو اللي بيتحفظ.
/// </summary>
public static class LibrarySync
{
    public sealed class Result
    {
        public int UpdatedVideos;
        public int AddedCourses;
        public int AddedGroups;
        public int AddedVideos;
        public int UpdatedInfo;
        public int AddedTopics;
        public int AddedPlaces;
        public int AddedLive;
        public int AddedBooks;
        public int UpdatedBooks;
        /// <summary>مساحة العمل (آخر تبويبات) جاءت أحدث من الجهاز الآخر — ليست تغييرًا يُعلن عنه.</summary>
        public bool UpdatedWorkspace;
        public int Total => UpdatedVideos + AddedCourses + AddedGroups + AddedVideos + UpdatedInfo + AddedTopics + AddedPlaces + AddedLive + AddedBooks + UpdatedBooks;
    }

    public static string VideoKey(VideoItem v) => "v:" + v.Path.ToUpperInvariant();
    public static string GroupKey(LectureGroup g) => "g:" + g.Id;
    public static string CourseKey(Course c) => "c:" + c.Id;
    public static string TopicKey(Topic t) => "t:" + t.Id;
    public static string PlaceKey(Place p) => "p:" + p.Id;
    public static string LinkKey(LinkedFolder l) => "k:" + l.Id;
    public static string LiveKey(LiveChannel l) => "l:" + l.Id;
    public static string SiteKey(SiteLink x) => "st:" + x.Id;
    public static string SiteGroupKey(SiteGroup x) => "sg:" + x.Id;
    public static string ShelfKey(Shelf s) => "s:" + s.Id;
    public static string BookKey(Book b) => "b:" + b.Id;
    public static string SessionKey(StudySession x) => "ss:" + x.Id;
    public static string ClassKey(ClassGroup x) => "cl:" + x.Id;
    public static string EventKey(CalendarEvent x) => "ce:" + x.Id;

    public static Result Merge(CourseLibrary local, CourseLibrary remote, ISet<string>? deletedKeys = null)
    {
        var result = new Result();
        deletedKeys ??= new HashSet<string>();
        // الترتيب يُؤخذ من الجهاز الذي عُدّل عليه أحدث (قبل أي تغيير في هذا الدمج)
        bool remotePlacesNewer = Newest(remote.Places, p => p.InfoUpdatedUtc) > Newest(local.Places, p => p.InfoUpdatedUtc);
        bool remoteCoursesNewer = Newest(remote.Courses, c => c.InfoUpdatedUtc) > Newest(local.Courses, c => c.InfoUpdatedUtc);
        ApplyTombstones(local, remote, deletedKeys, result);
        // ما حُذف هنا (في هذه الجلسة أو قبلها) لا يعود من الجهاز الآخر
        deletedKeys = new HashSet<string>(deletedKeys.Concat(local.Deleted.Keys));

        var localVideos = new Dictionary<string, VideoItem>(StringComparer.Ordinal);
        foreach (var v in local.AllVideos) localVideos.TryAdd(VideoKey(v), v);

        // 1) حالة الفيديوهات الموجودة عند الاتنين
        foreach (var rv in remote.AllVideos)
        {
            if (!localVideos.TryGetValue(VideoKey(rv), out var lv)) continue;
            if (rv.UpdatedUtc <= lv.UpdatedUtc)
            {
                // الحالة هنا أحدث: الموضع منها، لكن ملاحظة أو علامة كُتبت هناك لا تضيع، و«شوهد» من الأحدث في ختمه
                bool changed = MergeNotesAndMarks(rv, lv, local.Deleted);
                changed |= MergeWatched(rv, lv);
                changed |= MergeDriveId(rv, lv);   // ربط Google Drive من هناك لا يضيع
                if (changed) { lv.Touch(); result.UpdatedVideos++; }
                continue;
            }
            CopyState(rv, lv, local.Deleted);
            result.UpdatedVideos++;
        }

        // 1.5) المواضيع: الجديدة بتتضاف، والاسم الأحدث يكسب
        foreach (var rt in remote.Topics)
        {
            if (deletedKeys.Contains(TopicKey(rt))) continue;
            var lt = local.Topics.FirstOrDefault(t => t.Id == rt.Id);
            if (lt == null) { local.Topics.Add(rt); result.AddedTopics++; }
            else if (rt.InfoUpdatedUtc > lt.InfoUpdatedUtc) { lt.Name = rt.Name; lt.IconKey = rt.IconKey; lt.ColorHex = rt.ColorHex; lt.SeparatorBefore = rt.SeparatorBefore; lt.SeparatorTitle = rt.SeparatorTitle; lt.InfoUpdatedUtc = rt.InfoUpdatedUtc; result.UpdatedInfo++; }
        }

        // 1.55) الأماكن: الجديدة بتتضاف، والأحدث (الاسم والموضوع والفولدرات) يكسب
        foreach (var rp in remote.Places ?? new List<Place>())
        {
            if (deletedKeys.Contains(PlaceKey(rp))) continue;
            var lp = local.Places.FirstOrDefault(p => p.Id == rp.Id);
            if (lp == null) { local.Places.Add(rp); result.AddedPlaces++; }
            else if (rp.InfoUpdatedUtc > lp.InfoUpdatedUtc)
            {
                lp.Name = rp.Name; lp.IconKey = rp.IconKey; lp.ColorHex = rp.ColorHex; lp.TopicId = rp.TopicId; lp.ParentId = rp.ParentId;
                lp.InfoUpdatedUtc = rp.InfoUpdatedUtc; result.UpdatedInfo++;
            }
        }

        // 1.57) الفولدرات المتابَعة
        foreach (var rk in remote.Links ?? new List<LinkedFolder>())
        {
            if (deletedKeys.Contains(LinkKey(rk))) continue;
            var lk = local.Links.FirstOrDefault(x => x.Id == rk.Id)
                     ?? local.Links.FirstOrDefault(x => FolderLink.Norm(x.Path) == FolderLink.Norm(rk.Path));
            if (lk == null) { local.Links.Add(rk); result.UpdatedInfo++; }
            else if (rk.InfoUpdatedUtc > lk.InfoUpdatedUtc)
            {
                lk.Path = rk.Path; lk.SingleCourse = rk.SingleCourse; lk.TopicId = rk.TopicId; lk.PlaceId = rk.PlaceId; lk.Ignored = (rk.Ignored ?? new()).ToList();
                lk.InfoUpdatedUtc = rk.InfoUpdatedUtc; result.UpdatedInfo++;
            }
        }

        // 1.6) البث المباشر: القنوات الجديدة بتتضاف، والتعديل الأحدث يكسب
        foreach (var rl in remote.Live ?? new List<LiveChannel>())
        {
            if (deletedKeys.Contains(LiveKey(rl))) continue;
            var ll = local.Live.FirstOrDefault(x => x.Id == rl.Id);
            if (ll == null) { local.Live.Add(rl); result.AddedLive++; }
            else if (rl.InfoUpdatedUtc > ll.InfoUpdatedUtc)
            {
                ll.Name = rl.Name; ll.Url = rl.Url; ll.Kind = rl.Kind; ll.Group = rl.Group; ll.Tags = rl.Tags;
                ll.Logo = rl.Logo; ll.StationUuid = rl.StationUuid; ll.Referrer = rl.Referrer; ll.UserAgent = rl.UserAgent; ll.Favorite = rl.Favorite; ll.FavGroup = rl.FavGroup; ll.FavOrder = rl.FavOrder; ll.InfoUpdatedUtc = rl.InfoUpdatedUtc;
                result.UpdatedInfo++;
            }
        }

        // 1.65) «مواقعي»: المجموعات والمواقع الجديدة تُضاف، والتعديل الأحدث يكسب
        local.SiteGroups ??= new(); local.Sites ??= new();
        foreach (var rg in remote.SiteGroups ?? new List<SiteGroup>())
        {
            if (deletedKeys.Contains(SiteGroupKey(rg))) continue;
            var lg = local.SiteGroups.FirstOrDefault(x => x.Id == rg.Id);
            if (lg == null) { local.SiteGroups.Add(rg); result.UpdatedInfo++; }
            else if (rg.InfoUpdatedUtc > lg.InfoUpdatedUtc)
            {
                lg.Name = rg.Name; lg.Color = rg.Color; lg.ParentId = rg.ParentId; lg.Order = rg.Order; lg.InfoUpdatedUtc = rg.InfoUpdatedUtc;
                result.UpdatedInfo++;
            }
        }
        foreach (var rs in remote.Sites ?? new List<SiteLink>())
        {
            if (deletedKeys.Contains(SiteKey(rs))) continue;
            var ls = local.Sites.FirstOrDefault(x => x.Id == rs.Id);
            if (ls == null) { local.Sites.Add(rs); result.UpdatedInfo++; }
            else if (rs.InfoUpdatedUtc > ls.InfoUpdatedUtc)
            {
                ls.Name = rs.Name; ls.Title = rs.Title; ls.Url = rs.Url; ls.GroupId = rs.GroupId; ls.Favorite = rs.Favorite;
                ls.Order = rs.Order; ls.Icon = rs.Icon; ls.InfoUpdatedUtc = rs.InfoUpdatedUtc;
                result.UpdatedInfo++;
            }
        }

        // 1.7) الكتب
        MergeBooks(local, remote, deletedKeys, result);

        // 1.8) الجلسات والمجموعات: الجديد يُضاف، والأحدث يفوز
        local.Sessions ??= new();
        foreach (var rs in remote.Sessions ?? new List<StudySession>())
        {
            if (deletedKeys.Contains(SessionKey(rs))) continue;
            int i = local.Sessions.FindIndex(x => x.Id == rs.Id);
            if (i < 0) { local.Sessions.Add(rs); result.UpdatedInfo++; }
            else if (rs.UpdatedUtc > local.Sessions[i].UpdatedUtc) { local.Sessions[i] = rs; result.UpdatedInfo++; }
        }
        // 1.85) مواعيد التقويم: الجديد يُضاف، والأحدث يفوز
        local.Calendar ??= new();
        foreach (var re in remote.Calendar ?? new List<CalendarEvent>())
        {
            if (deletedKeys.Contains(EventKey(re))) continue;
            int i = local.Calendar.FindIndex(x => x.Id == re.Id);
            if (i < 0) { local.Calendar.Add(re); result.UpdatedInfo++; }
            else
            {
                var le = local.Calendar[i];
                // النسختان من التعديل نفسه (الحالة الغالبة عند كل حفظ): لا دمج ولا مقارنة
                if (re.UpdatedUtc == le.UpdatedUtc) continue;
                var merged = re.UpdatedUtc > le.UpdatedUtc ? CalendarPlan.MergeEvent(re, le) : CalendarPlan.MergeEvent(le, re);
                if (System.Text.Json.JsonSerializer.Serialize(merged, Storage.JsonOptions) == System.Text.Json.JsonSerializer.Serialize(le, Storage.JsonOptions)) continue;
                local.Calendar[i] = merged; result.UpdatedInfo++;
            }
        }
        if (remote.GoogleCalendar is { } rgc && (local.GoogleCalendar == null || rgc.UpdatedUtc > local.GoogleCalendar.UpdatedUtc))
            local.GoogleCalendar = rgc;
        // إعدادات المؤثرات الصوتية: الأحدث يغلب (تُطبَّق على الجهاز بعد الدمج)
        if (remote.AudioFx is { } rfx && (local.AudioFx == null || rfx.UpdatedUtc > local.AudioFx.UpdatedUtc))
            local.AudioFx = rfx;
        // إذن ولي الأمر للـVPN: الأحدث يغلب (يُنسخ لإعدادات الجهاز بعد الدمج)
        if (remote.Guard is { } rGuard && (local.Guard == null || rGuard.UpdatedUtc > local.Guard.UpdatedUtc))
            local.Guard = rGuard.Clone();
        // استثناءات مانع الإعلانات: لكل نطاق الأحدث يغلب
        local.AdAllow ??= new();
        foreach (var (host, re) in remote.AdAllow ?? new())
            if (re != null && (!local.AdAllow.TryGetValue(host, out var le) || le == null || re.UpdatedUtc > le.UpdatedUtc))
                local.AdAllow[host] = re;
        local.Classes ??= new();
        foreach (var rc in remote.Classes ?? new List<ClassGroup>())
        {
            if (deletedKeys.Contains(ClassKey(rc))) continue;
            int i = local.Classes.FindIndex(x => x.Id == rc.Id);
            if (i < 0) { local.Classes.Add(rc); result.UpdatedInfo++; }
            else if (rc.UpdatedUtc > local.Classes[i].UpdatedUtc) { local.Classes[i] = rc; result.UpdatedInfo++; }
        }

        // 2) الحاجات الجديدة اللي اتضافت على الجهاز التاني
        foreach (var rc in remote.Courses)
        {
            if (deletedKeys.Contains(CourseKey(rc))) continue;
            var lc = local.Courses.FirstOrDefault(c => c.Id == rc.Id);
            if (lc == null)
            {
                // كورس جديد كله (من غير المحاضرات/الفيديوهات اللي اتمسحت هنا)
                rc.Groups.RemoveAll(g => deletedKeys.Contains(GroupKey(g)) || local.AllGroups.Any(x => x.Id == g.Id));
                foreach (var g in rc.Groups) g.Videos.RemoveAll(v => deletedKeys.Contains(VideoKey(v)) || localVideos.ContainsKey(VideoKey(v)));
                local.Courses.Add(rc);
                result.AddedCourses++;
                foreach (var v in rc.AllVideos) localVideos.TryAdd(VideoKey(v), v);
                continue;
            }

            if (rc.InfoUpdatedUtc > lc.InfoUpdatedUtc) { CopyCourseInfo(rc, lc); result.UpdatedInfo++; }
            // إعادة التسمية تتزامن: الاسم الأحدث يفوز (لما سُمّي منذ 4.3.108)
            if (rc.NameUpdatedUtc > lc.NameUpdatedUtc && !string.IsNullOrWhiteSpace(rc.Name)) { lc.Name = rc.Name; lc.NameUpdatedUtc = rc.NameUpdatedUtc; result.UpdatedInfo++; }

            foreach (var rg in rc.Groups)
            {
                if (deletedKeys.Contains(GroupKey(rg))) continue;
                var lg = local.AllGroups.FirstOrDefault(g => g.Id == rg.Id);
                if (lg != null && rg.NameUpdatedUtc > lg.NameUpdatedUtc && !string.IsNullOrWhiteSpace(rg.Name)) { lg.Name = rg.Name; lg.NameUpdatedUtc = rg.NameUpdatedUtc; result.UpdatedInfo++; }
                if (lg != null && rg.InfoUpdatedUtc > lg.InfoUpdatedUtc)
                {
                    if (rg.IgnoredUrls is { Count: > 0 }) lg.IgnoredUrls = (lg.IgnoredUrls ?? new()).Union(rg.IgnoredUrls).ToList();
                    lg.Attachments = rg.Attachments.Select(CloneAttachment).ToList();
                    lg.SourceUrl = rg.SourceUrl;
                    lg.SourceFolder = rg.SourceFolder;
                    if (rg.LastSyncedUtc > lg.LastSyncedUtc || lg.LastSyncedUtc == null) lg.LastSyncedUtc = rg.LastSyncedUtc;
                    lg.InfoUpdatedUtc = rg.InfoUpdatedUtc;
                    result.UpdatedInfo++;
                }
                if (lg == null)
                {
                    rg.Videos.RemoveAll(v => deletedKeys.Contains(VideoKey(v)) || localVideos.ContainsKey(VideoKey(v)));
                    lc.Groups.Add(rg);
                    result.AddedGroups++;
                    foreach (var v in rg.Videos) localVideos.TryAdd(VideoKey(v), v);
                    continue;
                }

                HashSet<string>? remoteKeys = null;
                foreach (var rv in rg.Videos)
                {
                    string key = VideoKey(rv);
                    if (deletedKeys.Contains(key) || localVideos.ContainsKey(key)) continue;
                    // الملف نفسه يُرى هناك من مسار آخر (حرف قرص مختلف، أو مجلد Drive تغيّر مساره): لا يُضاف مرة ثانية بمسار
                    // لا يعمل هنا — تُدمج حالته في الفيديو الموجود، ويبقى لكل جهاز مساره الذي يعمل عنده
                    remoteKeys ??= rg.Videos.Select(VideoKey).ToHashSet(StringComparer.Ordinal);
                    if (SameFileOtherPath(lg, rv, remoteKeys) is { } same)
                    {
                        if (rv.UpdatedUtc > same.UpdatedUtc) { CopyState(rv, same, local.Deleted); result.UpdatedVideos++; }
                        else if (MergeNotesAndMarks(rv, same, local.Deleted) | MergeWatched(rv, same) | MergeDriveId(rv, same)) { same.Touch(); result.UpdatedVideos++; }
                        localVideos[key] = same;
                        continue;
                    }
                    lg.Videos.Add(rv);
                    localVideos[key] = rv;
                    result.AddedVideos++;
                }
            }
        }

        BreakShelfCycles(local);
        if (remotePlacesNewer && AdoptOrder(local.Places, remote.Places, p => p.Id)) result.UpdatedInfo++;
        if (remoteCoursesNewer && AdoptOrder(local.Courses, remote.Courses, c => c.Id)) result.UpdatedInfo++;
        MergeNotion(local, remote, localVideos);
        // مساحة العمل: الأحدث يكسب
        if (remote.Workspace != null && (local.Workspace == null || remote.Workspace.UpdatedUtc > local.Workspace.UpdatedUtc))
        {
            local.Workspace = remote.Workspace;
            result.UpdatedWorkspace = true;
        }
        return result;
    }

    /// <summary>
    /// فيديو في المحاضرة نفسها هو الملف نفسه من مسار آخر: آخر أربعة أجزاء من المسار واحدة (القاعدة نفسها التي يحدّث بها
    /// المجلد المتابَع مسار الملف)، وليس له مقابل بمساره هذا عند الجهاز الآخر، وهو المرشح الوحيد. غير ذلك ← null.
    /// </summary>
    private static VideoItem? SameFileOtherPath(LectureGroup lg, VideoItem rv, HashSet<string> remoteKeys)
    {
        if (rv.IsOnline) return null;
        string tail = FolderLink.Tail(rv.Path, 4);
        if (tail.Length == 0) return null;
        VideoItem? hit = null;
        foreach (var lv in lg.Videos)
        {
            if (lv.IsOnline || remoteKeys.Contains(VideoKey(lv)) || FolderLink.Tail(lv.Path, 4) != tail) continue;
            if (hit != null) return null;
            hit = lv;
        }
        return hit;
    }

    /// <summary>
    /// ربط نوشن: أرقام الصفوف والمربعات اللي جهاز تاني عملها بتتاخد (عشان مانعملش صف تاني لنفس الكورس)،
    /// والخطة (الموعد والحضور والمهام) الأحدث تكسب.
    /// </summary>
    private static void MergeNotion(CourseLibrary local, CourseLibrary remote, Dictionary<string, VideoItem> localVideos)
    {
        // موضوع اتعمل من جديد على الجهاز التاني (شكل أحدث): الربط الجديد وأرقامه كلها تكسب
        var rebuilt = new HashSet<string>();
        foreach (var rt in remote.Topics)
        {
            if (rt.Notion == null) continue;
            var lt = local.Topics.FirstOrDefault(t => t.Id == rt.Id);
            if (lt == null) continue;
            if (lt.Notion == null || (lt.Notion.PageId != rt.Notion.PageId && rt.Notion.CreatedUtc > lt.Notion.CreatedUtc))
            {
                if (lt.Notion != null) rebuilt.Add(lt.Id);
                lt.Notion = rt.Notion;
            }
            else if (lt.Notion.PageId == rt.Notion.PageId)
            {
                lt.Notion.LogDbId ??= rt.Notion.LogDbId;
                lt.Notion.LogDsId ??= rt.Notion.LogDsId;
                if (rt.Notion.PlanPulledUtc > (lt.Notion.PlanPulledUtc ?? DateTime.MinValue)) lt.Notion.PlanPulledUtc = rt.Notion.PlanPulledUtc;
            }
        }
        foreach (var rc in remote.Courses)
        {
            var lc = local.Courses.FirstOrDefault(c => c.Id == rc.Id);
            if (lc == null) continue;
            bool force = lc.TopicId != null && rebuilt.Contains(lc.TopicId);
            if (force || (lc.NotionPageId == null && rc.NotionPageId != null))
            {
                lc.NotionPageId = rc.NotionPageId; lc.NotionDsId = rc.NotionDsId;
                lc.NotionLecturesDbId = rc.NotionLecturesDbId; lc.NotionLecturesDsId = rc.NotionLecturesDsId;
            }
            else if (lc.NotionLecturesDsId == null && rc.NotionLecturesDsId != null && lc.NotionPageId == rc.NotionPageId)
            { lc.NotionLecturesDbId = rc.NotionLecturesDbId; lc.NotionLecturesDsId = rc.NotionLecturesDsId; }
            foreach (var rg in rc.Groups)
            {
                var lg = local.AllGroups.FirstOrDefault(g => g.Id == rg.Id);
                if (lg == null) continue;
                if (force || (lg.NotionPageId == null && rg.NotionPageId != null))
                {
                    lg.NotionPageId = rg.NotionPageId; lg.NotionDsId = rg.NotionDsId; lg.NotionNotesBlockId = rg.NotionNotesBlockId;
                    foreach (var rv in rg.Videos)
                        if (localVideos.TryGetValue(VideoKey(rv), out var fv)) fv.NotionBlockId = rv.NotionBlockId;
                }
                lg.NotionNotesBlockId ??= rg.NotionNotesBlockId;
                if (rg.Plan != null && (lg.Plan == null || rg.Plan.UpdatedUtc > lg.Plan.UpdatedUtc)) lg.Plan = rg.Plan.Clone();
            }
        }
        foreach (var rv in remote.AllVideos)
            if (rv.NotionBlockId != null && localVideos.TryGetValue(VideoKey(rv), out var lv) && lv.NotionBlockId == null)
                lv.NotionBlockId = rv.NotionBlockId;
    }

    /// <summary>
    /// الرفوف والكتب: الجديد بيتضاف، والبيانات الأحدث تكسب، والصفحات المقروءة بتتجمّع من الجهازين (مفيش تعارض)،
    /// والمكان (آخر صفحة والتكبير) والعلامات من الأحدث.
    /// </summary>
    private static void MergeBooks(CourseLibrary local, CourseLibrary remote, ISet<string> deletedKeys, Result result)
    {
        foreach (var rs in remote.Shelves ?? new List<Shelf>())
        {
            if (deletedKeys.Contains(ShelfKey(rs))) continue;
            var ls = local.Shelves.FirstOrDefault(x => x.Id == rs.Id);
            if (ls == null) { local.Shelves.Add(rs); result.UpdatedInfo++; }
            else if (rs.InfoUpdatedUtc > ls.InfoUpdatedUtc)
            {
                ls.Name = rs.Name; ls.IconKey = rs.IconKey; ls.ColorHex = rs.ColorHex; ls.ParentId = rs.ParentId; ls.SourceFolder = rs.SourceFolder; ls.Kind = rs.Kind;
                ls.InfoUpdatedUtc = rs.InfoUpdatedUtc; result.UpdatedInfo++;
            }
        }
        foreach (var rb in remote.Books ?? new List<Book>())
        {
            if (deletedKeys.Contains(BookKey(rb))) continue;
            var lb = local.Books.FirstOrDefault(x => x.Id == rb.Id);
            if (lb == null) { local.Books.Add(rb); result.AddedBooks++; continue; }
            if (MergeBook(lb, rb)) result.UpdatedBooks++;
        }
    }

    /// <summary>بيدمج نسخة الكتاب التانية في دي. true لو حاجة اتغيرت.</summary>
    public static bool MergeBook(Book target, Book other)
    {
        bool changed = false;
        if (other.InfoUpdatedUtc > target.InfoUpdatedUtc)
        {
            target.Title = other.Title; target.Author = other.Author; target.ShelfId = other.ShelfId;
            target.IconKey = other.IconKey; target.ColorHex = other.ColorHex;
            target.LectureId = other.LectureId; target.CourseId = other.CourseId;
            target.InfoUpdatedUtc = other.InfoUpdatedUtc;
            changed = true;
        }
        var read = target.Read;
        string before = read.ToString();
        read.UnionWith(other.Read);
        string after = read.ToString();
        if (after != before) { target.ReadPages = after; changed = true; }
        if (target.PageCount <= 0 && other.PageCount > 0) { target.PageCount = other.PageCount; changed = true; }
        if (target.Chapters.Count == 0 && other.Chapters.Count > 0) { target.Chapters = other.Chapters.ToList(); changed = true; }
        if (string.IsNullOrEmpty(target.Fingerprint) && !string.IsNullOrEmpty(other.Fingerprint)) { target.Fingerprint = other.Fingerprint; changed = true; }
        if (other.ProgressUtc > target.ProgressUtc)
        {
            target.LastPage = other.LastPage; target.LastTop = other.LastTop; target.LastLeft = other.LastLeft;
            target.Zoom = other.Zoom; target.Spread = other.Spread; target.RightToLeft = other.RightToLeft;
            target.MarkedDone = other.MarkedDone; target.Notes = other.Notes; target.LastOpenedUtc = other.LastOpenedUtc;
            target.InkCount = other.InkCount;
            var marks = other.Marks.ToList();
            // علامة اتعملت هنا بعد آخر تغيير هناك: تفضل
            marks.AddRange(target.Marks.Where(m => m.CreatedUtc > other.ProgressUtc && marks.All(x => x.Id != m.Id)));
            target.Marks = marks.OrderBy(m => m.Page).ToList();
            var hls = other.Highlights.ToList();
            hls.AddRange(target.Highlights.Where(h => h.CreatedUtc > other.ProgressUtc && hls.All(x => x.Id != h.Id)));
            target.Highlights = hls.OrderBy(h => h.Page).ToList();
            target.LastCfi = other.LastCfi;
            target.ProgressUtc = other.ProgressUtc;
            changed = true;
        }
        return changed;
    }

    /// <summary>مفاتيح كل ما في المكتبة الآن (لمعرفة ما عاد بعد حذفه).</summary>
    public static HashSet<string> AllKeys(CourseLibrary lib)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in lib.Courses) keys.Add(CourseKey(c));
        foreach (var g in lib.AllGroups) keys.Add(GroupKey(g));
        foreach (var v in lib.AllVideos) { keys.Add(VideoKey(v)); foreach (var b in v.Bookmarks) keys.Add(BookmarkKey(b)); }
        foreach (var t in lib.Topics) keys.Add(TopicKey(t));
        foreach (var p in lib.Places) keys.Add(PlaceKey(p));
        foreach (var l in lib.Links) keys.Add(LinkKey(l));
        foreach (var l in lib.Live) keys.Add(LiveKey(l));
        foreach (var x in lib.Sites ?? new()) keys.Add(SiteKey(x));
        foreach (var x in lib.SiteGroups ?? new()) keys.Add(SiteGroupKey(x));
        foreach (var x in lib.Shelves) keys.Add(ShelfKey(x));
        foreach (var b in lib.Books) keys.Add(BookKey(b));
        foreach (var x in lib.Sessions) keys.Add(SessionKey(x));
        foreach (var x in lib.Classes) keys.Add(ClassKey(x));
        foreach (var x in lib.Calendar ?? new()) keys.Add(EventKey(x));
        return keys;
    }

    /// <summary>يحذف من المكتبة العنصر صاحب المفتاح (إن وُجد). true لو حُذف.</summary>
    public static bool RemoveByKey(CourseLibrary lib, string key)
    {
        int colon = key.IndexOf(':');
        if (colon <= 0) return false;
        string kind = key[..colon], id = key[(colon + 1)..];
        switch (kind)
        {
            case "c": return lib.Courses.RemoveAll(c => c.Id == id) > 0;
            case "g": { bool any = false; foreach (var c in lib.Courses) any |= c.Groups.RemoveAll(g => g.Id == id) > 0; return any; }
            case "v": { bool any = false; foreach (var g in lib.AllGroups) any |= g.Videos.RemoveAll(v => VideoKey(v) == key) > 0; return any; }
            case "bm": { bool any = false; foreach (var v in lib.AllVideos) any |= v.Bookmarks.RemoveAll(b => b.Id == id) > 0; return any; }
            case "t": return lib.Topics.RemoveAll(t => t.Id == id) > 0;
            case "p": { var p = lib.Places.FirstOrDefault(x => x.Id == id); if (p == null) return false; lib.RemovePlace(p, touch: false); return true; }
            case "k": return lib.Links.RemoveAll(l => l.Id == id) > 0;
            case "l": return lib.Live.RemoveAll(l => l.Id == id) > 0;
            case "st": return lib.Sites?.RemoveAll(x => x.Id == id) > 0;
            case "sg":
                {
                    // مواقع المجموعة المحذوفة تبقى «بلا مجموعة»
                    bool any = lib.SiteGroups?.RemoveAll(x => x.Id == id) > 0;
                    foreach (var x in lib.Sites ?? new()) if (x.GroupId == id) x.GroupId = null;
                    return any;
                }
            case "s": return lib.Shelves.RemoveAll(x => x.Id == id) > 0;
            case "b": return lib.Books.RemoveAll(b => b.Id == id) > 0;
            case "ss": return lib.Sessions.RemoveAll(x => x.Id == id) > 0;
            case "cl": return lib.Classes.RemoveAll(x => x.Id == id) > 0;
            case "ce": return lib.Calendar?.RemoveAll(x => x.Id == id) > 0;
        }
        return false;
    }

    /// <summary>
    /// الحذف يتزامن: ما حذفه الجهاز الآخر (وسجّله في الملف) يُحذف هنا، إلا ما أُعيد هنا بالتراجع بعد ذلك الحذف.
    /// وما أعاده الجهاز الآخر بعد حذفنا له تُرفع عنه علامة الحذف فيعود مع الدمج. والعلامات الأقدم من 180 يومًا تُنسى.
    /// </summary>
    private static void ApplyTombstones(CourseLibrary local, CourseLibrary remote, ISet<string> sessionDeleted, Result result)
    {
        local.Deleted ??= new(); local.Kept ??= new();
        var remoteDeleted = remote.Deleted ?? new(); var remoteKept = remote.Kept ?? new();

        // أُعيد هناك بعد حذفنا: الإعادة الأحدث تفوز
        foreach (var (key, at) in remoteKept)
        {
            if (local.Deleted.TryGetValue(key, out var del) && at > del) { local.Deleted.Remove(key); sessionDeleted.Remove(key); }
            if (!local.Kept.TryGetValue(key, out var mine) || at > mine) local.Kept[key] = at;
        }
        // حُذف هناك
        foreach (var (key, at) in remoteDeleted)
        {
            if (local.Kept.TryGetValue(key, out var kept) && kept > at) continue;   // أعدناه هنا بعد ذلك الحذف
            if (RemoveByKey(local, key)) result.UpdatedInfo++;
            if (!local.Deleted.TryGetValue(key, out var mine) || at > mine) local.Deleted[key] = at;
        }
        var old = DateTime.UtcNow.AddDays(-180);
        foreach (string k in local.Deleted.Where(x => x.Value < old).Select(x => x.Key).ToList()) local.Deleted.Remove(k);
        foreach (string k in local.Kept.Where(x => x.Value < old).Select(x => x.Key).ToList()) local.Kept.Remove(k);
    }

    private static DateTime Newest<T>(IEnumerable<T>? items, Func<T, DateTime> at) =>
        items?.Select(at).DefaultIfEmpty(DateTime.MinValue).Max() ?? DateTime.MinValue;

    /// <summary>
    /// ترتيب الأماكن والكورسات لم يكن يتزامن: الجديد يُلحق بالآخر، فيظهر الترتيب على كل جهاز مختلفًا.
    /// الآن يُرتَّب ما هنا بترتيب الجهاز الأحدث تعديلًا، وما ليس عنده يبقى بعده بترتيبه هنا.
    /// </summary>
    internal static bool AdoptOrder<T>(List<T> local, List<T> remote, Func<T, string> id)
    {
        var rank = new Dictionary<string, int>();
        for (int i = 0; i < remote.Count; i++) rank.TryAdd(id(remote[i]), i);
        var sorted = local.Select((x, i) => (x, i)).OrderBy(t => rank.TryGetValue(id(t.x), out int r) ? r : remote.Count + t.i).Select(t => t.x).ToList();
        if (sorted.SequenceEqual(local)) return false;
        local.Clear(); local.AddRange(sorted);
        return true;
    }

    /// <summary>رفّان كلٌّ منهما أب للآخر (بعد دمج جهازين): تُفكّ الحلقة بإخراج أحدهما إلى الجذر، فلا يختفيان بكتبهما.</summary>
    public static void BreakShelfCycles(CourseLibrary lib)
    {
        if (lib.Shelves == null) return;
        var byId = new Dictionary<string, Shelf>();
        foreach (var s in lib.Shelves) byId.TryAdd(s.Id, s);
        foreach (var s in lib.Shelves)
        {
            var seen = new HashSet<string> { s.Id };
            var cur = s;
            while (cur.ParentId != null && byId.TryGetValue(cur.ParentId, out var parent))
            {
                if (!seen.Add(parent.Id)) { cur.ParentId = null; break; }   // حلقة
                cur = parent;
            }
        }
    }

    /// <summary>
    /// بعد التراجع: الهيكل بيرجع لورا، لكن حالة المشاهدة والعلامات والملاحظات الأحدث تفضل.
    /// </summary>
    /// <summary>
    /// التراجع يعيد لقطة أقدم من المكتبة، لكنه لا يتراجع عمّا في نوشن: صفوف أنشأتها المزامنة بعد اللقطة ما زالت هناك.
    /// فما عاد من دورات ومحاضرات وفيديوهات موضوعٍ ربطُه بنوشن هو نفسه في اللقطة والآن (صفحة الموضوع نفسها) يأخذ معرّفات
    /// صفوفه الحالية — وإلا أنشأت المزامنة التالية صفوفًا مكررة ووسمت الأصلية «اتشال من مسار».
    /// الموضوع الذي لم يكن مربوطًا في اللقطة يبقى غير مربوط (التراجع عن الربط نفسه كما هو).
    /// </summary>
    public static void CarryNotionIds(CourseLibrary restored, CourseLibrary current)
    {
        foreach (var rt in restored.Topics)
        {
            if (rt.Notion is not { PageId.Length: > 0 } link) continue;
            if (current.Topics.FirstOrDefault(x => x.Id == rt.Id)?.Notion is not { } now || now.PageId != link.PageId) continue;
            // الربط نفسه: ما أُنشئ بعد اللقطة لصفحة الموضوع نفسها (قاعدة السجل، آخر سحب للخطة) يبقى
            if (now.CoursesDsId == link.CoursesDsId)
            {
                link.LogDbId ??= now.LogDbId; link.LogDsId ??= now.LogDsId;
                if (now.PlanPulledUtc > (link.PlanPulledUtc ?? DateTime.MinValue)) link.PlanPulledUtc = now.PlanPulledUtc;
            }
            foreach (var rc in restored.Courses.Where(c => c.TopicId == rt.Id))
            {
                var cc = current.Courses.FirstOrDefault(c => c.Id == rc.Id);
                if (cc?.NotionPageId == null || cc.NotionDsId != link.CoursesDsId) continue;   // صف الدورة الحالي ليس في قاعدة هذا الموضوع
                if (rc.NotionPageId == null || rc.NotionDsId != link.CoursesDsId)
                { rc.NotionPageId = cc.NotionPageId; rc.NotionDsId = cc.NotionDsId; rc.NotionLecturesDbId = cc.NotionLecturesDbId; rc.NotionLecturesDsId = cc.NotionLecturesDsId; }
                else if (rc.NotionPageId == cc.NotionPageId && rc.NotionLecturesDsId == null)
                { rc.NotionLecturesDbId = cc.NotionLecturesDbId; rc.NotionLecturesDsId = cc.NotionLecturesDsId; }
                if (rc.NotionPageId != cc.NotionPageId || rc.NotionLecturesDsId == null) continue;
                foreach (var rg in rc.Groups)
                {
                    var cg = cc.Groups.FirstOrDefault(g => g.Id == rg.Id);
                    if (cg?.NotionPageId == null || cg.NotionDsId != rc.NotionLecturesDsId) continue;
                    if (rg.NotionPageId == null || rg.NotionDsId != rc.NotionLecturesDsId)
                    { rg.NotionPageId = cg.NotionPageId; rg.NotionDsId = cg.NotionDsId; rg.NotionNotesBlockId = cg.NotionNotesBlockId; }
                    if (rg.NotionPageId != cg.NotionPageId) continue;
                    rg.NotionNotesBlockId ??= cg.NotionNotesBlockId;
                    foreach (var rv in rg.Videos.Where(v => v.NotionBlockId == null))
                        if (cg.Videos.FirstOrDefault(v => VideoKey(v) == VideoKey(rv))?.NotionBlockId is { } block) rv.NotionBlockId = block;
                }
            }
        }
    }

    public static int CopyNewerStates(CourseLibrary target, CourseLibrary source)
    {
        foreach (var tb in target.Books)
            if (source.Books.FirstOrDefault(x => x.Id == tb.Id) is { } sb && sb.ProgressUtc > tb.ProgressUtc)
            {
                var info = (tb.Title, tb.Author, tb.ShelfId, tb.IconKey, tb.ColorHex, tb.InfoUpdatedUtc);
                MergeBook(tb, sb);
                (tb.Title, tb.Author, tb.ShelfId, tb.IconKey, tb.ColorHex, tb.InfoUpdatedUtc) = info; // التراجع بيرجّع البيانات، التقدم بس اللي يفضل
            }
        var src = new Dictionary<string, VideoItem>(StringComparer.Ordinal);
        foreach (var v in source.AllVideos) src.TryAdd(VideoKey(v), v);
        int n = 0;
        foreach (var v in target.AllVideos)
        {
            if (!src.TryGetValue(VideoKey(v), out var s) || s.UpdatedUtc <= v.UpdatedUtc) continue;
            CopyState(s, v);
            n++;
        }
        return n;
    }

    /// <summary>بيانات الكورس (الحالة، الوسوم، الموعد…) — مش الاسم ولا الهيكل.</summary>
    public static void CopyCourseInfo(Course from, Course to)
    {
        to.Status = from.Status;
        to.Priority = from.Priority;
        to.IconKey = from.IconKey;
        to.UdemyId = from.UdemyId;
        to.ColorHex = from.ColorHex;
        to.Tags = from.Tags.ToList();
        to.Instructor = from.Instructor;
        to.SourceUrl = from.SourceUrl;
        to.Goal = from.Goal;
        to.Deadline = from.Deadline;
        to.StudyDays = from.StudyDays.ToList();
        to.Rate = from.Rate;
        to.AudioPreset = from.AudioPreset;
        to.TopicId = from.TopicId;
        to.PlaceId = from.PlaceId;
        to.SourceFolder = from.SourceFolder;
        to.InfoUpdatedUtc = from.InfoUpdatedUtc;
    }

    private static Attachment CloneAttachment(Attachment a) =>
        new() { Id = a.Id, Name = a.Name, Target = a.Target, RelativePath = a.RelativePath, DriveId = a.DriveId };

    private static Bookmark Clone(Bookmark b) => new()
    {
        Id = b.Id, TimeMs = b.TimeMs, Note = b.Note, CreatedUtc = b.CreatedUtc,
        ReviewDueUtc = b.ReviewDueUtc, ReviewStage = b.ReviewStage
    };

    public static string BookmarkKey(Bookmark b) => "bm:" + b.Id;

    /// <summary>
    /// ملاحظة أو علامة موجودة في <paramref name="other"/> وليست في <paramref name="target"/> تُضاف إليه (ما لم تُحذف العلامة عمدًا).
    /// لا يمسّ الموضع ولا المشاهدة. true لو تغيّر شيء.
    /// </summary>
    private static bool MergeNotesAndMarks(VideoItem other, VideoItem target, IDictionary<string, DateTime>? deleted)
    {
        bool changed = false;
        if (string.IsNullOrWhiteSpace(target.Notes) && !string.IsNullOrWhiteSpace(other.Notes)) { target.Notes = other.Notes; changed = true; }
        foreach (var b in other.Bookmarks)
        {
            if (target.Bookmarks.Any(x => x.Id == b.Id) || deleted?.ContainsKey(BookmarkKey(b)) == true) continue;
            target.Bookmarks.Add(Clone(b));
            changed = true;
        }
        if (changed) target.Bookmarks = target.Bookmarks.OrderBy(b => b.TimeMs).ToList();
        return changed;
    }

    /// <summary>
    /// «شوهد» بين نسختين: إن اتفقتا فلا تعارض. وإلا فالأحدث في ختم «شوهد» (WatchedUtc) يفوز، والمختومة تفوز على غير المختومة
    /// (نسخة من إصدار قديم)، وبلا ختم في الاثنتين تبقى «شوهد» (المشاهدة لا تُلغى إلا بأمر صريح، وهو يُختم).
    /// <paramref name="a"/> هي النسخة الأحدث تعديلًا، فلها التعادل.
    /// </summary>
    internal static (bool Watched, DateTime? At) WatchedWinner(VideoItem a, VideoItem b)
    {
        DateTime? at = a.WatchedUtc > b.WatchedUtc ? a.WatchedUtc : b.WatchedUtc ?? a.WatchedUtc;
        if (a.Watched == b.Watched) return (a.Watched, at);
        if (a.WatchedUtc is { } x && b.WatchedUtc is { } y) return x >= y ? (a.Watched, x) : (b.Watched, y);
        if (a.WatchedUtc != null) return (a.Watched, a.WatchedUtc);
        if (b.WatchedUtc != null) return (b.Watched, b.WatchedUtc);
        return (true, null);
    }

    /// <summary>يأخذ في target «شوهد» من other إن كان ختمها هناك أحدث. true لو تغيّر.</summary>
    private static bool MergeWatched(VideoItem other, VideoItem target)
    {
        var (w, at) = WatchedWinner(target, other);
        if (w == target.Watched && at == target.WatchedUtc) return false;
        bool flipped = w != target.Watched;
        target.Watched = w; target.WatchedUtc = at;
        return flipped;
    }

    /// <summary>ربط Google Drive من الجهاز الآخر يصل إلى هنا إن لم يكن الفيديو مربوطًا.</summary>
    private static bool MergeDriveId(VideoItem from, VideoItem to)
    {
        if (to.DriveId != null || from.DriveId == null) return false;
        to.DriveId = from.DriveId;
        return true;
    }

    private static void CopyState(VideoItem from, VideoItem to, IDictionary<string, DateTime>? deleted = null)
    {
        to.LastPositionMs = from.LastPositionMs;
        (to.Watched, to.WatchedUtc) = WatchedWinner(from, to);
        to.IsNew = from.IsNew;
        // الأحدث يفوز، لكن ملاحظة مكتوبة لا تُمحى بملاحظة فارغة، وعلامة لم تُحذف عمدًا لا تسقط
        string? keepNotes = to.Notes;
        var keepMarks = to.Bookmarks;
        to.Notes = string.IsNullOrWhiteSpace(from.Notes) ? keepNotes : from.Notes;
        to.Bookmarks = from.Bookmarks.Where(b => deleted?.ContainsKey(BookmarkKey(b)) != true).Select(Clone).ToList();
        foreach (var b in keepMarks)
            if (to.Bookmarks.All(x => x.Id != b.Id) && deleted?.ContainsKey(BookmarkKey(b)) != true) to.Bookmarks.Add(b);
        to.Bookmarks = to.Bookmarks.OrderBy(b => b.TimeMs).ToList();
        if (from.DurationMs > 0) to.DurationMs = from.DurationMs;
        if (!string.IsNullOrWhiteSpace(from.Title)) to.Title = from.Title;
        if (from.DriveId != null) to.DriveId = from.DriveId;
        to.UpdatedUtc = from.UpdatedUtc;
    }
}
