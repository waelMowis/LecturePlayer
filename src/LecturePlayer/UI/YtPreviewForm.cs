using LecturePlayer.Data;
using LibVLCSharp.Shared;
using LibVLCSharp.WinForms;
using Timer = System.Windows.Forms.Timer;

namespace LecturePlayer.UI;

/// <summary>
/// معاينة نتيجة من «بحث في يوتيوب» في شاشة منبثقة فوق البرنامج: مشغّل مستقل (لا يمس المشغّل الرئيسي ولا المكتبة)،
/// بأزرار تشغيل وتقديم، و«أضف إلى …» و«نزّله…» و«✕ إغلاق». الإغلاق (أو Esc) يوقف التشغيل ويحرر المشغّل كله.
/// </summary>
internal sealed class YtPreviewForm : Form
{
    /// <summary>للفحص: بدل أداة يوتيوب (يرجع رابط ملف محلي مثلًا).</summary>
    internal static Func<string, Task<OnlineStream>>? SmokeResolve;

    private readonly LibVLC _libVLC;
    private readonly Func<string, CancellationToken, Task<OnlineStream?>> _resolve;
    private readonly Func<string, string?> _pipe;
    private readonly MediaPlayer _mp;
    private readonly VideoView _view = new() { Dock = DockStyle.Fill, BackColor = Color.Black };
    private readonly Label _overlay = new()
    {
        Dock = DockStyle.Fill, BackColor = Color.Black, ForeColor = Theme.Text, TextAlign = ContentAlignment.MiddleCenter,
        Font = new Font("Segoe UI", 12f), RightToLeft = RightToLeft.Yes
    };
    private readonly Panel _bar = new() { Dock = DockStyle.Bottom, BackColor = Theme.Panel };
    private readonly SeekBar _seek = new();
    private readonly Label _time = new() { AutoSize = false, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleCenter, RightToLeft = RightToLeft.No };
    private readonly PillButton _play = new("⏸");
    private readonly PillButton _back = new("⏪  10");
    private readonly PillButton _fwd = new("10  ⏩");
    private readonly PillButton _add = new("＋  أضف", PillStyle.Primary);
    /// <summary>مكان الإضافة بجوار زرها: «إلى: …» (نص عربي كامل الاتجاه، يُختصر بـ«…» والكامل في التلميح).</summary>
    private readonly Label _dest = new() { AutoSize = false, AutoEllipsis = true, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleRight, RightToLeft = RightToLeft.Yes };
    private readonly ToolTip _tip = new();
    private readonly PillButton _dl = new("⬇  نزّله…");
    private readonly PillButton _close = new("✕  إغلاق");
    private readonly Timer _tick = new() { Interval = 250 };
    private CancellationTokenSource _cts = new();
    private Media? _media;
    private bool _triedPipe, _released, _closingNow;

    public string Url { get; private set; } = "";
    public string VideoTitle { get; private set; } = "";
    /// <summary>«أضف إلى …» (MainForm يضيف ويرد بالنص الجديد للزر).</summary>
    public event Action<YtPreviewForm>? AddClicked;
    public event Action<YtPreviewForm>? DownloadClicked;

    internal bool PlayingForTest => _mp.IsPlaying;
    internal string OverlayTextForTest => _overlay.Visible ? _overlay.Text : "";
    internal string AddTextForTest => _add.Text + " | " + _dest.Text;
    internal bool ReleasedForTest => _released;
    internal MediaPlayer PlayerForTest => _mp;

    public YtPreviewForm(LibVLC libVLC, Func<string, CancellationToken, Task<OnlineStream?>> resolve, Func<string, string?> pipe)
    {
        _libVLC = libVLC;
        _resolve = resolve;
        _pipe = pipe;
        _mp = new MediaPlayer(libVLC) { EnableMouseInput = false, EnableKeyInput = false };
        _view.MediaPlayer = _mp;

        Text = "معاينة من يوتيوب";
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9.5f);
        RightToLeft = RightToLeft.Yes;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        KeyPreview = true;
        MinimumSize = new Size(640, 420);
        HandleCreated += (_, _) => NativeMethods.UseDarkTitleBar(this);

        _bar.Height = LogicalToDeviceUnits(86);
        _seek.BackColor = Theme.Panel;
        foreach (var b in new[] { _play, _back, _fwd, _add, _dl, _close }) _bar.Controls.Add(b);
        _bar.Controls.Add(_seek);
        _bar.Controls.Add(_time);
        _bar.Controls.Add(_dest);
        _bar.Resize += (_, _) => LayoutBar();
        Controls.Add(_overlay);
        Controls.Add(_view);
        Controls.Add(_bar);
        _overlay.BringToFront();

