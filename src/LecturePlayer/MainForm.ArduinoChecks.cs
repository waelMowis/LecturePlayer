using System.Text.Json;
using LecturePlayer.Data;

namespace LecturePlayer;

internal partial class MainForm
{
    private const string SmokeArduBad = "void setup() {\n  pinMode(13, OUTPUT)\n  digitalWrite(13, HIGH);\n}\nvoid loop() {\n  dlay(100);\n}\n";
    private const string SmokeArduGood = """
        // وميض + صدى للشاشة التسلسلية
        int n = 0;
        void setup() {
          pinMode(13, OUTPUT);
          Serial.begin(9600);
          Serial.println("بدأ البرنامج");
        }
        void loop() {
          digitalWrite(13, !digitalRead(13));
          Serial.print("tick ");
          Serial.println(n++);
          while (Serial.available()) { char c = Serial.read(); if (c >= 'a' && c <= 'z') c -= 32; Serial.write(c); }
          delay(200);
        }
        """;


    private const string SmokeArduLcd = """
        #include <LiquidCrystal.h>
        LiquidCrystal lcd(12, 11, 5, 4, 3, 2);
        void setup() { lcd.begin(16, 2); pinMode(7, INPUT_PULLUP); pinMode(9, OUTPUT); Serial.begin(9600); }
        void loop() {
          int v = analogRead(A0);
          analogWrite(9, v / 4);
          lcd.setCursor(0, 0); lcd.print("A0="); lcd.print(v); lcd.print("   ");
          lcd.setCursor(0, 1); lcd.print(digitalRead(7) ? "UP  " : "DOWN");
          Serial.println(v);
          delay(100);
        }
        """;
    private const string SmokeArduLedNoRes = "void setup() { pinMode(5, OUTPUT); pinMode(6, OUTPUT); digitalWrite(5, HIGH); }\nvoid loop() { }\n";
    private const string SmokeArduServo = """
        #include <Servo.h>
        Servo s;
        void setup() { s.attach(9); pinMode(12, OUTPUT); Serial.begin(9600); }
        void loop() {
          digitalWrite(12, LOW); delayMicroseconds(2); digitalWrite(12, HIGH); delayMicroseconds(10); digitalWrite(12, LOW);
          long cm = pulseIn(11, HIGH, 30000) / 58;
          s.write(constrain(cm, 0, 180));
          tone(8, 1000, 60);
          Serial.print("D="); Serial.println(cm);
          delay(150);
        }
        """;
    private const string SmokeArduSensors = """
        const float BETA = 3950;
        void setup() { pinMode(7, INPUT); pinMode(4, INPUT); Serial.begin(9600); }
        void loop() {
          int l = analogRead(A0), t = analogRead(A1);
          float c = 1 / (log(1 / (1023. / t - 1)) / BETA + 1.0 / 298.15) - 273.15;
          analogWrite(3, digitalRead(7) ? 255 : 0);
          analogWrite(5, digitalRead(4) ? 255 : 0);
          analogWrite(6, 0);
          Serial.print("L="); Serial.print(l); Serial.print(" T="); Serial.print(c, 0);
          Serial.print(" M="); Serial.print(digitalRead(7)); Serial.print(" S="); Serial.println(digitalRead(4));
          delay(100);
        }
        """;

