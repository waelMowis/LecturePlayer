using System.Text.Json;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// متصفح «مواقعي»: مانع الإعلانات (الدرع في الشريط ولوحته، والاستثناء لكل موقع ويتزامن)، والـVPN للمواقع وحدها،
/// و«إعدادات المتصفح». البيئة المستقلة في <see cref="SiteWeb"/>.
/// </summary>
internal sealed partial class MainForm
{
    /// <summary>يربط متصفح موقع بإعدادات الحجب والـVPN (تبويب أو نافذة مستقلة).</summary>
    private void ConfigureSiteBrowser(SiteBrowser b)
    {
        SiteWeb.Settings ??= () => _settings;
        SiteWeb.AllowMap ??= AdAllowMap;
        SiteWeb.BridgeHost ??= this;
        b.AdState = AdStateFor;
        string? proxy = SiteWeb.ProxyFor(_settings);
        b.VpnProxy = proxy;
        b.VpnName = proxy == null ? null : _settings.SitesVpn == "builtin" ? "الـVPN المدمج" : _settings.SitesVpn == "warp" ? "Cloudflare WARP" : proxy;
        b.VpnBuiltin = BuiltinVpn;
        b.VpnBar = VpnBarState;
        b.HoldNavigation = () => BuiltinVpn && VpnEngine.Current == VpnEngine.State.Starting;
        b.NewTabData = NewTabModel;
        EnsureVpnEngine();
    }

    /// <summary>on (يحجب)، site (مستثنى)، off (متوقف عمومًا)، "" (المانع غير متاح على هذا الجهاز).</summary>
    private string AdStateFor(string url)
    {
        if (!SiteWeb.ExtensionBundled || SiteWeb.ExtensionError != null) return "";
        if (!_settings.SitesAdBlock) return "off";
        return IsAdAllowed(SiteTools.HostOf(url)) ? "site" : "on";
    }

    private bool IsAdAllowed(string host) =>
        host.Length > 0 && _library.AdAllow.TryGetValue(AdHostKey(host), out var e) && e is { Allow: true };

    /// <summary>النطاق بلا www وبحروف صغيرة (مفتاح الاستثناء).</summary>
    internal static string AdHostKey(string host)
    {
        host = host.Trim().ToLowerInvariant();
        int colon = host.IndexOf(':');
        if (colon > 0) host = host[..colon];
        return host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
    }

    private IEnumerable<SiteBrowser> AllSiteBrowsers() =>
        _siteTabs.Select(t => t.View).Where(v => v is { IsDisposed: false }).Cast<SiteBrowser>()
            .Concat(_siteWindows.Where(w => !w.IsDisposed).Select(w => w.Browser));

    private Dictionary<string, bool> AdAllowMap() => _library.AdAllow.Where(kv => kv.Value != null).ToDictionary(kv => kv.Key, kv => kv.Value.Allow);

    /// <summary>الاستثناءات الحالية (المواقع التي أوقف فيها الحجب).</summary>
    private List<string> AdAllowedHosts() => _library.AdAllow.Where(kv => kv.Value is { Allow: true }).Select(kv => kv.Key).OrderBy(h => h, StringComparer.Ordinal).ToList();

    /// <summary>الحجب في موقع: يُحفظ في المكتبة (يتزامن)، ويُطبّق على المانع، وتُعاد صفحات هذا الموقع.</summary>
    internal async Task SetSiteAdBlockAsync(string host, bool block)
    {
        string key = AdHostKey(host);
        if (key.Length == 0) return;
        _library.AdAllow[key] = new AdAllowEntry { Allow = !block, UpdatedUtc = DateTime.UtcNow };
        MarkDirty();
        await SiteWeb.ApplyAllowAsync(AdAllowMap());
        foreach (var b in AllSiteBrowsers().Where(b => AdHostKey(SiteTools.HostOf(b.Url)) == key).ToList())
            b.Reload();
        foreach (var b in AllSiteBrowsers()) b.RenderBar();
    }

    /// <summary>بعد الدمج مع جهاز آخر: استثناءات الحجب تُطبَّق، وتُحدَّث الدروع.</summary>
    private async Task SyncAdAllowAsync()
    {
        if (!AllSiteBrowsers().Any()) return;
        await SiteWeb.ApplyAllowAsync(AdAllowMap());
        foreach (var b in AllSiteBrowsers().ToList()) b.RenderBar();
    }

    // ---------------- لوحة الدرع ----------------

