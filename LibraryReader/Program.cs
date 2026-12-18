using System.Text.Json;
using Realms;
using Row = Realms.IRealmObjectBase;

// The only input is an optional path to the osu!lazer data folder.
// Never open the live game database in Realm, even with a read-only config.
try
{
    var root = args.Length switch
    {
        0 => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "osu"),
        1 => Path.GetFullPath(args[0]),
        _ => throw new ArgumentException("Usage: LibraryReader.exe [osu!lazer data directory]")
    };
    var source = Path.Combine(root, "client.realm");
    if (!File.Exists(source)) throw new FileNotFoundException("No client.realm found in the osu!lazer folder.");
    if (!Directory.Exists(Path.Combine(root, "files"))) throw new DirectoryNotFoundException("Missing osu!lazer files folder.");
    var staging = Directory.CreateTempSubdirectory("Orbit-");
    try
    {
        var snapshot = Path.Combine(staging.FullName, "snapshot.realm");
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var stamp = File.GetLastWriteTimeUtc(source);
                using (var input = File.Open(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var output = File.Create(snapshot)) input.CopyTo(output);
                if (stamp != File.GetLastWriteTimeUtc(source))
                    throw new IOException("osu!lazer updated the database during the scan. Try again when idle.");
                break;
            }
            catch (IOException) when (attempt < 3)
            {
                Thread.Sleep(200 * attempt);
            }
        }
        using var realm = Realm.GetInstance(new RealmConfiguration(snapshot) { IsReadOnly = true, IsDynamic = true });
        using var stdout = Console.OpenStandardOutput();
        JsonSerializer.Serialize(stdout, new Library(root).Read(realm));
    }
    finally
    {
        staging.Delete(recursive: true);
    }
    return 0;
}
catch (Exception exception)
{
    Console.Error.WriteLine($"Library scan failed. {exception.Message}");
    return 1;
}

sealed class Library(string root)
{
    static readonly string[] grades = ["D", "C", "B", "A", "S", "SH", "SS", "SSH"];
    readonly Dictionary<string, int> mapCounts = [], scoreCounts = [];
    readonly Dictionary<string, int> fullCombos = [];
    int replayCount;

    public object Read(Realm realm)
    {
        var scores = realm.DynamicApi.All("Score").AsEnumerable()
            .Where(s => !s.Flag("DeletePending")).Select(ReadScore).ToList();
        var maps = realm.DynamicApi.All("BeatmapSet").AsEnumerable()
            .Where(s => !s.Flag("DeletePending")).SelectMany(ReadSet).ToList();
        return new { maps, scores, counts = new { maps = mapCounts, scores = scoreCounts, replays = replayCount } };
    }

    // File names from maps are just lookup keys, never paths to read from disk.
    string? Locate(string hash)
    {
        if (hash.Length != 64 || !hash.All(char.IsAsciiHexDigit)) return null;
        string file = Path.Combine(root, "files", hash[..1], hash[..2], hash);
        return File.Exists(file) ? file : null;
    }

    static string Key(string name) => name.Replace('\\', '/').Trim();

