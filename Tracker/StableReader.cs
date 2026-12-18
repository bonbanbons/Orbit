using Microsoft.Win32;
using System.Text;

namespace Orbit;

/// Read-only discovery of the legacy Windows client's chart and replay files.
public static class StableReader
{
    const int MiB = 1024 * 1024;
    static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;

    public static string? Detect()
    {
        var candidates = new List<string>();
        void Consider(string? folder)
        {
            if (!string.IsNullOrWhiteSpace(folder) && Path.IsPathFullyQualified(folder))
                candidates.Add(folder);
        }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Consider(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "osu!"));
        Consider(Path.Combine(home, "AppData", "Local", "osu!"));
        if (OperatingSystem.IsWindows())
        {
            foreach (string hive in new[] { "HKEY_CURRENT_USER", "HKEY_LOCAL_MACHINE" })
            {
                string uninstall = hive + @"\Software\Microsoft\Windows\CurrentVersion\Uninstall\osu!";
                Consider(RegistryString(uninstall, "InstallLocation"));
                Consider(ExecutableDirectory(RegistryString(uninstall, "UninstallString")));
            }
            foreach (string type in new[] { "osu!beatmap", "osu!replay", @"Applications\osu!.exe", "osu.File.osr", "osu" })
                Consider(ExecutableDirectory(RegistryString($@"HKEY_CLASSES_ROOT\{type}\shell\open\command", "")));
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
                foreach (string folder in new[] { "osu!", "osu", @"Games\osu!", @"Games\osu", @"Program Files (x86)\osu!", @"Program Files\osu!" })
                    Consider(Path.Combine(drive.Name, folder));
        }
        Consider(Path.Combine(home, "Games", "osu!"));
        Consider(Path.Combine(home, "Desktop", "osu!"));
        return candidates.Distinct(Paths).FirstOrDefault(folder =>
            IsDirectory(folder) && (IsFile(Path.Combine(folder, "osu!.db"), 1024L * MiB) ||
                (IsFile(Path.Combine(folder, "osu!.exe"), 256 * MiB) &&
                 (IsDirectory(Path.Combine(folder, "Songs")) || IsDirectory(Path.Combine(folder, "Data", "r"))))));
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static string? RegistryString(string key, string value)
    {
        try { return Registry.GetValue(key, value, null) as string; }
        catch (Exception e) when (AccessError(e)) { return null; }
    }

    static string? ExecutableDirectory(string? command)
    {
        // Registry values are parsed as paths only. Never invoke their command.
        int end = command?.IndexOf("osu!.exe", StringComparison.OrdinalIgnoreCase) ?? -1;
        return end < 0 ? null : Path.GetDirectoryName(command![..(end + 8)].TrimStart(' ', '"'));
    }

    static bool AccessError(Exception e) => e is IOException or UnauthorizedAccessException or
        ArgumentException or NotSupportedException or System.Security.SecurityException;

    // Reject UNC, device namespaces, network drives, junctions and symbolic links.
    static bool IsDirectory(string path)
    {
        try
        {
            if (!Path.IsPathFullyQualified(path) || path[0] is '\\' or '/') return false;
            var directory = new DirectoryInfo(path);
            if (new DriveInfo(directory.Root.FullName).DriveType is not (DriveType.Fixed or DriveType.Removable))
                return false;
            var parents = new Stack<DirectoryInfo>();
            for (var d = directory; d != null; d = d.Parent) parents.Push(d);
            return parents.All(d => d.Exists && !d.Attributes.HasFlag(FileAttributes.ReparsePoint));
        }
        catch (Exception e) when (AccessError(e)) { return false; }
    }

    static bool IsFile(string path, long limit)
    {
        try { return Include(new FileInfo(path), limit); }
        catch (Exception e) when (AccessError(e)) { return false; }
    }

    static bool Include(FileInfo file, long limit, Func<FileInfo, bool>? changed = null)
    {
        try
        {
            return file.Exists && !file.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
                file.Length > 0 && file.Length <= limit && (changed == null || changed(file));
        }
        catch (Exception e) when (AccessError(e)) { return false; }
    }

