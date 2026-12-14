using System.Text.Json;
using LecturePlayer.Data;
using LecturePlayer.UI;

namespace LecturePlayer;

/// <summary>
/// الدفاتر لها مكانها المستقل: قائمة «الدفاتر» في شريط القوائم، وزرار «📓 دفتر» السريع، وأيقونة «دفاتر» في الشريط الجانبي.
/// وأوامر الدفتر المفتوح (صفحات، مقاطع، القلم، الكتابة بالكيبورد، التحديد والنقل، الصور، التحويل إلى نص، التصدير)
/// في القائمة وفي شريط أدوات الدفتر نفسه. «حوّل الكتابة إلى نص» بيبعت صورة الخط لمزوّد الذكاء الاصطناعي المختار.
/// </summary>
internal partial class MainForm
{
    private ToolStripMenuItem _notebookMenu = null!, _notebookQuick = null!;
    private GlyphButton _activityNotebook = null!;
    internal ContextMenuStrip? LastNotebookMenu;
    private const string NotebookGlyph = "";

    /// <summary>الدفتر المفتوح في القارئ الآن (أو null).</summary>
    private Book? OpenNotebook => ReaderShown && _currentBook is { IsNotebook: true } b ? b : null;

    /// <summary>زرار «دفتر»: آخر دفتر اتفتح، أو دفتر جديد لو مفيش.</summary>
    internal void OpenLastNotebookOrNew()
    {
        if (!EnsureLibrary()) return;
        if (RecentBoards(true, 1).FirstOrDefault() is { } b) OpenBook(b); else NewNotebookDialog();
    }

    /// <summary>أمر في الدفتر المفتوح (من القائمة) — بيتنفّذ في القارئ.</summary>
    internal async void NotebookCommand(string name)
    {
        if (OpenNotebook == null || _reader == null) { ShowStatus("افتح دفترًا أولًا (قائمة «الدفاتر»)", 4); return; }
        var r = await _reader.NotebookCommandAsync(name);
        if (r != "ok") Log.Info($"notebook cmd {name}: {r}");
        _reader.Web.Focus();
    }

    /// <summary>
    /// قائمة «الدفاتر» (هي نفسها من أيقونة «دفاتر» في الشريط الجانبي): الدفاتر · هذا الدفتر · الكتابة · التصدير.
    /// أوامر «هذا الدفتر» وما بعدها شغّالة لما يكون في دفتر مفتوح (ومش مستخبية عشان تبان مكانها).
    /// </summary>
    internal List<ToolStripItem> NotebookMenuItems()
    {
        var items = new List<ToolStripItem>();
        void Head(string text) => items.Add(new ToolStripLabel(text) { ForeColor = Theme.Muted, Font = new Font(SystemFonts.MenuFont ?? Font, FontStyle.Bold) });
        bool open = OpenNotebook != null;
        ToolStripMenuItem Cmd(string text, string name, Keys keys = Keys.None, string? display = null)
        {
            var i = Item(text, () => NotebookCommand(name), keys, display);
            i.Enabled = open;
            if (!open) i.ToolTipText = "افتح دفترًا أولًا";
            return i;
        }
        Head("الدفاتر");
        items.Add(Item("➕  دفتر جديد…", () => NewNotebookDialog(), Keys.Control | Keys.Alt | Keys.N));
        items.Add(CurrentCourseNotebookItem());
        items.Add(RecentBoardsMenu("🕘  آخر الدفاتر", true));
        items.Add(Item("📂  كل الدفاتر (رف «دفاتري»)", () => { if (EnsureLibrary()) ShowNotebooksShelf(); }));
        items.Add(new ToolStripSeparator());
        Head(open ? $"هذا الدفتر: «{(OpenNotebook!.Title.Length > 30 ? OpenNotebook.Title[..30] + "…" : OpenNotebook.Title)}»" : "هذا الدفتر");
        items.Add(Cmd("📄  صفحة جديدة", "page"));
        items.Add(Cmd("📁  مقطع جديد…", "section"));
        items.Add(Cmd("✎  عنوان الصفحة…", "title"));
        items.Add(Cmd("⧉  كرّر الصفحة", "dup"));
        items.Add(Cmd("🗑  امسح الصفحة", "delpage"));
        items.Add(new ToolStripSeparator());
        Head("الكتابة");
        items.Add(Cmd("🖊  القلم", "pen"));
        items.Add(Cmd("🖍  قلم التظليل", "hl"));
        items.Add(Cmd("🧽  الممحاة", "eraser"));
        items.Add(Cmd("⌨  اكتب بلوحة المفاتيح", "text"));
        items.Add(Cmd("➤  حدّد جملة وانقلها", "select"));
        items.Add(Cmd("🖼  أدرج صورة…", "image"));
        items.Add(Cmd("🪄  حوّل الكتابة بخط اليد إلى نص (ذكاء اصطناعي)", "convert"));
        items.Add(new ToolStripSeparator());
        Head("التصدير");
        items.Add(Cmd("📤  هذه الصفحة PDF…", "export-page"));
        items.Add(Cmd("📤  هذا المقطع PDF…", "export-sec"));
        items.Add(Cmd("📤  الدفتر كله PDF…", "export-all"));
        return items;
    }

