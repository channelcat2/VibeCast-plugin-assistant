using System.IO;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Media.SpeechSynthesis;

namespace VibeCast.Assist;

/// <summary>Reads answers aloud on this PC, with a natural voice or one of Windows. A sentence is made while the one before it is heard, so there are no gaps.</summary>
internal sealed class Speaker(NaturalVoice natural, Action<string> log) : IDisposable
{
    private readonly Queue<Task<Sound?>> _next = new();
    private SpeechSynthesizer? _synth;
    private MediaPlayer? _player;
    private int _turn;
    private bool _playing;
    private long _since;

    public static IReadOnlyList<(string Id, string Name)> Voices
    {
        get
        {
            try { return [.. SpeechSynthesizer.AllVoices.Select(v => (v.Id, $"{v.DisplayName.Replace("Microsoft ", "")} ({v.Language})"))]; }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException) { return []; }
        }
    }

    public const string OfWindows = "windows:";
    /// <summary>One of the natural voices, or one of Windows with its mark in front.</summary>
    public string? Voice { get; set; }
    /// <summary>In dB below the loudest there is. People in a film talk at about -27.</summary>
    public double Level { get; set; } = -27;
    public double Speed { get; set; } = 1;
    /// <summary>Whether it can be heard now. May come on any thread.</summary>
    public event Action<bool>? Talks;

    /// <summary>Something is still to be said.</summary>
    public bool Busy => _playing;

    /// <summary>Call on the interface thread.</summary>
    public void Say(string sentence)
    {
        _next.Enqueue(Make(sentence));
        if (!_playing) { _since = Environment.TickCount64; _playing = true; _ = Play(_turn); }
    }

    private async Task<Sound?> Make(string sentence)
    {
        var chosen = Voice?.StartsWith(OfWindows, StringComparison.Ordinal) == true ? Voice[OfWindows.Length..] : null;
        if (chosen is null && !natural.Failed)
        {
            // Until it is downloaded the answer is only written.
            if (!natural.Ready) { natural.Fetch(); return null; }
            var turn = _turn;
            try { return await natural.Say(sentence, Voice, Speed, () => turn == _turn); }
            catch (Exception e) when (e is ObjectDisposedException or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { log($"the natural voice doesn't work: {e.GetType().Name}"); return null; }
        }
        try
        {
            if (_synth is null) _synth = new();
            if (chosen is { Length: > 0 } id && _synth.Voice.Id != id && SpeechSynthesizer.AllVoices.FirstOrDefault(v => v.Id == id) is { } voice) _synth.Voice = voice;
            _synth.Options.SpeakingRate = Math.Clamp(Speed, 0.5, 2);
            _synth.Options.AppendedSilence = SpeechAppendedSilence.Min;
            using var made = await _synth.SynthesizeTextToStreamAsync(sentence);
            using var all = new MemoryStream();
            await made.AsStreamForRead().CopyToAsync(all);
            return Loudness.Read(all.ToArray());
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException) { log($"a sentence could not be spoken: {e.Message}"); return null; }
    }

    private async Task Play(int turn)
    {
        while (turn == _turn && _next.TryDequeue(out var making))
        {
            var sound = await making;
            if (sound is null || turn != _turn) continue;
            if (await Heard(sound) || turn != _turn) continue;
            // The sound output may be another one since the last sentence, as when it switches to surround for a film. A new player finds it.
            Renew();
            await Task.Delay(250);
            if (turn != _turn || await Heard(sound) || turn != _turn) continue;
            // A film that sends its sound to a receiver untouched has the output for itself. The answer is there to read.
            log("the voice stays silent for this answer, for the sound output can't be used now");
            Renew();
            _next.Clear();
        }
        if (turn != _turn) return;
        _playing = false;
        Talks?.Invoke(false);
    }
    private TaskCompletionSource<bool>? _over;
    private void Renew() { _player?.Dispose(); _player = null; }

    /// <summary>Plays it to its end. False when that isn't possible.</summary>
    private async Task<bool> Heard(Sound sound)
    {
        if (_player is null) { _player = new() { AudioCategory = MediaPlayerAudioCategory.Speech }; _player.CommandManager.IsEnabled = false; _player.IsMuted = Environment.GetEnvironmentVariable("VIBECAST_SCRIPT") is not null; } // A test run is not heard.
        var (player, over) = (_player, new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously));
        void Ended(MediaPlayer p, object o) => over.TrySetResult(true);
        void Failed(MediaPlayer p, MediaPlayerFailedEventArgs e) { log($"a sentence could not be played: {e.Error}, 0x{e.ExtendedErrorCode?.HResult ?? 0:X8} {e.ErrorMessage}".TrimEnd()); over.TrySetResult(false); }
        void Plays(MediaPlaybackSession s, object o)
        {
            if (s.PlaybackState != MediaPlaybackState.Playing || Interlocked.Exchange(ref _since, 0) is not (> 0 and var since)) return;
            log($"spoke after {Environment.TickCount64 - since} ms");
        }
        _over = over;
        player.MediaEnded += Ended;
        player.MediaFailed += Failed;
        player.PlaybackSession.PlaybackStateChanged += Plays;
        using var stream = new MemoryStream(Loudness.Wave(sound, Level)).AsRandomAccessStream();
        using var source = MediaSource.CreateFromStream(stream, "audio/wav");
        player.Source = source;
        player.Play();
        Talks?.Invoke(true);
        var heard = await over.Task;
        if (_player != player) return heard; // Closed meanwhile.
        player.MediaEnded -= Ended;
        player.MediaFailed -= Failed;
        player.PlaybackSession.PlaybackStateChanged -= Plays;
        player.Source = null;
        return heard;
    }

    /// <summary>Falls silent at once.</summary>
    public void Hush()
    {
        _turn++;
        _next.Clear();
        _player?.Pause();
        _over?.TrySetResult(true);
        if (!_playing) return;
        _playing = false;
        Talks?.Invoke(false);
    }

    public void Dispose() { Hush(); _player?.Dispose(); _synth?.Dispose(); (_player, _synth) = (null, null); }
}