    /// <summary>
    /// محاكي أردوينو (المرحلة الأولى): الأدوات جنب البرنامج ← ترجمة كود فيه أخطاء (أرقام السطور + شرح عربي) ←
    /// ترجمة كود سليم ← المحاكي نفسه (لمبة 13 + الشاشة التسلسلية بالعربي) ← التشغيل من النافذة + إرسال نص للوحة.
    /// كله من غير نت.
    /// </summary>
    private void RunArduinoChecks(Func<string, string> Js, Func<Func<bool>, int, bool> Until)
    {
        static void Check(bool ok, string what) { if (!ok) Console.WriteLine("SOFTFAIL " + "arduino: " + what); }
        Check(Arduino.ToolsDir() != null, "toolchain next to the app");
        Check(Arduino.Explain("'dlay' was not declared in this scope", out bool known)?.Contains("dlay") == true && known, "explain");

        Js("localStorage.setItem('masar.ardu.full','0');'ok'");
        Js("window.__ard=null;masar.sciTest().Sci.ardu.open({code:" + JsonSerializer.Serialize(SmokeArduGood) + "}).then(()=>window.__ard='ok',e=>window.__ard=String(e.message));'ok'");
        Check(Until(() => Js("String(window.__ard)") != "null", 15_000), "window opened");
        Check(Js("String(window.__ard)+':'+!!document.querySelector('.ard-win wokwi-arduino-uno')+':'+!!document.querySelector('.ard-win .cm-editor')+':'+(masar.sciTest().Sci.ardu.editor.value.split('\\n').length>10)") == "ok:true:true:true", "window: " + Js("String(window.__ard)"));

        // ملء الشاشة: الزر يكبّر البرنامج كله ويرجعه
        bool full0 = _fullscreen;
        Js("document.querySelector('.ard-win .ard-full').click();'ok'");
        Check(Until(() => _fullscreen != full0, 5000), "fullscreen on");
        Js("document.querySelector('.ard-win .ard-full').click();'ok'");
        Check(Until(() => _fullscreen == full0, 5000), "fullscreen off");

        // كود فيه أخطاء
        Js("window.__arc=null;masar.sciTest().Sci.ardu.compile(" + JsonSerializer.Serialize(SmokeArduBad) + ").then(r=>window.__arc=r);'ok'");
        Check(Until(() => Js("String(!!window.__arc)") == "true", 300_000), "compile (errors) finished");
        string bad = Js("(()=>{const r=window.__arc;const L=r.problems.filter(p=>p.kind==='error').map(p=>p.line);return r.ok+'|'+(L.includes(6)&&(L.includes(2)||L.includes(3)))+'|'+r.problems.every(p=>/[ء-ي]/.test(p.msg))})()");
        Console.WriteLine("SMOKE arduino errors: " + Js("JSON.stringify(window.__arc.problems.map(p=>p.line+':'+p.orig))") + " in " + Js("String(window.__arc.ms)") + " ms");
        Check(bad == "false|true|true", "errors: " + bad + " " + Js("JSON.stringify(window.__arc)"));

        // كود سليم ← hex ← المحاكي مباشرة (1.6 ثانية من زمن اللوحة)
        Js("window.__arc=null;masar.sciTest().Sci.ardu.compile(" + JsonSerializer.Serialize(SmokeArduGood) + ").then(r=>window.__arc=r);'ok'");
        Check(Until(() => Js("String(!!window.__arc)") == "true", 300_000), "compile (good) finished");
        Check(Js("(()=>{const r=window.__arc;return r.ok+'|'+(r.hex.length>500)+'|'+(r.flash>500&&r.flashMax===32256)})()") == "true|true|true", "compile: " + Js("JSON.stringify(window.__arc).slice(0,400)"));
        Console.WriteLine("SMOKE arduino compile: " + Js("String(window.__arc.ms)") + " ms, " + Js("String(window.__arc.flash)") + " bytes");
        string sim = Js("""
            (()=>{const A=masar.sciTest().Sci.ardu,u=new A.Uno(window.__arc.hex);let t=0,b=[];u.watchers.add(p=>{if(p===13)t++});u.onSerial=x=>b.push(x);
            const t0=performance.now();u.runFor(1600);const ms=performance.now()-t0;const s=new TextDecoder().decode(new Uint8Array(b));
            window.__arsim={t,s,ms:Math.round(ms)};return (t>=6)+'|'+s.includes('بدأ البرنامج')+'|'+s.includes('tick 5')})()
            """);
        Console.WriteLine("SMOKE arduino sim: " + Js("JSON.stringify(window.__arsim)"));
        Check(sim == "true|true|true", "simulator: " + sim);

        // التشغيل من النافذة: زر «تشغيل» ← اللوحة شغالة ← الشاشة التسلسلية ← إرسال نص
        Js("document.querySelector('.ard-win .sci-win-act .pri').click();'ok'");
        Check(Until(() => Js("String(document.querySelector('.ard-ser').textContent.includes('tick 3'))") == "true", 120_000), "serial monitor shows output: " + Js("document.querySelector('.ard-ser').textContent.slice(0,200)"));
        Js("(()=>{const i=document.querySelector('.ard-sin');i.value='masar';i.dispatchEvent(new KeyboardEvent('keydown',{key:'Enter'}));return 'ok'})()");
        Check(Until(() => Js("String(document.querySelector('.ard-ser').textContent.includes('MASAR'))") == "true", 10_000), "serial input echoed");
        Check(Js("String(masar.sciTest().Sci.ardu.toggles>=4)") == "true", "LED 13 toggles in the window");
        Check(Js("String(document.querySelector('.ard-ser').textContent.includes('بدأ البرنامج'))") == "true", "arabic serial");
        Console.WriteLine("SMOKE arduino speed: " + Js("String(masar.sciTest().Sci.ardu.uno.speed)"));
        SaveSmokeShot(this, "arduino-sim");

        // عرض الأخطاء في النافذة
        Js("(()=>{const A=masar.sciTest().Sci.ardu;A.stop(true);A.ui.ta.value=" + JsonSerializer.Serialize(SmokeArduBad) + ";A.ui.ta.dispatchEvent(new Event('input'));A.run();return 'ok'})()");
        Check(Until(() => Js("String(document.querySelectorAll('.ard-prob.err').length>=2&&document.querySelectorAll('.cm-lint-marker-error').length>=1)") == "true", 120_000), "errors shown in window");
        SaveSmokeShot(this, "arduino-errors");
        Js("masar.sciTest().Sci.apps.close();'ok'");
        Check(Until(() => Js("String(!document.querySelector('.ard-win'))") == "true", 3000), "window closed");
        Console.WriteLine("SMOKE arduino: ok");
        AuditSoft("N-67", "أردوينو: سقوط أداة الترجمة أو ترجمة لم تكتمل لا يفسد ما بعده (بناء نظيف ومحاولة ثانية)، وخطأ الكود العادي لا يمسح البناء", () =>
        {
            Arduino.Result Compile(string code)
            {
                var t = Task.Run(() => Arduino.CompileAsync(code));
                if (!Until(() => t.IsCompleted, 300_000)) throw new Exception("الترجمة لم تنتهِ");
                return t.Result;
            }
            string build = Path.Combine(Arduino.WorkDir, "build"), sentinel = Path.Combine(build, "masar-sentinel.txt"), marker = Path.Combine(Arduino.WorkDir, "compiling.flag");
            try
            {
                var r0 = Compile(SmokeArduServo);
                if (!r0.Ok) return "ترجمة الأساس فشلت: " + string.Join(" | ", r0.Problems.Select(p => p.Orig));
                if (File.Exists(marker)) return "علامة «ترجمة جارية» بقيت بعد ترجمة ناجحة";
                // 1) الأداة تفشل مرة (كأنها سقطت): المحاولة الثانية من بناء نظيف تنجح، والمستخدم لا يرى خطأ
                File.WriteAllText(sentinel, "x");
                Arduino.SmokeToolFailures = 1;
                var r1 = Compile(SmokeArduServo);
                if (Arduino.SmokeToolFailures != 0) return "الفشل المتعمَّد لم يُستهلك (الفحص لا يقيس)";
                if (!r1.Ok) return "فشل الأداة مرة واحدة وصل إلى المستخدم: " + string.Join(" | ", r1.Problems.Select(p => p.Orig));
                if (File.Exists(sentinel)) return "مجلد البناء لم يُمسح قبل المحاولة الثانية";
                if (File.Exists(marker)) return "العلامة بقيت بعد نجاح المحاولة الثانية";
                // 2) ترجمة سابقة لم تكتمل (العلامة موجودة عند البدء): البناء يُمسح أولًا
                File.WriteAllText(sentinel, "x"); File.WriteAllText(marker, "");
                var r2 = Compile(SmokeArduServo);
                if (!r2.Ok || File.Exists(sentinel) || File.Exists(marker)) return $"بعد ترجمة لم تكتمل: ok={r2.Ok} sentinel={File.Exists(sentinel)} marker={File.Exists(marker)}";
                // 3) خطأ في كود المستخدم: نتيجة طبيعية — لا مسح للبناء ولا علامة باقية
                File.WriteAllText(sentinel, "x");
                var r3 = Compile(SmokeArduBad);
                if (r3.Ok || r3.Problems.Count == 0) return "كود فيه أخطاء لم يُبلَّغ بأخطائه";
                if (!File.Exists(sentinel)) return "خطأ كود عادي مسح مجلد البناء (إبطاء بلا داعٍ)";
                if (File.Exists(marker)) return "العلامة بقيت بعد خطأ كود عادي";
                // 4) الأداة تفشل مرتين: يُبلَّغ بالفشل، والعلامة تبقى ليبدأ التالي نظيفًا — ثم التالي ينجح
                Arduino.SmokeToolFailures = 2;
                var r4 = Compile(SmokeArduServo);
                if (r4.Ok || !File.Exists(marker)) return $"بعد فشلين: ok={r4.Ok} marker={File.Exists(marker)}";
                var r5 = Compile(SmokeArduServo);
                return r5.Ok && !File.Exists(marker) ? null : "الترجمة بعد فشلين لم تتعافَ";
            }
            finally { Arduino.SmokeToolFailures = 0; try { File.Delete(sentinel); } catch { } }
        });
        RunArduinoCircuitChecks(Js, Until);
    }

