using System.Runtime.InteropServices;

namespace LecturePlayer.Data;

/// <summary>
/// أرقام ملفات Google Drive من برنامج Google Drive على هذا الجهاز (G:\…)، بلا أي صلاحية من Google:
/// البرنامج يحفظ كل ملف ومجلده في قاعدة بيانات محلية (%LocalAppData%\Google\DriveFS\&lt;الحساب&gt;\metadata_sqlite_db):
/// جدول items (id = رقم الملف في Drive، local_title = اسمه على الجهاز) وجدول stable_parents (مجلده).
/// يُعرف رقم كل فيديو من مساره كاملًا (اسمه وأسماء مجلداته)، فيُفرَّق بين «Part 01.mp4» في مجلدين مختلفين.
/// القاعدة تُنسخ أولًا (مع ملف ‎-wal) ثم تُقرأ النسخة، فلا يُمس برنامج Google Drive. القارئ winsqlite3 الموجود في ويندوز نفسه.
/// </summary>
public sealed class DriveFsIndex
{
    public sealed record Node(long StableId, string Id, string Title, bool IsFolder, string Mime, long Size);

    private readonly Dictionary<long, Node> _nodes = new();
    private readonly Dictionary<long, List<long>> _parents = new();
    private readonly Dictionary<long, List<long>> _children = new();
    private readonly Dictionary<string, List<long>> _byTitle = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _byId = new(StringComparer.Ordinal);

    public int Count => _nodes.Count;

    public void Add(Node n)
    {
        _nodes[n.StableId] = n;
        _byId[n.Id] = n.StableId;
        if (!_byTitle.TryGetValue(n.Title, out var l)) _byTitle[n.Title] = l = new();
        l.Add(n.StableId);
    }

    public void AddParent(long item, long parent)
    {
        if (!_parents.TryGetValue(item, out var p)) _parents[item] = p = new();
        if (!p.Contains(parent)) p.Add(parent);
        if (!_children.TryGetValue(parent, out var c)) _children[parent] = c = new();
        if (!c.Contains(item)) c.Add(item);
    }

    public Node? ById(string id) => _byId.TryGetValue(id, out var s) ? _nodes[s] : null;

    private static string[] Segments(string path) =>
        path.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// رقم الملف في Drive لمسار على الجهاز، أو null (ليس في Google Drive، أو لم يُحسم بين ملفين).
    /// يُطابق من الآخر: الاسم ثم مجلده ثم ما فوقه، والأطول تطابقًا يفوز؛ والتعادل لا يُخمَّن.
    /// </summary>
    public string? Resolve(string localPath) => ResolveNode(localPath)?.Id;

    public Node? ResolveNode(string localPath)
    {
        var seg = Segments(localPath);
        if (seg.Length == 0 || !_byTitle.TryGetValue(seg[^1], out var candidates)) return null;
        // ‎G:\.shortcut-targets-by-id\<رقم المجلد>\… : الرقم نفسه مرساة لا لبس فيها
        string? anchor = null;
        int ai = Array.FindIndex(seg, s => s.Equals(".shortcut-targets-by-id", StringComparison.OrdinalIgnoreCase));
        if (ai >= 0 && ai + 1 < seg.Length) anchor = seg[ai + 1];

        long best = -1; int bestScore = -1; bool tie = false;
        foreach (long sid in candidates)
        {
            var n = _nodes[sid];
            if (n.IsFolder) continue;
            int score = Score(sid, seg, seg.Length - 2, anchor, out bool anchored);
            if (anchor != null && !anchored) continue;
            if (score > bestScore) { best = sid; bestScore = score; tie = false; }
            else if (score == bestScore) tie = true;
        }
        // لا مجلد واحد مطابق = ليس هذا الملف (ملف بالاسم نفسه في مكان آخر)
        return best < 0 || tie || bestScore < 1 ? null : _nodes[best];
    }

    /// <summary>كم مجلدًا فوق الملف يطابق المسار (يجرّب كل آباء الملف، فالملف في مجلدين يُحسب بأفضلهما).</summary>
    private int Score(long sid, string[] seg, int i, string? anchor, out bool anchored)
    {
        anchored = false;
        int best = 0;
        if (!_parents.TryGetValue(sid, out var ps)) return 0;
        foreach (long p in ps)
        {
            if (!_nodes.TryGetValue(p, out var pn)) continue;
            if (anchor != null && pn.Id == anchor) { anchored = true; best = Math.Max(best, 1000); continue; }
            if (i < 0 || !pn.Title.Equals(seg[i], StringComparison.OrdinalIgnoreCase)) continue;
            int s = 1 + Score(p, seg, i - 1, anchor, out bool a);
            if (a) anchored = true;
            best = Math.Max(best, s);
        }
        return best;
    }

