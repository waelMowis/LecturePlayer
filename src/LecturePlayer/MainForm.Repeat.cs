using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// تكرار بعد ما الفيديو يخلص: من غير ← الفيديو ده (🔂) ← المحاضرة كلها (🔁).
/// مفيد للحفظ (قرآن، تمارين نطق) ولما تحب تعيد درس كذا مرة.
/// </summary>
internal sealed partial class MainForm
{
    private readonly GlyphButton _btnRepeat = MakeButton(Glyphs.RepeatAll);
    private ToolStripMenuItem _repeatOffItem = null!, _repeatOneItem = null!, _repeatAllItem = null!;

    private int RepeatMode => Math.Clamp(_settings.RepeatMode, 0, 2);

    private void InitRepeat()
    {
        _btnRepeat.Click += (_, _) => SetRepeatMode((RepeatMode + 1) % 3, announce: true);
        UpdateRepeatUi();
    }

    private ToolStripMenuItem[] BuildRepeatMenuItems()
    {
        _repeatOffItem = Item("بلا تكرار", () => SetRepeatMode(0, announce: true));
        _repeatOneItem = Item("🔂  كرّر هذا الفيديو", () => SetRepeatMode(1, announce: true), display: "L");
        _repeatAllItem = Item("🔁  كرّر المحاضرة كلها", () => SetRepeatMode(2, announce: true));
        return new[] { _repeatOffItem, _repeatOneItem, _repeatAllItem };
    }

    private void SetRepeatMode(int mode, bool announce)
    {
        _settings.RepeatMode = Math.Clamp(mode, 0, 2);
        SaveSettings();
        UpdateRepeatUi();
        if (announce)
            ShowStatus(RepeatMode switch
            {
                1 => "🔂 سيُعاد هذا الفيديو عند انتهائه",
                2 => "🔁 ستُعاد المحاضرة كلها من أولها عند انتهائها",
                _ => "أُوقف التكرار"
            }, 3);
    }

    private void UpdateRepeatUi()
    {
        _btnRepeat.Text = RepeatMode == 1 ? Glyphs.RepeatOne : Glyphs.RepeatAll;
        _btnRepeat.Active = RepeatMode != 0;
        _toolTip.SetToolTip(_btnRepeat, RepeatMode switch
        {
            1 => "يكرّر هذا الفيديو — اضغط لتكرار المحاضرة كلها (L)",
            2 => "يكرّر المحاضرة كلها — اضغط لإيقاف التكرار (L)",
            _ => "التكرار: متوقف — اضغط لتكرار هذا الفيديو عند انتهائه (L)"
        });
        if (_repeatOffItem != null)
        {
            _repeatOffItem.Checked = RepeatMode == 0;
            _repeatOneItem.Checked = RepeatMode == 1;
            _repeatAllItem.Checked = RepeatMode == 2;
        }
    }

    /// <summary>بيتنده لما الفيديو يخلص. true = اتعاد (فمنكمّلش للي بعده).</summary>
    private bool TryRepeatAfterEnd(VideoItem v)
    {
        if (_currentGroup is not { } g) return false;
        switch (RepeatMode)
        {
            case 1:
                Log.Info("repeat video: " + v.Title);
                BeginInvoke(() => { if (!SleptJustNow) PlayVideo(g, v, 0); });
                return true;
            case 2:
                // آخر فيديو في المحاضرة ← نرجع لأولها؛ غير كده بنكمّل للي بعده حتى لو «التالي تلقائيًا» مقفول
                // مثل «التالي»: ما لا يُشغَّل هنا (ملف غير موجود، نشاط يُفتح في المتصفح) يُتخطّى — لا نوافذ أثناء تكرار بلا مستخدم
                var next = NextInRepeat(g, v);
                if (next == null) return false;
                Log.Info("repeat lecture: " + next.Title);
                BeginInvoke(() => { if (!SleptJustNow) PlayVideo(g, next, 0); });
                return true;
        }
        return false;
    }
    /// <summary>التالي في «كرّر المحاضرة»: أول ما يُشغَّل بعد الحالي، وإلا أول ما يُشغَّل في المحاضرة؛ غير المتاح ونشاط المتصفح يُتخطّيان.</summary>
    internal VideoItem? NextInRepeat(LectureGroup g, VideoItem v)
    {
        bool Playable(VideoItem x) => IsAvailable(x) && !x.IsBrowserPage;
        int i = g.Videos.IndexOf(v);
        return (i >= 0 ? g.Videos.Skip(i + 1).FirstOrDefault(Playable) : null) ?? g.Videos.FirstOrDefault(Playable);
    }
}