        _play.Click += (_, _) => TogglePause();
        _back.Click += (_, _) => SeekBy(-10_000);
        _fwd.Click += (_, _) => SeekBy(10_000);
        _close.Click += (_, _) => Close();
        _add.Click += (_, _) => AddClicked?.Invoke(this);
        _dl.Click += (_, _) => DownloadClicked?.Invoke(this);
        _seek.ValueCommitted += (_, v) => { if (_mp.Length > 0) _mp.Time = (long)(v * _mp.Length); };
        _tick.Tick += (_, _) => UpdateTime();

        _mp.Playing += (_, _) => Ui(() => { _overlay.Visible = false; _play.Text = "⏸"; });
        _mp.Paused += (_, _) => Ui(() => _play.Text = "▶");
        _mp.EndReached += (_, _) => Ui(() => _play.Text = "▶");
        _mp.EncounteredError += (_, _) => Ui(OnVlcError);

        var tip = _tip;
        tip.SetToolTip(_play, "تشغيل / إيقاف مؤقت (مسافة)");
        tip.SetToolTip(_back, "رجوع 10 ثوانٍ (←)");
        tip.SetToolTip(_fwd, "تقديم 10 ثوانٍ (→)");
        tip.SetToolTip(_close, "إغلاق المعاينة (Esc)");
        tip.SetToolTip(_dl, "نزّله على جهازك (تختار الجودة أو MP3)");
        LayoutBar();
    }

    /// <summary>يعرض فيديو (أو فيديو آخر في الشاشة نفسها إن كانت مفتوحة).</summary>
    public void Load(string url, string title)
    {
        Url = url;
        VideoTitle = string.IsNullOrWhiteSpace(title) ? url : title;
        Text = "معاينة من يوتيوب — " + VideoTitle;
        _triedPipe = false;
        _cts.Cancel();
        _cts = new CancellationTokenSource();
        _tick.Stop();
        if (_mp.IsPlaying) _mp.SetPause(true);   // الفيديو السابق يقف حتى يجهز الجديد (Play يستبدله)
        ShowOverlay("جارٍ تجهيز المعاينة…");
        _seek.Value = 0;
        _time.Text = "";
        _ = StartAsync(url, _cts.Token);
    }

    /// <summary>زر الإضافة ومكانها: لم يُضف بعد ← «＋ أضف» و«إلى: X»، وفي المكتبة ← «✓ في مكتبتك» و«في: X».</summary>
    public void SetAdd(bool inLibrary, string where)
    {
        _add.Text = inLibrary ? "✓  في مكتبتك" : "＋  أضف";
        _add.Enabled = !inLibrary;
        _add.Style = inLibrary ? PillStyle.Subtle : PillStyle.Primary;
        _dest.Text = (inLibrary ? "في: " : "إلى: ") + where;
        _tip.SetToolTip(_dest, _dest.Text);
        _tip.SetToolTip(_add, inLibrary ? "موجود في مكتبتك: " + where : "أضفه إلى «" + where + "» (يتغيّر من «إلى» أسفل شاشة البحث)");
        LayoutBar();
    }

    private async Task StartAsync(string url, CancellationToken ct)
    {
        OnlineStream? s;
        try { s = SmokeResolve != null ? await SmokeResolve(url) : await _resolve(url, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (ct.IsCancellationRequested || IsDisposed) return;
            Log.Error("yt preview resolve " + url, ex);
            if (!TryPipe()) ShowOverlay("تعذّرت المعاينة: " + YtDlp.Explain(ex.Message).Message);
            return;
        }
        catch (OperationCanceledException) { return; }
        if (ct.IsCancellationRequested || IsDisposed || _closingNow) return;
        if (s == null) { ShowOverlay("تعذّرت المعاينة."); return; }
        var opts = new List<string> { ":network-caching=2000", ":http-reconnect" };
        if (s.AudioUrl != null) opts.Add(":input-slave=" + s.AudioUrl);
        if (s.UserAgent != null) opts.Add(":http-user-agent=" + s.UserAgent);
        if (s.Referer != null) opts.Add(":http-referrer=" + s.Referer);
        PlayMedia(s.VideoUrl, opts);
    }

    private void PlayMedia(string mrl, List<string> opts)
    {
        _media?.Dispose();
        _media = MediaFiles.IsUrl(mrl) || mrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? new Media(_libVLC, mrl, FromType.FromLocation, opts.ToArray())
            : new Media(_libVLC, mrl, FromType.FromPath, opts.ToArray());
        _mp.Play(_media);
        _tick.Start();
    }

    /// <summary>VLC لم يفتح الرابط: الطريقة المضمونة (أداة يوتيوب تسحب الفيديو والمشغّل يعرضه) مرة واحدة.</summary>
    private void OnVlcError()
    {
        if (_closingNow || IsDisposed) return;
        if (!TryPipe()) ShowOverlay("تعذّر تشغيل المعاينة. جرّب «أضف» ثم شغّله من المكتبة، أو «نزّله».");
    }

    private bool TryPipe()
    {
        if (_triedPipe || SmokeResolve != null) return false;
        _triedPipe = true;
        string? local = _pipe(Url);
        if (local == null) return false;
        Log.Info("yt preview: yt-dlp pipe");
        ShowOverlay("جارٍ تجهيز المعاينة…");
        PlayMedia(local, new List<string> { ":network-caching=2000" });
        return true;
    }

    private void ShowOverlay(string text)
    {
        _overlay.Text = text;
        _overlay.Visible = true;
        _overlay.BringToFront();
    }

    public void PausePreview() { if (_mp.IsPlaying) _mp.SetPause(true); }

    private void TogglePause()
    {
        if (_mp.State == VLCState.Ended && _media != null) { _mp.Stop(); _mp.Play(_media); return; }
        if (_mp.IsPlaying) _mp.SetPause(true); else _mp.SetPause(false);
    }

    private void SeekBy(long ms)
    {
        if (_mp.Length <= 0) return;
        _mp.Time = Math.Clamp(_mp.Time + ms, 0, Math.Max(0, _mp.Length - 500));
        UpdateTime();
    }

    private void UpdateTime()
    {
        long len = _mp.Length, t = Math.Max(0, _mp.Time);
        if (len > 0 && !_seek.IsDragging) _seek.Value = (double)t / len;
        _time.Text = len > 0 ? $"{TimeFormat.Format(t)} / {TimeFormat.Format(len)}" : "";
    }

    private void LayoutBar()
    {
        int pad = LogicalToDeviceUnits(10), gap = LogicalToDeviceUnits(6), h = LogicalToDeviceUnits(32), w = _bar.ClientSize.Width;
        // السطر الأول: شريط التقديم، والوقت في طرفه الأيمن
        int tw = LogicalToDeviceUnits(118);
        _time.SetBounds(w - pad - tw, LogicalToDeviceUnits(6), tw, LogicalToDeviceUnits(24));
        _seek.SetBounds(pad, LogicalToDeviceUnits(6), Math.Max(10, _time.Left - gap - pad), LogicalToDeviceUnits(24));
        // السطر الثاني يمينًا: ⏪ ⏸ ⏩ (بترتيب المشغّل المعتاد) — ويسارًا: إغلاق، نزّله، أضف، ثم «إلى: …»
        int y = LogicalToDeviceUnits(42);
        int x = w - pad;
        foreach (var b in new[] { _fwd, _play, _back })
        {
            b.Height = h;
            x -= b.Width;
            b.Location = new Point(x, y);
            x -= gap;
        }
        int l = pad;
        foreach (var b in new[] { _close, _dl, _add })
        {
            b.Height = h;
            b.Location = new Point(l, y);
            l += b.Width + gap;
        }
        _dest.SetBounds(l + gap, y, Math.Max(0, x - gap - (l + gap)), h);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Escape: Close(); return true;
            case Keys.Space: TogglePause(); return true;
            case Keys.Left: SeekBy(-5_000); return true;
            case Keys.Right: SeekBy(5_000); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (Owner is { } o)
        {
            // 70% من البرنامج وفي وسطه (16:9 تقريبًا)
            int w = Math.Max(MinimumSize.Width, (int)(o.Width * 0.7));
            int hh = Math.Max(MinimumSize.Height, Math.Min((int)(o.Height * 0.8), w * 9 / 16 + _bar.Height + LogicalToDeviceUnits(40)));
            Bounds = new Rectangle(o.Left + (o.Width - w) / 2, o.Top + (o.Height - hh) / 2, w, hh);
        }
    }

    /// <summary>
    /// الإغلاق: يُخفى فورًا، ويُوقف المشغّل في الخلفية (إيقاف VLC على خيط الواجهة قد يعلّق)، ثم يُحرَّر كل شيء.
    /// </summary>
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // البرنامج نفسه يُغلق: بلا تأجيل (التأجيل يلغي إغلاق البرنامج)
        if (e.CloseReason is CloseReason.FormOwnerClosing or CloseReason.ApplicationExitCall or CloseReason.WindowsShutDown or CloseReason.TaskManagerClosing)
            _released = true;
        if (!_released)
        {
            e.Cancel = true;
            if (_closingNow) return;
            _closingNow = true;
            Hide();
            _cts.Cancel();
            _tick.Stop();
            var mp = _mp;
            Task.Run(() => { try { mp.Stop(); } catch { } }).ContinueWith(_ =>
            {
                try { BeginInvoke(() => { _released = true; Close(); }); }
                catch { _released = true; }
            });
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tick.Dispose();
            _tip.Dispose();
            _cts.Cancel();
            _view.MediaPlayer = null;
            _mp.Dispose();
            _media?.Dispose();
            _media = null;
            _view.Dispose();
        }
        base.Dispose(disposing);
    }

    private void Ui(Action a)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(a); } catch (ObjectDisposedException) { } catch (InvalidOperationException) { }
    }
}
