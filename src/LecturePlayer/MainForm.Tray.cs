using LecturePlayer.Data;

namespace LecturePlayer;

/// <summary>
/// «مسار» بجوار الساعة: زر × (أو Alt+F4 أو «إغلاق النافذة» من شريط المهام) يُخفي النافذة ويُبقي البرنامج يعمل،
/// فالأذان ونافذته والتذكير بالصلاة والأذكار والمذاكرة تعمل والنافذة مغلقة. أيقونة «مسار» بجوار الساعة تفتحه،
/// و«خروج» منها يغلقه فعلًا. الإغلاق من داخل البرنامج (التحديث، إطفاء ويندوز، الفحوص) يبقى إغلاقًا حقيقيًا:
/// لا يُخفى إلا ما جاء من أمر الإغلاق في النافذة نفسها (WM_SYSCOMMAND/SC_CLOSE).
/// </summary>
internal sealed partial class MainForm
{
    private bool _sysClose;
    /// <summary>النافذة مخفية والبرنامج يعمل بجوار الساعة.</summary>
    internal bool HiddenInTray { get; private set; }
    internal int TrayHidesForTest { get; private set; }

    protected override void WndProc(ref Message m)
    {
        const int WM_SYSCOMMAND = 0x0112, SC_CLOSE = 0xF060;
        if (m.Msg == WM_SYSCOMMAND && ((long)m.WParam & 0xFFF0) == SC_CLOSE) _sysClose = true;
        base.WndProc(ref m);
    }

    /// <summary>من OnFormClosing: إغلاق النافذة بـ× يصير إخفاءً بجوار الساعة (إن كان مفعّلًا). true = أُخفيت ولا إغلاق.</summary>
    private bool CloseToTrayInstead(FormClosingEventArgs e)
    {
        bool fromWindow = _sysClose;
        _sysClose = false;
        if (!fromWindow || _closing || _shutdownDone || e.CloseReason != CloseReason.UserClosing) return false;
        if (!_settings.CloseToTray || _tray == null || _settings.Account is { SharedDevice: true }) return false;
        e.Cancel = true;
        HideToTray();
        return true;
    }

    /// <summary>يحفظ كل شيء كما في الإغلاق، ويوقف الفيديو (الراديو يكمل)، ويخفي النافذة.</summary>
    internal void HideToTray()
    {
        try { if (_fullscreen) ToggleFullscreen(); } catch { }
        PauseUnlessRadio();
        CloseStep("position", SaveCurrentPosition);
        CloseStep("notes", CommitNotes);
        CloseStep("reading", () => { if (ReaderShown) FlushReading(); });
        CloseStep("session", FlushSession);
        CloseStep("tasbih", FlushTasbih);
        CloseStep("tabs", SaveTabsForClose);
        CloseStep("library", () => { if (HasLibrary) TrySaveLibrary(out _); });
        SaveSettings();
        Hide();
        HiddenInTray = true;
        TrayHidesForTest++;
        if (Account != null) _ = SyncNowAsync(user: false);
        Log.Info("hidden to tray");
        if (!_settings.TrayHintShown)
        {
            _settings.TrayHintShown = true;
            SaveSettings();
            try { _tray?.ShowBalloonTip(8000, "«مسار» ما زال يعمل بجوار الساعة", "للأذان والتذكير. اضغط الأيقونة لفتحه، أو بالزر الأيمن ← «خروج» لإغلاقه تمامًا. ويُطفأ من الإعدادات ← «عند الإغلاق».", ToolTipIcon.Info); } catch { }
        }
    }

    /// <summary>نص أيقونة «مسار» بجوار الساعة: الصلاة القادمة (حد ويندوز 127 حرفًا).</summary>
    private void UpdateTrayText()
    {
        if (_tray == null) return;
        string text = AppTitle;
        var s = _settings.Ibada;
        if (s.Place != null)
        {
            try
            {
                var at = TimeZoneInfo.ConvertTimeFromUtc(IbadaUtcNow(), s.Place.Zone());
                if (UI.IbadaView.NextPrayer(s, at) is { } n)
                    text = $"مسار · {PrayerTimes.Names[(int)n.Prayer]} {UI.IbadaView.Clock(n.At)} (بعد {UI.IbadaView.Span(n.At - at)})";
            }
            catch { }
        }
        if (text.Length > 127) text = text[..127];
        if (_tray.Text != text) _tray.Text = text;
    }
}
