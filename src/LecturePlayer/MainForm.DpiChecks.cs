using System.Drawing.Imaging;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// فحص الواجهة على شاشات التكبير العالي (175% و200%): لوحة داخل أخرى أو فوقها، أو شريط بضعف مقاسه، أو نافذة أكبر من الشاشة.
/// يعمل وحده: LecturePlayer.exe --layout-test (تشغّله tools/dpi/dpi-test.ps1 بعد تغيير تكبير ويندوز)، وداخل فحص الفتح المعتاد.
/// </summary>
internal sealed partial class MainForm
{
    /// <summary>مشاكل الرص في الشاشة الظاهرة الآن (فارغة = سليمة).</summary>
    internal List<string> LayoutProblems()
    {
        var bad = new List<string>();
        double k = DeviceDpi / 96.0;
        int L(int px) => (int)Math.Round(px / k);
        void Near(Control c, string what, int height, int want)
        {
            if (c.Visible && Math.Abs(height - want) > 3) bad.Add($"{what}: {height} بدل {want} (بوحدات 100%)");
        }
        Near(_activityHost, "عرض الشريط الجانبي", L(_activityHost.Width), 84);
        if (_menuHost.Visible && L(_menuHost.Height) > 48) bad.Add($"شريط القوائم ارتفاعه {L(_menuHost.Height)}");
        if (_statusHost.Visible && L(_statusHost.Height) > 44) bad.Add($"شريط الحالة ارتفاعه {L(_statusHost.Height)}");
        if (_activityHost.Visible && _rail.Buttons.Where(b => b.Visible).Select(b => b.Bottom).DefaultIfEmpty(0).Max() > _rail.ClientSize.Height + 2) bad.Add("أزرار من الشريط الجانبي مخفية تحت الإعدادات");
        Near(_controlBar, "ارتفاع شريط التشغيل", L(_controlBar.Height), 86);
        foreach (Control row in _treeCard.Controls)
            if (row.Dock == DockStyle.Top && row.Visible && L(row.Height) > 42) bad.Add($"صف في المكتبة ارتفاعه {L(row.Height)}");

        var wa = Screen.FromControl(this).WorkingArea;
        if (!_fullscreen && (Height > wa.Height + 20 * k || Width > wa.Width + 20 * k)) bad.Add($"النافذة {Size} أكبر من الشاشة {wa.Size}");

        void Siblings(Control parent)
        {
            var kids = parent.Controls.Cast<Control>().Where(c => c.Visible && c.Width > 0 && c.Height > 0).ToList();
            for (int i = 0; i < kids.Count; i++)
            {
                for (int j = i + 1; j < kids.Count; j++)
                {
                    var x = Rectangle.Intersect(kids[i].Bounds, kids[j].Bounds);
                    if (x.Width > 2 && x.Height > 2) bad.Add($"{Name(kids[i])} فوق {Name(kids[j])} بمقدار {L(x.Width)}×{L(x.Height)}");
                }
                if (kids[i].Dock != DockStyle.None && (kids[i].Right > parent.ClientSize.Width + 2 || kids[i].Bottom > parent.ClientSize.Height + 2 || kids[i].Left < -2))
                    bad.Add($"{Name(kids[i])} خارج {Name(parent)}: {kids[i].Bounds} في {parent.ClientSize}");
            }
        }
        static string Name(Control c) => c.GetType().Name + (c.Text is { Length: > 0 and < 30 } t ? "«" + t + "»" : "") + (c.Controls.Count > 0 ? "[" + c.Controls.Count + "]" : "");
        Siblings(this);
        Siblings(_workspace);
        if (_controlCard.Visible) { Siblings(_controlBar); foreach (Control r in _controlBar.Controls) Siblings(r); }
        if (!_split.Panel2Collapsed) { Siblings(_sidePanel); if (_treeCard.Visible) { Siblings(_treeCard); foreach (Control r in _treeCard.Controls) if (r is Panel) Siblings(r); } }
        if (_activityHost.Visible) Siblings(_activity);
        return bad;
    }


    private static IEnumerable<string> LogLinesForLayout()
    {
        var f = new DirectoryInfo(Path.Combine(Storage.AppDataDir, "logs")).GetFiles("*.log").OrderByDescending(x => x.LastWriteTimeUtc).FirstOrDefault();
        if (f == null) return Array.Empty<string>();
        using var s = new StreamReader(new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        return s.ReadToEnd().Split('\n').Where(x => x.Contains("dialog «")).Select(x => "LAYOUT " + x.Trim()).ToList();
    }

    private static void DpiShot(Control c, string name)
    {
        var r = c is Form f ? Rectangle.Intersect(f.Bounds, Screen.FromControl(f).Bounds) : c.RectangleToScreen(c.ClientRectangle);
        using var bmp = new Bitmap(r.Width, r.Height);
        using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(r.Location, Point.Empty, r.Size);
        using var ms = new MemoryStream();
        var jpg = ImageCodecInfo.GetImageEncoders().First(x => x.MimeType == "image/jpeg");
        using var p = new EncoderParameters(1); p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 80L);
        bmp.Save(ms, jpg, p);
        string b = Convert.ToBase64String(ms.ToArray());
        for (int i = 0, n = 0; i < b.Length; i += 3000, n++) Console.WriteLine($"SMOKESHOT {name}.jpg {n} {b.Substring(i, Math.Min(3000, b.Length - i))}");
    }

