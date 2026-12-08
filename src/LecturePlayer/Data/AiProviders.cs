using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LecturePlayer.Data;

public sealed record AiReply(string Text, int InputTokens, int OutputTokens, string? StopReason)
{
    public int TotalTokens => InputTokens + OutputTokens;
}

public sealed class AiException : Exception
{
    public int? Status { get; }
    public AiException(string message, int? status = null) : base(message) => Status = status;
}

/// <summary>أي مزوّد ذكاء اصطناعي: طلب واحد (system + user) ويرجع النص وعدد التوكنز.</summary>
public interface IAiClient
{
    Task<AiReply> AskAsync(string model, string? system, string user, int maxTokens, CancellationToken ct);
    /// <summary>طلب ومعاه صورة PNG (قراءة الكتابة بخط اليد في الدفتر). الموديل لازم يدعم الصور.</summary>
    Task<AiReply> AskWithImageAsync(string model, string? system, string user, byte[] png, int maxTokens, CancellationToken ct);
    Task<List<string>> ListModelsAsync(CancellationToken ct);
}

public enum AiApiKind { Anthropic, OpenAiCompatible }

/// <summary>
/// وصف مزوّد: اسمه، عنوانه، الموديل الافتراضي، ومنين المفتاح.
/// كل المزوّدين غير Claude بيتكلموا بصيغة OpenAI (chat/completions)، فعميل واحد بيكفيهم.
/// </summary>
public sealed record AiProviderInfo(
    string Id,
    string Name,
    AiApiKind Kind,
    string BaseUrl,
    string DefaultModel,
    string[] KnownModels,
    string KeyUrl,
    bool NeedsKey = true,
    bool EditableUrl = false,
    bool Metered = true,
    string MaxTokensField = "max_tokens",
    int ReasoningHeadroom = 0,
    string Note = "");

public static class AiProviders
{
    public const string ClaudeId = "claude";

    public static readonly AiProviderInfo[] All =
    {
        new(ClaudeId, "Claude (Anthropic)", AiApiKind.Anthropic, "https://api.anthropic.com/v1",
            ClaudeClient.DefaultModel, ClaudeClient.KnownModels, "console.anthropic.com"),
        new("openai", "ChatGPT (OpenAI)", AiApiKind.OpenAiCompatible, "https://api.openai.com/v1",
            "gpt-6.2-sol", new[] { "gpt-6.2-sol", "gpt-6-luna", "gpt-6.2-astra" }, "platform.openai.com/api-keys",
            // موديلات OpenAI الجديدة بتفكّر الأول، والتفكير بيتحسب من نفس الحد، فبنزوّد مساحة
            MaxTokensField: "max_completion_tokens", ReasoningHeadroom: 4000),
        new("gemini", "Gemini (Google)", AiApiKind.OpenAiCompatible, "https://generativelanguage.googleapis.com/v1beta/openai",
            "gemini-3.8-flash", new[] { "gemini-3.8-flash", "gemini-3.5-flash-lite", "gemini-4-argon" }, "aistudio.google.com/apikey",
            ReasoningHeadroom: 4000,
            Note: "لموديلات Flash مستوى مجاني، لكن Google تستخدم محتوى المستوى المجاني لتحسين منتجاتها."),
        new("openrouter", "OpenRouter (موديلات كثيرة بمفتاح واحد)", AiApiKind.OpenAiCompatible, "https://openrouter.ai/api/v1",
            "openrouter/auto", new[] { "openrouter/auto" }, "openrouter.ai/keys"),
        new("ollama", "Ollama (على جهازك، مجاني)", AiApiKind.OpenAiCompatible, "http://localhost:11434/v1",
            "", Array.Empty<string>(), "ollama.com", NeedsKey: false, EditableUrl: true, Metered: false,
            Note: "يعمل دون إنترنت بموديل نزّلته في Ollama. الموديلات الصغيرة قد تُخطئ في صيغة الاختبار والفصول."),
        new("custom", "خادم آخر متوافق مع OpenAI", AiApiKind.OpenAiCompatible, "",
            "", Array.Empty<string>(), "", NeedsKey: false, EditableUrl: true),
    };

    public static AiProviderInfo Find(string? id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) ?? All[0];

    /// <summary>اسم قصير للرسائل: «Claude» / «ChatGPT» / «Gemini» …</summary>
    public static string ShortName(AiProviderInfo p) => p.Id switch
    {
        "custom" => "الذكاء الاصطناعي",
        _ => p.Name.Split(' ')[0]
    };

    public static IAiClient Create(AiProviderInfo p, string key, string baseUrl, HttpClient? http = null) =>
        p.Kind == AiApiKind.Anthropic
            ? new ClaudeClient(key, http)
            : new OpenAiCompatClient(p, key, string.IsNullOrWhiteSpace(baseUrl) ? p.BaseUrl : baseUrl, http);
}

