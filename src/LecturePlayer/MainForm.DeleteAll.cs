using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// حذف موضوع أو مصدر: «وحده» (دوراته ومصادره تبقى وتخرج خارجه — كما كان)، أو «بكل ما فيه» (المصادر الفرعية والدورات
/// بمحاضراتها وتقدّمها). ما بكل ما فيه يحتاج تأكيدًا ثانيًا بالأعداد. الملفات على الجهاز لا تُحذف، ولا صفحات نوشن،
/// والمجلدات المتابَعة التي تضع دوراتها هنا تتوقف متابعتها (حتى لا تعود الدورات وحدها)، والتراجع بـ Ctrl+Z.
/// </summary>
internal sealed partial class MainForm
{
    /// <summary>للفحص: true = «بكل ما فيه»، false = «وحده» — من غير شبابيك.</summary>
    internal bool? SmokeDeleteAll;

    /// <summary>ما يُحذف مع الموضوع أو المصدر: المصادر (الفرعية) والدورات والمجلدات المتابَعة التي تضع دوراتها فيه.</summary>
    private sealed record DeleteScope(string Name, string Kind, List<Place> Places, List<Course> Courses, List<LinkedFolder> Links)
    {
        public int Lectures => Courses.Sum(c => c.Groups.Count);
        public int Videos => Courses.Sum(c => c.VideoCount);
        public bool Empty => Places.Count == 0 && Courses.Count == 0 && Links.Count == 0;
    }

    private DeleteScope ScopeOf(object item)
    {
        switch (item)
        {
            case Topic t:
            {
                var places = _library.PlacesOf(t).ToList();
                var ids = places.Select(p => p.Id).ToHashSet();
                var links = _library.Links.Where(l => _library.TargetOf(l) is var x && (x.Topic == t || x.Place != null && ids.Contains(x.Place.Id))).ToList();
                return new DeleteScope(t.Name, "الموضوع", places, _library.CoursesOf(t).ToList(), links);
            }
            case Place p:
            {
                var children = _library.ChildrenOf(p).ToList();
                var ids = children.Select(x => x.Id).Append(p.Id).ToHashSet();
                var links = _library.Links.Where(l => _library.TargetOf(l).Place is { } x && ids.Contains(x.Id)).ToList();
                return new DeleteScope(p.Name, "المصدر", children, _library.AllCoursesUnder(p).ToList(), links);
            }
            default: throw new ArgumentException("item");
        }
    }

    /// <summary>«🗑 حذف» الموضوع أو المصدر: يسأل «وحده» أم «بكل ما فيه».</summary>
    private void DeleteWithContents(object item)
    {
        var sc = ScopeOf(item);
        bool all;
        if (SmokeDeleteAll is bool forced) all = forced;
        else if (sc.Empty)
        {
            if (!Dialogs.Confirm(this, $"هل تريد حذف {sc.Kind} «{sc.Name}»؟\n{sc.Kind} فارغ.")) return;
            all = false;
        }
        else
        {
            int? pick = DeleteChoiceDialog(item, sc);
            if (pick == null) return;
            all = pick == 1;
            if (all && !Dialogs.Confirm(this,
                    $"تأكيد الحذف من المكتبة:\n\n«{sc.Name}»" + ContentsText(sc, "\n• ") +
                    "\n\nتُحذف معها تقدّماتك وعلاماتك وملاحظاتك في هذه الدورات. الملفات على جهازك لا تُحذف.\nهل أنت متأكد؟", "حذف نهائي من المكتبة"))
                return;
        }
        if (!all)
        {
            if (item is Topic t) DeleteTopicOnly(t); else DeletePlaceOnly((Place)item);
            return;
        }
        DeleteAllIn(item, sc);
    }

    /// <summary>«3 مصدر» و«12 دورة (40 محاضرة · 240 فيديو)» و«متابعة مجلدين (تتوقف)».</summary>
    private static List<string> ContentsParts(DeleteScope sc)
    {
        var parts = new List<string>();
        if (sc.Places.Count > 0) parts.Add($"{sc.Places.Count} مصدر" + (sc.Kind == "المصدر" ? " فرعي" : ""));
        if (sc.Courses.Count > 0) parts.Add($"{sc.Courses.Count} دورة ({sc.Lectures} محاضرة · {sc.Videos} فيديو)");
        if (sc.Links.Count > 0) parts.Add($"متابعة {sc.Links.Count} مجلد (تتوقف)");
        return parts;
    }

    private static string ContentsText(DeleteScope sc, string sep) => string.Concat(ContentsParts(sc).Select(x => sep + x));

