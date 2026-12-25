using System.Diagnostics;
using Xunit;
using Xunit.Abstractions;

namespace VibeCast.Assist;

public class VoiceTests(ITestOutputHelper output)
{
    private static Sound Tone(double loud, double pause = 0) => new([.. Enumerable.Range(0, 24000).Select(i => (float)(loud * Math.Sin(i / 10.0))), .. new float[(int)(24000 * pause)]], 24000);

    [Theory]
    [InlineData(0.9)]
    [InlineData(0.05)]
    public void EveryVoiceComesOutEquallyLoud(double loud)
    {
        var heard = Loudness.Read(Loudness.Wave(Tone(loud, 0.7), -27))!;
        Assert.Equal(24000, heard.Rate);
        Assert.InRange(Loudness.Of(heard), -27.3, -26.7);
    }

    [Fact]
    public void NothingIsDistortedAndSilenceStaysSilent()
    {
        Assert.InRange(Loudness.Read(Loudness.Wave(Tone(0.5), 0))!.Samples.Max(), 0.8, 0.9);
        Assert.All(Loudness.Read(Loudness.Wave(new(new float[4000], 16000), -27))!.Samples, x => Assert.Equal(0, x));
        Assert.Null(Loudness.Read([1, 2, 3]));
    }

    [Fact]
    public void EachVoiceIsThereOnceAndTheUsualVolumeIsNormal()
    {
        Assert.Equal(NaturalVoice.All.Length, NaturalVoice.All.Select(v => v.Number).Distinct().Count());
        Assert.Equal(-27, new AssistantSettings().Level);
        Assert.Equal(-33, new AssistantSettings { Loud = "quiet" }.Level);
    }

    /// <summary>With the real files, which are downloaded into the folder that VIBECAST_VOICE names. Without it there is nothing to test.</summary>
    [Fact]
    public async Task TheRealVoiceSpeaksEveryWord()
    {
        if (Environment.GetEnvironmentVariable("VIBECAST_VOICE") is not { Length: > 0 } folder) return;
        using var voice = new NaturalVoice(folder, output.WriteLine);
        var watch = Stopwatch.StartNew();
        voice.Fetch();
        while (voice.Fetching) await Task.Delay(100);
        output.WriteLine($"files after {watch.ElapsedMilliseconds} ms");
        Assert.True(voice.Ready);
        double Length(Sound? s) => s!.Samples.Length / (double)s.Rate;
        string[] all = ["You left Severance at episode 4, so there are 6 left.", "Paul Giamatti is wonderful in The Holdovers.", "Crunchyroll has a new season of Frieren."];
        foreach (var v in NaturalVoice.All)
            for (var i = 0; i < all.Length; i++)
            {
                watch.Restart();
                var s = await voice.Say(all[i], v.Id, 1, () => true);
                output.WriteLine($"{v.Name}: {watch.ElapsedMilliseconds} ms for {Length(s):0.0} s, {Loudness.Of(s!):0.0} dB before");
                File.WriteAllBytes(Path.Combine(folder, $"{v.Id}-{i}.wav"), Loudness.Wave(s!, -27));
            }
        // Names are said and not left out.
        Assert.True(Length(await voice.Say("I like Giamatti and Frieren.", null, 1, () => true)) > Length(await voice.Say("I like and.", null, 1, () => true)) + 0.5);
        Assert.Null(await voice.Say("Nobody listens.", null, 1, () => false));
    }
}
