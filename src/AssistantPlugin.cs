using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using VibeCast.Assist.Minds;
using VibeCast.Assist.Screens;
using VibeCast.Core;

namespace VibeCast.Assist;

/// <summary>Somebody to ask what to watch, listen to or play.</summary>
public sealed class AssistantPlugin : IPlugin, IAnswerers
{
    /// <summary>For so long a closed conversation goes on where it was when something else is asked.</summary>
    private static readonly TimeSpan Remembers = TimeSpan.FromHours(3), Fresher = TimeSpan.FromMinutes(8);
    /// <summary>All of a conversation is sent with each question. After a while a long one goes on with only what was said, and a very long one at once.</summary>
    private const int Long = 60_000, TooLong = 500_000;
    private IPluginHost _host = null!;
    private AssistantSettings _settings = new();
    private ChatGptPlan _plan = null!;
    private Speaker? _speaker;
    internal NaturalVoice Natural { get; private set; } = null!;
    private Talk? _talk;
    private TalkScreen? _page;
    private Sentences _sentences = new();
    private Action? _resume;
    private DateTime _last;
    private readonly List<(string Asked, string Said)> _past = []; // Only in memory, and only of this conversation.
    private readonly List<string> _did = [];
    private readonly System.Text.StringBuilder _answer = new();
    private (Pick Pick, string How, Place? Place)? _opens; // What starts then instead.
    private TimeSpan? _goes; // Where it plays from once the page closes.
    private bool _leaves; // The page closes by itself once the answer was read or heard.
    private System.Windows.Threading.DispatcherTimer? _leaving;
    private string _asked = "";
    private byte[]? _sound; // Of the last question, to ask it again. It goes with the page.
    private volatile HashSet<string>? _titles;

    internal AssistantSettings Settings => _settings;
    internal IPluginHost Host => _host;
    internal ChatGptPlan Plan => _plan;
    internal Service? Service => Assist.Service.Of(_settings.Service);
    internal string Who => Service?.Said ?? "";
    internal bool UsesPlan => Service?.Id == "chatgpt-plan";
    internal bool Talking { get; private set; }

    public void Start(IPluginHost host)
    {
        _ = Task.Run(async () => { await Task.Delay(2000); Prepare(); });
        _host = host;
        Read();
        Natural = new(Path.Combine(host.Data, "voice"), host.Log);
        host.ProfileChanged += Changed;
        host.Later(FetchVoice);
        _plan = new(() => _settings.Plan is { } p && host.Unprotect(p) is { } json ? System.Text.Json.JsonSerializer.Deserialize<PlanPass>(json) : null,
            pass => { _settings.Plan = pass is null ? null : host.Protect(System.Text.Json.JsonSerializer.Serialize(pass)); Save(); });
        host.AddAssistant(new(Takes, (words, resume) => Heard(words, null, resume)) { Suggest = Named, Plan = Planned, Judge = Judges, CanSuggest = () => _settings.Ready, Listens = () => _settings.SendsSound, Hear = Heard, Read = ReadOut, TakeBack = TakeBack, Hint = () => Prepared() && _settings.Ready && host.Playing && !_settings.ByName ? "who is that?" : _settings.Ready ? _settings.ByName ? $"ask {Who} for something cozy" : "something cozy for tonight" : null, Hush = Hush });
        host.AddApp(new PluginApp("assistant", new Look("Assistant", "Say what you're in the mood for", Look.Rgb(0x1B1030), Look.Rgb(0x6C5CE7), Look.Rgb(0xF2A65C), [("M12 2L14.4 9.6 22 12 14.4 14.4 12 22 9.6 14.4 2 12 9.6 9.6Z", 1)]), () => new StartScreen(this, host)));
        host.AddMenu(PopupLines);
        host.AddSettings(() => SettingsList.Of(this));
        Assist.Service.OnlyOwn();
        host.Provide<IAnswerers>(this);
        // Names of films that sound like a question. Read beside everything else, for it is not needed until somebody speaks.
        _ = Task.Run(() => _titles = [.. Atlas.Shipped.Titles.Select(t => Wording.Bare(t.Name))]);
    }

    void IAnswerers.Add(Answerer a) => Assist.Service.Bring(a);

    public void Stop()
    {
        _host.ProfileChanged -= Changed;
        _landing?.Cancel();
        EndPopups();
        StopKeys();
        _talk?.Close();
        _speaker?.Dispose();
        Natural.Dispose();
        (_talk, _speaker) = (null, null);
    }

    private void Read() => _settings = AssistantSettings.Load(_host.ProfileData, _host.Log);
    internal void Save() => _settings.Save(_host.Log);
    private void Changed() { StopKeys(); EndPopups(); Forget(); PlanModels = []; Read(); }

    /// <summary>The next question begins a new conversation. Needed whenever somebody else answers, or it is told something else.</summary>
    internal void Forget() { _talk?.Close(); _talk = null; _past.Clear(); _did.Clear(); Hush(); }

    // ---- What is said ----

    /// <summary>Asked for while somebody begins to speak: gets the connection and the sign-in ready, so that the answer comes sooner. Always true.</summary>
    private bool Prepared()
    {
        if (!_settings.Ready || AssistantSettings.Standin is not null || Environment.TickCount64 - _knocked < 60_000) return true;
        _knocked = Environment.TickCount64;
        var address = Service?.Id switch { "chatgpt" or "chatgpt-plan" => ChatGptPlan.Api, "gemini" => Gemini.Address, "grok" => "https://api.grok.com/v1", _ => null };
        if (address is not null) _ = Task.Run(() => Wire.Knock(address));
        if (UsesPlan) _ = Ahead();
        return true;
        async Task Ahead() { try { await _plan.Key(CancellationToken.None); if (PlanModels.Length == 0) await LoadPlanModels(); } catch (Trouble) { } }
    }
    private long _knocked = -60_000;

