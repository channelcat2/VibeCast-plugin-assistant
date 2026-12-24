using System.Text.Json;
using System.Text.Json.Nodes;

namespace VibeCast.Assist;

/// <summary>What comes out of a mind while it answers.</summary>
internal abstract record Bit;
/// <summary>A piece of the answer.</summary>
internal sealed record Said(string Text) : Bit;
/// <summary>It looks something up on the internet.</summary>
internal sealed record Browses(string Words) : Bit;
/// <summary>It wants something of VibeCast. Complete, and its input is an object.</summary>
internal sealed record Wants(string Id, string Name, JsonObject Input) : Bit;
/// <summary>A sentence for the person that is not part of the answer.</summary>
internal sealed record Notes(string Text) : Bit;

/// <summary>What came of something it wanted.</summary>
internal sealed record Result(string Id, string Name, string Text, bool Wrong = false);

/// <summary>Something that goes wrong in a way the person can do something about, in words for the screen.</summary>
internal sealed class Trouble(string say, bool settings = false) : Exception(say)
{
    /// <summary>It is put right in the settings.</summary>
    public bool Settings { get; } = settings;
}

/// <summary>One thing the assistant can do in VibeCast. Shape is the JSON schema of its input.</summary>
internal sealed record Tool(string Name, string About, JsonObject Shape);

/// <summary>What a mind is told before anything else, the same for the whole of a conversation.</summary>
internal sealed record Brief(string Text, IReadOnlyList<Tool> Tools, bool Internet);

/// <summary>
/// One of those who can answer, in one conversation. It keeps what was said in the form its service wants it, and only ever adds to that: some
/// services refuse a conversation whose past was changed. A question that was not answered to the end is taken back with <see cref="Back"/>.
/// </summary>
internal interface IMind
{
    /// <summary>Forgets the last question and everything after it, as if it had not been asked.</summary>
    void Back();
    /// <param name="sound">What was said, as a WAV file, for one that takes it. The words then say what this PC understood of it.</param>
    void Hear(string words, byte[]? sound = null);
    void Hear(IReadOnlyList<Result> results);
    /// <summary>Asks once. What it wants is done by whoever asks, who then lets it hear the results and asks again.</summary>
    IAsyncEnumerable<Bit> Answer(CancellationToken ct);
    /// <summary>The service cut its turn in the middle, and goes on when it is asked again with nothing new.</summary>
    bool Unfinished { get; }
}

/// <summary>One that runs its own tools through <see cref="Tools"/>, instead of asking for them.</summary>
internal interface IRunsTools { Func<Wants, CancellationToken, Task<Result>>? Tools { set; } }

internal static class Json
{
    public static JsonObject? Object(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        try { return JsonNode.Parse(text) as JsonObject; }
        catch (JsonException) { return null; }
    }

    public static string? Text(this JsonNode? n, string name) => n is JsonObject o && o[name] is JsonValue v && v.TryGetValue(out string? s) ? s : null;
    public static bool? Flag(this JsonNode? n, string name) => n is JsonObject o && o[name] is JsonValue v && v.TryGetValue(out bool b) ? b : null;
    public static double? Number(this JsonNode? n, string name) => n is JsonObject o && o[name] is JsonValue v && v.TryGetValue(out double d) && double.IsFinite(d) ? d : null;
}
