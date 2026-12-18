using System.Text.Json;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// متصفح «مواقعي»: الصفحة الجديدة (زر + وCtrl+T)، والـVPN المدمج (زر VPN في الشريط ولوحته: تشغيل، ودولة، وحالة).
/// المحرّك نفسه في <see cref="VpnEngine"/>.
/// </summary>
internal sealed partial class MainForm
{
    private bool _vpnHooked;

    /// <summary>صفحة جديدة في المتصفح: تبويب بلا رابط، فيه خانة الرابط أو البحث ومفضلاتك.</summary>
    internal void OpenNewSiteTab()
    {
        EnsureSiteTabsLoaded();
        ShowSiteTab(OpenSiteTabCore("", "صفحة جديدة", null));
    }

    /// <summary>زر المتصفح في الشريط العلوي: آخر تبويب موقع مفتوح، وإلا صفحة جديدة.</summary>
    internal void OpenBrowserFromBar()
    {
        EnsureSiteTabsLoaded();
        if (SiteShown) { OpenNewSiteTab(); return; }
        if (_siteTabs.Count > 0) { ShowSiteTab(_siteActive >= 0 && _siteActive < _siteTabs.Count ? _siteActive : _siteTabs.Count - 1); return; }
        OpenNewSiteTab();
    }

    private object NewTabModel()
    {
        object Tile(SiteLink x) => new { k = x.Id, n = x.DisplayName, u = x.Url, icon = SiteLogoSrc(x) };
        return new
        {
            favs = OrderedSites().Where(s => s.Favorite).Take(16).Select(Tile).ToList(),
            recent = _settings.SitesRecent.Select(id => _library.Sites.FirstOrDefault(s => s.Id == id)).Where(s => s != null).Take(5).Select(s => Tile(s!)).ToList(),
            ad = AdStateFor("https://example.com/") == "on",
            vpn = VpnBarState()
        };
    }

    private bool BuiltinVpn => _settings.SitesVpn == "builtin" && VpnAllowedNow;

    /// <summary>حالة زر الـVPN: off أو wait أو on أو down، والدولة الظاهرة.</summary>
    private object VpnBarState()
    {
        // ولي الأمر منع الـVPN: الزر يختفي. بإذن ولم يُفتح: يظهر متوقفًا (الضغط يطلب الإذن)
        if (Guard.Vpn == "off") return new { st = "hidden", cc = "", engine = "" };
        // مخفي افتراضيًا: لا يظهر وهو متوقف إلا إذا اختار المستخدم إظهاره من «إعدادات المتصفح»
        if (!_settings.SitesVpnButton && _settings.SitesVpn == "off" && VpnEngine.Current == VpnEngine.State.Off) return new { st = "hidden", cc = "", engine = "" };
        if (!VpnAllowedNow) return new { st = "off", cc = "", engine = "" };
        if (!BuiltinVpn)
            return _settings.SitesVpn is "custom" or "warp" ? new { st = "on", cc = "", engine = "custom" } : new { st = "off", cc = "", engine = "" };
        string st = VpnEngine.Current switch { VpnEngine.State.On => "on", VpnEngine.State.Starting => "wait", VpnEngine.State.Down => "down", _ => "wait" };
        return new { st, cc = VpnEngine.Cc, engine = VpnEngine.Engine };
    }

    /// <summary>ربط المحرّك بالواجهة مرة، وتشغيله إن كان الـVPN المدمج مختارًا (أول متصفح يُفتح).</summary>
    private void EnsureVpnEngine(bool start = true)
    {
        if (!_vpnHooked)
        {
            _vpnHooked = true;
            VpnEngine.Changed += () => { try { BeginInvoke(OnVpnChanged); } catch { } };
            FormClosed += (_, _) => VpnEngine.Stop();
        }
        if (start && BuiltinVpn && VpnEngine.Current == VpnEngine.State.Off && _settings.SitesVpnConsent)
            _ = VpnEngine.StartAsync(_settings.SitesVpnCountry, _settings.SitesVpnPort);
    }

    private void OnVpnChanged()
    {
        bool settled = VpnEngine.Current is VpnEngine.State.On or VpnEngine.State.Down;
        foreach (var b in AllSiteBrowsers().ToList())
        {
            b.RenderBar();
            b.RefreshNewTab();
            if (settled) b.ReleaseHeld();
        }
        if (ShieldPopup.Last is { Mode: "vpn", IsDisposed: false } p) p.Render(VpnPopModel());
    }

    private object VpnPopModel()
    {
        string st = !VpnAllowedNow ? "off" : !BuiltinVpn ? (_settings.SitesVpn is "custom" or "warp" ? "custom" : "off")
            : VpnEngine.Current switch { VpnEngine.State.On => "on", VpnEngine.State.Down => "down", _ => "wait" };
        return new
        {
            st,
            @lock = Guard.Vpn == "pin" && !GuardSession.Unlocked,
            unlocked = Guard.Vpn == "pin" && GuardSession.Unlocked,
            phone = GuardPhoneHint(),
            perr = "",
            ph = (object?)null,
            engine = VpnEngine.Engine,
            ip = VpnEngine.Ip,
            cc = VpnEngine.Cc,
            country = _settings.SitesVpnCountry,
            consent = _settings.SitesVpnConsent,
            err = VpnEngine.Error,
            proxy = st == "custom" ? SiteWeb.ProxyFor(_settings) ?? "" : ""
        };
    }

