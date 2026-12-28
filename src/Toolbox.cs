using System.Text.Json;
using System.Text.Json.Nodes;
using VibeCast.Core;

namespace VibeCast.Assist;

/// <summary>A row of suggestions, as the assistant wants it shown.</summary>
internal sealed record Shelf(string Title, IReadOnlyList<(Pick Pick, string Why)> Picks)
{
    /// <summary>OK starts one, also a film, whose page it would open otherwise.</summary>
    public bool Starts { get; init; }
    /// <summary>The part that some of them begin at, by their id.</summary>
    public IReadOnlyDictionary<string, Place>? Places { get; init; }
    /// <summary>These are downloads: offered and not begun, or on their way.</summary>
    public Batch? Batch { get; init; }
}

/// <summary>What it may see of the person. Each is a switch of theirs.</summary>
internal readonly record struct Sight(bool History, bool Screen, bool Pictures = false);

/// <summary>
/// Everything the assistant can do in VibeCast: look things up, show them, open one, use the player of what is on, and put downloads in front of the person, who alone can start them. It can't buy, delete, change a setting or write to anybody,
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
    /// <summary>They want nothing any more.</summary>
    public event Action? TakenBack;
    /// <summary>Opens something, which closes the assistant. Says what is wrong, or null.</summary>
    public Func<Pick, string, Place?, Task<string?>>? Act { get; set; }

    public const string Find = "find", Videos = "youtube", Suggest = "suggest", Seen = "recently_watched", Started = "continue_watching", Screen = "on_screen", Show = "show", Open = "open", Player = "player", Scenes = "scenes", Go = "go_to", Undo = "never_mind", Choose = "set_player", Library = "library", Prepare = "prepare_downloads", Coming = "downloads", Hunt = "search_app", Pops = "popups", PopList = "list_popups", PopNow = "popup_now", See = "look_at_picture";
    /// <summary>Opens the search of an app, by its name for VibeCast, which closes the assistant. Says what is wrong, or null.</summary>
    public Func<string, string, Task<string?>>? Seek { get; set; }
    /// <summary>What they said, as far as it is known here.</summary>
    public Func<string>? Asked { get; set; }
    private string? _reminded, _readFor; // What they had said then.
    private readonly HashSet<(string Id, string Asked)> _unopened = [];
    /// <summary>Goes to a place in what plays, and leaves it to be watched from there. The second is true for a scene, and false for a jump of some seconds. Says what is wrong, or null.</summary>
    public Func<Place, bool, Task<string?>>? Move { get; set; }
    /// <summary>Something about the player was changed, which they want to see.</summary>
    public event Action? Changed;
    /// <summary>Begins popups over what they watch, or ends them with null. Says what is wrong, or null.</summary>
    public Func<PopupWish?, Task<string?>>? Pop { get; set; }
    /// <summary>Shows one popup now. Says what is wrong, or null.</summary>
    public Func<Popup, Task<string?>>? Put { get; set; }
    /// <summary>Whoever answers can be sent pictures.</summary>
    public bool Sees { get; set; }
    /// <summary>What popups there are now. Null without any.</summary>
    public Func<Popping?>? Popups { get; set; }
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
        static (string, JsonObject) Sure() => ("sure", A("boolean", "false when you aren't certain that this is the scene. They are told so, and can go on to the next of others."));
        static (string, JsonObject) Others() => ("others", new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = "With at: up to 4 other times where the scene could be, the likeliest first. Always give them when something like it happens more than once, or when you aren't certain." });
        static JsonObject Words() => new() { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = "To begin at a part of it: 3 to 8 words or short phrases that are most likely said there or name its chapter, in the language of the video. Single rare words, names and things are best, for a sentence is seldom remembered exactly. When little is said in it, give the sounds as subtitles for the deaf describe them, several for the same one, such as metal clanging, bell tolling, glass shattering or thunder, and what is said just before or after it." };
        return
        [
            new(Find, "Looks for something by name in everything VibeCast has: the person's own Plex library, the streaming services, YouTube and their games. "
                + "For films and series use an exact title, one at a time. For kind video use words as you would type them into YouTube, such as \"cozy fireplace 4k 3 hours\" or \"christmas jazz\"; music, concerts and trailers are videos too. "
                + "For games use a name, a console or a genre. Returns ids, which are what the other tools want. Call it several times at once when you look for several things.",
                Shape(["words"], ("words", A("string", "What to look for.")), ("kind", One("Only this. Leave it out for all.", ["film", "series", "episode", "video", "game"])), ("most", A("integer", "How many, 8 unless said otherwise.")))),
            new(Videos, "Searches YouTube, when which video it is matters: the newest, the longest, the most watched, a live stream, one in 4K, or the best of several about a subject. Returns for each its title, who made it, how often it was watched, how long ago it came out, its minutes and the beginning of its description, so that you can compare them and choose. "
                + "Leave out what is obviously not meant, such as reactions or copies by others when they want the original. When any fitting video will do, give its words to show or open in find instead, which is quicker.",
                Shape(["words"], ("words", A("string", "As you would type them into YouTube, without words for order, age or length.")), ("order", One("best unless they want something else.", ["best", "newest", "most_seen"])), ("length", One("short is under 4 minutes, medium 4 to 20, long more than 20.", ["short", "medium", "long"])),
                    ("since", One("Only what came out in this time.", ["day", "week", "month", "year"])), ("live", A("boolean", "Only what is live now.")), ("in_4k", A("boolean", "Only videos in 4K.")), ("most", A("integer", "How many, 12 unless said otherwise.")))),
            new(Suggest, "Finds films and series that fit a mood, from a catalogue of thousands, best first and already sorted for this person's taste. Best for \"something funny\" or \"a tense series\". It knows no themes: for those think of fitting titles and use find.",
                Shape([], ("kind", One("Leave it out for both.", ["film", "series"])), ("genre", One("One genre.", genres)), ("light", A("number", "-1 dark to 1 light.")), ("tense", A("number", "-1 calm to 1 tense.")),
                    ("think", A("number", "-1 pure fun to 1 thoughtful.")), ("hidden", A("number", "-1 very well known to 1 hidden gems.")), ("most_minutes", A("integer", "No longer than this.")), ("from_year", A("integer", "")), ("to_year", A("integer", "")),
                    ("own_library", A("boolean", "Only what is in their own library.")), ("not_seen", A("boolean", "Only what they have not watched.")), ("most", A("integer", "How many, 12 unless said otherwise.")))),
            new(Seen, "What the person watched and played, the latest first: from Plex, Netflix, Crunchyroll and other apps, and games. Use it when their taste or what they already know matters to the answer, such as \"something like what I've been watching\", and for questions about it, such as \"what was that show I watched last week\" or \"have I seen this\". A series comes once, with the day it was watched last, and its detail is the episode they saw then. Ask only for the part you need. The person may have turned it off.",
                Shape([], ("words", A("string", "Only titles with this in them.")), ("app", A("string", "Only from this app, such as Netflix.")), ("kind", One("Only this.", ["film", "series", "game"])),
                    ("since_days", A("integer", "Only what was watched last at most so many days ago. 14 for last week.")), ("until_days", A("integer", "Only what was watched last at least so many days ago.")), ("most", A("integer", "How many, 20 unless said otherwise.")))),
            new(Started, "What they began and can go on with. The person may have turned it off.", Shape([])),
            new(Screen, "What is on the screen right now: the app, the title that is open or playing, what it is about, who plays in it, how far it is and what was said until now. Never what comes later. Use it whenever they say this, that, it, he, she or here, or ask about what they are watching. The person may have turned it off.",
                Shape([], ("said", One("How much of what was said to get. now is the last two minutes, for questions about this moment. all is everything until now, only for what happened so far. none for other questions.", ["none", "now", "all"])))),
            new(Player, "The player of what is on: the quality it has now and could have, subtitles, sound tracks and speed that can be chosen, and technical facts such as resolution, HDR, bit rate and dropped frames. Use it when they ask about the picture, the sound or the quality, and always before set_player.", Shape([])),
            new(Choose, "Chooses something about the player for what is on now, such as a better quality or other subtitles. Only when they ask for it, and only what player offered.",
                Shape(["what", "to"], ("what", One("", ["Quality", "Subtitles", "Audio", "Speed"])), ("to", A("string", "One of its options, exactly as player wrote it.")))),
            new(Scenes, "Finds the time of a scene in what is on, from its subtitles and chapters. It covers all of it, also what they haven't seen: use it only to find a place for go_to, or when they ask about something later. "
                + "Give words that are likely to be said there, for that is quick. Leave words out to read everything, with its sounds and with how long nobody speaks: do that when it is a scene in which little is said, or whose words you can't guess.",
                Shape([], ("words", new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = "Up to 8 words or short phrases, any of which may be said there, in the language of the subtitles." }),
                    ("from_minute", A("integer", "Only from here.")), ("to_minute", A("integer", "Only until here.")))),
            new(Undo, "They took their wish back while they said it, and want nothing now: \"put on a, actually never mind\", \"cancel\", \"forget it\". Not when they ask for something that is called so, such as Nevermind by Nirvana, and not when another wish follows, for then that one counts. Call it alone and write nothing: it ends your turn.", Shape([])),
            new(Go, "Goes to a place in what is on and lets it play from there. Only when they ask to go, skip or be shown something. This ends your turn.",
                Shape(["say"], ("say", A("string", "One short sentence that is shown before it plays on, such as the answer to their question. No spoilers.")), ("at", A("string", "The time as h:mm:ss, a few seconds before the scene begins.")),
                    ("by_seconds", A("integer", "Instead of at: so many seconds on from here, or back when it is negative.")), ("back", A("boolean", "Instead of at: to where they were before you went somewhere.")), Sure(), Others())),
            new(Pops, "Puts small popups over what they watch, each at its moment, for as long as it plays: a drinking game or another game with rules, facts about how it was made or who that is, what is different from the book or from another version, a mix of facts and jokes, or a running tally of something. Use it whenever they want something to appear while they watch. "
                + "You only say what they want: the popups themselves are written while it plays, from the subtitles and the internet, so don't look anything up for them and don't write them. It begins with what is on, or with the next one they start. This ends your turn unless next is true. With change it revises the ones that are running.",
                Shape([], ("stop", A("boolean", "Instead of all others: ends the popups that are running.")), ("about", One("What they are about.", ["game", "facts", "differences", "mixed", "tally"])), ("change", A("boolean", "true to revise the running popups instead of beginning new ones. Give only what is different: wish says in full what they want otherwise and is added to what they wanted before, rules are then all rules there are to be, and edits change single ones. What was shown stays, and what is still to come is written anew when more than single ones change.")),
                    ("edits", new JsonObject
                    {
                        ["type"] = "array", ["description"] = "With change: single popups that are to be other ones, by the id from list_popups or from the brackets. One they have seen is shown again as it is then.", ["items"] = new JsonObject
                        {
                            ["type"] = "object", ["properties"] = new JsonObject { ["id"] = A("integer", ""), ["remove"] = A("boolean", "Takes it out."), ["emoji"] = A("string", ""), ["title"] = A("string", "Two to four words."), ["text"] = A("string", "At most 22 words."), ["other"] = A("string", "How it is in the other version."), ["at"] = A("string", "Another time, as h:mm:ss.") }, ["required"] = new JsonArray("id"),
                        },
                    }),
                    ("title", A("string", "Two to four words for it, such as Drinking game.")), ("wish", A("string", "All they want, in the language they speak, with what matters to whoever writes the popups. For differences name both versions exactly, such as the series of 2026 and the film of 2001.")),
                    ("rules", new JsonObject
                    {
                        ["type"] = "array", ["description"] = "For a game: 4 or 5 rules that fit this very title and each come true some 5 to 30 times in it. Give their own rules if they said some, and set own. Otherwise they are a draft: the game begins with them at once, and more are added when all of the subtitles were read.", ["items"] = new JsonObject
                        {
                            ["type"] = "object", ["properties"] = new JsonObject
                            {
                                ["when"] = A("string", "What has to happen, at most 7 words."), ["do"] = A("string", "What everybody does then, at most 4 words. For a drinking game a sip, or two for something rare, never a whole glass."), ["emoji"] = A("string", "One that fits."), ["effect"] = One("Only for a rule that is rare and special: what happens on the screen with it.", [.. PopupEffects.All.Keys]), ["sound"] = One("What is heard with it. A short one that fits, or leave it out.", [.. PopupSounds.All.Keys]), ["count"] = A("string", "The name of one of the counts that it moves on, such as Sips."), ["by"] = A("integer", "By how many. 1 if left out."),
                                ["words"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = "Only when it comes true by something being said: the words or names, in the language of the subtitles. These are heard at once and never missed, so at least three rules have them: names, catchphrases, places and things that people keep saying in this very title. Give 3 to 10 words or short phrases for each, with all forms that mean the same. Sounds in brackets count too, such as laughing or roars." },
                            }, ["required"] = new JsonArray("when", "do", "emoji"),
                        },
                    }),
                    ("own", A("boolean", "true when they said the rules themselves, so that these stay exactly as they are.")),
                    ("counts", new JsonObject
                    {
                        ["type"] = "array", ["description"] = "Up to 4 things that are counted on the screen all the time, each with its number at the top right. With a drinking game one for the sips is fun. With change, all counts there are to be: one with the same name goes on from where it is.", ["items"] = new JsonObject
                        {
                            ["type"] = "object", ["properties"] = new JsonObject
                            {
                                ["name"] = A("string", "One or two words, such as Sips or Explosions."), ["emoji"] = A("string", "One that fits."), ["what"] = A("string", "What counts, for whoever watches out for it. Leave it out when only words or rules move it on."),
                                ["words"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = "When it counts how often something is said: the words, in the language of the subtitles. These are never missed." },
                                ["goal"] = A("integer", "Each time it gets to so many there is confetti and a fanfare."), ["start"] = A("integer", "Where it begins, if not at 0."),
                            }, ["required"] = new JsonArray("name", "emoji"),
                        },
                    }),
                    ("amount", One("some unless they want fewer or more.", ["few", "some", "many"])), ("here", A("string", "For differences: what this version is called over a sentence, such as In the series.")), ("there", A("string", "For differences: the same for the other version, such as In the film.")),
                    ("next", A("boolean", "true when it is for something that isn't on yet and that you open now. Call this first, and then open in the same turn.")), ("say", A("string", "One short sentence that is shown before it goes on, such as what the game is. Not the rules, for these are shown.")))),
            new(PopList, "The popups that are running: what they are about, the rules, those that were shown and those that are still to come, each with its id. Use it when they ask about one of them, such as what the last one said or whether it is right, and before you change single ones whose id you don't have.", Shape([])),
            new(PopNow, "Shows one popup, effect or sound right now over what they watch, or moves a running count on, such as \"fireworks!\", \"that was a fifth sip\" or \"put a crown on him\". For a place on somebody or something, call look_at_picture first. This ends your turn.",
                Shape([], ("emoji", A("string", "One emoji.")), ("title", A("string", "Two to four words, or nothing.")), ("text", A("string", "At most 22 words, or nothing for only an emoji, effect or sound.")), ("effect", One("Such as: " + string.Join("; ", PopupEffects.All.Select(e => $"{e.Key}: {e.Value}")), [.. PopupEffects.All.Keys])), ("sound", One("One that fits.", [.. PopupSounds.All.Keys])),
                    ("x", A("number", "Where on the picture, from 0 at the left to 1 at the right.")), ("y", A("number", "From 0 at the top to 1 at the bottom.")), ("count", A("string", "The name of a running count to move on.")), ("by", A("integer", "By how many, or down when it is negative.")), ("say", A("string", "One short sentence, only if there is something to say.")))),
            new(See, "Shows you the picture of what plays, at this moment or at another time: who is there, what is written somewhere, what something looks like, or where something is. Works only for films, series and videos of their own Plex. When they ask who somebody is, call on_screen for the cast too.",
                Shape([], ("at", A("string", "Another time than now, as h:mm:ss. Never later than where they are, unless they ask for it.")))),
            new(Library, "Lists films or series of the person's own library, with the quality and size of the best copy of each film. For questions such as \"which of my films aren't in 4K\" or \"what do I have with Tom Hanks\". To upgrade or download something, call prepare_downloads right away instead.",
                Shape([], ("person", A("string", "Full name of somebody who plays in it or directed it.")), ("genre", One("One genre.", genres)), ("from_year", A("integer", "")), ("to_year", A("integer", "")), ("series", A("boolean", "Series instead of films.")), ("below_4k", A("boolean", "Only films they don't have in 4K.")))),
            new(Prepare, "Gets downloads ready: better copies of what is in their library, new films and series, or missing episodes. It looks up what can be had for each title and shows them with a button. Nothing starts until the person presses that; you can't start it, so never say that it has started. "
                + "Say which titles in one step: all of their own films that fit (person, genre, years), or titles by find, or ids. \"Upgrade all the Clint Eastwood movies to 4K\" is person Clint Eastwood with to 4k. This ends your turn, for the row says how many there are.",
                Shape(["to"], ("to", One("4k. remux is the largest copy, only when they ask for it. 1080p. best is the best usual copy, when they name no quality. download is for something they don't have yet. missing is for missing episodes.", Batch.Wishes)),
                    ("person", A("string", "All of their films with this person, by the full name.")), ("genre", One("All of their films of this genre.", genres)), ("from_year", A("integer", "")), ("to_year", A("integer", "")), ("whole_library", A("boolean", "All of their films, when they ask for that.")), ("series", A("boolean", "Series instead of films.")),
                    ("titles", new JsonObject
                    {
                        ["type"] = "array", ["description"] = "Instead of person, genre or years: these titles.", ["items"] = new JsonObject
                        {
                            ["type"] = "object", ["properties"] = new JsonObject { ["id"] = A("string", "An id from a tool."), ["find"] = A("string", "Instead of id: the exact title."), ["kind"] = One("With find.", ["film", "series"]), ["year"] = A("integer", "With find.") },
                        },
                    }))),
            new(Hunt, "Opens an app at its own search for these words, and leaves the person there. When they ask to search in an app, and for anything in Twitch and Instagram, which the other tools can't look into. This ends your turn: write nothing with it.",
                Shape(["app", "words", "asked"], ("app", One("The one they named, or the one they are in.", Nearby.Searches)), ("words", A("string", "What to search for, without the name of the app.")), ("asked", A("boolean", "true when they told you to search or open it. false when they only named or described something.")))),
            new(Coming, "Shows what is being downloaded now and what came lately, with covers and progress that goes on by itself.", Shape([])),
            new(Show, "Shows a row of cards with artwork that the person can pick with the remote. Name each by the id that a tool returned, or by its exact title in find: VibeCast looks it up and leaves out what isn't there, so you don't have to call find first. That is much quicker, so do it for all titles you know. Do it once for each kind of thing, such as films, videos and games, with 3 to 8 cards each, the best first. " + (says ? "Your answer goes into say of the first one: this ends your turn." : "Write your answer before you call it: this ends your turn."),
                Shape(["title", "picks"], [.. says ? new[] { ("say", A("string", "Your answer, one to three sentences, in the first row only. It is shown over the rows and may be read aloud.")) } : [], ("title", A("string", "Two to five words over the row.")),
                    ("picks", new JsonObject
                    {
                        ["type"] = "array", ["items"] = new JsonObject
                        {
                            ["type"] = "object", ["properties"] = new JsonObject { ["id"] = A("string", "An id from a tool."), ["find"] = A("string", "Instead of id: the exact title of a film, series or game, or words for a video."), ["kind"] = One("With find.", ["film", "series", "video", "game"]), ["year"] = A("integer", "With find, for a film or series."), ["why"] = A("string", "Why it fits, in under 12 words. No spoilers."), ["at"] = A("string", "Only when a part of it is what they want: as in open."), ["scene"] = Words() }, ["required"] = new JsonArray("why"),
                        },
                    }),
                    ("replies", new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = "Up to 3 things they may want to say next, in their words and at most 5 words each, such as \"Something shorter\". Only with the last row." })])),
            new(Open, "Starts or opens one thing right away, when what they want comes down to one: \"play the second one\", \"put on a fireplace\", \"that film where he talks to a volleyball\". Not for a mood or a choice of several. It takes an id, or find in one step without looking it up first. With scene or at it goes to that part by itself once it plays, so that they don't have to skip. This ends your turn.",
                Shape(["how", "asked"], ("id", A("string", "An id from a tool.")), ("find", A("string", "Instead of id: the exact title of a film, series or game, or words for a video.")), ("kind", One("With find.", ["film", "series", "video", "game"])), ("year", A("integer", "With find, for a film or series.")),
                    ("season", A("integer", "With episode: this episode of the series, which works for their own library.")), ("episode", A("integer", "With season.")),
                    ("scene", Words()), ("at", A("string", "The time of that part as h:mm:ss, such as from the internet. For a film or episode a rough idea of yours helps too: it is where they go when there are no subtitles to look in, and they are told that it is a guess. Give scene as well, for it corrects a time that is off.")), Sure(), Others(),
                    ("say", A("string", "One short sentence that is shown before it starts, such as which film it is. Leave it out if you wrote something already, and when they told you to play it, for it starts sooner without.")), ("asked", A("boolean", "true when they told you to play, start or open it. false when they only described or asked for it.")), ("how", One("play starts it, or opens its page when it can't be started. page opens its page, only for somebody who wants to read about it or choose there and never for a scene they want to see. queue adds it to the queue of the party.", ["play", "page", "queue"])))),
        ];
    }

    /// <summary>What is said on the screen while it works on that.</summary>
    public static string Doing(Wants w) => w.Name switch
    {
        Find => w.Input.Text("words") is { Length: > 0 } words ? $"Looking for “{(words.Length > 50 ? words[..50] + "…" : words)}”" : "Looking",
        Videos => w.Input.Text("words") is { Length: > 0 } words ? $"Searching YouTube for “{(words.Length > 50 ? words[..50] + "…" : words)}”" : "Searching YouTube",
        Suggest => "Finding what fits", Seen or Started => "Looking at what you've watched", Screen => "Looking at what's on", Show => "Putting it together", Open => Begins(w.Input) is null ? "Opening it" : "Finding that part",
        Player => "Checking the player", Choose => "Changing it", Scenes => "Looking for the scene", Go => "Going there", Undo => "All right", Library => "Looking through your library", Prepare => "Checking what can be downloaded", Coming => "Looking at the downloads", PopList => "Looking at the popups", PopNow => "All right", See => "Looking at the picture", Pops => w.Input.Flag("stop") == true ? "Ending the popups" : w.Input.Flag("change") == true ? "Changing the popups" : "Getting the popups ready", Hunt => w.Input.Text("app") is { } app && Nearby.Id(app) is not null ? $"Searching {app}" : "Searching", _ => "Working on it",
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
            var plain = lines.Select(l => Matching.Of(l.Text)).ToList();
            var wanted = words.Select(x => new Matching.Sought(x)).ToList();
            // What is said can go on in the next line. The words that are rarest say the most.
            foreach (var found in wanted.Select(x => Enumerable.Range(0, lines.Count).Where(i => x.In(plain[i], i + 1 < plain.Count ? plain[i + 1] : null)).ToList()).OrderBy(f => f.Count))
                foreach (var i in found.Take(places))
                    if (keep.Count < places * (2 * around + 1)) for (var k = Math.Max(0, i - around); k <= Math.Min(lines.Count - 1, i + around); k++) keep.Add(k);
        }
        var text = new System.Text.StringBuilder();
        var last = -1;
        foreach (var i in keep)
        {
            if (text.Length > most) { text.Append($"[It goes on. Ask with from_minute {(int)lines[i].At.TotalMinutes} for the rest.]"); break; }
            if (last >= 0 && i > last + 1) text.Append("[…]\n");
            // A scene without words is in one of these.
            else if (last >= 0 && lines[i].At - lines[last].At is { TotalSeconds: >= 20 } quiet) text.Append($"[no words for {(int)quiet.TotalSeconds} s]\n");
            text.Append(Clock(lines[i].At)).Append(' ').Append(lines[i].Text).Append('\n');
            last = i;
        }
        return text.ToString().TrimEnd();
    }

    /// <summary>What one entry means: something that was found before, or a title that is looked up now. Several when a title alone doesn't say which.</summary>
    private async Task<IReadOnlyList<Pick>> Meant(JsonObject? o, CancellationToken ct)
    {
        var found = await Named(o, ct);
        if (found.Count == 0 || found[0].Kind != PickKind.Series || o.Number("season") is not (>= 0 and < 1000 and var season) || o.Number("episode") is not (>= 0 and < 10000 and var number)) return found;
        try { if (await guide.Episode(found[0], (int)season, (int)number, ct).WaitAsync(Lookup, ct) is { } one) { _found[one.Id] = one; return [one]; } }
        catch (Exception e) when (!ct.IsCancellationRequested && e is System.Net.Http.HttpRequestException or TaskCanceledException or TimeoutException or System.IO.IOException) { }
        return found; // Its series, whose page has the episodes.
    }

    /// <summary>The part of it that they want. Null for all of it.</summary>
    /// <summary>The name of a tool for the log. Whatever else it made up is not written down.</summary>
    public static string Known(string name) => name.Length < 30 && All([], false).Any(t => t.Name == name) ? name : "something unknown";

    /// <summary>Of these all that is said was given already.</summary>
    private readonly HashSet<string> _readAhead = [];
    /// <summary>For the log. Never has words of anybody.</summary>
    public Action<string>? Log { get; init; }

    private static Place? Begins(JsonObject o)
    {
        List<string> words = [.. (o["scene"] as JsonArray ?? []).OfType<JsonValue>().Select(v => v.TryGetValue(out string? s) ? s.Trim() : "").Where(s => s.Length is > 0 and < 100).Take(8)];
        var at = Time(o.Text("at"));
        if (words.Count == 0 && at is null) return null;
        List<TimeSpan> others = at is null ? [] : [.. (o["others"] as JsonArray ?? []).OfType<JsonValue>().Select(v => v.TryGetValue(out string? s) ? Time(s) : null).OfType<TimeSpan>().Distinct().Where(t => t != at).Take(4)];
        return new(at, words) { Others = others, How = at is not null && o.Flag("sure") == false ? Landed.Unsure : Landed.There };
    }

    private async Task<IReadOnlyList<Pick>> Named(JsonObject? o, CancellationToken ct)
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
    /// <summary>A film can come from a list of all there are. When it is in their library too, that one is meant, for it starts at once.</summary>
    internal static async Task<Pick> Theirs(IGuide guide, Pick pick, CancellationToken ct)
    {
        if (pick.Plays || pick.Mine || pick.Kind is not (PickKind.Film or PickKind.Series)) return pick;
        try { return await guide.Mine(pick, ct).WaitAsync(Lookup, ct); }
        catch (Exception e) when (!ct.IsCancellationRequested && e is System.Net.Http.HttpRequestException or TaskCanceledException or TimeoutException or System.IO.IOException) { return pick; }
    }
    private static readonly TimeSpan Lookup = TimeSpan.FromSeconds(8);

    public async Task<Result> Run(Wants w, CancellationToken ct)
    {
        Result Say(string text) => new(w.Id, w.Name, text);
        Result No(string text) => new(w.Id, w.Name, text, true);
        var o = w.Input;
        if (o.ContainsKey(Unreadable)) return No("The input was not valid JSON. Call it again.");
        int? Whole(string name) => o.Number(name) is { } n and > 0 and < 10000 ? (int)n : null;
        OwnedWish Owned() => new() { Series = o.Flag("series") == true, Person = o.Text("person")?.Trim() is { Length: > 1 and < 100 } person ? person : null, Genre = o.Text("genre"), FromYear = Whole("from_year"), ToYear = Whole("to_year"), Below4K = o.Flag("below_4k") == true };
        int Most(int usual) => (int)Math.Clamp(o.Number("most") ?? usual, 1, 30);
        PickKind? Kind() => Enum.TryParse<PickKind>(o.Text("kind"), true, out var k) ? k : null;
        try
        {
            switch (w.Name)
            {
                case Find:
                    if (o.Text("words") is not { } words || string.IsNullOrWhiteSpace(words)) return No("words is missing.");
                    return Say(List(await guide.Find(words.Length > 200 ? words[..200] : words, Kind(), Most(8), ct)));
                case Videos:
                    if (o.Text("words")?.Trim() is not { Length: > 0 } about) return No("words is missing.");
                    return Say(List(await guide.Videos(new(about.Length > 200 ? about[..200] : about)
                    {
                        Order = o.Text("order") switch { "newest" => VideoOrder.Newest, "most_seen" => VideoOrder.MostSeen, _ => VideoOrder.Best }, Length = Enum.TryParse<VideoLength>(o.Text("length"), true, out var length) ? length : VideoLength.Any,
                        Since = Enum.TryParse<VideoAge>(o.Text("since"), true, out var since) ? since : VideoAge.Any, Live = o.Flag("live") == true, Sharp = o.Flag("in_4k") == true, Most = Most(12),
                    }, ct)));
                case Suggest:
                    if (o.Text("genre") is { } g && !guide.Genres.Contains(g, StringComparer.OrdinalIgnoreCase)) return No($"There is no genre {g}.");
                    double Part(string name) => Math.Clamp(o.Number(name) ?? 0, -1, 1);
                    return Say(List(await guide.Suggest(new PickWish
                    {
                        Kind = Kind(), Genre = o.Text("genre"), Light = Part("light"), Tense = Part("tense"), Think = Part("think"), Hidden = Part("hidden"), MostMinutes = Whole("most_minutes"), FromYear = Whole("from_year"), ToYear = Whole("to_year"),
                        Mine = o.Flag("own_library") == true, New = o.Flag("not_seen") == true, Most = Most(12),
                    }, ct)));
                case Seen or Started:
                    if (!sight().History) { Refused?.Invoke("history"); return Say("They have not allowed you to see what they watched. Answer without it, and don't ask for it. A button to allow it is shown to them."); }
                    if (w.Name == Started) return Say(List(await guide.Started(20, ct)));
                    var past = await guide.Seen(new SeenWish { Words = Line("words"), Where = Line("app"), Kind = Kind(), Since = Days("since_days"), Until = Days("until_days"), Most = Most(20) }, ct);
                    return Say(past.Count > 0 ? List(past) : "Nothing like that is in the history. It holds what VibeCast knows: Netflix and Crunchyroll tell theirs when they are opened in VibeCast, and of other apps only what was watched in VibeCast is known.");
                    string? Line(string name) => o.Text(name)?.Trim() is { Length: > 0 and < 100 } text ? text : null;
                    int? Days(string name) => o.Number(name) is { } n and >= 0 and < 40000 ? (int)n : null;
                case Pops when w.Input.Flag("stop") == true:
                    if (Pop is null) return No("Not possible now.");
                    if (await Pop(null) is { } none) return No(none);
                    Changed?.Invoke();
                    return Say("They are over.");
                case Screen or Player or Scenes or Pops or PopList or PopNow or See when !sight().Screen:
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
                            : scene.Length == 0 ? "Nobody says that. Read everything without words, and look for its sounds, for what is said around it and for where nobody speaks." : whole ? "Whatever comes after they_are_at is new to them." : "Only the lines that were on the screen so far, or a part of them. What isn't here may still be in it.",
                    }.ToJsonString(Plain));
                case See:
                    if (!Sees) return No("You can't be sent pictures here. Go by on_screen, and say that you can't see it.");
                    if (!guide.HasFrames) return No("There is no picture of this. Only what plays from their own Plex has one, for the picture of streaming services is protected. Go by on_screen.");
                    if (!sight().Pictures) { Refused?.Invoke("pictures"); return Say("They have not allowed you to see pictures of their films. Say so in one sentence. A button to allow it is shown to them."); }
                    Looked = true;
                    var place1 = await guide.Now();
                    if (await guide.Frames([Time(o.Text("at")) ?? place1.At], true, ct) is not { Count: > 0 } frames && (frames = await guide.Frames([Time(o.Text("at")) ?? place1.At], false, ct)).Count == 0) return No("There was no picture to be had right now.");
                    return Say($"The picture at {Clock(frames[0].At)} of “{place1.Title}” is attached. Places in it go from 0 at the left and at the top to 1 at the right and at the bottom.") with { Pictures = [new($"At {Clock(frames[0].At)}", frames[0].Jpeg)] };
                case PopNow:
                    var counts = o.Text("count") is { Length: > 0 };
                    var bare = string.IsNullOrWhiteSpace(o.Text("text"));
                    var one1 = new Popup(TimeSpan.Zero, counts && bare && o.Text("effect") is null ? PopupKind.Count : !bare ? PopupKind.Fact : o.Text("emoji") is { Length: > 0 } && o.Text("effect") is null ? PopupKind.Moment : PopupKind.Effect, o.Text("emoji") ?? "", o.Text("text") ?? "")
                    {
                        Title = o.Text("title") ?? "", Effect = o.Text("effect") ?? "", Sound = o.Text("sound") ?? "", X = o.Number("x"), Y = o.Number("y"), Tally = o.Text("count") ?? "", By = (int)Math.Clamp(o.Number("by") ?? 1, -99, 99),
                    };
                    if (one1.Fitting() is null) return No("It needs a text, an emoji, an effect, a sound or a count.");
                    if (Put is null) return No("Not possible now.");
                    if (await Put(one1) is { } wrong1) return No(wrong1);
                    if (o.Text("say")?.Trim() is { Length: > 0 } with1) Says?.Invoke(with1);
                    Changed?.Invoke();
                    return Say("It shows as they watch on.") with { Ends = true };
                case PopList:
                    Looked = true;
                    return Say(Popups?.Invoke() is { } running ? running.Tell() : "There are no popups running.");
                case Pops when o.Flag("change") == true:
                    if (Popups?.Invoke() is not { } now1) return No("There are no popups running. Begin new ones without change.");
                    List<PopupEdit> edits = [.. (o["edits"] as JsonArray ?? []).OfType<JsonObject>().Take(40).Select(e => new PopupEdit((int)Math.Clamp(e.Number("id") ?? 0, 0, 100_000), e.Flag("remove") == true, e))];
                    var changed = PopupWish.Read(o, now1.Wish)!;
                    if (changed.Topic == PopupTopic.Game && changed.Rules.Count == 0) return No("A game needs rules.");
                    var fit = now1.Change(changed, edits);
                    if (fit == 0 && edits.Count > 0) return No("None of these ids is there. Get them with list_popups.");
                    if (o.Text("say")?.Trim() is { Length: > 0 } revised) Says?.Invoke(revised);
                    Changed?.Invoke();
                    return Say($"Done.{(edits.Count > 0 ? $" {fit} of {edits.Count} single ones were changed." : "")} It shows as they watch on.") with { Ends = o.Text("say")?.Trim() is { Length: > 0 } };
                case Pops:
                    if (PopupWish.Read(o) is not { } popups) return No("about has to be game, facts, differences, mixed or tally. A game needs rules, and a tally needs counts.");
                    if (Pop is null) return No("Not possible now.");
                    Looked = true;
                    var plays = (await guide.Now()).Playing;
                    if (await Pop(popups) is { } bad) return No(bad);
                    if (o.Text("say")?.Trim() is { Length: > 0 } intro) Says?.Invoke(intro);
                    if (popups.Next) return Say("They begin with what is started next. Call open now, also when that is on already: then it goes on, and they begin right there.");
                    if (!plays) return Say("Nothing plays yet. They begin with the next film, episode or video that is started. Tell them so in one sentence" + (o.Text("say") is null ? "." : ", if you haven't."));
                    Changed?.Invoke();
                    return Say("They begin as soon as it plays on. All of the subtitles are read first when they can be had, also while they are off, which can take a minute. Then the rules of a game are shown by themselves. Until then nobody knows whether there is a game in it, so say that you are making it, and not that it is ready. They are told when it can't be made, and why.") with { Ends = o.Text("say")?.Trim() is { Length: > 0 } };
                case Undo:
                    TakenBack?.Invoke();
                    return Say("Nothing was done, and they were told so.") with { Ends = true };
                case Go:
                    var here = await guide.Now();
                    if (!here.Playing) return No("Nothing is playing.");
                    if (_beforeIn != here.Title) (_before, _beforeIn) = (null, here.Title);
                    TimeSpan? place = o.Flag("back") == true ? _before : o.Number("by_seconds") is { } by and > -90_000 and < 90_000 ? here.At + TimeSpan.FromSeconds(by) : Time(o.Text("at"));
                    if (place is not { } goal) return No(o.Flag("back") == true ? "You haven't gone anywhere in this yet." : "Give at as h:mm:ss, by_seconds or back.");
                    if (goal < TimeSpan.Zero) goal = TimeSpan.Zero;
                    if (Move is null) return No("Not possible now.");
                    var scenic = o.Flag("back") != true && o.Number("by_seconds") is null;
                    var target = scenic && Begins(o) is { } sent ? sent with { At = goal, Words = [], Sure = true } : new Place(goal, []) { Sure = true };
                    if (await Move(target, scenic) is { } stays) return No(stays);
                    _before = here.At;
                    if (o.Text("say")?.Trim() is { Length: > 0 } first) Says?.Invoke(first);
                    return Say($"It plays from {Clock(goal)}. They were at {Clock(here.At)}.{(target.How == Landed.Unsure ? " They are told that you aren't sure, and how to try the next place." : "")}");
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
                case Library:
                    return Say(List(await guide.Owned(Owned(), ct)));
                case Prepare:
                    return await Offer(w, Owned(), ct);
                case Coming:
                    if (guide.Downloader is null) return Say(NoDownloader);
                    var coming = await guide.Downloading(ct);
                    if (coming.Count == 0) return Say("Nothing is being downloaded, and nothing came lately.");
                    var on = coming.Count(d => !d.Done);
                    Shows?.Invoke(new(on == 0 ? "Came lately" : on == 1 ? "1 download" : $"{on} downloads", [.. coming.Take(Batch.Most).Select(d => (d.Pick, ""))]) { Batch = new([.. coming.Take(Batch.Most).Select(d => new Batch.Entry(d.Pick, "", "", d.Key) { Now = d })]) { Started = true } });
                    foreach (var d in coming) _found[d.Pick.Id] = d.Pick;
                    return Say("They see these with covers and progress: " + string.Join("; ", coming.Take(40).Select(d => $"{Short(d.Pick.Title, 80)}: {d.Text}{(d.Detail.Length > 0 ? ", " + d.Detail : "")}"))) with { Ends = true };
                case Show:
                    var picks = new List<(Pick, string)>();
                    var places = new Dictionary<string, Place>();
                    var lost = new List<string>();
                    var entries = (o["picks"] as JsonArray ?? []).OfType<JsonObject>().Take(12).ToList();
                    foreach (var (p, meant) in entries.Zip(await Task.WhenAll(entries.Select(p => Meant(p, ct)))))
                        if (meant.Count > 0) { if (!picks.Any(x => x.Item1.Id == meant[0].Id)) picks.Add((meant[0], Short(p.Text("why"), 140) ?? "")); if (Begins(p) is { } begins) places.TryAdd(meant[0].Id, begins); }
                        else lost.Add(Short(p.Text("find") ?? p.Text("id"), 80) ?? "?");
                    if (picks.Count == 0) return No("None of these could be found. Use find or suggest first, or other titles.");
                    var forScene = Wording.IsScene(Asked?.Invoke() ?? "");
                    if (forScene && places.Count == 0 && picks.Any(x => IsStory(x.Item1)) && Reminds()) return No(Remind);
                    if (o.Text("say")?.Trim() is { Length: > 0 } along) Says?.Invoke(along);
                    Shows?.Invoke(new(Short(o.Text("title"), 60) ?? "For you", [.. picks.Take(12)]) { Places = places, Starts = forScene });
                    if (o["replies"] is JsonArray replies) Offers?.Invoke([.. replies.OfType<JsonValue>().Select(r => r.TryGetValue(out string? s) ? s.Trim() : "").Where(s => s.Length is > 0 and < 60).Take(3)]);
                    return Say(lost.Count > 0 ? $"Shown, without what can't be found here: {string.Join("; ", lost)}. If you mentioned one of these, say in a short sentence that it isn't available." : "Shown.") with { Lost = lost };
                case Hunt:
                    if (o.Text("words")?.Trim() is not { Length: > 0 } sought || Nearby.Id(o.Text("app")) is not { } where) return No("words is missing, or app is none that can be searched.");
                    if (Seek is null) return No("Not possible now.");
                    if (o.Flag("asked") != true && (await guide.Now()).Playing) return No("Something is playing, which this would end, and they didn't ask for that. Answer in a sentence, or show cards.");
                    if (await Seek(sought.Length > 200 ? sought[..200] : sought, where) is { } stuck) return No(stuck);
                    return Say($"{o.Text("app")} shows what it finds.") with { Ends = true };
                case Open:
                    var which1 = await Meant(o, ct);
                    if (which1.Count == 0) return No("This can't be found. Look for it with find, and say so if it isn't there.");
                    if (which1.Count > 1) return No($"Several are called that. Choose one by its id, or show them: {List(which1)}");
                    if (Act is null) return No("Not possible now.");
                    var (pick, how, part) = (await Theirs(guide, which1[0], ct), o.Text("how") ?? "page", Begins(o));
                    _found[pick.Id] = pick;
                    var ask = Asked?.Invoke() ?? "";
                    // What is on is never begun anew because they want something to go along with it.
                    if (how != "queue" && part is null && (Popups?.Invoke() is { Waits: true } || Wording.IsPopups(ask)) && await IsOn(guide, pick, o, ct))
                    {
                        if (Popups?.Invoke() is not { } waiting) return No($"“{pick.Title}” is on already, and nothing was opened. Call popups now, without next.");
                        waiting.Here();
                        Log?.Invoke("popups: what they are for is on already, so it goes on");
                        if (o.Text("say")?.Trim() is { Length: > 0 } goes) Says?.Invoke(goes);
                        Changed?.Invoke();
                        return Say("It is on already, so it goes on, and they begin right there.") with { Ends = o.Text("say")?.Trim() is { Length: > 0 } };
                    }
                    // Whatever the one who answers chose: a page is not the scene they asked for.
                    if (how != "queue" && IsStory(pick) && (part is not null || Wording.IsScene(ask) || _unopened.Contains((pick.Id, ask))))
                    {
                        if (!pick.Plays) return NoScene(pick, part, ask);
                        if (part is null && _readFor != ask && Reminds()) return No(Remind);
                        how = "play";
                    }
                    // They wanted a part of it, which was looked for before. It plays also when that isn't in there.
                    if (how == "page" && _readAhead.Contains(pick.Id)) how = "play";
                    if (how == "queue" || pick.Kind == PickKind.Game) part = null; else if (part is not null) how = "play";
                    // It has read all of it, and knows better than the words.
                    if (part?.At is not null && _readAhead.Contains(pick.Id)) part = part with { Words = [] };
                    if (part is not null && pick.Plays && await Landing.Ahead(guide, pick, part, ct) is { } ahead)
                    {
                        Log?.Invoke($"a part found ahead: {ahead.Place.How}, {ahead.Script.Lines.Count} lines{(ahead.Script.Whole ? "" : ", not whole")}, {ahead.Script.Chapters.Count} chapters");
                        // The one who answers can read all of it, when they allow that. Only once for each.
                        if ((ahead.Place.How is Landed.Lost or Landed.Unsure && part.Words.Count > 0 || ahead.Place.How == Landed.Near && ahead.Script.Lines.Count > 0) && sight().Screen && _readAhead.Add(pick.Id))
                        {
                            Looked = true;
                            _readFor = ask;
                            return No(new JsonObject
                            {
                                ["note"] = $"Nothing was opened yet, for {(ahead.Place.How == Landed.Unsure && ahead.Place.At is { } maybe ? $"it isn't certain which part it is. Some of the words are at {string.Join(", ", ahead.Place.Others.Prepend(maybe).Select(Clock))}, which may all be wrong" : "these words don't fit a part of it")}. Find the part in what is said here, in the sounds that are described, and in where nobody speaks, together with what you know of the story. Then call open again with id {pick.Id} and at, a few seconds before it begins, with others where it could be too, and with sure false if you aren't certain. If it can't be in there, call open with the id alone, and say in one sentence that you couldn't find it. Don't tell what happens.",
                                ["chapters"] = ahead.Script.Chapters.Count > 0 ? new JsonArray([.. ahead.Script.Chapters.Take(80).Select(c => (JsonNode)$"{Clock(c.At)} {Short(c.Title, 80)}")]) : null, ["said"] = Scene(ahead.Script.Lines, []),
                            }.ToJsonString(Plain));
                        }
                        part = ahead.Place;
                    }
                    Log?.Invoke($"opens one: {how}, {(pick.Mine ? "of their own" : "not their own")}, {(pick.Plays ? "starts" : "has a page")}{(part is null ? "" : $", a part, {part.How}{(part.Sure ? "" : ", not looked up yet")}")}");
                    if (o.Text("say")?.Trim() is { Length: > 0 } before) Says?.Invoke(before);
                    // What is on is only left when they asked for something else. That is looked at here, and not told.
                    if (how != "queue" && o.Flag("asked") != true && !Wording.IsScene(ask) && (await guide.Now()).Playing) { Shows?.Invoke(new("Is it this one?", [(pick, "")]) { Starts = how == "play", Places = part is null ? null : new Dictionary<string, Place> { [pick.Id] = part } }); return Say("It is shown as a card, and starts when they choose it."); }
                    if (await Act(pick, how, part) is { } wrong) return No(wrong);
                    return Say(part is null ? "Done." : part is { Sure: true, At: { } from1 } ? $"It starts at {Clock(from1)}." + (part.How == Landed.Near ? " That part couldn't be looked up, so it is only a guess, which they are told." : part.How == Landed.Unsure ? " They are told that you aren't sure, and how to try the next place." : "") : part.Sure ? "It starts, but that part wasn't found, which they are told." : "It starts, and goes to that part by itself.");
                default: return No("There is no such tool.");
            }
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is System.Net.Http.HttpRequestException or TaskCanceledException or TimeoutException or System.IO.IOException) { return No("That can't be reached right now."); }

        // Once for each question.
        bool Reminds() { var ask = Asked?.Invoke() ?? ""; if (_reminded == ask) return false; _reminded = ask; Log?.Invoke("a scene was asked for and none was given: asks again"); return true; }
        // It says so itself, and never leaves them at a page. Their own choice of the card may open that.
        Result NoScene(Pick pick, Place? part, string ask)
        {
            _unopened.Add((pick.Id, ask));
            var numbered = o.Number("season") is not null && o.Number("episode") is not null;
            Log?.Invoke($"a scene was asked for, and nothing opened: {pick.Kind}, {(pick.Mine ? "of their own" : "not their own")}{(numbered ? ", with an episode" : "")}");
            if (pick is { Kind: PickKind.Series, Mine: true } && !numbered) return No($"Nothing was opened, for “{pick.Title}” is a series, and a scene is in one episode. Call open again with id {pick.Id}, season, episode and scene. If you don't know which episode it is, look it up on the internet, or ask them in one sentence.");
            if (pick is { Kind: PickKind.Series, Mine: true }) { Says?.Invoke($"I couldn't find that episode of “{pick.Title}” in your Plex library, so I can't play the scene."); return Say("They were told that this episode isn't in their library.") with { Ends = true }; }
            Says?.Invoke($"I couldn't find “{pick.Title}”{(pick.Year is { } year ? $" ({year})" : "")} in your Plex library, so I can't play the scene from here. Select it to see where you can watch it.");
            Shows?.Invoke(new("Not in your library", [(pick, "")]) { Starts = true, Places = part is null ? null : new Dictionary<string, Place> { [pick.Id] = part } });
            return Say("They were told that it isn't in their library, and see a card that opens its page.") with { Ends = true };
        }
    }

    /// <summary>That is what plays now, or an episode of it does.</summary>
    /// <param name="o">May name an episode.</param>
    internal static async Task<bool> IsOn(IGuide guide, Pick p, JsonObject? o, CancellationToken ct)
    {
        if (await guide.Now() is not { Playing: true, Title: { Length: > 0 } title }) return false;
        var story = await guide.Story(ct);
        if (p.Kind == PickKind.Series) return Wording.Bare(story.Series ?? title) == Wording.Bare(p.Title) && Fits(o?.Number("season"), story.Season) && Fits(o?.Number("episode"), story.Episode);
        return Wording.Bare(title) == Wording.Bare(p.Title) && (p.Year is not { } a || story.Year is not { } b || Math.Abs(a - b) < 2);
        static bool Fits(double? wanted, int? now) => wanted is null || now is null || (int)wanted == now;
    }

    private static bool IsStory(Pick p) => p.Kind is PickKind.Film or PickKind.Series or PickKind.Episode;
    private const string Remind = "Nothing was shown or opened yet: they asked for a scene, and you didn't say which part. When one title is meant, call open with it and with scene, at or both, and with season and episode for a series. When they didn't mean a scene in it, do the same as before again.";
    private const string NoDownloader = "Nothing that downloads is connected to VibeCast. The Reelhound plugin does that: it is under Settings, Plugins. Say so in one sentence.";

    /// <summary>Looks up what can be downloaded for each, and puts it in front of the person. Starts nothing.</summary>
    private async Task<Result> Offer(Wants w, OwnedWish own, CancellationToken ct)
    {
        Result Say(string text) => new(w.Id, w.Name, text);
        if (guide.Downloader is not { } name) return Say(NoDownloader);
        if (w.Input.Text("to") is not { } wish || !Batch.Wishes.Contains(wish)) return new(w.Id, w.Name, $"to has to be one of {string.Join(", ", Batch.Wishes)}.", true);
        var until = Environment.TickCount64 + (long)Checks.TotalMilliseconds;
        var (lost, picks) = (new List<string>(), new List<Pick>());
        if (w.Input["titles"] is JsonArray { Count: > 0 } titles)
        {
            var entries = titles.OfType<JsonObject>().Take(Batch.Most).ToList();
            foreach (var (e, meant) in entries.Zip(await Task.WhenAll(entries.Select(e => Meant(e, ct)))))
                if (meant.Count > 0) picks.Add(meant[0]); else lost.Add(Short(e.Text("find") ?? e.Text("id"), 80) ?? "?");
        }
        else if (own is { Person: null, Genre: null, FromYear: null, ToYear: null } && w.Input.Flag("whole_library") != true) return new(w.Id, w.Name, "Say which titles: person, genre, years or titles.", true);
        else picks.AddRange(await guide.Owned(own with { Below4K = false }, ct));
        picks = [.. picks.Where(p => p.Kind is PickKind.Film or PickKind.Series).DistinctBy(p => p.Id)];
        foreach (var p in picks) _found[p.Id] = p;
        if (picks.Count == 0) return Say(own.Person is { } who ? $"Their library has nothing with {who} under exactly this name. If you know films with them, call it again with titles." : "None of these are in their library or in the catalogue.");

        var fine = wish is Batch.K4 or Batch.Best ? picks.Where(p => p.Quality == "4K").ToList() : [];
        var open = picks.Except(fine).ToList();
        var offers = new DownloadOffer?[open.Count];
        var (asked, wrong, gate) = (new bool[open.Count], "", new SemaphoreSlim(6));
        using var late = CancellationTokenSource.CreateLinkedTokenSource(ct);
        late.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(500, until - Environment.TickCount64)));
        await Task.WhenAll(open.Take(3 * Batch.Most).Select(async (p, i) =>
        {
            try
            {
                await gate.WaitAsync(late.Token);
                try { offers[i] = await guide.Offers(p, late.Token).WaitAsync(late.Token); asked[i] = true; }
                finally { gate.Release(); }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            catch (System.Net.Http.HttpRequestException e) { wrong = e.Message; }
        }));
        ct.ThrowIfCancellationRequested();

        var (batch, coming, none) = (new List<Batch.Entry>(), new List<Batch.Entry>(), 0);
        for (var i = 0; i < open.Count; i++)
        {
            if (!asked[i]) continue;
            if (offers[i] is { Now: { Done: false } now, Key: var key }) coming.Add(new(open[i], "", "", key) { Now = now });
            else if (offers[i] is { } offer && Batch.Fits(offer.Options, wish) is { } option) batch.Add(new(open[i], option.Id, option.Label, offer.Key));
            else none++;
        }
        var (missed, more) = (asked.Count(a => !a), Math.Max(0, batch.Count - Batch.Most));
        batch = [.. batch.Take(Batch.Most)];
        List<string> rest = [];
        if (fine.Count > 0) rest.Add($"{fine.Count} already in 4K");
        if (none > 0) rest.Add($"{none} without such a copy on offer");
        if (more > 0) rest.Add($"{more} more for the next time");
        if (missed > 0) rest.Add($"{missed} that {name} didn't answer for");
        if (coming.Count > 0) Shows?.Invoke(new(coming.Count == 1 ? "Already on its way" : "Already on their way", [.. coming.Take(Batch.Most).Select(e => (e.Pick, ""))]) { Batch = new([.. coming.Take(Batch.Most)]) { Started = true } });
        var also = (rest.Count > 0 ? $" Besides: {string.Join(", ", rest)}." : "") + (lost.Count > 0 ? $" Not found: {string.Join("; ", lost)}." : "") + (wrong.Length > 0 ? $" {name} says: {wrong}" : "");
        if (batch.Count == 0) return Say((coming.Count > 0 ? $"{coming.Count} are on their way already, and are shown." : "Nothing can be offered.") + also + " Tell them in a sentence or two.");
        var offered = new Batch(batch) { Rest = string.Join("  ·  ", rest) };
        Says?.Invoke($"{(batch.Count == 1 ? "This one is" : $"These {batch.Count} are")} ready to start. {(offered.Replaces is { Length: > 0 } gone ? gone + " " : "")}{(batch.Count == 1 ? "Press the button, or say yes." : "Leave out what you don't want, then press the button or say yes.")}");
        Shows?.Invoke(new(offered.Button, [.. batch.Select(e => (e.Pick, ""))]) { Batch = offered });
        return Say($"The person sees {batch.Count} titles with a button that says “{offered.Button}”. Nothing has started. {offered.Replaces} Titles: {string.Join("; ", batch.Select(e => Short(e.Pick.Title, 80)))}.{also}") with { Ends = lost.Count == 0 && wrong.Length == 0 };
    }
    /// <summary>For so long it asks what can be had. What has not answered by then is left out and counted.</summary>
    internal TimeSpan Checks { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>What VibeCast looked up before anybody was asked, for the one who answers. It may be opened like whatever that finds itself.</summary>
    public string Known(IReadOnlyList<Pick> picks) => List(picks);

    /// <summary>What was found, as it is told to the service. What it says of the person goes along only when they allow that.</summary>
    private string List(IReadOnlyList<Pick> picks)
    {
        if (picks.Count == 0) return "Nothing was found.";
        var all = new JsonArray();
        var history = sight().History;
        // Of a whole library only the titles go along, and not all of a very large one.
        var brief = picks.Count > 40;
        foreach (var p in picks) _found[p.Id] = p;
        if (picks.Count > 400) all.Add(new JsonObject { ["note"] = $"The first 400 of {picks.Count}." });
        foreach (var p in picks.Take(400))
        {
            var o = new JsonObject { ["id"] = p.Id, ["kind"] = p.Kind.ToString().ToLowerInvariant(), ["title"] = Short(p.Title, 120) };
            if (p.Year is { } year) o["year"] = year;
            if (p.Detail.Length > 0) o["detail"] = Short(p.Detail, 100);
            if (p.Where.Length > 0) o["where"] = p.Where;
            if (p.Quality.Length > 0) o["quality"] = p.Quality;
            if (p.Bytes > 0) o["size"] = Batch.Size(p.Bytes);
            if (p.Minutes > 0) o["minutes"] = p.Minutes;
            if (p.Rating is { } rating) o["rating"] = Math.Round(rating, 1);
            if (p.Genres.Count > 0 && !brief) o["genres"] = string.Join(", ", p.Genres.Take(4));
            if (p.About.Length > 0 && !brief) o["about"] = Short(p.About, 180);
            if (history && p.SeenDays is { } days) o["watched_days_ago"] = days;
            if (history && p.Progress is { } done) o["percent_watched"] = (int)Math.Round(done * 100);
            all.Add(o);
        }
        return all.ToJsonString(Plain);
    }
    private static readonly JsonSerializerOptions Plain = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static string? Short(string? s, int most) => s is null ? null : s.Length <= most ? s : s[..most].TrimEnd() + "…";
}
