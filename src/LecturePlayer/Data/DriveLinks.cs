namespace LecturePlayer.Data;

/// <summary>
/// ربط فيديوهات المكتبة بملفاتها في Google Drive (محاضرات شاركها المحاضر وأضفتها من مجلد Google Drive على جهازك، G:\…):
/// المستخدم يختار الملفات (أو مجلداتها) في نافذة Google، فيُطابَق كل ملف بفيديو المكتبة الذي يحمل اسمه نفسه.
/// إن تكرر الاسم يُحسم باسم المجلد الذي فيه الملف؛ وإن بقي أكثر من مرشّح لا يُخمَّن (يُذكر للمستخدم).
/// </summary>
public static class DriveLinks
{
    public sealed class Result
    {
        public int Linked, AlreadyLinked;
        /// <summary>ملفات فيديو اختارها ولا فيديو في المكتبة باسمها.</summary>
        public List<GoogleDrive.RemoteFile> Unmatched { get; } = new();
        /// <summary>أسماء لم تُحسم (أكثر من فيديو أو ملف بالاسم نفسه في المجلد نفسه).</summary>
        public List<string> Ambiguous { get; } = new();
        public List<VideoItem> LinkedVideos { get; } = new();
        public int LinkedAttachments;
    }

    /// <summary>مرفقات (PDF وغيره) بالاسم نفسه في المحاضرات: تُربط بملفاتها في Drive (ما لم تُربط به من قبل).</summary>
    public static int ApplyAttachments(IEnumerable<Attachment> attachments, IReadOnlyList<GoogleDrive.RemoteFile> files)
    {
        var byName = files.Where(f => !f.IsFolder && !DriveLinks.IsMediaFile(f)).GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        int n = 0;
        foreach (var a in attachments)
        {
            if (a.IsLink || !byName.TryGetValue(FileName(a.Target), out var f) || a.DriveId == f.Id) continue;
            a.DriveId = f.Id;
            n++;
        }
        return n;
    }

    /// <summary>ملف فيديو أو صوت (بامتداده) — ما سواه من المختار يُتجاهل.</summary>
    public static bool IsMediaFile(GoogleDrive.RemoteFile f) => !f.IsFolder && MediaFiles.IsMedia(f.Name);

    /// <param name="files">ملفات الفيديو المختارة (بعد فتح المجلدات).</param>
    /// <param name="folderName">اسم مجلد الملف في Drive (بمعرّف المجلد)، null = غير معروف.</param>
    public static Result Apply(IEnumerable<VideoItem> library, IReadOnlyList<GoogleDrive.RemoteFile> files, Func<string?, string?> folderName)
    {
        var r = new Result();
        var byName = library.Where(v => !v.IsOnline && v.Path.Length > 0)
            .GroupBy(v => FileName(v.Path), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var taken = new HashSet<VideoItem>();
        foreach (var sameName in files.Where(IsMediaFile).GroupBy(f => f.Id).Select(g => g.First()).GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (!byName.TryGetValue(sameName.Key, out var candidates)) { r.Unmatched.AddRange(sameName); continue; }
            foreach (var f in sameName)
            {
                // مربوط من قبل بالملف نفسه
                var already = candidates.FirstOrDefault(v => v.DriveId == f.Id);
                if (already != null) { r.AlreadyLinked++; taken.Add(already); continue; }
                var pool = candidates.Where(v => !taken.Contains(v)).ToList();
                if (pool.Count == 0) { r.Unmatched.Add(f); continue; }   // كل فيديو بهذا الاسم أخذ ملفًا آخر: لا فيديو له، لا «تعادل»
                bool sole = pool.Count == 1 && sameName.Count() == 1;
                if (!sole)
                {
                    // الاسم مكرر: المجلد الذي فيه الملف يحسم
                    string? folder = folderName(f.Parent);
                    pool = folder == null ? new() : pool.Where(v => string.Equals(ParentName(v.Path), folder, StringComparison.OrdinalIgnoreCase)).ToList();
                    bool rivals = folder != null && sameName.Count(o => o != f && string.Equals(folderName(o.Parent), folder, StringComparison.OrdinalIgnoreCase)) > 0;
                    if (pool.Count != 1 || rivals)
                    {
                        if (!r.Ambiguous.Contains(f.Name, StringComparer.OrdinalIgnoreCase)) r.Ambiguous.Add(f.Name);
                        continue;
                    }
                }
                var v = pool[0];
                taken.Add(v);
                v.DriveId = f.Id;
                v.Touch();
                r.Linked++;
                r.LinkedVideos.Add(v);
            }
        }
        return r;
    }

    /// <summary>اسم الملف من مسار ويندوز أو غيره (الفاصل \ أو /).</summary>
    internal static string FileName(string path)
    {
        int i = path.LastIndexOfAny(new[] { '\\', '/' });
        return i < 0 ? path : path[(i + 1)..];
    }

    internal static string? ParentName(string path)
    {
        string trimmed = path.TrimEnd('\\', '/');
        int i = trimmed.LastIndexOfAny(new[] { '\\', '/' });
        if (i <= 0) return null;
        string dir = trimmed[..i];
        string name = FileName(dir);
        return name.Length == 0 || name.EndsWith(':') ? null : name;
    }
}