    /// <summary>
    /// محاكي أردوينو (المرحلة الثانية): محرر الدوائر — لوحة توصيل بشبكاتها، ليد بمقاومة، زر، مقاومة متغيرة، شاشة LCD،
    /// سيرفو، جرس، حساس مسافة، حساسات الضوء والحرارة والحركة، مفتاح انزلاقي، ليد RGB — والتحذيرات.
    /// </summary>
    private void RunArduinoCircuitChecks(Func<string, string> Js, Func<Func<bool>, int, bool> Until)
    {
        static void Check(bool ok, string what) { if (!ok) Console.WriteLine("SOFTFAIL " + "arduino circuit: " + what); }
        // كود + دائرة ← ترجمة ← تشغيل ← انتظار أول سطر على الشاشة التسلسلية
        void Run(string code, string circuitJs, string what)
        {
            Js("window.__arr=null;(async()=>{try{const A=masar.sciTest().Sci.ardu;A.stop(true);await A.open({code:" + JsonSerializer.Serialize(code) + ",circuit:{parts:[{id:'uno',type:'uno',x:0,y:0}],wires:[]}});" +
               "const C=A.circuit,W=(a,b)=>C.wires.push({id:'w'+(++C.seq),a:{p:a.split(':')[0],pin:a.split(':')[1]},b:{p:b.split(':')[0],pin:b.split(':')[1]},pts:[],color:'#1971c2'});" +
               circuitJs + ";C.changed(false);C.fit();for(let k=0;k<3;k++){await A.run();if(A.uno?.running)break;await new Promise(r=>setTimeout(r,2500));}window.__arr=A.uno?.running?'ok':'not running: '+document.querySelector('.sci-win-msg').textContent+' '+JSON.stringify(((A.last&&A.last.problems)||[]).map(p=>p.line+':'+p.orig))}catch(e){window.__arr='err: '+e.message}})();'ok'");
            Check(Until(() => Js("String(window.__arr)") != "null", 240_000), what + ": started");
            Check(Js("String(window.__arr)") == "ok", what + ": " + Js("String(window.__arr)"));
            Check(Until(() => Js("String(document.querySelector('.ard-ser').textContent.split('\\n').length>2)") == "true", 60_000), what + ": serial output");
        }
        string Last() => Js("(()=>{const l=document.querySelector('.ard-ser').textContent.trim().split('\\n');return l[l.length-1].trim()})()");
        string Lcd() => Js("String.fromCharCode(...masar.sciTest().Sci.ardu.circuit.parts.get('lcd1').w.characters)");

        // 1) لوحة توصيل + ليد بمقاومة (PWM من المقاومة المتغيرة) + زر + LCD
        Run(SmokeArduLcd, """
            await C.addPart('breadboard',{id:'bb1',x:-20,y:250},true);await C.addPart('resistor',{id:'r1',x:0,y:0},true);await C.addPart('led',{id:'led1',x:0,y:0,props:{color:'green'}},true);
            await C.addPart('potentiometer',{id:'pot1',x:330,y:120},true);await C.addPart('pushbutton',{id:'btn1',x:330,y:20},true);await C.addPart('lcd1602',{id:'lcd1',x:-40,y:-190},true);
            C.topology();C.moveTo('r1','1',...C.holeAt('bb1','c5'));C.moveTo('led1','A',...C.holeAt('bb1','e11'));
            W('uno:9','bb1:a5');W('uno:GND.1','bb1:a10');
            W('pot1:SIG','uno:A0');W('pot1:VCC','uno:5V');W('pot1:GND','uno:GND.2');W('btn1:1.l','uno:7');W('btn1:2.r','uno:GND.3');
            W('lcd1:VSS','uno:GND.2');W('lcd1:VDD','uno:5V');W('lcd1:RW','uno:GND.2');W('lcd1:RS','uno:12');W('lcd1:E','uno:11');W('lcd1:D4','uno:5');W('lcd1:D5','uno:4');W('lcd1:D6','uno:3');W('lcd1:D7','uno:2')
            """, "lcd circuit");
        Check(Js("[...masar.sciTest().Sci.ardu.circuit.topo.plugged].filter(n=>/^(r1|led1):/.test(n)).sort().join(',')") == "led1:A,led1:C,r1:1,r1:2", "parts plugged into breadboard: " + Js("[...masar.sciTest().Sci.ardu.circuit.topo.plugged].join(',')"));
        Check(Until(() => Lcd().StartsWith("A0=512") && Lcd().Substring(16).StartsWith("UP"), 20_000), "lcd shows A0=512 / UP: [" + Lcd() + "]");
        string led = Js("String(masar.sciTest().Sci.ardu.circuit.parts.get('led1').w.brightness)");
        Check(double.TryParse(led, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double b1) && b1 > 0.4 && b1 < 0.85, "led dimmed by PWM: " + led);
        Check(Js("String(masar.sciTest().Sci.ardu.circuit.warn.length)") == "0", "no warnings: " + Js("JSON.stringify(masar.sciTest().Sci.ardu.circuit.warn)"));
        Js("masar.sciTest().Sci.ardu.circuit.parts.get('btn1').w.dispatchEvent(new Event('button-press'));'ok'");
        Check(Until(() => Lcd().Substring(16).StartsWith("DOWN"), 10_000), "button pressed → DOWN: [" + Lcd() + "]");
        Js("masar.sciTest().Sci.ardu.circuit.parts.get('btn1').w.dispatchEvent(new Event('button-release'));(()=>{const p=masar.sciTest().Sci.ardu.circuit.parts.get('pot1');p.w.value=1023;p.w.dispatchEvent(new InputEvent('input'));return 'ok'})()");
        Check(Until(() => Lcd().StartsWith("A0=1023") && Js("String(masar.sciTest().Sci.ardu.circuit.parts.get('led1').w.brightness>0.95)") == "true", 10_000), "pot → 1023: [" + Lcd() + "]");
        SaveSmokeShot(this, "arduino-circuit");

        // 2) سيرفو + جرس + حساس مسافة
        Run(SmokeArduServo, """
            await C.addPart('servo',{id:'sv1',x:330,y:20},true);await C.addPart('buzzer',{id:'bz1',x:330,y:150},true);await C.addPart('hc-sr04',{id:'us1',x:-20,y:-150},true);
            W('sv1:GND','uno:GND.1');W('sv1:V+','uno:5V');W('sv1:PWM','uno:9');W('bz1:2','uno:8');W('bz1:1','uno:GND.3');
            W('us1:VCC','uno:5V');W('us1:GND','uno:GND.2');W('us1:TRIG','uno:12');W('us1:ECHO','uno:11');C.setCtl('us1',120)
            """, "servo circuit");
        Check(Until(() => Last().StartsWith("D=11") || Last().StartsWith("D=12"), 20_000), "distance 120 cm: " + Last());
        Check(Until(() => Js("String(Math.abs(masar.sciTest().Sci.ardu.circuit.parts.get('sv1').w.angle-120)<4)") == "true", 10_000), "servo at 120°: " + Js("String(masar.sciTest().Sci.ardu.circuit.parts.get('sv1').w.angle)"));
        Check(Until(() => Js("String(masar.sciTest().Sci.ardu.circuit.parts.get('bz1').w.hasSignal)") == "true", 10_000), "buzzer sounds");
        Js("masar.sciTest().Sci.ardu.circuit.setCtl('us1',40);'ok'");
        Check(Until(() => Last() is "D=39" or "D=40" or "D=41", 10_000), "distance 40 cm: " + Last());

        // 3) حساسات + مفتاح + RGB بمقاومات (المحاكاة الكهربائية: من غير مقاومة الليد بيحترق)
        Run(SmokeArduSensors, """
            await C.addPart('photoresistor-sensor',{id:'ldr1',x:-200,y:-90},true);await C.addPart('ntc-temperature-sensor',{id:'ntc1',x:-200,y:20},true);
            await C.addPart('pir-motion-sensor',{id:'pir1',x:330,y:-60},true);await C.addPart('slide-switch',{id:'sw1',x:330,y:80},true);await C.addPart('rgb-led',{id:'rgb1',x:330,y:170},true);
            W('ldr1:VCC','uno:5V');W('ldr1:GND','uno:GND.2');W('ldr1:AO','uno:A0');W('ntc1:VCC','uno:5V');W('ntc1:GND','uno:GND.2');W('ntc1:OUT','uno:A1');
            W('pir1:VCC','uno:5V');W('pir1:GND','uno:GND.1');W('pir1:OUT','uno:7');W('sw1:1','uno:GND.1');W('sw1:2','uno:4');W('sw1:3','uno:5V');
            await C.addPart('resistor',{id:'ra',x:250,y:200},true);await C.addPart('resistor',{id:'rb',x:250,y:230},true);await C.addPart('resistor',{id:'rc',x:250,y:260},true);
            W('uno:3','ra:1');W('ra:2','rgb1:R');W('uno:5','rb:1');W('rb:2','rgb1:G');W('uno:6','rc:1');W('rc:2','rgb1:B');W('rgb1:COM','uno:GND.3');C.setCtl('ntc1',40);C.setCtl('ldr1',20)
            """, "sensors circuit");
        // القراءة بعد ما الإضاءة (20 لوكس) تثبت — أول سطر ممكن يكون قبلها (كان بيطلع 7 أحيانًا)
        static int LdrOf(string line) => int.TryParse(System.Text.RegularExpressions.Regex.Match(line, @"L=(\d+)").Groups[1].Value, out var v) ? v : -1;
        Check(Until(() => Last().Contains("T=40") && Last().EndsWith("M=0 S=0") && LdrOf(Last()) > 200, 20_000), "temp 40 / no motion / switch off / dark: " + Last());
        int L1 = LdrOf(Last());
        Js("(()=>{const C=masar.sciTest().Sci.ardu.circuit;C.setCtl('ldr1',800);C.motion('pir1');const s=C.parts.get('sw1');s.w.value=1;s.w.dispatchEvent(new InputEvent('input'));return 'ok'})()");
        Check(Until(() => Last().EndsWith("M=1 S=1") && LdrOf(Last()) is >= 0 and var l && l < L1 - 200, 10_000), "motion + switch on + light: " + Last());
        int L2 = LdrOf(Last());
        Check(L2 < L1 - 200, $"more light → lower LDR reading ({L1} → {L2})");
        Check(Until(() => Js("(()=>{const w=masar.sciTest().Sci.ardu.circuit.parts.get('rgb1').w;return w.ledRed>0.9&&w.ledGreen>0.9&&w.ledBlue<0.1})()") == "true", 5000), "rgb red+green");
        SaveSmokeShot(this, "arduino-sensors");

        // التحذير: ليد بدون مقاومة
        Js("(async()=>{const A=masar.sciTest().Sci.ardu;A.stop(true);await A.open({code:" + JsonSerializer.Serialize(SmokeArduLedNoRes) + ",circuit:{parts:[{id:'uno',type:'uno',x:0,y:0}],wires:[]}});const C=A.circuit;await C.addPart('led',{id:'led9',x:0,y:0},true);C.topology();C.moveTo('led9','A',...C.holeAt('uno','5'));C.changed(false);await A.run()})();'ok'");
        Check(Until(() => Js("String(masar.sciTest().Sci.ardu.circuit.warn.some(w=>w.includes('مقاومة')))") == "true", 240_000), "warning: LED without resistor: " + Js("JSON.stringify(masar.sciTest().Sci.ardu.circuit.warn)"));
        Js("masar.sciTest().Sci.ardu.stop(true);masar.sciTest().Sci.apps.close();'ok'");
        Console.WriteLine("SMOKE arduino circuit: ok");
        RunArduinoBlocksChecks(Js, Until);
    }

