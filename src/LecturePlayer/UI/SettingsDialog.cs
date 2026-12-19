using LecturePlayer.Data;

namespace LecturePlayer.UI;

/// <summary>الإعدادات: المذاكرة (الهدف، التذكير، بومودورو) والذكاء الاصطناعي.</summary>
internal static class SettingsDialog
{
    /// <summary>للفحص: بطاقات الثيم في الإعدادات المفتوحة.</summary>
    internal static ThemePicker? ThemePickerForTest;
    /// <summary>للفحص: بيعرض الشباك ويتحكم فيه بدل ما يستنى المستخدم.</summary>
    internal static Func<FormKit, DialogResult>? SmokeShow;
    /// <summary>للفحص: زر «اضبط الإذن وإعدادات المتصفح…».</summary>
    internal static Control? GuardButtonForTest;

    /// <summary>نص إذن الـVPN الحالي (للإعدادات).</summary>
    internal static string GuardText(BrowserGuard g) => g.Vpn switch
    {
        "pin" => "🔒 بإذن ولي الأمر: رمز سري أو موافقة من الجوال",
        "off" => "⛔ ممنوع: زر VPN مخفي في المتصفح",
        _ => "مسموح لكل من يستخدم الجهاز",
    };

    public static bool Show(IWin32Window owner, AppSettings s, Action<Form>? openBrowser = null)
    {
        using var kit = new FormKit("الإعدادات", 600);
        bool adv = s.AdvancedMode == true;

        kit.Header("المظهر");
        string themeBefore = s.Theme ?? ThemeManager.Choice;
        kit.Note("ثيم البرنامج", 22, Theme.Strong).Font = new Font("Segoe UI", 10.5f, FontStyle.Bold);
        // الضغط على بطاقة يطبّق الثيم فورًا (والإعدادات مفتوحة)؛ «إلغاء» يرجّع اللي كان
        var themes = kit.Full(new ThemePicker(themeBefore), 104);
        themes.ValueChanged += key => ThemeManager.Apply(key);
        kit.Note("«تلقائي» يتبع إعداد ويندوز (فاتح أو غامق) ويتغيّر معه أثناء العمل.");
        ThemePickerForTest = themes;
        var advanced = kit.Row("الوضع المتقدم", new ToggleSwitch { Text = "اعرض شريط الحالة", Checked = adv });
        kit.Note("شريط الحالة في الأسفل: رسائل البرنامج، واسم ملف المكتبة، ومذاكرة اليوم والسلسلة. والأوامر كلها موجودة في القوائم في الحالتين.", 40);

        kit.Header("المكتبة");
        var openLast = kit.Row("عند فتح البرنامج", new ToggleSwitch { Text = "افتح آخر مكتبة مباشرة", Checked = s.OpenLastLibraryOnStart });
        kit.Note("إن كانت معطّلة: يُفتح البرنامج فارغًا، وتختار المكتبة التي ستعمل عليها من «مكتباتك» أو «ملف ← فتح مكتبة».", 24);
        var openSigned = kit.Row("مع حساب Google", new ToggleSwitch { Text = "افتح آخر مكتبة وتبويباتها (على جهازي الشخصي)", Checked = s.OpenLastWhenSignedIn });
        var toTray = kit.Row("عند الإغلاق", new ToggleSwitch { Text = "أبقِ «مسار» يعمل بجوار الساعة (للأذان والتذكير)", Checked = s.CloseToTray });
        kit.Note("زر × يخفي النافذة، ويبقى الأذان ونافذته والتذكير يعملون. للخروج تمامًا: اضغط أيقونة «مسار» بجوار الساعة بالزر الأيمن ← «خروج».", 40);

        kit.Header("المذاكرة");
        var goal = kit.Row("الهدف اليومي (دقيقة)", new NumberBox { Minimum = 5, Maximum = 720, Increment = 5, Value = Math.Clamp(s.DailyGoalMinutes, 5, 720) });
        var remind = kit.Row("تذكير يومي", new ToggleSwitch { Text = "ذكّرني إن لم أُكمل الهدف", Checked = s.RemindersEnabled });
        var time = kit.Row("الساعة", new TimeBox { Value = TimeOnly.TryParse(s.ReminderTime, out var t) ? t : new TimeOnly(21, 0) });
        remind.CheckedChanged += (_, _) => time.Enabled = remind.Checked;
        time.Enabled = remind.Checked;
        var readSeconds = kit.Row("تُعدّ الصفحة «مقروءة» بعد (ثانية)", new NumberBox { Minimum = 2, Maximum = 120, Value = Math.Clamp(s.ReadSeconds, 2, 120) });
        var pagesGoal = kit.Row("هدف القراءة اليومي (صفحة، 0 = بدون)", new NumberBox { Minimum = 0, Maximum = 500, Increment = 5, Value = Math.Clamp(s.DailyPagesGoal, 0, 500) });

        NumberBox? work = null, rest = null, recap = null;
        ToggleSwitch? pause = null, silence = null;
        if (adv)
        {
            kit.Header("بومودورو");
            work = kit.Row("تركيز (دقيقة)", new NumberBox { Minimum = 5, Maximum = 120, Value = Math.Clamp(s.PomodoroWorkMinutes, 5, 120) });
            rest = kit.Row("الاستراحة (دقيقة)", new NumberBox { Minimum = 1, Maximum = 60, Value = Math.Clamp(s.PomodoroBreakMinutes, 1, 60) });
            pause = kit.Row("وقت الاستراحة", new ToggleSwitch { Text = "أوقف الفيديو تلقائيًا", Checked = s.PomodoroPausesVideo });

            kit.Header("التشغيل الذكي");
            silence = kit.Row("الصمت", new ToggleSwitch { Text = "تخطَّ فترات الصمت تلقائيًا (Shift+S)", Checked = s.SkipSilence });
            recap = kit.Row("«ما فاتك» بعد", new NumberBox { Minimum = 0, Maximum = 60, Value = Math.Clamp(s.RecapAfterDays, 0, 60) });
            kit.Note("عدد أيام الغياب عن الدورة قبل أن يذكّرك أين توقفت (0 = لا تذكير).");
        }

        kit.Header("يوتيوب والإنترنت");
        var autoSync = kit.Row("تحديث تلقائي", new ToggleSwitch { Text = "اجلب الفيديوهات الجديدة في قوائم التشغيل تلقائيًا", Checked = s.AutoSyncPlaylists });
        var syncHours = kit.Row("كل (ساعة)", new NumberBox { Minimum = 1, Maximum = 168, Value = Math.Clamp(s.PlaylistSyncHours, 1, 168) });
        kit.Note("التحديث اليدوي: Ctrl+R، أو انقر بالزر الأيمن على المحاضرة ← تحديث من يوتيوب.");
        var browsers = new[] { ("", "بدون"), ("firefox", "Firefox"), ("chrome", "Chrome"), ("edge", "Edge"), ("brave", "Brave"), ("opera", "Opera") };
        var cookies = kit.Row("تسجيل الدخول من المتصفح", new SelectBox { RightToLeft = RightToLeft.No });
        foreach (var (_, label) in browsers) cookies.Items.Add(label);
        cookies.SelectedIndex = Math.Max(0, Array.FindIndex(browsers, b => string.Equals(b.Item1, s.OnlineCookiesBrowser, StringComparison.OrdinalIgnoreCase)));
        kit.Note("إن قال يوتيوب «Sign in to confirm you're not a bot» أو احتاج الفيديو تسجيل دخول: اختر المتصفح الذي سجّلت فيه الدخول إلى يوتيوب، " +
                 "وسيستخدم البرنامج تسجيل دخولك. Firefox الأضمن؛ Chrome وEdge يمنعان ذلك أحيانًا، فإن لم ينجح أغلق المتصفح وحاول مرة أخرى.", 54);

        if (openBrowser != null)
        {
            kit.Header("المتصفح والـVPN");
            var guardNote = kit.Note("الـVPN في متصفح «مواقعي»: " + GuardText(s.Guard ?? new()), 22, Theme.Strong);
            var gb = kit.Row("من يستطيع تشغيل الـVPN", new PillButton("اضبط الإذن وإعدادات المتصفح…", PillStyle.Subtle) { Height = 32 });
            gb.Click += (_, _) => { openBrowser(kit.Form); guardNote.Text = "الـVPN في متصفح «مواقعي»: " + GuardText(s.Guard ?? new()); };
            GuardButtonForTest = gb;
            kit.Note("اختر «بإذن ولي الأمر» أو «ممنوع» لتجنّب الاستخدام السيئ للـVPN ووصول الأطفال إلى المواقع المحظورة.", 40);
        }

        kit.Header("دروس المنصات (يوديمي، كلاسيرا…)");
        var quality = kit.Row("الجودة", new SelectBox());
        foreach (var (_, label) in WebQuality.Caps) quality.Items.Add(label);
        quality.SelectedIndex = WebQuality.CapIndex(s.WebQualityCap);
        kit.Note("يختار «مسار» الجودة من قائمة ⚙ في مشغّل الموقع نفسه بعد أن يعمل الدرس بضع ثوانٍ — مرة لكل درس، وإن غيّرتها يدويًا فلن يعيدها. " +
                 "لا يمكنه تجاوز أعلى جودة رُفعت بها الدورة. الشارة بجانب السرعة تُظهر الدقة الحقيقية للفيديو.", 54);

        kit.Header("التحديثات");
        var updates = kit.Row("تحديث تلقائي", new ToggleSwitch { Text = "اعرض عليّ الإصدارات الجديدة فور صدورها", Checked = s.CheckUpdates });
        kit.Note($"الإصدار الحالي: {UpdateChecker.CurrentVersion.ToString(3)}.  يمكنك التحقق بنفسك من: مساعدة ← التحقق من التحديثات.");

        TextBox? key = null, baseUrl = null;
        SelectBox? model = null, whisper = null, lang = null, provider = null;
        NumberBox? cap = null;
        var langs = new[] { ("auto", "تلقائي"), ("ar", "عربي"), ("en", "الإنجليزية") };
        // نسخة من إعدادات كل مزوّد: التنقّل بين المزوّدين في النافذة لا يضيّع ما كُتب، ولا شيء يُحفظ إلا بـ «حفظ»
        var keys = AiProviders.All.ToDictionary(p => p.Id, p => s.GetAiKey(p.Id));
        var models = AiProviders.All.ToDictionary(p => p.Id, p => s.GetAiModel(p.Id));
        var urls = AiProviders.All.ToDictionary(p => p.Id, p => s.GetAiBaseUrl(p.Id));
        string current = AiProviders.Find(s.AiProvider).Id;
        if (adv)
        {
            kit.Header("الذكاء الاصطناعي");
            provider = kit.Row("المزوّد", new SelectBox { RightToLeft = RightToLeft.No });
            foreach (var p in AiProviders.All) provider.Items.Add(p.Name);
            var info = kit.Note("", 40);
            key = kit.Row("المفتاح", new TextBox { UseSystemPasswordChar = true, RightToLeft = RightToLeft.No });
            baseUrl = kit.Row("عنوان الخادم", new TextBox { RightToLeft = RightToLeft.No });
            model = kit.Row("النموذج", new SelectBox { Editable = true, RightToLeft = RightToLeft.No });

            var tools = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, WrapContents = false, BackColor = Color.Transparent, Padding = Padding.Empty };
            var refresh = new PillButton("تحديث قائمة النماذج", PillStyle.Subtle) { Height = 30 };
            var test = new PillButton("اختبار الاتصال", PillStyle.Subtle) { Height = 30 };
            tools.Controls.Add(refresh);
            tools.Controls.Add(test);
            kit.Row("", tools, 34);
            var result = kit.Note("", 22);

            void Store()
            {
                keys[current] = key.Text;
                models[current] = model.Text;
                if (baseUrl.Enabled) urls[current] = baseUrl.Text;
            }
            void Load()
            {
                var p = AiProviders.Find(current);
                key.Text = keys[current];
                key.Enabled = p.Id != "ollama";
                baseUrl.Text = urls[current];
                baseUrl.Enabled = p.EditableUrl;
                model.Items.Clear();
                model.Items.AddRange(p.KnownModels);
                model.Text = models[current];
                string where = p.KeyUrl.Length > 0 && p.NeedsKey ? $"المفتاح من {p.KeyUrl}. " : "";
                info.Text = where + "يُحفظ مشفّرًا على هذا الجهاز فقط، ولا يُكتب في ملف المكتبة." + (p.Note.Length > 0 ? "\n" + p.Note : "");
                result.Text = "";
            }
            provider.SelectedIndex = Array.FindIndex(AiProviders.All, p => p.Id == current);
            Load();
            provider.SelectedIndexChanged += (_, _) =>
            {
                if (provider.SelectedIndex < 0) return;
                Store();
                current = AiProviders.All[provider.SelectedIndex].Id;
                Load();
            };

            IAiClient? Client()
            {
                Store();
                var p = AiProviders.Find(current);
                try { return AiProviders.Create(p, keys[current], urls[current]); }
                catch (AiException ex) { result.ForeColor = Theme.Danger; result.Text = ex.Message; return null; }
            }
            async Task Busy(PillButton b, Func<CancellationToken, Task> work)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                refresh.Enabled = test.Enabled = false;
                result.ForeColor = Theme.Muted;
                result.Text = "جارٍ الاتصال…";
                try { await work(cts.Token); }
                catch (AiException ex) { result.ForeColor = Theme.Danger; result.Text = ex.Message.Split('\n')[0]; }
                catch (OperationCanceledException) { result.ForeColor = Theme.Danger; result.Text = "انتهت المهلة دون رد."; }
                catch (Exception ex) { result.ForeColor = Theme.Danger; result.Text = ex.Message; }
                finally { refresh.Enabled = test.Enabled = true; }
            }
            refresh.Click += async (_, _) =>
            {
                var c = Client();
                if (c == null) return;
                await Busy(refresh, async ct =>
                {
                    var list = await c.ListModelsAsync(ct);
                    string keep = model.Text;
                    model.Items.Clear();
                    model.Items.AddRange(list);
                    model.Text = keep.Length > 0 ? keep : list.FirstOrDefault() ?? "";
                    result.ForeColor = Theme.Muted;
                    result.Text = list.Count > 0 ? $"وُجد {list.Count} نموذجًا. اختر من القائمة." : "لم يُرجع الخادم أي نموذج.";
                });
            };
            test.Click += async (_, _) =>
            {
                var c = Client();
                if (c == null) return;
                string m = string.IsNullOrWhiteSpace(model.Text) ? AiProviders.Find(current).DefaultModel : model.Text.Trim();
                await Busy(test, async ct =>
                {
                    await c.AskAsync(m, null, "Reply with the single word: OK", 20, ct);
                    result.ForeColor = Theme.Muted;
                    result.Text = $"✓ الاتصال يعمل ({m})";
                });
            };

