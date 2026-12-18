namespace Orbit;

public record SyncStatus(long Revision,bool Running,string Message);

// The window can be hidden or playing a replay. Only the desktop process owns the
// watchers, timers and archive writes. Network reads can overlap local discovery.
public sealed class LibrarySync(Archive archive,IAccountSource api,ReplayDownloads downloads,SemaphoreSlim gate) : IDisposable
{
    readonly LocalWatcher watcher=new();
    ArchiveData Data=>archive.Data;
    GameRoots? watched;
    public GameRoots Folders=>watched??new(Data.Lazer,Data.Stable);
    volatile SyncStatus status=new(0,false,"");
    public SyncStatus Status=>status;
    DateTimeOffset detectAt,accountAt,retryAt,reconcileAt;
    LocalChange retry;
    int retries;
    Task<OnlineData>? account;
    CancellationTokenSource? request;
    string accountWarning="";

    GameRoots Detect()=>GameFolders.Detect(Data.LazerOverride,Data.StableOverride,Data.Lazer,Data.Stable);
    void Done(string? warning=null)=>status=new(status.Revision+1,account!=null,
        warning??(account!=null?"Checking osu! scores…":accountWarning));
    public void Reset()
    {
        // Drop stale results on disconnect, account switch or a change to sync settings.
        CancelAccount();
        accountWarning="";
        accountAt=default;
        retry=LocalChange.None;retries=0;
        watcher.Configure(new(null,null));
        watched=null;
        Done();
    }

    void CancelAccount()
    {
        request?.Cancel();
        request?.Dispose();
        request=null;
        if(account!=null)_=account.ContinueWith(t=>{_ = t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
        account=null;
    }

    // All public mutations, including manually requested scans, hold the archive gate.
    public void SetAutomatic(bool value)
    {
        if(value==Data.AutoSync)return;
        Data.AutoSync=value;
        Reset();
        archive.Save();
    }

    public void SetFolders(string? lazer,string? stable)
    {
        // Allow editing one folder when the other is on an unplugged drive.
        if(lazer!=Data.LazerOverride)lazer=GameFolders.Validate(lazer,true);
        if(stable!=Data.StableOverride)stable=GameFolders.Validate(stable,false);
        if(lazer!=Data.LazerOverride)Data.Lazer=null;
        if(stable!=Data.StableOverride)Data.Stable=null;
        Data.LazerOverride=lazer;Data.StableOverride=stable;
        Reset();
        archive.Save();
    }

    LocalChange Configure(GameRoots roots,DateTimeOffset now)
    {
        var flags=watcher.Configure(roots);
        if(watched==null){flags=LocalChange.All;reconcileAt=now.AddMinutes(10);}
        else {
            if(watched.Lazer!=roots.Lazer)flags|=LocalChange.Lazer;
            if(watched.Stable!=roots.Stable)flags|=LocalChange.StableMaps|LocalChange.StablePlays;
        }
        watched=roots;
        detectAt=now.AddSeconds(20);
        return flags;
    }

    async Task Scan(GameRoots roots,LocalChange flags,bool full=false)
    {
        status=new(status.Revision,true,"Checking game folders…");
        try{
            var failed=await archive.Scan(roots,flags,full);
            retry=(retry & ~flags)|failed;
            if(retry==0)retries=0;
            else if(failed!=0){
                retries=Math.Min(5,retries+1);
                retryAt=DateTimeOffset.UtcNow.AddSeconds(5*(1<<(retries-1)));
            }
        }finally{archive.Progress=null;Done();}
    }

    void Apply(OnlineData online)
    {
        var profile=Data.Player=online.Profile;
        Data.History.RemoveAll(x=>x.Id==profile.Id&&x.Date.UtcDateTime.Date==DateTime.UtcNow.Date);
        Data.History.Add(new(profile.Id,DateTimeOffset.UtcNow,profile.Pp,profile.GlobalRank,profile.Accuracy,profile.PlayCount));
        archive.AddScores(online.Recent.Concat(online.Best),profile);
        Data.LastSync=DateTimeOffset.UtcNow;
        archive.Save();
        accountWarning="";
        accountAt=DateTimeOffset.UtcNow.AddMinutes(2);
        downloads.Start(automatic:true);
    }

    public async Task SyncNow(bool online,bool full=false)
    {
        var roots=Detect();
        if(Data.AutoSync)Configure(roots,DateTimeOffset.UtcNow);
        await Scan(roots,LocalChange.All,full);
        if(!online || !api.Connected)return;
        status=new(status.Revision,true,"Checking osu! scores…");
        archive.Progress="Syncing your osu! account";
        try{
            var fetch=account??api.SyncAsync();
            account=null;
            Apply(await fetch);
        }catch{
            accountAt=DateTimeOffset.UtcNow.AddMinutes(2);
            accountWarning="Couldn’t sync your osu! account.";
            throw;
        }finally{archive.Progress=null;Done();}
    }

    async Task Tick()
    {
        if(!Data.AutoSync)return;
        var now=DateTimeOffset.UtcNow;
        var flags=watcher.Poll();
        if(now>=retryAt)flags|=retry;
        // Recover changes missed during sleep or a dropped notification.
        if(now>=reconcileAt){flags|=LocalChange.All;reconcileAt=now.AddMinutes(10);}
        if(flags!=0 || watched==null || now>=detectAt)flags|=Configure(Detect(),now);
        if(flags!=0)await Scan(Folders,flags);
        // Give local files that arrived during the API call time to finish writing.
        if(watcher.Settling)return;
        if(account is {IsCompleted:true} fetch){
            account=null;
            try{Apply(await fetch);}
            catch{
                accountWarning=api.Connected?"Account sync interrupted. Orbit will retry.":"Reconnect osu! to resume account sync.";
                accountAt=DateTimeOffset.UtcNow.AddMinutes(2);
            }
            Done();
        }
        if(api.Connected && account==null && now>=accountAt){
            status=new(status.Revision,true,"Checking osu! scores…");
            request?.Dispose();
            request=new();
            account=api.SyncAsync(cancellation:request.Token);
        }
    }

    public async Task RunAsync(Task ready,CancellationToken token)
    {
        try{
            await ready.WaitAsync(token);
            while(!token.IsCancellationRequested){
                await gate.WaitAsync(token);
                try{await Tick();}
                catch{
                    retry=LocalChange.All;retryAt=DateTimeOffset.UtcNow.AddMinutes(1);
                    Done("Sync interrupted. Check your folders and available storage. Orbit will retry.");
                }finally{gate.Release();}
                await Task.Delay(2000,token);
            }
        }catch(OperationCanceledException) when(token.IsCancellationRequested){}
    }
    public void Dispose(){CancelAccount();watcher.Dispose();}
}