    // Directory enumeration already supplies length and timestamps on Windows. Keep that
    // metadata instead of opening every chart and replay again to check for changes.
    static IEnumerable<FileInfo> Files(string folder, string pattern, int depth)
    {
        if (!IsDirectory(folder)) yield break;
        IEnumerator<FileInfo> files;
        try
        {
            files = new DirectoryInfo(folder).EnumerateFiles(pattern, new EnumerationOptions
            {
                RecurseSubdirectories = depth > 0,
                MaxRecursionDepth = depth,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint
            }).GetEnumerator();
        }
        catch (Exception e) when (AccessError(e)) { yield break; }
        using (files)
        {
            while (true)
            {
                try { if (!files.MoveNext()) yield break; }
                catch (Exception e) when (AccessError(e)) { yield break; }
                yield return files.Current;
            }
        }
    }

    internal static string LocalRoot(string root)
    {
        if (!IsDirectory(root))
            throw new DirectoryNotFoundException("Choose an osu!stable folder on a local drive without links or junctions.");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
    }

    public static string Songs(string root)
    {
        var folder = ResolveSongs(LocalRoot(root));
        return IsDirectory(folder) ? folder : throw new DirectoryNotFoundException("No local osu!stable Songs folder found.");
    }

    static string ResolveSongs(string root)
    {
        string preferred = $"osu!.{Environment.UserName}.cfg";
        foreach (var cfg in Files(root, "osu!.*.cfg", 0).OrderByDescending(f => Paths.Equals(f.Name, preferred)))
        {
            if (!Include(cfg, 2 * MiB)) continue;
            try
            {
                foreach (string line in File.ReadLines(cfg.FullName))
                {
                    var parts = line.Split('=', 2);
                    if (parts.Length < 2 || !Paths.Equals(parts[0].Trim(), "BeatmapDirectory")) continue;
                    string value = parts[1].Trim().Trim('"');
                    if (value.Length == 0 || value[0] is '/' or '\\') continue;
                    string path = Path.GetFullPath(value, root);
                    if (Path.GetDirectoryName(path) != null && IsDirectory(path)) return path;
                }
            }
            catch (Exception e) when (AccessError(e)) { }
        }
        return Path.Combine(root, "Songs");
    }

    public static (List<(string Path, string? Background)> Maps, List<string> Replays) Scan(string root) =>
        ScanLocal(LocalRoot(root), null, null, false);

    internal static (List<(string Path, string? Background)> Maps, List<string> Replays) ScanLocal(
        string root, Func<FileInfo, bool>? mapChanged, Func<FileInfo, bool>? replayChanged, bool replaysOnly)
    {
        List<(string Path, string? Background)> maps = [];
        if (!replaysOnly)
        {
            var songs = ResolveSongs(root);
            if (!IsDirectory(songs) && !IsDirectory(Path.Combine(root, "Replays")) &&
                !IsDirectory(Path.Combine(root, "Data", "r")) && !IsFile(Path.Combine(root,"scores.db"),512L*MiB))
                throw new DirectoryNotFoundException("Choose the osu!stable folder containing Songs, Replays or Data/r.");
            foreach (var file in Files(songs, "*.osu", 3))
                if (Include(file, 16 * MiB, mapChanged))
                    maps.Add((file.FullName, Background(file.FullName)));
        }
        var replays = Files(Path.Combine(root, "Replays"), "*.osr", 3)
            .Concat(Files(Path.Combine(root, "Data", "r"), "*.osr", 3))
            .Where(file => Include(file, 64 * MiB, replayChanged))
            .Select(file => file.FullName).Distinct(Paths).ToList();
        return (maps, replays);
    }

