namespace Orbit;

// Distances are measured in osu! pixels. Times are real milliseconds after
// applying clock rate. Missing evidence stays null, including on failed plays.
public sealed record MotionInfo
{
    public int Samples {get;init;}
    public double? PathPx {get;init;}
    public double? DirectPx {get;init;}
    public double? DeviationPx {get;init;}
    public double? ClosestPx {get;init;}
    public double? EntryMs {get;init;}
    public string? PathKind {get;init;}
    public double? CadenceMs {get;init;}
    public double? RunDriftMs {get;init;}
    public int? FirstError {get;init;}
    public string? RunKind {get;init;}
}

internal static class Motion
{
    public static void Analyze(List<Hit> hits,List<Frame> frames,double rate,double radius)
    {
        for(int i=1;i<hits.Count;i++){
            if(hits[i].Kind!="Jumps" || hits[i-1].Type!=1 || hits[i-1].Offset==null)continue;
            if(Jump(hits[i-1],hits[i],i+1<hits.Count?hits[i+1]:null,frames,rate,radius) is { } path)
                hits[i]=hits[i] with {Motion=path};
        }
        for(int i=0;i<hits.Count;){
            int start=i++;
            var first=hits[start];
            if(first.Run<5 || first.RunIndex!=1)continue;
            while(i<hits.Count && i-start<first.Run && hits[i].Run==first.Run && hits[i].RunIndex==i-start+1)i++;
            Run(hits,start,i);
        }
    }

    static int LowerBound(List<Frame> frames,double t)
    {
        int left=0,right=frames.Count;
        while(left<right){
            int mid=(left+right)/2;
            if(frames[mid].T<t)left=mid+1;
            else right=mid;
        }
        return left;
    }
    static double Length(double x,double y)=>Math.Sqrt(x*x+y*y);
    static double Rounded(double n)=>Math.Round(n,2);

    static MotionInfo? Jump(Hit previous,Hit hit,Hit? next,List<Frame> frames,double rate,double radius)
    {
        // No invented endpoint for a missing press. A failed aim with a nearby
        // spare press still has a real path to inspect.
        if(hit.Tap is not double tap || hit.T<=previous.T)return null;
        double begin=previous.T+previous.Offset!.Value*rate,end=hit.T+tap*rate;
        if(end<=begin)return null;
        const double epsilon=.000001;
        int start=LowerBound(frames,begin-epsilon),limit=LowerBound(frames,end+epsilon);
        // Bound work on corrupt replays with many frames at one timestamp.
        if(limit-start is <3 or >2048)return null;
        // Multiple input transitions may share a timestamp. Select the recorded
        // coordinates of each actual press rather than an adjacent release.
        static bool Matches(Frame frame,Hit note,double time)=>
            Math.Abs(frame.T-time)<=epsilon && Math.Abs(frame.X-note.X-note.Dx!.Value)<=epsilon &&
            Math.Abs(frame.Y-note.Y-note.Dy!.Value)<=epsilon;
        if(previous.Dx==null || previous.Dy==null || hit.Dx==null || hit.Dy==null)return null;
        int last=limit-1;
        while(start<last && !Matches(frames[start],previous,begin))start++;
        while(last>start && !Matches(frames[last],hit,end))last--;
        if(last-start<2)return null;

        Frame a=frames[start],b=frames[last];
        double dx=b.X-a.X,dy=b.Y-a.Y,direct=Length(dx,dy);
        if(direct<1)return null;
        double path=0,deviation=0,widestGap=0,closest=double.PositiveInfinity;
        double? entry=null;
        void Approach(Frame f){
            double distance=Length(f.X-hit.X,f.Y-hit.Y);
            closest=Math.Min(closest,distance);
            if(distance<=radius)entry??=(f.T-end)/rate;
        }
        int samples=1;
        Approach(a);
        for(int j=start+1;j<=last;j++){
            var f=frames[j];
            var prior=frames[j-1];
            if(f.T>prior.T)samples++;
            widestGap=Math.Max(widestGap,f.T-prior.T);
            path+=Length(f.X-prior.X,f.Y-prior.Y);
            deviation=Math.Max(deviation,Math.Abs(dx*(f.Y-a.Y)-dy*(f.X-a.X))/direct);
            Approach(f);
        }
        if(samples<3)return null;

        // A short look ahead can show a tap before cursor arrival. Don't count
        // any of those samples as travel between presses, or follow a stack.
        bool outside=hit.Reason=="off-target";
        if(outside && entry==null){
            double until=end+75*rate;
            if(next!=null){
                until=Math.Min(until,(hit.T+next.T)*.5);
                if(next.Tap is double nextTap)until=Math.Min(until,next.T+nextTap*rate-epsilon);
                if(Length(next.X-hit.X,next.Y-hit.Y)<2*radius)until=end;
            }
            for(int j=limit;j<frames.Count && j<limit+256 && frames[j].T<=until;j++)
                Approach(frames[j]);
        }
        // Direction labels describe observations. Gaps in the recording can
        // hide a turn, so withhold the classification for sparse samples.
        string? kind=null;
        if(samples>=4 && widestGap<=Math.Min(65*rate,(end-begin)*.5)){
            if(outside){
                if(entry<0)kind="pass-through";
                else if(entry>0)kind="late-arrival";
                else if(hit.Aim=="undershoot")kind="short";
                else if(hit.Aim==null)kind="wide";
            }else kind=path>direct*1.15 || deviation>Math.Max(radius,direct*.15) ? "curved":"direct";
        }
        return new(){
            Samples=samples,PathPx=Rounded(path),DirectPx=Rounded(direct),DeviationPx=Rounded(deviation),
            ClosestPx=Rounded(closest),EntryMs=entry.HasValue?Rounded(entry.Value):null,PathKind=kind
        };
    }

