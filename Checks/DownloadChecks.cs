using Orbit;

public static class DownloadChecks
{
    sealed class Source(byte[] chart,byte[] stable,byte[] lazer) : IReplaySource
    {
        public bool Connected => true;
        public List<long> Attempts { get; }=[];
        public List<int> ChartAttempts { get; }=[];
        public bool Paused, Wait;
        public TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<byte[]> DownloadReplayAsync(long id,CancellationToken cancellation=default)
        {
            Attempts.Add(id);
            if(Paused)throw new DownloadPaused("Test cooldown");
            if(Wait){Entered.TrySetResult();await Resume.Task.WaitAsync(cancellation);}
            if(id==25)throw new InvalidOperationException("Unavailable");
            return id==21?lazer:stable;
        }
        public Task<byte[]> DownloadMapAsync(int id,CancellationToken cancellation=default)
        {
            ChartAttempts.Add(id);
            return Task.FromResult(chart);
        }
    }

    static void Check(bool ok,string what){if(!ok)throw new Exception(what);}

    public static async Task Run(byte[] chart,byte[] stable,byte[] lazer)
    {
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
            await LocalFirst(root.FullName,chart,stable,lazer);
        }
        finally
        {
            if(root.Parent?.FullName==Path.TrimEndingDirectorySeparator(Path.GetTempPath()) && root.Name.StartsWith("OrbitDownloadCheck-"))
                root.Delete(true);
        }
    }

    static async Task LocalFirst(string root,byte[] chart,byte[] stable,byte[] lazer)
    {
        var hash=Util.Hash(chart);
        var player=new OnlineProfile(17,"Fixture","","US",0,0,null,null,0,[]);
        var map=new OnlineMap(111,11,hash,"Test","","Regression","",0,4,120,8,5,4.5,11,5);
        // The replay fixture ends at UnixEpoch. Its binary trailer is a stable ID.
        var score=new OnlineScore(21,DateTimeOffset.UnixEpoch.AddSeconds(4),map,60,3,2,3,0,0,
            22,"D",true,[],true,1,false,LegacyId:729);
        var timeout=TimeSpan.FromSeconds(5);
        using var gate=new SemaphoreSlim(1);
        Archive Open(string name)
        {
            var a=new Archive(Path.Combine(root,name));
            a.Data.Player=player;
            return a;
        }

        foreach(var test in new[]{"complete","corrupt","missing","chart-only"})
        {
            var a=Open(test);
            if(test!="chart-only")a.AddMap(chart,"stable");
            var local=a.Import(stable,"stable");
            Check(local is {Id:0,LegacyId:729},"stable replay has no API ID");
            var path=local.Path!;
            a.Save();
            a=Open(test);
            a.AddScores([score with {HasReplay=test!="chart-only"}],player);
            var merged=a.Data.Plays.Values.Single();
            Check(merged.Key==local.Key && merged is {Id:21,LegacyId:729,UserId:17} && merged.OnlineReplay==(test!="chart-only"),
                "stable ID joins the correct API score across timestamps and restarts");
            if(test=="corrupt")File.WriteAllBytes(path,[0,1,2]);
            if(test=="missing")File.Delete(path);
            a.MeasurePending();
            var source=new Source(chart,stable,lazer);
            var queue=new ReplayDownloads(a,source,gate);
            queue.Start(true);
            await queue.Completion.WaitAsync(timeout);
            Check(merged.Analysis?.Matched==3 && merged.Issue==null && !merged.DownloadFailed,
                test+" produced valid evidence");
            Check(test is "corrupt" or "missing" ? source.Attempts.SequenceEqual([21L]) : source.Attempts.Count==0,
                test+" downloads the replay only if needed");
            Check(test=="chart-only" ? source.ChartAttempts.SequenceEqual([111]) : source.ChartAttempts.Count==0,
                test+" downloads only missing chart data");
            if(test=="corrupt")
            {
                Check(File.ReadAllBytes(path).SequenceEqual(new byte[]{0,1,2}),"download preserved original bytes");
                var reopened=Open(test);
                var saved=reopened.Data.Plays[local.Key];
                Check(saved.Path!=path && (!saved.HasFile || reopened.Analyze(saved).Frames?.Count==9),
                    "bad local copy cannot shadow the valid download on restart");
                var repaired=reopened.Import(stable,"stable");
                reopened.Cache.Clear();
                Check(repaired.Key==saved.Key && reopened.Analyze(repaired).Frames?.Count==9,
                    "a later local replay repairs the same score outside the download cache");
            }
        }

        var ids=Open("ids");
        var original=ids.Import(stable,"stable");
        ids.AddScores([score with {Id=729,LegacyId=0}],player);
        Check(ids.Data.Plays.Count==2 && original.Id==0,"modern IDs never match an unrelated legacy ID");
        var realm=Open("realm");
        Play Lazer(long id,int user)=>realm.Merge(new Play{Source="lazer",Hash=hash,User=player.Username,
            Id=id,UserId=user,Date=DateTimeOffset.UnixEpoch,Combo=3,Misses=2,Great=3});
        var early=Lazer(0,17);
        Check(ReferenceEquals(early,Lazer(21,0)) && early is {Id:21,UserId:17},"late lazer ID keeps known user");
        realm.AddScores([score],player);
        Check(realm.Data.Plays.Count==1 && early.OnlineReplay,"late ID joins the online score");
        realm.AddScores([score with {Id=22}],player with {Id=18,Username="Other"});
        Check(realm.Data.Plays.Count==2 && early is {Id:21,UserId:17},"legacy ID never crosses players");

        var sameSecond=Open("fingerprint");
        var first=score with {LegacyId=0};
        var second=first with {Id=22};
        var recycled=first with {Id=23};
        for(int pass=0;pass<2;pass++)
        {
            sameSecond.AddScores([first,second],player);
            sameSecond.AddScores([recycled],player with {Id=18});
        }
        Check(sameSecond.Data.Plays.Values.OrderBy(p=>p.Id).Select(p=>(p.Id,p.UserId))
            .SequenceEqual([(21L,17L),(22L,17L),(23L,18L)]),
            "distinct scores and recycled usernames survive matching fingerprints and repeated scans");

        // Both files share the player's display name, map, hits, legacy ID and timestamp.
        // The replacement has modern score ID 21 and player ID 17.
        foreach(var (id,user) in new[]{(21,18),(22,17)})
        {
            var wrong=Open("wrong-"+id);
            wrong.Data.Player=player with {Id=user};
            wrong.AddMap(chart,"stable");
            var play=wrong.Import(stable,"stable");
            wrong.AddScores([score with {Id=id}],wrong.Data.Player);
            Check(play.UserId==user && play.Id==id,"joined stable replay before replacement");
            File.WriteAllBytes(play.Path!,lazer);
            wrong.MeasurePending();
            Check(play.Analysis==null && wrong.ReadReplay(play)==null,
                "background and detailed analysis reject mismatched score or player IDs");
        }

        // Deliver a local replay while its online counterpart is waiting on the network.
        var race=Open("arrival");
        race.AddMap(chart,"stable");
        race.AddScores([score],player);
        var waiting=new Source(chart,stable,lazer){Wait=true};
        var active=new ReplayDownloads(race,waiting,gate);
        active.Start(true);
        await waiting.Entered.Task.WaitAsync(timeout);
        Check(await gate.WaitAsync(timeout),"local arrival can use archive during replay request");
        Summary? evidence;
        try
        {
            var arriving=race.Import(stable,"stable");
            race.MeasurePending();
            evidence=arriving.Analysis;
        }
        finally{gate.Release();waiting.Resume.TrySetResult();}
        await active.Completion.WaitAsync(timeout);
        Check(evidence!=null && ReferenceEquals(evidence,race.Data.Plays.Values.Single().Analysis) &&
            race.Cache.Info().UsedBytes==0 && active.Status().Pending==0,"late download preserves local analysis");

        var paused=Open("pause");
        paused.AddScores([score,score with {Id=22,LegacyId=0,Date=score.Date.AddMinutes(-1)}],player);
        var blocker=new Source(chart,stable,lazer){Wait=true};
        var jobs=new ReplayDownloads(paused,blocker,gate);
        jobs.Start(true);
        await blocker.Entered.Task.WaitAsync(timeout);
        Check(await gate.WaitAsync(timeout),"pause can use archive during replay request");
        try{jobs.Stop(pause:true);}finally{gate.Release();}
        await jobs.Completion.WaitAsync(timeout);
        blocker.Wait=false;
        jobs.Start(true);
        Check(!jobs.Status().Running && jobs.Status().Pending==2 && blocker.Attempts.SequenceEqual([21L]),
            "automatic ticks respect a manual pause including queued work");
        jobs.Start();
        await jobs.Completion.WaitAsync(timeout);
        Check(jobs.Status().Pending==0 && blocker.Attempts.SequenceEqual([21L,21,22]),"manual start resumes both plays");
    }
}
