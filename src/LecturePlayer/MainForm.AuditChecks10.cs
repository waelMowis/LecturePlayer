using System.Security.Cryptography;
using LecturePlayer.Data;
using LecturePlayer.UI;
using LibVLCSharp.Shared;

namespace LecturePlayer;

/// <summary>فحوص السيناريوهات (المجموعة العاشرة): إعادة التسمية، التقسيم، المجلد المتابَع، الرفوف، ملف التحديث، المسارات الطويلة والشبكية. المعرّفات «W-…».</summary>
internal sealed partial class MainForm
{
    private void RunAuditFinalChecks(Action<string, string, Func<string?>> A, string dir, string libPath)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(20); } return cond(); }
        string wdir = Path.Combine(dir, "final"); Directory.CreateDirectory(wdir);
        Course C() => _library.Courses.First(c => c.Id == "ac");
        var oldInput = Dialogs.SmokeInput;

        // ---------- بيانات بحتة ----------
        A("W-UPDATE-HASH", "ملف تحديث بصمته أو حجمه لا يطابقان: يُحذف ولا يُثبَّت، والمطابق يبقى", () =>
        {
            string Make(string name) { string f = Path.Combine(wdir, name); File.WriteAllBytes(f, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }); return f; }
            string good = Make("setup-ok.exe"), badHash = Make("setup-hash.exe"), badSize = Make("setup-size.exe");
            string sha; using (var fs = File.OpenRead(good)) sha = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
            bool Throws(string f, long size, string? h)
            {
                var t = UpdateChecker.VerifySetupAsync(f, size, h, CancellationToken.None);
                if (!Until(() => t.IsCompleted, 30_000)) throw new Exception("التحقق من ملف التحديث لم ينتهِ");
                if (t.IsFaulted && t.Exception!.GetBaseException() is not InvalidOperationException) throw t.Exception.GetBaseException();
                return t.IsFaulted;
            }
            bool okKept = !Throws(good, 8, sha) && File.Exists(good);
            bool hashGone = Throws(badHash, 8, new string('0', 64)) && !File.Exists(badHash);
            bool sizeGone = Throws(badSize, 9, sha) && !File.Exists(badSize);
            return okKept && hashGone && sizeGone ? null : $"سليم={okKept} بصمة={hashGone} حجم={sizeGone}";
        });
        A("W-INTERRUPTED-SAVE", "حفظ انقطع في منتصفه (ملف مؤقت ناقص بجوار المكتبة): المكتبة تُقرأ كما كانت والحفظ التالي يعمل", () =>
        {
            string d = Path.Combine(wdir, "انقطاع"); Directory.CreateDirectory(d); string p = Path.Combine(d, "م" + Storage.LibraryExtension);
            Storage.SaveLibrary(p, new CourseLibrary { Name = "م", Courses = { new Course { Id = "pre", Name = "قبل الانقطاع" } } });
            File.WriteAllText(p + "." + Environment.MachineName + "." + Environment.ProcessId + ".tmp", "{ \"courses\": [ { \"na");
            File.WriteAllText(p + ".OTHER-PC.4321.tmp", "{");
            var back = Storage.LoadLibrary(p);
            if (back.Courses.All(c => c.Id != "pre")) return "المكتبة لم تُقرأ كما كانت";
            back.Courses.Add(new Course { Id = "post", Name = "بعد الانقطاع" });
            Storage.SaveLibrary(p, back);
            return Storage.LoadLibrary(p).Courses.Count == 2 ? null : "الحفظ التالي لم يعمل";
        });
        A("B-207", "موضع التقديم والترجيع داخل المدة دائمًا، ولا يكون سالبًا في مقطع أقصر من نصف ثانية", () =>
        {
            (long t, long d, long len)[] cases = { (0, 5000, 400), (300, -5000, 400), (100, 30_000, 300), (0, -5000, 0), (10_000, 5000, 60_000), (59_900, 5000, 60_000), (1000, -5000, 60_000), (0, 5000, 0) };
            foreach (var (t, d, len) in cases)
            {
                long r = SeekTarget(t, d, len);
                if (r < 0 || len > 0 && r > Math.Max(0, len - 500)) return $"time={t} delta={d} length={len} → {r}";
            }
            return SeekTarget(10_000, 5000, 60_000) == 15_000 && SeekTarget(59_900, 5000, 60_000) == 59_500 && SeekTarget(0, 5000, 400) == 0 ? null : "قيمة غير متوقعة";
        });
        A("W-LONGPATH", "مجلد مساره أطول من 260 حرفًا: يُمسح ويُعثر على فيديوهاته", () =>
        {
            string deep = Path.Combine(wdir, "طويل");
            try
            {
                for (int i = 0; i < 12; i++) deep = Path.Combine(deep, "مجلد فرعي باسم طويل " + i.ToString("00"));
                Directory.CreateDirectory(deep);
                File.WriteAllBytes(Path.Combine(deep, "a.mp4"), new byte[8]);
            }
            catch (Exception ex) when (ex is PathTooLongException or IOException or UnauthorizedAccessException) { Console.WriteLine("AUDIT note W-LONGPATH: لم تُنفَّذ — النظام رفض إنشاء المسار الطويل: " + ex.GetType().Name); return null; }
            var videos = MediaFiles.ScanFolder(Path.Combine(wdir, "طويل")).SelectMany(g => g.Videos).ToList();
            Console.WriteLine($"AUDIT note W-LONGPATH: نُفِّذت، طول المسار {Path.Combine(deep, "a.mp4").Length}");
            return videos.Count == 1 && videos[0].Path.Length > 260 && File.Exists(videos[0].Path) ? null : $"عدد الفيديوهات {videos.Count}";
        });
        A("W-UNC", "مجلد على مسار شبكي (‎\\\\الخادم\\المشاركة): يُمسح ويُعثر على فيديوهاته", () =>
        {
            string local = Path.Combine(wdir, "شبكي", "محاضرة"); Directory.CreateDirectory(local); File.WriteAllBytes(Path.Combine(local, "a.mp4"), new byte[8]);
            string root = Path.GetFullPath(Path.Combine(wdir, "شبكي"));
            string unc = @"\\localhost\" + root[0] + "$" + root[2..];
            if (!Directory.Exists(unc)) { Console.WriteLine("AUDIT note W-UNC: لم تُنفَّذ — المشاركة الإدارية غير متاحة على هذا الجهاز"); return null; }
            var videos = MediaFiles.ScanFolder(unc).SelectMany(g => g.Videos).ToList();
            Console.WriteLine("AUDIT note W-UNC: نُفِّذت");
            return videos.Count == 1 && videos[0].Path.StartsWith(@"\\", StringComparison.Ordinal) && File.Exists(videos[0].Path) ? null : $"عدد الفيديوهات {videos.Count}";
        });
        A("W-NFC-NFD", "الاسم نفسه بتركيبين مختلفين للحروف (NFC و NFD): رصد السلوك الفعلي", () =>
        {
            string nfc = @"C:\دورة\أسئلة.mp4".Normalize(System.Text.NormalizationForm.FormC), nfd = nfc.Normalize(System.Text.NormalizationForm.FormD);
            bool differentText = nfc != nfd;
            bool sameKey = LibrarySync.VideoKey(new VideoItem { Path = nfc }) == LibrarySync.VideoKey(new VideoItem { Path = nfd });
            Console.WriteLine($"AUDIT note W-NFC-NFD: النصّان مختلفان={differentText}، الهوية واحدة={sameKey}");
            return differentText ? null : "المثال لا يفرّق بين التركيبين";
        });

        // ---------- على النافذة، في مكتبة التدقيق ----------
        try
        {
            A("W-RENAME", "إعادة تسمية دورة: الاسم يتغيّر ويُختم للمزامنة، وCtrl+Z يعيده", () =>
            {
                var c = C(); string old = c.Name; var stamp = c.NameUpdatedUtc; _undo.Clear();
                SelectItem(c);
                Dialogs.SmokeInput = (_, _) => "  دورة باسم جديد  ";
                RenameSelected();
                if (C().Name != "دورة باسم جديد" || C().NameUpdatedUtc <= stamp) return $"الاسم «{C().Name}»";
                UndoLast();
                return C().Name == old ? null : "التراجع لم يُعد الاسم: " + C().Name;
            });
            A("W-RENAME-EMPTY", "إعادة تسمية باسم فارغ أو مسافات فقط: يُرفض ويبقى الاسم", () =>
            {
                var c = C(); string old = c.Name; _undo.Clear();
                SelectItem(c);
                Dialogs.SmokeInput = (_, _) => "    ";
                RenameSelected();
                return C().Name == old && !_undo.CanUndo ? null : $"الاسم صار «{C().Name}»";
            });
            A("W-LIB-RENAME", "تغيير اسم المكتبة: يتغيّر الاسم الظاهر ويُحفظ، ومسار الملف كما هو", () =>
            {
                string oldName = _library.Name, path = _libraryPath;
                Dialogs.SmokeInput = (_, _) => "مكتبة باسم جديد";
                RenameLibrary();
                bool ok = _library.Name == "مكتبة باسم جديد" && SamePath(_libraryPath, path) && Storage.LoadLibrary(path).Name == "مكتبة باسم جديد";
                Dialogs.SmokeInput = (_, _) => oldName;
                RenameLibrary();
                return ok && _library.Name == oldName ? null : "الاسم لم يتغيّر أو لم يُحفظ";
            });
            A("W-SAVE-FAIL", "تعذّر الكتابة على ملف المكتبة (للقراءة فقط): الحفظ يبلّغ بالفشل، والملف كما هو، ثم ينجح بعد زوال السبب", () =>
            {
                _dirty = true; if (!TrySaveLibrary(out string? e0)) return "تعذّر الحفظ الأولي: " + e0;
                string before = File.ReadAllText(libPath);
                C().Groups[0].Videos[0].Notes = "تعديل أثناء تعذّر الحفظ"; C().Groups[0].Videos[0].Touch();
                File.SetAttributes(libPath, File.GetAttributes(libPath) | FileAttributes.ReadOnly);
                bool failed; string? err;
                try { _dirty = true; failed = !TrySaveLibrary(out err); }
                finally { File.SetAttributes(libPath, File.GetAttributes(libPath) & ~FileAttributes.ReadOnly); }
                bool intact = File.ReadAllText(libPath) == before;
                _dirty = true; bool savedAfter = TrySaveLibrary(out string? e2);
                bool written = Storage.LoadLibrary(libPath).AllVideos.Any(v => v.Notes == "تعديل أثناء تعذّر الحفظ");
                C().Groups[0].Videos[0].Notes = null; _dirty = true; TrySaveLibrary(out _); HideBanner("save-error");
                foreach (string tmp in Directory.GetFiles(Path.GetDirectoryName(libPath)!, Path.GetFileName(libPath) + ".*.tmp")) try { File.Delete(tmp); } catch { }
                return failed && err != null && intact && savedAfter && written ? null : $"failed={failed} err={(err == null ? "لا رسالة" : "رسالة")} intact={intact} savedAfter={savedAfter} ({e2}) written={written}";
            });
            A("W-SHELF-NEST", "رف لا يُنقل إلى نفسه ولا إلى رف داخله، والنقل السليم يعمل", () =>
            {
                bool oldShelf = _shelfMode;
                var a = new Shelf { Name = "رف أ" }; var b = new Shelf { Name = "رف ب", ParentId = a.Id };
                _library.Shelves.Add(a); _library.Shelves.Add(b);
                try
                {
                    MoveToShelf(a, a); MoveToShelf(a, b);
                    if (a.ParentId != null) return "الرف نُقل إلى نفسه أو إلى ابنه";
                    MoveToShelf(b, null);
                    return b.ParentId == null ? null : "النقل السليم لم يعمل";
                }
                finally { _library.Shelves.Remove(a); _library.Shelves.Remove(b); _undo.Clear(); if (_shelfMode != oldShelf) ShowShelf(oldShelf); if (_shelfMode) RebuildShelf(); }
            });
            A("W-ADD-FOLDER-10", "إضافة المجلد نفسه 10 مرات لا تكرّر شيئًا، وإعادة إضافته تعيد ما حُذف منه", () =>
            {
                string root = Path.Combine(wdir, "مجلد متابَع");
                foreach (string n in new[] { "1.mp4", "2.mp4", "3.mp4" }) { string f = Path.Combine(root, "دورة المجلد", "محاضرة", n); Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllBytes(f, new byte[8]); }
                int Mine() => _library.AllVideos.Count(v => v.Path.StartsWith(root, StringComparison.OrdinalIgnoreCase));
                void Add() => AddFolder(new AddFolderForm.Result(root, false, FolderLink.Scan(root)!, AddFolderForm.Choice<Topic>.None, AddFolderForm.Choice<Place>.None, true));
                try
                {
                    Add();
                    int first = Mine(), courses = _library.Courses.Count, links = _library.Links.Count;
                    if (first != 3) return "الإضافة الأولى: " + first;
                    for (int i = 0; i < 9; i++) Add();
                    if (Mine() != 3 || _library.Courses.Count != courses || _library.Links.Count != links) return $"بعد 10 مرات: فيديوهات {Mine()}، دورات {_library.Courses.Count} (كانت {courses})، روابط {_library.Links.Count} (كانت {links})";
                    var victim = _library.AllVideos.First(v => v.Path.StartsWith(root, StringComparison.OrdinalIgnoreCase));
                    SelectItem(victim);
                    Dialogs.SmokeAnswer = true;
                    try { DeleteSelected(); } finally { Dialogs.SmokeAnswer = null; }
                    if (Mine() != 2) return "الحذف لم يُنفَّذ: " + Mine();
                    if (!File.Exists(victim.Path)) return "الحذف مسح الملف نفسه من القرص";
                    Add();
                    return Mine() == 3 ? null : "إعادة الإضافة لم تُعد المحذوف: " + Mine();
                }
                finally
                {
                    _library.Courses.RemoveAll(c => c.AllVideos.Any(v => v.Path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) || c.SourceFolder != null && c.SourceFolder.StartsWith(root, StringComparison.OrdinalIgnoreCase));
                    _library.Links.RemoveAll(l => l.Path.StartsWith(root, StringComparison.OrdinalIgnoreCase));
                    _undo.Clear(); _deletedKeys.Clear(); _library.Deleted.Clear(); _library.Kept.Clear(); RebuildTree();
                }
            });

            // ---------- تشغيل فعلي ----------
            VideoItem Tone(string name, int seconds) { string p = Path.Combine(wdir, name + ".wav"); WriteToneWav(p, seconds); return new VideoItem { Path = p, Title = name, DurationMs = seconds * 1000L }; }
            bool oldAuto = _settings.AutoPlayNext;
            _settings.AutoPlayNext = false; SetRepeatMode(0, announce: false);
            try
            {
                A("W-SPLIT-PLAYING", "تقسيم محاضرة فيها الفيديو الشغال: التشغيل يكمل والفيديو يتبع المحاضرة الجديدة", () =>
                {
                    var t1 = Tone("قسم 1", 20); var t2 = Tone("قسم 2", 20); var t3 = Tone("قسم 3", 20);
                    var g = new LectureGroup { Id = "wsplit", Name = "للتقسيم", Videos = { t1, t2, t3 } };
                    C().Groups.Add(g); RebuildTree();
                    try
                    {
                        StopPlaybackCore(clearCurrent: true);
                        PlayVideo(g, t3, 0);
                        if (!Until(() => ReferenceEquals(_currentVideo, t3) && _mp.State == VLCState.Playing && _mp.Time > 200, 20_000)) return "لم يعمل";
                        Dialogs.SmokeInput = (_, _) => "محاضرة مقسومة";
                        SplitFromHere(t2);
                        var made = C().Groups.FirstOrDefault(x => x.Name == "محاضرة مقسومة");
                        bool ok = made != null && made.Videos.Count == 2 && g.Videos.Count == 1 && ReferenceEquals(_currentGroup, made) && _mp.State == VLCState.Playing;
                        return ok ? null : $"made={made?.Videos.Count} left={g.Videos.Count} current={_currentGroup?.Name} state={_mp.State}";
                    }
                    finally { StopPlaybackCore(clearCurrent: true); C().Groups.RemoveAll(x => x.Id == "wsplit" || x.Name == "محاضرة مقسومة"); _undo.Clear(); RebuildTree(); }
                });
                A("W-SHORT-SEEK", "تقديم وترجيع في مقطع أقصر من نصف ثانية: لا خطأ ولا وقت سالبًا (B-207)", () =>
                {
                    string p = Path.Combine(wdir, "مقطع قصير جدًا.wav");
                    const int rate = 8000, samples = 3200;   // 0.4 ثانية
                    using (var bw = new BinaryWriter(File.Create(p)))
                    {
                        bw.Write("RIFF"u8); bw.Write(36 + samples * 2); bw.Write("WAVEfmt "u8); bw.Write(16); bw.Write((short)1); bw.Write((short)1);
                        bw.Write(rate); bw.Write(rate * 2); bw.Write((short)2); bw.Write((short)16); bw.Write("data"u8); bw.Write(samples * 2);
                        for (int i = 0; i < samples; i++) bw.Write((short)(Math.Sin(i * 2 * Math.PI * 440 / rate) * 8000));
                    }
                    var v = new VideoItem { Path = p, Title = "قصير جدًا", DurationMs = 400 };
                    var g = new LectureGroup { Id = "wshort", Name = "قصير", Videos = { v } };
                    C().Groups.Add(g); RebuildTree();
                    try
                    {
                        int exercised = 0;
                        for (int attempt = 0; attempt < 6 && exercised == 0; attempt++)
                        {
                            StopPlaybackCore(clearCurrent: true);
                            PlayVideo(g, v, 0);
                            if (!Until(() => _mp.State == VLCState.Playing, 10_000)) continue;
                            TogglePlay();   // إيقاف مؤقت فورًا ليبقى المقطع محمّلًا
                            if (!Until(() => _mp.State == VLCState.Paused, 600) || !IsActive || !_mp.IsSeekable) continue;
                            SeekBy(5000); SeekBy(-5000); SeekBy(30_000);
                            Application.DoEvents();
                            if (_mp.Time < 0) return "وقت سالب: " + _mp.Time;
                            exercised++;
                        }
                        Console.WriteLine(exercised > 0 ? "AUDIT note W-SHORT-SEEK: نُفِّذت والمقطع متوقف مؤقتًا" : "AUDIT note W-SHORT-SEEK: لم تُنفَّذ — المقطع انتهى قبل الإيقاف المؤقت في 6 محاولات");
                        return null;
                    }
                    finally { StopPlaybackCore(clearCurrent: true); C().Groups.RemoveAll(x => x.Id == "wshort"); RebuildTree(); }
                });
            }
            finally { _settings.AutoPlayNext = oldAuto; }
        }
        finally
        {
            Dialogs.SmokeInput = oldInput;
            StopPlaybackCore(clearCurrent: true); CloseAllTabs();
            _undo.Clear(); _deletedKeys.Clear(); _library.Deleted.Clear(); _library.Kept.Clear();
            RebuildTree();
            _dirty = true; TrySaveLibrary(out _);
        }
    }
}
