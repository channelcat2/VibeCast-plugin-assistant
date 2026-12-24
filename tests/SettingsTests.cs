using Xunit;

namespace VibeCast.Assist;

public class SettingsTests
{
    [Fact]
    public void NothingIsSentUntilSomebodyAllowsIt()
    {
        var s = AssistantSettings.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")), _ => { });
        Assert.Null(s.Service);
        Assert.False(s.Ready || s.History || s.Screen);
    }

    [Fact]
    public void TheyAreKept()
    {
        var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var s = AssistantSettings.Load(folder, _ => { });
            (s.Service, s.History, s.Speed) = ("claude", true, 1.3);
            Assert.False(s.Ready); // Without a key.
            s.Keys["claude"] = "encrypted";
            s.Save(_ => { });
            var again = AssistantSettings.Load(folder, _ => { });
            Assert.True(again is { Ready: true, History: true, Screen: false, Speed: 1.3 });
            File.WriteAllText(Path.Combine(folder, "assistant.json"), "{ broken");
            Assert.Null(AssistantSettings.Load(folder, _ => { }).Service);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void ARecordingLeavesThePcOnlyWhereItWasAllowed()
    {
        var s = new AssistantSettings { Service = "gemini" };
        Assert.False(s.SendsSound);
        s.Hears.Add("gemini");
        Assert.True(s.SendsSound);
        s.Service = "chatgpt";
        s.Models["chatgpt"] = "gpt-6.3-astra";
        Assert.False(s.SendsSound); // Yes to one is not yes to another.
        s.Hears.Add("chatgpt");
        Assert.True(s.SendsSound);
        s.Models["chatgpt"] = "gpt-6.1-terra";
        Assert.False(s.SendsSound);
        foreach (var id in new[] { "claude", "grok", "chatgpt-plan" }) { s.Service = id; s.Hears.Add(id); Assert.False(s.SendsSound, id); }
    }

    [Fact]
    public void EachServiceCanBeChosen()
    {
        Assert.Equal(Service.All.Length, Service.All.Select(s => s.Id).Distinct().Count());
        foreach (var s in Service.All.Where(s => s.Key is not null)) Assert.True(s.Keyed is { Page: var page, Begins.Length: > 0 } && page.StartsWith($"https://{s.Where}", StringComparison.Ordinal), s.Id);
        foreach (var s in Service.All) Assert.True(s.Key is null || s.Models.Length > 0 && s.About.Length > 0, s.Id);
    }
}
