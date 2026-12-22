using System.Drawing.Drawing2D;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// أعلى يسار شريط القوائم: صورة الحساب (وعند الضغط: الحساب والإحصائيات وتسجيل الخروج)،
/// وجرس الإشعارات. كل ما كان يظهر شريطًا فوق الفيديو صار إشعارًا في الجرس، فلا يغطي الشاشة.
/// </summary>
internal sealed partial class MainForm
{
    internal sealed class Note
    {
        public long Id;
        public DateTime At;
        public string Text = "";
        public BannerKind Kind;
        public string? Key;
        public string? ActionText;
        public Action? Action;
        public bool Read;
    }

    private const int MaxNotes = 60;
    private readonly List<Note> _notes = new();
    private long _noteSeq;
    private TopBarItem? _profileItem, _bellItem, _browserItem;
    internal TopBarItem? BrowserItemForTest => _browserItem;
    private Image? _avatar;
    private string _avatarFor = "";
    private Task? _avatarTask;
    private string _topBarSig = "";
    private ToolStripDropDown? _popup;
    private readonly System.Windows.Forms.Timer _bellFlash = new() { Interval = 220 };
    private int _bellFlashLeft;

    internal IReadOnlyList<Note> NotesForTest => _notes;
    internal int UnreadNotes => _notes.Count(n => !n.Read);
    internal TopBarItem? ProfileItemForTest => _profileItem;
    internal TopBarItem? BellItemForTest => _bellItem;
    internal Control? PopupContentForTest => (_popup?.Items.Count > 0 ? _popup.Items[0] as ToolStripControlHost : null)?.Control;

    private void BuildTopBar()
    {
        _profileItem = new TopBarItem { Alignment = ToolStripItemAlignment.Right, Margin = new Padding(2, 0, 6, 0) };
        _profileItem.Click += (_, _) => ShowProfilePopup();
        _bellItem = new TopBarItem { Alignment = ToolStripItemAlignment.Right, Glyph = "", Margin = new Padding(2, 0, 2, 0) };
        _bellItem.Click += (_, _) => ShowNotificationsPopup();
        // في شريط من اليمين لليسار: Alignment=Right يضعها في أقصى اليسار (الصورة أولًا ثم الجرس)
        // «المتصفح»: يفتح آخر تبويب موقع، أو صفحة جديدة إن لم يكن مفتوحًا
        _browserItem = new TopBarItem { Alignment = ToolStripItemAlignment.Right, Glyph = "\uE774", Margin = new Padding(2, 0, 2, 0), ToolTipText = "المتصفح (Ctrl+T صفحة جديدة)" };
        _browserItem.Click += (_, _) => OpenBrowserFromBar();
        _menu.Items.Add(_profileItem);
        _menu.Items.Add(_bellItem);
        _menu.Items.Add(_browserItem);
        BuildWeatherItem();
        _bellFlash.Tick += (_, _) =>
        {
            if (_bellItem == null || --_bellFlashLeft <= 0) { _bellFlash.Stop(); if (_bellItem != null) _bellItem.Highlight = false; _bellItem?.Invalidate(); return; }
            _bellItem.Highlight = !_bellItem.Highlight;
            _bellItem.Invalidate();
        };
        RefreshTopBar(force: true);
    }

    // =====================================================================
    //  الإشعارات
    // =====================================================================

    /// <summary>يضيف إشعارًا (أو يحدّث إشعارًا بالمفتاح نفسه ويجعله الأحدث).</summary>
    private Note PostNote(string text, BannerKind kind, string? actionText, Action? action, string? key)
    {
        var n = key != null ? _notes.FirstOrDefault(x => x.Key == key) : null;
        if (n == null)
        {
            n = new Note { Id = ++_noteSeq };
            _notes.Insert(0, n);
            if (_notes.Count > MaxNotes) _notes.RemoveRange(MaxNotes, _notes.Count - MaxNotes);
        }
        else { _notes.Remove(n); _notes.Insert(0, n); }
        n.At = DateTime.Now; n.Text = text; n.Kind = kind; n.Key = key; n.ActionText = actionText; n.Action = action; n.Read = false;
        UpdateBell(flash: true);
        if (_popup is { Visible: true } && _popup.Tag as string == "notes") RefillNotesPopup();
        return n;
    }

