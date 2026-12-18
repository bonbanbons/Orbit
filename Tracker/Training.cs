using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using OggVorbisEncoder;

namespace Orbit;

public record Drill(string Skill, int Bpm, double Ar, double Od, double Cs, int Bars, int Seed,
    int Spacing, bool Pulse = false, DrillPattern? Pattern = null);

// A pattern contains only the shape to practice. Locations, raw frames and player
// information are never needed to compose the music or construct a new chart.
public record DrillPattern(int? Heading, int Turn, int Step, int Run, int Accent, int Prior, int Gap, int Hold)
{
    public bool ValidFor(string skill) => (Heading is null or >= 0 and < 360) && Turn is >= 0 and <= 180
        && Step is >= 25 and <= 133 && Prior is >= 1 and <= 6 && Gap is >= 1 and <= 6
        && (skill == "Rhythm" || Gap >= 2) && Hold is >= 2 and <= 12 && Accent >= 1 && Accent <= Run
        && (skill == "Streams" ? Run is >= 10 and <= 25 : Run is >= 5 and <= 9);
}

public static class Training
{
    // The chart and the synth use the same sixteenth-note clock, including a two-bar count-in.
    private const int Intro = 32;
    private const int SampleRate = 22050;
    private static int Millis(int step, int bpm) => (int)Math.Round((Intro + step) * 15000d / bpm);
    private static readonly string[] Names = ["Warmup", "Focus", "Push"];