    /// <summary>
    /// محاكي أردوينو (المرحلة الثالثة): البرمجة بالكتل العربية — برنامج بمتغير وشرط وقراءة تناظرية وطباعة ←
    /// الكود المولَّد ← ترجمة حقيقية ← تشغيل مع مقاومة متغيرة.
    /// </summary>
    private void RunArduinoBlocksChecks(Func<string, string> Js, Func<Func<bool>, int, bool> Until)
    {
        static void Check(bool ok, string what) { if (!ok) Console.WriteLine("SOFTFAIL " + "arduino blocks: " + what); }
        Js("""
            window.__abl=null;(async()=>{try{const A=masar.sciTest().Sci.ardu;
            await A.open({code:'// x',mode:'blocks',circuit:{parts:[{id:'uno',type:'uno',x:0,y:0},{id:'pot1',type:'potentiometer',x:330,y:120}],wires:[{a:'pot1:SIG',b:'uno:A0'},{a:'pot1:VCC',b:'uno:5V'},{a:'pot1:GND',b:'uno:GND.2'}]}});
            const B=window.Blockly,ws=A.blocks.ws;ws.clear();
            const v=ws.getVariableMap().createVariable('قراءة');const V={id:v.getId()};
            B.serialization.blocks.append({type:'ard_program',x:20,y:20,inputs:{
              SETUP:{block:{type:'ard_serial_begin',fields:{BAUD:'9600'},next:{block:{type:'ard_pin_mode',fields:{PIN:'13',MODE:'OUTPUT'}}}}},
              LOOP:{block:{type:'variables_set',fields:{VAR:V},inputs:{VALUE:{block:{type:'ard_analog_read',fields:{PIN:'A0'}}}},
                next:{block:{type:'controls_if',extraState:{hasElse:true},inputs:{
                  IF0:{block:{type:'logic_compare',fields:{OP:'GT'},inputs:{A:{block:{type:'variables_get',fields:{VAR:V}}},B:{block:{type:'math_number',fields:{NUM:500}}}}}},
                  DO0:{block:{type:'ard_digital_write',fields:{PIN:'13',VAL:'HIGH'}}},ELSE:{block:{type:'ard_digital_write',fields:{PIN:'13',VAL:'LOW'}}}},
                next:{block:{type:'ard_serial_print',fields:{NL:'println'},inputs:{V:{block:{type:'variables_get',fields:{VAR:V}}}},
                next:{block:{type:'ard_delay',inputs:{MS:{block:{type:'math_number',fields:{NUM:100}}}}}}}}}}}}}},ws);
            await new Promise(r=>setTimeout(r,300));
            const code=A.blocks.code();
            window.__abl={code,cats:document.querySelectorAll('.ard-blk .blocklyToolboxCategory, .ard-blk .blocklyTreeRow').length,preview:document.querySelector('.ard-blkcode').textContent.trim()===code.trim()};
            }catch(e){window.__abl={err:String(e&&e.message||e)}}})();'ok'
            """);
        Check(Until(() => Js("String(!!window.__abl)") == "true", 20_000), "blocks workspace ready");
        string code = Js("String(window.__abl.code||window.__abl.err)");
        Console.WriteLine("SMOKE arduino blocks code: " + code.Replace("\n", " | "));
        Check(code.Contains("Serial.begin(9600);") && code.Contains("= analogRead(A0);") && System.Text.RegularExpressions.Regex.IsMatch(code, @"if \(\w+ > 500\) \{") && code.Contains("digitalWrite(13, LOW);") && code.Contains("Serial.println("), "generated code: " + code);
        Check(Js("String(window.__abl.cats===13&&window.__abl.preview)") == "true", "toolbox + preview: " + Js("JSON.stringify(window.__abl)"));
        SaveSmokeShot(this, "arduino-blocks");
        Js("window.__abr=null;masar.sciTest().Sci.ardu.run().then(()=>window.__abr=String(masar.sciTest().Sci.ardu.uno?.running));'ok'");
        Check(Until(() => Js("String(window.__abr)") != "null", 240_000) && Js("String(window.__abr)") == "true", "blocks program compiled and running: " + Js("document.querySelector('.sci-win-msg').textContent"));
        string Last() => Js("(()=>{const l=document.querySelector('.ard-ser').textContent.trim().split('\\n');return l[l.length-1].trim()})()");
        Check(Until(() => Last() == "512" && Js("String(masar.sciTest().Sci.ardu.ui.board.led13)") == "true", 20_000), "pot 512 → LED on: " + Last());
        Js("(()=>{const p=masar.sciTest().Sci.ardu.circuit.parts.get('pot1');p.w.value=100;p.w.dispatchEvent(new InputEvent('input'));return 'ok'})()");
        Check(Until(() => Last() == "100" && Js("String(masar.sciTest().Sci.ardu.ui.board.led13)") == "false", 10_000), "pot 100 → LED off: " + Last());
        Js("masar.sciTest().Sci.ardu.stop(true);masar.sciTest().Sci.ardu.setMode('code');masar.sciTest().Sci.apps.close();'ok'");
        Console.WriteLine("SMOKE arduino blocks: ok");
        RunArduinoProjectChecks(Js, Until);
    }

