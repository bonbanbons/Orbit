namespace Orbit;

public record Hit(int T,int X,int Y,string Kind,double? Offset,double? Error,string Outcome,int Type);
public record Counts(int Notes,int Clean,int Lost,int OffTarget,double Spacing,double Gap);
public record Summary(int Matched,int Considered,double? Bias,double? Ur,double Window,int Worst,
    int Drops,Dictionary<string,Counts> BySkill);
public record Detail(Summary Stats,List<Hit> Hits,List<Frame>? Frames,double Radius);

public static class Measure
{
    // Pattern estimates from circle and slider-head inputs. Never replace the game's score.
    public static Detail Run(Play play,Chart map,Replay replay,bool includeFrames=false){
        if(replay.Score.Hash!=map.Info.Hash) throw new InvalidDataException("The replay needs a different version of this beatmap.");
        if(play.Mods.Any(x=>x is not ("NM" or "CL" or "HD" or "HR" or "DT" or "NC" or "HT" or "DC" or "EZ" or "NF" or "FL" or "SD" or "PF" or "TD" or "SO" or "V2" or "FI")))
            throw new InvalidDataException("This mod changes input, timing or geometry. Only score stats are used.");
        var rate=play.Rate is >=.1 and <=3 ? play.Rate : 1;
        bool hr=play.Mods.Contains("HR"), ez=play.Mods.Contains("EZ");
        var od=Math.Clamp(map.Info.Od*(hr?1.4:ez?.5:1),0,10);
        var cs=Math.Clamp(map.Info.Cs*(hr?1.3:ez?.5:1),0,10);
        double radius=54.4-4.48*cs, great=Math.Floor(80-6*od)-.5, meh=Math.Floor(200-10*od)-.5;
        map.Classify(rate);
        var presses=new List<Frame>(); int held=0;
        foreach(var f in replay.Frames){
            int keys=((f.Keys&5)!=0?1:0) | ((f.Keys&10)!=0?2:0);
            if((keys&~held)!=0)presses.Add(f);
            held=keys;
        }
        int count=play.Great+play.Ok+play.Meh+play.Misses;
        var notes=map.Notes.Take(!play.Passed && count>0 ? count : map.Notes.Count)
            .Where(n=>n.Type!=8 && (play.Passed || n.T<=replay.Frames[^1].T+meh)).ToList();
        var hits=new List<Hit>();var errors=new List<double>();
        int first=0;
        foreach(var n in notes){
            var y=hr?384-n.Y:n.Y;
            while(first<presses.Count && presses[first].T<n.T-meh)first++;
            double? offset=null,error=null;string outcome="No press";
            double closest=great;
            for(int j=first;j<presses.Count && presses[j].T<=n.T+meh && j<first+256;j++){
                var f=presses[j];
                double dt=f.T-n.T;
                var dist=Math.Sqrt(Math.Pow(n.X-f.X,2)+Math.Pow(y-f.Y,2));
                if(dist<=radius){
                    first=j+1;offset=dt/rate;error=dist;errors.Add(offset.Value);
                    outcome=Math.Abs(dt)<=great?"Clean":dt<0?"Early":"Late";break;
                }
                if(Math.Abs(dt)<closest && dist<=radius*2.5){
                    closest=Math.Abs(dt);error=dist;outcome="Off target";
                }
            }
            hits.Add(new(n.T,n.X,y,n.Kind,offset,error,outcome,n.Type));
        }
        if(hits.Count==0 || errors.Count==0) throw new InvalidDataException("No presses matched. Check the map and replay.");
        double mean=errors.Average();
        double ur=10*Math.Sqrt(errors.Average(t=>(t-mean)*(t-mean)));
        double Median(IEnumerable<double> data) {
            var a=data.Where(x=>x>0).Order().ToArray();return a.Length==0?0:Math.Round(a[a.Length/2],1);
        }
        var groups=hits.Select((h,i)=>(h,i)).GroupBy(x=>x.h.Kind).ToDictionary(g=>g.Key,g=>{
            var missed=g.Where(x=>x.h.Outcome!="Clean").ToArray();
            var sample=missed.Length>=3 ? missed:g.ToArray();
            return new Counts(g.Count(),g.Count()-missed.Length,g.Count(x=>x.h.Offset==null),
                g.Count(x=>x.h.Outcome=="Off target"),Median(sample.Select(x=>notes[x.i].Distance)),
                Median(sample.Select(x=>notes[x.i].Gap/rate)));
        });
        var window=hits.GroupBy(h=>h.T/10000).MaxBy(g=>g.Sum(h=>h.Offset==null?2:h.Outcome!="Clean"?1:0))!;
        var stats=new Summary(errors.Count,hits.Count,Math.Round(mean,2),errors.Count>=2 ? Math.Round(ur,1):null,
            Math.Round(great/rate,1),window.Key*10000,window.Count(h=>h.Outcome!="Clean"),groups);
        return new(stats,hits,includeFrames?replay.Frames:null,radius);
    }
}