    private void ShowVpnPopup(Point screen)
    {
        ShieldPopup.Last?.Close();
        if (Guard.Vpn == "off") return;   // ممنوع: لا لوحة (والزر مخفي أصلًا)
        var pop = new ShieldPopup(VpnPopModel(), "vpn", 360);
        pop.FormClosed += (_, _) => CancelPhoneApproval();
        LastVpnPopupForTest = pop;
        pop.Command += (t, m) =>
        {
            switch (t)
            {
                case "unlock":
                    {
                        pop.HoldOpen = true;
                        string? err = TryUnlockGuard(m.TryGetProperty("pin", out var pv) ? pv.GetString() ?? "" : "");
                        if (!pop.IsDisposed) pop.Render(err == null ? VpnPopModel() : new { perr = err });
                        if (err == null) _ = HoldVpnPopupAsync(pop); else pop.HoldOpen = false;
                        break;
                    }
                case "phone":
                    _ = ApprovePhoneAsync(x => { if (!pop.IsDisposed) pop.Render(x); }, () =>
                    {
                        if (pop.IsDisposed) return;
                        pop.HoldOpen = true;
                        pop.Render(VpnPopModel());
                        _ = HoldVpnPopupAsync(pop);
                    });
                    break;
                case "phonecancel":
                    CancelPhoneApproval();
                    break;
                case "relock":
                    GuardSession.Unlocked = false;
                    Log.Info("browser guard: locked again");
                    ApplyGuard();
                    pop.Close();
                    break;
                case "vpn":
                    {
                        if (!VpnAllowedNow) { pop.Render(VpnPopModel()); break; }
                        bool on = m.TryGetProperty("on", out var o) && o.ValueKind == JsonValueKind.True;
                        string country = m.TryGetProperty("country", out var c) ? c.GetString() ?? "" : _settings.SitesVpnCountry;
                        _ = SetBuiltinVpnAsync(on, country);
                        break;
                    }
                case "country":
                    {
                        string country = m.TryGetProperty("country", out var c) ? c.GetString() ?? "" : "";
                        bool on = m.TryGetProperty("on", out var o) && o.ValueKind == JsonValueKind.True;
                        _settings.SitesVpnCountry = country;
                        SaveSettings();
                        if (on) _ = SetBuiltinVpnAsync(true, country);
                        break;
                    }
                case "tos":
                    pop.Close();
                    OpenUrlInSiteTab("https://www.cloudflare.com/application/terms/", "شروط خدمة WARP");
                    break;
                case "settings":
                    pop.Close();
                    BeginInvoke(() => OpenBrowserSettings());
                    break;
            }
        };
        pop.ShowAt(this, screen);
    }

    /// <summary>زر VPN: يشغّل الـVPN المدمج (بالدولة المختارة) أو يوقفه. تشغيله أو إيقافه يعيد فتح المتصفح (البروكسي جزء من بيئته).</summary>
    internal async Task SetBuiltinVpnAsync(bool on, string country)
    {
        var s = _settings;
        if (on && !VpnAllowedNow) { Log.Info("sites vpn: blocked by guard"); return; }
        s.SitesVpnCountry = country ?? "";
        if (on)
        {
            s.SitesVpnConsent = true;   // التشغيل من اللوحة التي تعرض الشروط = موافقة
            bool restart = s.SitesVpn != "builtin";
            s.SitesVpn = "builtin";
            SaveSettings();
            EnsureVpnEngine(start: false);
            await VpnEngine.StartAsync(s.SitesVpnCountry, s.SitesVpnPort);
            if (restart || SiteWeb.NeedsRestart(s)) await RestartSitesBrowserAsync();
            else OnVpnChanged();
        }
        else
        {
            s.SitesVpn = "off";
            SaveSettings();
            VpnEngine.Stop();
            if (SiteWeb.NeedsRestart(s)) await RestartSitesBrowserAsync();
            else OnVpnChanged();
        }
        Log.Info($"sites vpn: {(on ? "on" : "off")} country={s.SitesVpnCountry}");
    }

    /// <summary>رسالة vpnpop من الشريط أو الصفحة الجديدة: نقطة الزر على الشاشة.</summary>
    private void OnVpnPopMessage(SiteBrowser v, JsonElement m)
    {
        Point screen = m.TryGetProperty("sx", out var sx) && m.TryGetProperty("sy", out var sy)
            ? new Point(sx.GetInt32(), sy.GetInt32())
            : v.BarPointToScreen(m.TryGetProperty("x", out var xv) ? xv.GetInt32() : 0, m.TryGetProperty("y", out var yv) ? yv.GetInt32() : 0);
        ShowVpnPopup(screen);
    }
}
