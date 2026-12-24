namespace VibeCast.Assist;

/// <summary>
/// One conversation: hands what was said to the one who answers, does what that asks for, and tells the page what comes. Everything here happens on
/// the interface thread, but nothing on it takes long.
/// </summary>
internal sealed class Talk
{
    /// <summary>So often it may ask for things before it has to come to an end.</summary>
    private const int Rounds = 12;
    private readonly IMind _mind;
    private readonly Toolbox _tools;
    private CancellationTokenSource? _stop;

    public Talk(IMind mind, Toolbox tools)
    {
        (_mind, _tools) = (mind, tools);
        if (mind is IRunsTools own) own.Tools = Do;
    }

    public bool Busy => _stop is not null;
    public event Action<string>? Says;
    /// <summary>What it is doing, for the line beside it. Null when it only thinks.</summary>
    public event Action<string?>? Doing;
    public event Action<Trouble?>? Ended;

    public void Stop() => _stop?.Cancel();

    /// <summary>The words of the person, and with <paramref name="around"/> what goes along with them, such as the time of day.</summary>
    public async Task Ask(string words, string around, byte[]? sound = null)
    {
        Stop();
        var stop = _stop = new CancellationTokenSource();
        Trouble? trouble = null;
        // One that was stopped has to be out of the conversation before the next one begins.
        while (_running is { } before) await before;
        if (stop.IsCancellationRequested) { if (_stop == stop) { _stop = null; Ended?.Invoke(null); } return; }
        var ended = new TaskCompletionSource();
        _running = ended.Task;
        var asked = sound is null ? words : $"(They said this aloud. The recording is attached, and is what counts. This PC understood: “{words}”, which may be wrong.)";
        _mind.Hear(around.Length > 0 ? $"{around}\n\n{asked}" : asked, sound);
        try { await Answer(stop.Token); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { _mind.Back(); }
        catch (Trouble e) { _mind.Back(); trouble = e; }
        finally { _running = null; ended.SetResult(); }
        if (_stop != stop) return; // Another question is on already, and the page shows that.
        _stop = null;
        Ended?.Invoke(trouble);
    }
    private Task? _running;

    private async Task Answer(CancellationToken ct)
    {
        for (var round = 0; round < Rounds; round++)
        {
            var (wants, said) = (new List<Wants>(), false);
            await foreach (var bit in _mind.Answer(ct))
            {
                ct.ThrowIfCancellationRequested();
                switch (bit)
                {
                    case Said s: said |= !string.IsNullOrWhiteSpace(s.Text); _said |= said; Says?.Invoke(s.Text); break;
                    case Browses b: Doing?.Invoke(b.Words.Length > 0 ? $"Searching the internet for “{b.Words}”" : "Searching the internet"); break;
                    case Notes n: Doing?.Invoke(n.Text); break;
                    case Wants w: wants.Add(w); break;
                }
            }
            if (wants.Count == 0) { if (_mind.Unfinished) continue; _said = false; return; }
            // All at once: each waits for something else.
            var results = await Task.WhenAll(wants.Select(w => Do(w, ct)));
            ct.ThrowIfCancellationRequested();
            _mind.Hear(results);
            // When all is said and shown there is nothing left to answer. It hears that along with the next question.
            if (_said && wants.All(w => w.Name is Toolbox.Show or Toolbox.Open) && results.All(r => !r.Wrong)) { _said = false; return; }
            Doing?.Invoke(null);
        }
        _said = false;
        throw new Trouble("This took too many steps. Try to ask for something simpler.");
    }
    private bool _said;

    /// <summary>What takes too long is left out, and the one who answers goes on without it.</summary>
    internal TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(20);
    private async Task<Result> Soon(Task<Result> done, Wants w, CancellationToken ct)
    {
        try { return await done.WaitAsync(Patience, ct); }
        catch (TimeoutException) { return new(w.Id, w.Name, "This took too long. Go on without it.", true); }
    }

    private Task<Result> Do(Wants w, CancellationToken ct)
    {
        Doing?.Invoke(Toolbox.Doing(w));
        return Soon(_tools.Run(w, ct), w, ct);
    }
}
