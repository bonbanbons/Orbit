using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Orbit;

public class ArchiveData
{
    public Dictionary<string,Map> Maps {get;set;}=[];
    public Dictionary<string,Play> Plays {get;set;}=[];
    public Dictionary<string,string> Covers {get;set;}=[];
    public OnlineProfile? Player {get;set;}
    public List<Snapshot> History {get;set;}=[];
    public string? Lazer {get;set;}
    public string? Stable {get;set;}
    public DateTimeOffset? LastScan {get;set;}
    public DateTimeOffset? LastSync {get;set;}
    public int ReplayLimitMiB {get;set;}=256;
    public bool AutoDownload {get;set;}=true;
}
public record Snapshot(int Id,DateTimeOffset Date,double Pp,int? GlobalRank,double Accuracy,int PlayCount);
public sealed class Archive
{
    public ArchiveData Data {get;private set;}
    public string Root {get;}
    public ReplayCache Cache {get;}
    string Index => Path.Combine(Root,"index.json");
    string Maps => Path.Combine(Root,"charts");
    string Replays => Path.Combine(Root,"replays");
    readonly Dictionary<long,Play> onlineIds=[];
    public List<string> Notices=[];
    public string? Progress;
    static bool HashValid(string s)=>s.Length==32 && s.All(char.IsAsciiHexDigit);
    static string? Text(JsonElement x,string k)=>x.Get(k).ValueKind==JsonValueKind.String ? x.Get(k).GetString() : null;
    public Archive(string folder) {
        Root=folder;
        Directory.CreateDirectory(Maps); Directory.CreateDirectory(Replays);
        try { Data=File.Exists(Index) ? JsonSerializer.Deserialize<ArchiveData>(File.ReadAllBytes(Index),Util.Json)! : new(); }
        catch(JsonException){Data=JsonSerializer.Deserialize<ArchiveData>(File.ReadAllBytes(Index+".bak"),Util.Json)!;}
        Cache=new ReplayCache(folder);
        if(Data.ReplayLimitMiB is 0 or >=ReplayCache.MinMiB and <=ReplayCache.MaxMiB)
            Cache.LimitMiB=Data.ReplayLimitMiB;
        Cache.Trim();
        Cache.Removed+=Detach;
        foreach(var (key,m) in Data.Maps){
            var f=Path.Combine(Maps,key+".osu");
            if(HashValid(key))m.Path=File.Exists(f)?f:Cache.Find(key+".osu");
            m.Background=Data.Covers.GetValueOrDefault(key);
        }
        foreach(var (key,p) in Data.Plays) {
            if(p.Id>0)onlineIds[p.Id]=p;
            var f=Path.Combine(Replays,key+".osr");
            if(HashValid(key))p.Path=File.Exists(f)?f:Cache.Find(key+".osr");
        }
    }
    // Prior releases mixed downloads and imports. Only the new, separate cache is disposable.
    bool CachedReplay(Play p)=>p.Path!=null && Path.GetDirectoryName(p.Path)!=Replays;
    bool CachedChart(Map m)=>m.Path!=null && Path.GetDirectoryName(m.Path)!=Maps;
    void Detach(string name){
        var key=Path.GetFileNameWithoutExtension(name);
        if(name.EndsWith(".osr") && Data.Plays.TryGetValue(key,out var p) && CachedReplay(p))p.Path=null;
        if(name.EndsWith(".osu") && Data.Maps.TryGetValue(key,out var m) && CachedChart(m))m.Path=null;
    }
    public void ConfigureDownloads(int limit,bool auto){
        Cache.LimitMiB=limit;
        Data.ReplayLimitMiB=limit;
        Data.AutoDownload=auto;
        Save();
        Cache.Trim();
    }
    public void Save() {
        var tmp=Index+".new";
        using(var f=File.Create(tmp))JsonSerializer.Serialize(f,Data,Util.Json);
        if(File.Exists(Index))File.Replace(tmp,Index,Index+".bak");
        else File.Move(tmp,Index);
    }
    public bool HasUpdates(){
        if(Data.LastScan==null)return false;
        bool Changed(string? root,string file) {
            if(string.IsNullOrWhiteSpace(root))return false;
            var path=Path.Combine(root,file);
            var stamp=File.GetLastWriteTimeUtc(path);
            return stamp>Data.LastScan.Value.UtcDateTime && DateTime.UtcNow-stamp>TimeSpan.FromSeconds(3);
        }
        return Changed(Data.Lazer,"client.realm")||Changed(Data.Stable,"scores.db");
    }
    public void Clear() {
        Cache.Clear();Data=new();Cache.LimitMiB=Data.ReplayLimitMiB;onlineIds.Clear();Save();Save();
        foreach(var folder in new[]{Maps,Replays})
            foreach(var file in Directory.EnumerateFiles(folder))
                if(HashValid(Path.GetFileNameWithoutExtension(file)) && Path.GetExtension(file) is ".osu" or ".osr")File.Delete(file);
        Notices.Clear();
    }
    static void Persist(string path,byte[] file){
        if(File.Exists(path)) return;
        File.WriteAllBytes(path+".partial",file); File.Move(path+".partial",path,true);
    }
    public Map AddMap(byte[] file,string source,Map? meta=null) {
        var hash=Util.Hash(file);
        if(meta!=null && HashValid(meta.Hash) && meta.Hash!=hash)throw new InvalidDataException("Chart version differs.");
        var old=Data.Maps.GetValueOrDefault(hash);
        var m=meta??old??new Map{Hash=hash};
        m.Hash=hash;
        if(old?.Path==null || old.Patterns.Count==0)Chart.Parse(file,m);
        else {
            m.Patterns=old.Patterns;m.Objects=old.Objects;
            if(m.Bpm<=0)m.Bpm=old.Bpm;
            if(m.Length<=0)m.Length=old.Length;
        }
        var path=Path.Combine(Maps,hash+".osu");Persist(path,file);
        if(old!=null && CachedChart(old))Cache.Remove(hash+".osu");
        m.Path=path;
        m.Source=source;
        if(meta?.Background!=null)Data.Covers[hash]=meta.Background;
        m.Background=Data.Covers.GetValueOrDefault(hash);
        Data.Maps[hash]=m;
        return m;
    }
    public Play Merge(Play p,byte[]? bytes=null) {
        if(!HashValid(p.Hash) && !p.Hash.StartsWith("id-"))throw new InvalidDataException("Missing beatmap ID.");
        var fingerprint=$"{p.Hash}|{p.User.ToLowerInvariant()}|{p.Date.ToUnixTimeSeconds()}|{p.Combo}|{p.Misses}|{p.Great}";
        var key=Util.Hash(Encoding.UTF8.GetBytes(fingerprint));
        Play? existing=Data.Plays.GetValueOrDefault(key);
        if(existing==null && p.Id>0 && onlineIds.TryGetValue(p.Id,out var duplicate) && (p.UserId>0 && duplicate.UserId==p.UserId || string.Equals(p.User,duplicate.User,StringComparison.OrdinalIgnoreCase)))existing=duplicate;
        if(existing!=null) {
            key=existing.Key;
            if(p.Source=="Online"){
                existing.OnlineReplay=p.OnlineReplay;existing.Pp=p.Pp??existing.Pp;
                existing.Id=p.Id;existing.UserId=p.UserId;existing.User=p.User;
                existing.Accuracy=p.Accuracy;existing.Grade=p.Grade;existing.Passed=p.Passed;
                existing.Perfect|=p.Perfect;existing.Custom|=p.Custom;
                if(existing.Hash.StartsWith("id-"))existing.Hash=p.Hash;
            }else if(p.Source=="lazer" && existing.Source is "File" or "Online"){
                existing.Accuracy=p.Accuracy;existing.Passed=p.Passed;existing.Grade=p.Grade;
                existing.UserId=p.UserId;existing.Source=p.Source;
            }
            p=existing;
        }
        if(bytes!=null && (p.Path==null || CachedReplay(p))){
            var file=Path.Combine(Replays,key+".osr");
            Persist(file,bytes);
            if(CachedReplay(p))Cache.Remove(key+".osr");
            p.Path=file;p.Issue=null;p.DownloadFailed=false;
        }
        p.Key=key;
        if(p.Id>0)onlineIds[p.Id]=p;
        return Data.Plays[key]=p;
    }
    public Play Import(byte[] bytes,string source){
        var p=Replay.Parse(bytes,true).Score;
        if(p.User.Length>256)throw new InvalidDataException("Invalid player.");
        p.Source=source;
        if(Data.Maps.TryGetValue(p.Hash,out var m) && p.Great+p.Ok+p.Meh+p.Misses<m.Objects){p.Passed=false;p.Grade="F";}
        return Merge(p,bytes);
    }
    public Detail Analyze(Play p,bool detailed=true) {
        if(p.Path==null)throw new InvalidDataException("Add the replay file to inspect inputs.");
        if(!Data.Maps.TryGetValue(p.Hash,out var m) || m.Path==null)throw new InvalidDataException("Import the matching .osu file or map pack for this replay.");
        var r=detailed?ReadReplay(p)?.Replay:Replay.Parse(Util.Read(p.Path,16_777_216));
        var file=detailed?ChartBytes(p.Hash):Util.Read(m.Path,8_388_608);
        if(r==null || file==null)throw new InvalidDataException("Playback files unavailable. Download the replay again.");
        if(p.Source is "File" or "stable" && p.Great+p.Ok+p.Meh+p.Misses<m.Objects){p.Passed=false;p.Grade="F";}
        var result=Measure.Run(p,Chart.Parse(file),r,detailed);
        if(detailed){
            if(CachedReplay(p))Cache.Touch(p.Key+".osr");
            if(CachedChart(m))Cache.Touch(m.Hash+".osu");
        }
        p.Analysis=result.Stats;p.Issue=null;p.DownloadFailed=false;return result;
    }
    public void MeasurePending() {
        var todo=Data.Plays.Values.Where(p=>p.Path!=null && p.Analysis==null).ToList();
        int done=0;
        Parallel.ForEach(todo,new ParallelOptions{MaxDegreeOfParallelism=Math.Min(5,Environment.ProcessorCount)},p=>{
            try { Analyze(p,false); }
            catch(InvalidDataException e){p.Issue=e.Message;}
            catch{p.Issue="Could not decode this replay.";}
            Progress=$"Analyzed {Interlocked.Increment(ref done)} of {todo.Count} replays";
        });
    }
    static string Helper(){
        using var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("LibraryReader.exe");
        if(stream==null)return Path.Combine(AppContext.BaseDirectory,"LibraryReader.exe");
        string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Orbit","tools");
        Directory.CreateDirectory(path);
        var hash=Convert.ToHexString(SHA256.HashData(stream));
        var dest=Path.Combine(path,"reader-"+hash[..16]+".exe");
        if(File.Exists(dest)&&Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(dest)))==hash)return dest;
        stream.Position=0;
        using(var f=File.Create(dest))stream.CopyTo(f);
        return dest;
    }
    async Task Lazer(string root){
        Progress="Reading a copy of the lazer database";
        var psi=new ProcessStartInfo(Helper()){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8};
        psi.ArgumentList.Add(root);
        using var proc=Process.Start(psi)!;
        var err=proc.StandardError.ReadToEndAsync();
        var json=await proc.StandardOutput.ReadToEndAsync();
        await proc.WaitForExitAsync();
        if(proc.ExitCode!=0)throw new InvalidOperationException((await err).Trim() is {Length:>0} message ? message : "Could not read lazer.");
        using var doc=JsonDocument.Parse(json);
        int skipped=0;
        Progress="Reading lazer beatmaps";
        foreach(var a in doc.RootElement.Get("maps").EnumerateArray()){
            if(Text(a,"mode")!="osu" || Text(a,"path") is not string path)continue;
            try{
                var m=new Map{Ranked=a.Get("status").ValueKind==JsonValueKind.Number?a.Int("status") is 1 or 2:null,Hash=Text(a,"md5")??"",Id=a.Int("beatmapId"),SetId=a.Int("setId"),Title=Text(a,"title")??"",Artist=Text(a,"artist")??"",
                    Creator=Text(a,"creator")??"",Version=Text(a,"version")??"",Stars=a.Num("stars"),Bpm=a.Num("bpm"),Length=(int)(a.Num("length")/1000),
                    Ar=a.Num("ar"),Od=a.Num("od"),Cs=a.Num("cs"),MaxCombo=a.Int("maxCombo"),Background=Text(a,"backgroundPath")};
                if(Data.Maps.TryGetValue(m.Hash,out var old) && old.Path!=null && old.Source=="lazer"){
                    old.Ranked=m.Ranked??old.Ranked;old.Stars=m.Stars;old.MaxCombo=Math.Max(m.MaxCombo,old.MaxCombo);
                    if(m.Background!=null)Data.Covers[m.Hash]=old.Background=m.Background;
                    continue;
                }
                AddMap(Util.Read(path,8388608),"lazer",m);
            }catch{skipped++;}
        }
        Progress="Archiving local plays";
        foreach(var a in doc.RootElement.Get("scores").EnumerateArray()){
            if(Text(a,"mode")!="osu")continue;
            try{
                var stats=a.Get("statistics");var mods=Util.Mods(a.Get("mods"));
                var p=new Play{Custom=Util.Customized(a.Get("modsRaw")),Hash=Text(a,"md5")??"",User=Text(a,"user")??"Local",UserId=a.Int("userId"),Id=(long)a.Num("onlineId"),
                    Accuracy=a.Num("accuracy")*100,Combo=a.Int("combo"),Grade=Text(a,"rank")??"",Passed=a.Get("passed").ValueKind==JsonValueKind.True,
                    Misses=stats.Int("miss"),Great=stats.Int("great"),Ok=stats.Int("ok"),Meh=stats.Int("meh"),Mods=mods,Rate=Util.Rate(mods,a.Get("modsRaw")),
                    Date=a.Get("date").GetDateTimeOffset(),Pp=a.Get("pp").ValueKind==JsonValueKind.Number?a.Num("pp"):null,Source="lazer"};
                var added=Merge(p);
                if((added.Path==null || CachedReplay(added)) && Text(a,"replayPath") is { } f)Merge(added,Util.Read(f,16_777_216));
            }catch{skipped++;}
        }
        if(skipped>0)Notices.Add($"Skipped {skipped} unavailable lazer files.");
    }
    void Stable(string root){
        Progress="Scanning stable songs and replays";
        var files=StableReader.Scan(root);var eligible=new Dictionary<string,bool?>();var stars=StableReader.Stars(root,eligible);
        int skipped=0;
        foreach(var entry in files.Maps){
            try{
                var bytes=Util.Read(entry.Path,8388608);
                var hash=Util.Hash(bytes);
                if(Data.Maps.GetValueOrDefault(hash) is {Path:not null} cached && !CachedChart(cached)){
                    if(stars.TryGetValue(hash,out var rating))cached.Stars=rating;
                    cached.Ranked??=eligible.GetValueOrDefault(hash);
                    if(cached.Background==null && entry.Background!=null)Data.Covers[hash]=cached.Background=entry.Background;
                    continue;
                }
                AddMap(bytes,"stable",new Map{Hash=hash,Ranked=eligible.GetValueOrDefault(hash),Background=entry.Background,Stars=stars.GetValueOrDefault(hash)});
            }catch{skipped++;}
        }
        foreach(var f in files.Replays){
            try {Import(Util.Read(f,16_777_216),"stable");}catch{skipped++;}
        }
        foreach(var p in StableScores.Read(root)){
            if(Data.Maps.TryGetValue(p.Hash,out var m)&&p.Great+p.Ok+p.Meh+p.Misses<m.Objects){p.Passed=false;p.Grade="F";}
            Merge(p);
        }
        if(skipped>0)Notices.Add($"Skipped {skipped} non-standard or unreadable stable files.");
    }
    public async Task Scan(){
        Notices.Clear();
        var started=DateTimeOffset.UtcNow;
        var lazer=Data.Lazer??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"osu");
        var stable=Data.Stable??StableReader.Detect();
        if(File.Exists(Path.Combine(lazer,"client.realm"))){
            try{await Lazer(lazer);Data.Lazer=lazer;}
            catch(Exception e){Notices.Add("Lazer scan failed. "+e.Message);}
        }else if(Data.Lazer!=null)Notices.Add("Lazer folder needs client.realm.");
        if(stable!=null){
            try{Stable(stable);Data.Stable=stable;}
            catch(Exception e){Notices.Add("Stable scan failed. "+e.Message);}
        }
        MeasurePending();Data.LastScan=started;Save();
    }
    public string Online(OnlineMap a){
        var hash=HashValid(a.Hash)?a.Hash.ToLowerInvariant():Data.Maps.Values.FirstOrDefault(m=>m.Id==a.Id)?.Hash??"id-"+a.Id;
        if(!Data.Maps.TryGetValue(hash,out var m))
            Data.Maps[hash]=m=new Map{Ranked=a.Ranked,Hash=hash,Id=a.Id,Title=a.Title,Version=a.Version,Artist=a.Artist,Creator=a.Creator,SetId=a.SetId,
                Stars=a.Stars,Bpm=a.Bpm,Ar=a.Ar,Od=a.Od,Cs=a.Cs,Length=a.Length,MaxCombo=a.MaxCombo,Source="Online"};
        else if(a.Stars>0){m.Ranked=a.Ranked??m.Ranked;m.Stars=a.Stars;m.MaxCombo=Math.Max(m.MaxCombo,a.MaxCombo);}
        return hash;
    }
    public void AddScores(IEnumerable<OnlineScore> scores,OnlineProfile player){
        foreach(var a in scores.Where(s=>s.Map.Mode==0&&s.Map.Id>0))
            Merge(new Play{Hash=Online(a.Map),Id=a.Id,UserId=player.Id,User=player.Username,Date=a.Date,Accuracy=a.Accuracy,
                Combo=a.Combo,Misses=a.Misses,Great=a.Great,Ok=a.Ok,Meh=a.Meh,Pp=a.Pp,Grade=a.Grade,Passed=a.Passed,
                Mods=a.Mods,Rate=a.Rate,OnlineReplay=a.HasReplay,Custom=a.HasCustomMods,Perfect=a.PerfectCombo,Source="Online"});
    }
    public (byte[] Bytes,Replay Replay)? ReadReplay(Play p){
        if(p.Path==null)return null;
        if(!CachedReplay(p)){
            var local=Util.Read(p.Path,16_777_216);
            return (local,Replay.Parse(local));
        }
        if(Cache.Find(p.Key+".osr")==null){p.Path=null;return null;}
        try{
            var bytes=Util.Read(p.Path,16_777_216);
            var decoded=Replay.Parse(bytes);
            if(decoded.Score.Hash==p.Hash)return (bytes,decoded);
        }catch(Exception e) when(e is IOException or InvalidDataException or FormatException or ArgumentException
            or JsonException or InvalidOperationException or OverflowException){}
        Cache.Remove(p.Key+".osr");return null;
    }
    public byte[]? ChartBytes(string hash){
        if(!Data.Maps.TryGetValue(hash,out var m)||m.Path==null)return null;
        if(!CachedChart(m))return Util.Read(m.Path,8_388_608);
        if(Cache.Find(hash+".osu")==null){m.Path=null;return null;}
        try{
            var bytes=Util.Read(m.Path,8_388_608);
            if(Util.Hash(bytes)==hash)return bytes;
        }catch(Exception e) when(e is IOException or InvalidDataException){}
        Cache.Remove(hash+".osu");return null;
    }
    // Analyze first, even with storage disabled. Only a verified pair can enter the cache.
    public Detail AnalyzeDownload(Play p,Replay replay,byte[] bytes,byte[] chartBytes,bool detailed){
        if(replay.Score.UserId>0 && replay.Score.UserId!=p.UserId)
            throw new InvalidDataException("Unexpected replay player.");
        var hash=replay.Score.Hash;
        if(Util.Hash(chartBytes)!=hash)
            throw new InvalidDataException("osu! has another map revision. Import the matching .osu.");
        var chart=Chart.Parse(chartBytes);
        var result=Measure.Run(p,chart,replay,detailed);
        var original=Data.Maps[p.Hash];
        if(!Data.Maps.TryGetValue(hash,out var m)){
            m=chart.Info;m.Id=original.Id;m.SetId=original.SetId;m.Source="Online";
            Data.Maps.Add(hash,m);
        }
        p.Hash=hash;p.Analysis=result.Stats;p.Issue=null;p.DownloadFailed=false;
        m.Patterns=chart.Info.Patterns;m.Objects=chart.Info.Objects;
        if(m.Path==null)m.Path=Cache.Store(hash+".osu",chartBytes);
        else if(CachedChart(m))Cache.Touch(hash+".osu");
        if(p.Path==null)p.Path=Cache.Store(p.Key+".osr",bytes);
        else if(CachedReplay(p))Cache.Touch(p.Key+".osr");
        return result;
    }
}
