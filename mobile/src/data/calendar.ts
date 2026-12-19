// مواعيد «خطتي» من ملف المكتبة (CourseLibrary.Calendar) بنفس منطق Data/CalendarPlan.cs: Occurrences.
export interface CalendarEvent {
  id: string; title: string; kind?: string; start: string; end?: string | null; allDay?: boolean;
  courseId?: string | null; color?: string | null; repeat?: number[] | null; repeatWeeks?: number | null;
  repeatUntil?: string | null; done?: string[] | null; skip?: string[] | null; remind?: number | null;
}
export interface Occurrence { ev: CalendarEvent; start: Date; day: string; done: boolean }

// التاريخ في الملف وقت محلي بلا منطقة («2026-12-19T16:00:00»): يُقرأ محليًا
const local = (s: string) => { const m = s.match(/^(\d+)-(\d+)-(\d+)(?:T(\d+):(\d+))?/); return m ? new Date(+m[1], +m[2] - 1, +m[3], +(m[4] ?? 0), +(m[5] ?? 0)) : new Date(s); };
export const dayKey = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
const startOfDay = (d: Date) => new Date(d.getFullYear(), d.getMonth(), d.getDate());

export function occurrencesOn(events: CalendarEvent[] | undefined, day: Date): Occurrence[] {
  const key = dayKey(day), d0 = startOfDay(day);
  const out: Occurrence[] = [];
  for (const e of events ?? []) {
    const s = local(e.start);
    if (!e.repeat?.length) {
      if (dayKey(s) === key) out.push({ ev: e, start: s, day: key, done: !!e.done?.includes(key) });
      continue;
    }
    if (d0 < startOfDay(s) || !e.repeat.includes(day.getDay())) continue;
    if (e.repeatUntil && startOfDay(local(e.repeatUntil)) < d0) continue;
    if (e.skip?.includes(key)) continue;
    if (e.repeatWeeks && e.repeatWeeks > 1) {
      const weeks = Math.floor((d0.getTime() - startOfDay(s).getTime()) / (7 * 86400000));
      if (weeks % e.repeatWeeks !== 0) continue;
    }
    out.push({ ev: e, start: new Date(d0.getFullYear(), d0.getMonth(), d0.getDate(), s.getHours(), s.getMinutes()), day: key, done: !!e.done?.includes(key) });
  }
  return out.sort((a, b) => a.start.getTime() - b.start.getTime());
}

export function demoEvents(today: Date): CalendarEvent[] {
  const at = (h: number, m: number, plus = 0) => { const d = new Date(today); d.setDate(d.getDate() + plus); d.setHours(h, m, 0, 0);
    return `${dayKey(d)}T${String(h).padStart(2, "0")}:${String(m).padStart(2, "0")}:00`; };
  return [
    { id: "e1", title: "C# Advanced · 01", start: at(8, 30), color: "#2a74c9", done: [dayKey(today)], kind: "study" },
    { id: "e2", title: "مراجعة الفيزياء", start: at(16, 0), color: "#8250df", remind: 15, kind: "study" },
    { id: "e3", title: "ورد الحفظ · الكهف", start: at(20, 30), color: "#1a7f37", kind: "quran" },
    { id: "e4", title: "اختبار الفصل الثاني", start: at(10, 0, 5), color: "#c42b1c" },
    { id: "e5", title: "مراجعة", start: at(18, 0, -4), color: "#1a7f37" },
  ];
}
