using System.Windows;
using VibeCast.Assist.Minds;

namespace VibeCast.Assist;

/// <summary>The section of the assistant in the settings.</summary>
internal static class SettingsList
{
    public static string HistoryHelp(string who) => $"Titles you watched in Plex, Netflix, Crunchyroll and other apps, and games you played, with when that was, the last episode and how far you got, are sent to {(who.Length > 0 ? who : "the one who answers")} when a question needs them. Nothing else of your history is sent, and you can turn it off at any time.";
    public static string ScreenHelp(string who) => $"The name of the app you are in always goes along with a question, so that {(who.Length > 0 ? who : "the one who answers")} looks there first. When this is on and a question is about what is on, so do its title, episode, description, cast, how far it is, and what was said until then if the subtitles can be read. After that, its title and place go along with the questions that follow. When you ask for a scene, or to check the quality, the lines of all its subtitles, its chapters or the details of the player go along too. Its sound is never sent, and pictures only if you turn those on.";
    public static string PicturesHelp(string who) => $"Single small pictures of the film, series or video from your Plex that is on go to {(who.Length > 0 ? who : "the one who answers")}: when you ask about something to be seen, and now and then for popups, so that they know what is there and can point at it. Never your screen, a camera, or anything from a streaming service. Popups with pictures cost a little more.";
    public static string SoundHelp(Service s) => $"The recording of your voice leaves this PC and goes to {s.Said} in place of the text, which understands names and accents better and may take a little longer. It is only what you say while you hold the microphone button, and only when the assistant answers: commands stay on this PC. VibeCast doesn't keep it.{(s.Id == "gemini" ? " With a free key, Google may use it to improve its products." : "")}";

