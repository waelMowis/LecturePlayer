using System.Text;
using System.Text.Json;

namespace LecturePlayer.Data;

/// <summary>
/// كلمات المرور المستوردة لمتصفح «مواقعي»: من ملف CSV يصدّره المستخدم من متصفحه (Chrome وEdge وFirefox وOpera وSafari…).
/// لا نقرأ كلمات المرور من داخل المتصفحات مباشرة: Chrome وEdge يقفلانها عن البرامج الأخرى، ومن يقرؤها هكذا تعدّه برامج الحماية برنامجًا خبيثًا.
/// تُحفظ على هذا الجهاز فقط مشفّرة بحماية ويندوز (DPAPI لحساب المستخدم)، ولا تتزامن، ويملؤها المتصفح في صفحات الدخول للموقع نفسه فقط.
/// </summary>
internal static class PasswordVault
{
    public sealed record Entry(string Scheme, string Host, string User, string Pass);

    private static List<Entry>? _cache;
    internal static string? FileOverride;
    private static string FilePath => FileOverride ?? Path.Combine(Storage.AppDataDir, "sites-passwords.dat");

    public static int Count => Load().Count;

    public static List<Entry> Load()
    {
        if (_cache != null) return _cache;
        var list = new List<Entry>();
        try
        {
            if (File.Exists(FilePath))
            {
                string json = SecretStore.Unprotect(File.ReadAllText(FilePath));
                if (json.Length > 0)
                    foreach (var e in JsonSerializer.Deserialize<List<string[]>>(json) ?? new())
                        if (e.Length == 4) list.Add(new Entry(e[0], e[1], e[2], e[3]));
            }
        }
        catch (Exception ex) { Log.Error("password vault load", ex); }
        return _cache = list;
    }

    private static void Save(List<Entry> list)
    {
        string json = JsonSerializer.Serialize(list.Select(e => new[] { e.Scheme, e.Host, e.User, e.Pass }));
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, SecretStore.Protect(json));
        _cache = list;
    }

    public static void Clear() { try { File.Delete(FilePath); } catch { } _cache = new(); }

    /// <summary>حسابات هذه الصفحة: النطاق نفسه (أو نطاق فرعي منه) وبنفس البروتوكول.</summary>
    public static List<Entry> For(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return new();
        string host = u.Host.ToLowerInvariant();
        return Load().Where(e => e.Scheme == u.Scheme && (host == e.Host || host.EndsWith("." + e.Host, StringComparison.Ordinal))).ToList();
    }

    /// <summary>يستورد ملف CSV: عدد ما أضيف (الحساب نفسه للموقع نفسه يُحدَّث بكلمة مروره الجديدة).</summary>
    public static int ImportCsv(string text)
    {
        var rows = ParseCsv(text);
        if (rows.Count < 2) return 0;
        var head = rows[0].Select(h => h.Trim().Trim('﻿').ToLowerInvariant()).ToList();
        int Col(params string[] names) { foreach (string n in names) { int i = head.IndexOf(n); if (i >= 0) return i; } return -1; }
        int cu = Col("url", "origin", "website", "login_uri", "uri"), cn = Col("username", "login", "user", "login_username", "email"), cp = Col("password", "login_password");
        if (cu < 0 || cp < 0) throw new FormatException("ليس ملف كلمات مرور: ينقصه عمود الرابط أو كلمة المرور");
        var list = Load().ToList();
        int added = 0;
        foreach (var r in rows.Skip(1))
        {
            string url = cu < r.Count ? r[cu].Trim() : "", pass = cp < r.Count ? r[cp] : "", user = cn >= 0 && cn < r.Count ? r[cn].Trim() : "";
            if (pass.Length == 0 || !Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) continue;
            string host = u.Host.ToLowerInvariant();
            if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
            list.RemoveAll(e => e.Scheme == u.Scheme && e.Host == host && e.User == user);
            list.Add(new Entry(u.Scheme, host, user, pass));
            added++;
        }
        if (added > 0) Save(list);
        return added;
    }

    internal static List<List<string>> ParseCsv(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool q = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (q)
            {
                if (c == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; } else q = false; }
                else cell.Append(c);
            }
            else if (c == '"') q = true;
            else if (c == ',') { row.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\n' || c == '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(cell.ToString()); cell.Clear();
                if (row.Count > 1 || row[0].Length > 0) rows.Add(row);
                row = new List<string>();
            }
            else cell.Append(c);
        }
        row.Add(cell.ToString());
        if (row.Count > 1 || row[0].Length > 0) rows.Add(row);
        return rows;
    }

    /// <summary>سكربت يملأ نموذج الدخول (اسم المستخدم وكلمة المرور الفارغين) دون إرساله، ويعيد المحاولة إن ظهر النموذج متأخرًا.</summary>
    public static string FillScript(Entry e)
    {
        string user = JsonSerializer.Serialize(e.User), pass = JsonSerializer.Serialize(e.Pass);
        return """
            (function(U,P){
              if (window.__masarFill) return 'x'; window.__masarFill = 1;
              var set = function(el, v){ if(!el || el.value) return false; var d = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value'); d.set.call(el, v); el.dispatchEvent(new Event('input',{bubbles:true})); el.dispatchEvent(new Event('change',{bubbles:true})); return true; };
              var vis = function(el){ var r = el.getBoundingClientRect(); return r.width > 0 && r.height > 0 && getComputedStyle(el).visibility !== 'hidden'; };
              var run = function(){
                var pw = Array.prototype.filter.call(document.querySelectorAll('input[type=password]'), vis)[0];
                var users = Array.prototype.filter.call(document.querySelectorAll('input[autocomplete=username],input[type=email],input[type=text],input:not([type])'), vis);
                var u = null;
                if (pw) { var all = Array.prototype.slice.call(document.querySelectorAll('input')); var i = all.indexOf(pw); for (var k = i - 1; k >= 0; k--) { if (users.indexOf(all[k]) >= 0) { u = all[k]; break; } } }
                if (!u) u = users.filter(function(x){ return /user|mail|login|account|name/i.test((x.name||'') + (x.id||'') + (x.autocomplete||'') + (x.type||'')); })[0];
                var did = false;
                if (u && U) did = set(u, U) || did;
                if (pw) did = set(pw, P) || did;
                return did;
              };
              var n = 0; var t = setInterval(function(){ if (run() || ++n > 16) clearInterval(t); }, 500);
              return run() ? 'filled' : 'waiting';
            })(
            """ + user + "," + pass + ")";
    }
}
