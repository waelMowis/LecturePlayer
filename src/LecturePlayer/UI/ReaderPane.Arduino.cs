using System.Text.Json;

namespace LecturePlayer.UI;

internal sealed partial class ReaderPane
{
    private static readonly JsonSerializerOptions ArduJson = new(JsonSerializerDefaults.Web);

    /// <summary>محاكي أردوينو: الصفحة بتبعت الكود ← نترجمه من غير نت ← النتيجة (hex أو الأخطاء) ترجع لـ masar.arduResult.</summary>
    private async Task CompileArduinoAsync(string id, string code, string? board)
    {
        Data.Arduino.Result r;
        try { r = await Task.Run(() => Data.Arduino.CompileAsync(code, board ?? "uno")); }
        catch (Exception ex) { r = new(false, null, new(), 0, 0, 0, 0, ex.Message, 0); }
        // عند الفشل يُسجَّل أول خطأ بنص المترجم: فشل لا علاقة له بالكود (N-67) يُعرف من السجل
        string first = r.Ok ? "" : " — " + (r.Problems.FirstOrDefault(p => p.Kind == "error") is { } e ? $"{e.Line}: {(e.Orig.Length > 160 ? e.Orig[..160] : e.Orig)}" : r.Error ?? "");
        Data.Log.Info($"arduino: compile {board ?? "uno"} {(r.Ok ? "ok" : "failed")} in {r.Ms} ms ({r.Problems.Count} problems, {r.Flash} bytes){first}");
        await EvalAsync($"masar.arduResult({JsonSerializer.Serialize(id)}, {JsonSerializer.Serialize(r, ArduJson)})");
    }
}
