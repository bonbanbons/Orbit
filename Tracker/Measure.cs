namespace Orbit;

public record Hit(int T,double X,double Y,string Kind,double? Offset,double? Error,string Outcome,int Type)
{
    public MotionInfo? Motion {get;init;}
    public InputInfo? Input {get;init;}
    // Offset is reserved for on-target matches (bias and UR). Tap also covers
    // plausible unused presses near a missed target. Both use real milliseconds.
    public double? Tap {get;init;}
    public double? Dx {get;init;}
    public double? Dy {get;init;}
    public double? Margin {get;init;}
    public double? Edge {get;init;}
    public string? Direction {get;init;}
    public string? Aim {get;init;}
    public string? Judgement {get;init;}
    public string Reason {get;init;}="";
    public bool ComboRisk {get;init;}
    public int? RiskTime {get;init;}
    public string? Checkpoint {get;init;}
    public double Gap {get;init;}
    public double PreviousGap {get;init;}
    public double Spacing {get;init;}
    public double? Heading {get;init;}
    public double? Angle {get;init;}
    public string? Approach {get;init;}
    public int Run {get;init;}
    public int RunIndex {get;init;}
    public double SliderMs {get;init;}
}

public record Counts(int Notes,int Clean,int Lost,int OffTarget,double Spacing,double Gap)
{
    public int ExtraPresses {get;init;}
    public int ExtraTargets {get;init;}
    public int RapidPresses {get;init;}
    public int HeldInputs {get;init;}
    public int RepeatedSide {get;init;}
    public int JumpPaths {get;init;}
    public int PassThrough {get;init;}
    public int LateArrival {get;init;}
    public int Rushing {get;init;}
    public int Slowing {get;init;}
    public int Runs {get;init;}
    public int Early {get;init;}
    public int Late {get;init;}
    public int NoPress {get;init;}
    public int SliderRelease {get;init;}
    public int ComboRisks {get;init;}
    public int Overshoot {get;init;}
    public int Undershoot {get;init;}
    public double MissBy {get;init;}
    public double AimBy {get;init;}
    public string? Direction {get;init;}
    public string? Approach {get;init;}
    public double? Heading {get;init;}
    public double? Angle {get;init;}
    public double PreviousGap {get;init;}
    public int Run {get;init;}
    public int RunIndex {get;init;}
    public double SliderMs {get;init;}
}

public record Summary(int Matched,int Considered,double? Bias,double? Ur,double Window,int Worst,
    int Drops,Dictionary<string,Counts> BySkill)
{
    public int Version {get;init;} // Older archives deserialize to zero.
    public int Unmatched=>Considered-Matched;
    public int ComboRisks {get;init;}
    public double GoodWindow {get;init;}
    public double MehWindow {get;init;}
    public double? Drift {get;init;}
    public bool? HitCountsMatch {get;init;}
}
public record Detail(Summary Stats,List<Hit> Hits,List<Frame>? Frames,double Radius);

public static class Measure
{
    static readonly string[] Directions=["right","down-right","down","down-left","left","up-left","up","up-right"];
    static double Bearing(double x,double y)=>(Math.Atan2(y,x)*180/Math.PI+360)%360;
    static string Direction(double heading)=>Directions[(int)((heading+22.5)/45)%8];
    static double Distance(double x,double y)=>Math.Sqrt(x*x+y*y);

