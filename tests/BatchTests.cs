using System.Text.Json.Nodes;
using Xunit;

namespace VibeCast.Assist;

public class BatchTests
{
    private readonly FakeGuide _guide = new();
    private readonly List<Shelf> _shown = [];
    private readonly List<string> _said = [];
    private static readonly (string, string)[] All = [("1080p", "Upgrade to 1080p"), ("movie-ultra-quality", "Upgrade to 4K Remux"), ("movie-4k", "Upgrade to 4K")];

    private Toolbox Box(double seconds = 5)
    {
        var box = new Toolbox(_guide, () => default) { Checks = TimeSpan.FromSeconds(seconds) };
        box.Shows += _shown.Add;
        box.Says += _said.Add;
        return box;
    }
    private static Wants Want(string name, string input = "{}") => new("1", name, (JsonObject)JsonNode.Parse(input)!);
    private void Has(int n, string quality, string title = "", params (string, string)[] options)
    {
        var p = FakeGuide.Film(n) with { Quality = quality, Title = title.Length > 0 ? title : $"Film {n}" };
        _guide.Library.Add(p);
        _guide.Offered[p.Id] = new($"movie:{n}", options, null);
    }

    [Theory, InlineData("4k", "movie-4k"), InlineData("remux", "movie-ultra-quality"), InlineData("1080p", "1080p"), InlineData("best", "movie-4k"), InlineData("download", null), InlineData("missing", null)]
    public void TheOptionIsTheOneTheyAskedFor(string wish, string? id) => Assert.Equal(id, Batch.Fits(All, wish)?.Id);

    [Fact]
    public void WithoutAPlainCopyTheBetterOneIsDownloaded()
    {
        Assert.Equal("movie", Batch.Fits([("movie-4k", "Download in 4K"), ("movie", "Download")], "download")?.Id);
        Assert.Equal("tv", Batch.Fits([("tv", "Download seasons 2 and 3")], "download")?.Id);
        Assert.Null(Batch.Fits([("movie-ultra-quality", "Upgrade to 4K Remux")], "4k")); // Much larger than what they said.
    }

    [Fact]
    public async Task AllFilmsOfSomebodyAreOfferedAndNoneIsStarted()
    {
        Has(1, "1080p", "", All); Has(2, "4K", "", All); Has(3, "SD", "", All); Has(4, "720p");
        _guide.Library.Add(FakeGuide.Film(5));
        _guide.Offered["film:5"] = new("movie:5", All, new("movie:5", FakeGuide.Film(5), 0.4, "Downloading 40%", false));
        var r = await Box().Run(Want("prepare_downloads", """{"person":"Clint Eastwood","to":"4k"}"""), default);
        Assert.True(r.Ends);
        Assert.Contains("Nothing has started", r.Text);
        Assert.DoesNotContain(_guide.Asked, a => a.StartsWith("download"));
        Assert.Equal(["Already on its way", "Upgrade 2 films to 4K"], _shown.Select(s => s.Title));
        var b = _shown[1].Batch!;
        Assert.False(b.Started);
        Assert.Equal(["film:1", "film:3"], b.All.Select(e => e.Pick.Id));
        Assert.Equal("1 already in 4K  ·  1 without such a copy on offer", b.Rest);
        Assert.Contains("160 GB", b.Note);
        Assert.Contains("Each old copy is deleted once its new one is in place.", _said.Single());
        Assert.Contains("old copy is deleted", r.Text);
        b.All[0].Taken = false;
        Assert.Equal("Upgrade to 4K", b.Button);
        Assert.Equal("The old copy is deleted once the new one is in place.", b.Replaces);
        b.All[1].Wrong = "Not on offer"; // Not started, so nothing goes.
        Assert.Equal("", b.Replaces);
        Assert.Single(_said);
    }

    [Fact]
    public void ADownloadOfSomethingNewDeletesNothing() =>
        Assert.Equal("", new Batch([new(FakeGuide.Film(1), "movie-4k", "Download in 4K", "movie:1")]).Replaces);

    [Fact]
    public async Task WhatDoesNotAnswerInTimeIsLeftOut()
    {
        Has(1, "1080p", "", All); Has(2, "1080p", "Slow", All);
        var r = await Box(0.6).Run(Want("prepare_downloads", """{"person":"Clint Eastwood","to":"4k"}"""), default);
        Assert.Contains("1 that Reelhound didn't answer for", r.Text);
        Assert.Single(_shown.Single().Batch!.All);
    }

    [Fact]
    public async Task WithoutSayingWhichOrWithNothingConnectedNothingIsOffered()
    {
        Has(1, "1080p", "", All);
        Assert.True((await Box().Run(Want("prepare_downloads", """{"to":"4k"}"""), default)).Wrong); // Never the whole library by mistake.
        _guide.Downloader = null;
        Assert.Contains("Reelhound plugin", (await Box().Run(Want("prepare_downloads", """{"person":"A B","to":"4k"}"""), default)).Text);
        Assert.Empty(_shown);
    }

    [Fact]
    public async Task DownloadsShowHowFarTheyAre()
    {
        _guide.Coming.AddRange([new("movie:1", FakeGuide.Film(1), 0.42, "Downloading 42%", false), new("movie:2", FakeGuide.Film(2), 1, "In your Plex", true)]);
        var r = await Box().Run(Want("downloads"), default);
        Assert.Contains("Film 1: Downloading 42%", r.Text);
        var b = _shown.Single().Batch!;
        Assert.True(b is { Started: true, Goes: true });
        b.Take([new("movie:1", FakeGuide.Film(1), 1, "In your Plex", true)]);
        Assert.False(b.Goes);
    }
}
