using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SharpCompress.Compressors.LZMA;

namespace Orbit;

public static class Util
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static string Hash(byte[] file) => Convert.ToHexStringLower(MD5.HashData(file));
    public static JsonElement Get(this JsonElement e, string k) => e.ValueKind==JsonValueKind.Object && e.TryGetProperty(k, out var v) ? v : default;
    public static int Int(this JsonElement e, string k) => int.TryParse(e.Get(k).ToString(), out var n) ? n : 0;
    public static double Num(string? s, double fallback=0) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) ? n : fallback;
    public static double Num(this JsonElement e, string k, double fallback=0) => Num(e.Get(k).ToString(),fallback);
    public static string[] Mods(JsonElement list) => list.ValueKind==JsonValueKind.Array ? list.EnumerateArray().Select(x=>x.ValueKind==JsonValueKind.String ? x.ToString() : x.Get("acronym").ToString()).Where(x=>x.Length>0).ToArray() : [];
    public static bool Customized(JsonElement list) => list.ValueKind==JsonValueKind.Array && list.EnumerateArray()
        .Any(m=>m.Get("settings") is {ValueKind: JsonValueKind.Object} settings && settings.EnumerateObject().Any());
    public static double Rate(string[] mods, JsonElement settings=default) {
        if (settings.ValueKind==JsonValueKind.Array)
            foreach(var m in settings.EnumerateArray())
                if (m.Get("settings").Num("speed_change") is >0 and <=3) return m.Get("settings").Num("speed_change");
        return mods.Any(m=>m is "DT" or "NC") ? 1.5 : mods.Any(m=>m is "HT" or "DC") ? .75 : 1;
    }
    public static byte[] Read(string path,int max) {
        using var f=File.OpenRead(path);
        if(f.Length>max || f.Length==0) throw new InvalidDataException("File is empty or exceeds the size limit.");
        byte[] b=new byte[(int)f.Length]; f.ReadExactly(b); return b;
    }
}
public class Map
{
    public string Hash {get;set;}="";
    public int Id {get;set;}
    public int SetId {get;set;}
    public string Title {get;set;}="Unknown beatmap";
    public string Artist {get;set;}="";
    public string Version {get;set;}="";
    public string Creator {get;set;}="";
    public bool? Ranked {get;set;}
    public double Stars {get;set;}
    public double Bpm {get;set;}
    public double Ar {get;set;}
    public double Od {get;set;}
    public double Cs {get;set;}
    public int Length {get;set;}
    public int MaxCombo {get;set;}
    public int Objects {get;set;}
    public string Source {get;set;}="";
    public bool HasCover => Background!=null;
    public bool HasChart => Path!=null;
    public Dictionary<string,int> Patterns {get;set;}=[];
    [JsonIgnore] public string? Path, Background;
}
public class Play
{
    public string Key {get;set;}="";
    public string Hash {get;set;}="";
    public string User {get;set;}="";
    public long UserId {get;set;}
    public long Id {get;set;}
    public long LegacyId {get;set;}
    public DateTimeOffset Date {get;set;}
    public double Accuracy {get;set;}
    public int Combo {get;set;}
    public int Misses {get;set;}
    public int Great {get;set;}
    public int Ok {get;set;}
    public int Meh {get;set;}
    public double? Pp {get;set;}
    public string Grade {get;set;}="";
    public bool Passed {get;set;}
    public bool Perfect {get;set;}
    public string[] Mods {get;set;}=[];
    public double Rate {get;set;}=1;
    public bool Custom {get;set;}
    public string Source {get;set;}="";
    public bool OnlineReplay {get;set;}
    public bool DownloadFailed {get;set;}
    public bool HasFile => Path != null;
    public string? Issue {get;set;}
    public Summary? Analysis {get;set;}
    [JsonIgnore] public bool LegacyReplay {get;set;}
    [JsonIgnore] public string? Path;
}
public record struct Frame(double T,double X,double Y,int Keys);
public record Replay(Play Score, List<Frame> Frames)
{
    // Both scores.db and .osr carry a legacy ID here, even for lazer.
    // Only the separate online_id field identifies a modern API score.
    internal static long ReadLegacyId(BinaryReader reader, int version) => version switch
    {
        >= 20140721 => Math.Max(0L, reader.ReadInt64()),
        >= 20121008 => Math.Max(0, reader.ReadInt32()),
        _ => 0
    };

