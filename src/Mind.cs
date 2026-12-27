using System.Text.Json;
using System.Text.Json.Nodes;

namespace VibeCast.Assist;

/// <summary>What comes out of a mind while it answers.</summary>
public abstract record Bit;
/// <summary>A piece of the answer.</summary>
public sealed record Said(string Text) : Bit;
/// <summary>It looks something up on the internet.</summary>
public sealed record Browses(string Words) : Bit;
/// <summary>It wants something of VibeCast. Complete, and its input is an object.</summary>
public sealed record Wants(string Id, string Name, JsonObject Input) : Bit;
/// <summary>A sentence for the person that is not part of the answer.</summary>
public sealed record Notes(string Text) : Bit;

/// <summary>What came of something it wanted.</summary>
public sealed record Result(string Id, string Name, string Text, bool Wrong = false)
{
    /// <summary>Titles that it named and that are nowhere to be found.</summary>
    public IReadOnlyList<string> Lost { get; init; } = [];
    /// <summary>The person sees all there is to say about it, so nothing has to follow.</summary>
    public bool Ends { get; init; }
    /// <summary>What goes along with the words, only to a mind that <see cref="IMind.Sees"/>.</summary>
    public IReadOnlyList<Picture> Pictures { get; init; } = [];
}

/// <summary>A picture of a film, as a JPEG file, with the time it is from.</summary>
public sealed record Picture(string Label, byte[] Jpeg);

/// <summary>Something that goes wrong in a way the person can do something about, in words for the screen.</summary>
public class Trouble(string say, bool settings = false) : Exception(say)
{
    /// <summary>It is put right in the settings.</summary>
    public bool Settings { get; } = settings;
    /// <summary>For the log: the number and code of the service, or what broke. Never words of anybody.</summary>
    public string Note { get; set; } = settings ? "something in the settings" : "the service";
}

/// <summary>One thing the assistant can do in VibeCast. Shape is the JSON schema of its input.</summary>
public sealed record Tool(string Name, string About, JsonObject Shape);

/// <summary>What a mind is told before anything else, the same for the whole of a conversation.</summary>
public sealed record Brief(string Text, IReadOnlyList<Tool> Tools, bool Internet);

/// <summary>
/// One of those who can answer, in one conversation. It keeps what was said in the form its service wants it, and only ever adds to that: some
/// services refuse a conversation whose past was changed. A question that was not answered to the end is taken back with <see cref="Back"/>.
/// </summary>
public interface IMind
{
    /// <summary>Forgets the last question and everything after it, as if it had not been asked.</summary>
    void Back();
    /// <param name="sound">What was said, as a WAV file, for one that takes it. The words then say what this PC understood of it.</param>
    void Hear(string words, byte[]? sound = null);
    void Hear(IReadOnlyList<Result> results);
    /// <summary>It can be sent pictures.</summary>
    bool Sees => false;
    /// <summary>The same as a question in words, with pictures. One that can't see them hears only the words.</summary>
    void Hear(string words, IReadOnlyList<Picture> pictures) => Hear(words);
    /// <summary>Asks once. What it wants is done by whoever asks, who then lets it hear the results and asks again.</summary>
    IAsyncEnumerable<Bit> Answer(CancellationToken ct);
    /// <summary>The service cut its turn in the middle, and goes on when it is asked again with nothing new.</summary>
    bool Unfinished { get; }
}

/// <summary>One that runs its own tools through <see cref="Tools"/>, instead of asking for them.</summary>
public interface IRunsTools { Func<Wants, CancellationToken, Task<Result>>? Tools { set; } }

/// <summary>One more who can answer, brought by another plugin that requires this one. See <see cref="IAnswerers"/>.</summary>
/// <param name="Id">Under which the choice is kept. Begins with the id of the plugin.</param>
/// <param name="Said">Its name in a sentence.</param>
/// <param name="Ready">It can be asked now. Read often, so it has to know at once.</param>
/// <param name="Options">Its lines in the settings, such as a sign-in.</param>
/// <param name="Begin">A new conversation with the model that was chosen. Called away from the interface thread. One that is IDisposable is told when it is over.</param>
public sealed record Answerer(string Id, string Name, string Said, string About, (string Id, string Name)[] Models, Func<bool> Ready, Func<string, IEnumerable<Option>> Options, Func<Brief, string, IMind> Begin)
{
    /// <summary>What it writes before it uses a tool does not arrive. Its words then come with the first row, in "say" of the tool "show".</summary>
    public bool SaysAlong { get; init; }
}

/// <summary>What the assistant provides to plugins that require it.</summary>
public interface IAnswerers { void Add(Answerer a); }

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
