using System.Globalization;

namespace LecturePlayer.Data;

/// <summary>طرق حساب مواقيت الصلاة (زوايا الفجر والعشاء كما تعتمدها الجهات). تُحفظ في الإعدادات برقمها: يُضاف الجديد في الآخر فقط.</summary>
public enum PrayerMethod
{
    UmmAlQura, Egypt, Mwl, Isna, Karachi, Gulf, Kuwait, Qatar, Dubai, Jordan, Tunisia, Algeria, Morocco,
    Turkey, Singapore, Jakim, Kemenag, France, Russia, Portugal, Tehran, Jafari,
}

public enum Prayer { Fajr, Sunrise, Dhuhr, Asr, Maghrib, Isha }

/// <summary>
/// حساب مواقيت الصلاة على الجهاز بلا إنترنت، من الإحداثيات والمنطقة الزمنية.
/// موقع الشمس من الصيغ التقريبية المعروفة (الميل، ومعادلة الزمن)، ثم الوقت الذي تبلغ فيه الشمس زاوية كل صلاة،
/// بتكرارين يُعاد فيهما حساب موقع الشمس عند الوقت الناتج. خطوط العرض العالية: طريقة الزاوية (نسبة من الليل).
/// التحويل إلى الوقت المحلي بالمنطقة الزمنية نفسها (فيدخل التوقيت الصيفي يومًا بيوم).
/// </summary>
public static class PrayerTimes
{
    /// <summary>زاوية الفجر، والعشاء زاوية أو دقائق بعد المغرب، والمغرب زاوية أو دقائق بعد الغروب.</summary>
    public sealed record MethodParams(string Name, double Fajr, double IshaAngle, int IshaMinutes, double MaghribAngle = 0, int MaghribMinutes = 0, bool RamadanIshaPlus30 = false);

    public static readonly IReadOnlyDictionary<PrayerMethod, MethodParams> Methods = new Dictionary<PrayerMethod, MethodParams>
    {
        [PrayerMethod.UmmAlQura] = new("أم القرى (مكة المكرمة)", 18.5, 0, 90, RamadanIshaPlus30: true),
        [PrayerMethod.Egypt] = new("الهيئة المصرية العامة للمساحة", 19.5, 17.5, 0),
        [PrayerMethod.Mwl] = new("رابطة العالم الإسلامي", 18, 17, 0),
        [PrayerMethod.Isna] = new("الجمعية الإسلامية لأمريكا الشمالية (ISNA)", 15, 15, 0),
        [PrayerMethod.Karachi] = new("جامعة العلوم الإسلامية، كراتشي", 18, 18, 0),
        [PrayerMethod.Gulf] = new("منطقة الخليج", 19.5, 0, 90),
        [PrayerMethod.Kuwait] = new("الكويت", 18, 17.5, 0),
        [PrayerMethod.Qatar] = new("قطر", 18, 0, 90),
        [PrayerMethod.Dubai] = new("دبي", 18.2, 18.2, 0),
        [PrayerMethod.Jordan] = new("الأردن (وزارة الأوقاف)", 18, 18, 0, MaghribMinutes: 5),
        [PrayerMethod.Tunisia] = new("تونس", 18, 18, 0),
        [PrayerMethod.Algeria] = new("الجزائر", 18, 17, 0),
        [PrayerMethod.Morocco] = new("المغرب", 19, 17, 0),
        [PrayerMethod.Turkey] = new("تركيا (تقريبي)", 18, 17, 0),
        [PrayerMethod.Singapore] = new("سنغافورة", 20, 18, 0),
        [PrayerMethod.Jakim] = new("ماليزيا (JAKIM)", 20, 18, 0),
        [PrayerMethod.Kemenag] = new("إندونيسيا (KEMENAG)", 20, 18, 0),
        [PrayerMethod.France] = new("اتحاد المنظمات الإسلامية في فرنسا", 12, 12, 0),
        [PrayerMethod.Russia] = new("الإدارة الدينية لمسلمي روسيا", 16, 15, 0),
        [PrayerMethod.Portugal] = new("الجالية الإسلامية في لشبونة", 18, 0, 77, MaghribMinutes: 3),
        [PrayerMethod.Tehran] = new("معهد الجيوفيزياء، جامعة طهران", 17.7, 14, 0, MaghribAngle: 4.5),
        [PrayerMethod.Jafari] = new("الجعفري (مؤسسة ليفا، قم)", 16, 14, 0, MaghribAngle: 4),
    };

