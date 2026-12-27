using System.IO;
using System.Text.Json;

namespace VibeCast.Assist;

/// <summary>One of those who can answer, as it is offered in the settings.</summary>
/// <param name="Key">Under which its key is kept. Null when it is signed in to instead.</param>
internal sealed record Service(string Id, string Name, string Said, string? Key, (string Id, string Name)[] Models, string About, string Where)
{
    /// <summary>Brought by another plugin.</summary>
    public Answerer? From { get; init; }
    public static Service[] All { get; private set; } = [];
    public static void Bring(Answerer a) => All = [.. All.Where(s => s.Id != a.Id), new(a.Id, a.Name, a.Said, null, a.Models, a.About, "") { From = a }];
    public static void OnlyOwn() => All = Own;
    static Service() => All = Own;
    private static readonly Service[] Own =
    [
        new("claude", "Claude", "Claude", "claude",
            [("claude-opus-5-6", "Opus 5.6"), ("claude-sonnet-5-6", "Sonnet 5.6, cheaper"), ("claude-haiku-5-5", "Haiku 5.5, fast and by far the cheapest"), ("claude-fable-5-2", "Fable 5.2, the most capable and the dearest")],
            "With a key from Anthropic, which is paid by use. Anthropic doesn't let a Claude plan sign in to other apps, but the Max, Ultra and Team plans include monthly credit for such a key.", "platform.claude.com"),
        new("chatgpt-plan", "ChatGPT with your plan", "ChatGPT", null, [],
            "You sign in with ChatGPT, and questions count towards what your plan includes. No key is needed.", "chatgpt.com"),
        new("chatgpt", "ChatGPT with a key", "ChatGPT", "openai",
            [("gpt-6.1-terra", "GPT-6.1 Terra"), ("gpt-6.2-sol", "GPT-6.2 Sol, more capable"), ("gpt-6-luna", "GPT-6 Luna, the cheapest"), ("gpt-6.3-astra", "GPT-6.3 Astra, the most capable and the dearest")],
            "With a key from OpenAI, which is paid by use.", "platform.openai.com"),
        new("gemini", "Gemini", "Gemini", "gemini",
            [("gemini-helium", "Helium"), ("gemini-3.8-flash", "3.8 Flash, cheaper"), ("gemini-4-neon", "Neon, more capable"), ("gemini-4-carbon", "Carbon, the most capable and the dearest")],
            "With a key from Google. A free key has a small limit, can't search the internet, and Google uses what is sent with it to improve its products. A paid key is paid by use, and the AI Pro and Ultra plans include monthly credit for one.", "aistudio.google.com"),
        new("grok", "Grok", "Grok", "xai",
            [("grok-4.3", "Grok 4.3"), ("grok-4.7", "Grok 4.7, more capable")],
            "With a key from xAI, which is paid by use.", "console.x.ai"),
    ];
    /// <summary>Why it can't be sent a recording, or null when this model takes one. As their documentation has it in December 2026.</summary>
    public string? Deaf(string model) => Id switch
    {
        "gemini" => null,
        "chatgpt" => model == "gpt-6.3-astra" ? null : "Of the ChatGPT models, only GPT-6.3 Astra takes recordings. Choose it under Model to use this.",
        "chatgpt-plan" => "OpenAI doesn't take recordings with a ChatGPT plan. It does with a key and the model GPT-6.3 Astra.",
        _ => $"{Said} takes text and no recordings. Gemini takes them, and so does ChatGPT with a key and the model GPT-6.3 Astra.",
    };
    /// <summary>Where a key is made, and how each one begins.</summary>
    public (string Page, string[] Begins) Keyed => Id switch
    {
        "claude" => ("https://platform.claude.com/keys/api-keys", ["sk-ant-api"]),
        "chatgpt" => ("https://platform.openai.com/api-keys", ["sk-"]),
        "gemini" => ("https://aistudio.google.com/api-keys", ["AIza", "AQ."]),
        "grok" => ("https://console.x.ai", ["xai-"]),
        _ => ($"https://{Where}", []),
    };
    public static bool IsKey(string text) => text.Length is >= 16 and <= 400 && !text.Any(c => char.IsWhiteSpace(c) || char.IsControl(c));
    public static Service? Of(string? id) => All.FirstOrDefault(s => s.Id == id);
}

