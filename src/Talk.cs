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
        if (mind is IRunsTools own) own.Tools = OnPage;
        tools.Says += t => { if (_said) return; _said = true; _words.Append(t); First(); Says?.Invoke(t); };
    }

    public bool Busy => _stop is not null;
    private long _began;
    /// <summary>Milliseconds until the first words or cards of the last answer.</summary>
    public long Waited { get; private set; }
    private void First() { if (Waited == 0) Waited = Math.Max(1, Environment.TickCount64 - _began); }
    /// <summary>Where the time of the last answer went, for the log. Has no words of anybody.</summary>
    public string Steps => string.Join("; ", _steps);
    private readonly List<string> _steps = [];
    /// <summary>How often it was asked for the last answer.</summary>
    public int Turns { get; private set; }
    /// <summary>How many letters it has been told so far. All of them go along with every question.</summary>
    public int Size { get; private set; }
    public bool Looked => _tools.Looked;
    public event Action<string>? Says;
    /// <summary>What it is doing, for the line beside it. Null when it only thinks.</summary>
    public event Action<string?>? Doing;
    public event Action<Trouble?>? Ended;

    public void Stop() => _stop?.Cancel();
    /// <summary>The conversation is over.</summary>
    public void Close() { Stop(); (_mind as IDisposable)?.Dispose(); }

    /// <summary>The words of the person, and with <paramref name="around"/> what goes along with them, such as the time of day.</summary>
    public async Task Ask(string words, string around, byte[]? sound = null)
    {
        Stop();
        var stop = _stop = new CancellationTokenSource();
        (_began, Waited) = (Environment.TickCount64, 0);
        Trouble? trouble = null;
        // One that was stopped has to be out of the conversation before the next one begins.
        while (_running is { } before) await before;
        if (stop.IsCancellationRequested) { if (_stop == stop) { _stop = null; Ended?.Invoke(null); } return; }
        var ended = new TaskCompletionSource();
        _running = ended.Task;
        var asked = sound is null ? words : $"(They said this aloud. The recording is attached, and is what counts. This PC understood: “{words}”, which may be wrong.)";
        _mind.Hear(around.Length > 0 ? $"{around}\n\n{asked}" : asked, sound);
        Size += around.Length + asked.Length;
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
        _said = false;
        _words.Clear();
        _steps.Clear();
        for (var round = 0; round < Rounds; round++)
        {
            var (wants, said) = (new List<Wants>(), false);
            Turns = round + 1;
            var (from, sign) = (Environment.TickCount64, 0L);
            await foreach (var bit in Aside(ct))
            {
                ct.ThrowIfCancellationRequested();
                if (sign == 0) sign = Environment.TickCount64;
                switch (bit)
                {
                    case Said s: said |= !string.IsNullOrWhiteSpace(s.Text); _said |= said; _words.Append(s.Text); First(); Says?.Invoke(s.Text); break;
                    case Browses b: Doing?.Invoke(b.Words.Length > 0 ? $"Searching the internet for “{b.Words}”" : "Searching the internet"); break;
                    case Notes n: Doing?.Invoke(n.Text); break;
                    case Wants w: wants.Add(w); break;
                }
            }
            var thought = Environment.TickCount64;
            _steps.Add($"{(sign > 0 ? sign : thought) - from} ms to the first sign, {thought - from} ms in all");
            if (wants.Count == 0)
            {
                if (_mind.Unfinished) continue;
                _said = false;
                if (round == 0 && string.IsNullOrWhiteSpace(_words.ToString())) throw new Trouble("There was no answer. Try to say it another way.") { Note = "an empty answer" };
                return;
            }
            // All at once: each waits for something else.
            var results = await Task.WhenAll(wants.Select(w => Do(w, ct)));
            ct.ThrowIfCancellationRequested();
            _steps[^1] += $", then {string.Join(" and ", wants.Select(w => Toolbox.Known(w.Name)).Distinct())} for {Environment.TickCount64 - thought} ms";
            _mind.Hear(results);
            Size += results.Sum(r => r.Text.Length);
            // When all is said and shown there is nothing left to answer. It hears that along with the next question.
            // Unless it praised something that isn't there: then it has to say so.
            var told = Wording.Bare(_words.ToString());
            if ((_said || wants.Any(w => w.Name is Toolbox.Open or Toolbox.Go or Toolbox.Hunt or Toolbox.Undo or Toolbox.PopNow)) && wants.Zip(results).All(b => b.First.Name is Toolbox.Show or Toolbox.Open or Toolbox.Go || b.Second.Ends) && results.All(r => !r.Wrong && !r.Lost.Any(l => told.Contains(Wording.Bare(l), StringComparison.Ordinal)))) { _said = false; return; }
            Doing?.Invoke(null);
        }
        _said = false;
        throw new Trouble("This took too many steps. Try to ask for something simpler.");
    }
    private bool _said;
    private readonly System.Text.StringBuilder _words = new();

    /// <summary>The answer, worked on away from the page: putting a question together and the first use of a library take long enough to see.</summary>
    private async IAsyncEnumerable<Bit> Aside([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var bits = System.Threading.Channels.Channel.CreateUnbounded<Bit>();
        var works = Task.Run(async () =>
        {
            Exception? wrong = null;
            using var quiet = CancellationTokenSource.CreateLinkedTokenSource(ct);
            quiet.CancelAfter(Silence);
            try { await foreach (var bit in _mind.Answer(quiet.Token)) { quiet.CancelAfter(Silence); bits.Writer.TryWrite(bit); } }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { wrong = new Trouble("There was no answer for a while. Try again."); }
            catch (Exception e) { wrong = e; }
            bits.Writer.Complete(wrong); // Thrown where the answer is read.
        }, CancellationToken.None);
        // The mind has to have stopped before anybody tells it something else.
        try { await foreach (var bit in bits.Reader.ReadAllAsync(CancellationToken.None)) yield return bit; }
        finally { await works; }
    }

    /// <summary>So long nothing at all may come. A hard question can take most of a minute.</summary>
    internal TimeSpan Silence { get; init; } = TimeSpan.FromSeconds(75);
    /// <summary>What takes too long is left out, and the one who answers goes on without it.</summary>
    internal TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(20);
    private async Task<Result> Soon(Task<Result> done, Wants w, CancellationToken ct)
    {
        try { return await done.WaitAsync(Patience, ct); }
        catch (TimeoutException) { return new(w.Id, w.Name, "This took too long. Go on without it.", true); }
    }

    /// <summary>For a mind that asks from a thread of its own: tools belong to the interface thread.</summary>
    private Task<Result> OnPage(Wants w, CancellationToken ct)
    {
        if (_page is null) return Do(w, ct);
        var done = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        _page.Post(async _ => { try { done.SetResult(await Do(w, ct)); } catch (Exception e) { done.SetException(e); } }, null);
        return done.Task;
    }
    private readonly SynchronizationContext? _page = SynchronizationContext.Current;

    private Task<Result> Do(Wants w, CancellationToken ct)
    {
        Doing?.Invoke(Toolbox.Doing(w));
        return Soon(_tools.Run(w, ct), w, ct);
    }
}