    private void RemoveNotes(string key)
    {
        if (_notes.RemoveAll(n => n.Key == key) > 0) UpdateBell(flash: false);
    }

    private void UpdateNoteText(string key, string text)
    {
        var n = _notes.FirstOrDefault(x => x.Key == key);
        if (n != null) { n.Text = text; if (_popup is { Visible: true } && _popup.Tag as string == "notes") RefillNotesPopup(); }
    }

    private void UpdateBell(bool flash)
    {
        if (_bellItem == null) return;
        int unread = UnreadNotes;
        _bellItem.Badge = unread;
        _bellItem.BadgeColor = _notes.Any(n => !n.Read && n.Kind is BannerKind.Error or BannerKind.Warning) ? Theme.Danger : Theme.Accent;
        _bellItem.ToolTipText = unread > 0 ? $"الإشعارات — {unread} جديد" : "الإشعارات";
        _bellItem.Invalidate();
        if (flash && unread > 0) { _bellFlashLeft = 6; _bellFlash.Start(); }
    }

    private void ShowNotificationsPopup()
    {
        foreach (var n in _notes) n.Read = true;
        UpdateBell(flash: false);
        ShowPopup(BuildNotesPanel(), _bellItem!, "notes");
    }

    private void RefillNotesPopup()
    {
        if (_popup == null || _bellItem == null) return;
        foreach (var n in _notes) n.Read = true;
        UpdateBell(flash: false);
        ShowPopup(BuildNotesPanel(), _bellItem, "notes");
    }

    private Control BuildNotesPanel()
    {
        int W = LogicalToDeviceUnits(400);
        var root = new Panel { Width = W, BackColor = Theme.MenuBack, RightToLeft = RightToLeft.Yes };
        var head = new Panel { Dock = DockStyle.Top, Height = LogicalToDeviceUnits(40), BackColor = Theme.MenuBack, Padding = new Padding(LogicalToDeviceUnits(12), 0, LogicalToDeviceUnits(12), 0) };
        head.Controls.Add(new Label { Text = "الإشعارات", Dock = DockStyle.Fill, ForeColor = Theme.Strong, Font = new Font("Segoe UI", 11f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight });
        if (_notes.Count > 0)
        {
            var clear = new LinkLabel { Text = "مسح الكل", Dock = DockStyle.Left, AutoSize = true, LinkColor = Theme.Muted, ActiveLinkColor = Theme.Text, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(0, LogicalToDeviceUnits(11), 0, 0) };
            clear.LinkClicked += (_, _) => { _notes.Clear(); UpdateBell(false); RefillNotesPopup(); };
            head.Controls.Add(clear);
        }
        var list = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Theme.MenuBack, Dock = DockStyle.Fill, Padding = new Padding(LogicalToDeviceUnits(6)) };
        int rowW = W - LogicalToDeviceUnits(12) - SystemInformation.VerticalScrollBarWidth;
        int total = 0;
        if (_notes.Count == 0)
        {
            var empty = new Label { Text = "لا إشعارات.", ForeColor = Theme.Muted, AutoSize = false, Width = rowW, Height = LogicalToDeviceUnits(60), TextAlign = ContentAlignment.MiddleCenter };
            list.Controls.Add(empty); total = empty.Height;
        }
        foreach (var n in _notes)
        {
            var row = NoteRow(n, rowW);
            list.Controls.Add(row);
            total += row.Height + row.Margin.Vertical;
        }
        root.Height = head.Height + Math.Min(total + LogicalToDeviceUnits(14), LogicalToDeviceUnits(460));
        root.Controls.Add(list);
        root.Controls.Add(head);
        return root;
    }

