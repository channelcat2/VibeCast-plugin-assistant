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
    public void Hear(string words) { _from = Items.Count; Items.Add(Said(words)); }
    public void Hear(IReadOnlyList<Result> results) => Items.AddRange(results.Select(Came));

    protected abstract JsonObject Said(string words);
    protected abstract JsonObject Came(Result r);
    public abstract IAsyncEnumerable<Bit> Answer(CancellationToken ct);
    protected JsonArray Copy() => new([.. Items.Select(i => i.DeepClone())]);
}
