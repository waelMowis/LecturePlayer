using System.Globalization;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// «📅 خطتي»: الخطة الدراسية داخل البرنامج (بديل نوشن) — جدول المحاضرات، والتوزيع على الأيام.
/// تُعرض في مساحة العرض الرئيسية مثل «عبادتي»، وتختفي عند فتح أي محتوى.
/// </summary>
internal sealed partial class MainForm
{
    private PlanView? _planView;
    private GlyphButton? _activityPlan;
    internal PlanView? PlanViewForTest => _planView;
    internal bool PlanShown => _planView is { Visible: true };

    /// <summary>طريقة التوزيع.</summary>
    internal enum DistributeMethod { PerDay, Minutes, FinishBy }

    internal void ShowPlan(Course? course = null, LectureGroup? select = null)
    {
        HideIbadaView();
        var v = EnsurePlanView();
        if (!v.Visible)
        {
            if (_fullscreen) ToggleFullscreen();
            if (PlayingNow) PausePlayback();
            _planChromeWas = ControlChromeVisible;
            ControlChromeVisible = false;
            v.Visible = true;
            v.BringToFront();
        }
        if (course != null) v.ShowCourse(course, select);
        else v.Reload();
        UpdatePlanIndicator();
    }

    private bool _planChromeWas;

    internal void HidePlanView()
    {
        if (_planView is not { Visible: true } v) return;
        v.Visible = false;
        ControlChromeVisible = _planChromeWas;
        UpdatePlanIndicator();
    }

    private void UpdatePlanIndicator()
    {
        if (_activityPlan != null) _activityPlan.Active = PlanShown;
    }

    /// <summary>الجدول مفتوح: يُعاد بناؤه بعد تغيّر التقدّم أو الخطة من مكان آخر.</summary>
    private void RefreshPlanView()
    {
        if (PlanShown) _planView!.Reload();
    }

    private PlanView EnsurePlanView()
    {
        if (_planView is { IsDisposed: false } existing) return existing;
        var v = new PlanView(() => _library, () => JournalEntries, () => TodayLocal);
        v.PlanChanged += g => AfterPlanChanged(new[] { g });
        v.PlayRequested += (c, g) => { HidePlanView(); PlayGroup(g); };
        v.RevealRequested += g => { HidePlanView(); GoHome(); SelectItem(g); };
        v.DistributeRequested += (list, scope) => DistributeDialog(list, scope);
        v.ExportRequested += ExportPlan;
        _videoArea.Controls.Add(v);
        _planView = v;
        return v;
    }

    /// <summary>خطة محاضرات تغيّرت: تُحفظ المكتبة، وتتحدّث الشجرة والرئيسية (ونوشن ما دام مربوطًا).</summary>
    private void AfterPlanChanged(IReadOnlyCollection<LectureGroup> changed)
    {
        if (changed.Count == 0) return;
        foreach (var g in changed)
        {
            NotionStateLoaded.PendingPlan.Add(g.Id);
            if (_groupNodes.TryGetValue(g, out var node)) UpdateGroupNode(node, g);
        }
        MarkDirty();
        RefreshHomePlan();
    }

    // =====================================================================
    //  التوزيع على الأيام
    // =====================================================================

