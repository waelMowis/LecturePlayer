namespace LecturePlayer.UI;

/// <summary>
/// فاصل رفيع بين مجموعات شريط القوائم (طلب المستخدم 2026-12-15: «جروبات خفيفة»):
/// خط عمودي بلون حدود القوائم، لا يُضغط ولا يظهر في البحث عن الأوامر.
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

    protected override void OnPaint(PaintEventArgs e)
    {
        int x = Width / 2;
        int inset = Math.Max(3, Height / 5);
        using var pen = new Pen(Theme.MenuBorder, 1);
        e.Graphics.DrawLine(pen, x, inset, x, Height - inset);
    }
}
