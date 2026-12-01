using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// فحوص «المكتبة في مجلد واحد» (المعرّف F-): الجمع، والإرجاع عند التعذّر، والمكتبات المشتركة في مجلد، وفتح المكان القديم،
/// والجمع من داخل البرنامج. كلها في مجلدات مؤقتة داخل مجلد التدقيق.
/// </summary>
internal sealed partial class MainForm
{
    private void RunPackageChecks(Action<string, string, Func<string?>> A, string dir, string libPath, Func<Func<Task>, bool> RunTask)
    {
        string root = Path.Combine(dir, "مجلد واحد");
        int n = 0;
        string Fresh() { string d = Path.Combine(root, "حالة" + (++n)); if (Directory.Exists(d)) Directory.Delete(d, true); Directory.CreateDirectory(d); return d; }
        static void Touch(string f, string text = "x") { Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, text); }
        static string Snapshot(string d) => string.Join("\n", Directory.EnumerateFileSystemEntries(d, "*", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(d, p) + (File.Exists(p) ? ":" + new FileInfo(p).Length + ":" + File.ReadAllText(p).GetHashCode() : "/"))
            .OrderBy(x => x, StringComparer.Ordinal));
        static string Esc(string s) => s.Replace("\\", "\\\\");

        // مكتبة بكل ما يحفظه «مسار» بجوارها + مجلد وملف للمستخدم
        (string Lib, string Rec, string Board, string Route) Build(string d, string name)
        {
            string rec = Path.Combine(d, "تسجيلاتي", "تسجيل.wav"), board = Path.Combine(d, "سبوراتي", "سبورة.json"), route = Path.Combine(d, "ROUTE");
            Touch(rec, "rec"); Touch(board, "{}"); Touch(Path.Combine(route, "v.mp4"), "user video"); Touch(Path.Combine(d, "ملاحظاتي.txt"), "mine");
            Touch(Path.Combine(d, "دفاتري", "دفتر.json"), "{}"); Touch(Path.Combine(d, "شروحاتي", "كتاب.pdf"), "%PDF");
            Touch(Path.Combine(d, "فيديوهات العروض", "عرض.mp4"), "mp4");
            Touch(Path.Combine(d, name + ".annotations", "b1.json"), "{}");
            Touch(Path.Combine(d, name + ".sessions.PC1.jsonl"), "{\"videoPath\":\"" + Esc(rec) + "\",\"s\":1}\n{\"videoPath\":\"" + Esc(Path.Combine(route, "v.mp4")) + "\",\"s\":2}\n");
            Touch(Path.Combine(d, name + ".sessions.PC2.jsonl"), "{\"s\":3}\n");
            Touch(Path.Combine(d, "transcripts", TranscriptStore.Hash(rec.ToUpperInvariant()) + ".vtt"), "WEBVTT");
            var lib = new CourseLibrary { Name = name };
            lib.Courses.Add(new Course { Name = "تسجيلاتي", Groups = { new LectureGroup { Name = "م", Videos = { new VideoItem { Path = rec, Title = "تسجيل" } } } } });
            lib.Courses.Add(new Course { Name = "ROUTE", Groups = { new LectureGroup { Name = "م", SourceFolder = route, Videos = { new VideoItem { Path = Path.Combine(route, "v.mp4"), Title = "v" } } } } });
            lib.Books.Add(new Book { Title = "سبورة", Path = board, LocalPath = board });
            string libFile = Path.Combine(d, name + Storage.LibraryExtension);
            Storage.SaveLibrary(libFile, lib);
            return (libFile, rec, board, route);
        }

