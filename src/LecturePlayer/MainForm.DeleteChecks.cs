using LecturePlayer.Data;

namespace LecturePlayer;

internal sealed partial class MainForm
{
    /// <summary>حذف الموضوع أو المصدر: «وحده» يبقي الدورات، و«بكل ما فيه» يحذف المصادر الفرعية والدورات ويوقف المجلدات، والتراجع يعيدها.</summary>
    internal void RunDeleteChecks()
    {
        static void Check(bool ok, string what) { if (!ok) Console.WriteLine("SOFTFAIL " + "delete: " + what); }
        Topic? T() => _library.Topics.FirstOrDefault(x => x.Name == "موضوع الحذف");
        Place? P(string n) => _library.Places.FirstOrDefault(x => x.Name == n);
        Course? C(string n) => _library.Courses.FirstOrDefault(x => x.Name == n);
        void Build()
        {
            var t = new Topic { Name = "موضوع الحذف" };
            _library.Topics.Add(t);
            var p = new Place { Name = "مصدر الحذف", TopicId = t.Id };
            var p2 = new Place { Name = "مصدر فرعي للحذف", TopicId = t.Id, ParentId = p.Id };
            _library.Places.Add(p); _library.Places.Add(p2);
            Course Make(string name, Place? at)
            {
                var c = new Course { Name = name, TopicId = t.Id, PlaceId = at?.Id };
                var g = new LectureGroup { Name = "م1" };
                g.Videos.Add(new VideoItem { Path = Path.Combine(Path.GetTempPath(), name + ".mp4"), Title = "v" });
                g.Videos.Add(new VideoItem { Path = Path.Combine(Path.GetTempPath(), name + "-2.mp4"), Title = "v2" });
                c.Groups.Add(g);
                _library.Courses.Add(c);
                return c;
            }
            Make("دورة حذف 1", p); Make("دورة حذف 2", p2); Make("دورة حذف 3", null);
            _library.Links.Add(new LinkedFolder { Path = Path.Combine(Path.GetTempPath(), "followed-delete"), TopicId = t.Id, PlaceId = p.Id });
            RebuildTree();
        }
        int links0 = _library.Links.Count;
        Build();
        try
        {
            var sc = ScopeOf(T()!);
            Check(sc.Places.Count == 2 && sc.Courses.Count == 3 && sc.Videos == 6 && sc.Lectures == 3 && sc.Links.Count == 1, $"topic scope: {sc.Places.Count} {sc.Courses.Count} {sc.Videos} {sc.Links.Count}");
            var ps = ScopeOf(P("مصدر الحذف")!);
            Check(ps.Places.Count == 1 && ps.Courses.Count == 2 && ps.Links.Count == 1, "place scope");
            Check(ContentsParts(sc).Count == 3 && ContentsParts(sc)[1].Contains("3 دورة") && ContentsParts(sc)[1].Contains("6 فيديو"), "contents text: " + ContentsText(sc, " | "));

            // شباك الاختيار (صورة للمراجعة) — من غير حذف
            SmokeDialogShots = true;
            try { DeleteTopic(T()!); DeletePlace(P("مصدر الحذف")!); } finally { SmokeDialogShots = false; }
            Check(T() != null && C("دورة حذف 1") != null && P("مصدر الحذف") != null, "the dialog alone deletes nothing");

            // «وحده»: الدورات والمصادر تبقى خارج الموضوع
            SmokeDeleteAll = false;
            DeleteTopic(T()!);
            Check(T() == null && C("دورة حذف 1") is { TopicId: null } && P("مصدر الحذف") is { TopicId: null } && _library.Links.Count == links0 + 1, "topic only keeps its contents");
            UndoLast();
            Check(T() != null && C("دورة حذف 1")!.TopicId == T()!.Id, "undo topic only");

            // «بكل ما فيه»: كله يُحذف، والمجلد المتابَع يتوقف، والتراجع يعيده كله
            SmokeDeleteAll = true;
            DeleteTopic(T()!);
            Check(T() == null && C("دورة حذف 1") == null && C("دورة حذف 3") == null && P("مصدر الحذف") == null && P("مصدر فرعي للحذف") == null
                  && _library.Links.Count == links0, "topic with contents removes all");
            UndoLast();
            Check(T() != null && C("دورة حذف 2") != null && P("مصدر فرعي للحذف") != null && _library.Links.Count == links0 + 1, "undo topic with contents");

            // مصدر بكل ما فيه: مصدره الفرعي ودوراتهما — والدورة التي تحت الموضوع مباشرة تبقى
            DeletePlace(P("مصدر الحذف")!);
            Check(P("مصدر الحذف") == null && P("مصدر فرعي للحذف") == null && C("دورة حذف 1") == null && C("دورة حذف 2") == null
                  && C("دورة حذف 3") != null && T() != null && _library.Links.Count == links0, "place with contents");
            UndoLast();
            // مصدر وحده: مصدره الفرعي يصير أساسيًا، ودوراته تبقى في الموضوع
            SmokeDeleteAll = false;
            DeletePlace(P("مصدر الحذف")!);
            Check(P("مصدر الحذف") == null && P("مصدر فرعي للحذف") is { ParentId: null } && C("دورة حذف 1") is { PlaceId: null } && C("دورة حذف 1")!.TopicId == T()!.Id, "place only");
            Console.WriteLine("SMOKE delete with contents: ok");
        }
        finally
        {
            SmokeDeleteAll = null;
            foreach (var n in new[] { "دورة حذف 1", "دورة حذف 2", "دورة حذف 3" }) if (C(n) is { } c) _library.Courses.Remove(c);
            foreach (var n in new[] { "مصدر الحذف", "مصدر فرعي للحذف" }) if (P(n) is { } p) _library.Places.Remove(p);
            if (T() is { } t) _library.Topics.Remove(t);
            _library.Links.RemoveAll(l => l.Path.EndsWith("followed-delete"));
            RebuildTree();
        }
    }
}