    private void ShowShieldPopup(SiteBrowser v, Point screen)
    {
        ShieldPopup.Last?.Close();
        string host = SiteTools.HostOf(v.Url);
        string state = AdStateFor(v.Url);
        var pop = new ShieldPopup(new
        {
            host,
            blocked = v.Blocked,
            on = state == "on",
            global = state != "off",
            vpn = v.VpnName == null ? null : new { st = v.VpnDown ? "down" : "on", n = v.VpnName }
        });
        pop.Command += (t, m) =>
        {
            switch (t)
            {
                case "site":
                    {
                        bool on = m.TryGetProperty("on", out var o) && o.ValueKind == JsonValueKind.True;
                        _ = SetSiteAdBlockAsync(host, on);
                        break;
                    }
                case "settings":
                    pop.Close();
                    BeginInvoke(() => OpenBrowserSettings());
                    break;
            }
        };
        pop.ShowAt(this, screen);
    }

    // ---------------- إعدادات المتصفح ----------------

    internal void OpenBrowserSettings(Form? over = null)
    {
        var s = _settings;
        var gm = GuardModel();
        var wa = Screen.FromControl(over ?? this).WorkingArea;
        int h = Math.Min(820, Math.Max(560, wa.Height * 96 / Math.Max(96, DeviceDpi) - 40));
        var dlg = new SiteDialog(new
        {
            gm,
            ad = s.SitesAdBlock,
            allow = AdAllowedHosts(),
            vpn = s.SitesVpn is "builtin" or "custom" ? s.SitesVpn : s.SitesVpn == "warp" ? "custom" : "off",
            proxy = s.SitesVpn == "warp" ? "socks5://127.0.0.1:" + s.SitesWarpPort : s.SitesProxy,
            eng = EngineStatusText(),
            dns = s.SitesSecureDns,
            vbtn = s.SitesVpnButton,
            test = (object?)null,
            err = ""
        }, null, "bset", h);
        LastBrowserSettingsForTest = dlg;
        CancellationTokenSource? testCts = null;
        dlg.Command += (t, m) =>
        {
            switch (t)
            {
                case "gunlock":
                    {
                        string? err = TryUnlockGuard(m.TryGetProperty("pin", out var pinv) ? pinv.GetString() ?? "" : "");
                        dlg.Render(err == null ? GuardModel() : new { perr = err });
                        return;
                    }
                case "phone":
                    _ = ApprovePhoneAsync(x => { if (!dlg.IsDisposed) dlg.Render(x); }, () => { if (!dlg.IsDisposed) dlg.Render(GuardModel()); });
                    return;
                case "phonecancel":
                    CancelPhoneApproval();
                    return;
            }
            if (t != "test") return;
            string vpn = m.TryGetProperty("vpn", out var vv) ? vv.GetString() ?? "" : "";
            string proxyText = m.TryGetProperty("proxy", out var pv) ? pv.GetString() ?? "" : "";
            string? proxy = SiteWeb.NormalizeProxy(proxyText);
            if (proxy == null) { dlg.Render(new { test = new { st = "bad", txt = "اكتب العنوان مع المنفذ، مثل socks5://127.0.0.1:1080" } }); return; }
            testCts?.Cancel();
            var cts = testCts = new CancellationTokenSource();
            _ = Task.Run(async () =>
            {
                var r = await SiteVpn.TestAsync(proxy, cts.Token);
                if (cts.IsCancellationRequested) return;
                try { dlg.BeginInvoke(() => { if (!dlg.IsDisposed) dlg.Render(new { test = new { st = r.Ok ? "ok" : "bad", txt = r.Text } }); }); } catch { }
            });
        };
        dlg.SaveRaw = m =>
        {
            bool B(string n) => m.TryGetProperty(n, out var x) && x.ValueKind == JsonValueKind.True;
            string S(string n) => m.TryGetProperty(n, out var x) && x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : "";
            string gErr = SaveGuardFrom(m, out bool guardLocked) ?? "";
            if (gErr.Length > 0) return gErr;
            string vpn = S("vpn") is "builtin" or "custom" ? S("vpn") : "off";
            string proxyText = S("proxy").Trim();
            // مقفل بإذن ولي الأمر أو ممنوع: الـVPN والبروكسي كما هما (لا يتغيّران من هنا)
            if (guardLocked || Guard.Vpn == "off") { vpn = s.SitesVpn is "builtin" or "custom" ? s.SitesVpn : s.SitesVpn == "warp" ? "custom" : "off"; proxyText = s.SitesVpn == "custom" ? s.SitesProxy : proxyText; }
            if (vpn == "custom" && SiteWeb.NormalizeProxy(proxyText) == null)
                return proxyText.Length == 0 ? "اكتب عنوان البروكسي، مثل socks5://127.0.0.1:1080" : "اكتب العنوان مع المنفذ، مثل socks5://127.0.0.1:1080";
            var keep = new HashSet<string>(m.TryGetProperty("allow", out var al) && al.ValueKind == JsonValueKind.Array
                ? al.EnumerateArray().Select(x => x.GetString() ?? "") : Array.Empty<string>(), StringComparer.Ordinal);
            s.SitesVpnButton = B("vbtn") || (vpn != "off" && s.SitesVpn != vpn);   // اختيار VPN جديد يُظهر زره ليُوقف ويُشغّل منه
            ApplyBrowserSettings(B("ad"), keep, vpn, vpn == "custom" ? SiteWeb.NormalizeProxy(proxyText)! : s.SitesProxy, B("dns"));
            return null;
        };
        try { dlg.ShowOver(over ?? this); }
        finally { testCts?.Cancel(); CancelPhoneApproval(); dlg.Dispose(); }
    }

