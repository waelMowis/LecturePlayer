using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// تكبير ويندوز (125% حتى 300%). الواجهة الأساسية تُبنى بوحدات 100% ثم يكبّرها WinForms كلها مرة واحدة في آخر BuildUi؛
/// فأي مقاس يُحوَّل إلى مقاس الشاشة أثناء البناء كان يُكبَّر مرتين (4 أضعاف عند 200%) فتدخل اللوحات والقوائم في بعضها.
/// </summary>
internal sealed partial class MainForm
{
    /// <summary>أثناء BuildUi: الأدوات ما زالت بوحدات 100% وWinForms سيكبّرها في آخره.</summary>
    private bool _buildingUi;

    /// <summary>وحدات 100% ← مقاس الشاشة. أثناء البناء ترجع كما هي (التكبير قادم)، وبعده تُحوَّل.</summary>
    private new int LogicalToDeviceUnits(int value) => _buildingUi ? value : base.LogicalToDeviceUnits(value);

    /// <summary>لما لا يكبّره WinForms وحده حتى أثناء البناء: ارتفاع صفوف الأشجار والقوائم، والمسافة البادئة، ومقاس الأيقونات.</summary>
    private int DeviceUnits(int value) => base.LogicalToDeviceUnits(value);

    /// <summary>أصغر مقاس للنافذة، ولا يزيد أبدًا على الشاشة (شاشة 1920×1080 على 200% ارتفاعها 540 فقط).</summary>
    private Size NormalMinimumSize(Rectangle near) =>
        DpiFit.Min(new Size(LogicalToDeviceUnits(900), LogicalToDeviceUnits(560)), Screen.FromRectangle(near).WorkingArea.Size);

    /// <summary>الحد الأدنى والمقاس على قدر الشاشة (وقت الفتح، وعند الانتقال إلى شاشة بتكبير آخر).</summary>
    private void FitWindowToScreen()
    {
        if (_miniMode || _fullscreen) return;
        MinimumSize = NormalMinimumSize(Bounds);
        if (WindowState != FormWindowState.Normal) return;
        var fit = DpiFit.Min(Size, Screen.FromRectangle(Bounds).WorkingArea.Size);
        if (fit != Size) Size = fit;
    }

    private Panel? _barRow;
    private FlowLayoutPanel? _barLeft, _barRight;
    private bool _fittingBar;
    /// <summary>لا مكان لزر «علامة هنا» (يبقى اختصاره B وأمره في القائمة).</summary>
    private bool _noRoomForBookmark;

    /// <summary>
    /// شريط التشغيل أضيق من أزراره (شاشة مكبَّرة والمكتبة ظاهرة): الأقل أهمية يختفي بالترتيب بدل أن يركب على غيره.
    /// كل ما يختفي له اختصار أو مكان آخر (القوائم، وF6، ومفاتيح الصوت).
    /// </summary>
    private void FitControlBar()
    {
        if (_fittingBar || _miniMode || _barRow is not { Visible: true } || _barLeft == null || _barRight == null) return;
        _fittingBar = true;
        try
        {
            var optional = new Control[] { _speedLabel, _btnStop, _btnPlaylist, _volumeBar, _btnRepeat, _btnFx, _speedCombo, _btnBookmark, _btnMini };
            static int W(Control c) => c.Width + c.Margin.Horizontal;
            bool bookmark = _currentLive == null;
            int need = _barLeft.Controls.Cast<Control>().Concat(_barRight.Controls.Cast<Control>()).Where(c => c == _btnBookmark ? bookmark : c.Visible || optional.Contains(c)).Sum(W);
            foreach (var c in optional)
            {
                if (c == _btnBookmark && !bookmark) continue;
                bool show = need <= _barRow.ClientSize.Width;
                if (!show) need -= W(c);
                if (c == _btnBookmark) _noRoomForBookmark = !show;
                if (c.Visible != show) c.Visible = show;
            }
        }
        finally { _fittingBar = false; }
    }
}
