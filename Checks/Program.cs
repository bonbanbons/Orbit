// Run from Orbit with `dotnet run --project Checks -c Release`. No game, account or service required.
using System.Globalization;
using System.IO.Compression;
using System.Text;
using NVorbis;
using Orbit;
using SharpCompress.Compressors.LZMA;

// Exercise invariant decimal parsing even on systems with a decimal comma.
CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
var chartBytes = """
    osu file format v14
    [General]
    Mode: 0
    [Metadata]
    Title:Test
    Version:Regression
    [Difficulty]
    CircleSize:4.5
    OverallDifficulty:5
    ApproachRate:8
    SliderMultiplier:1.4
    [TimingPoints]
    0,500,4,2,0,55,1,0
    [HitObjects]
    100,100,1000,5,0,0:0:0:0:
    310,130,1500,1,0,0:0:0:0:
    180,210,2000,2,0,L|320:210,1,140
    120,150,10500,1,0,0:0:0:0:
    225,100,11000,1,0,0:0:0:0:
    """u8.ToArray();
var chart = Chart.Parse(chartBytes);
var osr = MakeReplay(chart.Info.Hash);
var replay = Replay.Parse(osr);
int passed = 0;

Check("replay coaching, judgement margins and combo risks",CoachingChecks.Run);
Check("jump cursor paths, burst and stream timing",MotionChecks.Run);
Check("overclicks, held inputs and key transitions",InputChecks.Run);
Check("personalized pattern generation",TrainingChecks.Run);
Check("signed updates and rollback",UpdateChecks.Run);

Check("automatic discovery and independent folder selections",FolderChecks.Run);
Check("incremental stable discovery and retry",StableChangeChecks.Run);
Check("debounced changes to local scores, charts and replays",WatcherChecks.Run);
Check("automatic sync prioritizes local data, fills missing plays and respects pause",()=>
    SyncChecks.Run(chartBytes,osr).GetAwaiter().GetResult());
Check("bounded replay and chart cache, eviction, locked files and import isolation", CacheChecks.Run);
Check("download queue, analysis, account isolation, cleanup and playback", () =>
    DownloadChecks.Run(chartBytes,osr,MakeReplay(chart.Info.Hash,"""{"user_id":17,"online_id":21}""")).GetAwaiter().GetResult());

Check("stable replay, key transitions, judgement estimates and ten-second sections", () =>
{
    Expect(chart.Info.Bpm == 120 && chart.Info.Cs == 4.5 && chart.Info.Objects == 5, "chart metadata");
    Expect(replay.Score.Grade == "D" && replay.Score.Accuracy == 60 && replay.Score.Misses == 2, "stable score");
    Expect(replay.Frames.Count == 9 && replay.Frames[0].T == 985 && replay.Frames[^1].T == 11000, "seed and time deltas");
    var result = Measure.Run(replay.Score, chart, replay, true);
    Expect(result.Frames != null && result.Stats.Matched == 3 && result.Stats.Considered == 5, "frame coverage");
    Expect(result.Hits.Select(h => h.Outcome).SequenceEqual(["Clean", "Clean", "Clean", "Off target", "No press"]), "press matching");
    Expect(result.Stats.BySkill["Jumps"].Clean == 1 && result.Stats.BySkill["Sliders"].Clean == 1, "patterns");
    Expect(result.Stats.Bias == 0 && result.Stats.Ur == 122.5, "offsets −15 / +15 / 0 ms");
    Expect(result.Stats.Worst == 10000 && result.Stats.Drops == 2, "worst section");
});

Check("lazer metadata, custom rate, slider points and failed attempts", () =>
{
    const string extra = """
        {"rank":"F","online_id":7924,"user_id":17,"mods":[{"acronym":"DT","settings":{"speed_change":1.25}}],
        "statistics":{"large_tick_hit":1},"maximum_statistics":{"great":5,"large_tick_hit":1,"slider_tail_hit":1}}
        """;
    var score = Replay.Parse(MakeReplay(chart.Info.Hash, extra), true).Score;
    Expect(score.Rate == 1.25 && score.Mods.SequenceEqual(["DT"]) && !score.Passed && score.Id == 7924, "lazer metadata");
    Expect(Math.Abs(score.Accuracy - 100d * 930 / 1680) < 1e-6, "slider tail affects accuracy");
    score.Great = 2;
    score.Misses = 0;
    var result = Measure.Run(score, chart, replay);
    Expect(result.Stats.Considered == 2 && result.Stats.Ur == 120 && result.Frames == null, "ignore unplayed notes, convert to real ms");
});

