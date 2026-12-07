namespace LecturePlayer.UI;

/// <summary>
/// شاشة البداية: تظهر فور تجاوز فحص النسخة الواحدة، قبل تحميل VLC وبناء النافذة الرئيسية (≈1.2 ث)،
/// وتُغلق عند ظهور النافذة. خفيفة عمدًا: نافذة واحدة مرسومة يدويًا بلا صور ولا مؤقتات ولا خيوط.
/// </summary>
internal sealed class Splash : Form
{
    private readonly string _version;
    private Icon? _icon;

    /// <summary>للفحص: آخر شاشة بداية أُنشئت.</summary>
    internal static Splash? LastForTest;

    public Splash(string version)
    {
        _version = version;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false;
        BackColor = Theme.Panel;
        DoubleBuffered = true;
        RightToLeft = RightToLeft.Yes;
        Text = "مسار";
        Size = new Size(LogicalToDeviceUnits(420), LogicalToDeviceUnits(200));
        try { _icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { _icon = null; }
        LastForTest = this;
    }

    // لا تسرق التركيز من نافذة أخرى يعمل فيها المستخدم أثناء الفتح
    protected override bool ShowWithoutActivation => true;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int S(int v) => LogicalToDeviceUnits(v);
        using (var pen = new Pen(Theme.Border)) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        using (var acc = new SolidBrush(Theme.Accent)) g.FillRectangle(acc, 0, 0, Width, S(4));

        int iconSize = S(64);
        var iconRect = new Rectangle(Width - S(32) - iconSize, S(48), iconSize, iconSize);
        if (_icon != null) g.DrawIcon(_icon, iconRect);

        var textRight = new Rectangle(S(24), S(40), iconRect.Left - S(40), S(48));
        using (var big = new Font("Segoe UI", 24f, FontStyle.Bold))
            TextRenderer.DrawText(g, "مسار", big, textRight, Color.White,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.RightToLeft);
        using (var small = new Font("Segoe UI", 10f))
        {
            TextRenderer.DrawText(g, "يجهّز مكتبتك…", small, new Rectangle(S(24), S(92), iconRect.Left - S(40), S(28)), Theme.Text,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.RightToLeft);
            TextRenderer.DrawText(g, "الإصدار " + _version, small, new Rectangle(S(24), Height - S(40), Width - S(48), S(24)), Theme.Muted,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.RightToLeft);
        }
    }

    /// <summary>يظهر ويُرسم فورًا (حلقة الرسائل لم تبدأ بعد، فالرسم يُطلب صراحة).</summary>
    public void ShowNow()
    {
        Show();
        Update();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _icon?.Dispose(); _icon = null; }
        base.Dispose(disposing);
    }
}
