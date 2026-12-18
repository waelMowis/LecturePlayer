using System.Security.Cryptography;

namespace LecturePlayer.Data;

/// <summary>
/// أصوات الأذان (ملاحظات المستخدمين 2026-12-18): مكة والمدينة ومصر، ولكل منها أذان الفجر بـ«الصلاة خير من النوم».
/// لا تُضمَّن في المثبّت (حجمه): تُنزَّل مرة عند اختيارها في «إعدادات المواقيت» إلى مجلد البيانات،
/// من مجموعة Kiwifu/adhan-mp3 على GitHub (مجانية للبرامج الإسلامية) مثبّتة على إصدار بعينه، وكل ملف يُتحقق من بصمته SHA-256.
/// </summary>
internal static class AdhanVoices
{
    public sealed record AdhanFile(string Name, string Sha256, long Size);
    public sealed record Voice(string Key, string Label, AdhanFile Adhan, AdhanFile Fajr);

    /// <summary>إصدار المجموعة المثبّت (لا يتغيّر الملف تحت أقدامنا).</summary>
    private const string Commit = "b9180a2bb769f74cff8e378ef2cc7aaf8db5cd5b";
    private const string Base = "https://raw.githubusercontent.com/Kiwifu/adhan-mp3/" + Commit + "/";

    private static readonly AdhanFile MakkahFajr = new("Adhan_Fajr_Al_Haram_Al_Maki_(أذان_الفجر_الحرم_المكي).mp3", "3f556c76c74af088d89afdccc13293beb320d70c7c3cbd48f2e02cd9c886fa68", 450002);
    private static readonly AdhanFile MadinahFajr = new("Adhan_Fajr_Al_Haram_Al_Madani_(أذان_الفجر_الحرم_المدني).mp3", "0df433d909388b11a4fe556f8f76786cc2349fcab5b49b7d14df0496ed4f3f2f", 561776);
    private static readonly AdhanFile CairoFajr = new("Adhan_Fajr_Cairo_Egypt_(أذان_الفجر_القاهرة_مصر).mp3", "73415aeb4b699991a1c58edb20ff126922bd603952b8ac705ce9c745612c8b5e", 495158);

    public static readonly Voice[] All =
    {
        new("makkah", "أذان الحرم المكي (الشيخ علي ملا)",
            new("Ali_Ibn_Ahmad_Mala_HQ.mp3", "2eeda3f5d3677d53ed8fae7ec3d51e066d0be60a6e0f4d4bdd7aa739afb9ac0e", 3171055), MakkahFajr),
        new("madinah", "أذان المسجد النبوي (المدينة المنورة)",
            new("Adhan_Al_Haram_Al_Madani_-_Al_Madinah_2_(أذان_الحرم_المدني_-_المدينة_المنورة).mp3", "487d60878f40cccd218783f4ee2629b7102555e93ede13931b9cdbe3cf74f972", 475556), MadinahFajr),
        new("egypt", "أذان مصر (الشيخ عبد الباسط عبد الصمد)",
            new("Abdulbasit_Abdusamad_4_-_Egypt_(عبد_الباسط_عبد_الصمد_-_مصر).mp3", "ae1483e797641ddd72d04c8981512e7b02107c4d3bdc2a6cb327a37b911a7537", 4539857), CairoFajr),
        new("refaat", "أذان مصر (الشيخ محمد رفعت)",
            new("Muhammad_Refaat_-_Cairo_(محمد_رفعت_-_القاهرة).mp3", "087aa2b27f1ddf13d699076bb463b8fad5a550996d7fe4132828be4b166de3e3", 411318), CairoFajr),
    };

    /// <summary>قيمة IbadaSettings.Sound لصوت أذان: «adhan:مفتاح».</summary>
    public const string Prefix = "adhan:";
    public static Voice? Of(string? sound) =>
        sound != null && sound.StartsWith(Prefix, StringComparison.Ordinal) ? All.FirstOrDefault(v => v.Key == sound[Prefix.Length..]) : null;

    /// <summary>للفحص: مجلد بديل، ومصدر بديل للملفات (خادم محلي).</summary>
    internal static string? DirOverride, BaseOverride;
    public static string Dir => DirOverride ?? Path.Combine(Storage.AppDataDir, "adhan");

    private static string LocalPath(AdhanFile f) => Path.Combine(Dir, f.Sha256[..16] + ".mp3");

    /// <summary>الملف على الجهاز إن نُزّل وسليم (الحجم كما هو)، وإلا null.</summary>
    public static string? Ready(AdhanFile f)
    {
        string p = LocalPath(f);
        try { return File.Exists(p) && new FileInfo(p).Length == f.Size ? p : null; } catch { return null; }
    }

    /// <summary>ملف الأذان المناسب للصلاة (الفجر بأذانه)، إن كان منزّلًا.</summary>
    public static string? FileFor(Voice v, bool fajr) => Ready(fajr ? v.Fajr : v.Adhan) ?? Ready(v.Adhan);

    public static bool Downloaded(Voice v) => Ready(v.Adhan) != null && Ready(v.Fajr) != null;

    public static long DownloadSize(Voice v) => (Ready(v.Adhan) == null ? v.Adhan.Size : 0) + (Ready(v.Fajr) == null ? v.Fajr.Size : 0);

    private static readonly HttpClient Http = new(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(15) }) { Timeout = TimeSpan.FromMinutes(5) };

    /// <summary>ينزّل أذان الصوت وأذان فجره (ما ليس على الجهاز)، ويتحقق من البصمة قبل الحفظ.</summary>
    public static async Task DownloadAsync(Voice v, IProgress<int>? percent, CancellationToken ct)
    {
        Directory.CreateDirectory(Dir);
        var need = new[] { v.Adhan, v.Fajr }.Distinct().Where(f => Ready(f) == null).ToList();
        long total = need.Sum(f => f.Size), done = 0;
        foreach (var f in need)
        {
            string url = (BaseOverride ?? Base) + Uri.EscapeDataString(f.Name);
            string tmp = LocalPath(f) + ".part";
            using (var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var dst = File.Create(tmp);
                var buf = new byte[81920];
                int n;
                while ((n = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                    done += n;
                    if (total > 0) percent?.Report((int)Math.Min(100, done * 100 / total));
                }
            }
            string hash;
            await using (var fs = File.OpenRead(tmp)) hash = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false)).ToLowerInvariant();
            if (hash != f.Sha256)
            {
                try { File.Delete(tmp); } catch { }
                throw new InvalidDataException("الملف الذي وصل ليس ملف الأذان المتوقع (البصمة لا تطابق).");
            }
            File.Move(tmp, LocalPath(f), overwrite: true);
            Log.Info($"adhan downloaded: {v.Key} {f.Name} {f.Size}");
        }
        percent?.Report(100);
    }
}