Check("Hard Rock vertical flip, timing windows and assist exclusion", () =>
{
    var score = new Play { Hash = chart.Info.Hash, Passed = true, Mods = ["HR"] };
    var flipped = new Replay(score, [new(950, 100, 284, 5), new(990, 100, 284, 0), new(1550, 310, 254, 10)]);
    var result = Measure.Run(score, chart, flipped);
    Expect(result.Stats.Window == 37.5 && result.Hits[0].Outcome == "Early" && result.Hits[1].Outcome == "Late", "HR analysis");
    score.Mods = ["RX"];
    Reject<InvalidDataException>(() => Measure.Run(score, chart, flipped));
});

Check("invalid inputs and wrong chart revision", () =>
{
    Reject<InvalidDataException>(() => Replay.Parse([3]));
    Reject<InvalidDataException>(() => Replay.Parse(MakeReplay(chart.Info.Hash, corrupt: true)));
    var other = Chart.Parse([..chartBytes, 10]);
    Reject<InvalidDataException>(() => Measure.Run(replay.Score, other, replay));
    Reject<InvalidDataException>(() => Chart.Parse("osu file format v14\n[General]\nMode:3\n[HitObjects]\n100,100,100,1,0"u8.ToArray()));
});

Check("deduplicate an imported play, attach the map later, merge pp and reopen history", () =>
{
    var folder = Directory.CreateTempSubdirectory("OrbitCheck-");
    try
    {
        var archive = new Archive(folder.FullName);
        var play = archive.Import(osr, "File");
        archive.Import(osr, "File");
        archive.MeasurePending();
        Expect(play.Analysis == null && play.Issue != null, "missing chart");
        archive.AddMap(chartBytes, "File");
        archive.MeasurePending();
        var online = Replay.Parse(osr, true).Score;
        online.Source = "Online";
        online.Pp = 42.5;
        archive.Merge(online);
        archive.Data.History.Add(new Snapshot(17, play.Date, 999, 321, 99.1, 54));
        archive.Save();
        var reopened = new Archive(folder.FullName);
        var saved = reopened.Data.Plays.Values.Single();
        Expect(saved.HasFile && saved.Pp == 42.5 && saved.Analysis?.Matched == 3 && saved.Issue == null, "persisted play");
        Expect(reopened.Data.History.Single().GlobalRank == 321 && reopened.Analyze(saved).Stats.Drops == 2, "restored files and snapshots");
    }
    finally
    {
        if (folder.Parent?.FullName == Path.TrimEndingDirectorySeparator(Path.GetTempPath()) && folder.Name.StartsWith("OrbitCheck-"))
            folder.Delete(true);
    }
});

var drill = new Drill("Timing", 165, 8, 7.5, 4, 8, 42, 180);
Check("generator rejects invalid values", () =>
{
    foreach (var invalid in new[] { drill with { Ar = double.NaN }, drill with { Bpm = 0 }, drill with { Skill = "Other" }, drill with { Bars = 100 } })
        Reject<ArgumentException>(() => Training.Build(invalid));
});
foreach (var skill in new[] { "Timing", "Rhythm", "Bursts", "Streams", "Jumps", "Sliders" })
    Check($"playable archive structure, timing and audio for {skill}", () => VerifyDrill(drill with { Skill = skill }));
Check("rhythm pairs practice", () => VerifyDrill(drill with { Skill = "Rhythm", Pulse=true }));
Check("native Windows welcome and account controls", () =>
{
    Exception? error=null;
    var thread = new Thread(() => {
        try
        {
            var type=typeof(DesktopSession).Assembly.GetType("Orbit.OrbitForm",true)!;
            Func<string> connect=()=>throw new Exception("Unexpected network request.");
            Func<string,bool> open=_=>false;
            using var form=(System.Windows.Forms.Form)Activator.CreateInstance(type,
                "http://127.0.0.1:39127",Path.GetTempPath(),"test",connect,open)!;
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            type.GetMethod("ShowWelcome",flags)!.Invoke(form,[connect,open]);
            var welcome=(System.Windows.Forms.Panel)type.GetField("welcome",flags)!.GetValue(form)!;
            var controls=welcome.Controls[0].Controls.Cast<System.Windows.Forms.Control>().ToArray();
            Expect(controls.OfType<System.Windows.Forms.Button>().Any(b=>b.Text=="Connect osu!"),"Connect button");
            Expect(controls.OfType<System.Windows.Forms.Button>().Any(b=>b.Text=="Use local replays"),"offline button");
            Expect(!controls.OfType<System.Windows.Forms.TextBox>().Any(),"no app credentials form");
        }
        catch(Exception e){error=e;}
    });
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();
    if(error!=null) throw error;
});
Console.WriteLine($"{passed} checks passed.");