    /// <summary>يمر على الشاشات الأساسية ويصوّرها ويرجّع كل المشاكل.</summary>
    internal List<string> RunLayoutTour()
    {
        void Pump(int ms) { var u = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < u) { Application.DoEvents(); Thread.Sleep(15); } }
        var all = new List<string>();
        string tag = (int)Math.Round(DeviceDpi / 0.96) + "-" + Screen.FromControl(this).Bounds.Width;
        void Look(string name, bool audit = true)
        {
            Pump(1200);
            var bad = audit ? LayoutProblems() : new List<string>();
            Console.WriteLine($"LAYOUT {tag} {name}: {(bad.Count == 0 ? "OK" : "BROKEN")} window {Size} dpi {DeviceDpi}");
            foreach (var b in bad) Console.WriteLine($"LAYOUT   - {b}");
            all.AddRange(bad.Select(b => name + ": " + b));
            DpiShot(this, $"dpi{tag}-{name}");
        }
        string dir = Path.Combine(Path.GetTempPath(), "masar-layout-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        string tone = Path.Combine(dir, "درس.wav");
        WriteToneWav(tone, 60);
        var lib = new CourseLibrary { Name = "مكتبتي" };
        foreach (string n in new[] { "03 C# Advanced", "قواعد البيانات", "ASP.NET Core Workshops" })
        {
            var c = new Course { Name = n };
            foreach (string w in new[] { "الأسبوع 1", "الأسبوع 2" })
            {
                var g = new LectureGroup { Name = w };
                for (int i = 1; i <= 4; i++) g.Videos.Add(new VideoItem { Path = tone, Title = $"0{i} - Lesson {i}", DurationMs = 60_000 });
                c.Groups.Add(g);
            }
            lib.Courses.Add(c);
        }
        string file = Path.Combine(dir, "مكتبتي" + Storage.LibraryExtension);
        Storage.SaveLibrary(file, lib);
        _settings.Ibada.Place = new IbadaPlace { Name = "الرياض", CountryCode = "SA", Latitude = 24.68773, Longitude = 46.72185, TimeZone = "Asia/Riyadh" };
        LoadLibrary(file);
        if (_split.Panel2Collapsed) ToggleSidePanel();
        WindowState = FormWindowState.Maximized;
        Pump(2500);
        Look("1-home");
        var gr = _library.Courses[0].Groups[0];
        PlayVideo(gr, gr.Videos[0]);
        Look("2-player");
        WindowState = FormWindowState.Normal;
        Look("3-player-window");
        ToggleMiniMode(); Pump(600); ToggleMiniMode();
        Look("4-after-mini");
        WindowState = FormWindowState.Maximized;
        ShowShelf(true);
        Look("5-books");
        ShowShelf(false);
        if (_menu.Items.OfType<ToolStripMenuItem>().FirstOrDefault(i => i.Text == "التشغيل") is { } m) { m.ShowDropDown(); Look("6-menu"); m.HideDropDown(); }
        ShowIbada();
        Look("7-ibada");
        HideIbadaView();
        // النوافذ: كلها داخل الشاشة (كان زر «حفظ» يخرج منها)
        void Dialog(string name, Action open)
        {
            bool shot = false;
            var t = new System.Windows.Forms.Timer { Interval = 1500 };
            t.Tick += (_, _) =>
            {
                t.Stop();
                foreach (var f in Application.OpenForms.Cast<Form>().Where(f => f != this && f.Visible && f.Width > 200).ToList())
                {
                    var wa = Screen.FromControl(this).WorkingArea;
                    bool inside = f.Width <= wa.Width + 8 && f.Height <= wa.Height + 8;
                    Console.WriteLine($"LAYOUT {tag} {name}: {(inside ? "OK" : "BROKEN")} {f.Size} in {wa.Size}");
                    if (!inside) all.Add($"{name}: {f.Size} أكبر من الشاشة {wa.Size}");
                    DpiShot(f, $"dpi{tag}-{name}");
                    shot = true;
                    f.Close();
                }
            };
            t.Start();
            open();
            var until = DateTime.UtcNow.AddSeconds(6);
            while (!shot && DateTime.UtcNow < until) Pump(50);
            t.Dispose();
        }
        Dialog("8-new-board", () => NewBoardDialog());
        SmokeBoardChoice = ("سبورة الفحص", 0, 0, 0);
        try { NewBoardDialog(); } finally { SmokeBoardChoice = null; }
        Pump(4000);
        Look("8-board");
        Dialog("9-settings", SettingsDialog);
        Dialog("10-audio", ShowAudioFx);
        Dialog("11-stats", ShowStats);
        foreach (string line in LogLinesForLayout()) Console.WriteLine(line);
        return all;
    }
}
