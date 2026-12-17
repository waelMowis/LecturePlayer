using System.Security.Cryptography;
using System.Text.Json;

namespace LecturePlayer.Data;

/// <summary>
/// مزامنة مجلد الحساب على الجهاز مع مجلد «مسار» في Google Drive الخاص بالمستخدم — ملفًا ملفًا، في الاتجاهين.
///
/// كل ما في المجلد المحلي (المكتبات في مجلداتها «مسار - ‹الاسم›» وكل ملفاتها) يُرفع، وكل ما في Drive ينزل.
/// «مسار» نفسه يعمل على الملفات المحلية كعادته (بلا إنترنت أيضًا)، ودمج التغييرات من جهاز آخر يتم كما يتم مع
/// مجلد OneDrive / Google Drive المتزامن: ملف المكتبة يُدمج، وسجل المذاكرة ملف لكل جهاز.
///
/// القواعد:
/// • تغيّر هنا فقط ← يُرفع. تغيّر هناك فقط ← ينزل. لم يتغيّر ← لا شيء.
/// • تغيّر في الجهتين: ملف المكتبة يُدمج (لا يضيع شيء من الطرفين)؛ وغيره يبقى ما هنا، ويُنزَّل ما هناك نسخة بجواره باسم الجهاز الآخر.
/// • حُذف هنا ولم يتغيّر هناك ← سلة مهملات Drive (يُسترجع منها). حُذف هناك ولم يتغيّر هنا ← سلة مهملات ويندوز.
///   وتعديل في جهة يغلب حذفًا في الأخرى. وحذف عدد كبير دفعة واحدة يتوقف وينتظر موافقة المستخدم.
/// </summary>
public sealed class DriveMirror
{
    public const string RootName = "مسار";
    private readonly GoogleDrive _drive;
    private readonly string _root, _stateFile;
    private State _state;

    public DriveMirror(GoogleDrive drive, string localRoot, string stateFile)
    {
        _drive = drive; _root = Path.GetFullPath(localRoot); _stateFile = stateFile;
        _state = LoadState(stateFile);
    }

    public string LocalRoot => _root;

    /// <summary>مجلد الدورات المرفوعة داخل مجلد المكتبة: فيديوهاتها لا تنزل كلها، بل عند تشغيلها (وحذف نسختها المحلية ليس حذفًا لها).</summary>
    public const string UploadedCoursesFolder = "دورات مرفوعة";
    public static bool IsLazy(string rel) => rel.Contains("/" + UploadedCoursesFolder + "/", StringComparison.OrdinalIgnoreCase)
                                             || rel.StartsWith(UploadedCoursesFolder + "/", StringComparison.OrdinalIgnoreCase);

    /// <summary>ملفات في Drive لم تنزل (دورات مرفوعة): تنزل عند الطلب.</summary>
    public Dictionary<string, GoogleDrive.RemoteFile> RemoteOnly { get; } = new(StringComparer.OrdinalIgnoreCase);

    public sealed class Entry
    {
        public string Id { get; set; } = "";
        public string? Md5 { get; set; }
        public long LocalSize { get; set; }
        public long LocalTicks { get; set; }
    }

    public sealed class State
    {
        public string? RootId { get; set; }
        public Dictionary<string, Entry> Files { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Folders { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Sessions { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public DateTime LastSyncUtc { get; set; }
    }

    public sealed class Report
    {
        public int Uploaded, Downloaded, Merged, ConflictCopies, TrashedRemote, RecycledLocal, Skipped;
        public List<string> Errors { get; } = new();
        /// <summary>حذف كثير دفعة واحدة لم يُنفَّذ (ينتظر موافقة المستخدم): عددها.</summary>
        public int HeldDeletions;
        public int Changes => Uploaded + Downloaded + Merged + ConflictCopies + TrashedRemote + RecycledLocal;
        public override string ToString() => $"up {Uploaded}, down {Downloaded}, merged {Merged}, conflicts {ConflictCopies}, trashed {TrashedRemote}, recycled {RecycledLocal}, held {HeldDeletions}, errors {Errors.Count}";
    }

    /// <summary>للفحص الآلي: حذف الملف المحلي (الافتراضي سلة مهملات ويندوز).</summary>
    internal static Action<string> RecycleFile = path =>
    {
        try { Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin); }
        catch (Exception ex) when (ex is not OperationCanceledException) { File.Delete(path); }
    };

    /// <summary>ملفات لا تُزامن: مؤقتة، أو أقفال Office، أو أجزاء تنزيل لم تكتمل.</summary>
    public static bool Ignored(string relPath)
    {
        string name = Path.GetFileName(relPath);
        return name.EndsWith(".masar-part", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
               || name.StartsWith("~$", StringComparison.Ordinal) || name.EndsWith("~", StringComparison.Ordinal)
               || name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) || name.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase)
               || name.Contains(".unreadable-", StringComparison.OrdinalIgnoreCase);
    }

