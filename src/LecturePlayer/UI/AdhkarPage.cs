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
    private readonly PillButton _counter = new("", PillStyle.Primary), _prev = new("السابق"), _next = new("التالي");
    private readonly Dictionary<string, PillButton> _catButtons = new();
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
    public AdhkarPage(Func<AdhkarBook> book, Func<DateOnly> today, Dictionary<string, (DateOnly Day, AdhkarProgress P)> progress)
    {
        _book = book;
        _progress = progress;
        _today = today;
        BackColor = Theme.Window;
        RightToLeft = RightToLeft.Yes;

        var arabic = PickFont(new[] { "Sakkal Majalla", "Traditional Arabic", "Segoe UI" });
        _fontName = arabic;
        _baseFont = arabic == "Segoe UI" ? 17f : 22f;
        _text.Dock = DockStyle.Fill; _text.Font = new Font(arabic, _baseFont); _text.ForeColor = Theme.Text;
        _text.Padding = new Padding(24, 0, 24, 0);
        // الخط يكبر مع الشاشة (شاشة «عبادتي» الكاملة): من حجمه الأساسي حتى مرة ونصف
        _card.Resize += (_, _) =>
        {
            float size = Math.Clamp(_baseFont * _card.Width / 620f, _baseFont, _baseFont * 1.6f);
            if (Math.Abs(_text.Font.Size - size) > 0.5f) _text.Font = new Font(_fontName, size);
        };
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
        _position.Dock = DockStyle.Top; _position.Height = 24; _position.ForeColor = Theme.Muted; _position.TextAlign = ContentAlignment.MiddleRight;
        _empty.Dock = DockStyle.Fill; _empty.ForeColor = Theme.Muted; _empty.TextAlign = ContentAlignment.MiddleCenter; _empty.Visible = false;

        var bar = new Panel { Dock = DockStyle.Bottom, Height = 70, BackColor = Theme.Panel };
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
        _counter.Click += (_, _) => Tap();
        _prev.Click += (_, _) => { _p?.Previous(); Show(); };
        _next.Click += (_, _) => { _p?.Next(); Show(); };

        _card.Controls.Add(_text);
        _card.Controls.Add(_empty);
        _card.Controls.Add(_bar);
        _card.Controls.Add(_position);
        _card.Controls.Add(_reference);
        _card.Controls.Add(_virtue);
        _card.Controls.Add(bar);
        Controls.Add(_card);
        Controls.Add(_cats);
        BuildCategories();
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

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData is Keys.Space or Keys.Enter) { Tap(); return true; }
        if (keyData == Keys.Left) { _p?.Next(); Show(); return true; }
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
        if (_p == null) { _text.Text = "اختر قسمًا من الأعلى."; _counter.Visible = _prev.Visible = _next.Visible = false; return; }
        _counter.Visible = _prev.Visible = _next.Visible = true;
        var d = _p.Current;
        string title = book[_p.CategoryId]?.Title ?? "";
        if (_p.Done)
        {
            _text.Text = $"أتممت {title} ✓\nتقبّل الله منك.";
            _position.Text = $"{title} — {_p.Total} من {_p.Total}";
            _virtue.Text = _reference.Text = "";
            _counter.Text = "✓";
            return;
        }
        _text.Text = d == null ? "" : WithBasmalaOnTop(d.Text);
        _virtue.Text = d?.Virtue ?? "";
        _reference.Text = d?.Reference != null ? "المصدر: " + d.Reference : "";
        _position.Text = $"{title} — {_p.Index + 1} من {_p.Total}";
        _bar.Invalidate();
        _counter.Text = _p.Remaining.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _counter.Size = new Size(150, 54);
        _prev.Enabled = _p.Index > 0;
        _next.Enabled = _p.Index + 1 < _p.Total;
    }
}