    private Control NoteRow(Note n, int width)
    {
        Color c = n.Kind switch { BannerKind.Success => Theme.Success, BannerKind.Warning => Theme.Folder, BannerKind.Error => Theme.Danger, _ => Theme.Accent };
        var row = new Panel { Width = width, BackColor = Theme.Panel, Margin = new Padding(0, 0, 0, LogicalToDeviceUnits(6)), Padding = new Padding(LogicalToDeviceUnits(10), LogicalToDeviceUnits(8), LogicalToDeviceUnits(12), LogicalToDeviceUnits(8)) };
        var bar = new Panel { Dock = DockStyle.Right, Width = LogicalToDeviceUnits(3), BackColor = c };
        int textW = width - row.Padding.Horizontal - bar.Width - LogicalToDeviceUnits(6);
        var text = new Label { Text = n.Text, ForeColor = Theme.Text, Font = new Font("Segoe UI", 9.5f), AutoSize = false, Width = textW, TextAlign = ContentAlignment.TopRight };
        text.Height = TextRenderer.MeasureText(n.Text, text.Font, new Size(textW, 0), TextFormatFlags.WordBreak | TextFormatFlags.RightToLeft).Height + LogicalToDeviceUnits(4);
        var time = new Label { Text = NoteAgo(n.At), ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8.5f), AutoSize = false, Width = textW, Height = LogicalToDeviceUnits(18), TextAlign = ContentAlignment.MiddleRight };
        var stack = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, Dock = DockStyle.Fill, BackColor = Theme.Panel, Padding = Padding.Empty, Margin = Padding.Empty };
        stack.Controls.Add(text);
        stack.Controls.Add(time);
        int h = text.Height + time.Height;
        if (n.ActionText != null && n.Action != null)
        {
            var b = new PillButton(n.ActionText, PillStyle.Primary) { Height = LogicalToDeviceUnits(28), Margin = new Padding(0, LogicalToDeviceUnits(4), 0, 0) };
            b.Width = TextRenderer.MeasureText(n.ActionText, b.Font).Width + LogicalToDeviceUnits(28);
            b.Click += (_, _) => RunNoteAction(n);
            stack.Controls.Add(b);
            h += b.Height + b.Margin.Vertical;
        }
        row.Height = h + row.Padding.Vertical;
        row.Controls.Add(stack);
        row.Controls.Add(bar);
        return row;
    }

    internal void RunNoteAction(Note n)
    {
        var act = n.Action;
        _notes.Remove(n);
        if (_bannerKey != null && _bannerKey == n.Key) HideBanner(n.Key);
        _popup?.Close();
        UpdateBell(false);
        try { act?.Invoke(); } catch (Exception ex) { Log.Error("note action", ex); }
    }

    private static string NoteAgo(DateTime at)
    {
        var d = DateTime.Now - at;
        if (d.TotalMinutes < 1) return "الآن";
        if (d.TotalMinutes < 60) return $"قبل {(int)d.TotalMinutes} د";
        if (d.TotalHours < 24) return $"قبل {(int)d.TotalHours} س";
        return at.ToString("d/M HH:mm");
    }

    // =====================================================================
    //  الحساب والإحصائيات
    // =====================================================================

    /// <summary>يحدّث الصورة والاسم في الشريط إن تغيّر الحساب أو حالته.</summary>
    internal void RefreshTopBar(bool force = false)
    {
        if (_profileItem == null) return;
        var a = Account;
        string sig = a == null ? "" : a.Subject + "|" + a.Name + "|" + AccountStatus + "|" + (_avatar != null);
        if (!force && sig == _topBarSig) return;
        _topBarSig = sig;
        if (a == null)
        {
            _avatar?.Dispose(); _avatar = null; _avatarFor = "";
            _profileItem.Avatar = null;
            _profileItem.Initial = "";
            _profileItem.Label = "دخول";
            _profileItem.ToolTipText = "الدخول بحساب Google، والإحصائيات";
        }
        else
        {
            if (_avatarFor != a.Subject) { _avatar?.Dispose(); _avatar = null; _avatarFor = a.Subject; LoadAvatarFromDisk(a); }
            _profileItem.Avatar = _avatar;
            _profileItem.Initial = (a.Name.Trim().Length > 0 ? a.Name.Trim() : a.Email)[..1].ToUpperInvariant();
            _profileItem.Label = FirstName(a.Name.Length > 0 ? a.Name : a.Email);
            _profileItem.ToolTipText = $"{a.Name} — {a.Email}" + (AccountStatus.Length > 0 ? "\n" + AccountStatus : "");
            if (_avatar == null && _avatarTask is not { IsCompleted: false }) _avatarTask = FetchAvatarAsync(a);
        }
        _menu.PerformLayout();
        _profileItem.Invalidate();
    }

    private static string FirstName(string name)
    {
        string s = name.Contains('@') ? name[..name.IndexOf('@')] : name;
        s = s.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? s;
        return s.Length > 14 ? s[..14] + "…" : s;
    }

    internal static string AvatarPath(GoogleAccountInfo a) => Path.Combine(Storage.AppDataDir, "accounts", a.Subject + ".avatar.png");

    private void LoadAvatarFromDisk(GoogleAccountInfo a)
    {
        try
        {
            string p = AvatarPath(a);
            if (!File.Exists(p)) return;
            using var fs = File.OpenRead(p);
            using var img = Image.FromStream(fs);
            _avatar = new Bitmap(img);
        }
        catch (Exception ex) { Log.Info("avatar load: " + ex.Message); }
    }

    /// <summary>للفحص الآلي: بدل Google.</summary>
    internal static Func<GoogleAccountInfo, Task<byte[]?>>? AvatarFetchForTest;

    /// <summary>صورة الحساب من Google (userinfo ← picture)، تُحفظ على الجهاز وتتجدد أسبوعيًا.</summary>
    private async Task FetchAvatarAsync(GoogleAccountInfo a)
    {
        string p = AvatarPath(a);
        try
        {
            if (File.Exists(p) && File.GetLastWriteTimeUtc(p) > DateTime.UtcNow.AddDays(-7)) return;
            byte[]? bytes;
            if (AvatarFetchForTest != null) bytes = await AvatarFetchForTest(a);
            else
            {
                string token = await AccessTokenAsync(false, CancellationToken.None);
                using var req = new HttpRequestMessage(HttpMethod.Get, "https://openidconnect.googleapis.com/v1/userinfo");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var res = await DriveHttp.SendAsync(req);
                if (!res.IsSuccessStatusCode) return;
                string? pic = (string?)(JsonNode.Parse(await res.Content.ReadAsStringAsync()) as JsonObject)?["picture"];
                if (string.IsNullOrEmpty(pic) || !pic.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return;
                int eq = pic.LastIndexOf('=');
                if (eq > pic.LastIndexOf('/')) pic = pic[..eq];
                bytes = await DriveHttp.GetByteArrayAsync(pic + "=s128-c");
            }
            if (bytes == null || bytes.Length == 0 || bytes.Length > 2_000_000) return;
            if (IsDisposed || Account?.Subject != a.Subject) return;   // خرج أثناء التنزيل: لا تُحفظ صورة حساب لم يعد مسجّلًا
            using (var ms = new MemoryStream(bytes))
            using (var img = Image.FromStream(ms))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(p)!);
                img.Save(p, System.Drawing.Imaging.ImageFormat.Png);
            }
            if (IsDisposed || Account?.Subject != a.Subject) return;
            BeginInvoke(() => { _avatar?.Dispose(); _avatar = null; LoadAvatarFromDisk(a); RefreshTopBar(force: true); });
        }
        catch (Exception ex) { Log.Info("avatar: " + ex.Message); }
    }

    /// <summary>عند الخروج: تُحذف صورة الحساب من الجهاز.</summary>
    private void ForgetAvatar(GoogleAccountInfo a)
    {
        try { File.Delete(AvatarPath(a)); } catch { }
        _avatar?.Dispose(); _avatar = null; _avatarFor = "";
        RefreshTopBar(force: true);
    }

    internal sealed record ProfileStats(double TodayMinutes, int GoalMinutes, double WeekMinutes, int Streak, int BestStreak,
        int Watched, int TotalVideos, int CoursesActive, int? PrayersToday, int PrayersDue);

    internal ProfileStats ComputeProfileStats()
    {
        var daily = StudyStats.DailyMinutes(JournalEntries);
        var today = TodayLocal;
        double week = Enumerable.Range(1, 6).Sum(i => StudyStats.MinutesOn(daily, today.AddDays(-i))) + TodayMinutes();
        var streak = StudyStats.Streak(daily, today);
        int watched = 0, total = 0;
        if (HasLibrary) foreach (var v in _library.AllVideos) { total++; if (v.Watched) watched++; }
        int active = HasLibrary ? _library.Courses.Count(c => c.Groups.Any(g => g.Videos.Any(v => v.Watched || v.LastPositionMs > 0)) && c.Groups.Any(g => g.Videos.Any(v => !v.Watched))) : 0;
        int? prayed = null; int due = 0;
        if (IbadaLogNow() is { } log && _settings.Ibada.Place is { } place)
        {
            DateTime nowAt = TimeZoneInfo.ConvertTime(DateTime.Now, place.Zone());
            var d = DateOnly.FromDateTime(nowAt);
            var times = _settings.Ibada.For(d);
            prayed = 0;
            foreach (var p in new[] { Prayer.Fajr, Prayer.Dhuhr, Prayer.Asr, Prayer.Maghrib, Prayer.Isha })
            {
                if (times != null && times[p] > nowAt) continue;
                due++;
                if (log.Status(d, p) is PrayerStatus.OnTime or PrayerStatus.Jamaah or PrayerStatus.Late) prayed++;
            }
        }
        return new ProfileStats(TodayMinutes(), _settings.DailyGoalMinutes, week, streak.Current, streak.Best, watched, total, active, prayed, due);
    }

    private void ShowProfilePopup() => ShowPopup(BuildProfilePanel(), _profileItem!, "profile");

    private Control BuildProfilePanel()
    {
        int W = LogicalToDeviceUnits(340), pad = LogicalToDeviceUnits(14);
        var root = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, Width = W, BackColor = Theme.MenuBack, Padding = new Padding(pad), RightToLeft = RightToLeft.Yes };
        int inner = W - pad * 2;
        var a = Account;

        // الرأس: الصورة والاسم والبريد
        var head = new Panel { Width = inner, Height = LogicalToDeviceUnits(68), BackColor = Theme.MenuBack, Margin = Padding.Empty };
        var pic = new AvatarBox { Image = _avatar, Initial = a == null ? "" : _profileItem?.Initial ?? "", Size = new Size(LogicalToDeviceUnits(56), LogicalToDeviceUnits(56)), Dock = DockStyle.Right };
        var names = new Panel { Dock = DockStyle.Fill, BackColor = Theme.MenuBack, Padding = new Padding(0, LogicalToDeviceUnits(6), LogicalToDeviceUnits(10), 0) };
        names.Controls.Add(new Label { Text = a == null ? "غير مسجَّل" : (a.SharedDevice ? "جهاز مشترك · " : "جهازي الشخصي · ") + (AccountStatus.Length > 0 ? AccountStatus : "—"), Dock = DockStyle.Top, Height = LogicalToDeviceUnits(18), ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8.5f), TextAlign = ContentAlignment.MiddleRight, AutoEllipsis = true });
        names.Controls.Add(new Label { Text = a?.Email ?? "سجّل الدخول لتتزامن مكتباتك وعبادتي بين أجهزتك", Dock = DockStyle.Top, Height = LogicalToDeviceUnits(20), ForeColor = Theme.Muted, Font = new Font("Segoe UI", 9f), TextAlign = ContentAlignment.MiddleRight, AutoEllipsis = true });
        names.Controls.Add(new Label { Text = a?.Name ?? "حسابك", Dock = DockStyle.Top, Height = LogicalToDeviceUnits(24), ForeColor = Theme.Strong, Font = new Font("Segoe UI", 12f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight, AutoEllipsis = true });
        head.Controls.Add(names);
        head.Controls.Add(pic);
        root.Controls.Add(head);
        root.Controls.Add(Divider(inner));

        // الإحصائيات
        var s = ComputeProfileStats();
        root.Controls.Add(new Label { Text = "إحصائياتك", Width = inner, Height = LogicalToDeviceUnits(24), ForeColor = Theme.Strong, Font = new Font("Segoe UI", 10f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight, Margin = new Padding(0, LogicalToDeviceUnits(4), 0, 0) });
        var grid = new TableLayoutPanel { ColumnCount = 2, Width = inner, AutoSize = true, BackColor = Theme.MenuBack, Margin = Padding.Empty };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        void Stat(string value, string caption, Color? color = null)
        {
            var cell = new Panel { Width = inner / 2 - LogicalToDeviceUnits(6), Height = LogicalToDeviceUnits(52), BackColor = Theme.Panel, Margin = new Padding(LogicalToDeviceUnits(3)) };
            cell.Controls.Add(new Label { Text = caption, Dock = DockStyle.Bottom, Height = LogicalToDeviceUnits(18), ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8.5f), TextAlign = ContentAlignment.MiddleCenter });
            cell.Controls.Add(new Label { Text = value, Dock = DockStyle.Fill, ForeColor = color ?? Theme.Strong, Font = new Font("Segoe UI", 13f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleCenter });
            grid.Controls.Add(cell);
        }
        Stat($"{s.TodayMinutes:0} / {s.GoalMinutes} د", "مذاكرة اليوم", s.TodayMinutes >= s.GoalMinutes ? Theme.Success : null);
        Stat(s.WeekMinutes >= 60 ? $"{s.WeekMinutes / 60:0.#} س" : $"{s.WeekMinutes:0} د", "آخر 7 أيام");
        Stat(s.Streak > 0 ? $"🔥 {s.Streak}" : "0", $"أيام متتالية (الأفضل {s.BestStreak})", s.Streak > 0 ? Theme.Folder : null);
        Stat(s.TotalVideos > 0 ? $"{s.Watched} / {s.TotalVideos}" : "—", "فيديوهات اكتملت");
        Stat(s.CoursesActive.ToString(), "دورات جارية");
        Stat(s.PrayersToday is { } pr ? $"{pr} / {s.PrayersDue}" : "—", "صلوات اليوم", s.PrayersToday is { } p2 && p2 == s.PrayersDue && s.PrayersDue > 0 ? Theme.Success : null);
        root.Controls.Add(grid);

        // الأوامر
        root.Controls.Add(Divider(inner));
        void Cmd(string text, Action act, Color? color = null)
        {
            var b = new PillButton(text, PillStyle.Ghost) { Width = inner, Height = LogicalToDeviceUnits(32), Margin = new Padding(0, LogicalToDeviceUnits(2), 0, 0) };
            if (color is { } c) b.ForeColor = c;
            b.Click += (_, _) => { _popup?.Close(); act(); };
            root.Controls.Add(b);
        }
        Cmd("كل الإحصائيات…", ShowStats);
        if (a == null) Cmd("الدخول بحساب Google…", () => _ = SignInChooserAsync());
        else
        {
            Cmd("حدّث الآن", () => _ = SyncNowAsync(user: true));
            Cmd("افتح مكتبتي من حسابي…", OpenAccountLibraryNow);
            Cmd("فتح مجلد الحساب", () => { if (AccountRoot is { } r) { Directory.CreateDirectory(r); OpenFolder(r); } });
            if (a.SharedDevice) Cmd("اقفل الآن (بالرقم السري)", LockNow);
            Cmd(a.SharedDevice ? "إنهاء وتسجيل الخروج" : "تسجيل الخروج", () => _ = SignOutAsync(), Theme.Danger);
        }
        int h = root.Padding.Vertical;
        root.PerformLayout();
        foreach (Control c in root.Controls) h += c.Height + c.Margin.Vertical;
        root.Height = h;
        return root;
    }

    private Control Divider(int width) => new Panel { Width = width, Height = 1, BackColor = Theme.Border, Margin = new Padding(0, LogicalToDeviceUnits(8), 0, LogicalToDeviceUnits(8)) };

    private void ShowPopup(Control content, ToolStripItem anchor, string tag)
    {
        _popup?.Close();
        _popup?.Dispose();
        var dd = new ToolStripDropDown { AutoClose = true, Padding = Padding.Empty, Margin = Padding.Empty, Renderer = new DarkRenderer(), BackColor = Theme.MenuBack, Tag = tag, DropShadowEnabled = true };
        var host = new ToolStripControlHost(content) { AutoSize = false, Size = content.Size, Margin = Padding.Empty, Padding = Padding.Empty };
        dd.Items.Add(host);
        _popup = dd;
        var b = anchor.Bounds;
        var screen = Screen.FromControl(this).WorkingArea;
        var p = _menu.PointToScreen(new Point(b.Left, b.Bottom + LogicalToDeviceUnits(4)));
        if (p.X + content.Width > screen.Right) p.X = screen.Right - content.Width - 4;
        if (p.X < screen.Left) p.X = screen.Left + 4;
        dd.Show(p);
    }
}