    /// <summary>ملفات مجلد (غير المجلدات) كما يعرفها برنامج Google Drive، بما فيها ما لم يُفتح على الجهاز بعد.</summary>
    public IEnumerable<Node> FilesIn(string folderId)
    {
        if (!_byId.TryGetValue(folderId, out var sid) || !_children.TryGetValue(sid, out var kids)) yield break;
        foreach (long k in kids) if (_nodes.TryGetValue(k, out var n) && !n.IsFolder) yield return n;
    }

    /// <summary>مجلد الملف في Drive (الأول إن تعدد).</summary>
    public Node? ParentOf(string id)
    {
        if (!_byId.TryGetValue(id, out var sid) || !_parents.TryGetValue(sid, out var ps)) return null;
        foreach (long p in ps) if (_nodes.TryGetValue(p, out var n)) return n;
        return null;
    }

    /// <summary>
    /// المسار في قرص برنامج Google Drive (G:\ مثلًا): في جذر القرص «My Drive» أو «ملفاتي» أو «Shared drives» أو اختصارات المشاركة.
    /// </summary>
    public static bool IsDriveFsPath(string path)
    {
        if (IsDriveFsPathForTest != null) return IsDriveFsPathForTest(path);
        try
        {
            string? root = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) return false;
            lock (RootCache)
            {
                if (RootCache.TryGetValue(root, out bool known)) return known;
                bool yes = new[] { "My Drive", "ملفاتي", "Shared drives", "الأقراص المشتركة", ".shortcut-targets-by-id" }
                    .Any(n => Directory.Exists(Path.Combine(root, n)));
                RootCache[root] = yes;
                return yes;
            }
        }
        catch { return false; }
    }

    /// <summary>للفحص الآلي: أي المسارات «في قرص Google Drive».</summary>
    internal static Func<string, bool>? IsDriveFsPathForTest;

    private static readonly Dictionary<string, bool> RootCache = new(StringComparer.OrdinalIgnoreCase);
    internal static void ClearRootCache() { lock (RootCache) RootCache.Clear(); }

    // =====================================================================
    //  القراءة من قاعدة برنامج Google Drive
    // =====================================================================

    /// <summary>للفحص الآلي: مجلد DriveFS بدل ‎%LocalAppData%\Google\DriveFS.</summary>
    internal static string? RootForTest;

    public static string Root => RootForTest ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "DriveFS");

    /// <summary>كل حسابات Google Drive على الجهاز في فهرس واحد. null = البرنامج غير مثبت أو تعذّرت القراءة.</summary>
    public static DriveFsIndex? TryLoad()
    {
        try
        {
            if (!Directory.Exists(Root)) return null;
            var index = new DriveFsIndex();
            foreach (string dir in Directory.GetDirectories(Root))
            {
                string db = Path.Combine(dir, "metadata_sqlite_db");
                if (!File.Exists(db)) continue;
                try { index.ReadDatabase(db); }
                catch (Exception ex) { Log.Error("drivefs read " + Path.GetFileName(dir), ex); }
            }
            return index.Count > 0 ? index : null;
        }
        catch (Exception ex) { Log.Error("drivefs", ex); return null; }
    }

    /// <summary>نسخة من القاعدة (ومعها ‎-wal فيها آخر التغييرات) في مجلد مؤقت، ثم قراءتها.</summary>
    internal void ReadDatabase(string db)
    {
        string tmp = Path.Combine(Path.GetTempPath(), "masar-drivefs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            string copy = Path.Combine(tmp, "m.db");
            CopyShared(db, copy);
            if (File.Exists(db + "-wal")) CopyShared(db + "-wal", copy + "-wal");
            ReadCopy(copy);
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    private static void CopyShared(string from, string to)
    {
        using var src = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var dst = new FileStream(to, FileMode.Create, FileAccess.Write);
        src.CopyTo(dst);
    }

    private void ReadCopy(string path)
    {
        using var db = Sqlite.Open(path);
        foreach (var r in db.Query("SELECT stable_id, id, local_title, is_folder, mime_type, IFNULL(file_size,0) FROM items WHERE trashed = 0 AND is_tombstone = 0", 6))
        {
            if (r[1] is not string id || r[2] is not string title) continue;
            Add(new Node((long)r[0]!, id, title, (long)(r[3] ?? 0L) != 0, r[4] as string ?? "", (long)(r[5] ?? 0L)));
        }
        foreach (var r in db.Query("SELECT item_stable_id, parent_stable_id FROM stable_parents", 2))
            AddParent((long)r[0]!, (long)r[1]!);
    }

    /// <summary>أقل ما يلزم من SQLite عبر winsqlite3.dll (جزء من ويندوز 10 وما بعده): فتح، واستعلام، وتنفيذ.</summary>
    internal sealed class Sqlite : IDisposable
    {
        private const string Lib = "winsqlite3.dll";
        private const int SQLITE_OK = 0, SQLITE_ROW = 100, SQLITE_DONE = 101;
        private const int SQLITE_INTEGER = 1, SQLITE_FLOAT = 2, SQLITE_TEXT = 3, SQLITE_NULL = 5;
        private const int OPEN_READWRITE = 0x2, OPEN_CREATE = 0x4;

        [DllImport(Lib, CallingConvention = CallingConvention.StdCall)] private static extern int sqlite3_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr vfs);
        [DllImport(Lib, CallingConvention = CallingConvention.StdCall)] private static extern int sqlite3_close_v2(IntPtr db);
        [DllImport(Lib, CallingConvention = CallingConvention.StdCall)] private static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int nBytes, out IntPtr stmt, IntPtr tail);
        [DllImport(Lib, CallingConvention = CallingConvention.StdCall)] private static extern int sqlite3_step(IntPtr stmt);
        [DllImport(Lib, CallingConvention = CallingConvention.StdCall)] private static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport(Lib, CallingConvention = CallingConvention.StdCall)] private static extern int sqlite3_column_type(IntPtr stmt, int col);
        [DllImport(Lib, CallingConvention = CallingConvention.StdCall)] private static extern long sqlite3_column_int64(IntPtr stmt, int col);
        [DllImport(Lib, CallingConvention = CallingConvention.StdCall)] private static extern IntPtr sqlite3_column_text(IntPtr stmt, int col);
        [DllImport(Lib, CallingConvention = CallingConvention.StdCall)] private static extern int sqlite3_column_bytes(IntPtr stmt, int col);
        [DllImport(Lib, CallingConvention = CallingConvention.StdCall)] private static extern IntPtr sqlite3_errmsg(IntPtr db);

        private IntPtr _db;
        private Sqlite(IntPtr db) => _db = db;

        private static byte[] Utf8Z(string s) => System.Text.Encoding.UTF8.GetBytes(s + "\0");

        public static Sqlite Open(string path)
        {
            int rc = sqlite3_open_v2(Utf8Z(path), out var db, OPEN_READWRITE | OPEN_CREATE, IntPtr.Zero);
            var s = new Sqlite(db);
            if (rc != SQLITE_OK) { string m = s.Error(); s.Dispose(); throw new IOException("sqlite open: " + m); }
            return s;
        }

        private string Error() => _db == IntPtr.Zero ? "?" : Marshal.PtrToStringUTF8(sqlite3_errmsg(_db)) ?? "?";

        /// <summary>كل صفوف الاستعلام: الأعمدة long أو string أو null.</summary>
        public List<object?[]> Query(string sql, int columns)
        {
            var rows = new List<object?[]>();
            if (sqlite3_prepare_v2(_db, Utf8Z(sql), -1, out var st, IntPtr.Zero) != SQLITE_OK) throw new IOException("sqlite: " + Error());
            try
            {
                int rc;
                while ((rc = sqlite3_step(st)) == SQLITE_ROW)
                {
                    var row = new object?[columns];
                    for (int c = 0; c < columns; c++)
                        row[c] = sqlite3_column_type(st, c) switch
                        {
                            SQLITE_INTEGER => sqlite3_column_int64(st, c),
                            SQLITE_FLOAT => sqlite3_column_int64(st, c),
                            SQLITE_NULL => null,
                            _ => Text(st, c),
                        };
                    rows.Add(row);
                }
                if (rc != SQLITE_DONE) throw new IOException("sqlite: " + Error());
            }
            finally { sqlite3_finalize(st); }
            return rows;
        }

        private static string? Text(IntPtr st, int c)
        {
            IntPtr p = sqlite3_column_text(st, c);
            if (p == IntPtr.Zero) return null;
            int n = sqlite3_column_bytes(st, c);
            return Marshal.PtrToStringUTF8(p, n);
        }

        /// <summary>تنفيذ بلا نتائج (للفحص الآلي: بناء قاعدة تجريبية بشكل قاعدة Google Drive).</summary>
        public void Exec(string sql) => Query(sql, 0);

        public void Dispose()
        {
            if (_db != IntPtr.Zero) { sqlite3_close_v2(_db); _db = IntPtr.Zero; }
        }
    }
}