    /// <summary>0 = وحده، 1 = بكل ما فيه، null = إلغاء.</summary>
    private int? DeleteChoiceDialog(object item, DeleteScope sc)
    {
        using var kit = new FormKit($"حذف {sc.Kind} «{sc.Name}»", 600);
        kit.Header("ماذا تريد أن تحذف؟");
        var choice = kit.Full(FormKit.Style(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }), 32);
        string onlyText, keepText;
        if (item is Topic)
        {
            onlyText = "الموضوع وحده (تبقى مصادره ودوراته)";
            keepText = $"لن تُحذف المصادر ولا الدورات ({sc.Courses.Count} دورة): تبقى بتقدّمها وعلاماتها خارج أي موضوع.";
        }
        else
        {
            var p = (Place)item;
            var parent = _library.ParentOf(p);
            var topic = _library.TopicOf(p);
            string where = parent != null ? $"في «{parent.Name}»" : topic != null ? $"تحت «{topic.Name}» مباشرة" : "خارج أي مصدر";
            onlyText = "المصدر وحده (تبقى دوراته)";
            keepText = $"لن تُحذف الدورات ({sc.Courses.Count} دورة): تبقى {where} بتقدّمها وعلاماتها." +
                       (sc.Places.Count > 0 ? $" ومصادره الفرعية ({string.Join("، ", sc.Places.Select(x => x.Name))}) تصير مصادر أساسية." : "");
        }
        choice.Items.Add(onlyText);
        choice.Items.Add($"{sc.Kind} وكل ما فيه ({sc.Courses.Count} دورة · {sc.Videos} فيديو)");
        choice.SelectedIndex = 0;
        var note = kit.Note(keepText, 104, Theme.Text);
        string warn = "⚠ سيُحذف: " + string.Join("  ·  ", ContentsParts(sc)) + "\n" + "تُحذف من المكتبة " + (sc.Places.Count > 0 ? "المصادر و" : "") + "الدورات كلها بمحاضراتها وتقدّمك وعلاماتك وملاحظاتك فيها.\n" +
                      "الملفات على جهازك لا تُحذف، ولا صفحات نوشن." + (sc.Links.Count > 0 ? " وتتوقف متابعة المجلدات التي تضع دوراتها هنا." : "") +
                      "\nيمكنك التراجع بـ Ctrl+Z ما دامت المكتبة مفتوحة.";
        choice.SelectedIndexChanged += (_, _) =>
        {
            bool all = choice.SelectedIndex == 1;
            note.Text = all ? warn : keepText;
            note.ForeColor = all ? Theme.Danger : Theme.Text;
        };
        kit.Buttons("🗑  احذف");
        if (SmokeDialogShots)
        {
            choice.SelectedIndex = 1;
            SmokeShowDialog(kit, item is Topic ? "delete-topic-all" : "delete-place-all");
            return null;
        }
        if (kit.Show(this) != DialogResult.OK) return null;
        return choice.SelectedIndex;
    }

    /// <summary>يحذف الموضوع أو المصدر بمصادره الفرعية ودوراته، ويوقف متابعة مجلداته.</summary>
    private void DeleteAllIn(object item, DeleteScope sc)
    {
        Checkpoint($"حذف «{sc.Name}» بكل ما فيه");
        var paths = sc.Courses.SelectMany(c => c.AllVideos).Select(v => v.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // الفيديو الشغال وتبويبات الفيديوهات المحذوفة
        if (_currentGroup != null && sc.Courses.Any(c => c.Groups.Contains(_currentGroup))) StopPlaybackCore(clearCurrent: true);
        foreach (var tab in _tabs.Where(t => t.Kind == WorkTab.CourseKind && t.ItemPath != null && paths.Contains(t.ItemPath)).ToList()) CloseTab(tab);
        // المجلدات المتابَعة التي تضع دوراتها هنا: تتوقف (وإلا تعود الدورات وحدها)
        foreach (var l in sc.Links)
        {
            _deletedKeys.Add(LibrarySync.LinkKey(l));
            _library.Links.Remove(l);
        }
        foreach (var c in sc.Courses)
        {
            // دورة من مجلد متابَع في مكان آخر: لا يعيدها
            IgnoreInFollowed(c.SourceFolder);
            foreach (var v in c.AllVideos) IgnoreInFollowed(v.Path);
            _deletedKeys.Add(LibrarySync.CourseKey(c));
            _library.Courses.Remove(c);
        }
        foreach (var p in sc.Places)
        {
            _deletedKeys.Add(LibrarySync.PlaceKey(p));
            _library.Places.Remove(p);
        }
        Topic? topic = null;
        if (item is Topic t)
        {
            _deletedKeys.Add(LibrarySync.TopicKey(t));
            _library.Topics.Remove(t);
        }
        else if (item is Place p)
        {
            topic = _library.TopicOf(p);
            _deletedKeys.Add(LibrarySync.PlaceKey(p));
            _library.Places.Remove(p);
        }
        MarkDirty();
        RebuildTree();
        if (topic != null) SelectItem(topic);
        ShowStatus($"🗑 حُذف «{sc.Name}» بكل ما فيه ({sc.Courses.Count} دورة) — للتراجع Ctrl+Z", 8);
    }
}