    IEnumerable<object> ReadSet(Row set)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in set.Children("Files"))
            files[Key(f.Text("Filename"))] = f.Link("File").Text("Hash");
        var setId = set.Number("OnlineID");
        foreach (var map in set.Children("Beatmaps"))
        {
            var info = map.Link("Metadata");
            var diff = map.Link("Difficulty");
            var mode = map.Mode();
            string md5 = map.Text("MD5Hash").ToLowerInvariant();
            mapCounts[mode] = mapCounts.GetValueOrDefault(mode) + 1;
            var audioFile = info.Text("AudioFile");
            var backgroundFile = info.Text("BackgroundFile");
            yield return new
            {
                md5,
                mode,
                beatmapId = map.Number("OnlineID"),
                setId,
                title = info.Text("Title"),
                artist = info.Text("Artist"),
                creator = info.Link("Author").Text("Username"),
                version = map.Text("DifficultyName"),
                status = map.Number("Status") ?? set.Number("Status"),
                stars = map.Number("StarRating"),
                bpm = map.Number("BPM"),
                length = map.Number("Length"),
                ar = diff.Number("ApproachRate"),
                od = diff.Number("OverallDifficulty"),
                cs = diff.Number("CircleSize"),
                hp = diff.Number("DrainRate"),
                objects = map.Number("TotalObjectCount"),
                maxCombo = map.Number("MaxCombo") ?? (mode == "osu" && fullCombos.TryGetValue(md5, out var maximum) ? maximum : null),
                path = Locate(map.Text("Hash")),
                audioFile, backgroundFile,
                audioPath = Locate(files.GetValueOrDefault(Key(audioFile), "")),
                backgroundPath = Locate(files.GetValueOrDefault(Key(backgroundFile), ""))
            };
        }
    }

    object ReadScore(Row play)
    {
        var mode = play.Mode();
        scoreCounts[mode] = scoreCounts.GetValueOrDefault(mode) + 1;
        var user = play.Link("User");
        var grade = (int)(play.Number("Rank") ?? -1);
        var replay = play.Children("Files").FirstOrDefault(f => f.Text("Filename").EndsWith(".osr", StringComparison.OrdinalIgnoreCase));
        var replayPath = Locate(replay.Link("File").Text("Hash"));
        if (replayPath != null) replayCount++;
        var modList = play.Json("Mods", "[]");
        var beatmap = play.Link("BeatmapInfo");
        string md5 = beatmap.Text("MD5Hash").ToLowerInvariant();
        var maximumStatistics = Stats(play.Json("MaximumStatistics", "{}"));
        // BeatmapInfo.MaxCombo is not persisted in Realm. For played maps,
        // use the game's perfect-run results, restricted to complete NM layouts.
        // See ppy/osu osu.Game/Rulesets/Scoring/{ScoreProcessor,HitResult}.cs.
        if (mode == "osu" && md5.Length == 32 && !play.Flag("IsLegacyScore") &&
            modList.ValueKind == JsonValueKind.Array && modList.GetArrayLength() == 0 &&
            maximumStatistics.TryGetValue("great", out var great) && great > 0 &&
            great == beatmap.Number("TotalObjectCount"))
        {
            int maximum = great + maximumStatistics.GetValueOrDefault("large_tick_hit") +
                maximumStatistics.GetValueOrDefault("slider_tail_hit");
            if (maximum >= play.Number("MaxCombo")) fullCombos[md5] = maximum;
        }
        return new
        {
            id = play.Value("ID").ToString(),
            onlineId = play.Number("OnlineID"),
            legacyId = play.Number("LegacyOnlineID"),
            md5,
            mode,
            user = user.Text("Username"),
            userId = user.Number("OnlineID"),
            accuracy = play.Number("Accuracy"),
            combo = play.Number("MaxCombo"),
            rank = grade >= 0 && grade < grades.Length ? grades[grade] : "F",
            passed = grade >= 0 && grade < grades.Length,
            pp = play.Number("PP"),
            date = play.Value("Date").AsDate().UtcDateTime,
            mods = modList.ValueKind == JsonValueKind.Array
                ? modList.EnumerateArray().Select(Acronym).Where(s => !string.IsNullOrEmpty(s)).ToArray() : [],
            modsRaw = modList,
            statistics = Stats(play.Json("Statistics", "{}")),
            maximumStatistics,
            replayPath,
            legacy = play.Flag("IsLegacyScore"),
            score = play.Number("TotalScore")
        };
    }

    static string? Acronym(JsonElement mod)
    {
        if (mod.ValueKind == JsonValueKind.String) return mod.GetString();
        return mod.ValueKind == JsonValueKind.Object && (mod.TryGetProperty("acronym", out var name) ||
            mod.TryGetProperty("Acronym", out name)) && name.ValueKind == JsonValueKind.String ? name.GetString() : null;
    }

    static Dictionary<string, int> Stats(JsonElement stats)
    {
        Dictionary<string, int> values = [];
        if (stats.ValueKind == JsonValueKind.Object)
            foreach (var property in stats.EnumerateObject())
                if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt32(out var n))
                    values[JsonNamingPolicy.SnakeCaseLower.ConvertName(property.Name)] = n;
        return values;
    }
}

static class LazerData
{
    public static RealmValue Value(this Row? row, string key) =>
        row?.ObjectSchema?.TryFindProperty(key, out _) == true ? row.DynamicApi.Get<RealmValue>(key) : RealmValue.Null;
    public static Row? Link(this Row? row, string key) =>
        row?.ObjectSchema?.TryFindProperty(key, out _) == true ? row.DynamicApi.Get<Row?>(key) : null;
    public static IEnumerable<Row> Children(this Row row, string key) => row.DynamicApi.GetList<Row>(key);
    public static bool Flag(this Row row, string key) => row.Value(key) is { Type: RealmValueType.Bool } b && b.AsBool();
    public static string Text(this Row? row, string key) =>
        row.Value(key) is { Type: RealmValueType.String } text ? text.AsString() ?? "" : "";
    public static string Mode(this Row row) => row.Link("Ruleset").Text("ShortName");

    public static double? Number(this Row? row, string key)
    {
        var value = row.Value(key);
        double n = value.Type switch
        {
            RealmValueType.Int => value.AsInt64(),
            RealmValueType.Double => value.AsDouble(),
            RealmValueType.Float => value.AsFloat(),
            _ => double.NaN
        };
        return double.IsFinite(n) ? n : null;
    }

    public static JsonElement Json(this Row row, string key, string fallback)
    {
        var text = row.Text(key);
        if (text.Length > 0)
        {
            try { return JsonSerializer.Deserialize<JsonElement>(text); }
            catch (JsonException) { }
        }
        return JsonSerializer.Deserialize<JsonElement>(fallback);
    }
}
