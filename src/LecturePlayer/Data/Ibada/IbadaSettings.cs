using System.Text.Json.Serialization;

namespace LecturePlayer.Data;

/// <summary>المدينة المختارة لمواقيت الصلاة: الإحداثيات والمنطقة الزمنية (معرّف IANA مثل Asia/Riyadh).</summary>
public sealed class IbadaPlace
{
    public string Name { get; set; } = "";
    public string Country { get; set; } = "";
    public string CountryCode { get; set; } = "";
    public string Region { get; set; } = "";
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public string TimeZone { get; set; } = "";

    [JsonIgnore] public string Label => string.Join("، ", new[] { Name, Region, Country }.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct());

    /// <summary>المنطقة الزمنية للمدينة؛ إن لم تُعرف على هذا الجهاز فمنطقة الجهاز.</summary>
    public TimeZoneInfo Zone()
    {
        if (!string.IsNullOrWhiteSpace(TimeZone))
            try { return TimeZoneInfo.FindSystemTimeZoneById(TimeZone); } catch { }
        return TimeZoneInfo.Local;
    }
}

/// <summary>إعدادات «عبادتي» (تُحفظ على الجهاز مع إعدادات البرنامج).</summary>
public sealed class IbadaSettings
{
    [JsonExtensionData] public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }

    public IbadaPlace? Place { get; set; }
    public PrayerMethod Method { get; set; } = PrayerMethod.UmmAlQura;
    /// <summary>العصر على المذهب الحنفي (ظل المثلين).</summary>
    public bool HanafiAsr { get; set; }
    /// <summary>تعديل يدوي بالدقائق: الفجر، الشروق، الظهر، العصر، المغرب، العشاء.</summary>
    public int[] Offsets { get; set; } = new int[6];
    /// <summary>تعديل التاريخ الهجري بالأيام (−2..+2) إن خالف رؤية بلدك.</summary>
    public int HijriAdjust { get; set; }

    /// <summary>التذكير بالصلاة.</summary>
    public bool Remind { get; set; } = true;
    /// <summary>تذكير قبل الصلاة بعدد دقائق (0 = عند دخول الوقت فقط).</summary>
    public int RemindBefore { get; set; } = 10;
    /// <summary>إيقاف الفيديو عند دخول الوقت (يكمل من الثانية نفسها).</summary>
    public bool PauseAtAdhan { get; set; } = true;
    /// <summary>صوت التنبيه: none أو tone أو file.</summary>
    public string Sound { get; set; } = "tone";
    public string? SoundFile { get; set; }

    /// <summary>تبويب «عبادتي» في شريط التبويبات: full كامل، compact مصغّر، hidden مخفي (يظهر وقت الصلاة فقط).</summary>
    public string PinMode { get; set; } = "full";
    /// <summary>وميض التبويب وقت الصلاة حتى يُلتفت إليه.</summary>
    public bool FlashAtAdhan { get; set; } = true;
    /// <summary>نافذة الأذان عند دخول الوقت: الصلاة وسننها الرواتب والدعاء بعد الأذان.</summary>
    public bool AdhanPopup { get; set; } = true;

    /// <summary>
    /// تنبيه الصلاة على بريد حساب Google المسجَّل: مواعيد الصلوات الخمس في تقويم مستقل «مواقيت الصلاة — مسار»
    /// بتنبيه بريد من Google، فيصل حتى والبرنامج مغلق أو الجهاز مطفأ.
    /// </summary>
    public bool EmailReminder { get; set; }
    /// <summary>البريد قبل دخول الوقت بعدد دقائق (0 = عند دخول الوقت).</summary>
    public int EmailBefore { get; set; } = 10;
    /// <summary>معرّف تقويم «مواقيت الصلاة — مسار» في Google (أنشأه هذا الجهاز).</summary>
    public string? EmailCalendarId { get; set; }
    /// <summary>آخر ما رُفع: المدينة والطريقة والدقائق وآخر يوم، فلا يُرفع ثانية ما لم يتغير.</summary>
    public string? EmailPushedKey { get; set; }

    /// <summary>تذكير بأذكار الصباح بعد الفجر، وبأذكار المساء بعد العصر.</summary>
    public bool RemindAdhkar { get; set; } = true;
    /// <summary>بعد الفجر أو العصر بعدد دقائق.</summary>
    public int AdhkarAfter { get; set; } = 20;

    /// <summary>عرض المصحف: «page» صفحة صفحة، أو «sura» السورة كاملة.</summary>
    public string QuranMode { get; set; } = "page";
    /// <summary>سرعة التمرير التلقائي في المصحف (نقطة في الثانية).</summary>
    public int QuranScrollSpeed { get; set; } = 24;

    /// <summary>لون شاشتي القراءة (الأذكار والمصحف): فاتح بدل الغامق.</summary>
    public bool ReaderLight { get; set; }
    /// <summary>
    /// المستخدم اختار لون القراءة بنفسه (زر «فاتح/غامق»). لو لأ: الشاشتين بيمشوا مع ثيم البرنامج
    /// (فاتح مع الفاتح والورقي، غامق مع الغامق والأزرق). ReaderLight = true من نسخة قديمة بيتحسب اختيار.
    /// </summary>
    public bool ReaderThemeChosen { get; set; }

    /// <summary>الفاتح ولا الغامق فعليًا، حسب اختيار المستخدم أو ثيم البرنامج.</summary>
    public bool ReaderLightFor(bool appDark) => ReaderThemeChosen || ReaderLight ? ReaderLight : !appDark;

    /// <summary>المصحف المعلم: تكرار كل آية (1، 3، 5، 10)؛ 3 افتراضيًا لأن الغرض الحفظ بالترديد.</summary>
    public int MuallimRepeat { get; set; } = 3;
    /// <summary>المصحف المعلم: وقت ترديد إضافي فوق سكتة التسجيل (0 كما في التسجيل، 1 نصف مدة الآية، 2 مثلها).</summary>
    public int MuallimPause { get; set; }
    /// <summary>المصحف المعلم: تكرار المقطع كله (1، 3، 0 = بلا حد).</summary>
    public int MuallimLoop { get; set; } = 1;
    /// <summary>المصحف المعلم: «ربط تراكمي» (بعد كل آية جديدة يُقرأ من أول المقطع حتى هي) بدل «آية آية».</summary>
    public bool MuallimCumulative { get; set; }
    /// <summary>المصحف المعلم: سرعة التلاوة بالمئة (75، 100، 125).</summary>
    public int MuallimRate { get; set; } = 100;
    /// <summary>المصحف المعلم: «اختبر حفظك» يخفي نص الآيات (يظهر بمرور الفأرة).</summary>
    public bool MuallimHide { get; set; }
    /// <summary>المصحف المعلم: مستوى صوت الشيخ بالمئة (0..100)، فوق قناة «العبادة» في الميكسر.</summary>
    public int MuallimVolume { get; set; } = 100;
    /// <summary>المصحف المعلم: الصوت مكتوم (المستوى يبقى محفوظًا ويعود عند إلغاء الكتم).</summary>
    public bool MuallimMute { get; set; }

    /// <summary>المسبحة: الذكر المفتوح، والعدد المختار لكل ذكر، ومكان العدّ (يبقى بعد إغلاق البرنامج حتى «من البداية»).</summary>
    public TasbihState Tasbih { get; set; } = new();

    public int Offset(int i) => Offsets != null && i < Offsets.Length ? Offsets[i] : 0;

    public PrayerTimes.Day? Today(DateTime nowAtPlace) => Place == null ? null : For(DateOnly.FromDateTime(nowAtPlace));

    public PrayerTimes.Day? For(DateOnly date) => Place == null ? null
        : PrayerTimes.Compute(date, Place.Latitude, Place.Longitude, Place.Zone(), Method, HanafiAsr, Offsets);
}
