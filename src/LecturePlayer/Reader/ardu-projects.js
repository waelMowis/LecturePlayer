// ثلاثون مشروع أردوينو جاهز للمحاكي (مقسّمة لفئات) (الكود + الدائرة). القطع الصغيرة بتتركّب على لوحة التوصيل
// بـ plug: [قطعة، طرف، ثقب] (بتتحسب أماكنها عند الفتح)، والقطع الكبيرة بأسلاك لأطراف الأردوينو مباشرة.
const W = (a, b, color = "#1971c2") => ({ a, b, color });
const BLK = "#212529", RED = "#e03131", GRN = "#2f9e44", ORG = "#f08c00";
const UNO = { id: "uno", type: "uno", x: 0, y: 0 };
const BB = { id: "bb1", type: "bb-half", x: -24, y: 240 };
/** مقاومة حرة (من غير لوحة توصيل) */
const res = (n, x, y, value = "220") => ({ id: "r" + n, type: "resistor", x, y, props: { value } });
/** ليد بمقاومة على لوحة التوصيل: المقاومة من العمود c إلى c+6، والليد (+) في العمود c+6 و(−) في c+5 */
const ledOn = (n, col, color, pin) => ({
  parts: [{ id: "r" + n, type: "resistor", props: { value: "220" } }, { id: "led" + n, type: "led", props: { color } }],
  plug: [["r" + n, "1", "c" + col], ["led" + n, "A", "e" + (col + 6)]],
  wires: [W("uno:" + pin, "bb1:a" + col, ORG), W("bb1:a" + (col + 5), "bb1:tn." + (col + 5), BLK)],
});
const merge = (...xs) => ({ parts: xs.flatMap(x => x.parts || []), plug: xs.flatMap(x => x.plug || []), wires: xs.flatMap(x => x.wires || []) });
const GND_RAIL = { wires: [W("uno:GND.2", "bb1:tn.1", BLK)] };

