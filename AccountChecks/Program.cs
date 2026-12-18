using Orbit;
using System.Text;
using System.Net;
using System.Web;
using System.Globalization;
using System.Text.Json.Nodes;

const string cb = "http://127.0.0.1:8625/auth/callback";
var dir = Path.Combine(Environment.CurrentDirectory, Path.GetRandomFileName());
var handler = new Mock();
CultureInfo.CurrentCulture = new CultureInfo("fr-FR");
static void Check(bool condition) { if (!condition) throw new Exception("check failed"); }
using (var api = new OsuApi(dir, cb, handler)) {
    Check(!api.Connected);
    var uri = new Uri(api.BeginLogin(1234,"SUPER_SECRET_FOR_TESTS"));
    var args2 = HttpUtility.ParseQueryString(uri.Query);
    Check(args2["client_id"] == "1234" && args2["redirect_uri"] == cb && args2["scope"] == "public identify" && !uri.AbsoluteUri.Contains("SECRET"));
    try { await api.CompleteLoginAsync("", "good"); throw new Exception(); }
    catch (InvalidOperationException) { Check(handler.Calls==0); }
    await api.CompleteLoginAsync(args2["state"],"good");
    Check(api.Connected);
    Check(!Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(dir,"osu-oauth.dpapi"))).Contains("SECRET"));
    try { await api.CompleteLoginAsync(args2["state"],"good"); throw new Exception(); }
    catch (InvalidOperationException) { Check(handler.Calls==1); }
}
using (var api = new OsuApi(dir, cb, handler)) {
    Check(api.Connected);
    var data = await api.SyncAsync();
    Check(data.Profile is { Id: 333, GlobalRank: null, Accuracy: 98.5, Country: "FR", CountryRank: 2 });
    Check(data.Recent.Single() is { Id: 2345345345345, LegacyId: 0, PerfectCombo: true, Rate: 1.15, HasCustomMods: true, HasReplay: true, Great: 123, Misses: 0, Grade: "X", Accuracy: 100 });
    Check(data.Best.Length == 200 && data.Best[0] is { PerfectCombo: false, HasReplay: false, HasCustomMods: false, Rate: 1.5, Pp: 567.321, Misses: 3, Map: { Id: 1993, Mode: 0, Stars: 5.4 } });
    Check(data.Best[0] is { Id: 1, LegacyId: 4000000000L } && data.Best[199] is { Id: 200, LegacyId: 4000000199L });
    await api.SyncAsync();
    Check(data.Profile.RecommendedDifficulty==4.321);
    Check(handler.Calls == 7);
    var maps = await api.SearchAsync(5.1);
    Check(maps.Length == 1 && maps[0].Id == 1993);
    await api.SearchAsync(5.1);
    Check(handler.Calls==8);
    Check((await api.SearchAsync(5.1,focus:"Jumps")).Single().SearchTag == "skillset/jumps");
    Check((await api.SearchAsync(5.1,focus:"Sliders")).Single().SearchTag == null);
    Check(handler.Calls==10);
    var played = await api.GetMostPlayedAsync(333, 100);
    Check(played.Length == 2 && played[1].Mode == 3 && played[0].Mode == 0);
    var stored = await api.GetMapScoresAsync(1993, 333);
    Check(stored.Single() is { Id: 423, HasReplay: true, Map: { Id: 1993, Stars: 5.4, Title: "title", MaxCombo: 500 } });
    var map = await api.DownloadMapAsync(1993);
    Check(Encoding.UTF8.GetString(map).StartsWith("osu file format v14"));
    Check((await api.DownloadReplayAsync(444444)).Length == 100);
    try { await api.DownloadReplayAsync(555555); throw new Exception(); }
    catch (InvalidOperationException) {}
    Check((await api.CatalogAsync(5.1, "Sliders", null, "favourites", "")).Maps.Length == 0);
    const string words = "音楽 & stars>=10";
    var first = await api.CatalogAsync(0, "Jumps", "", "rating", words);
    Check(first is { Total: 90, Cursor: "abc-_123" });
    Check(first.Maps.Single() is { Id: 1993, Rating: 9.35, Favourites: 421, PlayCount: 4567, SearchTag: "skillset/jumps", Ranked: true });
    // Replay downloads no longer populate the HTTP cache. Catalog requests still coalesce.
    int beforeChart = handler.Calls;
    var catalogChart = await api.CatalogChartAsync(1993);
    Check(map.SequenceEqual(catalogChart));
    var cachedChart = await api.CatalogChartAsync(1993);
    Check(map.SequenceEqual(cachedChart) && handler.Calls==beforeChart+1);
    int before = handler.Calls;
    try { await api.CatalogAsync(0, "Streams", first.Cursor, "rating", words); throw new Exception(); }
    catch (InvalidOperationException) { }
    try { await api.CatalogAsync(0, "Jumps", "&s=any", "rating", words); throw new Exception(); }
    catch (InvalidOperationException) { }
    try { await api.CatalogChartAsync(2012); throw new Exception(); }
    catch (InvalidOperationException) { }
    Check(handler.Calls == before);
    var second = await api.CatalogAsync(0, "Jumps", first.Cursor, "rating", words);
    Check(second.Cursor == null && second.Maps.Single().Id == 2012);
    try { await api.CatalogChartAsync(2012); throw new Exception(); }
    catch (InvalidOperationException ex) { Check(ex.Message.Contains("ranked version")); }
    await api.DisconnectAsync();
    Check(!api.Connected && !File.Exists(Path.Combine(dir, "osu-oauth.dpapi")));
    try { await api.CatalogChartAsync(1993); throw new Exception(); }
    catch (InvalidOperationException) { }
    Check(handler.Calls == 21);
}
Console.WriteLine("PASS ranked catalog filters, set ratings, cursors, chart checksums and session isolation");
Console.WriteLine("PASS OAuth CSRF, token encryption, restart, refresh, stats, mods, cache, replay, map, disconnect");
await Hosted.Run(dir);

