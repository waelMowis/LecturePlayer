/** «متزامن مع الكمبيوتر · الآن» / «منذ 5 د» */
export function syncLabel(at: Date | null, now = new Date()): string {
  if (!at) return "لم يتزامن بعد";
  const m = Math.round((now.getTime() - at.getTime()) / 60000);
  const ago = m < 1 ? "الآن" : m < 60 ? `منذ ${m} د` : m < 1440 ? `منذ ${Math.round(m / 60)} س` : `منذ ${Math.round(m / 1440)} يوم`;
  return `متزامن مع الكمبيوتر · ${ago}`;
}

/** متى فُتحت المحاضرة: «منذ 3 س» */
export function agoLabel(iso: string | undefined, now = new Date()): string {
  const t = iso ? Date.parse(iso) : NaN;
  if (!t) return "";
  const m = Math.round((now.getTime() - t) / 60000);
  return m < 1 ? "الآن" : m < 60 ? `منذ ${m} د` : m < 1440 ? `منذ ${Math.round(m / 60)} س` : `منذ ${Math.round(m / 1440)} يوم`;
}

/** «03 - Lesson 3 · LINQ in depth» ← «03 · LINQ in depth» */
export function lectureTitle(title: string): string {
  const m = title.match(/^(\d+)\s*[-–.]\s*(?:Lesson\s*\d+\s*·\s*)?(.*)$/i);
  return m ? `${m[1]} · ${m[2]}` : title;
}
/** «03 C# Advanced — Eng. Doaa Amin» ← «03 C# Advanced» */
export const shortName = (name: string) => name.split(/\s+[—–]\s+/)[0];