    // ------------------------------------------------------------------ المزامنة

    /// <param name="allowMassDelete">true = حذف كثير وافق عليه المستخدم.</param>
    public async Task<Report> SyncAsync(CancellationToken ct, Action<string>? status = null, bool allowMassDelete = false)
    {
        var report = new Report();
        Directory.CreateDirectory(_root);

        // 1) ما في Drive: مجلد «مسار» وكل ما تحته، بمسار نسبي
        var all = await _drive.ListAllAsync(ct);
        var byId = all.ToDictionary(f => f.Id);
        var rootCandidates = all.Where(f => f.IsFolder && f.Name == RootName && (f.Parent == null || !byId.ContainsKey(f.Parent))).OrderBy(f => f.ModifiedUtc).ToList();
        var rootFolder = rootCandidates.FirstOrDefault(f => f.Id == _state.RootId) ?? rootCandidates.FirstOrDefault();
        if (rootFolder == null)
        {
            rootFolder = await _drive.CreateFolderAsync(RootName, null, ct);
            all.Add(rootFolder); byId[rootFolder.Id] = rootFolder;
        }
        if (_state.RootId != rootFolder.Id) { _state.RootId = rootFolder.Id; _state.Folders.Clear(); }

        var remote = new Dictionary<string, GoogleDrive.RemoteFile>(StringComparer.OrdinalIgnoreCase);
        var folders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [""] = rootFolder.Id };
        string? RelOf(GoogleDrive.RemoteFile f)
        {
            var parts = new List<string>();
            var cur = f;
            for (int depth = 0; depth < 64; depth++)
            {
                if (cur.Id == rootFolder.Id) { parts.Reverse(); return string.Join("/", parts); }
                parts.Add(cur.Name);
                if (cur.Parent == null || !byId.TryGetValue(cur.Parent, out var p)) return null;
                cur = p;
            }
            return null;
        }
        foreach (var f in all)
        {
            if (f.Id == rootFolder.Id) continue;
            string? rel = RelOf(f);
            if (rel == null || rel.Length == 0) continue;
            if (f.IsFolder) { folders.TryAdd(rel, f.Id); continue; }
            if (Ignored(rel)) continue;
            // ملفان بالمسار نفسه (رفعهما جهازان في اللحظة نفسها): يُعتمد المعروف، وإلا الأحدث
            if (remote.TryGetValue(rel, out var prev))
            {
                bool keepPrev = _state.Files.TryGetValue(rel, out var e0) ? e0.Id == prev.Id : prev.ModifiedUtc >= f.ModifiedUtc;
                if (keepPrev) continue;
            }
            remote[rel] = f;
        }
        foreach (var kv in folders) _state.Folders[kv.Key] = kv.Value;

        // 2) ما على الجهاز
        var local = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(_root, path).Replace('\\', '/');
            if (!Ignored(rel)) local[rel] = new FileInfo(path);
        }