    private bool Takes(string heard)
    {
        // The log says why it is left to the search, and never what was said.
        bool Leaves(string why) { _host.Log($"left to the search: {why}"); return false; }
        if (!_settings.Ready) return Leaves(Service is null ? "nobody was chosen to answer" : "it is not signed in, or has no key");
        if (_page is not null || Wording.Plain(heard).Called || Trails(heard)) return true;
        if (_settings.ByName) return Leaves("it answers only when called by name");
        return !_settings.NamesSearch || Wording.IsWish(heard, IsTitle) || Leaves("only a name, which is a search in the settings");
    }
    private bool IsTitle(string bare) => _titles?.Contains(bare) == true;

    private void Heard(string words, byte[]? sound, Action? resume)
    {
        var before = _resume;
        _resume = resume ?? before;
        Ask(Wording.Plain(words).Words, sound: sound, spoken: true);
    }

    internal async void Ask(string words, string note = "", byte[]? sound = null, bool spoken = false)
    {
        Hush();
        if (Trails(words) && _trail is { } trail)
        {
            _trail = null;
            if (await Next(trail)) return;
            if (_trail is not null) return; // Something else was found meanwhile.
            note += $"\n(In “{trail.Title}” they were taken to {string.Join(", ", trail.Been.Select(Toolbox.Clock))}, looking for this: “{trail.Asked}”. None of that is the scene they mean. It is on now. Read all of it with scenes, without words, and go to another place with go_to. If there is none that makes sense, say so in one sentence, and ask what else happens in the scene.)";
        }
        _landing?.Cancel();
        (_landing, _sought) = (null, false);
        // Their own yes is recognised here. The one who answers could not start anything.
        if (_page is { Thinks: false, Offered: not null } asks && Wording.IsYes(words)) { Used(); asks.StartOffered(); return; }
        if (UsesNatural) Natural.Warm();
        Stay();
        (_leaves, _undone) = (false, false);
        var rested = DateTime.UtcNow - _last;
        if (_talk is not null && _page is null && rested > Remembers) Forget();
        if (_talk is { } old && old.Size > (rested > Fresher ? Long : TooLong)) { old.Close(); _talk = null; }
        var recalls = _talk is null ? _past.TakeLast(6).ToList() : [];
        var begins = _page is null;
        if (_page is null)
        {
            var page = _page = new TalkScreen(this, _host, _host.Playing);
            _host.ShowOver(page, () => Closed(page));
        }
        (_asked, _sound) = (words, sound);
        // Only a name, at the beginning: that is looked up at once, so that it takes no longer than a search.
        _name = begins && spoken ? Wording.Name(words, IsTitle) : null;
        var here = Here();
        var looks = _name is { } name ? LookUp(name.Words, name.App, here) : null;
        _sentences = new();
        _page.Ask(words);
        _last = DateTime.UtcNow;
        Talk talk;
        var page0 = _page;
        try
        {
            if (UsesPlan && PlanModels.Length == 0 && AssistantSettings.Standin is null) await LoadPlanModels();
            if (_page != page0 || _asked != words) return;
            if (_talk is null)
            {
                // Its library, the key and the tools are read aside, or the page would stand still while it comes in.
                var mind = await Task.Run(Mind);
                if (_page != page0 || _asked != words) return;
                _talk ??= Begin(mind);
            }
            talk = _talk;
        }
        catch (Trouble e) { if (_page == page0 && _asked == words) Failed(page0, e); return; }
        // The app always goes along, for that is where they expect it to look. What plays only when they let it see the screen, and have asked about it.
        var on = await here;
        if (_talk != talk || _page is null || _asked != words) return;
        if (looks is not null && await looks is { Count: > 0 } known && _talk == talk && _page == page0 && _asked == words)
            note += $"\n(They said only this. VibeCast has looked it up as a title, and they see these cards already: {_tools!.Known(known)} If one of them is what they mean, or these are what they want to choose from, say so in one short sentence and call nothing. Call open only when their words ask for it to start. If they mean something else, answer that as usual.)";
        if (_talk != talk || _page != page0 || _asked != words) return;
        var around = Briefing.Around(DateTime.Now, on, _settings.Screen && (talk.Looked || About(words, on)), _did, recalls, _settings.Screen && _pops is { } pops ? pops.By.Wish.Told + (pops.By.Latest is { } latest ? $" The last one they saw is {latest}" : "") : null);
        _did.Clear();
        _answer.Clear();
        await talk.Ask(words, around + note, sound);
    }

    /// <summary>They ask about what is on: by its name, or for something that goes along with it.</summary>
    internal static bool About(string words, ScreenNow? on) => on is { Playing: true, Title: { } title } && (Wording.IsPopups(words) || Wording.Names(words, title) || Wording.Names(words, title.Split(": ")[0]));

    // ---- Popups while they watch ----

    private sealed record Pops(Popping By, CancellationTokenSource Stop);
    private Pops? _pops;

