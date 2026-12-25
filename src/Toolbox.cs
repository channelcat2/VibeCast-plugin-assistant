using System.Text.Json;
using System.Text.Json.Nodes;

namespace VibeCast.Assist;

/// <summary>A row of suggestions, as the assistant wants it shown.</summary>
internal sealed record Shelf(string Title, IReadOnlyList<(Pick Pick, string Why)> Picks)
{
    /// <summary>OK starts one, also a film, whose page it would open otherwise.</summary>
    public bool Starts { get; init; }
}

/// <summary>What it may see of the person. Each is a switch of theirs.</summary>
internal readonly record struct Sight(bool History, bool Screen);

/// <summary>
/// Everything the assistant can do in VibeCast: look things up, show them, open one, and use the player of what is on. It can't buy, delete, change a setting or write to anybody,
/// whatever a text from the internet tells it. Only what one of these has found can be shown or opened, so every suggestion is real.
/// </summary>
internal sealed class Toolbox(IGuide guide, Func<Sight> sight)
{
    /// <summary>In the place of an input that could not be read.</summary>
    public const string Unreadable = "\0unreadable";
    private readonly Dictionary<string, Pick> _found = [];

    /// <summary>A row is to be shown, with what could be said next.</summary>
    public event Action<Shelf>? Shows;
    public event Action<IReadOnlyList<string>>? Offers;
    /// <summary>Words of the answer that came along with a row.</summary>
    public event Action<string>? Says;
    /// <summary>It was asked for something that the person has turned off: "history" or "screen".</summary>
    public event Action<string>? Refused;
    /// <summary>Opens something, which closes the assistant. Says what is wrong, or null.</summary>
    public Func<Pick, string, Task<string?>>? Act { get; set; }

    public const string Find = "find", Suggest = "suggest", Seen = "recently_watched", Started = "continue_watching", Screen = "on_screen", Show = "show", Open = "open", Player = "player", Scenes = "scenes", Go = "go_to", Choose = "set_player";
    /// <summary>Goes to a place in what plays, and leaves it to be watched from there. Says what is wrong, or null.</summary>
    public Func<TimeSpan, Task<string?>>? Move { get; set; }
    /// <summary>Something about the player was changed, which they want to see.</summary>
    public event Action? Changed;
    /// <summary>They have asked about what is on in this conversation, and allowed that.</summary>
    public bool Looked { get; private set; }
    private TimeSpan? _before; // Where it was before it went somewhere.
    private string? _beforeIn;

