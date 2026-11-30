using System.Globalization;
using System.Text.Json.Nodes;
using LecturePlayer.Data;

namespace LecturePlayer.UI;

/// <summary>
/// رسم «🖊 أقلام وأشكال» فوق شرائح العرض: يُحفظ لكل عرض في مجلد الشرح بجانب المكتبة
/// («‹رقم العرض›-slides.json») بإحداثيات نسبية، فيعود عند فتح العرض ويدخل في التصدير.
/// </summary>
internal static class SlideInk
{
    public static string FileFor(string libraryPath, string bookId) => InkStore.FileFor(libraryPath, bookId + "-slides");

    public static Dictionary<int, List<ScreenInk.Item>> Load(string libraryPath, string bookId)
    {
        var r = new Dictionary<int, List<ScreenInk.Item>>();
        string f = FileFor(libraryPath, bookId);
        try
        {
            if (!File.Exists(f)) return r;
            var root = JsonNode.Parse(File.ReadAllText(f)) as JsonObject;
            if (root?["pages"] is not JsonObject pages) return r;
            foreach (var (k, v) in pages)
            {
                if (!int.TryParse(k, out int n) || n < 0 || v is not JsonArray arr) continue;
                var list = new List<ScreenInk.Item>();
                // كل عنصر يُقرأ وحده: عنصر معطوب يُتخطّى ولا يُضيع رسم بقية الشرائح (أول حفظ بعده يكتب فوق الملف)
                foreach (var it in arr.OfType<JsonObject>())
                {
                    if (list.Count >= MaxItemsPerPage) break;
                    if (ParseItem(it) is { } item) list.Add(item);
                }
                if (list.Count > 0) r[n] = list;
            }
        }
        catch (Exception ex)
        {
            Log.Info("slide ink load: " + ex.Message);
            // ملف غير مقروء كله: نسخة منه تبقى بجانبه قبل أن يكتب أول حفظ فوقه
            try { File.Copy(f, f + ".broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), overwrite: false); } catch { }
        }
        return r;
    }

    private const int MaxItemsPerPage = 20_000, MaxPointsPerItem = 200_000;

    private static string? Text(JsonNode? n) => n is JsonValue v && v.TryGetValue(out string? s) ? s : null;
    private static bool Number(JsonNode? n, out double d)
    {
        d = 0;
        return n is JsonValue v && v.TryGetValue(out d) && double.IsFinite(d);
    }

    /// <summary>عنصر واحد من الملف، أو null إن كان معطوبًا أو قيمه غير معقولة (ملف من حزمة حصة قد لا يكون موثوقًا).</summary>
    private static ScreenInk.Item? ParseItem(JsonObject it)
    {
        if (!Enum.TryParse<ScreenInk.Tool>(Text(it["t"]), out var tool) || !Enum.IsDefined(tool)) return null;
        if (it["p"] is not JsonArray p || p.Count < 2 || p.Count > MaxPointsPerItem * 2) return null;
        var item = new ScreenInk.Item { Tool = tool };
        // الإحداثيات نسبية (0..1 داخل مساحة الرسم، وقليل حولها): ما عدا ذلك عنصر معطوب يُسقِط الرسم عند كل إعادة رسم
        for (int i = 0; i + 1 < p.Count; i += 2)
        {
            if (!Number(p[i], out double x) || !Number(p[i + 1], out double y) || Math.Abs(x) > 10 || Math.Abs(y) > 10) return null;
            item.Pts.Add(new PointF((float)x, (float)y));
        }
        string hex = (Text(it["c"]) ?? "").TrimStart('#');
        item.Color = uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint argb) && hex.Length == 8
            ? Color.FromArgb(unchecked((int)argb)) : Color.FromArgb(unchecked((int)0xFFE03131));
        item.Width = Number(it["w"], out double w) && w > 0 ? (float)Math.Clamp(w, 0.0002, 0.25) : 0.005f;
        return item;
    }

    /// <summary>نسبة عرض مساحة الرسم إلى ارتفاعها وقت الرسم (الشريحة في وسطها بنسبتها) — 0 = غير معروفة.</summary>
    public static float AspectOf(string libraryPath, string bookId)
    {
        try
        {
            string f = FileFor(libraryPath, bookId);
            return File.Exists(f) && (JsonNode.Parse(File.ReadAllText(f)) as JsonObject)?["a"] is JsonNode a && Number(a, out double d) && d is >= 0.1 and <= 20 ? (float)d : 0;
        }
        catch { return 0; }
    }

    public static void Save(string libraryPath, string bookId, Dictionary<int, List<ScreenInk.Item>> pages, float aspect = 0)
    {
        try
        {
            string f = FileFor(libraryPath, bookId);
            var obj = new JsonObject();
            foreach (var (n, items) in pages.Where(p => p.Value.Count > 0).OrderBy(p => p.Key))
            {
                var arr = new JsonArray();
                foreach (var i in items)
                {
                    var pts = new JsonArray();
                    foreach (var p in i.Pts) { pts.Add(Math.Round(p.X, 5)); pts.Add(Math.Round(p.Y, 5)); }
                    arr.Add(new JsonObject { ["t"] = i.Tool.ToString(), ["c"] = ((uint)i.Color.ToArgb()).ToString("X8"), ["w"] = Math.Round(i.Width, 6), ["p"] = pts });
                }
                obj[n.ToString(CultureInfo.InvariantCulture)] = arr;
            }
            if (obj.Count == 0) { if (File.Exists(f)) File.Delete(f); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            // حفظ آمن: ملف مؤقت ثم استبدال (انقطاع الكهرباء أو المزامنة في منتصف الكتابة لا يتلف الملف)
            string tmp = f + ".tmp";
            File.WriteAllText(tmp, new JsonObject { ["v"] = 1, ["a"] = Math.Round(float.IsFinite(aspect) ? aspect : 0, 4), ["pages"] = obj }.ToJsonString());
            if (File.Exists(f)) File.Replace(tmp, f, null, ignoreMetadataErrors: true);
            else File.Move(tmp, f);
        }
        catch (Exception ex) { Log.Error("slide ink save", ex); }
    }
}
