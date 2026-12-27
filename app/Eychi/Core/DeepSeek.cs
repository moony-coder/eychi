using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace Eychi.Services;

/// <summary>
/// The only AI Eychi talks to: DeepSeek V4.1 Flash, called straight from the app (no local server, no other provider, no backup model).
/// A short network or server problem is retried on the same model; a key, balance or request problem is reported at once.
/// </summary>
public sealed class DeepSeek(HttpClient http)
{
    public const string Url = "https://api.deepseek.com/chat/completions";
    public const string Model = "deepseek-flash";
    public const int MaxTokens = 8000; // a ceiling for long documents, not a cost: only what is written is billed

    /// <summary>One connection pool for the whole app, so the TLS connection opened at wake word is the one the request uses.</summary>
    public static readonly SocketsHttpHandler Shared = new() { PooledConnectionIdleTimeout = TimeSpan.FromMinutes(5) };

    public Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = (t, ct) => Task.Delay(t, ct);
    public TimeSpan Silence { get; set; } = TimeSpan.FromSeconds(60);

    public sealed record Reply(JsonObject? Message, JsonObject? Usage, string? Problem);

    public static string? Key() =>
        KeyStore.Read("deepseek.key") ?? (Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY")?.Trim() is { Length: > 0 } v ? v : null);

    /// <summary>Opens the connection before it is needed (called when the wake word is heard). Costs nothing.</summary>
    public static async Task WarmAsync(CancellationToken ct)
    {
        try
        {
            using var http = new HttpClient(Shared, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(3) };
            using var req = new HttpRequestMessage(HttpMethod.Head, "https://api.deepseek.com/");
            using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or OperationCanceledException) { }
    }

    /// <summary>The request body. Thinking is switched OFF: DeepSeek turns it on by default, which is slower and billed as output.</summary>
    public const int ControlTokens = 3000;

    /// <summary>Right after pressing keys or looking at the screen the next step is small. A smaller ceiling stops huge replies (seen: 8000 tokens, 15 s each).</summary>
    private static int ReplyLimit(JsonArray messages)
    {
        var calls = messages.OfType<JsonObject>().LastOrDefault(m => m["role"]?.ToString() == "assistant")?["tool_calls"] as JsonArray;
        return calls != null && calls.Any(c => c?["function"]?["name"]?.ToString() is "press_keys" or "repeat_keys" or "look_screen" or "batch" or "mouse_click" or "mouse_drag")
            ? ControlTokens : MaxTokens;
    }

    public static JsonObject Payload(string system, IEnumerable<JsonObject> history, JsonArray tools, string? progress, bool stream, bool thinking = false)
    {
        var messages = new JsonArray { new JsonObject { ["role"] = "system", ["content"] = system } };
        foreach (var m in history) messages.Add(m.DeepClone());
        // Changing text goes LAST, so everything before it stays identical between steps and is billed at the cache price (1/50).
        if (progress is { Length: > 0 }) messages.Add(new JsonObject { ["role"] = "system", ["content"] = "PROGRESS SO FAR (older steps were removed)\n" + progress });
        var p = new JsonObject
        {
            ["model"] = Model, ["messages"] = messages, ["max_tokens"] = thinking ? MaxTokens : ReplyLimit(messages),
            ["thinking"] = new JsonObject { ["type"] = thinking ? "enabled" : "disabled" }
        };
        if (!thinking) p["temperature"] = 0.2;
        if (tools.Count > 0) p["tools"] = tools;
        if (stream) { p["stream"] = true; p["stream_options"] = new JsonObject { ["include_usage"] = true }; }
        return p;
    }

    public async Task<Reply> Send(JsonObject payload, Action<string>? onDelta, Action? onReset, CancellationToken ct)
    {
        var key = Key();
        if (key is null) return Fail(Strings.NoKey);
        var body = payload.ToJsonString();
        for (int attempt = 1; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            bool sent = false;
            int code; string text;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(Silence);
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, Url) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token);
                code = (int)res.StatusCode;
                if (res.IsSuccessStatusCode && res.Content.Headers.ContentType?.MediaType == "text/event-stream")
                {
                    var acc = new SseAccumulator();
                    await using var stream = await res.Content.ReadAsStreamAsync(limit.Token);
                    using var reader = new StreamReader(stream, Encoding.UTF8);
                    while (await reader.ReadLineAsync(limit.Token) is { } line)
                    {
                        limit.CancelAfter(Silence); // "no news for N seconds", not "N seconds in total"
                        if (acc.Feed(line) is { } piece) { sent = true; onDelta?.Invoke(piece); }
                        if (acc.Done || acc.Error != null) break;
                    }
                    if (acc.Done && acc.Error == null) return Read(acc.ToResponseJson());
                    code = 502; text = acc.Error ?? "stream cut off"; // never accept a half answer as final
                }
                else
                {
                    text = await res.Content.ReadAsStringAsync(limit.Token);
                    if (res.IsSuccessStatusCode) return Read(text);
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { code = 504; text = "timeout"; }
            catch (HttpRequestException e) { code = 0; text = e.Message; }
            catch (IOException e) { code = 0; text = e.Message; }

            if (sent) onReset?.Invoke();
            Diagnostics.Note("voice.log", $"deepseek {code} try {attempt}: {Arg.Cut(text, 300)}");
            if (attempt >= 3 || code is not (0 or 408 or 429 or 500 or 502 or 503 or 504)) return Fail(Explain(code, text));
            await Delay(TimeSpan.FromMilliseconds(code == 429 ? 2000 * attempt : 600 * attempt), ct);
        }
    }

    private static Reply Fail(string problem) => new(null, null, problem);

    private static Reply Read(string json)
    {
        try
        {
            var root = JsonNode.Parse(json);
            return root?["choices"]?[0]?["message"] is JsonObject m
                ? new((JsonObject)m.DeepClone(), root["usage"]?.DeepClone() as JsonObject, null)
                : Fail(Strings.BadReply);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentOutOfRangeException) { return Fail(Strings.BadReply); }
    }

    internal static string Explain(int code, string body) => code switch
    {
        0 => Strings.NoNetwork,
        401 or 403 => "DeepSeek kaliti noto‘g‘ri. Sozlamalarda kalitni qayta kiriting.",
        402 => "DeepSeek hisobida mablag‘ tugagan. platform.deepseek.com da to‘ldiring.",
        429 => "DeepSeek band. Bir ozdan keyin qayta urinib ko‘ring.",
        504 => Strings.AiSlow,
        400 or 422 => "DeepSeek so‘rovni qabul qilmadi: " + Arg.Cut(body, 200),
        _ => $"DeepSeek xatosi ({code}). Keyinroq urinib ko‘ring."
    };
}