    /// <summary>
    /// يطبّق التوزيع ويرجع (عدد ما تغيّر موعده، آخر يوم). null = لا شيء يُوزَّع (أو لا أيام).
    /// المكتملة لا تُلمس، والتي لها موعد تُترك إن طُلب.
    /// </summary>
    internal (int Changed, DateTime? Last) ApplyDistribution(IReadOnlyList<LectureGroup> lectures, DistributeMethod method, DateTime start, int amount,
        DateTime finishBy, ICollection<DayOfWeek> days, ICollection<DateOnly> skip, bool onlyEmpty, bool preview = false)
    {
        var target = preview ? lectures.Select(g => new LectureGroup { Id = g.Id, Videos = g.Videos, Plan = g.Plan?.Clone() }).ToList() : lectures.ToList();
        var before = target.Select(g => g.Plan?.Date).ToList();
        DateTime? last = method switch
        {
            DistributeMethod.Minutes => StudyPlanTable.ByMinutes(target, start, days, amount, onlyEmpty, skip),
            DistributeMethod.FinishBy => StudyPlanTable.PerDayToFinishBy(StudyPlanTable.Pending(target, onlyEmpty).Count, start, finishBy, days, skip) is > 0 and var per
                ? StudyPlanTable.ByCount(target, start, days, per, onlyEmpty, skip) : null,
            _ => StudyPlanTable.ByCount(target, start, days, amount, onlyEmpty, skip)
        };
        var changed = target.Where((g, i) => g.Plan?.Date != before[i]).ToList();
        if (!preview && changed.Count > 0)
        {
            AfterPlanChanged(changed);
            var withRows = changed.Where(g => g.NotionPageId != null).ToList();
            if (withRows.Count > 0 && NotionReady)
                _ = RunNotionAsync("المواعيد", async (s, ct) => { foreach (var g in withRows) await s.PushPlanAsync(g, ct); }, quiet: true);
        }
        return (changed.Count, last);
    }

