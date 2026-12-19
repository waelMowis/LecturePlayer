// ألوان «مسار» من برنامج الكمبيوتر (src/LecturePlayer/UI/Palette.cs) بنفس أسمائها،
// ومعها ألوان التصميم المعتمد للجوال (designs/mobile/common.css).

export type ThemeKey = "dark" | "light" | "blue" | "sepia";

export interface Palette {
  key: ThemeKey;
  name: string;
  dark: boolean;
  back: string;
  panel: string;
  panelLight: string;
  border: string;
  text: string;
  muted: string;
  strong: string;
  accent: string;
  success: string;
  danger: string;
  warning: string;
  gold: string;
  weekend: string;
  course: string;
}

export const palettes: Record<ThemeKey, Palette> = {
  dark: {
    key: "dark", name: "غامق", dark: true,
    back: "#1b1b1d", panel: "#202022", panelLight: "#303034", border: "#36363a",
    text: "#cccccc", muted: "#9d9d9d", strong: "#ffffff", accent: "#0078d4",
    success: "#89d185", danger: "#f14c4c", warning: "#f0b45a", gold: "#dcb67a", weekend: "#e58a7a", course: "#b180d7",
  },
  light: {
    key: "light", name: "فاتح", dark: false,
    back: "#f7f8fa", panel: "#ffffff", panelLight: "#eceef2", border: "#d8dce2",
    text: "#1f2328", muted: "#5c6470", strong: "#111418", accent: "#0067c0",
    success: "#1a7f37", danger: "#c42b1c", warning: "#a15c00", gold: "#b7791f", weekend: "#b4432f", course: "#8250df",
  },
  blue: {
    key: "blue", name: "أزرق", dark: true,
    back: "#0f1d31", panel: "#12233a", panelLight: "#1c3352", border: "#23406a",
    text: "#dbe7f5", muted: "#93a9c4", strong: "#ffffff", accent: "#2a74c9",
    success: "#7fd18b", danger: "#ff6b6b", warning: "#f0b45a", gold: "#e3bb72", weekend: "#ff8f80", course: "#b99cf0",
  },
  sepia: {
    key: "sepia", name: "ورقي", dark: false,
    back: "#fbf6ea", panel: "#f7f0df", panelLight: "#ece2c9", border: "#d6c8a8",
    text: "#2e2618", muted: "#6b5f4b", strong: "#1c160c", accent: "#8a5a1c",
    success: "#3f7a36", danger: "#a8321f", warning: "#94560a", gold: "#a8721f", weekend: "#a8321f", course: "#7a4f9a",
  },
};

export const themeOrder: ThemeKey[] = ["dark", "light", "blue", "sepia"];

// --------------------------------------------------------------- مزج الألوان (مثل color-mix في التصميم)

function hex(c: string): [number, number, number] {
  const h = c.replace("#", "");
  return [parseInt(h.slice(0, 2), 16), parseInt(h.slice(2, 4), 16), parseInt(h.slice(4, 6), 16)];
}
const to2 = (n: number) => Math.round(Math.max(0, Math.min(255, n))).toString(16).padStart(2, "0");

/** نسبة p من a والباقي من b (مثل color-mix(in srgb, a p%, b)). */
export function mix(a: string, p: number, b: string): string {
  const x = hex(a), y = hex(b);
  return "#" + [0, 1, 2].map(i => to2(x[i] * p + y[i] * (1 - p))).join("");
}

/** اللون بشفافية (مثل color-mix(in srgb, a p%, transparent)). */
export function alpha(a: string, p: number): string {
  return a + to2(p * 255);
}

/** ألوان مشتقة تستخدمها الشاشات (نفس متغيرات التصميم: surface و raise و hair و track و tint). */
export function tokens(p: Palette) {
  const light = !p.dark;
  return {
    ...p,
    surface: p.key === "sepia" ? "#fffaf0" : light ? p.panel : mix(p.panelLight, 0.42, p.panel),
    raise: mix(p.panelLight, 0.8, p.panel),
    hair: alpha(p.strong, 0.09),
    track: alpha(p.strong, 0.12),
    tint: alpha(p.accent, light ? 0.12 : 0.2),
    tabBack: alpha(p.panel, 0.96),
  };
}
export type Tokens = ReturnType<typeof tokens>;