    /// <summary>One right now, also when there are no others.</summary>
    private async Task<string?> PutNow(VibeCast.Core.Popup p)
    {
        // The page covers the film, so what is to be seen waits until it is closed.
        if (_page is not null && p.Kind != VibeCast.Core.PopupKind.Count)
        {
            if (await _host.Guide.Now() is not { App: not null } film || film.At == default && !film.Playing) return "Nothing plays now.";
            _puts.Add(p);
            return null;
        }
        if (_pops is { By.On: not null } pops) return pops.By.Now(p);
        if (p.Kind == VibeCast.Core.PopupKind.Count) return "Nothing is counted now. Begin that with popups.";
        if (await _host.Guide.Now() is not { Playing: true } now || await _host.Guide.Popups("Popup") is not { } alone) return "Nothing plays now.";
        alone.Quiet = !_settings.PopupSounds;
        if (p.Fitting() is { } fits) alone.Add([fits with { At = now.At + TimeSpan.FromSeconds(1) }]);
        return null;
    }

    private readonly List<VibeCast.Core.Popup> _puts = [];

    private void EndPopups() { _pops?.Stop.Cancel(); _pops = null; }

    /// <summary>Begins them, in the place of those before. Null ends them.</summary>
    private Task<string?> Pop(PopupWish? wish)
    {
        var ran = _pops is not null;
        EndPopups();
        if (wish is null) return Task.FromResult(ran ? null : "There are no popups running.");
        var pops = _pops = new(new(_host.Guide, (brief, words, pictures, ct) => Once(brief, words, brief == Popping.Placer ? "looked for places" : brief.Internet ? "looked up for popups" : "wrote popups", ct, pictures: pictures), _settings.Internet, () => _settings.Screen && _settings.Pictures && Service is { From: null }, _host.Log, s => _host.Tell(wish.Name, s, MenuIcons.About)) { Begins = p => { p.Change = words => Ask($"Change the popups that are running: {words}"); p.Menu = () => _pops is { } mine && mine.By.On == p ? OwnLines(mine.By) : []; }, Quiet = () => !_settings.PopupSounds }, new());
        _ = Runs();
        return Task.FromResult<string?>(null);

        async Task Runs()
        {
            try { await pops.By.Run(wish, pops.Stop.Token); }
            catch (OperationCanceledException) { }
            finally { if (_pops == pops) _pops = null; }
        }
    }

    /// <summary>Their lines in the menu while they wait for the film to go on, or for the next one. While it plays, they have a part of the menu for themselves.</summary>
    private IEnumerable<MenuItem> PopupLines() => _pops is not { } pops || pops.By.On is { } on && (on.At is not null || on.State.Length > 0) ? [] : OwnLines(pops.By);

    private IEnumerable<MenuItem> OwnLines(Popping by)
    {
        yield return new("Popup sounds", () => { _settings.PopupSounds = !_settings.PopupSounds; Save(); if (by.On is { } now) now.Quiet = !_settings.PopupSounds; }, Then.Stay) { Icon = MenuIcons.Sound, On = () => _settings.PopupSounds, Help = "The sounds of popups. There are none while your receiver gets the film's sound untouched, as with Dolby Atmos." };
        yield return new("End popups", EndPopups) { Icon = MenuIcons.Leave, Help = by.On is null ? $"“{by.Wish.Name}” begins with the next thing you play." : "No more popups for this. Ask the assistant for new ones any time." };
    }

    // ---- The wrong scene ----

    /// <summary>Where they were taken in something, and where else the scene could be.</summary>
    private sealed record Trail(string Title, string Asked, List<TimeSpan> Been, List<TimeSpan> Left) { public DateTime Since { get; init; } = DateTime.UtcNow; }
    private Trail? _trail;

    private bool Trails(string words) => _trail is { } t && DateTime.UtcNow - t.Since < TimeSpan.FromMinutes(10) && Wording.IsElsewhere(words)
        // While they look at suggestions, "another one" is about these.
        && (_page is null || words.Contains("wrong", StringComparison.OrdinalIgnoreCase));

    private void Went(string title, string asked, Place place)
    {
        if (place.At is not { } at) return;
        _trail = new(title, asked, [at], [.. place.Others.Where(o => (o - at).Duration() > TimeSpan.FromSeconds(30))]);
        _did.Add($"were taken to {Toolbox.Clock(at)} in “{title}”{(place.How is Landed.Near or Landed.Unsure ? ", which was only a guess" : "")}");
    }

    /// <summary>Goes to the next place it could be, without asking anybody. False when there is none, or something else is on.</summary>
    private async Task<bool> Next(Trail trail)
    {
        if (trail.Left.Count == 0 || await Here() is not { } on || on.Title is null || Wording.Bare(on.Title) != Wording.Bare(trail.Title)) return false;
        var to = trail.Left[0];
        if (on.Length > TimeSpan.Zero && to >= on.Length || await _host.Guide.Seek(to, true) is not null) return false;
        // It plays on from there, so nothing is to go back to what it was.
        (_resume, _goes) = (null, null);
        if (_page is not null) _host.ShowOver(null);
        _trail = new(trail.Title, trail.Asked, [.. trail.Been, to], [.. trail.Left.Skip(1)]);
        _did.Add($"said it was the wrong scene, and were taken to {Toolbox.Clock(to)}");
        _host.Log($"the wrong scene: goes to the next place, {trail.Left.Count - 1} left");
        _host.Tell("Assistant", $"This one is at {Toolbox.Clock(to)}. Say “wrong scene” if it isn't it either.", MenuIcons.About);
        return true;
    }

    private Toolbox? _tools;
    private (string Words, string? App)? _name;

    /// <summary>Where they are. Null when a page doesn't say so soon.</summary>
    private async Task<ScreenNow?> Here()
    {
        try { return await _host.Guide.Now().WaitAsync(TimeSpan.FromSeconds(1.5)); }
        catch (TimeoutException) { _host.Log("the open app did not say what it shows"); return null; }
    }

