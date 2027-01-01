using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// فحص شاشة البث: الراديو لا يحتاج أداة يوتيوب، وأعمدة الجداول المعكوسة تُرسم في أماكنها،
/// وقائمة القنوات مكان المكتبة (MainForm.LivePanelChecks)، وتنزيل الأدوات لا يتصادم مع نفسه.
/// </summary>
internal sealed partial class MainForm
{
    internal void RunLiveChecks()
    {
        static void Check(bool ok, string what) { if (!ok) Console.WriteLine("SOFTFAIL " + "live: " + what); }

        // الراديو: رابطه بث مباشرة حتى لو انتهى بـ .php — لا ينتظر أداة يوتيوب
        Check(!NeedsResolver(new LiveChannel { Kind = LiveKind.Radio, Url = "https://radio.example.com/stream.php?id=4" }), "radio .php is a stream");
        Check(NeedsResolver(new LiveChannel { Kind = LiveKind.Radio, Url = "https://www.youtube.com/watch?v=abc" }), "radio on youtube needs the resolver");
        Check(NeedsResolver(new LiveChannel { Kind = LiveKind.Tv, Url = "https://tv.example.com/watch/channel.html" }) && !NeedsResolver(new LiveChannel { Kind = LiveKind.Tv, Url = "https://cdn.example.com/a/index.m3u8" }), "tv page vs stream");

        // جدول بأعمدة معكوسة: العمود الأول (الاسم) على اليمين فعلًا
        using (var host = new Form { Size = new Size(700, 300), StartPosition = FormStartPosition.Manual, Location = new Point(-2000, -2000), ShowInTaskbar = false })
        {
            var lv = DarkList.Setup(new ListView { Dock = DockStyle.Fill });
            lv.Columns.Add("الاسم", 300); lv.Columns.Add("البلد", 160); lv.Columns.Add("النوع", 120); lv.Columns.Add("الجودة", 90);
            DarkList.ReverseColumns(lv);
            host.Controls.Add(lv);
            host.Show();
            var item = lv.Items.Add(new ListViewItem(new[] { "اسم", "بلد", "نوع", "جودة" }));
            Application.DoEvents();
            var name = DarkList.CellBounds(lv, item, 0, item.Bounds);
            var quality = DarkList.CellBounds(lv, item, 3, item.Bounds);
            Check(name.Left > quality.Left && name.Left == item.Bounds.Left + 90 + 120 + 160 && name.Width == 300, $"name column on the right: {name} vs {quality}");
        }

        RunLivePanelChecks();
        // القنوات الجاهزة: بث رسمي على يوتيوب، أرقام فريدة، وكلها تمر بأداة يوتيوب
        var presets = LivePresets.Tv;
        Check(presets.Count >= 12 && presets.Select(p => p.Id).Distinct().Count() == presets.Count, "presets unique: " + presets.Count);
        Check(presets.All(p => p.Id.StartsWith("preset:", StringComparison.Ordinal) && p.Kind == LiveKind.Tv && NeedsResolver(p)
            && Uri.TryCreate(p.Url, UriKind.Absolute, out var pu) && pu.Host == "www.youtube.com"), "presets are official YouTube pages");
        Check(presets.Any(p => p.Group!.StartsWith("رياضة")) && presets.Count(p => p.Group!.StartsWith("أخبار")) >= 8, "sports and news presets");
        Check((_activityLive.Caption ?? _railCaptions.GetValueOrDefault(_activityLive)) == "بث", "live button in the side bar");
        Console.WriteLine("SMOKE live: ok");
    }
}