    /// <summary>
    /// محاكي أردوينو (المرحلة الرابعة): تبويب «حاسب» في الأدوات العلمية + المشاريع العشرة (كلها بتترجم) ←
    /// إشارة المرور تشتغل ← «التقط إلى السبورة» (صورة + المشروع) ← النقر المزدوج يفتح المشروع نفسه.
    /// </summary>
    private void RunArduinoProjectChecks(Func<string, string> Js, Func<Func<bool>, int, bool> Until)
    {
        static void Check(bool ok, string what) { if (!ok) Console.WriteLine("SOFTFAIL " + "arduino projects: " + what); }
        Js("masar.sciTest().Sci.open('comp'); 'ok'");
        Check(Until(() => Js("document.querySelectorAll('.sci-panel .sci-tile[data-ardu]').length+':'+document.querySelectorAll('.sci-panel .sci-tile[data-project]').length") == "2:"+Js("String(masar.sciTest().Sci.ardu.PROJECTS.length)"), 5000), "comp tab tiles: " + Js("document.querySelectorAll('.sci-panel .sci-tile').length"));
        SaveSmokeShot(this, "arduino-tab");

        // كل المشاريع بتترجم
        Js("""
            window.__apc=null;(async()=>{const A=masar.sciTest().Sci.ardu,r=[];
            for(const p of A.PROJECTS){const mc=((p.c&&p.c.parts)||[]).find(x=>x.type==='attiny85'||x.type==='nano'),list=[[p.id,p.code,mc?mc.type:'uno'],...Object.entries(p.codes||{}).map(([k,v])=>[p.id+'/'+k,v.code||v,'uno'])];
            for(const [id,code,board] of list){if(!String(code||'').trim())continue;const c=await A.compile(code,board);r.push(id+':'+(c.ok?'ok':(c.error||c.problems.map(x=>x.line+' '+x.orig).join('; '))))}}
            window.__apc=r.join(' | ')})();'ok'
            """);
        Check(Until(() => Js("String(window.__apc)") != "null", 300_000), "projects compiled");
        string all = Js("String(window.__apc)");
        Console.WriteLine("SMOKE arduino projects: " + all);
        Check(all.Split(" | ").All(x => x.EndsWith(":ok")), "all projects compile: " + all);

        // إشارة المرور: الدائرة على لوحة التوصيل + التشغيل
        Js("document.querySelector('.sci-tile[data-project=\"traffic\"]').click();'ok'");
        Check(Until(() => Js("String(!!document.querySelector('.ard-win')&&masar.sciTest().Sci.ardu.circuit?.parts.size===8)") == "true", 15_000), "traffic project opened");
        string nets = Js("""
            (()=>{const C=masar.sciTest().Sci.ardu.circuit,t=C.topo,F=(id,pin)=>t.uf.find(C.node(id,pin));
            return [1,2,3].map(i=>[F('r'+i,'2')===F('led'+i,'A'),F('led'+i,'C')===F('uno','GND.2'),F('r'+i,'1')===F('uno',['10','9','8'][i-1])].join(',')).join(' ')})()
            """);
        Check(nets == "true,true,true true,true,true true,true,true", "traffic nets: " + nets);
        Js("window.__apr=null;masar.sciTest().Sci.ardu.run().then(()=>window.__apr=String(masar.sciTest().Sci.ardu.uno?.running));'ok'");
        Check(Until(() => Js("String(window.__apr)") == "true", 240_000), "traffic running: " + Js("document.querySelector('.sci-win-msg').textContent"));
        Check(Until(() => Js("(()=>{const C=masar.sciTest().Sci.ardu.circuit;return [1,2,3].map(i=>C.parts.get('led'+i).w.value?1:0).join('')})()") == "100" && Js("String(document.querySelector('.ard-ser').textContent.includes('قف'))") == "true", 20_000), "red light first");
        Check(Until(() => Js("(()=>{const C=masar.sciTest().Sci.ardu.circuit;return [1,2,3].map(i=>C.parts.get('led'+i).w.value?1:0).join('')})()") == "001", 20_000), "then green");
        SaveSmokeShot(this, "arduino-traffic");

        // التقط إلى السبورة ← عنصر فيه الصورة والمشروع ← النقر المزدوج يفتحه
        Js("""
            window.__acp=null;(async()=>{const S=masar.sciTest().Sci,I=masar.inkTest().Ink,n0=I.count();
            await S.ardu.capture();await new Promise(r=>setTimeout(r,1500));
            const key=S.board.curPage().id,it=I.doc.items(key).filter(i=>i.sci&&i.sci.app==='arduino').at(-1);
            window.__sci.ids.push(it.id);
            window.__acp={n:I.count()-n0,closed:!document.querySelector('.ard-win'),svg:it.img.startsWith('data:image/svg+xml'),title:it.sci.title,parts:it.sci.circuit.parts.length,code:it.sci.code.includes('light(RED'),w:it.w>300};
            S.editItem({key},it);await new Promise(r=>setTimeout(r,1200));
            window.__acp.reopen=!!document.querySelector('.ard-win')&&S.ardu.circuit.parts.size===8&&S.ardu.ui.ta.value.includes('light(RED')&&document.querySelector('.ard-win .sci-win-act').textContent.includes('حدّث')})();'ok'
            """);
        Check(Until(() => Js("String(!!window.__acp&&'reopen' in window.__acp)") == "true", 20_000), "capture finished");
        Check(Js("JSON.stringify(window.__acp)") == "{\"n\":1,\"closed\":true,\"svg\":true,\"title\":\"إشارة المرور\",\"parts\":8,\"code\":true,\"w\":true,\"reopen\":true}", "capture/reopen: " + Js("JSON.stringify(window.__acp)"));
        SaveSmokeShot(this, "arduino-reopen");
        Js("masar.sciTest().Sci.apps.close();'ok'");
        Console.WriteLine("SMOKE arduino projects: ok");
        RunScratchChecks(Js, Until);
    }

