using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>للفحص التلقائي: الشبابيك تظهر وتُصوَّر وتُغلق بدل أن تنتظر (الاسم = اسم الصورة). كان في ملف نوشن حتى 4.3.137.</summary>
internal sealed partial class MainForm
{
    internal static bool SmokeDialogShots;

    /// <summary>في الفحص: الشباك يظهر ويُصوَّر ويُغلق (دون انتظار أحد) ← true.</summary>
    private bool SmokeShowDialog(FormKit kit, string shot)
    {
        if (!SmokeDialogShots) return false;
        kit.Prepare();
        kit.Form.StartPosition = FormStartPosition.CenterParent;
        kit.Form.Show(this);
        var until = DateTime.UtcNow.AddMilliseconds(700);
        while (DateTime.UtcNow < until) { Application.DoEvents(); Thread.Sleep(15); }
        SaveSmokeShot(kit.Form, shot);
        kit.Form.Close();
        return true;
    }
}
