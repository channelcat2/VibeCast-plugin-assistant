namespace VibeCast.Assist;

/// <summary>Whether answers should come soon or be thought through. Chooses the model, and how much it thinks.</summary>
internal enum Pace { Balanced, Fast, Smart }

internal static class Paces
{
    public static readonly (Pace Pace, string Name)[] All = [(Pace.Fast, "Fast"), (Pace.Balanced, "Balanced"), (Pace.Smart, "Smart")];

    /// <summary>The model for a service when the person chose none. Empty when it has none.</summary>
    /// <param name="models">Those the service has, in its own order.</param>
    public static string Model(string service, IReadOnlyList<(string Id, string Name)> models, Pace pace)
    {
        // By the family: a plan has its own versions of them, and new ones come.
        string[] wanted = (service, pace) switch
        {
            ("claude", Pace.Fast) => ["haiku", "sonnet"],
            ("claude", _) => ["opus"],
            ("chatgpt" or "chatgpt-plan", Pace.Fast) => ["luna", "terra"],
            ("chatgpt" or "chatgpt-plan", Pace.Balanced) => ["terra", "sol"],
            ("chatgpt" or "chatgpt-plan", Pace.Smart) => ["sol", "astra"],
            ("gemini", Pace.Smart) => ["neon"],
            ("grok", Pace.Smart) => ["grok-4.7"],
            _ => [],
        };
        foreach (var w in wanted)
            if (models.FirstOrDefault(m => m.Id.Contains(w, StringComparison.OrdinalIgnoreCase)) is { Id: { } id }) return id;
        return models.FirstOrDefault().Id ?? "";
    }

    /// <summary>How much that model thinks. Each takes only some of the levels, as their documentation has it in December 2026.</summary>
    public static string Effort(string model, Pace pace) => pace switch
    {
        Pace.Smart => "medium",
        Pace.Fast when model == "grok-4.3" => "none",
        Pace.Fast when model == "gemini-helium" => "minimal",
        _ => "low",
    };
}
