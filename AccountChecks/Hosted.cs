using Microsoft.AspNetCore.Http.HttpResults;
using System.Net;
using System.Text;
using System.Web;
using Orbit;

class Hosted : HttpMessageHandler
{
    const string Origin = "https://login.example.org";
    const string Callback = "http://127.0.0.1:39127/oauth/callback";
    public Broker? Service;
    string? UsedExchange;
    public int Tokens;

    static void Check(bool success) { if (!success) throw new Exception("hosted test failed"); }
    static DefaultHttpContext Ctx(string? query=null, string? cookie=null) {
        var ctx=new DefaultHttpContext();
        ctx.RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider();
        ctx.Response.Body=new MemoryStream();
        if(query!=null)ctx.Request.QueryString=new QueryString(query);
        if(cookie!=null)ctx.Request.Headers.Cookie=cookie;
        return ctx;
    }
    static DefaultHttpContext Form(string form) {
        var ctx = Ctx();
        ctx.Request.Method = "POST";
        ctx.Request.ContentType="application/x-www-form-urlencoded";
        var body=Encoding.UTF8.GetBytes(form);
        ctx.Request.ContentLength=body.Length;
        ctx.Request.Body=new MemoryStream(body);
        return ctx;
    }
    public static async Task Run(string dir)
    {
        await CheckFailureCategories(dir);
        var mock = new Hosted();
        using (var fromMetadata = new OsuApi(dir, Callback, mock)) {
            Check(fromMetadata.HostedAvailable && fromMetadata.BeginHostedLogin().StartsWith(Origin+"/start?"));
        }
        using (var invalid = new OsuApi(dir, Callback, mock, "http://login.example.org")) Check(!invalid.HostedAvailable);
        using var broker = new Broker(Origin,"998","MY_MOCK_SECRET",mock);
        mock.Service=broker;
        using(var api=new OsuApi(dir,Callback,mock,Origin)){
            Check(api.HostedAvailable);
            var login=new Uri(api.BeginHostedLogin());
            Check(login.Host=="login.example.org" && !login.AbsoluteUri.Contains("MY_MOCK_SECRET"));
            var state=HttpUtility.ParseQueryString(login.Query)["state"]!;
            var start=Ctx(login.Query);
            var url=new Uri(((RedirectHttpResult)broker.Start(start)).Url!);
            var browser=start.Response.Headers.SetCookie.ToString().Split(';')[0];
            Check(browser.StartsWith("__Host-orbit="));
            Check(url.Host=="osu.ppy.sh" && !url.AbsoluteUri.Contains("MY_MOCK_SECRET"));
            var args=HttpUtility.ParseQueryString(url.Query);
            Check(args["redirect_uri"]==Origin+"/callback" && args["scope"]=="public identify" && args["state"]!=state);
            var upstream="?state="+args["state"]+"&code=mock_upstream";
            Check(((IStatusCodeHttpResult)broker.Callback(Ctx(upstream,"__Host-orbit=wrong"))).StatusCode==400);
            var final=new Uri(((RedirectHttpResult)broker.Callback(Ctx(upstream,browser))).Url!);
            Check(final.AbsoluteUri.StartsWith(Callback+"?") && !final.AbsoluteUri.Contains("mock_upstream"));
            Check(((IStatusCodeHttpResult)broker.Callback(Ctx(upstream,browser))).StatusCode==400);
            var desktop=HttpUtility.ParseQueryString(final.Query);
            Check(desktop["state"]==state);
            var bad=Form("ticket="+desktop["code"]+"&verifier="+new string('A',64));
            Check(((IStatusCodeHttpResult)await broker.ExchangeAsync(bad,false)).StatusCode==400);
            await api.CompleteLoginAsync(state,desktop["code"]);
            Check(api.Connected && mock.Tokens==1);
            Check(((IStatusCodeHttpResult)await broker.ExchangeAsync(Form(mock.UsedExchange!),false)).StatusCode==400);
            Check(((IStatusCodeHttpResult)await broker.ExchangeAsync(Form("refresh_token="+new string('A',64)+".RT1"),true)).StatusCode==400);
        }
        using(var api=new OsuApi(dir,Callback,mock,"https://different.example.org"))Check(!api.Connected);
        using(var api=new OsuApi(dir,Callback,mock,Origin)){
            Check(api.Connected);
            await api.DownloadReplayAsync(444444);
            Check(mock.Tokens==2);
            await api.DisconnectAsync();
            Check(!api.Connected);
        }
        Console.WriteLine("PASS hosted handshake, browser cookie, state, verifier, single-use tickets, host isolation, refresh MAC");
    }
    private sealed class FailureHandler(string error) : HttpMessageHandler
    {
        public int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Requests++;
            Check(request.RequestUri?.AbsoluteUri == Origin + "/exchange");
            if (error == "offline") throw new HttpRequestException("mock-sensitive-detail");
            var status = error switch {
                "rate_limit" => HttpStatusCode.TooManyRequests,
                "invalid_ticket" or "invalid_grant" or "invalid_request" => HttpStatusCode.BadRequest,
                "invalid_client" => HttpStatusCode.Unauthorized,
                "malformed" => HttpStatusCode.OK,
                _ => HttpStatusCode.BadGateway
            };
            var text = error == "malformed" ? "mock-sensitive-detail" :
                System.Text.Json.JsonSerializer.Serialize(new { error, detail="mock-sensitive-detail" });
            return Task.FromResult(new HttpResponseMessage(status){Content=new StringContent(text)});
        }
    }
    static async Task CheckFailureCategories(string dir)
    {
        foreach (var (code, category) in new[] {
            ("invalid_client","client"), ("invalid_grant","expired"), ("invalid_ticket","expired"),
            ("invalid_request","error"), ("offline","network"), ("upstream_blocked","unavailable"),
            ("upstream_unavailable","unavailable"), ("incomplete_token","unavailable"),
            ("rate_limit","unavailable"), ("malformed","unavailable"), ("mock-sensitive-detail","unavailable"),
            ("access_denied","denied")
        })
        {
            var handler = new FailureHandler(code);
            using var api = new OsuApi(dir, Callback, handler, Origin);
            var state = HttpUtility.ParseQueryString(new Uri(api.BeginHostedLogin()).Query)["state"];
            try { await api.CompleteLoginAsync("stale","mock-ticket"); throw new Exception("accepted stale state"); }
            catch (SignInFailure e) { Check(e.Category == "expired" && handler.Requests == 0); }
            try {
                await api.CompleteLoginAsync(state,"mock-ticket",code=="access_denied"?code:null);
                throw new Exception("accepted failed exchange");
            }
            catch (SignInFailure e) {
                Check(e.Category==category && !e.Message.Contains("mock-sensitive-detail") && !api.Connected);
                Check(handler.Requests==(code=="access_denied"?0:1));
            }
        }
        Console.WriteLine("PASS sanitized OAuth errors, stale callback, denied consent and no grant retries");
    }
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        var url = request.RequestUri!.AbsoluteUri;
        var body = request.Content==null?"":await request.Content.ReadAsStringAsync();
        if (url.StartsWith(Origin+"/")) {
            Check(request.Content!.Headers.ContentType!.ToString()=="application/x-www-form-urlencoded");
            Check(request.Headers.Authorization==null && !body.Contains("MY_MOCK_SECRET"));
            if(url.EndsWith("/exchange")) UsedExchange=body;
            var context = Form(body);
            var result=await Service!.ExchangeAsync(context,url.EndsWith("/refresh"));
            await result.ExecuteAsync(context);
            var responseText=Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());
            Check(!responseText.Contains("MY_MOCK_SECRET"));
            return new HttpResponseMessage((HttpStatusCode)context.Response.StatusCode) { Content = new StringContent(responseText) };
        }
        if (url=="https://osu.ppy.sh/oauth/token") {
            var args=HttpUtility.ParseQueryString(body);
            Check(args["client_secret"]=="MY_MOCK_SECRET" && args["client_id"]=="998");
            if (++Tokens==1) {
                Check(args["redirect_uri"]==Origin+"/callback" && args["code"]=="mock_upstream");
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("""{"access_token":"AT1","refresh_token":"RT1","expires_in":10}""")};
            }
            Check(args["grant_type"]=="refresh_token" && args["refresh_token"]=="RT1");
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("""{"access_token":"AT2","refresh_token":"RT2","expires_in":3600}""")};
        }
        Check(request.Headers.Authorization?.ToString()=="Bearer AT2");
        if(url=="https://osu.ppy.sh/api/v2/scores/444444/download")return new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(new byte[120])};
        if(url=="https://osu.ppy.sh/api/v2/oauth/tokens/current")return new HttpResponseMessage(HttpStatusCode.NoContent);
        throw new Exception(url);
    }
    protected override void Dispose(bool dispose) { }
}