    private void ApplyBrowserSettings(bool ad, HashSet<string> keepAllowed, string vpn, string proxy, bool dns)
    {
        var s = _settings;
        bool adChanged = s.SitesAdBlock != ad;
        s.SitesAdBlock = ad;
        bool allowChanged = false;
        foreach (string h in AdAllowedHosts().Where(h => !keepAllowed.Contains(h)))
        {
            _library.AdAllow[h] = new AdAllowEntry { Allow = false, UpdatedUtc = DateTime.UtcNow };
            allowChanged = true;
        }
        if (allowChanged) MarkDirty();
        if (vpn == "builtin") s.SitesVpnConsent = true;   // نص الإعداد يذكر WARP وTor، والحفظ موافقة
        s.SitesVpn = vpn;
        s.SitesProxy = proxy;
        s.SitesSecureDns = dns;
        SaveSettings();
        if (vpn == "builtin") EnsureVpnEngine(); else VpnEngine.Stop();
        Log.Info($"sites browser settings: ad={ad} vpn={vpn} button={s.SitesVpnButton} dns={dns} allowed={AdAllowedHosts().Count}");
        foreach (var b in AllSiteBrowsers().ToList()) { b.RenderBar(); b.RefreshNewTab(); }   // زر VPN ظهر أو اختفى
        if (SiteWeb.NeedsRestart(s)) { _ = RestartSitesBrowserAsync(); return; }
        _ = ApplyAdChangesAsync(adChanged, allowChanged);
    }

    private object? EngineStatusText()
    {
        if (_settings.SitesVpn != "builtin") return null;
        return VpnEngine.Current switch
        {
            VpnEngine.State.On => new { st = "on", txt = "✓ متصل عبر " + (VpnEngine.Engine == "tor" ? "شبكة Tor" : "Cloudflare WARP") + (VpnEngine.Ip.Length > 0 ? " · " + VpnEngine.Ip : "") },
            VpnEngine.State.Down => new { st = "down", txt = VpnEngine.Error },
            VpnEngine.State.Starting => new { st = "wait", txt = "جارٍ الاتصال…" },
            _ => null,
        };
    }

    private async Task ApplyAdChangesAsync(bool adChanged, bool allowChanged)
    {
        if (adChanged) await SiteWeb.SetAdBlockAsync(_settings.SitesAdBlock);
        if (allowChanged) await SiteWeb.ApplyAllowAsync(AdAllowMap());
        foreach (var b in AllSiteBrowsers().ToList()) { ConfigureSiteBrowser(b); if (adChanged || allowChanged) b.Reload(); b.RenderBar(); }
    }

    /// <summary>
    /// VPN أو DNS تغيّرا: صفحات المواقع تُغلق (التبويبات تبقى بروابطها)، وتُغلق بيئة المتصفح، ثم يُعاد فتح التبويب الظاهر بالإعداد الجديد.
    /// النوافذ المستقلة تُغلق (تُفتح من جديد من «مواقعي»).
    /// </summary>
    internal async Task RestartSitesBrowserAsync()
    {
        int active = _siteActive;
        bool shown = SiteShown;
        bool chromeWas = _siteChromeWas;
        foreach (var t in _siteTabs)
        {
            if (t.View is { } v)
            {
                if (v.Url.Length > 0) t.Url = v.Url;
                try { _videoArea.Controls.Remove(v); v.Dispose(); } catch { }
                t.View = null;
            }
        }
        foreach (var w in _siteWindows.ToList()) try { w.Close(); } catch { }
        await SiteWeb.ShutdownAsync();
        if (shown && active >= 0 && active < _siteTabs.Count) { _siteActive = -1; ShowSiteTab(active); _siteChromeWas = chromeWas; }
        RefreshTabStrip();
    }
}
