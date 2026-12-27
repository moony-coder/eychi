using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace Eychi.Services;

/// <summary>
/// Collects an OpenAI-style server-sent-event stream ("data: {...}" lines) into the same answer a non-streaming request would have returned.
/// Pure text in, pure text out, so it is tested without a network. It tolerates tool calls without an "index" and an "error" object in the middle of a stream.
/// </summary>
public sealed class SseAccumulator
{
    private readonly StringBuilder _text = new();
    private readonly StringBuilder _reasoning = new();
    private sealed class Call { public string Id = ""; public string Name = ""; public readonly StringBuilder Args = new(); }
    private readonly List<Call> _calls = new();
    private readonly Dictionary<int, Call> _byIndex = new();
    private string? _finish;
    private JsonNode? _usage;

    public bool Done { get; private set; }
    /// <summary>The raw text of an error the provider sent inside the stream (null = none).</summary>
    public string? Error { get; private set; }
    public string Text => _text.ToString();
    public string Reasoning => _reasoning.ToString();
    public bool HasContent => _text.Length > 0 || _calls.Count > 0 || _reasoning.Length > 0;

    /// <summary>Feeds one line of the stream. Returns the new text when the line carried some, otherwise null.</summary>
    public string? Feed(string line)
    {
        if (!line.StartsWith("data:", StringComparison.Ordinal)) return null; // blank lines, ": keep-alive" comments, "event:" lines
        var data = line[5..].Trim();
        if (data.Length == 0) return null;
        if (data == "[DONE]") { Done = true; return null; }
        JsonNode? j;
        try { j = JsonNode.Parse(data); } catch (JsonException) { return null; }
        if (j is not JsonObject o) return null;
        if (o["error"] != null) { Error = data; return null; }
        if (o["usage"] is JsonObject u) _usage = u.DeepClone();
        if (o["choices"] is not JsonArray { Count: > 0 } choices || choices[0] is not JsonObject choice) return null;
        if (choice["finish_reason"] is JsonValue fr && fr.TryGetValue<string>(out var f) && f.Length > 0) _finish = f;
        if (choice["delta"] is not JsonObject delta) return null;
        if (delta["tool_calls"] is JsonArray tcs) foreach (var tc in tcs) if (tc is JsonObject t) AddCall(t);
        if (delta["reasoning_content"] is JsonValue rv && rv.TryGetValue<string>(out var rpiece) && rpiece.Length > 0) _reasoning.Append(rpiece);
        if (delta["content"] is JsonValue cv && cv.TryGetValue<string>(out var piece) && piece.Length > 0) { _text.Append(piece); return piece; }
        return null;
    }

    private static string Str(JsonNode? n) => n switch { null => "", JsonValue v when v.TryGetValue<string>(out var s) => s, JsonValue v => v.ToJsonString(), _ => n.ToJsonString() };

    private void AddCall(JsonObject t)
    {
        string id = Str(t["id"]), name = Str(t["function"]?["name"]), args = Str(t["function"]?["arguments"]);
        int? index = t["index"] is JsonValue iv && iv.TryGetValue<int>(out var ii) ? ii : null;
        Call? call = null;
        if (index is { } ix) _byIndex.TryGetValue(ix, out call);
        else if (name.Length == 0 && id.Length == 0 && _calls.Count > 0) call = _calls[^1]; // no index and no name: a continuation of the last call
        // A name starts a NEW call. A real OpenAI stream sends the name once, in a call's first piece; some layers reuse index 0 for every call.
        if (call != null && name.Length > 0 && call.Name.Length > 0) call = null;
        if (call == null)
        {
            call = new Call(); _calls.Add(call);
            if (index is { } k) _byIndex[k] = call;
        }
        if (id.Length > 0 && call.Id.Length == 0) call.Id = id;
        if (name.Length > 0) call.Name = name;
        call.Args.Append(args);
    }

    /// <summary>The same JSON a non-streaming request returns: choices[0].message, finish_reason, usage.</summary>
    public string ToResponseJson()
    {
        var msg = new JsonObject { ["role"] = "assistant", ["content"] = _text.Length > 0 ? _text.ToString() : null };
        if (_reasoning.Length > 0) msg["reasoning_content"] = _reasoning.ToString();
        if (_calls.Count > 0)
            msg["tool_calls"] = new JsonArray(_calls.Select(c => (JsonNode)new JsonObject
            {
                ["id"] = c.Id, ["type"] = "function",
                ["function"] = new JsonObject { ["name"] = c.Name, ["arguments"] = c.Args.Length > 0 ? c.Args.ToString() : "{}" }
            }).ToArray());
        var root = new JsonObject
        {
            ["choices"] = new JsonArray(new JsonObject { ["index"] = 0, ["message"] = msg, ["finish_reason"] = _finish ?? (_calls.Count > 0 ? "tool_calls" : "stop") })
        };
        if (_usage != null) root["usage"] = _usage.DeepClone();
        return root.ToJsonString();
    }
}