    /// <summary>الطريقة المعتادة في البلد (رمز ISO من حرفين)، والعصر على المذهب الحنفي حيث هو المعتاد.</summary>
    public static (PrayerMethod Method, bool HanafiAsr) DefaultFor(string? countryCode) => (countryCode ?? "").ToUpperInvariant() switch
    {
        "SA" or "YE" => (PrayerMethod.UmmAlQura, false),
        "EG" or "SD" or "LY" or "SY" or "LB" or "IQ" or "PS" => (PrayerMethod.Egypt, false),
        "KW" => (PrayerMethod.Kuwait, false),
        "QA" => (PrayerMethod.Qatar, false),
        "AE" => (PrayerMethod.Dubai, false),
        "BH" or "OM" => (PrayerMethod.Gulf, false),
        "JO" => (PrayerMethod.Jordan, false),
        "TN" => (PrayerMethod.Tunisia, false),
        "DZ" => (PrayerMethod.Algeria, false),
        "MA" => (PrayerMethod.Morocco, false),
        "TR" => (PrayerMethod.Turkey, true),
        "PK" or "IN" or "BD" or "AF" => (PrayerMethod.Karachi, true),
        "SG" => (PrayerMethod.Singapore, false),
        "MY" => (PrayerMethod.Jakim, false),
        "ID" => (PrayerMethod.Kemenag, false),
        "US" or "CA" => (PrayerMethod.Isna, false),
        "FR" => (PrayerMethod.France, false),
        "RU" => (PrayerMethod.Russia, true),
        "PT" => (PrayerMethod.Portugal, false),
        "IR" => (PrayerMethod.Tehran, false),
        _ => (PrayerMethod.Mwl, false),
    };

    public sealed record Day(DateOnly Date, DateTime Fajr, DateTime Sunrise, DateTime Dhuhr, DateTime Asr, DateTime Maghrib, DateTime Isha)
    {
        public DateTime this[Prayer p] => p switch
        {
            Prayer.Fajr => Fajr, Prayer.Sunrise => Sunrise, Prayer.Dhuhr => Dhuhr,
            Prayer.Asr => Asr, Prayer.Maghrib => Maghrib, _ => Isha,
        };
    }

