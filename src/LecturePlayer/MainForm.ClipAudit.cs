using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// للفحص التلقائي: كل شباك يتصوّر في الفحص يُفحص نصه — اختيار في قائمة أعرض من خانتها، أو عنوان أو زر أو مفتاح
/// لا يتسع لنصه (مقصوص أو بنقاط «…»)، أو أداة خارجة عن حدود ما يحملها. وفي آخر الفحص: أي نص مقصوص يُفشل الفحص بقائمته.
/// </summary>
internal sealed partial class MainForm
{
    internal static readonly List<string> ClipOffenders = new();

    /// <summary>يفحص نصوص الشباك ويضيف ما لا يتسع إلى <see cref="ClipOffenders"/>. يرجّع عدد ما وجده.</summary>
    internal static int AuditClipping(Control root, string name, Func<Control, bool>? only = null)
    {
        int found = 0;
        foreach (var c in AllControls(root))
        {
            if (!c.Visible || c.Width <= 0 || c.Height <= 0 || only != null && !only(c)) continue;
            if (ClipProblem(c) is { } why) { ClipOffenders.Add($"{name}: {why}"); found++; }
        }
        return found;
    }

    private static IEnumerable<Control> AllControls(Control r)
    {
        foreach (Control c in r.Controls)
        {
            yield return c;
            foreach (var x in AllControls(c)) yield return x;
        }
    }

    private static int OneLine(string s, Font f) =>
        TextRenderer.MeasureText(s, f, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;

    private static int Wrapped(string s, Font f, int width) =>
        TextRenderer.MeasureText(s, f, new Size(Math.Max(1, width), int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.RightToLeft | TextFormatFlags.NoPrefix).Height;

    private static string Short(string s) => (s.Length > 60 ? s[..60] + "…" : s).Replace("\n", " ⏎ ");

    private static string? ClipProblem(Control c)
    {
        string t = c.Text ?? "";
        switch (c)
        {
            case ComboBox cb:
            {
                int room = cb.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 8;
                foreach (var it in cb.Items)
                {
                    string s = cb.GetItemText(it);
                    int w = OneLine(s, cb.Font);
                    if (w > room) return $"list item «{Short(s)}» is wider than its box ({w} > {room})";
                }
                break;
            }
            case SelectBox sb:
            {
                var box = sb.Controls.OfType<TextBox>().FirstOrDefault();
                if (box == null) break;
                int room = box.Width - 4;
                foreach (var s in sb.Items)
                {
                    int w = OneLine(s, box.Font);
                    if (w > room) return $"list item «{Short(s)}» is wider than its box ({w} > {room})";
                }
                break;
            }
            case PillButton pb when t.Length > 0:
            {
                int need = OneLine(t, pb.Font) + 12;
                if (pb.Width < need) return $"button «{Short(t)}» is too narrow ({pb.Width} < {need})";
                break;
            }
            case ToggleSwitch ts when t.Length > 0:
            {
                int room = ts.Width - 52, w = OneLine(t, ts.Font);
                if (w > room) return $"switch «{Short(t)}» is cut ({w} > {room})";
                break;
            }
            case Label l when t.Length > 0 && !l.AutoSize:
            {
                int room = l.ClientSize.Width - l.Padding.Horizontal;
                int need = Wrapped(t, l.Font, room);
                if (need > l.ClientSize.Height - l.Padding.Vertical + 2) return $"text «{Short(t)}» is cut ({need} > {l.ClientSize.Height}px high at {room}px)";
                break;
            }
            case CheckBox or RadioButton when t.Length > 0 && !c.AutoSize:
            {
                int room = c.Width - 22;
                int need = Wrapped(t, c.Font, room);
                if (need > c.Height + 2) return $"option «{Short(t)}» is cut ({need} > {c.Height})";
                break;
            }
            case Button b when t.Length > 0 && !b.AutoSize:
            {
                int need = OneLine(t, b.Font) + 10;
                if (b.Width < need) return $"button «{Short(t)}» is too narrow ({b.Width} < {need})";
                break;
            }
        }
        // خارج حدود ما يحمله (من غير تمرير)
        if (c is Label or PillButton or ToggleSwitch or CheckBox or RadioButton or Button or ComboBox or SelectBox
            && c.Parent is { } p && !(p is ScrollableControl { AutoScroll: true })
            && (c.Left < -1 || c.Right > p.ClientSize.Width + 1))
            return $"«{Short(t)}» ({c.GetType().Name}) goes outside its container ({c.Left}..{c.Right} of {p.ClientSize.Width})";
        // زرّان فوق بعض
        if (c is PillButton or Button && c.Parent is { } pp
            && pp.Controls.Cast<Control>().Any(o => o != c && o.Visible && o is PillButton or Button && o.Bounds.IntersectsWith(c.Bounds) && o.GetHashCode() < c.GetHashCode()))
            return $"button «{Short(t)}» overlaps another button";
        return null;
    }

    /// <summary>آخر الفحص: الفاحص نفسه يلتقط القص (شباك تجريبي)، ثم لا نص مقصوص في أي شباك تصوّر.</summary>
    private void RunClipAuditVerdict()
    {
        using (var kit = new FormKit("فحص القص", 360))
        {
            kit.Header("فحص");
            var combo = kit.Row("اختيار", FormKit.Style(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }));
            combo.Items.Add("اختيار طويل جدًّا لا يتسع لخانته في هذا الشباك الضيق أبدًا");
            combo.SelectedIndex = 0;
            kit.Buttons("زر");
            kit.Prepare();
            kit.Form.Show(this);
            Application.DoEvents();
            int before = ClipOffenders.Count;
            int hit = AuditClipping(kit.Form, "self-test");
            ClipOffenders.RemoveRange(before, ClipOffenders.Count - before);
            kit.Form.Close();
            if (hit < 1) throw new Exception("clip audit: the checker misses a clipped list item");
        }
        var list = ClipOffenders.Distinct().ToList();
        Console.WriteLine($"SMOKE clip audit: {list.Count} clipped text(s)");
        if (list.Count > 0) throw new Exception("clipped text in dialogs:\n  " + string.Join("\n  ", list));
    }
}
