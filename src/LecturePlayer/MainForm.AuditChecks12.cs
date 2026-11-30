using System.Runtime.InteropServices;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// فحوص الجولة الرابعة (المجموعة الثانية): تثبّت إصلاحات كانت محكومة بمراجعة الكود فقط — كل فحص هنا
/// يفشل حين يُبطَل إصلاحه عمدًا (تشغيل الإبطال موثَّق في Audit/23).
/// </summary>
internal sealed partial class MainForm
{
    [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(IntPtr hWndNewOwner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();

    private void RunRound4ReviewChecks(Action<string, string, Func<string?>> A, string wdir, string libPath, Func<Func<Task>, bool> RunTask)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(20); } return cond(); }

        A("N-24", "أسماء الأيام في سجل المذاكرة (نوشن) بالفصحى", () =>
        {
            var names = Enum.GetValues<DayOfWeek>().Select(NotionSync.DayName).ToList();
            string[] expected = { "الأحد", "الاثنين", "الثلاثاء", "الأربعاء", "الخميس", "الجمعة", "السبت" };
            return names.SequenceEqual(expected) ? null : string.Join("، ", names);
        });

        A("N-44", "مجلد متابَع صار جزءًا من مجلد أكبر: يُسجَّل محذوفًا فلا يعيده الدمج من جهاز آخر", () =>
        {
            string root = Path.Combine(wdir, "متابعة كبيرة"), inner = Path.Combine(root, "دورة داخلية");
            string f = Path.Combine(inner, "محاضرة", "1.mp4");
            Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllBytes(f, new byte[8]);
            var innerLink = new LinkedFolder { Path = inner, SingleCourse = true };
            innerLink.TouchInfo();
            _library.Links.Add(innerLink);
            string key = LibrarySync.LinkKey(innerLink);
            _deletedKeys.Remove(key);
            try
            {
                AddFolder(new AddFolderForm.Result(root, false, FolderLink.Scan(root)!, AddFolderForm.Choice<Topic>.None, AddFolderForm.Choice<Place>.None, true));
                if (_library.Links.Any(l => l.Id == innerLink.Id)) return "المجلد الداخلي بقي متابَعًا وحده";
                if (!_library.Links.Any(l => string.Equals(FolderLink.Norm(l.Path), FolderLink.Norm(root), StringComparison.OrdinalIgnoreCase))) return "المجلد الأكبر لم يُتابَع";
                return _deletedKeys.Contains(key) ? null : "المجلد الداخلي أُزيل من القائمة بلا علامة حذف (يعود عند الدمج)";
            }
            finally
            {
                _library.Courses.RemoveAll(c => c.AllVideos.Any(v => v.Path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) || c.SourceFolder != null && c.SourceFolder.StartsWith(root, StringComparison.OrdinalIgnoreCase));
                _library.Links.RemoveAll(l => l.Path.StartsWith(root, StringComparison.OrdinalIgnoreCase));
                _undo.Clear(); _deletedKeys.Clear(); _library.Deleted.Clear(); _library.Kept.Clear(); RebuildTree();
            }
        });

