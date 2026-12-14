using System.ComponentModel;
using System.Reflection;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;
using LecturePlayer.Data;

namespace LecturePlayer.UI;

/// <summary>
/// اختيار الثيم وتبديله وأنت شغال:
/// «auto» بيقرا إعداد ويندوز (التطبيقات فاتحة/غامقة) ويتغير معاه، والباقي ثيم ثابت.
/// التبديل: الباليتة تتغير، كل لون محفوظ في أداة مفتوحة يتبدّل بنفس اسمه في الثيم الجديد،
/// السكرول وشريط العنوان يتعاد تطبيقهم، وصفحات WebView2 بتاخد data-theme ومتغيرات --th-*.
/// </summary>
internal static class ThemeManager
{
    public const string Auto = "auto";

    /// <summary>الاختيارات بترتيب «المظهر»: (المفتاح، الاسم).</summary>
    public static readonly (string Key, string Name)[] Choices =
        new[] { (Auto, "تلقائي (ويندوز)") }.Concat(Palette.All.Select(p => (p.Key, p.Name))).ToArray();

    /// <summary>الاختيار المحفوظ (ممكن «auto»).</summary>
    public static string Choice { get; private set; } = "dark";

    /// <summary>بيتنادى بعد تبديل الثيم (الشبابيك اتلوّنت) ومعاه الثيم القديم: لإعادة رسم الأيقونات وغيره.</summary>
    public static event Action<Palette>? Changed;

    /// <summary>للفحص: لو مش null بيُستخدم بدل قراءة الريجستري.</summary>
    internal static bool? SystemLightOverride;

