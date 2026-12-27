using System.Text.Json.Nodes;
using VibeCast.Assist.Minds;
using Xunit;

namespace VibeCast.Assist;

public class MindTests
{
    private static Brief Brief(bool internet = true) => new("Be good.", Toolbox.All(["Comedy"]), internet);
    private static async Task<List<Bit>> All(IMind mind) { var all = new List<Bit>(); await foreach (var b in mind.Answer(default)) all.Add(b); return all; }
    private static string Said(List<Bit> all) => string.Concat(all.OfType<Said>().Select(s => s.Text));
    private static readonly Result Found = new("call_1", "find", "[]");

    private static readonly string[] ClaudeTurn =
    [
        """{"type":"message_start","message":{"id":"m","type":"message","role":"assistant","model":"claude-opus-5-6","content":[],"stop_reason":null,"stop_sequence":null,"usage":{"input_tokens":1,"output_tokens":1}}}""",
        """{"type":"content_block_start","index":0,"content_block":{"type":"thinking","thinking":"","signature":""}}""", """{"type":"content_block_delta","index":0,"delta":{"type":"signature_delta","signature":"sig"}}""", """{"type":"content_block_stop","index":0}""",
        """{"type":"content_block_start","index":1,"content_block":{"type":"text","text":""}}""", """{"type":"content_block_delta","index":1,"delta":{"type":"text_delta","text":"Schöne "}}""", """{"type":"content_block_delta","index":1,"delta":{"type":"text_delta","text":"Filme"}}""", """{"type":"content_block_stop","index":1}""",
        """{"type":"content_block_start","index":2,"content_block":{"type":"tool_use","id":"call_1","name":"find","input":{},"caller":{"type":"direct"}}}""", """{"type":"content_block_delta","index":2,"delta":{"type":"input_json_delta","partial_json":"{\"words\":"}}""", """{"type":"content_block_delta","index":2,"delta":{"type":"input_json_delta","partial_json":"\"x\"}"}}""", """{"type":"content_block_stop","index":2}""",
        """{"type":"message_delta","delta":{"stop_reason":"tool_use","stop_sequence":null},"usage":{"output_tokens":5}}""", """{"type":"message_stop"}""",
    ];

    [Fact]
    public async Task ClaudeSpeaksAndAsksForTools()
    {
        using var server = new Server(Server.Stream(ClaudeTurn), Server.Stream(ClaudeTurn));
        var mind = new Claude("key-1", "claude-opus-5-6", Brief(), server.Address);
        mind.Hear("hello");
        var all = await All(mind);
        Assert.Equal("Schöne Filme", Said(all));
        Assert.Equal("x", Assert.Single(all.OfType<Wants>()).Input.Text("words"));
        mind.Hear([Found]);
        await All(mind);
        var (first, second) = (server.Asked[0].Body!["messages"]!.AsArray(), server.Asked[1].Body!["messages"]!.AsArray());
        Assert.Equal(3, second.Count);
        Assert.True(JsonNode.DeepEquals(first[0], second[0])); // The past is only ever added to.
        Assert.Equal("sig", second[1]!["content"]![0].Text("signature"));
        Assert.Contains("key-1", server.Asked[0].Head);
        Assert.DoesNotContain("key-1", server.Asked[0].Body!.ToJsonString());
    }

