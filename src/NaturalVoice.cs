using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using SherpaOnnx;

namespace VibeCast.Assist;

/// <summary>A piece of speech, between -1 and 1.</summary>
internal sealed record Sound(float[] Samples, int Rate);

/// <summary>
/// Speaks like a person, on this PC: Kokoro, an open model, run by sherpa-onnx. Nothing that is said leaves the PC.
/// Its two large files are fetched once, when answers are read aloud for the first time.
/// </summary>
internal sealed class NaturalVoice(string folder, Action<string> log) : IDisposable
{
    public static readonly (string Id, string Name, int Number)[] All =
        [("heart", "Heart", 3), ("bella", "Bella", 2), ("nova", "Nova", 7), ("sarah", "Sarah", 9), ("michael", "Michael", 16), ("fenrir", "Fenrir", 14), ("puck", "Puck", 18)];

    // One exact version, so what is fetched is what was tested.
    private const string Source = "https://huggingface.co/csukuangfj/kokoro-multi-lang-v1_0/resolve/f7b96bb6bef5c5da4d3aa4f4e0498fbbf62dc78b/";
    private static readonly (string Name, long Size, string Hash)[] Files =
    [
        ("voices.bin", 28200960, "1c5a5b983d3d50d8586d437a51f3faa2da7919ce76a013c081e65671a3447c29"),
        ("model.onnx", 325560556, "b40f62b166ac8164b0627ef48a0b358eda0985e272fb03ef5252e7206305da11"),
    ];
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan, DefaultRequestHeaders = { { "User-Agent", "VibeCast" } } };
    private static readonly string Shipped = Path.Combine(Path.GetDirectoryName(typeof(NaturalVoice).Assembly.Location)!, "voice");
    /// <summary>It takes some 500 MB while it is loaded, which a film can use better.</summary>
    private static readonly TimeSpan Stays = TimeSpan.FromMinutes(3);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private OfflineTts? _model;
    private Timer? _idle;
    private Task? _fetching;
    private int _percent;

    private string At(string name) => Path.Combine(folder, name);
    public bool Ready => Files.All(f => new FileInfo(At(f.Name)) is { Exists: true } i && i.Length == f.Size);
    public bool Fetching => _fetching is { IsCompleted: false };
    /// <summary>It can't be had right now, so a voice of Windows has to do.</summary>
    public bool Failed { get; private set; }
    public string Status => Ready ? "" : Fetching ? $"Downloading {_percent}%" : Failed ? "The download failed" : "Not downloaded";

    /// <summary>Fetches the files, unless they are here already or on their way.</summary>
    public void Fetch()
    {
        if (Fetching || Ready) return;
        Failed = false;
        _percent = 0;
        _fetching = Task.Run(async () =>
        {
            try
            {
                long before = 0;
                foreach (var f in Files) { await Get(f.Name, f.Size, f.Hash, before); before += f.Size; }
                log("the voice is downloaded");
            }
            catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                Failed = true;
                log($"the voice can't be downloaded: {e.GetType().Name}");
            }
        });
    }

    private async Task Get(string name, long size, string hash, long before)
    {
        if (new FileInfo(At(name)) is { Exists: true } i && i.Length == size) return;
        Directory.CreateDirectory(folder);
        var part = At(name) + ".part";
        using var answer = await Http.GetAsync(Source + name, HttpCompletionOption.ResponseHeadersRead, _stop.Token);
        answer.EnsureSuccessStatusCode();
        using var sum = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var from = await answer.Content.ReadAsStreamAsync(_stop.Token))
        await using (var to = File.Create(part))
        {
            var buffer = new byte[1 << 17];
            long all = 0;
            while (true)
            {
                using var patience = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                patience.CancelAfter(TimeSpan.FromSeconds(30));
                var n = await from.ReadAsync(buffer, patience.Token);
                if (n == 0 || (all += n) > size) break;
                sum.AppendData(buffer, 0, n);
                await to.WriteAsync(buffer.AsMemory(0, n), _stop.Token);
                _percent = (int)((before + all) * 100 / Files.Sum(f => f.Size));
            }
        }
        if (!Convert.ToHexString(sum.GetHashAndReset()).Equals(hash, StringComparison.OrdinalIgnoreCase)) { File.Delete(part); throw new IOException("Not the file it should be."); }
        File.Move(part, At(name), true);
    }

    /// <summary>Loads it while the answer is still being thought of.</summary>
    public void Warm() { if (Ready && Room()) _ = Task.Run(async () => { await _gate.WaitAsync(); try { Load(); } finally { _gate.Release(); } }); }

    /// <summary>Without enough memory the library would end VibeCast, and not only itself.</summary>
    private static bool Room()
    {
        var m = new Memory { Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Memory>() };
        return !GlobalMemoryStatusEx(ref m) || m.Promised > 1_500_000_000;
    }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Memory { public uint Size, Load; public ulong Physical, Free, Most, Promised, Virtual, VirtualFree, Extended; }
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref Memory memory);

    // Only with the gate.
    private OfflineTts Load()
    {
        ObjectDisposedException.ThrowIf(_stop.IsCancellationRequested, this);
        _idle ??= new(_ => Unload());
        _idle.Change(Stays, Timeout.InfiniteTimeSpan);
        if (_model is not null) return _model;
        var c = new OfflineTtsConfig();
        c.Model.Kokoro.Model = At("model.onnx");
        c.Model.Kokoro.Voices = At("voices.bin");
        c.Model.Kokoro.Tokens = Path.Combine(Shipped, "tokens.txt");
        c.Model.Kokoro.Lexicon = Path.Combine(Shipped, "lexicon-us-en.txt");
        c.Model.Kokoro.DataDir = Path.Combine(Shipped, "espeak-ng-data"); // Says the names that no dictionary has.
        c.Model.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        c.Model.Provider = "cpu";
        return _model = new(c);
    }

    private void Unload()
    {
        if (!_gate.Wait(0)) return; // It speaks, and is asked again afterwards.
        try { _model?.Dispose(); _model = null; }
        finally { _gate.Release(); }
    }

    /// <param name="wanted">Asked just before the work begins: nobody may be listening any more.</param>
    public Task<Sound?> Say(string sentence, string? voice, double speed, Func<bool> wanted) => Task.Run(async () =>
    {
        await _gate.WaitAsync();
        try
        {
            if (!wanted() || _stop.IsCancellationRequested) return null;
            if (_model is null && !Room()) { log("the natural voice stays off: this PC is short of memory"); return null; }
            var number = All.FirstOrDefault(v => v.Id == voice, All[0]).Number;
            var audio = Load().Generate(sentence, (float)Math.Clamp(speed, 0.5, 2), number);
            try { return audio.Handle != 0 && audio.NumSamples > 0 ? new Sound(audio.Samples, audio.SampleRate) : null; }
            finally { audio.Dispose(); }
        }
        finally { _gate.Release(); }
    });

    public void Dispose() { _stop.Cancel(); _idle?.Dispose(); _ = Task.Run(async () => { await _gate.WaitAsync(); _model?.Dispose(); _model = null; _gate.Release(); }); }
}
