using Orbit;
using System.Security.Cryptography;
using SharpCompress.Compressors.LZMA;

string dir = Directory.CreateTempSubdirectory("OrbitStableTest-").FullName;
Directory.CreateDirectory(dir);
string set = Path.Combine(dir,"Songs","set");
Directory.CreateDirectory(set);
void Check(bool ok, string test)
{
    if (!ok) throw new Exception(test + " failed");
    Console.WriteLine(test + " OK");
}
const string body = "[General]\n[Events]\n0,0,\"bg,1.jpg\",0,0\n[HitObjects]";
string md5 = Convert.ToHexString(MD5.HashData(System.Text.Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
File.WriteAllText(Path.Combine(set,"a.osu"),body);
File.WriteAllText(Path.Combine(set,"b.osu"),"[Events]\n0,0,\"../outside.jpg\",0,0\n");
File.WriteAllText(Path.Combine(dir,"Songs","outside.jpg"),"outside");
File.WriteAllText(Path.Combine(set,"bg,1.jpg"),"test");
foreach (var folder in new[] {"Replays",@"Data\r"})
{
    Directory.CreateDirectory(Path.Combine(dir,folder));
    File.WriteAllText(Path.Combine(dir,folder,"play.osr"), "fake-osr");
    File.WriteAllText(Path.Combine(dir,folder,"ignored.osr.exe"),"ignored");
}
var config = Path.Combine(dir,"osu!.fixture.cfg");
File.WriteAllText(config, "BeatmapDirectory=Songs\n");
Console.WriteLine("Installed stable: " + (StableReader.Detect() ?? "no"));
var scan = StableReader.Scan(dir);
Check(scan.Maps.Count == 2 && scan.Replays.Count == 2,"Maps and both replay locations");
Check(scan.Maps.Single(x=>x.Path.EndsWith("a.osu")).Background == Path.Combine(set,"bg,1.jpg"), "BG including comma");
Check(scan.Maps.Single(x=>x.Path.EndsWith("b.osu")).Background == null, "BG traversal blocked");
string custom = Path.Combine(dir,"other");
Directory.CreateDirectory(custom);
File.WriteAllText(Path.Combine(custom,"c.osu"),body);
File.WriteAllText(config, "BeatmapDirectory = other\n");
Check(StableReader.Scan(dir).Maps.Count == 1, "Custom relative");
File.WriteAllText(config, "BeatmapDirectory = " + custom);
Check(StableReader.Scan(dir).Maps.Count == 1, "Custom absolute");
var db = Path.Combine(dir,"osu!.db");
foreach(int version in new[]{20180707,20220619,20250108})
{
    using(var writer = new BinaryWriter(File.Create(db)))
    {
        void String(string value) { writer.Write((byte)11); writer.Write(value); }
        writer.Write(version);
        writer.Write(1);
        writer.Write(true);
        writer.Write((long)0);
        String("test");
        writer.Write(2);
        foreach(string hash in new[]{md5,"abcdabcdabcdabcdabcdabcdabcdabcd"})
        {
            if (version < 20191106) writer.Write(0);
            foreach (var s in new[] {"artist","","name","","creator","difficulty","audio.mp3",hash,"a.osu"}) String(s);
            writer.Write((byte)4);
            for(int i = 0; i<3;i++) writer.Write((short)1);
            writer.Write((long)0);
            for(int i = 0; i<4;i++) writer.Write(1f);
            writer.Write(1d);
            for(int mode = 0; mode<4; mode++)
            {
                writer.Write(2);
                foreach(int mods in new[]{0,64})
                {
                    writer.Write((byte)8);
                    writer.Write(mods);
                    var stars = mods==0 ? 3.5 + mode : 6;
                    if (version>=20250107) {writer.Write((byte)12);writer.Write((float)stars);}
                    else {writer.Write((byte)13);writer.Write(stars);}
                }
            }
            for(int i = 0; i<3;i++) writer.Write(60);
            writer.Write(1);writer.Write(400d);writer.Write(50d);writer.Write(true);
            writer.Write(1);writer.Write(2);writer.Write(3);writer.Write(0);writer.Write((short)1);writer.Write(0.7f);
            writer.Write((byte)(hash==md5?0:3));
            String("source"); String(new string('x',400)); writer.Write((short)0);String("");
            writer.Write(true); writer.Write((long)0); writer.Write(false); String("folder"); writer.Write((long)0);
            writer.Write(new byte[5]); writer.Write(0); writer.Write((byte)0);
        }
        writer.Write(1);
    }
    var saved = StableReader.Stars(dir);
    Check(saved.Count == 1 && saved[md5] == 3.5,"Cached osu! NM stars " + version);
    using(var stream=File.OpenWrite(db)) stream.SetLength(stream.Length-10);
    Check(StableReader.Stars(dir).Count == 0,"Truncated cache " + version);
}
string dbScores=Path.Combine(dir,"scores.db");
long testDate=new DateTime(2023,5,2,10,22,33,DateTimeKind.Utc).Ticks;
using(var w=new BinaryWriter(File.Create(dbScores)))
{
    void Text(string s) { w.Write((byte)11); w.Write(s); }
    void Score(int mode,int flags,long timestamp,int version=20250108,string? hash=null,int g=100,int ok=0,int meh=0,int miss=0)
    {
        w.Write((byte)mode); w.Write(version);
        Text(hash ?? md5); Text("Téster"); Text("abcdabcdabcdabcdabcdabcdabcdabcd");
        foreach(int count in new[]{g,ok,meh,0,0,miss}) w.Write((ushort)count);
        w.Write(1234567); w.Write((ushort)144); w.Write(true); w.Write(flags);
        w.Write((byte)0); w.Write(timestamp); w.Write(-1);
        if(version>=20140721) w.Write(4000000000L); else if(version>=20121008) w.Write(321);
        if((flags & (1<<23))!=0)w.Write(0.75d);
    }
    w.Write(20250108); w.Write(2); Text(md5.ToUpperInvariant()); w.Write(7);
    Score(3,1<<23,testDate);
    Score(0,8|64|512,testDate,20131211);
    Score(0,0,0);
    Score(0,0,long.MaxValue);
    Score(0,0,testDate,hash:"bad");
    Score(0,0,testDate,g:0);
    Score(0,1024,testDate+100,ok:2);
    Text(md5);w.Write(2);
    Score(0,256,testDate+200,g:90,ok:7,meh:2,miss:1);
    Score(0,32|16384,testDate+300,ok:1);
}
var plays=StableScores.Read(dir).ToList();
Check(plays.Count==4,"Invalid records and ruleset filtering");
Check(plays[0].Hash==md5 && plays[0].User=="Téster" && plays[0].Date.UtcTicks==testDate &&
    plays[0].Date.Offset==TimeSpan.Zero && plays[0].Grade=="SSH" && plays[0].Accuracy==100 &&
    plays[0].Rate==1.5 && plays[0].Mods.SequenceEqual(new[]{"HD","NC"}) && !plays[0].HasFile,"UTC, NC, HD, no replay");
Check(plays[0] is { Id: 0, LegacyId: 321 } && plays[1] is { Id: 0, LegacyId: 4000000000L },
    "scores.db keeps 32- and 64-bit legacy IDs separate from API IDs");
Check(plays[1].Grade=="SH" && plays[1].Perfect && plays[1].Passed && plays[1].Combo==144,"Silver S and perfect combo");
Check(plays[2].Grade=="B" && plays[2].Rate==.75 && !plays[2].Perfect && Math.Abs(plays[2].Accuracy-92.66666666666667)<1e-7,"Stable hit ratio grade and accuracy");
Check(plays[3].Mods.SequenceEqual(new[]{"PF"}),"PF removes SD");
using(var fs=File.OpenWrite(dbScores))fs.SetLength(fs.Length-5);
Check(StableScores.Read(dir).Count()==3,"Truncation keeps only complete scores");
File.WriteAllBytes(dbScores,[..BitConverter.GetBytes(20250108),1,0,0,0,11,255,255,255,255,255,255]);
Check(!StableScores.Read(dir).Any(),"Overlong varint rejected");

Play ReplayHeader(int version, long legacyId, string? metadata = null, int flags = 0)
{
    using var stream = new MemoryStream();
    using var writer = new BinaryWriter(stream);
    void Text(string s) { writer.Write((byte)11); writer.Write(s); }
    writer.Write((byte)0); writer.Write(version);
    Text(md5); Text("Tester"); Text(md5);
    foreach (var count in new[] { 100, 0, 0, 0, 0, 0 }) writer.Write((ushort)count);
    writer.Write(1234567); writer.Write((ushort)144); writer.Write(true); writer.Write(flags);
    writer.Write((byte)0); writer.Write(testDate);
    writer.Write(1); writer.Write((byte)0); // Header-only read skips these frame bytes.
    if (version >= 20140721) writer.Write(legacyId);
    else if (version >= 20121008) writer.Write((int)legacyId);
    if (metadata != null)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(metadata);
        using var packed = new MemoryStream();
        byte[] properties;
        using (var encoder = LzmaStream.Create(new LzmaEncoderProperties(false, 65536), false, packed))
        {
            properties = encoder.Properties;
            encoder.Write(bytes, 0, bytes.Length);
        }
        writer.Write(properties.Length + sizeof(long) + (int)packed.Length);
        writer.Write(properties); writer.Write(bytes.LongLength); writer.Write(packed.ToArray());
    }
    return Replay.Parse(stream.ToArray(), headerOnly: true).Score;
}
Check(ReplayHeader(20121007, 0) is { Id: 0, LegacyId: 0 } &&
    ReplayHeader(20121008, 321) is { Id: 0, LegacyId: 321 } &&
    ReplayHeader(20140721, 4000000000L) is { Id: 0, LegacyId: 4000000000L }, "Replay ID version boundaries");
Check(ReplayHeader(30000001, 4000000000L, "{}") is { Id: 0, LegacyId: 4000000000L } &&
    ReplayHeader(30000001, -1, """{"online_id":-1}""") is { Id: 0, LegacyId: 0 },
    "Missing lazer online IDs never use the legacy ID");
Check(ReplayHeader(30000001, 321, """{"online_id":9876543210}""", 1 << 23) is { Id: 9876543210L, LegacyId: 321 },
    "Lazer reads the score metadata directly after the legacy ID");

