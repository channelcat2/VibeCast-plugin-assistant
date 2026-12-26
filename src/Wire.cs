using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VibeCast.Assist;

/// <summary>Talks to the services that have no library of their own here: one request, and an answer that comes in pieces.</summary>
internal static class Wire
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, ConnectTimeout = TimeSpan.FromSeconds(15), PooledConnectionLifetime = TimeSpan.FromMinutes(30), PooledConnectionIdleTimeout = TimeSpan.FromMinutes(5), AllowAutoRedirect = false })
    {
        Timeout = Timeout.InfiniteTimeSpan, DefaultRequestHeaders = { { "User-Agent", "VibeCast" } },
    };
    /// <summary>So long nothing may come before it counts as broken.</summary>
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(90);

    /// <param name="wrong">Makes the sentence for an answer that is a refusal, from its number and text.</param>
    public static async IAsyncEnumerable<JsonObject> Stream(string url, JsonObject body, Action<HttpRequestHeaders> with, Func<int, JsonNode?, Trouble> wrong, [EnumeratorCancellation] CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stop.CancelAfter(Quiet);
        using var ask = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        with(ask.Headers);
        ask.Headers.Accept.ParseAdd("text/event-stream");
        using var answer = await Reach(() => Http.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, stop.Token), ct);
        if (!answer.IsSuccessStatusCode)
        {
            var (status, said) = ((int)answer.StatusCode, Parse(await Reach(() => answer.Content.ReadAsStringAsync(stop.Token), ct)));
            var trouble = wrong(status, said);
            trouble.Note = Note(status, said);
            throw trouble;
        }
        using var reader = new StreamReader(await answer.Content.ReadAsStreamAsync(stop.Token), Encoding.UTF8);
        var data = new StringBuilder();
        while (await Reach(() => reader.ReadLineAsync(stop.Token).AsTask(), ct) is { } line)
        {
            stop.CancelAfter(Quiet);
            if (line.StartsWith("data:", StringComparison.Ordinal)) { if (data.Length > 0) data.Append('\n'); data.Append(line.AsSpan(line.Length > 5 && line[5] == ' ' ? 6 : 5)); }
            else if (line.Length == 0 && data.Length > 0)
            {
                var said = data.ToString();
                data.Clear();
                if (said != "[DONE]" && Parse(said) is JsonObject o) yield return o;
            }
        }
        if (data.Length > 0 && Parse(data.ToString()) is JsonObject last) yield return last;
    }

    /// <summary>Connects ahead of a question, which then saves that time. Sends nothing of the person, and no key.</summary>
    public static async Task Knock(string url)
    {
        try
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var ask = new HttpRequestMessage(HttpMethod.Head, url);
            using var answer = await Http.SendAsync(ask, stop.Token);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException) { }
    }

    public static async Task<(int Status, JsonNode? Body)> Send(HttpMethod how, string url, HttpContent? body, Action<HttpRequestHeaders>? with, CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stop.CancelAfter(TimeSpan.FromSeconds(30));
        using var ask = new HttpRequestMessage(how, url) { Content = body };
        with?.Invoke(ask.Headers);
        using var answer = await Reach(() => Http.SendAsync(ask, stop.Token), ct);
        return ((int)answer.StatusCode, Parse(await Reach(() => answer.Content.ReadAsStringAsync(stop.Token), ct)));
    }

    private static async Task<T> Reach<T>(Func<Task<T>> what, CancellationToken ct)
    {
        try { return await what(); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new Trouble("The answer took too long. Try again.") { Note = "too slow" }; }
        catch (Exception e) when (e is HttpRequestException or IOException) { throw new Trouble("The internet can't be reached right now. Check the connection and try again.") { Note = $"no connection, {(e as HttpRequestException)?.HttpRequestError.ToString() ?? e.GetType().Name}" }; }
    }

    private static JsonNode? Parse(string text)
    {
        try { return JsonNode.Parse(text); }
        catch (JsonException) { return null; }
    }

    /// <summary>The number, kind, code and field of a refusal. Not its sentence, for that may repeat what was asked.</summary>
    internal static string Note(int status, JsonNode? body)
    {
        var error = body is JsonObject ? body["error"] as JsonObject ?? body : null;
        static string? Sign(string? s) => s is { Length: > 0 and <= 80 } && s.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-' or '[' or ']') ? s : null;
        return string.Join(", ", new[] { $"status {status}", Sign(error.Text("type")), Sign(error.Text("code")), Sign(error.Text("param")) is { } p ? $"about {p}" : null }.OfType<string>().Distinct());
    }

    /// <summary>The same few things go wrong with all of them.</summary>
    public static Trouble Usual(string who, int status, string? detail = null) => status switch
    {
        401 => new($"{who} doesn't accept the key. Check it in the settings.", true),
        402 => new($"There is no credit left for {who}. Add some in its account, or choose another one in the settings.", true),
        403 => new($"{who} doesn't allow this key to do that. Check the key and the model in the settings.", true),
        404 => new($"{who} doesn't know this model. Choose another one in the settings.", true),
        429 => new($"{who} has had too many questions for now, or the credit is used up. Wait a moment, or choose another one in the settings.", true),
        >= 500 => new($"{who} has a problem right now. Try again in a moment."),
        _ => new($"{who} didn't understand the question{(detail is { Length: > 0 } ? $": {Short(detail)}" : ".")}"),
    };
    private static string Short(string s) => s.Length > 160 ? s[..160] + "…" : s;
}