    // Chart times stay on the replay clock. Timing margins and practice intervals
    // are divided by clock rate once, after matching, for comparison across mods.
    public static Detail Run(Play play,Chart map,Replay replay,bool includeFrames=false)
    {
        if(replay.Score.Hash!=map.Info.Hash)throw new InvalidDataException("The replay needs a different version of this beatmap.");
        if(play.Mods.Any(x=>x is not ("NM" or "CL" or "HD" or "HR" or "DT" or "NC" or "HT" or "DC" or "EZ" or "NF" or "FL" or "SD" or "PF" or "TD" or "SO" or "V2" or "FI")))
            throw new InvalidDataException("This mod changes input, timing or geometry. Only score stats are used.");
        if(replay.Frames.Count==0)throw new InvalidDataException("No usable frames.");
        var rate=play.Rate is >=.1 and <=3 ? play.Rate : 1;
        bool hr=play.Mods.Contains("HR"), ez=play.Mods.Contains("EZ");
        bool classic=replay.Score.LegacyReplay || play.Mods.Contains("CL") || play.Source=="stable";
        var od=Math.Clamp(map.Info.Od*(hr?1.4:ez?.5:1),0,10);
        var cs=Math.Clamp(map.Info.Cs*(hr?1.3:ez?.5:1),0,10);
        // ppy/osu: OsuHitWindows.SetDifficulty and LegacyRulesetExtensions.CalculateScaleFromCircleSize.
        double radius=(54.4-4.48*cs)*1.00041;
        double great=Math.Floor(80-6*od)-.5, good=Math.Floor(140-8*od)-.5, meh=Math.Floor(200-10*od)-.5;
        map.Classify(rate);

        var frames=replay.Frames;
        for(int i=1;i<frames.Count;i++)
            if(frames[i].T<frames[i-1].T){frames=frames.OrderBy(f=>f.T).ToList();break;}
        var presses=new List<Frame>();
        var releases=new List<(double From,double To)>();
        int held=0;
        double up=frames[0].T;
        foreach(var f in frames){
            int keys=((f.Keys&5)!=0?1:0) | ((f.Keys&10)!=0?2:0);
            if((keys&~held)!=0)presses.Add(f);
            if(keys==0 && held!=0)up=f.T;
            if(held==0 && keys!=0)releases.Add((up,f.T));
            held=keys;
        }
        if(held==0)releases.Add((up,frames[^1].T));

        int count=play.Great+play.Ok+play.Meh+play.Misses;
        var notes=map.Notes.Take(!play.Passed && count>0 ? count : map.Notes.Count)
            .Where(n=>n.Type!=8 && (play.Passed || n.T<=frames[^1].T+meh)).ToList();
        if(notes.Count==0)throw new InvalidDataException("No playable circle or slider head was recorded.");
        var ar=Math.Clamp(map.Info.Ar*(hr?1.4:ez?.5:1),0,10);
        var stack=StackOffsets(notes,ar,map.StackLeniency,radius);
        double X(Note n)=>n.X+stack.GetValueOrDefault(n);
        double Y(Note n)=>(hr?384-n.Y:n.Y)+stack.GetValueOrDefault(n);
        double Radial(Note n,Frame f)=>Distance(f.X-X(n),f.Y-Y(n));

        // Reserve in-circle matches first. A nearby miss must never recycle a
        // key press that was already consumed by a later circle in a stream.
        var matched=new int[notes.Count];
        Array.Fill(matched,-1);
        int first=0;
        for(int i=0;i<notes.Count;i++){
            var n=notes[i];
            while(first<presses.Count && presses[first].T<n.T-meh)first++;
            for(int j=first;j<presses.Count && presses[j].T<=n.T+meh && j<first+256;j++){
                if(Radial(n,presses[j])>radius)continue;
                matched[i]=j;
                first=j+1;
                break;
            }
        }

        var hits=new List<Hit>(notes.Count);
        var used=new int[notes.Count];
        var errors=new List<double>();
        int next=0;
        first=0;
        int checkpointBudget=250000;
        bool fullCombo=play.Perfect || (play.Passed && play.Misses==0 && map.Info.MaxCombo>0 && play.Combo>=map.Info.MaxCombo);
        for(int i=0;i<notes.Count;i++){
            var n=notes[i];
            double x=X(n),y=Y(n);
            bool valid=matched[i]>=0;
            int index=matched[i];
            if(!valid){
                // Search only spare presses between the preceding and next valid inputs.
                // Allow a small extra interval for taps just outside the 50 window.
                while(next<notes.Count && (next<=i || matched[next]<0))next++;
                int end=next<notes.Count ? matched[next] : presses.Count;
                double reach=meh+50*rate;
                while(first<end && presses[first].T<n.T-reach)first++;
                double best=double.PositiveInfinity;
                for(int j=first;j<end && j<first+256 && presses[j].T<=n.T+reach;j++){
                    var f=presses[j];
                    double Cost(Note target){
                        double dt=Math.Abs(f.T-target.T),dist=Radial(target,f);
                        if(dt>reach || dist>2.5*radius || (dist>radius && dt>meh))return double.PositiveInfinity;
                        return dt/meh+dist/(2.5*radius);
                    }
                    double cost=Cost(n);
                    if(cost>=best)continue;
                    // Avoid blaming the earlier circle for an overlapping target's closer press.
                    if(i+1<next && Cost(notes[i+1])<=cost)continue;
                    index=j;best=cost;
                }
            }
            used[i]=index;
            if(index>=0)first=index+1;
            Frame? input=index>=0 ? presses[index] : null;
            double? dtMap=input?.T-n.T,tap=dtMap/rate;
            double? dx=input?.X-x,dy=input?.Y-y;
            double? distance=input.HasValue ? Radial(n,input.Value) : null;
            double? margin=dtMap.HasValue ? (great-Math.Abs(dtMap.Value))/rate:null;
            double? edge=radius-distance;
            if(valid)errors.Add(tap!.Value);
            string reason=input==null ? "no-press" : edge<0 ? "off-target" :
                margin>=0 ? "centered" : tap<0 ? "early" : "late";
            // A stable or Classic slider is judged by its collected components.
            // A head's timing margin is still useful as a practice reference.
            string? judgement=classic && n.Type==2 ? null : !valid ? "Miss" :
                margin>=0 ? "Great" : Math.Abs(dtMap!.Value)<=good ? "Ok" : "Meh";
            int? riskTime=!valid && !fullCombo ? n.T : null;
            string? checkpoint=null;
            if(valid && !fullCombo && n.Slider is { } slider && checkpointBudget>0){
                var release=UnheldCheckpoint(n.T,slider,input!.Value.T,releases,ref checkpointBudget);
                if(release.HasValue){
                    reason="slider-release";
                    (riskTime,checkpoint)=release.Value;
                }
            }

            bool follows=i>0 && notes[i-1].Type==1 && n.Gap==n.T-notes[i-1].T;
            double spacing=follows ? Distance(x-X(notes[i-1]),y-Y(notes[i-1])) : 0;
            double? heading=spacing>0 ? Bearing(x-X(notes[i-1]),y-Y(notes[i-1])) : null;
            double? previousHeading=follows ? hits[i-1].Heading : null;
            string? aim=null;
            if(reason=="off-target" && heading.HasValue && matched[i-1]>=0 &&
               n.Distance>=Math.Max(100,2.5*radius) && n.Gap/rate is >=40 and <=650){
                // Project beyond the target along the previous jump. Sideways
                // errors and ambiguous short overlaps do not imply overtravel.
                double projection=(dx!.Value*(x-X(notes[i-1]))+dy!.Value*(y-Y(notes[i-1])))/(spacing*distance!.Value);
                aim=projection>=.8 ? "overshoot" : projection<=-.8 ? "undershoot" : null;
            }
            string outcome=reason switch {
                "off-target"=>"Off target","no-press"=>"No press","early"=>"Early",
                "late"=>"Late","slider-release"=>"Released",_=>"Clean"
            };
            hits.Add(new(n.T,x,y,n.Kind,valid ? tap:null,distance,outcome,n.Type){
                Tap=tap,Dx=dx,Dy=dy,Margin=margin,Edge=edge,
                Direction=!distance.HasValue ? null : distance<.5 ? "center" : Direction(Bearing(dx!.Value,dy!.Value)),
                Aim=aim,Judgement=judgement,Reason=reason,ComboRisk=riskTime.HasValue,
                RiskTime=riskTime,Checkpoint=checkpoint,
                Gap=follows ? n.Gap/rate : 0,PreviousGap=follows ? hits[i-1].Gap : 0,Spacing=spacing,
                Heading=heading,Approach=heading.HasValue ? Direction(heading.Value) : null,
                Angle=heading.HasValue && previousHeading.HasValue ?
                    Math.Abs(Math.IEEERemainder(heading.Value-previousHeading.Value,360)) : null,
                Run=n.Run,RunIndex=n.RunIndex,SliderMs=n.Slider is { } s ? s.SpanMs*s.Spans/rate : 0
            });
        }
        if(errors.Count==0 && hits.All(h=>!h.Tap.HasValue) && play.Misses<hits.Count)
            throw new InvalidDataException("No presses matched. Check the map and replay.");

        double mean=errors.Count>0 ? errors.Average():0;
        double? ur=errors.Count>=2 ? Math.Round(10*Math.Sqrt(errors.Average(t=>(t-mean)*(t-mean))),1):null;
        int third=errors.Count/3;
        double? drift=errors.Count>=30 ? Math.Round(errors.TakeLast(third).Average(x=>Math.Abs(x))-
            errors.Take(third).Average(x=>Math.Abs(x)),1):null;
        InputReview.Analyze(hits,frames,rate,radius,used,map.Notes);
        Motion.Analyze(hits,frames,rate,radius);
        var groups=hits.GroupBy(h=>h.Kind).ToDictionary(g=>g.Key,g=>Group(g.ToArray()));
        var window=hits.GroupBy(h=>(h.RiskTime??h.T)/10000)
            .MaxBy(g=>g.Sum(h=>h.ComboRisk?2:h.Reason!="centered"?1:0))!;
        bool? hitCountsMatch=null;
        if(play.Passed && count>0 && hits.Count==map.Notes.Count && hits.All(h=>h.Judgement!=null)){
            hitCountsMatch=hits.Count(h=>h.Judgement=="Great")==play.Great &&
                hits.Count(h=>h.Judgement=="Ok")==play.Ok && hits.Count(h=>h.Judgement=="Meh")==play.Meh &&
                hits.Count(h=>h.Judgement=="Miss")==play.Misses;
        }
        var stats=new Summary(errors.Count,hits.Count,errors.Count>0 ? Math.Round(mean,2):null,ur,
            Math.Round(great/rate,1),window.Key*10000,window.Count(h=>h.Reason!="centered"),groups){
            Version=2,ComboRisks=hits.Count(h=>h.ComboRisk),GoodWindow=Math.Round(good/rate,1),
            MehWindow=Math.Round(meh/rate,1),Drift=drift,HitCountsMatch=hitCountsMatch
        };
        return new(stats,hits,includeFrames?frames:null,radius);
    }

