using Orbit;

public static class SyncChecks
{
    sealed class Account(Archive archive,byte[] replay,OnlineData scores):IAccountSource
    {
        public bool Connected=>true;
        public bool LocalFirst;
        public int Calls;
        public readonly List<long> Downloads=[];
        public Task<OnlineData> SyncAsync(int mode=0,CancellationToken cancellation=default)
        {
            Calls++;
            LocalFirst=archive.Data.Plays.Values.SingleOrDefault()?.Analysis?.Matched==3;
            return Task.FromResult(scores);
        }
        public Task<byte[]> DownloadReplayAsync(long id,CancellationToken cancellation=default)
        {
            Downloads.Add(id);
            return Task.FromResult(replay);
        }
        public Task<byte[]> DownloadMapAsync(int id,CancellationToken cancellation=default)
            => throw new Exception("Expected a local chart");
    }

    public static async Task Run(byte[] chart,byte[] replay)
    {
        var root=Directory.CreateTempSubdirectory("OrbitSync-");
        try{
            var stable=root.CreateSubdirectory("game");
            var songs=stable.CreateSubdirectory("Songs");
            var replays=stable.CreateSubdirectory("Replays");
            File.WriteAllBytes(Path.Combine(songs.FullName,"original.osu"),chart);
            File.WriteAllBytes(Path.Combine(replays.FullName,"first.osr"),replay);
            var archive=new Archive(Path.Combine(root.FullName,"profile"));
            archive.Data.LazerOverride=Path.Combine(root.FullName,"offline");
            archive.Data.StableOverride=stable.FullName;
            var player=new OnlineProfile(17,"Fixture","","US",0,0,null,null,0,[]);
            var map=new OnlineMap(111,11,Util.Hash(chart),"Test","","Regression","",0,4,120,8,5,4.5,11,5);
            var first=new OnlineScore(21,DateTimeOffset.UnixEpoch,map,60,3,2,3,0,0,22,"D",true,[],true,1,false,LegacyId:729);
            var second=first with { Id=22,LegacyId=0,Date=first.Date.AddDays(1) };
            var account=new Account(archive,replay,new(player,[first,second],[first]));
            using var gate=new SemaphoreSlim(1);
            using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var downloads=new ReplayDownloads(archive,account,gate);
            using var sync=new LibrarySync(archive,account,downloads,gate);
            var monitor=sync.RunAsync(Task.CompletedTask,cancel.Token);
            try{
                while(sync.Status.Revision<2)await Task.Delay(50,cancel.Token);
                await downloads.Completion.WaitAsync(cancel.Token);
                await gate.WaitAsync(cancel.Token);
                try{
                    if(!account.LocalFirst || account.Calls!=1 || !account.Downloads.SequenceEqual([22L]) ||
                        archive.Data.Plays.Count!=2 || archive.Data.Plays.Values.Any(p=>p.Analysis?.Matched!=3))
                        throw new Exception("Expected both analyses and only the missing download.");
                    sync.SetAutomatic(false);
                    if(new Archive(archive.Root).Data.AutoSync)throw new Exception("Pause was not saved.");
                    sync.Reset();archive.Clear();
                    if(archive.Data.AutoSync)throw new Exception("Clearing history would re-import game files.");
                }finally{gate.Release();}
            }finally{cancel.Cancel();await monitor;}
        }finally{
            if(root.Parent?.FullName==Path.TrimEndingDirectorySeparator(Path.GetTempPath()) && root.Name.StartsWith("OrbitSync-"))
                root.Delete(true);
        }
    }
}