        A("F-01", "جمع مكتبة وحدها في مجلدها: كل ما يحفظه «مسار» ينتقل إلى «مسار - ‹الاسم›»، ومجلدات المستخدم وملفاته تبقى، والمسارات تُصحَّح", () =>
        {
            string d = Fresh();
            var (lib, rec, board, route) = Build(d, "وائل");
            var plan = LibraryPackage.BuildPlan(lib);
            var r = LibraryPackage.Execute(plan);
            string folder = Path.Combine(d, "مسار - وائل");
            var top = Directory.EnumerateFileSystemEntries(d).Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal).ToList();
            var expected = new[] { "ROUTE", "مسار - وائل", "ملاحظاتي.txt" }.OrderBy(x => x, StringComparer.Ordinal).ToList();
            if (!top.SequenceEqual(expected)) return "بجوار المكتبة بقي: " + string.Join(" | ", top);
            if (!string.Equals(r.Library, Path.Combine(folder, "وائل" + Storage.LibraryExtension), StringComparison.OrdinalIgnoreCase) || !File.Exists(r.Library)) return "مكان المكتبة: " + r.Library;
            foreach (string must in new[] { "وائل.sessions.PC1.jsonl", "وائل.sessions.PC2.jsonl", "وائل.annotations\\b1.json", "تسجيلاتي\\تسجيل.wav", "سبوراتي\\سبورة.json",
                         "دفاتري\\دفتر.json", "شروحاتي\\كتاب.pdf", "فيديوهات العروض\\عرض.mp4" })
                if (!File.Exists(Path.Combine(folder, must))) return "لم ينتقل: " + must;
            var loaded = Storage.LoadLibrary(r.Library);
            string newRec = Path.Combine(folder, "تسجيلاتي", "تسجيل.wav"), newBoard = Path.Combine(folder, "سبوراتي", "سبورة.json");
            var videos = loaded.AllVideos.ToList();
            if (!videos.Any(v => string.Equals(v.Path, newRec, StringComparison.OrdinalIgnoreCase))) return "مسار التسجيل في المكتبة لم يُصحَّح";
            if (!videos.Any(v => string.Equals(v.Path, Path.Combine(route, "v.mp4"), StringComparison.OrdinalIgnoreCase))) return "مسار فيديو المستخدم تغيّر";
            if (!string.Equals(loaded.Books[0].Path, newBoard, StringComparison.OrdinalIgnoreCase)) return "مسار السبورة لم يُصحَّح: " + loaded.Books[0].Path;
            if (loaded.AllGroups.First(g => g.SourceFolder != null).SourceFolder != route) return "مجلد المستخدم المربوط تغيّر";
            string journal = File.ReadAllText(Path.Combine(folder, "وائل.sessions.PC1.jsonl"));
            if (!journal.Contains(Esc(newRec)) || journal.Contains(Esc(rec)) || !journal.Contains(Esc(Path.Combine(route, "v.mp4")))) return "سجل المذاكرة لم يُصحَّح كما يجب: " + journal;
            string tr = Path.Combine(folder, "transcripts");
            if (!File.Exists(Path.Combine(tr, TranscriptStore.Hash(newRec.ToUpperInvariant()) + ".vtt"))) return "نص التسجيل لم يتبع مساره الجديد";
            if (File.Exists(Path.Combine(tr, TranscriptStore.Hash(rec.ToUpperInvariant()) + ".vtt"))) return "بقي نص التسجيل باسمه القديم";
            if (!LibraryPackage.IsPackaged(r.Library) || LibraryPackage.IsPackaged(lib)) return "IsPackaged خطأ";
            try { LibraryPackage.BuildPlan(r.Library); return "مكتبة مجموعة قُبل جمعها ثانية"; } catch (InvalidOperationException) { }
            return r.Kept.Count == 0 ? null : "بقي في مكانه: " + string.Join(", ", r.Kept);
        });

        A("F-02", "تعذّر نقل عنصر في المنتصف (مُفتعل، ثم ملف مفتوح فعلًا): يعود كل شيء كما كان ولا يبقى مجلد", () =>
        {
            string d = Fresh();
            var (lib, _, _, _) = Build(d, "مكتبة");
            string before = Snapshot(d);
            LibraryPackage.BeforeEachForTest = it => { if (it.Label == "تسجيلاتي") throw new IOException("مُفتعل"); };
            try { LibraryPackage.Execute(LibraryPackage.BuildPlan(lib)); return "لم يُرمَ خطأ"; }
            catch (IOException ex) when (ex.Message.Contains("تسجيلاتي")) { }
            finally { LibraryPackage.BeforeEachForTest = null; }
            string after = Snapshot(d);
            if (after != before) return "الحالة تغيّرت بعد الإرجاع (مُفتعل)";
            // ملف مفتوح في برنامج آخر (المزامنة مثلًا) — آخر ما يُنقل قبل المكتبة
            using (new FileStream(Path.Combine(d, "شروحاتي", "كتاب.pdf"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                try { LibraryPackage.Execute(LibraryPackage.BuildPlan(lib)); return "نُقل مجلد فيه ملف مفتوح"; }
                catch (IOException) { }
            }
            return Snapshot(d) == before ? null : "الحالة تغيّرت بعد الإرجاع (ملف مفتوح)";
        });

        A("F-03", "مكتبتان في مجلد واحد: يُنقل ما يخص المكتبة فقط، والمشترك يُنسخ، والأخرى لا تُمس", () =>
        {
            string d = Fresh();
            string shared = Path.Combine(d, "دفاتري", "مشترك.json"), a = Path.Combine(d, "تسجيلاتي", "أ.wav"), b = Path.Combine(d, "تسجيلاتي", "ب.wav");
            Touch(shared, "{}"); Touch(a, "a"); Touch(b, "b");
            Touch(Path.Combine(d, "transcripts", TranscriptStore.Hash(a.ToUpperInvariant()) + ".vtt"), "WEBVTT");
            CourseLibrary Lib(string name, string video) => new()
            {
                Name = name, Books = { new Book { Title = "د", Path = shared, LocalPath = shared } },
                Courses = { new Course { Name = "ت", Groups = { new LectureGroup { Name = "م", Videos = { new VideoItem { Path = video, Title = "v" } } } } } }
            };
            string la = Path.Combine(d, "أ" + Storage.LibraryExtension), lb = Path.Combine(d, "ب" + Storage.LibraryExtension);
            Storage.SaveLibrary(la, Lib("أ", a)); Storage.SaveLibrary(lb, Lib("ب", b));
            string otherBefore = File.ReadAllText(lb);
            var plan = LibraryPackage.BuildPlan(la);
            if (plan.OtherLibraries.Count != 1) return "لم تُكتشف المكتبة الأخرى";
            var r = LibraryPackage.Execute(plan);
            string f = Path.Combine(d, "مسار - أ");
            if (!File.Exists(Path.Combine(f, "تسجيلاتي", "أ.wav")) || File.Exists(a)) return "تسجيل المكتبة لم يُنقل";
            if (!File.Exists(b) || File.Exists(Path.Combine(f, "تسجيلاتي", "ب.wav"))) return "تسجيل المكتبة الأخرى مُسّ";
            if (!File.Exists(shared) || !File.Exists(Path.Combine(f, "دفاتري", "مشترك.json"))) return "المشترك لم يُنسخ";
            if (File.ReadAllText(lb) != otherBefore || !File.Exists(lb)) return "المكتبة الأخرى تغيّرت";
            var loaded = Storage.LoadLibrary(r.Library);
            if (!string.Equals(loaded.Books[0].Path, Path.Combine(f, "دفاتري", "مشترك.json"), StringComparison.OrdinalIgnoreCase)) return "المكتبة لا تشير إلى نسختها من المشترك";
            if (!File.Exists(Path.Combine(f, "transcripts", TranscriptStore.Hash(Path.Combine(f, "تسجيلاتي", "أ.wav").ToUpperInvariant()) + ".vtt"))) return "نص التسجيل لم ينتقل معه";
            return r.Copied >= 2 ? null : "عدد المنسوخ: " + r.Copied;
        });

        A("F-04", "مكان المكتبة الجديد والقديم: مكتبة جديدة تُنشأ داخل مجلدها، والمكان القديم يقود إلى المجلد، والنسخة القديمة التي تظهر بجواره تُكتشف", () =>
        {
            string d = Fresh();
            string chosen = Path.Combine(d, "جديدة" + Storage.LibraryExtension);
            string p = LibraryPackage.PathForNew(chosen);
            if (!string.Equals(p, Path.Combine(d, "مسار - جديدة", "جديدة" + Storage.LibraryExtension), StringComparison.OrdinalIgnoreCase)) return "PathForNew: " + p;
            if (LibraryPackage.PathForNew(p) != p) return "PathForNew لمكتبة في مجلدها غيّرها";
            if (LibraryPackage.FindMoved(chosen) != null) return "FindMoved بلا مكتبة";
            Storage.SaveLibrary(p, new CourseLibrary { Name = "جديدة" });
            if (!string.Equals(LibraryPackage.FindMoved(chosen), p, StringComparison.OrdinalIgnoreCase)) return "المكان القديم لا يقود إلى المجلد";
            if (LibraryPackage.StrayOldCopy(p) != null) return "نسخة قديمة بلا ملف";
            Storage.SaveLibrary(chosen, new CourseLibrary { Name = "جديدة" });
            if (LibraryPackage.FindMoved(chosen) != null) return "الملف القديم موجود ولا يُستبدل";
            return LibraryPackage.StrayOldCopy(p) != null ? null : "النسخة القديمة بجوار المجلد لم تُكتشف";
        });

        A("F-05", "من داخل البرنامج: «جمع المكتبة» ينقل ويفتح المكتبة من مجلدها، وما يُحفظ بعدها يُكتب داخله، و«آخر مكتبة» والمكان القديم يقودان إليها", () =>
        {
            string d = Fresh();
            var (lib, rec, board, _) = Build(d, "داخل البرنامج");
            string folder = Path.Combine(d, "مسار - داخل البرنامج");
            string target = Path.Combine(folder, "داخل البرنامج" + Storage.LibraryExtension);
            string? lastBefore = _settings.LastLibraryPath;
            try
            {
                if (!RunTask(() => SwitchLibraryQuietAsync(lib, remember: true))) return "المكتبة لم تُفتح";
                if (!CanPackageLibrary(lib)) return "المكتبة لا تُعرض للجمع";
                Dialogs.SmokeAnswer = true;
                bool moved = false;
                if (!RunTask(async () => moved = await PackageCurrentLibraryAsync(offer: false)) || !moved) return "الجمع لم يتم";
                if (!SamePath(_libraryPath, target) || !HasLibrary) return "المفتوحة: " + _libraryPath;
                if (File.Exists(lib)) return "بقي ملف المكتبة في مكانه القديم";
                if (!_library.AllVideos.Any(v => SamePath(v.Path, Path.Combine(folder, "تسجيلاتي", "تسجيل.wav")) && File.Exists(v.Path))) return "التسجيل في المكتبة المفتوحة لا يشير إلى مكانه الجديد";
                if (!_library.Books.Any(b => SamePath(b.LocalPath, Path.Combine(folder, "سبوراتي", "سبورة.json")))) return "السبورة في المكتبة المفتوحة لا تشير إلى مكانها الجديد";
                // ما يُحفظ بعد الجمع يُكتب داخل المجلد
                if (!SamePath(Path.GetDirectoryName(_journal!.OwnFile)!, folder)) return "سجل المذاكرة خارج المجلد: " + _journal.OwnFile;
                if (!SamePath(Path.GetDirectoryName(TranscriptStore.Dir(_libraryPath))!, folder)) return "نصوص الفيديوهات خارج المجلد";
                if (!SamePath(Path.GetDirectoryName(BoardsDir)!, folder) || !SamePath(Path.GetDirectoryName(InkStore.DirFor(_libraryPath))!, folder)) return "السبورات أو الشرح خارج المجلد";
                if (!SamePath(_settings.LastLibraryPath!, target) || _settings.RecentFiles.Any(f => SamePath(f, lib)) || !_settings.RecentFiles.Any(f => SamePath(f, target))) return "«آخر مكتبة» أو «الأخيرة» لم تتحدّث";
                if (!SamePath(ResolveMovedLibrary(lib), target)) return "المكان القديم لا يقود إلى المجلد";
                return null;
            }
            finally
            {
                Dialogs.SmokeAnswer = null;
                RunTask(() => SwitchLibraryQuietAsync(libPath, remember: false));
                _settings.LastLibraryPath = lastBefore;
                _settings.RecentFiles.RemoveAll(f => f.StartsWith(root, StringComparison.OrdinalIgnoreCase));
                _settings.PackageDeclined.RemoveAll(f => f.StartsWith(root, StringComparison.OrdinalIgnoreCase));
            }
        });

        A("F-06", "رفض العرض التلقائي يُتذكَّر ولا يُنقل شيء؛ ومكتبة الحصة ومكتبة البرنامج الداخلية لا تُعرضان", () =>
        {
            string d = Fresh();
            var (lib, _, _, _) = Build(d, "رفض");
            string namesBefore = string.Join("|", Directory.EnumerateFileSystemEntries(d, "*", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(d, p)).OrderBy(p => p, StringComparer.Ordinal));
            try
            {
                if (!RunTask(() => SwitchLibraryQuietAsync(lib, remember: false))) return "لم تُفتح";
                Dialogs.SmokeAnswer = false;
                bool moved = true;
                if (!RunTask(async () => moved = await PackageCurrentLibraryAsync(offer: true)) || moved) return "نُقلت رغم الرفض";
                Dialogs.SmokeAnswer = null;
                if (!_settings.PackageDeclined.Any(p => SamePath(p, lib))) return "الرفض لم يُتذكَّر";
                static string Names(string x) => string.Join("|", Directory.EnumerateFileSystemEntries(x, "*", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(x, p)).OrderBy(p => p, StringComparer.Ordinal));
                if (Directory.Exists(Path.Combine(d, "مسار - رفض")) || !File.Exists(lib) || Names(d) != namesBefore) return "تغيّر شيء بعد الرفض";
                _library.LessonOf = "audit";
                bool lesson = CanPackageLibrary(_libraryPath);
                _library.LessonOf = null;
                if (lesson) return "مكتبة حصة تُعرض للجمع";
                if (!CanPackageLibrary(_libraryPath)) return "المكتبة العادية لا تُعرض (الفحص لا يقيس)";
                string inner = Path.Combine(Storage.AppDataDir, "داخلية-فحص" + Storage.LibraryExtension);
                File.WriteAllText(inner, "{}");
                try { return CanPackageLibrary(inner) ? "مكتبة في مجلد البرنامج الداخلي تُعرض" : null; }
                finally { File.Delete(inner); }
            }
            finally
            {
                Dialogs.SmokeAnswer = null;
                RunTask(() => SwitchLibraryQuietAsync(libPath, remember: false));
                _settings.PackageDeclined.RemoveAll(f => f.StartsWith(root, StringComparison.OrdinalIgnoreCase));
            }
        });
    }
}
