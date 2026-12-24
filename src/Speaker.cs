using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Media.SpeechSynthesis;

namespace VibeCast.Assist;

/// <summary>Reads answers aloud with the voices of Windows, on this PC. A sentence is made while the one before it is heard, so there are no gaps.</summary>
internal sealed class Speaker(Action<string> log) : IDisposable
{
    private readonly Queue<Task<SpeechSynthesisStream?>> _next = new();
    private SpeechSynthesizer? _synth;
    private MediaPlayer? _player;
    private int _turn;
    private bool _playing;

    public static IReadOnlyList<(string Id, string Name)> Voices
    {
        get
        {
            try { return [.. SpeechSynthesizer.AllVoices.Select(v => (v.Id, $"{v.DisplayName.Replace("Microsoft ", "")} ({v.Language})"))]; }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException) { return []; }
        }
    }

    public string? Voice { get; set; }
    public double Speed { get; set; } = 1;
    /// <summary>Whether it can be heard now. May come on any thread.</summary>
    public event Action<bool>? Talks;

    /// <summary>Call on the interface thread.</summary>
    public void Say(string sentence)
    {
        _next.Enqueue(Make(sentence));
        if (!_playing) { _playing = true; _ = Play(_turn); }
    }

    private async Task<SpeechSynthesisStream?> Make(string sentence)
    {
        try
        {
            if (_synth is null) _synth = new();
            if (Voice is { } id && _synth.Voice.Id != id && SpeechSynthesizer.AllVoices.FirstOrDefault(v => v.Id == id) is { } voice) _synth.Voice = voice;
            _synth.Options.SpeakingRate = Math.Clamp(Speed, 0.5, 2);
            _synth.Options.AppendedSilence = SpeechAppendedSilence.Min;
            return await _synth.SynthesizeTextToStreamAsync(sentence);
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException) { log($"a sentence could not be spoken: {e.Message}"); return null; }
    }

    private async Task Play(int turn)
    {
        while (turn == _turn && _next.TryDequeue(out var making))
        {
            using var sound = await making;
            if (sound is null || turn != _turn) continue;
            if (_player is null) { _player = new() { AudioCategory = MediaPlayerAudioCategory.Speech }; _player.CommandManager.IsEnabled = false; _player.IsMuted = Environment.GetEnvironmentVariable("VIBECAST_SCRIPT") is not null; } // A test run is not heard.
            var over = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void Ended(MediaPlayer p, object o) => over.TrySetResult();
            void Failed(MediaPlayer p, MediaPlayerFailedEventArgs e) { log($"a sentence could not be played: {e.ErrorMessage}"); over.TrySetResult(); }
            _over = over;
            _player.MediaEnded += Ended;
            _player.MediaFailed += Failed;
            using var source = MediaSource.CreateFromStream(sound, sound.ContentType);
            _player.Source = source;
            _player.Play();
            Talks?.Invoke(true);
            await over.Task;
            _player.MediaEnded -= Ended;
            _player.MediaFailed -= Failed;
            _player.Source = null;
        }
        if (turn != _turn) return;
        _playing = false;
        Talks?.Invoke(false);
    }
    private TaskCompletionSource? _over;

    /// <summary>Falls silent at once.</summary>
    public void Hush()
    {
        _turn++;
        foreach (var t in _next) _ = t.ContinueWith(s => s.Result?.Dispose(), TaskContinuationOptions.OnlyOnRanToCompletion);
        _next.Clear();
        _player?.Pause();
        _over?.TrySetResult();
        if (!_playing) return;
        _playing = false;
        Talks?.Invoke(false);
    }

    public void Dispose() { Hush(); _player?.Dispose(); _synth?.Dispose(); (_player, _synth) = (null, null); }
}