/// <summary>عنصر في شريط القوائم يُرسم بنفسه: صورة دائرية واسم، أو أيقونة وعليها عدد.</summary>
internal sealed class TopBarItem : ToolStripItem
{
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] public Image? Avatar { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] public string Initial { get; set; } = "";
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] public string Label { get; set; } = "";
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] public string? Glyph { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] public int Badge { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] public Color BadgeColor { get; set; } = Theme.Accent;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] public bool Highlight { get; set; }

    /// <summary>نافذة أضيق من الشريط: الصورة وحدها، والاسم في التلميح (يتسع زر المتصفح بجانب الجرس).</summary>
    internal bool Compact;

    public override Size GetPreferredSize(Size constrainingSize)
    {
        int h = Owner?.Height ?? 28;
        int dot = Math.Max(20, h - 8);
        if (Glyph != null) return new Size(dot + 14, h - 4);
        int tw = Label.Length > 0 && !Compact ? TextRenderer.MeasureText(Label, Font).Width + 6 : 0;
        return new Size(dot + tw + 12, h - 4);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new Rectangle(Point.Empty, Size);
        if (Selected || Pressed || Highlight)
            using (var bg = new SolidBrush(Highlight ? Theme.AccentDark : Theme.PanelLight)) g.FillRectangle(bg, r);
        int dot = Math.Max(18, r.Height - 6);
        if (Glyph != null)
        {
            var gr = new Rectangle((r.Width - dot) / 2, (r.Height - dot) / 2, dot, dot);
            using var f = Glyphs.Font(11.5f);
            TextRenderer.DrawText(g, Glyph, f, gr, Badge > 0 ? Theme.Strong : Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (Badge > 0)
            {
                string t = Badge > 9 ? "9+" : Badge.ToString();
                using var bf = new Font("Segoe UI", 7f, FontStyle.Bold);
                int bw = Math.Max(14, TextRenderer.MeasureText(t, bf).Width + 2);
                var br = new Rectangle(gr.Right - bw + 3, gr.Top - 1, bw, 14);
                using var bb = new SolidBrush(BadgeColor);
                g.FillEllipse(bb, br);
                TextRenderer.DrawText(g, t, bf, br, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            return;
        }
        // الصورة على اليسار، والاسم بعدها
        var ar = new Rectangle(4, (r.Height - dot) / 2, dot, dot);
        AvatarBox.Draw(g, ar, Avatar, Initial);
        if (Label.Length > 0 && !Compact)
            TextRenderer.DrawText(g, Label, Font, new Rectangle(ar.Right + 4, 0, r.Width - ar.Right - 6, r.Height), Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}

/// <summary>صورة الحساب دائرية (أو الحرف الأول على لون، أو أيقونة شخص بلا حساب).</summary>
internal sealed class AvatarBox : Control
{
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] public Image? Image { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] public string Initial { get; set; } = "";
    public AvatarBox() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true); BackColor = Color.Transparent; }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Draw(e.Graphics, new Rectangle(0, 0, Width - 1, Height - 1), Image, Initial);
    }

    public static void Draw(Graphics g, Rectangle r, Image? img, string initial)
    {
        using var path = new GraphicsPath();
        path.AddEllipse(r);
        if (img != null)
        {
            var clip = g.Clip;
            g.SetClip(path);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(img, r);
            g.Clip = clip;
            using var pen = new Pen(Theme.Border);
            g.DrawEllipse(pen, r);
            return;
        }
        using var bg = new SolidBrush(initial.Length > 0 ? Theme.Accent : Theme.PanelLight);
        g.FillPath(bg, path);
        if (initial.Length > 0)
        {
            using var f = new Font("Segoe UI", Math.Max(7f, r.Height * 0.42f), FontStyle.Bold, GraphicsUnit.Pixel);
            TextRenderer.DrawText(g, initial, f, r, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        else
        {
            using var f = Glyphs.Font(Math.Max(7f, r.Height * 0.32f));
            TextRenderer.DrawText(g, "", f, r, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }
}
