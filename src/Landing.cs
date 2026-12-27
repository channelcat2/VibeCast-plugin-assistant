namespace VibeCast.Assist;

/// <summary>A part of something that is not open yet.</summary>
/// <param name="At">The time, when that is known.</param>
/// <param name="Words">What is likely said there, or stands in the title of its chapter.</param>
internal sealed record Place(TimeSpan? At, IReadOnlyList<string> Words)
{
    /// <summary>At was looked up in it, so it can begin right there. Null for At means that it isn't in there.</summary>
    public bool Sure { get; init; }
    /// <summary>What they are told when it wasn't found.</summary>
    public Landed How { get; init; } = Landed.There;
    /// <summary>Where else it could be, the likeliest first.</summary>
    public IReadOnlyList<TimeSpan> Others { get; init; } = [];
}

internal enum Landed
{
    There,
    /// <summary>Something there fits, but it may well be another scene.</summary>
    Unsure,
    /// <summary>The words weren't in it or could not be read, so it went to the time that whoever answers thinks it is at.</summary>
    Near,
    /// <summary>It never began, or they went on to something else.</summary>
    Gone,
    /// <summary>It has neither subtitles nor chapters to find the part by.</summary>
    Blind,
    /// <summary>There are some, but none that fit.</summary>
    Lost,
    /// <summary>It can't be moved, such as something live.</summary>
    Fixed,
}

/// <summary>
/// Goes to a part of what was just opened, once it plays. The place is found on this PC from the subtitles and chapters, so nothing of them is sent
/// for it, and there is nobody to wait for.
/// </summary>
internal static class Landing
{
    /// <summary>It begins so long before the words, for a scene begins before them.</summary>
    private static readonly TimeSpan Before = TimeSpan.FromSeconds(5);
    /// <summary>What belongs to one scene is said within this.</summary>
    private static readonly TimeSpan Scene = TimeSpan.FromSeconds(75);

    /// <summary>A place where some of the words are.</summary>
    /// <param name="Words">How many of them are there.</param>
    /// <param name="Strong">A chapter is called so, or somebody says a whole phrase of it.</param>
    /// <param name="Sounds">Nobody says any of it: the words are only in descriptions of sounds.</param>
    internal sealed record Fit(TimeSpan At, double Score, int Words, bool Strong, bool Sounds);

    /// <summary>Where the words fit best. Null when nothing fits well enough.</summary>
    internal static TimeSpan? Spot(IReadOnlyList<(TimeSpan At, string Text)> lines, IReadOnlyList<(TimeSpan At, string Title)> chapters, Place place) => Rank(lines, chapters, place) is [var best, ..] ? best.At : null;

    /// <summary>The places where the words fit, the best first. Rare ones say more, and the title of a chapter more than a line. Empty when nothing fits well enough.</summary>
    internal static IReadOnlyList<Fit> Rank(IReadOnlyList<(TimeSpan At, string Text)> lines, IReadOnlyList<(TimeSpan At, string Title)> chapters, Place place)
    {
        var words = place.Words.Where(w => Wording.Bare(w).Length > 1).DistinctBy(Wording.Bare).Select(w => new Matching.Sought(w)).ToList();
        if (words.Count == 0) return [];
        var plain = lines.Select(l => (l.At, Line: Matching.Of(l.Text), Sound: Matching.IsSound(l.Text))).ToList();
        var hits = new List<(TimeSpan At, int Word, double Weight, bool Chapter, bool Strong, bool Sound)>();
        List<(TimeSpan At, bool Sound)> Where(Matching.Sought s) => [.. Enumerable.Range(0, plain.Count).Where(i => s.In(plain[i].Line, i + 1 < plain.Count ? plain[i + 1].Line : null)).Select(i => (plain[i].At, plain[i].Sound))];
        // Said ten times in one scene it still belongs to that scene. Said in ten of them it tells little.
        static int Scenes(List<(TimeSpan At, bool)> said)
        {
            var (scenes, began) = (0, TimeSpan.MinValue);
            foreach (var (at, _) in said) if (began == TimeSpan.MinValue || at - began > Scene) (scenes, began) = (scenes + 1, at);
            return scenes;
        }
        var parts = new HashSet<string>(words.Select(w => Wording.Bare(w.Text)));
        for (var w = 0; w < words.Count; w++)
        {
            var said = Where(words[w]);
            var scenes = Scenes(said);
            foreach (var (at, sound) in said) hits.Add((at, w, 1 / Math.Sqrt(scenes), false, words[w].Words > 2 && !sound, sound));
            var titled = chapters.Where(c => words[w].In(Matching.Of(c.Title), null)).ToList();
            foreach (var c in titled) hits.Add((c.At, w, 1.5 / Math.Sqrt(titled.Count), true, titled.Count == 1, false));
            // Nobody remembers a sentence exactly. Its words count as well when nobody says all of it, though it takes two that are near each other.
            if (said.Count > 0 || titled.Count > 0) continue;
            foreach (var part in words[w].Text.Split((char[])[' ', ',', '.', '!', '?', '-', '"'], StringSplitOptions.RemoveEmptyEntries).Select(Wording.Bare).Where(p => p.Length > 3 && !Usual.Contains(p)).Distinct())
            {
                if (!parts.Add(part)) continue;
                var near = Where(new(part));
                var apart = Scenes(near);
                foreach (var (at, sound) in near) hits.Add((at, words.Count + parts.Count, 0.35 / Math.Sqrt(apart), false, false, sound));
            }
        }
        hits.Sort((a, b) => a.At.CompareTo(b.At));
        var all = new List<(double Score, int From, Fit Fit)>();
        for (var i = 0; i < hits.Count; i++)
        {
            var scene = hits.Skip(i).TakeWhile(h => h.At - hits[i].At <= Scene).ToList();
            var score = scene.GroupBy(h => h.Word).Sum(g => g.Max(h => h.Weight));
            // The time they gave counts as well, for it may be a guess.
            if (place.At is { } near) score *= Off(near, hits[i].At) is < 3 and var off ? 2.5 - off / 3 : 0.7;
            var start = hits[i].Chapter ? hits[i].At : hits[i].At - Before;
            all.Add((score, i, new(start > TimeSpan.Zero ? start : TimeSpan.Zero, score, scene.Where(h => h.Word < words.Count).DistinctBy(h => h.Word).Count(), scene.Any(h => h.Strong), scene.All(h => h.Sound))));
        }
        var best = new List<Fit>();
        foreach (var (score, _, fit) in all.OrderByDescending(a => Math.Round(a.Score, 9)).ThenBy(a => a.From))
        {
            // One word that is said all the time is no scene.
            if (score < (best.Count == 0 ? 0.45 : 0.3) || best.Count == 5) break;
            if (best.All(b => (b.At - fit.At).Duration() > Scene)) best.Add(fit);
        }
        return best;
    }
    private static double Off(TimeSpan a, TimeSpan b) => Math.Abs((a - b).TotalMinutes);