    /// <summary>
    /// البرمجة بالكتل (مبنية على Scratch 3) — المرحلة الخامسة: النسخة المجمّدة بتفتح بالعربي من غير نت،
    /// بشخصية «مسار» بدل القطة، والمكتبة من الجهاز ومن غير العلامات التجارية، والصفحة ممنوعة من الإنترنت،
    /// و«التقط إلى السبورة» بيحفظ المشروع والنقر المزدوج بيفتحه.
    /// </summary>
    private void RunScratchChecks(Func<string, string> Js, Func<Func<bool>, int, bool> Until)
    {
        static void Check(bool ok, string what) { if (!ok) Console.WriteLine("SOFTFAIL " + "scratch: " + what); }
        Check(Arduino.ScratchDir() != null, "scratch folder next to the app");
        Js("masar.sciTest().Sci.open('comp');window.__scr=null;document.querySelector('.sci-tile[data-scratch]').click();'ok'");
        Check(Until(() => Js("String(!!masar.sciTest().Sci.scratch.api)") == "true", 120_000), "scratch loaded: " + Js("document.querySelector('.sci-win-msg')?.textContent||''"));
        Js("""
            window.__scr=null;(async()=>{try{const S=masar.sciTest().Sci,api=S.scratch.api,w=S.scratch.frame.contentWindow,d=w.document,vm=api.vm;
            const sp=vm.runtime.targets.find(t=>!t.isStage);const svg=new TextDecoder().decode(sp.getCostumes()[0].asset.data);
            const ok=async u=>{try{return (await w.fetch(u)).ok}catch(e){return false}};
            let net='blocked';try{await w.fetch('https://example.com/');net='open'}catch(e){}
            const r={title:document.querySelector('.sci-win-h b').textContent.includes('مبنية على Scratch 3'),lang:d.documentElement.lang,rtl:!!d.querySelector('[dir=rtl]'),
              costumes:sp.getCostumes().length,character:svg.includes('#4dabf7'),
              backdrop:await ok('assets/67e0db3305b3c8bac3a363b1c428892e.png'),sprite:await ok('assets/809d9b47347a6af2860e7a3a35bce057.svg'),cat:await ok('assets/bcf454acf82e4504149f7ffe07081dbc.svg'),
              net,tutorials:w.getComputedStyle(d.querySelector('.tutorials-button')||d.body).display};
            d.querySelector('[class*="sprite-selector_add-button"] [class*="action-menu_button"]').click();
            await new Promise(r=>setTimeout(r,2500));
            const names=[...d.querySelectorAll('[class*="library-item_library-item-name"]')].map(e=>e.textContent.trim());
            const imgs=[...d.querySelectorAll('[class*="library-item_library-item-image"]')];
            await new Promise(r=>setTimeout(r,2500));
            r.library=names.length;r.marks=names.filter(n=>/^(Cat|Cat 2|Cat Flying|Gobo|Pico|Pico Walking|Nano|Tera|Giga|Giga Walking)$/.test(n)).join(',');
            r.thumbs=imgs.filter(i=>i.complete&&i.naturalWidth>0).length;
            window.__scr=r}catch(e){window.__scr={err:String(e&&e.message||e)}}})();'ok'
            """);
        Check(Until(() => Js("String(!!window.__scr)") == "true", 30_000), "scratch probe finished");
        string probe = Js("JSON.stringify(window.__scr)");
        Console.WriteLine("SMOKE scratch: " + probe);
        SaveSmokeShot(this, "scratch-library");
        Check(Js("(()=>{const r=window.__scr;return r.title&&r.lang==='ar'&&r.rtl&&r.costumes===2&&r.character&&r.backdrop&&r.sprite&&!r.cat&&r.net==='blocked'&&r.tutorials==='none'&&r.library>200&&r.marks===''&&r.thumbs>20})()") == "true", "scratch: " + probe);
        // إغلاق المكتبة ← تعديل ← التقاط ← النقر المزدوج
        Js("""
            window.__scc=null;(async()=>{const S=masar.sciTest().Sci,I=masar.inkTest().Ink,api=S.scratch.api,d=S.scratch.frame.contentWindow.document,vm=api.vm;
            (d.querySelector('[class*="modal_back-button"],[class*="library_library-close"],[aria-label="رجوع"]'))?.click();await new Promise(r=>setTimeout(r,800));
            const sp=vm.runtime.targets.find(t=>!t.isStage);vm.setEditingTarget(sp.id);vm.renameSprite(sp.id,'روبوت');sp.setXY(90,30);
            const n0=I.count();await S.scratch.capture();await new Promise(r=>setTimeout(r,1500));
            const key=S.board.curPage().id,it=I.doc.items(key).filter(i=>i.sci&&i.sci.app==='scratch').at(-1);window.__sci.ids.push(it.id);
            const r={n:I.count()-n0,closed:!document.querySelector('.sci-win'),sb3:!!it.sci.sb3,img:it.img.startsWith('data:image/jpeg')};
            S.editItem({key},it);
            for(let i=0;i<300;i++){await new Promise(x=>setTimeout(x,200));if(S.scratch.api&&S.scratch.api.vm.runtime.targets.some(t=>t.getName()==='روبوت'&&Math.round(t.x)===90))break}
            r.reopen=!!S.scratch.api&&S.scratch.api.vm.runtime.targets.some(t=>t.getName()==='روبوت'&&Math.round(t.x)===90);window.__scc=r})();'ok'
            """);
        Check(Until(() => Js("String(!!window.__scc)") == "true", 120_000), "scratch capture/reopen finished");
        Check(Js("JSON.stringify(window.__scc)") == "{\"n\":1,\"closed\":true,\"sb3\":true,\"img\":true,\"reopen\":true}", "capture/reopen: " + Js("JSON.stringify(window.__scc)"));
        SaveSmokeShot(this, "scratch-reopen");
        Js("masar.sciTest().Sci.apps.close();'ok'");
        Console.WriteLine("SMOKE scratch: ok");
        RunToolSaveChecks(Js, Until);
    }

