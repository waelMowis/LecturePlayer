using System.IO.Compression;
using System.Text;

namespace LecturePlayer.Data;

/// <summary>
/// تراجع / إعادة لتعديلات القايمة (حذف، نقل، تقسيم، ترتيب، استيراد…).
/// بيحفظ نسخة نصية (JSON) من القايمة قبل كل تعديل في الهيكل.
/// حالة المشاهدة والعلامات مش بترجع لورا مع التراجع (الأحدث بيفضل).
/// اللقطات تُحفظ مضغوطة (GZip): ثلاثون لقطة لمكتبة كبيرة كانت تحجز عشرات الميجابايت نصوصًا في الذاكرة.
/// </summary>
public sealed class UndoStack
{
    private readonly int _capacity;
    private readonly LinkedList<(string Label, byte[] Snapshot)> _undo = new();
    private readonly Stack<(string Label, byte[] Snapshot)> _redo = new();

    public UndoStack(int capacity = 30) => _capacity = capacity;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public string? UndoLabel => _undo.Last?.Value.Label;
    public string? RedoLabel => _redo.Count > 0 ? _redo.Peek().Label : null;
    public int Count => _undo.Count;
    /// <summary>ما تحجزه اللقطات في الذاكرة الآن (بايت) — للقياس.</summary>
    public long StoredBytes => _undo.Sum(x => (long)x.Snapshot.Length) + _redo.Sum(x => (long)x.Snapshot.Length);

    /// <summary>قبل أي تعديل: احفظ الحالة الحالية.</summary>
    public void Push(string label, string snapshotBefore)
    {
        _undo.AddLast((label, Pack(snapshotBefore)));
        while (_undo.Count > _capacity) _undo.RemoveFirst();
        _redo.Clear();
    }

    /// <summary>بيرجّع الحالة اللي قبل آخر تعديل، وبيحفظ الحالية للإعادة.</summary>
    public (string Label, string Snapshot)? Undo(string currentSnapshot)
    {
        if (_undo.Last == null) return null;
        var item = _undo.Last.Value;
        _undo.RemoveLast();
        _redo.Push((item.Label, Pack(currentSnapshot)));
        return (item.Label, Unpack(item.Snapshot));
    }

    public (string Label, string Snapshot)? Redo(string currentSnapshot)
    {
        if (_redo.Count == 0) return null;
        var item = _redo.Pop();
        _undo.AddLast((item.Label, Pack(currentSnapshot)));
        return (item.Label, Unpack(item.Snapshot));
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }

    private static byte[] Pack(string text)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true))
        {
            byte[] raw = Encoding.UTF8.GetBytes(text);
            gz.Write(raw, 0, raw.Length);
        }
        return ms.ToArray();
    }

    private static string Unpack(byte[] packed)
    {
        using var gz = new GZipStream(new MemoryStream(packed), CompressionMode.Decompress);
        using var reader = new StreamReader(gz, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
