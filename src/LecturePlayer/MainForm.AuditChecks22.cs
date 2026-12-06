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

    /// <summary>TB-01..TB-03: صورة الحساب والإحصائيات وتسجيل الخروج، وجرس الإشعارات بدل الشريط فوق الفيديو.</summary>
    private void RunTopBarChecks(Action<string, string, Func<string?>> A)
    {
        static bool Until(Func<bool> cond, int ms) { var w = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < w) { if (cond()) return true; Application.DoEvents(); Thread.Sleep(15); } return cond(); }

        A("TB-01", "الإشعارات في الجرس لا شريط فوق الفيديو: عدد غير المقروء، والمفتاح نفسه يُحدَّث لا يتكرر، وزر الإجراء يعمل ويُرفع، وانتهاء السبب يرفعه", () =>
        {
            if (_bellItem == null || _profileItem == null) return "لا جرس أو صورة في شريط القوائم";
            if (!_menu.Items.Contains(_bellItem) || _bellItem.Alignment != ToolStripItemAlignment.Right || _profileItem.Alignment != ToolStripItemAlignment.Right) return "ليسا في طرف الشريط";
            _notes.Clear(); UpdateBell(false);
            ShowBanner("تجربة إشعار", BannerKind.Info, seconds: 5, key: "tb1");
            if (_banner is { Visible: true }) return "ظهر الشريط فوق الفيديو";
            if (UnreadNotes != 1 || _bellItem.Badge != 1) return $"العدد {UnreadNotes}/{_bellItem.Badge}";
            ShowBanner("تجربة إشعار محدَّث", BannerKind.Warning, seconds: 5, key: "tb1");
            if (_notes.Count != 1 || _notes[0].Text != "تجربة إشعار محدَّث" || _bellItem.BadgeColor != Theme.Danger) return "المفتاح نفسه تكرر أو لم يتحدّث";
            bool ran = false;
            ShowBanner("إشعار بزر", BannerKind.Info, "نفّذ", () => ran = true, seconds: 0, key: "tb2");
            var n = _notes.First(x => x.Key == "tb2");
            if (n.ActionText != "نفّذ" || !BannerHasAction) return "زر الإجراء";
            RunNoteAction(n);
            if (!ran || _notes.Any(x => x.Key == "tb2")) return "الزر لم يعمل أو بقي";
            ShowBanner("ينتهي سببه", BannerKind.Info, "زر", () => { }, seconds: 0, key: "tb3");
            HideBanner("tb3");
            if (_notes.Any(x => x.Key == "tb3")) return "بقي إشعار انتهى سببه";
            ShowNotificationsPopup();
            if (!Until(() => _popup is { Visible: true }, 3000)) return "قائمة الإشعارات لم تظهر";
            bool listed = PopupContentForTest?.Controls.OfType<FlowLayoutPanel>().FirstOrDefault()?.Controls.Count > 0;
            _popup?.Close();
            if (UnreadNotes != 0 || _bellItem.Badge != 0) return "فتح القائمة لم يجعلها مقروءة";
            _notes.Clear(); UpdateBell(false); HideBanner();
            return listed ? null : "القائمة فارغة";
        });

        A("TB-02", "صورة الحساب: بلا حساب «دخول»؛ بحساب تُنزَّل الصورة وتُحفظ ويظهر الاسم الأول؛ والخروج يحذفها", () =>
        {
            var old = _settings.Account;
            try
            {
                _settings.Account = null; RefreshTopBar(force: true);
                if (_profileItem!.Label != "دخول" || _profileItem.Avatar != null) return "بلا حساب: " + _profileItem.Label;
                using (var bmp = new Bitmap(64, 64)) using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.SeaGreen);
                    using var ms = new MemoryStream(); bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                    var bytes = ms.ToArray();
                    AvatarFetchForTest = _ => Task.FromResult<byte[]?>(bytes);
                }
                var a = new GoogleAccountInfo { Subject = "tb-test-" + Guid.NewGuid().ToString("N")[..6], Email = "student@example.com", Name = "Wael Owais" };
                _settings.Account = a; RefreshTopBar(force: true);
                if (_profileItem.Label != "Wael" || _profileItem.Initial != "W") return "الاسم: " + _profileItem.Label;
                if (!Until(() => _profileItem.Avatar != null, 5000)) return "لم تظهر الصورة";
                if (!File.Exists(AvatarPath(a))) return "لم تُحفظ الصورة";
                _settings.Account = null; ForgetAvatar(a);   // كما في SignOutAsync: الحساب يُفرَّغ ثم تُحذف الصورة
                if (_profileItem.Label != "دخول") return "بعد الخروج: " + _profileItem.Label;
                return File.Exists(AvatarPath(a)) || _avatar != null ? "الخروج لم يحذف الصورة" : null;
            }
            finally { AvatarFetchForTest = null; _settings.Account = old; RefreshTopBar(force: true); }
        });

        A("TB-03", "لوحة الحساب: الإحصائيات (اليوم، 7 أيام، الأيام المتتالية، الفيديوهات، الدورات، الصلوات) وأوامر الحساب وتسجيل الخروج", () =>
        {
            var old = _settings.Account;
            try
            {
                var s = ComputeProfileStats();
                if (s.TodayMinutes < 0 || s.WeekMinutes < s.TodayMinutes - 0.01 || s.Watched > s.TotalVideos || s.GoalMinutes <= 0) return $"أرقام غير منطقية: {s}";
                if (HasLibrary && s.TotalVideos != _library.AllVideos.Count()) return "عدد الفيديوهات";
                _settings.Account = new GoogleAccountInfo { Subject = "tb3", Email = "s@example.com", Name = "Test" };
                var panel = BuildProfilePanel();
                var texts = Descend(panel).Select(c => c.Text).ToList();
                foreach (var need in new[] { "إحصائياتك", "مذاكرة اليوم", "آخر 7 أيام", "فيديوهات اكتملت", "صلوات اليوم", "تسجيل الخروج", "كل الإحصائيات…" })
                    if (!texts.Any(t => t.Contains(need))) return "ناقص: " + need;
                _settings.Account = null;
                var signedOut = Descend(BuildProfilePanel()).Select(c => c.Text).ToList();
                return signedOut.Any(t => t.Contains("الدخول بحساب Google")) && !signedOut.Any(t => t == "تسجيل الخروج") ? null : "بلا حساب: لا زر دخول";
            }
            finally { _settings.Account = old; }
            static IEnumerable<Control> Descend(Control c) { yield return c; foreach (Control k in c.Controls) foreach (var d in Descend(k)) yield return d; }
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