void Check(string name, Action run)
{
    try { run(); }
    catch (Exception error) { throw new Exception($"FAILED: {name}", error); }
    Console.WriteLine($"PASS  {name}");
    passed++;
}

static void Expect(bool value, string message)
{
    if (!value) throw new InvalidOperationException(message);
}

static void Reject<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new InvalidOperationException($"Expected {typeof(T).Name}");
}

static byte[] MakeReplay(string hash, string? extra = null, bool corrupt = false)
{
    using var stream = new MemoryStream();
    using var writer = new BinaryWriter(stream);
    void Text(string text) { writer.Write((byte)11); writer.Write(text); }
    void Compressed(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        using var packed = new MemoryStream();
        byte[] properties;
        using (var encoder = LzmaStream.Create(new LzmaEncoderProperties(false, 65536), false, packed))
        {
            properties = encoder.Properties;
            encoder.Write(bytes, 0, bytes.Length);
        }
        var data = packed.ToArray();
        writer.Write(properties.Length + sizeof(long) + data.Length);
        writer.Write(properties);
        writer.Write(corrupt ? long.MaxValue : bytes.LongLength);
        writer.Write(data);
    }
    writer.Write((byte)0);
    writer.Write(extra == null ? 20250101 : 30000001);
    Text(hash); Text("Fixture"); Text(new string('a', 32));
    foreach (ushort count in new ushort[] { 3, 0, 0, 0, 0, 2 }) writer.Write(count);
    writer.Write(900); writer.Write((ushort)3); writer.Write(false); writer.Write(0);
    writer.Write((byte)0); writer.Write(DateTime.UnixEpoch.Ticks);
    Compressed("985|100|100|5,15|100|100|0,515|310|130|10,5|310|130|0,480|180|210|5,450|310|210|0,8050|180|150|5,100|180|150|0,400|225|100|0,-12345|0|0|42,");
    writer.Write(729L);
    if (extra != null) Compressed(extra);
    return stream.ToArray();
}

static void VerifyDrill(Drill drill)
{
    using var zip = new ZipArchive(new MemoryStream(Training.Build(drill)), ZipArchiveMode.Read);
    var difficulties = new Dictionary<string, Chart>();
    foreach (var entry in zip.Entries.Where(e => e.Name.EndsWith(".osu")))
    {
        using var source = entry.Open();
        using var bytes = new MemoryStream();
        source.CopyTo(bytes);
        var chart = Chart.Parse(bytes.ToArray());
        difficulties.Add(chart.Info.Version, chart);
        Expect(chart.Notes.All(n => n.X is >= 0 and <= 512 && n.Y is >= 0 and <= 384), "playfield bounds");
        Expect(chart.Notes.Zip(chart.Notes.Skip(1)).All(pair => pair.Second.T > pair.First.T), "strictly increasing times");
        Expect(Math.Abs(chart.Info.Bpm - drill.Bpm) < .001 && Math.Abs(chart.Notes[0].T - 480000d / drill.Bpm) <= .5, "two-bar lead-in");
        Expect(Math.Abs(chart.Notes[^1].T - (drill.Bars + 2) * 240000d / drill.Bpm) <= .5, "last downbeat");
        Expect(chart.Notes.Any(n => n.Type == 2) == (drill.Skill == "Sliders"), "slider objects");
    }
    var focus = difficulties["Focus"];
    Expect(difficulties.Count == 3 && difficulties["Warmup"].Info.Objects <= focus.Info.Objects && focus.Info.Objects <= difficulties["Push"].Info.Objects, "graduated charts");
    Expect(focus.Info.Ar == drill.Ar && focus.Info.Od == drill.Od && focus.Info.Cs == drill.Cs, "personalised settings");
    using var audioBytes = new MemoryStream();
    using (var source = zip.GetEntry("pulse.ogg")!.Open()) source.CopyTo(audioBytes);
    audioBytes.Position = 0;
    using var audio = new VorbisReader(audioBytes, false);
    var pcm = new float[audio.TotalSamples];
    int length = audio.ReadSamples(pcm, 0, pcm.Length);
    Expect(length > focus.Notes[^1].T * audio.SampleRate / 1000 && audio.Channels == 1, "track covers chart");
    for (int i = 1; i <= 8; i++)
    {
        int expected = (int)Math.Round(i * audio.SampleRate * 60d / drill.Bpm);
        int onset = Array.FindIndex(pcm, expected - audio.SampleRate / 25, x => Math.Abs(x) > .14f);
        Expect(Math.Abs(onset - expected) < audio.SampleRate * .002, "count-in or first downbeat shifted by 2 ms or more");
    }
}
