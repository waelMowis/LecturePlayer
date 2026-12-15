namespace LecturePlayer.UI;

/// <summary>
/// الحد بين مجموعات شريط القوائم: مسافة بين إطاراتها (DarkRenderer.MenuGroupRects)، لا يُضغط ولا يظهر في البحث عن الأوامر.
/// </summary>
internal sealed class MenuBarDivider : ToolStripItem
{
    public MenuBarDivider()
    {
        AutoSize = false;
        Enabled = false;
        Margin = Padding.Empty;
        Padding = Padding.Empty;
        Size = new Size(12, 20);
    }

    public override Size GetPreferredSize(Size constrainingSize) => Size;

    // لا يرسم شيئًا: هو المسافة بين إطارات المجموعات (يرسمها DarkRenderer على خلفية الشريط)
    protected override void OnPaint(PaintEventArgs e) { }
}