        A("N-57", "شريط التقدّم: فقدان التقاط الفأرة أثناء السحب ينهي السحب (لا يبقى الشريط متجمدًا)", () =>
        {
            using var host = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-2000, -2000), Size = new Size(400, 120), ShowInTaskbar = false };
            var bar = new SeekBar { Dock = DockStyle.Top, Height = 30 };
            host.Controls.Add(bar);
            host.Show(); Application.DoEvents();
            bool committed = false;
            bar.ValueCommitted += (_, _) => committed = true;
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(Control).GetMethod("OnMouseDown", flags)!.Invoke(bar, new object[] { new MouseEventArgs(MouseButtons.Left, 1, 100, 10, 0) });
            if (!bar.IsDragging) return "السحب لم يبدأ (شرط الفحص)";
            bar.Capture = false;   // نافذة أخرى أخذت الفأرة (حوار ظهر، Alt+Tab)
            typeof(Control).GetMethod("OnMouseCaptureChanged", flags)!.Invoke(bar, new object[] { EventArgs.Empty });
            host.Close();
            return !bar.IsDragging && committed ? null : $"dragging={bar.IsDragging} committed={committed}";
        });

        A("N-53", "«نسخ» والحافظة مشغولة ببرنامج آخر: رسالة في النافذة، لا استثناء", () =>
        {
            using var held = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
            bool opened = false;
            var holder = new Thread(() => { opened = OpenClipboard(IntPtr.Zero); held.Set(); if (opened) { release.Wait(15_000); CloseClipboard(); } }) { IsBackground = true };
            holder.Start(); held.Wait(5000);
            if (!opened) { release.Set(); Console.WriteLine("AUDIT note N-53: لم تُنفَّذ — تعذّر حجز الحافظة في هذا التشغيل"); return null; }
            var form = new TextViewerForm("فحص النسخ", "نص للنسخ", "x.txt");
            try
            {
                form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-3000, -3000);
                form.Show(this); Application.DoEvents();
                IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(x => All(x).Prepend(x));
                var copy = All(form).OfType<PillButton>().FirstOrDefault(b => b.Text == "نسخ");
                if (copy == null) return "زر «نسخ» غير موجود";
                copy.PerformClick();   // قبل الإصلاح: ExternalException يخرج من هنا
                Console.WriteLine("AUDIT note N-53: نُفِّذت والحافظة محجوزة — عنوان النافذة: " + form.Text);
                return form.Text.Contains("تعذّر النسخ") ? null : "لا رسالة في النافذة: " + form.Text;
            }
            finally { release.Set(); holder.Join(3000); form.Close(); form.Dispose(); }
        });

        // آخر فحص في المجموعة: يغلق مكتبة التدقيق ثم يعيد فتحها
        A("N-30", "«إغلاق المكتبة» من قائمة اسم المكتبة يسلك طريق الإغلاق الآمن نفسه (لا يبقى «مكان عودة» قديم)", () =>
        {
            _dirty = true; if (!TrySaveLibrary(out string? e0)) return "تعذّر الحفظ: " + e0;
            bool oldCancel = ChooserAutoCancelForSmoke;
            ChooserAutoCancelForSmoke = true;
            LessonReturnLibrary = Path.Combine(wdir, "عودة قديمة" + Storage.LibraryExtension);   // أثر حصة سابقة: الطريق الآمن يمسحه
            try
            {
                ShowLibrarySwitcher();
                var menu = LastLibrarySwitcher;
                var item = menu?.Items.OfType<ToolStripMenuItem>().FirstOrDefault(i => (i.Text ?? "").Contains("إغلاق المكتبة"));
                if (item == null) return "بند «إغلاق المكتبة» غير موجود في القائمة";
                item.PerformClick();
                try { menu!.Close(); } catch { }
                if (!Until(() => !HasLibrary, 20_000)) return "المكتبة لم تُغلق";
                return LessonReturnLibrary == null ? null : "أُغلقت المكتبة من غير طريق الإغلاق الآمن («مكان العودة» القديم بقي)";
            }
            finally
            {
                ChooserAutoCancelForSmoke = oldCancel;
                LessonReturnLibrary = null;
                HideBanner();
                if (!RunTask(() => SwitchLibraryQuietAsync(libPath, remember: false)) || !SamePath(_libraryPath, libPath)) throw new Exception("audit library did not reopen");
            }
        });
    }

    /// <summary>فحوص داخل صفحة القارئ (السبورة مفتوحة) لإصلاحات كانت بمراجعة الكود فقط: تترك الصفحة كما كانت.</summary>
    private void RunRound4ReviewJsChecks(Func<string, string> Js, Func<Func<bool>, int, bool> Until)
    {
        AuditSoft("N-04", "إدراج ملف PDF تالف في السبورة: رسالة واضحة، ولا استثناء معلّق، ولا صفحات زائدة", () =>
        {
            Js("window.__r4p=null;(async()=>{const r={};const keep=window.alert;try{const B=masar.boardTest();const n0=B.total;" +
               "window.alert=m=>{r.alert=String(m)};" +
               "try{await B.insertPdf('data:application/pdf;base64,'+btoa('%PDF-1.4 this is not a pdf at all'));r.threw=false}catch(e){r.threw=true}" +
               "r.pages=B.total===n0;" +
               "}catch(e){r.err=String(e&&e.message||e)}finally{window.alert=keep}window.__r4p=r})();'ok'");
            if (!Until(() => Js("String(!!window.__r4p)") == "true", 30_000)) return "لم ينتهِ";
            string res = Js("JSON.stringify(window.__r4p)");
            return res.Contains("\"threw\":false") && res.Contains("\"pages\":true") && res.Contains("\"alert\":\"تعذّر إدراج هذا الملف") && !res.Contains("\"err\"") ? null : res;
        });

        AuditSoft("N-07", "نافذة الأقلام: لون محفوظ فيه وسوم لا يُدرج عناصر في الصفحة", () =>
        {
            string res = Js("(()=>{const r={};try{const T=masar.inkTest(),I=T.Ink,U=T.InkUI;const had=Object.prototype.hasOwnProperty.call(I.prefs.pens,'pen');const keep=had?JSON.stringify(I.prefs.pens.pen):null;" +
                            "(I.prefs.pens.pen||(I.prefs.pens.pen={})).c='red\"/><image id=\"r4x\" href=\"data:,\"/><path d=\"';" +
                            "if(!U.pop.hidden)U.closePop();U.openPop('pen',U.penPop);" +
                            "r.injected=!!U.pop.querySelector('#r4x');r.previews=U.pop.querySelectorAll('svg path').length>0;" +
                            "U.closePop();if(had)I.prefs.pens.pen=JSON.parse(keep);else delete I.prefs.pens.pen;" +
                            "}catch(e){r.err=String(e&&e.message||e)}return JSON.stringify(r)})()");
            return res == "{\"injected\":false,\"previews\":true}" ? null : res;
        });

        AuditSoft("N-11", "فشل إدراج رمز من شبكة الأدوات العلمية: يظهر تنبيه بالسبب (لا يُبتلع بصمت)", () =>
        {
            Js("window.__r4t=null;(async()=>{const r={};const S=masar.sciTest().Sci;const keep=S.place;try{" +
               "S.open('chem');for(let i=0;i<40&&!document.querySelector('.sci-grid button[data-shape^=\"lab:\"]');i++)await new Promise(q=>setTimeout(q,100));" +
               "const b=document.querySelector('.sci-grid button[data-shape^=\"lab:\"]');r.button=!!b;" +
               "S.place=async()=>{throw new Error('عطل مقصود في الإدراج')};" +
               "if(b)b.click();await new Promise(q=>setTimeout(q,400));" +
               "r.toast=[...document.querySelectorAll('.sci-toast')].some(t=>t.textContent.includes('عطل مقصود'));" +
               "}catch(e){r.err=String(e&&e.message||e)}finally{S.place=keep;try{S.close()}catch(e){}document.querySelectorAll('.sci-toast').forEach(t=>t.remove())}window.__r4t=r})();'ok'");
            if (!Until(() => Js("String(!!window.__r4t)") == "true", 20_000)) return "لم ينتهِ";
            string res = Js("JSON.stringify(window.__r4t)");
            return res == "{\"button\":true,\"toast\":true}" ? null : res;
        });

        AuditSoft("N-08", "إغلاق أدوات الشرح أثناء وضع العرض: البرنامج يخرج من وضع العرض معه (لا يبقى ملء الشاشة)", () =>
        {
            bool wasFull = _fullscreen;
            if (wasFull) return null;   // النافذة ملء الشاشة أصلًا: لا يمكن تمييز الخروج
            bool inkOn = Js("String(masar.inkTest().Ink.on)") == "true";
            try
            {
                if (!inkOn) Js("masar.inkTest().InkUI.setOn(true);'ok'");
                Js("window.dispatchEvent(new KeyboardEvent('keydown',{key:'F5',bubbles:true}));'ok'");
                if (!Until(() => _fullscreen && Js("String(document.body.classList.contains('present'))") == "true", 8000)) return "وضع العرض لم يبدأ (شرط الفحص)";
                Js("masar.inkTest().InkUI.setOn(false);'ok'");   // زر «✕ إغلاق أدوات الشرح» أثناء العرض
                bool left = Until(() => !_fullscreen, 6000);
                string cls = Js("String(document.body.classList.contains('present'))");
                return left && cls == "false" ? null : $"بقي البرنامج ملء الشاشة بعد إغلاق الأدوات (fullscreen={_fullscreen}, present={cls})";
            }
            finally
            {
                if (Js("String(document.body.classList.contains('present'))") == "true") Js("window.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}));'ok'");
                Until(() => _fullscreen == wasFull, 3000);
                if (_fullscreen != wasFull) ToggleFullscreen();
                if (Js("String(masar.inkTest().Ink.on)") != (inkOn ? "true" : "false")) Js("masar.inkTest().InkUI.setOn(" + (inkOn ? "true" : "false") + ");'ok'");
                Until(() => false, 300);
            }
        });
    }
}
