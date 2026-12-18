using Orbit;

public static class FolderChecks
{
    public static void Run()
    {
        static void Expect(bool ok, string why)
        {
            if (!ok) throw new InvalidOperationException("Game folders: " + why);
        }
        static void Reject(string path, bool lazer)
        {
            try { GameFolders.Validate(path, lazer); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException("Invalid game path accepted.");
        }
        var root = Directory.CreateTempSubdirectory("OrbitFolderCheck-");
        try
        {
            var stable = root.CreateSubdirectory("stable").FullName;
            var portable = root.CreateSubdirectory("portable").FullName;
            var moved = root.CreateSubdirectory("local osu = data").FullName;
            File.WriteAllBytes(Path.Combine(stable, "osu!.exe"), [1]);
            File.WriteAllBytes(Path.Combine(stable, "scores.db"), [2]);
            File.WriteAllBytes(Path.Combine(portable, "osu!.exe"), [3]);
            File.WriteAllText(Path.Combine(portable, "framework.ini"), "");
            foreach (var library in new[] { portable, moved })
            {
                Directory.CreateDirectory(Path.Combine(library, "files"));
                File.WriteAllBytes(Path.Combine(library, "client.realm"), [4]);
            }
            Expect(GameFolders.Validate(" ", true) == null && GameFolders.Validate(null, false) == null, "automatic mode");
            Expect(GameFolders.Validate(Path.Combine(stable, "osu!.exe"), false) == stable, "stable executable");
            Expect(GameFolders.Validate(Path.Combine(portable, "osu!.exe"), true) == portable, "portable lazer");
            Expect(GameFolders.Validate('"' + Path.Combine(moved, "client.realm") + '"', true) == moved, "quoted database");
            Reject(stable, true);
            Reject(portable, false);
            Reject("relative", true);
            Reject(@"\\server\share\osu!", false);
            Reject(@"\\?\C:\osu!", false);
            Reject(Path.Combine(stable, "missing.exe"), false);
            var custom = root.CreateSubdirectory("custom").FullName;
            File.WriteAllBytes(Path.Combine(custom, "osu!.db"), [5]);
            Reject(custom, false);
            var songs = root.CreateSubdirectory("external songs").FullName;
            File.WriteAllText(Path.Combine(custom, "osu!.local.cfg"), "BeatmapDirectory = " + songs);
            Expect(GameFolders.Validate(custom, false) == custom, "custom stable beatmap directory");

            var config = Path.Combine(portable, "storage.ini");
            File.WriteAllText(config, "# FullPath = ignored\nFullPath = \"" + moved + "\"\n", System.Text.Encoding.UTF8);
            Expect(GameFolders.Detect(portable, stable, null, null) == new GameRoots(moved, stable), "relocated storage");
            File.WriteAllText(config, @"FullPath = \\server\share");
            Reject(portable, true);
            Expect(GameFolders.Detect(portable, stable, moved, null) == new GameRoots(null, stable), "pin survives disconnect");
            File.WriteAllText(config, "FullPath = ");
            Expect(GameFolders.Detect(portable, root.FullName, moved, stable) == new GameRoots(portable, null), "independent pins");
            Directory.CreateDirectory(Path.Combine(root.FullName, "Data", "r"));
            Expect(GameFolders.Validate(root.FullName, false) == root.FullName, "legacy replay folder");
        }
        finally
        {
            if (root.Parent?.FullName == Path.TrimEndingDirectorySeparator(Path.GetTempPath()) &&
                root.Name.StartsWith("OrbitFolderCheck-", StringComparison.Ordinal) &&
                !root.Attributes.HasFlag(FileAttributes.ReparsePoint)) root.Delete(recursive: true);
        }
    }
}
