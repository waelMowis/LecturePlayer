// وضع التصوير (على الويب فقط): ?theme=dark&demo=1&drawer=1 لتصوير الشاشات من الكود الحقيقي ومقارنتها بالتصميم.
import { Platform } from "react-native";
import type { ThemeKey } from "../theme/palettes";

const q = Platform.OS === "web" && typeof location !== "undefined" ? new URLSearchParams(location.search) : null;
export const shot = {
  on: !!q?.get("shot"),
  theme: (q?.get("theme") ?? undefined) as ThemeKey | undefined,
  demo: q?.get("demo") === "1",
  drawer: q?.get("drawer") === "1",
  /** وقت ثابت للتصوير (مثل التصميم: السبت 19 ديسمبر 1:47 م). */
  now: q?.get("now") ? new Date(q.get("now")!) : null,
};

export const clock = () => shot.now ?? new Date();