    /// <summary>
    /// حفظ شغل الأدوات الكبيرة: حفظ تلقائي لكل سبورة (أردوينو والبرمجة بالكتل)، والعنصر المفتوح من السبورة
    /// بيتحدّث لوحده لما النافذة تتقفل بعد تعديل (ومايتغيّرش من غير تعديل)، وmasar.closeTools (قفل البرنامج) بيحفظ.
    /// </summary>
    private void RunToolSaveChecks(Func<string, string> Js, Func<Func<bool>, int, bool> Until)
    {
        static void Check(bool ok, string what) { if (!ok) Console.WriteLine("SOFTFAIL " + "tool save: " + what); }
        Check(Js("String(masar.sciTest().Sci.docId.length>8)") == "true", "board id passed to the page: " + Js("masar.sciTest().Sci.docId"));
        Js("""
            window.__tsv=null;(async()=>{try{const S=masar.sciTest().Sci,A=S.ardu,I=masar.inkTest().Ink,sl=ms=>new Promise(r=>setTimeout(r,ms)),out={};
            const doc=S.docId;
            await A.open({mode:'code'});A.ui.ta.value='// A1\nvoid setup(){}\nvoid loop(){}\n';A.ui.ta.dispatchEvent(new Event('input'));await sl(1400);
            await S.apps.closeAndWait();
            await A.open({mode:'code'});out.restoreA=A.ui.ta.value.startsWith('// A1');await S.apps.closeAndWait();
            S.docId='__smoke_other';await A.open({mode:'code'});out.otherBoard=!A.ui.ta.value.startsWith('// A1');await S.apps.closeAndWait();S.docId=doc;
            await A.openProject('blink');await sl(300);await A.capture();await sl(1200);
            const key=S.board.curPage().id;let it=I.doc.items(key).filter(i=>i.sci&&i.sci.app==='arduino').at(-1);window.__sci.ids.push(it.id);const img0=it.img;
            S.editItem({key},it);await sl(1500);A.ui.ta.value+='// تعديل\n';A.ui.ta.dispatchEvent(new Event('input'));
            await S.apps.closeAndWait();await sl(300);
            it=I.doc.items(key).find(i=>i.id===it.id);out.itemUpdated=it.sci.code.includes('// تعديل')&&it.img!==img0;
            const img1=it.img;S.editItem({key},it);await sl(1500);await S.apps.closeAndWait();it=I.doc.items(key).find(i=>i.id===it.id);out.noChangeSame=it.img===img1;
            S.editItem({key},it);await sl(1500);A.ui.ta.value+='// عند القفل\n';A.ui.ta.dispatchEvent(new Event('input'));
            masar.closeTools();for(let i=0;i<60&&(masar.toolsBusy()||document.querySelector('.ard-win'));i++)await sl(100);
            it=I.doc.items(key).find(i=>i.id===it.id);out.closeTools=it.sci.code.includes('// عند القفل');
            await S.scratch.open({});let api=S.scratch.api;const sp=api.vm.runtime.targets.find(t=>!t.isStage);api.vm.renameSprite(sp.id,'نجمة');sp.setXY(50,20);
            await S.apps.closeAndWait();
            await S.scratch.open({});api=S.scratch.api;out.scratchRestore=api.vm.runtime.targets.some(t=>t.getName()==='نجمة'&&Math.round(t.x)===50);
            await S.scratch.capture();await sl(1500);
            let si=I.doc.items(key).filter(i=>i.sci&&i.sci.app==='scratch').at(-1);window.__sci.ids.push(si.id);const sb0=si.sci.sb3;
            S.editItem({key},si);for(let i=0;i<150&&!(S.scratch.api&&S.scratch.ctx?.openSig);i++)await sl(200);
            api=S.scratch.api;api.vm.renameSprite(api.vm.runtime.targets.find(t=>!t.isStage).id,'قمر');
            await S.apps.closeAndWait();await sl(300);
            si=I.doc.items(key).find(i=>i.id===si.id);out.scratchItemUpdated=si.sci.sb3!==sb0;
            S.editItem({key},si);for(let i=0;i<150&&!(S.scratch.api&&S.scratch.ctx?.openSig);i++)await sl(200);
            out.scratchReopen=S.scratch.api.vm.runtime.targets.some(t=>t.getName()==='قمر');
            await S.apps.closeAndWait();
            window.__tsv=out}catch(e){window.__tsv={err:String(e&&e.message||e)}}})();'ok'
            """);
        Check(Until(() => Js("String(!!window.__tsv)") == "true", 180_000), "tool save checks finished");
        string r = Js("JSON.stringify(window.__tsv)");
        Console.WriteLine("SMOKE tool save: " + r);
        Check(r == "{\"restoreA\":true,\"otherBoard\":true,\"itemUpdated\":true,\"noChangeSame\":true,\"closeTools\":true,\"scratchRestore\":true,\"scratchItemUpdated\":true,\"scratchReopen\":true}", r);
        Console.WriteLine("SMOKE tool save: ok");
    }
}