    // Estimate modern osu! stacking in playfield coordinates. Walk back from
    // later targets, accounting for circles sitting below a slider endpoint.
    // See ppy/osu OsuBeatmapProcessor and OsuHitObject.StackOffset.
    static Dictionary<Note,double> StackOffsets(List<Note> notes,double ar,double leniency,double radius)
    {
        var result=new Dictionary<Note,double>(ReferenceEqualityComparer.Instance);
        if(leniency<=0)return result;
        double threshold=Math.Truncate(ar<=5 ? 1800-120*ar : 1950-150*ar)*leniency;
        var heights=new int[notes.Count];
        static bool Near(Note n,int x,int y)=>Math.Pow(n.X-x,2)+Math.Pow(n.Y-y,2)<9;
        int budget=2_000_000;
        for(int i=notes.Count-1;i>0 && budget>0;i--){
            if(heights[i]!=0)continue;
            bool circle=notes[i].Type==1;
            int top=i;
            for(int j=i-1;j>=0 && --budget>0;j--){
                var n=notes[j];
                double duration=circle && n.Slider is { } s ? s.SpanMs*s.Spans : 0;
                if(notes[top].T-n.T-Math.Truncate(duration)>threshold)break;
                if(n.Tail is { } tail && Near(notes[top],tail.X,tail.Y)){
                    if(circle){
                        int shift=heights[top]-heights[j]+1;
                        for(int k=j+1;k<=i && --budget>0;k++)
                            if(Near(notes[k],tail.X,tail.Y))heights[k]-=shift;
                        break;
                    }
                }else if((!circle && n.Type==2)||!Near(notes[top],n.X,n.Y))continue;
                heights[j]=heights[top]+1;
                top=j;
            }
        }
        for(int i=0;i<notes.Count;i++)
            if(heights[i]!=0)result[notes[i]]=-.1*radius*heights[i];
        return result;
    }

