using LecturePlayer.Data;

namespace LecturePlayer;

/// <summary>
/// «⏺ سجّل» أثناء الراديو: يحفظ البث نفسه كما يصل (بلا إعادة ترميز، فلا يثقل الجهاز) في ملف صوتي داخل «تسجيلاتي»،
/// ويُضاف إلى المكتبة في «تسجيلاتي › 📻 تسجيلات الراديو» عند الإيقاف أو تغيير القناة أو إيقاف البث.
/// محطات HLS (روابط m3u8) والتلفزيون لا تُسجَّل.
/// </summary>
internal sealed partial class MainForm
{
    private sealed class LiveRecordJob
    {
        public required LiveChannel Channel;
        public required string Path;
        public required CancellationTokenSource Cts;
        public DateTime StartUtc = DateTime.UtcNow;
        public long Bytes;
        public Task? Task;
    }

    private LiveRecordJob? _liveRec;
    private static readonly HttpClient RecordHttp = new() { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly TimeSpan MaxLiveRecording = TimeSpan.FromHours(6);

    internal bool LiveRecording => _liveRec != null;

    /// <summary>مدة التسجيل الجاري (02:13 أو 1:02:13) للقائمة.</summary>
    private string LiveRecordingText()
    {
        if (_liveRec == null) return "";
        var d = DateTime.UtcNow - _liveRec.StartUtc;
        return d.TotalHours >= 1 ? d.ToString(@"h\:mm\:ss") : d.ToString(@"mm\:ss");
    }

    private static bool CanRecordLive(LiveChannel ch) =>
        ch.Kind == LiveKind.Radio && !NeedsResolver(ch) && !ch.Url.Contains(".m3u8", StringComparison.OrdinalIgnoreCase);

    /// <summary>⏺ يبدأ التسجيل، ومرة ثانية يوقفه ويحفظه.</summary>
    internal void ToggleLiveRecording()
    {
        if (_liveRec != null) { StopLiveRecording(); return; }
        var ch = _currentLive;
        if (ch == null) { ShowStatus("شغّل محطة راديو أولًا", 4); return; }
        if (!CanRecordLive(ch)) { ShowBanner("هذه القناة لا يمكن تسجيلها: التسجيل لمحطات الراديو التي تبث ملفًا صوتيًا مباشرًا.", BannerKind.Info, seconds: 8, key: "liverec"); return; }
        string dir = System.IO.Path.Combine(RecordingsDir, "الراديو");
        Directory.CreateDirectory(dir);
        string name = NotesExporter.SafeFileName($"{ch.Name} {DateTime.Now:yyyy-MM-dd HH-mm}", "راديو", 100);
        var rec = new LiveRecordJob { Channel = ch, Path = System.IO.Path.Combine(dir, name + ".part"), Cts = new CancellationTokenSource() };
        _liveRec = rec;
        rec.Task = Task.Run(() => RecordLiveAsync(rec));
        ShowStatus("⏺ بدأ التسجيل", 3);
        RefreshLivePanel();
    }

    private async Task RecordLiveAsync(LiveRecordJob rec)
    {
        string? ext = null;
        try
        {
            var ct = rec.Cts.Token;
            Stream src;
            HttpResponseMessage? resp = null;
            var uri = new Uri(rec.Channel.Url);
            if (uri.IsFile && M3u.SmokeLocalFile == rec.Channel.Url)   // للفحص: ملف محلي بدل البث
            {
                src = File.OpenRead(uri.LocalPath);
                ext = System.IO.Path.GetExtension(uri.LocalPath);
            }
            else
            {
                var req = new HttpRequestMessage(HttpMethod.Get, uri);
                req.Headers.TryAddWithoutValidation("Icy-MetaData", "0");
                IptvOrg.AddHeaders(req, rec.Channel);   // الصوت وحده بلا أسماء المقاطع داخله
                resp = await RecordHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                resp.EnsureSuccessStatusCode();
                string type = resp.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? "";
                if (type.Contains("mpegurl") || type.Contains("text/html")) throw new InvalidOperationException("هذه المحطة لا تبث ملفًا صوتيًا مباشرًا");
                ext = type switch
                {
                    "audio/aac" or "audio/aacp" or "audio/x-aac" => ".aac",
                    "audio/ogg" or "application/ogg" => ".ogg",
                    "audio/flac" => ".flac",
                    _ => ".mp3"
                };
                src = await resp.Content.ReadAsStreamAsync(ct);
            }
            using (resp)
            await using (src)
            await using (var dst = new FileStream(rec.Path, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16, useAsync: true))
            {
                var buf = new byte[1 << 16];
                int n;
                while ((n = await src.ReadAsync(buf, ct)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), ct);
                    rec.Bytes += n;
                    if (DateTime.UtcNow - rec.StartUtc > MaxLiveRecording) break;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log.Info("live record: " + ex.Message);
            Ui(() =>
            {
                if (_liveRec != rec) return;
                ShowBanner("⚠ توقف التسجيل: " + ex.Message, BannerKind.Warning, seconds: 10, key: "liverec");
                StopLiveRecording();
            });
        }
        rec.Path = FinishFile(rec.Path, ext ?? ".mp3");
    }

    private static string FinishFile(string part, string ext)
    {
        try
        {
            if (!File.Exists(part)) return part;
            string final = System.IO.Path.ChangeExtension(part, ext);
            for (int i = 2; File.Exists(final); i++) final = System.IO.Path.ChangeExtension(part, null) + $" ({i}){ext}";
            File.Move(part, final);
            return final;
        }
        catch { return part; }
    }

    /// <summary>يوقف التسجيل ويضيفه إلى المكتبة (تسجيل أقصر من ثانيتين أو بلا بيانات يُحذف).</summary>
    private void StopLiveRecording()
    {
        var rec = _liveRec;
        if (rec == null) return;
        _liveRec = null;
        rec.Cts.Cancel();
        RefreshLivePanel();
        _ = Task.Run(async () =>
        {
            try { if (rec.Task != null) await rec.Task; } catch { }
            Ui(() => SaveLiveRecording(rec));
        });
    }

    private void SaveLiveRecording(LiveRecordJob rec)
    {
        if (rec.Bytes < 16_000 || !File.Exists(rec.Path))
        {
            try { File.Delete(rec.Path); } catch { }
            ShowStatus("لم يُحفظ التسجيل: لم يصل صوت بعد", 5);
            return;
        }
        Checkpoint("تسجيل الراديو");
        var course = _library.Courses.FirstOrDefault(c => c.Name == "تسجيلاتي");
        if (course == null) { course = new Course { Name = "تسجيلاتي" }; _library.Courses.Add(course); }
        const string groupName = "📻 تسجيلات الراديو";
        var g = course.Groups.FirstOrDefault(x => x.Name == groupName);
        if (g == null) { g = new LectureGroup { Name = groupName }; course.Groups.Add(g); }
        var v = VideoItem.FromFile(rec.Path);
        v.Title = $"{rec.Channel.Name} — {rec.StartUtc.ToLocalTime():yyyy-MM-dd HH:mm}";
        g.Videos.Add(v);
        MarkDirty();
        SaveLibrary();
        RebuildTree();
        QueueProbe(new[] { v });
        LastLiveRecording = v;
        var gg = g;
        ShowBanner($"⏺ حُفظ تسجيل «{rec.Channel.Name}» في «تسجيلاتي»", BannerKind.Success, "شغّله", () => PlayVideo(gg, v), seconds: 15, key: "liverec");
    }

    internal VideoItem? LastLiveRecording;

    /// <summary>إغلاق البرنامج أثناء تسجيل الراديو: يُحفظ ما سُجّل (ثانيتان على الأكثر).</summary>
    private async Task FinishLiveRecordingForCloseAsync()
    {
        var rec = _liveRec;
        if (rec == null) return;
        _liveRec = null;
        rec.Cts.Cancel();
        if (rec.Task != null) await Task.WhenAny(rec.Task, Task.Delay(2000));
        SaveLiveRecording(rec);
    }
}
