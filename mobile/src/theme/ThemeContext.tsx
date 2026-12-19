import { createContext, useContext, useMemo, useState, type ReactNode } from "react";
import { useColorScheme } from "react-native";
import { palettes, tokens, type ThemeKey, type Tokens } from "./palettes";
import { readJson, writeJson } from "../data/store";

/** «auto» = غامق أو فاتح حسب الجوال (مثل «تلقائي» في برنامج الكمبيوتر). */
export type ThemeChoice = ThemeKey | "auto";

interface Ctx { t: Tokens; choice: ThemeChoice; setChoice: (c: ThemeChoice) => void }
const ThemeCtx = createContext<Ctx | null>(null);

const FILE = "theme.json";

export function ThemeProvider({ children, force }: { children: ReactNode; force?: ThemeKey }) {
  const scheme = useColorScheme();
  const [choice, setChoiceState] = useState<ThemeChoice>(() => readJson<{ choice: ThemeChoice }>(FILE)?.choice ?? "auto");
  const key: ThemeKey = force ?? (choice === "auto" ? (scheme === "light" ? "light" : "dark") : choice);
  const value = useMemo<Ctx>(() => ({
    t: tokens(palettes[key]),
    choice,
    setChoice: c => { setChoiceState(c); writeJson(FILE, { choice: c }); },
  }), [key, choice]);
  return <ThemeCtx.Provider value={value}>{children}</ThemeCtx.Provider>;
}

export function useTheme(): Ctx {
  const c = useContext(ThemeCtx);
  if (!c) throw new Error("useTheme خارج ThemeProvider");
  return c;
}
