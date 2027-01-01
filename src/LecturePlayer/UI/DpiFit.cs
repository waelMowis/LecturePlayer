namespace LecturePlayer.UI;

/// <summary>
/// مقاسات الشاشات المكبَّرة (125% حتى 300%): لوحات ونوافذ مقاساتها مكتوبة بوحدات 100% ولا يكبّرها الويندوز وحده.
/// على شاشة 100% لا يتغيّر شيء.
/// </summary>
internal static class DpiFit
{
    private static float _text;

    /// <summary>تكبير النصوص في هذا التشغيل: قياس النص يرجع بمقاس الشاشة، فيُقسم عليه حيث المقاسات بوحدات 100%.</summary>
    public static float TextScale
    {
        get
        {
            if (_text == 0) { using var c = new Control(); _text = c.DeviceDpi / 96f; }
            return _text;
        }
    }

    /// <summary>مقاس مقيس على الشاشة ← وحدات 100% (تقريبًا للأكبر فلا يُقص النص).</summary>
    public static int Units(int measured) => (int)Math.Ceiling(measured / TextScale);

    /// <summary>يكبّر لوحة بُنيت بعد فتح النافذة (مقاساتها كلها بوحدات 100%) مرة واحدة على قدر تكبير الشاشة.</summary>
    public static T Scaled<T>(T pane, int dpi) where T : Control
    {
        float k = dpi / 96f;
        if (k != 1f) pane.Scale(new SizeF(k, k));
        return pane;
    }

    /// <summary>نافذة مقاسها ومحتواها بوحدات 100%: تُكبَّر على قدر الشاشة ولا تزيد عليها. يُستدعى في آخر بنائها.</summary>
    public static void Window(Form f)
    {
        float k = f.DeviceDpi / 96f;
        if (k == 1f) return;
        Size size = Mul(f.Size, k), min = Mul(f.MinimumSize, k);
        var wa = Screen.FromPoint(Cursor.Position).WorkingArea.Size;
        f.MinimumSize = Size.Empty;
        foreach (Control c in f.Controls) c.Scale(new SizeF(k, k));
        f.Size = Min(size, wa);
        f.MinimumSize = Min(min, wa);
    }

    /// <summary>
    /// حوار مقاساته بوحدات 100% (بلا AutoScaleMode): يُكبَّر مرة واحدة وقت فتحه بعد اكتمال محتواه، ويبقى داخل الشاشة.
    /// AutoScaleMode.Dpi كان يكبّر النافذة قبل إضافة محتواها، فيبقى المحتوى صغيرًا والنص مقصوصًا.
    /// </summary>
    public static void OnOpen(Form f)
    {
        f.AutoScaleMode = AutoScaleMode.None;
        bool done = false;
        f.Load += (_, _) =>
        {
            if (done) return;
            done = true;
            float k = f.DeviceDpi / 96f;
            var wa = (f.Owner is { } o ? Screen.FromControl(o) : Screen.FromControl(f)).WorkingArea;
            Size client = f.ClientSize, min = f.MinimumSize;
            if (k != 1f)
            {
                f.SuspendLayout();
                f.MinimumSize = Size.Empty;
                foreach (Control c in f.Controls) { c.Scale(new SizeF(k, k)); ScaleRows(c, k); }
                f.Padding = new Padding((int)(f.Padding.Left * k), (int)(f.Padding.Top * k), (int)(f.Padding.Right * k), (int)(f.Padding.Bottom * k));
                f.ClientSize = Mul(client, k);
                f.MinimumSize = Min(Mul(min, k), wa.Size);
                f.ResumeLayout(true);
            }
            bool big = f.Width > wa.Width || f.Height > wa.Height;
            if (big)
            {
                if (f.FormBorderStyle == FormBorderStyle.FixedDialog) f.AutoScroll = true;   // محتوى ثابت المكان: يُمرَّر
                f.MinimumSize = Min(f.MinimumSize, wa.Size);
                f.Size = Min(f.Size, wa.Size);
            }
            if (k == 1f && !big) return;
            var near = f.Owner is { Visible: true, WindowState: not FormWindowState.Minimized } own ? own.Bounds : wa;
            f.Location = new Point(Math.Clamp(near.Left + (near.Width - f.Width) / 2, wa.Left, wa.Right - f.Width),
                                   Math.Clamp(near.Top + (near.Height - f.Height) / 2, wa.Top, wa.Bottom - f.Height));
        };
    }

    /// <summary>ارتفاع صفوف القوائم المرسومة يدويًا لا يكبّره WinForms.</summary>
    private static void ScaleRows(Control c, float k)
    {
        if (c is ComboBox { DrawMode: not DrawMode.Normal } cb) cb.ItemHeight = (int)(cb.ItemHeight * k);
        foreach (Control x in c.Controls) ScaleRows(x, k);
    }

    public static Size Min(Size a, Size b) => new(Math.Min(a.Width, b.Width), Math.Min(a.Height, b.Height));
    private static Size Mul(Size s, float k) => new((int)Math.Round(s.Width * k), (int)Math.Round(s.Height * k));
}