            cap = kit.Row("حد الاستخدام في الشهر", new NumberBox { Minimum = 0, Maximum = 100_000_000, Increment = 100_000, ThousandsSeparator = true, Value = Math.Clamp(s.AiMonthlyTokenCap, 0, 100_000_000) });
            kit.Note($"لكل المزوّدين معًا، بوحدات الذكاء الاصطناعي (الكلمة نحو وحدة ونصف). 0 = بلا حد. Ollama على جهازك لا يُحسب.  استهلاك هذا الشهر: {AiBudget.UsedThisMonth(s, DateTime.UtcNow):N0}.");

            kit.Header("تحويل كلام الفيديو إلى نص");
            whisper = kit.Row("الدقة", new SelectBox());
            foreach (var (name, label) in Tools.WhisperModels) whisper.Items.Add(label);
            whisper.SelectedIndex = Math.Max(0, Array.FindIndex(Tools.WhisperModels, m => m.Name == s.WhisperModel));
            kit.Note("أدق = أبطأ وحجمه أكبر. يتم التحويل على جهازك ودون إنترنت.");
            lang = kit.Row("لغة الفيديوهات", new SelectBox());
            foreach (var (_, label) in langs) lang.Items.Add(label);
            lang.SelectedIndex = Math.Max(0, Array.FindIndex(langs, l => l.Item1 == s.TranscriptLanguage));
        }

        kit.Buttons();
        if ((SmokeShow != null ? SmokeShow(kit) : kit.Show(owner)) != DialogResult.OK)
        {
            if (ThemeManager.Choice != themeBefore) ThemeManager.Apply(themeBefore);
            ThemePickerForTest = null;
            return false;
        }
        ThemePickerForTest = null;
        s.Theme = themes.Value;

        s.AdvancedMode = advanced.Checked;
        s.DailyGoalMinutes = (int)goal.Value;
        s.ReadSeconds = (int)readSeconds.Value;
        s.DailyPagesGoal = (int)pagesGoal.Value;
        s.RemindersEnabled = remind.Checked;
        s.ReminderTime = time.Value.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        if (work != null) s.PomodoroWorkMinutes = (int)work.Value;
        if (rest != null) s.PomodoroBreakMinutes = (int)rest.Value;
        if (pause != null) s.PomodoroPausesVideo = pause.Checked;
        if (silence != null) s.SkipSilence = silence.Checked;
        if (recap != null) s.RecapAfterDays = (int)recap.Value;
        s.AutoSyncPlaylists = autoSync.Checked;
        s.PlaylistSyncHours = (int)syncHours.Value;
        s.CheckUpdates = updates.Checked;
        s.WebQualityCap = WebQuality.Caps[Math.Max(0, quality.SelectedIndex)].Cap;
        s.OpenLastLibraryOnStart = openLast.Checked;
        s.CloseToTray = toTray.Checked;
        s.OpenLastWhenSignedIn = openSigned.Checked;
        s.OnlineCookiesBrowser = browsers[Math.Max(0, cookies.SelectedIndex)].Item1;
        if (provider != null && key != null && model != null && baseUrl != null)
        {
            keys[current] = key.Text;
            models[current] = model.Text;
            if (baseUrl.Enabled) urls[current] = baseUrl.Text;
            foreach (var p in AiProviders.All)
            {
                s.SetAiKey(p.Id, keys[p.Id]);
                s.SetAiModel(p.Id, models[p.Id]);
                s.SetAiBaseUrl(p.Id, urls[p.Id]);
            }
            s.AiProvider = current;
        }
        if (cap != null) s.AiMonthlyTokenCap = (long)cap.Value;
        if (whisper != null) s.WhisperModel = Tools.WhisperModels[Math.Max(0, whisper.SelectedIndex)].Name;
        if (lang != null) s.TranscriptLanguage = langs[Math.Max(0, lang.SelectedIndex)].Item1;
        return true;
    }
}
