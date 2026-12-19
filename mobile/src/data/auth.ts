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
  await g.GoogleSignin.hasPlayServices({ showPlayServicesUpdateDialog: true });
  const r = await g.GoogleSignin.signIn();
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
