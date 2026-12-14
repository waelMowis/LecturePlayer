using LecturePlayer.Data;

namespace LecturePlayer.UI;

/// <summary>
/// صفحة «الأذكار»: أقسام بالأعلى، والذكر الحالي بخط كبير، وعدّاد كبير (ضغطة أو مسافة أو Enter) ينقص حتى الصفر ثم ينتقل للتالي.
/// التقدّم في كل قسم يبقى ما دام اليوم نفسه. عند إتمام القسم يُستدعى <see cref="Completed"/>.
/// </summary>
internal sealed class AdhkarPage : Panel
{
    private readonly Func<AdhkarBook> _book;
    private readonly Func<DateOnly> _today;
    private readonly FlowLayoutPanel _cats = new() { Dock = DockStyle.Right, Width = 200, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Theme.Window, Padding = new Padding(0, 0, 12, 0) };
    private readonly Panel _bar = new() { Dock = DockStyle.Top, Height = 6 };
    private float _baseFont = 22f;
    private string _fontName = "Segoe UI";
    private readonly Card _card = new() { Fill = Theme.Panel, BackColor = Theme.Panel, Dock = DockStyle.Fill, Padding = new Padding(18, 14, 18, 14) };
    private readonly Label _text = new(), _virtue = new(), _reference = new(), _position = new(), _empty = new();
    /// <summary>الذكر داخل لوحة تمرير: الخط يصغر حتى يظهر الذكر كله، وإن لم يكفِ أصغر حجم مقروء ظهر شريط تمرير (لا قصّ أبدًا).</summary>
    private readonly Panel _textHost = new() { Dock = DockStyle.Fill, AutoScroll = true };
    private readonly Panel _top = new() { Dock = DockStyle.Top, Height = 34 };
    private readonly PillButton _counter = new("", PillStyle.Primary), _prev = new("السابق"), _next = new("التالي"), _theme = new("");
    private readonly Func<IbadaSettings>? _settings;
    private readonly Action? _saveSettings;
    private readonly Dictionary<string, PillButton> _catButtons = new();
    private readonly Panel _buttons = new() { Dock = DockStyle.Bottom, Height = 70, BackColor = Theme.Panel };
    private readonly Dictionary<string, (DateOnly Day, AdhkarProgress P)> _progress;
    private AdhkarProgress? _p;

    public event Action<string>? Completed;
    internal AdhkarProgress? ProgressForTest => _p;
    internal string TextForTest => _text.Text;

    /// <summary>سورة تبدأ بالبسملة: البسملة وحدها في سطر فوقها (احترامًا لكلام الله)، كما في المصحف.</summary>
    internal static string WithBasmalaOnTop(string text)
    {
        var (has, rest) = Quran.SplitBasmala(text);
        return has ? Quran.Basmala + "\n" + rest : text;
    }
    internal string CounterForTest => _counter.Text;

