using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Orbit;

// Normalized values for the tracker. Both accuracies are percentages.
// Star rating, BPM, AR, OD, CS and duration are for the unmodified map.
public sealed record OnlineData(OnlineProfile Profile, OnlineScore[] Recent, OnlineScore[] Best);
public sealed record OnlineProfile(int Id, string Username, string Avatar, string Country,
    double Pp, double Accuracy, int? GlobalRank, int? CountryRank, int PlayCount, int[] RankHistory,
    double? RecommendedDifficulty=null);
public sealed record OnlineScore(long Id, DateTimeOffset Date, OnlineMap Map, double Accuracy,
    int Combo, int Misses, int Great, int Ok, int Meh, double? Pp, string Grade, bool Passed,
    string[] Mods, bool HasReplay, double Rate, bool HasCustomMods, bool PerfectCombo = false, long LegacyId = 0);
public sealed record OnlineMap(int Id, int SetId, string Hash, string Title, string Artist,
    string Version, string Creator, int Mode, double Stars, double Bpm, double Ar, double Od,
    double Cs, int Length, int MaxCombo, string? SearchTag = null, bool? Ranked = null,
    double Rating = 0, int Favourites = 0, int PlayCount = 0);
public sealed record CatalogPage(OnlineMap[] Maps, string? Cursor, int Total);

// Never return provider text, a query value or an exception message in the callback URL.
internal sealed class SignInFailure(string category) : InvalidOperationException(category switch
{
    "denied" => "Access was declined on osu!.",
    "expired" => "This authorization has expired. Connect again from Orbit.",
    "client" => "osu! rejected Orbit’s registration. The publisher must check the sign-in service.",
    "network" => "Orbit couldn’t reach the sign-in service. Check your connection and try again.",
    "storage" => "Orbit couldn’t save your login. Check available space and access to your Windows profile.",
    "unavailable" => "The sign-in service is unavailable. Wait a few minutes and try again.",
    _ => "Orbit couldn’t complete sign-in. Please try again."
})
{
    public string Category { get; } = category is "denied" or "expired" or "client" or "network" or "storage" or "unavailable"
        ? category : "error";

    internal static SignInFailure FromResponse(HttpStatusCode status, byte[] body)
    {
        string? code = null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("error", out var value)
                && value.ValueKind == JsonValueKind.String) code = value.GetString();
        }
        catch (JsonException) { /* A gateway can return an empty or HTML response. */ }
        return new SignInFailure(code switch
        {
            "invalid_client" => "client",
            "invalid_grant" or "invalid_ticket" => "expired",
            "access_denied" => "denied",
            "upstream_blocked" or "upstream_unavailable" or "incomplete_token" or "rate_limit" => "unavailable",
            "invalid_request" => "error",
            _ when status is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.UnprocessableEntity => "expired",
            _ => "unavailable"
        });
    }
}

public interface IReplaySource
{
    bool Connected { get; }
    Task<byte[]> DownloadReplayAsync(long scoreId, CancellationToken cancellation = default);
    Task<byte[]> DownloadMapAsync(int mapId, CancellationToken cancellation = default);
}

public sealed class DownloadPaused(string message) : InvalidOperationException(message);

public interface IAccountSource : IReplaySource
{
    Task<OnlineData> SyncAsync(int mode=0,CancellationToken cancellation=default);
}

/// <summary>One connected account per app instance. The desktop scheduler owns automatic requests.</summary>
public sealed class OsuApi : IAccountSource, IDisposable
{
    private const string Base = "https://osu.ppy.sh/";
    private const string Api = Base + "api/v2/";
    private const string Scope = "public identify";
    private sealed record Login(int Id, string Secret, string State, DateTimeOffset Deadline);
    private sealed record Session(int Id, string Secret, string Access, string Refresh, DateTimeOffset Expiry, string? Host = null);
    private readonly string? loginHost;
    private readonly string callback;
    private readonly string vault;
    private readonly HttpClient http;
    private readonly SemaphoreSlim gate = new(1);
    private readonly SemaphoreSlim replayGate = new(1);
    private DateTimeOffset nextReplay;
    private readonly Dictionary<string, (DateTimeOffset Until, byte[] Data)> cache = [];
    private readonly Queue<(string Search, string? Cursor, Dictionary<int, string> Hashes)> catalogPages = new();
    private DateTimeOffset nextRequest;
    private volatile Session? session;
    private Login? pending;

