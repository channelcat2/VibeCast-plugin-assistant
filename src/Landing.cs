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
}

internal enum Landed
{
    There,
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

    /// <summary>Where the words fit best. Rare ones say more, and the title of a chapter more than a line. Null when nothing fits well enough.</summary>
    internal static TimeSpan? Spot(IReadOnlyList<(TimeSpan At, string Text)> lines, IReadOnlyList<(TimeSpan At, string Title)> chapters, Place place)
    {
        var words = place.Words.Select(Wording.Bare).Where(w => w.Length > 1).Distinct().ToList();
        if (words.Count == 0) return null;
        var plain = lines.Select(l => (l.At, Text: Wording.Bare(l.Text))).ToList();
        var hits = new List<(TimeSpan At, int Word, double Weight, bool Chapter)>();
        var parts = new List<string>();
        for (var w = 0; w < words.Count; w++)
        {
            var said = new List<TimeSpan>();
            for (var i = 0; i < plain.Count; i++)
                // A phrase can go on in the next line.
                if (plain[i].Text.Contains(words[w], StringComparison.Ordinal) || i + 1 < plain.Count && !plain[i + 1].Text.Contains(words[w], StringComparison.Ordinal) && (plain[i].Text + plain[i + 1].Text).Contains(words[w], StringComparison.Ordinal)) said.Add(plain[i].At);
            // Said ten times in one scene it still belongs to that scene. Said in ten of them it tells little.
            var (scenes, began) = (0, TimeSpan.MinValue);
            foreach (var at in said) if (began == TimeSpan.MinValue || at - began > Scene) (scenes, began) = (scenes + 1, at);
            foreach (var at in said) hits.Add((at, w, 1 / Math.Sqrt(scenes), false));
            var titled = chapters.Where(c => Wording.Bare(c.Title).Contains(words[w], StringComparison.Ordinal)).ToList();
            foreach (var c in titled) hits.Add((c.At, w, 1.5 / Math.Sqrt(titled.Count), true));
            // Nobody remembers a sentence exactly. Its words count as well when nobody says all of it, though it takes two that are near each other.
            if (said.Count > 0 || titled.Count > 0) continue;
            foreach (var part in place.Words.Where(p => Wording.Bare(p) == words[w]).SelectMany(p => p.Split((char[])[' ', ',', '.', '!', '?', '-', '"'], StringSplitOptions.RemoveEmptyEntries)).Select(Wording.Bare).Where(p => p.Length > 3 && !Usual.Contains(p)).Distinct())
            {
                if (parts.Contains(part) || words.Contains(part)) continue;
                parts.Add(part);
                var near = plain.Where(l => l.Text.Contains(part, StringComparison.Ordinal)).Select(l => l.At).ToList();
                var (apart, last) = (0, TimeSpan.MinValue);
                foreach (var at in near) if (last == TimeSpan.MinValue || at - last > Scene) (apart, last) = (apart + 1, at);
                foreach (var at in near) hits.Add((at, words.Count + parts.Count, 0.35 / Math.Sqrt(apart), false));
            }
        }
        if (hits.Count == 0) return null;
        hits.Sort((a, b) => a.At.CompareTo(b.At));
        (double Score, TimeSpan At, bool Chapter) best = (0, default, false);
        for (var i = 0; i < hits.Count; i++)
        {
            var score = hits.Skip(i).TakeWhile(h => h.At - hits[i].At <= Scene).GroupBy(h => h.Word).Sum(g => g.Max(h => h.Weight));
            // The time they gave counts as well, for it may be a guess.
            if (place.At is { } near) score *= Math.Abs((near - hits[i].At).TotalMinutes) is < 3 and var off ? 2.5 - off / 3 : 0.7;
            if (score > best.Score + 1e-9) best = (score, hits[i].At, hits[i].Chapter);
        }
        // One word that is said all the time is no scene.
        if (best.Score < 0.45) return null;
        var start = best.Chapter ? best.At : best.At - Before;
        return start > TimeSpan.Zero ? start : TimeSpan.Zero;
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
        var at = place.Words.Count > 0 ? Spot(script.Lines, script.Chapters, place) : null;
        var found = at is not null || place.Words.Count == 0;
        at ??= OfChapter(place.At, script.Chapters, found);
        if (script.Length > TimeSpan.Zero && at >= script.Length) at = null;
        return (place with { At = at, Sure = true, How = at is not null ? found ? Landed.There : Landed.Near : script.Lines.Count > 0 || script.Chapters.Count > 0 ? Landed.Lost : Landed.Blind }, script);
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
        Landed.Near => "I couldn't look that part up in it, so this is my best guess at where it is.",
        Landed.Blind => "This has no subtitles or chapters to find that part by, so it plays from where it began.",
        Landed.Lost => "I couldn't find that part in it, so it plays from where it began.", Landed.Fixed => "This can't be skipped, so it plays as it is.", _ => null,
    };

    /// <param name="before">What was on when it was opened.</param>
    /// <param name="step">Between two looks. Shorter in tests.</param>
    /// <param name="saw">Told how much there was to look in, for the log.</param>
    /// <param name="stands">Told when it stands still for long, as during an ad, which nobody should wait for behind a picture.</param>
    public static async Task<(Landed How, TimeSpan At)> Go(IGuide guide, Pick pick, Place place, string? before, CancellationToken ct, TimeSpan? step = null, int? looks = null, Action<string>? saw = null, Action? stands = null)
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
                    goal = Spot(whole ? lines : [], player.Chapters, place);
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