    /// <summary>ويندوز على وضع التطبيقات الفاتح؟ (HKCU\...\Personalize\AppsUseLightTheme)</summary>
    public static bool SystemUsesLight()
    {
        if (SystemLightOverride is { } o) return o;
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v != 0;
        }
        catch { return false; }
    }

    public static Palette Resolve(string? choice) =>
        choice == Auto ? (SystemUsesLight() ? Palette.Light : Palette.Dark) : Palette.ByKey(choice) ?? Palette.Dark;

    /// <summary>
    /// الاختيار الافتراضي: تثبيت جديد (ملف الإعدادات مش موجود قبل كده) = «تلقائي»،
    /// واللي عنده البرنامج قبل الثيمات يفضل على الغامق لحد ما يغيّر بنفسه.
    /// </summary>
    public static string DefaultChoice(bool settingsFileExisted) => settingsFileExisted ? "dark" : Auto;

    private static bool _listening;

    /// <summary>أول تشغيل: قبل بناء أي شباك.</summary>
    public static void Init(string? choice)
    {
        Choice = choice is { Length: > 0 } c && (c == Auto || Palette.ByKey(c) != null) ? c : "dark";
        Theme.Use(Resolve(Choice));
        if (!_listening)
        {
            _listening = true;
            try { SystemEvents.UserPreferenceChanged += OnSystemPreference; } catch { }
        }
    }

    private static void OnSystemPreference(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (Choice != Auto || e.Category != UserPreferenceCategory.General) return;
        var target = Resolve(Auto);
        if (target == Theme.Current) return;
        var f = Application.OpenForms.Cast<Form>().FirstOrDefault(x => !x.IsDisposed && x.IsHandleCreated);
        if (f == null) return;
        try { f.BeginInvoke(new Action(() => Apply(Auto))); } catch { }
    }

    /// <summary>
    /// يطبّق الاختيار فورًا على كل الشبابيك المفتوحة. بيرجع الوقت اللي خده (ملّي ثانية).
    /// </summary>
    public static long Apply(string choice)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Choice = choice == Auto || Palette.ByKey(choice) != null ? choice : "dark";
        var old = Theme.Current;
        var neu = Resolve(Choice);
        if (old == neu) return 0;
        Theme.Use(neu);
        var back = Map(old.BackTokens(), neu);
        var fore = Map(old.ForeTokens(), neu);
        foreach (var f in Application.OpenForms.Cast<Form>().ToList())
        {
            if (f.IsDisposed) continue;
            f.SuspendLayout();
            try { Remap(f, back, fore, old); }
            catch (Exception ex) { Log.Error("theme remap " + f.Name, ex); }
            f.ResumeLayout(false);
        }
        NativeMethods.ReapplyAll();
        PushToWebViews();
        try { Changed?.Invoke(old); } catch (Exception ex) { Log.Error("theme changed", ex); }
        foreach (var f in Application.OpenForms.Cast<Form>().ToList())
            if (!f.IsDisposed) f.Invalidate(true);
        Log.Info($"theme {old.Key} → {neu.Key} ({Choice}) in {sw.ElapsedMilliseconds} ms");
        return sw.ElapsedMilliseconds;
    }

    private static Dictionary<int, Color> Map(IEnumerable<(string Name, Color Color)> oldTokens, Palette neu)
    {
        var d = new Dictionary<int, Color>();
        foreach (var (name, c) in oldTokens) d.TryAdd(c.ToArgb(), neu.Token(name));
        return d;
    }

    // ---------------- إعادة تلوين الأدوات ----------------

    private static readonly Dictionary<Type, PropertyInfo[]> _colorProps = new();

    /// <summary>خصائص الألوان القابلة للكتابة في أدوات «مسار» نفسها (Fill، BorderColor…)، غير BackColor/ForeColor.</summary>
    private static PropertyInfo[] ColorProps(Type t)
    {
        if (_colorProps.TryGetValue(t, out var ps)) return ps;
        ps = t.Namespace?.StartsWith("LecturePlayer", StringComparison.Ordinal) == true
            ? t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.PropertyType == typeof(Color) && p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0
                            && p.Name is not ("BackColor" or "ForeColor") && p.DeclaringType?.Namespace?.StartsWith("LecturePlayer", StringComparison.Ordinal) == true)
                .ToArray()
            : Array.Empty<PropertyInfo>();
        _colorProps[t] = ps;
        return ps;
    }

    private static readonly Dictionary<Type, (PropertyDescriptor? Back, PropertyDescriptor? Fore)> _desc = new();

    private static (PropertyDescriptor? Back, PropertyDescriptor? Fore) Desc(Control c)
    {
        var t = c.GetType();
        if (_desc.TryGetValue(t, out var d)) return d;
        var props = TypeDescriptor.GetProperties(c);
        d = (props["BackColor"], props["ForeColor"]);
        _desc[t] = d;
        return d;
    }

    private static bool Swap(Dictionary<int, Color> map, Color c, out Color to)
    {
        to = c;
        if (c.IsEmpty || c.A == 0) return false;
        return map.TryGetValue(c.ToArgb(), out to) && to.ToArgb() != c.ToArgb();
    }

    /// <summary>لون خلفية «ملوّنة» (زرار أزرق/أحمر/أخضر): النص الأبيض فوقها يفضل أبيض.</summary>
    private static bool IsColoredFill(Color back, Palette old) =>
        back.ToArgb() == old.Accent.ToArgb() || back.ToArgb() == old.Danger.ToArgb() || back.ToArgb() == old.Success.ToArgb() ||
        back.ToArgb() == old.PinBackFlash.ToArgb() || (back.GetSaturation() > 0.45f && back.GetBrightness() is > 0.25f and < 0.75f);

    internal static void Remap(Control c, Dictionary<int, Color> back, Dictionary<int, Color> fore, Palette old)
    {
        var (bd, fd) = Desc(c);
        var oldBack = c.BackColor;
        // اللون المضبوط على الأداة نفسها بس (مش الموروث من الأب: ده بيتغير لوحده)
        bool ownBack = bd?.ShouldSerializeValue(c) ?? true;
        bool ownFore = fd?.ShouldSerializeValue(c) ?? true;
        if (ownBack && Swap(back, oldBack, out var nb)) c.BackColor = nb;
        if (ownFore && !(c.ForeColor.ToArgb() == old.Strong.ToArgb() && IsColoredFill(oldBack, old)) && Swap(fore, c.ForeColor, out var nf)) c.ForeColor = nf;

        foreach (var p in ColorProps(c.GetType()))
        {
            try
            {
                var v = (Color)p.GetValue(c)!;
                if (Swap(back, v, out var to) || Swap(fore, v, out to)) p.SetValue(c, to);
            }
            catch { }
        }

        switch (c)
        {
            case ButtonBase b when b.FlatStyle == FlatStyle.Flat:
                var fa = b.FlatAppearance;
                if (Swap(back, fa.MouseOverBackColor, out var a1)) fa.MouseOverBackColor = a1;
                if (Swap(back, fa.MouseDownBackColor, out var a2)) fa.MouseDownBackColor = a2;
                if (Swap(back, fa.BorderColor, out var a3)) fa.BorderColor = a3;
                if (Swap(back, fa.CheckedBackColor, out var a4)) fa.CheckedBackColor = a4;
                break;
            case TreeView tv:
                if (Swap(back, tv.LineColor, out var lc)) tv.LineColor = lc;
                RemapNodes(tv.Nodes, back, fore);
                break;
            case ListView lv:
                foreach (ListViewItem it in lv.Items)
                {
                    if (Swap(back, it.BackColor, out var ib)) it.BackColor = ib;
                    if (Swap(fore, it.ForeColor, out var ifc)) it.ForeColor = ifc;
                }
                break;
            case DataGridView g:
                if (Swap(back, g.BackgroundColor, out var gb)) g.BackgroundColor = gb;
                if (Swap(back, g.GridColor, out var gc)) g.GridColor = gc;
                RemapStyle(g.DefaultCellStyle, back, fore);
                RemapStyle(g.ColumnHeadersDefaultCellStyle, back, fore);
                RemapStyle(g.RowHeadersDefaultCellStyle, back, fore);
                RemapStyle(g.AlternatingRowsDefaultCellStyle, back, fore);
                RemapStyle(g.RowsDefaultCellStyle, back, fore);
                break;
            case LinkLabel ll:
                if (Swap(fore, ll.LinkColor, out var l1)) ll.LinkColor = l1;
                if (Swap(fore, ll.ActiveLinkColor, out var l2)) ll.ActiveLinkColor = l2;
                if (Swap(fore, ll.VisitedLinkColor, out var l3)) ll.VisitedLinkColor = l3;
                break;
            case WebView2 wv:
                if (Swap(back, wv.DefaultBackgroundColor, out var wb)) try { wv.DefaultBackgroundColor = wb; } catch { }
                break;
            case ToolStrip ts:
                RemapItems(ts.Items, back, fore, old);
                break;
        }
        if (c.ContextMenuStrip is { } cms) Remap(cms, back, fore, old);
        foreach (Control child in c.Controls) Remap(child, back, fore, old);
    }

    private static void RemapStyle(DataGridViewCellStyle s, Dictionary<int, Color> back, Dictionary<int, Color> fore)
    {
        if (Swap(back, s.BackColor, out var b)) s.BackColor = b;
        if (Swap(fore, s.ForeColor, out var f)) s.ForeColor = f;
        if (Swap(back, s.SelectionBackColor, out var sb)) s.SelectionBackColor = sb;
        if (Swap(fore, s.SelectionForeColor, out var sf)) s.SelectionForeColor = sf;
    }

    private static void RemapNodes(TreeNodeCollection nodes, Dictionary<int, Color> back, Dictionary<int, Color> fore)
    {
        foreach (TreeNode n in nodes)
        {
            if (Swap(back, n.BackColor, out var b)) n.BackColor = b;
            if (Swap(fore, n.ForeColor, out var f)) n.ForeColor = f;
            if (n.Nodes.Count > 0) RemapNodes(n.Nodes, back, fore);
        }
    }

    private static void RemapItems(ToolStripItemCollection items, Dictionary<int, Color> back, Dictionary<int, Color> fore, Palette old)
    {
        foreach (ToolStripItem it in items)
        {
            if (Swap(back, it.BackColor, out var b)) it.BackColor = b;
            if (!(it.ForeColor.ToArgb() == old.Strong.ToArgb() && IsColoredFill(it.BackColor, old)) && Swap(fore, it.ForeColor, out var f)) it.ForeColor = f;
            foreach (var p in ColorProps(it.GetType()))
            {
                try
                {
                    var v = (Color)p.GetValue(it)!;
                    if (Swap(back, v, out var to) || Swap(fore, v, out to)) p.SetValue(it, to);
                }
                catch { }
            }
            if (it is ToolStripControlHost h && h.Control != null) Remap(h.Control, back, fore, old);
            if (it is ToolStripDropDownItem dd && dd.HasDropDownItems)
            {
                if (Swap(back, dd.DropDown.BackColor, out var db)) dd.DropDown.BackColor = db;
                RemapItems(dd.DropDownItems, back, fore, old);
            }
        }
    }

    /// <summary>
    /// قوائم منفصلة (مش جوه شباك): ContextMenuStrip المحفوظة في حقول. بيتنادى من اللي ماسكها.
    /// </summary>
    internal static void RemapStrip(ToolStrip strip, Palette old)
    {
        var neu = Theme.Current;
        Remap(strip, Map(old.BackTokens(), neu), Map(old.ForeTokens(), neu), old);
    }

    // ---------------- صفحات WebView2 ----------------

    private static readonly List<WeakReference<WebView2>> _webs = new();

    /// <summary>
    /// السكربت اللي بيحط الثيم على الصفحة: data-theme على &lt;html&gt; ومتغيرات --th-* عليه،
    /// وحدث «masartheme» للصفحات اللي محتاجة تعمل حاجة زيادة (زي المخططات).
    /// </summary>
    public static string Script()
    {
        var p = Theme.Current;
        string vars = p.CssVars().Replace("'", "");
        // لو الصفحة عليها الثيم ده أصلًا: ولا حاجة (من غير ما المتصفح يعيد حساب الألوان كل مرة الصفحة تحمّل)
        return "(function(){var d=document.documentElement;if(!d||d.dataset.theme==='" + p.Key + "')return;d.dataset.theme='" + p.Key + "';d.dataset.themeDark='" + (p.IsDark ? "1" : "0") + "';" +
               "d.style.cssText=(d.style.cssText||'').replace(/--th-[^;]*;?/g,'')+'" + vars + "';" +
               "d.style.colorScheme='" + (p.IsDark ? "dark" : "light") + "';" +
               "try{window.dispatchEvent(new CustomEvent('masartheme',{detail:{theme:'" + p.Key + "',dark:" + (p.IsDark ? "true" : "false") + "}}));}catch(e){}})();";
    }

    /// <summary>
    /// تسجيل صفحة WebView2 عشان تاخد الثيم: عند كل تحميل (قبل أول رسم) وعند كل تبديل.
    /// بيتنادى بعد EnsureCoreWebView2Async.
    /// </summary>
    public static void Attach(WebView2 web)
    {
        if (web?.CoreWebView2 == null) return;
        lock (_webs)
        {
            _webs.RemoveAll(w => !w.TryGetTarget(out var x) || x.IsDisposed);
            if (_webs.Any(w => w.TryGetTarget(out var x) && ReferenceEquals(x, web))) { Push(web); return; }
            _webs.Add(new WeakReference<WebView2>(web));
        }
        SetScheme(web);
        // DOMContentLoaded بدري قبل أي رسم: السكربت يقرا الثيم الحالي من متغير بيتحدّث مع كل تبديل
        web.CoreWebView2.DOMContentLoaded += (_, _) => Push(web);
        _ = AddEarlyScriptAsync(web);
        Push(web);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<WebView2, string> _early = new();

    private static async Task AddEarlyScriptAsync(WebView2 web)
    {
        try
        {
            if (_early.TryGetValue(web, out var id)) { web.CoreWebView2.RemoveScriptToExecuteOnDocumentCreated(id); _early.Remove(web); }
            string nid = await web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(
                Script());
            _early.AddOrUpdate(web, nid);
        }
        catch { }
    }

    /// <summary>لون أشرطة التمرير والعناصر الافتراضية في الصفحات: بيتغير بس لو مختلف (التغيير بيعيد رسم كل صفحات الملف الشخصي).</summary>
    private static void SetScheme(WebView2 web)
    {
        try
        {
            var want = Theme.IsDark ? Microsoft.Web.WebView2.Core.CoreWebView2PreferredColorScheme.Dark : Microsoft.Web.WebView2.Core.CoreWebView2PreferredColorScheme.Light;
            var profile = web.CoreWebView2.Profile;
            if (profile.PreferredColorScheme != want) profile.PreferredColorScheme = want;
        }
        catch { }
    }

    private static void Push(WebView2 web)
    {
        try
        {
            if (web.IsDisposed || web.CoreWebView2 == null) return;
            _ = web.CoreWebView2.ExecuteScriptAsync(Script());
        }
        catch { }
    }

    private static void PushToWebViews()
    {
        List<WebView2> list;
        lock (_webs) list = _webs.Select(w => w.TryGetTarget(out var x) ? x : null).Where(x => x != null && !x.IsDisposed).Cast<WebView2>().ToList();
        foreach (var w in list)
        {
            SetScheme(w);
            _ = AddEarlyScriptAsync(w);
            Push(w);
        }
    }

    /// <summary>للفحص: الصفحات المسجلة الحية.</summary>
    internal static List<WebView2> WebViewsForTest()
    {
        lock (_webs) return _webs.Select(w => w.TryGetTarget(out var x) ? x : null).Where(x => x != null && !x.IsDisposed).Cast<WebView2>().ToList();
    }

    /// <summary>للفحص: عدد الصفحات المسجلة.</summary>
    internal static int WebCount { get { lock (_webs) return _webs.Count(w => w.TryGetTarget(out var x) && !x.IsDisposed); } }
}
