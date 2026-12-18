using System.Text;
using Orbit;

public static class InputChecks
{
    static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
    }

    const string Head="100,100,1000,1,0";
    static Detail Analyze(List<Frame> frames,string objects=Head,double rate=1)
    {
        var map=Chart.Parse(Encoding.UTF8.GetBytes($"""
            osu file format v14
            [General]
            Mode:0
            StackLeniency:0
            [Difficulty]
            CircleSize:5
            OverallDifficulty:5
            SliderMultiplier:1.4
            [TimingPoints]
            0,500,4,2,0,55,1,0
            [HitObjects]
            {objects}
            """));
        var score=new Play{Hash=map.Info.Hash,Passed=true,Rate=rate};
        return Measure.Run(score,map,new Replay(score,frames),true);
    }

    public static void Run()
    {
        var mirrored=Analyze([new(1000,100,100,5),new(1010,100,100,4),new(1020,100,100,1),
            new(1021,100,100,17),new(1300,200,100,15)],Head+"\n200,100,1300,1,0");
        Check(mirrored.Hits[0].Input is {Side:"left",Extra:0,Simultaneous:false} &&
            mirrored.Hits[1].Input is {Side:"right",Extra:0,Simultaneous:false},
            "keyboard mirrors, smoke and already-held buttons never create duplicate presses");

        var both=Analyze([new(1000,100,100,15),new(1010,100,100,15)]).Hits[0].Input;
        Check(both is {Side:"both",Simultaneous:true,Extra:1,Rapid:1,ExtraSide:"both",ExtraOffset:0},
            "two simultaneous logical buttons have one unassigned activation");
        var spare=Analyze([new(1000,100,100,5),new(1001,100,100,0),new(1025,111,104,3)]).Hits[0].Input;
        Check(spare is {Extra:2,Rapid:2,ExtraOffset:25,ExtraX:111,ExtraY:104,ExtraSide:"both"},
            "unused simultaneous buttons contribute two extras");

        var clustered=Analyze([new(975,150,100,10),new(980,150,100,0),new(1000,100,100,5),
            new(1030,100,100,0),new(1080,100,100,5),new(1090,100,100,0),new(1200,100,100,5)]);
        Check(clustered.Hits[0].Input is {Side:"left",Extra:2,Rapid:1,ExtraOffset:-25,ExtraX:150,ExtraSide:"right"}
            && clustered.Stats is {Matched:1,ComboRisks:0,Bias:0},
            "nearest unused tap can precede a successful tap without changing its score");
        var rate=Analyze([new(1000,100,100,5),new(1002,100,100,0),new(1051,100,100,10),
            new(1052,100,100,0),new(1054,100,100,5)],rate:1.5);
        Check(rate.Hits[0].Input is {Extra:2,Rapid:1,ExtraOffset:34},
            "the rapid threshold uses real milliseconds at the selected playback rate");

        var missed=Analyze([new(1000,150,100,1),new(1010,150,100,0),new(1250,300,100,10)],
            Head+"\n300,100,1250,1,0");
        Check(missed.Hits[0] is {Reason:"off-target",Input:{Side:"left",Extra:0}} &&
            missed.Hits[1].Input is {Side:"right",Extra:0},"assigned candidate is never its own extra press");
        var held=Analyze([new(1000,100,100,5),new(1190,200,100,5),new(1210,200,100,5),
            new(1400,300,100,5),new(1420,300,100,5)],Head+"\n200,100,1200,1,0\n100,100,1400,1,0\n300,100,1430,1,0");
        Check(held.Hits[1] is {Reason:"no-press",Input:{Side:null,Held:true}} &&
            held.Hits[2].Input is {Held:false} && held.Hits[3].Input is {Held:false},
            "a hold requires cursor coverage on the circle and no extrapolation past the recording");

        var gaps=Analyze([new(1000,100,100,5),new(1010,100,100,0),new(1050,100,100,10),new(1450,100,100,0),
            new(1950,152,100,5),new(1955,152,100,0),new(2000,100,100,1),new(2010,100,100,0),
            new(2030,350,100,10),new(2050,350,100,0),new(2350,100,100,1)],
            "100,100,1000,2,0,L|240:100,1,140\n256,192,1600,8,0,1980\n100,100,2000,1,0");
        Check(gaps.Hits.All(h=>h.Input is {Extra:0}),"slider hand switches, spinners, distant taps and rests are excluded");

        var objects=new StringBuilder();
        var frames=new List<Frame>();
        for(int i=0;i<15;i++){
            int t=1000+i*100+(i>=10?500:0),x=i%2==0?100:160;
            objects.AppendLine($"{x},100,{t},1,0");
            if(i==5)continue;
            int side=i is 2 or 10 ? 10 : i%2==0 ? 5:10;
            frames.Add(new(t,x,100,side));
            frames.Add(new(t+10,x,100,0));
        }
        var run=Analyze(frames,objects.ToString());
        Check(run.Hits[2] is {Kind:"Streams",Input:{Side:"right",Repeated:true}} &&
            run.Hits[1].Input is {Repeated:false} && run.Hits[6].Input is {Repeated:false} &&
            run.Hits[10] is {Kind:"Bursts",Input:{Repeated:false}} && run.Hits[11].Input is {Repeated:true} &&
            run.Hits.All(h=>h.Input is {Extra:0}),
            "same-side taps describe adjacent matched heads only, with resets across misses and new runs");
    }
}