    /// <param name="progress">التقدّم محفوظ خارج الصفحة: يبقى بعد إغلاق النافذة وفتحها في اليوم نفسه.</param>
    public AdhkarPage(Func<AdhkarBook> book, Func<DateOnly> today, Dictionary<string, (DateOnly Day, AdhkarProgress P)> progress,
        Func<IbadaSettings>? settings = null, Action? saveSettings = null)
    {
        _book = book;
        _settings = settings;
        _saveSettings = saveSettings;
        _progress = progress;
        _today = today;
        BackColor = Theme.Window;
        RightToLeft = RightToLeft.Yes;

        var arabic = PickFont(new[] { "Sakkal Majalla", "Traditional Arabic", "Segoe UI" });
        _fontName = arabic;
        _baseFont = arabic == "Segoe UI" ? 17f : 22f;
        _text.AutoSize = false; _text.Font = new Font(arabic, _baseFont); _text.ForeColor = Theme.Text;
        _text.Padding = new Padding(24, 0, 24, 0);
        _textHost.Controls.Add(_text);
        // الخط يكبر مع الشاشة (شاشة «عبادتي» الكاملة) ويصغر حتى يظهر الذكر كله
        _textHost.Resize += (_, _) => FitText();
        _bar.BackColor = Theme.Back;
        _bar.Paint += (_, e) =>
        {
            if (_p == null || _p.Total == 0) return;
            float frac = _p.Done ? 1f : (float)_p.Index / _p.Total;
            using var b = new SolidBrush(Theme.Success);
            int w = (int)(_bar.Width * frac);
            e.Graphics.FillRectangle(b, _bar.Width - w, 0, w, _bar.Height);   // يمتلئ من اليمين
        };
        _text.TextAlign = ContentAlignment.MiddleCenter; _text.RightToLeft = RightToLeft.Yes; _text.UseMnemonic = false;
        _virtue.Dock = DockStyle.Bottom; _virtue.Height = 52; _virtue.ForeColor = Theme.Muted; _virtue.TextAlign = ContentAlignment.TopCenter; _virtue.UseMnemonic = false;
        _reference.Dock = DockStyle.Bottom; _reference.Height = 22; _reference.ForeColor = Theme.Muted; _reference.TextAlign = ContentAlignment.MiddleCenter; _reference.Font = new Font("Segoe UI", 8.5f); _reference.UseMnemonic = false;
        _position.Dock = DockStyle.Fill; _position.ForeColor = Theme.Muted; _position.TextAlign = ContentAlignment.MiddleRight;
        _theme.Dock = DockStyle.Left; _theme.Width = 96; _theme.Font = new Font("Segoe UI", 9.5f);
        _theme.Click += (_, _) => ToggleTheme();
        _top.Controls.Add(_position); _top.Controls.Add(_theme);
        _empty.Dock = DockStyle.Fill; _empty.ForeColor = Theme.Muted; _empty.TextAlign = ContentAlignment.MiddleCenter; _empty.Visible = false;

        var bar = _buttons;
        _counter.Font = new Font("Segoe UI", 16f, FontStyle.Bold);
        _counter.Size = new Size(150, 54);
        _counter.Anchor = AnchorStyles.None;
        _prev.Anchor = _next.Anchor = AnchorStyles.None;
        bar.Controls.Add(_counter); bar.Controls.Add(_prev); bar.Controls.Add(_next);
        bar.Resize += (_, _) =>
        {
            _counter.Location = new Point((bar.Width - _counter.Width) / 2, 8);
            _next.Location = new Point(_counter.Left - _next.Width - 16, 18);
            _prev.Location = new Point(_counter.Right + 16, 18);
        };
        _counter.Click += (_, _) => { if (_p is { Done: true }) Restart(); else Tap(); };
        _prev.Click += (_, _) => { _p?.Previous(); Show(); };
        _next.Click += (_, _) => { _p?.Next(); Show(); };

        _card.Controls.Add(_textHost);
        _card.Controls.Add(_empty);
        _card.Controls.Add(_bar);
        _card.Controls.Add(_top);
        _card.Controls.Add(_reference);
        _card.Controls.Add(_virtue);
        _card.Controls.Add(bar);
        Controls.Add(_card);
        Controls.Add(_cats);
        BuildCategories();
        ApplyTheme();
    }

    private bool Light => _settings?.Invoke().ReaderLightFor(Theme.IsDark) == true;
    internal bool LightForTest => Light;
    internal Color CardColorForTest => _card.Fill;
    internal void ToggleThemeForTest() => ToggleTheme();

    private void ToggleTheme()
    {
        if (_settings == null) return;
        _settings().ReaderLight = !Light;
        _settings().ReaderThemeChosen = true;
        _saveSettings?.Invoke();
        ApplyTheme();
    }

    /// <summary>ألوان الكارت والنصوص حسب «فاتح/غامق» (يُستدعى أيضًا عند ظهور الصفحة: قد يكون التبديل من المصحف).</summary>
    internal void ApplyTheme()
    {
        var c = ReaderTheme.For(Light);
        _theme.Visible = _settings != null;
        _theme.Text = ReaderTheme.ToggleText(Light);
        BackColor = _cats.BackColor = c.Back;
        _card.Fill = _card.BackColor = c.Card;
        _textHost.BackColor = _top.BackColor = _buttons.BackColor = c.Card;
        _text.BackColor = _virtue.BackColor = _reference.BackColor = _position.BackColor = _empty.BackColor = c.Card;
        _text.ForeColor = c.Text;
        _virtue.ForeColor = _reference.ForeColor = _position.ForeColor = _empty.ForeColor = c.Muted;
        _bar.BackColor = Light ? c.Rule : Theme.Back;
        Invalidate(true);
    }