        // 3) الخطة
        var uploads = new List<(string Rel, string? ExistingId)>();
        var downloads = new List<(string Rel, GoogleDrive.RemoteFile R)>();
        var conflicts = new List<(string Rel, GoogleDrive.RemoteFile R)>();
        var trashRemote = new List<string>();
        var recycleLocal = new List<string>();
        foreach (string rel in local.Keys.Union(remote.Keys, StringComparer.OrdinalIgnoreCase).Union(_state.Files.Keys, StringComparer.OrdinalIgnoreCase).ToList())
        {
            local.TryGetValue(rel, out var lf);
            remote.TryGetValue(rel, out var rf);
            _state.Files.TryGetValue(rel, out var e);
            bool lChanged = lf != null && (e == null || lf.Length != e.LocalSize || lf.LastWriteTimeUtc.Ticks != e.LocalTicks);
            bool rChanged = rf != null && (e == null || rf.Id != e.Id || rf.Md5 != e.Md5);

            if (lf == null && rf == null) { _state.Files.Remove(rel); continue; }
            if (lf == null && IsLazy(rel))
            {
                // دورة مرفوعة: غيابها هنا ليس حذفًا (لم تنزل، أو حُذفت نسختها المحلية لتوفير المساحة)
                if (e != null && (rf == null || !rChanged)) _state.Files.Remove(rel);
                if (rf != null) RemoteOnly[rel] = rf;
                continue;
            }
            if (lf != null && rf != null)
            {
                if (e == null)
                {
                    // موجود في الجهتين ولا سجل له (أول مزامنة): متطابق؟ يُسجَّل فقط
                    if (rf.Md5 != null && rf.Md5 == Md5(lf.FullName)) { Record(rel, rf, lf); continue; }
                    conflicts.Add((rel, rf)); continue;
                }
                if (lChanged && rChanged)
                {
                    if (rf.Md5 != null && rf.Md5 == Md5(lf.FullName)) { Record(rel, rf, lf); continue; }
                    conflicts.Add((rel, rf)); continue;
                }
                if (lChanged) { uploads.Add((rel, rf.Id)); continue; }
                if (rChanged) { downloads.Add((rel, rf)); continue; }
                continue;
            }
            if (lf != null)   // ليس في Drive
            {
                if (e == null || lChanged) uploads.Add((rel, null));   // جديد، أو عُدّل هنا بعد حذفه هناك: التعديل يغلب
                else recycleLocal.Add(rel);                           // حُذف هناك ولم يتغيّر هنا
                continue;
            }
            // ليس على الجهاز
            if (e == null || rChanged) downloads.Add((rel, rf!));    // جديد، أو عُدّل هناك بعد حذفه هنا
            else trashRemote.Add(rel);                                // حُذف هنا ولم يتغيّر هناك
        }

        int tracked = Math.Max(1, _state.Files.Count);
        int deletions = trashRemote.Count + recycleLocal.Count;
        if (deletions > 0 && !allowMassDelete && deletions > Math.Max(10, tracked * 3 / 10))
        {
            report.HeldDeletions = deletions;
            Log.Info($"drive mirror: {deletions} deletions held for confirmation (tracked {tracked})");
            trashRemote.Clear(); recycleLocal.Clear();
        }

        foreach (string rel in RemoteOnly.Keys.ToList()) if (!remote.ContainsKey(rel) || File.Exists(Full(rel))) RemoteOnly.Remove(rel);

        // 4) التنفيذ — كل عنصر مستقل: خطأ في ملف لا يوقف الباقي
        async Task Step(string what, string rel, Func<Task> act)
        {
            ct.ThrowIfCancellationRequested();
            status?.Invoke(what + ": " + Path.GetFileName(rel));
            try { await act(); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { report.Errors.Add(rel + ": " + ex.Message); Log.Info($"drive mirror {what} {rel}: {ex.Message}"); }
        }

        foreach (var (rel, existing) in uploads)
            await Step("رفع", rel, async () => { await Upload(rel, existing, ct); report.Uploaded++; });
        foreach (var (rel, rf) in downloads)
            await Step("تنزيل", rel, async () =>
            {
                // سجل «عبادتي» لا يُكتب فوقه أبدًا: يُدمج (قد يكون تغيّر هنا بعد فحص التغييرات وقبل التنزيل، كصفحة قُلبت الآن)
                if (rel.EndsWith(IbadaLog.Extension, StringComparison.OrdinalIgnoreCase) && File.Exists(Full(rel))) { await MergeIbada(rel, rf, ct); report.Downloaded++; }
                else if (await Download(rel, rf, ct)) report.Downloaded++; else report.Skipped++;
            });
        foreach (var (rel, rf) in conflicts)
            await Step("دمج", rel, async () =>
            {
                if (rel.EndsWith(Storage.LibraryExtension, StringComparison.OrdinalIgnoreCase)) { await MergeLibrary(rel, rf, ct); report.Merged++; }
                else if (rel.EndsWith(IbadaLog.Extension, StringComparison.OrdinalIgnoreCase)) { await MergeIbada(rel, rf, ct); report.Merged++; }
                else { await KeepBoth(rel, rf, ct); report.ConflictCopies++; }
            });
        foreach (string rel in trashRemote)
            await Step("حذف من Drive", rel, async () => { await _drive.TrashAsync(_state.Files[rel].Id, ct); _state.Files.Remove(rel); report.TrashedRemote++; });
        foreach (string rel in recycleLocal)
            await Step("حذف من الجهاز", rel, () =>
            {
                string path = Full(rel);
                if (File.Exists(path)) RecycleFile(path);
                _state.Files.Remove(rel);
                report.RecycledLocal++;
                return Task.CompletedTask;
            });

        _state.LastSyncUtc = DateTime.UtcNow;
        SaveState();
        Log.Info("drive mirror sync: " + report);
        return report;
    }

