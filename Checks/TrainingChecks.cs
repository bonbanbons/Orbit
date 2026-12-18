using System.IO.Compression;
using Orbit;

public static class TrainingChecks
{
    static void Expect(bool ok, string description)
    {
        if (!ok) throw new InvalidDataException(description);
    }

    public static void Run()
    {
        // At 150 BPM one sixteenth lasts 100 ms. Use a fixed seed to isolate
        // differences in structure from changes to the generated path.
        var pattern = new DrillPattern(0, 75, 90, 7, 5, 3, 2, 6);
        var original = new Drill("Rhythm", 150, 7, 6, 4, 8, 527, 175, Pattern: pattern);
        var mixed = Inspect(original);
        Expect(mixed[1].T - mixed[0].T == 300 && mixed[2].T - mixed[1].T == 200,
            "rhythm uses the selected gap transition");
        var pairs = Inspect(original with { Pulse = true });
        Expect(pairs[1].T - pairs[0].T == 400 && pairs[2].T - pairs[1].T == 200,
            "explicit style overrides replay rhythm");
        var jumps = Inspect(original with { Skill = "Jumps" });
        Expect(jumps.Count(x => x.Kind == "Jumps" && Math.Abs(x.Distance - 175) <= 1) >= 8,
            "focus retains adjusted spacing");
        Expect(jumps.Zip(jumps.Skip(1)).Any(p => p.Second.X - p.First.X >= 169),
            "encounter the chosen approach direction");
        var stream = Inspect(original with
        {
            Skill = "Streams", Pattern = pattern with { Run = 21, Accent = 11, Step = 36 }
        });
        Expect(stream.Take(21).All(n => n.Kind == "Streams") && stream[21].Gap > 100,
            "stream duration and recovery");
        var sliders = Inspect(original with { Skill = "Sliders" });
        Expect(sliders.Count(n => n.Type == 2) == 16, "two slider heads per bar");
        foreach (var invalid in new[] { pattern with { Gap = 0 }, pattern with { Heading = 360 },
                     pattern with { Step = 500 }, pattern with { Accent = 8 }, pattern with { Hold = 15 } })
        {
            try { Training.Build(original with { Pattern = invalid }); }
            catch (ArgumentException) { continue; }
            throw new InvalidDataException("invalid personal pattern accepted");
        }
    }

    static List<Note> Inspect(Drill drill)
    {
        using var zip = new ZipArchive(new MemoryStream(Training.Build(drill)), ZipArchiveMode.Read);
        var sizes = new Dictionary<string, int>();
        List<Note>? focus = null;
        foreach (var entry in zip.Entries.Where(e => e.Name.EndsWith(".osu")))
        {
            using var bytes = new MemoryStream();
            using (var input = entry.Open()) input.CopyTo(bytes);
            var chart = Chart.Parse(bytes.ToArray());
            var text = System.Text.Encoding.UTF8.GetString(bytes.ToArray());
            Expect(text.Contains("Bookmarks: 3200,9600"), "musical phrase bookmarks");
            var notes = chart.Notes;
            Expect(notes.All(n => n.X is >= 48 and <= 464 && n.Y is >= 48 and <= 336),
                "personalized pattern in bounds");
            Expect(notes.Zip(notes.Skip(1)).All(p => p.First.T < p.Second.T),
                "personalized pattern is chronological");
            sizes.Add(chart.Info.Version, notes.Count);
            if (chart.Info.Version != "Focus") continue;
            focus = notes;
            var rows = text.Split("[HitObjects]")[1].Split('\n',StringSplitOptions.RemoveEmptyEntries |
                StringSplitOptions.TrimEntries).Select(x => x.Split(',')).ToArray();
            if (drill.Skill == "Streams") Expect(rows[10][4] == "8", "accent on difficult stream note");
            if (drill.Skill == "Sliders")
            {
                foreach (var row in rows.Where(r => (int.Parse(r[3]) & 2) != 0))
                    Expect(int.Parse(row[6]) * int.Parse(row[7]) == 210, "slider hold duration with reversals");
            }
        }
        Expect(sizes["Warmup"] <= sizes["Focus"] && sizes["Focus"] <= sizes["Push"],
            "graded practice difficulties");
        return focus ?? throw new InvalidDataException("missing Focus difficulty");
    }
}