    /// <summary>
    /// يضبط حجم خط الذكر: يكبر مع عرض الشاشة (حتى مرة ونصف من حجمه الأساسي)، ويصغر حتى يتسع الذكر كله للمساحة.
    /// إن لم يتسع بأصغر حجم مقروء صار الذكر أطول من المساحة وظهر شريط تمرير، فلا يُقصّ منه حرف.
    /// </summary>
    private void FitText()
    {
        // الحجم الكامل للوحة (لا ClientSize: يضيق بعرض شريط التمرير إن كان ظاهرًا من الذكر السابق)
        int w = _textHost.Width, h = _textHost.Height;
        if (w <= 0 || h <= 0) return;
        float target = Math.Clamp(_baseFont * _card.Width / 620f, _baseFont, _baseFont * 1.6f);
        float min = Math.Max(11f, _baseFont * 0.6f);
        float size = target;
        int need = NeededHeight(_fontName, size, w);
        while (need > h && size > min)
        {
            size = Math.Max(min, size - 1f);
            need = NeededHeight(_fontName, size, w);
        }
        if (Math.Abs(_text.Font.Size - size) > 0.1f) _text.Font = new Font(_fontName, size);
        if (need > h)
        {
            // لا يتسع حتى بأصغر خط: الذكر بطوله، والتمرير يظهر (والعرض يترك مكان الشريط)
            int sw = SystemInformation.VerticalScrollBarWidth;
            need = NeededHeight(_fontName, size, w - sw);
            _textHost.AutoScroll = true;
            _textHost.AutoScrollPosition = Point.Empty;
            _text.Bounds = new Rectangle(0, 0, w - sw, need);
        }
        else
        {
            _textHost.AutoScroll = false;   // يتسع: لا أشرطة تمرير، والذكر في وسط المساحة
            _text.Bounds = new Rectangle(0, 0, w, h);
        }
    }

    private const TextFormatFlags Flags = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.RightToLeft | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix;

    /// <summary>ارتفاع الذكر بخط معيّن في عرض معيّن (كما يرسمه Label)، مع هامش أمان صغير.</summary>
    private int NeededHeight(string font, float size, int width)
    {
        using var f = new Font(font, size);
        int inner = Math.Max(10, width - _text.Padding.Horizontal);
        var sz = TextRenderer.MeasureText(_text.Text, f, new Size(inner, int.MaxValue), Flags);
        return sz.Height + _text.Padding.Vertical + 8;
    }

    /// <summary>للفحص: هل يظهر الذكر الحالي كاملًا (يتسع، أو التمرير يكشف بقيته)؟</summary>
    internal string? FitProblemForTest()
    {
        int need = NeededHeight(_fontName, _text.Font.Size, _text.Width) - 8;
        if (need > _text.Height) return $"النص أطول من مكانه ({need} > {_text.Height})";
        if (_text.Height > _textHost.ClientSize.Height + 1 && !_textHost.VerticalScroll.Visible) return "أطول من المساحة بلا شريط تمرير";
        return null;
    }

    /// <summary>للفحص: يمرّ على كل الأذكار في كل الأقسام ويعيد أول ذكر لا يظهر كاملًا.</summary>
    internal string? FirstClippedForTest()
    {
        var old = _p;
        try
        {
            return FirstClipped();
        }
        finally { _p = old; Show(); }
    }

    private string? FirstClipped()
    {
        foreach (var c in _book().Categories)
        {
            var p = new AdhkarProgress(c);
            _p = p;
            for (int i = 0; i < p.Total; i++)
            {
                Show();
                Application.DoEvents();
                if (FitProblemForTest() is string why) return $"{c.Title} {i + 1}: {why}";
                p.Next();
            }
        }
        return null;
    }

