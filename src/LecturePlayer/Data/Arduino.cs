using System.Text;
using System.Text.RegularExpressions;

namespace LecturePlayer.Data;

/// <summary>
/// ترجمة برامج أردوينو من غير نت: arduino-cli + نواة arduino:avr متثبتين جنب البرنامج (فولدر arduino)
/// ← ملف hex بيشتغل في المحاكي (avr8js) جوه السبورة. الأخطاء بترجع برقم السطر وشرح عربي.
/// </summary>
public static class Arduino
{
    public sealed record Problem(int Line, int Col, string Kind, string Msg, string Orig);
    /// <summary>متغير عام في البرنامج (للمصحح): الاسم + العنوان في ذاكرة البيانات + الحجم بالبايت.</summary>
    public sealed record Var(string Name, int Addr, int Size);
    public sealed record Result(bool Ok, string? Hex, List<Problem> Problems, int Flash, int FlashMax, int Ram, int RamMax, string? Error, long Ms)
    {
        public List<Var>? Vars { get; init; }
        public string? Board { get; init; }
    }

    /// <summary>اللوحات المدعومة ← FQBN (أونو، نانو، ATtiny85 بنواة attiny من damellis).</summary>
    public static string Fqbn(string board) => board switch
    {
        "nano" => "arduino:avr:nano:cpu=atmega328",
        "attiny85" => "attiny:avr:ATtinyX5:cpu=attiny85,clock=internal8",
        _ => "arduino:avr:uno",
    };

    private static readonly SemaphoreSlim Gate = new(1, 1);
    public static string WorkDir => Path.Combine(Storage.AppDataDir, "arduino");

    /// <summary>فولدر الأدوات: جنب البرنامج (المثبّت)، أو (للمطورين) Releases\_tools\arduino فوق فولدر البناء.</summary>
    public static string? ToolsDir() => BundledDir("arduino", "arduino-cli.exe");

    /// <summary>فولدر مدمج مع البرنامج (arduino، scratch…): جنب البرنامج، أو (للمطورين) Releases\_tools\الاسم.</summary>
    public static string? BundledDir(string name, string marker)
    {
        string d = Path.Combine(AppContext.BaseDirectory, name);
        if (File.Exists(Path.Combine(d, marker))) return d;
        for (var p = new DirectoryInfo(AppContext.BaseDirectory); p != null; p = p.Parent)
        {
            string c = Path.Combine(p.FullName, "Releases", "_tools", name);
            if (File.Exists(Path.Combine(c, marker))) return c;
        }
        return null;
    }

    /// <summary>البرمجة بالكتل (مبنية على Scratch 3): الواجهة المجمّدة + مكتبة الوسائط.</summary>
    public static string? ScratchDir() => BundledDir("scratch", "scratch-gui.js");

    public static async Task<Result> CompileAsync(string code, CancellationToken ct = default) => await CompileAsync(code, "uno", ct);

    public static async Task<Result> CompileAsync(string code, string board, CancellationToken ct = default)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        string? tools = ToolsDir();
        if (tools == null) return Fail("أدوات ترجمة أردوينو غير موجودة بجانب البرنامج. أعد تثبيت «مسار» من أحدث إصدار.", sw);
        if (code.Length > 200_000) return Fail("البرنامج أطول من المسموح به.", sw);

