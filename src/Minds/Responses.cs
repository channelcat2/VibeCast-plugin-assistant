using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;

namespace VibeCast.Assist.Minds;

/// <summary>How to reach a service that speaks the Responses API of OpenAI.</summary>
/// <param name="Key">Asked for before each question, for a sign-in is renewed now and then.</param>
internal sealed record ResponsesPlace(string Who, string Address, Func<CancellationToken, Task<string>> Key)
{
    /// <summary>With the ChatGPT plan of the person, where fewer things are allowed and the tools have to be in a group.</summary>
    public bool Plan { get; init; }
    /// <summary>How much it thinks. Null for what the model does by itself.</summary>
    public string? Effort { get; init; }
    public bool Fast { get; init; }
}

/// <summary>ChatGPT and Grok. The service keeps nothing of the conversation.</summary>
internal sealed class Responses(ResponsesPlace place, string model, Brief brief) : Past
{
    private const string Group = "vibecast";

    protected override JsonObject Said(string words, byte[]? sound) => new()
    {
        ["role"] = "user",
        ["content"] = sound is null ? words : new JsonArray(new JsonObject { ["type"] = "input_text", ["text"] = words }, new JsonObject { ["type"] = "input_audio", ["audio_url"] = "data:audio/wav;base64," + Convert.ToBase64String(sound) }),
    };
    protected override JsonObject Shown(string words, IReadOnlyList<Picture> pictures) => new()
    {
        ["role"] = "user",
        ["content"] = new JsonArray([.. pictures.SelectMany(p => new JsonNode[] { new JsonObject { ["type"] = "input_text", ["text"] = p.Label }, new JsonObject { ["type"] = "input_image", ["image_url"] = "data:image/jpeg;base64," + Convert.ToBase64String(p.Jpeg) } }), new JsonObject { ["type"] = "input_text", ["text"] = words }]),
    };
    protected override JsonObject Came(Result r) => new() { ["type"] = "function_call_output", ["call_id"] = r.Id, ["output"] = r.Wrong ? $"Error: {r.Text}" : r.Text };

    /// <summary>Null when there are none: a group without a tool in it is refused, and the whole question with it.</summary>
    private JsonArray? Tools()
    {
        var own = new JsonArray([.. brief.Tools.Select(t => (JsonNode)new JsonObject { ["type"] = "function", ["name"] = t.Name, ["description"] = t.About, ["parameters"] = t.Shape.DeepClone(), ["strict"] = false })]);
        var all = place.Plan && own.Count > 0 ? new JsonArray(new JsonObject { ["type"] = "namespace", ["name"] = Group, ["description"] = "What there is to watch and play in VibeCast.", ["tools"] = own }) : own;
        if (brief.Internet) all.Add(new JsonObject { ["type"] = "web_search" });
        return all.Count > 0 ? all : null;
    }

    public override async IAsyncEnumerable<Bit> Answer([EnumeratorCancellation] CancellationToken ct)
    {
        var body = new JsonObject { ["model"] = model, ["instructions"] = brief.Text, ["input"] = Copy(), ["store"] = false, ["stream"] = true };
        if (Tools() is { } tools) body["tools"] = tools;
        if (place.Effort is { } effort) body["reasoning"] = new JsonObject { ["effort"] = effort };
        if (place.Fast && !_slow) body["service_tier"] = "fast";
        var key = await place.Key(ct);
        IAsyncEnumerable<JsonObject> Ask() => Wire.Stream($"{place.Address}/responses", body, h => h.Authorization = new("Bearer", key), Wrong, ct);
        var (done, wants, items) = (false, new List<Wants>(), new List<JsonObject>());
        await foreach (var e in Quickly(body, Ask, ct))
            switch (e.Text("type"))
            {
                case "response.output_text.delta" when e.Text("delta") is { } text: yield return new Said(text); break;
                case "response.refusal.done": throw new Trouble($"{place.Who} can't help with that one. Try to say it another way.");
                case "response.output_item.added" when e["item"].Text("type") == "web_search_call": yield return new Browses(""); break;
                case "response.output_item.done" when e["item"] is JsonObject item:
                    items.Add((JsonObject)item.DeepClone());
                    if (item.Text("type") == "web_search_call" && item["action"].Text("query") is { Length: > 0 } words) yield return new Browses(words);
                    if (item.Text("type") != "function_call" || item.Text("call_id") is not { } id || item.Text("name") is not { } name) break;
                    // What can't be read is said back, so that it asks again.
                    wants.Add(new(id, name, Json.Object(item.Text("arguments") ?? "") ?? new JsonObject { [Toolbox.Unreadable] = true }));
                    break;
                case "response.completed": done = true; break;
                case "response.incomplete": throw new Trouble("The answer broke off. Try again, or start over.") { Note = "incomplete" };
                case "response.failed": throw Noted(e["response"]);
                case "error": throw Noted(e);
            }
        if (!done) throw new Trouble("The answer broke off. Try again.") { Note = "broke off" };
        Items.AddRange(items);
        foreach (var w in wants) yield return w;
    }

    /// <summary>Not every model and plan has the fast mode. Then it is asked again without, and so from then on.</summary>
    private async IAsyncEnumerable<JsonObject> Quickly(JsonObject body, Func<IAsyncEnumerable<JsonObject>> ask, [EnumeratorCancellation] CancellationToken ct)
    {
        if (body.ContainsKey("service_tier"))
        {
            await using var first = ask().GetAsyncEnumerator(ct);
            var any = false;
            try { any = await first.MoveNextAsync(); }
            catch (TierRefused) { _slow = true; }
            if (!_slow)
            {
                if (any) do yield return first.Current; while (await first.MoveNextAsync());
                yield break;
            }
            body.Remove("service_tier");
        }
        await foreach (var e in ask()) yield return e;
    }
    private bool _slow;
    private sealed class TierRefused() : Trouble("ChatGPT has no fast mode for this model.");

    private Trouble Noted(JsonNode? body) { var trouble = Wrong(200, body); trouble.Note = Wire.Note(200, body); return trouble; }
    private Trouble Wrong(int status, JsonNode? body)
    {
        if (status == 400 && place.Fast && !_slow && (body?["error"].Text("param") == "service_tier" || body?["error"].Text("message")?.Contains("service_tier", StringComparison.Ordinal) == true)) return new TierRefused();
        var error = body?["error"] as JsonObject ?? body as JsonObject;
        var (code, said) = (error.Text("code"), error.Text("message") ?? body.Text("detail") ?? body.Text("error"));
        return code switch
        {
            "subscription_sharing_usage_limit_exceeded" => new("Your ChatGPT plan has no usage left for VibeCast right now. See chatgpt.com/settings/usage, or choose another one in the settings.", true),
            "subscription_sharing_user_not_eligible" => new("ChatGPT doesn't allow this account to use its plan here. Choose a key or another one in the settings.", true),
            "subscription_sharing_usage_unavailable" or "subscription_sharing_user_unavailable" => new("ChatGPT can't check your plan right now. Try again in a moment."),
            "subscription_sharing_invalid_user" => new("ChatGPT wants you to sign in again. Do that in the settings.", true),
            "insufficient_quota" or "credits_exhausted" => new($"There is no credit left for {place.Who}. Add some in its account, or choose another one in the settings.", true),
            _ when status == 401 && place.Plan => new("ChatGPT wants you to sign in again. Do that in the settings.", true),
            _ when status == 200 => new($"{place.Who} has a problem right now. Try again in a moment."),
            _ => Wire.Usual(place.Who, status, said),
        };
    }
}