    static string? Background(string file)
    {
        try
        {
            bool events = false;
            int remaining = 256 * 1024;
            foreach (var raw in File.ReadLines(file))
            {
                if ((remaining -= raw.Length + 1) < 0) break;
                string line = raw.Trim();
                if (line.StartsWith('['))
                {
                    if (events) break;
                    events = Paths.Equals(line, "[Events]");
                }
                if (!events || !line.StartsWith('0')) continue;
                var fields = line.Split(',', 3, StringSplitOptions.TrimEntries);
                if (fields.Length < 3 || fields[0] != "0") continue;
                string name = fields[2].StartsWith('"') ? fields[2].Split('"', 3)[1] : fields[2].Split(',', 2)[0].Trim();
                if (name.Length == 0 || Path.IsPathRooted(name) || name.Contains(':') ||
                    name.Split('/', '\\').Any(s => s is "" or "." or ".." || s.EndsWith('.') || s.EndsWith(' '))) continue;
                if (Path.GetExtension(name).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg" or ".webp")) continue;
                var image = Path.GetFullPath(name, Path.GetDirectoryName(file)!);
                if (IsDirectory(Path.GetDirectoryName(image)!) && IsFile(image, 24 * MiB)) return image;
            }
        }
        catch (Exception e) when (AccessError(e)) { }
        return null;
    }

    // https://github.com/ppy/osu/wiki/Legacy-database-file-structure
    // The cache is optional. Never trust its file paths or substitute a modded difficulty.
    public static Dictionary<string, double> Stars(string root, Dictionary<string,bool?>? eligible = null)
    {
        var stars = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (!IsDirectory(root)) return stars;
        var database = Path.Combine(root, "osu!.db");
        if (!IsFile(database, 1024L * MiB)) return stars;
        try
        {
            using var stream = new FileStream(database, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.SequentialScan);
            using var reader = new BinaryReader(stream);
            int version = reader.ReadInt32();
            if (version is < 20140609 or > 20991231) return stars;
            Skip(4 + 1 + 8); // folder count, account flag, unlock date
            TextField();
            int charts = Count(1_000_000);
            for (int i = 0; i < charts; i++)
            {
                if (version < 20191106) Skip(4);
                for (int j = 0; j < 7; j++) TextField();
                string hash = TextField(true);
                TextField();
                int status=reader.ReadByte();
                Skip(6 + 8 + 16 + 8); // object counts, timestamp, AR/CS/HP/OD, slider velocity
                double noMod = 0;
                for (int mode = 0; mode < 4; mode++)
                {
                    int pairs = Count(65_536);
                    for (int j = 0; j < pairs; j++)
                    {
                        if (reader.ReadByte() != 8) throw new InvalidDataException();
                        int flags = reader.ReadInt32();
                        double rating = reader.ReadByte() switch
                        {
                            0x0c => reader.ReadSingle(),
                            0x0d => reader.ReadDouble(),
                            _ => throw new InvalidDataException()
                        };
                        if (mode == 0 && flags == 0) noMod = rating;
                    }
                }
                Skip(12); // lengths and preview
                Skip(17 * Count(1_000_000));
                Skip(12 + 4 + 2 + 4); // ids, grades, local offset, stack leniency
                byte ruleset = reader.ReadByte();
                TextField(); TextField(); Skip(2); TextField();
                Skip(1 + 8 + 1); TextField();
                Skip(8 + 5 + 4 + 1);
                if (ruleset == 0 && hash.Length == 32 && hash.All(char.IsAsciiHexDigit) && noMod is > 0 and < 100)
                    {
                    stars[hash.ToLowerInvariant()] = noMod;
                    if(eligible!=null)eligible[hash.ToLowerInvariant()]=status==0?null:status is 4 or 5;
                }
            }

            int Count(int maximum)
            {
                int n = reader.ReadInt32();
                return n >= 0 && n <= maximum ? n : throw new InvalidDataException();
            }
            void Skip(int bytes)
            {
                Span<byte> scratch = stackalloc byte[256];
                while (bytes > 0)
                {
                    int n = Math.Min(bytes, scratch.Length);
                    stream.ReadExactly(scratch[..n]);
                    bytes -= n;
                }
            }
            string TextField(bool md5 = false)
            {
                int marker = reader.ReadByte();
                if (marker == 0) return "";
                if (marker != 11) throw new InvalidDataException();
                int length = reader.Read7BitEncodedInt();
                if (length is < 0 or > MiB) throw new InvalidDataException();
                if (md5 && length == 32) return Encoding.ASCII.GetString(reader.ReadBytes(32));
                Skip(length);
                return "";
            }
        }
        catch (Exception e) when (AccessError(e) || e is InvalidDataException or FormatException)
        {
            stars.Clear();eligible?.Clear();
        }
        return stars;
    }
}