    [Fact]
    public async Task AWrongKeySaysSo()
    {
        using var server = new Server((401, "application/json", """{"type":"error","error":{"type":"authentication_error","message":"invalid x-api-key"}}"""));
        var mind = new Claude("key-1", "claude-opus-5-6", Brief(), server.Address);
        mind.Hear("hello");
        var e = await Assert.ThrowsAsync<Trouble>(() => All(mind));
        Assert.True(e.Settings);
        Assert.DoesNotContain("key-1", e.Message);
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task ChatGptAndGrokSpeakAndAskForTools(bool plan)
    {
        var call = """{"type":"function_call","id":"f","call_id":"call_1","name":"find","arguments":"{\"words\":\"x\"}"MORE}""".Replace("MORE", plan ? ",\"namespace\":\"vibecast\"" : "");
        string[] turn =
        [
            """{"type":"response.output_text.delta","delta":"Schöne "}""", """{"type":"response.output_text.delta","delta":"Filme"}""",
            """{"type":"response.output_item.done","output_index":0,"item":{"type":"reasoning","id":"r","summary":[],"encrypted_content":"abc"}}""",
            """{"type":"response.output_item.done","output_index":1,"item":CALL}""".Replace("CALL", call),
            """{"type":"response.completed","response":{"status":"completed","output":[{"type":"reasoning","id":"r","summary":[],"encrypted_content":"abc"},CALL]}}""".Replace("CALL", call),
        ];
        using var server = new Server(Server.Stream(turn), Server.Stream(turn));
        var mind = new Responses(new("ChatGPT", server.Address, _ => Task.FromResult("key-2")) { Plan = plan }, "some-model", Brief());
        mind.Hear("hello");
        var all = await All(mind);
        Assert.Equal("Schöne Filme", Said(all));
        Assert.Equal(("call_1", "find", "x"), all.OfType<Wants>().Select(w => (w.Id, w.Name, w.Input.Text("words"))).Single());
        mind.Hear([Found]);
        await All(mind);
        var second = server.Asked[1].Body!["input"]!.AsArray();
        Assert.Contains(second, i => i.Text("type") == "reasoning" && i.Text("encrypted_content") == "abc");
        Assert.Contains(second, i => i.Text("type") == "function_call_output" && i.Text("call_id") == "call_1");
        Assert.False(server.Asked[0].Body.Flag("store"));
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task WithoutToolsNoneAreNamed(bool plan)
    {
        // A plan for Play for it has none. An empty group of them made ChatGPT refuse every one.
        string[] turn = ["""{"type":"response.output_text.delta","delta":"name | Heists"}""", """{"type":"response.completed","response":{"status":"completed","output":[]}}"""];
        using var server = new Server(Server.Stream(turn));
        var mind = new Responses(new("ChatGPT", server.Address, _ => Task.FromResult("key-2")) { Plan = plan }, "some-model", Planner.Brief);
        mind.Hear("hello");
        Assert.Equal("name | Heists", Said(await All(mind)));
        Assert.Null(server.Asked[0].Body!["tools"]);
    }

    [Fact]
    public async Task TheLogSaysWhyAndNotWhatWasAsked()
    {
        using var server = new Server((400, "application/json", """{"error":{"type":"invalid_request_error","code":"empty_array","param":"tools[0].tools","message":"No: my secret wish"}}"""));
        var mind = new Responses(new("ChatGPT", server.Address, _ => Task.FromResult("key-2")) { Plan = true }, "some-model", Brief());
        mind.Hear("my secret wish");
        var e = await Assert.ThrowsAsync<Trouble>(() => All(mind));
        Assert.Equal("status 400, invalid_request_error, empty_array, about tools[0].tools", e.Note);
    }

    [Fact]
    public async Task GeminiSpeaksAndAsksForTools()
    {
        string[] turn =
        [
            """{"event_type":"interaction.created","interaction":{"id":"v1"}}""",
            """{"event_type":"step.start","index":0,"step":{"type":"thought"}}""", """{"event_type":"step.delta","index":0,"delta":{"type":"thought_signature","signature":"sig"}}""", """{"event_type":"step.stop","index":0}""",
            """{"event_type":"step.start","index":1,"step":{"type":"model_output"}}""", """{"event_type":"step.delta","index":1,"delta":{"type":"text","text":"Schöne "}}""", """{"event_type":"step.delta","index":1,"delta":{"type":"text","text":"Filme"}}""", """{"event_type":"step.stop","index":1}""",
            """{"event_type":"step.start","index":2,"step":{"type":"function_call","id":"call_1","name":"find","arguments":{}}}""", """{"event_type":"step.delta","index":2,"delta":{"type":"arguments_delta","arguments":"{\"words\":"}}""", """{"event_type":"step.delta","index":2,"delta":{"type":"arguments_delta","arguments":"\"x\"}"}}""", """{"event_type":"step.stop","index":2}""",
            """{"event_type":"interaction.completed","interaction":{"id":"v1","status":"requires_action"}}""",
        ];
        using var server = new Server(Server.Stream(turn), Server.Stream(turn));
        var mind = new Gemini("key-3", "gemini-helium", Brief(), server.Address);
        mind.Hear("hello");
        var all = await All(mind);
        Assert.Equal("Schöne Filme", Said(all));
        Assert.Equal("x", Assert.Single(all.OfType<Wants>()).Input.Text("words"));
        mind.Hear([Found]);
        await All(mind);
        var second = server.Asked[1].Body!["input"]!.AsArray();
        Assert.Equal(5, second.Count);
        Assert.Equal("sig", second[1].Text("signature"));
        Assert.DoesNotContain("key-3", server.Asked[0].Head.Split("\r\n")[0]); // In a header, never in the address.
    }

    [Fact]
    public async Task WithoutTheInternetNobodyIsGivenIt()
    {
        using var server = new Server(Server.Stream(ClaudeTurn));
        var mind = new Claude("k", "claude-opus-5-6", Brief(false), server.Address);
        mind.Hear("hello");
        await All(mind);
        Assert.DoesNotContain("web_search", server.Asked[0].Body!["tools"]!.ToJsonString());
    }

    [Fact]
    public void ARecordingGoesToThoseWhoTakeIt()
    {
        byte[] sound = [1, 2, 3];
        var gemini = new Gemini("k", "gemini-helium", Brief());
        gemini.Hear("words", sound);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""[{"type":"text","text":"words"},{"type":"audio","data":"AQID","mime_type":"audio/wav"}]"""), gemini.Items[0]["content"]));
        var gpt = new Responses(new("ChatGPT", "http://127.0.0.1:1", _ => Task.FromResult("k")), "gpt-6.3-astra", Brief());
        gpt.Hear("words", sound);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""[{"type":"input_text","text":"words"},{"type":"input_audio","audio_url":"data:audio/wav;base64,AQID"}]"""), gpt.Items[0]["content"]));
        gemini.Hear("much", new byte[9_000_000]); // More than they take. The words go alone.
        Assert.Equal("much", gemini.Items[1].Text("content"));
    }

    [Fact]
    public async Task PicturesGoAlongAsEachServiceWantsThem()
    {
        IReadOnlyList<Picture> one = [new("At 0:01:00", [1, 2, 3])];
        var gemini = new Gemini("k", "gemini-helium", Brief());
        gemini.Hear("words", one);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""[{"type":"text","text":"At 0:01:00"},{"type":"image","data":"AQID","mime_type":"image/jpeg"},{"type":"text","text":"words"}]"""), gemini.Items[0]["content"]));
        var gpt = new Responses(new("ChatGPT", "http://127.0.0.1:1", _ => Task.FromResult("k")), "gpt-6.3-astra", Brief());
        gpt.Hear("words", one);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""[{"type":"input_text","text":"At 0:01:00"},{"type":"input_image","image_url":"data:image/jpeg;base64,AQID"},{"type":"input_text","text":"words"}]"""), gpt.Items[0]["content"]));
        // Those of a tool come after its result.
        gpt.Hear([Found with { Pictures = one }]);
        Assert.Equal("user", gpt.Items[^1].Text("role"));
        using var server = new Server(Server.Stream(ClaudeTurn), Server.Stream(ClaudeTurn));
        var claude = new Claude("k", "claude-opus-5-6", Brief(false), server.Address);
        claude.Hear("words", one);
        await All(claude);
        var sent = server.Asked[0].Body!["messages"]![0]!["content"]!.AsArray();
        Assert.Equal(["text", "image", "text"], sent.Select(c => c!["type"]!.GetValue<string>()));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"type":"base64","data":"AQID","media_type":"image/jpeg"}"""), sent[1]!["source"]));
        claude.Hear([Found with { Pictures = one }]);
        await All(claude);
        Assert.Equal(["tool_result", "text", "image"], server.Asked[1].Body!["messages"]!.AsArray()[^1]!["content"]!.AsArray().Select(c => c!["type"]!.GetValue<string>()));
    }

    [Fact]
    public void AnAnswerThatWasStoppedIsForgotten()
    {
        var mind = new Gemini("k", "gemini-helium", Brief());
        mind.Hear("one");
        mind.Hear("two");
        mind.Hear([Found]);
        mind.Back();
        mind.Back();
        Assert.Single(mind.Items);
    }

    [Fact]
    public async Task WithoutAFastModeItIsAskedAgainWithoutIt()
    {
        string[] turn = ["""{"type":"response.output_text.delta","delta":"Yes"}""", """{"type":"response.completed","response":{"status":"completed","output":[]}}"""];
        using var server = new Server((400, "application/json", """{"error":{"message":"Unsupported value","param":"service_tier","code":"subscription_sharing_unsupported_capability"}}"""), Server.Stream(turn), Server.Stream(turn));
        var mind = new Responses(new("ChatGPT", server.Address, _ => Task.FromResult("k")) { Fast = true }, "some-model", Brief());
        mind.Hear("hello");
        Assert.Equal("Yes", Said(await All(mind)));
        mind.Hear("again");
        Assert.Equal("Yes", Said(await All(mind)));
        Assert.Equal(["fast", null, null], server.Asked.Select(a => a.Body.Text("service_tier")));
    }
}
