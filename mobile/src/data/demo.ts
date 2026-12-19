// مكتبة تجريبية (نفس محتوى التصميم المعتمد): تُعرض قبل ربط حساب Google، ولتصوير الشاشات.
import type { Course, CourseLibrary, VideoItem } from "./library";

import { clock } from "../ui/shot";

const now = clock().getTime();
const ago = (h: number) => new Date(now - h * 3600_000).toISOString();
const min = (m: number) => m * 60_000;

function v(title: string, durMin: number, o: Partial<VideoItem> = {}): VideoItem {
  return { path: `D:\\Courses\\${title}.mp4`, title, durationMs: min(durMin), lastPositionMs: 0, watched: false, updatedUtc: ago(400), ...o };
}
const series = (n: number, from: number, prefix: string, o: (i: number) => Partial<VideoItem>) =>
  Array.from({ length: n }, (_, i) => v(`${String(from + i).padStart(2, "0")} - ${prefix} ${from + i}`, 35 + ((i * 7) % 20), o(i)));

function course(id: string, name: string, color: string, videos: VideoItem[], extra: Partial<Course> = {}): Course {
  return { id, name, colorHex: color, groups: [{ id: id + "-g", name: "المحاضرات", videos }], status: 0, ...extra };
}

export function demoLibrary(): CourseLibrary {
  const csharp = [
    v("01 - Lesson 1 · Delegates & Events", 41, { watched: true, driveId: "d1", updatedUtc: ago(30) }),
    v("02 - Lesson 2 · Generics", 39, { watched: true, driveId: "d2", updatedUtc: ago(28) }),
    v("03 - Lesson 3 · LINQ in depth", 41.08, { lastPositionMs: min(18.7), driveId: "d3", updatedUtc: ago(3) }),
    v("04 - Lesson 4 · Async & Await", 38, { driveId: "d4" }),
    v("05 - Lesson 5 · Reflection", 44, { driveId: "d5" }),
    v("06 - Lesson 6 · Attributes", 40),
    { ...v("07 - Lesson 7 · Span & Memory", 51), path: "https://www.youtube.com/watch?v=demo7" },
    ...series(5, 8, "Lesson", () => ({ driveId: "dx" })),
  ];
  return {
    version: 2, name: "مكتبتي (تجريبية)",
    topics: [{ id: "t1", name: "برمجة", colorHex: "#2a74c9" }, { id: "t2", name: "فيزياء" }, { id: "t3", name: "قرآن" }],
    courses: [
      course("c1", "03 C# Advanced — Eng. Doaa Amin", "#2a74c9", csharp, { topicId: "t1", instructor: "Eng. Doaa Amin" }),
      course("c2", "Asp.Net Workshops", "#0e7c86", series(9, 1, "Workshop", i => ({ watched: i < 7, driveId: "w" + i, updatedUtc: ago(50 - i) })), { topicId: "t1" }),
      course("c3", "فيزياء · الفصل الثاني", "#8250df", series(20, 1, "المحاضرة", i => ({ watched: i < 11, driveId: "p" + i, updatedUtc: ago(70 - i) })), { topicId: "t2" }),
      course("c4", "تفسير جزء عمّ", "#1a7f37", series(37, 1, "الدرس", i => ({ watched: i < 18, path: `https://www.youtube.com/watch?v=t${i}`, updatedUtc: ago(90 - i) })), { topicId: "t3" }),
      course("c5", "Data Structures", "#c4632b", series(16, 1, "Lecture", () => ({})), { topicId: "t1", status: 1 }),
      course("c6", "English Grammar", "#b4432f", series(24, 1, "Unit", i => ({ watched: true, path: `https://www.youtube.com/watch?v=e${i}`, updatedUtc: ago(500) }))),
    ],
  };
}

/** المحاضرات المحمّلة في المكتبة التجريبية. */
export const demoDownloaded = new Set(["d4", ...Array.from({ length: 9 }, (_, i) => "w" + i), ...Array.from({ length: 20 }, (_, i) => "p" + i)]);
