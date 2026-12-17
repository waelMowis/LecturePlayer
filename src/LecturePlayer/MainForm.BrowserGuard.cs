using System.Text.Json;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// إذن ولي الأمر للـVPN (طلب المستخدم 2026-12-17، التصميم في designs/vpn-lock): مسموح، أو بإذن (رمز سري أو موافقة من الجوال
/// بحساب Google عبر كود الأجهزة)، أو ممنوع ومخفي. التطبيق الفعلي في <see cref="SiteWeb.ProxyFor"/> (لا بروكسي دون إذن).
/// </summary>
internal sealed partial class MainForm
{
    private BrowserGuard Guard => _settings.Guard ??= new();
    private bool VpnAllowedNow => GuardSession.VpnAllowed(Guard);
    private CancellationTokenSource? _phoneCts;

    /// <summary>للفحص: يتخطى Google ويعيد هذا البريد كأنه وافق من الجوال.</summary>
    internal static Func<string>? SmokePhoneApproval;
    /// <summary>للفحص: آخر لوحة VPN فُتحت.</summary>
    internal ShieldPopup? LastVpnPopupForTest;
    /// <summary>للفحص: آخر «إعدادات المتصفح» فُتحت.</summary>
    internal SiteDialog? LastBrowserSettingsForTest;

    /// <summary>بريد ولي الأمر مختصرًا للعرض (wa•••@gmail.com)، أو "" إن لم تتوفر الموافقة من الجوال.</summary>
    private string GuardPhoneHint()
    {
        string e = Guard.Guardian;
        if (e.Length == 0 || (!GoogleAuth.DeviceConfigured && SmokePhoneApproval == null)) return "";
        int at = e.IndexOf('@');
        return at <= 0 ? e : e[..Math.Min(2, at)] + "•••" + e[at..];
    }

    /// <summary>بعد فتح المكتبة أو دمج جهاز آخر: الأحدث بين الجهاز والمكتبة يغلب.</summary>
    internal void PullGuard()
    {
        var dev = Guard;
        var lib = _library.Guard;
        if (lib != null && lib.UpdatedUtc > dev.UpdatedUtc)
        {
            bool was = VpnAllowedNow;
            _settings.Guard = lib.Clone();
            if (_settings.Guard.Locked) GuardSession.Unlocked = false;
            SaveSettings();
            Log.Info($"browser guard from library: {lib.Vpn}");
            if (was != VpnAllowedNow) ApplyGuard();
        }
        else if (dev.UpdatedUtc != default && dev.UpdatedUtc > (lib?.UpdatedUtc ?? DateTime.MinValue))
            _library.Guard = dev.Clone();   // يُحفظ مع أول حفظ قادم (مكتبة جديدة لا تُلغي إذن الجهاز)
    }

    /// <summary>يحفظ الإذن في الجهاز والمكتبة ويطبّقه فورًا.</summary>
    private void SetGuard(BrowserGuard g)
    {
        g.UpdatedUtc = DateTime.UtcNow > Guard.UpdatedUtc ? DateTime.UtcNow : Guard.UpdatedUtc.AddMilliseconds(1);
        _settings.Guard = g;
        _library.Guard = g.Clone();
        if (g.Locked) GuardSession.Unlocked = false;   // يسري فورًا: من يجلس بعدك يحتاج الإذن
        SaveSettings();
        try { MarkDirty(); } catch (Exception ex) { Log.Error("guard save", ex); }
        Log.Info($"browser guard: vpn={g.Vpn} pin={g.HasPin} guardian={(g.Guardian.Length > 0)}");
        ApplyGuard();
    }

    /// <summary>الإذن تغيّر أو فُتح القفل أو أُعيد: يُوقف الـVPN أو يشغّله، ويعيد فتح المتصفح إن تغيّر البروكسي.</summary>
    /// <summary>إعادة تشغيل متصفح المواقع الجارية بسبب تغيّر الإذن (تنتظرها لوحة الـVPN قبل أن تعود لسلوكها العادي).</summary>
    private Task _guardRestart = Task.CompletedTask;

    private void ApplyGuard()
    {
        if (!VpnAllowedNow && VpnEngine.Current != VpnEngine.State.Off) VpnEngine.Stop();
        if (!AllSiteBrowsers().Any()) return;
        if (VpnAllowedNow) EnsureVpnEngine();
        if (SiteWeb.NeedsRestart(_settings)) _guardRestart = RestartSitesBrowserAsync();
        else OnVpnChanged();
    }

    /// <summary>بعد فتح القفل من لوحة الـVPN: تبقى اللوحة ظاهرة حتى يعود متصفح المواقع، ثم تعرض زر التشغيل.</summary>
    private async Task HoldVpnPopupAsync(ShieldPopup pop)
    {
        try { await _guardRestart; } catch { }
        await Task.Delay(300);
        if (pop.IsDisposed) return;
        pop.HoldOpen = false;
        pop.Render(VpnPopModel());
        if (!pop.ContainsFocus) pop.Activate();
    }

