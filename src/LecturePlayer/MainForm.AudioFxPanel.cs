using System.Globalization;
using System.Text.Json;
using LecturePlayer.Data;
using LecturePlayer.Data.AudioFx;
using LecturePlayer.UI;

namespace LecturePlayer;

internal sealed partial class MainForm
{
    /// <summary>
    /// لوحة «الصوت والمؤثرات»: اختيار المؤثر وحفظه وربطه بالدورة، المعادل والمعالجة، والميكسر (قنوات البرنامج + جهاز الإخراج
    /// + تعويض تأخير السماعة + ميكسر تسجيل الشرح). كل تغيير يُسمع فورًا.
    /// </summary>
    internal sealed class AudioFxForm : Form
    {
        private readonly MainForm _host;
        private bool _loading;
        private readonly ComboBox _preset = new() { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly ToggleSwitch _forCourse = new();
        private readonly Label _status = new() { AutoSize = false };
        private readonly PillButton _retry = new("حاول مرة أخرى", PillStyle.Primary);
        private readonly PillButton _save = new("حفظ باسم…"), _delete = new("حذف"), _export = new("تصدير…"), _import = new("استيراد…");
        private readonly FxFader[] _eq = new FxFader[FxParams.EqBands];
        private readonly FxFader _preamp;
        private readonly ToggleSwitch _mono = new(), _gate = new(), _comp = new(), _deEss = new(), _leveler = new(), _limiter = new(), _micClean = new();
        private readonly FxFader _balance, _gateDb, _compStrength, _presence, _crossfeed, _sync;
        private readonly ComboBox _hp = new() { DropDownStyle = ComboBoxStyle.DropDownList }, _hum = new() { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly ComboBox _device = new() { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly List<(string? Id, string Name)> _devices = new();
        private static readonly int[] HpChoices = { 0, 60, 70, 80, 90, 100, 120, 150 };
        private readonly System.Windows.Forms.Timer _timer = new() { Interval = 50 };
        private readonly List<Strip> _strips = new();

        internal sealed record Strip(string Key, FxFader Fader, FxMeter? Meter, ChipToggle Mute);

        internal Strip? StripForTest(string key) => _strips.FirstOrDefault(s => s.Key == key);
        internal ComboBox PresetBoxForTest => _preset;
        internal FxFader[] EqForTest => _eq;
        internal ToggleSwitch ForCourseForTest => _forCourse;
        internal string StatusForTest => _status.Text;

        public AudioFxForm(MainForm host)
        {
            _host = host;
            Text = "الصوت والمؤثرات والميكسر";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false; ShowIcon = false;
            StartPosition = FormStartPosition.CenterParent;
            RightToLeft = RightToLeft.Yes;
            RightToLeftLayout = false; // التموضع يدوي من اليمين
            BackColor = Theme.Window; ForeColor = Theme.Text;
            Font = new Font("Segoe UI", 9.5f);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(980, 720);
            DpiFit.KeepOnScreen(this);
            KeyPreview = true;
            HandleCreated += (_, _) => NativeMethods.UseDarkTitleBar(this);
            KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { Close(); e.Handled = true; } };

            _preamp = new FxFader { Minimum = -12, Maximum = 12, Step = 0.5f, Mark = 0, Caption = "التمهيد", Format = Db };
            _balance = H("التوازن", -1, 1, 0, 0.05f, v => Math.Abs(v) < 0.01f ? "الوسط" : v < 0 ? $"يسار {Math.Abs(v) * 100:0}٪" : $"يمين {v * 100:0}٪", mark: 0);
            _gateDb = H("حد البوابة", -80, -30, -50, 1, v => $"{v:0} dB");
            _compStrength = H("قوة الضغط", 0, 10, 5, 0.5f, v => v.ToString("0.#", CultureInfo.InvariantCulture));
            _presence = H("وضوح الكلام", 0, 9, 0, 0.5f, v => v <= 0 ? "معطل" : $"+{v:0.#} dB");
            _crossfeed = H("سماعة الأذن", 0, 1, 0, 0.05f, v => v <= 0 ? "معطلة" : $"{v * 100:0}٪");
            _sync = H("تأخير السماعة", 0, 400, 0, 10, v => v <= 0 ? "لا تعويض" : $"{v:0} مللي ثانية");

            BuildHeader();
            BuildEq();
            BuildProcessing();
            BuildMixer();

            _timer.Tick += (_, _) => Tick();
            Shown += (_, _) => _timer.Start();
            FormClosed += (_, _) => { _timer.Stop(); _timer.Dispose(); };
            RefreshAll();
        }

        private static string Db(float v) => (v > 0 ? "+" : "") + v.ToString("0.#", CultureInfo.InvariantCulture);

        private FxFader H(string caption, float min, float max, float def, float step, Func<float, string> fmt, float? mark = null) =>
            new() { Vertical = false, Caption = caption, Minimum = min, Maximum = max, Default = def, Step = step, Format = fmt, Mark = mark };

        /// <summary>x من اليمين ← x من اليسار داخل عرض w.</summary>
        private static int R(int w, int right, int width) => w - right - width;

        /// <summary>كارت بحواف مدورة وشريط لون بجانب العنوان، وتلميح صغير على الطرف الآخر.</summary>
        private Panel Card(string title, Rectangle bounds, string? hint = null)
        {
            var card = new Panel { Bounds = bounds, BackColor = Theme.Panel };
            card.Paint += (_, e) =>
            {
                var g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(Theme.Window);
                var r = new RectangleF(0.5f, 0.5f, card.Width - 1.5f, card.Height - 1.5f);
                Modern.FillRound(g, Theme.Panel, r, 10);
                Modern.DrawRound(g, Theme.Border, r, 10);
                Modern.FillRound(g, Theme.Accent, new RectangleF(card.Width - 15, 11, 4, 16), 2);
            };
            card.Controls.Add(new Label
            {
                Text = title, Bounds = new Rectangle(10, 7, bounds.Width - 32, 24), ForeColor = Theme.Text, BackColor = Theme.Panel,
                Font = new Font("Segoe UI", 10.5f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight, RightToLeft = RightToLeft.Yes
            });
            if (hint != null)
                card.Controls.Add(new Label
                {
                    Text = hint, Bounds = new Rectangle(14, 9, Math.Min(330, bounds.Width / 2), 20), ForeColor = Theme.Muted, BackColor = Theme.Panel,
                    Font = new Font("Segoe UI", 8.5f), TextAlign = ContentAlignment.MiddleLeft, RightToLeft = RightToLeft.Yes
                });
            Controls.Add(card);
            return card;
        }

        /// <summary>قائمة اختيار غامقة مرسومة بالكامل (بدل الأبيض الافتراضي). withHints = تلميح المؤثر بخط باهت في القائمة المفتوحة.</summary>
        private static void DarkCombo(ComboBox cb, bool withHints = false)
        {
            cb.DrawMode = DrawMode.OwnerDrawFixed;
            cb.FlatStyle = FlatStyle.Flat;
            cb.BackColor = Theme.Input; cb.ForeColor = Theme.Text;
            cb.ItemHeight = 24;
            cb.HandleCreated += (_, _) => NativeMethods.UseDarkExplorerTheme(cb);
            cb.DrawItem += (_, e) =>
            {
                bool edit = (e.State & DrawItemState.ComboBoxEdit) != 0;
                bool sel = !edit && (e.State & DrawItemState.Selected) != 0;
                using (var b = new SolidBrush(sel ? Theme.AccentDark : Theme.Input)) e.Graphics.FillRectangle(b, e.Bounds);
                if (e.Index < 0 || e.Index >= cb.Items.Count) return;
                var item = cb.Items[e.Index];
                var box = Rectangle.Inflate(e.Bounds, -8, 0);
                const TextFormatFlags rtl = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.RightToLeft | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
                TextRenderer.DrawText(e.Graphics, cb.GetItemText(item), cb.Font, box, Theme.Text, rtl | TextFormatFlags.Right);
                if (withHints && !edit && item is FxPreset p && p.Hint.Length > 0)
                {
                    using var small = new Font(cb.Font.FontFamily, 8.5f);
                    int nameW = TextRenderer.MeasureText(cb.GetItemText(item), cb.Font).Width;
                    TextRenderer.DrawText(e.Graphics, p.Hint, small, new Rectangle(box.Left, box.Top, Math.Max(0, box.Width - nameW - 16), box.Height), Theme.Muted, rtl | TextFormatFlags.Left);
                }
            };
        }

        private static T Style<T>(T c) where T : Control
        {
            FormKit.Style(c);
            if (c is ToggleSwitch ts) { ts.BackColor = Theme.Panel; ts.Font = new Font("Segoe UI", 9.5f); }
            if (c is ComboBox cb) { cb.RightToLeft = RightToLeft.Yes; DarkCombo(cb); }
            return c;
        }

        // ---------------- الأعلى: المؤثر ----------------

        private void BuildHeader()
        {
            var card = Card("المؤثر", new Rectangle(12, 10, 956, 92), "اختر مؤثرًا جاهزًا، أو عدّل ما تحته واحفظه باسمك");
            int w = card.Width;
            _preset.RightToLeft = RightToLeft.Yes;
            _preset.Font = new Font("Segoe UI", 10.5f, FontStyle.Bold);
            DarkCombo(_preset, withHints: true);
            _preset.DropDownWidth = 470;
            _preset.MaxDropDownItems = 16;
            _preset.Bounds = new Rectangle(R(w, 24, 290), 34, 290, 28);
            card.Controls.Add(_preset);
            int x = R(w, 324, 0);
            foreach (var b in new[] { _save, _delete, _export, _import })
            {
                b.AutoSizeToText();
                b.Height = 30;
                x -= b.Width + 6;
                b.Location = new Point(x, 33);
                card.Controls.Add(b);
            }
            Style(_forCourse);
            _forCourse.Bounds = new Rectangle(R(w, 20, 560), 63, 560, 26);
            card.Controls.Add(_forCourse);
            _status.Bounds = new Rectangle(12, 64, w - 590, 24);
            _status.ForeColor = Theme.Muted; _status.BackColor = Theme.Panel;
            _status.TextAlign = ContentAlignment.MiddleLeft;
            _status.RightToLeft = RightToLeft.Yes;
            card.Controls.Add(_status);
            _retry.AutoSizeToText(); _retry.Height = 30;
            _retry.Location = new Point(12, 33);
            _retry.Visible = false;
            card.Controls.Add(_retry);

            _preset.SelectedIndexChanged += (_, _) => { if (!_loading) PickPreset(); };
            _forCourse.CheckedChanged += (_, _) => { if (!_loading) ToggleCourse(); };
            _save.Click += (_, _) => SaveAs();
            _delete.Click += (_, _) => DeletePreset();
            _export.Click += (_, _) => ExportPreset();
            _import.Click += (_, _) => ImportPreset();
            _retry.Click += (_, _) => _host.RetryFx();
            _host.SetTip(_save, "احفظ الإعدادات الحالية مؤثرًا باسم تختاره");
            _host.SetTip(_forCourse, "يُطبَّق هذا المؤثر تلقائيًا على كل محاضرات الدورة، ويصل إلى جهازك الآخر مع المكتبة");
        }

        // ---------------- المعادل ----------------

        private void BuildEq()
        {
            var card = Card("المعادل", new Rectangle(R(980, 12, 500), 110, 500, 340), "نقر مزدوج على شريط يعيده إلى الصفر");
            int w = card.Width, fw = 42, top = 38, h = 290;
            string[] names = { "60", "170", "310", "600", "1ك", "3ك", "6ك", "12ك", "14ك", "16ك" };
            // من اليسار إلى اليمين: التمهيد ثم الترددات تصاعديًا (اتجاه المعادلات المعتاد)
            _preamp.Bounds = new Rectangle(10, top, fw, h);
            card.Controls.Add(_preamp);
            for (int i = 0; i < FxParams.EqBands; i++)
            {
                var f = _eq[i] = new FxFader { Minimum = -12, Maximum = 12, Step = 0.5f, Mark = 0, Caption = names[i], Format = Db, FillBelow = Theme.Folder };
                f.Bounds = new Rectangle(10 + (i + 1) * (fw + 2), top, fw, h);
                card.Controls.Add(f);
            }
            foreach (var f in _eq.Append(_preamp)) { f.ValueChanged += _ => Changed(false); f.Committed += _ => Changed(true); }
            _host.SetTip(_preamp, "رفع كل النطاقات أو خفضها معًا (نقر مزدوج = صفر)");
        }

        // ---------------- المعالجة ----------------

        private void BuildProcessing()
        {
            var card = Card("المعالجة", new Rectangle(12, 110, 448, 340));
            int w = card.Width, y = 36, rowH = 27;
            void Row(Control c, int height = 26) { c.Bounds = new Rectangle(10, y, w - 20, height); card.Controls.Add(c); y += rowH; }
            void Check(ToggleSwitch c, string text) { c.Text = text; Style(c); Row(c, 26); c.CheckedChanged += (_, _) => Changed(true); }

            Check(_mono, "أحادي: الصوت في الأذنين (تسجيل في جهة واحدة)");
            Row(_balance);
            // قطع المنخفض وإزالة الطنين في سطر واحد
            var hpLabel = new Label { Text = "قطع المنخفض", AutoSize = false, Bounds = new Rectangle(R(w, 10, 100), y + 4, 100, 22), ForeColor = Theme.Text, BackColor = Theme.Panel, TextAlign = ContentAlignment.MiddleRight };
            Style(_hp); _hp.Bounds = new Rectangle(R(w, 112, 100), y, 100, 26);
            foreach (int hz in HpChoices) _hp.Items.Add(hz == 0 ? "معطل" : $"{hz} هرتز");
            var humLabel = new Label { Text = "إزالة الطنين", AutoSize = false, Bounds = new Rectangle(R(w, 222, 90), y + 4, 90, 22), ForeColor = Theme.Text, BackColor = Theme.Panel, TextAlign = ContentAlignment.MiddleRight };
            Style(_hum); _hum.Bounds = new Rectangle(R(w, 314, 110), y, 110, 26);
            _hum.Items.AddRange(new object[] { "معطلة", "50 هرتز", "60 هرتز" });
            card.Controls.AddRange(new Control[] { hpLabel, _hp, humLabel, _hum });
            _hp.SelectedIndexChanged += (_, _) => Changed(true);
            _hum.SelectedIndexChanged += (_, _) => Changed(true);
            y += rowH + 3;
            Check(_gate, "بوابة الضوضاء: تخفض الخلفية بين الجمل");
            Row(_gateDb);
            Check(_comp, "الضاغط: يرفع الخافت ويخفض المرتفع");
            Row(_compStrength);
            Row(_presence);
            Check(_deEss, "تخفيف صفير حرف السين");
            Row(_crossfeed);
            // آخر سطرين جنبًا إلى جنب
            _leveler.Text = "توحيد المستوى تلقائيًا"; Style(_leveler); _leveler.Bounds = new Rectangle(R(w, 10, 212), y, 212, 26); card.Controls.Add(_leveler);
            _limiter.Text = "المحدد (يمنع التشويش)"; Style(_limiter); _limiter.Bounds = new Rectangle(R(w, 226, 212), y, 212, 26); card.Controls.Add(_limiter);
            _leveler.CheckedChanged += (_, _) => Changed(true);
            _limiter.CheckedChanged += (_, _) => Changed(true);
            foreach (var f in new[] { _balance, _gateDb, _compStrength, _presence, _crossfeed }) { f.ValueChanged += _ => Changed(false); f.Committed += _ => Changed(true); }
        }

        // ---------------- الميكسر ----------------

        private void BuildMixer()
        {
            var card = Card("الميكسر", new Rectangle(12, 458, 956, 252));
            int w = card.Width, sw = 92, top = 52, fh = 166;
            var defs = new (string Key, string Name, bool Meter, string Tip)[]
            {
                ("master", "العام", true, "الصوت العام للبرنامج (مثل شريط الصوت)"), ("lecture", "المحاضرة", true, "صوت الفيديو أو المحاضرة"),
                ("web", "المنصات", false, "صوت المنصات مثل يوديمي"), ("ibada", "العبادة", false, "الأذان والأذكار والتنبيهات"),
                ("mic", "الميكروفون", true, "الميكروفون في تسجيل الشرح (يُطبَّق على الملف عند حفظه)"), ("system", "صوت الجهاز", true, "صوت الجهاز في تسجيل الشرح (يُطبَّق على الملف عند حفظه)")
            };
            // عنوانا المجموعتين: التشغيل (4 قنوات) وتسجيل الشرح (قناتان)، وخط فاصل بينهما
            Label Group(string text, int right, int count) => new()
            {
                Text = text, Bounds = new Rectangle(R(w, right, count * (sw + 6) - 6), 32, count * (sw + 6) - 6, 18), ForeColor = Theme.Muted, BackColor = Theme.Panel,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleCenter, RightToLeft = RightToLeft.Yes
            };
            card.Controls.Add(Group("التشغيل", 10, 4));
            card.Controls.Add(Group("تسجيل الشرح", 10 + 4 * (sw + 6), 2));
            card.Controls.Add(new Panel { BackColor = Theme.Border, Bounds = new Rectangle(R(w, 10 + 4 * (sw + 6) - 4, 1), 34, 1, fh + 50) });
            for (int i = 0; i < defs.Length; i++)
            {
                var (key, name, hasMeter, tip) = defs[i];
                int x = R(w, 10 + i * (sw + 6), sw);
                var fader = new FxFader { Minimum = 0, Maximum = 200, Step = 1, Default = 100, Mark = 100, Caption = name, Format = v => $"{v:0}٪", Fill = key == "master" ? Theme.Folder : Theme.Accent };
                fader.Bounds = new Rectangle(x + (hasMeter ? 0 : 6), top, hasMeter ? sw - 14 : sw - 12, fh);
                card.Controls.Add(fader);
                FxMeter? meter = null;
                if (hasMeter)
                {
                    meter = new FxMeter { Bounds = new Rectangle(x + sw - 12, top + 22, 8, fh - 44) };
                    card.Controls.Add(meter);
                }
                var mute = new ChipToggle("كتم", false) { Height = 24 };
                mute.Location = new Point(x + (sw - mute.Width) / 2, top + fh + 6);
                card.Controls.Add(mute);
                _host.SetTip(fader, tip);
                var strip = new Strip(key, fader, meter, mute);
                _strips.Add(strip);
                fader.ValueChanged += _ => MixerChanged(strip, save: false);
                fader.Committed += _ => MixerChanged(strip, save: true);
                mute.CheckedChanged += (_, _) => MixerChanged(strip, save: true);
            }
            // يسار الميكسر: جهاز الإخراج والتزامن وتنظيف الميكروفون
            int lx = 12, lw = w - defs.Length * (sw + 6) - 30;
            var devLabel = new Label { Text = "جهاز الإخراج (عند تشغيل المؤثرات):", Bounds = new Rectangle(lx, top, lw, 22), ForeColor = Theme.Text, BackColor = Theme.Panel, TextAlign = ContentAlignment.MiddleRight };
            Style(_device); _device.Bounds = new Rectangle(lx, top + 24, lw, 26);
            _sync.Bounds = new Rectangle(lx, top + 62, lw, 28);
            _micClean.Text = "تنظيف صوت الميكروفون في تسجيل الشرح"; Style(_micClean); _micClean.Bounds = new Rectangle(lx, top + 100, lw, 26);
            var note = new Label
            {
                Text = "سماعة بلوتوث؟ إن سبق الفمُ الصوتَ فارفع «تأخير السماعة».\nالميكروفون وصوت الجهاز يُطبَّقان على ملف التسجيل.",
                Bounds = new Rectangle(lx, top + 130, lw, 78), ForeColor = Theme.Muted, BackColor = Theme.Panel, TextAlign = ContentAlignment.TopRight
            };
            card.Controls.AddRange(new Control[] { devLabel, _device, _sync, _micClean, note });
            _device.SelectedIndexChanged += (_, _) =>
            {
                if (_loading || _device.SelectedIndex < 0 || _device.SelectedIndex >= _devices.Count) return;
                _host.ChangeFxDevice(_devices[_device.SelectedIndex].Id);
                RefreshState();
            };
            _sync.ValueChanged += _ => { if (!_loading) { _host.Afx.SyncMs = (int)_sync.Value; _host._fx.SyncMs = (int)_sync.Value; } };
            _sync.Committed += _ => { if (!_loading) _host.AudioFxChanged(); };
            _micClean.CheckedChanged += (_, _) => { if (!_loading) { _host.Afx.MicClean = _micClean.Checked; _host.AudioFxChanged(); } };
        }

        // ---------------- تحميل وقراءة ----------------

        /// <summary>كل شيء من الإعدادات (عند الفتح، أو عند تغيّر الدورة أو المؤثر من خارج اللوحة).</summary>
        public void RefreshAll()
        {
            if (IsDisposed) return;
            _loading = true;
            try
            {
                var a = _host.Afx;
                var course = _host.AudioFxCourse;
                string id = _host.AudioFxPresetIdFor(course);
                _preset.Items.Clear();
                var all = FxPresets.BuiltIn.Concat(a.UserPresets).ToList();
                if (a.Custom != null) all.Add(new FxPreset { Id = FxPresets.CustomId, Name = "معدَّل (غير محفوظ)", Params = a.Custom });
                foreach (var p in all) _preset.Items.Add(p);
                int sel = all.FindIndex(p => p.Id == id);
                _preset.SelectedIndex = sel >= 0 ? sel : 0;
                _forCourse.Visible = course != null;
                _forCourse.Text = course != null ? $"استخدم هذا المؤثر لدورة «{course.Name}»\u200F دائمًا" : "";
                _forCourse.Checked = course?.AudioPreset != null;
                LoadParams(_host.EffectiveFx(course));
                var cur = _preset.SelectedItem as FxPreset;
                _delete.Enabled = cur != null && !cur.BuiltIn && cur.Id != FxPresets.CustomId;
                _export.Enabled = cur != null;

                foreach (var s in _strips)
                {
                    var (level, muted) = s.Key switch
                    {
                        "master" => (_host.MasterVolume, _host._muted),
                        "lecture" => (a.LectureLevel, a.LectureMuted),
                        "web" => (a.WebLevel, a.WebMuted),
                        "ibada" => (a.IbadaLevel, a.IbadaMuted),
                        "mic" => (a.MicLevel, a.MicMuted),
                        _ => (a.SystemLevel, a.SystemMuted),
                    };
                    s.Fader.Value = level;
                    s.Mute.Checked = muted;
                }
                _devices.Clear();
                _devices.Add((null, "الجهاز الافتراضي في ويندوز"));
                foreach (var (did, name) in FxEngine.Devices()) _devices.Add((did, name));
                if (a.OutputDeviceId != null && _devices.All(d => d.Id != a.OutputDeviceId)) _devices.Add((a.OutputDeviceId, "الجهاز المختار (غير موصول الآن)"));
                _device.Items.Clear();
                foreach (var d in _devices) _device.Items.Add(d.Name);
                _device.SelectedIndex = Math.Max(0, _devices.FindIndex(d => d.Id == a.OutputDeviceId));
                _sync.Value = a.SyncMs;
                _micClean.Checked = a.MicClean;
            }
            finally { _loading = false; }
            RefreshState();
        }

        public void RefreshState()
        {
            if (IsDisposed) return;
            _status.Text = _host.FxStatusText();
            // لون الحالة: أخضر يعمل، برتقالي احتياطي، باهت بلا معالجة
            _status.ForeColor = _host._fxFallback ? Theme.Folder : _host._fx.Attached ? Theme.Success : Theme.Muted;
            _retry.Visible = _host._fxFallback;
        }

        private void LoadParams(FxParams p)
        {
            bool was = _loading;
            _loading = true;
            try
            {
                var eq = FxParams.Fix(p.Eq);
                for (int i = 0; i < _eq.Length; i++) _eq[i].Value = eq[i];
                _preamp.Value = p.PreampDb;
                _mono.Checked = p.Mono;
                _balance.Value = p.Balance;
                int hpIdx = Array.FindIndex(HpChoices, hz => Math.Abs(hz - p.HighPassHz) < 1);
                if (hpIdx < 0) hpIdx = p.HighPassHz > 0 ? Array.FindIndex(HpChoices, hz => hz >= p.HighPassHz) : 0;
                _hp.SelectedIndex = hpIdx < 0 ? HpChoices.Length - 1 : hpIdx;
                _hum.SelectedIndex = p.HumHz == 50 ? 1 : p.HumHz == 60 ? 2 : 0;
                _gate.Checked = p.GateDb < 0;
                _gateDb.Value = p.GateDb < 0 ? p.GateDb : -50;
                _comp.Checked = p.Compressor;
                _compStrength.Value = p.Compressor ? Math.Clamp((-12 - p.CompThresholdDb) / 2.4f, 0, 10) : 5;
                _presence.Value = p.PresenceDb;
                _deEss.Checked = p.DeEss;
                _crossfeed.Value = p.Crossfeed;
                _leveler.Checked = p.Leveler;
                _limiter.Checked = p.Limiter;
                _gateDb.Enabled = _gate.Checked;
                _compStrength.Enabled = _comp.Checked;
            }
            finally { _loading = was; }
        }

        /// <summary>الإعدادات كما في اللوحة الآن.</summary>
        internal FxParams ReadParams()
        {
            var basis = _host.EffectiveFx(_host.AudioFxCourse).Clone();
            var p = basis;
            p.Eq = _eq.Select(f => f.Value).ToArray();
            p.PreampDb = _preamp.Value;
            p.Mono = _mono.Checked;
            p.Balance = _balance.Value;
            p.HighPassHz = _hp.SelectedIndex > 0 ? HpChoices[_hp.SelectedIndex] : 0;
            p.HumHz = _hum.SelectedIndex switch { 1 => 50, 2 => 60, _ => 0 };
            p.GateDb = _gate.Checked ? _gateDb.Value : 0;
            p.Compressor = _comp.Checked;
            if (_comp.Checked)
            {
                // «قوة الضغط» تحدد الحد والنسبة والتعويض معًا (إن تغيّرت عن قيمة المؤثر)
                float s = _compStrength.Value;
                // كما تعرضه اللوحة (خطوة 0.5): بلا تحريك لا تتغير قيم المؤثر
                float was = MathF.Round(Math.Clamp((-12 - basis.CompThresholdDb) / 2.4f, 0, 10) * 2) / 2;
                if (!basis.Compressor || Math.Abs(s - was) > 0.01f)
                {
                    p.CompThresholdDb = -12 - s * 2.4f;
                    p.CompRatio = 1.5f + s * 0.45f;
                    p.CompMakeupDb = s * 0.9f;
                }
            }
            p.PresenceDb = _presence.Value;
            p.DeEss = _deEss.Checked;
            p.Crossfeed = _crossfeed.Value;
            p.Leveler = _leveler.Checked;
            p.Limiter = _limiter.Checked;
            return p.Sanitized();
        }

        // ---------------- التغييرات ----------------

        /// <summary>تعديل يدوي: يصير المؤثر «معدَّلًا» (عامًا)، ويُسمع فورًا. save = نهاية السحب أو أمر واحد.</summary>
        private void Changed(bool save)
        {
            if (_loading) return;
            _gateDb.Enabled = _gate.Checked;
            _compStrength.Enabled = _comp.Checked;
            var a = _host.Afx;
            var p = ReadParams();
            if (a.PresetId == FxPresets.CustomId && a.Custom != null && a.Custom.SameAs(p) && _host.AudioFxCourse?.AudioPreset == null) return;
            a.Custom = p;
            a.PresetId = FxPresets.CustomId;
            bool courseChanged = false;
            if (_host.AudioFxCourse is { AudioPreset: not null } c) { c.AudioPreset = null; courseChanged = true; }
            if (save) _host.AudioFxChanged(courseChanged);
            else _host.AudioFxPreview();
            if (save || courseChanged) RefreshHeaderOnly();
        }

        /// <summary>قائمة المؤثرات وحالة الربط بعد تعديل (بلا لمس أشرطة المعالجة).</summary>
        private void RefreshHeaderOnly()
        {
            var a = _host.Afx;
            _loading = true;
            try
            {
                if (a.Custom != null && !_preset.Items.Cast<FxPreset>().Any(p => p.Id == FxPresets.CustomId))
                    _preset.Items.Add(new FxPreset { Id = FxPresets.CustomId, Name = "معدَّل (غير محفوظ)", Params = a.Custom });
                string id = _host.AudioFxPresetIdFor(_host.AudioFxCourse);
                for (int i = 0; i < _preset.Items.Count; i++) if (((FxPreset)_preset.Items[i]!).Id == id) { _preset.SelectedIndex = i; break; }
                _forCourse.Checked = _host.AudioFxCourse?.AudioPreset != null;
                var cur = _preset.SelectedItem as FxPreset;
                _delete.Enabled = cur != null && !cur.BuiltIn && cur.Id != FxPresets.CustomId;
            }
            finally { _loading = false; }
            RefreshState();
        }

        private void PickPreset()
        {
            if (_preset.SelectedItem is not FxPreset p) return;
            var c = _host.AudioFxCourse;
            bool courseChanged = false;
            if (_forCourse.Checked && c != null && p.Id != FxPresets.CustomId) { c.AudioPreset = p.Id; courseChanged = true; }
            else
            {
                if (c?.AudioPreset != null) { c.AudioPreset = null; courseChanged = true; }
                _host.Afx.PresetId = p.Id;
            }
            if (p.Id != FxPresets.OriginalId) _host.Afx.LastEffectId = p.Id;
            _host.AudioFxChanged(courseChanged);
            RefreshAll();
        }

        private void ToggleCourse()
        {
            var c = _host.AudioFxCourse;
            if (c == null) return;
            if (_forCourse.Checked)
            {
                string id = _host.AudioFxPresetIdFor(c);
                if (id == FxPresets.CustomId)
                {
                    // التعديل غير المحفوظ يُحفظ أولًا باسم (لكي يصل إلى الجهاز الآخر ويبقى ثابتًا)
                    var saved = SaveAs(bind: false);
                    if (saved == null) { RefreshAll(); return; }
                    id = saved.Id;
                }
                c.AudioPreset = id;
            }
            else c.AudioPreset = null;
            _host.AudioFxChanged(courseChanged: true);
            RefreshAll();
        }

        private FxPreset? SaveAs(bool bind = true)
        {
            string? name = Dialogs.Input(this, "حفظ المؤثر", "اسم المؤثر:", "مؤثري " + (_host.Afx.UserPresets.Count + 1));
            if (string.IsNullOrWhiteSpace(name)) return null;
            var p = new FxPreset { Id = "user:" + Guid.NewGuid().ToString("N")[..12], Name = name.Trim(), Hint = "من «مؤثراتي»", Params = ReadParams() };
            _host.Afx.UserPresets.Add(p);
            if (bind)
            {
                var c = _host.AudioFxCourse;
                if (_forCourse.Checked && c != null) c.AudioPreset = p.Id;
                else _host.Afx.PresetId = p.Id;
                _host.Afx.Custom = null;
                _host.Afx.LastEffectId = p.Id;
                _host.AudioFxChanged(courseChanged: _forCourse.Checked && c != null);
                RefreshAll();
            }
            return p;
        }

        private void DeletePreset()
        {
            if (_preset.SelectedItem is not FxPreset p || p.BuiltIn || p.Id == FxPresets.CustomId) return;
            if (!Dialogs.Confirm(this, $"حذف المؤثر «{p.Name}»؟\nالدورات المرتبطة به تعود إلى المؤثر العام.", "حذف مؤثر")) return;
            var a = _host.Afx;
            a.UserPresets.RemoveAll(x => x.Id == p.Id);
            if (a.PresetId == p.Id) a.PresetId = FxPresets.OriginalId;
            if (a.LastEffectId == p.Id) a.LastEffectId = "speech";
            bool courseChanged = false;
            if (_host.AudioFxCourse is { } c && c.AudioPreset == p.Id) { c.AudioPreset = null; courseChanged = true; }
            _host.AudioFxChanged(courseChanged);
            RefreshAll();
        }

        private void ExportPreset()
        {
            if (_preset.SelectedItem is not FxPreset p) return;
            using var dlg = new SaveFileDialog { Filter = "مؤثر مسار (*.masarfx)|*.masarfx", FileName = MakeSafe(p.Name) + ".masarfx" };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                var copy = new FxPreset { Id = p.Id, Name = p.Name, Hint = p.Hint, Params = p.Id == FxPresets.CustomId ? ReadParams() : p.Params };
                File.WriteAllText(dlg.FileName, JsonSerializer.Serialize(copy, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
                _host.ShowStatus("حُفظ المؤثر في " + Path.GetFileName(dlg.FileName), 3);
            }
            catch (Exception ex) { Dialogs.Error(this, "تعذّر حفظ الملف: " + ex.Message); }
        }

        private static string MakeSafe(string name)
        {
            foreach (char ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
            return name.Length == 0 ? "مؤثر" : name;
        }

        private void ImportPreset()
        {
            using var dlg = new OpenFileDialog { Filter = "مؤثر مسار (*.masarfx)|*.masarfx|كل الملفات|*.*" };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            var p = ImportFile(_host.Afx, dlg.FileName, out string? error);
            if (p == null) { Dialogs.Error(this, error ?? "الملف ليس مؤثرًا من «مسار»"); return; }
            _host.Afx.PresetId = p.Id;
            _host.Afx.LastEffectId = p.Id;
            _host.AudioFxChanged();
            RefreshAll();
        }

        /// <summary>يقرأ ملف مؤثر (أي محتوى غير صالح يُرفض أو تُصلح قيمه) ويضيفه إلى «مؤثراتي».</summary>
        internal static FxPreset? ImportFile(AudioFxSettings a, string file, out string? error)
        {
            error = null;
            try
            {
                var info = new FileInfo(file);
                if (!info.Exists || info.Length > 64 * 1024) { error = "الملف غير موجود أو كبير على أن يكون مؤثرًا"; return null; }
                var p = JsonSerializer.Deserialize<FxPreset>(File.ReadAllText(file));
                if (p?.Params == null || string.IsNullOrWhiteSpace(p.Name)) { error = "الملف ليس مؤثرًا من «مسار»"; return null; }
                var clean = new FxPreset
                {
                    Id = "user:" + Guid.NewGuid().ToString("N")[..12],
                    Name = p.Name.Trim().Length > 60 ? p.Name.Trim()[..60] : p.Name.Trim(),
                    Hint = "مستورد",
                    Params = p.Params.Sanitized()
                };
                a.UserPresets.Add(clean);
                return clean;
            }
            catch (Exception ex) { error = "تعذّرت قراءة الملف: " + ex.Message; return null; }
        }

        private void MixerChanged(Strip s, bool save)
        {
            if (_loading) return;
            var a = _host.Afx;
            int v = (int)Math.Round(s.Fader.Value);
            bool m = s.Mute.Checked;
            switch (s.Key)
            {
                case "master":
                    if (v != _host.MasterVolume) _host.SetMasterVolume(v);
                    if (m != _host._muted) _host.ToggleMute();
                    return;
                case "lecture": a.LectureLevel = v; a.LectureMuted = m; break;
                case "web": a.WebLevel = v; a.WebMuted = m; break;
                case "ibada": a.IbadaLevel = v; a.IbadaMuted = m; break;
                case "mic": a.MicLevel = v; a.MicMuted = m; break;
                default: a.SystemLevel = v; a.SystemMuted = m; break;
            }
            if (save) _host.AudioFxChanged(); else _host.AudioFxPreview();
        }

        private int _tick;

        private void Tick()
        {
            var (_, outPk, _) = _host.FxMeters();
            var (mic, sys) = _host.RecordingLevels();
            foreach (var s in _strips)
            {
                if (s.Meter == null) continue;
                s.Meter.Push(s.Key switch { "mic" => mic, "system" => sys, _ => outPk });
            }
            // الصوت العام قد يتغير من شريط الصوت أو الأسهم
            var master = _strips.FirstOrDefault(x => x.Key == "master");
            if (master != null && !master.Fader.Focused && Math.Abs(master.Fader.Value - _host.MasterVolume) > 0.5f)
            {
                _loading = true;
                try { master.Fader.Value = _host.MasterVolume; master.Mute.Checked = _host._muted; } finally { _loading = false; }
            }
            if (++_tick % 20 == 0) RefreshState();
        }
    }

    /// <summary>تغيير حي من اللوحة (أثناء السحب): يُسمع فورًا بلا حفظ.</summary>
    internal void AudioFxPreview()
    {
        _fx.SyncMs = Math.Clamp(Afx.SyncMs, 0, 500);
        ApplyFx(restart: true);
        ApplyIbadaVolume();
        if (_udemyPane != null && _udemyPane.Visible) _udemyPane.SetVolume(_settings.Volume);
    }
}
