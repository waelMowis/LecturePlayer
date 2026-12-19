// المواقيت تُحسب على الجوال نفسه (بلا إنترنت). طريقة أم القرى، والموقع الافتراضي الرياض حتى يُضاف تحديد الموقع (المرحلة 3).
import { CalculationMethod, Coordinates, PrayerTimes } from "adhan";

export interface City { name: string; lat: number; lng: number }
export const defaultCity: City = { name: "الرياض", lat: 24.7136, lng: 46.6753 };

export interface PrayerSlot { key: "fajr" | "sunrise" | "dhuhr" | "asr" | "maghrib" | "isha"; name: string; time: Date }

const names: Record<PrayerSlot["key"], string> = { fajr: "الفجر", sunrise: "الشروق", dhuhr: "الظهر", asr: "العصر", maghrib: "المغرب", isha: "العشاء" };

export function prayersFor(day: Date, city: City = defaultCity): PrayerSlot[] {
  const p = new PrayerTimes(new Coordinates(city.lat, city.lng), day, CalculationMethod.UmmAlQura());
  return (["fajr", "sunrise", "dhuhr", "asr", "maghrib", "isha"] as const).map(k => ({ key: k, name: names[k], time: p[k] }));
}

/** الصلاة القادمة (الشروق لا يُعد صلاة). بعد العشاء: فجر الغد. */
export function nextPrayer(now: Date, city: City = defaultCity): PrayerSlot {
  const today = prayersFor(now, city).filter(p => p.key !== "sunrise");
  const n = today.find(p => p.time > now);
  if (n) return n;
  const tomorrow = new Date(now); tomorrow.setDate(now.getDate() + 1);
  return prayersFor(tomorrow, city)[0];
}

/** «2:47 م» */
export function fmtTime(d: Date, withPeriod = true): string {
  let h = d.getHours(); const m = d.getMinutes();
  const pm = h >= 12; h = h % 12 || 12;
  return `${h}:${String(m).padStart(2, "0")}${withPeriod ? (pm ? " م" : " ص") : ""}`;
}

/** «59:12» أو «1:05:30» */
export function fmtCountdown(ms: number): string {
  const s = Math.max(0, Math.floor(ms / 1000)), h = Math.floor(s / 3600), m = Math.floor((s % 3600) / 60), x = s % 60;
  return h ? `${h}:${String(m).padStart(2, "0")}:${String(x).padStart(2, "0")}` : `${m}:${String(x).padStart(2, "0")}`;
}

// ------------------------------------------------------------------ التاريخ

const gMonths = ["يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو", "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر"];
const days = ["الأحد", "الاثنين", "الثلاثاء", "الأربعاء", "الخميس", "الجمعة", "السبت"];
const hMonths = ["محرم", "صفر", "ربيع الأول", "ربيع الآخر", "جمادى الأولى", "جمادى الآخرة", "رجب", "شعبان", "رمضان", "شوال", "ذو القعدة", "ذو الحجة"];

/** «السبت 19 ديسمبر» */
export const fmtGregorian = (d: Date) => `${days[d.getDay()]} ${d.getDate()} ${gMonths[d.getMonth()]}`;

/** التاريخ الهجري (أم القرى من النظام إن توفّر، وإلا الحساب الجدولي). */
export function hijri(d: Date): { day: number; month: number; year: number } {
  try {
    const parts = new Intl.DateTimeFormat("en-u-ca-islamic-umalqura-nu-latn", { day: "numeric", month: "numeric", year: "numeric" }).formatToParts(d);
    const get = (t: string) => Number(parts.find(p => p.type === t)?.value);
    const r = { day: get("day"), month: get("month"), year: get("year") };
    if (r.day && r.month && r.year > 1400) return r;
  } catch { /* الحساب الجدولي */ }
  const jd = Math.floor(d.getTime() / 86400000) + 2440588;
  let l = jd - 1948440 + 10632;
  const n = Math.floor((l - 1) / 10631); l = l - 10631 * n + 354;
  const j = Math.floor((10985 - l) / 5316) * Math.floor((50 * l) / 17719) + Math.floor(l / 5670) * Math.floor((43 * l) / 15238);
  l = l - Math.floor((30 - j) / 15) * Math.floor((17719 * j) / 50) - Math.floor(j / 16) * Math.floor((15238 * j) / 43) + 29;
  const month = Math.floor((24 * l) / 709), day = l - Math.floor((709 * month) / 24), year = 30 * n + j - 30;
  return { day, month, year };
}
export const fmtHijri = (d: Date) => { const h = hijri(d); return `${h.day} ${hMonths[h.month - 1]} ${h.year}`; };

export function greeting(d: Date): string {
  const h = d.getHours();
  return h < 12 ? "صباح الخير" : "مساء الخير";
}