    /// <summary>سطر الفضل تحت الذكر: ارتفاعه بقدر نصه (حتى 4 أسطر) بدل 52 نقطة ثابتة كانت تقصّ الفضل الطويل.</summary>
    private void FitVirtue()
    {
        int w = Math.Max(50, _card.ClientSize.Width - _card.Padding.Horizontal);
        if (string.IsNullOrEmpty(_virtue.Text)) { _virtue.Height = 10; return; }
        var sz = TextRenderer.MeasureText(_virtue.Text, _virtue.Font, new Size(w, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix);
        _virtue.Height = Math.Clamp(sz.Height + 8, 22, _virtue.Font.Height * 4 + 8);
    }

    private static string PickFont(string[] names)
    {
        using var fonts = new System.Drawing.Text.InstalledFontCollection();
        var have = fonts.Families.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return names.FirstOrDefault(have.Contains) ?? "Segoe UI";
    }

    private void BuildCategories()
    {
        _cats.Controls.Clear();
        _catButtons.Clear();
        foreach (var c in _book().Categories)
        {
            var b = new PillButton(c.Title) { Margin = new Padding(0, 0, 0, 8), Height = 40, Font = new Font("Segoe UI", 11f) };
            b.AutoSizeToText();
            b.Width = _cats.Width - _cats.Padding.Horizontal - 6;
            string id = c.Id;
            b.Click += (_, _) => Open(id);
            _cats.Controls.Add(b);
            _catButtons[id] = b;
        }
    }

    /// <summary>يفتح قسمًا (ويكمل من حيث توقفت فيه اليوم).</summary>
    public void Open(string categoryId)
    {
        var cat = _book()[categoryId];
        if (cat == null) { Show(); return; }
        var today = _today();
        if (!_progress.TryGetValue(categoryId, out var e) || e.Day != today) _progress[categoryId] = e = (today, new AdhkarProgress(cat));
        _p = e.P;
        foreach (var (id, b) in _catButtons) b.Style = id == categoryId ? PillStyle.Primary : PillStyle.Ghost;
        Show();
    }

    /// <summary>عند ظهور الصفحة: قسم الوقت (الصباح قبل الظهر، والمساء بعده) إن لم يُفتح قسم.</summary>
    public void OnShown(bool morning)
    {
        ApplyTheme();
        if (!_book().Categories.Select(c => c.Id).SequenceEqual(_catButtons.Keys)) { BuildCategories(); _p = null; }
        if (_book().Categories.Count == 0) { Show(); return; }
        if (_p == null) Open(morning ? AdhkarBook.Morning : AdhkarBook.Evening);
        Focus();
    }

    private void Tap()
    {
        if (_p == null || _p.Done) return;
        bool moved = _p.Tap();
        if (_p.Done) Completed?.Invoke(_p.CategoryId);
        Show();
        if (moved && !_p.Done) _text.Focus();
    }

    internal void TapForTest() => Tap();

    /// <summary>بعد الإتمام: الزر الأوسط «↺ من البداية» يعيد القسم من أول ذكر.</summary>
    private void Restart()
    {
        if (_p == null) return;
        _p.Restart();
        Show();
        _text.Focus();
    }

    internal void RestartForTest() => Restart();
    // Visible يُرجع false إن كان أحد الآباء مخفيًا: الفحص يقرأ ما طُلب للزر نفسه
    private bool _navShown;
    internal bool NextVisibleForTest => _navShown;
    internal bool PrevVisibleForTest => _navShown;

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData is Keys.Space or Keys.Enter) { if (_p is { Done: true }) Restart(); else Tap(); return true; }
        if (keyData == Keys.Left) { if (_p is { Done: false }) { _p.Next(); Show(); } return true; }
        if (keyData == Keys.Right) { _p?.Previous(); Show(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private new void Show()
    {
        _bar.Invalidate();
        var book = _book();
        bool none = book.Categories.Count == 0;
        _empty.Visible = none;
        _text.Visible = !none;
        if (none)
        {
            _empty.Text = "لم تُضمَّن نصوص الأذكار في هذا الإصدار.";
            _counter.Visible = _prev.Visible = _next.Visible = false;
            _position.Text = _virtue.Text = _reference.Text = "";
            return;
        }
        if (_p == null) { _text.Text = "اختر قسمًا من الأعلى."; FitText(); _counter.Visible = _prev.Visible = _next.Visible = false; return; }
        _counter.Visible = _prev.Visible = _next.Visible = _navShown = true;
        var d = _p.Current;
        string title = book[_p.CategoryId]?.Title ?? "";
        if (_p.Done)
        {
            _text.Text = $"أتممت {title} ✓\nتقبّل الله منك.";
            FitText();
            _position.Text = $"{title} — {_p.Total} من {_p.Total}";
            _virtue.Text = _reference.Text = "";
            // انتهى القسم: لا «تالي» ولا «سابق»، والزر الأوسط يعيده من البداية
            _prev.Visible = _next.Visible = _navShown = false;
            _counter.Text = "↺ من البداية";
            _counter.Size = new Size(220, 54);
            _counter.Left = (_buttons.Width - _counter.Width) / 2;
            return;
        }
        _text.Text = d == null ? "" : WithBasmalaOnTop(d.Text);
        _virtue.Text = d?.Virtue ?? "";
        FitVirtue();
        FitText();
        _reference.Text = d?.Reference != null ? "المصدر: " + d.Reference : "";
        _position.Text = $"{title} — {_p.Index + 1} من {_p.Total}";
        _bar.Invalidate();
        _counter.Text = _p.Remaining.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _counter.Size = new Size(150, 54);
        _counter.Left = (_buttons.Width - _counter.Width) / 2;
        _prev.Enabled = _p.Index > 0;
        _next.Enabled = _p.Index + 1 < _p.Total;
    }
}