    /// <summary>الرمز من لوحة الـVPN أو من الإعدادات. null = فُتح القفل.</summary>
    private string? TryUnlockGuard(string pin)
    {
        string? err = GuardSession.TryPin(_settings, Guard, pin);
        SaveSettings();   // وقت الانتظار بعد المحاولات الخاطئة
        Log.Info(err == null ? "browser guard: unlocked by pin" : "browser guard: wrong pin");
        if (err == null) ApplyGuard();
        return err;
    }

    /// <summary>
    /// موافقة ولي الأمر من جواله: كود أجهزة Google (google.com/device) يُعرض مع QR، ثم يُقارن البريد بحساب ولي الأمر.
    /// الإذن يُلغى فورًا بعد التحقق (لا يبقى أي وصول لملفات الحساب).
    /// </summary>
    private async Task ApprovePhoneAsync(Action<object> render, Action onOk)
    {
        _phoneCts?.Cancel();
        var cts = _phoneCts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        object Bad(string txt) => new { ph = new { st = "bad", txt } };
        try
        {
            string email;
            if (SmokePhoneApproval != null)
            {
                render(new { ph = new { st = "wait", qr = QrDataUri("https://www.google.com/device"), code = "TEST-CODE", url = "google.com/device", txt = "ينتظر موافقتك…" } });
                await Task.Delay(300, cts.Token);
                email = SmokePhoneApproval();
            }
            else
            {
                if (!GoogleAuth.DeviceConfigured) { render(Bad("الموافقة من الجوال غير متاحة في هذه النسخة: استخدم الرمز السري.")); return; }
                var dc = await GoogleAuth.StartDeviceAsync(cts.Token);
                string url = dc.VerificationUrl.Replace("https://", "").Replace("www.", "").TrimEnd('/');
                render(new { ph = new { st = "wait", qr = QrDataUri(dc.VerificationUrl), code = dc.UserCode, url, txt = "ينتظر موافقتك…" } });
                var r = await GoogleAuth.WaitDeviceAsync(dc, cts.Token);
                email = r.Email;
                _ = GoogleAuth.RevokeAsync(r.RefreshToken.Length > 0 ? r.RefreshToken : r.AccessToken);
            }
            if (cts.IsCancellationRequested) return;
            if (!string.Equals(email.Trim(), Guard.Guardian.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                Log.Info("browser guard: phone approval from another account");
                render(Bad($"وافق حساب «{email}»، وهو ليس حساب ولي الأمر."));
                return;
            }
            GuardSession.Unlocked = true;
            GuardSession.Fails = 0;
            _settings.GuardLockUntilUtc = null;
            SaveSettings();
            Log.Info("browser guard: unlocked from phone");
            ApplyGuard();
            onOk();
        }
        catch (OperationCanceledException) { }
        catch (GoogleAuth.AuthException ex) { render(Bad(ex.Message)); }
        catch (Exception ex)
        {
            Log.Error("guard phone approval", ex);
            render(Bad("تعذّر الاتصال بـ Google الآن. تأكد من الإنترنت أو استخدم الرمز السري."));
        }
    }

    private static string QrDataUri(string text)
    {
        using var bmp = QrImage(text, 6);
        using var ms = new MemoryStream();
        bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
        return "data:image/png;base64," + Convert.ToBase64String(ms.ToArray());
    }

    private void CancelPhoneApproval() { _phoneCts?.Cancel(); _phoneCts = null; }

    /// <summary>ما تعرضه «إعدادات المتصفح» عن الإذن.</summary>
    private object GuardModel() => new
    {
        g = Guard.Vpn,
        glocked = Guard.Locked && !GuardSession.Unlocked,
        hasPin = Guard.HasPin,
        acct = Guard.Locked && Guard.Guardian.Length > 0 ? Guard.Guardian : Account?.Email ?? "",
        phone = GuardPhoneHint(),
        perr = "",
        ph = (object?)null,
        chg = false,
    };

    /// <summary>
    /// حفظ قسم «من يستطيع تشغيل الـVPN؟». null = لا تغيير أو حُفظ، وإلا رسالة الخطأ.
    /// مقفل (دون إذن في هذه الجلسة) = لا يتغيّر شيء.
    /// </summary>
    private string? SaveGuardFrom(JsonElement m, out bool locked)
    {
        locked = Guard.Locked && !GuardSession.Unlocked;
        if (locked) return null;
        string S(string n) => m.TryGetProperty(n, out var x) && x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : "";
        string g = S("g") is "pin" or "off" ? S("g") : "allow";
        bool chg = m.TryGetProperty("chg", out var c) && c.ValueKind == JsonValueKind.True;
        bool needPin = g != "allow" && (!Guard.HasPin || chg);
        if (!needPin && g == Guard.Vpn) return null;
        var next = Guard.Clone();
        next.Vpn = g;
        if (needPin)
        {
            string? p1 = BrowserGuard.NormalizePin(S("pin1"));
            if (p1 == null) return "اكتب رمزًا سريًا من 4 إلى 8 أرقام.";
            if (BrowserGuard.NormalizePin(S("pin2")) != p1) return "الرمزان غير متطابقين: أعد كتابة الرمز للتأكيد.";
            next.SetPin(p1);
        }
        if (g != "allow" && Account is { Email.Length: > 0 } a && (next.Guardian.Length == 0 || needPin)) next.Guardian = a.Email;
        SetGuard(next);
        return null;
    }
}
