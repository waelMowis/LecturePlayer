namespace LecturePlayer;

/// <summary>فحص الاعتمادية: البرنامج لا يبقى معلّقًا الشكل أبدًا (الرسم الموقوف والدفعة المفتوحة يُطلقان تلقائيًا).</summary>
internal sealed partial class MainForm
{
    private void RunReliabilityChecks()
    {
        static void Check(bool ok, string what) { if (!ok) throw new Exception("reliability: " + what); }
        static void Pump(int ms) { var until = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < until) { Application.DoEvents(); Thread.Sleep(15); } }

        // نطاق رسم ودفعة لم يُغلقا (عملية علِقت في منتصفها): بعد 4 ثوانٍ والواجهة تعمل يعود الرسم ويُبنى كل شيء
        int releases = StatFreezeGuardReleases;
        var freeze = FreezeRedraw();
        var batch = UiBatch();
        Check(_freeze == (Visible ? 1 : 0) && _uiBatch == 1, "freeze and batch are held");
        Pump(5000);
        Check(StatFreezeGuardReleases == releases + 1 && _freeze == 0 && _uiBatch == 0, $"the safety net released them (releases {StatFreezeGuardReleases - releases}, freeze {_freeze}, batch {_uiBatch})");
        // النطاقان القديمان يُغلقان لاحقًا: لا يؤثران (لا أرقام سالبة، ولا رسم موقوف)
        batch.Dispose();
        freeze.Dispose();
        Check(_freeze == 0 && _uiBatch == 0, "late scopes change nothing");
        // ونطاق عادي بعدها يعمل كما هو
        using (FreezeRedraw()) using (UiBatch()) Check(_freeze == (Visible ? 1 : 0) && _uiBatch == 1, "a normal scope after the release");
        Check(_freeze == 0 && _uiBatch == 0 && StatFreezeGuardReleases == releases + 1, "normal scope closes without the safety net");
        // زر الشريط في أول تنبيه (والشريط مخفي قبله): يظهر بعرض نصه — كان يختفي
        HideBanner();
        ShowBanner("فحص زر الشريط", BannerKind.Info, "📤  صدّرها الآن", () => { }, seconds: 5, key: "probe");
        Pump(200);
        int need = TextRenderer.MeasureText("📤  صدّرها الآن", _bannerAction.Font).Width;
        Check(_bannerAction.Visible && _bannerAction.Width >= need, $"banner button is shown with its text on the first banner ({_bannerAction.Width} >= {need})");
        HideBanner("probe");
        Console.WriteLine("SMOKE reliability: freeze safety net OK");
    }
}
