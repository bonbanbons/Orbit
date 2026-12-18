namespace Orbit;

// Offsets are real milliseconds relative to the object's scheduled time. The
// logical buttons do not identify a physical key, finger or input device.
public sealed record InputInfo(string? Side,int Extra,int Rapid,bool Simultaneous,bool Held,
    bool Repeated,double? ExtraOffset,string? ExtraSide,double? ExtraX,double? ExtraY);

public static class InputReview
{
    // A keyboard press can set the corresponding mouse flag too. Count a side
    // only when it changes from up to down, including while the other is held.
    static int Buttons(Frame f)=>((f.Keys&5)!=0?1:0) | ((f.Keys&10)!=0?2:0);
    static string? Side(int mask)=>mask switch{1=>"left",2=>"right",3=>"both",_=>null};
    static double DistanceSquared(Hit h,Frame f)=>
        (f.X-h.X)*(f.X-h.X)+(f.Y-h.Y)*(f.Y-h.Y);

    struct Evidence
    {
        public int Button,Extra,Rapid,ExtraButton;
        public bool Simultaneous,Held;
        public double? Offset,X,Y;

        public void Add(Hit h,Frame frame,double rate,int mask,int count)
        {
            double offset=(frame.T-h.T)/rate;
            Extra+=count;
            if(Math.Abs(offset-h.Tap!.Value)<=35)Rapid+=count;
            if(mask==3)Simultaneous=true;
            if(Offset.HasValue && Math.Abs(Offset.Value)<=Math.Abs(offset))return;
            Offset=offset;ExtraButton=mask;X=frame.X;Y=frame.Y;
        }
    }

    // 'used' maps each object to its press index in chronological order. It
    // includes spare taps assigned to misses, so these cannot also be extras.
    public static void Analyze(List<Hit> hits,List<Frame> frames,double rate,double radius,
        int[] used,List<Note>? notes=null)
    {
        if(hits.Count==0 || frames.Count==0)return;
        var evidence=new Evidence[hits.Count];
        int owner=0,press=0,after=0,covered=0,chart=0,down=0;
        double leftSince=0,rightSince=0,sliderEnd=double.NegativeInfinity;
        bool spinner=false;
        for(int i=0;i<frames.Count;i++){
            var f=frames[i];
            int buttons=Buttons(f),rising=buttons&~down;
            if((rising&1)!=0)leftSince=f.T;
            if((rising&2)!=0)rightSince=f.T;
            down=buttons;

            // Test the last observed button state at each object. Require
            // a nearby cursor sample, an established hold and replay coverage.
            // Never carry the last key state through the rest of a failed play.
            double next=i+1<frames.Count ? frames[i+1].T : double.PositiveInfinity;
            while(covered<hits.Count && hits[covered].T<next){
                int j=covered++;
                var h=hits[j];
                if(used[j]>=0 || f.T>h.T || h.T>frames[^1].T || h.T-f.T>24*rate)continue;
                bool held=(down&1)!=0 && h.T-leftSince>=25*rate ||
                          (down&2)!=0 && h.T-rightSince>=25*rate;
                evidence[j].Held=held && DistanceSquared(h,f)<=radius*radius;
            }
            if(rising==0)continue;
            int current=press++;
            while(owner<used.Length && used[owner]<0)owner++;
            if(owner<used.Length && used[owner]==current){
                evidence[owner].Button=rising;
                // Two new logical buttons in one frame can supply one assigned
                // tap. The other is one extra, with no way to choose a side.
                if(rising==3)evidence[owner].Add(hits[owner],f,rate,rising,1);
                owner++;
                continue;
            }

            // Spinner ends are not reconstructed. Ignore their entire gap up
            // to the next playable head. Switching hands on a slider is valid.
            while(notes!=null && chart<notes.Count && notes[chart].T<=f.T)
                spinner=notes[chart++].Type==8;
            while(after<hits.Count && hits[after].T<=f.T){
                var h=hits[after++];
                if(h.Type==2)sliderEnd=Math.Max(sliderEnd,h.T+h.SliderMs*rate);
            }
            if(spinner || f.T<=sliderEnd)continue;

            // Of the two heads bracketing this interval choose at most one.
            // Bound proximity in both space and time, and require a separate
            // assigned press on that target. No penalties are applied.
            int nearest=-1;
            double best=double.PositiveInfinity;
            for(int j=Math.Max(0,after-1);j<=after && j<hits.Count;j++){
                var h=hits[j];
                double dt=Math.Abs(f.T-h.T)/rate;
                if(dt>90)continue;
                double d2=DistanceSquared(h,f)/(radius*radius);
                if(d2>4)continue;
                double cost=dt*dt/(90*90)+d2/4;
                if(cost>=best)continue;
                best=cost;nearest=j;
            }
            if(nearest<0)continue;
            var target=hits[nearest];
            if(target.Type!=1 || target.Tap is not double tap || Math.Abs((f.T-target.T)/rate-tap)>90)continue;
            evidence[nearest].Add(target,f,rate,rising,rising==3?2:1);
        }

        for(int i=0;i<hits.Count;i++){
            var h=hits[i];
            var e=evidence[i];
            // Consecutive matched heads in a single run can use the same
            // button intentionally. Report the pattern without scoring it.
            bool repeated=i>0 && h.Run>=5 && h.RunIndex>1 && h.Offset.HasValue &&
                hits[i-1].Offset.HasValue && hits[i-1].RunIndex==h.RunIndex-1 &&
                e.Button is 1 or 2 && e.Button==evidence[i-1].Button;
            var input=new InputInfo(Side(e.Button),e.Extra,e.Rapid,e.Simultaneous,e.Held,
                repeated,e.Offset,Side(e.ExtraButton),e.X,e.Y);
            hits[i]=h with{Input=input};
        }
    }
}
