using System.Text;
using Orbit;

public static class MotionChecks
{
    static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
    }

    static Detail Review(string objects,List<Frame> frames,double rate=1,int failedAt=0)
    {
        var chart=Chart.Parse(Encoding.UTF8.GetBytes($"""
            osu file format v14
            [General]
            StackLeniency:0
            [Difficulty]
            CircleSize:5
            OverallDifficulty:5
            [HitObjects]
            {objects}
            """));
        var score=new Play{Hash=chart.Info.Hash,Rate=rate,Passed=failedAt==0,Great=failedAt};
        return Measure.Run(score,chart,new Replay(score,frames));
    }

    public static void Run()
    {
        const string jump="100,100,1000,1,0\n300,100,1240,1,0";
        List<Frame> Move(double x,double y=100)=>[
            new(1000,100,100,5),new(1048,135,100,0),new(1096,170,y,0),
            new(1144,210,100,0),new(1192,235,100,0),new(1240,x,100,10)
        ];
        var straight=Review(jump,Move(300)).Hits[1].Motion;
        Check(straight is {Samples:6,PathKind:"direct",PathPx:200,DirectPx:200,DeviationPx:0,EntryMs:0,ClosestPx:0},
            "measure direct movement using recorded frames");
        Check(Review(jump,Move(300,190)).Hits[1].Motion is
            {PathKind:"curved",PathPx:>300,DirectPx:200,DeviationPx:90},"curved route and perpendicular error");
        var through=Move(350);
        through[4]=new(1192,302,100,0);
        var crossing=Review(jump,through,1.5);
        Check(crossing.Hits[1].Motion is {PathKind:"pass-through",EntryMs:-32,ClosestPx:2} &&
            crossing.Stats.BySkill["Jumps"].PassThrough==1,"sampled crossing before an off-target press");
        var late=Move(250);
        Check(Review(jump,late).Hits[1].Motion is {PathKind:"short",EntryMs:null},"short movement");
        late.Add(new(1270,295,100,0));
        Check(Review(jump,late,1.5).Hits[1].Motion is
            {PathKind:"late-arrival",EntryMs:20,ClosestPx:5,PathPx:150,DirectPx:150},
            "look ahead in real time and keep travel through the tap only");
        Check(Review(jump+"\n300,100,1365,1,0",late).Hits[1].Motion?.EntryMs==null,
            "a later stack cannot explain the previous miss");
        Check(Review(jump,[new(1000,100,100,5),new(1240,300,100,10)]).Hits[1].Motion==null,
            "two endpoints cannot establish a cursor trajectory");
        Check(Review(jump,[new(1000,100,100,5),new(1180,290,100,0),new(1200,320,100,0),
            new(1240,350,100,10)]).Hits[1].Motion is {PathKind:null},"avoid path labels across a recording gap");

        var slower=RunReview(10,i=>i*6,rate:1.5);
        // At OD 5 the last tap is 54 map ms late, outside the 49.5 ms Great window.
        Check(slower.Hits[0].Motion is {CadenceMs:null,RunKind:"slowing",RunDriftMs:28,FirstError:10} &&
            slower.Hits[^1].Motion?.CadenceMs==4 && slower.Stats.BySkill["Streams"].Slowing==1,
            "rate-adjusted interval error and median drift count one stream");
        Check(RunReview(10,i=>-i*4).Hits[7].Motion is {RunKind:"rushing",RunDriftMs:-28,CadenceMs:-4},
            "negative drift means earlier taps");
        Check(RunReview(10,i=>i==1?60:0).Hits[7].Motion is {RunKind:"steady",RunDriftMs:0,FirstError:2},
            "one outlier does not create a trend or hide the first timing error");
        Check(RunReview(5,i=>i%2==0?20:-20).Hits[0].Motion?.RunKind=="uneven",
            "bursts can be uneven without a signed trend");
        var skipped=RunReview(10,i=>i==4?null:0);
        Check(skipped.Hits[4].Motion is {FirstError:5,CadenceMs:null} && skipped.Hits[5].Motion?.CadenceMs==null,
            "missing press breaks cadence evidence on both sides");
        Check(RunReview(10,i=>i*5,failedAt:6).Hits[^1].Motion is {RunKind:null,RunDriftMs:null,CadenceMs:5},
            "partial runs retain adjacent timing only");
        Check(RunReview(10,i=>i*4,lead:true).Hits[1].Motion is {PathKind:"direct",RunKind:"slowing",CadenceMs:null},
            "a jump into a stream retains the approach and run evidence");
    }

    static Detail RunReview(int count,Func<int,int?> delay,double rate=1,int failedAt=0,bool lead=false)
    {
        var rows=new StringBuilder();
        var frames=new List<Frame>();
        if(lead){
            rows.AppendLine("300,100,800,1,0");
            frames.AddRange([new(800,300,100,5),new(850,250,100,0),new(900,200,100,0),new(950,150,100,0)]);
        }
        for(int i=0;i<count;i++){
            int x=i%2==0?100:155,t=1000+i*150;
            rows.AppendLine($"{x},100,{t},1,0");
            if((failedAt>0 && i>=failedAt) || delay(i) is not int d)continue;
            frames.Add(new(t+d,x,100,i%2==0?5:10));
            frames.Add(new(t+d+10,x,100,0));
        }
        return Review(rows.ToString(),frames,rate,failedAt);
    }
}