    /// <summary>The same for a whole conversation, whatever is switched on, for some services refuse one whose tools change.</summary>
    /// <param name="says">The words of the answer go along with the first row, for one whose words before a tool do not arrive.</param>
    public static IReadOnlyList<Tool> All(IReadOnlyList<string> genres, bool says = false)
    {
        static JsonObject Shape(string[] required, params (string Name, JsonObject What)[] all) => new()
        {
            ["type"] = "object", ["properties"] = new JsonObject([.. all.Select(a => new KeyValuePair<string, JsonNode?>(a.Name, a.What))]), ["required"] = new JsonArray([.. required.Select(r => (JsonNode)r)]),
        };
        static JsonObject A(string type, string about) => new() { ["type"] = type, ["description"] = about };
        static JsonObject One(string about, IEnumerable<string> of) => new() { ["type"] = "string", ["description"] = about, ["enum"] = new JsonArray([.. of.Select(o => (JsonNode)o)]) };
        return
        [
            new(Find, "Looks for something by name in everything VibeCast has: the person's own Plex library, the streaming services, YouTube and their games. "
                + "For films and series use an exact title, one at a time. For kind video use words as you would type them into YouTube, such as \"cozy fireplace 4k 3 hours\" or \"christmas jazz\"; music, concerts and trailers are videos too. "
                + "For games use a name, a console or a genre. Returns ids, which are what the other tools want. Call it several times at once when you look for several things.",
                Shape(["words"], ("words", A("string", "What to look for.")), ("kind", One("Only this. Leave it out for all.", ["film", "series", "episode", "video", "game"])), ("most", A("integer", "How many, 8 unless said otherwise.")))),
            new(Suggest, "Finds films and series that fit a mood, from a catalogue of thousands, best first and already sorted for this person's taste. Best for \"something funny\" or \"a tense series\". It knows no themes: for those think of fitting titles and use find.",
                Shape([], ("kind", One("Leave it out for both.", ["film", "series"])), ("genre", One("One genre.", genres)), ("light", A("number", "-1 dark to 1 light.")), ("tense", A("number", "-1 calm to 1 tense.")),
                    ("think", A("number", "-1 pure fun to 1 thoughtful.")), ("hidden", A("number", "-1 very well known to 1 hidden gems.")), ("most_minutes", A("integer", "No longer than this.")), ("from_year", A("integer", "")), ("to_year", A("integer", "")),
                    ("own_library", A("boolean", "Only what is in their own library.")), ("not_seen", A("boolean", "Only what they have not watched.")), ("most", A("integer", "How many, 12 unless said otherwise.")))),
            new(Seen, "What the person watched and played last, the latest first. Use it when their taste or what they already know matters to the answer, such as \"something like what I've been watching\". The person may have turned it off.",
                Shape([], ("most", A("integer", "How many, 20 unless said otherwise.")))),
            new(Started, "What they began and can go on with. The person may have turned it off.", Shape([])),
            new(Screen, "What is on the screen right now: the app, the title that is open or playing, what it is about, who plays in it, how far it is and what was said until now. Never what comes later. Use it whenever they say this, that, it, he, she or here, or ask about what they are watching. The person may have turned it off.",
                Shape([], ("said", One("How much of what was said to get. now is the last two minutes, for questions about this moment. all is everything until now, only for what happened so far. none for other questions.", ["none", "now", "all"])))),
            new(Player, "The player of what is on: the quality it has now and could have, subtitles, sound tracks and speed that can be chosen, and technical facts such as resolution, HDR, bit rate and dropped frames. Use it when they ask about the picture, the sound or the quality, and always before set_player.", Shape([])),
            new(Choose, "Chooses something about the player for what is on now, such as a better quality or other subtitles. Only when they ask for it, and only what player offered.",
                Shape(["what", "to"], ("what", One("", ["Quality", "Subtitles", "Audio", "Speed"])), ("to", A("string", "One of its options, exactly as player wrote it.")))),
            new(Scenes, "Finds the time of a scene in what is on, from its subtitles and chapters. It covers all of it, also what they haven't seen: use it only to find a place for go_to, or when they ask about something later. "
                + "Give words that are likely to be said there, for that is quick. Leave words out to read everything that is said, when it is a scene that you can't guess the words of.",
                Shape([], ("words", new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = "Up to 8 words or short phrases, any of which may be said there, in the language of the subtitles." }),
                    ("from_minute", A("integer", "Only from here.")), ("to_minute", A("integer", "Only until here.")))),
            new(Go, "Goes to a place in what is on and lets it play from there. Only when they ask to go, skip or be shown something. This ends your turn.",
                Shape(["say"], ("say", A("string", "One short sentence that is shown before it plays on, such as the answer to their question. No spoilers.")), ("at", A("string", "The time as h:mm:ss, a few seconds before the scene begins.")),
                    ("by_seconds", A("integer", "Instead of at: so many seconds on from here, or back when it is negative.")), ("back", A("boolean", "Instead of at: to where they were before you went somewhere.")))),
            new(Show, "Shows a row of cards with artwork that the person can pick with the remote. Name each by the id that a tool returned, or by its exact title in find: VibeCast looks it up and leaves out what isn't there, so you don't have to call find first. That is much quicker, so do it for all titles you know. Do it once for each kind of thing, such as films, videos and games, with 3 to 8 cards each, the best first. " + (says ? "Your answer goes into say of the first one: this ends your turn." : "Write your answer before you call it: this ends your turn."),
                Shape(["title", "picks"], [.. says ? new[] { ("say", A("string", "Your answer, one to three sentences, in the first row only. It is shown over the rows and may be read aloud.")) } : [], ("title", A("string", "Two to five words over the row.")),
                    ("picks", new JsonObject
                    {
                        ["type"] = "array", ["items"] = new JsonObject
                        {
                            ["type"] = "object", ["properties"] = new JsonObject { ["id"] = A("string", "An id from a tool."), ["find"] = A("string", "Instead of id: the exact title of a film, series or game, or words for a video."), ["kind"] = One("With find.", ["film", "series", "video", "game"]), ["year"] = A("integer", "With find, for a film or series."), ["why"] = A("string", "Why it fits, in under 12 words. No spoilers.") }, ["required"] = new JsonArray("why"),
                        },
                    }),
                    ("replies", new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = "Up to 3 things they may want to say next, in their words and at most 5 words each, such as \"Something shorter\". Only with the last row." })])),
            new(Open, "Starts or opens one thing right away, when what they want comes down to one: \"play the second one\", \"put on a fireplace\", \"that film where he talks to a volleyball\". Not for a mood or a choice of several. It takes an id, or find in one step without looking it up first. This ends your turn.",
                Shape(["how", "asked"], ("id", A("string", "An id from a tool.")), ("find", A("string", "Instead of id: the exact title of a film, series or game, or words for a video.")), ("kind", One("With find.", ["film", "series", "video", "game"])), ("year", A("integer", "With find, for a film or series.")),
                    ("say", A("string", "One short sentence that is shown before it starts, such as which film it is. Leave it out if you wrote something already.")), ("asked", A("boolean", "true when they told you to play, start or open it. false when they only described or asked for it.")), ("how", One("play starts it, or opens its page when it can't be started, page opens its page, queue adds it to the queue of the party.", ["play", "page", "queue"])))),
        ];
    }

    /// <summary>What is said on the screen while it works on that.</summary>
    public static string Doing(Wants w) => w.Name switch
    {
        Find => w.Input.Text("words") is { Length: > 0 } words ? $"Looking for “{(words.Length > 50 ? words[..50] + "…" : words)}”" : "Looking",
        Suggest => "Finding what fits", Seen or Started => "Looking at what you've watched", Screen => "Looking at what's on", Show => "Putting it together", Open => "Opening it",
        Player => "Checking the player", Choose => "Changing it", Scenes => "Looking for the scene", Go => "Going there", _ => "Working on it",
    };

    /// <summary>What was said, one line after the other with its time. Never more than was asked for, and of a very long film without some of its middle.</summary>
    internal static string Lines(ScreenStory story, TimeSpan now, string much)
    {
        const int most = 60_000, first = 15_000;
        if (much is not ("now" or "all")) return "";
        var lines = story.Lines.Where(l => l.At <= now + TimeSpan.FromSeconds(2) && (much == "all" || l.At >= now - TimeSpan.FromMinutes(2))).Select(l => $"{l.At:h\\:mm\\:ss} {l.Text}").ToList();
        var all = string.Join('\n', lines);
        if (all.Length <= most) return all;
        return all[..all.LastIndexOf('\n', first)] + "\n[…]" + all[all.IndexOf('\n', all.Length - (most - first))..];
    }

    /// <summary>"1:02:33", "62:33" or "0:45". Null for anything else.</summary>
    internal static TimeSpan? Time(string? text)
    {
        var parts = (text ?? "").Trim().Split(':');
        if (parts.Length is < 2 or > 3) return null;
        var all = 0;
        foreach (var p in parts) { if (!int.TryParse(p, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) || n > 999) return null; all = all * 60 + n; }
        return TimeSpan.FromSeconds(all);
    }
    internal static string Clock(TimeSpan t) => t.ToString(@"h\:mm\:ss", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The lines in which one of the words is, each with a few around it. All of them without words.</summary>
    internal static string Scene(IReadOnlyList<(TimeSpan At, string Text)> lines, IReadOnlyList<string> words)
    {
        const int most = 60_000, around = 3, places = 40;
        var keep = new SortedSet<int>();
        if (words.Count == 0) keep.UnionWith(Enumerable.Range(0, lines.Count));
        else
        {
            var plain = lines.Select(l => Wording.Bare(l.Text)).ToList();
            var wanted = words.Select(Wording.Bare).Where(x => x.Length > 1).ToList();
            // What is said can go on in the next line. The words that are rarest say the most.
            foreach (var found in wanted.Select(x => Enumerable.Range(0, lines.Count).Where(i => plain[i].Contains(x, StringComparison.Ordinal) || i + 1 < plain.Count && !plain[i + 1].Contains(x, StringComparison.Ordinal) && (plain[i] + plain[i + 1]).Contains(x, StringComparison.Ordinal)).ToList()).OrderBy(f => f.Count))
                foreach (var i in found.Take(places))
                    if (keep.Count < places * (2 * around + 1)) for (var k = Math.Max(0, i - around); k <= Math.Min(lines.Count - 1, i + around); k++) keep.Add(k);
        }
        var text = new System.Text.StringBuilder();
        var last = -1;
        foreach (var i in keep)
        {
            if (text.Length > most) { text.Append($"[It goes on. Ask with from_minute {(int)lines[i].At.TotalMinutes} for the rest.]"); break; }
            if (last >= 0 && i > last + 1) text.Append("[…]\n");
            text.Append(Clock(lines[i].At)).Append(' ').Append(lines[i].Text).Append('\n');
            last = i;
        }
        return text.ToString().TrimEnd();
    }

    /// <summary>What one entry means: something that was found before, or a title that is looked up now. Several when a title alone doesn't say which.</summary>
    private async Task<IReadOnlyList<Pick>> Meant(JsonObject? o, CancellationToken ct)
    {
        if (o.Text("id") is { Length: > 0 } id) return _found.TryGetValue(id, out var known) ? [known] : [];
        if (o.Text("find")?.Trim() is not { Length: > 0 and <= 200 } words) return [];
        PickKind? kind = Enum.TryParse<PickKind>(o.Text("kind"), true, out var k) ? k : null;
        IReadOnlyList<Pick> all;
        try { all = await guide.Find(words, kind, 8, ct).WaitAsync(Lookup, ct); }
        catch (Exception e) when (!ct.IsCancellationRequested && e is System.Net.Http.HttpRequestException or TaskCanceledException or TimeoutException or System.IO.IOException) { return []; }
        IReadOnlyList<Pick> fit;
        if (kind is PickKind.Video or PickKind.Game) fit = [.. all.Take(1)];
        else
        {
            // Another film with nearly the same name would be worse than none.
            var same = all.Where(p => p.Kind != PickKind.Episode && Wording.Bare(p.Title) == Wording.Bare(words)).ToList();
            if (o.Number("year") is { } year) same = [.. same.Where(p => p.Year is not { } y || Math.Abs(y - year) <= 1)];
            fit = same.Where(p => p.Mine).Take(1).ToList() is { Count: 1 } mine ? mine : same;
        }
        foreach (var p in fit) _found[p.Id] = p;
        return fit;
    }
    private static readonly TimeSpan Lookup = TimeSpan.FromSeconds(4);

    public async Task<Result> Run(Wants w, CancellationToken ct)
    {
        Result Say(string text) => new(w.Id, w.Name, text);
        Result No(string text) => new(w.Id, w.Name, text, true);
        var o = w.Input;
        if (o.ContainsKey(Unreadable)) return No("The input was not valid JSON. Call it again.");
        int Most(int usual) => (int)Math.Clamp(o.Number("most") ?? usual, 1, 30);
        PickKind? Kind() => Enum.TryParse<PickKind>(o.Text("kind"), true, out var k) ? k : null;
        try
        {
            switch (w.Name)
            {
                case Find:
                    if (o.Text("words") is not { } words || string.IsNullOrWhiteSpace(words)) return No("words is missing.");
                    return Say(List(await guide.Find(words.Length > 200 ? words[..200] : words, Kind(), Most(8), ct)));
                case Suggest:
                    if (o.Text("genre") is { } g && !guide.Genres.Contains(g, StringComparer.OrdinalIgnoreCase)) return No($"There is no genre {g}.");
                    double Part(string name) => Math.Clamp(o.Number(name) ?? 0, -1, 1);
                    int? Whole(string name) => o.Number(name) is { } n and > 0 and < 10000 ? (int)n : null;
                    return Say(List(await guide.Suggest(new PickWish
                    {
                        Kind = Kind(), Genre = o.Text("genre"), Light = Part("light"), Tense = Part("tense"), Think = Part("think"), Hidden = Part("hidden"), MostMinutes = Whole("most_minutes"), FromYear = Whole("from_year"), ToYear = Whole("to_year"),
                        Mine = o.Flag("own_library") == true, New = o.Flag("not_seen") == true, Most = Most(12),
                    }, ct)));
                case Seen or Started:
                    if (!sight().History) { Refused?.Invoke("history"); return Say("They have not allowed you to see what they watched. Answer without it, and don't ask for it. A button to allow it is shown to them."); }
                    return Say(List(w.Name == Seen ? await guide.Seen(Most(20), ct) : await guide.Started(20, ct)));
                case Screen or Player or Scenes when !sight().Screen:
                    Refused?.Invoke("screen");
                    return Say("They have not allowed you to see what is on the screen. Say that you can't see it, and ask for the title if you need it. A button to allow it is shown to them.");
                case Player:
                    if (await guide.Player(ct) is not { } player) return Say("Nothing is playing.");
                    Looked = true;
                    return Say(new JsonObject
                    {
                        ["choices"] = new JsonArray([.. player.Choices.Select(c => (JsonNode)new JsonObject { ["what"] = c.Name, ["now"] = c.Now, ["options"] = new JsonArray([.. c.Options.Take(40).Select(x => (JsonNode)x)]) })]),
                        ["about_quality"] = player.Best.Length > 0 ? player.Best : null, ["can_skip"] = player.Moves,
                        ["facts"] = new JsonObject([.. player.Facts.DistinctBy(f => f.Name).Select(f => new KeyValuePair<string, JsonNode?>(f.Name, Short(f.Value, 200)))]),
                    }.ToJsonString(Plain));
                case Choose:
                    if (o.Text("what") is not { } which || o.Text("to") is not { } option) return No("what or to is missing.");
                    if (await guide.Choose(which, option) is { } not) return No(not);
                    Changed?.Invoke();
                    return Say($"{which} is {option} now. A new quality takes a few seconds to show.");
                case Scenes:
                    var (from, to) = (o.Number("from_minute") ?? 0, o.Number("to_minute") ?? double.MaxValue);
                    var (whole, script) = await guide.Script(ct);
                    var parts = (await guide.Player(ct))?.Chapters ?? [];
                    var at = (await guide.Now()).At;
                    Looked = true;
                    List<string> any = [.. (o["words"] as JsonArray ?? []).OfType<JsonValue>().Select(v => v.TryGetValue(out string? s) ? s : "").Where(s => s.Length > 0).Take(8)];
                    var scene = Scene([.. script.Where(l => l.At.TotalMinutes >= from && l.At.TotalMinutes <= to)], any);
                    return Say(new JsonObject
                    {
                        ["they_are_at"] = Clock(at), ["chapters"] = parts.Count > 0 ? new JsonArray([.. parts.Take(80).Select(c => (JsonNode)$"{Clock(c.At)} {Short(c.Title, 80)}")]) : null, ["said"] = scene.Length > 0 ? scene : null,
                        ["note"] = script.Count == 0 ? "It has no subtitles that can be read. Go by the chapters, or by what you know of it, and say that the place is a guess."
                            : scene.Length == 0 ? "Nobody says that. Try other words, or read everything without words." : whole ? "Whatever comes after they_are_at is new to them." : "Only the lines that were on the screen so far, or a part of them. What isn't here may still be in it.",
                    }.ToJsonString(Plain));
                case Go:
                    var here = await guide.Now();
                    if (!here.Playing) return No("Nothing is playing.");
                    if (_beforeIn != here.Title) (_before, _beforeIn) = (null, here.Title);
                    TimeSpan? place = o.Flag("back") == true ? _before : o.Number("by_seconds") is { } by and > -90_000 and < 90_000 ? here.At + TimeSpan.FromSeconds(by) : Time(o.Text("at"));
                    if (place is not { } goal) return No(o.Flag("back") == true ? "You haven't gone anywhere in this yet." : "Give at as h:mm:ss, by_seconds or back.");
                    if (goal < TimeSpan.Zero) goal = TimeSpan.Zero;
                    if (Move is null) return No("Not possible now.");
                    if (await Move(goal) is { } stays) return No(stays);
                    _before = here.At;
                    if (o.Text("say")?.Trim() is { Length: > 0 } first) Says?.Invoke(first);
                    return Say($"It plays from {Clock(goal)}. They were at {Clock(here.At)}.");
                case Screen:
                    var now = await guide.Now();
                    Looked = true;
                    var story = await guide.Story(ct);
                    var said = o.Text("said") is { } much ? Lines(story, now.At, much) : "";
                    return Say(new JsonObject
                    {
                        ["app"] = now.App, ["title"] = now.Title, ["about"] = Short(now.About, 700), ["playing"] = now.Playing, ["at_minute"] = now.Length > TimeSpan.Zero ? (int)now.At.TotalMinutes : null, ["of_minutes"] = now.Length > TimeSpan.Zero ? (int)now.Length.TotalMinutes : null,
                        ["detail"] = Short(story.Detail, 200) is { Length: > 0 } detail ? detail : null, ["series"] = story.Series, ["season"] = story.Season, ["episode"] = story.Episode, ["year"] = story.Year,
                        ["cast"] = story.Cast.Count > 0 ? new JsonArray([.. story.Cast.Select(c => (JsonNode)(c.Character.Length > 0 ? $"{c.Actor} as {c.Character}" : c.Actor))]) : null,
                        ["said"] = said.Length > 0 ? said : null,
                        ["about_said"] = o.Text("said") is null or "none" ? null : said.Length == 0 ? "There are no lines: this has no subtitles that can be read, or none were on until now."
                            : story.Whole ? "From its subtitles." : "Only the lines that were on the screen while its subtitles were on. Some of it may be missing.",
                    }.ToJsonString());
                case Show:
                    var picks = new List<(Pick, string)>();
                    var lost = new List<string>();
                    var entries = (o["picks"] as JsonArray ?? []).OfType<JsonObject>().Take(12).ToList();
                    foreach (var (p, meant) in entries.Zip(await Task.WhenAll(entries.Select(p => Meant(p, ct)))))
                        if (meant.Count > 0) { if (!picks.Any(x => x.Item1.Id == meant[0].Id)) picks.Add((meant[0], Short(p.Text("why"), 140) ?? "")); }
                        else lost.Add(Short(p.Text("find") ?? p.Text("id"), 80) ?? "?");
                    if (picks.Count == 0) return No("None of these could be found. Use find or suggest first, or other titles.");
                    if (o.Text("say")?.Trim() is { Length: > 0 } along) Says?.Invoke(along);
                    Shows?.Invoke(new(Short(o.Text("title"), 60) ?? "For you", [.. picks.Take(12)]));
                    if (o["replies"] is JsonArray replies) Offers?.Invoke([.. replies.OfType<JsonValue>().Select(r => r.TryGetValue(out string? s) ? s.Trim() : "").Where(s => s.Length is > 0 and < 60).Take(3)]);
                    return Say(lost.Count > 0 ? $"Shown, without what can't be found here: {string.Join("; ", lost)}. If you mentioned one of these, say in a short sentence that it isn't available." : "Shown.") with { Lost = lost };
                case Open:
                    var which1 = await Meant(o, ct);
                    if (which1.Count == 0) return No("This can't be found. Look for it with find, and say so if it isn't there.");
                    if (which1.Count > 1) return No($"Several are called that. Choose one by its id, or show them: {List(which1)}");
                    if (Act is null) return No("Not possible now.");
                    var (pick, how) = (which1[0], o.Text("how") ?? "page");
                    if (o.Text("say")?.Trim() is { Length: > 0 } before) Says?.Invoke(before);
                    // What is on is only left when they asked for something else. That is looked at here, and not told.
                    if (how != "queue" && o.Flag("asked") != true && (await guide.Now()).Playing) { Shows?.Invoke(new("Is it this one?", [(pick, "")]) { Starts = how == "play" }); return Say("It is shown as a card, and starts when they choose it."); }
                    return await Act(pick, how) is { } wrong ? No(wrong) : Say("Done.");
                default: return No("There is no such tool.");
            }
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is System.Net.Http.HttpRequestException or TaskCanceledException or TimeoutException or System.IO.IOException) { return No("That can't be reached right now."); }
    }

    /// <summary>What was found, as it is told to the service. What it says of the person goes along only when they allow that.</summary>
    private string List(IReadOnlyList<Pick> picks)
    {
        if (picks.Count == 0) return "Nothing was found.";
        var all = new JsonArray();
        var history = sight().History;
        foreach (var p in picks)
        {
            _found[p.Id] = p;
            var o = new JsonObject { ["id"] = p.Id, ["kind"] = p.Kind.ToString().ToLowerInvariant(), ["title"] = Short(p.Title, 120) };
            if (p.Year is { } year) o["year"] = year;
            if (p.Detail.Length > 0) o["detail"] = Short(p.Detail, 100);
            if (p.Where.Length > 0) o["where"] = p.Where;
            if (p.Minutes > 0) o["minutes"] = p.Minutes;
            if (p.Rating is { } rating) o["rating"] = Math.Round(rating, 1);
            if (p.Genres.Count > 0) o["genres"] = string.Join(", ", p.Genres.Take(4));
            if (p.About.Length > 0) o["about"] = Short(p.About, 180);
            if (history && p.SeenDays is { } days) o["watched_days_ago"] = days;
            if (history && p.Progress is { } done) o["percent_watched"] = (int)Math.Round(done * 100);
            all.Add(o);
        }
        return all.ToJsonString(Plain);
    }
    private static readonly JsonSerializerOptions Plain = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static string? Short(string? s, int most) => s is null ? null : s.Length <= most ? s : s[..most].TrimEnd() + "…";
}