    static string Unpack(byte[] data, int max) {
        if(data.Length<13 || data[0]>=225 || BitConverter.ToUInt32(data,1)>32*1024*1024)
            throw new InvalidDataException("Invalid replay compression header.");
        long len=BitConverter.ToInt64(data,5);
        if(len>max || len < -1) throw new InvalidDataException("Expanded replay too large.");
        using var input=new MemoryStream(data,13,data.Length-13,false);
        using var decoder=LzmaStream.Create(data[..5], input, -1, len, false);
        using var output=new MemoryStream();
        var buffer=new byte[32768]; int n;
        while((n=decoder.Read(buffer,0,buffer.Length))>0){
            if(output.Length+n>max) throw new InvalidDataException("Replay too large.");
            output.Write(buffer,0,n);
        }
        return Encoding.UTF8.GetString(output.ToArray());
    }
    public static Replay Parse(byte[] data,bool headerOnly=false) {
        using var r=new BinaryReader(new MemoryStream(data));
        string Str(){
            var tag=r.ReadByte(); if(tag==0)return "";
            if(tag!=11)throw new InvalidDataException("Invalid replay field.");
            int len=r.Read7BitEncodedInt();
            if(len<0 || len>2_000_000)throw new InvalidDataException("Invalid replay text.");
            return Encoding.UTF8.GetString(r.ReadBytes(len));
        }
        if(r.ReadByte()!=0)throw new InvalidDataException("Orbit currently supports osu!standard only.");
        var v=r.ReadInt32();
        var p=new Play{Hash=Str().ToLowerInvariant(),User=Str(),Source="File",LegacyReplay=v<30000001};
        Str();
        if(!System.Text.RegularExpressions.Regex.IsMatch(p.Hash,"^[a-f0-9]{32}$")) throw new InvalidDataException("Invalid beatmap checksum.");
        p.Great=r.ReadUInt16(); p.Ok=r.ReadUInt16(); p.Meh=r.ReadUInt16();
        r.ReadUInt32(); p.Misses=r.ReadUInt16(); r.ReadInt32(); p.Combo=r.ReadUInt16(); p.Perfect=r.ReadBoolean();
        var bits=r.ReadInt32();
        string[] names="NF EZ TD HD HR SD DT RX HT NC FL AT SO AP PF K4 K5 K6 K7 K8 FI RD CN TP K9 CO K1 K3 K2 V2 MR".Split();
        p.Mods=names.Where((_,i)=>(bits & (1<<i))!=0).Where(m=>!(m=="DT" && (bits&512)!=0 || m=="SD" && (bits&16384)!=0)).ToArray();
        Str(); p.Date=new DateTimeOffset(r.ReadInt64(),TimeSpan.Zero);
        var length=r.ReadInt32();
        if(length<=0 || length>r.BaseStream.Length-r.BaseStream.Position) throw new InvalidDataException("Replay frames missing.");
        byte[] packed=r.ReadBytes(length);
        if(r.BaseStream.Position<r.BaseStream.Length) p.LegacyId=ReadLegacyId(r,v);
        int total=p.Great+p.Ok+p.Meh+p.Misses;
        double ratio=(double)p.Great/Math.Max(1,total);
        p.Grade=ratio==1 ? "SS" : ratio>.9 && p.Misses==0 && p.Meh<=total*.01 ? "S" : ratio>.9 || ratio>.8 && p.Misses==0 ? "A" : ratio>.8 || ratio>.7 && p.Misses==0 ? "B" : ratio>.6 ? "C" : "D";
        if(p.Grade is "S" or "SS" && (bits & (8|1024))!=0)p.Grade+="H";
        int points=p.Great*300+p.Ok*100+p.Meh*50,max=total*300;
        JsonElement mods=default;
        if(v>=30000001) {
            if(r.BaseStream.Position+4<=r.BaseStream.Length) {
                var size=r.ReadInt32();
                if(size>0 && size<=r.BaseStream.Length-r.BaseStream.Position){
                    using var doc=JsonDocument.Parse(Unpack(r.ReadBytes(size),2_000_000));
                    var e=doc.RootElement;
                    if(e.Get("mods") is { ValueKind: JsonValueKind.Array } replayMods)mods=replayMods.Clone();
                    if(mods.ValueKind==JsonValueKind.Array)p.Mods=Util.Mods(mods);
                    if(e.Get("rank").ToString() is { Length:>0 and <=4 } grade && grade.All(char.IsAsciiLetter))p.Grade=grade;
                    if(long.TryParse(e.Get("online_id").ToString(),out var id) && id>0)p.Id=id;
                    p.UserId=e.Int("user_id");
                    int SliderPoints(JsonElement s)=>s.Int("large_tick_hit")*30+s.Int("slider_tail_hit")*150;
                    if(!p.Mods.Contains("CL") && e.Get("maximum_statistics").Int("great")==total){
                        points+=SliderPoints(e.Get("statistics")); max+=SliderPoints(e.Get("maximum_statistics"));
                    }
                }
            }
        }
        p.Accuracy=100.0*points/Math.Max(1,max); p.Passed=p.Grade!="F";
        p.Custom=Util.Customized(mods);p.Rate=Util.Rate(p.Mods,mods);
        if(headerOnly)return new(p,[]);
        var frames=new List<Frame>(); double t=0;int idx=0;
        var text=Unpack(packed,24*1024*1024);
        foreach(var range in text.AsSpan().Split(',')){
            var line=text[range];
            if(line.Length is 0 or >180 || line.StartsWith("-12345|"))continue;
            var a=line.Split('|'); if(a.Length<4) continue;
            double d=Util.Num(a[0]),x=Util.Num(a[1]),y=Util.Num(a[2]); t+=d;
            if(++idx>600000 || Math.Abs(t)>86_400_000)throw new InvalidDataException("Replay duration too long.");
            if(d<0 || idx<=2 && x==256 && y==-500 || Math.Abs(x)>10000 || Math.Abs(y)>10000) continue;
            frames.Add(new(t,x,y,(int)Util.Num(a[3])));
        }
        if(frames.Count<2)throw new InvalidDataException("No usable frames.");
        return new(p,frames);
    }
}

