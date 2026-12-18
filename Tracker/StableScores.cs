using System.Text;

namespace Orbit;

/// Local stable score history, including completed plays with no saved replay.
/// https://github.com/ppy/osu/wiki/Legacy-database-file-structure#scoresdb
public static class StableScores
{
    static readonly string[] ModNames =
        "NF EZ TD HD HR SD DT RX HT NC FL AT SO AP PF K4 K5 K6 K7 K8 FI RD CN TP K9 CO K1 K3 K2 V2 MR".Split();
    static readonly long FirstYear = new DateTime(2007, 1, 1).Ticks;

    public static IEnumerable<Play> Read(string root)
    {
        using var rows = Scan(root).GetEnumerator();
        while (true)
        {
            // These records are not length-prefixed. If framing is lost, preserve
            // complete rows and stop instead of guessing where the next one starts.
            try { if (!rows.MoveNext()) yield break; }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or
                ArgumentException or FormatException or NotSupportedException or System.Security.SecurityException)
            { yield break; }
            yield return rows.Current;
        }
    }

    static IEnumerable<Play> Scan(string root)
    {
        if (!Path.IsPathFullyQualified(root) || root[0] is '/' or '\\') yield break;
        var folder = new DirectoryInfo(root);
        if (new DriveInfo(folder.Root.FullName).DriveType is not (DriveType.Fixed or DriveType.Removable)) yield break;
        var parents = new Stack<DirectoryInfo>();
        for (var parent = folder; parent != null; parent = parent.Parent) parents.Push(parent);
        if (parents.Any(p => !p.Exists || p.Attributes.HasFlag(FileAttributes.ReparsePoint))) yield break;
        var file = new FileInfo(Path.Combine(folder.FullName, "scores.db"));
        if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint) || file.Length is < 8 or > 536870912) yield break;

        using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.SequentialScan);
        using var reader = new BinaryReader(stream);
        if (reader.ReadInt32() is < 20140721 or > 20991231) yield break;
        var maps = reader.ReadInt32();
        if (maps is < 0 or > 1_000_000) yield break;
        long latest = DateTime.UtcNow.AddDays(1).Ticks;
        int budget = 2_000_000;
        for (int i = 0; i < maps; i++)
        {
            string md5 = Field(reader).ToLowerInvariant();
            int count = reader.ReadInt32();
            if (count < 0 || count > budget) yield break;
            budget -= count;
            for (int j = 0; j < count; j++)
            {
                var mode = reader.ReadByte();
                int version = reader.ReadInt32();
                string checksum = Field(reader);
                string player = Field(reader);
                Field(reader); // Replay hash, not the beatmap checksum.
                int great = reader.ReadUInt16(), ok = reader.ReadUInt16(), meh = reader.ReadUInt16();
                reader.ReadUInt32(); // geki, katu
                int miss = reader.ReadUInt16();
                reader.ReadInt32(); // raw score
                int combo = reader.ReadUInt16();
                bool perfect = reader.ReadBoolean();
                int bits = reader.ReadInt32();
                Field(reader);
                long ticks = reader.ReadInt64();
                if (reader.ReadInt32() != -1) yield break;
                // The old ID namespace differs from the modern osu! API. Leave
                // Play.Id unset, so Archive merges by the same fingerprint as .osr.
                if (version >= 20140721) reader.ReadInt64();
                else if (version >= 20121008) reader.ReadInt32();
                if ((bits & (1 << 23)) != 0) reader.ReadDouble(); // Target Practice

                int total = great + ok + meh + miss;
                if (mode != 0 || version is < 20070101 or > 20991231 || bits < 0 || total == 0 ||
                    md5.Length != 32 || !md5.All(char.IsAsciiHexDigit) ||
                    !string.Equals(md5, checksum, StringComparison.OrdinalIgnoreCase) ||
                    ticks < FirstYear || ticks > latest || string.IsNullOrWhiteSpace(player) ||
                    player.Length > 256 || player.Any(char.IsControl) || player.Contains('\ufffd'))
                    continue;

                var mods = ModNames.Where((name, n) => (bits & (1 << n)) != 0 &&
                    (name != "DT" || (bits & 512) == 0) && (name != "SD" || (bits & 16384) == 0)).ToArray();
                string grade = great == total ? "SS"
                    : 10 * great > 9 * total && miss == 0 && 100 * meh <= total ? "S"
                    : 10 * great > 9 * total || miss == 0 && 10 * great > 8 * total ? "A"
                    : 10 * great > 8 * total || miss == 0 && 10 * great > 7 * total ? "B"
                    : 10 * great > 6 * total ? "C" : "D";
                if (grade is "S" or "SS" && (bits & (8 | 1024)) != 0) grade += "H";

                yield return new Play
                {
                    Source = "stable", Hash = md5, User = player, Date = new DateTimeOffset(ticks, TimeSpan.Zero),
                    Great = great, Ok = ok, Meh = meh, Misses = miss, Passed = true, Combo = combo,
                    Perfect = perfect && miss == 0, Grade = grade, Mods = mods, Rate = Util.Rate(mods),
                    Accuracy = 100d * (300 * great + 100 * ok + 50 * meh) / (300 * total)
                };
            }
        }
    }

    static string Field(BinaryReader reader)
    {
        int marker = reader.ReadByte();
        if (marker == 0) return "";
        if (marker != 11) throw new InvalidDataException();
        int length = reader.Read7BitEncodedInt();
        if (length is < 0 or > 4096) throw new InvalidDataException();
        Span<byte> buffer = stackalloc byte[length];
        reader.BaseStream.ReadExactly(buffer);
        return Encoding.UTF8.GetString(buffer);
    }
}