    static double Median(List<double> values)
    {
        values.Sort();
        int n=values.Count;
        return (values[(n-1)/2]+values[n/2])*.5;
    }

    static void Run(List<Hit> hits,int start,int end)
    {
        int length=end-start,window=Math.Max(2,length/3),matched=0;
        int? firstError=null;
        var heads=new List<double>(window);
        var tails=new List<double>(window);
        var gaps=new List<double>(length);
        var errors=new List<double>(length);
        for(int i=start;i<end;i++){
            var hit=hits[i];
            if(hit.Reason!="centered")firstError??=hit.RunIndex;
            if(i!=start && hit.Gap>0)gaps.Add(hit.Gap);
            if(hit.Offset is not double offset)continue;
            matched++;
            if(i<start+window)heads.Add(offset);
            if(i>=end-window)tails.Add(offset);
            if(i!=start && hits[i-1].Offset is double previous)errors.Add(Math.Abs(offset-previous));
        }
        double? drift=null;
        string? kind=null;
        // Compare the same parts of the chart even if the player skipped notes.
        // Never infer the end of a run from the last few notes before failure.
        if(length==hits[start].Run && matched*4>=length*3 && errors.Count>=3 && gaps.Count>0 &&
            heads.Count*3>=window*2 && tails.Count*3>=window*2){
            drift=Rounded(Median(tails)-Median(heads));
            double tolerance=Math.Max(12,Median(gaps)*.15);
            kind=Median(errors)>tolerance ? "uneven" :
                drift>tolerance ? "slowing" : drift< -tolerance ? "rushing" : "steady";
        }
        for(int i=start;i<end;i++){
            var h=hits[i];
            // The difference between adjacent signed offsets is the player's
            // inter-press interval minus the intended interval, even on tempo
            // changes. Never bridge a missed note or join two runs.
            double? cadence=i>start?h.Offset-hits[i-1].Offset:null;
            var motion=(h.Motion??new MotionInfo()) with {
                CadenceMs=cadence.HasValue?Rounded(cadence.Value):null,RunDriftMs=drift,
                FirstError=firstError,RunKind=kind
            };
            hits[i]=h with {Motion=motion};
        }
    }
}
