namespace LecturePlayer.UI;

/// <summary>
/// ألوان شاشتي القراءة («الأذكار» و«المصحف»): الغامق كما في بقية البرنامج، أو الفاتح بلون ورق المصحف.
/// الاختيار في <see cref="Data.IbadaSettings.ReaderLight"/> ويطبَّق على الشاشتين معًا.
/// </summary>
internal static class ReaderTheme
{
    public readonly record struct Colors(Color Back, Color Card, Color Text, Color Muted, Color Gold, Color Hover, Color Mark, Color MarkRing, Color Play, Color Rule);

    public static readonly Colors Dark = new(
        Back: Palette.Dark.Window, Card: Palette.Dark.Panel, Text: Palette.Dark.Text, Muted: Palette.Dark.Muted,
        Gold: Color.FromArgb(201, 180, 122), Hover: Color.FromArgb(42, 47, 56),
        Mark: Color.FromArgb(47, 74, 51), MarkRing: Color.FromArgb(76, 122, 82),
        Play: Color.FromArgb(28, 58, 92), Rule: Color.FromArgb(68, 68, 68));

    public static readonly Colors Light = new(
        Back: Color.FromArgb(238, 232, 218), Card: Color.FromArgb(253, 249, 238), Text: Color.FromArgb(34, 30, 24), Muted: Color.FromArgb(110, 100, 86),
        Gold: Color.FromArgb(140, 98, 30), Hover: Color.FromArgb(240, 230, 205),
        Mark: Color.FromArgb(214, 236, 210), MarkRing: Color.FromArgb(110, 160, 104),
        Play: Color.FromArgb(206, 226, 246), Rule: Color.FromArgb(205, 192, 165));

    public static Colors For(bool light) => light ? Light : Dark;

    /// <summary>نص زر التبديل: يذكر الوضع الذي سينتقل إليه.</summary>
    public static string ToggleText(bool light) => light ? "🌙  غامق" : "☀  فاتح";

    public static string Css(Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";
}
