using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Helpers;
using Anthropic.Models.Beta.Messages;

namespace VibeCast.Assist.Minds;

/// <summary>Claude, through the library of Anthropic, with a key of the person.</summary>
internal sealed class Claude : IMind
{
    public const string First = "claude-opus-5-6";
    private readonly AnthropicClient _client;
    private readonly string _model;
    private readonly Effort _effort;
    private readonly List<BetaToolUnion> _tools = [];
    private readonly List<BetaTextBlockParam> _system;
    private readonly List<BetaMessageParam> _past = [];

    public Claude(string key, string model, Brief brief, string? address = null, string effort = "low")
    {
        _effort = effort == "medium" ? Effort.Medium : Effort.Low;
        _client = new AnthropicClient { ApiKey = key, MaxRetries = 1 };
        if (address is not null) _client = new AnthropicClient { ApiKey = key, MaxRetries = 0, BaseUrl = address };
        _model = model;
        _system = [new() { Text = brief.Text }];
        foreach (var t in brief.Tools)
            _tools.Add(new BetaTool
            {
                Name = t.Name, Description = t.About, EagerInputStreaming = true,
                InputSchema = new()
                {
                    Properties = ((JsonObject)t.Shape["properties"]!).ToDictionary(p => p.Key, p => JsonSerializer.SerializeToElement(p.Value)),
                    Required = [.. ((JsonArray?)t.Shape["required"] ?? []).Select(r => (string)r!)],
                },
            });
        if (brief.Internet) _tools.Add(new BetaToolUnion(new BetaWebSearchTool20260318 { MaxUses = 4 }));
    }

    // Where the last question begins, and the results that waited for it then.
    private int _from;
    private List<BetaContentBlockParam> _before = [];
    public void Back()
    {
        _past.RemoveRange(_from, _past.Count - _from);
        (_waiting, Unfinished) = ([.. _before], false);
    }
    public bool Unfinished { get; private set; }

    public void Hear(string words, byte[]? sound = null)
    {
        (_from, _before) = (_past.Count, [.. _waiting]);
        // Results that waited for this go into the same message, before the words.
        List<BetaContentBlockParam> says = [.. _waiting, new BetaTextBlockParam { Text = words }];
        _waiting.Clear();
        _past.Add(new BetaUserMessageParam { Content = says });
    }

    public bool Sees => true;
    public void Hear(string words, IReadOnlyList<Picture> pictures)
    {
        (_from, _before) = (_past.Count, [.. _waiting]);
        _past.Add(new BetaUserMessageParam { Content = (List<BetaContentBlockParam>)[.. _waiting, .. Shown(pictures), new BetaTextBlockParam { Text = words }] });
        _waiting.Clear();
    }
    private static IEnumerable<BetaContentBlockParam> Shown(IReadOnlyList<Picture> pictures)
    {
        foreach (var p in pictures)
        {
            yield return new BetaTextBlockParam { Text = p.Label };
            yield return new BetaImageBlockParam { Source = new BetaBase64ImageSource { Data = Convert.ToBase64String(p.Jpeg), MediaType = MediaType.ImageJpeg } };
        }
    }

    private List<BetaContentBlockParam> _waiting = [];
    public void Hear(IReadOnlyList<Result> results)
    {
        foreach (var r in results) _waiting.Add(new BetaToolResultBlockParam { ToolUseID = r.Id, Content = r.Text, IsError = r.Wrong });
        // Results come first in a message, and the pictures after all of them.
        foreach (var r in results) _waiting.AddRange(Shown(r.Pictures));
    }

    public async IAsyncEnumerable<Bit> Answer([EnumeratorCancellation] CancellationToken ct)
    {
        if (_waiting.Count > 0) { _past.Add(new BetaUserMessageParam { Content = new List<BetaContentBlockParam>(_waiting) }); _waiting.Clear(); }
        Unfinished = false;
        var small = _model.Contains("haiku", StringComparison.Ordinal);
        var ask = new MessageCreateParams
        {
            Model = _model, MaxTokens = 16000, System = _system, Tools = _tools, Messages = [.. _past],
            Thinking = new BetaThinkingConfigAdaptive(), OutputConfig = new() { Effort = _effort },
            CacheControl = new BetaCacheControlEphemeral(),
        };
        // A question that the model declines is answered by another one of theirs in the same request, where there is one.
        if (!small) ask = ask with { Fallbacks = new Default(), Betas = ["server-side-fallback-2026-07-01"] };

        var whole = new BetaMessageContentAggregator();
        await using var pieces = _client.Beta.Messages.CreateStreaming(ask, ct).CollectAsync(whole).GetAsyncEnumerator(ct);
        while (true)
        {
            try { if (!await pieces.MoveNextAsync()) break; }
            catch (AnthropicApiException e) { throw Wrong(e); }
            catch (Exception e) when (!ct.IsCancellationRequested && e is AnthropicIOException or System.Net.Http.HttpRequestException or System.IO.IOException or TaskCanceledException) { throw new Trouble("Claude can't be reached right now. Check the internet connection and try again.") { Note = $"no connection, {e.GetType().Name}" }; }
            if (pieces.Current.TryPickContentBlockDelta(out var delta) && delta.Delta.TryPickText(out var text)) yield return new Said(text.Text);
            else if (pieces.Current.TryPickContentBlockStart(out var start) && start.ContentBlock.TryPickBetaServerToolUse(out _)) yield return new Browses("");
        }

        var message = whole.Message();
        var why = message.StopReason?.Raw();
        if (why == "refusal") throw new Trouble("Claude can't help with that one. Try to say it another way.");
        if (why is "max_tokens" or "schema_enforcement_failed" or "model_context_window_exceeded") throw new Trouble("The answer broke off. Try again, or start over.");
        _past.Add(new BetaAssistantMessageParam { Content = message.Content.Select(b => new BetaContentBlockParam(b.Json)).ToList() });
        Unfinished = why == "pause_turn";
        if (why != "tool_use") yield break;
        foreach (var block in message.Content)
            if (block.TryPickToolUse(out var use))
                yield return new Wants(use.ID, use.Name, (JsonObject)JsonSerializer.SerializeToNode(use.Input)!);
    }

    private static Trouble Wrong(AnthropicApiException e) { var trouble = Told(e); trouble.Note = $"status {(int)e.StatusCode}"; return trouble; }
    private static Trouble Told(AnthropicApiException e)
    {
        var said = e.Message;
        if (said.Contains("credit balance", StringComparison.OrdinalIgnoreCase)) return new("There is no credit left for Claude. Add some at platform.claude.com, or choose another one in the settings.", true);
        if (said.Contains("retention", StringComparison.OrdinalIgnoreCase)) return new("Your Claude organization keeps no data, and this model needs that. Choose another model in the settings.", true);
        return Wire.Usual("Claude", (int)e.StatusCode, said);
    }

    /// <summary>Whether the key works, without a question that costs anything. Says what is wrong, or null.</summary>
    public static async Task<string?> Try(string key, CancellationToken ct)
    {
        try { await new AnthropicClient { ApiKey = key, MaxRetries = 0 }.Models.List(cancellationToken: ct); return null; }
        catch (AnthropicApiException e) { return Wrong(e).Message; }
        catch (Exception e) when (e is AnthropicIOException or System.Net.Http.HttpRequestException or TaskCanceledException) { return "Claude can't be reached right now. Check the internet connection."; }
    }
}
