using LecturePlayer.Data;
using LecturePlayer.UI;
using LibVLCSharp.Shared;

namespace LecturePlayer;

/// <summary>«عبادتي» — المصحف: صفحة القارئ، والورد يُحسب من الصفحات المقروءة، ومكانك يُحفظ في سجل المتابعة (فيتزامن).</summary>
internal sealed partial class MainForm
{
    private QuranPage? _quranPage;
    internal QuranPage? QuranPageForTest => _quranPage;

    /// <summary>للفحص: بدل تشغيل الصوت فعلًا يُسجَّل الملف ويُستدعى الانتهاء يدويًا.</summary>
    internal static IQuranAudio? QuranAudioForTest;

    partial void AddIbadaQuranPage(IbadaView f)
    {
        var page = new QuranPage(new QuranPage.Host(
            () => Quran.Current, IbadaLogNow, SaveIbadaLog, Storage.DeviceName, IbadaToday,
            () => Math.Clamp(_settings.ReadSeconds, 2, 120), () => _settings.Ibada, SaveSettings,
            new QuranAudio(this)));
        _quranPage = page;
        f.AddPage("quran", "📖", "المصحف", page, page.OnShown);
    }

    /// <summary>
    /// صوت «المصحف المعلم»: مشغّل VLC خاص به (لا يمس مشغّل المحاضرات ولا تنبيهات العبادة)، بمستوى قناة «العبادة» في الميكسر.
    /// يوقف المحاضرة الجارية عند البدء، ونهاية الآية تصل على خيط الواجهة.
    /// </summary>
    private sealed class QuranAudio : IQuranAudio
    {
        private readonly MainForm _f;
        private MediaPlayer? _mp;
        private int _token;

        public QuranAudio(MainForm f) => _f = f;

        public void Play(string file, double rate, Action<bool> ended)
        {
            if (QuranAudioForTest != null) { QuranAudioForTest.Play(file, rate, ended); return; }
            Stop();
            if (_f.PlayingNow) _f.PausePlayback();
            int token = ++_token;
            var mp = new MediaPlayer(_f._libVLC) { Volume = Math.Max(0, _f.IbadaVolume()) };
            void Done(bool ok)
            {
                try
                {
                    _f.BeginInvoke(() => { if (token == _token) { _token++; ended(ok); } });
                }
                catch { }
            }
            mp.EndReached += (_, _) => Done(true);
            mp.EncounteredError += (_, _) => Done(false);
            _mp = mp;
            using var media = new Media(_f._libVLC, file, FromType.FromPath);
            if (!mp.Play(media)) { Done(false); return; }
            if (Math.Abs(rate - 1) > 0.01) mp.SetRate((float)rate);
        }

        public void Stop()
        {
            if (QuranAudioForTest != null) { QuranAudioForTest.Stop(); return; }
            _token++;
            var mp = _mp;
            _mp = null;
            if (mp == null) return;
            // الإيقاف من خيط VLC نفسه قد يعلّق: يُترك لخيط جانبي
            Task.Run(() => { try { mp.Stop(); mp.Dispose(); } catch { } });
        }
    }

    /// <summary>عند الأذان أو إخفاء «عبادتي»: تتوقف تلاوة المصحف المعلم.</summary>
    private void StopQuranAudio()
    {
        try { _quranPage?.StopMuallim(); } catch (Exception ex) { Log.Error("muallim stop", ex); }
    }
}