/// <summary>What one person has chosen. Keys are encrypted for the Windows user, and are never written anywhere else.</summary>
internal sealed class AssistantSettings
{
    public string? Service { get; set; }
    public Dictionary<string, string> Models { get; set; } = [];
    public Dictionary<string, string> Keys { get; set; } = [];
    public string? Plan { get; set; }
    /// <summary>Was told once that the ChatGPT plan is used. OpenAI wants that said at the first sign-in, and not again.</summary>
    public bool PlanTold { get; set; }
    public bool Aloud { get; set; } = true;
    /// <summary>One of <see cref="NaturalVoice"/>, or one of Windows behind <see cref="Speaker.OfWindows"/>. Until 0.2 there were only those of Windows, kept as Voice, which is left aside.</summary>
    public string? Speaks { get; set; }
    public string? Loud { get; set; }
    public static readonly (string Id, string Name, double Level)[] Levels = [("quiet", "Quiet", -33), ("normal", "Normal", -27), ("loud", "Loud", -21)];
    [System.Text.Json.Serialization.JsonIgnore] public double Level => Levels.FirstOrDefault(l => l.Id == Loud, Levels[1]).Level;
    public double Speed { get; set; } = 1;
    /// <summary>Only when it is called by its name.</summary>
    public bool ByName { get; set; }
    /// <summary>Only a name, such as "Inception", is left to VibeCast's own search.</summary>
    public bool NamesSearch { get; set; }
    public bool Internet { get; set; } = true;
    /// <summary>Whether answers come soon or are thought through.</summary>
    [System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))] public Pace Pace { get; set; }
    /// <summary>ChatGPT answers sooner, for more of the plan or the credit.</summary>
    public bool Fast { get; set; }
    /// <summary>What was watched and played may be sent. Off until the person turns it on.</summary>
    public bool History { get; set; }
    /// <summary>What is on the screen may be sent. Off until the person turns it on.</summary>
    public bool Screen { get; set; }
    /// <summary>Pictures of films and series in Plex may be sent. Off until the person turns it on.</summary>
    public bool Pictures { get; set; }
    /// <summary>Popups may be heard.</summary>
    public bool PopupSounds { get; set; } = true;

    /// <summary>The services that may be sent recordings. Each is allowed by itself, for yes to one of them is not yes to another.</summary>
    public HashSet<string> Hears { get; set; } = [];
    /// <summary>What is said goes to the one who answers as a recording.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool SendsSound => Assist.Service.Of(Service) is { } s && Hears.Contains(s.Id) && s.Deaf(Model(s)) is null;

    private string _file = "";
    public static AssistantSettings Load(string folder, Action<string> log)
    {
        var file = Path.Combine(folder, "assistant.json");
        AssistantSettings? s = null;
        try { if (File.Exists(file)) s = JsonSerializer.Deserialize<AssistantSettings>(File.ReadAllText(file)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { log($"the settings can't be read: {e.GetType().Name}"); }
        s ??= new();
        s._file = file;
        return s;
    }

    public void Save(Action<string> log)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file + ".new", JsonSerializer.Serialize(this));
            File.Move(_file + ".new", _file, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log($"the settings can't be saved: {e.GetType().Name}"); }
    }

    /// <summary>The model they chose themselves, or the one that goes with the pace.</summary>
    /// <param name="has">Those that a plan has, which only its service can tell.</param>
    public string Model(Service s, (string Id, string Name)[]? has = null) => Models.GetValueOrDefault(s.Id) ?? Paces.Model(s.Id, s.Models.Length > 0 ? s.Models : has ?? [], Pace);
    /// <summary>A stand-in for the services on this PC, for tests: see tools/standin.py. It gets no key.</summary>
    public static readonly string? Standin = Environment.GetEnvironmentVariable("VIBECAST_ASSISTANT") is { } s && s.StartsWith("http://127.0.0.1:", StringComparison.Ordinal) ? s : null;
    /// <summary>It can answer.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Ready => Standin is not null && Service is not null || Assist.Service.Of(Service) is { } s && (s.From is { } from ? from.Ready() : s.Key is { } key ? Keys.ContainsKey(key) : Plan is not null);
}
