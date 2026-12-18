using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;

internal sealed class Broker : IDisposable
{
    private const string Cookie = "__Host-orbit";
    private const string Desktop = "http://127.0.0.1:39127/oauth/callback";
    private sealed record Pending(string Browser, string State, string Challenge);
    private sealed record Ticket(string Code, string Challenge);
    private readonly MemoryCache memory = new(new MemoryCacheOptions { SizeLimit = 2000 });
    private readonly object mutex = new();
    private readonly HttpClient osu;
    private readonly string callback;
    private readonly string id;
    private readonly string secret;
    private readonly byte[] signingKey;

    public Broker(string? publicUrl, string? clientId, string? clientSecret, HttpMessageHandler handler)
    {
        if (!Uri.TryCreate(publicUrl, UriKind.Absolute, out var host) || host.Scheme != "https"
            || host.UserInfo != "" || host.PathAndQuery != "/" || host.Fragment != "")
            throw new InvalidOperationException("Set ORBIT_PUBLIC_URL to your public HTTPS origin without a path.");
        if (!int.TryParse(clientId, out var client) || client <= 0 || string.IsNullOrWhiteSpace(clientSecret))
            throw new InvalidOperationException("Set OSU_CLIENT_ID and OSU_CLIENT_SECRET.");
        callback = host.GetLeftPart(UriPartial.Authority) + "/callback";
        id = client.ToString(System.Globalization.CultureInfo.InvariantCulture);
        secret = clientSecret;
        signingKey = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), "Orbit refresh ticket v1"u8);
        osu = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 65536 };
        osu.DefaultRequestHeaders.UserAgent.ParseAdd("Orbit-Login/1.0");
        osu.DefaultRequestHeaders.Accept.ParseAdd("application/json");
    }

    public IResult Start(HttpContext context)
    {
        var state = context.Request.Query["state"].ToString();
        var challenge = context.Request.Query["challenge"].ToString();
        if (!IsKey(state) || !IsKey(challenge)) return Results.BadRequest();
        var browser = RandomKey();
        var upstreamState = RandomKey();
        var ttl = TimeSpan.FromMinutes(8);
        memory.Set(upstreamState, new Pending(browser, state, challenge), Entry(ttl));
        context.Response.Cookies.Append(Cookie, browser, new CookieOptions
        {
            Path = "/", HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax, MaxAge = ttl
        });
        return Results.Redirect($"https://osu.ppy.sh/oauth/authorize?client_id={id}&response_type=code"
            + $"&scope=public%20identify&redirect_uri={Uri.EscapeDataString(callback)}&state={upstreamState}");
    }

    public IResult Callback(HttpContext context)
    {
        var upstreamState = context.Request.Query["state"].ToString();
        var browser = context.Request.Cookies[Cookie];
        var pending = Consume<Pending>(upstreamState, p => p.Browser == browser);
        if (pending is null) return Results.BadRequest("Expired or invalid sign-in. Return to Orbit and try again.");
        context.Response.Cookies.Delete(Cookie, new CookieOptions { Secure = true, HttpOnly = true, Path = "/" });
        var redirect = $"{Desktop}?state={pending.State}";
        var code = context.Request.Query["code"].ToString();
        if (string.IsNullOrWhiteSpace(code) || code.Length > 8192 || context.Request.Query.ContainsKey("error"))
            return Results.Redirect(redirect + "&error=access_denied");
        var ticket = RandomKey();
        memory.Set(ticket, new Ticket(code, pending.Challenge), Entry(TimeSpan.FromSeconds(60)));
        // Neither the upstream OAuth code nor any bearer token travels through loopback.
        return Results.Redirect(redirect + "&code=" + ticket);
    }

    public async Task<IResult> ExchangeAsync(HttpContext context, bool refresh)
    {
        var request = context.Request;
        if (request.Headers.ContainsKey("Origin") || request.ContentType != "application/x-www-form-urlencoded")
            return Results.BadRequest();
        var form = await request.ReadFormAsync();
        var fields = new Dictionary<string, string>
        {
            ["client_id"] = id, ["client_secret"] = secret,
            ["grant_type"] = refresh ? "refresh_token" : "authorization_code"
        };
        if (refresh)
        {
            var signed = form["refresh_token"].ToString();
            if (signed.Length is < 66 or > 16384 || signed[64] != '.' || !IsKey(signed[..64]))
                return Results.BadRequest();
            var raw = signed[65..];
            if (!CryptographicOperations.FixedTimeEquals(Sign(raw), Convert.FromHexString(signed[..64])))
                return Results.BadRequest();
            fields["refresh_token"] = raw;
        }
        else
        {
            var verifier = form["verifier"].ToString();
            if (!IsKey(verifier)) return Results.BadRequest();
            var digest = SHA256.HashData(Encoding.ASCII.GetBytes(verifier));
            var ticket = Consume<Ticket>(form["ticket"].ToString(), t =>
                CryptographicOperations.FixedTimeEquals(digest, Convert.FromHexString(t.Challenge)));
            if (ticket is null) return Results.BadRequest();
            fields["code"] = ticket.Code;
            fields["redirect_uri"] = callback;
        }
        using var content = new FormUrlEncodedContent(fields);
        using var response = await osu.PostAsync("https://osu.ppy.sh/oauth/token", content);
        if ((int)response.StatusCode == 429) return Results.StatusCode(429);
        if (!response.IsSuccessStatusCode)
            return Results.StatusCode((int)response.StatusCode is 400 or 401 or 422 ? 400 : 502);
        using var body = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync());
        var token = body.RootElement;
        string? access = token.GetProperty("access_token").GetString();
        string? next = token.GetProperty("refresh_token").GetString();
        int expires = token.GetProperty("expires_in").GetInt32();
        if (string.IsNullOrEmpty(access) || string.IsNullOrEmpty(next) || expires <= 0) return Results.StatusCode(502);
        return Results.Json(new
        {
            access_token = access,
            refresh_token = Convert.ToHexString(Sign(next)) + "." + next,
            expires_in = expires,
            token_type = "Bearer"
        });
    }

    private T? Consume<T>(string key, Func<T, bool> verify) where T : class
    {
        if (!IsKey(key)) return null;
        lock (mutex)
        {
            if (memory.Get(key) is not T value || !verify(value)) return null;
            memory.Remove(key);
            return value;
        }
    }

    private byte[] Sign(string token) => HMACSHA256.HashData(signingKey, Encoding.UTF8.GetBytes(token));
    private static MemoryCacheEntryOptions Entry(TimeSpan ttl) => new() { AbsoluteExpirationRelativeToNow = ttl, Size = 1 };
    private static string RandomKey() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private static bool IsKey(string value) => value.Length == 64 && value.All(char.IsAsciiHexDigit);
    public void Dispose()
    {
        memory.Dispose();
        osu.Dispose();
        CryptographicOperations.ZeroMemory(signingKey);
    }
}
