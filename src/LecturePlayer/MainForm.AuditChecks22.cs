using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// فحوص الأداء (P-01..P-02): وجود ملفات المكتبة يُفحص في الخلفية قبل أن ينتهي حفظه، فلا يفحصه الحفظ على الواجهة؛
/// ودمج من جهاز آخر فيه تقدّم فيديوهات فقط لا يعيد بناء الشجرة كلها.
/// </summary>
internal sealed partial class MainForm
{
    /// <summary>
    /// I-29..I-30: التاريخ ميلادي وهجري (لا الهجري مرتين)، والبسملة في سطر وحدها فوق السورة في المصحف والأذكار،
    /// وأذكار الصباح والمساء المضافة من كتب السنة.
    /// </summary>
    private void RunIbadaTextChecks(Action<string, string, Func<string?>> A)
    {
        A("I-29", "التاريخ في «عبادتي»: ميلادي ثم هجري، لا الهجري مرتين (تقويم ar-SA الافتراضي أم القرى)", () =>
        {
            string g = PrayerTimes.GregorianText(new DateOnly(2026, 12, 6));
            if (g != "الأحد 6 ديسمبر 2026") return "الميلادي: " + g;
            if (PrayerTimes.GregorianText(new DateOnly(2026, 12, 6), withYear: false) != "الأحد 6 ديسمبر") return "بلا سنة";
            var v = _ibadaView;
            if (v == null) return null;
            string t = v.DateTextForTest;
            int hijri = t.Split("هـ").Length - 1;
            return t.Contains("ديسمبر") || t.Contains("يناير") || t.Contains("نوفمبر") || !t.Contains("هـ") ? (hijri <= 1 ? null : "الهجري مكرر: " + t) : "لا تاريخ ميلادي: " + t;
        });

        A("I-30", "البسملة في سطر وحدها فوق السورة (المصحف والأذكار)، والفاتحة آيتها الأولى البسملة، والتوبة بلا بسملة؛ وأذكار الصباح والمساء المضافة", () =>
        {
            var q = Quran.Current;
            if (q == null) return "لا مصحف مضمّن";
            if (q.Page(1).First().Text != Quran.Basmala) return "البسملة لا تطابق الآية الأولى من الفاتحة";
            string html = QuranPage.BuildHtml(q, q.Page(2), 2, 0, 0, null, null);
            if (!html.Contains("<div class=\"basmala\">" + System.Net.WebUtility.HtmlEncode(Quran.Basmala) + "</div>")) return "لا بسملة مستقلة فوق البقرة";
            if (html.Contains("data-a=\"1\">" + System.Net.WebUtility.HtmlEncode(Quran.Basmala))) return "البسملة بقيت داخل الآية الأولى";
            string fatiha = QuranPage.BuildHtml(q, q.Page(1), 1, 0, 0, null, null);
            if (fatiha.Contains("class=\"basmala\"")) return "الفاتحة: البسملة آيتها الأولى لا سطر منفصل";
            var tawba = q.Page(q.PageOf(9, 1)).Where(a => a.Sura == 9).ToList();
            if (QuranPage.BuildHtml(q, tawba, null, 0, 0, null, null).Contains("class=\"basmala\"")) return "التوبة بلا بسملة";
            var book = AdhkarBook.Current;
            string ikhlas = UI.AdhkarPage.WithBasmalaOnTop(book[AdhkarBook.Morning]!.Items[0].Text);
            if (!ikhlas.StartsWith(Quran.Basmala + "\n", StringComparison.Ordinal) || ikhlas.Split('\n')[1].StartsWith("بِسْمِ")) return "الأذكار: البسملة ليست في سطر وحدها";
            string dua = book[AdhkarBook.Morning]!.Items.First(d => (d.Reference ?? "").StartsWith("صحيح البخاري 6306")).Text;
            if (UI.AdhkarPage.WithBasmalaOnTop(dua) != dua) return "دعاء غُيّر بلا بسملة";
            var m = book[AdhkarBook.Morning]!.Items; var e = book[AdhkarBook.Evening]!.Items;
            if (m.Count != 15 || e.Count != 15) return $"العدد صباح {m.Count} مساء {e.Count}";
            if (!m.Any(d => d.Text.StartsWith("أَصْبَحْنَا وَأَصْبَحَ الْمُلْكُ لِلَّهِ") && (d.Reference ?? "").StartsWith("صحيح مسلم 2723"))) return "ناقص: أصبحنا وأصبح الملك لله";
            if (!m.Any(d => d.Text.Contains("عِلْمًا نَافِعًا") && (d.Reference ?? "").StartsWith("سنن ابن ماجه 925"))) return "ناقص: علمًا نافعًا";
            if (!m.Any(d => d.Text == "أَسْتَغْفِرُ اللَّهَ وَأَتُوبُ إِلَيْهِ" && d.Count == 100)) return "ناقص: الاستغفار مائة";
            var baqara = e.FirstOrDefault(d => (d.Reference ?? "").StartsWith("صحيح البخاري 5009"));
            string verses = q.Page(q.PageOf(2, 285)).First(a => a.Sura == 2 && a.Aya == 285).Text + " " + q.Page(q.PageOf(2, 286)).First(a => a.Sura == 2 && a.Aya == 286).Text;
            if (baqara?.Text != verses) return "آخر آيتين من البقرة لا تطابقان نص المصحف";
            return e.Any(d => d.Count == 10 && (d.Reference ?? "").StartsWith("صحيح مسلم 2693")) ? null : "ناقص: التهليل عشرًا";
        });
    }

