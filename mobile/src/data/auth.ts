// الدخول بحساب Google (نفس مشروع Google Cloud «Masar» الذي يستخدمه برنامج الكمبيوتر، بصلاحية drive.file نفسها).
import { Platform } from "react-native";
import Constants from "expo-constants";

export const DRIVE_SCOPE = "https://www.googleapis.com/auth/drive.file";

export interface Account { email: string; name: string | null; photo: string | null }

type GS = typeof import("@react-native-google-signin/google-signin");
let gs: GS | null = null;
function lib(): GS | null {
  if (Platform.OS === "web") return null;
  if (!gs) gs = require("@react-native-google-signin/google-signin") as GS;
  return gs;
}

const webClientId = (Constants.expoConfig?.extra as { googleWebClientId?: string } | undefined)?.googleWebClientId ?? "";
/** الدخول جاهز فقط بعد إضافة معرّف العميل في app.json (extra.googleWebClientId). */
export const signInConfigured = Platform.OS !== "web" && webClientId.length > 0;

let configured = false;
function setup(): GS {
  const g = lib();
  if (!g) throw new Error("الدخول بحساب Google غير متاح هنا");
  if (!configured) { g.GoogleSignin.configure({ webClientId, scopes: [DRIVE_SCOPE] }); configured = true; }
  return g;
}

export async function signIn(): Promise<Account | null> {
  const g = setup();
  let r;
  try {
    await g.GoogleSignin.hasPlayServices({ showPlayServicesUpdateDialog: true });
    r = await g.GoogleSignin.signIn();
  } catch (e) {
    throw new Error(signInMessage(e));
  }
  if (r.type !== "success") return null;
  const u = r.data.user;
  return { email: u.email, name: u.name, photo: u.photo };
}

/** دخول صامت بالحساب السابق عند فتح التطبيق. */
export async function restore(): Promise<Account | null> {
  if (!signInConfigured) return null;
  const g = setup();
  if (!g.GoogleSignin.hasPreviousSignIn()) return null;
  const r = await g.GoogleSignin.signInSilently();
  if (r.type !== "success") return null;
  const u = r.data.user;
  return { email: u.email, name: u.name, photo: u.photo };
}

export async function accessToken(): Promise<string> {
  const g = setup();
  return (await g.GoogleSignin.getTokens()).accessToken;
}

export async function signOut(): Promise<void> {
  const g = lib();
  if (g && configured) await g.GoogleSignin.signOut();
}

/** رسالة مفهومة لأخطاء الدخول الشائعة (الرمز يظهر بين قوسين للدعم). */
function signInMessage(e: unknown): string {
  const code = String((e as { code?: unknown })?.code ?? "");
  const g = lib();
  const sc = g?.statusCodes;
  if (code === "10" || code === "DEVELOPER_ERROR")
    return "إعداد Google لهذا التطبيق غير مكتمل (اسم الحزمة أو بصمة SHA-1 في مشروع Masar). (10)";
  if (sc && code === sc.PLAY_SERVICES_NOT_AVAILABLE) return "خدمات Google Play غير متاحة على هذا الجهاز.";
  if (code === "7" || code === "NETWORK_ERROR") return "تعذّر الاتصال بالإنترنت. حاول مرة أخرى. (7)";
  const msg = e instanceof Error ? e.message : String(e);
  return `تعذّر الدخول بحساب Google: ${msg}${code ? ` (${code})` : ""}`;
}