    public bool Connected => session is not null;
    public bool HostedAvailable => loginHost is not null;

    public OsuApi(string dataDirectory, string callbackUrl) : this(dataDirectory, callbackUrl,
        new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.All }) { }

    internal OsuApi(string dataDirectory, string callbackUrl, HttpMessageHandler handler, string? hostedUrl = null)
    {
        var uri = new Uri(callbackUrl, UriKind.Absolute);
        if (uri.Scheme != "http" || !uri.IsLoopback || uri.UserInfo != "" || uri.Fragment != "" || uri.Query != "")
            throw new ArgumentException("Use a local HTTP callback URL.", nameof(callbackUrl));
        callback = callbackUrl;
        // Compiled into the distribution. Never let an HTTP request choose where a grant is sent.
        hostedUrl ??= typeof(OsuApi).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(m => m.Key == "OrbitLoginService")?.Value;
        if (Uri.TryCreate(hostedUrl, UriKind.Absolute, out var host) && host.Scheme == "https"
            && host.UserInfo == "" && host.PathAndQuery == "/" && host.Fragment == ""
            && callback == "http://127.0.0.1:39127/oauth/callback")
            loginHost = host.GetLeftPart(UriPartial.Authority);
        vault = Path.Combine(dataDirectory, "osu-oauth.dpapi");
        http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 16 * 1024 * 1024 };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Orbit-Personal-Tracker/1.0");
        if (OperatingSystem.IsWindows() && File.Exists(vault))
        {
            // An unreadable vault (e.g. another Windows user) leaves offline features available.
            try
            {
                var clear = DataProtection.Transform(File.ReadAllBytes(vault), false);
                try
                {
                    session = JsonSerializer.Deserialize<Session>(clear);
                    if (session is { Id: 0 } saved && (loginHost is null || loginHost != saved.Host)) session = null;
                }
                finally { CryptographicOperations.ZeroMemory(clear); }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException or JsonException) { }
        }
    }

    // Only the challenge leaves the device via the browser. A loopback redirect alone cannot
    // redeem the one-time ticket. The verifier is sent directly to the configured HTTPS service.
    public string BeginHostedLogin()
    {
        if (loginHost is null) throw new InvalidOperationException("Hosted sign-in is unavailable in this build.");
        if (!OperatingSystem.IsWindows()) throw new InvalidOperationException("Account storage requires Windows Data Protection.");
        var state = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var verifier = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var challenge = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        Interlocked.Exchange(ref pending, new Login(0, verifier, state, DateTimeOffset.UtcNow.AddMinutes(10)));
        return $"{loginHost}/start?state={state}&challenge={challenge}";
    }

    public string BeginLogin(int clientId, string clientSecret)
    {
        if (!OperatingSystem.IsWindows())
            throw new InvalidOperationException("Account storage requires Windows Data Protection.");
        if (clientId <= 0 || string.IsNullOrWhiteSpace(clientSecret) || clientSecret.Length > 512)
            throw new InvalidOperationException("Enter the client ID and secret for your osu! OAuth app.");
        var state = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        Interlocked.Exchange(ref pending, new Login(clientId, clientSecret.Trim(), state, DateTimeOffset.UtcNow.AddMinutes(10)));
        return Base + $"oauth/authorize?client_id={clientId}&redirect_uri={Uri.EscapeDataString(callback)}"
            + $"&response_type=code&scope={Uri.EscapeDataString(Scope)}&state={state}";
    }

    public async Task CompleteLoginAsync(string? state, string? code, string? error = null)
    {
        await gate.WaitAsync();
        try
        {
            var login = Volatile.Read(ref pending);
            if (login is null || login.Deadline < DateTimeOffset.UtcNow || state != login.State
                || !ReferenceEquals(Interlocked.CompareExchange(ref pending, null, login), login))
                throw new SignInFailure("expired");
            if (!string.IsNullOrEmpty(error))
                throw new SignInFailure(error == "access_denied" ? "denied" : "error");
            if (string.IsNullOrWhiteSpace(code) || code.Length > 8192)
                throw new SignInFailure("error");
            await ExchangeAsync(login.Id, login.Secret, code, false);
            cache.Clear();
            catalogPages.Clear();
        }
        finally { gate.Release(); }
    }

    public async Task DisconnectAsync()
    {
        await gate.WaitAsync();
        try
        {
            Interlocked.Exchange(ref pending, null);
            cache.Clear();
            catalogPages.Clear();
            var old = session;
            session = null;
            if (File.Exists(vault)) File.Delete(vault);
            if (old is null) return;
            // Local disconnect also works without internet. A remote grant can be revoked in osu! settings.
            try
            {
                using var request = Request(HttpMethod.Delete, Api + "oauth/tokens/current", old.Access);
                using var response = await SendAsync(request);
            }
            catch (InvalidOperationException) { }
        }
        finally { gate.Release(); }
    }

    private async Task ExchangeAsync(int id, string secret, string grant, bool refreshing)
    {
        var parameters = new Dictionary<string, string>();
        string url;
        if (id == 0)
        {
            if (loginHost is null || (refreshing && loginHost != session?.Host))
                throw new InvalidOperationException("This build uses a different login service. Connect again.");
            url = loginHost + (refreshing ? "/refresh" : "/exchange");
            if (refreshing) parameters["refresh_token"] = grant;
            else { parameters["ticket"] = grant; parameters["verifier"] = secret; }
        }
        else
        {
            url = Base + "oauth/token";
            parameters["client_id"] = id.ToString(CultureInfo.InvariantCulture);
            parameters["client_secret"] = secret;
            parameters["grant_type"] = refreshing ? "refresh_token" : "authorization_code";
            parameters[refreshing ? "refresh_token" : "code"] = grant;
            if (!refreshing) parameters["redirect_uri"] = callback;
        }
        using var request = Request(HttpMethod.Post, url);
        request.Content = new FormUrlEncodedContent(parameters);
        using var response = await SendAsync(request, signingIn: true);
        var body = await response.Content.ReadAsByteArrayAsync();
        if (!response.IsSuccessStatusCode)
        {
            var failure = SignInFailure.FromResponse(response.StatusCode, body);
            if (refreshing && failure.Category == "expired")
            {
                session = null;
                cache.Clear();
                catalogPages.Clear();
                File.Delete(vault);
            }
            throw failure;
        }
        string access, refresh;
        int seconds;
        try
        {
            var token = Parse(body);
            access = Str(token, "access_token");
            refresh = Str(token, "refresh_token");
            seconds = Int(token, "expires_in");
        }
        catch (Exception e) when (e is InvalidOperationException or FormatException or JsonException)
        {
            throw new SignInFailure("unavailable");
        }
        if (string.IsNullOrWhiteSpace(access) || string.IsNullOrWhiteSpace(refresh) || seconds <= 0)
            throw new SignInFailure("unavailable");
        if (!refreshing && Volatile.Read(ref pending) != null)
            throw new SignInFailure("expired");
        var fresh = new Session(id, id == 0 ? "" : secret, access, refresh, DateTimeOffset.UtcNow.AddSeconds(seconds), id == 0 ? loginHost : null);
        var clear = JsonSerializer.SerializeToUtf8Bytes(fresh);
        try
        {
            var encrypted = DataProtection.Transform(clear, true);
            Directory.CreateDirectory(Path.GetDirectoryName(vault)!);
            File.WriteAllBytes(vault + ".tmp", encrypted);
            File.Move(vault + ".tmp", vault, true);
            session = fresh;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException)
        {
            throw new SignInFailure("storage");
        }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }

    public async Task<OnlineData> SyncAsync(int mode = 0,CancellationToken cancellation=default)
    {
        string name = ModeName(mode);
        await gate.WaitAsync(cancellation);
        try
        {
            var user = Parse(await GetAsync(Api + $"me/{name}",cancellation:cancellation));
            var stats = user["statistics"] ?? user["statistics_rulesets"]?[name];
            var history = user["rank_history"]?["data"] as JsonArray;
            int id = Int(user, "id");
            if (id <= 0) throw new InvalidOperationException("osu! did not return your profile. Connect again.");
            var profile = new OnlineProfile(id, Str(user, "username"), Str(user, "avatar_url"),
                Str(user, "country_code"), Num(stats, "pp"), stats?["accuracy"] is null
                    ? Num(stats, "hit_accuracy") : 100 * Num(stats, "accuracy"),
                stats?["global_rank"]?.GetValue<int>(), stats?["country_rank"]?.GetValue<int>(),
                Int(stats, "play_count"), history?.Select(x => x?.GetValue<int>() ?? 0).ToArray() ?? []);
            var root = Api + $"users/{id}/scores/";
            string query = $"?mode={name}&legacy_only=0&limit=100";
            var recent = Scores(Parse(await GetAsync(root + "recent" + query + "&include_fails=1",cancellation:cancellation)), mode, userId:id);
            var first = Parse(await GetAsync(root + "best" + query,cancellation:cancellation));
            var best = Scores(first, mode, userId:id);
            // osu-web limits recent to 100 plays in 24 h and best to 200 distinct maps.
            if (first is JsonArray { Count: 100 })
            {
                var next = Scores(Parse(await GetAsync(root + "best" + query + "&offset=100",cancellation:cancellation)), mode, userId:id);
                best = best.Concat(next).DistinctBy(s => s.Id).ToArray();
            }
            // The authenticated listing supplies osu!'s recommendation for this mode.
            // Don't make an optional rating lookup a dependency of score sync.
            if(mode==0){
                try{
                    var listing=Parse(await GetAsync(Api+"beatmapsets/search?m=0&s=ranked&nsfw=false&sort=ranked_desc",
                        1800,cancellation:cancellation));
                    double rating=Num(listing,"recommended_difficulty");
                    if(rating is >0 and <=30)profile=profile with { RecommendedDifficulty=rating };
                }catch(Exception ex) when(!cancellation.IsCancellationRequested && ex is
                    InvalidOperationException or HttpRequestException or JsonException or OperationCanceledException or FormatException or IOException){}
            }
            return new OnlineData(profile, recent, best);
        }
        finally { gate.Release(); }
    }

    // This endpoint lists play counts with compact map metadata. It mixes rulesets and gives
    // no dates, replay IDs or file checksums. Only drill down on maps the user selects.
    public async Task<OnlineMap[]> GetMostPlayedAsync(int userId, int offset = 0)
    {
        if (userId <= 0 || offset < 0) throw new InvalidOperationException("Choose a valid player and page.");
        await gate.WaitAsync();
        try
        {
            var url = Api + $"users/{userId}/beatmapsets/most_played?limit=100&offset={offset}";
            var rows = Parse(await GetAsync(url, 1800)) as JsonArray
                ?? throw new InvalidOperationException("osu! could not return the most played maps.");
            return rows.OfType<JsonObject>().Where(r => r["beatmap"] is JsonObject && r["beatmapset"] is JsonObject)
                .Select(r => Map(r["beatmap"]!.AsObject(), r["beatmapset"]!.AsObject())).ToArray();
        }
        finally { gate.Release(); }
    }

    public async Task<OnlineScore[]> GetMapScoresAsync(int mapId, int userId)
    {
        if (mapId <= 0 || userId <= 0) throw new InvalidOperationException("Choose a valid map and player.");
        await gate.WaitAsync();
        try
        {
            var result = Parse(await GetAsync(Api + $"beatmaps/{mapId}/scores/users/{userId}/all?ruleset=osu&legacy_only=0", 300));
            if (result["scores"] is not JsonArray rows || rows.Count == 0) return [];
            // The /all response contains score and map IDs, without nested beatmap objects.
            var detail = Parse(await GetAsync(Api + $"beatmaps/{mapId}", 3600));
            if (detail is not JsonObject map || Int(map, "id") != mapId || detail["beatmapset"] is not JsonObject set)
                throw new InvalidOperationException("osu! did not return this map's details.");
            var fallback = Map(map, set);
            if (fallback.Mode != 0) return [];
            return Scores(rows, 0, fallback, userId).Where(x => x.Map.Id == mapId).ToArray();
        }
        finally { gate.Release(); }
    }

    public async Task<OnlineMap[]> SearchAsync(double stars, int mode = 0, string? focus = null)
    {
        if (stars <= 0) throw new InvalidOperationException("Select a star rating first.");
        var tag = mode == 0 ? SkillTag(focus) : null;
        var page = await SearchPageAsync(stars, mode, tag, null, "favourites", null);
        if (tag != null && page.Maps.Length == 0)
            page = await SearchPageAsync(stars, mode, null, null, "favourites", null);
        return page.Maps.OrderBy(m => Math.Abs(m.Stars - stars)).ToArray();
    }

    private static string? SkillTag(string? focus) => focus switch
    {
        "Timing" => "expression/simple",
        "Jumps" => "skillset/jumps",
        "Bursts" => "streams/bursts",
        "Streams" => "skillset/streams",
        "Rhythm" => "tech/finger control",
        "Sliders" => "tech/slider tech",
        _ => null
    };

    public Task<CatalogPage> CatalogAsync(double stars, string? focus, string? cursor, string? sort, string? query)
    {
        var tag = SkillTag(focus);
        if (!string.IsNullOrEmpty(focus) && tag == null) throw new InvalidOperationException("Choose a supported skill.");
        return SearchPageAsync(stars, 0, tag, cursor, string.IsNullOrEmpty(sort) ? "rating" : sort, query);
    }

    // Preserve the order of sets returned by osu!. A filter is evidence about the set,
    // not a verified classification of each sibling difficulty in the response.
    private async Task<CatalogPage> SearchPageAsync(double stars, int mode, string? tag,
        string? cursor, string sort, string? query)
    {
        _ = ModeName(mode);
        if (!double.IsFinite(stars) || stars < 0 || stars > 20) throw new InvalidOperationException("Select a valid star rating.");
        if (sort is not ("rating" or "favourites" or "plays" or "ranked")) throw new InvalidOperationException("Choose a catalog sort order.");
        if (query?.Length > 120) throw new InvalidOperationException("Search text cannot exceed 120 characters.");
        var words = System.Text.RegularExpressions.Regex.Replace(query ?? "", @"[^\p{L}\p{M}\p{N}]+", " ").Trim();
        var target = stars == 0 ? 0 : Math.Round(Math.Max(stars, 0.1), 1);
        var filters = target == 0 ? "" : FormattableString.Invariant($"stars>={Math.Max(0, target - 0.6):0.0} stars<={target + 0.6:0.0}");
        if (tag != null) filters += $" tag=\"{tag}\"";
        var search = Api + $"beatmapsets/search?s=ranked&m={mode}&nsfw=false&sort={sort}_desc&q=" +
            Uri.EscapeDataString((filters + " " + words).Trim());
        await gate.WaitAsync();
        try
        {
            var url = search;
            if (!string.IsNullOrEmpty(cursor))
            {
                if (cursor.Length > 1024 || !catalogPages.Any(p => p.Search == search && p.Cursor == cursor))
                    throw new InvalidOperationException("Catalog page expired or filters changed. Restart your search.");
                url += "&cursor_string=" + Uri.EscapeDataString(cursor);
            }
            var response = Parse(await GetAsync(url, 1800));
            var sets = response["beatmapsets"] as JsonArray
                ?? throw new InvalidOperationException("osu! returned an unexpected map search response.");
            var result = new List<OnlineMap>();
            var hashes = new Dictionary<int, string>();
            foreach (var set in sets.OfType<JsonObject>())
            {
                if (set["beatmaps"] is not JsonArray maps || Bool(set, "nsfw") || Bool(set["availability"], "download_disabled")) continue;
                foreach (var map in maps.OfType<JsonObject>())
                {
                    if (Str(map, "status") is not ("ranked" or "approved") || Bool(map, "convert")) continue;
                    var chart = Map(map, set);
                    if (chart.Id <= 0 || chart.Mode != mode || (target > 0 && Math.Abs(chart.Stars - target) > 0.601)) continue;
                    result.Add(chart with { SearchTag = tag });
                    if (chart.Hash.Length == 32 && chart.Hash.All(char.IsAsciiHexDigit)) hashes[chart.Id] = chart.Hash;
                }
            }
            var next = Str(response, "cursor_string");
            string? valid = next.Length is > 0 and <= 1024 && next != cursor &&
                next.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '=') ? next : null;
            if (catalogPages.Count >= 16) catalogPages.Dequeue();
            catalogPages.Enqueue((search, valid, hashes));
            return new(result.ToArray(), valid, Int(response, "total"));
        }
        finally { gate.Release(); }
    }

    public async Task<byte[]> CatalogChartAsync(int id)
    {
        await gate.WaitAsync();
        try
        {
            if (!Connected) throw new InvalidOperationException("Connect your osu! account first.");
            var hash = catalogPages.Reverse().Select(p => p.Hashes.GetValueOrDefault(id)).FirstOrDefault(h => h != null);
            if (hash == null) throw new InvalidOperationException("No verified catalog entry. Search for this map again.");
            var bytes = await GetChartAsync(id);
            if (!Convert.ToHexString(MD5.HashData(bytes)).Equals(hash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The chart differs from the ranked version. Try a different difficulty.");
            return bytes;
        }
        finally { gate.Release(); }
    }

    public async Task<byte[]> DownloadReplayAsync(long scoreId, CancellationToken cancellation = default)
    {
        if (scoreId <= 0) throw new InvalidOperationException("Choose a score with an online replay.");
        // osu-web has a separate scores_download throttle. Don't hold the profile/catalog gate while waiting.
        await replayGate.WaitAsync(cancellation);
        try
        {
            var wait = nextReplay - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, cancellation);
            await gate.WaitAsync(cancellation);
            try
            {
                var data = await GetAsync(Api + $"scores/{scoreId}/download", 0, cancellation:cancellation);
                if (data.Length < 40 || data[0] > 3)
                    throw new InvalidOperationException("osu! did not return a replay file. Import your exported .osr instead.");
                return data;
            }
            finally
            {
                nextReplay = DateTimeOffset.UtcNow.AddMilliseconds(6250);
                gate.Release();
            }
        }
        finally { replayGate.Release(); }
    }

    // Best effort: only the public chart text. The full .osz API requires a lazer-only scope.
    public async Task<byte[]> DownloadMapAsync(int mapId, CancellationToken cancellation = default)
    {
        if (mapId <= 0) throw new InvalidOperationException("Import the original .osu chart for this replay.");
        await gate.WaitAsync(cancellation);
        try { return await GetChartAsync(mapId, 0, cancellation); }
        finally { gate.Release(); }
    }

    private async Task<byte[]> GetChartAsync(int mapId, int lifetime = 3600, CancellationToken cancellation = default)
    {
        var data = await GetAsync(Base + $"osu/{mapId}", lifetime, false, cancellation);
        if (data.Length > 8388608 || !Encoding.UTF8.GetString(data, 0, Math.Min(100, data.Length)).TrimStart('\uFEFF', ' ', '\r', '\n')
            .StartsWith("osu file format v", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The chart is unavailable. Import the matching .osu file.");
        return data;
    }

    // The gate serializes refresh token rotation and coalesces repeated requests from multiple tabs.
    private async Task<byte[]> GetAsync(string url, int lifetime = 90, bool authenticated = true, CancellationToken cancellation = default)
    {
        if (authenticated && session is null) throw new InvalidOperationException("Connect your osu! account first.");
        var now = DateTimeOffset.UtcNow;
        if (cache.TryGetValue(url, out var entry) && entry.Until > now) return entry.Data;
        for (int attempt = 0; ; attempt++)
        {
            if (authenticated && session is { } old && (attempt == 1 || old.Expiry <= now.AddMinutes(1)))
                await ExchangeAsync(old.Id, old.Secret, old.Refresh, true);
            using var request = Request(HttpMethod.Get, url, authenticated ? session!.Access : null);
            using var response = await SendAsync(request, cancellation:cancellation);
            if (authenticated && response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0) continue;
            EnsureOk(response);
            var data = await response.Content.ReadAsByteArrayAsync(cancellation);
            // Downloaded replay pairs are managed only by ReplayCache.
            if (lifetime == 0) return data;
            foreach (var key in cache.Where(p => p.Value.Until <= now).Select(p => p.Key).ToArray()) cache.Remove(key);
            long total = cache.Values.Sum(x => (long)x.Data.Length) + data.Length;
            while (cache.Count > 0 && (cache.Count >= 64 || total > 40 * 1024 * 1024))
            {
                var first = cache.First();
                total -= first.Value.Data.Length;
                cache.Remove(first.Key);
            }
            cache[url] = (DateTimeOffset.UtcNow.AddSeconds(lifetime), data);
            return data;
        }
    }

    private static HttpRequestMessage Request(HttpMethod method, string url, string? bearer = null)
    {
        var message = new HttpRequestMessage(method, url);
        if (bearer is not null) message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        if (url.StartsWith(Api, StringComparison.Ordinal)) message.Headers.Add("x-api-version", "20240529");
        if (!url.StartsWith(Base + "osu/", StringComparison.Ordinal) && !url.EndsWith("/download", StringComparison.Ordinal))
            message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return message;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, bool signingIn = false, CancellationToken cancellation = default)
    {
        var wait = nextRequest - DateTimeOffset.UtcNow;
        if (signingIn && wait > TimeSpan.FromSeconds(2)) throw new SignInFailure("unavailable");
        if (wait > TimeSpan.FromSeconds(2)) throw new DownloadPaused("osu! requested a cooldown. Try again later.");
        if (wait > TimeSpan.Zero) await Task.Delay(wait, cancellation);
        nextRequest = DateTimeOffset.UtcNow.AddMilliseconds(1050);
        try
        {
            var response = await http.SendAsync(request, cancellation);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var retry = response.Headers.RetryAfter;
                nextRequest = retry?.Date ?? DateTimeOffset.UtcNow.Add(retry?.Delta ?? TimeSpan.FromMinutes(2));
            }
            return response;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            cancellation.ThrowIfCancellationRequested();
            if (signingIn) throw new SignInFailure("network");
            throw new DownloadPaused("Could not reach osu! Check your connection or use local files.");
        }
    }

    private static void EnsureOk(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode) return;
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
            throw new DownloadPaused("osu! requested a cooldown. Try again later.");
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new DownloadPaused("Your osu! session needs authorization. Connect again.");
        if ((int)response.StatusCode >= 500)
            throw new DownloadPaused("osu! is unavailable. Try again later.");
        throw new InvalidOperationException(response.StatusCode switch
        {
            HttpStatusCode.Forbidden => "osu! denied access to this resource. You can still import local files.",
            HttpStatusCode.NotFound or HttpStatusCode.Gone => "Unavailable on osu! Import the corresponding local file instead.",
            _ => $"osu! returned HTTP {(int)response.StatusCode}. Try again later or use local files."
        });
    }

    private static OnlineScore[] Scores(JsonNode json, int mode, OnlineMap? fallback = null, int? userId = null)
    {
        var array = json as JsonArray ?? throw new InvalidOperationException("osu! could not return your scores.");
        var result = new List<OnlineScore>();
        foreach (var row in array.OfType<JsonObject>())
        {
            if (userId.HasValue && row["user_id"] is not null && Int(row, "user_id") != userId) continue;
            if (fallback is not null && row["beatmap_id"] is not null && Int(row, "beatmap_id") != fallback.Id) continue;
            var chart = row["beatmap"] is JsonObject map && row["beatmapset"] is JsonObject set ? Map(map, set) : fallback;
            if (chart is null || !DateTimeOffset.TryParse(Str(row, "ended_at"), CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var date)) continue;
            if (row["ruleset_id"] is not null && Int(row, "ruleset_id") != mode) continue;
            var stats = row["statistics"];
            var mods = new List<string>();
            double rate = 1;
            bool custom = false;
            if (row["mods"] is JsonArray applied)
            {
                foreach (var mod in applied.OfType<JsonObject>())
                {
                    var acronym = Str(mod, "acronym");
                    var settings = mod["settings"] as JsonObject;
                    if (acronym != "") mods.Add(acronym);
                    if (settings is { Count: > 0 }) custom = true;
                    if (acronym is "DT" or "NC" or "HT" or "DC")
                        rate = settings?["speed_change"]?.GetValue<double>() ?? (acronym is "DT" or "NC" ? 1.5 : 0.75);
                }
            }
            long legacyId = Math.Max(0L, row["legacy_score_id"]?.GetValue<long>() ?? 0);
            var perfect = legacyId > 0 ? Bool(row, "legacy_perfect") : Bool(row, "is_perfect_combo");
            result.Add(new OnlineScore(row["id"]?.GetValue<long>() ?? 0, date, chart,
                100 * Num(row, "accuracy"), Int(row, "max_combo"), Int(stats, "miss"), Int(stats, "great"),
                Int(stats, "ok"), Int(stats, "meh"), row["pp"]?.GetValue<double>(), Str(row, "rank"),
                Bool(row, "passed"), mods.ToArray(), Bool(row, "has_replay"), rate, custom, perfect, legacyId));
        }
        return result.ToArray();
    }

    private static OnlineMap Map(JsonObject map, JsonObject set) => new(
        Int(map, "id"), Int(set, "id"), Str(map, "checksum"), Str(set, "title"), Str(set, "artist"),
        Str(map, "version"), Str(set, "creator"), map["mode_int"]?.GetValue<int>() ?? (Str(map, "mode") switch
        {
            "osu" => 0, "taiko" => 1, "fruits" => 2, "mania" => 3, _ => -1
        }), Num(map, "difficulty_rating"), map["bpm"] is null ? Num(set, "bpm") : Num(map, "bpm"),
        Num(map, "ar"), Num(map, "accuracy"), Num(map, "cs"), Int(map, "total_length"), Int(map, "max_combo"),
        Ranked: Str(map, "status") switch { "ranked" or "approved" => true, "" => null, _ => false },
        Rating: Num(set, "rating"), Favourites: Int(set, "favourite_count"), PlayCount: Int(set, "play_count"));
    private static string ModeName(int mode) => mode switch
    {
        0 => "osu", 1 => "taiko", 2 => "fruits", 3 => "mania", _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };
    private static JsonNode Parse(byte[] json)
    {
        try { return JsonNode.Parse(json) ?? throw new JsonException(); }
        catch (JsonException) { throw new InvalidOperationException("osu! returned invalid data. Try again later."); }
    }
    private static string Str(JsonNode? obj, string key) => obj?[key]?.GetValue<string>() ?? "";
    private static double Num(JsonNode? obj, string key) => obj?[key]?.GetValue<double>() ?? 0;
    private static int Int(JsonNode? obj, string key) => obj?[key]?.GetValue<int>() ?? 0;
    private static bool Bool(JsonNode? obj, string key) => obj?[key]?.GetValue<bool>() == true;

    public void Dispose() { http.Dispose(); gate.Dispose(); replayGate.Dispose(); }

    // Native DPAPI (current user, no prompts). No plaintext fallback or bundled client secret.
    private static class DataProtection
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Blob { public int Size; public IntPtr Bytes; }
        [DllImport("crypt32.dll", ExactSpelling = true)]
        private static extern bool CryptProtectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved,
            IntPtr prompt, int flags, out Blob result);
        [DllImport("crypt32.dll", ExactSpelling = true)]
        private static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved,
            IntPtr prompt, int flags, out Blob result);
        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern IntPtr LocalFree(IntPtr memory);

        internal static byte[] Transform(byte[] input, bool encrypt)
        {
            var pin = GCHandle.Alloc(input, GCHandleType.Pinned);
            var source = new Blob { Size = input.Length, Bytes = pin.AddrOfPinnedObject() };
            Blob result = default;
            try
            {
                bool ok = encrypt
                    ? CryptProtectData(ref source, 0, 0, 0, 0, 1, out result)
                    : CryptUnprotectData(ref source, 0, 0, 0, 0, 1, out result);
                if (!ok) throw new CryptographicException("Windows could not protect the osu! session.");
                var bytes = new byte[result.Size];
                Marshal.Copy(result.Bytes, bytes, 0, result.Size);
                return bytes;
            }
            finally
            {
                pin.Free();
                if (result.Bytes != IntPtr.Zero)
                {
                    if (!encrypt) Marshal.Copy(new byte[result.Size], 0, result.Bytes, result.Size);
                    LocalFree(result.Bytes);
                }
            }
        }
    }
}