    // SliderEventGenerator omits ticks in the last 10 ms of an outward span.
    // Reverse spans visit the same positions in reverse order. A dropped tail
    // alone is not used as evidence of a combo break. Only flag an interior
    // checkpoint bracketed by a recorded interval with both inputs released.
    static (int Time,string Name)? UnheldCheckpoint(int start,SliderTiming slider,double pressed,
        List<(double From,double To)> releases,ref int budget)
    {
        bool Released(double at){
            if(at<=pressed)return false;
            int left=0,right=releases.Count;
            while(left<right){
                int middle=(left+right)/2;
                if(releases[middle].From<=at-8)left=middle+1;else right=middle;
            }
            return left>0 && releases[left-1].To>=at+8;
        }
        int ticks=slider.TickMs>0 ? Math.Max(0,(int)Math.Ceiling((slider.SpanMs-10)/slider.TickMs)-1) : 0;
        for(int span=0;span<slider.Spans;span++){
            double at=start+slider.SpanMs*span;
            for(int i=1;i<=ticks;i++){
                if(--budget<0)return null;
                double time=at+(span%2==0 ? i*slider.TickMs : slider.SpanMs-(ticks+1-i)*slider.TickMs);
                if(Released(time))return ((int)Math.Round(time),"tick");
            }
            if(span+1<slider.Spans){
                if(--budget<0)return null;
                if(Released(at+slider.SpanMs))return ((int)Math.Round(at+slider.SpanMs),"repeat");
            }
        }
        return null;
    }

