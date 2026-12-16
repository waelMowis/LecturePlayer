using System.Diagnostics;
using System.Net;

namespace LecturePlayer.Data;

/// <summary>
/// الـVPN المدمج في متصفح «مواقعي»: محرّك يعمل في الخلفية ويفتح بروكسي SOCKS5 على 127.0.0.1 فقط،
/// وبيئة متصفح المواقع وحدها تمر عبره (<see cref="UI.SiteWeb"/>). لا يحتاج تثبيت برنامج ولا صلاحيات مدير.
///   «الأسرع»: usque (عميل Cloudflare WARP مفتوح المصدر). يسجّل حسابًا مجانيًا أول مرة بعد موافقة المستخدم على شروط WARP.
///   دولة محددة، أو تعذّر WARP: Tor (ExitNodes {cc}) — أبطأ، لكنه يعمل تقريبًا في كل مكان.
/// المنفذ واحد للمحرّكين، فتبديل المحرّك أو الدولة لا يعيد تشغيل المتصفح.
/// </summary>
internal static class VpnEngine
{
    public enum State { Off, Starting, On, Down }

    public static State Current { get; private set; } = State.Off;
    /// <summary>المحرّك العامل: warp أو tor (أو فارغ).</summary>
    public static string Engine { get; private set; } = "";
    /// <summary>العنوان الظاهر للمواقع، ورمز دولته (كما يراه Cloudflare؛ Tor = الدولة المختارة).</summary>
    public static string Ip { get; private set; } = "";
    public static string Cc { get; private set; } = "";
    public static string Error { get; private set; } = "";
    /// <summary>الدولة المطلوبة: فارغ = الأسرع.</summary>
    public static string Country { get; private set; } = "";
    public static int Port { get; private set; }
    public static event Action? Changed;

    public static string Dir => Path.Combine(AppContext.BaseDirectory, "Browser", "vpn");
    internal static string? DirOverride;
    private static string EngineDir => DirOverride ?? Dir;
    public static bool Bundled => File.Exists(Path.Combine(EngineDir, "usque.exe")) && File.Exists(Path.Combine(EngineDir, "tor", "tor.exe"));
    private static string StateDir => Path.Combine(Storage.AppDataDir, "vpn");
    private static string UsqueConfig => Path.Combine(StateDir, "warp.json");
    /// <summary>للفحص: تخطّي WARP (لاختبار الانتقال إلى Tor).</summary>
    internal static bool SmokeFailWarp;
    internal static readonly List<string> SmokeLog = new();

    private static Process? _proc;
    private static int _gen;
    private static readonly SemaphoreSlim _lock = new(1, 1);

    private static void Set(State s, string engine = "", string err = "")
    {
        Current = s;
        Engine = engine;
        Error = err;
        if (s != State.On) { Ip = ""; Cc = ""; }
        Log.Info($"vpn: {s} {engine} {err}".TrimEnd());
        try { Changed?.Invoke(); } catch (Exception ex) { Log.Error("vpn changed", ex); }
    }

    /// <summary>يشغّل الـVPN (أو يبدّل الدولة). لا ينتظر حتى يتصل: الحالة تصل عبر <see cref="Changed"/>.</summary>
    public static Task StartAsync(string country, int port)
    {
        country = (country ?? "").Trim().ToLowerInvariant();
        if (country.Length != 0 && (country.Length != 2 || !country.All(char.IsAsciiLetterLower))) country = "";
        int gen = Interlocked.Increment(ref _gen);
        Country = country;
        Port = port;
        Set(State.Starting);
        return Task.Run(() => RunAsync(gen, country, port));
    }

    public static void Stop()
    {
        Interlocked.Increment(ref _gen);
        Kill();
        Country = "";
        if (Current != State.Off) Set(State.Off);
    }

    private static void Kill()
    {
        var p = Interlocked.Exchange(ref _proc, null);
        if (p == null) return;
        try { if (!p.HasExited) p.Kill(true); } catch { }
        try { p.WaitForExit(3000); } catch { }
        p.Dispose();
    }

    private static async Task RunAsync(int gen, string country, int port)
    {
        await _lock.WaitAsync();
        try
        {
            if (gen != _gen) return;
            Kill();
            if (!Bundled) { Set(State.Down, "", "محرّك الـVPN غير موجود في هذا التثبيت: أعد تثبيت «مسار»"); return; }
            Directory.CreateDirectory(StateDir);
            string proxy = "socks5://127.0.0.1:" + port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (country.Length == 0 && !SmokeFailWarp)
            {
                if (await StartWarpAsync(gen, port) && gen == _gen && await TraceAsync(gen, proxy, "warp"))
                    return;
                if (gen != _gen) return;
                Log.Info("vpn: warp failed, falling back to tor");
                Kill();
            }
            if (await StartTorAsync(gen, port, country) && gen == _gen && await TraceAsync(gen, proxy, "tor"))
                return;
            if (gen == _gen)
            {
                Kill();
                Set(State.Down, "", country.Length == 0 ? "تعذّر الاتصال بشبكة WARP ولا بشبكة Tor" : "تعذّر الاتصال عبر الدولة المختارة");
            }
        }
        catch (Exception ex)
        {
            Log.Error("vpn start", ex);
            if (gen == _gen) { Kill(); Set(State.Down, "", "تعذّر تشغيل الـVPN"); }
        }
        finally { _lock.Release(); }
    }