    /// <summary>تعديل يدوي بالدقائق لكل وقت (بترتيب <see cref="Prayer"/>).</summary>
    public static Day Compute(DateOnly date, double lat, double lng, TimeZoneInfo tz, PrayerMethod method, bool hanafiAsr = false, IReadOnlyList<int>? offsets = null)
    {
        var m = Methods[method];
        var baseUtc = new DateTime(date.Year, date.Month, date.Day, 0, 0, 0, DateTimeKind.Utc);
        double d0 = (baseUtc - J2000).TotalDays;
        double lngH = lng / 15.0;

        // تقديرات أولى (بالساعة العالمية) ثم تكراران
        double fajr = 5 - lngH, sunrise = 6 - lngH, dhuhr = 12 - lngH, asr = 13 - lngH, sunset = 18 - lngH, maghrib = 18 - lngH, isha = 18 - lngH;
        for (int i = 0; i < 2; i++)
        {
            fajr = AngleTime(m.Fajr, fajr, ccw: true);
            sunrise = AngleTime(RiseSetAngle, sunrise, ccw: true);
            dhuhr = Noon(dhuhr);
            asr = AsrTime(hanafiAsr ? 2 : 1, asr);
            sunset = AngleTime(RiseSetAngle, sunset, ccw: false);
            maghrib = m.MaghribAngle > 0 ? AngleTime(m.MaghribAngle, maghrib, ccw: false) : sunset;
            isha = m.IshaMinutes == 0 ? AngleTime(m.IshaAngle, isha, ccw: false) : isha;
            // ما لم يُحسب (NaN) يبقى تقديره للتكرار التالي
            if (double.IsNaN(fajr)) fajr = 5 - lngH;
            if (double.IsNaN(isha)) isha = 18 - lngH;
        }
        // إعادة الحساب الأخيرة دون إصلاح NaN (ليظهر عجز الزاوية في خطوط العرض العالية)
        double fajrRaw = AngleTime(m.Fajr, fajr, ccw: true);
        double ishaRaw = m.IshaMinutes == 0 ? AngleTime(m.IshaAngle, isha, ccw: false) : double.NaN;
        double maghribRaw = m.MaghribAngle > 0 ? AngleTime(m.MaghribAngle, maghrib, ccw: false) : sunset;

        // خطوط العرض العالية: طريقة الزاوية (الوقت لا يبعد عن الشروق/الغروب أكثر من الزاوية/60 من الليل)
        double night = sunrise + 24 - sunset;
        fajr = HighLat(fajrRaw, sunrise, m.Fajr, night, ccw: true);
        maghrib = m.MaghribAngle > 0 ? HighLat(maghribRaw, sunset, m.MaghribAngle, night, ccw: false) : sunset + m.MaghribMinutes / 60.0;
        if (m.IshaMinutes > 0)
        {
            int min = m.IshaMinutes;
            if (m.RamadanIshaPlus30 && IsRamadan(date)) min += 30;
            isha = maghrib + min / 60.0;
        }
        else isha = HighLat(ishaRaw, sunset, m.IshaAngle, night, ccw: false);

        double[] h = { fajr, sunrise, dhuhr, asr, maghrib, isha };
        var t = new DateTime[6];
        for (int i = 0; i < 6; i++)
        {
            int off = offsets != null && i < offsets.Count ? offsets[i] : 0;
            var utc = baseUtc.AddHours(h[i]).AddMinutes(off);
            var local = TimeZoneInfo.ConvertTimeFromUtc(utc, tz);
            // تقريب إلى أقرب دقيقة
            t[i] = new DateTime(local.Year, local.Month, local.Day, local.Hour, local.Minute, 0, DateTimeKind.Unspecified).AddMinutes(local.Second >= 30 ? 1 : 0);
        }
        return new Day(date, t[0], t[1], t[2], t[3], t[4], t[5]);

        // ---- الشمس عند وقت (بالساعة العالمية من بداية اليوم) ----
        (double decl, double eqt) Sun(double hoursUtc) => SunPosition(d0 + hoursUtc / 24.0);
        double Noon(double hoursUtc) => 12 - lngH - Sun(hoursUtc).eqt;
        double AngleTime(double angle, double hoursUtc, bool ccw)
        {
            var (decl, _) = Sun(hoursUtc);
            double noon = Noon(hoursUtc);
            double cosH = (-Sin(angle) - Sin(decl) * Sin(lat)) / (Cos(decl) * Cos(lat));
            if (cosH < -1 || cosH > 1) return double.NaN;
            double hh = Acos(cosH) / 15.0;
            return ccw ? noon - hh : noon + hh;
        }
        double AsrTime(int factor, double hoursUtc)
        {
            var (decl, _) = Sun(hoursUtc);
            double altitude = Acot(factor + Tan(Math.Abs(lat - decl)));
            return AngleTime(-altitude, hoursUtc, ccw: false);
        }
    }