    /// <summary>نافذة «وزّع على الأيام»: بعدد المحاضرات في اليوم (الافتراضي)، أو بالدقائق، أو «أخلص قبل يوم».</summary>
    internal void DistributeDialog(List<LectureGroup> lectures, string scope)
    {
        if (lectures.Count == 0) { ShowStatus("لا محاضرات هنا", 3); return; }
        var ar = CultureInfo.GetCultureInfo("ar-EG");
        using var kit = new FormKit("وزّع على الأيام — " + scope, 640);
        var method = kit.Row("الطريقة", FormKit.Style(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }));
        method.Items.AddRange(new object[] { "عدد محاضرات في اليوم", "دقائق في اليوم", "أخلص قبل يوم…" });
        method.SelectedIndex = Math.Clamp(_settings.PlanMethod, 0, 2);
        var start = kit.Row("من يوم", new DateBox { Value = DateTime.Today });
        var amount = kit.Row("في اليوم", new NumberBox { Minimum = 1, Maximum = 20, Increment = 1, Value = Math.Clamp(_settings.PlanPerDay, 1, 20) });
        var finish = kit.Row("آخر يوم", new DateBox { Value = DateTime.Today.AddDays(30) });
        var days = kit.Row("أيام المذاكرة", new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, WrapContents = true, BackColor = Theme.Panel }, 72);
        var course = _library.FindCourseOf(lectures[0]);
        var remembered = _settings.PlanDays is { Count: > 0 } pd ? pd.ToHashSet() : null;
        var boxes = new List<(DayOfWeek Day, ChipToggle Box)>();
        foreach (var d in new[] { DayOfWeek.Saturday, DayOfWeek.Sunday, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday })
        {
            bool on = course is { StudyDays.Count: > 0 } ? course.IsStudyDay(d) : remembered?.Contains(d) ?? d != DayOfWeek.Friday;
            var cb = new ChipToggle(ar.DateTimeFormat.GetDayName(d), on) { Margin = new Padding(0, 0, 6, 6) };
            days.Controls.Add(cb);
            boxes.Add((d, cb));
        }
        var skipText = kit.Row("أيام بلا مذاكرة", FormKit.Style(new TextBox { PlaceholderText = "مثل: 2026/12/25، 2027/01/01" }));
        var onlyEmpty = kit.Row("التي لها موعد", new ToggleSwitch { Text = "اتركها كما هي (وزّع على التي بلا موعد فقط)", Checked = lectures.Any(g => g.Plan?.Date != null) });
        var preview = kit.Note("", 44, Theme.Text);

        int lastMethod = -1;
        void SyncMethod()
        {
            int m = method.SelectedIndex;
            if (m == lastMethod) return;
            lastMethod = m;
            if (m == 1) { amount.Maximum = 600; amount.Minimum = 10; amount.Increment = 10; amount.Value = Math.Clamp(_settings.DailyGoalMinutes, 10, 600); }
            else { amount.Minimum = 1; amount.Maximum = 20; amount.Increment = 1; amount.Value = Math.Clamp(_settings.PlanPerDay, 1, 20); }
            amount.Enabled = m != 2;
            finish.Enabled = m == 2;
        }
        HashSet<DayOfWeek> Chosen() => boxes.Where(x => x.Box.Checked).Select(x => x.Day).ToHashSet();
        void Preview()
        {
            SyncMethod();
            var sel = Chosen();
            if (sel.Count == 0) { preview.Text = "اختر يومًا واحدًا على الأقل"; return; }
            var skip = StudyPlanTable.ParseSkipDays(skipText.Text);
            int pending = StudyPlanTable.Pending(lectures, onlyEmpty.Checked).Count;
            if (pending == 0) { preview.Text = "لا محاضرات لم تكتمل" + (onlyEmpty.Checked ? " بلا موعد" : ""); return; }
            var m = (DistributeMethod)method.SelectedIndex;
            string per = "";
            if (m == DistributeMethod.FinishBy)
            {
                int k = StudyPlanTable.PerDayToFinishBy(pending, start.Value, finish.Value, sel, skip);
                if (k == 0) { preview.Text = "لا يوم مذاكرة بين اليومين"; return; }
                per = $" — {k} في اليوم";
            }
            var (n, end) = ApplyDistribution(lectures, m, start.Value, (int)amount.Value, finish.Value, sel, skip, onlyEmpty.Checked, preview: true);
            preview.Text = end is { } e
                ? $"{pending} محاضرة لم تكتمل، {n} منها سيتغيّر موعدها{per}\nآخرها {ar.DateTimeFormat.GetDayName(e.DayOfWeek)} {e.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture)}"
                : "لا شيء يُوزَّع";
        }
        method.SelectedIndexChanged += (_, _) => Preview();
        start.ValueChanged += (_, _) => Preview();
        amount.ValueChanged += (_, _) => Preview();
        finish.ValueChanged += (_, _) => Preview();
        onlyEmpty.CheckedChanged += (_, _) => Preview();
        skipText.TextChanged += (_, _) => Preview();
        foreach (var (_, b) in boxes) b.CheckedChanged += (_, _) => Preview();
        Preview();
        kit.Buttons("وزّع");
        if (SmokeShowDialog(kit, "plan-distribute")) return;
        if (kit.Show(this) != DialogResult.OK) return;
        var chosen = Chosen();
        if (chosen.Count == 0) return;
        var mm = (DistributeMethod)method.SelectedIndex;
        _settings.PlanMethod = (int)mm;
        if (mm == DistributeMethod.PerDay) _settings.PlanPerDay = (int)amount.Value;
        _settings.PlanDays = chosen.OrderBy(d => ((int)d + 1) % 7).ToList();
        SaveSettings();
        Checkpoint("توزيع المواعيد");
        var (changed, last) = ApplyDistribution(lectures, mm, start.Value, (int)amount.Value, finish.Value, chosen, StudyPlanTable.ParseSkipDays(skipText.Text), onlyEmpty.Checked);
        RefreshPlanView();
        ShowStatus(changed == 0 ? "لم يتغيّر موعد أي محاضرة" : $"📅 {changed} محاضرة أخذت موعدًا" + (last is { } l ? $" — آخرها {l.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture)}" : ""), 5);
    }

    // =====================================================================
    //  التصدير
    // =====================================================================

    /// <summary>للفحص: يصدّر هنا بلا نافذة حفظ.</summary>
    internal static string? SmokePlanExportPath;

    private void ExportPlan(IReadOnlyList<PlanRow> rows)
    {
        string? path = SmokePlanExportPath;
        if (path == null)
        {
            using var dlg = new SaveFileDialog
            {
                Title = "تصدير الخطة الدراسية", Filter = "Excel (*.xlsx)|*.xlsx", DefaultExt = "xlsx",
                FileName = $"الخطة الدراسية {DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.xlsx"
            };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            path = dlg.FileName;
        }
        try
        {
            StudyPlanTable.ExportXlsx(path, rows);
            ShowStatus($"⬇ صُدّرت {rows.Count} محاضرة", 4);
            if (SmokePlanExportPath == null) OpenFolder(Path.GetDirectoryName(path)!);
        }
        catch (Exception ex) { Log.Error("plan export", ex); Dialogs.Error(this, "تعذّر التصدير: " + ex.Message); }
    }
}