    private static Process Launch(string exe, string args, Action<string>? onLine)
    {
        var psi = new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = StateDir,
        };
        var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        void Line(object? _, DataReceivedEventArgs e)
        {
            if (e.Data == null) return;
            lock (SmokeLog) { if (SmokeLog.Count < 200) SmokeLog.Add(Path.GetFileNameWithoutExtension(exe) + ": " + e.Data); }
            onLine?.Invoke(e.Data);
        }
        p.OutputDataReceived += Line;
        p.ErrorDataReceived += Line;
        p.Start();
        ChildJob.Add(p);
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        return p;
    }

    private static string Q(string s) => "\"" + s + "\"";

    private static async Task<bool> StartWarpAsync(int gen, int port)
    {
        string exe = Path.Combine(EngineDir, "usque.exe");
        if (!File.Exists(UsqueConfig))
        {
            // حساب WARP مجاني لهذا الجهاز (مرة واحدة): المستخدم وافق على شروط WARP من لوحة الـVPN
            using var reg = Launch(exe, $"-c {Q(UsqueConfig)} register -a -n masar", null);
            var sw = Stopwatch.StartNew();
            while (!reg.HasExited && sw.ElapsedMilliseconds < 40_000 && gen == _gen) await Task.Delay(200);
            if (!reg.HasExited) { try { reg.Kill(true); } catch { } }
            if (!File.Exists(UsqueConfig)) { Log.Info("vpn: warp register failed"); return false; }
            Log.Info($"vpn: warp registered in {sw.ElapsedMilliseconds} ms");
        }
        _proc = Launch(exe, $"-c {Q(UsqueConfig)} l4-socks -b 127.0.0.1 -p {port}", null);
        var w = Stopwatch.StartNew();
        while (w.ElapsedMilliseconds < 15_000 && gen == _gen)
        {
            if (_proc == null || _proc.HasExited) return false;
            if (await SiteVpn.SocksAliveAsync("127.0.0.1", port, 800)) { Log.Info($"vpn: warp proxy up in {w.ElapsedMilliseconds} ms"); return true; }
            await Task.Delay(250);
        }
        return false;
    }

    private static async Task<bool> StartTorAsync(int gen, int port, string country)
    {
        string dir = Path.Combine(EngineDir, "tor");
        string data = Path.Combine(StateDir, "tor");
        Directory.CreateDirectory(data);
        string args = $"--SocksPort 127.0.0.1:{port} --DataDirectory {Q(data)} --GeoIPFile {Q(Path.Combine(dir, "geoip"))} --GeoIPv6File {Q(Path.Combine(dir, "geoip6"))} --ClientOnly 1 --Log \"notice stdout\"";
        if (country.Length == 2) args += $" --ExitNodes {{{country}}} --StrictNodes 1";
        bool done = false;
        _proc = Launch(Path.Combine(dir, "tor.exe"), args, l => { if (l.Contains("Bootstrapped 100%", StringComparison.Ordinal)) done = true; });
        var w = Stopwatch.StartNew();
        while (w.ElapsedMilliseconds < 120_000 && gen == _gen)
        {
            if (_proc == null || _proc.HasExited) return false;
            if (done) { Log.Info($"vpn: tor ready in {w.ElapsedMilliseconds} ms ({(country.Length == 0 ? "any" : country)})"); return true; }
            await Task.Delay(250);
        }
        return false;
    }

    /// <summary>صفحة Cloudflare عبر البروكسي: العنوان والدولة الظاهران (وتأكيد أن الطريق يعمل فعلًا).</summary>
    private static async Task<bool> TraceAsync(int gen, string proxy, string engine)
    {
        for (int attempt = 0; attempt < 3 && gen == _gen; attempt++)
        {
            try
            {
                using var h = new SocketsHttpHandler { Proxy = new WebProxy(proxy), UseProxy = true, ConnectTimeout = TimeSpan.FromSeconds(10) };
                using var http = new HttpClient(h) { Timeout = TimeSpan.FromSeconds(20) };
                string body = await http.GetStringAsync(SiteVpn.TraceUrl);
                string ip = "", loc = "";
                foreach (string line in body.Split('\n'))
                {
                    if (line.StartsWith("ip=", StringComparison.Ordinal)) ip = line[3..].Trim();
                    else if (line.StartsWith("loc=", StringComparison.Ordinal)) loc = line[4..].Trim();
                }
                if (gen != _gen) return false;
                Ip = ip;
                // Cloudflare يكتب T1 لكل مخارج Tor: الدولة المختارة هي ما يظهر
                Cc = (engine == "tor" ? Country : loc).ToLowerInvariant();
                if (Cc == "t1" || Cc == "xx") Cc = "";
                Current = State.On; Engine = engine; Error = "";
                Log.Info($"vpn: On {engine} ip={ip} loc={loc}");
                try { Changed?.Invoke(); } catch (Exception ex) { Log.Error("vpn changed", ex); }
                return true;
            }
            catch (Exception ex) { Log.Info($"vpn trace {engine}: {ex.GetType().Name} {ex.Message}"); await Task.Delay(1500); }
        }
        return false;
    }
}