    private void RunPerfChecks(Action<string, string, Func<string?>> A)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(15); } return cond(); }

        A("P-01", "وجود ملفات المكتبة يُفحص في الخلفية (للحفظ وبناء الشجرة)، ولا يُعاد فحص ما فُحص حديثًا", () =>
        {
            var v = _library.AllVideos.FirstOrDefault(x => !x.IsOnline && File.Exists(x.LocalPath));
            if (v == null) return "لا فيديو محلي في مكتبة الفحص";
            FileCache.Clear();
            WarmFileCache();
            if (!Until(() => FileWarmForTest.IsCompleted, 10_000)) return "الفحص في الخلفية لم ينته";
            double age = FileCache.AgeSeconds(v.LocalPath);
            if (age < 0 || age > 30) return $"الفيديو لم يُفحص في الخلفية (العمر {age})";
            int again = FileCache.Refresh(new[] { v.LocalPath });
            return again == 0 ? null : "أُعيد فحص ملف فُحص للتو";
        });

        A("P-02", "دمج من جهاز آخر فيه تقدّم فيديو فقط: تُحدَّث العقد بلا إعادة بناء الشجرة؛ وتغيير اسم دورة يعيد بناءها", () =>
        {
            if (string.IsNullOrEmpty(_libraryPath)) return "لا مكتبة مفتوحة";
            string oldFilter = _settings.CourseFilter, oldSearch = _searchBox.Text;
            var c = _library.Courses.FirstOrDefault(x => x.Groups.Any(g => g.Videos.Count > 0));
            if (c == null) return "لا دورة فيها فيديو";
            string oldName = c.Name;
            try
            {
                _settings.CourseFilter = "all"; _searchBox.Text = "";
                SaveLibrary();
                var v = c.Groups.First(g => g.Videos.Count > 0).Videos[0];
                var other = Storage.LoadLibrary(_libraryPath);
                var ov = other.AllVideos.First(x => LibrarySync.VideoKey(x) == LibrarySync.VideoKey(v));
                ov.LastPositionMs = v.LastPositionMs + 4321; ov.UpdatedUtc = DateTime.UtcNow.AddMinutes(1);
                Thread.Sleep(50);
                Storage.SaveLibrary(_libraryPath, other);
                int builds = StatTreeBuilds;
                if (!MergeExternalChanges()) return "لم يُدمج التغيير";
                if (v.LastPositionMs != ov.LastPositionMs) return "موضع الفيديو لم يُؤخذ من الجهاز الآخر";
                if (StatTreeBuilds != builds) return "أُعيد بناء الشجرة لتقدّم فيديو فقط";
                other = Storage.LoadLibrary(_libraryPath);
                var oc = other.Courses.First(x => x.Id == c.Id);
                oc.Name = oldName + " (من جهاز آخر)"; oc.InfoUpdatedUtc = DateTime.UtcNow.AddMinutes(2); oc.NameUpdatedUtc = oc.InfoUpdatedUtc;
                Thread.Sleep(50);
                Storage.SaveLibrary(_libraryPath, other);
                if (!MergeExternalChanges()) return "لم يُدمج تغيير الاسم";
                return StatTreeBuilds > builds ? null : "تغيير اسم الدورة لم يُعد بناء الشجرة";
            }
            finally
            {
                c.Name = oldName; c.NameUpdatedUtc = DateTime.UtcNow.AddMinutes(3); c.InfoUpdatedUtc = c.NameUpdatedUtc;
                _settings.CourseFilter = oldFilter; _searchBox.Text = oldSearch;
                MarkDirty(); SaveLibrary(); RebuildTree();
            }
        });
    }
}