        await Gate.WaitAsync(ct);
        try
        {
            string sketch = Path.Combine(WorkDir, "sketch", "masar");
            // لكل لوحة مجلد بناء (الترجمة لأونو بعد ATtiny ماتتلخبطش)
            string build = Path.Combine(WorkDir, board is "nano" or "attiny85" ? "build-" + board : "build");
            string outDir = Path.Combine(WorkDir, "out");
            Directory.CreateDirectory(sketch);
            Directory.CreateDirectory(outDir);
            string hexPath = Path.Combine(outDir, "masar.ino.hex"), elfPath = Path.Combine(outDir, "masar.ino.elf");
            if (File.Exists(hexPath)) File.Delete(hexPath);
            if (File.Exists(elfPath)) File.Delete(elfPath);
            await File.WriteAllTextAsync(Path.Combine(sketch, "masar.ino"), code, new UTF8Encoding(false), ct);

            // ترجمة سابقة لم تكتمل (سقطت أداة الترجمة، أو أُغلق البرنامج أو انقطعت الكهرباء أثناءها): ملفات البناء الجزئية
            // تجعل كل ترجمة بعدها تفشل بخطأ لا علاقة له بالكود (N-67) — تُمسح ويُبنى من جديد
            string marker = Path.Combine(WorkDir, "compiling.flag");
            if (File.Exists(marker)) CleanBuild(build);
            await File.WriteAllTextAsync(marker, "", ct);

            var env = new Dictionary<string, string>
            {
                ["ARDUINO_DIRECTORIES_DATA"] = Path.Combine(tools, "data"),
                ["ARDUINO_DIRECTORIES_USER"] = Path.Combine(tools, "user"),
                ["ARDUINO_DIRECTORIES_DOWNLOADS"] = Path.Combine(WorkDir, "downloads"),
                ["ARDUINO_BUILD_CACHE_PATH"] = Path.Combine(WorkDir, "cache"),
                ["ARDUINO_UPDATER_ENABLE_NOTIFICATION"] = "false",
                ["ARDUINO_METRICS_ENABLED"] = "false",
            };
            Task<ProcessRunner.Result> Cli()
            {
                // للفحص الآلي فقط: أول تشغيل يفشل كما تفشل أداة سقطت (لا خطأ في الكود)
                string fqbn = SmokeToolFailures > 0 && SmokeToolFailures-- > 0 ? "arduino:avr:masar-smoke-missing" : Fqbn(board);
                var args = new List<string>
                {
                    "--config-file", Path.Combine(tools, "arduino-cli.yaml"), "--no-color",
                    "compile", "--fqbn", fqbn, "--warnings", "default",
                    "--build-path", build, "--output-dir", outDir, sketch
                };
                return ProcessRunner.RunAsync(Path.Combine(tools, "arduino-cli.exe"), args, TimeSpan.FromMinutes(3), ct, workingDirectory: WorkDir, environment: env);
            }
            var r = await Cli();
            string all = r.StdErr + "\n" + r.StdOut;
            var problems = Parse(all, board);
            bool Failed() => r.ExitCode != 0 || !File.Exists(hexPath);
            // فشل بلا خطأ في كود المستخدم = الأداة نفسها تعثّرت: بناء نظيف ومحاولة ثانية قبل إبلاغ المستخدم
            if (!r.TimedOut && Failed() && problems.Count == 0)
            {
                Log.Info("arduino compile failed (tool, not the sketch) — retrying from a clean build: " + Tail(all));
                CleanBuild(build);
                if (File.Exists(hexPath)) File.Delete(hexPath);
                r = await Cli();
                all = r.StdErr + "\n" + r.StdOut;
                problems = Parse(all, board);
            }
            if (r.TimedOut) return Fail("استغرقت الترجمة وقتًا أطول من المتوقع. أعد المحاولة.", sw);   // العلامة تبقى: البناء التالي نظيف
            if (Failed())
            {
                if (problems.Count == 0)
                {
                    string last = all.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0 && !l.StartsWith("Used ", StringComparison.Ordinal)) ?? "";
                    Log.Info("arduino compile failed: " + all.Trim());
                    problems.Add(new Problem(0, 0, "error", Explain(last, out _) ?? "تعذّرت ترجمة البرنامج.", last));
                    // فشلت الأداة مرتين: العلامة تبقى، والترجمة التالية تبدأ ببناء نظيف
                }
                else TryDelete(marker);   // أخطاء في الكود: نتيجة طبيعية، والبناء سليم
                return new Result(false, null, problems, 0, 0, 0, 0, null, sw.ElapsedMilliseconds);
            }
            TryDelete(marker);
            var (flash, flashMax, ram, ramMax) = Sizes(r.StdOut);
            var vars = await GlobalsAsync(tools, elfPath, code, ct);
            return new Result(true, await File.ReadAllTextAsync(hexPath, ct), problems, flash, flashMax, ram, ramMax, null, sw.ElapsedMilliseconds) { Vars = vars, Board = board };
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Log.Error("arduino compile", ex);
            return Fail("تعذّر تشغيل أداة الترجمة: " + ex.Message, sw);
        }
        finally { Gate.Release(); }
    }

    /// <summary>
    /// المتغيرات العامة في البرنامج (للمصحح): avr-nm من أدوات avr-gcc المدمجة ← الأسماء اللي مكتوبة في كود الطالب بس
    /// (مش متغيرات النواة والمكتبات). أي فشل هنا مايوقفش الترجمة: المصحح بيشتغل من غير قيم المتغيرات.
    /// </summary>
    private static async Task<List<Var>?> GlobalsAsync(string tools, string elf, string code, CancellationToken ct)
    {
        try
        {
            if (!File.Exists(elf)) return null;
            string? nm = Directory.EnumerateFiles(Path.Combine(tools, "data"), "avr-nm.exe", SearchOption.AllDirectories).FirstOrDefault();
            if (nm == null) return null;
            var r = await ProcessRunner.RunAsync(nm, new List<string> { "-S", "-C", elf }, TimeSpan.FromSeconds(20), ct, workingDirectory: WorkDir);
            var list = new List<Var>();
            foreach (string line in r.StdOut.Split('\n'))
            {
                var m = NmRx.Match(line.Trim());
                if (!m.Success) continue;
                string name = m.Groups[4].Value;
                int addr = Convert.ToInt32(m.Groups[1].Value, 16) - 0x800000, size = Convert.ToInt32(m.Groups[2].Value, 16);
                if (addr < 0 || addr > 0x10000 || size <= 0 || size > 512 || !Regex.IsMatch(name, @"^[A-Za-z_]\w*$")) continue;
                if (!Regex.IsMatch(code, @"\b" + Regex.Escape(name) + @"\b")) continue;
                list.Add(new Var(name, addr, size));
            }
            return list.OrderBy(v => v.Addr).Take(80).ToList();
        }
        catch (Exception ex) { Log.Info("arduino nm: " + ex.Message); return null; }
    }
    private static readonly Regex NmRx = new(@"^([0-9a-fA-F]{8})\s+([0-9a-fA-F]{8})\s+([bBdD])\s+(.+)$", RegexOptions.CultureInvariant);

    private static Result Fail(string msg, System.Diagnostics.Stopwatch sw) => new(false, null, new(), 0, 0, 0, 0, msg, sw.ElapsedMilliseconds);

    /// <summary>للفحص الآلي فقط: عدد مرات تشغيل أداة الترجمة التي تفشل عمدًا (كأن الأداة سقطت).</summary>
    internal static int SmokeToolFailures;

    /// <summary>مسح مجلد البناء وذاكرته المؤقتة (ملفاتنا المولَّدة فقط، لا كود المستخدم): ما بقي ناقصًا من ترجمة لم تكتمل لا يفسد التالية.</summary>
    private static void CleanBuild(string build)
    {
        foreach (string dir in new[] { build, Path.Combine(WorkDir, "cache") })
            try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
            catch (Exception ex) { Log.Info("arduino clean: " + ex.Message); }
    }

    private static void TryDelete(string file) { try { File.Delete(file); } catch { } }

    private static string Tail(string text)
    {
        var lines = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        return string.Join(" | ", lines.Take(3)) + (lines.Count > 3 ? " …" : "");
    }

    private static readonly Regex LineRx = new(@"(?:^|[\\/])masar\.ino:(\d+):(\d+):\s*(fatal error|error|warning):\s*(.+)$", RegexOptions.Multiline | RegexOptions.CultureInvariant);
    private static readonly Regex LinkRx = new(@"undefined reference to [`'‘]([\w:]+)", RegexOptions.CultureInvariant);

    public static List<Problem> Parse(string output) => Parse(output, "uno");

    public static List<Problem> Parse(string output, string board)
    {
        var list = new List<Problem>();
        var seen = new HashSet<string>();
        foreach (Match m in LineRx.Matches(output))
        {
            string orig = Norm(m.Groups[4].Value.Trim());
            string kind = m.Groups[3].Value.StartsWith("warn", StringComparison.Ordinal) ? "warning" : "error";
            int line = int.Parse(m.Groups[1].Value), col = int.Parse(m.Groups[2].Value);
            if (!seen.Add(line + "|" + orig)) continue;
            list.Add(new Problem(line, col, kind, Explain(orig, out _) ?? (kind == "error" ? "خطأ في هذا السطر." : "تنبيه في هذا السطر."), orig));
        }
        foreach (Match m in LinkRx.Matches(output))
        {
            string fn = m.Groups[1].Value, orig = "undefined reference to " + fn;
            if (!seen.Add(orig)) continue;
            list.Add(new Problem(0, 0, "error", fn is "setup" or "loop"
                ? $"البرنامج يحتاج إلى الدالة {fn}()‏ حتى لو كانت فارغة."
                : $"الدالة «{fn}» مستخدمة لكنها غير معرّفة.", orig));
        }
        if (output.Contains("Sketch too big", StringComparison.Ordinal) || output.Contains("text section exceeds available space", StringComparison.Ordinal))
            list.Add(new Problem(0, 0, "error", board == "attiny85" ? "البرنامج أكبر من ذاكرة ATtiny85 ‏(8 كيلوبايت)." : "البرنامج أكبر من ذاكرة لوحة أردوينو (32 كيلوبايت).", "Sketch too big"));
        return list;
    }

    private static string Norm(string s) => s.Replace('‘', '\'').Replace('’', '\'').Replace('“', '"').Replace('”', '"');

    private static readonly (Regex Rx, string Ar)[] Rules =
    [
        (new(@"^'([^']+)' was not declared in this scope"), "«{1}» غير معرّف في هذا الموضع. تأكد من كتابة الاسم بالحروف نفسها (الكبيرة والصغيرة مختلفة)، أو عرّفه قبل استخدامه."),
        (new(@"^'([^']+)' does not name a type"), "«{1}» ليس نوعًا معروفًا. هل أخطأت في كتابته، أو نسيت سطر include للمكتبة؟ وقد يعني أيضًا أن أمرًا كُتب خارج الدوال."),
        (new(@"^([^:]+\.h): No such file or directory"), "المكتبة «{1}» غير موجودة. المكتبات المتاحة: Servo و LiquidCrystal و LiquidCrystal_I2C و Adafruit_LiquidCrystal و Adafruit_NeoPixel و IRremote و Keypad و Stepper و Adafruit_SSD1306 و Adafruit_GFX و DHT ومكتبات أردوينو الأساسية (EEPROM و SPI و Wire و SoftwareSerial)."),
        (new(@"^expected ';' before"), "تنقص فاصلة منقوطة «;» في نهاية أمر (غالبًا في نهاية السطر السابق)."),
        (new(@"^expected ';'"), "تنقص فاصلة منقوطة «;» في نهاية الأمر."),
        (new(@"^expected '\}' at end of input"), "ينقص قوس إغلاق «}». كل قوس «{» يحتاج إلى قوس «}» يقابله."),
        (new(@"^expected declaration before '\}' token"), "يوجد قوس إغلاق «}» زائد."),
        (new(@"^expected '\)'"), "ينقص قوس إغلاق «)»."),
        (new(@"^expected '\('"), "ينقص قوس فتح «(»."),
        (new(@"^expected '\]'"), "ينقص قوس إغلاق «]»."),
        (new(@"^expected primary-expression before '([^']+)'"), "تعبير ناقص قبل «{1}». راجع الأقواس والعمليات في هذا السطر."),
        (new(@"^expected unqualified-id before"), "صيغة غير متوقعة في هذا الموضع. راجع الأقواس والفواصل حوله."),
        (new(@"^expected initializer before"), "تعريف غير مكتمل: ربما تنقص فاصلة منقوطة، أو يوجد خطأ في كتابة اسم."),
        (new(@"^expected ',' or ';' before"), "تنقص فاصلة «,» أو فاصلة منقوطة «;» في هذا السطر."),
        (new(@"^a function-definition is not allowed here"), "لا يمكن تعريف دالة داخل دالة أخرى. غالبًا ينقص قوس إغلاق «}» قبل هذا السطر."),
        (new(@"^stray '"), "يوجد حرف غير مسموح به في الكود (ربما حرف عربي أو علامة تنصيص منسوخة من مستند). اكتب الأوامر بحروف إنجليزية، والنصوص العربية داخل علامتي تنصيص \"...\" فقط."),
        (new(@"^missing terminating "" character"), "نص غير مكتمل: تنقص علامة التنصيص «\"» في نهايته."),
        (new(@"^missing terminating ' character"), "حرف غير مكتمل: تنقص علامة «'» بعده."),
        (new(@"^redefinition of '([^']+)'"), "«{1}» معرّف أكثر من مرة."),
        (new(@"^conflicting declaration '([^']+)'"), "تعريف متعارض: «{1}» معرّف من قبل بنوع آخر."),
        (new(@"^too few arguments to function '([^']+)'"), "عدد القيم المُرسلة إلى الدالة «{1}» أقل من المطلوب."),
        (new(@"^too many arguments to function '([^']+)'"), "عدد القيم المُرسلة إلى الدالة «{1}» أكثر من المطلوب."),
        (new(@"^too few arguments"), "عدد القيم المُرسلة إلى الدالة أقل من المطلوب."),
        (new(@"^too many arguments"), "عدد القيم المُرسلة إلى الدالة أكثر من المطلوب."),
        (new(@"^no matching function for call to '([^'(]+)"), "لا توجد صيغة من «{1}» تقبل هذه القيم. راجع عدد القيم وأنواعها."),
        (new(@"^invalid conversion from '([^']+)' to '([^']+)'"), "لا يمكن تحويل قيمة من النوع «{1}» إلى النوع «{2}»."),
        (new(@"^cannot convert '([^']+)' to '([^']+)'"), "لا يمكن تحويل «{1}» إلى «{2}»."),
        (new(@"^lvalue required as left operand of assignment"), "الطرف الأيسر من «=» يجب أن يكون متغيرًا. هل تقصد المقارنة «==»؟"),
        (new(@"^suggest parentheses around assignment used as truth value"), "استُخدمت «=» داخل شرط. للمقارنة استخدم «==»."),
        (new(@"^'else' without a previous 'if'"), "«else» بدون «if» قبلها مباشرة. راجع الأقواس { } وعلامات «;» بعد الشرط."),
        (new(@"^break statement not within loop or switch"), "الأمر break يُستخدم داخل حلقة تكرار أو switch فقط."),
        (new(@"^return-statement with a value, in function returning 'void'"), "الدالة من النوع void لا تُرجع قيمة. احذف القيمة بعد return أو غيّر نوع الدالة."),
        (new(@"^control reaches end of non-void function"), "الدالة يجب أن تُرجع قيمة بالأمر return في نهايتها."),
        (new(@"^unused variable '([^']+)'"), "المتغير «{1}» معرّف لكنه غير مستخدم."),
        (new(@"^'([^']+)' is used uninitialized"), "المتغير «{1}» يُستخدم قبل إعطائه قيمة."),
        (new(@"^invalid operands of types"), "لا يمكن إجراء هذه العملية على هذين النوعين من القيم."),
        (new(@"^comparison between signed and unsigned"), "مقارنة بين عدد بإشارة وعدد بدون إشارة."),
        (new(@"^array subscript is above array bounds"), "رقم الخانة خارج حدود المصفوفة."),
        (new(@"^narrowing conversion"), "القيمة لا تتسع في هذا النوع."),
        (new(@"^integer overflow in expression"), "ناتج العملية أكبر من سعة النوع int (من ‎-32768 إلى 32767 في أونو)."),
        (new(@"^large integer implicitly truncated|overflow in conversion"), "القيمة أكبر من سعة النوع وستُقطع."),
    ];

    /// <summary>شرح عربي لرسالة المترجم (أو null لو مش معروفة).</summary>
    public static string? Explain(string msg, out bool known)
    {
        msg = Norm(msg.Trim());
        foreach (var (rx, ar) in Rules)
        {
            var m = rx.Match(msg);
            if (!m.Success) continue;
            known = true;
            string s = ar;
            for (int i = 1; i < m.Groups.Count; i++) s = s.Replace("{" + i + "}", m.Groups[i].Value.Trim());
            return s;
        }
        known = false;
        return null;
    }

    private static readonly Regex FlashRx = new(@"uses (\d+) bytes .*?Maximum is (\d+) bytes", RegexOptions.CultureInvariant);
    private static readonly Regex RamRx = new(@"Global variables use (\d+) bytes .*?Maximum is (\d+) bytes", RegexOptions.CultureInvariant);

    private static (int, int, int, int) Sizes(string stdout)
    {
        var f = FlashRx.Match(stdout);
        var r = RamRx.Match(stdout);
        static int I(Match m, int g) => m.Success ? int.Parse(m.Groups[g].Value) : 0;
        return (I(f, 1), I(f, 2), I(r, 1), I(r, 2));
    }
}
