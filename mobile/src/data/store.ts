// حفظ بسيط لملفات JSON على الجوال (إعدادات، نسخة المكتبة المحفوظة). على الويب (للمعاينة فقط) localStorage.
import { Platform } from "react-native";
import { File, Paths } from "expo-file-system";

const web = Platform.OS === "web";

export function readJson<T>(name: string): T | null {
  try {
    if (web) {
      const s = globalThis.localStorage?.getItem("masar:" + name);
      return s ? (JSON.parse(s) as T) : null;
    }
    const f = new File(Paths.document, name);
    return f.exists ? (JSON.parse(f.textSync()) as T) : null;
  } catch {
    return null;
  }
}

export function writeJson(name: string, value: unknown): void {
  try {
    const text = JSON.stringify(value);
    if (web) { globalThis.localStorage?.setItem("masar:" + name, text); return; }
    const f = new File(Paths.document, name);
    if (!f.exists) f.create({ intermediates: true });
    f.write(text);
  } catch {
    // الحفظ يفشل بصمت: البيانات تُجلب من Drive مرة أخرى
  }
}

export function removeJson(name: string): void {
  try {
    if (web) { globalThis.localStorage?.removeItem("masar:" + name); return; }
    const f = new File(Paths.document, name);
    if (f.exists) f.delete();
  } catch { /* لا شيء */ }
}
