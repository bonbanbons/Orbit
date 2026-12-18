namespace Orbit;

public record ReplayStatus(bool Running, int Total, int Done, int Analyzed, int Failed, int Pending,
    string Message, long Revision);

// Start, Stop and Status are called with the archive gate held. Network waits never hold it.
public sealed class ReplayDownloads(Archive archive, IReplaySource source, SemaphoreSlim gate)
{
    readonly SemaphoreSlim transfer = new(1);
    readonly Queue<string> queue = new();
    readonly HashSet<long> scheduled = [];
    CancellationTokenSource? current;
    int owner, done, analyzed, failed;
    long revision, generation;
    bool paused;
    string message = "";
    public Task Completion { get; private set; } = Task.CompletedTask;

    bool Eligible(Play p) => source.Connected && p.Id>0 &&
        p.UserId>0 && p.UserId==archive.Data.Player?.Id &&
        (p.OnlineReplay || p.HasFile && archive.Data.Maps.GetValueOrDefault(p.Hash) is { Id:>0,HasChart:false });

    IEnumerable<Play> Pending() => archive.Data.Plays.Values
        .Where(p=>p.Analysis==null && Eligible(p));

    public ReplayStatus Status() => new(current!=null, scheduled.Count, done, analyzed, failed,
        Pending().Select(p=>p.Id).Distinct().Count(),message,revision);

    public void Start(bool automatic=false)
    {
        if (automatic && (paused || !archive.Data.AutoDownload)) return;
        if (!automatic) paused=false;
        if (!source.Connected || archive.Data.Player is not { } profile)
            throw new InvalidOperationException("Connect osu! and sync scores first.");
        if (current!=null && owner!=profile.Id) Stop();
        if (current==null)
        {
            done=analyzed=failed=0;
            scheduled.Clear();
            owner=profile.Id;
            message="";
        }
        // Failed or unavailable files are retried only on an explicit player request.
        foreach(var p in Pending().Where(p=>!automatic || !p.DownloadFailed).OrderByDescending(p=>p.Date))
            if(scheduled.Add(p.Id)) queue.Enqueue(p.Key);
        if(current!=null || queue.Count==0)return;
        var job=current=new CancellationTokenSource();
        Completion=Task.Run(()=>Process(job));
    }

    public void Stop(bool reset=false,bool pause=false)
    {
        if(reset || pause)paused=pause;
        generation++;
        if(current!=null)
        {
            current.Cancel();
            current=null;
            queue.Clear();
            message="Downloads stopped. Analyzed plays are saved.";
        }
        if(reset){scheduled.Clear();message="";done=analyzed=failed=0;}
    }

    async Task Process(CancellationTokenSource job)
    {
        try
        {
            while(true)
            {
                string key;
                await gate.WaitAsync(job.Token);
                try
                {
                    if(current!=job)return;
                    if(!source.Connected || owner!=archive.Data.Player?.Id){Stop(true);return;}
                    if(queue.Count==0)
                    {
                        message=failed==0 ? "Replay analysis complete." :
                            "Some replays were unavailable. Open a play to see why.";
                        current=null;
                        return;
                    }
                    key=queue.Dequeue();
                }
                finally{gate.Release();}

                bool success=false;
                string? issue=null;
                try {success=await Fetch(key,false,job.Token)!=null;}
                catch(OperationCanceledException) when(job.IsCancellationRequested){return;}
                catch(DownloadPaused){throw;}
                catch(SignInFailure e){throw new DownloadPaused(e.Message);}
                catch(Exception error) when(error is InvalidDataException or InvalidOperationException or FormatException
                    or EndOfStreamException or System.Text.Json.JsonException or ArgumentException)
                {
                    issue=error is InvalidDataException or InvalidOperationException
                        ? error.Message : "This replay could not be decoded. Try importing the original file.";
                }
                await gate.WaitAsync(job.Token);
                try
                {
                    if(current!=job)return;
                    done++;
                    if(success)analyzed++;
                    if(issue!=null && archive.Data.Plays.TryGetValue(key,out var p) && p.Analysis==null)
                    {
                        p.Issue=issue;p.DownloadFailed=true;failed++;archive.Save();revision++;
                    }
                }
                finally{gate.Release();}
            }
        }
        catch(OperationCanceledException) when(job.IsCancellationRequested){}
        catch(Exception e)
        {
            await gate.WaitAsync();
            try
            {
                if(current!=job)return;
                Stop();
                message=e is DownloadPaused ? e.Message : e is IOException or UnauthorizedAccessException
                    ? "Downloads paused. Check available storage and try again."
                    : "Downloads paused. Check your connection and try again.";
            }
            finally{gate.Release();}
        }
        finally{job.Dispose();}
    }

    // Manual requests return frames even with a zero cache. The queue retains only summaries in the index.
    public async Task<Detail?> Fetch(string key,bool detailed=true,CancellationToken cancellation=default)
    {
        await transfer.WaitAsync(cancellation);
        try
        {
            Play play;
            long epoch,id;
            (byte[] Bytes,Replay Replay)? stored;
            byte[]? chart;
            int mapId;
            void Check()
            {
                cancellation.ThrowIfCancellationRequested();
                if(generation!=epoch || !archive.Data.Plays.TryGetValue(key,out var saved) ||
                   !ReferenceEquals(saved,play) || play.Id!=id || !source.Connected || play.UserId!=archive.Data.Player?.Id)
                    throw new DownloadPaused("Replay request cancelled. Check your connected profile.");
            }

            await gate.WaitAsync(cancellation);
            try
            {
                if(!archive.Data.Plays.TryGetValue(key,out var p) || !Eligible(p))
                    throw new InvalidOperationException("Replay not available on the connected account.");
                play=p;id=p.Id;epoch=generation;
                if(!detailed && p.Analysis!=null)return null;
                stored=archive.ReadReplay(p);
                if(stored==null && !p.OnlineReplay)throw new InvalidDataException("Import the original replay file.");
                mapId=archive.Data.Maps.GetValueOrDefault(p.Hash)?.Id??0;
            }
            finally{gate.Release();}

            var bytes=stored?.Bytes??await source.DownloadReplayAsync(id,cancellation);
            var replay=stored?.Replay??Replay.Parse(bytes);
            await gate.WaitAsync(cancellation);
            try
            {
                Check();
                if(!detailed && play.Analysis!=null)return null;
                if(replay.Score.UserId>0 && replay.Score.UserId!=play.UserId)
                    throw new InvalidDataException("Unexpected replay player.");
                if((replay.Score.Id>0 && replay.Score.Id!=play.Id) ||
                    (replay.Score.LegacyId>0 && play.LegacyId>0 && replay.Score.LegacyId!=play.LegacyId))
                    throw new InvalidDataException("Unexpected replay score.");
                chart=archive.ChartBytes(replay.Score.Hash);
            }
            finally{gate.Release();}
            chart??=await source.DownloadMapAsync(mapId,cancellation);
            await gate.WaitAsync(cancellation);
            try
            {
                Check();
                if(!detailed && play.Analysis!=null)return null;
                var detail=archive.AnalyzeDownload(play,replay,bytes,chart,detailed);
                archive.Save();
                revision++;
                return detail;
            }
            finally{gate.Release();}
        }
        finally{transfer.Release();}
    }
}