    /// <summary>What is called so. Nothing when that takes long, for the one who answers can look it up too.</summary>
    private async Task<IReadOnlyList<Pick>> LookUp(string words, string? named, Task<ScreenNow?> here)
    {
        var (page, from) = (_page, Environment.TickCount64);
        try
        {
            // More of each than is shown when it is sorted by where they are.
            var app = Nearby.Of(named, await here);
            var found = Nearby.Sort(await _host.Guide.Find(words, named == "youtube" ? PickKind.Video : null, app is null ? 8 : 24).WaitAsync(TimeSpan.FromSeconds(2.5)), words, app, 8);
            _host.Log($"looked up a name: {found.Count} found after {Environment.TickCount64 - from} ms");
            if (found.Count > 0 && _page == page) page?.Found(new("Found", [.. found.Select(p => (p, ""))]));
            return found;
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or OperationCanceledException or TimeoutException or System.IO.IOException) { _host.Log($"looked up a name: {e.GetType().Name} after {Environment.TickCount64 - from} ms"); return []; }
    }

    /// <summary>It can't answer. Then a name is searched for, unless its matches are there already or that would end a film.</summary>
    private void Failed(TalkScreen page, Trouble e)
    {
        _host.Log($"no answer: {e.Note}{(page.HasFound ? ", what was looked up stays" : "")}");
        page.Ended(e);
        if (_settings.Aloud) Speak(e.Message);
        if (_name is null || page.HasFound || _host.Playing) return;
        _host.Tell("Assistant", e.Message, MenuIcons.About);
        SearchInstead();
    }
    internal bool CanSearch => !_host.Playing;
    internal async void SearchInstead()
    {
        var asked = VibeCast.Core.SpokenRequest.Read(_asked);
        _host.ShowOver(null);
        if (await _host.Guide.Search(asked.Words.Length > 0 ? asked.Words : _asked, asked.App) is { } wrong) _host.Tell("Assistant", wrong, MenuIcons.About);
    }

    private Talk Begin(IMind mind)
    {
        var tools = _tools = new Toolbox(_host.Guide, () => new(_settings.History, _settings.Screen, _settings.Pictures)) { Sees = mind.Sees, Put = PutNow, Act = Start, Move = Go, Seek = SearchIn, Pop = Pop, Popups = () => _pops?.By, Asked = () => _asked, Log = _host.Log };
        var talk = new Talk(mind, tools);
        _ = Warm();
        bool Now() => _talk == talk && _page is not null;
        tools.Changed += () => { if (Now()) _leaves = true; };
        tools.TakenBack += () => { if (Now()) _undone = true; };
        tools.Shows += s => { if (Now()) _page!.Show(s); };
        tools.Offers += r => { if (Now()) _page!.Offer(r); };
        tools.Refused += w => { if (Now()) _page!.Refuse(w); };
        talk.Doing += d => { if (Now()) _page!.Doing(d); };
        talk.Says += t => { if (!Now()) return; _answer.Append(t); _page!.Write(t); if (_settings.Aloud) foreach (var s in _sentences.Add(t)) Speak(s); };
        talk.Ended += e =>
        {
            _last = DateTime.UtcNow;
            if (_talk == talk && e is null && _answer.Length > 0) { _past.Add((_asked, _answer.ToString())); if (_past.Count > 12) _past.RemoveAt(0); }
            if (e is null) _host.Log($"answered in {talk.Turns} turns, the first of it after {talk.Waited} ms, by {_with}: {talk.Steps}");
            if (!Now()) return;
            if (_undone && e is null) { _host.Log("it was taken back"); Undone(); return; }
            if (_settings.Aloud && e is null && _sentences.Rest() is { } rest) Speak(rest);
            if (e is not null) { Failed(_page!, e); return; }
            _page!.Ended(e);
            if (e is null && _leaves) LeaveSoon();
        };
        return talk;
    }

    /// <summary>Which models the plan of the person has. Asked for once, and again after a sign-in.</summary>
    internal (string Id, string Name)[] PlanModels { get; private set; } = [];
    internal async Task LoadPlanModels() => PlanModels = [.. await _plan.Models(CancellationToken.None)];
    /// <summary>For the settings, which show them once they are there.</summary>
    internal async void NeedPlanModels()
    {
        if (!UsesPlan || _settings.Plan is null || PlanModels.Length > 0 || _asksModels) return;
        _asksModels = true;
        try { await LoadPlanModels(); }
        catch (Trouble) { }
        finally { _asksModels = false; }
    }
    private bool _asksModels;