    public static byte[] Build(Drill drill)
    {
        ArgumentNullException.ThrowIfNull(drill);
        if (drill.Skill is not ("Jumps" or "Sliders" or "Timing" or "Rhythm" or "Bursts" or "Streams")
            || drill.Bpm is < 70 or > 240 || drill.Ar is not (>= 1 and <= 10)
            || drill.Od is not (>= 1 and <= 10) || drill.Cs is not (>= 2 and <= 7)
            || drill.Bars is not (8 or 16 or 24 or 32) || drill.Spacing is < 90 or > 280
            || drill.Pattern?.ValidFor(drill.Skill) == false)
            throw new ArgumentException("Choose a supported drill, tempo, duration and difficulty.", nameof(drill));

        var identity = FormattableString.Invariant($"{drill.Skill}/{drill.Bpm}/{drill.Ar}/{drill.Od}/{drill.Cs}/{drill.Bars}/{drill.Seed}/{drill.Spacing}/{drill.Pulse}");
        if (drill.Pattern is { } pattern)
            identity += FormattableString.Invariant($"/{pattern.Heading}/{pattern.Turn}/{pattern.Step}/{pattern.Run}/{pattern.Accent}/{pattern.Prior}/{pattern.Gap}/{pattern.Hold}");
        string code = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(identity)))[..8];
        string title = $"{drill.Skill} {drill.Bpm} BPM - {code}";
        var accents = new int[16 * drill.Bars + 1];
        using var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, true))
        {
            for (int i = 0; i < 3; i++)
            {
                var chart = Chart(drill, title, i, accents);
                var entry = zip.CreateEntry($"Orbit - {title} (Orbit) [{Names[i]}].osu");
                using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                writer.Write(chart);
            }
            using var audio = zip.CreateEntry("pulse.ogg", CompressionLevel.NoCompression).Open();
            Encode(Synthesize(drill, accents), audio, title, drill.Seed);
        }
        return file.ToArray();
    }

    // Bars 4 and 8 resolve a phrase. Dense patterns leave room to reset before the next one.
    private static IEnumerable<int> Steps(Drill d, int level)
    {
        int[][] grooves =
        [
            [0, 3, 6, 8, 12, 14], [0, 2, 4, 7, 10, 12], [0, 4, 6, 9, 12, 15], [0, 3, 4, 8, 10, 13],
            [0, 2, 5, 6, 8, 11, 14], [0, 3, 6, 7, 8, 12, 14], [0, 2, 4, 5, 8, 10, 12, 15], [0, 4, 7, 8, 10, 13, 14]
        ];
        for (int b = 0; b < d.Bars; b++)
        {
            int t = b * 16;
            int phase = b % 8;
            bool rest = phase == 7;
            bool lift = phase is 2 or 5 or 6;
            switch (d.Skill)
            {
                case "Streams":
                    // A full run spans the bar line, followed by spaced recovery notes.
                    if (b % 2 != 0) break;
                    int run = 9 + level * 4 + (lift ? 4 : 0) + (level == 2 && phase == 6 ? 4 : 0);
                    for (int i = 0; i < run; i++) yield return t + i;
                    for (int i = run + 3; i < 32; i += 4) yield return t + i;
                    break;
                case "Bursts":
                    int burst = level == 0 || rest ? 5 : level == 1 ? (lift ? 7 : 5) : (lift ? 9 : 7);
                    if (b % 2 == 0)
                    {
                        for (int i = 0; i < burst; i++) yield return t + i;
                        if (burst < 8) yield return t + 8;
                        yield return t + 12;
                    }
                    else
                    {
                        yield return t;
                        yield return t + 4;
                        int n = rest ? 1 : Math.Min(burst, 7);
                        for (int i = 0; i < n; i++) yield return t + 8 + i;
                    }
                    break;
                case "Sliders":
                    yield return t;
                    if (level == 2 || level == 1 && lift) yield return t + 6;
                    yield return t + 8;
                    if (!rest && level >= 1) yield return t + 14;
                    break;
                case "Rhythm":
                    // Alternate single taps and pairs with a gap to re-anchor on the beat.
                    if (d.Pulse)
                    {
                        int[][] pulses = [[0,4,8,12],[0,4,6,8,12],[0,4,8,10,12],[0,2,4,8,12,14],
                            [0,2,4,8,10,12],[0,4,6,8,12,14],[0,2,4,6,8,12,14]];
                        int variant = rest ? 0 : level == 0 ? b % 3 :
                            level == 1 ? 1 + ((b + (d.Seed & 3)) % 4) : 3 + (b % 4);
                        foreach (var hit in pulses[variant]) yield return t + hit;
                        break;
                    }
                    int phrase = ((d.Seed & 3) + b / 2) % 4;
                    var rhythm = grooves[phrase + (level == 2 || level == 1 && lift ? 4 : 0)];
                    foreach (int i in rhythm)
                        if (!(level == 0 && i >= 13 || rest && i > 12)) yield return t + i;
                    break;
                default:
                    bool jumps = d.Skill == "Jumps";
                    for (int i = 0; i < 16; i += 2)
                    {
                        bool offbeat = level == 2 || level == 1 && (lift || i % 8 == 2) || level == 0 && lift && i == 10;
                        if (jumps && d.Bpm > 190 && i % 8 != 2) offbeat = level == 2 && lift;
                        if (i % 4 == 0 || offbeat && !rest) yield return t + i;
                    }
                    break;
            }
        }
        yield return 16 * d.Bars;
    }

    // The same transition is revisited within each phrase, separated by resets.
    // The Focus difficulty keeps the measured accent and run length. Other charts
    // shorten or extend groups around it without moving the musical downbeat.
    private static int[] PracticeSteps(Drill d, DrillPattern pattern, int level, HashSet<int> emphasis)
    {
        int period = d.Skill == "Streams" ? 32 : 16;
        List<int> notes = [];
        for (int t = 0; t < 16 * d.Bars; t += period)
        {
            bool rest = (t + period) % 64 == 0;
            switch (d.Skill)
            {
                case "Bursts":
                case "Streams":
                    int length = Math.Clamp(pattern.Run + 2 * (level - 1),
                        period == 32 ? 10 : 5, period == 32 ? 27 : 9);
                    for (int i = 0; i < length; i++) notes.Add(t + i);
                    emphasis.Add(t + Math.Min(length, pattern.Accent) - 1);
                    if (!rest) notes.Add(t + period - 4);
                    break;
                case "Sliders":
                    int interval = pattern.Hold <= 6 ? 8 : 16;
                    for (int i = 0; i < 16; i += interval)
                    {
                        notes.Add(t + i);
                        emphasis.Add(t + i);
                        if (level > 0 && !rest && pattern.Hold + 4 <= interval)
                            notes.Add(t + i + interval - 2);
                    }
                    break;
                case "Rhythm":
                    int a = pattern.Prior, b = pattern.Gap;
                    // An explicit style choice supersedes the inferred subdivision.
                    if (d.Pulse) (a, b) = a > b ? (4, 2) : (2, 4);
                    else if (a is 2 or 4 && b is 2 or 4) (a, b) = (3, 1);
                    notes.AddRange([t, t + a, t + a + b]);
                    emphasis.Add(t + a + b);
                    if (!rest && level >= 1 && a + b <= 6)
                    {
                        notes.AddRange([t + 8, t + 8 + a, t + 8 + a + b]);
                        emphasis.Add(t + 8 + a + b);
                    }
                    else if (a + b <= 10) notes.Add(t + 12);
                    if (level == 2 && !rest && notes[^1] <= t + 12) notes.Add(t + 14);
                    break;
                default:
                    for (int i = 0; i <= 14; i += pattern.Gap)
                    {
                        if (i > pattern.Gap * 2 && (rest || level == 0)) break;
                        notes.Add(t + i);
                    }
                    emphasis.Add(t + 2 * pattern.Gap);
                    if (level == 2 && !rest && notes[^1] <= t + 12) notes.Add(t + 14);
                    break;
            }
        }
        notes.Add(16 * d.Bars);
        return notes.ToArray();
    }

    private static string Chart(Drill d, string title, int level, int[] accents)
    {
        int delta = level - 1;
        double ar = Math.Clamp(d.Ar + delta * .5, 1, 10);
        double od = Math.Clamp(d.Od + delta * .8, 1, 10);
        double cs = Math.Clamp(d.Cs + delta * .35, 2, 7);
        int speed = (d.Skill == "Sliders" && d.Pattern is { Hold: > 6 } ? 80 : 140) + delta * 20;
        string bookmarks = string.Join(",", Enumerable.Range(0, d.Bars / 4).Select(i => Millis(i * 64, d.Bpm)));
        var builder = new StringBuilder();
        builder.Append(CultureInfo.InvariantCulture, $"""
            osu file format v14

            [General]
            AudioFilename: pulse.ogg
            AudioLeadIn: 0
            PreviewTime: {Millis(0, d.Bpm)}
            Countdown: 0
            SampleSet: Soft
            StackLeniency: 0.3
            Mode: 0

            [Editor]
            Bookmarks: {bookmarks}
            BeatDivisor: 4

            [Metadata]
            Title:{title}
            Artist:Orbit
            Creator:Orbit
            Version:{Names[level]}
            Tags:orbit practice {d.Skill}
            BeatmapID:0
            BeatmapSetID:-1

            [Difficulty]
            HPDrainRate:{2 + level}
            CircleSize:{cs:0.##}
            OverallDifficulty:{od:0.##}
            ApproachRate:{ar:0.##}
            SliderMultiplier:{speed / 100d:0.0}
            SliderTickRate:1

            [Events]

            [TimingPoints]
            0,{60000d / d.Bpm:0.############},4,2,0,55,1,0

            [Colours]
            Combo1 : 65,215,197
            Combo2 : 245,124,171
            Combo3 : 151,148,255
            Combo4 : 253,191,99

            [HitObjects]
            """);
        builder.AppendLine();
        var rng = new Random(d.Seed);
        var path = new PathPlanner(rng);
        HashSet<int> emphasis = [];
        int[] steps = d.Pattern is { } motif ? PracticeSteps(d, motif, level, emphasis) : Steps(d, level).ToArray();
        for (int index = 0; index < steps.Length; index++)
        {
            int t = steps[index], beat = t % 16, bar = t / 16;
            int gap = index == 0 ? 4 : t - steps[index - 1];
            bool fast = gap == 1;
            bool slider = d.Skill == "Sliders" && beat % 8 == 0 && index + 1 < steps.Length;
            bool startsRun = !fast && index + 2 < steps.Length && steps[index + 2] == t + 2;
            bool combo = index == 0 || beat == 0 && !fast || startsRun;
            int type = (slider ? 2 : 1) | (combo ? 4 : 0);
            int sound = emphasis.Contains(t) ? 8 : beat == 0 ? 4 : beat % 8 == 4 ? 8 : 0;
            int time = Millis(t, d.Bpm);
            float distance = d.Skill == "Jumps"
                ? d.Spacing * (1 + delta * .18f) * (gap == 2 ? .94f : 1)
                : (fast ? 32 : gap == 2 ? 68 : 97) * (1 + delta * .14f);
            float? bearing = null, nextBearing = null, turn = null;
            if (d.Pattern is { } pattern)
            {
                float scale = 1 + delta * .12f;
                distance = d.Skill switch
                {
                    "Jumps" => d.Spacing * scale,
                    "Streams" or "Bursts" when fast => pattern.Step * scale,
                    "Streams" or "Bursts" => 98 * scale,
                    _ => pattern.Step * scale
                };
                turn = pattern.Turn * MathF.PI / 180;
                if (pattern.Heading is { } heading)
                {
                    float target = heading * MathF.PI / 180;
                    if (emphasis.Contains(t) && !fast) bearing = target;
                    else if (index + 1 < steps.Length && emphasis.Contains(steps[index + 1]) && !fast)
                    {
                        bearing = target + (bar % 2 == 0 ? turn : -turn);
                        nextBearing = target;
                    }
                    else if (beat == 0 && d.Skill == "Jumps") bearing = target + MathF.PI;
                }
                if (level == 1 && emphasis.Contains(t)) accents[t] += 3;
            }
            var p = path.Advance(distance, fast, bearing, nextBearing, turn);
            accents[t] += level == 1 ? 2 : 1;
            builder.Append($"{(int)p.X},{(int)p.Y},{time},{type},{sound},");
            if (slider)
            {
                bool reverse = level > 0 && (bar + beat / 8) % 4 == 2;
                bool longSpan = steps[index + 1] - t == 8 && !reverse && bar % 2 == 0;
                int units = reverse ? 2 : longSpan ? 6 : 4;
                if (d.Pattern is { } holds)
                {
                    reverse = level > 0 && holds.Hold >= 4 && holds.Hold % 2 == 0 && (bar + beat / 8) % 2 == 1;
                    units = reverse ? holds.Hold / 2 : holds.Hold;
                }
                int length = speed * units / 4;
                Vector2 end = path.Advance(length * .95f, false);
                Vector2 v = end - p;
                Vector2 mid = (end + p) / 2 + new Vector2(-v.Y, v.X) * (rng.Next(2) == 1 ? .28f : -.28f);
                var control = Vector2.Clamp(mid, new Vector2(32, 32), new Vector2(480, 352));
                builder.Append($"B|{(int)control.X}:{(int)control.Y}|{(int)end.X}:{(int)end.Y},{(reverse ? 2 : 1)},{length},");
                builder.Append(reverse ? $"{sound}|0|8,0:0|0:0|0:0," : $"{sound}|0,0:0|0:0,");
                if (reverse) path.Return(p);
                accents[t + units]++;
                if (reverse) accents[t + 2 * units]++;
            }
            builder.AppendLine("0:0:0:0:");
        }
        return builder.ToString().ReplaceLineEndings("\r\n");
    }

    // Preserve spacing by rotating each candidate vector instead of clamping at the edges.
    // Prefer gentle turns in streams and penalise collisions with the last few notes.
    private sealed class PathPlanner(Random random)
    {
        private readonly List<Vector2> recent = [new(256, 192)];
        private float heading = (float)random.NextDouble() * MathF.Tau;
        private float curve = random.Next(2) == 0 ? .29f : -.29f;
        private int run;

        public void Return(Vector2 point) => recent.Add(point);

        public Vector2 Advance(float distance, bool flow, float? bearing = null, float? nextBearing = null, float? turnAngle = null)
        {
            Vector2 origin = recent[^1], best = origin;
            run = flow ? run + 1 : 0;
            if (run == 1)
            {
                // Enter a run along a tangent with room to curve back towards the middle.
                Vector2 inward = new Vector2(256, 192) - origin;
                float turn = random.Next(2) == 0 ? 1 : -1;
                curve = turn * (turnAngle.HasValue ? Math.Clamp(turnAngle.Value, .15f, .55f) : .22f + random.NextSingle() * .13f);
                heading = MathF.Atan2(inward.Y, inward.X) - turn * 1.05f;
            }
            if (run == 12 && random.Next(2) == 0) curve = -curve;
            float preferred = bearing ?? (heading + (flow ? curve : (float)(random.NextDouble() * 3.4 - 1.7)));
            float cost = float.MaxValue;
            for (int step = 0; step < 3 && best == origin; step++)
            {
                for (int k = 0; k < 48; k++)
                {
                    float angle = preferred + k * MathF.Tau / 48;
                    Vector2 u = new(MathF.Cos(angle), MathF.Sin(angle));
                    var p = Vector2.Round(origin + distance * u);
                    if (p.X is < 48 or > 464 || p.Y is < 48 or > 336) continue;
                    float score = Math.Min(k, 48 - k);
                    if (nextBearing is { } direction)
                    {
                        Vector2 next = new(MathF.Cos(direction), MathF.Sin(direction));
                        Vector2 projected = Vector2.Abs(p + distance * next - new Vector2(256, 192));
                        score += .2f * (Math.Max(0, projected.X - 208) + Math.Max(0, projected.Y - 144));
                    }
                    if (flow)
                    {
                        float bend = angle + 2 * curve;
                        Vector2 lookahead = new(MathF.Cos(bend), MathF.Sin(bend));
                        Vector2 future = Vector2.Abs(p + lookahead * distance * 2.9f - new Vector2(256, 192));
                        score += .16f * (Math.Max(0, future.X - 192) + Math.Max(0, future.Y - 128));
                    }
                    for (int j = 2; j <= Math.Min(8, recent.Count); j++)
                        score += Math.Max(0, (flow ? 1.8f * distance : 92) - Vector2.Distance(p, recent[^j])) * .9f;
                    if (score >= cost) continue;
                    (best, heading, cost) = (p, angle % MathF.Tau, score);
                }
                distance *= .8f;
            }
            recent.Add(best);
            return best;
        }
    }

    // Render the score once as a mono instrumental. All voices are made from oscillators or noise.
    private static float[] Synthesize(Drill d, int[] accents)
    {
        var rng = new Random(d.Seed);
        int At(int step) => (int)Math.Round((Intro + step) * (15d * SampleRate / d.Bpm));
        int end = d.Bars * 16;
        float[] mix = new float[At(end) + SampleRate * 2];
        var cache = new Dictionary<(int, int), float[]>();
        void Play(int step, int voice, int key, float volume)
        {
            if (!cache.TryGetValue((voice, key), out float[]? clip))
                cache[(voice, key)] = clip = Tone(voice, key, rng);
            int start = At(step), count = Math.Min(clip.Length, mix.Length - start);
            for (int i = 0; i < count; i++) mix[start + i] += volume * clip[i];
        }

        int tonic = 33 + rng.Next(5);
        int[][] chords = [[0, 3, 7, 10], [-4, 0, 3, 7], [3, 7, 10, 14], [-2, 2, 5, 10]];
        int[] cycle = rng.Next(2) == 0 ? [0, 1, 2, 3, 0, 1, 3, 2] : [0, 2, 1, 3, 0, 3, 2, 1];
        for (int s = -Intro; s < 0; s += 4)
            Play(s, 3, s % 16 == 0 ? 88 : 83, .34f);
        for (int s = 0; s <= end; s++)
        {
            int b = s / 16, i = s % 16;
            int[] chord = chords[cycle[b % 8]];
            bool fill = b % 4 == 3 && i >= 12;
            if (i % 4 == 0 && !fill) Play(s, 0, 0, i == 0 ? .53f : .42f);
            if (i % 8 == 4 || fill && i % 2 == 0) Play(s, 1, 0, .22f);
            if (i % 2 == 0) Play(s, 2, 0, i % 4 == 2 ? .14f : .06f);
            if (i is 0 or 6 or 8 or 14)
                Play(s, 4, tonic + chord[i == 14 ? 2 : 0], .24f);
            if (i == 0 || i == 8 && b % 4 >= 2)
                foreach (int interval in chord) Play(s, 5, tonic + 12 + interval, .068f);
            if (accents[s] != 0)
            {
                int degree = (i == 0 ? 0 : (i / 2 + b / 2 + i % 2) % 4);
                Play(s, 3, tonic + 24 + chord[degree], .1f + accents[s] * .043f);
            }
        }
        // A dotted-eighth echo ties together the short notes. Fade out the final cadence.
        int delay = At(3) - At(0);
        for (int i = 0; i < mix.Length; i++)
        {
            if (i >= delay) mix[i] += .105f * mix[i - delay];
            mix[i] = .90f * MathF.Tanh(mix[i] * 1.24f) * Math.Min(1, (mix.Length - i) / (float)SampleRate);
        }
        return mix;
    }

    private static float[] Tone(int voice, int key, Random rng)
    {
        float duration = voice switch { 0 => .32f, 1 => .24f, 2 => .08f, 3 => .37f, 4 => .56f, _ => 1.9f };
        float[] clip = new float[(int)(SampleRate * duration)];
        float hz = 440 * MathF.Pow(2, (key - 69) / 12f);
        float previous = 0;
        for (int i = 0; i < clip.Length; i++)
        {
            float t = i / (float)SampleRate, phase = MathF.Tau * t * hz;
            float noise = rng.NextSingle() * 2 - 1;
            float a = voice switch
            {
                0 => MathF.Sin(330 * t + 15 * (1 - MathF.Exp(-52 * t))) * MathF.Exp(-16 * t),
                1 => (.7f * noise + .4f * MathF.Sin(1200 * t)) * MathF.Exp(-24 * t),
                2 => (noise - previous) * MathF.Exp(-58 * t),
                3 => (MathF.Sin(phase) + .37f * MathF.Sin(phase * 2) + .14f * MathF.Sin(phase * 3.01f)) * MathF.Exp(-18 * t),
                4 => (MathF.Sin(phase) + .33f * MathF.Sin(phase * 2)) * MathF.Exp(-7 * t),
                _ => (MathF.Sin(phase) + .53f * MathF.Sin(phase * 1.005f)) * MathF.Exp(-2.1f * t)
            };
            previous = noise;
            clip[i] = a * Math.Min(1, t * (voice == 5 ? 24 : 700)) * Math.Min(1, (duration - t) * 120);
        }
        return clip;
    }

    private static void Encode(float[] samples, Stream output, string title, int seed)
    {
        var info = VorbisInfo.InitVariableBitRate(1, SampleRate, .4f);
        var stream = new OggStream(seed & int.MaxValue);
        var tags = new Comments();
        tags.AddTag("ARTIST", "Orbit");
        tags.AddTag("TITLE", title);
        void Flush(bool force)
        {
            while (stream.PageOut(out OggPage page, force))
            {
                output.Write(page.Header);
                output.Write(page.Body);
            }
        }
        stream.PacketIn(HeaderPacketBuilder.BuildInfoPacket(info));
        stream.PacketIn(HeaderPacketBuilder.BuildCommentsPacket(tags));
        stream.PacketIn(HeaderPacketBuilder.BuildBooksPacket(info));
        Flush(true);
        var state = ProcessingState.Create(info);
        // Version 1.2.2 uses the first half-window for pre-extrapolation. Provide that
        // explicitly so the first 512 real samples (~23 ms at 22.05 kHz) survive encoding.
        state.WriteData([new float[512]], 512);
        void Drain()
        {
            while (!stream.Finished && state.PacketOut(out OggPacket packet))
            {
                stream.PacketIn(packet);
                Flush(false);
            }
        }
        float[][] channels = [samples];
        for (int start = 0; start < samples.Length; start += 1024)
        {
            state.WriteData(channels, Math.Min(1024, samples.Length - start), start);
            Drain();
        }
        state.WriteEndOfStream();
        Drain();
        Flush(true);
    }
}
