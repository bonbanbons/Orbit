using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using Orbit;

CultureInfo.DefaultThreadCurrentCulture=CultureInfo.InvariantCulture;
if(OrbitUpdates.TryApply(args))return;
const string origin="http://127.0.0.1:39127";
const string callback=origin+"/oauth/callback";
var root=Environment.GetEnvironmentVariable("ORBIT_DATA")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Orbit","profile");
bool headless=args.Contains("--headless");
using var running=new Mutex(false,@"Local\OrbitTracker39127");
using var activate=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\OrbitTracker39127Activate",out bool first);
if(!first){if(!headless)activate.Set();return;}
var desktop=headless?null:new DesktopSession(origin);
try {
using var updates=new OrbitUpdates(desktop!=null);
var archive=new Archive(root);
using var api=new OsuApi(root,callback);
var builder=WebApplication.CreateSlimBuilder(new WebApplicationOptions{Args=[],ContentRootPath=AppContext.BaseDirectory});
builder.WebHost.UseUrls(origin).ConfigureKestrel(k=>{k.AddServerHeader=false;k.Limits.MaxRequestBodySize=128*1024*1024;});
builder.Logging.ClearProviders();
var app=builder.Build();
var gate=new SemaphoreSlim(1);
var downloads=new ReplayDownloads(archive,api,gate);
using var sync=new LibrarySync(archive,api,downloads,gate);
var ready=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var generating=new SemaphoreSlim(1);
var assembly=Assembly.GetExecutingAssembly();
var resources=assembly.GetManifestResourceNames().Where(s=>s.StartsWith("Orbit.Web.")).ToDictionary(x=>"/"+x["Orbit.Web.".Length..],x=>x);
ArchiveData D()=>archive.Data;
Play Find(string key)=>D().Plays.GetValueOrDefault(key)??throw new InvalidDataException("Play not found.");
app.Use(async (c,next)=>{
    var req=c.Request;
    var headers=c.Response.Headers;
    headers["X-Content-Type-Options"]="nosniff";headers["Referrer-Policy"]="no-referrer";
    headers["Content-Security-Policy"]="default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'";
    headers.CacheControl="no-store";
    bool callbackRoute=HttpMethods.IsGet(req.Method)&&req.Path.Value is "/oauth/callback" or "/oauth/finished";
    if(req.Host.Value!="127.0.0.1:39127" || (!callbackRoute && req.Headers.Origin.Count!=0 && req.Headers.Origin.ToString()!=origin)
        || !callbackRoute && desktop!=null && req.Headers[DesktopSession.Header]!=desktop.Nonce
        || req.Path.StartsWithSegments("/api") && req.Headers["X-Orbit"]!="1"){c.Response.StatusCode=403;return;}
    try { await next(); }
    catch(Exception ex) when(!c.Response.HasStarted){
        c.Response.StatusCode=400;
        var error=ex is InvalidOperationException or InvalidDataException or ArgumentException ? ex.Message :
            ex is IOException ? "A local file could not be read or saved. Check available storage and try again." : "Orbit could not process this request. Check the files and try again.";
        if(args.Contains("--headless"))Console.Error.WriteLine(ex.GetType().Name+" "+ex.StackTrace);
        await c.Response.WriteAsJsonAsync(new{error});
    }
});
app.MapGet("/api/sync-status",()=>sync.Status);
app.MapGet("/api/update-status",()=>updates.Status);
app.MapPost("/api/update-check",()=>{updates.CheckNow();return Results.Json(updates.Status);});
app.MapPost("/api/update-settings",(JsonElement body)=>{
    var automatic=body.Get("automatic");
    if(automatic.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        throw new InvalidDataException("Choose whether to install updates automatically.");
    updates.SetAutomatic(automatic.GetBoolean());
    return Results.Json(updates.Status);
});
app.MapPost("/api/browse",async (JsonElement body,HttpContext context)=>{
    if(desktop==null)return Results.NotFound();
    var client=body.Get("client").ToString();
    if(client is not ("lazer" or "stable"))throw new InvalidDataException("Choose an osu! client.");
    var path=await desktop.ChooseFolderAsync(client=="lazer",context.RequestAborted);
    return Results.Json(new{path});
});
app.MapGet("/api/status",()=>new{progress=archive.Progress});
app.MapGet("/api/replay-status",async ()=>{
    await gate.WaitAsync();
    try{return downloads.Status();}finally{gate.Release();}
});
app.MapGet("/api/state",async ()=>{
    await gate.WaitAsync();
    try {
        var d=D();
        var cache=archive.Cache.Info();
        ready.TrySetResult();
        return Results.Bytes(JsonSerializer.SerializeToUtf8Bytes(new{maps=d.Maps,plays=d.Plays.Values.OrderByDescending(p=>p.Date),d.LastSync,d.LastScan,
            sync.Folders.Lazer,sync.Folders.Stable,d.AutoSync,d.LazerOverride,d.StableOverride,syncStatus=sync.Status,
            replayCache=new{cache.UsedBytes,cache.FreeBytes,cache.ReplayCount,cache.ChartCount,cache.LimitMiB,cache.ReserveBytes,d.AutoDownload},
            replayStatus=downloads.Status(),updates=updates.Status,
            player=d.Player,history=d.History.Where(x=>x.Id==d.Player?.Id),connected=api.Connected,hosted=api.HostedAvailable,desktop=desktop!=null,callback,notices=archive.Notices},Util.Json),"application/json");
    }finally{gate.Release();}
});
app.MapGet("/api/play/{key}",async (string key)=>{
    await gate.WaitAsync();
    try{return Results.Json(archive.Analyze(Find(key)));}finally{gate.Release();}
});
app.MapPost("/api/fetch",async (JsonElement body,HttpContext context)=>
    Results.Json(await downloads.Fetch(body.Get("key").ToString(),true,context.RequestAborted)));
app.MapGet("/api/catalog-chart/{id:int}",async (int id)=>
    Results.Bytes(await api.CatalogChartAsync(id),"application/octet-stream"));
app.MapGet("/api/chart/{hash}",async (string hash)=>{
    if(hash.Length!=32 || !hash.All(char.IsAsciiHexDigit))return Results.NotFound();
    await gate.WaitAsync();
    try {
        var file=D().Maps.GetValueOrDefault(hash)?.Path;
        if(file==null||!File.Exists(file))return Results.NotFound();
        var bytes=Util.Read(file,8388608);
        if(Util.Hash(bytes)!=hash)return Results.NotFound();
        return Results.Bytes(bytes,"application/octet-stream");
    }finally{gate.Release();}
});
app.MapGet("/cover/{hash}", async (string hash)=>{
    await gate.WaitAsync();
    string? file;try{file=D().Covers.GetValueOrDefault(hash);}finally{gate.Release();}
    if(file==null||!File.Exists(file))return Results.Redirect("/logo.svg");
    var bytes=Util.Read(file,24*1024*1024);
    if(bytes.Length<8)return Results.Redirect("/logo.svg");
    string? type=bytes[0]==255&&bytes[1]==216?"image/jpeg":bytes[0]==137&&bytes[1]==80?"image/png":bytes[0]==82&&bytes[1]==73?"image/webp":null;
    return type!=null?Results.Bytes(bytes,type):Results.Redirect("/logo.svg");
});
app.MapGet("/oauth/finished",(HttpRequest req)=>DesktopSession.FinishPage(req.Query["result"]));
app.MapGet("/oauth/callback",async (HttpRequest req)=>{
    string? callbackState = req.Query["state"];
    IResult Finish(string result){
        if(desktop==null)return Results.Redirect("/?auth="+result);
        if(!desktop.Complete(callbackState,result))return Results.Redirect("/oauth/finished?result=expired");
        return Results.Redirect("/oauth/finished?result="+result);
    }
    await gate.WaitAsync();
    try{
        // Ignore unsolicited or stale callbacks instead of resetting the open window.
        if(desktop!=null && !desktop.Accepts(callbackState))
            return Results.Redirect("/oauth/finished?result=expired");
        try {await api.CompleteLoginAsync(callbackState,req.Query["code"],req.Query["error"]);}
        catch(SignInFailure failure){return Finish(failure.Category);}
        catch{return Finish("error");}
        sync.Reset();downloads.Stop(true);D().Player=null;D().LastSync=null;
        try{
            archive.Save();
            // The desktop monitor starts with a local pass. Avoid keeping an OAuth
            // callback open while copying a potentially large game library.
            if(!D().AutoSync || desktop==null)await sync.SyncNow(true);
        }catch{return Finish(api.Connected?"retry":"expired");}
        return Finish("connected");
    }finally{archive.Progress=null;gate.Release();}
});
app.MapPost("/api/drill",async(Drill drill)=>{
    await generating.WaitAsync();
    try{return Results.File(await Task.Run(()=>Training.Build(drill)),"application/octet-stream",$"Orbit-{drill.Skill}-{drill.Bpm}.osz");}
    finally{generating.Release();}
});
app.MapPost("/api/import",async (HttpRequest req)=>{
    await gate.WaitAsync();
    try {
        archive.Progress="Matching files by beatmap checksum";
        int count=0,skipped=0;
        var form=await req.ReadFormAsync();
        void Import(string name,Stream input,long size){
            var ext=Path.GetExtension(name).ToLowerInvariant();
            if(size is <=0 or >16777216 || ext is not (".osu" or ".osr")){skipped++;return;}
            try{
                var bytes=new byte[(int)size];input.ReadExactly(bytes);
                if(ext==".osu")archive.AddMap(bytes,"File");else archive.Import(bytes,"File");
                count++;
            }catch{skipped++;}
        }
        foreach(var f in form.Files.Take(500)){
            using var file=f.OpenReadStream();
            if(Path.GetExtension(f.FileName).Equals(".osz",StringComparison.OrdinalIgnoreCase)){
                using var z=new ZipArchive(file,ZipArchiveMode.Read);
                long total=0;
                foreach(var entry in z.Entries.Where(x=>x.Name.EndsWith(".osu",StringComparison.OrdinalIgnoreCase)).Take(100)){
                    if(entry.Length>8388608 || (total+=entry.Length)>64*1024*1024){skipped++;continue;}
                    using var input=entry.Open();Import(entry.Name,input,entry.Length);
                }
            }else Import(f.FileName,file,f.Length);
        }
        if(count==0)throw new InvalidDataException("No readable osu!standard files. Use .osr, .osu or .osz files.");
        archive.MeasurePending();archive.Save();return new{count,skipped};
    }finally{archive.Progress=null;gate.Release();}
});
app.MapPost("/api/{action}",async (string action,JsonElement body)=>{
    await gate.WaitAsync();
    try{
        switch(action){
            case "login":{
                var url=api.BeginHostedLogin();
                var opened=desktop?.LaunchLogin(url)??false;
                return Results.Json(new{url,opened,desktop=desktop!=null});
            }
            case "disconnect":sync.Reset();downloads.Stop(true);await api.DisconnectAsync();D().Player=null;archive.Save();break;
            case "clear":
                if(body.Get("confirm").ToString()!="CLEAR")throw new InvalidOperationException("Type CLEAR to confirm.");
                sync.Reset();downloads.Stop(true);await api.DisconnectAsync();archive.Clear();break;
            case "auto-sync":
                var enabled=body.Get("enabled");
                if(enabled.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    throw new InvalidDataException("Choose whether to sync automatically.");
                sync.SetAutomatic(enabled.GetBoolean());
                break;
            case "scan":
            case "sync":
            case "folders":
                if(body.Get("lazer").ValueKind==JsonValueKind.String || body.Get("stable").ValueKind==JsonValueKind.String)
                    sync.SetFolders(body.Get("lazer").ValueKind==JsonValueKind.String?body.Get("lazer").GetString():D().LazerOverride,
                        body.Get("stable").ValueKind==JsonValueKind.String?body.Get("stable").GetString():D().StableOverride);
                await sync.SyncNow(action=="sync",full:true);
                break;
            case "replay-start":downloads.Start();return Results.Json(downloads.Status());
            case "replay-stop":downloads.Stop(pause:true);return Results.Json(downloads.Status());
            case "replay-settings":{
                var limit=body.Get("limitMiB");
                var auto=body.Get("autoDownload");
                if(limit.ValueKind!=JsonValueKind.Number || !limit.TryGetInt32(out int size) ||
                   size is not (0 or >=ReplayCache.MinMiB and <=ReplayCache.MaxMiB) ||
                   auto.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    throw new InvalidDataException("Choose 0 or a whole number from 16 to 32,768 MiB.");
                if(!auto.GetBoolean() && D().AutoDownload)downloads.Stop();
                archive.ConfigureDownloads(size,auto.GetBoolean());
                break;
            }
            case "replay-clear":{
                if(body.Get("confirm").ToString()!="CLEAR CACHE")
                    throw new InvalidDataException("Confirm clearing the replay cache.");
                downloads.Stop(pause:true);archive.Cache.Clear();archive.Save();
                var left=archive.Cache.Info();
                if(left.ReplayCount+left.ChartCount>0)throw new InvalidOperationException("Some cached files are in use. Close other apps and try again.");
                break;
            }
            case "search":return Results.Json(await api.SearchAsync(body.Num("stars"),focus:body.Get("focus").ToString()));
            case "catalog":return Results.Json(await api.CatalogAsync(body.Num("stars"),body.Get("focus").ToString(),
                body.Get("cursor").ToString(),body.Get("sort").ToString(),body.Get("query").ToString()));
            case "most":return Results.Json((await api.GetMostPlayedAsync(D().Player?.Id??0,body.Int("offset"))).Where(m=>m.Mode==0));
            case "history":{
                var player=D().Player??throw new InvalidOperationException("Sync your account first.");
                archive.Progress="Looking up your retained scores for this map";
                var scores=await api.GetMapScoresAsync(body.Int("id"),player.Id);
                archive.AddScores(scores,player);archive.Save();downloads.Start(automatic:true);return Results.Json(new{count=scores.Length});
            }
            case "quit":app.Lifetime.StopApplication(); break;
            default:return Results.NotFound();
        }
        return Results.Json(new{ok=true});
    }finally{archive.Progress=null;gate.Release();}
});
app.MapGet("/{**asset}",(HttpRequest req)=>{
    var path=req.Path=="/"?"/index.html":req.Path.Value!;
    if(!resources.TryGetValue(path,out var name))return Results.NotFound();
    var content=Path.GetExtension(path) switch {".css"=>"text/css",".js"=>"text/javascript",".wasm"=>"application/wasm",".svg"=>"image/svg+xml",".woff2"=>"font/woff2",".ico"=>"image/x-icon",_=>"text/html; charset=utf-8"};
    return Results.Stream(assembly.GetManifestResourceStream(name)!,content);
});
await app.StartAsync();
var updateLoop=updates.RunAsync(app.Lifetime.ApplicationStopping);
var monitor=desktop!=null||args.Contains("--watch-local")
    ? sync.RunAsync(ready.Task,app.Lifetime.ApplicationStopping) : Task.CompletedTask;
if(desktop!=null) {
    Func<string>? connect = api.HostedAvailable && !api.Connected && !File.Exists(Path.Combine(root,"index.json"))
        ? api.BeginHostedLogin : null;
    try {await desktop.RunAsync(root,activate,app.Lifetime.ApplicationStopping,connect);}
    finally {app.Lifetime.StopApplication();}
}
await app.WaitForShutdownAsync();
await monitor;
await gate.WaitAsync();
try{downloads.Stop();}finally{gate.Release();}
await downloads.Completion;
await updateLoop;
updates.InstallOnExit();
}
catch(Exception ex) when(!headless){
    DesktopSession.ReportStartupError(ex);
}

