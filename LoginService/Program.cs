using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

// Public distribution only. Standalone personal builds do not need this service.
var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(options =>
{
    options.AddServerHeader = false;
    options.Limits.MaxRequestBodySize = 32768;
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(_ =>
        RateLimitPartition.GetFixedWindowLimiter("all", _ => Window(180)));
    options.AddFixedWindowLimiter("token", o => { o.Window = TimeSpan.FromMinutes(1); o.PermitLimit = 45; });
});
builder.Services.AddSingleton(new Broker(
    Environment.GetEnvironmentVariable("ORBIT_PUBLIC_URL"),
    Environment.GetEnvironmentVariable("OSU_CLIENT_ID"),
    Environment.GetEnvironmentVariable("OSU_CLIENT_SECRET"),
    new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }));
var app = builder.Build();
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers.CacheControl = "no-store";
    headers["Referrer-Policy"] = "no-referrer";
    headers["X-Content-Type-Options"] = "nosniff";
    headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'; base-uri 'none'";
    try { await next(); }
    catch (Exception) when (!context.Response.HasStarted)
    {
        // Do not log callbacks, grant bodies, tokens or upstream responses.
        context.Response.StatusCode = 502;
        await context.Response.WriteAsync("Sign-in could not be completed. Return to Orbit and try again.");
    }
});
app.UseRateLimiter();
app.MapGet("/start", (HttpContext ctx, Broker b) => b.Start(ctx));
app.MapGet("/callback", (HttpContext ctx, Broker b) => b.Callback(ctx));
app.MapPost("/exchange", (HttpContext ctx, Broker b) => b.ExchangeAsync(ctx, false)).RequireRateLimiting("token");
app.MapPost("/refresh", (HttpContext ctx, Broker b) => b.ExchangeAsync(ctx, true)).RequireRateLimiting("token");
app.Run();

static FixedWindowRateLimiterOptions Window(int permits) => new()
{
    PermitLimit = permits,
    Window = TimeSpan.FromMinutes(1)
};
