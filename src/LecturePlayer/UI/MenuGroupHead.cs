using System.Drawing.Drawing2D;

namespace LecturePlayer.UI;

/// <summary>
/// أول عنصر في كل مجموعة من شريط القوائم (طلب المستخدم 2026-12-15: «جروبات بداية كل جروب أيقونة في اليمين»):
/// خلية مدوّرة بلون المجموعة الخفيف وفيها أيقونتها. لا تُضغط ولا تظهر في البحث عن الأوامر.
/// إطار المجموعة نفسه يرسمه DarkRenderer على خلفية الشريط من هذا العنصر إلى ما قبل الفاصل التالي.
/// </summary>
internal sealed class MenuGroupHead : ToolStripItem
{
    public string Icon { get; }
    /// <summary>لون المجموعة: accent | ok | warn | purple | muted (قيمه لكل ثيم في <see cref="GroupColor"/>).</summary>
    public string Tone { get; }

    public MenuGroupHead(string name, string icon, string tone)
    {
        Name = name;
        Icon = icon;
        Tone = tone;
        AutoSize = false;
        Enabled = false;
        Margin = Padding.Empty;
        Padding = Padding.Empty;
        Size = new Size(31, 20);
        AccessibleName = name;
    }

    public override Size GetPreferredSize(Size constrainingSize) => Size;

    public Color Color => GroupColor(Tone);

    /// <summary>ألوان المجموعات لكل ثيم — نفس قيم التصميم المعتمد (designs/menu-groups/v3).</summary>
    internal static Color GroupColor(string tone)
    {
        string k = Theme.Current.Key;
        return tone switch
        {
            "accent" => Theme.Accent,
            "muted" => Theme.Muted,
            "ok" => k switch { "light" => Color.FromArgb(0x3a, 0x9a, 0x4e), "blue" => Color.FromArgb(0x3f, 0x8a, 0x6c), "sepia" => Color.FromArgb(0x4f, 0x8c, 0x3a), _ => Color.FromArgb(137, 209, 133) },
            "warn" => k switch { "light" => Color.FromArgb(0xa1, 0x5c, 0x00), "blue" => Color.FromArgb(0xf0, 0xb4, 0x5a), "sepia" => Color.FromArgb(0x94, 0x56, 0x0a), _ => Color.FromArgb(240, 180, 90) },
            "purple" => k switch { "light" => Color.FromArgb(0x7a, 0x3d, 0xb8), "blue" => Color.FromArgb(0xb8, 0x9c, 0xf0), "sepia" => Color.FromArgb(0x7a, 0x46, 0x8a), _ => Color.FromArgb(185, 145, 235) },
            _ => Theme.Text,
        };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var c = Color;
        // الخلية (مثل التصميم): 22 عرضًا، بعيدة 4 عن حافة الإطار اليمنى و3 عن أعلاه وأسفله، والأيقونة 16 في وسطها
        float k = Owner is { } o ? o.DeviceDpi / 96f : 1f, w = 22 * k, edge = 4 * k;
        if (Width < w) return;   // نافذة ضيقة جدًا: الإطار وحده بلا أيقونة
        bool rtl = Owner?.RightToLeft != RightToLeft.No;
        var cell = new RectangleF(rtl ? Width - edge - w : edge, 3 * k, w, Height - 6 * k);
        using (var path = Theme.RoundRect(cell, 5))
        using (var b = new SolidBrush(Modern.Blend(Theme.PanelLight, c, 0.22)))
            g.FillPath(b, path);
        float ic = 16 * k;
        IconGlyphs.Draw(g, Icon, new RectangleF(cell.X + (cell.Width - ic) / 2f, cell.Y + (cell.Height - ic) / 2f, ic, ic), c);
    }

}