class Mock : HttpMessageHandler
{
    public int Calls;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        var uri = request.RequestUri!;
        var url = uri.PathAndQuery;
        Calls++; Console.WriteLine(request.Method+" "+url);
        var result = new HttpResponseMessage(HttpStatusCode.OK);
        if (url.StartsWith("/api/")) {
            if (request.Headers.Authorization?.ToString() != "Bearer AT2" || !request.Headers.Contains("x-api-version")) throw new Exception("wrong headers");
        } else if (request.Headers.Authorization != null) throw new Exception("leaked credentials");
        if (url == "/oauth/token") {
            var parameters = HttpUtility.ParseQueryString(await request.Content!.ReadAsStringAsync());
            if(parameters["client_id"] != "1234" || parameters["client_secret"] != "SUPER_SECRET_FOR_TESTS") throw new Exception("credentials mismatch");
            if (parameters["grant_type"] == "authorization_code" && parameters["code"] == "good")
                result.Content = new StringContent("""{"access_token":"AT1","refresh_token":"RT1","expires_in":5}""");
            else if (parameters["grant_type"] == "refresh_token" && parameters["refresh_token"]=="RT1")
                result.Content = new StringContent("""{"access_token":"AT2","refresh_token":"RT2","expires_in":3600}""");
            else throw new Exception("bad grant");
        } else if (url == "/api/v2/me/osu") {
            result.Content = new StringContent("""{"id":333,"username":"D","avatar_url":"https://a.ppy.sh/333","country_code":"FR","statistics":{"accuracy":0.985,"play_count":12,"pp":800,"country_rank":2,"global_rank":null},"rank_history":{"data":[0,5,10]}}""");
        } else if (url.StartsWith("/api/v2/users/333/scores/")) {
            var recent = url.Contains("recent") && url.Contains("include_fails=1");
            var s = JsonNode.Parse(recent ? """{"id":2345345345345,"ended_at":"2026-01-01T03:44:22Z","accuracy":1,"max_combo":123,"statistics":{"great":123},"pp":null,"rank":"X","passed":true,"mods":[{"acronym":"DT","settings":{"speed_change":1.15}}],"has_replay":true,"is_perfect_combo":true}""" :
              """{"id":34,"legacy_score_id":10,"ended_at":"2026-01-01T03:44:22Z","accuracy":0.985,"max_combo":430,"statistics":{"miss":3},"pp":567.321,"rank":"A","passed":true,"mods":[{"acronym":"NC"}],"has_replay":false,"legacy_perfect":false,"is_perfect_combo":true}""")!;
            s["beatmap"] = JsonNode.Parse("""{"id":1993,"difficulty_rating":5.4,"mode_int":0}""");
            s["beatmapset"] = JsonNode.Parse("""{"id":199,"artist":"test artist","title":"test title"}""");
            if (recent) result.Content = new StringContent("["+s.ToJsonString()+"]");
            else {
                int start = url.Contains("offset=100") ? 100 : 0;
                result.Content = new StringContent("["+string.Join(",",Enumerable.Range(start,100).Select(i=>{
                    s["id"]=i+1; s["legacy_score_id"]=4000000000L+i; return s.ToJsonString();
                }))+"]");
            }
        } else if (url == "/api/v2/users/333/beatmapsets/most_played?limit=100&offset=100") {
            result.Content = new StringContent("""[{"beatmap":{"id":1993,"mode":"osu"},"beatmapset":{"id":199}},{"beatmap":{"id":1994,"mode":"mania"},"beatmapset":{"id":199}}]""");
        } else if (url == "/api/v2/beatmaps/1993/scores/users/333/all?ruleset=osu&legacy_only=0") {
            result.Content = new StringContent("""{"scores":[{"id":423,"user_id":333,"beatmap_id":1993,"ended_at":"2026-02-01T03:44:22Z","has_replay":true},{"id":999,"user_id":334,"beatmap_id":1993,"ended_at":"2026-02-01T03:44:22Z"},{"id":998,"user_id":333,"beatmap_id":1994,"ended_at":"2026-02-01T03:44:22Z"}]}""");
        } else if (url == "/api/v2/beatmaps/1993") {
            result.Content = new StringContent("""{"id":1993,"mode":"osu","difficulty_rating":5.4,"max_combo":500,"beatmapset":{"id":199,"title":"title"}}""");
        } else if (url.StartsWith("/api/v2/beatmapsets/search")) {
            var parameters = HttpUtility.ParseQueryString(uri.Query);
            if(parameters["sort"]=="ranked_desc" && parameters["m"]=="0"){
                result.Content=new StringContent("""{"recommended_difficulty":4.321,"beatmapsets":[]}""");
                return result;
            }
            if (parameters["sort"] == "rating_desc") {
                if (parameters["s"] != "ranked" || parameters["m"] != "0" || parameters["q"] != "tag=\"skillset/jumps\" 音楽 stars 10")
                    throw new Exception("catalog filters");
                result.Content = new StringContent(parameters["cursor_string"] switch {
                    null => """{"total":90,"cursor_string":"abc-_123","beatmapsets":[{"id":199,"rating":9.35,"favourite_count":421,"play_count":4567,"beatmaps":[{"id":1993,"mode_int":0,"difficulty_rating":5.4,"status":"ranked","checksum":"50fa436510370e8db3bb2f16dfbb9cbc"},{"id":1998,"mode_int":0,"status":"ranked","convert":true}]}]}""",
                    "abc-_123" => """{"total":90,"cursor_string":null,"beatmapsets":[{"id":201,"beatmaps":[{"id":2012,"mode_int":0,"difficulty_rating":7.2,"status":"approved","checksum":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}]}]}""",
                    _ => throw new Exception("unexpected cursor")
                });
                return result;
            }
            if (!HttpUtility.UrlDecode(url).Contains("stars>=4.5 stars<=5.7")) throw new Exception("wrong query");
            if (HttpUtility.UrlDecode(url).Contains("tag=\"tech/slider tech\"")) {
                result.Content=new StringContent("""{"beatmapsets":[]}""");
                return result;
            }
            result.Content = new StringContent("""{"beatmapsets":[{"id":199,"beatmaps":[{"id":1993,"mode_int":0,"difficulty_rating":5.4,"status":"ranked"},{"id":1994,"mode_int":0,"difficulty_rating":4.2,"status":"ranked"},{"id":1995,"mode_int":3,"difficulty_rating":5.3,"status":"ranked"},{"id":1996,"mode_int":0,"difficulty_rating":5.2,"status":"loved"}]}]}""");
        } else if (url == "/api/v2/scores/444444/download") result.Content = new ByteArrayContent(new byte[100]);
        else if (url == "/api/v2/scores/555555/download") result.StatusCode = HttpStatusCode.NotFound;
        else if (url is "/osu/1993" or "/osu/2012") result.Content = new StringContent("osu file format v14\r\n");
        else if (url == "/api/v2/oauth/tokens/current" && request.Method == HttpMethod.Delete) result.StatusCode = HttpStatusCode.NoContent;
        else throw new Exception(url);
        return result;
    }
    protected override void Dispose(bool dispose) { }
}
