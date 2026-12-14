namespace LecturePlayer.UI;

/// <summary>
/// ألوان ثيم واحد. القيم دي هي جدول الألوان اللي اعتمده المستخدم في معاينة «ثيمات مسار» (2026-12-14) بالظبط؛
/// الغامق = ألوان البرنامج القديمة من غير أي تغيير.
/// كل لون في الثيم الواحد قيمته مختلفة عن الباقي (فحص TH-07)، عشان التبديل يعرف كل لون محفوظ في أداة كان أنهي واحد.
/// </summary>
internal sealed record Palette(
    string Key, string Name, bool IsDark,
    Color Window, Color Back, Color Panel, Color PanelLight, Color Border,
    Color Text, Color Muted, Color Strong, Color SelText,
    Color Accent, Color AccentDark, Color Success, Color Folder, Color Danger, Color CourseColor, Color PlaceColor,
    Color Input, Color InputBorder, Color SelectionInactive, Color Badge, Color IndentGuide, Color MenuBack, Color MenuBorder,
    Color Tile, Color Warning,
    // زر «المثبَّت» الأخضر في شريط التبويبات
    Color PinBack, Color PinBackHover, Color PinBackActive, Color PinBackFlash, Color PinBorder, Color PinText)
{
    private static Color C(int r, int g, int b) => Color.FromArgb(r, g, b);
    private static Color H(string hex) => Color.FromArgb(Convert.ToInt32(hex.TrimStart('#'), 16) | unchecked((int)0xFF000000));

    public static readonly Palette Dark = new(
        "dark", "غامق", IsDark: true,
        Window: C(17, 17, 18), Back: C(27, 27, 29), Panel: C(32, 32, 34), PanelLight: C(48, 48, 52), Border: C(54, 54, 58),
        Text: C(204, 204, 204), Muted: C(157, 157, 157), Strong: C(255, 255, 255), SelText: C(255, 255, 255),
        Accent: C(0, 120, 212), AccentDark: C(14, 62, 104), Success: C(137, 209, 133), Folder: C(220, 182, 122), Danger: C(241, 76, 76),
        CourseColor: C(177, 128, 215), PlaceColor: C(86, 182, 194),
        Input: C(24, 24, 26), InputBorder: C(66, 66, 72), SelectionInactive: C(52, 52, 58), Badge: C(78, 78, 84), IndentGuide: C(58, 58, 62),
        MenuBack: C(38, 38, 40), MenuBorder: C(70, 70, 74),
        Tile: C(40, 40, 44), Warning: C(240, 180, 90),
        PinBack: C(28, 52, 36), PinBackHover: C(36, 68, 46), PinBackActive: C(40, 92, 54), PinBackFlash: C(58, 150, 78), PinBorder: C(70, 130, 86), PinText: C(178, 228, 176));

    public static readonly Palette Light = new(
        "light", "فاتح", IsDark: false,
        Window: H("#e9ecf0"), Back: H("#f7f8fa"), Panel: H("#ffffff"), PanelLight: H("#eceef2"), Border: H("#d8dce2"),
        Text: H("#1f2328"), Muted: H("#5c6470"), Strong: H("#111418"), SelText: H("#0b2e4f"),
        Accent: H("#0067c0"), AccentDark: H("#cfe3f6"), Success: H("#1a7f37"), Folder: H("#b7791f"), Danger: H("#c42b1c"),
        CourseColor: H("#8250df"), PlaceColor: H("#0e7c86"),
        Input: H("#fefeff"), InputBorder: H("#c4c9d0"), SelectionInactive: H("#e3e6ea"), Badge: H("#e1e4e9"), IndentGuide: H("#e4e7eb"),
        MenuBack: H("#fffffe"), MenuBorder: H("#d0d4da"),
        Tile: H("#f2f4f7"), Warning: H("#a15c00"),
        PinBack: H("#e6f4ea"), PinBackHover: H("#d6ede0"), PinBackActive: H("#c5e6cf"), PinBackFlash: H("#3a9a4e"), PinBorder: H("#7bbf8a"), PinText: H("#1a5e2c"));

    public static readonly Palette Blue = new(
        "blue", "أزرق", IsDark: true,
        Window: H("#0b1626"), Back: H("#0f1d31"), Panel: H("#12233a"), PanelLight: H("#1c3352"), Border: H("#23406a"),
        Text: H("#dbe7f5"), Muted: H("#93a9c4"), Strong: H("#ffffff"), SelText: H("#fffffe"),
        Accent: H("#2a74c9"), AccentDark: H("#1a4a80"), Success: H("#7fd18b"), Folder: H("#e3bb72"), Danger: H("#ff6b6b"),
        CourseColor: H("#b99cf0"), PlaceColor: H("#5cc8d6"),
        Input: H("#0d1a2c"), InputBorder: H("#2b4a75"), SelectionInactive: H("#1f3858"), Badge: H("#24426b"), IndentGuide: H("#1d3555"),
        MenuBack: H("#142843"), MenuBorder: H("#2d4c78"),
        Tile: H("#162a45"), Warning: H("#f0b45a"),
        PinBack: H("#12352c"), PinBackHover: H("#17443a"), PinBackActive: H("#1d5745"), PinBackFlash: H("#3a9a5e"), PinBorder: H("#3f8a6c"), PinText: H("#b2e4c6"));

    public static readonly Palette Sepia = new(
        "sepia", "ورقي", IsDark: false,
        Window: H("#e6dcc6"), Back: H("#fbf6ea"), Panel: H("#f7f0df"), PanelLight: H("#ece2c9"), Border: H("#d6c8a8"),
        Text: H("#2e2618"), Muted: H("#6b5f4b"), Strong: H("#1c160c"), SelText: H("#3a2708"),
        Accent: H("#8a5a1c"), AccentDark: H("#ead6b0"), Success: H("#3f7a36"), Folder: H("#a8721f"), Danger: H("#a8321f"),
        CourseColor: H("#7a4f9a"), PlaceColor: H("#2c747a"),
        Input: H("#fffcf3"), InputBorder: H("#cbbb97"), SelectionInactive: H("#e9dfc8"), Badge: H("#e3d6b8"), IndentGuide: H("#e2d6bc"),
        MenuBack: H("#fbf6eb"), MenuBorder: H("#d0c2a2"),
        Tile: H("#f1e8d3"), Warning: H("#94560a"),
        PinBack: H("#e4efd9"), PinBackHover: H("#d6e7c7"), PinBackActive: H("#c7deb4"), PinBackFlash: H("#4f8c3a"), PinBorder: H("#8fb47a"), PinText: H("#2f5a22"));

    /// <summary>الثيمات بترتيب ظهورها في «المظهر» (بعد «تلقائي»).</summary>
    public static readonly Palette[] All = { Dark, Light, Blue, Sepia };

    public static Palette? ByKey(string? key) => All.FirstOrDefault(p => p.Key == key);

    /// <summary>ألوان الخلفيات والحدود (BackColor ولون الملء) باسمها.</summary>
    public IEnumerable<(string Name, Color Color)> BackTokens()
    {
        yield return (nameof(Window), Window); yield return (nameof(Back), Back); yield return (nameof(Panel), Panel);
        yield return (nameof(PanelLight), PanelLight); yield return (nameof(Border), Border); yield return (nameof(Input), Input);
        yield return (nameof(InputBorder), InputBorder); yield return (nameof(SelectionInactive), SelectionInactive);
        yield return (nameof(Badge), Badge); yield return (nameof(IndentGuide), IndentGuide); yield return (nameof(MenuBack), MenuBack);
        yield return (nameof(MenuBorder), MenuBorder); yield return (nameof(AccentDark), AccentDark); yield return (nameof(Tile), Tile);
        yield return (nameof(Accent), Accent); yield return (nameof(Success), Success); yield return (nameof(Danger), Danger);
        yield return (nameof(PinBack), PinBack); yield return (nameof(PinBackActive), PinBackActive);
    }

    /// <summary>ألوان النصوص (ForeColor) باسمها.</summary>
    public IEnumerable<(string Name, Color Color)> ForeTokens()
    {
        yield return (nameof(Text), Text); yield return (nameof(Muted), Muted); yield return (nameof(Strong), Strong);
        yield return (nameof(Accent), Accent); yield return (nameof(Success), Success); yield return (nameof(Danger), Danger);
        yield return (nameof(Folder), Folder); yield return (nameof(CourseColor), CourseColor); yield return (nameof(PlaceColor), PlaceColor);
        yield return (nameof(Warning), Warning); yield return (nameof(PinText), PinText);
    }

    /// <summary>لون بالاسم (للتبديل: نفس الاسم في الثيم الجديد).</summary>
    public Color Token(string name) => name switch
    {
        nameof(Window) => Window, nameof(Back) => Back, nameof(Panel) => Panel, nameof(PanelLight) => PanelLight, nameof(Border) => Border,
        nameof(Input) => Input, nameof(InputBorder) => InputBorder, nameof(SelectionInactive) => SelectionInactive, nameof(Badge) => Badge,
        nameof(IndentGuide) => IndentGuide, nameof(MenuBack) => MenuBack, nameof(MenuBorder) => MenuBorder, nameof(AccentDark) => AccentDark,
        nameof(Tile) => Tile, nameof(Accent) => Accent, nameof(Success) => Success, nameof(Danger) => Danger,
        nameof(PinBack) => PinBack, nameof(PinBackActive) => PinBackActive,
        nameof(Text) => Text, nameof(Muted) => Muted, nameof(Strong) => Strong, nameof(Folder) => Folder,
        nameof(CourseColor) => CourseColor, nameof(PlaceColor) => PlaceColor, nameof(Warning) => Warning, nameof(PinText) => PinText,
        _ => Color.Empty
    };

    /// <summary>متغيرات CSS لصفحات WebView2 (نفس الأسماء في كل الصفحات).</summary>
    public string CssVars() =>
        $"--th-window:{Theme.Hex(Window)};--th-back:{Theme.Hex(Back)};--th-panel:{Theme.Hex(Panel)};--th-panel-light:{Theme.Hex(PanelLight)};" +
        $"--th-border:{Theme.Hex(Border)};--th-text:{Theme.Hex(Text)};--th-muted:{Theme.Hex(Muted)};--th-strong:{Theme.Hex(Strong)};" +
        $"--th-accent:{Theme.Hex(Accent)};--th-accent-dark:{Theme.Hex(AccentDark)};--th-sel-text:{Theme.Hex(SelText)};" +
        $"--th-success:{Theme.Hex(Success)};--th-danger:{Theme.Hex(Danger)};--th-warning:{Theme.Hex(Warning)};" +
        $"--th-input:{Theme.Hex(Input)};--th-input-border:{Theme.Hex(InputBorder)};--th-menu:{Theme.Hex(MenuBack)};--th-menu-border:{Theme.Hex(MenuBorder)};";
}
