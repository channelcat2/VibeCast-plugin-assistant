using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;

namespace VibeCast.Assist.Minds;

/// <summary>Gemini, through the Interactions API, with a key of the person. Google is asked to keep nothing of the conversation.</summary>
internal sealed class Gemini(string key, string model, Brief brief, string address = Gemini.Address, string effort = "low") : Past
{
    public const string First = "gemini-helium", Address = "https://generativelanguage.googleapis.com/v1beta";

    protected override JsonObject Said(string words, byte[]? sound) => new()
    {
        ["type"] = "user_input",
        ["content"] = sound is null ? words : new JsonArray(new JsonObject { ["type"] = "text", ["text"] = words }, new JsonObject { ["type"] = "audio", ["data"] = Convert.ToBase64String(sound), ["mime_type"] = "audio/wav" }),
    };
    protected override JsonObject Shown(string words, IReadOnlyList<Picture> pictures) => new()
    {
        ["type"] = "user_input",
        ["content"] = new JsonArray([.. pictures.SelectMany(p => new JsonNode[] { new JsonObject { ["type"] = "text", ["text"] = p.Label }, new JsonObject { ["type"] = "image", ["data"] = Convert.ToBase64String(p.Jpeg), ["mime_type"] = "image/jpeg" } }), new JsonObject { ["type"] = "text", ["text"] = words }]),
    };
    protected override JsonObject Came(Result r) => new()
    {
        ["type"] = "function_result", ["name"] = r.Name, ["call_id"] = r.Id, ["result"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = r.Wrong ? $"Error: {r.Text}" : r.Text }),
    };

    public override async IAsyncEnumerable<Bit> Answer([EnumeratorCancellation] CancellationToken ct)
    {
        var tools = new JsonArray([.. brief.Tools.Select(t => (JsonNode)new JsonObject { ["type"] = "function", ["name"] = t.Name, ["description"] = t.About, ["parameters"] = t.Shape.DeepClone() })]);
        if (brief.Internet) tools.Add(new JsonObject { ["type"] = "google_search" });
        var body = new JsonObject
        {
            ["model"] = model, ["input"] = Copy(), ["system_instruction"] = brief.Text, ["store"] = false, ["stream"] = true,
            ["generation_config"] = new JsonObject { ["thinking_level"] = effort },
        };
        if (tools.Count > 0) body["tools"] = tools;
        var (steps, done) = (new SortedDictionary<int, (JsonObject Step, StringBuilder Arguments)>(), false);
        await foreach (var e in Wire.Stream($"{address}/interactions", body, h => h.Add("x-goog-api-key", key), Wrong, ct))
        {
            var at = (int)(e.Number("index") ?? 0);
            switch (e.Text("event_type"))
            {
                case "step.start" when e["step"] is JsonObject step: steps[at] = ((JsonObject)step.DeepClone(), new()); break;
                case "step.delta" when e["delta"] is JsonObject delta && steps.TryGetValue(at, out var on):
                    Add(on.Step, delta, on.Arguments);
                    if (delta.Text("type") == "text" && delta.Text("text") is { } text && on.Step.Text("type") == "model_output") yield return new Said(text);
                    if (delta.Text("type") == "google_search_call") yield return new Browses(delta["arguments"]?["queries"] is JsonArray { Count: > 0 } q && q[0] is JsonValue v && v.TryGetValue(out string? s) ? s : "");
                    break;
                case "interaction.completed":
                    if (e["interaction"].Text("status") is "failed" or "cancelled" or "incomplete") throw new Trouble("The answer broke off. Try again.");
                    done = true;
                    break;
                case "error": throw Wrong(e["error"].Text("code") is "resource_exhausted" or "rate_limit_exceeded" ? 429 : 500, e);
            }
        }
        if (!done) throw new Trouble("The answer broke off. Try again.");
        var wants = new List<Wants>();
        foreach (var (step, text) in steps.Values)
        {
            if (step.Text("type") == "function_call")
            {
                var input = text.Length > 0 ? Json.Object(text.ToString()) : step["arguments"]?.DeepClone() as JsonObject ?? [];
                step["arguments"] = input?.DeepClone() ?? new JsonObject();
                wants.Add(new(step.Text("id") ?? "", step.Text("name") ?? "", input ?? new JsonObject { [Toolbox.Unreadable] = true }));
            }
            Items.Add(step);
        }
        foreach (var w in wants) yield return w;
    }

    /// <summary>Puts a piece where it belongs in its step, which has to go back whole and with its signature the next time.</summary>
    internal static void Add(JsonObject step, JsonObject delta, StringBuilder arguments)
    {
        JsonArray List(string name) { if (step[name] is not JsonArray a) step[name] = a = []; return a; }
        switch (delta.Text("type"))
        {
            case "text":
                var content = List("content");
                if (content.LastOrDefault() is JsonObject last && last.Text("type") == "text") last["text"] = last.Text("text") + delta.Text("text");
                else content.Add(new JsonObject { ["type"] = "text", ["text"] = delta.Text("text") });
                break;
            case "arguments_delta": arguments.Append(delta.Text("arguments")); break;
            case "thought_signature": step["signature"] = delta.Text("signature"); break;
            case "thought_summary" when delta["content"] is { } summary: List("summary").Add(summary.DeepClone()); break;
            case "text_annotation" or "text_annotation_delta": break; // Where it read something. The answer names no pages.
            default:
                foreach (var (name, value) in delta) if (name != "type" && value is not null) step[name] = value.DeepClone();
                break;
        }
    }

    private static Trouble Wrong(int status, JsonNode? body)
    {
        var said = (body?["error"] ?? (body as JsonArray)?.FirstOrDefault()?["error"]).Text("message") ?? "";
        if (status == 400 && said.Contains("API key", StringComparison.OrdinalIgnoreCase)) return Wire.Usual("Gemini", 401);
        if (status == 429) return new("Gemini has had enough questions for now. A free key can't search the internet and has a small limit, so turn off “Search the internet” in the settings, wait a while, or use a paid key.", true);
        return Wire.Usual("Gemini", status, said);
    }
}