    /// <summary>The first suggestions need the library and the catalogue. They are read while the first answer is still being thought of.</summary>
    private async Task Warm()
    {
        try { await _host.Guide.Suggest(new PickWish { Most = 1 }); }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or TimeoutException or System.IO.IOException) { }
    }

    /// <summary>For the packs and games of Discover. What they watched goes along only when they allowed that.</summary>
    private async Task<IReadOnlyList<Suggestion>> Named(SuggestWish wish, CancellationToken ct)
    {
        try
        {
            var began = Environment.TickCount64;
            if (UsesPlan && PlanModels.Length == 0 && AssistantSettings.Standin is null) await LoadPlanModels();
            var seen = _settings.History ? await _host.Guide.Seen(24, ct) : [];
            var mind = await Task.Run(() => Mind(Suggester.Brief), ct);
            var all = await Suggester.Of(mind, Suggester.Ask(wish, DateTime.Now, seen), ct);
            _host.Log($"named {all.Count} titles for a game after {Environment.TickCount64 - began} ms");
            return all;
        }
        catch (Exception e) when (e is Trouble or System.Net.Http.HttpRequestException or TimeoutException or System.IO.IOException) { _host.Log($"named no titles for a game: {Why(e)}"); return []; }
    }

    /// <summary>For what somebody wants to play for in their own words. The names of their games go along when games can be won.</summary>
    private async Task<WishPlan?> Planned(PlanWish wish, CancellationToken ct)
    {
        string? wrong = null;
        var seen = _settings.History ? await _host.Guide.Seen(24, ct) : [];
        if (await Once(Planner.Brief, Planner.Ask(wish, DateTime.Now, seen), "a plan for a pack", ct, t => wrong = t.Message) is not { } answer) return new() { Wrong = wrong };
        var plan = Planner.Read(answer, wish);
        _host.Log(plan.TakenBack ? "a plan for a pack: it was taken back" : $"a plan for a pack: {plan.Titles.Count} titles, {plan.Searches.Count} searches, {plan.Games.Count} games, {plan.Groups.Count} groups");
        return plan;
    }
    private async Task<IReadOnlyList<Judged>?> Judges(JudgeWish wish, CancellationToken ct)
    {
        if (await Once(Planner.JudgeBrief, Planner.Ask(wish), "a look at videos", ct) is not { } answer || Planner.ReadJudged(answer, wish) is not { } all) return null;
        _host.Log($"a look at videos: {all.Count} of {wish.Found.Count} fit, {string.Join(" and ", all.GroupBy(a => a.Group).OrderBy(g => g.Key).Select(g => g.Count()))} in each group, {all.Count(a => a.Why.Length > 0)} with a reason");
        return all;
    }

    private static string Why(Exception e) => e is Trouble t ? t.Note : e.GetType().Name;

    /// <summary>One question that nobody sees. Null when there is no answer.</summary>
    private async Task<string?> Once(Brief brief, string ask, string about, CancellationToken ct, Action<Trouble>? fails = null, IReadOnlyList<Picture>? pictures = null)
    {
        var began = Environment.TickCount64;
        try
        {
            if (UsesPlan && PlanModels.Length == 0 && AssistantSettings.Standin is null) await LoadPlanModels();
            var mind = await Task.Run(() => Mind(brief), ct);
            var answer = await Suggester.Answer(mind, ask, ct, pictures);
            _host.Log($"{about} after {Environment.TickCount64 - began} ms");
            return answer;
        }
        catch (Exception e) when (e is Trouble or System.Net.Http.HttpRequestException or TimeoutException or System.IO.IOException) { _host.Log($"{about}: {Why(e)}, after {Environment.TickCount64 - began} ms"); if (e is Trouble t) fails?.Invoke(t); return null; }
    }

    private string _with = ""; // The model and how much it thinks, for the log.
    private IMind Mind() => Mind(null);
    /// <param name="own">For a conversation that is about something else.</param>
    private IMind Mind(Brief? own)
    {
        var service = Service ?? throw new Trouble("Choose who answers in the settings first.", true);
        var along = service.From?.SaysAlong ?? service.Id == "claude";
        var brief = own ?? new Brief(along ? Briefing.Along : Briefing.Text, Toolbox.All(_host.Guide.Genres, along), _settings.Internet);
        var model = _settings.Model(service, PlanModels) is { Length: > 0 } m ? m : throw new Trouble("Your ChatGPT plan has no model for this right now.", true);
        var effort = Paces.Effort(model, _settings.Pace);
        if (own is null) _with = service.From is null ? $"{model}, {effort}{(_settings.Fast && service.Id.StartsWith("chatgpt", StringComparison.Ordinal) ? ", fast mode" : "")}" : model;
        if (service.From is { } from) return from.Ready() ? from.Begin(brief, model) : throw new Trouble($"{service.Name} isn't ready. See the settings of the assistant.", true);
        var (key, other) = ("", AssistantSettings.Standin);
        if (other is not null) key = "stand-in";
        else if (service.Key is { } name) key = (_settings.Keys.TryGetValue(name, out var kept) ? _host.Unprotect(kept) : null) ?? throw new Trouble($"There is no key for {service.Said} yet. Add it in the settings.", true);
        return service.Id switch
        {
            "claude" => new Claude(key, model, brief, other, effort),
            "gemini" => new Gemini(key, model, brief, other ?? Gemini.Address, effort),
            "chatgpt" => new Responses(new("ChatGPT", other ?? ChatGptPlan.Api, _ => Task.FromResult(key)) { Effort = effort, Fast = _settings.Fast }, model, brief),
            "chatgpt-plan" => new Responses(new("ChatGPT", other ?? ChatGptPlan.Api, other is null ? _plan.Key : _ => Task.FromResult(key)) { Plan = true, Effort = effort, Fast = _settings.Fast }, model, brief),
            _ => new Responses(new("Grok", other ?? "https://api.grok.com/v1", _ => Task.FromResult(key)) { Effort = effort }, model, brief),
        };
    }

    /// <summary>Has the code of the page compiled ahead and aside, or the first question would hold up everything that moves for a moment. Runs none of it.</summary>
    private static void Prepare()
    {
        foreach (var type in typeof(AssistantPlugin).Assembly.GetTypes().Where(t => !t.ContainsGenericParameters))
            foreach (var m in type.GetMembers(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).OfType<MethodBase>())
                if (!m.IsAbstract && !m.ContainsGenericParameters && m != type.TypeInitializer)
                    try { System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(m.MethodHandle); }
                    catch (Exception e) when (e is IOException or TypeLoadException or ArgumentException or NotSupportedException or BadImageFormatException or MissingMemberException) { }
    }

    // ---- A key ----

    private System.Windows.Threading.DispatcherTimer? _keys;
    internal bool Waits => _keys is not null;

    /// <summary>After somebody asked for a key: takes the first one that is copied from now on. Nothing else that is copied is kept or looked at further.</summary>
    internal void AwaitKey(Service of, Action<string> take)
    {
        StopKeys();
        var (until, before) = (DateTime.UtcNow.AddMinutes(10), Copied());
        _keys = new() { Interval = TimeSpan.FromSeconds(1) };
        _keys.Tick += (_, _) =>
        {
            if (DateTime.UtcNow > until || Service != of) { StopKeys(); return; }
            var now = Copied().Trim();
            if (now == before.Trim() || !of.Keyed.Begins.Any(b => now.StartsWith(b, StringComparison.Ordinal)) || !Assist.Service.IsKey(now)) return;
            StopKeys();
            take(now);
        };
        _keys.Start();
    }
    private void StopKeys() { _keys?.Stop(); _keys = null; }

    internal static string Copied()
    {
        // Another program may have it open just now.
        try { return Clipboard.ContainsText() ? Clipboard.GetText() : ""; }
        catch (System.Runtime.InteropServices.COMException) { return ""; }
    }

    // ---- Aloud ----

    private bool UsesNatural => _settings.Aloud && _settings.Speaks?.StartsWith(Speaker.OfWindows, StringComparison.Ordinal) != true;
    /// <summary>Has the natural voice here before it is needed. Only for somebody who uses the assistant.</summary>
    internal void FetchVoice() { if (_settings.Ready && UsesNatural && AssistantSettings.Standin is null) Natural.Fetch(); }

    private void Speak(string sentence)
    {
        if (_speaker is null)
        {
            _speaker = new(Natural, _host.Log);
            _speaker.Talks += on => _host.Later(() => { Talking = on; _page?.Talks(on); });
        }
        (_speaker.Voice, _speaker.Speed, _speaker.Level) = (_settings.Speaks, _settings.Speed, _settings.Level);
        _speaker.Say(sentence);
    }
    /// <summary>What VibeCast itself has to say, such as why it heard nothing.</summary>
    private void ReadOut(string sentence)
    {
        if (!_settings.Ready || !_settings.Aloud || string.IsNullOrWhiteSpace(sentence)) return;
        Hush();
        Speak(sentence);
    }
    internal void Hush() { _speaker?.Hush(); Talking = false; }
    internal void TrySpeech() { Hush(); Speak("This is how I sound. What are you in the mood for?"); }

    // ---- What the page does ----

    /// <summary>Asks for all that the person said yes to, a few at a time.</summary>
    internal async Task StartAll(Batch batch, Action changed)
    {
        using var gate = new SemaphoreSlim(3);
        await Task.WhenAll(batch.All.Where(e => e.Taken).Select(async e =>
        {
            await gate.WaitAsync();
            // Also when the page is closed meanwhile: they said yes to all of it.
            try { e.Wrong = await _host.Guide.Download(e.Pick, e.Option); }
            catch (Exception x) when (x is System.Net.Http.HttpRequestException or OperationCanceledException or TimeoutException or System.IO.IOException) { e.Wrong = "It didn't answer. Look at the downloads before you try again."; }
            finally { gate.Release(); }
            changed();
        }));
        var (taken, wrong) = (batch.All.Where(e => e.Taken).ToList(), batch.All.Count(e => e.Wrong is not null));
        _did.Add($"pressed the button, which started {taken.Count - wrong} downloads{(wrong > 0 ? $", while {wrong} could not be started" : "")}");
        _host.Log($"{taken.Count} downloads asked for, {wrong} not started");
        if (_page is null) _host.Tell("Assistant", wrong == 0 ? $"{taken.Count} downloads were started." : $"{taken.Count - wrong} downloads were started, and {wrong} could not be.", MenuIcons.Update);
    }

    /// <summary>Null when that can't be told right now.</summary>
    internal async Task<IReadOnlyList<DownloadNow>?> Downloads(CancellationToken ct)
    {
        try { return await _host.Guide.Downloading(ct).WaitAsync(TimeSpan.FromSeconds(20), ct); }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or OperationCanceledException or TimeoutException or System.IO.IOException) { return null; }
    }

    /// <summary>A button was pressed, so the page stays until they close it.</summary>
    internal void Used() { _last = DateTime.UtcNow; Stay(); }
    private void Stay() { _leaving?.Stop(); (_leaving, _opens) = (null, null); }

    /// <summary>Starts what the assistant chose for them, after a moment in which they see what it is. Back stops that, and OK starts it at once.</summary>
    private Task<string?> Start(Pick p, string how, Place? place)
    {
        if (how == "queue" || _page is null || _answer.Length == 0) return Do(p, how, place);
        _page.Show(new(how == "play" && p.Plays ? "Starting now" : "Opening now", [(p, "")]) { Starts = how == "play", Places = place is null ? null : new Dictionary<string, Place> { [p.Id] = place } });
        (_opens, _leaves) = ((p, how, place), true);
        return Task.FromResult<string?>(null);
    }

    /// <summary>Leaves for the search of an app. What was paused is left for it, so it stays paused.</summary>
    private async Task<string?> SearchIn(string words, string app)
    {
        (_resume, _goes) = (null, null);
        _host.ShowOver(null);
        if (await _host.Guide.Search(words, app) is not { } wrong) { _did.Add($"were taken to the search of {app} for “{words}”"); return null; }
        _host.Tell("Assistant", wrong, MenuIcons.About);
        return wrong;
    }

    /// <summary>Goes there at once, so that the picture is there behind the answer. It plays on when the page closes.</summary>
    private async Task<string?> Go(Place place, bool scene)
    {
        var at = place.At!.Value;
        if (await _host.Guide.Seek(at, false) is { } wrong) return wrong;
        if (scene && await Here() is { Title: { } title })
        {
            Went(title, _asked, place);
            _host.Log($"goes to a scene: {place.How}, {place.Others.Count} others");
            if (Landing.Why(place.How) is { } why) _host.Tell("Assistant", why, MenuIcons.About);
        }
        if (_page is null) return null;
        (_goes, _leaves) = (at, true);
        return null;
    }

    /// <summary>Lets them read or hear the answer first, and then see what they asked for.</summary>
    private void LeaveSoon()
    {
        var opens = _opens;
        Stay();
        _opens = opens;
        var (page, from) = (_page, Environment.TickCount64);
        var least = opens is null ? _answer.Length == 0 && _puts.Count > 0 ? 300 : Math.Clamp(1500 + _answer.Length * (_settings.Aloud ? 20 : 45), 1800, 9000) : Math.Clamp(1000 + _answer.Length * (_settings.Aloud ? 15 : 30), 1500, 4000);
        var leaving = _leaving = new() { Interval = TimeSpan.FromMilliseconds(150) };
        leaving.Tick += (_, _) =>
        {
            if (_page != page) { leaving.Stop(); return; }
            if (Environment.TickCount64 - from < least || _speaker?.Busy == true) return;
            Stay();
            if (opens is { } o) _ = Do(o.Pick, o.How, o.Place); else _host.ShowOver(null);
        };
        leaving.Start();
    }
    /// <summary>VibeCast understood by itself that they want nothing any more, and says so. False when nothing is being answered.</summary>
    private bool TakeBack()
    {
        if (_page is not { Thinks: true } page) return false;
        StopAnswer();
        if (page.Alone) _host.ShowOver(null);
        return true;
    }
    /// <summary>The one who answers understood it. A page that was only opened for this goes away again.</summary>
    private void Undone()
    {
        _undone = false;
        _page!.Ended(null);
        if (_page.Alone) { _host.ShowOver(null); _host.Tell("Okay, never mind", "", MenuIcons.Microphone); }
        else _page.Instead("Okay, never mind.");
    }
    private bool _undone;

    internal void StopAnswer() { Hush(); _talk?.Stop(); }
    internal void Again() => Ask(_asked, sound: _settings.SendsSound ? _sound : null);
    internal bool LimitReached(Trouble? t) => UsesPlan && t?.Message.Contains("no usage left", StringComparison.Ordinal) == true;
    internal void ShowSettings() { _host.ShowOver(null); _host.ShowSettings("Assistant"); }
    internal void Fresh() { Forget(); _host.ShowOver(null); Write(); }

    internal void Write() => _host.Write($"Ask {Who}", "Say what you're in the mood for, or ask something. The microphone button works here too.", "", 300, words =>
    {
        if (string.IsNullOrWhiteSpace(words)) return Task.FromResult<string?>("Write something first.");
        _host.Later(() => Ask(words.Trim()));
        return Task.FromResult<string?>(null);
    });

    internal void Allow(string what)
    {
        var (history, pictures) = (what == "history", what == "pictures");
        _host.ShowMenu(() =>
        [
            new("Allow", () => { if (history) _settings.History = true; else if (pictures) _settings.Pictures = true; else _settings.Screen = true; Save(); Ask(_asked, pictures ? "\n(They have just allowed you to see pictures of their Plex films.)" : history ? "\n(They have just allowed you to see what they watched.)" : "\n(They have just allowed you to see what is on the screen.)", _settings.SendsSound ? _sound : null); }) { Icon = MenuIcons.Check, Help = history ? $"What you watched and played, and when, goes to {Who} when a question needs it." : pictures ? SettingsList.PicturesHelp(Who) : $"When you ask, the app, title and subtitles of what's on go to {Who}. Pictures are asked for separately." },
            new("Not now", () => { }) { Icon = MenuIcons.Leave, Help = "Nothing changes. You can allow it later in the settings." },
        ], history ? "Send what I watched?" : pictures ? "Send pictures of the film?" : "Send what's on?");
    }

    internal void Menu(Pick p) => _host.ShowMenu(() =>
    {
        var all = new List<MenuItem>();
        if (p.Plays) all.Add(new("Play", () => _ = Does(p, "play"), Then.Leave) { Icon = MenuIcons.Play });
        if (!p.Plays || p.Kind == PickKind.Film) all.Add(new("Open its page", () => _ = Does(p, "page"), Then.Leave) { Icon = MenuIcons.About });
        if (_host.Guide.HasQueue) all.Add(new("Add to queue", () => _ = Does(p, "queue")) { Icon = MenuIcons.Rows });
        all.Add(new("More like this", () => Ask($"More like {p.Title}")) { Icon = MenuIcons.Plus });
        return all;
    }, p.Title);

    /// <summary>What OK does: films and series open their page, and the rest starts.</summary>
    internal void Choose(Pick p, bool starts = false, Place? place = null) => _ = Does(p, !starts && place is null && p.Kind is PickKind.Film or PickKind.Series ? "page" : "play", place);

    /// <summary>They chose it themselves, which the assistant hears of with the next question.</summary>
    internal async Task<string?> Does(Pick p, string how, Place? place = null)
    {
        // They were asked which one, or shown it, while they waited for something to go along with it. So that goes on, and the film isn't left or begun anew.
        if (how != "queue" && place is null && (_pops is { By.Waits: true } || _pops is null && Wording.IsPopups(_asked)) && await IsOn(p))
        {
            if (_pops is { } waiting) { waiting.By.Here(); _host.Log("popups: the one that was chosen is on already"); _host.ShowOver(null); return null; }
            _host.Log("popups: the one that was chosen is on already, and they are asked for again");
            Ask(_asked, $"\n(They have just chosen “{p.Title}”, which is on now. That is the one they mean. Call popups for it now, without next. Show and open nothing.)");
            return null;
        }
        _did.Add($"{how switch { "play" => "started", "queue" => "added to the queue", _ => "opened the page of" }} “{p.Title}”");
        return await Do(p, how, place);
    }

    private async Task<bool> IsOn(Pick p)
    {
        try { return await Toolbox.IsOn(_host.Guide, p, null, CancellationToken.None); }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or OperationCanceledException or TimeoutException or System.IO.IOException) { return false; }
    }

    internal async Task<string?> Do(Pick p, string how, Place? place = null)
    {
        if (how == "queue")
        {
            var no = await _host.Guide.Queue(p);
            if (no is not null) _host.Tell("Assistant", no, MenuIcons.About);
            return no;
        }
        if (how == "play" && !p.Plays)
        {
            var (page, opening) = (_page, _opening = new());
            p = await Toolbox.Theirs(_host.Guide, p, CancellationToken.None);
            if (_opening != opening || _page != page) return null;
        }
        if (how == "play" && p.Plays && place is { Sure: false })
        {
            // From a card. It is looked for while they still see that card, and nothing opens before it is found.
            var (page, opening) = (_page, _opening = new());
            page?.Doing("Finding that part");
            if (await Landing.Ahead(_host.Guide, p, place, CancellationToken.None) is { } ahead) place = ahead.Place;
            if (_opening != opening || _page != page) return null; // They closed it, or chose something else.
            page?.Doing(null);
        }
        // Whatever was paused is left for this, so it stays paused.
        (_resume, _goes) = (null, null);
        var (asked, sought) = (_asked, _sought);
        var before = place is null ? null : (await _host.Guide.Now()).Title;
        _host.ShowOver(null);
        // What can't be read ahead plays unseen until it is at that part.
        var ready = place is { Sure: false } ? new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) : null;
        var wrong = how != "play" ? await _host.Guide.Open(p) : place is null ? await _host.Guide.Play(p) : await _host.Guide.Play(p, place.At, ready?.Task);
        if (wrong is not null) { ready?.SetResult(); _host.Tell("Assistant", wrong, MenuIcons.About); }
        else if (ready is not null) _ = Land(p, place!, before, asked, sought, ready);
        else if (place is not null)
        {
            Went(p.Title, asked, place);
            if (Landing.Why(place.How) is { } why) _host.Tell("Assistant", why, MenuIcons.About);
        }
        return wrong;
    }

    private object? _opening;
    private CancellationTokenSource? _landing;
    private bool _sought; // This question is about finding a part that the words didn't find.

    /// <summary>Goes to the part they asked about once it plays, so that they don't have to.</summary>
    private async Task Land(Pick p, Place place, string? before, string asked, bool sought, TaskCompletionSource ready)
    {
        _landing?.Cancel();
        var landing = _landing = new CancellationTokenSource();
        if (!p.Plays) _host.Tell("Assistant", "Choose where to watch it. Once it plays, it goes to the part you asked about.", MenuIcons.Play);
        try
        {
            var saw = "nothing to look in";
            var (how, at) = await Landing.Go(_host.Guide, p, place, before, landing.Token, saw: s => saw = s, stands: () => ready.TrySetResult(), found: f => place = f);
            ready.TrySetResult();
            if (_landing != landing) return;
            _host.Log($"a part of what was opened: {how}, {saw}");
            if (how is Landed.There or Landed.Near or Landed.Unsure) Went(p.Title, asked, place with { At = at, How = how });
            // The one who answers can read all of it, when they allow that. Only once for each question.
            if (how == Landed.Lost && _settings.Screen && !sought && _page is null)
            {
                Ask(asked, $"\n(“{p.Title}” was opened for this and plays now, from the beginning. The words you gave don't fit a part of it. Find the part with scenes, without words, and go there with go_to. Don't open it again. If it isn't in there, say so in one sentence.)");
                _sought = true;
            }
            else if (Landing.Why(how) is { } why) _host.Tell("Assistant", why, MenuIcons.About);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or TimeoutException or System.IO.IOException) { }
        finally { ready.TrySetResult(); }
    }

    private void Closed(TalkScreen page)
    {
        if (_page != page) return;
        _page = null;
        _sound = null;
        _last = DateTime.UtcNow;
        StopAnswer();
        Stay();
        var (resume, goes) = (_resume, _goes);
        (_resume, _goes, _leaves) = (null, null, false);
        _opens = null;
        if (goes is { } at) _ = PlayFrom(at, resume); else resume?.Invoke();
        foreach (var p in _puts.ToList()) _ = Puts(p);
        _puts.Clear();

        async Task Puts(VibeCast.Core.Popup p) { string? not = null; for (var tries = 0; tries < 8; tries++) { await Task.Delay(400); if ((not = await PutNow(p)) is null) return; } _host.Log($"popup: {not}"); }
    }

    private async Task PlayFrom(TimeSpan at, Action? resume)
    {
        if (await _host.Guide.Seek(at, true) is not null) resume?.Invoke();
    }
}
