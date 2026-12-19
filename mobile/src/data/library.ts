// شكل ملف المكتبة (.lpl) كما يكتبه برنامج الكمبيوتر (src/LecturePlayer/Data/Models.cs، JSON بأسماء camelCase).
// الجوال يقرأ الحقول التي يحتاجها فقط، ويُبقي الباقي كما هو عند الكتابة (المرحلة 2).

export interface VideoItem {
  path: string;
  relativePath?: string | null;
  title: string;
  durationMs: number;
  lastPositionMs: number;
  watched: boolean;
  watchedUtc?: string | null;
  notes?: string | null;
  driveId?: string | null;
  updatedUtc: string;
  [k: string]: unknown;
}
export interface LectureGroup { id: string; name: string; videos: VideoItem[]; [k: string]: unknown }
export interface Topic { id: string; name: string; colorHex?: string | null; [k: string]: unknown }
/** 0 جارية، 1 مخطط لها، 2 متوقفة، 3 مكتملة (CourseStatus). */
export type CourseStatus = 0 | 1 | 2 | 3;
export interface Course {
  id: string; name: string; colorHex?: string | null; groups: LectureGroup[];
  topicId?: string | null; status?: CourseStatus; instructor?: string | null; rate?: number | null;
  [k: string]: unknown;
}
export interface CourseLibrary {
  version: number; name: string; topics: Topic[]; courses: Course[];
  lastVideoPath?: string | null;
  [k: string]: unknown;
}

// ------------------------------------------------------------------ أين يُشغَّل الفيديو على الجوال

/** drive = في Drive (يُشغَّل ويُحمَّل)، online = يوتيوب أو رابط، pc = ملف على الكمبيوتر فقط. */
export type Where = "drive" | "online" | "pc";
export const isUrl = (p: string) => /^https?:\/\//i.test(p);
export function whereOf(v: VideoItem): Where {
  if (v.driveId) return "drive";
  if (isUrl(v.path)) return "online";
  return "pc";
}

// ------------------------------------------------------------------ حسابات العرض

export const allVideos = (c: Course) => c.groups.flatMap(g => g.videos);

export function courseProgress(c: Course) {
  const vids = allVideos(c);
  const total = vids.length;
  const done = vids.filter(v => v.watched).length;
  const leftMs = vids.filter(v => !v.watched).reduce((s, v) => s + Math.max(0, v.durationMs - v.lastPositionMs), 0);
  const totalMs = vids.reduce((s, v) => s + v.durationMs, 0);
  return { total, done, pct: total ? Math.round((done / total) * 100) : 0, leftMs, totalMs };
}

/** حالة الدورة على الجوال: الأغلب يحدد (محمّلة إذا كل ما يُشغَّل محمّل، وإلا أونلاين، وإلا على الكمبيوتر فقط). */
export function courseWhere(c: Course, downloaded: (v: VideoItem) => boolean): "dl" | "cloud" | "pc" {
  const vids = allVideos(c);
  const playable = vids.filter(v => whereOf(v) !== "pc");
  if (!playable.length) return "pc";
  return playable.every(v => whereOf(v) === "drive" && downloaded(v)) ? "dl" : "cloud";
}

const swatches = ["#2a74c9", "#0e7c86", "#8250df", "#1a7f37", "#c4632b", "#b4432f", "#a8721f", "#5b6fd6"];
function hash(s: string) { let h = 0; for (const ch of s) h = (h * 31 + ch.charCodeAt(0)) | 0; return Math.abs(h); }

export function courseColor(c: Course, lib?: CourseLibrary): string {
  const own = c.colorHex ?? lib?.topics.find(t => t.id === c.topicId)?.colorHex;
  return own && /^#[0-9a-f]{6}$/i.test(own) ? own : swatches[hash(c.id) % swatches.length];
}

/** حروف الغلاف: «03 C# Advanced» ← «C#»، «فيزياء الفصل الثاني» ← «فيز». */
export function courseInitials(name: string): string {
  const words = name.split(/\s+[—–|]\s+/)[0].replace(/[·\-]/g, " ").split(/\s+/).filter(w => w && !/^\d+$/.test(w));
  const w = words[0] ?? name;
  if (/^[a-z]/i.test(w)) {
    if (w.length <= 3) return w.toUpperCase();                       // C#
    if (w.includes(".")) return w.split(".")[0].slice(0, 3).toUpperCase(); // Asp.Net ← ASP
    return words.length > 1 ? (w[0] + words[1][0]).toUpperCase() : w.slice(0, 2).toUpperCase(); // Data Structures ← DS
  }
  return w.length <= 4 ? w : w.slice(0, 3);
}

export function fmtDuration(ms: number): string {
  const m = Math.round(ms / 60000);
  if (m < 60) return `${m} د`;
  const h = Math.floor(m / 60), r = m % 60;
  return r ? `${h} س ${r} د` : `${h} س`;
}
export function fmtClock(ms: number): string {
  const s = Math.floor(ms / 1000), h = Math.floor(s / 3600), m = Math.floor((s % 3600) / 60), x = s % 60;
  const mm = String(m).padStart(h ? 2 : 1, "0"), ss = String(x).padStart(2, "0");
  return h ? `${h}:${mm}:${ss}` : `${mm}:${ss}`;
}

const ts = (s?: string | null) => (s ? Date.parse(s) || 0 : 0);

/** «تابع من حيث توقفت»: آخر محاضرة اتفتحت ولم تكتمل (من أي جهاز). */
export function resumePoint(lib: CourseLibrary): { course: Course; video: VideoItem; index: number } | null {
  let best: { course: Course; video: VideoItem; index: number } | null = null;
  for (const c of lib.courses) {
    const vids = allVideos(c);
    vids.forEach((v, i) => {
      if (v.watched || v.lastPositionMs <= 0) return;
      if (!best || ts(v.updatedUtc) > ts(best.video.updatedUtc)) best = { course: c, video: v, index: i };
    });
  }
  return best;
}

/** الدورات الجارية أولًا، ثم الباقي؛ وداخل كل مجموعة الأحدث نشاطًا. */
export function sortedCourses(lib: CourseLibrary): Course[] {
  const last = (c: Course) => Math.max(0, ...allVideos(c).map(v => ts(v.updatedUtc)));
  return [...lib.courses].sort((a, b) => (statusRank(a) - statusRank(b)) || (last(b) - last(a)));
}
const statusRank = (c: Course) => {
  const p = courseProgress(c);
  if (p.total && p.done === p.total) return 3;
  return c.status === 3 ? 3 : c.status === 2 ? 2 : 0;
};
export const isDone = (c: Course) => { const p = courseProgress(c); return (p.total > 0 && p.done === p.total) || c.status === 3; };
export const isActive = (c: Course) => !isDone(c) && (c.status ?? 0) === 0 && courseProgress(c).done + allVideos(c).filter(v => v.lastPositionMs > 0).length > 0;

export function parseLibrary(json: string): CourseLibrary {
  const raw = JSON.parse(json) as Partial<CourseLibrary>;
  return {
    ...raw,
    version: raw.version ?? 2,
    name: raw.name ?? "مكتبتي",
    topics: raw.topics ?? [],
    courses: (raw.courses ?? []).map(c => ({ ...c, groups: (c.groups ?? []).map(g => ({ ...g, videos: g.videos ?? [] })) })),
  } as CourseLibrary;
}