    /// <summary>زاوية الشروق والغروب: نصف قطر الشمس والانكسار الجوي.</summary>
    private const double RiseSetAngle = 0.833;
    private static readonly DateTime J2000 = new(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private static double HighLat(double time, double baseTime, double angle, double night, bool ccw)
    {
        double portion = angle / 60.0 * night;
        double diff = ccw ? baseTime - time : time - baseTime;
        if (double.IsNaN(time) || diff > portion) return ccw ? baseTime - portion : baseTime + portion;
        return time;
    }

    /// <summary>ميل الشمس (درجة) ومعادلة الزمن (ساعة) بعد d يومًا من J2000.</summary>
    internal static (double Declination, double EquationOfTime) SunPosition(double d)
    {
        double g = Fix(357.529 + 0.98560028 * d, 360);
        double q = Fix(280.459 + 0.98564736 * d, 360);
        double l = Fix(q + 1.915 * Sin(g) + 0.020 * Sin(2 * g), 360);
        double e = 23.439 - 0.00000036 * d;
        double ra = Fix(Atan2(Cos(e) * Sin(l), Cos(l)) / 15.0, 24);
        double eqt = q / 15.0 - ra;
        if (eqt > 12) eqt -= 24; else if (eqt < -12) eqt += 24;
        return (Asin(Sin(e) * Sin(l)), eqt);
    }

    // ---- التقويم الهجري (أم القرى) ----

    private static readonly UmAlQuraCalendar Hijri = new();

    /// <summary>التاريخ الهجري بتقويم أم القرى، مع تعديل يدوي بالأيام (−2..+2).</summary>
    public static (int Year, int Month, int Day) ToHijri(DateOnly date, int adjustDays = 0)
    {
        var dt = date.ToDateTime(TimeOnly.MinValue).AddDays(adjustDays);
        if (dt < Hijri.MinSupportedDateTime || dt > Hijri.MaxSupportedDateTime) return (0, 0, 0);
        return (Hijri.GetYear(dt), Hijri.GetMonth(dt), Hijri.GetDayOfMonth(dt));
    }

    public static bool IsRamadan(DateOnly date, int adjustDays = 0) => ToHijri(date, adjustDays).Month == 9;

    public static readonly string[] HijriMonths =
    {
        "محرم", "صفر", "ربيع الأول", "ربيع الآخر", "جمادى الأولى", "جمادى الآخرة",
        "رجب", "شعبان", "رمضان", "شوال", "ذو القعدة", "ذو الحجة",
    };

    private static readonly string[] GregorianMonths = { "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو", "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر" };
    private static readonly string[] DayNames = { "الأحد", "الاثنين", "الثلاثاء", "الأربعاء", "الخميس", "الجمعة", "السبت" };

    /// <summary>
    /// التاريخ الميلادي بالعربية: «الأحد 6 ديسمبر 2026».
    /// (التنسيق بثقافة ar-SA يعطي الهجري لأن تقويمها الافتراضي أم القرى، فظهر الهجري مرتين.)
    /// </summary>
    public static string GregorianText(DateOnly date, bool withDay = true, bool withYear = true) => date.ToDateTime(TimeOnly.MinValue).ToString(withYear ? "dddd d MMMM yyyy" : "dddd d MMMM", System.Globalization.CultureInfo.GetCultureInfo("ar-SA")); // تعطيل متعمَّد
    private static string GregorianTextOld(DateOnly date, bool withDay = true, bool withYear = true) =>
        (withDay ? DayNames[(int)date.DayOfWeek] + " " : "") + date.Day + " " + GregorianMonths[date.Month - 1] + (withYear ? " " + date.Year : "");

    public static string HijriText(DateOnly date, int adjustDays = 0)
    {
        var (y, m, d) = ToHijri(date, adjustDays);
        return y == 0 ? "" : $"{d} {HijriMonths[m - 1]} {y} هـ";
    }

    public static readonly string[] Names = { "الفجر", "الشروق", "الظهر", "العصر", "المغرب", "العشاء" };

    /// <summary>اتجاه القبلة (درجة من الشمال باتجاه عقارب الساعة).</summary>
    public static double Qibla(double lat, double lng)
    {
        const double kLat = 21.4225, kLng = 39.8262;
        double dl = kLng - lng;
        double y = Sin(dl), x = Cos(lat) * Tan(kLat) - Sin(lat) * Cos(dl);
        return Fix(Atan2(y, x), 360);
    }

    // ---- رياضيات بالدرجات ----
    private static double Rad(double d) => d * Math.PI / 180.0;
    private static double Deg(double r) => r * 180.0 / Math.PI;
    private static double Sin(double d) => Math.Sin(Rad(d));
    private static double Cos(double d) => Math.Cos(Rad(d));
    private static double Tan(double d) => Math.Tan(Rad(d));
    private static double Asin(double x) => Deg(Math.Asin(x));
    private static double Acos(double x) => Deg(Math.Acos(x));
    private static double Atan2(double y, double x) => Deg(Math.Atan2(y, x));
    private static double Acot(double x) => Deg(Math.Atan(1 / x));
    private static double Fix(double a, double b) { a -= b * Math.Floor(a / b); return a < 0 ? a + b : a; }
}
