using System.Text;
using System.Text.Json;
using Orbit;

public static class CoachingChecks
{
    static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
    }

    static Chart Map(string objects,string point="",int version=14)
        => Chart.Parse(Encoding.UTF8.GetBytes($"""
            osu file format v{version}
            [General]
            Mode:0
            StackLeniency:0
            [Difficulty]
            CircleSize:5
            OverallDifficulty:5
            SliderMultiplier:1.4
            SliderTickRate:1
            [TimingPoints]
            0,500,4,2,0,55,1,0
            {point}
            [HitObjects]
            {objects}
            """));

    static Detail Analyze(Chart chart,List<Frame> input,Play? score=null)
    {
        score??=new Play{Passed=true};
        score.Hash=chart.Info.Hash;
        return Measure.Run(score,chart,new Replay(score,input),true);
    }

    public static void Run()
    {
        var regular=Map("""
            100,100,1000,1,0
            100,100,1500,1,0
            100,100,2000,1,0
            100,100,2500,1,0
            100,100,3000,1,0
            """);
        List<Frame> taps=[
            new(1049,100,100,5),new(1080,100,100,0),new(1450,100,100,10),new(1460,100,100,0),
            new(2100,103,104,5),new(2110,103,104,0),new(2650,100,100,10),new(2660,100,100,0)
        ];
        var saved=new Play{Passed=true,Great=1,Ok=1,Meh=1,Misses=2};
        var regularReview=Analyze(regular,taps,saved);
        var notes=regularReview.Hits;
        Check(regularReview.Stats is {Version:2,Unmatched:2,ComboRisks:2,GoodWindow:99.5,MehWindow:149.5,HitCountsMatch:true,Drift:null},
            "OD 5 grades, missed targets and score agreement");
        Check(notes[0] is {Judgement:"Great",Margin:.5,Error:0,Direction:"center",ComboRisk:false} &&
            notes[1] is {Judgement:"Ok",Margin:-.5,Reason:"early",ComboRisk:false} &&
            notes[2] is {Judgement:"Meh",Tap:100,Error:5,Dx:3,Dy:4,Reason:"late",ComboRisk:false},
            "signed margins, aim displacement and sub-300 hits keep combo");
        Check(notes[3] is {Judgement:"Miss",Tap:150,Offset:null,Margin:-100.5,Reason:"late",ComboRisk:true} &&
            notes[4] is {Reason:"no-press",Error:null,Tap:null,Edge:null,Margin:null,ComboRisk:true},
            "out-of-window input is preserved as a candidate and absent evidence stays null");
        var timing=regularReview.Stats.BySkill["Timing"];
        Check(timing is {Early:1,Late:2,NoPress:1,MissBy:50.5} && regularReview.Stats.Bias==33,
            "miss candidates excluded from matched tap averages");
        saved.Great++;
        Check(Analyze(regular,taps,saved).Stats.HitCountsMatch==false,"warn when saved totals differ");

        var jumps=Map("100,100,1000,1,0\n300,100,1400,1,0\n100,100,1800,1,0");
        var right=Analyze(jumps,[new(1000,100,100,5),new(1010,100,100,0),new(1425,350,100,5),
            new(1440,350,100,0),new(1800,100,100,10)],new Play{Passed=true,Rate=1.25,Mods=["DT"]});
        Check(right.Hits[1] is {Reason:"off-target",Aim:"overshoot",Tap:20,Dx:50,Error:50,Edge:< -17,
            Direction:"right",Approach:"right",Heading:0,Gap:320,Spacing:200,RiskTime:1400} &&
            right.Stats.BySkill["Jumps"] is {Overshoot:1,Direction:"right",Heading:0,AimBy:>17 and <19},
            "outward aim, distance from edge and practice geometry use the failing jump and real clock");
        var left=Analyze(jumps,[new(1000,100,284,5),new(1010,100,284,0),new(1400,250,284,5)],
            new Play{Passed=true,Mods=["HR"]});
        Check(left.Hits[1] is {Aim:"undershoot",Direction:"left",Dy:0,Margin:37.5},"undershoot after HR flip");
        var overlap=Map("100,100,1000,1,0\n300,100,1400,1,0\n345,100,1440,1,0");
        var oneTap=Analyze(overlap,[new(1000,100,100,5),new(1010,100,100,0),new(1440,345,100,10)]);
        Check(oneTap.Hits[1].Tap==null && oneTap.Hits[2].Judgement=="Great",
            "an earlier miss never borrows the next circle's press");
        var miss=Analyze(Map("100,100,1000,1,0"),[new(1000,150,100,5),new(1100,150,100,0)],
            new Play{Passed=true,Misses=1});
        Check(miss.Stats is {Bias:null,Ur:null,Unmatched:1} && miss.Hits.Single().Error==50,
            "a fully missed attempt can still supply aim evidence");

        SliderChecks();
        RunChecks();
        var stacked=Chart.Parse("""
            osu file format v14
            [General]
            StackLeniency:0.7
            [Difficulty]
            CircleSize:5
            ApproachRate:5
            [TimingPoints]
            0,500,4,2,0,55,1,0
            [HitObjects]
            100,100,1000,1,0
            100,100,1200,1,0
            100,100,3000,2,0,L|240:100,1,140
            240,100,3750,1,0
            """u8.ToArray());
        var corrected=Analyze(stacked,[new(1000,65,97,5),new(1080,100,100,0),new(1200,100,100,5),
            new(1270,100,100,0),new(3000,100,100,5),new(3500,240,100,0),new(3750,275,103,10)]);
        Check(corrected.Stats.Matched==4 && corrected.Hits[0].X is >96.7 and <96.9 &&
            corrected.Hits[1].X==100 && corrected.Hits[3].X is >243.1 and <243.3,
            "circle stack and reversed slider-end stacking affect aim checks");
        var old=JsonSerializer.Deserialize<Summary>("""{"considered":4,"matched":3,"bySkill":{}}""",Util.Json);
        Check(old is {Version:0,Unmatched:1},"older summaries remain readable and eligible for migration");
        var restored=JsonSerializer.Deserialize<Summary>(JsonSerializer.Serialize(right.Stats,Util.Json),Util.Json);
        Check(restored is {Version:2} && restored.BySkill["Jumps"].Overshoot==1,
            "saved coaching survives eviction of playback files");
    }

    static void SliderChecks()
    {
        var twice=Map("100,100,1000,2,0,L|310:100,2,210");
        Detail Release(Chart map,double release,Play? play=null,double end=2600)
            => Analyze(map,[new(1000,100,100,5),new(release,200,100,0),new(end,210,100,0)],play);
        var tick=Release(twice,1400);
        Check(tick.Hits[0] is {Judgement:"Great",Reason:"slider-release",RiskTime:1500,Checkpoint:"tick",SliderMs:1500}
            && tick.Stats.BySkill["Sliders"] is {SliderRelease:1,ComboRisks:1},
            "slider head and first unheld interior tick are separate observations");
        Check(Release(twice,1650).Hits[0] is {Checkpoint:"repeat",RiskTime:1750},"unheld reversal");
        Check(Release(twice,1900).Hits[0] is {Checkpoint:"tick",RiskTime:2000},"reversed tick timing");
        Check(!Release(twice,2100).Hits[0].ComboRisk,"tail alone cannot justify a combo break");
        Check(!Release(twice,1400,end:1460).Hits[0].ComboRisk,"avoid extrapolating beyond recorded input");
        Check(!Release(twice,1400,new Play{Passed=true,Perfect=true}).Hits[0].ComboRisk,"respect saved perfect combo");
        Check(Release(twice,1400,new Play{Passed=true,Mods=["CL"]}).Hits[0].Judgement==null,
            "classic slider grading is not inferred from its head");
        const string speed="500,-50,4,2,0,55,0,0";
        const string single="100,100,1000,2,0,L|310:100,1,210";
        Check(Release(Map(single,speed),1200).Hits[0] is {SliderMs:375,ComboRisk:false},"inherited slider velocity");
        Check(Release(Map(single,speed,7),1200).Hits[0].RiskTime==1250,"pre-v8 tick distance");
    }

    static void RunChecks()
    {
        var objects=new StringBuilder();
        var inputs=new List<Frame>();
        for(int i=0;i<30;i++){
            int x=i%2==0?100:140;
            int t=1000+i*125+(i>=5?500:0);
            int delay=i==2?60:i>=20?20:0;
            objects.AppendLine($"{x},100,{t},1,0");
            inputs.Add(new(t+delay,x,100,5));
            inputs.Add(new(t+delay+10,x,100,0));
        }
        var result=Analyze(Map(objects.ToString()),inputs);
        Check(result.Hits[2] is {Kind:"Bursts",Run:5,RunIndex:3,Angle:180,Heading:180,Gap:125,PreviousGap:125} &&
            result.Stats.BySkill["Bursts"] is {Run:5,RunIndex:3,Angle:180,Late:1,MissBy:10.5},
            "run position and turn profile come from a mistimed note");
        Check(result.Hits[5] is {Kind:"Streams",RunIndex:1,Run:25} && result.Hits[^1].RunIndex==25,
            "positions reset when the next run starts");
        Check(result.Stats.Drift==14,"real-time error drift over the first and last thirds");
    }
}
