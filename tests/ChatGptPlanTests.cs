using System.Buffers.Text;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;

namespace VibeCast.Assist;

public class ChatGptPlanTests
{
    private static readonly RSA Theirs = RSA.Create(2048);
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
    private static string Part(string s) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(s));
    private static JsonNode Keys()
    {
        var p = Theirs.ExportParameters(false);
        return new JsonObject { ["keys"] = new JsonArray(new JsonObject { ["kid"] = "k1", ["kty"] = "RSA", ["n"] = Base64Url.EncodeToString(p.Modulus), ["e"] = Base64Url.EncodeToString(p.Exponent) }) };
    }
    private static string Token(string iss = "https://auth.openai.com", string aud = "\"me\"", string nonce = "n1", int lives = 600, string alg = "RS256", RSA? by = null)
    {
        var text = Part($$"""{"alg":"{{alg}}","kid":"k1"}""") + "." + Part($$"""{"iss":"{{iss}}","aud":{{aud}},"nonce":"{{nonce}}","exp":{{Now.ToUnixTimeSeconds() + lives}},"sub":"s1","email":"a@example.com"}""");
        return text + "." + Base64Url.EncodeToString((by ?? Theirs).SignData(Encoding.ASCII.GetBytes(text), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    }
    private static (string, string)? Check(string token) => ChatGptPlan.Check(token, Keys(), "me", "n1", Now);

    [Fact]
    public void OnlyARealAnswerToThisSignInIsTaken()
    {
        Assert.Equal(("s1", "a@example.com"), Check(Token()));
        Assert.NotNull(Check(Token(aud: "[\"other\",\"me\"]")));
        using var somebody = RSA.Create(2048);
        Assert.Null(Check(Token(by: somebody)));
        Assert.Null(Check(Token(iss: "https://example.com")));
        Assert.Null(Check(Token(aud: "\"other\"")));
        Assert.Null(Check(Token(nonce: "n2")));
        Assert.Null(Check(Token(lives: -600)));
        Assert.Null(Check(Token(alg: "none")));
        Assert.Null(Check(Token(alg: "HS256")));
        var parts = Token().Split('.');
        Assert.Null(Check($"{parts[0]}.{Part("{}")}.{parts[2]}"));
        foreach (var bad in new[] { "", "a.b.c", "..", "x", $"{parts[0]}.{parts[1]}." }) Assert.Null(Check(bad));
    }

    [Fact]
    public async Task ABrowserThatDoesNotKnowOurSecretIsIgnored()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var at = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
        var waits = ChatGptPlan.Wait(listener, "secret", default);
        using var http = new HttpClient();
        var path = ChatGptPlan.Back;
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"{at}/favicon.ico")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"{at}{path}?code=evil&state=guess")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"{at}{path}?code=evil")).StatusCode);
        Assert.False(waits.IsCompleted);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync($"{at}{path}?code=good%2B1&state=secret")).StatusCode);
        Assert.Equal("good+1", (await waits)["code"]);
    }

    [Fact]
    public async Task APassThatStillLivesIsUsedAsItIs()
    {
        var plan = new ChatGptPlan(() => new("h", "c", "s", "e", "i", "access", "refresh", DateTime.UtcNow.AddHours(1)), _ => Assert.Fail("nothing to renew"));
        Assert.Equal("access", await plan.Key(default));
        Assert.True((await Assert.ThrowsAsync<Trouble>(() => new ChatGptPlan(() => null, _ => { }).Key(default))).Settings);
    }
}