/// <summary>
/// عميل لصيغة OpenAI (POST {base}/chat/completions و GET {base}/models).
/// بيشتغل مع OpenAI وGemini (طبقة التوافق الرسمية) وOpenRouter وOllama وأي خادم متوافق.
/// </summary>
public sealed class OpenAiCompatClient : IAiClient
{
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromMinutes(5) };
    private readonly HttpClient _http;
    private readonly AiProviderInfo _p;
    private readonly string _key, _base;
    private string Name => AiProviders.ShortName(_p);

    public OpenAiCompatClient(AiProviderInfo provider, string? apiKey, string baseUrl, HttpClient? http = null)
    {
        _p = provider;
        _key = apiKey?.Trim() ?? "";
        _base = (baseUrl ?? "").Trim().TrimEnd('/');
        if (_p.NeedsKey && _key.Length == 0)
            throw new AiException($"لا يوجد مفتاح {Name}. أضفه من الإعدادات ← الذكاء الاصطناعي (فعّل الوضع المتقدم إن لم يظهر).");
        if (!Uri.TryCreate(_base, UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http"))
            throw new AiException("عنوان الخادم غير صحيح. اكتبه كاملًا، مثل http://localhost:11434/v1");
        _http = http ?? SharedHttp;
    }

    public static string BuildBody(AiProviderInfo p, string model, string? system, IReadOnlyList<(string Role, string Content)> messages, int maxTokens)
    {
        var arr = new JsonArray();
        if (!string.IsNullOrWhiteSpace(system)) arr.Add(new JsonObject { ["role"] = "system", ["content"] = system });
        foreach (var (role, content) in messages) arr.Add(new JsonObject { ["role"] = role, ["content"] = content });
        var body = new JsonObject
        {
            ["model"] = model,
            ["messages"] = arr,
            [p.MaxTokensField] = maxTokens + p.ReasoningHeadroom
        };
        return body.ToJsonString();
    }

    /// <summary>صيغة OpenAI للصور: content = [نص, image_url (data:image/png;base64,…)] — Gemini وOpenRouter وOllama بيفهموها.</summary>
    public static string BuildImageBody(AiProviderInfo p, string model, string? system, string user, byte[] png, int maxTokens)
    {
        var arr = new JsonArray();
        if (!string.IsNullOrWhiteSpace(system)) arr.Add(new JsonObject { ["role"] = "system", ["content"] = system });
        arr.Add(new JsonObject
        {
            ["role"] = "user",
            ["content"] = new JsonArray(
                new JsonObject { ["type"] = "text", ["text"] = user },
                new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = "data:image/png;base64," + Convert.ToBase64String(png) } })
        });
        return new JsonObject { ["model"] = model, ["messages"] = arr, [p.MaxTokensField] = maxTokens + p.ReasoningHeadroom }.ToJsonString();
    }

    public static AiReply ParseReply(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var sb = new StringBuilder();
        string? stop = null;
        if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0)
        {
            var c0 = choices[0];
            if (c0.TryGetProperty("finish_reason", out var f) && f.ValueKind == JsonValueKind.String) stop = f.GetString();
            if (c0.TryGetProperty("message", out var m) && m.TryGetProperty("content", out var content))
            {
                if (content.ValueKind == JsonValueKind.String) sb.Append(content.GetString());
                else if (content.ValueKind == JsonValueKind.Array) // بعض الخوادم بترجع أجزاء
                    foreach (var part in content.EnumerateArray())
                        if (part.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String) sb.Append(t.GetString());
            }
        }
        int inTok = 0, outTok = 0;
        if (root.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object)
        {
            if (u.TryGetProperty("prompt_tokens", out var i) && i.ValueKind == JsonValueKind.Number) inTok = i.GetInt32();
            if (u.TryGetProperty("completion_tokens", out var o) && o.ValueKind == JsonValueKind.Number) outTok = o.GetInt32();
        }
        return new AiReply(sb.ToString(), inTok, outTok, stop);
    }

    /// <summary>أسماء الموديلات من رد /models (OpenAI وAnthropic بنفس الشكل: data[].id)، من غير موديلات الصور والصوت.</summary>
    public static List<string> ParseModelIds(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var arr = root.ValueKind == JsonValueKind.Array ? root
            : root.TryGetProperty("data", out var d) ? d
            : root.TryGetProperty("models", out var m) ? m : default;
        var list = new List<string>();
        if (arr.ValueKind != JsonValueKind.Array) return list;
        foreach (var e in arr.EnumerateArray())
        {
            string? id = e.ValueKind == JsonValueKind.String ? e.GetString()
                : e.TryGetProperty("id", out var i) ? i.GetString()
                : e.TryGetProperty("name", out var n) ? n.GetString() : null;
            if (string.IsNullOrWhiteSpace(id)) continue;
            if (id.StartsWith("models/", StringComparison.Ordinal)) id = id["models/".Length..]; // Gemini
            if (NotForText(id)) continue;
            list.Add(id);
        }
        return list.Distinct().OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static readonly string[] NonText =
        { "embed", "tts", "whisper", "dall-e", "image", "audio", "realtime", "moderation", "transcribe", "imagen", "veo", "aqa", "sora", "speech" };

    private static bool NotForText(string id) => NonText.Any(w => id.Contains(w, StringComparison.OrdinalIgnoreCase));

    public static string ErrorMessage(string name, int status, string body)
    {
        string? msg = null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0 ? doc.RootElement[0] : doc.RootElement;
            if (root.TryGetProperty("error", out var e))
                msg = e.ValueKind == JsonValueKind.String ? e.GetString()
                    : e.TryGetProperty("message", out var m) ? m.GetString() : null;
        }
        catch { }
        string hint = status switch
        {
            400 => "الطلب مرفوض — تأكد من اسم النموذج.",
            401 => "المفتاح غير صحيح أو أُلغي.",
            402 => "الرصيد غير كافٍ في حسابك لدى المزوّد.",
            403 => "المفتاح لا يملك صلاحية لهذا النموذج.",
            404 => "اسم النموذج أو عنوان الخادم غير صحيح.",
            429 => "طلبات كثيرة متتالية أو انتهت الحصة — انتظر قليلًا ثم حاول مرة أخرى.",
            >= 500 => $"مشكلة لدى {name} — حاول مرة أخرى بعد قليل.",
            _ => ""
        };
        return $"خطأ من {name} ({status}). {hint}" + (msg != null ? "\n" + msg : "");
    }

    private HttpRequestMessage Request(HttpMethod method, string path, string? json = null)
    {
        var req = new HttpRequestMessage(method, _base + path);
        if (json != null) req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        if (_key.Length > 0) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _key);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (_p.Id == "openrouter") req.Headers.Add("X-Title", "Masar");
        return req;
    }

    private async Task<string> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        HttpResponseMessage resp;
        try { resp = await _http.SendAsync(req, ct); }
        catch (HttpRequestException ex)
        {
            string extra = _p.Id == "ollama" ? "\nتأكد أن Ollama يعمل على هذا الجهاز." : "";
            throw new AiException($"لا يوجد اتصال بـ {Name}: " + ex.Message + extra);
        }
        using (resp)
        {
            string body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode) throw new AiException(ErrorMessage(Name, (int)resp.StatusCode, body), (int)resp.StatusCode);
            return body;
        }
    }

    public async Task<AiReply> AskAsync(string model, string? system, string user, int maxTokens, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(model)) throw new AiException($"اختر النموذج من الإعدادات ← الذكاء الاصطناعي ({Name}).");
        using var req = Request(HttpMethod.Post, "/chat/completions", BuildBody(_p, model, system, new[] { ("user", user) }, maxTokens));
        var reply = ParseReply(await SendAsync(req, ct));
        if (reply.Text.Length == 0 && reply.StopReason == "length")
            throw new AiException($"استهلك {Name} كل المساحة في التفكير ولم يكتب ردًّا. جرّب نموذجًا أسرع أو جزءًا أقصر.");
        return reply;
    }

    public async Task<AiReply> AskWithImageAsync(string model, string? system, string user, byte[] png, int maxTokens, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(model)) throw new AiException($"اختر النموذج من الإعدادات ← الذكاء الاصطناعي ({Name}).");
        using var req = Request(HttpMethod.Post, "/chat/completions", BuildImageBody(_p, model, system, user, png, maxTokens));
        AiReply reply;
        try { reply = ParseReply(await SendAsync(req, ct)); }
        catch (AiException ex) when (ex.Status is 400 or 404 or 415 or 422)
        {
            // موديل نصي بس (Ollama صغير مثلًا): رسالة واضحة بدل رسالة الخادم
            throw new AiException(ex.Message + $"\n\nقد يكون النموذج «{model}» لا يقرأ الصور. اختر نموذجًا يدعم الصور (مثل Claude أو GPT أو Gemini، أو llava/qwen-vl في Ollama).", ex.Status);
        }
        if (reply.Text.Length == 0 && reply.StopReason == "length")
            throw new AiException($"استهلك {Name} كل المساحة في التفكير ولم يكتب ردًّا. جرّب نموذجًا أسرع.");
        return reply;
    }

    public async Task<List<string>> ListModelsAsync(CancellationToken ct)
    {
        using var req = Request(HttpMethod.Get, "/models");
        return ParseModelIds(await SendAsync(req, ct));
    }
}