    /// <summary>
    /// Whether the first is surely the scene. One of many words can be anywhere, and a sound is heard in many scenes: then it is only a place to try.
    /// </summary>
    internal static bool Certain(IReadOnlyList<Fit> fits, Place place)
    {
        if (fits is not [var best, ..]) return false;
        if (fits.Count > 1 && fits[1].Score > 0.8 * best.Score) return false;
        var (asked, agrees) = (place.Words.Select(Wording.Bare).Where(w => w.Length > 1).Distinct().Count(), place.At is { } near && Off(near, best.At) < 3);
        if (place.At is not null && !agrees && !best.Strong) return false;
        return best.Strong || best.Words >= (best.Sounds ? 3 : 2) || best.Words >= 1 && (agrees || asked == best.Words && !best.Sounds);
    }

    /// <summary>The best place, how sure that is, and where else it could be. Null when none fits.</summary>
    private static Place? Choose(IReadOnlyList<(TimeSpan At, string Text)> lines, IReadOnlyList<(TimeSpan At, string Title)> chapters, Place place)
    {
        var fits = Rank(lines, chapters, place);
        if (fits.Count == 0) return null;
        var best = fits[0];
        List<TimeSpan> others = [.. fits.Skip(1).Select(f => f.At), .. place.Others];
        if (place.At is { } guess && fits.All(f => Off(f.At, guess) >= 3)) others.Insert(0, guess);
        return place with { At = best.At, How = Certain(fits, place) ? Landed.There : Landed.Unsure, Others = others };
    }

    /// <summary>Words that say nothing about a scene.</summary>
    private static readonly HashSet<string> Usual = [.. "that this with have your what from they them then there their here when where will would could should been were just like know want come going gonna about into over some very really well cant dont didnt youre were shes theyre thats back only more than never much because being doing think look right good time tell make take".Split(' ')];

    /// <summary>Finds the part before it is open. Null when it can't be read ahead, so that it has to be found once it plays.</summary>
    public static async Task<(Place Place, AheadScript Script)?> Ahead(IGuide guide, Pick pick, Place place, CancellationToken ct)
    {
        AheadScript? script;
        try { script = await guide.Ahead(pick, ct).WaitAsync(TimeSpan.FromSeconds(12), ct); }
        catch (Exception e) when (!ct.IsCancellationRequested && e is System.Net.Http.HttpRequestException or TaskCanceledException or TimeoutException or System.IO.IOException) { return null; }
        if (script is null) return null;
        // With only some of the lines the words can fit a wrong place, but it is still the best there is.
        var fits = place.Words.Count > 0 ? Choose(script.Lines, script.Chapters, place) : place;
        var at = fits is not null ? fits.At : OfChapter(place.At, script.Chapters, false);
        if (script.Length > TimeSpan.Zero && at >= script.Length) at = null;
        return ((fits ?? place) with { At = at, Sure = true, How = at is not null ? fits?.How ?? Landed.Near : script.Lines.Count > 0 || script.Chapters.Count > 0 ? Landed.Lost : Landed.Blind }, script);
    }

