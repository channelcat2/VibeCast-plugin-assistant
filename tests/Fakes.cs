using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using VibeCast.Core;

namespace VibeCast.Assist;

internal sealed class FakeGuide : IGuide
{
    public static Pick Film(int n) => new($"film:{n}", PickKind.Film, $"Film {n}") { Year = 2000 + n, SeenDays = 3, Progress = 0.4 };
    public List<string> Asked { get; } = [];
    public bool Idle { get; set; }
    public bool Series { get; set; }
    /// <summary>What is found is in the library.</summary>
    public bool Own { get; set; }
    public bool Live { get; set; }
    /// <summary>An ad is on.</summary>
    public bool Stands { get; set; }
    /// <summary>It is further on at each look.</summary>
    public bool Runs { get; set; }
    private int _looks;
    public string Shows { get; set; } = "Secret title";
    /// <summary>So often it does not go where it should.</summary>
    public int Refuses { get; set; }
    public Exception? Fails { get; set; }
    public TaskCompletionSource<IReadOnlyList<Pick>>? Hangs { get; set; }
    public Task<IReadOnlyList<Pick>> Find(string words, PickKind? kind, int most, CancellationToken ct = default)
    {
        Asked.Add($"find {words} {kind} {most}");
        if (Fails is not null) throw Fails;
        return Hangs?.Task ?? Task.FromResult<IReadOnlyList<Pick>>([Film(1) with { Kind = Series ? PickKind.Series : PickKind.Film, Plays = Reads is not null && !Elsewhere, Mine = Own }, Film(2)]);
    }
    public Task<IReadOnlyList<Pick>> Videos(VideoWish wish, CancellationToken ct = default)
    {
        Asked.Add($"videos {wish.Words} {wish.Order} {wish.Length} {wish.Since} {wish.Live} {wish.Sharp} {wish.Most}");
        return Task.FromResult<IReadOnlyList<Pick>>([new("video:1", PickKind.Video, "Black holes") { Detail = "Somebody · 2M views · 3 days ago", About = "What we know", Minutes = 42, Plays = true }]);
    }
    public Task<IReadOnlyList<Pick>> Suggest(PickWish wish, CancellationToken ct = default) { Asked.Add($"suggest {wish.Kind} {wish.Genre} {wish.Light} {wish.MostMinutes}"); return Task.FromResult<IReadOnlyList<Pick>>([Film(3)]); }
    public IReadOnlyList<string> Genres => ["Comedy", "Drama"];
    public Task<IReadOnlyList<Pick>> Seen(int most, CancellationToken ct = default) { Asked.Add("seen"); return Task.FromResult<IReadOnlyList<Pick>>([Film(4)]); }
    public Task<IReadOnlyList<Pick>> Seen(SeenWish wish, CancellationToken ct = default)
    {
        Asked.Add($"seen {wish.Words} {wish.Where} {wish.Kind} {wish.Since} {wish.Until} {wish.Most}");
        return Task.FromResult<IReadOnlyList<Pick>>(wish.Where == "Hulu" ? [] : [Film(4)]);
    }
    public Task<IReadOnlyList<Pick>> Started(int most, CancellationToken ct = default) { Asked.Add("started"); return Task.FromResult<IReadOnlyList<Pick>>([Film(5)]); }
    public Task<ScreenNow> Now() { Asked.Add("now"); return Task.FromResult(new ScreenNow("Plex", Shows, "About", !Idle, Stands ? TimeSpan.Zero : TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(Runs ? _looks++ : 0), Live ? TimeSpan.Zero : TimeSpan.FromMinutes(90))); }
    public ScreenStory Tale { get; set; } = ScreenStory.None;
    public Task<ScreenStory> Story(CancellationToken ct = default) => Task.FromResult(Tale);
    public PlayerInfo? Plays { get; set; } = new() { Moves = true, Choices = [new("Quality", "Auto (480p)", ["Auto", "2160p", "480p"])], Facts = [("Picture", "854 × 480")], Chapters = [(TimeSpan.FromMinutes(40), "The storm")] };
    public Task<PlayerInfo?> Player(CancellationToken ct = default) => Task.FromResult(Plays);
    public (bool, IReadOnlyList<(TimeSpan, string)>) Words { get; set; } = (true, []);
    public async Task<(bool Whole, IReadOnlyList<(TimeSpan At, string Text)> Lines)> Script(CancellationToken ct = default) { if (Slow is { } slow) await slow; return Words; }
    public Task? Slow { get; set; }
    public Task<string?> Seek(TimeSpan at, bool plays) { Asked.Add($"seek {at} {plays}"); return Task.FromResult<string?>(Refuses-- > 0 ? "An ad may be on." : null); }
    public Task<string?> Choose(string name, string option) { Asked.Add($"choose {name} {option}"); return Task.FromResult(Plays!.Choices.Any(c => c.Name == name && c.Options.Contains(option)) ? null : "There is no such choice now."); }
    public List<Pick> Library { get; } = [];
    public Task<IReadOnlyList<Pick>> Owned(OwnedWish wish, CancellationToken ct = default) { Asked.Add($"owned {wish.Person} {wish.Genre} {wish.FromYear}"); return Task.FromResult<IReadOnlyList<Pick>>(Library); }
    public string? Downloader { get; set; } = "Reelhound";
    public Dictionary<string, DownloadOffer?> Offered { get; } = [];
    public async Task<DownloadOffer?> Offers(Pick pick, CancellationToken ct = default)
    {
        if (pick.Title == "Slow") await Task.Delay(Timeout.Infinite, ct);
        return Offered.GetValueOrDefault(pick.Id);
    }
    public Task<string?> Download(Pick pick, string option, CancellationToken ct = default) { Asked.Add($"download {pick.Id} {option}"); return Task.FromResult<string?>(null); }
    public List<DownloadNow> Coming { get; } = [];
    public Task<IReadOnlyList<DownloadNow>> Downloading(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<DownloadNow>>(Coming);
    public Dictionary<(int, int), Pick> Episodes { get; } = [];
    public Task<Pick?> Episode(Pick series, int season, int episode, CancellationToken ct = default) => Task.FromResult(Episodes.GetValueOrDefault((season, episode)));
    public bool HasQueue => false;
    public Task<string?> Open(Pick pick) => Task.FromResult<string?>(null);
    public Task<string?> Play(Pick pick) => Task.FromResult<string?>(null);
    /// <summary>Films come from a list of all there are, and are in the library too.</summary>
    public bool Elsewhere { get; set; }
    public Task<Pick> Mine(Pick pick, CancellationToken ct = default) { Asked.Add($"mine {pick.Id}"); return Task.FromResult(Elsewhere ? pick with { Id = "plex:1", Mine = true, Plays = true } : pick); }
    public AheadScript? Reads { get; set; }
    public Task<AheadScript?> Ahead(Pick pick, CancellationToken ct = default) { Asked.Add($"ahead {pick.Id}"); return Task.FromResult(Reads); }
    public Task<string?> Play(Pick pick, TimeSpan? at, Task? ready = null) { Asked.Add($"play {pick.Id} {at}"); return Task.FromResult<string?>(null); }
    public List<FakePopups> Popped { get; } = [];
    public bool HasFrames { get; set; }
    public List<(bool Sharp, IReadOnlyList<TimeSpan> At)> Framed { get; } = [];
    public Task<IReadOnlyList<FilmFrame>> Frames(IReadOnlyList<TimeSpan> at, bool sharp, CancellationToken ct = default) { Framed.Add((sharp, at)); return Task.FromResult<IReadOnlyList<FilmFrame>>([.. at.Select(t => new FilmFrame(t, [1, 2, 3]))]); }
    public Task<IPopups?> Popups(string name)
    {
        if (Idle) return Task.FromResult<IPopups?>(null);
        foreach (var p in Popped) p.End();
        Popped.Add(new(name));
        return Task.FromResult<IPopups?>(Popped[^1]);
    }
    public Task<string?> Queue(Pick pick) => Task.FromResult<string?>(null);
    public Task<string?> Search(string words, string? app) => Task.FromResult<string?>(null);
    public Task<string?> Search(string words) => Task.FromResult<string?>(null);
}

internal sealed class FakePopups(string name) : IPopups
{
    public string Name => name;
    public bool Open { get; private set; } = true;
    public bool Paused { get; set; }
    public TimeSpan? At { get; set; } = TimeSpan.FromMinutes(5);
    public int Left => All.Count;
    public List<Popup> All { get; } = [];
    public Popup? Last { get; set; }
    IReadOnlyList<(Popup Popup, bool Shown)> IPopups.All => [.. All.Select(p => (p, p.At <= At && (p.Kind != PopupKind.Rules || p.At > At - PopupTrack.Late)))];
    public int Remove(Func<Popup, bool> which) => All.RemoveAll(p => which(p));
    public List<Popup> Shown { get; } = [];
    public void Add(IEnumerable<Popup> popups) => All.AddRange(popups);
    public void Show(Popup popup) { Shown.Add(popup); Last = popup; }
    public IReadOnlyList<PopupTally> Tallies { get; private set; } = [];
    public void Counts(IReadOnlyList<PopupTally> tallies) => Tallies = tallies;
    public bool Quiet { get; set; }
    public Dictionary<string, int> Counted { get; } = [];
    public int Total(string tally) => Counted.GetValueOrDefault(tally);
    public void Count(string tally, int by) => Counted[tally] = Total(tally) + by;
    public string State { get; set { if (field != value) States.Add(field = value); } } = "";
    public List<string> States { get; } = [];
    public Action<string>? Change { get; set; }
    public Func<IEnumerable<MenuItem>>? Menu { get; set; }
    public void End() => Open = false;
}

/// <summary>Does what a test wrote down, one list for each time it is asked.</summary>
internal sealed class FakeMind(params Bit[][] turns) : IMind
{
    private int _turn;
    public List<string> Heard { get; } = [];
    public bool Hangs { get; set; }
    public bool Unfinished => false;
    public void Back() => Heard.Add("back");
    public void Hear(string words, byte[]? sound = null) => Heard.Add(sound is null ? words : $"{words} [{sound.Length}]");
    public void Hear(IReadOnlyList<Result> results) => Heard.AddRange(results.Select(r => $"{r.Name}: {(r.Wrong ? "wrong " : "")}{r.Text}"));
    public async IAsyncEnumerable<Bit> Answer([EnumeratorCancellation] CancellationToken ct)
    {
        foreach (var b in _turn < turns.Length ? turns[_turn++] : []) { await Task.Yield(); yield return b; }
        if (Hangs) await Task.Delay(Timeout.Infinite, ct);
    }
}

/// <summary>A server on this PC that gives the answers a test wrote down, one after the other, and keeps what it was asked.</summary>
internal sealed class Server : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    public string Address { get; }
    public List<(string Head, JsonNode? Body)> Asked { get; } = [];

