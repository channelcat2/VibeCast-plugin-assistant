namespace VibeCast.Assist;

/// <summary>
/// Downloads that are offered together. The assistant can only put this in front of the person: it is started by their own button, or by a yes that is
/// recognised on this PC, and never by the one who answers.
/// </summary>
internal sealed class Batch(IReadOnlyList<Batch.Entry> all)
{
    /// <param name="Option">What the plugin that downloads calls it.</param>
    /// <param name="Key">Of its download, see <see cref="DownloadNow.Key"/>.</param>
    public sealed class Entry(Pick pick, string option, string label, string key)
    {
        public Pick Pick => pick;
        public string Option => option;
        public string Label => label;
        public string Key => key;
        public bool Taken { get; set; } = true;
        /// <summary>Why it could not be started.</summary>
        public string? Wrong { get; set; }
        public DownloadNow? Now { get; set; }
    }

    /// <summary>So many at most. More would be more than anybody looks through.</summary>
    public const int Most = 60;
    public IReadOnlyList<Entry> All => all;
    public bool Started { get; set; }
    /// <summary>What else was found, such as "3 already in 4K".</summary>
    public string Rest { get; init; } = "";
    /// <summary>When it was put on the screen. A press meant for something else that comes at that moment starts nothing.</summary>
    public long Since { get; set; }

    /// <summary>The words over the row.</summary>
    public string Title => !Started ? Count == 0 ? "Nothing chosen" : Button : all.Count(e => e.Taken && e.Now is { Done: true }) is var done and > 0 ? $"{done} of {On} in your Plex" : On == 1 ? "1 download" : $"{On} downloads";

    /// <summary>Takes over how far each is. What is not listed yet was only just asked for.</summary>
    public void Take(IReadOnlyList<DownloadNow> now) { foreach (var e in all) if (now.FirstOrDefault(d => d.Key == e.Key) is { } d) e.Now = d; }
    /// <summary>Something can still change.</summary>
    public bool Goes => Started && all.Any(e => e.Taken && e.Wrong is null && e.Now is not { Done: true });
    public int Count => all.Count(e => e.Taken);

    /// <summary>So many were really started.</summary>
    public int On => all.Count(e => e.Taken && e.Wrong is null);

    /// <summary>What the button says: "Upgrade 12 films to 4K".</summary>
    public string Button
    {
        get
        {
            var taken = all.Where(e => e.Taken).ToList();
            if (taken.Count == 1) return taken[0].Label;
            var label = taken.Select(e => e.Label).Distinct().ToList() is [var one] ? one : null;
            var what = taken.All(e => e.Pick.Kind == PickKind.Film) ? "films" : taken.All(e => e.Pick.Kind == PickKind.Series) ? "series" : "titles";
            return label?.Split(' ', 2) is [var verb, var rest] ? $"{verb} {taken.Count} {what} {rest}" : label is not null ? $"{label} {taken.Count} {what}" : $"Start {taken.Count} downloads";
        }
    }

    /// <summary>What they should know before they start it. How large a copy is only shows once one was found.</summary>
    public string Note => all.Any(e => e.Taken && e.Label.Contains("4K", StringComparison.Ordinal)) && Count is var n and > 0
        ? n == 1 ? "A film in 4K often takes 20 to 80 GB" : $"A film in 4K often takes 20 to 80 GB, so these may need up to {(n * 80 >= 1000 ? $"{n * 0.08:0.0} TB" : $"{n * 80} GB")}" : "";

    /// <summary>
    /// Said before they start it, and again when it has started, for a deleted copy doesn't come back. Radarr and Sonarr do it once the new copy is in place,
    /// and one that never arrives deletes nothing.
    /// </summary>
    public string Replaces => all.Count(e => e.Taken && e.Wrong is null && e.Label.StartsWith("Upgrade", StringComparison.Ordinal)) switch
    {
        0 => "", 1 => "The old copy is deleted once the new one is in place.", _ => "Each old copy is deleted once its new one is in place.",
    };

    public const string K4 = "4k", Remux = "remux", Hd = "1080p", Best = "best", Get = "download", Missing = "missing";
    public static readonly string[] Wishes = [K4, Remux, Hd, Best, Get, Missing];

    /// <summary>The option that is what they want, or null when that is not on offer.</summary>
    public static (string Id, string Label)? Fits(IReadOnlyList<(string Id, string Label)> options, string wish)
    {
        static bool Has(string label, string word) => label.Contains(word, StringComparison.OrdinalIgnoreCase);
        (string, string)? First(Func<(string Id, string Label), bool> is_) { foreach (var o in options) if (is_(o)) return o; return null; }
        bool Upgrade((string Id, string Label) o) => Has(o.Label, "upgrade");
        return wish switch
        {
            K4 => First(o => Has(o.Label, "4K") && !Has(o.Label, "remux")),
            Remux => First(o => Has(o.Label, "remux")),
            Hd => First(o => Has(o.Label, "1080")),
            Best => First(o => Upgrade(o) && Has(o.Label, "4K") && !Has(o.Label, "remux")) ?? First(Upgrade),
            Missing => First(o => Has(o.Label, "missing")),
            Get => First(o => Has(o.Label, "download") && !Has(o.Label, "4K")) ?? First(o => Has(o.Label, "download")),
            _ => null,
        };
    }

    public static string Size(long bytes) => bytes <= 0 ? "" : bytes >= 10_000_000_000 ? $"{bytes / 1e9:0} GB" : $"{bytes / 1e9:0.0} GB";
}