export const PROJECTS = [
  {
    id: "blink", cat: "البدايات", icon: "💡", name: "وميض ليد", sub: "أول برنامج: تشغيل ليد وإطفاؤه كل نصف ثانية",
    code: `// وميض ليد على الطرف 13 (ومعه اللمبة المدمجة في اللوحة)
void setup() {
  pinMode(13, OUTPUT);
}

void loop() {
  digitalWrite(13, HIGH);  // تشغيل
  delay(500);              // انتظر نصف ثانية
  digitalWrite(13, LOW);   // إطفاء
  delay(500);
}
`,
    c: merge(GND_RAIL, ledOn(1, 8, "red", 13)),
  },
  {
    id: "traffic", cat: "البدايات", icon: "🚦", name: "إشارة المرور", sub: "ثلاثة ليدات: أحمر ثم أصفر ثم أخضر",
    code: `// إشارة مرور: أحمر (10) ← أخضر (8) ← أصفر (9)
const int RED = 10, YELLOW = 9, GREEN = 8;

void setup() {
  pinMode(RED, OUTPUT);
  pinMode(YELLOW, OUTPUT);
  pinMode(GREEN, OUTPUT);
  Serial.begin(9600);
}

void light(int pin, int ms, const char* name) {
  digitalWrite(RED, pin == RED);
  digitalWrite(YELLOW, pin == YELLOW);
  digitalWrite(GREEN, pin == GREEN);
  Serial.println(name);
  delay(ms);
}

void loop() {
  light(RED, 3000, "قف");
  light(GREEN, 3000, "سِر");
  light(YELLOW, 1000, "استعد");
}
`,
    c: merge(GND_RAIL, ledOn(1, 2, "red", 10), ledOn(2, 11, "yellow", 9), ledOn(3, 20, "green", 8)),
  },
  {
    id: "button", cat: "البدايات", icon: "🔘", name: "زر يتحكم في ليد", sub: "اضغط الزر فيضيء الليد (مقاومة سحب داخلية)",
    code: `// الزر على الطرف 2 (مع مقاومة سحب داخلية)، والليد على الطرف 12
void setup() {
  pinMode(2, INPUT_PULLUP);
  pinMode(12, OUTPUT);
  Serial.begin(9600);
}

void loop() {
  bool pressed = digitalRead(2) == LOW;  // مضغوط = متصل بالأرضي
  digitalWrite(12, pressed);
  if (pressed) Serial.println("الزر مضغوط");
  delay(50);
}
`,
    c: merge(GND_RAIL, ledOn(1, 20, "green", 12), {
      // الزر بزاوية 90°: طرفاه المتصلان دائمًا يعبران فاصل المنتصف (a4 ↔ f4 و a2 ↔ f2) والمفتاح بين العمودين 4 و2
      parts: [{ id: "btn1", type: "pushbutton", rot: 90, props: { color: "blue" } }],
      plug: [["btn1", "1.l", "a4"]],
      wires: [W("uno:2", "bb1:j4", "#1971c2"), W("bb1:j2", "bb1:bn.2", BLK), W("bb1:tn.30", "bb1:bn.30", BLK)],
    }),
  },
  {
    id: "pot", cat: "البدايات", icon: "🎛", name: "قراءة مقاومة متغيرة", sub: "analogRead: القيمة من 0 إلى 1023 والجهد بالفولت",
    code: `// المقاومة المتغيرة على A0: القيمة والجهد على الشاشة التسلسلية
void setup() {
  Serial.begin(9600);
}

void loop() {
  int value = analogRead(A0);          // من 0 إلى 1023
  float volts = value * 5.0 / 1023.0;  // نحوّلها إلى فولت
  Serial.print("القيمة = ");
  Serial.print(value);
  Serial.print("   الجهد = ");
  Serial.print(volts);
  Serial.println(" فولت");
  delay(300);
}
`,
    c: { parts: [{ id: "pot1", type: "potentiometer", x: 330, y: 110 }], wires: [W("pot1:SIG", "uno:A0", GRN), W("pot1:VCC", "uno:5V", RED), W("pot1:GND", "uno:GND.2", BLK)] },
  },
  {
    id: "fade", cat: "البدايات", icon: "🌗", name: "تلاشي الضوء (PWM)", sub: "analogWrite: الليد يضيء ويخفت تدريجيًا",
    code: `// تلاشي الضوء: analogWrite على الطرف 9 (من أطراف PWM)
void setup() {
  pinMode(9, OUTPUT);
}

void loop() {
  for (int b = 0; b <= 255; b += 5) {  // يزداد
    analogWrite(9, b);
    delay(20);
  }
  for (int b = 255; b >= 0; b -= 5) {  // يقل
    analogWrite(9, b);
    delay(20);
  }
}
`,
    c: merge(GND_RAIL, ledOn(1, 10, "blue", 9)),
  },
  {
    id: "servo", cat: "المحركات والصوت", icon: "🦾", name: "محرك سيرفو بمقاومة متغيرة", sub: "map: لفّ المقاومة فيتحرك السيرفو من 0 إلى 180°",
    code: `// السيرفو على الطرف 9 يتبع المقاومة المتغيرة على A0
#include <Servo.h>
Servo motor;

void setup() {
  motor.attach(9);
}

void loop() {
  int value = analogRead(A0);
  int angle = map(value, 0, 1023, 0, 180);
  motor.write(angle);
  delay(15);
}
`,
    c: {
      parts: [{ id: "sv1", type: "servo", x: 340, y: 10 }, { id: "pot1", type: "potentiometer", x: 330, y: 150 }],
      wires: [W("sv1:PWM", "uno:9", ORG), W("sv1:V+", "uno:5V", RED), W("sv1:GND", "uno:GND.1", BLK),
        W("pot1:SIG", "uno:A0", GRN), W("pot1:VCC", "uno:5V", RED), W("pot1:GND", "uno:GND.2", BLK)],
    },
  },
  {
    id: "distance", cat: "الحساسات", icon: "📏", name: "حساس المسافة", sub: "HC-SR04: المسافة بالسنتيمتر وإنذار عند الاقتراب",
    code: `// حساس المسافة: TRIG على 12 و ECHO على 11، والإنذار على الليد 13
const int TRIG = 12, ECHO = 11;

void setup() {
  pinMode(TRIG, OUTPUT);
  pinMode(ECHO, INPUT);
  pinMode(13, OUTPUT);
  Serial.begin(9600);
}

void loop() {
  digitalWrite(TRIG, LOW);  delayMicroseconds(2);
  digitalWrite(TRIG, HIGH); delayMicroseconds(10);   // نبضة 10 ميكروثانية
  digitalWrite(TRIG, LOW);
  long us = pulseIn(ECHO, HIGH);                     // زمن رجوع الصدى
  int cm = us / 58;
  Serial.print("المسافة: ");
  Serial.print(cm);
  Serial.println(" سم");
  digitalWrite(13, cm < 20);                         // قريب جدًا؟
  delay(200);
}
`,
    c: { parts: [{ id: "us1", type: "hc-sr04", x: 10, y: -150, props: { cm: 50 } }], wires: [W("us1:VCC", "uno:5V", RED), W("us1:GND", "uno:GND.2", BLK), W("us1:TRIG", "uno:12", ORG), W("us1:ECHO", "uno:11", GRN)] },
  },
  {
    id: "lcd", cat: "الشاشات والإضاءة", icon: "📟", name: "شاشة LCD", sub: "LiquidCrystal: رسالة وعدّاد ثوانٍ",
    code: `// شاشة LCD 16×2: RS=12، E=11، D4..D7 = 5، 4، 3، 2
#include <LiquidCrystal.h>
LiquidCrystal lcd(12, 11, 5, 4, 3, 2);

void setup() {
  lcd.begin(16, 2);
  lcd.print("Hello, Masar!");
}

void loop() {
  lcd.setCursor(0, 1);       // العمود 0، السطر الثاني
  lcd.print("Time: ");
  lcd.print(millis() / 1000);
  lcd.print(" s");
  delay(200);
}
`,
    c: {
      parts: [{ id: "lcd1", type: "lcd1602", x: -20, y: -190 }],
      wires: [W("lcd1:VSS", "uno:GND.1", BLK), W("lcd1:VDD", "uno:5V", RED), W("lcd1:RW", "uno:GND.1", BLK), W("lcd1:K", "uno:GND.1", BLK), W("lcd1:A", "uno:5V", RED),
        W("lcd1:RS", "uno:12"), W("lcd1:E", "uno:11"), W("lcd1:D4", "uno:5", GRN), W("lcd1:D5", "uno:4", GRN), W("lcd1:D6", "uno:3", GRN), W("lcd1:D7", "uno:2", GRN)],
    },
  },
  {
    id: "buzzer", cat: "المحركات والصوت", icon: "🔔", name: "الجرس ولحن قصير", sub: "tone: نغمات بترددات مختلفة",
    code: `// لحن قصير على الجرس (الطرف 8)
int notes[] = {262, 294, 330, 349, 392, 440, 494, 523};  // دو ري مي فا صول لا سي دو
const char* names[] = {"دو", "ري", "مي", "فا", "صول", "لا", "سي", "دو"};

void setup() {
  Serial.begin(9600);
}

void loop() {
  for (int i = 0; i < 8; i++) {
    Serial.println(names[i]);
    tone(8, notes[i], 300);
    delay(400);
  }
  delay(1000);
}
`,
    c: { parts: [{ id: "bz1", type: "buzzer", x: 340, y: 60 }], wires: [W("bz1:2", "uno:8", "#ae3ec9"), W("bz1:1", "uno:GND.1", BLK)] },
  },
  {
    id: "light", cat: "الحساسات", icon: "🌙", name: "حساس الضوء (ضوء ليلي)", sub: "يضيء الليد تلقائيًا عندما يقل الضوء",
    code: `// حساس الضوء على A0: كلما زاد الضوء قلّت القراءة
void setup() {
  pinMode(13, OUTPUT);
  Serial.begin(9600);
}

void loop() {
  int light = analogRead(A0);
  Serial.print("قراءة الضوء: ");
  Serial.println(light);
  if (light > 600) {
    digitalWrite(13, HIGH);   // مظلم ← شغّل الضوء الليلي
  } else {
    digitalWrite(13, LOW);
  }
  delay(200);
}
`,
    c: merge(GND_RAIL, ledOn(1, 8, "yellow", 13), {
      parts: [{ id: "ldr1", type: "photoresistor-sensor", x: 330, y: 40, props: { lux: 300 } }],
      wires: [W("ldr1:VCC", "uno:5V", RED), W("ldr1:GND", "uno:GND.3", BLK), W("ldr1:AO", "uno:A0", GRN)],
    }),
  },
  // ================================================================ مشاريع إضافية (زي «Starters» في Tinkercad)
  {
    id: "rgb", cat: "البدايات", icon: "🌈", name: "ليد ثلاثي الألوان", sub: "analogWrite على ثلاثة أطراف: ألوان ممزوجة",
    code: `// ليد RGB (كاثود مشترك): الأحمر 9، الأخضر 10، الأزرق 11 — كل لون بمقاومة 220 Ω
void setColor(int r, int g, int b) {
  analogWrite(9, r);
  analogWrite(10, g);
  analogWrite(11, b);
}

void setup() {
  pinMode(9, OUTPUT);
  pinMode(10, OUTPUT);
  pinMode(11, OUTPUT);
}

void loop() {
  setColor(255, 0, 0);   delay(700);   // أحمر
  setColor(0, 255, 0);   delay(700);   // أخضر
  setColor(0, 0, 255);   delay(700);   // أزرق
  setColor(255, 160, 0); delay(700);   // برتقالي
  setColor(160, 0, 255); delay(700);   // بنفسجي
}
`,
    c: {
      parts: [{ id: "rgb1", type: "rgb-led", x: 470, y: 20 }, res(1, 340, 0), res(2, 340, 40), res(3, 340, 80)],
      wires: [W("uno:9", "r1:1", RED), W("r1:2", "rgb1:R", RED), W("uno:10", "r2:1", GRN), W("r2:2", "rgb1:G", GRN), W("uno:11", "r3:1", "#1971c2"), W("r3:2", "rgb1:B", "#1971c2"), W("rgb1:COM", "uno:GND.1", BLK)],
    },
  },
  {
    id: "seg7", cat: "البدايات", icon: "🔢", name: "عدّاد بشاشة سبع قطع", sub: "الأرقام من 0 إلى 9 على شاشة سبع قطع",
    code: `// شاشة سبع قطع (كاثود مشترك): القطع A..G على الأطراف 2..8، والطرف المشترك بمقاومة إلى الأرضي
// كل رقم = 7 بتات: البت 0 للقطعة A، والبت 6 للقطعة G
const byte DIGITS[10] = {
  0b0111111, 0b0000110, 0b1011011, 0b1001111, 0b1100110,
  0b1101101, 0b1111101, 0b0000111, 0b1111111, 0b1101111
};

void show(int n) {
  for (int s = 0; s < 7; s++) digitalWrite(2 + s, bitRead(DIGITS[n], s));
}

void setup() {
  for (int pin = 2; pin <= 8; pin++) pinMode(pin, OUTPUT);
}

void loop() {
  for (int n = 0; n <= 9; n++) {
    show(n);
    delay(700);
  }
}
`,
    c: {
      parts: [{ id: "seg1", type: "7segment", x: 90, y: -190 }, { id: "r1", type: "resistor", x: 250, y: -120, props: { value: "220" } }],
      wires: ["A", "B", "C", "D", "E", "F", "G"].map((s, i) => W("seg1:" + s, "uno:" + (2 + i), ORG)).concat([W("seg1:COM.2", "r1:1", BLK), W("r1:2", "uno:GND.1", BLK)]),
    },
  },
  {
    id: "plotter", cat: "البدايات", icon: "📈", name: "الراسم التسلسلي", sub: "ارسم موجة وقراءة المقاومة المتغيرة بيانيًا",
    code: `// الراسم: شغّل المحاكاة ثم اضغط 📈 في الشاشة التسلسلية
// كل سطر فيه أرقام بالشكل «الاسم:القيمة» يظهر كخط ملوّن
void setup() {
  Serial.begin(9600);
}

void loop() {
  float t = millis() / 1000.0;
  int wave = sin(t * 3) * 400 + 512;
  int pot = analogRead(A0);
  Serial.print("wave:");
  Serial.print(wave);
  Serial.print(",pot:");
  Serial.println(pot);
  delay(30);
}
`,
    c: { parts: [{ id: "pot1", type: "potentiometer", x: 330, y: 110 }], wires: [W("pot1:SIG", "uno:A0", GRN), W("pot1:VCC", "uno:5V", RED), W("pot1:GND", "uno:GND.2", BLK)] },
  },
  {
    id: "temp", cat: "الحساسات", icon: "🌡", name: "مقياس حرارة TMP36", sub: "تحويل الجهد إلى درجة حرارة، وإنذار فوق 30°",
    code: `// حساس الحرارة TMP36 على A0: كل 10 مللي فولت = درجة، و0.5 فولت = صفر
void setup() {
  pinMode(13, OUTPUT);
  Serial.begin(9600);
}

void loop() {
  int raw = analogRead(A0);
  float volts = raw * 5.0 / 1023.0;
  float celsius = (volts - 0.5) * 100.0;
  Serial.print("الحرارة: ");
  Serial.print(celsius, 1);
  Serial.println(" °C");
  digitalWrite(13, celsius > 30);   // إنذار
  delay(500);
}
`,
    c: { parts: [{ id: "tmp1", type: "tmp36", x: 340, y: 120 }], wires: [W("tmp1:+Vs", "uno:5V", RED), W("tmp1:Vout", "uno:A0", GRN), W("tmp1:GND", "uno:GND.2", BLK)] },
  },
  {
    id: "dht", cat: "الحساسات", icon: "💧", name: "الحرارة والرطوبة DHT22", sub: "مكتبة DHT: قراءة رقمية بسلك واحد",
    code: `// حساس DHT22 على الطرف 2 (اضغط على الحساس أثناء المحاكاة لتغيير القيم)
#include <DHT.h>
DHT dht(2, DHT22);

void setup() {
  Serial.begin(9600);
  dht.begin();
}

void loop() {
  float t = dht.readTemperature();
  float h = dht.readHumidity();
  if (isnan(t) || isnan(h)) {
    Serial.println("تعذّرت القراءة من الحساس");
  } else {
    Serial.print("الحرارة: ");
    Serial.print(t, 1);
    Serial.print(" °C   الرطوبة: ");
    Serial.print(h, 0);
    Serial.println(" %");
  }
  delay(2000);
}
`,
    c: { parts: [{ id: "dht1", type: "dht22", x: 360, y: 60 }], wires: [W("dht1:VCC", "uno:5V", RED), W("dht1:SDA", "uno:2", GRN), W("dht1:GND", "uno:GND.1", BLK)] },
  },
  {
    id: "pir", cat: "الحساسات", icon: "🚶", name: "إنذار الحركة", sub: "حساس PIR يشغّل ليدًا وجرسًا عند الحركة",
    code: `// حساس الحركة على 2، الجرس على 8، والليد على 13
const int PIR = 2, BUZZER = 8, LED = 13;

void setup() {
  pinMode(PIR, INPUT);
  pinMode(LED, OUTPUT);
  Serial.begin(9600);
}

void loop() {
  if (digitalRead(PIR) == HIGH) {
    digitalWrite(LED, HIGH);
    tone(BUZZER, 880, 150);
    Serial.println("حركة!");
  } else {
    digitalWrite(LED, LOW);
  }
  delay(300);
}
`,
    c: {
      parts: [{ id: "pir1", type: "pir-motion-sensor", x: 340, y: -60 }, { id: "bz1", type: "buzzer", x: 350, y: 120 }],
      wires: [W("pir1:VCC", "uno:5V", RED), W("pir1:OUT", "uno:2", GRN), W("pir1:GND", "uno:GND.1", BLK), W("bz1:2", "uno:8", "#ae3ec9"), W("bz1:1", "uno:GND.3", BLK)],
    },
  },
  {
    id: "joystick", cat: "الحساسات", icon: "🕹", name: "عصا التحكم", sub: "قراءة المحورين والزر، والسيرفو يتبع المحور الأفقي",
    code: `// عصا التحكم: الرأسي A0، الأفقي A1، الزر 2 — والسيرفو على 9
#include <Servo.h>
Servo motor;

void setup() {
  pinMode(2, INPUT_PULLUP);
  motor.attach(9);
  Serial.begin(9600);
}

void loop() {
  int y = analogRead(A0);
  int x = analogRead(A1);
  bool pressed = digitalRead(2) == LOW;
  motor.write(map(x, 0, 1023, 0, 180));
  Serial.print("x:");
  Serial.print(x);
  Serial.print(",y:");
  Serial.print(y);
  Serial.print(",btn:");
  Serial.println(pressed ? 1000 : 0);
  delay(50);
}
`,
    c: {
      parts: [{ id: "joy1", type: "joystick", x: 350, y: 60 }, { id: "sv1", type: "servo", x: 330, y: -140 }],
      wires: [W("joy1:VCC", "uno:5V", RED), W("joy1:GND", "uno:GND.2", BLK), W("joy1:VERT", "uno:A0", GRN), W("joy1:HORZ", "uno:A1", "#1971c2"), W("joy1:SEL", "uno:2", ORG),
        W("sv1:PWM", "uno:9", ORG), W("sv1:V+", "uno:5V", RED), W("sv1:GND", "uno:GND.1", BLK)],
    },
  },
  {
    id: "keypad", cat: "الحساسات", icon: "🔐", name: "قفل بكلمة سر", sub: "لوحة مفاتيح 4×4: اكتب 1234 ثم # لفتح القفل",
    code: `// لوحة المفاتيح: الصفوف 9..6 والأعمدة 5..2 — كلمة السر 1234 ثم #
#include <Keypad.h>
const byte ROWS = 4, COLS = 4;
char keys[ROWS][COLS] = {
  {'1', '2', '3', 'A'},
  {'4', '5', '6', 'B'},
  {'7', '8', '9', 'C'},
  {'*', '0', '#', 'D'}
};
byte rowPins[ROWS] = {9, 8, 7, 6};
byte colPins[COLS] = {5, 4, 3, 2};
Keypad keypad = Keypad(makeKeymap(keys), rowPins, colPins, ROWS, COLS);
String entered = "";

void setup() {
  pinMode(13, OUTPUT);
  Serial.begin(9600);
  Serial.println("اكتب كلمة السر ثم #");
}

void loop() {
  char k = keypad.getKey();
  if (!k) return;
  if (k == '#') {
    Serial.println();
    if (entered == "1234") { Serial.println("صحيحة: القفل مفتوح"); digitalWrite(13, HIGH); }
    else { Serial.println("خطأ في كلمة السر"); digitalWrite(13, LOW); }
    entered = "";
  } else if (k == '*') {
    entered = "";
    Serial.println(" (مُسحت)");
  } else {
    entered += k;
    Serial.print('*');
  }
}
`,
    c: {
      parts: [{ id: "kp1", type: "keypad", x: 340, y: -150 }],
      wires: ["R1", "R2", "R3", "R4"].map((r, i) => W("kp1:" + r, "uno:" + (9 - i), ORG)).concat(["C1", "C2", "C3", "C4"].map((c, i) => W("kp1:" + c, "uno:" + (5 - i), GRN))),
    },
  },
  {
    id: "ir", cat: "الحساسات", icon: "📡", name: "الريموت والأشعة تحت الحمراء", sub: "مكتبة IRremote: زر التشغيل يبدّل الليد",
    code: `// مستقبل الأشعة تحت الحمراء على الطرف 2 — اضغط أزرار الريموت أثناء المحاكاة
#include <IRremote.hpp>

void setup() {
  pinMode(13, OUTPUT);
  Serial.begin(9600);
  IrReceiver.begin(2);
}

void loop() {
  if (IrReceiver.decode()) {
    int code = IrReceiver.decodedIRData.command;
    Serial.print("الزر: 0x");
    Serial.println(code, HEX);
    if (code == 0x45) digitalWrite(13, !digitalRead(13));   // زر التشغيل
    IrReceiver.resume();
  }
}
`,
    c: {
      parts: [{ id: "ir1", type: "ir-receiver", x: 350, y: 60 }, { id: "rem1", type: "ir-remote", x: 470, y: -40 }],
      wires: [W("ir1:VCC", "uno:5V", RED), W("ir1:GND", "uno:GND.2", BLK), W("ir1:DAT", "uno:2", GRN)],
    },
  },
  {
    id: "lcdi2c", cat: "الشاشات والإضاءة", icon: "🖥", name: "شاشة LCD بأربعة أسلاك (I2C)", sub: "Adafruit_LiquidCrystal: سلكان للبيانات فقط",
    code: `// شاشة LCD عبر I2C (العنوان 0x20): SDA على A4 و SCL على A5
#include <Adafruit_LiquidCrystal.h>
Adafruit_LiquidCrystal lcd(0);

void setup() {
  lcd.begin(16, 2);
  lcd.setBacklight(1);
  lcd.print("Masar I2C LCD");
}

void loop() {
  lcd.setCursor(0, 1);
  lcd.print("A0 = ");
  lcd.print(analogRead(A0));
  lcd.print("    ");
  delay(200);
}
`,
    c: {
      parts: [{ id: "lcd1", type: "lcd-i2c", x: -20, y: -190 }, { id: "pot1", type: "potentiometer", x: 330, y: 110 }],
      wires: [W("lcd1:GND", "uno:GND.1", BLK), W("lcd1:VCC", "uno:5V", RED), W("lcd1:SDA", "uno:A4", "#1971c2"), W("lcd1:SCL", "uno:A5", ORG),
        W("pot1:SIG", "uno:A0", GRN), W("pot1:VCC", "uno:5V", RED), W("pot1:GND", "uno:GND.2", BLK)],
    },
  },
  {
    id: "oled", cat: "الشاشات والإضاءة", icon: "🔳", name: "شاشة OLED ورسومات", sub: "Adafruit SSD1306: نص وشريط يتبع المقاومة المتغيرة",
    code: `// شاشة OLED ‏128×64 عبر I2C (العنوان 0x3C)
#include <Wire.h>
#include <Adafruit_GFX.h>
#include <Adafruit_SSD1306.h>
Adafruit_SSD1306 display(128, 64, &Wire, -1);

void setup() {
  display.begin(SSD1306_SWITCHCAPVCC, 0x3C);
}

void loop() {
  int v = analogRead(A0);
  display.clearDisplay();
  display.setTextColor(SSD1306_WHITE);
  display.setTextSize(2);
  display.setCursor(0, 0);
  display.println("MASAR");
  display.setTextSize(1);
  display.print("A0 = ");
  display.println(v);
  display.drawRect(0, 40, 128, 14, SSD1306_WHITE);
  display.fillRect(2, 42, map(v, 0, 1023, 0, 124), 10, SSD1306_WHITE);
  display.display();
  delay(100);
}
`,
    c: {
      parts: [{ id: "oled1", type: "oled", x: 40, y: -170 }, { id: "pot1", type: "potentiometer", x: 330, y: 110 }],
      wires: [W("oled1:GND", "uno:GND.1", BLK), W("oled1:VIN", "uno:5V", RED), W("oled1:DATA", "uno:A4", "#1971c2"), W("oled1:CLK", "uno:A5", ORG),
        W("pot1:SIG", "uno:A0", GRN), W("pot1:VCC", "uno:5V", RED), W("pot1:GND", "uno:GND.2", BLK)],
    },
  },
  {
    id: "neopixel", cat: "الشاشات والإضاءة", icon: "💫", name: "حلقة NeoPixel ملوّنة", sub: "Adafruit NeoPixel: قوس قزح يدور",
    code: `// حلقة 16 بكسل على الطرف 6
#include <Adafruit_NeoPixel.h>
Adafruit_NeoPixel ring(16, 6, NEO_GRB + NEO_KHZ800);
uint16_t hue = 0;

void setup() {
  ring.begin();
  ring.setBrightness(80);
}

void loop() {
  for (int i = 0; i < 16; i++) ring.setPixelColor(i, ring.ColorHSV(hue + i * 4096));
  ring.show();
  hue += 768;
  delay(30);
}
`,
    c: { parts: [{ id: "ring1", type: "neo-ring", x: 360, y: 20 }], wires: [W("ring1:VCC", "uno:5V", RED), W("ring1:GND", "uno:GND.2", BLK), W("ring1:DIN", "uno:6", GRN)] },
  },
  {
    id: "dcmotor", cat: "المحركات والصوت", icon: "⚙", name: "سرعة محرك بالترانزستور", sub: "PWM ← ترانزستور NPN ← محرك على بطارية 9 فولت",
    code: `// المحرك يحتاج تيارًا أكبر من طرف الأردوينو: الطرف 9 يتحكم في ترانزستور، والبطارية تغذي المحرك
// الدايود يحمي الترانزستور من الجهد العكسي عند إيقاف المحرك
void setup() {
  pinMode(9, OUTPUT);
  Serial.begin(9600);
}

void loop() {
  int speed = map(analogRead(A0), 0, 1023, 0, 255);
  analogWrite(9, speed);
  Serial.print("السرعة: ");
  Serial.println(speed);
  delay(100);
}
`,
    c: {
      parts: [{ id: "bat1", type: "battery-9v", x: 560, y: -150 }, { id: "q1", type: "npn", x: 430, y: 20 }, { id: "r1", type: "resistor", x: 330, y: 0, props: { value: "1000" } },
        { id: "m1", type: "dc-motor", x: 420, y: -140 }, { id: "d1", type: "diode", x: 520, y: -40 }, { id: "pot1", type: "potentiometer", x: 330, y: 120 }],
      wires: [W("uno:9", "r1:1", ORG), W("r1:2", "q1:B", ORG), W("q1:E", "uno:GND.1", BLK), W("q1:C", "m1:2", "#1971c2"), W("m1:1", "bat1:+", RED),
        W("d1:A", "m1:2", "#1971c2"), W("d1:C", "bat1:+", RED), W("bat1:-", "uno:GND.2", BLK),
        W("pot1:SIG", "uno:A0", GRN), W("pot1:VCC", "uno:5V", RED), W("pot1:GND", "uno:GND.3", BLK)],
    },
  },
  {
    id: "stepper", cat: "المحركات والصوت", icon: "🔩", name: "محرك خطوي بمشغّل L293D", sub: "مكتبة Stepper: دورة كاملة ثم عكسها",
    code: `// المحرك الخطوي عبر L293D: الأطراف 8، 9، 10، 11 — 200 خطوة في الدورة
#include <Stepper.h>
Stepper motor(200, 8, 9, 10, 11);

void setup() {
  motor.setSpeed(30);   // دورة في الدقيقة
  Serial.begin(9600);
}

void loop() {
  Serial.println("مع عقارب الساعة");
  motor.step(200);
  delay(500);
  Serial.println("عكس عقارب الساعة");
  motor.step(-200);
  delay(500);
}
`,
    c: {
      parts: [{ id: "drv1", type: "l293d", x: 380, y: 40 }, { id: "st1", type: "stepper", x: 560, y: -60 }, { id: "bat1", type: "battery-9v", x: 360, y: -170 }],
      wires: [W("drv1:16", "uno:5V", RED), W("drv1:1", "uno:5V", RED), W("drv1:9", "uno:5V", RED), W("drv1:4", "uno:GND.1", BLK), W("drv1:8", "bat1:+", RED), W("bat1:-", "uno:GND.2", BLK),
        W("drv1:2", "uno:8", ORG), W("drv1:7", "uno:9", ORG), W("drv1:10", "uno:10", ORG), W("drv1:15", "uno:11", ORG),
        W("drv1:3", "st1:A+", GRN), W("drv1:6", "st1:A-", GRN), W("drv1:11", "st1:B+", "#1971c2"), W("drv1:14", "st1:B-", "#1971c2")],
    },
  },
  {
    id: "relay", cat: "المحركات والصوت", icon: "🔌", name: "تشغيل لمبة بالمرحّل", sub: "ترانزستور يشغّل ملف المرحّل، والمرحّل يوصل اللمبة",
    code: `// المرحّل (ريليه) يوصل دائرة منفصلة (بطارية ولمبة). ملفه يحتاج 70 مللي أمبير تقريبًا،
// فالطرف 7 يتحكم فيه عن طريق ترانزستور، والدايود يحمي من الجهد العكسي للملف
void setup() {
  pinMode(7, OUTPUT);
  Serial.begin(9600);
}

void loop() {
  digitalWrite(7, HIGH);
  Serial.println("اللمبة تعمل");
  delay(1500);
  digitalWrite(7, LOW);
  Serial.println("اللمبة مطفأة");
  delay(1500);
}
`,
    c: {
      parts: [{ id: "rl1", type: "relay", x: 430, y: -90 }, { id: "q1", type: "npn", x: 430, y: 60 }, { id: "r1", type: "resistor", x: 330, y: 40, props: { value: "1000" } }, { id: "d1", type: "diode", x: 340, y: -60 },
        { id: "bat1", type: "battery-9v", x: 600, y: -190 }, { id: "lamp1", type: "bulb", x: 620, y: -40 }],
      wires: [W("uno:7", "r1:1", ORG), W("r1:2", "q1:B", ORG), W("q1:E", "uno:GND.1", BLK), W("q1:C", "rl1:C2", "#1971c2"), W("rl1:C1", "uno:5V", RED),
        W("d1:A", "rl1:C2", "#1971c2"), W("d1:C", "rl1:C1", RED),
        W("bat1:+", "rl1:COM", RED), W("rl1:NO", "lamp1:1", "#f08c00"), W("lamp1:2", "bat1:-", BLK)],
    },
  },
  {
    id: "shift595", cat: "متقدم", icon: "➡", name: "سجل الإزاحة 74HC595", sub: "ثلاثة أطراف فقط تتحكم في شاشة سبع قطع",
    code: `// 74HC595: البيانات 11، الساعة 12، الإغلاق 8 — المخارج Q0..Q6 إلى القطع A..G
const int DATA = 11, CLOCK = 12, LATCH = 8;
const byte DIGITS[10] = {
  0b0111111, 0b0000110, 0b1011011, 0b1001111, 0b1100110,
  0b1101101, 0b1111101, 0b0000111, 0b1111111, 0b1101111
};

void setup() {
  pinMode(DATA, OUTPUT);
  pinMode(CLOCK, OUTPUT);
  pinMode(LATCH, OUTPUT);
}

void loop() {
  for (int n = 0; n <= 9; n++) {
    digitalWrite(LATCH, LOW);
    shiftOut(DATA, CLOCK, MSBFIRST, DIGITS[n]);
    digitalWrite(LATCH, HIGH);   // المخارج تتغير مرة واحدة
    delay(600);
  }
}
`,
    c: {
      parts: [{ id: "sr1", type: "74hc595", x: 380, y: 50 }, { id: "seg1", type: "7segment", x: 560, y: -130 }, { id: "r1", type: "resistor", x: 560, y: 60, props: { value: "220" } }],
      wires: [W("sr1:16", "uno:5V", RED), W("sr1:10", "uno:5V", RED), W("sr1:8", "uno:GND.1", BLK), W("sr1:13", "uno:GND.1", BLK),
        W("sr1:14", "uno:11", GRN), W("sr1:11", "uno:12", "#1971c2"), W("sr1:12", "uno:8", ORG),
        W("sr1:15", "seg1:A", ORG), ...["B", "C", "D", "E", "F", "G"].map((s, i) => W("sr1:" + (i + 1), "seg1:" + s, ORG)), W("seg1:COM.2", "r1:1", BLK), W("r1:2", "uno:GND.2", BLK)],
    },
  },
  {
    id: "twoboards", cat: "متقدم", icon: "🔗", name: "لوحتان تتحادثان", sub: "اتصال تسلسلي: الأولى ترسل والثانية تستقبل وتضيء",
    code: `// اللوحة الأولى (المرسِلة): ترسل رقمًا كل ثانية عبر TX (الطرف 1)
int n = 0;

void setup() {
  Serial.begin(9600);
}

void loop() {
  Serial.println(n);
  n++;
  delay(1000);
}
`,
    codes: {
      uno2: { code: `// اللوحة الثانية (المستقبِلة): تقرأ من RX (الطرف 0) وتضيء الليد 13 مع كل رقم
void setup() {
  pinMode(13, OUTPUT);
  Serial.begin(9600);
}

void loop() {
  if (Serial.available()) {
    int n = Serial.parseInt();
    digitalWrite(13, n % 2);   // فردي = مضيء
  }
}
`, mode: "code" },
    },
    c: {
      parts: [{ id: "uno2", type: "uno", x: 420, y: 0 }],
      wires: [W("uno:1", "uno2:0", ORG), W("uno:GND.2", "uno2:GND.2", BLK)],
    },
  },
  {
    id: "attiny", cat: "متقدم", icon: "🐜", name: "متحكم ATtiny85 على بطارية", sub: "متحكم صغير بثمانية أطراف يومض ليدًا",
    noUno: true,
    code: `// ATtiny85 على بطارية 3 فولت: الليد على PB0 (الرجل 5)
void setup() {
  pinMode(0, OUTPUT);
}

void loop() {
  digitalWrite(0, HIGH);
  delay(300);
  digitalWrite(0, LOW);
  delay(300);
}
`,
    c: {
      parts: [{ id: "tiny1", type: "attiny85", x: 60, y: 40 }, { id: "bat1", type: "coin-cell", x: -120, y: 30 }, { id: "r1", type: "resistor", x: 200, y: 110, props: { value: "100" } }, { id: "led1", type: "led", x: 320, y: 60, props: { color: "green" } }],
      wires: [W("bat1:+", "tiny1:8", RED), W("bat1:-", "tiny1:4", BLK), W("tiny1:5", "r1:1", ORG), W("r1:2", "led1:A", ORG), W("led1:C", "bat1:-", BLK)],
    },
  },
  {
    id: "timer555", cat: "متقدم", icon: "⏱", name: "وميض بالمؤقّت 555", sub: "دائرة بدون متحكم: 555 في الوضع غير المستقر",
    noUno: true, code: "",
    c: {
      parts: [{ id: "bat1", type: "battery-9v", x: -160, y: -20 }, { id: "ic1", type: "timer555", x: 60, y: 40 }, { id: "r1", type: "resistor", x: 40, y: -60, props: { value: "10000" } },
        { id: "r2", type: "resistor", x: 200, y: -60, props: { value: "47000" } }, { id: "c1", type: "cap-electrolytic", x: 250, y: 120, props: { value: "10u" } },
        { id: "r3", type: "resistor", x: 40, y: 190, props: { value: "470" } }, { id: "led1", type: "led", x: 170, y: 170 }],
      wires: [W("bat1:+", "ic1:8", RED), W("bat1:+", "ic1:4", RED), W("bat1:-", "ic1:1", BLK), W("bat1:+", "r1:1", RED), W("r1:2", "ic1:7", GRN), W("ic1:7", "r2:1", GRN), W("r2:2", "ic1:6", "#1971c2"),
        W("ic1:6", "ic1:2", "#1971c2"), W("ic1:6", "c1:+", "#1971c2"), W("c1:-", "bat1:-", BLK), W("ic1:3", "r3:1", ORG), W("r3:2", "led1:A", ORG), W("led1:C", "bat1:-", BLK)],
    },
  },
  {
    id: "logic", cat: "متقدم", icon: "∧", name: "البوابة المنطقية AND", sub: "مفتاحان وبوابة 74HC08: الليد يضيء إذا كان الاثنان مشغّلين",
    noUno: true, code: "",
    c: {
      parts: [{ id: "psu1", type: "psu", x: -220, y: -40, props: { v: "5", ilim: "0.5" } }, { id: "ic1", type: "74hc08", x: 120, y: 40 },
        { id: "sw1", type: "slide-switch", x: -40, y: -60 }, { id: "sw2", type: "slide-switch", x: -40, y: 80 }, { id: "r1", type: "resistor", x: 280, y: 0, props: { value: "330" } }, { id: "led1", type: "led", x: 400, y: -30 }],
      wires: [W("psu1:+", "ic1:14", RED), W("psu1:-", "ic1:7", BLK), W("sw1:1", "psu1:-", BLK), W("sw1:3", "psu1:+", RED), W("sw2:1", "psu1:-", BLK), W("sw2:3", "psu1:+", RED),
        W("sw1:2", "ic1:1", GRN), W("sw2:2", "ic1:2", GRN), W("ic1:3", "r1:1", ORG), W("r1:2", "led1:A", ORG), W("led1:C", "psu1:-", BLK)],
    },
  },
];

/** المشروع ← حالة المحاكي (الدائرة بالأماكن النهائية تتحسب بعد التحميل عن طريق plug) */
export function projectState(p) {
  const usesBB = (p.c.plug || []).length > 0 || (p.c.wires || []).some(w => w.a.startsWith("bb1:") || w.b.startsWith("bb1:"));
  const parts = [...(p.noUno ? [] : [UNO]), ...(usesBB ? [BB] : []), ...(p.c.parts || []).map(x => ({ x: x.x ?? 0, y: x.y ?? 0, ...x }))];
  const s = { code: p.code, mode: "code", title: p.name, circuit: { parts, wires: p.c.wires || [] }, plug: p.c.plug || [] };
  if (p.codes) s.codes = p.codes;
  return s;
}