public record SliderTiming(int Spans,double SpanMs,double TickMs);
public record Note(int T, int X, int Y, int Type, string Kind, double Gap, double Distance)
{
    public SliderTiming? Slider {get;init;}
    public (int X,int Y)? Tail {get;init;}
    public int Run {get;init;}
    public int RunIndex {get;init;}
}
public class Chart
{
    public double StackLeniency {get;private set;}
    public Map Info=new();
    public List<Note> Notes=[];
    public static Chart Parse(byte[] file,Map? info=null){
        var chart=new Chart{Info=info??new Map{Hash=Util.Hash(file)}};
        var m=chart.Info;var notes=chart.Notes;
        var section=""; var tags=new Dictionary<string,string>();
        var tempi=new List<(int at,double bpm)>();
        var timing=new List<(double at,double duration,bool inherited)>();
        var sliders=new List<(int index,int spans,double length)>();
        int version=14;
        var text=Encoding.UTF8.GetString(file);
        if(!text.Contains("osu file format"))throw new InvalidDataException("Not an osu! beatmap.");
        foreach(var part in text.AsSpan().EnumerateLines()){
            var line=part.Trim().TrimStart('\uFEFF');
            if(line.IsEmpty || line.StartsWith("//")) continue;
            if(line.StartsWith("osu file format v"))version=(int)Util.Num(line["osu file format v".Length..].ToString(),14);
            if(line[0]=='['){ section=line.ToString(); continue; }
            if(section=="[HitObjects]"){
                var a=line.ToString().Split(',',6);
                if(a.Length<5)continue;
                var type=(int)Util.Num(a[3]);
                int t=(int)Util.Num(a[2]),x=(int)Util.Num(a[0]),y=(int)Util.Num(a[1]);
                if(notes.Count>70000 || Math.Abs((long)t)>86_400_000 || Math.Abs((long)x)>4096 || Math.Abs((long)y)>4096)throw new InvalidDataException("Invalid hit objects.");
                var prev=notes.LastOrDefault();
                double gap=prev==null?0:t-prev.T;
                double dist=prev==null || prev.Type!=1 ? 0 : Math.Sqrt(Math.Pow(x-prev.X,2)+Math.Pow(y-prev.Y,2));
                (int X,int Y)? tail=null;
                if((type&2)!=0 && a.Length==6){
                    var path=a[5].Split(',',4);
                    if(path.Length>=3 && int.TryParse(path[1],out int spans) && spans is >=1 and <=2048 &&
                       Util.Num(path[2]) is >0 and <=100000){
                        sliders.Add((notes.Count,spans,Util.Num(path[2])));
                        // Even spans return to the head. For a curved path the
                        // last control point approximates its trimmed endpoint.
                        if(spans%2==0)tail=(x,y);
                        else{
                            var point=path[0][(path[0].LastIndexOf('|')+1)..].Split(':',3);
                            if(point.Length>=2 && int.TryParse(point[0],out int ex) && int.TryParse(point[1],out int ey)
                               && ex is >=-4096 and <=4096 && ey is >=-4096 and <=4096)tail=(ex,ey);
                        }
                    }
                }
                notes.Add(new(t,x,y,(type&1)!=0?1:(type&2)!=0?2:8,"",gap,dist){Tail=tail});
            }else if(section=="[TimingPoints]"){
                var a=line.ToString().Split(',',8);
                if(a.Length<2)continue;
                double at=Util.Num(a[0]),duration=Util.Num(a[1],double.NaN);
                bool inherited=a.Length>6 ? a[6].Trim()=="0" : duration<0;
                if(!inherited && duration is >10 and <6000)tempi.Add(((int)at,60000/duration));
                if(inherited || duration is >10 and <6000)timing.Add((at,duration,inherited));
            }else if(section is "[General]" or "[Metadata]" or "[Difficulty]"){
                var colon=line.IndexOf(':');if(colon>0)tags[line[..colon].Trim().ToString()]=line[(colon+1)..].Trim().ToString();
            }
        }
        string S(string k)=>tags.GetValueOrDefault(k,"");
        double N(string k,double fb=0)=>Util.Num(S(k),fb);
        if(version>=6)chart.StackLeniency=Math.Clamp(N("StackLeniency",.7),0,1);
        if(N("Mode")!=0 || notes.Count==0)throw new InvalidDataException("Need an osu!standard chart with notes.");
        m.Title=S("Title");m.Artist=S("Artist");m.Version=S("Version");m.Creator=S("Creator");
        if(m.Id<=0)m.Id=(int)N("BeatmapID");
        if(m.SetId<=0)m.SetId=(int)N("BeatmapSetID");
        m.Objects=notes.Count;
        m.Od=Math.Clamp(N("OverallDifficulty",5),0,10); m.Ar=Math.Clamp(N("ApproachRate",m.Od),0,10); m.Cs=Math.Clamp(N("CircleSize",5),0,10);
        if(m.Bpm<=0&&tempi.Count>0)m.Bpm=tempi.Select((x,i)=>(x.bpm,dur:(i+1<tempi.Count?tempi[i+1].at:notes[^1].T)-x.at)).MaxBy(x=>x.dur).bpm;
        if(m.Length<=0)m.Length=Math.Max(0,notes[^1].T-notes[0].T)/1000;
        if(sliders.Count>0 && tempi.Count>0){
            // Inherited timing points change slider velocity, but leave the beat clock intact.
            // Pre-v8 maps adjust tick spacing inversely with velocity (OsuBeatmapConverter).
            var controls=timing.OrderBy(p=>p.at).ThenBy(p=>p.inherited).ToArray();
            double multiplier=Math.Clamp(N("SliderMultiplier",1.4),.4,3.6);
            double tickRate=Math.Clamp(N("SliderTickRate",1),.5,8);
            double beat=60000/tempi[0].bpm,velocity=1;
            int next=0;
            bool ticks=true;
            foreach(var (index,spans,length) in sliders){
                var note=notes[index];
                while(next<controls.Length && controls[next].at<=note.T){
                    var control=controls[next++];
                    if(!control.inherited)beat=control.duration;
                    ticks=!double.IsNaN(control.duration);
                    velocity=control.duration<0 ? Math.Clamp(-100/control.duration,.1,10):1;
                }
                double span=length*beat/(100*multiplier*velocity);
                double tick=ticks ? beat/tickRate/(version<8 ? velocity : 1) : 0;
                if(span>=1 && span*spans<=360000)
                    notes[index]=note with { Slider=new(spans,span,tick) };
            }
        }
        chart.Classify(1);
        m.Patterns=notes.Where(n=>n.Type!=8).GroupBy(n=>n.Kind).ToDictionary(g=>g.Key,g=>g.Count());
        return chart;
    }
    public void Classify(double rate) {
        // At least five close taps for a burst, ten for a stream. Assign the
        // complete run so the lead-in and release are evaluated in context.
        var run=new int[Notes.Count];
        for(int i=0;i<Notes.Count;){
            int j=i+1;
            var fastLimit=Info.Creator=="Orbit" && Info.Bpm>0?Math.Min(220,17000/Info.Bpm):156;
            while(j<Notes.Count && Notes[j-1].Type==1 && Notes[j].Type==1
                && Notes[j].Gap/rate>0 && Notes[j].Gap/rate<=fastLimit && Notes[j].Distance<155)j++;
            if(j-i>=5)Array.Fill(run,j-i,i,j-i);
            i=j;
        }
        double last=0;int runIndex=0;
        for(int i=0;i<Notes.Count;i++){
            var n=Notes[i];double gap=n.Gap/rate;
            string kind=n.Type==2?"Sliders":n.Distance>=155 && gap<=560?"Jumps":run[i]>=10?"Streams":run[i]>=5?"Bursts":
                gap is >0 and <650 && last is >0 and <650 && Math.Abs(gap-last)>.35*Math.Max(gap,last) && Notes[i-1].Type==1?"Rhythm":"Timing";
            if(run[i]==0)runIndex=0;
            else runIndex=i==0 || runIndex==run[i-1] ? 1 : runIndex+1;
            Notes[i]=n with {Kind=kind,Run=run[i],RunIndex=runIndex}; last=gap;
        }
    }
}
