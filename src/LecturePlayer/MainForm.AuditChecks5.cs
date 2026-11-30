using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>فحوص السيناريوهات (المجموعة الخامسة): الكتب والقارئ بملفات PDF مولَّدة. المعرّفات «K-…» تقابل سيناريوهات الكتب في Audit/14–16.</summary>
internal sealed partial class MainForm
{
    private void RunAuditBookChecks(Action<string, string, Func<string?>> A, string dir)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(20); } return cond(); }
        string bdir = Path.Combine(dir, "books"); Directory.CreateDirectory(bdir);
        string pdfA = Path.Combine(bdir, "كتاب أ.pdf"), pdfB = Path.Combine(bdir, "كتاب ب.pdf"), pdfS = Path.Combine(bdir, "قصير.pdf"), fake = Path.Combine(bdir, "مزيف.pdf");
        TestPdf.Write(pdfA, 30, "Book A"); TestPdf.Write(pdfB, 12, "Book B"); TestPdf.Write(pdfS, 8, "Short");
        File.WriteAllBytes(fake, new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14, 0, 0, 0, 8, 0, 1, 2, 3, 4, 5, 6, 7, 8 });   // بداية ملف مضغوط باسم PDF

        bool oldShelfMode = _shelfMode; var oldAsk = SmokeAskText;
        Shelf? shelf = null;
        Book Bk(string f) => _library.Books.First(x => string.Equals(x.LocalPath, Path.GetFullPath(f), StringComparison.OrdinalIgnoreCase));
        bool Opened(Book b, int pages, int ms = 40_000) => Until(() => ReaderShown && ReferenceEquals(_currentBook, b) && _reader!.Info?.Pages == pages, ms);
        try
        {
            SmokeAskText = s => s;
            shelf = AddShelf("رف التدقيق", null);
            AddBooks(new[] { pdfA, pdfB, pdfS, fake }, shelf);

            A("K-ADD-TWICE", "إضافة ملف الكتاب نفسه مرة ثانية لا تكرّره", () =>
                AddBooks(new[] { pdfA }, shelf).Count == 0 && _library.Books.Count(x => string.Equals(x.LocalPath, Path.GetFullPath(pdfA), StringComparison.OrdinalIgnoreCase)) == 1 ? null : "الكتاب تكرّر");
            A("K-DONE-UNDO", "وسم كتاب «مقروء» ثم Ctrl+Z يعيده غير مقروء (B-302 للكتب)", () =>
            {
                _undo.Clear();
                SetBooksDone(new[] { Bk(pdfB) }, true);
                if (!Bk(pdfB).IsDone) return "الوسم لم يُنفَّذ";
                UndoLast();
                return !Bk(pdfB).MarkedDone && !Bk(pdfB).IsDone ? null : "بقي مقروءًا بعد التراجع";
            });
            A("K-MARK", "علامة صفحة تُحفظ على الكتاب", () =>
            {
                var b = Bk(pdfA); int n = b.Marks.Count;
                AddPageMark(b, 3, "علامة التدقيق");
                return b.Marks.Count == n + 1 ? null : "العلامة لم تُضف";
            });
            A("K-MISSING-FILE", "كتاب ملفه غير موجود: لا يُفتح ولا يتعطل البرنامج", () =>
            {
                var ghost = new Book { Title = "غير موجود", Path = Path.Combine(bdir, "لا يوجد.pdf"), LocalPath = Path.Combine(bdir, "لا يوجد.pdf"), ShelfId = shelf!.Id };
                _library.Books.Add(ghost);
                try { OpenBook(ghost); Until(() => false, 1200); return !ReferenceEquals(_currentBook, ghost) ? null : "اعتُبر مفتوحًا"; }
                finally { _library.Books.Remove(ghost); }
            });

            if (!ReaderPane.Available) { Console.WriteLine("AUDIT note K-reader: لم تُنفَّذ فحوص القارئ — WebView2 غير متاح في هذا التشغيل"); return; }

            A("K-SWITCH-NO-LEAK", "فتح كتاب بعد كتاب بلا إغلاق: صفحة السابق لا تُسجَّل على الجديد (B-601)", () =>
            {
                var a = Bk(pdfA); var b = Bk(pdfB);
                OpenBook(a);
                if (!Opened(a, 30)) return "الكتاب الأول لم يُفتح";
                _ = _reader!.GoToAsync(20);
                if (!Until(() => a.LastPage == 20, 15_000)) return "الانتقال إلى الصفحة 20 لم يُحفظ: " + a.LastPage;
                OpenBook(b);
                if (!Opened(b, 12)) return "الكتاب الثاني لم يُفتح";
                Until(() => false, 2000);
                return b.LastPage is >= 1 and <= 12 && b.LastPage != 20 && a.LastPage == 20 ? null : $"الأول {a.LastPage}، الثاني {b.LastPage}";
            });
            A("B-601", "حدث متأخر من الكتاب السابق يصل أثناء فتح كتاب آخر: لا يُسجَّل على الكتاب الجديد", () =>
            {
                var a = Bk(pdfA); var b = Bk(pdfB);
                OpenBook(a);
                if (!Opened(a, 30)) return "الكتاب الأول لم يُفتح";
                int genA = _readerGen;
                b.LastPage = 3;
                bool fired = false;
                // حدث «الصفحة 17» من الكتاب السابق يصل والكتاب الجديد قد صار «الحالي» (يقع حين تسلّم نداءات إظهار اللوحة رسالة متأخرة)
                SmokeDuringBookOpen = () => { fired = true; OnReaderState(genA, new ReaderPane.State(17, 30, "page-width", null, null, 0, _settings.ReaderTheme, false)); };
                int leaked;
                try { OpenBook(b); leaked = b.LastPage; } finally { SmokeDuringBookOpen = null; }
                if (!fired) return "لم يُستدعَ موضع الحقن";
                if (!Opened(b, 12)) return "الكتاب الثاني لم يُفتح";
                return leaked != 17 ? null : "صفحة الكتاب السابق (17) سُجّلت على الكتاب الجديد";
            });
            A("K-PAGE-CLAMP", "آخر صفحة محفوظة أكبر من عدد صفحات الملف: تُقصّ إلى آخر صفحة", () =>
            {
                var s = Bk(pdfS); s.LastPage = 50;
                OpenBook(s);
                if (!Opened(s, 8)) return "الكتاب لم يُفتح";
                return Until(() => s.LastPage <= 8, 8000) ? null : "بقيت " + s.LastPage;
            });
            A("B-1301", "حرف B في خانة نص والكتاب معروض لا يضيف علامة صفحة", () =>
            {
                var s = Bk(pdfS);
                if (!(ReaderShown && ReferenceEquals(_currentBook, s))) return "الكتاب ليس معروضًا";
                var box = new TextBox { Width = 80, Left = 4, Top = 4 };
                Controls.Add(box); box.BringToFront();
                try
                {
                    Activate(); box.Focus(); Application.DoEvents();
                    if (!box.Focused) { Console.WriteLine("AUDIT note B-1301: لم تُنفَّذ — النافذة لم تأخذ التركيز في هذا التشغيل"); return null; }
                    int n = s.Marks.Count;
                    var msg = Message.Create(box.Handle, 0x0100, (IntPtr)(int)Keys.B, IntPtr.Zero);
                    ProcessCmdKey(ref msg, Keys.B);
                    Console.WriteLine("AUDIT note B-1301: نُفِّذت والتركيز في خانة النص");
                    bool added = s.Marks.Count != n; if (added) s.Marks.RemoveAt(s.Marks.Count - 1);
                    return added ? "أُضيفت علامة والمستخدم يكتب" : null;
                }
                finally { Controls.Remove(box); box.Dispose(); }
            });
            A("K-NOT-PDF", "ملف مضغوط باسم PDF: لا يُعرض ككتاب ولا يتعطل البرنامج", () =>
            {
                var f = Bk(fake);
                OpenBook(f);
                bool shownAsBook = Until(() => ReaderShown && ReferenceEquals(_currentBook, f) && _reader!.Info?.Pages > 0, 12_000);
                Console.WriteLine($"AUDIT note K-NOT-PDF: reader={ReaderShown} current={ReferenceEquals(_currentBook, f)} pages={_reader?.Info?.Pages}");
                if (ReaderShown) CloseReader(showHome: true);
                return !shownAsBook ? null : "عُرض كأنه كتاب";
            });
            A("K-DELETE-SHELF-OPEN", "حذف رف فيه الكتاب المفتوح: يُغلق القارئ ثم يُحذف، وCtrl+Z يعيد الرف وكتبه", () =>
            {
                var s = Bk(pdfS);
                OpenBook(s);
                if (!Opened(s, 8)) return "الكتاب لم يُفتح";
                _undo.Clear();
                int booksBefore = _library.Books.Count(x => x.ShelfId == shelf!.Id);
                Dialogs.SmokeAnswer = true;
                var live = _library.Shelves.First(x => x.Id == shelf!.Id);   // كائنات المكتبة استُبدلت بعد تراجع سابق
                try { DeleteShelfItem(live); } finally { Dialogs.SmokeAnswer = null; }
                bool closed = Until(() => !ReaderShown && _currentBook == null, 8000);
                bool gone = _library.Shelves.All(x => x.Id != shelf!.Id) && _library.Books.All(x => x.ShelfId != shelf!.Id);
                if (!closed || !gone) return $"closed={closed} gone={gone}";
                UndoLast();
                bool back = _library.Shelves.Any(x => x.Id == shelf!.Id) && _library.Books.Count(x => x.ShelfId == shelf!.Id) == booksBefore;
                return back ? null : "الرف أو كتبه لم تعد بعد التراجع";
            });
        }
        finally
        {
            SmokeAskText = oldAsk;
            if (ReaderShown) CloseReader(showHome: true);
            Until(() => !ReaderShown, 5000);
            if (shelf != null)
            {
                string id = shelf.Id;
                _library.Books.RemoveAll(x => x.ShelfId == id);
                _library.Shelves.RemoveAll(x => x.Id == id);
            }
            _undo.Clear(); _deletedKeys.Clear(); _library.Deleted.Clear(); _library.Kept.Clear();
            if (_shelfMode != oldShelfMode) ShowShelf(oldShelfMode);
            if (_shelfMode) RebuildShelf();
        }
    }
}
