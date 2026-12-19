import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from "react";
import * as Auth from "./auth";
import { downloadText, findLibraries } from "./drive";
import { parseLibrary, type CourseLibrary, type VideoItem } from "./library";
import { demoDownloaded, demoLibrary } from "./demo";
import { readJson, removeJson, writeJson } from "./store";

/** none = لم يدخل بعد (شاشة الدخول)، demo = مكتبة تجريبية، drive = مكتبته من Google Drive. */
export type Mode = "none" | "demo" | "drive";

interface Session { mode: Mode; account?: Auth.Account | null; libraryId?: string; syncedAt?: string }

interface Ctx {
  mode: Mode;
  account: Auth.Account | null;
  lib: CourseLibrary | null;
  syncedAt: Date | null;
  busy: boolean;
  error: string | null;
  isDownloaded: (v: VideoItem) => boolean;
  signIn: () => Promise<void>;
  useDemo: () => void;
  refresh: () => Promise<void>;
  signOut: () => Promise<void>;
}

const LibraryCtx = createContext<Ctx | null>(null);
const SESSION = "session.json", CACHE = "library-cache.json";

export function LibraryProvider({ children, demo }: { children: ReactNode; demo?: boolean }) {
  const saved = useMemo(() => (demo ? { mode: "demo" as Mode } : readJson<Session>(SESSION) ?? { mode: "none" as Mode }), [demo]);
  const [session, setSession] = useState<Session>(saved);
  const [lib, setLib] = useState<CourseLibrary | null>(() =>
    saved.mode === "demo" ? demoLibrary() : saved.mode === "drive" ? readJson<CourseLibrary>(CACHE) : null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const save = (s: Session) => { setSession(s); if (!demo) writeJson(SESSION, s); };

  const pull = useCallback(async (s: Session) => {
    setBusy(true); setError(null);
    try {
      const token = await Auth.accessToken();
      const libs = await findLibraries(token);
      if (!libs.length) throw new Error("لم نجد مكتبة «مسار» في Google Drive لهذا الحساب. افتح «مسار» على الكمبيوتر وفعّل «زامن حسابي» بنفس الحساب.");
      const pick = libs.find(l => l.id === s.libraryId) ?? libs[0];
      const parsed = parseLibrary(await downloadText(token, pick.id));
      setLib(parsed); writeJson(CACHE, parsed);
      save({ ...s, mode: "drive", libraryId: pick.id, syncedAt: new Date().toISOString() });
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setBusy(false);
    }
  }, []); // eslint-disable-line react-hooks/exhaustive-deps

  // فتح التطبيق: دخول صامت ثم جلب أحدث نسخة من المكتبة
  useEffect(() => {
    if (session.mode !== "drive") return;
    Auth.restore().then(a => { if (a) pull({ ...session, account: a }); }).catch(() => {});
  }, []); // eslint-disable-line react-hooks/exhaustive-deps

  const value: Ctx = {
    mode: session.mode,
    account: session.account ?? null,
    lib,
    syncedAt: session.syncedAt ? new Date(session.syncedAt) : null,
    busy, error,
    isDownloaded: v => (session.mode === "demo" ? !!v.driveId && demoDownloaded.has(v.driveId) : false),
    signIn: async () => {
      setError(null);
      try {
        const a = await Auth.signIn();
        if (!a) return;
        // الجلسة تُحفظ داخل pull بعد نجاح قراءة المكتبة فقط، فيبقى الخطأ ظاهرًا في شاشة الدخول
        await pull({ mode: "drive", account: a });
      } catch (e) {
        setError(e instanceof Error ? e.message : String(e));
      }
    },
    useDemo: () => { save({ mode: "demo" }); setLib(demoLibrary()); },
    refresh: async () => { if (session.mode === "drive") await pull(session); },
    signOut: async () => {
      await Auth.signOut().catch(() => {});
      removeJson(CACHE); save({ mode: "none" }); setLib(null);
    },
  };
  return <LibraryCtx.Provider value={value}>{children}</LibraryCtx.Provider>;
}

export function useLibrary(): Ctx {
  const c = useContext(LibraryCtx);
  if (!c) throw new Error("useLibrary خارج LibraryProvider");
  return c;
}