    static double? Median(IEnumerable<double> data){
        var values=data.Order().ToArray();
        int n=values.Length;
        return n==0 ? null : Math.Round((values[n/2]+values[(n-1)/2])/2,2);
    }
    static string? Dominant(IEnumerable<string?> names){
        var groups=names.Where(x=>x!=null).GroupBy(x=>x).OrderByDescending(g=>g.Count()).Take(2).ToArray();
        return groups.Length==0 || groups.Length==2 && groups[0].Count()==groups[1].Count() ? null : groups[0].Key;
    }
    static Counts Group(Hit[] hits)
    {
        var misses=hits.Where(h=>h.Reason!="centered").ToArray();
        var extras=hits.Where(h=>h.Input?.Extra>0).ToArray();
        var sample=misses.Length>0 ? misses:extras.Length>0 ? extras:hits;
        // A jump can be the first note of a fast run. Use its second note to
        // count each assessed run once, in the burst or stream skill.
        var runs=hits.Where(h=>h.RunIndex==2 && h.Motion?.RunKind!=null).ToArray();
        double Positive(Func<Hit,double> field)=>Median(sample.Select(field).Where(value=>value>0))??0;
        var approach=Dominant(sample.Select(h=>h.Approach));
        double? heading=null;
        if(approach!=null){
            // Relative bearings prevent a rightward pair (359°, 1°) averaging to left.
            int middle=Array.IndexOf(Directions,approach)*45;
            var delta=Median(sample.Where(h=>h.Approach==approach && h.Heading.HasValue)
                .Select(h=>Math.IEEERemainder(h.Heading!.Value-middle,360)));
            heading=(middle+delta+360)%360;
        }
        return new Counts(hits.Length,hits.Length-misses.Length,hits.Count(h=>h.Offset==null),
            hits.Count(h=>h.Reason=="off-target"),Positive(h=>h.Spacing),Positive(h=>h.Gap)){
            ExtraPresses=extras.Sum(h=>h.Input!.Extra),ExtraTargets=extras.Length,
            RapidPresses=extras.Sum(h=>h.Input!.Rapid),HeldInputs=hits.Count(h=>h.Input?.Held==true),
            RepeatedSide=hits.Count(h=>h.Input?.Repeated==true),JumpPaths=hits.Count(h=>h.Motion?.PathPx!=null),
            PassThrough=hits.Count(h=>h.Motion?.PathKind=="pass-through"),
            LateArrival=hits.Count(h=>h.Motion?.PathKind=="late-arrival"),
            Runs=runs.Length,Rushing=runs.Count(h=>h.Motion!.RunKind=="rushing"),
            Slowing=runs.Count(h=>h.Motion!.RunKind=="slowing"),
            Early=hits.Count(h=>h.Reason=="early"),Late=hits.Count(h=>h.Reason=="late"),
            NoPress=hits.Count(h=>h.Reason=="no-press"),SliderRelease=hits.Count(h=>h.Reason=="slider-release"),
            ComboRisks=hits.Count(h=>h.ComboRisk),Overshoot=hits.Count(h=>h.Aim=="overshoot"),
            Undershoot=hits.Count(h=>h.Aim=="undershoot"),
            MissBy=Median(hits.Where(h=>h.Reason is "early" or "late").Select(h=>-h.Margin!.Value))??0,
            AimBy=Median(hits.Where(h=>h.Reason=="off-target").Select(h=>-h.Edge!.Value))??0,
            Direction=Dominant(hits.Where(h=>h.Reason=="off-target").Select(h=>h.Direction)),
            Approach=approach,Heading=heading,
            Angle=Median(sample.Where(h=>h.Angle.HasValue).Select(h=>h.Angle!.Value)),
            PreviousGap=Positive(h=>h.PreviousGap),Run=(int)Math.Round(Positive(h=>h.Run)),
            RunIndex=(int)Math.Round(Positive(h=>h.RunIndex)),SliderMs=Positive(h=>h.SliderMs)
        };
    }
}
