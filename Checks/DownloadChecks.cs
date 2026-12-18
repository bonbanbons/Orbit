using Orbit;

public static class DownloadChecks
{
    sealed class Source(byte[] chart,byte[] stable,byte[] lazer) : IReplaySource
    {
        public bool Connected => true;
        public List<long> Attempts { get; }=[];
        public bool Paused, Wait;
        public TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<byte[]> DownloadReplayAsync(long id,CancellationToken cancellation=default)
        {
            Attempts.Add(id);
            if(Paused)throw new DownloadPaused("Test cooldown");
            if(Wait){Entered.TrySetResult();await Task.Delay(Timeout.Infinite,cancellation);}
            if(id==25)throw new InvalidOperationException("Unavailable");
            return id==21?lazer:stable;
        }
        public Task<byte[]> DownloadMapAsync(int id,CancellationToken cancellation=default)
            => Task.FromResult(chart);
    }

    public static async Task Run(byte[] chart,byte[] stable,byte[] lazer)
    {
        static void Check(bool ok,string what){if(!ok)throw new Exception(what);}
        var root=Directory.CreateTempSubdirectory("OrbitDownloadCheck-");
        try
        {
            var a=new Archive(root.FullName);
            var api=new Source(chart,stable,lazer);
            var gate=new SemaphoreSlim(1);
            var queue=new ReplayDownloads(a,api,gate);
            a.Data.Player=new(17,"Player","","US",0,0,null,null,0,[]);
            var hash=Util.Hash(chart);
            a.Data.Maps.Add(hash,new Map{Id=111,Hash=hash,Source="Online"});
            Play Add(int id,int user=17,bool available=true) => a.Merge(new Play{
                Id=id,UserId=user,User="Player",Hash=hash,Date=DateTimeOffset.UnixEpoch.AddDays(id),Source="Online",
                OnlineReplay=available,Passed=true,Great=3,Misses=2
            });
            var first=Add(21);Add(22);Add(23);Add(24);Add(25);Add(26,18);Add(27,17,false);
            a.ConfigureDownloads(16,false);
            queue.Start(true);
            Check(!queue.Status().Running && queue.Status().Pending==5,"manual mode");
            queue.Start();
            await queue.Completion.WaitAsync(TimeSpan.FromSeconds(10));
            Check(queue.Status() is {Done:5,Analyzed:4,Failed:1,Pending:1},"full queue without three-file cap: "+queue.Status()+" "+string.Join(", ",a.Data.Plays.Values.Select(p=>p.Issue)));
            Check(api.Attempts.SequenceEqual([25L,24,23,22,21]),"eligible user only and newest first");
            Check(first.Analysis?.Matched==3 && first.Analysis.BySkill.ContainsKey("Jumps"),"skill evidence");
            var retains=a.Cache.Info().FreeBytes >= a.Cache.Info().ReserveBytes+1024*1024;
            if(retains)Check(a.Cache.Info() is {ReplayCount:4,ChartCount:1},"shared chart cached once");
            a=new Archive(root.FullName);
            first=a.Data.Plays[first.Key];
            queue=new ReplayDownloads(a,api,gate);
            Check(a.Cache.LimitMiB==16 && !a.Data.AutoDownload,"settings persisted");
            if(retains)Check(a.Analyze(first).Frames?.Count==9,"offline playback after restart");
            a.ConfigureDownloads(0,true);
            Check(!first.HasFile && first.Analysis?.Matched==3 && a.Cache.Info().UsedBytes==0,"summary after eviction");
            queue.Start(true);
            await queue.Completion;
            Check(api.Attempts.Count==5,"evicted and unavailable files do not automatically download again");
            var result=await queue.Fetch(first.Key);
            Check(result?.Frames?.Count==9 && a.Cache.Info().UsedBytes==0 && !first.HasFile,"manual streaming review with caching off");
            var denied=a.Data.Plays.Values.Single(p=>p.UserId==18);
            try{await queue.Fetch(denied.Key);throw new Exception("Allowed a different player");}
            catch(InvalidOperationException){}
            a.ConfigureDownloads(16,true);
            await queue.Fetch(first.Key);
            a.AddMap(chart,"File");
            a.Merge(first,lazer);
            a.Cache.Clear();
            Check(a.Analyze(first).Frames?.Count==9,"later local import survives cache clear");
            var pending=Add(28);
            api.Paused=true;queue.Start(true);
            await queue.Completion;
            Check(!queue.Status().Running && pending.Issue==null && queue.Status().Message=="Test cooldown","transient cooldown");
            api.Paused=false;api.Wait=true;queue.Start(true);
            await api.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Check(await gate.WaitAsync(TimeSpan.FromSeconds(2)),"archive available while downloading");
            try{queue.Stop();a.Cache.Clear();}finally{gate.Release();}
            await queue.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            Check(!pending.HasFile && pending.Analysis==null && !queue.Status().Running,"no refill after cancellation");
        }
        finally
        {
            if(root.Parent?.FullName==Path.TrimEndingDirectorySeparator(Path.GetTempPath()) && root.Name.StartsWith("OrbitDownloadCheck-"))
                root.Delete(true);
        }
    }
}
