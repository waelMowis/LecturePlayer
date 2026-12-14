using System.Reflection;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// ثيمات البرنامج (غامق، فاتح، أزرق، ورقي، تلقائي): القائمة «عرض ← الثيم»، والتبديل وأنت شغال،
/// وتنبيه مرة واحدة لمستخدمي النسخ القديمة إن فيه ثيم فاتح.
/// </summary>
internal sealed partial class MainForm
{
    private bool _themeHooked;

    /// <summary>بيتنادى مرة من بناء الشباك.</summary>
    private void HookThemes()
    {
        if (_themeHooked) return;
        _themeHooked = true;
        ThemeManager.Changed += OnThemeChanged;
        FormClosed += (_, _) => ThemeManager.Changed -= OnThemeChanged;
    }

    /// <summary>يغيّر الثيم ويحفظه (من القائمة أو من الفحص).</summary>
    internal void SetTheme(string choice)
    {
        _settings.Theme = choice;
        _settings.ThemeHintShown = true;
        SaveSettings();
        ThemeManager.Apply(choice);
    }

    private ToolStripMenuItem BuildThemeMenu()
    {
        var menu = new ToolStripMenuItem("الثيم") { ForeColor = Theme.Text };
        foreach (var (key, name) in ThemeManager.Choices)
        {
            var it = new ToolStripMenuItem(name) { ForeColor = Theme.Text, Tag = key };
            it.Click += (_, _) => SetTheme(key);
            menu.DropDownItems.Add(it);
        }
        menu.DropDownItems.Add(new ToolStripSeparator());
        var more = new ToolStripMenuItem("إعدادات المظهر…") { ForeColor = Theme.Text };
        more.Click += (_, _) => SettingsDialog();
        menu.DropDownItems.Add(more);
        menu.DropDownOpening += (_, _) =>
        {
            foreach (ToolStripItem i in menu.DropDownItems)
                if (i is ToolStripMenuItem mi && mi.Tag is string k) mi.Checked = k == ThemeManager.Choice;
        };
        return menu;
    }

    /// <summary>
    /// بعد ما الشبابيك اتلوّنت: الحاجات اللي ألوانها مرسومة مرة واحدة (أيقونات الشجرة، أسماء العناصر الملوّنة)
    /// بتتعمل تاني، والقوائم المحفوظة في حقول (مش جوه شباك) بتتلوّن.
    /// </summary>
    private void OnThemeChanged(Palette old)
    {
        if (IsDisposed) return;
        try
        {
            ReplaceIcons(_tree);
            ReplaceIcons(_shelfTree);
            ReplaceIcons(_lessonsTree);
            RebuildTree();
            if (!_shelfTree.IsDisposed) RebuildShelf();
            if (!_lessonsTree.IsDisposed) RebuildLessonsTree();
        }
        catch (Exception ex) { Log.Error("theme trees", ex); }

        // القوائم المنبثقة المحفوظة في حقول الشباك (مش مربوطة بأداة)
        foreach (var f in GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
        {
            if (!typeof(ToolStrip).IsAssignableFrom(f.FieldType)) continue;
            try { if (f.GetValue(this) is ToolStrip ts && !ts.IsDisposed && ts.Parent == null) ThemeManager.RemapStrip(ts, old); }
            catch { }
        }

        try
        {
            if (_reader != null && !_reader.IsDisposed)
            {
                _reader.BackColor = ReaderPane.PageBack;
                try { _reader.Web.DefaultBackgroundColor = ReaderPane.PageBack; } catch { }
            }
            _quranPage?.SyncAppTheme();
            _adhkarPage?.ApplyTheme();
            ThemeChangedExtra?.Invoke();
        }
        catch (Exception ex) { Log.Error("theme pages", ex); }
        RefreshTabStrip();
        Invalidate(true);
    }

    /// <summary>أجزاء تانية بتسجّل هنا لو محتاجة تعمل حاجة بعد تبديل الثيم (زي المخططات).</summary>
    private event Action? ThemeChangedExtra;

    private void ReplaceIcons(TreeView tv)
    {
        if (tv.IsDisposed || tv.ImageList == null) return;
        var old = tv.ImageList;
        // الأيقونات المخصّصة (لون/شكل) بتتعمل تاني عند إعادة بناء الشجرة
        tv.ImageList = Theme.CreateTreeIcons(old.ImageSize.Width);
        old.Dispose();
    }

    /// <summary>
    /// مستخدم كان عنده البرنامج قبل الثيمات (فاتح على الغامق): سطر واحد مرة واحدة إن فيه ثيم فاتح.
    /// </summary>
    private void MaybeShowThemeHint()
    {
        if (_settings.ThemeHintShown || SmokeTest.Active) return;
        _settings.ThemeHintShown = true;
        SaveSettings();
        if (ThemeManager.Choice != "dark") return;   // تثبيت جديد (تلقائي) أو اختار بنفسه
        ShowBanner("جديد: يمكنك الآن اختيار ثيم فاتح أو أزرق أو ورقي للبرنامج من الإعدادات ← المظهر.", BannerKind.Info,
            "اختر الثيم", SettingsDialog, seconds: 20, key: "theme-hint");
    }
}