    public Server(params (int Status, string Type, string Text)[] answers)
    {
        _listener.Start();
        Address = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";
        _ = Task.Run(async () =>
        {
            foreach (var (status, type, text) in answers)
            {
                using var c = await _listener.AcceptTcpClientAsync();
                var s = c.GetStream();
                var all = new List<byte>();
                var buffer = new byte[65536];
                var (head, length) = (-1, 0);
                while (head < 0 || all.Count < head + length)
                {
                    var n = await s.ReadAsync(buffer);
                    if (n == 0) break;
                    all.AddRange(buffer.AsSpan(0, n));
                    if (head >= 0) continue;
                    var so = Encoding.Latin1.GetString(all.ToArray());
                    if (so.IndexOf("\r\n\r\n", StringComparison.Ordinal) is var at and >= 0)
                    {
                        head = at + 4;
                        length = so[..at].Split("\r\n").Where(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)).Select(l => int.Parse(l[15..])).FirstOrDefault();
                    }
                }
                var body = Encoding.UTF8.GetString(all.ToArray(), head, all.Count - head);
                lock (Asked) Asked.Add((Encoding.Latin1.GetString(all.ToArray(), 0, head), body.Length > 0 ? JsonNode.Parse(body) : null));
                var bytes = Encoding.UTF8.GetBytes(text);
                await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status} X\r\nContent-Type: {type}\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n"));
                // In two pieces that part a letter of several bytes, as it happens on a real line.
                await s.WriteAsync(bytes.AsMemory(0, bytes.Length / 2)); await s.FlushAsync(); await s.WriteAsync(bytes.AsMemory(bytes.Length / 2));
            }
        });
    }

    public static (int, string, string) Stream(params string[] events) => (200, "text/event-stream", string.Concat(events.Select(e => JsonNode.Parse(e) is var n && n!.Text("type") is { } t ? $"event: {t}\ndata: {e}\n\n" : $"data: {e}\n\n")));
    public void Dispose() => _listener.Stop();
}