    /// <summary>A guess is seldom right to the second, and a scene often begins with its chapter: then that is where to begin.</summary>
    internal static TimeSpan? OfChapter(TimeSpan? at, IReadOnlyList<(TimeSpan At, string Title)> chapters, bool exact)
    {
        if (exact || at is not { } guess) return at;
        var begins = chapters.Where(c => c.At <= guess && guess - c.At < TimeSpan.FromMinutes(3)).Select(c => (TimeSpan?)c.At).Max();
        return begins ?? guess;
    }

    /// <summary>What plays is this. Services and channels write names in their own ways.</summary>
    internal static bool Same(string? shown, Pick pick)
    {
        var (a, b) = (Wording.Bare(shown ?? ""), Wording.Bare(pick.Title));
        return a.Length > 0 && b.Length > 0 && (a == b || Math.Min(a.Length, b.Length) >= 4 && (a.Contains(b, StringComparison.Ordinal) || b.Contains(a, StringComparison.Ordinal)));
    }

    /// <summary>What they are told when it didn't get there. Null when there is nothing to say.</summary>
    public static string? Why(Landed how) => how switch
    {
        Landed.Near => "I couldn't look that part up in it, so this is my best guess. Say “wrong scene” if it isn't it.",
        Landed.Unsure => "I'm not sure this is the right scene. Say “wrong scene” to try another place.",
        Landed.Blind => "This has no subtitles or chapters to find that part by, so it plays from where it began.",
        Landed.Lost => "I couldn't find that part in it, so it plays from where it began.", Landed.Fixed => "This can't be skipped, so it plays as it is.", _ => null,
    };

    /// <param name="before">What was on when it was opened.</param>
    /// <param name="step">Between two looks. Shorter in tests.</param>
    /// <param name="saw">Told how much there was to look in, for the log.</param>
    /// <param name="found">Told where it went by the words, and where else it could be.</param>
    /// <param name="stands">Told when it stands still for long, as during an ad, which nobody should wait for behind a picture.</param>
    public static async Task<(Landed How, TimeSpan At)> Go(IGuide guide, Pick pick, Place place, string? before, CancellationToken ct, TimeSpan? step = null, int? looks = null, Action<string>? saw = null, Action? stands = null, Action<Place>? found = null)
    {
        var wait = step ?? TimeSpan.FromMilliseconds(500);
        var (began, stood) = (0, 0);
        // What only opens its page waits for the person to press Play there.
        var most = looks ?? (pick.Plays ? 480 : 1200);
        TimeSpan? goal = null, last = null;
        var stays = false; // It was on until the end, and could not be moved.
        var (tries, still, script, chapters) = (0, 0, false, false);
        var there = Landed.There;
        for (var i = 0; i < most; i++)
        {
            // It begins unseen, so every moment counts until it is there.
            if (i > 0) await Task.Delay(step is null && pick.Plays && began < 60 ? TimeSpan.FromMilliseconds(120) : wait, ct);
            ct.ThrowIfCancellationRequested();
            var now = await guide.Now();
            if (!now.Playing || !(Same(now.Title, pick) || pick.Plays && now.Title is { Length: > 0 } && now.Title != before)) { stays = false; continue; }
            stays = true;
            began++;
            if (goal is null)
            {
                // It can't be moved before it has really begun, nor during an ad. Something live has no end, and never can.
                if (await guide.Player(ct) is not { } player) continue;
                if (now.Length <= TimeSpan.Zero && ++still > 40) return (Landed.Fixed, default);
                if (!player.Moves || now.Length <= TimeSpan.Zero) continue;
                // While an ad is on, the film stands still, and nothing of it is known yet.
                (last, var goes) = (now.At, last is { } l && now.At > l);
                if (!goes) { if (++stood == 16) stands?.Invoke(); continue; }
                if (place.Words.Count > 0)
                {
                    // Not whole is only what was on the screen, perhaps still of an ad.
                    var (whole, lines) = await guide.Script(ct);
                    (script, chapters) = (whole && lines.Count > 0, player.Chapters.Count > 0);
                    saw?.Invoke($"{lines.Count} lines{(whole ? "" : ", not whole")}, {player.Chapters.Count} chapters, {now.Length:h\\:mm\\:ss} long");
                    if (Choose(whole ? lines : [], player.Chapters, place) is { } fits) { (goal, there) = (fits.At, fits.How); found?.Invoke(fits); }
                    // Subtitles may take a moment to come.
                    if (goal is null && !script && ++tries < 12) continue;
                }
                if (goal is null && place.At is not null && place.Words.Count > 0) (goal, there) = (OfChapter(place.At, player.Chapters, false), Landed.Near);
                goal ??= place.At;
                if (goal is null) return (script || chapters ? Landed.Lost : Landed.Blind, default);
                if (goal >= now.Length) return (Landed.Lost, default);
            }
            // It began there already.
            if (now.At - goal.Value is { TotalSeconds: > -1.5 and < 8 }) return (there, goal.Value);
            if (await guide.Seek(goal.Value, true) is null) return (there, goal.Value);
        }
        return (stays ? Landed.Fixed : Landed.Gone, default);
    }
}