    // ------------------------------------------------------------------ العمليات

    /// <summary>ملف من دورة مرفوعة لم ينزل بعد: ينزل الآن (يكمل من حيث توقف). false = ليس في Drive.</summary>
    public async Task<bool> DownloadLazyAsync(string rel, CancellationToken ct, Action<long, long>? progress = null)
    {
        if (!RemoteOnly.TryGetValue(rel, out var rf)) return false;
        string path = Full(rel);
        await _drive.DownloadAsync(rf.Id, path, ct, progress);
        Record(rel, rf, new FileInfo(path));
        RemoteOnly.Remove(rel);
        SaveState();
        return true;
    }

    /// <summary>المسار النسبي داخل مجلد الحساب، أو null إن كان الملف خارجه.</summary>
    public string? RelativeOf(string fullPath)
    {
        string f = Path.GetFullPath(fullPath);
        if (!f.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return null;
        return Path.GetRelativePath(_root, f).Replace('\\', '/');
    }

    private string Full(string rel) => Path.Combine(_root, rel.Replace('/', Path.DirectorySeparatorChar));

    private void Record(string rel, GoogleDrive.RemoteFile rf, FileInfo lf)
    {
        lf.Refresh();
        _state.Files[rel] = new Entry { Id = rf.Id, Md5 = rf.Md5, LocalSize = lf.Length, LocalTicks = lf.LastWriteTimeUtc.Ticks };
    }

    private async Task<string> EnsureFolder(string relDir, CancellationToken ct)
    {
        if (relDir.Length == 0) return _state.RootId!;
        if (_state.Folders.TryGetValue(relDir, out string? id)) return id;
        int slash = relDir.LastIndexOf('/');
        string parent = await EnsureFolder(slash < 0 ? "" : relDir[..slash], ct);
        var f = await _drive.CreateFolderAsync(slash < 0 ? relDir : relDir[(slash + 1)..], parent, ct);
        _state.Folders[relDir] = f.Id;
        return f.Id;
    }

    private async Task Upload(string rel, string? existingId, CancellationToken ct)
    {
        var lf = new FileInfo(Full(rel));
        long size = lf.Length, ticks = lf.LastWriteTimeUtc.Ticks;   // قبل القراءة: تعديل أثناء الرفع يُرفع في المرة القادمة
        int slash = rel.LastIndexOf('/');
        string parent = await EnsureFolder(slash < 0 ? "" : rel[..slash], ct);
        var rf = await _drive.UploadAsync(lf.FullName, Path.GetFileName(rel), parent, existingId, ct,
            () => _state.Sessions.GetValueOrDefault(rel), s => { if (s == null) _state.Sessions.Remove(rel); else { _state.Sessions[rel] = s; SaveState(); } });
        _state.Files[rel] = new Entry { Id = rf.Id, Md5 = rf.Md5, LocalSize = size, LocalTicks = ticks };
    }

    /// <summary>false = الملف مفتوح ولا يُكتب الآن (يُعاد في المزامنة القادمة).</summary>
    private async Task<bool> Download(string rel, GoogleDrive.RemoteFile rf, CancellationToken ct)
    {
        string path = Full(rel);
        string tmp = path + ".masar-dl";
        await _drive.DownloadAsync(rf.Id, tmp, ct);
        try { lock (Storage.LibraryWriteLock) File.Move(tmp, path, overwrite: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { try { File.Delete(tmp); } catch { } return false; }
        Record(rel, rf, new FileInfo(path));
        return true;
    }

    /// <summary>ملف المكتبة تغيّر في الجهتين: دمج بقواعد «مسار» (لا يضيع تقدّم ولا علامة ولا حذف من أي طرف)، ثم رفع الناتج.</summary>
    private async Task MergeLibrary(string rel, GoogleDrive.RemoteFile rf, CancellationToken ct)
    {
        string path = Full(rel), tmp = path + ".masar-dl";
        await _drive.DownloadAsync(rf.Id, tmp, ct);
        try
        {
            var theirs = Storage.LoadLibrary(tmp);
            lock (Storage.LibraryWriteLock)
            {
                var mine = Storage.LoadLibrary(path);
                LibrarySync.Merge(mine, theirs);
                Storage.SaveLibrary(path, mine);
            }
        }
        finally { try { File.Delete(tmp); } catch { } }
        await Upload(rel, rf.Id, ct);
    }

    /// <summary>
    /// سجل «عبادتي» من Drive: يُدمج في الملف هنا (العلامة الأحدث تكسب، والعدّادات لكل جهاز) تحت قفل الكتابة نفسه الذي يحفظ به البرنامج.
    /// يُرفع الناتج فقط إن زاد على نسخة Drive، وإلا يُسجَّل متطابقًا (فلا يتبادل جهازان الرفع بلا نهاية).
    /// </summary>
    private async Task MergeIbada(string rel, GoogleDrive.RemoteFile rf, CancellationToken ct)
    {
        string path = Full(rel), tmp = path + ".masar-dl";
        await _drive.DownloadAsync(rf.Id, tmp, ct);
        bool same;
        try
        {
            lock (Storage.LibraryWriteLock)
            {
                var theirs = IbadaLog.Load(tmp);
                var mine = IbadaLog.Load(path);
                mine.Merge(theirs);
                var check = IbadaLog.Load(tmp); check.Merge(mine);   // الدمج في نسخة Drive لا يضيف شيئًا = لا جديد هنا
                same = IbadaLog.Serialize(check) == IbadaLog.Serialize(theirs);
                mine.Save(path);
            }
        }
        finally { try { File.Delete(tmp); } catch { } }
        if (same) Record(rel, rf, new FileInfo(path));
        else await Upload(rel, rf.Id, ct);
    }

    /// <summary>ملف غير المكتبة تغيّر في الجهتين: ما هنا يبقى ويُرفع، وما هناك ينزل نسخة بجواره وتُرفع النسخة أيضًا (لا يضيع شيء).</summary>
    private async Task KeepBoth(string rel, GoogleDrive.RemoteFile rf, CancellationToken ct)
    {
        string path = Full(rel);
        string dir = Path.GetDirectoryName(path)!, name = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
        string copy = Path.Combine(dir, $"{name} (نسخة من جهاز آخر {DateTime.Now:yyyy-MM-dd HHmm}){ext}");
        for (int i = 2; File.Exists(copy); i++) copy = Path.Combine(dir, $"{name} (نسخة من جهاز آخر {DateTime.Now:yyyy-MM-dd HHmm} {i}){ext}");
        await _drive.DownloadAsync(rf.Id, copy, ct);
        await Upload(rel, rf.Id, ct);
        // النسخة تُرفع الآن: تصل إلى الجهاز الآخر في مزامنته التالية (لا بعد مزامنتين)
        int slash = rel.LastIndexOf('/');
        await Upload((slash < 0 ? "" : rel[..(slash + 1)]) + Path.GetFileName(copy), null, ct);
    }

    private static string Md5(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(MD5.HashData(fs)).ToLowerInvariant();
    }

    // ------------------------------------------------------------------ الحالة

    private static State LoadState(string file)
    {
        try { if (File.Exists(file)) return JsonSerializer.Deserialize<State>(File.ReadAllText(file)) ?? new State(); }
        catch (Exception ex) { Log.Error("drive mirror state", ex); }
        return new State();
    }

    private void SaveState()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_stateFile)!);
            Storage.WriteFileAtomic(_stateFile, JsonSerializer.Serialize(_state), bom: false);
        }
        catch (Exception ex) { Log.Error("drive mirror save state", ex); }
    }

    internal State Snapshot => _state;
}
