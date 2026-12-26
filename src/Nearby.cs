using VibeCast.Core;

namespace VibeCast.Assist;

/// <summary>The app that is open, which is where something is looked for first. What is meant elsewhere still wins: a film of their own, or an app they name.</summary>
internal static class Nearby
{
    /// <summary>The apps that can be searched, as they are called.</summary>
    public static readonly string[] Searches = ["YouTube", "Netflix", "Crunchyroll", "Twitch", "Disney+", "Hulu", "HBO Max", "Prime Video", "Apple TV", "Instagram", "Plex"];

    /// <summary>How VibeCast names it, such as "youtube". Null for the home page, the games and whatever else can't be searched by itself.</summary>
    public static string? Id(string? app) => app is not null && Searches.Contains(app) ? SpokenRequest.Read("open " + app).App : null;
    private static string? Name(string id) => Searches.FirstOrDefault(s => Id(s) == id);

    /// <summary>VibeCast can't look into these, so only their own search can.</summary>
    private static bool Closed(string? id) => id is "twitch" or "instagram";

    private static bool Is(Pick p, string app, string? id) => id switch
    {
        null => p.Where == app, // Such as "Retro games".
        "plex" => p.Where == "Your Plex",
        "youtube" => p.Kind == PickKind.Video,
        _ => p.Where.Split(", ").Any(w => OfferLink.AppOf(w) == id),
    };

    /// <summary>What was found for a name, with what they most likely mean first.</summary>
    /// <param name="app">Where they are, or the app they named. Null when that says nothing.</param>
    public static IReadOnlyList<Pick> Sort(IReadOnlyList<Pick> found, string words, string? app, int most)
    {
        if (app is null) return [.. found.Take(most)];
        var (id, bare) = (Id(app), Wording.Bare(words));
        var ranked = found.Select(p => (Pick: p, Rank: Rank(p))).OrderBy(r => r.Rank);
        return [.. ranked.Where(r => !Closed(id) || r.Rank <= 1).Select(r => r.Pick).Take(most)];

        int Rank(Pick p)
        {
            // Many videos are called like a film, so there the name alone says little. And a game of that name is rarely meant outside of the games.
            var (same, here) = (p.Kind != PickKind.Video && Wording.Bare(p.Title) == bare, Is(p, app, id));
            return (same, here) switch { (true, true) => 0, (true, _) when p.Mine && p.Kind != PickKind.Game => 1, (false, true) when id == "youtube" => 2, (true, _) => 3, (_, true) => 4, _ => 5 };
        }
    }

    /// <summary>The app that somebody named, or else the one that is open.</summary>
    public static string? Of(string? named, ScreenNow? on) => named is not null ? Name(named) : on?.App is "Home" or "Search" ? null : on?.App;
}
