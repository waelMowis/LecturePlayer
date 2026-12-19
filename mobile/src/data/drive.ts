// قراءة مكتبة «مسار» من Google Drive: مجلد «مسار» الذي يرفعه برنامج الكمبيوتر (Data/DriveMirror.cs)
// وفيه مجلد لكل مكتبة «مسار - ‹الاسم›» وبداخله ملف ‹الاسم›.lpl.
const API = "https://www.googleapis.com/drive/v3";

export interface RemoteLibrary { id: string; name: string; modifiedTime: string; folder: string }

async function get<T>(token: string, url: string): Promise<T> {
  const r = await fetch(url, { headers: { Authorization: `Bearer ${token}` } });
  if (!r.ok) throw new Error(`Drive ${r.status}: ${(await r.text()).slice(0, 200)}`);
  return (await r.json()) as T;
}

interface F { id: string; name: string; parents?: string[]; modifiedTime: string; mimeType: string }
const FOLDER = "application/vnd.google-apps.folder";

/** كل ملفات المكتبة (.lpl) تحت مجلد «مسار»، الأحدث أولًا. */
export async function findLibraries(token: string): Promise<RemoteLibrary[]> {
  const q = encodeURIComponent("trashed = false and (name contains '.lpl' or mimeType = '" + FOLDER + "')");
  const files: F[] = [];
  let page: string | undefined;
  do {
    const r = await get<{ files: F[]; nextPageToken?: string }>(token,
      `${API}/files?q=${q}&pageSize=1000&fields=nextPageToken,files(id,name,parents,modifiedTime,mimeType)${page ? `&pageToken=${page}` : ""}`);
    files.push(...r.files); page = r.nextPageToken;
  } while (page);

  const byId = new Map(files.map(f => [f.id, f]));
  const underRoot = (f: F): string | null => {   // اسم المجلد الأب إذا كان الملف داخل «مسار»
    let cur: F | undefined = f, parentName: string | null = null;
    for (let i = 0; i < 32 && cur; i++) {
      const p: F | undefined = cur.parents?.[0] ? byId.get(cur.parents[0]) : undefined;
      if (!p) return null;
      if (i === 0) parentName = p.name;
      if (p.name === "مسار" && p.mimeType === FOLDER) return parentName;
      cur = p;
    }
    return null;
  };
  return files
    .filter(f => f.mimeType !== FOLDER && f.name.toLowerCase().endsWith(".lpl"))
    .map(f => ({ f, folder: underRoot(f) }))
    .filter(x => x.folder !== null)
    .map(x => ({ id: x.f.id, name: x.f.name.replace(/\.lpl$/i, ""), modifiedTime: x.f.modifiedTime, folder: x.folder! }))
    .sort((a, b) => b.modifiedTime.localeCompare(a.modifiedTime));
}

export async function downloadText(token: string, fileId: string): Promise<string> {
  const r = await fetch(`${API}/files/${fileId}?alt=media`, { headers: { Authorization: `Bearer ${token}` } });
  if (!r.ok) throw new Error(`Drive ${r.status}`);
  return r.text();
}

/** رابط تشغيل ملف Drive مباشرة (للمشغّل في المرحلة 2). */
export const mediaUrl = (fileId: string) => `${API}/files/${fileId}?alt=media`;