    public static IEnumerable<Option> Of(AssistantPlugin a)
    {
        const string who = "Who answers", how = "How it answers", sees = "What it may see";
        var (host, s) = (a.Host, a.Settings);
        void Set(Action change, bool fresh = false) { change(); a.Save(); if (fresh) a.Forget(); }
        async void SignIn()
        {
            try
            {
                var hostId = await HostId(host);
                await a.Plan.SignIn(hostId, ChatGptPlan.Browse, CancellationToken.None);
                a.Forget();
                await a.LoadPlanModels();
                if (s.PlanTold) return;
                s.PlanTold = true;
                s.Save(host.Log);
                host.Tell("You're using your ChatGPT plan", "Questions to the assistant count towards it. You can see and limit that under Manage usage.", MenuIcons.Check);
            }
            catch (Trouble e) { host.Tell("Assistant", e.Message, MenuIcons.About); }
            catch (OperationCanceledException) { host.Tell("Assistant", "The sign-in took too long. Try again.", MenuIcons.About); }
        }
        yield return new(who, MenuIcons.Person, "Answered by", () => a.Service?.About ?? "Choose one. Each needs an account of your own there. You can change it at any time, and your keys stay until you remove them.")
        {
            Value = () => a.Service?.Name ?? "Nobody yet", Choices = () => ["Nobody", .. Service.All.Select(x => x.Name)], At = () => Array.FindIndex(Service.All, x => x.Id == s.Service) + 1,
            Pick = i =>
            {
                Set(() => s.Service = i == 0 ? null : Service.All[i - 1].Id, true);
                if (a.UsesPlan && s.Plan is null) SignIn(); // Nothing works before that, and nobody looks for another line to press.
            },
        };
        if (a.Service is { } service)
        {
            if (service.Key is { } key)
            {
                async void Take(string text)
                {
                    text = text.Trim();
                    if (!Service.IsKey(text)) { host.Tell("Assistant", "That doesn't look like a key. Copy only the key itself.", MenuIcons.About); return; }
                    Set(() => s.Keys[key] = host.Protect(text), true);
                    host.Tell("Assistant", $"The key for {service.Said} is saved.", MenuIcons.Check);
                    if (service.Id == "claude" && await Claude.Try(text, CancellationToken.None) is { } wrong) host.Tell("Assistant", wrong, MenuIcons.About);
                }
                yield return new(who, MenuIcons.Person, "Get a key", () => $"Opens {service.Where} in the browser of this PC. Sign in there, make a key and copy it. VibeCast looks at what you copy for ten minutes, takes the key by itself, and ignores everything else.")
                {
                    Value = () => a.Waits ? "Waiting for you to copy it" : s.Keys.ContainsKey(key) ? "Saved" : "None yet",
                    Do = () => { ChatGptPlan.Browse(service.Keyed.Page); a.AwaitKey(service, Take); },
                };
                yield return new(who, MenuIcons.Save, "Paste the key", () => $"For a key from {service.Where} that you have copied already. It is encrypted for your Windows account and sent to nobody but {service.Said}.{(s.Keys.ContainsKey(key) ? " There is one already, which this replaces." : "")}")
                {
                    Do = () =>
                    {
                        var text = AssistantPlugin.Copied();
                        if (text.Length == 0) host.Tell("Assistant", "Nothing is copied. Copy the key first.", MenuIcons.About); else Take(text);
                    },
                };
                if (s.Keys.ContainsKey(key)) yield return new(who, MenuIcons.Trash, "Remove the key", () => $"Deletes the key for {service.Said} from this PC. On {service.Where} it stays until you delete it there.") { Do = () => Set(() => s.Keys.Remove(key), true) };
            }
            else if (service.From is { } from) foreach (var o in from.Options(who)) yield return o;
            else
            {
                yield return new(who, MenuIcons.Person, "Continue with ChatGPT", () => "Use your ChatGPT plan. This opens OpenAI's own page in the browser of this PC, where you sign in and allow it. VibeCast never sees your password.") { Value = () => s.Plan is null ? "Not signed in" : "Using ChatGPT plan", Do = SignIn };
                if (s.Plan is not null)
                {
                    yield return new(who, MenuIcons.About, "Manage usage", () => "Opens chatgpt.com in the browser of this PC, where you see what your plan has left and can set a limit for VibeCast.") { Do = () => ChatGptPlan.Browse(ChatGptPlan.Usage) };
                    yield return new(who, MenuIcons.Leave, "Sign out", () => "VibeCast forgets the sign-in, and ChatGPT is told so.") { Do = async () => { a.Forget(); await a.Plan.SignOut(); } };
                }
            }
            var plan = service.Key is null && service.From is null;
            if (plan) a.NeedPlanModels();
            (string Id, string Name)[] Models() => plan ? a.PlanModels : service.Models;
            string Name(string id) => Models().FirstOrDefault(m => m.Id == id).Name?.Split(',')[0] ?? id;
            // Another plugin says itself which model goes first.
            var free = service.From is null ? 1 : 0;
            if (free == 1)
                yield return new(who, MenuIcons.Clock, "Speed", () => $"Fast answers soonest. Smart takes longer and thinks of better things, and uses up more. Balanced is in between. {(s.Models.ContainsKey(service.Id) ? "You chose a model yourself, so this only changes how long it thinks." : "This chooses the model, and how long it thinks.")}")
                {
                    Value = () => Paces.All.First(p => p.Pace == s.Pace).Name, Choices = () => [.. Paces.All.Select(p => p.Name)], At = () => Array.FindIndex(Paces.All, p => p.Pace == s.Pace),
                    Pick = i => Set(() => s.Pace = Paces.All[i].Pace, true),
                };
            if (plan ? s.Plan is not null : service.Models.Length > 0)
                yield return new(who, MenuIcons.Chip, "Model", () => "Automatic takes the one that goes with the speed. A question costs from a fraction of a cent to a few cents.")
                {
                    Choices = () => [.. free == 1 ? [Paces.Model(service.Id, Models(), s.Pace) is { Length: > 0 } now ? $"Automatic ({Name(now)})" : "Automatic"] : Array.Empty<string>(), .. Models().Select(m => m.Name)],
                    At = () => free == 1 && !s.Models.ContainsKey(service.Id) ? 0 : Math.Max(0, Array.FindIndex(Models(), m => m.Id == s.Model(service, a.PlanModels)) + free),
                    Pick = i => Set(() => { if (i < free) s.Models.Remove(service.Id); else if (Models().ElementAtOrDefault(i - free).Id is { } id) s.Models[service.Id] = id; }, true),
                };
        }
        if (a.Service?.Id is "chatgpt" or "chatgpt-plan")
            yield return new(how, MenuIcons.Clock, "Fast mode", () => $"ChatGPT works on your answers before others. It uses {(a.UsesPlan ? "more of your plan" : "more credit")} for each question. Models without it answer as usual.") { On = () => s.Fast, Do = () => Set(() => s.Fast = !s.Fast, true) };
        string[] ways = ["Everything I ask", "Wishes and questions", "When called by name"];
        yield return new(how, MenuIcons.Microphone, "When it answers", () => "“Everything I ask” sends all you say to the assistant, also when it is only a title. With “Wishes and questions” a title such as “Inception” is a plain search. Commands such as “pause” and “open Netflix” always work at once, and in a text box your words are typed.")
        {
            Value = () => ways[s.ByName ? 2 : s.NamesSearch ? 1 : 0], Choices = () => [.. ways], At = () => s.ByName ? 2 : s.NamesSearch ? 1 : 0, Pick = i => Set(() => (s.ByName, s.NamesSearch) = (i == 2, i == 1)),
        };
        if (a.Service is { } hearer)
            yield return hearer.Deaf(s.Model(hearer)) is { } why ? new(how, MenuIcons.Microphone, "Send my voice as a recording", () => why) { Value = () => "Not available", Do = () => { } }
                : new(how, MenuIcons.Microphone, "Send my voice as a recording", () => SoundHelp(hearer)) { On = () => s.Hears.Contains(hearer.Id), Do = () => Set(() => { if (!s.Hears.Remove(hearer.Id)) s.Hears.Add(hearer.Id); }, true) };
        yield return new(how, MenuIcons.Sound, "Read answers aloud", () => "The voice is made on this PC. Any button of the microphone or Pause makes it quiet.") { On = () => s.Aloud, Do = () => { Set(() => s.Aloud = !s.Aloud); if (!s.Aloud) a.Hush(); else a.FetchVoice(); } };
        if (s.Aloud)
        {
            (string Id, string Name)[] voices = [.. NaturalVoice.All.Select(v => (v.Id, v.Name)), .. Speaker.Voices.Select(v => (Speaker.OfWindows + v.Id, "Windows: " + v.Name))];
            int Now() => Math.Max(0, Array.FindIndex(voices, v => v.Id == s.Speaks));
            yield return new(how, MenuIcons.Person, "Voice", () => "The first ones sound natural. They are computer voices too, and need one download of 350 MB, which starts by itself. Those of Windows need none and sound simpler.")
            {
                Value = () => a.Natural.Status is { Length: > 0 } status && Now() < NaturalVoice.All.Length ? $"{voices[Now()].Name} · {status}" : voices[Now()].Name, Choices = () => [.. voices.Select(v => v.Name)], At = Now,
                Pick = i => { Set(() => s.Speaks = voices[i].Id); a.FetchVoice(); a.TrySpeech(); },
            };
            var levels = AssistantSettings.Levels;
            int Loud() => Math.Max(0, Array.FindIndex(levels, l => l.Id == (s.Loud ?? "normal")));
            yield return new(how, MenuIcons.Sound, "Volume of the voice", () => "Normal is about as loud as people talking in a film.") { Value = () => levels[Loud()].Name, Choices = () => [.. levels.Select(l => l.Name)], At = Loud, Pick = i => { Set(() => s.Loud = levels[i].Id); a.TrySpeech(); } };
            double[] speeds = [0.85, 1, 1.15, 1.3, 1.5];
            yield return new(how, MenuIcons.Clock, "Speed of the voice", () => "How fast it speaks.")
            {
                Value = () => $"{s.Speed:0.##}×", Choices = () => [.. speeds.Select(x => $"{x:0.##}×")], At = () => Math.Max(0, Array.IndexOf(speeds, s.Speed)), Pick = i => { Set(() => s.Speed = speeds[i]); a.TrySpeech(); },
            };
        }
        yield return new(sees, MenuIcons.Clock, "What I watched and played", () => HistoryHelp(a.Who)) { On = () => s.History, Do = () => Set(() => s.History = !s.History) };
        yield return new(sees, MenuIcons.Screen, "What's on the screen", () => ScreenHelp(a.Who)) { On = () => s.Screen, Do = () => Set(() => s.Screen = !s.Screen) };
        yield return new(sees, MenuIcons.Film, "Pictures of my Plex films", () => PicturesHelp(a.Who)) { On = () => s.Screen && s.Pictures, Do = () => Set(() => { s.Pictures = !(s.Screen && s.Pictures); if (s.Pictures) s.Screen = true; }) };
        yield return new(sees, MenuIcons.Wifi, "Search the internet", () => $"Lets it look up what is new and what it isn't sure of. {(a.Service?.Id == "gemini" ? "Works only with a paid key." : a.Service?.Id is "claude" or "chatgpt" ? "Each search costs one cent on top." : a.Service?.Id == "grok" ? "Each search costs half a cent on top." : "")}") { On = () => s.Internet, Do = () => Set(() => s.Internet = !s.Internet, true) };
        yield return new(sees, MenuIcons.About, "What is always sent", () => $"Your words as text, the time, and the titles that VibeCast finds for them, with their descriptions and whether they are in your library. When you ask for a pack with games in Play for it, the names of your games. Suggestions are sorted for your taste on this PC, and your history isn't sent for that. What was said and chosen in the conversation goes along until you start over. It can skip in what plays and choose its quality, subtitles, sound and speed, but it can't buy, delete or change anything else, or write to anybody.") { Do = () => { } }; // Without one, OK on it ended VibeCast up to 0.1.227.
    }

    /// <summary>Tells ChatGPT that it is the same PC the next time. A random number that says nothing else.</summary>
    private static async Task<string> HostId(IPluginHost host)
    {
        var file = System.IO.Path.Combine(host.Data, "host-id.txt");
        if (System.IO.File.Exists(file) && await System.IO.File.ReadAllTextAsync(file) is { Length: > 20 } id) return id.Trim();
        id = $"urn:uuid:{Guid.NewGuid()}";
        System.IO.Directory.CreateDirectory(host.Data);
        await System.IO.File.WriteAllTextAsync(file, id);
        return id;
    }
}