    private ToolStripMenuItem BuildNotebookMenu()
    {
        var m = new ToolStripMenuItem("الدفاتر") { ForeColor = Theme.Text };
        m.DropDownItems.AddRange(NotebookMenuItems().ToArray());
        m.DropDownOpening += (_, _) =>
        {
            var old = m.DropDownItems.Cast<ToolStripItem>().ToList();
            m.DropDownItems.Clear();
            m.DropDownItems.AddRange(NotebookMenuItems().ToArray());
            foreach (var o in old) o.Dispose();
        };
        return m;
    }

    private void ShowNotebookActivityMenu(Control anchor)
    {
        if (!EnsureLibrary()) return;
        var m = new ContextMenuStrip { Renderer = new DarkRenderer(), RightToLeft = RightToLeft.Yes, ShowImageMargin = false };
        m.Items.AddRange(NotebookMenuItems().ToArray());   // نفس قائمة «الدفاتر»
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        m.Show(anchor, new Point(-4, 0), ToolStripDropDownDirection.Left);
        LastNotebookMenu = m;
    }

    // =====================================================================
    //  «حوّل الكتابة إلى نص»: صورة الخط ← الذكاء الاصطناعي ← النص يرجع للدفتر
    // =====================================================================

    /// <summary>للفحص: رد جاهز بدل الاتصال بالذكاء الاصطناعي.</summary>
    internal Func<byte[], string>? SmokeAiInk;

    private async void OnAiInkRequested(int gen, string id, string b64)
    {
        var pane = _reader;
        if (pane == null || IsDisposed) return;
        async Task Reply(bool ok, string text) { try { await pane.AiInkResultAsync(id, ok, text); } catch (Exception ex) { Log.Info("ai ink reply: " + ex.Message); } }
        byte[] png;
        try { png = Convert.FromBase64String(b64); }
        catch { await Reply(false, "صورة غير صالحة"); return; }
        if (png.Length == 0 || png.Length > 12 * 1024 * 1024) { await Reply(false, "الكتابة المحددة كبيرة جدًا — حدّد جزءًا أصغر"); return; }
        if (SmokeAiInk is { } fake) { await Reply(true, AiTasks.CleanHandwriting(fake(png))); return; }
        var cts = BeginSmart();
        if (cts == null) { await Reply(false, "توجد مهمة ذكاء اصطناعي أخرى قيد العمل — انتظر حتى تنتهي"); return; }
        try
        {
            var ai = GetAi();
            if (ai == null) { await Reply(false, "cancel"); return; }
            var p = AiProviders.Find(_settings.AiProvider);
            var prompt = AiTasks.HandwritingPrompt();
            if (p.Metered && AiBudget.CheckCanSpend(_settings, DateTime.UtcNow, 1800 + prompt.MaxTokens) is { } block) { await Reply(false, block); return; }
            ShowStatus($"🪄 {AiName} يقرأ الكتابة…", 90);
            cts.CancelAfter(TimeSpan.FromSeconds(120));
            var reply = await ai.AskWithImageAsync(_settings.GetAiModel(p.Id), prompt.System, prompt.User, png, prompt.MaxTokens, cts.Token);
            if (p.Metered) { AiBudget.Record(_settings, DateTime.UtcNow, reply); SaveSettings(); }
            Log.Info($"ai[{p.Id}] handwriting: {reply.InputTokens}+{reply.OutputTokens} tokens");
            ShowStatus("🪄 تم تحويل الكتابة إلى نص ✓", 4);
            await Reply(true, AiTasks.CleanHandwriting(reply.Text));
        }
        catch (OperationCanceledException) { ShowStatus("أُلغي التحويل"); await Reply(false, "انتهت المهلة دون رد — حاول مرة أخرى"); }
        catch (AiException ex) { ShowStatus("تعذّر التحويل", 4); await Reply(false, ex.Message); }
        catch (Exception ex) { Log.Error("ai ink", ex); await Reply(false, ex.Message); }
        finally { EndSmart(cts); }
    }
}
