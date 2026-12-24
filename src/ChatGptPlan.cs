using System.Buffers.Text;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VibeCast.Assist;

/// <summary>What is kept of a sign-in with ChatGPT. As a whole it is encrypted for the Windows user.</summary>
internal sealed record PlanPass(string Host, string Client, string Subject, string Email, string IdToken, string Access, string Refresh, DateTime Until);

/// <summary>
/// Sign in with ChatGPT, the way OpenAI offers it to open-source programs that run on the PC of the person: in their browser, on OpenAI's page, with an
/// answer that comes back to this PC only. VibeCast never sees the password. See developers.openai.com/siwc/token-sharing-open-source.
/// </summary>
internal sealed class ChatGptPlan(Func<PlanPass?> get, Action<PlanPass?> set)
{
    public const string Api = "https://api.openai.com/v1", Usage = "https://chatgpt.com/settings/usage";
    private const string Issuer = "https://auth.openai.com", Authorize = Issuer + "/api/accounts/authorize", Token = Issuer + "/api/accounts/oauth/token", Direct = "chatgpt.tokens.use.direct";
    internal const string Back = "/auth/callback";
    private readonly SemaphoreSlim _one = new(1, 1);

    /// <summary>Opens the browser and waits until the person is done there.</summary>
    /// <param name="open">Opens an address in the browser of Windows.</param>
    public async Task SignIn(string host, Action<string> open, CancellationToken ct)
    {
        var old = get();
        var (state, nonce, proof) = (Random(), Random(), Random());
        // Only programs on this PC can reach it, so Windows has nothing to ask about its firewall.
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var back = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}{Back}";
        var ask = new Dictionary<string, string>
        {
            ["client_id"] = old?.Client ?? "dynamic_agent_client", ["ext_agent_host_id"] = host, ["response_type"] = "code", ["redirect_uri"] = back, ["scope"] = $"openid profile email offline_access resource.invoke {Direct}",
            ["resource"] = Api, ["state"] = state, ["nonce"] = nonce, ["code_challenge_method"] = "S256", ["code_challenge"] = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(proof))),
        };
        if (old is null) ask["agent_name_hint"] = "VibeCast"; else { ask["id_token_hint"] = old.IdToken; ask["login_hint"] = old.Email; }
        open(Authorize + "?" + Query(ask));

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stop.CancelAfter(TimeSpan.FromMinutes(10));
        var came = await Wait(listener, state, stop.Token);
        if (came.TryGetValue("error", out var no)) throw new Trouble(no == "access_denied" ? "You didn't allow it, so nothing was changed." : "ChatGPT couldn't sign you in. Try again.");
        if (!came.TryGetValue("code", out var code)) throw new Trouble("ChatGPT couldn't sign you in. Try again.");
        var client = came.GetValueOrDefault("client_id") ?? old?.Client ?? throw new Trouble("ChatGPT couldn't sign you in. Try again.");
        var (status, body) = await Post(new() { ["grant_type"] = "authorization_code", ["client_id"] = client, ["code"] = code, ["code_verifier"] = proof, ["redirect_uri"] = back, ["resource"] = Api }, ct);
        if (status != 200) throw new Trouble("ChatGPT couldn't sign you in. Try again.");
        var (subject, email) = await Check(body.Text("id_token") ?? "", client, nonce, ct);
        if (!(body.Text("scope") ?? "").Split(' ').Contains(Direct)) throw new Trouble("ChatGPT didn't allow the use of your plan. Sign in again and allow it, or use a key.");
        set(new(host, client, subject, email, body.Text("id_token")!, body.Text("access_token") ?? "", body.Text("refresh_token") ?? "", Until(body)));
    }

    /// <summary>What is sent with a question. Renewed when it is about to run out, by one at a time, for each renewal makes the one before worthless.</summary>
    public async Task<string> Key(CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            if (get() is not { } pass) throw new Trouble("Sign in with ChatGPT first. Do that in the settings.", true);
            if (pass.Until > DateTime.UtcNow.AddMinutes(2)) return pass.Access;
            // Not given up half way, or the new one would be lost.
            var (status, body) = await Post(new() { ["grant_type"] = "refresh_token", ["client_id"] = pass.Client, ["refresh_token"] = pass.Refresh, ["resource"] = Api }, CancellationToken.None);
            if (status == 200 && body.Text("access_token") is { } access)
            {
                set(pass with { Access = access, Refresh = body.Text("refresh_token") ?? pass.Refresh, IdToken = body.Text("id_token") ?? pass.IdToken, Until = Until(body) });
                return access;
            }
            if (status is 400 or 401) throw new Trouble("ChatGPT wants you to sign in again. Do that in the settings.", true);
            throw new Trouble("ChatGPT can't be reached right now. Try again in a moment.");
        }
        finally { _one.Release(); }
    }

    /// <summary>The models the plan has, in the order ChatGPT gives them.</summary>
    public async Task<List<(string Id, string Name)>> Models(CancellationToken ct)
    {
        var key = await Key(ct);
        var (status, body) = await Wire.Send(HttpMethod.Get, Api + "/models", null, h => h.Authorization = new("Bearer", key), ct);
        if (status != 200) throw Wire.Usual("ChatGPT", status);
        return [.. (body?["models"] as JsonArray ?? []).Where(m => m.Text("visibility") == "list" && m.Text("slug") is not null).Select(m => (m.Text("slug")!, m.Text("display_name") ?? m.Text("slug")!))];
    }

    /// <summary>Tells ChatGPT that this sign-in is over, and forgets it here in any case.</summary>
    public async Task SignOut()
    {
        if (get() is not { } pass) return;
        set(null);
        try
        {
            var (_, about) = await Wire.Send(HttpMethod.Get, Issuer + "/.well-known/openid-configuration", null, null, CancellationToken.None);
            if (about.Text("revocation_endpoint") is { } end && end.StartsWith(Issuer + "/", StringComparison.Ordinal))
                await Wire.Send(HttpMethod.Post, end, new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = pass.Refresh, ["token_type_hint"] = "refresh_token", ["client_id"] = pass.Client }), null, CancellationToken.None);
        }
        catch (Trouble) { }
    }

    private static Task<(int, JsonNode?)> Post(Dictionary<string, string> form, CancellationToken ct) => Wire.Send(HttpMethod.Post, Token, new FormUrlEncodedContent(form), null, ct);
    private static DateTime Until(JsonNode? body) => DateTime.UtcNow.AddSeconds(Math.Clamp(body.Number("expires_in") ?? 600, 60, 86400));
    private static string Random() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
    private static string Query(Dictionary<string, string> all) => string.Join('&', all.Select(a => $"{Uri.EscapeDataString(a.Key)}={Uri.EscapeDataString(a.Value)}"));

    /// <summary>The browser comes back with the answer. Anything that does not carry our own secret is somebody else, and is ignored.</summary>
    internal static async Task<Dictionary<string, string>> Wait(TcpListener listener, string state, CancellationToken ct)
    {
        while (true)
        {
            using var c = await listener.AcceptTcpClientAsync(ct);
            using var each = CancellationTokenSource.CreateLinkedTokenSource(ct);
            each.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                var s = c.GetStream();
                var buffer = new byte[16384];
                var have = 0;
                while (have < buffer.Length && !Encoding.ASCII.GetString(buffer, 0, have).Contains("\r\n\r\n"))
                {
                    var n = await s.ReadAsync(buffer.AsMemory(have), each.Token);
                    if (n == 0) break;
                    have += n;
                }
                var line = Encoding.ASCII.GetString(buffer, 0, have).Split("\r\n")[0].Split(' ');
                var said = line is ["GET", var path, ..] && path.StartsWith(Back + "?", StringComparison.Ordinal) ? Read(path[(Back.Length + 1)..]) : [];
                var ours = said.TryGetValue("state", out var st) && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(st), Encoding.UTF8.GetBytes(state));
                var page = ours ? "<!doctype html><meta charset=utf-8><title>VibeCast</title><body style=\"background:#0e1013;color:#f2f3f5;font:24px 'Segoe UI',sans-serif;display:grid;place-items:center;height:90vh\"><p>Done. You can close this page and go back to VibeCast." : "";
                await s.WriteAsync(Encoding.UTF8.GetBytes($"HTTP/1.1 {(ours ? "200 OK" : "404 Not Found")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {Encoding.UTF8.GetByteCount(page)}\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n{page}"), each.Token);
                if (ours) return said;
            }
            catch (Exception e) when (!ct.IsCancellationRequested && e is System.IO.IOException or SocketException or OperationCanceledException) { ct.ThrowIfCancellationRequested(); }
        }
    }
    private static Dictionary<string, string> Read(string query)
    {
        var all = new Dictionary<string, string>();
        foreach (var p in query.Split('&')) if (p.Split('=', 2) is [var name, var value]) all[Uri.UnescapeDataString(name)] = Uri.UnescapeDataString(value.Replace('+', ' '));
        return all;
    }

    /// <summary>Whether what came really is from OpenAI, for VibeCast, and the answer to this sign-in.</summary>
    private static async Task<(string Subject, string Email)> Check(string token, string client, string nonce, CancellationToken ct)
    {
        var (_, about) = await Wire.Send(HttpMethod.Get, Issuer + "/.well-known/openid-configuration", null, null, ct);
        if (about.Text("jwks_uri") is not { } at || !at.StartsWith(Issuer + "/", StringComparison.Ordinal)) throw new Trouble("ChatGPT can't be reached right now. Try again in a moment.");
        var (_, keys) = await Wire.Send(HttpMethod.Get, at, null, null, ct);
        return Check(token, keys, client, nonce, DateTimeOffset.UtcNow) ?? throw new Trouble("What came back from the sign-in can't be trusted, so it was thrown away. Try again.");
    }

    internal static (string Subject, string Email)? Check(string token, JsonNode? keys, string client, string nonce, DateTimeOffset now)
    {
        try
        {
            if (token.Split('.') is not [var head, var body, var sign]) return null;
            var h = JsonNode.Parse(Base64Url.DecodeFromChars(head));
            if (h.Text("alg") != "RS256") return null;
            var key = (keys?["keys"] as JsonArray)?.FirstOrDefault(k => k.Text("kid") == h.Text("kid") && k.Text("kty") == "RSA");
            if (key is null) return null;
            using var rsa = RSA.Create(new RSAParameters { Modulus = Base64Url.DecodeFromChars(key.Text("n")!), Exponent = Base64Url.DecodeFromChars(key.Text("e")!) });
            if (!rsa.VerifyData(Encoding.ASCII.GetBytes($"{head}.{body}"), Base64Url.DecodeFromChars(sign), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) return null;
            var b = JsonNode.Parse(Base64Url.DecodeFromChars(body));
            var meant = b?["aud"] is JsonArray many ? many.Any(a => (string?)a == client) : b.Text("aud") == client;
            if (b.Text("iss") != Issuer || !meant || b.Text("nonce") != nonce || (b.Number("exp") ?? 0) < now.ToUnixTimeSeconds() - 60 || b.Text("sub") is not { Length: > 0 } sub) return null;
            return (sub, b.Text("email") ?? "");
        }
        catch (Exception e) when (e is FormatException or JsonException or CryptographicException or ArgumentException or InvalidOperationException) { return null; }
    }

    public static void Browse(string address) { using var _ = Process.Start(new ProcessStartInfo(address) { UseShellExecute = true }); }
}
