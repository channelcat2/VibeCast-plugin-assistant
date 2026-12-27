using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;

namespace VibeCast.Assist.Minds;

/// <summary>A conversation as a list of items in JSON, as the services other than Claude want it.</summary>
internal abstract class Past : IMind
{
    protected internal readonly List<JsonObject> Items = [];
    private int _from;
    public bool Unfinished => false;

    /// <summary>What was heard of results before the question stays, for what asked for them stays too.</summary>
    public void Back() => Items.RemoveRange(_from, Items.Count - _from);
    public void Hear(string words, byte[]? sound = null)
    {
        _from = Items.Count;
        // All of the conversation goes along each time, and the services take only so much at once.
        if (sound is not null && (_heard += sound.Length) > MostSound) sound = null;
        Items.Add(Said(words, sound));
    }
    private const int MostSound = 8_000_000;
    private int _heard;
    public void Hear(IReadOnlyList<Result> results)
    {
        Items.AddRange(results.Select(Came));
        // After all results, for not every service takes pictures inside of one.
        foreach (var r in results) if (r.Pictures.Count > 0) Items.Add(Shown($"(What {r.Name} brought.)", r.Pictures));
    }
    public bool Sees => true;
    public void Hear(string words, IReadOnlyList<Picture> pictures)
    {
        _from = Items.Count;
        Items.Add(pictures.Count == 0 ? Said(words, null) : Shown(words, pictures));
    }
    protected abstract JsonObject Shown(string words, IReadOnlyList<Picture> pictures);

    protected abstract JsonObject Said(string words, byte[]? sound);
    protected abstract JsonObject Came(Result r);
    public abstract IAsyncEnumerable<Bit> Answer(CancellationToken ct);
    protected JsonArray Copy() => new([.. Items.Select(i => i.DeepClone())]);
}
