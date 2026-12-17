using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace LecturePlayer.Data;

/// <summary>
/// إذن ولي الأمر للـVPN في متصفح «مواقعي» (طلب المستخدم 2026-12-17: تجنّب الاستخدام السيئ ووصول الأطفال للمواقع المحظورة).
/// Vpn: allow (مسموح) أو pin (بإذن: رمز سري أو موافقة من الجوال بحساب Google) أو off (ممنوع ومخفي).
/// الرمز يُحفظ مُجزّأً (PBKDF2) لا نصًا. يُحفظ في إعدادات الجهاز (فلا تُلغيه مكتبة جديدة) وفي المكتبة (يصل لأجهزة الحساب، الأحدث يغلب).
/// </summary>
public sealed class BrowserGuard
{
    public string Vpn { get; set; } = "allow";
    public string PinHash { get; set; } = "";
    public string PinSalt { get; set; } = "";
    /// <summary>حساب Google الذي يوافق من الجوال (حساب من ضبط الإذن)، فارغ = بالرمز وحده.</summary>
    public string Guardian { get; set; } = "";
    public DateTime UpdatedUtc { get; set; }

    [JsonIgnore] public bool Locked => Vpn is "pin" or "off";
    [JsonIgnore] public bool HasPin => PinHash.Length > 0 && PinSalt.Length > 0;

    public BrowserGuard Clone() => (BrowserGuard)MemberwiseClone();

    public const int Iterations = 120_000;

    /// <summary>رمز من 4 إلى 8 أرقام (إنجليزية أو عربية).</summary>
    public static string? NormalizePin(string? pin)
    {
        var sb = new System.Text.StringBuilder();
        foreach (char c in (pin ?? "").Trim())
        {
            if (c is >= '0' and <= '9') sb.Append(c);
            else if (c is >= '\u0660' and <= '\u0669') sb.Append((char)('0' + (c - '\u0660')));
            else if (c is >= '\u06F0' and <= '\u06F9') sb.Append((char)('0' + (c - '\u06F0')));
            else return null;
        }
        return sb.Length is >= 4 and <= 8 ? sb.ToString() : null;
    }

    public void SetPin(string pin)
    {
        string p = NormalizePin(pin) ?? throw new ArgumentException("pin");
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        PinSalt = Convert.ToBase64String(salt);
        PinHash = Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(p, salt, Iterations, HashAlgorithmName.SHA256, 32));
    }

    public bool CheckPin(string? pin)
    {
        string? p = NormalizePin(pin);
        if (p == null || !HasPin) return false;
        try
        {
            byte[] want = Convert.FromBase64String(PinHash);
            byte[] got = Rfc2898DeriveBytes.Pbkdf2(p, Convert.FromBase64String(PinSalt), Iterations, HashAlgorithmName.SHA256, want.Length);
            return CryptographicOperations.FixedTimeEquals(want, got);
        }
        catch { return false; }
    }
}

/// <summary>
/// فتح القفل في هذه الجلسة: بعد الرمز الصحيح أو موافقة الجوال يبقى الـVPN متاحًا حتى إغلاق البرنامج (أو «أقفل الآن»).
/// خمس محاولات خاطئة = انتظار خمس دقائق (محفوظ في الإعدادات فلا يُلغيه إعادة الفتح).
/// </summary>
internal static class GuardSession
{
    public const int MaxFails = 5;
    public static readonly TimeSpan LockFor = TimeSpan.FromMinutes(5);
    public static bool Unlocked { get; set; }
    public static int Fails { get; set; }

    /// <summary>الوقت الباقي على انتهاء الانتظار، أو null.</summary>
    public static TimeSpan? Wait(AppSettings s)
    {
        if (s.GuardLockUntilUtc is not { } u) return null;
        var left = u - DateTime.UtcNow;
        return left > TimeSpan.Zero ? left : null;
    }

    /// <summary>يتحقق من الرمز ويحسب المحاولات. null = صحيح، وإلا رسالة الخطأ.</summary>
    public static string? TryPin(AppSettings s, BrowserGuard g, string? pin)
    {
        if (Wait(s) is { } w) return $"محاولات كثيرة خاطئة: انتظر {Math.Max(1, (int)Math.Ceiling(w.TotalMinutes))} دقيقة ثم حاول مرة أخرى.";
        if (g.CheckPin(pin)) { Fails = 0; s.GuardLockUntilUtc = null; Unlocked = true; return null; }
        Fails++;
        if (Fails >= MaxFails) { Fails = 0; s.GuardLockUntilUtc = DateTime.UtcNow + LockFor; return "محاولات كثيرة خاطئة: انتظر 5 دقائق ثم حاول مرة أخرى."; }
        return $"الرمز غير صحيح (بقيت {MaxFails - Fails} محاولات).";
    }

    /// <summary>هل يُسمح بالـVPN الآن (للمتصفح وللبروكسي الخاص)؟</summary>
    public static bool VpnAllowed(BrowserGuard g) => g.Vpn switch { "off" => false, "pin" => Unlocked, _ => true };
}
