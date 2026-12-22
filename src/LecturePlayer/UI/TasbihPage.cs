using System.Text.Json;

namespace LecturePlayer.UI;

/// <summary>صفحة «المسبحة» في «عبادتي» (UI/Web/tasbih.html): الصفحة تعدّ وترسل كل ضغطة، والنافذة الرئيسية ترسل الأذكار ومكان العدّ.</summary>
internal sealed class TasbihPage : IbadaWebPage
{
    public TasbihPage() : base("tasbih", "masarTasbih", "تحتاج المسبحة مكوّن WebView2 من Microsoft.") { }

    /// <summary>أعداد اليوم وحدها (بعد مزامنة أو مع يوم جديد).</summary>
    public void RenderToday(Dictionary<string, int> today)
    {
        if (PageReady) Run("masarTasbih.render({today:" + JsonSerializer.Serialize(today, Json) + "})");
    }
}
